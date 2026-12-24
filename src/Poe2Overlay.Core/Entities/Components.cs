using System.Numerics;
using System.Runtime.InteropServices;
using GameOffsets.Natives;
using GameOffsets.Objects.Components;
using GameOffsets.Objects.FilesStructures;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Entities.Components;

/// <summary>
/// Base for typed component wrappers. The component's name in the game is the C# class name ("Life", "Render", ...), which
/// is how <see cref="Entity.GetComponent{T}"/> finds it. Wrappers read through the GameOffsets structs, so a layout fix
/// there fixes every plugin. Subclasses need a public parameterless constructor.
/// </summary>
public abstract class EntityComponent
{
    private MemoryReader _memory = null!;

    public Entity Owner { get; private set; } = null!;
    public nint Address { get; private set; }

    internal void Init(Entity owner, nint address, MemoryReader memory)
    {
        Owner = owner;
        Address = address;
        _memory = memory;
    }

    internal static string NameOf<T>() where T : EntityComponent => typeof(T).Name;

    protected T Read<T>(int offset) where T : unmanaged => _memory.Read<T>(Address + offset);
    protected T ReadStruct<T>() where T : unmanaged => _memory.Read<T>(Address);
    protected MemoryReader Memory => _memory;
    protected static int OffsetOf<TStruct>(string field) => (int)Marshal.OffsetOf<TStruct>(field);
}

/// <summary>One resource (life, mana, ...) as read from the Life component.</summary>
public readonly record struct Vital(int Current, int Total, int ReservedTotal)
{
    public int Unreserved => Total - ReservedTotal;
    public float Fraction => Total <= 0 ? 0f : Math.Clamp(Current / (float)Total, 0f, 1f);
    public int Percent => (int)Math.Round(Fraction * 100f);
    internal static Vital From(VitalStruct v) => new(v.Current, v.Total, v.ReservedTotal);
}

/// <summary>Life, mana and energy shield. Each property reads memory when used, so values are live.</summary>
public sealed class Life : EntityComponent
{
    private static readonly int HealthAt = OffsetOf<LifeOffset>(nameof(LifeOffset.Health));
    private static readonly int ManaAt = OffsetOf<LifeOffset>(nameof(LifeOffset.Mana));
    private static readonly int ShieldAt = OffsetOf<LifeOffset>(nameof(LifeOffset.EnergyShield));

    public Vital Health => Vital.From(Read<VitalStruct>(HealthAt));
    public Vital Mana => Vital.From(Read<VitalStruct>(ManaAt));
    public Vital EnergyShield => Vital.From(Read<VitalStruct>(ShieldAt));
}

/// <summary>Position from the Render component, read live.</summary>
public sealed class Render : EntityComponent
{
    private static readonly int PosAt = OffsetOf<RenderOffsets>(nameof(RenderOffsets.CurrentWorldPosition));
    private static readonly int GroundAt = OffsetOf<RenderOffsets>(nameof(RenderOffsets.TerrainHeight));

    public Vector3 Pos
    {
        get
        {
            var p = Read<GameOffsets.Natives.StdTuple3D<float>>(PosAt);
            return float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z) ? new Vector3(p.X, p.Y, p.Z) : Vector3.Zero;
        }
    }

    public float TerrainHeight => Read<float>(GroundAt);
}

public sealed class Positioned : EntityComponent
{
    private static readonly int ReactionAt = OffsetOf<PositionedOffsets>(nameof(PositionedOffsets.Reaction));

    /// <summary>Raw reaction byte. Reading it as "bit 0x80 set = friendly" is an assumption that has not been checked against PoE2 yet.</summary>
    public byte Reaction => Read<byte>(ReactionAt);

    /// <summary>True when the friendly bit (0x80) is clear.</summary>
    public bool IsHostile => (Reaction & 0x80) == 0;

    /// <summary>Grid cell (X, Y) of the entity.</summary>
    public Vector2 GridPos
    {
        get { var g = Read<long>(PositionedOffsets.GridPositionOffset); return new Vector2((int)g, (int)(g >> 32)); }
    }
}

public sealed class Targetable : EntityComponent
{
    private TargetableOffsets Raw => ReadStruct<TargetableOffsets>();
    public bool IsTargetable => Raw.IsTargetable;
    public bool IsHighlightable => Raw.IsHighlightable;
    public bool IsTargetedByPlayer => Raw.IsTargettedByPlayer;
    public bool HiddenFromPlayer => Raw.HiddenfromPlayer;
}

public sealed class Chest : EntityComponent
{
    private static readonly int OpenedAt = OffsetOf<ChestOffsets>(nameof(ChestOffsets.IsOpened));
    public bool IsOpened => Read<bool>(OpenedAt);
}

/// <summary>Category of a mod array on an item or monster.</summary>
public enum ModCategory
{
    Implicit,
    Explicit,
    Enchant,
    Hellscape,
    Crucible,
}

/// <summary>One mod read from <see cref="Mods"/> or <see cref="ObjectMagicProperties"/>, enriched from <c>Mods.dat</c> (schema v7).</summary>
public sealed record ItemMod(
    string Id,
    string Name,
    int Level,
    ModDomain Domain,
    ModGenerationType GenerationType,
    ModCategory Category,
    IReadOnlyList<int> Values,
    int RawValue0,
    nint ModRowPtr);

/// <summary>Typed metadata read from <c>BaseItemTypes.dat</c> (schema v7).</summary>
public sealed record BaseItemTypeInfo(
    string Id,
    string Name,
    string InheritsFrom,
    int Width,
    int Height,
    int DropLevel,
    int SizeOnGround,
    ModDomain ModDomain,
    uint Hash32,
    bool IsCorrupted);

/// <summary>One active skill entry read from <see cref="Actor"/> via <c>GrantedEffectsPerLevel</c> / <c>GrantedEffects</c> / <c>ActiveSkills</c>.</summary>
public sealed record ActiveSkillInfo(
    nint DetailsAddress,
    uint IdAndEquipmentInfo,
    int UseStage,
    int CastType,
    int TotalUses,
    int TotalCooldownTimeMs,
    string GrantedEffectId,
    string ActiveSkillId,
    string DisplayedName,
    string Description,
    string IconDdsFile,
    bool IsSupport,
    bool IsGem,
    bool IsManuallyCasted,
    int SkillLevel,
    int CostMultiplier,
    int StoredUses,
    int CooldownMs,
    int VaalSouls,
    int VaalStoredUses,
    int CastTimeMs,
    int AttackSpeedMultiplier,
    int SkillId)
{
    /// <summary>Name from the skill's live record, e.g. <c>DoubleSlam</c> for Rolling Slam.</summary>
    public string InternalName { get; init; } = string.Empty;
}

/// <summary>One skill cooldown bucket read from <see cref="Actor"/>.</summary>
public sealed record SkillCooldownInfo(
    int ActiveSkillsDatId,
    uint IdAndEquipmentInfo,
    int MaxUses,
    int TotalCooldownTimeMs,
    int ActiveCooldownCount,
    bool CannotBeUsed,
    IReadOnlyList<SkillRecharge> Recharges);

internal sealed class TimedCache<T> where T : class
{
    private sealed record Entry(long At, T Value);
    private readonly double _ttlMs;
    private volatile Entry? _entry;

    public TimedCache(double ttlMs = 4.0) => _ttlMs = ttlMs;

    public T GetOrAdd(Func<T> factory)
    {
        var existing = _entry;
        if (existing is not null && System.Diagnostics.Stopwatch.GetElapsedTime(existing.At).TotalMilliseconds < _ttlMs)
            return existing.Value;
        var value = factory();
        _entry = new Entry(System.Diagnostics.Stopwatch.GetTimestamp(), value);
        return value;
    }
}

internal static class DatText
{
    public static string ReadValidatedString(MemoryReader memory, nint ptr, int maxChars = 128, bool allowNewlines = false)
    {
        if (ptr == 0) return string.Empty;
        var s = memory.ReadUtf16(ptr, maxChars);
        if (IsValid(s, allowNewlines)) return s;
        s = memory.ReadUtf8(ptr, maxChars);
        return IsValid(s, allowNewlines) ? s : string.Empty;
    }

    public static bool IsValid(string s, bool allowNewlines = false)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (var c in s)
        {
            if (char.IsControl(c) && !(allowNewlines && c is '\n' or '\r' or '\t'))
                return false;
        }
        return true;
    }
}

internal static class ModReader
{
    private const int MaxModsPerCategory = 64;
    private const int MaxValuesPerMod = 16;

    private static readonly int ModsAt = (int)Marshal.OffsetOf<ModsAndObjectMagicProperties>(nameof(ModsAndObjectMagicProperties.Mods));
    private static readonly int ImplicitAt = (int)Marshal.OffsetOf<AllModsType>(nameof(AllModsType.ImplicitMods));
    private static readonly int ExplicitAt = (int)Marshal.OffsetOf<AllModsType>(nameof(AllModsType.ExplicitMods));
    private static readonly int EnchantAt = (int)Marshal.OffsetOf<AllModsType>(nameof(AllModsType.EnchantMods));
    private static readonly int HellscapeAt = (int)Marshal.OffsetOf<AllModsType>(nameof(AllModsType.HellscapeMods));
    private static readonly int CrucibleAt = (int)Marshal.OffsetOf<AllModsType>(nameof(AllModsType.CrucibleMods));

    public static IReadOnlyList<ItemMod> ReadCategory(MemoryReader memory, nint detailsAddress, ModCategory category)
    {
        var rel = category switch
        {
            ModCategory.Implicit => ImplicitAt,
            ModCategory.Explicit => ExplicitAt,
            ModCategory.Enchant => EnchantAt,
            ModCategory.Hellscape => HellscapeAt,
            ModCategory.Crucible => CrucibleAt,
            _ => ExplicitAt,
        };

        var rawMods = memory.ReadStdVector<ModArrayStruct>(detailsAddress + ModsAt + rel, MaxModsPerCategory);
        if (rawMods.Length == 0 || rawMods.Length > MaxModsPerCategory)
            return Array.Empty<ItemMod>();

        var result = new List<ItemMod>(rawMods.Length);
        foreach (var m in rawMods)
        {
            if (m.ModsPtr == 0) continue;
            var dat = memory.Read<ModsDatOffset>(m.ModsPtr);
            var id = DatText.ReadValidatedString(memory, dat.IdPtr, 96);
            var name = DatText.ReadValidatedString(memory, dat.NamePtr, 96);
            if (id.Length == 0 && name.Length == 0) continue;

            var values = ReadValues(memory, m, dat);
            var level = dat.Level is >= 0 and <= 200 ? dat.Level : 0;
            result.Add(new ItemMod(id, name, level, dat.Domain, dat.GenerationType, category, values, m.Value0, m.ModsPtr));
        }

        return result;
    }

    public static IReadOnlyList<ItemMod> ReadAll(MemoryReader memory, nint detailsAddress)
    {
        var list = new List<ItemMod>();
        list.AddRange(ReadCategory(memory, detailsAddress, ModCategory.Implicit));
        list.AddRange(ReadCategory(memory, detailsAddress, ModCategory.Explicit));
        list.AddRange(ReadCategory(memory, detailsAddress, ModCategory.Enchant));
        list.AddRange(ReadCategory(memory, detailsAddress, ModCategory.Hellscape));
        list.AddRange(ReadCategory(memory, detailsAddress, ModCategory.Crucible));
        return list;
    }

    private static IReadOnlyList<int> ReadValues(MemoryReader memory, ModArrayStruct m, ModsDatOffset dat)
    {
        var count = m.Values.TotalElements(sizeof(int));
        if (count is > 0 and <= MaxValuesPerMod && m.Values.First != 0)
        {
            var arr = new int[count];
            for (var i = 0; i < count; i++)
                arr[i] = memory.Read<int>(m.Values.First + i * sizeof(int));
            return arr;
        }
        return new[] { dat.Stat1Value, dat.Stat2Value, dat.Stat3Value, dat.Stat4Value };
    }
}

/// <summary>Monster magic properties (rarity and mods). Monsters carry this; items carry <see cref="Mods"/> instead.</summary>
public sealed class ObjectMagicProperties : EntityComponent
{
    private static readonly int DetailsAt = OffsetOf<ObjectMagicPropertiesOffsets>(nameof(ObjectMagicPropertiesOffsets.Details1));
    private static readonly int RarityAt = OffsetOf<ModsAndObjectMagicProperties>(nameof(ModsAndObjectMagicProperties.Rarity));
    private readonly TimedCache<IReadOnlyList<ItemMod>> _allModsCache = new();

    public Rarity Rarity
    {
        get
        {
            var r = Read<int>(DetailsAt + RarityAt);
            return r is >= 0 and <= 3 ? (Rarity)r : Rarity.Normal;
        }
    }

    public IReadOnlyList<ItemMod> ImplicitMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Implicit);
    public IReadOnlyList<ItemMod> ExplicitMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Explicit);
    public IReadOnlyList<ItemMod> EnchantMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Enchant);
    public IReadOnlyList<ItemMod> HellscapeMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Hellscape);
    public IReadOnlyList<ItemMod> CrucibleMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Crucible);
    public IReadOnlyList<ItemMod> AllMods => _allModsCache.GetOrAdd(() => ModReader.ReadAll(Memory, Address + DetailsAt));
    public IReadOnlyList<ItemMod> GetMods(ModCategory category) => ModReader.ReadCategory(Memory, Address + DetailsAt, category);
}

/// <summary>Item mods (rarity and mod arrays decoded via <c>ModsDatOffset</c>).</summary>
public sealed class Mods : EntityComponent
{
    private static readonly int DetailsAt = OffsetOf<ModsOffsets>(nameof(ModsOffsets.Details0));
    private static readonly int RarityAt = OffsetOf<ModsAndObjectMagicProperties>(nameof(ModsAndObjectMagicProperties.Rarity));
    private readonly TimedCache<IReadOnlyList<ItemMod>> _allModsCache = new();

    public Rarity Rarity
    {
        get
        {
            var r = Read<int>(DetailsAt + RarityAt);
            return r is >= 0 and <= 3 ? (Rarity)r : Rarity.Normal;
        }
    }

    public IReadOnlyList<ItemMod> ImplicitMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Implicit);
    public IReadOnlyList<ItemMod> ExplicitMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Explicit);
    public IReadOnlyList<ItemMod> EnchantMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Enchant);
    public IReadOnlyList<ItemMod> HellscapeMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Hellscape);
    public IReadOnlyList<ItemMod> CrucibleMods => ModReader.ReadCategory(Memory, Address + DetailsAt, ModCategory.Crucible);
    public IReadOnlyList<ItemMod> AllMods => _allModsCache.GetOrAdd(() => ModReader.ReadAll(Memory, Address + DetailsAt));
    public IReadOnlyList<ItemMod> GetMods(ModCategory category) => ModReader.ReadCategory(Memory, Address + DetailsAt, category);
}

/// <summary>Player name, level and total experience.</summary>
public sealed class Player : EntityComponent
{
    private static readonly int NameAt = OffsetOf<PlayerOffsets>(nameof(PlayerOffsets.Name));
    private static readonly int XpAt = OffsetOf<PlayerOffsets>(nameof(PlayerOffsets.Xp));
    private static readonly int LevelAt = OffsetOf<PlayerOffsets>(nameof(PlayerOffsets.Level));

    public string Name => Memory.ReadStdWString(Address + NameAt);
    public uint Experience => Read<uint>(XpAt);
    public int Level => Read<byte>(LevelAt);
}

/// <summary>Item base type: display name and metadata id (dropped items, inventory items).</summary>
public sealed class Base : EntityComponent
{
    public string Name
    {
        get
        {
            var row = Memory.ReadPointer(Address + OffsetOf<BaseOffsets>(nameof(BaseOffsets.DisplayNameRowPtr)));
            if (row == 0) return string.Empty;
            var text = Memory.ReadPointer(row + BaseOffsets.DisplayNameOffset);
            return text == 0 ? string.Empty : Memory.ReadUtf16(text);
        }
    }

    public string MetadataId => BaseItemType?.Id ?? Owner?.Path ?? string.Empty;

    /// <summary>Typed <c>BaseItemTypes.dat</c> (schema v7) row metadata, or null if the row pointer cannot be validated.</summary>
    public BaseItemTypeInfo? BaseItemType
    {
        get
        {
            var nameRow = Memory.ReadPointer(Address + OffsetOf<BaseOffsets>(nameof(BaseOffsets.DisplayNameRowPtr)));
            if (nameRow == 0) return null;
            var rowPtr = Memory.ReadPointer(nameRow + BaseOffsets.BaseItemTypesLinkOffset);
            if (rowPtr == 0) return null;
            var dat = Memory.Read<BaseItemTypesDatOffset>(rowPtr);
            var id = DatText.ReadValidatedString(Memory, dat.IdPtr, 128);
            var name = DatText.ReadValidatedString(Memory, dat.NamePtr, 128);
            // A BaseItemTypes Id is a full metadata path; anything else means the offset has gone stale.
            if (!id.StartsWith("Metadata/", StringComparison.Ordinal)) return null;
            var inherits = DatText.ReadValidatedString(Memory, dat.InheritsFromPtr, 128);
            var w = dat.Width is >= 0 and <= 12 ? dat.Width : 0;
            var h = dat.Height is >= 0 and <= 12 ? dat.Height : 0;
            var dropLevel = dat.DropLevel is >= 0 and <= 200 ? dat.DropLevel : 0;
            var sizeOnGround = dat.SizeOnGround is >= 0 and <= 100 ? dat.SizeOnGround : 0;
            return new BaseItemTypeInfo(id, name, inherits, w, h, dropLevel, sizeOnGround, dat.ModDomain, dat.Hash32, dat.IsCorrupted);
        }
    }

    /// <summary>
    /// Offline RePoE base-item metadata matched by <see cref="MetadataId"/> (or live <see cref="Name"/> fallback).
    /// </summary>
    public RePoEBaseItem? RePoEItem
    {
        get
        {
            var id = MetadataId;
            if (id.Length > 0 && RePoEData.TryGetBaseItem(id, out var byId)) return byId;
            var name = Name;
            if (name.Length > 0 && RePoEData.TryFindBaseItemByName(name, out var byName)) return byName;
            return null;
        }
    }

    /// <summary>Live base-item name, falling back to RePoE metadata when the live string is unavailable.</summary>
    public string DisplayName
    {
        get
        {
            var live = Name;
            return live.Length > 0 ? live : (RePoEItem?.Name ?? string.Empty);
        }
    }
}

/// <summary>Ground/dropped item wrapper component. Points to the inner item entity holding Base/Mods/Stack/RenderItem.</summary>
public sealed class WorldItem : EntityComponent
{
    private static readonly int ItemPtrAt = OffsetOf<WorldItemOffsets>(nameof(WorldItemOffsets.ItemEntityPtr));

    /// <summary>Address of the inner item entity referenced by this world drop, or 0.</summary>
    public nint ItemEntityAddress => Memory.ReadPointer(Address + ItemPtrAt);

    /// <summary>Reads the inner item entity using the given <see cref="GameReader"/>, or null if unavailable.</summary>
    public Entity? ReadItemEntity(GameReader reader)
    {
        var itemAddr = ItemEntityAddress;
        if (itemAddr == 0) return null;
        var view = reader.ReadEntity(itemAddr);
        if (view is null || (view.Path.Length == 0 && view.Components.Count == 0)) return null;
        var snap = new EntitySnapshot(itemAddr, view.Id, view.Path, view.IsValid, Owner.Pos, view.Components, Owner.Snapshot.TerrainHeight);
        return new Entity(snap, Memory);
    }
}

/// <summary>Stackable item count and per-context caps (currency, scrolls, fragments).</summary>
public sealed class Stack : EntityComponent
{
    private static readonly int DataPtrAt = OffsetOf<StackOffsets>(nameof(StackOffsets.StackSizeDataPtr));
    private static readonly int CountAt = OffsetOf<StackOffsets>(nameof(StackOffsets.Count));

    public int Size => Read<int>(CountAt);

    public int MaxStackSize
    {
        get
        {
            var data = Memory.ReadPointer(Address + DataPtrAt);
            return data == 0 ? 0 : Memory.Read<StackSizeDataOffsets>(data).MaxStack;
        }
    }

    public int MaxStackSizeInCurrencyTab
    {
        get
        {
            var data = Memory.ReadPointer(Address + DataPtrAt);
            return data == 0 ? 0 : Memory.Read<StackSizeDataOffsets>(data).MaxStackTab;
        }
    }
}

/// <summary>Flask/item charges.</summary>
public sealed class Charges : EntityComponent
{
    private static readonly int InternalPtrAt = OffsetOf<ChargesOffsets>(nameof(ChargesOffsets.ChargesInternalPtr));
    private static readonly int CurrentAt = OffsetOf<ChargesOffsets>(nameof(ChargesOffsets.current));

    public int NumCharges => Read<int>(CurrentAt);

    public int ChargesPerUse
    {
        get
        {
            var internalPtr = Memory.ReadPointer(Address + InternalPtrAt);
            return internalPtr == 0 ? 0 : Memory.Read<ChargesInternalStruct>(internalPtr).PerUseCharges;
        }
    }
}

/// <summary>Shrine state (used/unused).</summary>
public sealed class Shrine : EntityComponent
{
    private static readonly int IsUsedAt = OffsetOf<ShrineOffsets>(nameof(ShrineOffsets.IsUsed));
    public bool IsAvailable => !Read<bool>(IsUsedAt);
    public bool IsUsed => Read<bool>(IsUsedAt);
}

/// <summary>Item 2D inventory art path (.dds) — useful as a stable unique-item lookup key.</summary>
public sealed class RenderItem : EntityComponent
{
    private static readonly int ResourcePathAt = OffsetOf<RenderItemOffsets>(nameof(RenderItemOffsets.ResourcePathPtr));

    public string ResourcePath
    {
        get
        {
            var ptr = Memory.ReadPointer(Address + ResourcePathAt);
            return ptr == 0 ? string.Empty : Memory.ReadUtf16(ptr, 260);
        }
    }
}

/// <summary>Generic entity state machine (used by encounters, doors, chests, rituals, etc.).</summary>
public sealed class StateMachine : EntityComponent
{
    private static readonly int StatesAt = OffsetOf<StateMachineComponentOffsets>(nameof(StateMachineComponentOffsets.StatesValues));

    public int StateCount
    {
        get
        {
            var vec = Read<StdVector>(StatesAt);
            return (int)Math.Clamp(vec.TotalElements(sizeof(long)), 0, 256);
        }
    }

    public IReadOnlyList<long> RawStates => Memory.ReadStdVector<long>(Address + StatesAt, 256);
}

/// <summary>Actor component: current animation id, active skills/granted effects, cooldowns, and deployed entities (totems, minions, traps).</summary>
public sealed class Actor : EntityComponent
{
    private const int MaxSkills = 256;
    private const int MaxCooldowns = 256;
    private const int MaxRecharges = 32;

    private static readonly int AnimAt = OffsetOf<ActorOffset>(nameof(ActorOffset.AnimationId));
    private static readonly int SkillsAt = OffsetOf<ActorOffset>(nameof(ActorOffset.ActiveSkillsPtr));
    private static readonly int CooldownsAt = OffsetOf<ActorOffset>(nameof(ActorOffset.CooldownsPtr));
    private static readonly int DeployedAt = OffsetOf<ActorOffset>(nameof(ActorOffset.DeployedEntityArray));

    private readonly TimedCache<IReadOnlyList<ActiveSkillInfo>> _skillsCache = new();
    private readonly TimedCache<IReadOnlyList<SkillCooldownInfo>> _cooldownsCache = new();

    public int AnimationId => Read<int>(AnimAt);

    public int ActiveSkillCount
    {
        get
        {
            var vec = Read<StdVector>(SkillsAt);
            return (int)Math.Clamp(vec.TotalElements(Marshal.SizeOf<ActiveSkillStructure>()), 0, MaxSkills);
        }
    }

    public int CooldownCount
    {
        get
        {
            var vec = Read<StdVector>(CooldownsAt);
            return (int)Math.Clamp(vec.TotalElements(Marshal.SizeOf<ActiveSkillCooldown>()), 0, MaxCooldowns);
        }
    }

    public IReadOnlyList<DeployedEntityStructure> DeployedEntities =>
        Memory.ReadStdVector<DeployedEntityStructure>(Address + DeployedAt, MaxSkills);

    /// <summary>
    /// Active skills read from <c>Actor.ActiveSkillsPtr</c>, enriched via <c>GrantedEffectsPerLevelDatOffset</c>,
    /// <c>GrantedEffectsDatOffset</c>, and <c>ActiveSkillsDatOffset</c>.
    /// </summary>
    public IReadOnlyList<ActiveSkillInfo> ActiveSkills => _skillsCache.GetOrAdd(ReadActiveSkills);

    private IReadOnlyList<ActiveSkillInfo> ReadActiveSkills()
    {
        var entries = Memory.ReadStdVector<ActiveSkillStructure>(Address + SkillsAt, MaxSkills);
        if (entries.Length == 0 || entries.Length > MaxSkills)
            return Array.Empty<ActiveSkillInfo>();

        var result = new List<ActiveSkillInfo>(entries.Length);
        foreach (var entry in entries)
        {
            if (entry.ActiveSkillPtr == 0) continue;
            var details = Memory.Read<ActiveSkillDetails>(entry.ActiveSkillPtr);

            // The record at +0x48 gives the internal name and id; the row at +0x58 gives level and .dat data.
            var internalName = string.Empty;
            var skillId = 0;
            var record = details.GrantedEffectsPerLevelDatRow;
            if (record != 0)
            {
                internalName = DatText.ReadValidatedString(Memory, Memory.ReadPointer(record), 96);
                if (internalName.Length > 0) skillId = Memory.Read<ushort>(record + 0x08);
            }

            var dat = ReadLevelRow(details.PerLevelRowPtr);
            var grantedEffectId = dat?.GrantedEffectId ?? internalName;
            var activeSkillId = dat is { ActiveSkillId.Length: > 0 } ? dat.ActiveSkillId : internalName;
            var displayedName = dat is { DisplayedName.Length: > 0 } ? dat.DisplayedName : internalName;
            var description = dat?.Description ?? string.Empty;
            var iconDdsFile = dat?.IconDdsFile ?? string.Empty;
            var isSupport = dat?.IsSupport ?? false;
            var isGem = dat?.IsGem ?? false;
            var isManuallyCasted = dat?.IsManuallyCasted ?? false;
            var skillLevel = dat?.Level ?? 0; // 0 = the level row could not be read
            var costMultiplier = dat?.CostMultiplier ?? 0;
            var vaalSouls = dat?.VaalSouls ?? 0;
            var vaalStoredUses = dat?.VaalStoredUses ?? 0;
            var castTimeMs = dat?.CastTimeMs ?? 0;
            var attackSpeedMult = dat?.AttackSpeedMultiplier ?? 0;
            // Uses and cooldown come from the live details, not the .dat row.
            var storedUses = details.TotalUses is >= 0 and <= 1000 ? details.TotalUses : 0;
            var cooldownMs = details.TotalCooldownTimeInMs is >= 0 and <= 600000 ? details.TotalCooldownTimeInMs : 0;

            result.Add(new ActiveSkillInfo(
                entry.ActiveSkillPtr,
                details.UnknownIdAndEquipmentInfo,
                details.UseStage,
                details.CastType,
                details.TotalUses,
                details.TotalCooldownTimeInMs,
                grantedEffectId,
                activeSkillId,
                displayedName,
                description,
                iconDdsFile,
                isSupport,
                isGem,
                isManuallyCasted,
                skillLevel,
                costMultiplier,
                storedUses,
                cooldownMs,
                vaalSouls,
                vaalStoredUses,
                castTimeMs,
                attackSpeedMult,
                skillId)
            { InternalName = internalName });
        }

        return result;
    }

    private sealed record LevelRowData(
        int Level, int CostMultiplier, int VaalSouls, int VaalStoredUses, int AttackSpeedMultiplier,
        string GrantedEffectId, bool IsSupport, int CastTimeMs,
        string ActiveSkillId, string DisplayedName, string Description, string IconDdsFile, bool IsGem, bool IsManuallyCasted);

    // .dat rows do not change while the game runs, so each one is only decoded once.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, LevelRowData> _levelRows = new();

    /// <summary>Decodes a GrantedEffectsPerLevel row; null when it does not look like one.</summary>
    private LevelRowData? ReadLevelRow(nint row)
    {
        if (row == 0) return null;
        if (_levelRows.TryGetValue(row, out var cached)) return cached;

        var level = Memory.Read<GrantedEffectsPerLevelDatOffset>(row);
        if (level.Level is < 1 or > 100 || level.GrantedEffectDatPtr == 0) return null;
        var effect = Memory.Read<GrantedEffectsDatOffset>(level.GrantedEffectDatPtr);
        var effectId = DatText.ReadValidatedString(Memory, effect.Name, 96);
        if (effectId.Length == 0) return null;

        TryReadActiveSkillDat(effect.ActiveSkillRowPtr, out var activeId, out var displayedName, out var description,
            out var icon, out var isGem, out var isManuallyCasted);

        return _levelRows[row] = new LevelRowData(
            level.Level,
            level.CostMultiplier is >= 0 and <= 10000 ? level.CostMultiplier : 0,
            level.VaalSouls is >= 0 and <= 10000 ? level.VaalSouls : 0,
            level.VaalStoredUses is >= 0 and <= 100 ? level.VaalStoredUses : 0,
            level.AttackSpeedMultiplier,
            effectId,
            effect.IsSupport,
            effect.CastTime is >= 0 and <= 60000 ? effect.CastTime : 0,
            activeId, displayedName, description, icon, isGem, isManuallyCasted);
    }

    /// <summary>Skill cooldown buckets read from <c>Actor.CooldownsPtr</c>.</summary>
    public IReadOnlyList<SkillCooldownInfo> Cooldowns => _cooldownsCache.GetOrAdd(ReadCooldowns);

    private IReadOnlyList<SkillCooldownInfo> ReadCooldowns()
    {
        var raw = Memory.ReadStdVector<ActiveSkillCooldown>(Address + CooldownsAt, MaxCooldowns);
        if (raw.Length == 0 || raw.Length > MaxCooldowns)
            return Array.Empty<SkillCooldownInfo>();

        var result = new List<SkillCooldownInfo>(raw.Length);
        foreach (var cd in raw)
        {
            var rechargeCount = (int)Math.Clamp(cd.CooldownsList.TotalElements(Marshal.SizeOf<SkillRecharge>()), 0, MaxRecharges);
            var recharges = rechargeCount > 0 && cd.CooldownsList.First != 0
                ? ReadRecharges(cd.CooldownsList.First, rechargeCount)
                : Array.Empty<SkillRecharge>();

            result.Add(new SkillCooldownInfo(
                cd.ActiveSkillsDatId,
                cd.UnknownIdAndEquipmentInf0,
                cd.MaxUses,
                cd.TotalCooldownTimeInMs,
                cd.TotalActiveCooldowns(),
                cd.CannotBeUsed(),
                recharges));
        }

        return result;
    }

    /// <summary>The cooldown bucket for a skill, matched on the id-and-equipment value that both carry.
    /// Null when the skill has no bucket.</summary>
    public SkillCooldownInfo? GetCooldown(ActiveSkillInfo skill) =>
        Cooldowns.FirstOrDefault(c => c.IdAndEquipmentInfo == skill.IdAndEquipmentInfo);

    /// <summary>Lookup by the cooldown's own ActiveSkills.dat id. This is not <see cref="ActiveSkillInfo.SkillId"/>.</summary>
    public SkillCooldownInfo? GetCooldown(int activeSkillsDatId) =>
        Cooldowns.FirstOrDefault(c => c.ActiveSkillsDatId == activeSkillsDatId);

    public ActiveSkillInfo? GetSkill(string skillIdOrName) =>
        ActiveSkills.FirstOrDefault(s =>
            s.ActiveSkillId.Equals(skillIdOrName, StringComparison.OrdinalIgnoreCase) ||
            s.GrantedEffectId.Equals(skillIdOrName, StringComparison.OrdinalIgnoreCase) ||
            s.DisplayedName.Equals(skillIdOrName, StringComparison.OrdinalIgnoreCase) ||
            s.InternalName.Equals(skillIdOrName, StringComparison.OrdinalIgnoreCase));

    private bool TryReadActiveSkillDat(nint ptr, out string id, out string displayedName, out string description,
        out string iconDdsFile, out bool isGem, out bool isManuallyCasted)
    {
        id = displayedName = description = iconDdsFile = string.Empty;
        isGem = isManuallyCasted = false;
        if (ptr == 0) return false;

        var dat = Memory.Read<ActiveSkillsDatOffset>(ptr);
        var candId = DatText.ReadValidatedString(Memory, dat.IdPtr, 96);
        var candName = DatText.ReadValidatedString(Memory, dat.DisplayedNamePtr, 96);
        if (candId.Length == 0 && candName.Length == 0) return false;

        id = candId;
        displayedName = candName;
        description = DatText.ReadValidatedString(Memory, dat.DescriptionPtr, 256, allowNewlines: true);
        iconDdsFile = DatText.ReadValidatedString(Memory, dat.IconDdsFilePtr, 260);
        isGem = dat.IsGem;
        isManuallyCasted = dat.IsManuallyCasted;
        return true;
    }

    private IReadOnlyList<SkillRecharge> ReadRecharges(nint firstPtr, int count)
    {
        var stride = Marshal.SizeOf<SkillRecharge>();
        var list = new SkillRecharge[count];
        for (var i = 0; i < count; i++)
            list[i] = Memory.Read<SkillRecharge>(firstPtr + i * stride);
        return list;
    }
}

/// <summary>Transitionable object state (levers, doors, gates, breach/delirium props).</summary>
public sealed class Transitionable : EntityComponent
{
    private static readonly int StateAt = OffsetOf<TransitionableOffsets>(nameof(TransitionableOffsets.CurrentStateEnum));
    public short Flag1 => Read<short>(StateAt);
}

/// <summary>The icon the game has for this entity on its maps.</summary>
public sealed class MinimapIcon : EntityComponent
{
    private static readonly int RowAt = OffsetOf<MinimapIconOffsets>(nameof(MinimapIconOffsets.IconRowPtr));

    /// <summary>Id from MinimapIcons.dat, e.g. "Waypoint"; empty if it cannot be read.</summary>
    public string IconName
    {
        get
        {
            var row = Memory.ReadPointer(Address + RowAt);
            var name = row == 0 ? 0 : Memory.ReadPointer(row);
            return name == 0 ? string.Empty : Memory.ReadUtf16(name, 128);
        }
    }
}

/// <summary>Triggerable blockage (closed/open doors, boss gates).</summary>
public sealed class TriggerableBlockage : EntityComponent
{
    private static readonly int BlockedAt = OffsetOf<TriggerableBlockageOffsets>(nameof(TriggerableBlockageOffsets.IsBlocked));
    public bool IsClosed => Read<bool>(BlockedAt);
}

/// <summary>Essence monolith component.</summary>
public sealed class Monolith : EntityComponent
{
    private static readonly int EssencesAt = OffsetOf<MonolithOffsets>(nameof(MonolithOffsets.Essences));

    public int EssenceCount
    {
        get
        {
            var vec = Read<StdVector>(EssencesAt);
            return (int)Math.Clamp(vec.TotalElements(Marshal.SizeOf<EssenceReference>()), 0, 32);
        }
    }

    public IReadOnlyList<string> EssenceNames
    {
        get
        {
            var refs = Memory.ReadStdVector<EssenceReference>(Address + EssencesAt, 32);
            if (refs.Length == 0) return Array.Empty<string>();
            var names = new List<string>(refs.Length);
            foreach (var r in refs)
            {
                if (r.Row == 0) continue;
                var baseRow = Memory.ReadPointer(r.Row);
                if (baseRow == 0) continue;
                var textPtr = Memory.ReadPointer(baseRow + EssenceReference.BaseItemNameOffset);
                var name = textPtr == 0 ? string.Empty : Memory.ReadUtf16(textPtr, 128);
                if (name.Length > 0) names.Add(name);
            }
            return names;
        }
    }
}
