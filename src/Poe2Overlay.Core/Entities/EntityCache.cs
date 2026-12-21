using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Entities;

/// <summary>Keeps one <see cref="Entity"/> object per live entity across list refreshes.</summary>
internal sealed class EntityCache
{
    private readonly MemoryReader _memory;
    private Dictionary<(uint Id, nint Address, string Path), Entity> _entities = new();

    public EntityCache(MemoryReader memory) => _memory = memory;

    public IReadOnlyList<Entity> Apply(IReadOnlyList<EntitySnapshot> snapshots)
    {
        var next = new Dictionary<(uint, nint, string), Entity>(snapshots.Count);
        var list = new List<Entity>(snapshots.Count);
        foreach (var s in snapshots)
        {
            var key = (s.Id, s.Address, s.Path);
            if (next.ContainsKey(key)) continue;
            if (_entities.TryGetValue(key, out var entity)) entity.Refresh(s);
            else entity = new Entity(s, _memory);
            next[key] = entity;
            list.Add(entity);
        }
        _entities = next;
        return list;
    }

    public void Clear() => _entities.Clear();
}
