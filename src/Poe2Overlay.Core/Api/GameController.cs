using System.Numerics;
using GameOffsets.Objects.UiElement;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// The one object plugins talk to (the same role as ExileCore's GameController). Game data is read on the tick
/// thread by <see cref="Update"/> and exposed as immutable snapshots, so Render() on the UI thread never touches
/// game memory. Area and buffs are only refreshed once something has asked for them. The raw <see cref="Reader"/>,
/// <see cref="Memory"/> and <see cref="Offsets"/> stay available for plugins that need more than the snapshots.
/// </summary>
public sealed class GameController
{
    private const int SlowReadIntervalMs = 250;
    private const int EntityReadIntervalMs = 500; // entity lists cost many reads, so they refresh less often

    private readonly Action<string> _log;
    private volatile AreaSummary? _area;
    private volatile WorldAreaInfo? _worldArea;
    private volatile ServerDataSnapshot? _serverData;
    private volatile IReadOnlyList<BuffInfo> _buffs = Array.Empty<BuffInfo>();
    private volatile IReadOnlyList<EntitySnapshot> _entities = Array.Empty<EntitySnapshot>();
    private volatile bool _wantArea, _wantWorldArea, _wantServerData, _wantBuffs, _wantEntities;
    private IReadOnlyList<EntitySnapshot>? _wrappedFrom;
    private IReadOnlyList<Entity> _entityObjects = Array.Empty<Entity>();
    private readonly object _wrapLock = new();
    private readonly EntityCache _cache;
    private volatile TerrainData? _terrain;
    private volatile bool _wantTerrain;
    private volatile string _terrainStatus = "not read yet";
    private (nint Area, uint Hash) _terrainArea;
    private sealed record MapRead(long At, LargeMapView? View);
    private volatile MapRead? _map;
    private static readonly int ShiftAt = Layout.Off<MapUiElementOffset>(nameof(MapUiElementOffset.Shift), 0x350);
    private static readonly int DefaultShiftAt = Layout.Off<MapUiElementOffset>(nameof(MapUiElementOffset.DefaultShift), 0x358);
    private static readonly int ZoomAt = Layout.Off<MapUiElementOffset>(nameof(MapUiElementOffset.Zoom), 0x394);
    private sealed record Camera(long At, IngameStateSnapshot State);
    private volatile Camera? _camera;
    private readonly EntityListReader _entityReader;
    private readonly UiElementReader _uiReader;
    private volatile IngameStateReader _ingameReader;
    private volatile IngameStateSnapshot? _ingame;
    private volatile bool _wantIngame;
    private long _nextUiRead;
    private string _lastIngameFault = "";
    private long _nextEntityRead;
    private int _areaChangeCount;
    private long _nextSlowRead;
    private long _buffsReadAt;
    private int _lastPlayerLevel;
    private bool _lastPlayerAlive;
    private HashSet<nint> _lastEntityAddrs = new();
    private Dictionary<nint, Entity> _lastEntityMap = new();

    /// <summary>Fired on the tick thread when the area changes (passes the new <see cref="AreaChangeCount"/>).</summary>
    public event Action<int>? AreaChanged;
    /// <summary>Fired on the tick thread when a new entity appears in <see cref="EntityList"/>.</summary>
    public event Action<Entity>? EntityAdded;
    /// <summary>Fired on the tick thread when an entity leaves <see cref="EntityList"/>.</summary>
    public event Action<Entity>? EntityRemoved;
    /// <summary>Fired on the tick thread when the local player's level increases.</summary>
    public event Action<int>? PlayerLevelUp;
    /// <summary>Fired on the tick thread when the local player transitions from alive to dead.</summary>
    public event Action? PlayerDied;

    public GameController(MemoryReader memory, OffsetStore offsets, GameReader reader, PlayerTracker playerTracker,
        string dataDirectory, Action<string> log)
    {
        Memory = memory;
        Offsets = offsets;
        Reader = reader;
        PlayerTracker = playerTracker;
        DataDirectory = dataDirectory;
        _log = log;
        _entityReader = new EntityListReader(reader, memory);
        _cache = new EntityCache(memory);
        _uiReader = new UiElementReader(memory);
        _ingameReader = new IngameStateReader(reader, memory, _uiReader, offsets);
    }

    public MemoryReader Memory { get; }
    public OffsetStore Offsets { get; }
    public GameReader Reader { get; }
    public PlayerTracker PlayerTracker { get; }
    public string DataDirectory { get; }

    public void Log(string message) => _log(message);

    /// <summary>"ok", or the first pointer hop that failed (for example while loading or after a patch).</summary>
    public string Status => Reader.Status;

    /// <summary>The local player's vitals, name and level; null while the player is not available.</summary>
    public EntityInfo? LocalPlayer => PlayerTracker.Current;
    public bool IsInGame => LocalPlayer is not null;

    /// <summary>Increments on every area change; plugins can compare it with their last seen value.</summary>
    public int AreaChangeCount => Volatile.Read(ref _areaChangeCount);

    public AreaSummary? Area { get { _wantArea = true; return _area; } }
    public WorldAreaInfo? WorldArea { get { _wantWorldArea = true; return _worldArea; } }
    public ServerDataSnapshot? ServerData { get { _wantServerData = true; return _serverData; } }
    public IReadOnlyList<BuffInfo> Buffs { get { _wantBuffs = true; return _buffs; } }

    /// <summary>The area's walkable grid; null while loading or when it could not be read (see <see cref="TerrainStatus"/>).</summary>
    public TerrainData? Terrain { get { _wantTerrain = true; return _terrain; } }
    public string TerrainStatus => _terrainStatus;

    /// <summary>
    /// The large map while it is open, otherwise null. Pan and zoom are re-read about once per frame; whether it is
    /// open follows the UI snapshot (four times a second).
    /// </summary>
    public LargeMapView? LargeMap
    {
        get
        {
            if (IngameState is not { } state || !state.IsOpen(UiNames.LargeMap)) return null;
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var read = _map;
            if (read is null || IsStale(read.At)) _map = read = new MapRead(now, ReadLargeMap(state));
            return read.View;
        }
    }

    // Live values are shared by all plugins within one frame; 4 ms is under half a frame at 120 FPS.
    private static bool IsStale(long readAt) => System.Diagnostics.Stopwatch.GetElapsedTime(readAt).TotalMilliseconds >= 4;

    private LargeMapView? ReadLargeMap(IngameStateSnapshot state)
    {
        var element = state.Get(UiNames.LargeMap)!;
        var shift = Memory.Read<Vector2>(element.Address + ShiftAt);
        var defaultShift = Memory.Read<Vector2>(element.Address + DefaultShiftAt);
        var zoom = Memory.Read<float>(element.Address + ZoomAt);
        if (!(zoom is > 0.01f and < 20f) || !float.IsFinite(shift.X + shift.Y + defaultShift.X + defaultShift.Y)) return null;
        return new LargeMapView(new Vector2(element.Rect.X, element.Rect.Y), shift, defaultShift, zoom, state.ScreenSize.Y);
    }

    /// <summary>
    /// Awake entities in the current area (snapshot, refreshed about twice a second once something has asked for it).
    /// Empty while not in a game area.
    /// </summary>
    public IReadOnlyList<EntitySnapshot> Entities { get { _wantEntities = true; return _entities; } }

    /// <summary>
    /// ExileCore-style view of <see cref="Entities"/>: <see cref="Entity"/> objects with typed components
    /// (<c>GetComponent&lt;Life&gt;()</c>). A new list on each refresh, holding the same object for an entity that is still there.
    /// </summary>
    public IReadOnlyList<Entity> EntityList
    {
        get
        {
            var snapshots = Entities;
            lock (_wrapLock)
            {
                if (!ReferenceEquals(snapshots, _wrappedFrom))
                {
                    _entityObjects = _cache.Apply(snapshots);
                    _wrappedFrom = snapshots;
                }
                return _entityObjects;
            }
        }
    }

    /// <summary>The entities of one kind, like ExileCore's ValidEntitiesByType.</summary>
    public IEnumerable<Entity> EntitiesOfKind(EntityKind kind) => EntityList.Where(e => e.Kind == kind && e.IsValid);

    /// <summary>The local player as an <see cref="Entity"/> (found in <see cref="EntityList"/> by address); null until both are available.</summary>
    public Entity? Player
    {
        get
        {
            var local = LocalPlayer;
            if (local is null) return null;
            foreach (var entity in EntityList)
                if (entity.Address == local.Address) return entity;
            return null;
        }
    }

    /// <summary>
    /// Camera, known UI panels and the hovered entity of the in-game state; null while the game is not in an area.
    /// The camera is refreshed every tick, UI elements about four times a second, once something has asked for it.
    /// </summary>
    public IngameStateSnapshot? IngameState { get { _wantIngame = true; return _ingame; } }

    /// <summary>Reader for arbitrary UI elements (for example children of a panel). Costs reads per call: use it from Tick, not every frame.</summary>
    public UiElementReader Ui => _uiReader;

    /// <summary>Diagnostic: which base object the known UI panel offsets fit (see IngameStateReader.ProbeUiBases). Reads memory; not for every frame.</summary>
    public IReadOnlyList<string> ProbeUiBases() => _ingameReader.ProbeUiBases();

    /// <summary>Game window size in pixels (what the overlay is sized to); zero until the in-game state has been read.</summary>
    public Vector2 ScreenSize => IngameState?.ScreenSize ?? Vector2.Zero;

    /// <summary>Projects a world position to overlay pixels using the game camera; null when it cannot be projected.</summary>
    public Vector2? WorldToScreen(Vector3 world)
    {
        if (IngameState is not { } state) return null;
        // The camera is re-read about once per frame so it keeps pace with the live entity positions.
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var camera = _camera;
        if (camera is null || IsStale(camera.At))
        {
            var matrix = _ingameReader.ReadMatrix(state.Address);
            _camera = camera = new Camera(now, matrix == default ? state : state with { WorldToScreen = matrix });
        }
        return camera.State.WorldToScreenPoint(world);
    }

    /// <summary>The entity under the mouse cursor, looked up in <see cref="Entities"/> (so it can be null for a moment after it appears).</summary>
    public EntitySnapshot? HoveredEntity
    {
        get
        {
            var state = IngameState;
            if (state is null || state.HoveredEntityAddress == 0) return null;
            foreach (var entity in Entities)
                if (entity.Address == state.HoveredEntityAddress) return entity;
            return null;
        }
    }

    /// <summary>Environment.TickCount64 when <see cref="Buffs"/> was last read; lets a plugin count timers down smoothly between reads.</summary>
    public long BuffsReadAt => Volatile.Read(ref _buffsReadAt);

    // Copied once per area; a failed read (for example mid-load) is retried on the next slow tick.
    private void UpdateTerrain()
    {
        var summary = Reader.ReadAreaSummary();
        if (summary is null) { _terrain = null; _terrainStatus = "not in a game area"; return; }
        var key = (summary.AreaInstance, summary.Hash);
        if (_terrain is not null && key == _terrainArea) return;
        _terrain = TerrainReader.Read(Memory, Reader, summary.AreaInstance, out var status);
        _terrainArea = key;
        _terrainStatus = status;
    }

    /// <summary>Applies reloaded offsets to the readers that keep their own copy of them.</summary>
    public void ReloadOffsets()
    {
        Reader.ReloadOffsets();
        _ingameReader = new IngameStateReader(Reader, Memory, _uiReader, Offsets);
        _ingame = null;
        _camera = null;
        _map = null;
    }

    /// <summary>Called by the Host once per tick, after the player tracker, before the plugins' Tick().</summary>
    public void Update()
    {
        var previousArea = _areaChangeCount;
        try { Volatile.Write(ref _areaChangeCount, Reader.AreaChangeCount); } catch { /* keep the previous value */ }
        if (previousArea != _areaChangeCount)
        {
            lock (_wrapLock) { _cache.Clear(); _wrappedFrom = null; _entityObjects = Array.Empty<Entity>(); }
            _entities = Array.Empty<EntitySnapshot>();
            _camera = null;
            _map = null;
            _terrain = null;
            _terrainArea = default;
            _area = null;
            _worldArea = null;
            _serverData = null;
            _nextEntityRead = 0; // re-read now so plugins never see the old area's entities after AreaChange
            _nextSlowRead = 0;   // re-read area, world area, server data, terrain, and buffs on this same tick
            _lastEntityAddrs.Clear();
            _lastEntityMap.Clear();
            SafeRaise(AreaChanged, _areaChangeCount, nameof(AreaChanged));
        }

        // Player lifecycle events (level-up and death).
        var local = LocalPlayer;
        if (local is not null)
        {
            var alive = local.LifeCurrent > 0;
            if (_lastPlayerAlive && !alive)
                SafeRaise(PlayerDied, nameof(PlayerDied));
            _lastPlayerAlive = alive;

            if (_lastPlayerLevel > 0 && local.Level > _lastPlayerLevel)
                SafeRaise(PlayerLevelUp, local.Level, nameof(PlayerLevelUp));
            if (local.Level > 0) _lastPlayerLevel = local.Level;
        }

        var now = Environment.TickCount64;
        if (_wantIngame)
        {
            var refreshUi = now >= _nextUiRead;
            if (refreshUi) _nextUiRead = now + SlowReadIntervalMs;
            try { _ingame = _ingameReader.Read(_ingame, refreshUi); }
            catch (Exception ex)
            {
                if (ex.Message != _lastIngameFault) { _lastIngameFault = ex.Message; _log($"[controller] in-game state read failed: {ex.Message}"); }
            }
        }
        if (_wantEntities && now >= _nextEntityRead)
        {
            _nextEntityRead = now + EntityReadIntervalMs;
            try
            {
                _entities = _entityReader.ReadAwake(); // empty list while not in a game area
                if (EntityAdded is not null || EntityRemoved is not null)
                    DispatchEntityEvents();
            }
            catch (Exception ex) { _log($"[controller] entity read failed: {ex.Message}"); }
        }
        if (now < _nextSlowRead) return;
        _nextSlowRead = now + SlowReadIntervalMs;

        try
        {
            if (_wantArea) _area = Reader.ReadAreaSummary();
            if (_wantWorldArea && _worldArea is null) _worldArea = WorldAreaReader.Read(Memory, Reader);
            if (_wantServerData) _serverData = ServerDataReader.Read(Memory, Reader);
            if (_wantTerrain) UpdateTerrain();
            if (_wantBuffs)
            {
                _buffs = Reader.ReadPlayerBuffs() ?? (IReadOnlyList<BuffInfo>)Array.Empty<BuffInfo>();
                Volatile.Write(ref _buffsReadAt, Environment.TickCount64);
            }
        }
        catch (Exception ex)
        {
            _log($"[controller] read failed: {ex.Message}");
        }
    }

    private void DispatchEntityEvents()
    {
        var currentList = EntityList;
        var currentMap = new Dictionary<nint, Entity>(currentList.Count);
        var currentAddrs = new HashSet<nint>(currentList.Count);
        foreach (var e in currentList)
        {
            currentMap[e.Address] = e;
            currentAddrs.Add(e.Address);
            if (!_lastEntityAddrs.Contains(e.Address))
                SafeRaise(EntityAdded, e, nameof(EntityAdded));
        }
        foreach (var prevAddr in _lastEntityAddrs)
        {
            if (!currentAddrs.Contains(prevAddr) && _lastEntityMap.TryGetValue(prevAddr, out var removed))
                SafeRaise(EntityRemoved, removed, nameof(EntityRemoved));
        }
        _lastEntityAddrs = currentAddrs;
        _lastEntityMap = currentMap;
    }

    private void SafeRaise(Action? handler, string eventName)
    {
        if (handler is null) return;
        foreach (var d in handler.GetInvocationList())
        {
            try { ((Action)d)(); }
            catch (Exception ex) { _log($"[controller] {eventName} handler failed: {ex.Message}"); }
        }
    }

    private void SafeRaise<T>(Action<T>? handler, T arg, string eventName)
    {
        if (handler is null) return;
        foreach (var d in handler.GetInvocationList())
        {
            try { ((Action<T>)d)(arg); }
            catch (Exception ex) { _log($"[controller] {eventName} handler failed: {ex.Message}"); }
        }
    }
}
