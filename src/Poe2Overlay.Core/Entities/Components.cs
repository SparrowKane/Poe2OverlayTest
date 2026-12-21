using System.Numerics;
using System.Runtime.InteropServices;
using GameOffsets.Objects.Components;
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
}
