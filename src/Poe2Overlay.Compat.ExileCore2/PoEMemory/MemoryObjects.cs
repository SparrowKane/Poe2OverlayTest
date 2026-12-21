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
    public bool IsTown { get; init; }
    public bool HasWaypoint { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public bool IsKnown => Id.Length > 0;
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
                IsTown = worldArea.IsTown,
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

    /// <summary>True when the area's WorldAreas.dat entry marks it as a town.</summary>
    public bool IsPeaceful => Area.IsTown;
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

    public bool HasComponent<T>() where T : EntityComponent, new() => GetComponent<T>() is not null;

    public T? GetComponent<T>() where T : EntityComponent, new()
    {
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
