using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using ExileCore2.PoEMemory.Components;
using ExileCore2.Shared.Enums;
using Poe2Overlay.Core.Game;
using CoreEntity = Poe2Overlay.Core.Entities.Entity;

namespace ExileCore2.PoEMemory.MemoryObjects;

/// <summary>
/// The area's static data read from WorldAreas.dat when available; empty/false when the offset could not be validated.
/// </summary>
public sealed class WorldArea
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string RawName { get; init; } = "";
    public int Act { get; init; }
    public int AreaLevel { get; init; }
    public int MaxLevel { get; init; }
    public bool IsTown { get; init; }
    public bool IsMapArea { get; init; }
    public bool HasWaypoint { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public bool IsKnown => Id.Length > 0;
    public bool IsHideout => Id.StartsWith("Hideout", StringComparison.Ordinal);
}

/// <summary>The current area as given to <c>AreaChange(AreaInstance)</c>. A snapshot taken at the moment of the area change.</summary>
public sealed class AreaInstance
{
    private static readonly WorldArea UnknownArea = new();

    internal AreaInstance(AreaSummary? summary, int areaChangeCount, WorldAreaInfo? worldArea = null)
    {
        Address = summary?.AreaInstance ?? 0;
        RealLevel = summary?.Level ?? 0;
        AreaHash = summary?.Hash ?? 0;
        AreaChangeCount = areaChangeCount;
        Area = worldArea is null
            ? UnknownArea
            : new WorldArea
            {
                Id = worldArea.Id,
                Name = worldArea.Name,
                RawName = worldArea.Name,
                Act = worldArea.Act,
                AreaLevel = worldArea.AreaLevel,
                MaxLevel = worldArea.MaxLevel,
                IsTown = worldArea.IsTown,
                IsMapArea = worldArea.IsMapArea,
                HasWaypoint = worldArea.HasWaypoint,
                Tags = worldArea.Tags ?? Array.Empty<string>(),
            };
    }

    public nint Address { get; }
    public int RealLevel { get; }
    public int CurrentAreaLevel => RealLevel;
    public uint AreaHash { get; }
    public uint Hash => AreaHash;
    public int AreaChangeCount { get; }

    /// <summary>False when the area could not be read at the time (for example while loading).</summary>
    public bool IsValid => Address != 0;

    public WorldArea Area { get; }

    public bool IsTown => Area.IsTown;
    public bool IsHideout => Area.IsHideout;

    /// <summary>True in a town or a hideout, as in ExileCore2.</summary>
    public bool IsPeaceful => IsTown || IsHideout;
}

/// <summary>
/// ExileCore2-shaped wrapper around a Poe2Overlay entity. One wrapper per entity for as long as the entity lives, so reference
/// comparison works as in ExileCore2. Typed components are available via <see cref="GetComponent{T}"/>; <see cref="Core"/>
/// gives direct access to the underlying Poe2Overlay entity.
/// </summary>
public sealed class Entity
{
    private static readonly ConditionalWeakTable<CoreEntity, Entity> Wrappers = new();
    private readonly ConcurrentDictionary<Type, EntityComponent?> _components = new();

    private int _componentsVersion;

    private Entity(CoreEntity core) => Core = core;

    internal static Entity From(CoreEntity core) => Wrappers.GetValue(core, static c => new Entity(c));

    /// <summary>The underlying Poe2Overlay entity.</summary>
    public CoreEntity Core { get; }

    public nint Address => Core.Address;
    public uint Id => Core.Id;
    public string Path => Core.Path;
    public string Metadata => Core.Metadata;
    public bool IsValid => Core.IsValid;
    public bool IsAlive => Core.IsAlive;
    public bool IsDead => !Core.IsAlive;
    public bool IsHostile => Core.IsHostile;
    public bool IsTargetable => Core.IsTargetable;
    public EntityType Type => EntityTypeMap.From(Core.Kind);
    public MonsterRarity Rarity => MonsterRarityMap.From(Core.Rarity);
    public Vector3 PosNum => Core.PosNum;
    public Vector3 BoundsCenterPosNum => Core.PosNum;
    public Vector2 GridPosNum => Core.GridPosNum;

    // ExileCore2's names (the Num ones above are from ExileCore for PoE1).
    public Vector3 Pos => Core.PosNum;
    public Vector3 BoundsCenterPos => Core.PosNum;
    public Vector2 GridPos => Core.GridPosNum;

    public bool HasComponent<T>() where T : EntityComponent, new() => GetComponent<T>() is not null;

    public T? GetComponent<T>() where T : EntityComponent, new()
    {
        var version = Core.ComponentsVersion;
        if (version != _componentsVersion)
        {
            _components.Clear();
            _componentsVersion = version;
        }

        var found = _components.GetOrAdd(typeof(T), _ =>
        {
            var component = new T();
            return component.Bind(Core) ? component : null;
        });
        return found as T;
    }

    public bool TryGetComponent<T>(out T component) where T : EntityComponent, new()
    {
        component = GetComponent<T>()!;
        return component is not null;
    }

    public float DistanceTo(Entity other) => Core.DistanceTo(other.Core);

    public override string ToString() => Core.ToString();
}

/// <summary>ExileCore2-shaped wrapper around one item inside a player inventory or flask slot.</summary>
public sealed class InventoryItem
{
    internal InventoryItem(InventoryItemInfo core) => Core = core;

    public InventoryItemInfo Core { get; }
    public nint Address => Core.Address;
    public nint ItemEntityAddress => Core.ItemEntityAddress;
    public int InventPosX => Core.SlotX;
    public int InventPosY => Core.SlotY;
    public int ItemWidth => Core.Width;
    public int ItemHeight => Core.Height;
    public string Path => Core.Path;
    public string DisplayName => Core.DisplayName;
    public int StackSize => Core.StackSize;
    public int Charges => Core.Charges;
    public int ChargesPerUse => Core.ChargesPerUse;
    public RePoEBaseItem? RePoE => Core.RePoE;
}

/// <summary>ExileCore2-shaped wrapper around a player inventory container.</summary>
public sealed class Inventory
{
    private IReadOnlyList<InventoryItem>? _items;

    internal Inventory(InventoryInfo core) => Core = core;

    public InventoryInfo Core { get; }
    public int InventoryId => Core.InventoryId;
    public nint Address => Core.Address;
    public int Columns => Core.Columns;
    public int Rows => Core.Rows;
    public int W => Core.Columns;
    public int H => Core.Rows;
    public int ServerRequestCounter => Core.ServerRequestCounter;
    public IReadOnlyList<InventoryItem> InventorySlotItems =>
        _items ??= Core.Items.Select(static i => new InventoryItem(i)).ToList();
    public IReadOnlyList<InventoryItem> Items => InventorySlotItems;
}

/// <summary>ExileCore2-shaped wrapper around <see cref="ServerDataSnapshot"/>.</summary>
public sealed class ServerData
{
    private IReadOnlyList<Inventory>? _inventories;

    internal ServerData(ServerDataSnapshot core) => Core = core;

    public ServerDataSnapshot Core { get; }
    public nint Address => Core.Address;
    public nint PlayerServerDataAddress => Core.PlayerServerDataAddress;
    public IReadOnlyList<Inventory> PlayerInventories =>
        _inventories ??= Core.Inventories.Select(static inv => new Inventory(inv)).ToList();

    public Inventory? GetInventory(int inventoryId)
    {
        foreach (var inv in PlayerInventories)
            if (inv.InventoryId == inventoryId) return inv;
        return null;
    }

    public Inventory? GetInventory(InventoryId id) => GetInventory((int)id);
}
