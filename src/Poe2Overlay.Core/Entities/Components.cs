using System.Numerics;
using System.Runtime.InteropServices;
using GameOffsets.Natives;
using GameOffsets.Objects.Components;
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

/// <summary>Monster magic properties (rarity). Monsters carry this; items carry <see cref="Mods"/> instead.</summary>
public sealed class ObjectMagicProperties : EntityComponent
{
    private static readonly int DetailsAt = OffsetOf<ObjectMagicPropertiesOffsets>(nameof(ObjectMagicPropertiesOffsets.Details1));
    private static readonly int RarityAt = OffsetOf<ModsAndObjectMagicProperties>(nameof(ModsAndObjectMagicProperties.Rarity));

    public Rarity Rarity
    {
        get
        {
            var r = Read<int>(DetailsAt + RarityAt);
            return r is >= 0 and <= 3 ? (Rarity)r : Rarity.Normal;
        }
    }
}

/// <summary>Item mods (rarity for now; the mod arrays need Mods.dat names before they are useful).</summary>
public sealed class Mods : EntityComponent
{
    private static readonly int DetailsAt = OffsetOf<ModsOffsets>(nameof(ModsOffsets.Details0));
    private static readonly int RarityAt = OffsetOf<ModsAndObjectMagicProperties>(nameof(ModsAndObjectMagicProperties.Rarity));

    public Rarity Rarity
    {
        get
        {
            var r = Read<int>(DetailsAt + RarityAt);
            return r is >= 0 and <= 3 ? (Rarity)r : Rarity.Normal;
        }
    }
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

    public string MetadataId
    {
        get
        {
            var row = Memory.ReadPointer(Address + OffsetOf<BaseOffsets>(nameof(BaseOffsets.BaseItemTypesRowPtr)));
            if (row == 0) return string.Empty;
            var text = Memory.ReadPointer(row);
            if (text == 0) return string.Empty;
            // Encoding of this id has not been verified: try UTF-16 first, then UTF-8.
            var id = Memory.ReadUtf16(text);
            return id.Length > 0 ? id : Memory.ReadUtf8(text);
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
            if (Owner?.Path is { Length: > 0 } path && RePoEData.TryGetBaseItem(path, out var byPath)) return byPath;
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

/// <summary>Actor component: current animation id, skill/cooldown counts, and deployed entities (totems, minions, traps).</summary>
public sealed class Actor : EntityComponent
{
    private static readonly int AnimAt = OffsetOf<ActorOffset>(nameof(ActorOffset.AnimationId));
    private static readonly int SkillsAt = OffsetOf<ActorOffset>(nameof(ActorOffset.ActiveSkillsPtr));
    private static readonly int CooldownsAt = OffsetOf<ActorOffset>(nameof(ActorOffset.CooldownsPtr));
    private static readonly int DeployedAt = OffsetOf<ActorOffset>(nameof(ActorOffset.DeployedEntityArray));

    public int AnimationId => Read<int>(AnimAt);

    public int ActiveSkillCount
    {
        get
        {
            var vec = Read<StdVector>(SkillsAt);
            return (int)Math.Clamp(vec.TotalElements(Marshal.SizeOf<ActiveSkillStructure>()), 0, 256);
        }
    }

    public int CooldownCount
    {
        get
        {
            var vec = Read<StdVector>(CooldownsAt);
            return (int)Math.Clamp(vec.TotalElements(Marshal.SizeOf<ActiveSkillCooldown>()), 0, 256);
        }
    }

    public IReadOnlyList<DeployedEntityStructure> DeployedEntities =>
        Memory.ReadStdVector<DeployedEntityStructure>(Address + DeployedAt, 256);
}

/// <summary>Transitionable object state (levers, doors, gates, breach/delirium props).</summary>
public sealed class Transitionable : EntityComponent
{
    private static readonly int StateAt = OffsetOf<TransitionableOffsets>(nameof(TransitionableOffsets.CurrentStateEnum));
    public short Flag1 => Read<short>(StateAt);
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
