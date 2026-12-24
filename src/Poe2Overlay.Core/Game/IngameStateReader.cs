using System.Numerics;
using GameOffsets.Objects.States;
using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Game;

/// <summary>Keys of <see cref="IngameStateSnapshot.Ui"/>.</summary>
public static class UiNames
{
    public const string Chat = "Chat";
    public const string LeftPanel = "LeftPanel";
    public const string RightPanel = "RightPanel";
    public const string PassiveTree = "PassiveTree";
    public const string AtlasSkills = "AtlasSkills";
    public const string GemCutting = "GemCutting";
    public const string SupportGemCutting = "SupportGemCutting";
    public const string WorldMap = "WorldMap";
    /// <summary>The checkpoint travel screen. The large map stays open underneath it.</summary>
    public const string WorldTravelMap = "WorldTravelMap";
    public const string GenericItemContainer = "GenericItemContainer";
    public const string MapParent = "MapParent";
    public const string MiniMap = "MiniMap";
    public const string LargeMap = "LargeMap";
    public const string SekhemasTrialMapParent = "SekhemasTrialMapParent";
    public const string BrequelSkillTreeWindow = "BrequelSkillTreeWindow";
    public const string BrequelExchangeWindow = "BrequelExchangeWindow";
    public const string LoreweaveExchangeWindow = "LoreweaveExchangeWindow";
    public const string VerisiumSmithingWindow = "VerisiumSmithingWindow";
    public const string ControllerModeMapParent = "ControllerModeMapParent";
}

/// <summary>
/// Immutable copy of the in-game state taken on the tick thread: camera, known UI panels and the entity under the cursor.
/// </summary>
/// <param name="GameUiAddress">The game-UI object the known panels hang off (0 when it could not be read).</param>
/// <param name="WorldToScreen">The camera's world-to-screen matrix (all zeros when it could not be read).</param>
/// <param name="ScreenSize">Game window size in pixels at the time of the read.</param>
/// <param name="Ui">Known UI elements by <see cref="UiNames"/>; elements that could not be read are missing.</param>
/// <param name="HoveredEntityAddress">Entity under the mouse cursor, or 0.</param>
public sealed record IngameStateSnapshot(
    nint Address,
    nint GameUiAddress,
    Matrix4x4 WorldToScreen,
    Vector2 ScreenSize,
    IReadOnlyDictionary<string, UiElementInfo> Ui,
    nint HoveredEntityAddress,
    uint HoveredEntityId,
    nint UiHoverAddress = 0,
    nint UiHoverItemAddress = 0)
{
    public bool HasCamera => !WorldToScreen.Equals(default(Matrix4x4)) && ScreenSize.X > 0 && ScreenSize.Y > 0;

    public UiElementInfo? Get(string uiName) => Ui.GetValueOrDefault(uiName);

    /// <summary>True when the named panel exists and is visible (for example <see cref="UiNames.PassiveTree"/>).</summary>
    public bool IsOpen(string uiName) => Ui.TryGetValue(uiName, out var element) && element.IsVisible &&
        // The chat element stays visible; the game sets this flag while the chat box has focus (from GameHelper2).
        (uiName != UiNames.Chat || (element.Flags & 0x40000) != 0);

    /// <summary>
    /// Projects a world position (entity Position / GroundPosition) to overlay pixels; null when there is no camera or the
    /// result is not finite. The point may lie outside the screen: check <c>ScreenSize</c> before drawing.
    /// Live-verified on PoE2 (1920x1080): row-vector multiplication (<c>v * M</c>) places the local player at screen center.
    /// </summary>
    public Vector2? WorldToScreenPoint(Vector3 world) => WorldToScreenPoint(world, columnVector: false);

    /// <summary>
    /// Same, choosing the matrix convention: false treats the position as a row vector (v * M, what System.Numerics does),
    /// true treats it as a column vector (M * v), which uses the transposed matrix. For diagnosing a wrong projection.
    /// </summary>
    public Vector2? WorldToScreenPoint(Vector3 world, bool columnVector)
    {
        if (!HasCamera) return null;
        var matrix = columnVector ? Matrix4x4.Transpose(WorldToScreen) : WorldToScreen;
        var v = Vector4.Transform(new Vector4(world, 1f), matrix);
        if (MathF.Abs(v.W) < 1e-6f) return null;
        var inv = 1f / v.W;
        var x = (v.X * inv + 1f) * ScreenSize.X * 0.5f;
        var y = (1f - v.Y * inv) * ScreenSize.Y * 0.5f;
        return float.IsFinite(x) && float.IsFinite(y) ? new Vector2(x, y) : null;
    }
}

/// <summary>
/// Reads <see cref="IngameStateSnapshot"/> using GH2's typed structs (InGameStateOffset, WorldDataOffset/CameraStructure,
/// ImportantUiElementsOffsets, MapParentStruct, mouse-over structs). Read-only.
/// </summary>
public sealed class IngameStateReader
{
    private static readonly int WorldDataAt = Layout.Off<InGameStateOffset>(nameof(InGameStateOffset.WorldData), 0x328);
    private static readonly int GameUiAt = Layout.Off<InGameStateOffset>(nameof(InGameStateOffset.GameUiPtr), 0x308);
    private static readonly int MouseOverHostAt = Layout.Off<InGameStateOffset>(nameof(InGameStateOffset.MouseOverHostPtr), 0x2F0);
    private static readonly int MouseOverSubAt = Layout.Off<MouseOverHostStruct>(nameof(MouseOverHostStruct.MouseOverSubPtr), 0x3F0);
    private static readonly int HoveredEntityAt = Layout.Off<MouseOverSubStruct>(nameof(MouseOverSubStruct.EntityPtr), 0xA8);
    private static readonly int MatrixAt =
        Layout.Off<WorldDataOffset>(nameof(WorldDataOffset.CameraStructurePtr), 0x98)
        + Layout.Off<CameraStructure>(nameof(CameraStructure.WorldToScreenMatrix), 0xF8);
    private static readonly int MapParentAt = Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.MapParentPtr), 0x808);
    private static readonly int LargeMapAt = Layout.Off<MapParentStruct>(nameof(MapParentStruct.LargeMapPtr), 0x28);
    private static readonly int MiniMapAt = Layout.Off<MapParentStruct>(nameof(MapParentStruct.MiniMapPtr), 0x30);

    private static readonly (string Name, int Offset)[] UiRoots =
    {
        (UiNames.Chat, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.ChatParentPtr), 0x668)),
        (UiNames.LeftPanel, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.LeftPanelPtr), 0x710)),
        (UiNames.RightPanel, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.RightPanelPtr), 0x718)),
        (UiNames.PassiveTree, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.PassiveSkillTreePanel), 0x770)),
        (UiNames.AtlasSkills, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.AtlasSkillsPanelPtr), 0x778)),
        (UiNames.GemCutting, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.GemcuttingPanelPtr), 0x7B0)),
        (UiNames.SupportGemCutting, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.SupportGemcuttingPanelPtr), 0x7B8)),
        (UiNames.WorldMap, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.WorldMapPanelPtr), 0x7C8)),
        (UiNames.GenericItemContainer, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.GenericItemContainerPtr), 0xCF0)),
        (UiNames.SekhemasTrialMapParent, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.SekhemasTrialMapParentPtr), 0x988)),
        (UiNames.BrequelSkillTreeWindow, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.BrequelSkillTreeWindowPtr), 0x9D8)),
        (UiNames.BrequelExchangeWindow, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.BrequelExchangeWindowPtr), 0x9E0)),
        (UiNames.LoreweaveExchangeWindow, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.LoreweaveExchangeWindowPtr), 0x9E8)),
        (UiNames.VerisiumSmithingWindow, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.VerisiumSmithingWindowPtr), 0x9F0)),
        (UiNames.ControllerModeMapParent, Layout.Off<ImportantUiElementsOffsets>(nameof(ImportantUiElementsOffsets.ControllerModeMapParentPtr), 0xB88)),
        (UiNames.MapParent, MapParentAt),
    };

    private static readonly IReadOnlyDictionary<string, UiElementInfo> NoUi = new Dictionary<string, UiElementInfo>();

    private readonly GameReader _game;
    private readonly MemoryReader _mem;
    private readonly UiElementReader _ui;
    private readonly int _entityId;
    private readonly int? _uiHoverOffset;
    private readonly int? _uiHoverItemOffset;

    public IngameStateReader(GameReader game, MemoryReader mem, UiElementReader ui, OffsetStore offsets)
    {
        _game = game;
        _mem = mem;
        _ui = ui;
        _entityId = offsets.Offset("Entity", "Id");
        _uiHoverOffset = offsets.TryOffset("InGameState", "UIHover");
        _uiHoverItemOffset = offsets.TryOffset("UIHover", "Entity");
    }

    /// <summary>
    /// Null while the in-game state is not active (menus, loading). The camera and hovered entity are read every call;
    /// the UI elements only when <paramref name="refreshUi"/> is set (otherwise they are carried over from
    /// <paramref name="previous"/>), because they cost many reads.
    /// </summary>
    public IngameStateSnapshot? Read(IngameStateSnapshot? previous, bool refreshUi)
    {
        var states = _game.ReadStates();
        if (states is null || !states.InGameActive) return null;
        var ingame = states.InGameState;

        var screen = _mem.GetWindowSize() ?? Vector2.Zero;

        var matrix = ReadMatrix(ingame);

        // Live-verified on PoE2: panel pointers (ImportantUiElementsOffsets) hang off *(InGameState + GameUiPtr)
        // (8/10 valid panels vs 0/10 on InGameState itself).
        var gameUi = _mem.ReadPointer(ingame + GameUiAt);

        var ui = previous?.Ui ?? NoUi;
        if (refreshUi || previous is null) ui = ReadUi(gameUi, screen);

        nint hovered = 0;
        uint hoveredId = 0;
        var host = _mem.ReadPointer(ingame + MouseOverHostAt);
        var sub = host == 0 ? 0 : _mem.ReadPointer(host + MouseOverSubAt);
        if (sub != 0) hovered = _mem.ReadPointer(sub + HoveredEntityAt);
        if (hovered != 0) hoveredId = _mem.Read<uint>(hovered + _entityId);

        nint uiHover = 0;
        nint uiHoverItem = 0;
        if (_uiHoverOffset is { } hoverOff)
        {
            uiHover = _mem.ReadPointer(ingame + hoverOff);
            if (uiHover != 0 && _uiHoverItemOffset is { } itemOff)
                uiHoverItem = _mem.ReadPointer(uiHover + itemOff);
        }

        return new IngameStateSnapshot(ingame, gameUi, matrix, screen, ui, hovered, hoveredId, uiHover, uiHoverItem);
    }

    /// <summary>The camera matrix alone (two reads); all zeros when it cannot be read.</summary>
    public Matrix4x4 ReadMatrix(nint ingame)
    {
        var worldData = _mem.ReadPointer(ingame + WorldDataAt);
        return worldData == 0 ? default : _mem.Read<Matrix4x4>(worldData + MatrixAt);
    }

    private IReadOnlyDictionary<string, UiElementInfo> ReadUi(nint gameUi, Vector2 screen)
    {
        var result = new Dictionary<string, UiElementInfo>();
        if (gameUi == 0) return result;
        void Add(string name, nint address)
        {
            if (address == 0) return;
            var info = _ui.Read(address, screen);
            if (info is not null) result[name] = info;
        }

        foreach (var (name, offset) in UiRoots) Add(name, _mem.ReadPointer(gameUi + offset));

        // Found by position (GameUi child 65, seen opening in game on 2026-12-24); it can move after a patch.
        if (_ui.ReadChildByPath(gameUi, 65) is { } travel) result[UiNames.WorldTravelMap] = travel;

        // The mini map and the large map are the first two (cached) children of the map parent element.
        if (result.TryGetValue(UiNames.MapParent, out var mapParent))
        {
            Add(UiNames.LargeMap, _mem.ReadPointer(mapParent.Address + LargeMapAt));
            Add(UiNames.MiniMap, _mem.ReadPointer(mapParent.Address + MiniMapAt));
        }
        return result;
    }

    /// <summary>
    /// Diagnostic: for each candidate base object, how many of the known panel pointers point at something that looks like a
    /// UI element. Shows which base the panel offsets fit if the default one stops working after a patch.
    /// </summary>
    public IReadOnlyList<string> ProbeUiBases()
    {
        var states = _game.ReadStates();
        if (states is null || !states.InGameActive) return new[] { "ui bases: in-game state not active" };
        var ingame = states.InGameState;
        var screen = _mem.GetWindowSize() ?? Vector2.Zero;

        var candidates = new (string Label, nint Address)[]
        {
            ("InGameState itself", ingame),
            ("*(InGameState + GameUiPtr)", _mem.ReadPointer(ingame + GameUiAt)),
        };

        var lines = new List<string>();
        foreach (var (label, address) in candidates)
        {
            var valid = new List<string>();
            if (address != 0)
                foreach (var (name, offset) in UiRoots)
                {
                    var target = _mem.ReadPointer(address + offset);
                    if (target != 0 && _ui.Read(target, screen) is not null) valid.Add(name);
                }
            lines.Add($"ui base {label,-28} 0x{address:X}: {valid.Count}/{UiRoots.Length} panel pointers look like UI elements ({string.Join(", ", valid)})");
        }
        return lines;
    }
}
