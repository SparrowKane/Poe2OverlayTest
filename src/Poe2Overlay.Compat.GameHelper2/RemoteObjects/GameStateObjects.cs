using System.Numerics;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;
using Poe2Overlay.Core.Game;
using CoreGameController = Poe2Overlay.Core.Api.GameController;

namespace GameHelper.RemoteObjects;

/// <summary>GH2-shaped view of a UI element snapshot, with optional live child/text inspection via <see cref="UiElementReader"/>.</summary>
public sealed class UiElement
{
    private readonly UiElementReader? _reader;
    private UiElementInfo? _info;

    internal UiElement(UiElementInfo info, UiElementReader? reader = null)
    {
        Address = info.Address;
        _info = info;
        _reader = reader;
    }

    internal UiElement(nint address, UiElementReader reader)
    {
        Address = address;
        _reader = reader;
    }

    private UiElementInfo? Current => _info ?? (_reader is not null ? _info = _reader.Read(Address) : null);

    public nint Address { get; }
    public bool IsVisible => Current?.IsVisible ?? false;
    public string StringId => Current?.StringId ?? string.Empty;
    public int ChildCount => Current?.ChildCount ?? 0;
    public Vector2 Position => Current is { } c ? new(c.Rect.X, c.Rect.Y) : Vector2.Zero;
    public Vector2 Size => Current is { } c ? new(c.Rect.Width, c.Rect.Height) : Vector2.Zero;
    public System.Drawing.RectangleF Rect => Current is { } c
        ? new(c.Rect.X, c.Rect.Y, c.Rect.Width, c.Rect.Height)
        : System.Drawing.RectangleF.Empty;

    public void Refresh()
    {
        if (_reader is not null) _info = _reader.Read(Address);
    }

    public UiElement? GetChildAtIndex(int index)
    {
        if (_reader is null) return null;
        var children = _reader.ReadChildren(Address);
        if (index < 0 || index >= children.Count) return null;
        return new UiElement(children[index], _reader);
    }

    public IReadOnlyList<UiElement> GetChildren()
    {
        if (_reader is null) return Array.Empty<UiElement>();
        var children = _reader.ReadChildren(Address);
        if (children.Count == 0) return Array.Empty<UiElement>();
        var list = new List<UiElement>(children.Count);
        foreach (var addr in children)
            if (addr != 0) list.Add(new UiElement(addr, _reader));
        return list;
    }
}

/// <summary>GH2-shaped view of InGameStateObject.GameUi / ImportantUiElements.</summary>
public sealed class ImportantUiElements
{
    private readonly CoreGameController _core;

    internal ImportantUiElements(CoreGameController core) => _core = core;

    public bool IsOpen(string uiName) => _core.IngameState?.IsOpen(uiName) ?? false;
    public UiElement? Get(string uiName) => _core.IngameState?.Get(uiName) is { } info ? new UiElement(info, _core.Ui) : null;
    public IReadOnlyDictionary<string, UiElementInfo> RawPanels =>
        _core.IngameState?.Ui ?? new Dictionary<string, UiElementInfo>();

    public bool IsChatOpen => IsOpen(UiNames.Chat);
    public bool IsLeftPanelOpen => IsOpen(UiNames.LeftPanel);
    public bool IsRightPanelOpen => IsOpen(UiNames.RightPanel);
    public bool IsLargeMapOpen => IsOpen(UiNames.LargeMap);
    public bool IsMiniMapOpen => IsOpen(UiNames.MiniMap);
    public bool IsPassiveTreeOpen => IsOpen(UiNames.PassiveTree);
    public bool IsAtlasSkillsOpen => IsOpen(UiNames.AtlasSkills);
    public bool IsWorldMapOpen => IsOpen(UiNames.WorldMap);
    public LargeMapView? LargeMap => _core.LargeMap;
}

/// <summary>GH2-shaped view of the current area's metadata and entities.</summary>
public sealed class AreaInstance
{
    private readonly CoreGameController _core;

    internal AreaInstance(CoreGameController core) => _core = core;

    public nint Address => _core.Area?.AreaInstance ?? 0;
    public int AreaLevel => _core.Area?.Level ?? 0;
    public uint AreaHash => _core.Area?.Hash ?? 0;
    public WorldAreaInfo? WorldArea => _core.WorldArea;
    public ServerDataSnapshot? ServerData => _core.ServerData;
    public IReadOnlyList<InventoryInfo> PlayerInventories => _core.ServerData?.Inventories ?? Array.Empty<InventoryInfo>();
    public InventoryInfo? GetInventory(int inventoryId) => _core.ServerData?.GetInventory(inventoryId);
    public InventoryInfo? GetInventory(InventoryId id) => _core.ServerData?.GetInventory(id);
    public string CurrentAreaName => _core.WorldArea?.Name ?? "";
    public string CurrentAreaId => _core.WorldArea?.Id ?? "";
    public bool IsTown => _core.WorldArea?.IsTown ?? false;
    public IReadOnlyList<string> AreaTags => _core.WorldArea?.Tags ?? Array.Empty<string>();
    public Entity? Player => _core.Player;
    public Entity? LocalPlayerEntity => _core.Player;
    public IReadOnlyList<Entity> AwakeEntities => _core.EntityList;
    public IReadOnlyList<Entity> ValidEntities => _core.EntityList.Where(e => e.IsValid).ToList();
    public IEnumerable<Entity> Monsters => _core.EntitiesOfKind(EntityKind.Monster);
    public IEnumerable<Entity> Chests => _core.EntitiesOfKind(EntityKind.Chest);
    public IEnumerable<Entity> WorldItems => _core.EntitiesOfKind(EntityKind.WorldItem);
    public IEnumerable<Entity> Shrines => _core.EntitiesOfKind(EntityKind.Shrine);
    public IEnumerable<Entity> Portals => _core.EntitiesOfKind(EntityKind.Portal);
    public TerrainData? Terrain => _core.Terrain;

    public bool TryGetEntityById(uint id, out Entity entity)
    {
        foreach (var e in _core.EntityList)
        {
            if (e.Id == id)
            {
                entity = e;
                return true;
            }
        }
        entity = null!;
        return false;
    }

    public IEnumerable<Entity> GetEntitiesByKind(EntityKind kind) => _core.EntitiesOfKind(kind);
}

/// <summary>GH2-shaped view of the world/camera data.</summary>
public sealed class WorldData
{
    private readonly CoreGameController _core;

    internal WorldData(CoreGameController core) => _core = core;

    public WorldAreaInfo? AreaDetails => _core.WorldArea;
    public Matrix4x4 WorldToScreenMatrix => _core.IngameState?.WorldToScreen ?? default;
    public Vector2 ScreenSize => _core.ScreenSize;
    public Vector2 WorldToScreen(Vector3 worldPos) => _core.WorldToScreen(worldPos) ?? Vector2.Zero;
    public Vector2? TryWorldToScreen(Vector3 worldPos) => _core.WorldToScreen(worldPos);
    public bool IsOnScreen(Vector3 worldPos) =>
        _core.WorldToScreen(worldPos) is { } p &&
        p.X >= 0 && p.Y >= 0 && p.X <= _core.ScreenSize.X && p.Y <= _core.ScreenSize.Y;
}

/// <summary>GH2-shaped view of InGameStateObject.</summary>
public sealed class InGameStateObject
{
    private readonly CoreGameController _core;

    internal InGameStateObject(CoreGameController core)
    {
        _core = core;
        CurrentAreaInstance = new AreaInstance(core);
        CurrentWorldInstance = new WorldData(core);
        GameUi = new ImportantUiElements(core);
    }

    public nint Address => _core.IngameState?.Address ?? 0;
    public AreaInstance CurrentAreaInstance { get; }
    public WorldData CurrentWorldInstance { get; }
    public ImportantUiElements GameUi { get; }
    public bool IsInGame => _core.IsInGame;
    public LargeMapView? LargeMap => _core.LargeMap;
    public bool IsUiOpen(string uiName) => _core.IngameState?.IsOpen(uiName) ?? false;

    public Entity? HoveredEntity
    {
        get
        {
            var hovered = _core.HoveredEntity;
            if (hovered is null) return null;
            foreach (var entity in _core.EntityList)
                if (entity.Address == hovered.Address) return entity;
            return null;
        }
    }
}

/// <summary>GH2-shaped container for game state objects.</summary>
public sealed class GameStates
{
    private readonly CoreGameController _core;

    internal GameStates(CoreGameController core)
    {
        _core = core;
        InGameStateObject = new InGameStateObject(core);
    }

    public InGameStateObject InGameStateObject { get; }
    public int AreaChangeCount => _core.AreaChangeCount;
    public string Status => _core.Status;
}

/// <summary>GH2-shaped bridge object exposed by <c>PCore&lt;TSettings&gt;.GH</c> (and <c>Core</c>).</summary>
public sealed class GameHelperCore
{
    internal GameHelperCore(CoreGameController controller)
    {
        Controller = controller;
        States = new GameStates(controller);
    }

    public CoreGameController Controller { get; }
    public GameStates States { get; }
    public bool IsGameRunning => Controller.IsInGame || Controller.Status == "ok";
    public Vector2 ScreenSize => Controller.ScreenSize;
    public Vector2 OverlaySize => Controller.ScreenSize;
    public string DataDirectory => Controller.DataDirectory;

    public Life? GetLocalPlayerLife() => Controller.Player?.GetComponent<Life>();
    public Buffs? GetLocalPlayerBuffsComponent() => Controller.Player?.GetComponent<Buffs>();
    public IReadOnlyList<StatusEffect> GetLocalPlayerBuffs() =>
        Controller.Player?.GetComponent<Buffs>()?.StatusEffects ?? Array.Empty<StatusEffect>();
    public Stats? GetLocalPlayerStats() => Controller.Player?.GetComponent<Stats>();
    public IReadOnlyDictionary<string, int> GetLocalPlayerNamedStats() =>
        Controller.Player?.GetComponent<Stats>()?.GetNamedStats() ?? new Dictionary<string, int>();
    public Actor? GetLocalPlayerActor() => Controller.Player?.GetComponent<Actor>();
    public Player? GetLocalPlayerPlayer() => Controller.Player?.GetComponent<Player>();
    public RePoEBaseItem? GetRePoEBaseItem(string metadataId) =>
        RePoEData.TryGetBaseItem(metadataId, out var item) ? item : null;
    public RePoEWorldArea? GetRePoEWorldArea(string areaId) =>
        RePoEData.TryGetWorldArea(areaId, out var area) ? area : null;
    public RePoEBuff? GetRePoEBuff(string buffId) =>
        RePoEData.TryGetBuff(buffId, out var buff) ? buff : null;
    public void Log(string message) => Controller.Log(message);
}
