using System.Numerics;
using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Enums;
using Poe2Overlay.Core.Game;
using CoreGameController = Poe2Overlay.Core.Api.GameController;

namespace ExileCore2.PoEMemory;

/// <summary>ExileCore2-style wrapper around the game camera projection.</summary>
public sealed class Camera
{
    private readonly CoreGameController _core;

    internal Camera(CoreGameController core) => _core = core;

    public int Width => (int)_core.ScreenSize.X;
    public int Height => (int)_core.ScreenSize.Y;
    public Vector2 Size => _core.ScreenSize;
    public Matrix4x4 Matrix => _core.IngameState?.WorldToScreen ?? default;
    public bool IsValid => _core.IngameState?.HasCamera ?? false;

    /// <summary>Projects a world position to screen pixels. Returns <see cref="Vector2.Zero"/> when it cannot be projected.</summary>
    public Vector2 WorldToScreen(Vector3 world) => _core.WorldToScreen(world) ?? Vector2.Zero;

    /// <summary>Same as <see cref="WorldToScreen"/>, returning null when there is no valid projection.</summary>
    public Vector2? TryWorldToScreen(Vector3 world) => _core.WorldToScreen(world);

    public bool IsInScreen(Vector2 point) =>
        point.X >= 0 && point.Y >= 0 && point.X <= _core.ScreenSize.X && point.Y <= _core.ScreenSize.Y;

    public bool IsOnScreen(Vector3 world) =>
        _core.WorldToScreen(world) is { } p && IsInScreen(p);
}

/// <summary>ExileCore2-style wrapper around the current area's runtime data and entity list.</summary>
public sealed class IngameData
{
    private readonly CoreGameController _core;

    internal IngameData(CoreGameController core) => _core = core;

    public Entity? LocalPlayer => _core.Player is { } p ? Entity.From(p) : null;
    public int CurrentAreaLevel => _core.Area?.Level ?? 0;
    public uint CurrentAreaHash => _core.Area?.Hash ?? 0;
    public nint CurrentAreaAddress => _core.Area?.AreaInstance ?? 0;
    public AreaInstance CurrentArea => new(_core.Area, _core.AreaChangeCount, _core.WorldArea);
    public ServerDataSnapshot? ServerData => _core.ServerData;
    public ServerData? ServerDataWrapper => _core.ServerData is { } sd ? new ServerData(sd) : null;
    public IReadOnlyList<Inventory> PlayerInventories =>
        _core.ServerData is { } sd ? sd.Inventories.Select(static i => new Inventory(i)).ToList() : Array.Empty<Inventory>();
    public Inventory? GetInventory(int inventoryId) =>
        _core.ServerData?.GetInventory(inventoryId) is { } inv ? new Inventory(inv) : null;
    public Inventory? GetInventory(InventoryId id) => GetInventory((int)id);
    public IReadOnlyList<Entity> EntityList => _core.EntityList.Select(Entity.From).ToList();
    public TerrainData? Terrain => _core.Terrain;

    public Entity? GetEntityById(uint id)
    {
        foreach (var e in _core.EntityList)
            if (e.Id == id) return Entity.From(e);
        return null;
    }

    public IEnumerable<Entity> GetEntitiesByType(EntityType type) =>
        _core.EntityList.Where(e => e.IsValid && EntityTypeMap.From(e.Kind) == type).Select(Entity.From);

    public IEnumerable<Entity> GetEntitiesByMetadata(string pathSubstring) =>
        _core.EntityList
            .Where(e => e.IsValid && e.Path.Contains(pathSubstring, StringComparison.OrdinalIgnoreCase))
            .Select(Entity.From);
}

/// <summary>ExileCore2-style wrapper around known in-game UI panel snapshots.</summary>
public sealed class IngameUIElements
{
    private readonly CoreGameController _core;

    internal IngameUIElements(CoreGameController core) => _core = core;

    public bool IsOpen(string uiName) => _core.IngameState?.IsOpen(uiName) ?? false;
    public UiElementInfo? Get(string uiName) => _core.IngameState?.Get(uiName);
    public Element? GetElement(string uiName) =>
        Get(uiName) is { } info ? new Element(_core.Ui, info.Address, info) : null;
    public IReadOnlyDictionary<string, UiElementInfo> Panels =>
        _core.IngameState?.Ui ?? new Dictionary<string, UiElementInfo>();
    public LargeMapView? LargeMap => _core.LargeMap;

    public UiElementInfo? ChatPanel => Get(UiNames.Chat);
    public UiElementInfo? OpenLeftPanel => Get(UiNames.LeftPanel);
    public UiElementInfo? OpenRightPanel => Get(UiNames.RightPanel);
    public UiElementInfo? PassiveSkillTree => Get(UiNames.PassiveTree);
    public UiElementInfo? AtlasSkillsPanel => Get(UiNames.AtlasSkills);
    public UiElementInfo? WorldMap => Get(UiNames.WorldMap);
    public UiElementInfo? MapParent => Get(UiNames.MapParent);
    public UiElementInfo? MiniMap => Get(UiNames.MiniMap);
    public UiElementInfo? LargeMapPanel => Get(UiNames.LargeMap);

    public Element? ChatElement => GetElement(UiNames.Chat);
    public Element? LeftPanelElement => GetElement(UiNames.LeftPanel);
    public Element? RightPanelElement => GetElement(UiNames.RightPanel);
    public Element? PassiveSkillTreeElement => GetElement(UiNames.PassiveTree);
    public Element? AtlasSkillsElement => GetElement(UiNames.AtlasSkills);
    public Element? WorldMapElement => GetElement(UiNames.WorldMap);
    public Element? MapParentElement => GetElement(UiNames.MapParent);
    public Element? MiniMapElement => GetElement(UiNames.MiniMap);
    public Element? LargeMapElement => GetElement(UiNames.LargeMap);
    public Element? GemCuttingElement => GetElement(UiNames.GemCutting);
    public Element? SupportGemCuttingElement => GetElement(UiNames.SupportGemCutting);
    public Element? GenericItemContainerElement => GetElement(UiNames.GenericItemContainer);

    public bool IsChatOpen => IsOpen(UiNames.Chat);
    public bool IsLargeMapOpen => IsOpen(UiNames.LargeMap);
    public bool IsMiniMapOpen => IsOpen(UiNames.MiniMap);
    public bool IsPassiveTreeOpen => IsOpen(UiNames.PassiveTree);
    public bool IsAtlasSkillsOpen => IsOpen(UiNames.AtlasSkills);
    public bool IsWorldMapOpen => IsOpen(UiNames.WorldMap);

    public bool IsAnyPanelOpen =>
        IsOpen(UiNames.LeftPanel) || IsOpen(UiNames.RightPanel) ||
        IsOpen(UiNames.PassiveTree) || IsOpen(UiNames.AtlasSkills) ||
        IsOpen(UiNames.WorldMap) || IsOpen(UiNames.GemCutting) ||
        IsOpen(UiNames.SupportGemCutting);
}

/// <summary>ExileCore2-style wrapper around the in-game state.</summary>
public sealed class IngameState
{
    private readonly CoreGameController _core;

    internal IngameState(CoreGameController core)
    {
        _core = core;
        Camera = new Camera(core);
        Data = new IngameData(core);
        IngameUi = new IngameUIElements(core);
    }

    public nint Address => _core.IngameState?.Address ?? 0;
    public Camera Camera { get; }
    public IngameData Data { get; }
    public IngameUIElements IngameUi { get; }

    public Entity? UIHoverEntity
    {
        get
        {
            var hovered = _core.HoveredEntity;
            if (hovered is null) return null;
            foreach (var entity in _core.EntityList)
                if (entity.Address == hovered.Address) return Entity.From(entity);
            return null;
        }
    }

    public bool InGame => _core.IsInGame;
}

/// <summary>ExileCore2-style wrapper for <c>GameController.Game</c>.</summary>
public sealed class TheGame
{
    private readonly CoreGameController _core;

    internal TheGame(CoreGameController core)
    {
        _core = core;
        IngameState = new IngameState(core);
    }

    public IngameState IngameState { get; }
    public bool IsGameRunning => _core.IsInGame || _core.Status == "ok";
    public bool IsInGame => _core.IsInGame;
    public int AreaChangeCount => _core.AreaChangeCount;
    public string Status => _core.Status;
}

/// <summary>ExileCore2-style wrapper for entity list queries.</summary>
public sealed class EntityListWrapper
{
    private readonly CoreGameController _core;

    internal EntityListWrapper(CoreGameController core) => _core = core;

    public Entity? Player => _core.Player is { } p ? Entity.From(p) : null;

    public IReadOnlyList<Entity> OnlyValidEntities =>
        _core.EntityList.Where(e => e.IsValid).Select(Entity.From).ToList();

    public IReadOnlyList<Entity> Entities =>
        _core.EntityList.Select(Entity.From).ToList();

    public Entity? GetEntityById(uint id)
    {
        foreach (var e in _core.EntityList)
            if (e.Id == id) return Entity.From(e);
        return null;
    }

    public IEnumerable<Entity> GetEntitiesByType(EntityType type) =>
        _core.EntityList.Where(e => e.IsValid && EntityTypeMap.From(e.Kind) == type).Select(Entity.From);

    public IEnumerable<Entity> GetEntitiesByMetadata(string pathSubstring) =>
        _core.EntityList
            .Where(e => e.IsValid && e.Path.Contains(pathSubstring, StringComparison.OrdinalIgnoreCase))
            .Select(Entity.From);

    public IReadOnlyDictionary<EntityType, List<Entity>> ValidEntitiesByType
    {
        get
        {
            var result = new Dictionary<EntityType, List<Entity>>();
            foreach (var entity in _core.EntityList)
            {
                if (!entity.IsValid) continue;
                var type = EntityTypeMap.From(entity.Kind);
                if (!result.TryGetValue(type, out var list))
                    result[type] = list = new List<Entity>();
                list.Add(Entity.From(entity));
            }
            return result;
        }
    }
}

/// <summary>ExileCore2-style wrapper for <c>GameController.Area</c>.</summary>
public sealed class AreaController
{
    private readonly CoreGameController _core;

    internal AreaController(CoreGameController core) => _core = core;

    public AreaInstance CurrentArea => new(_core.Area, _core.AreaChangeCount, _core.WorldArea);
    public int AreaChangeCount => _core.AreaChangeCount;
}
