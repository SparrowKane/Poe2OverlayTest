using System.Collections.Concurrent;
using System.Text.Json;
using GameOffsets.Natives;
using GameOffsets.Objects.Components;
using GameOffsets.Objects.FilesStructures;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Entities.Components;

/// <summary>One buff/debuff/flask effect on an entity, as stored in the game (not merged by name).</summary>
public sealed record StatusEffect(
    string Name, float TimeLeft, float TotalTime, int Charges, uint SourceEntityId, uint RawStage,
    byte BuffType, short FlaskSlot, short Effectiveness,
    string LiveDisplayName = "", string LiveDescription = "",
    bool Invisible = false, bool Removable = false, bool CancelOnDeath = false, int BuffLimit = 0, bool IsRecovery = false)
{
    /// <summary>Classified effect kind from the live-verified <c>BuffType</c> byte (see <see cref="BuffKind"/>).</summary>
    public BuffKind Kind => Enum.IsDefined(typeof(BuffKind), BuffType) ? (BuffKind)BuffType : BuffKind.Unknown;
    public bool IsBuff => Kind == BuffKind.Buff;
    public bool IsDebuff => Kind is BuffKind.Debuff or BuffKind.Hex or BuffKind.Mark;
    public bool IsFlask => Kind == BuffKind.Flask;
    public bool IsInternal => Kind == BuffKind.Internal;
    /// <summary>No countdown: the game stores permanent effects with a zero, NaN, infinite or enormous duration (same rule as BuffList).</summary>
    public bool IsPermanent => IsNoTimer(TotalTime) || IsNoTimer(TimeLeft);
    private static bool IsNoTimer(float seconds) => float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f || seconds > 100000f;
    /// <summary>Stack count as plugins usually want it: charges when set, otherwise one.</summary>
    public int Stacks => Charges > 0 ? Charges : 1;

    // ExileCore2's names.
    public float Timer => TimeLeft;
    public float MaxTime => TotalTime;
    public int BuffCharges => Charges;

    /// <summary>Offline RePoE metadata for this buff, if <c>data/repoe/buffs.json</c> is loaded.</summary>
    public RePoEBuff? RePoE => RePoEData.TryGetBuff(Name, out var b) ? b : null;

    /// <summary>Human-readable buff name: live BuffDefinitions.Name, then RePoE, then internal <see cref="Name"/>.</summary>
    public string DisplayName => LiveDisplayName.Length > 0
        ? LiveDisplayName
        : (RePoE is { Name.Length: > 0 } b ? b.Name : Name);

    public string Description => LiveDescription.Length > 0
        ? LiveDescription
        : (RePoE?.Description ?? string.Empty);

    public string Category => RePoE?.Category ?? string.Empty;
}

/// <summary>
/// Active effects on any entity (player or monster), read live through the GameOffsets structs. Each property read walks
/// the effect list again, so call it once per tick and keep the result rather than calling it per frame per entity.
/// </summary>
public sealed class Buffs : EntityComponent
{
    private const int MaxEffects = 256; // more than this means the list offset is stale

    private sealed record CachedBuffDef(
        string Name, byte Type, string DisplayName, string Description,
        bool Invisible, bool Removable, bool CancelOnDeath, int BuffLimit, bool IsRecovery);

    private static readonly int ListAt = OffsetOf<BuffsOffsets>(nameof(BuffsOffsets.StatusEffectPtr));
    private static readonly int DefNameAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Name));
    private static readonly int DefTypeAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffType));
    private static readonly int DefDescAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Description));
    private static readonly int DefDisplayAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.DisplayName));
    private static readonly int DefInvisibleAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Invisible));
    private static readonly int DefRemovableAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Removable));
    private static readonly int DefCancelOnDeathAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.CancelOnDeath));
    private static readonly int DefLimitAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffLimit));
    private static readonly int DefRecoveryAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.IsRecovery));
    private static readonly ConcurrentDictionary<nint, CachedBuffDef> DefinitionCache = new();
    private readonly TimedCache<IReadOnlyList<StatusEffect>> _effectsCache = new();

    public IReadOnlyList<StatusEffect> StatusEffects => _effectsCache.GetOrAdd(ReadStatusEffects);

    private IReadOnlyList<StatusEffect> ReadStatusEffects()
    {
        var effects = Memory.ReadStdVector<nint>(Address + ListAt, MaxEffects);
        if (effects.Length == 0 || effects.Length > MaxEffects) return Array.Empty<StatusEffect>();

        var result = new List<StatusEffect>(effects.Length);
        foreach (var effect in effects)
        {
            if (effect == 0) continue;
            var raw = Memory.Read<StatusEffectStruct>(effect);
            if (raw.BuffDefinationPtr == 0) continue;
            var def = Definition(raw.BuffDefinationPtr);
            if (def.Name.Length == 0) continue;

            var slot = def.Type == (byte)BuffKind.Flask && raw.FlaskSlot is >= 0 and < 5 ? raw.FlaskSlot : (short)-1;
            result.Add(new StatusEffect(
                def.Name, raw.TimeLeft, raw.TotalTime, raw.Charges, raw.SourceEntityId,
                raw.RawStage, def.Type, slot, raw.Effectiveness,
                def.DisplayName, def.Description, def.Invisible, def.Removable,
                def.CancelOnDeath, def.BuffLimit, def.IsRecovery));
        }
        return result;
    }

    /// <summary>First effect with that internal name (case-insensitive), or null.</summary>
    public StatusEffect? GetBuff(string name) =>
        StatusEffects.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool HasBuff(string name) => GetBuff(name) is not null;

    private CachedBuffDef Definition(nint definition)
    {
        if (DefinitionCache.TryGetValue(definition, out var cached)) return cached;
        if (DefinitionCache.Count > 2048) DefinitionCache.Clear();

        var name = Memory.ReadUtf16(Memory.ReadPointer(definition + DefNameAt), 64);
        if (name.Any(char.IsControl)) name = string.Empty; // garbage: not a real name
        var type = Memory.Read<byte>(definition + DefTypeAt);

        var displayPtr = Memory.ReadPointer(definition + DefDisplayAt);
        var displayName = displayPtr != 0 ? Memory.ReadUtf16(displayPtr, 96) : string.Empty;
        if (displayName.Any(char.IsControl)) displayName = string.Empty;

        var descPtr = Memory.ReadPointer(definition + DefDescAt);
        var description = descPtr != 0 ? Memory.ReadUtf16(descPtr, 256) : string.Empty;
        if (description.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) description = string.Empty;

        var invisible = Memory.Read<bool>(definition + DefInvisibleAt);
        var removable = Memory.Read<bool>(definition + DefRemovableAt);
        var cancelOnDeath = Memory.Read<bool>(definition + DefCancelOnDeathAt);
        var buffLimit = Memory.Read<int>(definition + DefLimitAt);
        if (buffLimit is < 0 or > 10000) buffLimit = 0;
        var isRecovery = Memory.Read<bool>(definition + DefRecoveryAt);

        var entry = new CachedBuffDef(name, type, displayName, description, invisible, removable, cancelOnDeath, buffLimit, isRecovery);
        if (name.Length > 0) DefinitionCache[definition] = entry;
        return entry;
    }
}

/// <summary>
/// Optional id lookup for stat keys. The game stores stats as (row index in Stats.dat, value) pairs and the names are not in
/// the process, so names come from a file: a JSON object mapping the row index to the stat id, for example
/// <c>{"1234": "base_maximum_life"}</c>. Without the file stats still work by number.
/// </summary>
public static class StatNames
{
    private static volatile IReadOnlyDictionary<int, string> _byKey = new Dictionary<int, string>();
    private static volatile IReadOnlyDictionary<string, int> _byName = new Dictionary<string, int>();

    public static int Count => _byKey.Count;

    public static bool TryLoad(string path, Action<string>? log = null)
    {
        if (!File.Exists(path)) return false;
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
            var byKey = new Dictionary<int, string>();
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in raw)
                if (int.TryParse(k, out var key)) { byKey[key] = v; byName[v] = key; }
            _byKey = byKey;
            _byName = byName;
            log?.Invoke($"[stats] loaded {byKey.Count} stat names from {Path.GetFileName(path)}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[stats] could not read {path}: {ex.Message}");
            return false;
        }
    }

    public static string? NameOf(int key) => _byKey.TryGetValue(key, out var n) ? n : null;
    public static bool TryKeyOf(string name, out int key) => _byName.TryGetValue(name, out key);
}

/// <summary>
/// Stat values of an entity: two lists, one changed by items and one by buffs and actions (GH2's layout). Values are
/// keyed by the stat's row index in Stats.dat plus 1; see <see cref="StatNames"/> for names. Each property reads the lists again.
/// </summary>
public sealed class Stats : EntityComponent
{
    private const int MaxStats = 4096;

    private static readonly int ByItemsAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.StatsChangedByItemsPtr));
    private static readonly int ByBuffsAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.StatsChangedByBuffAndActions));
    private static readonly int WeaponAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.CurrentWeaponIndex));
    private static readonly int ShapeshiftAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.ShapeshiftFormsRowPtr));
    private static readonly int VectorAt = OffsetOf<StatsStructInternal>(nameof(StatsStructInternal.Stats));

    private readonly TimedCache<IReadOnlyDictionary<int, int>> _allStatsCache = new();

    public IReadOnlyDictionary<int, int> StatsChangedByItems => ReadList(ByItemsAt);
    public IReadOnlyDictionary<int, int> StatsChangedByBuffsAndActions => ReadList(ByBuffsAt);

    /// <summary>Every key of both lists, combined by <see cref="Combine"/> (cached for ~4 ms per component).</summary>
    public IReadOnlyDictionary<int, int> AllStats =>
        _allStatsCache.GetOrAdd(() => Combine(ReadList(ByItemsAt), ReadList(ByBuffsAt)));

    /// <summary>
    /// One value per key, never a sum: the buffs/actions value when present, otherwise the items value (as GameHelper2
    /// does). The lists repeat each other (maximum life is in both), so adding them counts a stat twice.
    /// </summary>
    public static Dictionary<int, int> Combine(IReadOnlyDictionary<int, int> byItems, IReadOnlyDictionary<int, int> byBuffs)
    {
        var all = new Dictionary<int, int>(byItems);
        foreach (var (k, v) in byBuffs) all[k] = v;
        return all;
    }

    /// <summary>0 or 1: which weapon set is active.</summary>
    public int CurrentWeaponIndex => Read<int>(WeaponAt);

    /// <summary>True while the player is in a shapeshift form.</summary>
    public bool IsShapeshifted => Memory.ReadPointer(Address + ShapeshiftAt) != 0;

    /// <summary>Value of one stat as in <see cref="AllStats"/>, 0 when it is absent.</summary>
    public int GetValue(int key) => AllStats.GetValueOrDefault(key);

    /// <summary>Combined value by stat id; 0 when absent or when no <see cref="StatNames"/> file is loaded.</summary>
    public int GetValue(string statId) => StatNames.TryKeyOf(statId, out var key) ? GetValue(key) : 0;

    /// <summary>
    /// Combined stats mapped to their string ids via <see cref="StatNames"/>. Keys without a name in
    /// <c>stat_names.json</c> are omitted.
    /// </summary>
    public IReadOnlyDictionary<string, int> GetNamedStats()
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (StatNames.Count == 0) return result;
        foreach (var (key, value) in AllStats)
            if (StatNames.NameOf(key) is { Length: > 0 } name)
                result[name] = value;
        return result;
    }

    private Dictionary<int, int> ReadList(int pointerOffset)
    {
        var result = new Dictionary<int, int>();
        var list = Memory.ReadPointer(Address + pointerOffset);
        if (list == 0) return result;
        var entries = Memory.ReadStdVector<StatArrayStruct>(list + VectorAt, MaxStats);
        if (entries.Length > MaxStats) return result; // implausible: offset is probably stale
        foreach (var e in entries) result[e.key] = e.value;
        return result;
    }
}
