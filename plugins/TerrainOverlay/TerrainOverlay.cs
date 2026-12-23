using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;

namespace TerrainOverlay;

public sealed class TerrainOverlaySettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Radius", "Grid cells drawn around the character")]
    public RangeNode<int> Radius { get; set; } = new(40, 10, 100);
    [Menu("Spacing", "Draw every Nth cell")]
    public RangeNode<int> Spacing { get; set; } = new(2, 1, 6);
    public ToggleNode ShowWalkable { get; set; } = new(true);
    public ToggleNode ShowBlocked { get; set; } = new(true);
}

/// <summary>Draws the walkable grid around the character: green walkable, red blocked. For checking the terrain data.</summary>
public sealed class TerrainOverlayPlugin : BaseSettingsPlugin<TerrainOverlaySettings>
{
    public override string PluginName => "Terrain overlay";

    public override void Render()
    {
        var terrain = GameController.Terrain;
        var player = GameController.Player;
        var line = new Vector2(20, 420);
        if (terrain is null || player?.Pos is not { } pos)
        {
            using var waiting = Graphics.Hud(line);
            Graphics.DrawText($"Terrain: {GameController.TerrainStatus}", line, 0xFFFFC800);
            return;
        }

        var grid = TerrainData.ToGrid(pos);
        int px = (int)grid.X, py = (int)grid.Y;
        var hud = Graphics.Hud(line);
        Graphics.DrawText($"Terrain {terrain.Width} x {terrain.Height}   cell {px}, {py}   " +
                          (terrain.IsWalkable(px, py) ? "walkable" : "BLOCKED"), line);

        var ground = player.GroundPos?.Z ?? 0;
        var heights = terrain.Heights is not null;
        Graphics.DrawText(heights
            ? $"Height here: terrain data {terrain.HeightAt(px, py):0}, game {ground:0}"
            : $"Heights: {terrain.HeightStatus}", line + new Vector2(0, 20));
        hud.Dispose(); // the dots below come from world positions
        var screen = GameController.ScreenSize;
        int radius = Settings.Radius.Value, step = Settings.Spacing.Value;
        // Start on a multiple of the spacing so the dots stay put while walking.
        for (var y = (py - radius) / step * step; y <= py + radius; y += step)
        for (var x = (px - radius) / step * step; x <= px + radius; x += step)
        {
            var walkable = terrain.IsWalkable(x, y);
            if (!(walkable ? Settings.ShowWalkable.Value : Settings.ShowBlocked.Value)) continue;
            if (GameController.WorldToScreen(TerrainData.ToWorld(x, y, heights ? terrain.HeightAt(x, y) : ground)) is not { } p) continue;
            if (p.X < 0 || p.Y < 0 || p.X > screen.X || p.Y > screen.Y) continue;
            using var scaled = Graphics.At(p);
            Graphics.DrawBox(p.X - 1.5f, p.Y - 1.5f, 3, 3, walkable ? 0xC040E060 : 0xC0FF4040);
        }
    }
}
