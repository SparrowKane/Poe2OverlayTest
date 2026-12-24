using System.Collections.Concurrent;
using System.Numerics;
using Poe2Overlay.Core.Entities.Components;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Entities;

/// <summary>Rough classification of an entity. Derived from the metadata path and component set, so treat it as a heuristic.</summary>
public enum EntityKind { Other, Player, Monster, Npc, WorldItem, Chest, Terrain, Portal, Shrine, AreaTransition }

/// <summary>Monster/item rarity (same numbering as ExileCore's MonsterRarity).</summary>
public enum Rarity { Normal = 0, Magic = 1, Rare = 2, Unique = 3 }

/// <summary>
/// ExileCore-style entity: identity from an <see cref="EntitySnapshot"/> plus typed, lazily created components
/// (<c>entity.GetComponent&lt;Life&gt;()</c>). Identity never changes; components read game memory when you
/// ask them for a value, and fail soft (zero / empty) if the game has freed the entity in the meantime. As in
/// ExileCore, the same object is kept for as long as the entity stays in the list (see <see cref="EntityCache"/>), so
/// plugins may hold on to it until EntityRemoved or an area change. Reading is safe from any thread, but prefer Tick over Render for anything that is not trivial.
/// </summary>
public sealed class Entity
{
    private readonly MemoryReader _memory;
    private readonly ConcurrentDictionary<Type, EntityComponent?> _components = new();
    private volatile EntitySnapshot _snapshot;

    public Entity(EntitySnapshot snapshot, MemoryReader memory)
    {
        _snapshot = snapshot;
        _memory = memory;
        Kind = Classify(snapshot);
    }

    public EntitySnapshot Snapshot => _snapshot;

    internal void Refresh(EntitySnapshot snapshot)
    {
        var old = _snapshot.Components;
        var same = old.Count == snapshot.Components.Count &&
                   old.All(c => snapshot.Components.TryGetValue(c.Key, out var a) && a == c.Value);
        _snapshot = snapshot;
        if (same) return;
        _components.Clear();
        Interlocked.Increment(ref _componentsVersion);
    }

    private int _componentsVersion;

    /// <summary>Goes up when the entity's components change, so that wrappers caching them know to look again.</summary>
    public int ComponentsVersion => Volatile.Read(ref _componentsVersion);
    public nint Address => Snapshot.Address;
    public uint Id => Snapshot.Id;
    public string Path => Snapshot.Path;
    public bool IsValid => Snapshot.IsValid;
    public EntityKind Kind { get; }

    /// <summary>World position from the Render component (Z is health-bar height); null when the entity has none.</summary>
    public Vector3? Pos => GetComponent<Render>() is { } render && render.Pos is var live && live != Vector3.Zero
        ? live   // read now, so labels follow moving entities
        : Snapshot.Position;
    public Vector3? GroundPos => Pos is { } p
        ? new Vector3(p.X, p.Y, GetComponent<Render>()?.TerrainHeight ?? Snapshot.TerrainHeight)
        : null;

    // ExileCore names for the same things, to reduce edits when porting.
    public string Metadata => Path;
    public Vector3 PosNum => Pos ?? Vector3.Zero;
    public Vector2 GridPosNum => GetComponent<Positioned>()?.GridPos ?? Vector2.Zero;

    public bool HasComponent<T>() where T : EntityComponent, new() => Snapshot.Has(EntityComponent.NameOf<T>());

    /// <summary>The component of that type, or null if this entity does not have it. Instances are cached per entity.</summary>
    public T? GetComponent<T>() where T : EntityComponent, new()
    {
        var found = _components.GetOrAdd(typeof(T), _ =>
        {
            if (!Snapshot.TryGetComponent(EntityComponent.NameOf<T>(), out var address) || address == 0) return null;
            var component = new T();
            component.Init(this, address, _memory);
            return component;
        });
        return found as T;
    }

    public bool TryGetComponent<T>(out T component) where T : EntityComponent, new()
    {
        component = GetComponent<T>()!;
        return component is not null;
    }

    /// <summary>Straight-line distance on the ground plane (X/Y) to another entity; <see cref="float.MaxValue"/> if either has no position.</summary>
    public float DistanceTo(Entity other) => DistanceTo(other.Pos);

    public float DistanceTo(Vector3? position)
    {
        if (Pos is not { } a || position is not { } b) return float.MaxValue;
        return Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y));
    }

    // Convenience members that mirror ExileCore's Entity.
    public Rarity Rarity => GetComponent<ObjectMagicProperties>()?.Rarity ?? GetComponent<Mods>()?.Rarity ?? Rarity.Normal;
    public bool IsAlive => GetComponent<Life>() is { } life ? life.Health.Current > 0 : true;
    public bool IsHostile => Kind == EntityKind.Monster && GetComponent<Positioned>()?.IsHostile == true;
    /// <summary>On the <see cref="KnownFriendlies"/> list. False does not mean hostile.</summary>
    public bool IsKnownFriendly => KnownFriendlies.Contains(Path);
    public bool IsTargetable => GetComponent<Targetable>()?.IsTargetable ?? false;

    public override string ToString() => $"{Path} (0x{Address:X}, id {Id})";

    private static EntityKind Classify(EntitySnapshot s)
    {
        var p = s.Path;
        if (p.StartsWith("Metadata/Characters/", StringComparison.Ordinal)) return EntityKind.Player;
        if (p.StartsWith("Metadata/Monsters/", StringComparison.Ordinal)) return EntityKind.Monster;
        if (p.StartsWith("Metadata/NPC/", StringComparison.Ordinal)) return EntityKind.Npc;
        if (p.StartsWith("Metadata/MiscellaneousObjects/WorldItem", StringComparison.Ordinal)) return EntityKind.WorldItem;
        if (s.Has("WorldItem")) return EntityKind.WorldItem;
        if (s.Has("Shrine")) return EntityKind.Shrine;
        if (p.StartsWith("Metadata/MiscellaneousObjects/MultiplexPortal", StringComparison.Ordinal)
            || p.StartsWith("Metadata/MiscellaneousObjects/Portal", StringComparison.Ordinal)
            || s.Has("Portal")) return EntityKind.Portal;
        if (p.StartsWith("Metadata/MiscellaneousObjects/AreaTransition", StringComparison.Ordinal)
            || s.Has("AreaTransition")) return EntityKind.AreaTransition;
        if (s.Has("Chest")) return EntityKind.Chest;
        if (p.StartsWith("Metadata/Terrain/", StringComparison.Ordinal)) return EntityKind.Terrain;
        return EntityKind.Other;
    }
}
