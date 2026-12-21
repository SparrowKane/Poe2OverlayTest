using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Entities;

/// <summary>
/// Life/mana of one entity. A mana value of -1 means no mana component was found.
/// InUse is true when the slot looks live (as opposed to an empty pooled slot).
/// Experience is the character's total experience (0 when the offset is not set).
/// </summary>
public sealed record EntityInfo(
    nint Address, int LifeCurrent, int LifeMax, int ManaCurrent, int ManaMax, bool InUse,
    int EsCurrent = 0, int EsMax = 0, string Name = "", int Level = 0, uint Experience = 0);

/// <summary>
/// DEBUG TOOL (heap scan). The objects it finds are Life components (not entities); the entity is the pointer at
/// component +0x08. Normal code should use GameReader instead. Finds game objects by their type tag (module base + TagRva) and validates them by checking that the
/// life component has the right tag and points back at the object. Read-only.
/// </summary>
public sealed class EntityScanner
{
    private readonly GameProcess _game;
    private readonly MemoryReader _mem;

    private readonly ulong _entityTag, _lifeTag, _manaTag;
    private readonly int _lifeAt, _manaAt, _lifeOwner, _lifeMax, _lifeCur, _manaMax, _manaCur, _inUsePtr, _freeMarker;

    public EntityScanner(GameProcess game, MemoryReader mem, OffsetStore off)
    {
        _game = game;
        _mem = mem;

        _entityTag = Tag(off, "Legacy_LifeObject");
        _lifeTag = Tag(off, "Legacy_Health");
        _manaTag = Tag(off, "Legacy_Mana");

        _lifeAt = off.Offset("Legacy_LifeObject", "LifeComponent");
        _manaAt = off.Offset("Legacy_LifeObject", "ManaComponent");
        _inUsePtr = off.Offset("Legacy_LifeObject", "InUsePtr");
        _freeMarker = off.Offset("Legacy_LifeObject", "FreeMarkerPtr");

        _lifeOwner = off.Offset("Legacy_Health", "OwnerPtr");
        _lifeMax = off.Offset("Legacy_Health", "Max");
        _lifeCur = off.Offset("Legacy_Health", "Current");
        _manaMax = off.Offset("Legacy_Mana", "Max");
        _manaCur = off.Offset("Legacy_Mana", "Current");
    }

    private ulong Tag(OffsetStore off, string structName) =>
        (ulong)((long)_game.BaseAddress + off.Value(structName, "TagRva"));

    /// <summary>Reads one entity at a known address. Returns null if it is no longer a valid entity.</summary>
    public EntityInfo? Read(nint address)
    {
        if ((ulong)(long)_mem.ReadPointer(address) != _entityTag) return null;

        var life = address + _lifeAt;
        if ((ulong)(long)_mem.ReadPointer(life) != _lifeTag) return null;
        if (_mem.ReadPointer(life + _lifeOwner) != address) return null;

        var lifeMax = _mem.Read<int>(life + _lifeMax);
        var lifeCur = _mem.Read<int>(life + _lifeCur);

        int manaMax = -1, manaCur = -1;
        var mana = address + _manaAt;
        if ((ulong)(long)_mem.ReadPointer(mana) == _manaTag)
        {
            manaMax = _mem.Read<int>(mana + _manaMax);
            manaCur = _mem.Read<int>(mana + _manaCur);
        }

        var inUse = _mem.ReadPointer(address + _inUsePtr) != 0
                    && _mem.ReadPointer(address + _freeMarker) == 0;

        return new EntityInfo(address, lifeCur, lifeMax, manaCur, manaMax, inUse);
    }

    /// <summary>Full scan of the game's heap. Slow (many seconds): do not call every frame.</summary>
    public List<EntityInfo> Scan()
    {
        var result = new List<EntityInfo>();
        foreach (var address in HeapScanner.FindQword(_game, _entityTag))
        {
            var info = Read(address);
            if (info is not null) result.Add(info);
        }
        return result;
    }
}
