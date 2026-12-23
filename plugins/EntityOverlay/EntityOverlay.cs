using System.Drawing;
using System.Numerics;
using System.Text;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;

namespace EntityOverlay;

public sealed class EntityOverlaySettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);

    [Menu("Entity labels", "Draw the metadata path of nearby entities at their position on screen")]
    public ToggleNode ShowLabels { get; set; } = new(true);
    [Menu("Max distance", "World units from the player (roughly 11 units per grid cell)")]
    public RangeNode<int> MaxDistance { get; set; } = new(1500, 100, 6000);
    [Menu("Max labels", "Closest entities are labelled first")]
    public RangeNode<int> MaxLabels { get; set; } = new(120, 10, 500);
    [Menu("Path filter", "Only entities whose metadata path contains this text (not case-sensitive). Empty shows all.")]
    public TextNode PathFilter { get; set; } = new("");
    [Menu("Hide invalid", "Skip entities the game has flagged for removal")]
    public ToggleNode HideInvalid { get; set; } = new(true);
    [Menu("Short paths", "Show only the last part of the path")]
    public ToggleNode ShortPaths { get; set; } = new(true);
    [Menu("Use RePoE item names", "Show friendly names from RePoE base_items.json for matching entities")]
    public ToggleNode UseRePoENames { get; set; } = new(true);
    [Menu("Show item drop level", "Append RePoE drop level next to matched base item labels")]
    public ToggleNode ShowItemDropLevel { get; set; } = new(false);
    [Menu("Show ids")]
    public ToggleNode ShowIds { get; set; } = new(false);
    [Menu("Draw markers", "A small dot at each entity's position")]
    public ToggleNode ShowMarkers { get; set; } = new(true);
    [Menu("Use ground height", "Off uses the position the health bar hangs from (higher up)")]
    public ToggleNode UseGroundHeight { get; set; } = new(true);
    [Menu("Highlight hovered", "Frame the entity under the mouse cursor")]
    public ToggleNode ShowHovered { get; set; } = new(true);

    [Menu("UI debug frames", "Outline the UI panels the framework can read. Frames should sit on the real panels.")]
    public ToggleNode ShowUiDebug { get; set; } = new(false);
    [Menu("Include hidden panels", "Also outline panels the game reports as not visible (in a different colour)")]
    public ToggleNode ShowHiddenUi { get; set; } = new(false);

    [Menu("Status line")]
    public ToggleNode ShowStatus { get; set; } = new(true);
    [Menu("Status X")] public RangeNode<int> StatusX { get; set; } = new(20, 0, 3840);
    [Menu("Status Y")] public RangeNode<int> StatusY { get; set; } = new(340, 0, 2160);

    // ---- diagnostics: try variants live, then tell the developer which one lines up ----
    [Menu("Diagnostics text", "Raw camera matrix, window size, hovered pointer and the UI elements with their raw values")]
    public ToggleNode ShowDiagnostics { get; set; } = new(false);
    [Menu("Projection convention", "If labels are mirrored, offset or in the wrong place, try the other one")]
    public ListNode ProjectionMode { get; set; } = new(EntityOverlayPlugin.RowVector);
    [Menu("UI scale mode", "Auto uses the element's own scale index. If the UI frames are the wrong size or offset, try the others.")]
    public ListNode UiScaleMode { get; set; } = new(EntityOverlayPlugin.ScaleAuto);
    [Menu("Write diagnostics file", "Writes data/EntityOverlay.diagnostics.txt (settings, camera, UI, sample entities) to paste or attach")]
    public ButtonNode WriteDiagnostics { get; set; } = new();

    [Menu("Label colour")] public ColorNode LabelColor { get; set; } = new(Color.FromArgb(255, 235, 235, 235));
    [Menu("Marker colour")] public ColorNode MarkerColor { get; set; } = new(Color.FromArgb(255, 220, 90, 60));
    [Menu("Hovered colour")] public ColorNode HoverColor { get; set; } = new(Color.FromArgb(255, 255, 220, 60));
    [Menu("UI frame colour")] public ColorNode UiColor { get; set; } = new(Color.FromArgb(255, 80, 200, 120));
    [Menu("Hidden UI colour")] public ColorNode HiddenUiColor { get; set; } = new(Color.FromArgb(255, 120, 120, 120));
}

/// <summary>
/// Demo and sanity-check plugin for the entity list, the camera and the UI reader. Draw-only: everything comes from
/// GameController snapshots (Entities, IngameState, HoveredEntity) and nothing touches game memory here.
/// </summary>
public sealed class EntityOverlayPlugin : BaseSettingsPlugin<EntityOverlaySettings>
{
    public const string RowVector = "Row vector (v * M)";
    public const string ColumnVector = "Column vector (M * v)";
    public const string ScaleAuto = "Auto (element scale index)";
    public const string ScaleWidth = "Width ratio";
    public const string ScaleHeight = "Height ratio";
    public const string ScaleSeparate = "Width and height separately";

    private const float BaseWidth = 2560f, BaseHeight = 1600f; // the game's UI design resolution

    private readonly record struct Label(float Distance, Vector2 Screen, string Text);
    private readonly List<Label> _labels = new();

    public override string PluginName => "Entity overlay";

    public override bool Initialise()
    {
        Settings.ProjectionMode.Values = new List<string> { RowVector, ColumnVector };
        Settings.UiScaleMode.Values = new List<string> { ScaleAuto, ScaleWidth, ScaleHeight, ScaleSeparate };
        if (!Settings.ProjectionMode.Values.Contains(Settings.ProjectionMode.Value)) Settings.ProjectionMode.Value = RowVector;
        if (!Settings.UiScaleMode.Values.Contains(Settings.UiScaleMode.Value)) Settings.UiScaleMode.Value = ScaleAuto;
        Settings.WriteDiagnostics.OnPressed += WriteDiagnosticsFile;
        return true;
    }

    public override void Render()
    {
        var ingame = GameController.IngameState;
        var entities = GameController.Entities;

        if (Settings.ShowStatus.Value) DrawStatus(ingame, entities);
        if (Settings.ShowDiagnostics.Value) DrawDiagnostics(ingame);
        if (ingame is null || !ingame.HasCamera) return;

        if (Settings.ShowUiDebug.Value) DrawUiDebug(ingame);
        if (Settings.ShowLabels.Value || Settings.ShowMarkers.Value) DrawEntities(ingame, entities);
        if (Settings.ShowHovered.Value) DrawHovered(ingame);
    }

    // ---- projection and UI rectangles, with the diagnostic variants applied ---------------------------------

    private Vector2? Project(IngameStateSnapshot ingame, EntitySnapshot entity)
    {
        var world = Settings.UseGroundHeight.Value ? entity.GroundPosition : entity.Position;
        return world is { } w
            ? ingame.WorldToScreenPoint(w, Settings.ProjectionMode.Value == ColumnVector)
            : null;
    }

    private UiRect RectFor(UiElementInfo element, Vector2 screen)
    {
        var mode = Settings.UiScaleMode.Value;
        if (mode == ScaleAuto || screen.X <= 0 || screen.Y <= 0) return element.Rect;

        var sx = screen.X / BaseWidth;
        var sy = screen.Y / BaseHeight;
        var (kx, ky) = mode switch
        {
            ScaleWidth => (sx, sx),
            ScaleHeight => (sy, sy),
            _ => (sx, sy),
        };
        var u = element.Unscaled;
        return new UiRect(u.X * kx, u.Y * ky, u.Width * kx, u.Height * ky);
    }

    // ---- drawing --------------------------------------------------------------------------------------------

    private void DrawStatus(IngameStateSnapshot? ingame, IReadOnlyList<EntitySnapshot> entities)
    {
        var origin = new Vector2(Settings.StatusX.Value, Settings.StatusY.Value);
        using var hud = Graphics.Hud(origin);
        if (ingame is null)
        {
            Graphics.DrawText($"Entity overlay: waiting ({GameController.Status})", origin, Color.Orange);
            return;
        }

        var hovered = GameController.HoveredEntity;
        var hoverText = hovered is not null ? FormatLabel(hovered, includeId: false) : ingame.HoveredEntityAddress != 0 ? $"id {ingame.HoveredEntityId}" : "-";
        Graphics.DrawText(
            $"Entities {entities.Count}   camera {(ingame.HasCamera ? "ok" : "none")}   screen {ingame.ScreenSize.X:0}x{ingame.ScreenSize.Y:0}   hover {hoverText}",
            origin, Color.White);

        var open = string.Join(", ", ingame.Ui.Where(kv => kv.Value.IsVisible).Select(kv => kv.Key).OrderBy(k => k));
        Graphics.DrawText($"Visible UI: {(open.Length == 0 ? "-" : open)}", origin + new Vector2(0, 18), Color.LightGray);
    }

    private void DrawDiagnostics(IngameStateSnapshot? ingame)
    {
        var origin = new Vector2(Settings.StatusX.Value, Settings.StatusY.Value + 40);
        var y = 0f;
        using var hud = Graphics.Hud(origin);
        foreach (var line in BuildDiagnostics(ingame, includeEntities: false))
        {
            Graphics.DrawText(line, origin + new Vector2(0, y), Color.FromArgb(255, 150, 220, 255));
            y += 16;
        }
    }

    private void DrawUiDebug(IngameStateSnapshot ingame)
    {
        foreach (var (name, element) in ingame.Ui)
        {
            if (!element.IsVisible && !Settings.ShowHiddenUi.Value) continue;
            var rect = RectFor(element, ingame.ScreenSize);
            if (rect.Width <= 1 || rect.Height <= 1) continue;
            var colour = element.IsVisible ? Settings.UiColor.Value : Settings.HiddenUiColor.Value;
            Graphics.DrawFrame(rect.ToRectangleF(), colour); // the game's own size
            using var scaled = Graphics.At(new Vector2(rect.X, rect.Y));
            Graphics.DrawText(element.IsVisible ? name : name + " (hidden)", new Vector2(rect.X + 3, rect.Y + 2), colour);
        }
    }

    private void DrawEntities(IngameStateSnapshot ingame, IReadOnlyList<EntitySnapshot> entities)
    {
        var playerPosition = FindPlayerPosition(entities);
        var filter = Settings.PathFilter.Value;
        var maxDistance = Settings.MaxDistance.Value;
        var screen = ingame.ScreenSize;

        _labels.Clear();
        foreach (var entity in entities)
        {
            if (Settings.HideInvalid.Value && !entity.IsValid) continue;
            if (entity.Position is not { } world) continue;
            if (filter.Length > 0 && entity.Path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

            var distance = 0f;
            if (playerPosition is { } me)
            {
                distance = Vector2.Distance(new Vector2(world.X, world.Y), new Vector2(me.X, me.Y));
                if (distance > maxDistance) continue;
            }

            if (Project(ingame, entity) is not { } point) continue;
            if (point.X < 0 || point.Y < 0 || point.X > screen.X || point.Y > screen.Y) continue;

            var text = FormatLabel(entity, includeId: Settings.ShowIds.Value);
            _labels.Add(new Label(distance, point, text));
        }

        _labels.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var count = Math.Min(_labels.Count, Settings.MaxLabels.Value);
        for (var i = 0; i < count; i++)
        {
            var label = _labels[i];
            using var scaled = Graphics.At(label.Screen);
            if (Settings.ShowMarkers.Value)
                Graphics.DrawBox(label.Screen.X - 2, label.Screen.Y - 2, 4, 4, Settings.MarkerColor.Argb);
            if (Settings.ShowLabels.Value)
                Graphics.DrawText(label.Text, new Vector2(label.Screen.X + 5, label.Screen.Y - 8), Settings.LabelColor.Value);
        }
    }

    private void DrawHovered(IngameStateSnapshot ingame)
    {
        var hovered = GameController.HoveredEntity;
        if (hovered is null || Project(ingame, hovered) is not { } point) return;
        using var scaled = Graphics.At(point);
        Graphics.DrawFrame(point.X - 14, point.Y - 14, 28, 28, Settings.HoverColor.Argb, 2);
        Graphics.DrawText(FormatLabel(hovered, includeId: Settings.ShowIds.Value), new Vector2(point.X + 18, point.Y - 8), Settings.HoverColor.Value);
    }

    private Vector3? FindPlayerPosition(IReadOnlyList<EntitySnapshot> entities)
    {
        var player = GameController.LocalPlayer;
        if (player is null) return null;
        foreach (var entity in entities)
            if (entity.Address == player.Address) return entity.Position;
        return null;
    }

    // ---- diagnostics ----------------------------------------------------------------------------------------

    private List<string> BuildDiagnostics(IngameStateSnapshot? ingame, bool includeEntities)
    {
        var lines = new List<string>
        {
            $"settings: projection = {Settings.ProjectionMode.Value}; ui scale = {Settings.UiScaleMode.Value}; ground height = {Settings.UseGroundHeight.Value}",
            $"controller status: {GameController.Status}   area change count: {GameController.AreaChangeCount}",
        };
        if (ingame is null)
        {
            lines.Add("in-game state: not available");
            return lines;
        }

        var m = ingame.WorldToScreen;
        lines.Add($"game UI object at 0x{ingame.GameUiAddress:X}");
        lines.Add($"in-game state at 0x{ingame.Address:X}   window {ingame.ScreenSize.X:0}x{ingame.ScreenSize.Y:0}   camera {(ingame.HasCamera ? "ok" : "none")}");
        lines.Add($"matrix r1: {m.M11,10:F4} {m.M12,10:F4} {m.M13,10:F4} {m.M14,10:F4}");
        lines.Add($"matrix r2: {m.M21,10:F4} {m.M22,10:F4} {m.M23,10:F4} {m.M24,10:F4}");
        lines.Add($"matrix r3: {m.M31,10:F4} {m.M32,10:F4} {m.M33,10:F4} {m.M34,10:F4}");
        lines.Add($"matrix r4: {m.M41,10:F4} {m.M42,10:F4} {m.M43,10:F4} {m.M44,10:F4}");
        lines.Add($"hovered: entity 0x{ingame.HoveredEntityAddress:X} id {ingame.HoveredEntityId}");

        foreach (var (name, e) in ingame.Ui.OrderBy(kv => kv.Key))
        {
            lines.Add(
                $"ui {name,-20} 0x{e.Address:X} vis={(e.IsVisible ? 1 : 0)} scaleIdx={e.ScaleIndex} flags=0x{e.Flags:X8} kids={e.ChildCount} " +
                $"rect=({e.Rect.X:0},{e.Rect.Y:0},{e.Rect.Width:0},{e.Rect.Height:0}) unscaled=({e.Unscaled.X:0},{e.Unscaled.Y:0},{e.Unscaled.Width:0},{e.Unscaled.Height:0})");
        }

        if (includeEntities)
        {
            lines.AddRange(GameController.ProbeUiBases());
            var player = GameController.LocalPlayer;
            lines.Add($"player: {(player is null ? "-" : $"0x{player.Address:X} {player.Name} level {player.Level}")}");
            var entities = GameController.Entities;
            lines.Add($"entities: {entities.Count} (first 40, with both projection conventions)");
            foreach (var entity in entities.Take(40))
            {
                var p = entity.Position;
                var row = p is { } w ? ingame.WorldToScreenPoint(entity.GroundPosition ?? w, false) : null;
                var col = p is { } w2 ? ingame.WorldToScreenPoint(entity.GroundPosition ?? w2, true) : null;
                lines.Add(
                    $"  #{entity.Id} 0x{entity.Address:X} valid={entity.IsValid} pos={(p is { } q ? $"({q.X:0.0},{q.Y:0.0},{q.Z:0.0})" : "-")} ground={entity.TerrainHeight:0.0} " +
                    $"row={(row is { } r ? $"({r.X:0},{r.Y:0})" : "-")} col={(col is { } c ? $"({c.X:0},{c.Y:0})" : "-")}  {entity.Path}");
            }
        }
        return lines;
    }

    private void WriteDiagnosticsFile()
    {
        try
        {
            var path = Path.Combine(GameController.DataDirectory, "EntityOverlay.diagnostics.txt");
            var text = new StringBuilder();
            text.AppendLine($"EntityOverlay diagnostics {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            foreach (var line in BuildDiagnostics(GameController.IngameState, includeEntities: true)) text.AppendLine(line);
            File.WriteAllText(path, text.ToString());
            GameController.Log($"[EntityOverlay] wrote {path}");
        }
        catch (Exception ex)
        {
            GameController.Log($"[EntityOverlay] could not write diagnostics: {ex.Message}");
        }
    }

    private string FormatLabel(EntitySnapshot entity, bool includeId)
    {
        string text;
        if (Settings.UseRePoENames.Value && RePoEData.TryGetBaseItem(entity.Path, out var item) && item.Name.Length > 0)
        {
            text = Settings.ShowItemDropLevel.Value && item.DropLevel > 0
                ? $"{item.Name} (lvl {item.DropLevel})"
                : item.Name;
        }
        else
        {
            text = Settings.ShortPaths.Value ? Short(entity.Path) : entity.Path;
        }

        if (includeId) text += $"  #{entity.Id}";
        return text;
    }

    private static string Short(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash >= 0 && slash < path.Length - 1 ? path[(slash + 1)..] : path;
    }
}
