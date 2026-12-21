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
    byte BuffType, short FlaskSlot, short Effectiveness)
{
    /// <summary>BuffType 4 is a flask effect (the other values seen, 1, 2 and 18, are not fully mapped yet).</summary>
    public bool IsFlask => BuffType == 4;
    /// <summary>No countdown: the game stores permanent effects with a zero, NaN, infinite or enormous duration (same rule as BuffList).</summary>
    public bool IsPermanent => IsNoTimer(TotalTime) || IsNoTimer(TimeLeft);
    private static bool IsNoTimer(float seconds) => float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f || seconds > 100000f;
    /// <summary>Stack count as plugins usually want it: charges when set, otherwise one.</summary>
    public int Stacks => Charges > 0 ? Charges : 1;

    /// <summary>Offline RePoE metadata for this buff, if <c>data/repoe/buffs.json</c> is loaded.</summary>
    public RePoEBuff? RePoE => RePoEData.TryGetBuff(Name, out var b) ? b : null;

    /// <summary>Human-readable buff name from RePoE when available, otherwise the internal <see cref="Name"/>.</summary>
    public string DisplayName => RePoE is { Name.Length: > 0 } b ? b.Name : Name;

    public string Description => RePoE?.Description ?? string.Empty;
    public string Category => RePoE?.Category ?? string.Empty;
}

/// <summary>
/// Active effects on any entity (player or monster), read live through the GameOffsets structs. Each property read walks
/// the effect list again, so call it once per tick and keep the result rather than calling it per frame per entity.
/// </summary>
public sealed class Buffs : EntityComponent
{
    private const int MaxEffects = 256; // more than this means the list offset is stale

    private static readonly int ListAt = OffsetOf<BuffsOffsets>(nameof(BuffsOffsets.StatusEffectPtr));
    private static readonly int DefNameAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Name));
    private static readonly int DefTypeAt = OffsetOf<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffType));
    private static readonly ConcurrentDictionary<nint, (string Name, byte Type)> DefinitionCache = new();

    public IReadOnlyList<StatusEffect> StatusEffects
    {
        get
        {
            var effects = Memory.ReadStdVector<nint>(Address + ListAt, MaxEffects);
            if (effects.Length == 0 || effects.Length > MaxEffects) return Array.Empty<StatusEffect>();

            var result = new List<StatusEffect>(effects.Length);
            foreach (var effect in effects)
            {
                if (effect == 0) continue;
                var raw = Memory.Read<StatusEffectStruct>(effect);
                if (raw.BuffDefinationPtr == 0) continue;
                var (name, type) = Definition(raw.BuffDefinationPtr);
                if (name.Length == 0) continue;

                var slot = type == 4 && raw.FlaskSlot is >= 0 and < 5 ? raw.FlaskSlot : (short)-1;
                result.Add(new StatusEffect(name, raw.TimeLeft, raw.TotalTime, raw.Charges, raw.SourceEntityId,
                    raw.RawStage, type, slot, raw.Effectiveness));
            }
            return result;
        }
    }

    /// <summary>First effect with that internal name (case-insensitive), or null.</summary>
    public StatusEffect? GetBuff(string name) =>
        StatusEffects.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool HasBuff(string name) => GetBuff(name) is not null;

    private (string Name, byte Type) Definition(nint definition)
    {
        if (DefinitionCache.TryGetValue(definition, out var cached)) return cached;
        if (DefinitionCache.Count > 2048) DefinitionCache.Clear();

        var name = Memory.ReadUtf16(Memory.ReadPointer(definition + DefNameAt), 64);
        if (name.Any(char.IsControl)) name = string.Empty; // garbage: not a real name
        var type = Memory.Read<byte>(definition + DefTypeAt);
        if (name.Length > 0) DefinitionCache[definition] = (name, type);
        return (name, type);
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
/// keyed by the stat's row index in Stats.dat; see <see cref="StatNames"/> for names. Each property reads the lists again.
/// </summary>
public sealed class Stats : EntityComponent
{
    private const int MaxStats = 4096;

    private static readonly int ByItemsAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.StatsChangedByItemsPtr));
    private static readonly int ByBuffsAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.StatsChangedByBuffAndActions));
    private static readonly int WeaponAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.CurrentWeaponIndex));
    private static readonly int ShapeshiftAt = OffsetOf<StatsOffsets>(nameof(StatsOffsets.ShapeshiftFormsRowPtr));
    private static readonly int VectorAt = OffsetOf<StatsStructInternal>(nameof(StatsStructInternal.Stats));

    public IReadOnlyDictionary<int, int> StatsChangedByItems => ReadList(ByItemsAt);
    public IReadOnlyDictionary<int, int> StatsChangedByBuffsAndActions => ReadList(ByBuffsAt);

    /// <summary>Both lists added together per key.</summary>
    public IReadOnlyDictionary<int, int> AllStats
    {
        get
        {
            var all = new Dictionary<int, int>(ReadList(ByItemsAt));
            foreach (var (k, v) in ReadList(ByBuffsAt)) all[k] = all.GetValueOrDefault(k) + v;
            return all;
        }
    }

    /// <summary>0 or 1: which weapon set is active.</summary>
    public int CurrentWeaponIndex => Read<int>(WeaponAt);

    /// <summary>True while the player is in a shapeshift form.</summary>
    public bool IsShapeshifted => Memory.ReadPointer(Address + ShapeshiftAt) != 0;

    /// <summary>Combined value of one stat, 0 when it is absent.</summary>
    public int GetValue(int key) => ReadList(ByItemsAt).GetValueOrDefault(key) + ReadList(ByBuffsAt).GetValueOrDefault(key);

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
