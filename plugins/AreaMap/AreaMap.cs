using System.Drawing;
using System.Numerics;
using System.Text.RegularExpressions;
using GameOffsets.Objects.FilesStructures;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;
using Poe2Overlay.Core.Game;

namespace AreaMap;

public sealed class AreaMapSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public ToggleNode ShowWalls { get; set; } = new(true);
    public ColorNode WallColor { get; set; } = new(Color.FromArgb(200, 120, 200, 255));
    public RangeNode<float> Thickness { get; set; } = new(1f, 0.5f, 4f);
    public ToggleNode ShowMonsters { get; set; } = new(true);
    public ToggleNode ShowPlayers { get; set; } = new(true);
    public ToggleNode ShowNpcs { get; set; } = new(true);
    public ToggleNode ShowChests { get; set; } = new(true);
    [Menu("Show ordinary chests", "Also mark chests of normal rarity that are not strongboxes")]
    public ToggleNode ShowOrdinaryChests { get; set; } = new(false);
    public ToggleNode ShowShrines { get; set; } = new(true);
    public ToggleNode ShowExits { get; set; } = new(true);
    [Menu("Show named places", "Places listed in data/targets.json, shown across the whole map")]
    public ToggleNode ShowTargets { get; set; } = new(true);
    public ToggleNode ShowCheckpoints { get; set; } = new(true);
    [Menu("Show other game icons", "Anything else the game has a map icon for")]
    public ToggleNode ShowOther { get; set; } = new(true);
    public ToggleNode ShowLabels { get; set; } = new(true);
    [Menu("Lines to zone transitions", "A walkable route to each exit found so far or named in data/targets.json")]
    public ToggleNode LinesToTransitions { get; set; } = new(true);
    [Menu("Paths to named places", "Walkable routes to the places in data/targets.json")]
    public ToggleNode PathsToPlaces { get; set; } = new(true);
    [Menu("Named place", "Which of this area's places to route to")]
    public ListNode PlaceToFollow { get; set; } = new(AreaMapPlugin.AllPlaces);
    [Menu("Also draw paths in the world")]
    public ToggleNode PathsInWorld { get; set; } = new(false);
    [Menu("Diagnostic log", "Record icon changes, transition destinations and spirits in data/AreaMap.log")]
    public ToggleNode LogIconChanges { get; set; } = new(true);
    [Menu("Scale", "Fine-tune if the walls are slightly too big or small")]
    public RangeNode<float> Scale { get; set; } = new(1f, 0.8f, 1.2f);
    [Menu("Offset X")] public RangeNode<float> OffsetX { get; set; } = new(0, -100, 100);
    [Menu("Offset Y")] public RangeNode<float> OffsetY { get; set; } = new(0, -100, 100);
}

/// <summary>
/// Walls, monsters and points of interest on the open large map. Things that stay put are remembered after they go out
/// of range. Read-only.
/// </summary>
public sealed class AreaMapPlugin : BaseSettingsPlugin<AreaMapSettings>
{
    private const int ScanIntervalMs = 250;
    // An entity that vanishes closer than this (grid cells) is gone, not just out of range.
    private const float GoneRange = 60;

    public override string PluginName => "Area map";

    public const string AllPlaces = "All";
    private sealed record Routes(TerrainData Terrain, Vector2[] Goals, Vector2[][] Paths);
    private static readonly Color[] RouteColors =
    {
        Color.FromArgb(90, 255, 140), Color.FromArgb(255, 90, 90), Color.FromArgb(80, 160, 255), Color.FromArgb(255, 225, 60),
        Color.FromArgb(235, 100, 255), Color.FromArgb(60, 235, 235), Color.FromArgb(255, 150, 40), Color.FromArgb(255, 150, 200),
    };
    // Where each route colour was first given out, so a destination keeps its colour until the area changes.
    private readonly List<Vector2> _coloured = new();
    private readonly object _colourLock = new();

    private Color RouteColor(Vector2 goal)
    {
        lock (_colourLock)
        {
            var index = _coloured.FindIndex(g => Vector2.Distance(g, goal) < 50);
            if (index < 0) { index = _coloured.Count; _coloured.Add(goal); }
            return RouteColors[index % RouteColors.Length];
        }
    }
    private readonly PathFinder _finder = new(); // its buffers serve one search at a time
    private Task<Routes>? _pathing;              // never dropped while running, because of those buffers
    private volatile Routes? _routes;            // what Render draws
    private Vector2 _pathFrom;
    private Vector2[] _pathGoals = Array.Empty<Vector2>();
    private TerrainData? _pathTerrain;
    private long _nextPath;

    private void UpdatePaths()
    {
        if (_pathing is { IsCompleted: true } done)
        {
            _pathing = null;
            _routes = done.GetAwaiter().GetResult();
        }
        var terrain = GameController.Terrain;
        if (terrain is null || GameController.Player is not { Pos: { } pos }) { _routes = null; return; }

        var places = _targets.Select(t => t.Name).Distinct().Order().Prepend(AllPlaces).ToList();
        var list = Settings.PlaceToFollow;
        if (!list.Values.SequenceEqual(places)) list.Values = places;
        var picked = places.IndexOf(list.Value) > 0 ? list.Value : null; // a place not in this area means all

        var toPlaces = Settings.PathsToPlaces.Value;
        var goals = _markers.Where(m => m.Sort switch
        {
            Sort.Exit => Settings.LinesToTransitions.Value || toPlaces && picked is not null && TargetNear(m.Grid) == picked,
            // A named place that is a zone transition has no exit entity until it is in range.
            Sort.Target => toPlaces && (picked is null || TargetNear(m.Grid) == picked),
            _ => false,
        }).Select(m => m.Grid).ToArray();

        if (goals.Length == 0) { _routes = null; _pathGoals = goals; return; }
        var me = TerrainData.ToGrid(pos);
        var now = Environment.TickCount64;
        if (_pathing is not null || now < _nextPath) return;
        if (ReferenceEquals(terrain, _pathTerrain) && Vector2.Distance(me, _pathFrom) < 10 && goals.SequenceEqual(_pathGoals)) return;

        _nextPath = now + 500;
        _pathTerrain = terrain;
        _pathFrom = me;
        _pathGoals = goals;
        _pathing = Task.Run(() => new Routes(terrain, goals, _finder.Find(terrain, me, goals)));
    }

    // Each route from the point nearest the player onwards, so the part already walked is not drawn.
    private void DrawRoutes(Vector2 me, Action<Vector2, Vector2, Color> segment)
    {
        if (_routes is not { } routes || !ReferenceEquals(routes.Terrain, GameController.Terrain)) return;
        for (var route = 0; route < routes.Paths.Length; route++)
        {
            var path = routes.Paths[route];
            if (path.Length == 0) continue;
            var color = RouteColor(routes.Goals[route]);
            var nearest = 0;
            for (var i = 1; i < path.Length; i++)
                if (Vector2.DistanceSquared(path[i], me) < Vector2.DistanceSquared(path[nearest], me)) nearest = i;
            var from = me;
            for (var i = nearest + 1; i < path.Length; i++)
            {
                segment(from, path[i], color);
                from = path[i];
            }
        }
    }

    private void DrawWorldRoutes(Vector2 me)
    {
        if (!Settings.PathsInWorld.Value || GameController.Terrain is not { } terrain) return;
        var thickness = 3 * HudScale.Ratio(GameController.ScreenSize).Y;
        Vector2? ToScreen(Vector2 g) => GameController.WorldToScreen(
            new Vector3(g.X * TerrainData.WorldToGrid, g.Y * TerrainData.WorldToGrid, terrain.HeightAt((int)g.X, (int)g.Y)));
        DrawRoutes(me, (a, b, color) =>
        {
            // Far points can project onto the screen wrongly.
            if (Vector2.Distance(b, me) <= SeenRange && ToScreen(a) is { } from && ToScreen(b) is { } to)
                Graphics.DrawLine(from, to, thickness, color);
        });
    }

    private enum Sort { Player, Npc, Chest, Shrine, Exit, Checkpoint, Target, Other }
    private readonly record struct Marker(Sort Sort, Vector2 Grid, float Height, Rarity Rarity, string Label,
        bool Strongbox, bool GameIcon, bool InRange, bool Active);

    private readonly Dictionary<uint, Marker> _known = new();   // tick thread only
    private readonly Dictionary<uint, string> _firstIcons = new(); // icon name when first seen; a change means it was used
    private readonly HashSet<uint> _wasTargetable = new();
    private readonly Dictionary<uint, string> _states = new();    // last state logged per entity
    private Task _writes = Task.CompletedTask;
    private readonly object _writeLock = new();
    private readonly Dictionary<uint, (string Name, int Tries)> _destinations = new();
    private readonly HashSet<uint> _spirits = new();
    private volatile Marker[] _markers = Array.Empty<Marker>(); // what Render draws
    private long _nextScan;

    private const float SeenRange = 90; // grid cells; also guards against far points projecting onto the screen
    // Exits and places already seen, per area instance. Kept until the Host closes.
    private readonly Dictionary<uint, List<Vector2>> _seenPlaces = new();
    private TerrainData? _targetTerrain;
    private string _targetArea = "";
    private Task<(Vector2 Grid, string Name)[]>? _findingTargets;
    private (Vector2 Grid, string Name)[] _targets = Array.Empty<(Vector2, string)>();

    private void UpdateTargets()
    {
        if (_findingTargets is { IsCompleted: true } done)
        {
            _findingTargets = null;
            _targets = done.Result;
        }
        var terrain = GameController.Terrain;
        var area = GameController.WorldArea?.Id;
        if (terrain is null || area is null || _findingTargets is not null ||
            (ReferenceEquals(terrain, _targetTerrain) && area == _targetArea)) return;

        _targetTerrain = terrain;
        _targetArea = area;
        _targets = Array.Empty<(Vector2, string)>();
        var file = Path.Combine(GameController.DataDirectory, "targets.json");
        var log = Settings.LogIconChanges.Value;
        _findingTargets = Task.Run(() =>
        {
            var found = Array.Empty<(Vector2, string)>();
            var result = "no data/targets.json";
            try
            {
                if (File.Exists(file))
                {
                    found = Targets.Find(file, area, terrain.Tiles);
                    result = $"{found.Length} places";
                }
            }
            catch (Exception ex) { result = "could not read targets.json: " + ex.Message; }
            if (log) Log($"targets\t{area}\t{terrain.Tiles.Count} tile files\t{result}");
            return found;
        });
    }

    // Marks a place as seen once it is on screen (when the game shows its name), and says whether it has been.
    private bool Seen(Vector2 grid, float height, Vector2 me)
    {
        var instance = GameController.Area?.Hash ?? 0;
        if (instance == 0) return false;
        if (!_seenPlaces.TryGetValue(instance, out var places)) _seenPlaces[instance] = places = new();
        if (places.Any(p => Vector2.Distance(p, grid) < 30)) return true;

        var screen = GameController.ScreenSize;
        if (Vector2.Distance(grid, me) > SeenRange ||
            GameController.WorldToScreen(new Vector3(grid.X * TerrainData.WorldToGrid, grid.Y * TerrainData.WorldToGrid, height)) is not { } p ||
            p.X < screen.X * 0.05f || p.Y < screen.Y * 0.05f || p.X > screen.X * 0.95f || p.Y > screen.Y * 0.85f) return false;
        places.Add(grid);
        return true;
    }

    public override void AreaChange(int areaChangeCount)
    {
        _known.Clear();
        _firstIcons.Clear();
        _wasTargetable.Clear();
        _states.Clear();
        _destinations.Clear();
        _targetTerrain = null;
        _targets = Array.Empty<(Vector2, string)>();
        _findingTargets = null;
        _spirits.Clear();
        _routes = null;
        _pathTerrain = null;
        lock (_colourLock) _coloured.Clear();
        _markers = Array.Empty<Marker>();
        _nextScan = 0;
    }

    public override void OnClose() => _writes.Wait(2000);

    // One line each time something about an entity changes, to find out how the game marks things as completed.
    private void LogState(Entity entity, string icon)
    {
        var state = $"icon={icon}\ttargetable={entity.GetComponent<Targetable>()?.IsTargetable}" +
                    $"\tchestOpened={entity.GetComponent<Chest>()?.IsOpened}" +
                    $"\ttransition={entity.GetComponent<Transitionable>()?.Flag1}" +
                    $"\tstates={string.Join(',', entity.GetComponent<StateMachine>()?.RawStates ?? Array.Empty<long>())}";
        if (_states.TryGetValue(entity.Id, out var last) && last == state) return;
        _states[entity.Id] = state;
        Log($"id={entity.Id}\t{entity.Path}\t{state}");
    }

    private void Log(string text)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{text}{Environment.NewLine}";
        var path = Path.Combine(GameController.DataDirectory, "AreaMap.log");
        var log = GameController;
        lock (_writeLock) _writes = _writes.ContinueWith(_ =>
        {
            try { File.AppendAllText(path, line); }
            catch (Exception ex) { log.Log($"[areamap] could not write {path}: {ex.Message}"); }
        }, TaskScheduler.Default);
    }

    public override void Tick()
    {
        UpdateWalls();
        UpdateTargets();
        UpdateMarkers();
        UpdatePaths();
    }

    private void UpdateMarkers()
    {
        var now = Environment.TickCount64;
        if (now < _nextScan || GameController.Player is not { Pos: { } pos } player) return;
        _nextScan = now + ScanIntervalMs;
        var me = TerrainData.ToGrid(pos);

        var seen = new HashSet<uint>();
        foreach (var entity in GameController.EntityList)
        {
            if (entity.IsValid && Settings.LogIconChanges.Value) NoteSpirit(entity);
            if (!entity.IsValid || entity.Address == player.Address || entity.Kind is EntityKind.Monster or EntityKind.WorldItem) continue;
            // Read every time: the game changes the name when, for example, a checkpoint is activated.
            var icon = entity.GetComponent<MinimapIcon>()?.IconName ?? "";
            if (icon.Length > 0) _firstIcons.TryAdd(entity.Id, icon);

            Sort? sort = icon.StartsWith("Checkpoint", StringComparison.OrdinalIgnoreCase) ? Sort.Checkpoint : entity.Kind switch
            {
                EntityKind.Player => Sort.Player,
                EntityKind.Npc => Sort.Npc,
                EntityKind.Chest => Sort.Chest,
                EntityKind.Shrine => Sort.Shrine,
                EntityKind.Portal or EntityKind.AreaTransition => Sort.Exit,
                _ => icon.Length > 0 ? Sort.Other : null,
            };
            if (Settings.LogIconChanges.Value && (sort is Sort.Shrine or Sort.Other || _states.ContainsKey(entity.Id)))
                LogState(entity, icon);
            if (sort is not { } s)
            {
                _known.Remove(entity.Id); // it had an icon and no longer does
                continue;
            }
            if (entity.Pos is not { } world) continue;
            if (entity.GetComponent<Chest>()?.IsOpened == true)
            {
                _known.Remove(entity.Id);
                continue;
            }

            // Something that could be targeted and no longer can is in use or used up: no label while it is like that.
            var untargetable = false;
            if (s is Sort.Shrine or Sort.Other && entity.GetComponent<Targetable>() is { } target)
            {
                if (target.IsTargetable) _wasTargetable.Add(entity.Id);
                else untargetable = _wasTargetable.Contains(entity.Id);
            }
            var used = untargetable || IsDone(icon) || (_firstIcons.TryGetValue(entity.Id, out var first) && first != icon);

            seen.Add(entity.Id);
            var strongbox = s == Sort.Chest && entity.Path.Contains("StrongBox", StringComparison.OrdinalIgnoreCase);
            var active = s == Sort.Checkpoint && !icon.Contains("NotActive", StringComparison.OrdinalIgnoreCase);
            var name = icon.Length > 0 ? icon : LastPart(entity.Path);
            var label = s switch
            {
                Sort.Checkpoint => active ? "" : "Checkpoint (not active)",
                Sort.Exit => Destination(entity) ?? TargetNear(TerrainData.ToGrid(world)) ?? name,
                _ when strongbox => "Strongbox",
                _ when used => "",
                Sort.Shrine => icon.Length > 0 ? icon : "Shrine",
                Sort.Chest => icon, // only chests with their own map icon (league mechanics) have one
                Sort.Other => name,
                _ => "",
            };
            _known[entity.Id] = new Marker(s, TerrainData.ToGrid(world), entity.GroundPos?.Z ?? 0,
                s == Sort.Chest ? entity.Rarity : Rarity.Normal, label, strongbox, icon.Length > 0, true,
                active);
        }

        foreach (var (id, marker) in _known.Where(k => !seen.Contains(k.Key)).ToList())
        {
            // Players and NPCs may move, so their last position is not kept.
            if (marker.Sort is Sort.Player or Sort.Npc || Vector2.Distance(marker.Grid, me) < GoneRange) _known.Remove(id);
            else _known[id] = marker with { InRange = false };
        }
        var markers = new List<Marker>(_known.Values);
        // Named places, except where an exit found as an entity already stands.
        foreach (var (grid, name) in _targets)
            if (!markers.Any(m => m.Sort == Sort.Exit && Vector2.Distance(m.Grid, grid) < 50))
                markers.Add(new Marker(Sort.Target, grid, GameController.Terrain?.HeightAt((int)grid.X, (int)grid.Y) ?? 0,
                    Rarity.Normal, name, false, false, false, false));
        for (var i = 0; i < markers.Count; i++)
        {
            var m = markers[i];
            if (m.Sort is Sort.Exit or Sort.Target && Seen(m.Grid, m.Height, me)) markers[i] = m with { Label = "" };
        }
        _markers = markers.ToArray();
    }

    private string? TargetNear(Vector2 grid) =>
        _targets.Where(t => Vector2.Distance(t.Grid, grid) < 50).Select(t => t.Name).FirstOrDefault();

    // Names the game gives an icon once its object is finished with, e.g. "RitualRuneFinished".
    private static bool IsDone(string icon) =>
        icon.EndsWith("Finished", StringComparison.OrdinalIgnoreCase) || icon.EndsWith("Complete", StringComparison.OrdinalIgnoreCase) ||
        icon.EndsWith("Completed", StringComparison.OrdinalIgnoreCase) || icon.EndsWith("Inactive", StringComparison.OrdinalIgnoreCase);

    // The name of the area a transition leads to, or null. Where the component keeps it is not known, so look for a
    // pointer in it that reads as a WorldAreas row.
    private string? Destination(Entity entity)
    {
        _destinations.TryGetValue(entity.Id, out var known);
        if (known.Name is not null) return known.Name;
        if (known.Tries >= 3 || !entity.Snapshot.TryGetComponent("AreaTransition", out var component) || component == 0) return null;

        var memory = GameController.Memory;
        for (var offset = 0x10; offset <= 0x100; offset += 8)
        {
            var pointer = memory.ReadPointer(component + offset);
            if (pointer == 0) continue;
            foreach (var row in new[] { pointer, memory.ReadPointer(pointer) })
            {
                if (row == 0) continue;
                var data = memory.Read<WorldAreaDatOffsets>(row);
                if (data.IdPtr == 0 || data.NamePtr == 0 || data.Act is < 0 or > 20) continue;
                if (!AreaId.IsMatch(memory.ReadUtf16(data.IdPtr, 64))) continue;
                var name = memory.ReadUtf16(data.NamePtr, 64);
                if (name.Length == 0 || name.Any(char.IsControl)) continue;
                _destinations[entity.Id] = (name, 0);
                if (Settings.LogIconChanges.Value) Log($"transition\t{entity.Path}\toffset=0x{offset:X}\tleads to {name}");
                return name;
            }
        }
        _destinations[entity.Id] = (null!, known.Tries + 1);
        if (known.Tries == 2 && Settings.LogIconChanges.Value) Log($"transition\t{entity.Path}\tdestination not found");
        return null;
    }

    private static readonly Regex AreaId = new(@"^(G\d|C_G\d|G_|Map|Hideout)\w*$");

    // Temporary: what the roaming spirits are called, so they can be labelled.
    private void NoteSpirit(Entity entity)
    {
        var path = entity.Path;
        if (!path.Contains("Azmeri", StringComparison.OrdinalIgnoreCase) && !path.Contains("Wisp", StringComparison.OrdinalIgnoreCase)) return;
        if (!_spirits.Add(entity.Id)) return;
        Log($"spirit\t{path}\tkind={entity.Kind}\ticon={entity.GetComponent<MinimapIcon>()?.IconName}");
    }

    // "Metadata/Terrain/Foo/AreaTransition@3" -> "AreaTransition"
    private static string LastPart(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var at = name.IndexOf('@');
        return at > 0 ? name[..at] : name;
    }

    private readonly record struct Point(Vector2 Grid, float Height);
    private sealed record Walls(TerrainData Terrain, List<(Point A, Point B)> Lines);
    private volatile Walls? _walls;      // what Render draws
    private Walls? _built;               // last finished build, kept across loads (tick thread only)
    private Task<Walls>? _building;      // tick thread only

    // Building the wall list scans the whole grid, so it runs in the background, and terrain that was only read
    // again (a teleport within a zone) reuses the last build.
    private void UpdateWalls()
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
        if (ui is null || GameController.Player is not { Pos: { } pos } player ||
            ui.IsOpen(UiNames.WorldMap) || ui.IsOpen(UiNames.WorldTravelMap) || ui.IsOpen(UiNames.PassiveTree) || ui.IsOpen(UiNames.AtlasSkills)) return;

        var me = TerrainData.ToGrid(pos);
        DrawWorldRoutes(me);
        if (map is null) return;
        var hasHeights = GameController.Terrain?.Heights is not null;
        var myHeight = player.GroundPos?.Z ?? 0;
        var scale = map.CellScale(Settings.Scale.Value);
        var screen = GameController.ScreenSize;
        var size = HudScale.Ratio(screen).Y; // pixel settings are made for the reference window size
        var center = map.Center + new Vector2(Settings.OffsetX.Value, Settings.OffsetY.Value) * size;
        Vector2 ToScreen(Vector2 grid, float height) =>
            center + LargeMapView.Project(grid - me, scale, hasHeights ? height - myHeight : 0);
        bool OnScreen(Vector2 p) => p.X >= 0 && p.Y >= 0 && p.X <= screen.X && p.Y <= screen.Y;

        if (Settings.ShowWalls.Value && walls is not null)
        {
            var color = Settings.WallColor.Value;
            var thickness = Settings.Thickness.Value * size;
            foreach (var (a, b) in walls.Lines)
            {
                var from = ToScreen(a.Grid, a.Height);
                var to = ToScreen(b.Grid, b.Height);
                if (OnScreen(from) || OnScreen(to)) Graphics.DrawLine(from, to, thickness, color);
            }
        }

        if (GameController.Terrain is { } ground)
        {
            DrawRoutes(me, (a, b, color) =>
            {
                var from = ToScreen(a, ground.HeightAt((int)a.X, (int)a.Y));
                var to = ToScreen(b, ground.HeightAt((int)b.X, (int)b.Y));
                if (OnScreen(from) || OnScreen(to)) Graphics.DrawLine(from, to, 2 * size, color);
            });
        }

        foreach (var marker in _markers)
        {
            if (!Wanted(marker)) continue;
            var p = ToScreen(marker.Grid, marker.Height);
            if (!OnScreen(p)) continue;
            using var scaled = Graphics.At(p);
            // Where the game draws its own icon, only the label is added. Checkpoints always get their diamond.
            Draw(marker, p, shape: !(marker.GameIcon && marker.InRange) || marker.Sort == Sort.Checkpoint);
        }

        if (!Settings.ShowMonsters.Value) return;
        foreach (var monster in GameController.EntitiesOfKind(EntityKind.Monster))
        {
            if (monster.Pos is not { } world || !monster.IsAlive || monster.IsKnownFriendly) continue;
            var p = ToScreen(TerrainData.ToGrid(world), monster.GroundPos?.Z ?? myHeight);
            if (!OnScreen(p)) continue;
            var rarity = monster.Rarity;
            var half = rarity == Rarity.Unique ? 4 : rarity == Rarity.Rare ? 3.5f : 2.5f;
            using var scaled = Graphics.At(p);
            Graphics.DrawBox(p.X - half, p.Y - half, half * 2, half * 2, rarity switch
            {
                Rarity.Magic => 0xFF6E82FFu,
                Rarity.Rare => 0xFFFFDC5Au,
                Rarity.Unique => 0xFFFF8C28u,
                _ => 0xFFFF4040u,
            });
        }
    }

    private bool Wanted(Marker m) => m.Sort switch
    {
        Sort.Player => Settings.ShowPlayers.Value,
        Sort.Npc => Settings.ShowNpcs.Value,
        Sort.Chest => Settings.ShowChests.Value &&
                      (m.Strongbox || m.Label.Length > 0 || m.Rarity != Rarity.Normal || Settings.ShowOrdinaryChests.Value),
        Sort.Shrine => Settings.ShowShrines.Value,
        Sort.Exit => Settings.ShowExits.Value,
        Sort.Target => Settings.ShowTargets.Value,
        Sort.Checkpoint => Settings.ShowCheckpoints.Value,
        _ => Settings.ShowOther.Value,
    };

    private void Draw(Marker m, Vector2 p, bool shape)
    {
        var color = m.Sort switch
        {
            Sort.Player => Color.FromArgb(80, 255, 80),
            Sort.Npc => Color.FromArgb(80, 220, 220),
            Sort.Shrine => Color.FromArgb(220, 120, 255),
            Sort.Exit => Color.White,
            Sort.Target => Color.FromArgb(255, 190, 90),
            Sort.Chest => m.Rarity switch
            {
                Rarity.Magic => Color.FromArgb(136, 136, 255),
                Rarity.Rare => Color.FromArgb(255, 255, 120),
                Rarity.Unique => Color.FromArgb(230, 130, 50),
                _ => Color.FromArgb(200, 170, 130),
            },
            _ => Color.FromArgb(200, 200, 200),
        };
        // A destination with a route is drawn in that route's colour.
        if (m.Sort is Sort.Exit or Sort.Target && _routes is { } routed)
            for (var i = 0; i < routed.Goals.Length; i++)
                if (routed.Paths[i].Length > 0 && Vector2.Distance(routed.Goals[i], m.Grid) < 1) color = RouteColor(routed.Goals[i]);
        if (shape && m.Sort == Sort.Checkpoint)
        {
            // A diamond: blue once activated, grey before.
            var mark = m.Active ? Color.FromArgb(0, 170, 255) : Color.FromArgb(150, 150, 150);
            Graphics.DrawPoly(new[] { p + new Vector2(0, -7), p + new Vector2(7, 0), p + new Vector2(0, 7), p + new Vector2(-7, 0) }, mark, 2);
        }
        else if (shape && m.Sort == Sort.Chest)
        {
            var half = m.Strongbox ? 6f : 4f;
            Graphics.DrawFrame(p - new Vector2(half), p + new Vector2(half), color, 2);
        }
        else if (shape) Graphics.DrawCircleFilled(p, m.Sort == Sort.Exit ? 6 : 4, color, 12);

        if (Settings.ShowLabels.Value && m.Label.Length > 0)
            Graphics.DrawText(m.Label, p + new Vector2(8, -8), color);
    }
}
