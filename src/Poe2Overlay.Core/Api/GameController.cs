using System.Numerics;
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
    private volatile IReadOnlyList<BuffInfo> _buffs = Array.Empty<BuffInfo>();
    private volatile IReadOnlyList<EntitySnapshot> _entities = Array.Empty<EntitySnapshot>();
    private volatile bool _wantArea, _wantBuffs, _wantEntities;
    private IReadOnlyList<EntitySnapshot>? _wrappedFrom;
    private IReadOnlyList<Entity> _entityObjects = Array.Empty<Entity>();
    private readonly object _wrapLock = new();
    private readonly EntityListReader _entityReader;
    private readonly UiElementReader _uiReader;
    private readonly IngameStateReader _ingameReader;
    private volatile IngameStateSnapshot? _ingame;
    private volatile bool _wantIngame;
    private long _nextUiRead;
    private string _lastIngameFault = "";
    private long _nextEntityRead;
    private int _areaChangeCount;
    private long _nextSlowRead;
    private long _buffsReadAt;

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
    public IReadOnlyList<BuffInfo> Buffs { get { _wantBuffs = true; return _buffs; } }

    /// <summary>
    /// Awake entities in the current area (snapshot, refreshed about twice a second once something has asked for it).
    /// Empty while not in a game area.
    /// </summary>
    public IReadOnlyList<EntitySnapshot> Entities { get { _wantEntities = true; return _entities; } }

    /// <summary>
    /// ExileCore-style view of <see cref="Entities"/>: <see cref="Entity"/> objects with typed components
    /// (<c>GetComponent&lt;Life&gt;()</c>). Rebuilt whenever the snapshot list refreshes; do not hold on to them across area changes.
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
                    _entityObjects = snapshots.Select(s => new Entity(s, Memory)).ToList();
                    _wrappedFrom = snapshots;
                }
                return _entityObjects;
            }
        }
    }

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
    public Vector2? WorldToScreen(Vector3 world) => IngameState?.WorldToScreenPoint(world);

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

    /// <summary>Called by the Host once per tick, after the player tracker, before the plugins' Tick().</summary>
    public void Update()
    {
        try { Volatile.Write(ref _areaChangeCount, Reader.AreaChangeCount); } catch { /* keep the previous value */ }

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
            }
            catch (Exception ex) { _log($"[controller] entity read failed: {ex.Message}"); }
        }
        if (now < _nextSlowRead) return;
        _nextSlowRead = now + SlowReadIntervalMs;

        try
        {
            if (_wantArea) _area = Reader.ReadAreaSummary();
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
}
