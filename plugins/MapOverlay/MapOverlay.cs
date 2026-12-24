using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;

namespace MapOverlay;

public sealed class MapOverlaySettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public ColorNode WallColor { get; set; } = new(Color.FromArgb(200, 120, 200, 255));
    public RangeNode<float> Thickness { get; set; } = new(1f, 0.5f, 4f);
    public ToggleNode ShowMonsters { get; set; } = new(true);
    [Menu("Scale", "Fine-tune if the walls are slightly too big or small")]
    public RangeNode<float> Scale { get; set; } = new(1f, 0.8f, 1.2f);
    [Menu("Offset X")] public RangeNode<float> OffsetX { get; set; } = new(0, -100, 100);
    [Menu("Offset Y")] public RangeNode<float> OffsetY { get; set; } = new(0, -100, 100);
}

/// <summary>Draws the area's walls, and dots for living monsters, on the open large map.</summary>
public sealed class MapOverlayPlugin : BaseSettingsPlugin<MapOverlaySettings>
{
    public override string PluginName => "Map overlay";

    private readonly record struct Point(Vector2 Grid, float Height);
    private sealed record Walls(TerrainData Terrain, List<(Point A, Point B)> Lines);
    private volatile Walls? _walls;      // what Render draws
    private Walls? _built;               // last finished build, kept across loads (tick thread only)
    private Task<Walls>? _building;      // tick thread only

    // Building the wall list scans the whole grid, so it runs in the background, and terrain that was only read
    // again (a teleport within a zone) reuses the last build.
    public override void Tick()
    {
        var terrain = GameController.Terrain;
        if (_building is { IsCompleted: true } finished)
        {
            _building = null;
            _built = finished.GetAwaiter().GetResult(); // a failed build counts as a plugin fault
        }

        if (terrain is null) { _walls = null; return; }
        if (ReferenceEquals(_walls?.Terrain, terrain)) return;

        if (_built is not null && SameGround(_built.Terrain, terrain))
        {
            _walls = _built = _built with { Terrain = terrain };
            return;
        }

        _walls = null; // the old area's walls must not be drawn while the new ones are built
        _building ??= Task.Run(() => Build(terrain));
    }

    private static bool SameGround(TerrainData a, TerrainData b) =>
        ReferenceEquals(a, b) ||
        a.BytesPerRow == b.BytesPerRow && (a.Heights is null) == (b.Heights is null) &&
        a.GridWalkableData.AsSpan().SequenceEqual(b.GridWalkableData);

    // Short runs, so that lines follow slopes.
    private static Walls Build(TerrainData terrain) =>
        new(terrain, terrain.BuildWalls(8).Select(w => (At(terrain, w.A), At(terrain, w.B))).ToList());

    // The height of a walkable cell touching this corner (blocked cells can sit at cliff height).
    private static Point At(TerrainData t, Vector2 corner)
    {
        int x = (int)corner.X, y = (int)corner.Y;
        for (var dy = 0; dy >= -1; dy--)
        for (var dx = 0; dx >= -1; dx--)
            if (t.IsWalkable(x + dx, y + dy)) return new Point(corner, t.HeightAt(x + dx, y + dy));
        return new Point(corner, t.HeightAt(x, y));
    }

    public override void Render()
    {
        var map = GameController.LargeMap;
        var walls = _walls;
        var ui = GameController.IngameState;
        if (map is null || walls is null || ui is null || GameController.Player is not { Pos: { } pos } ||
            ui.IsOpen(UiNames.WorldMap) || ui.IsOpen(UiNames.PassiveTree) || ui.IsOpen(UiNames.AtlasSkills)) return;

        var player = TerrainData.ToGrid(pos);
        var hasHeights = walls.Terrain.Heights is not null;
        var playerHeight = GameController.Player?.GroundPos?.Z ?? 0;
        var scale = map.CellScale(Settings.Scale.Value);
        var screen = GameController.ScreenSize;
        var size = HudScale.Ratio(screen).Y; // pixel settings are made for the reference window size
        var center = map.Center + new Vector2(Settings.OffsetX.Value, Settings.OffsetY.Value) * size;
        var color = Settings.WallColor.Value;
        var thickness = Settings.Thickness.Value * size;
        Vector2 ToScreen(Vector2 grid, float height) =>
            center + LargeMapView.Project(grid - player, scale, hasHeights ? height - playerHeight : 0);
        bool OnScreen(Vector2 p) => p.X >= 0 && p.Y >= 0 && p.X <= screen.X && p.Y <= screen.Y;

        foreach (var (a, b) in walls.Lines)
        {
            var from = ToScreen(a.Grid, a.Height);
            var to = ToScreen(b.Grid, b.Height);
            if (OnScreen(from) || OnScreen(to)) Graphics.DrawLine(from, to, thickness, color);
        }

        if (!Settings.ShowMonsters.Value) return;
        foreach (var monster in GameController.EntitiesOfKind(EntityKind.Monster))
        {
            if (monster.Pos is not { } world || !monster.IsAlive || monster.IsKnownFriendly) continue;
            var p = ToScreen(TerrainData.ToGrid(world), monster.GroundPos?.Z ?? playerHeight);
            var dot = monster.Rarity switch
            {
                Rarity.Magic => 0xFF6E82FFu,
                Rarity.Rare => 0xFFFFDC5Au,
                Rarity.Unique => 0xFFFF8C28u,
                _ => 0xFFFF4040u,
            };
            if (!OnScreen(p)) continue;
            using var scaled = Graphics.At(p);
            Graphics.DrawBox(p.X - 2, p.Y - 2, 5, 5, dot);
        }
    }
}
