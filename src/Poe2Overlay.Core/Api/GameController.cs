using System.Numerics;
using GameOffsets.Objects.UiElement;
using Poe2Overlay.Core.Diagnostics;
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
    private Task<(TerrainData? Data, string Status, double Ms)>? _terrainRead; // the read in progress, if any
    private (nint Area, uint Hash) _terrainReadKey;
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
    private readonly AreaWatch _areaWatch = new();
    private long _nextSlowRead;
    private long _buffsReadAt;
    private int _lastPlayerLevel;
    private bool _lastPlayerAlive;
    private string _lastPlayerName = "";
    private HashSet<Entity> _lastEntities = new();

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
    /// <summary>Fired on the tick thread, once per gear slot, when its item changes. Not fired for flasks or charms.</summary>
    public event Action<GearChange>? GearChanged;
    /// <summary>Fired on the tick thread when the active weapon set changes (passes 1 or 2).</summary>
    public event Action<int>? WeaponSetChanged;

    // Held by Update and ResetRequests, so a reset never lands in the middle of a tick's reads.
    private readonly object _updateLock = new();

    private readonly TimingStat _updateTime = new(), _uiTime = new(), _entityTime = new(), _slowTime = new();
    private long _timingsSince = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>
    /// Last, average and peak time of the framework's own reads on the tick thread, and how long since they were reset.
    /// Reads made while drawing are not included.
    /// </summary>
    public string TimingSummary =>
        $"Since reset: {TimingStat.Elapsed(System.Diagnostics.Stopwatch.GetElapsedTime(Volatile.Read(ref _timingsSince)))}\n"
        + $"Core update: {_updateTime}\nCamera and UI: {_uiTime}\nEntities ({_entities.Count}): {_entityTime}\nSlow reads: {_slowTime}";

    /// <summary>Called after each timed section with its name, its time and the garbage collection pause within it.</summary>
    public Action<string, double, double>? Timed { get; set; }

    /// <summary>Called on the tick thread when the timings reset themselves, so that others can be reset with them.</summary>
    public Action? TimingsExpired { get; set; }

    /// <summary>Called on the tick thread after a background gear read, with the time to read and to compare.</summary>
    public Action<double, double>? BackgroundGearRead { get; set; }

    /// <summary>Time of each part of the last slow read that took a millisecond or more.</summary>
    public string SlowReadDetail { get; private set; } = "";

    /// <summary>Called on the tick thread when terrain has been read in the background, with the time it took.</summary>
    public Action<double>? TerrainRead { get; set; }

    private static double Record(TimingStat timing, long start)
    {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        timing.Add(ms);
        return ms;
    }

    private void Measure(TimingStat timing, string name, long start, TimeSpan gcStart) =>
        Timed?.Invoke(name, Record(timing, start), (GC.GetTotalPauseDuration() - gcStart).TotalMilliseconds);

    /// <summary>Entities in the last read. Unlike <see cref="Entities"/> this does not ask for more reads.</summary>
    public int EntityCount => _entities.Count;

    public void ResetTimings()
    {
        _updateTime.Reset();
        _uiTime.Reset();
        _entityTime.Reset();
        _slowTime.Reset();
        Volatile.Write(ref _timingsSince, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Forgets what has been asked for and drops the data read for it, so nothing is read for plugins that are gone.
    /// Call it after unloading plugins and before loading new ones; reading starts again on the next request.
    /// </summary>
    public void ResetRequests()
    {
        lock (_updateLock)
        {
            _wantArea = _wantWorldArea = _wantServerData = _wantBuffs = _wantEntities = false;
            _wantTerrain = _wantIngame = false;
            lock (_wrapLock) { _cache.Clear(); _wrappedFrom = null; _entityObjects = Array.Empty<Entity>(); }
            _entities = Array.Empty<EntitySnapshot>();
            _lastEntities.Clear();
            _area = null;
            _worldArea = null;
            _serverData = null;
            _buffs = Array.Empty<BuffInfo>();
            _terrain = null;
            _terrainArea = default;
            _terrainRead = null;
            _terrainStatus = "not read yet";
            _ingame = null;
            _camera = null;
            _map = null;
            _nextUiRead = _nextEntityRead = _nextSlowRead = 0;
            ClearShared();
            DropGearRead();
            _lastWeaponSet = null;
        }
    }

    private GearTracker _gearTracker = new();
    private sealed record GearRead(ServerDataSnapshot? Data, IReadOnlyList<GearChange> Changes, int AreaChange, double ReadMs, double CompareMs);
    private Task<GearRead>? _gearRead; // the read in progress, if any
    private int? _lastWeaponSet;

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

    /// <summary>
    /// Increments when a new area is ready to be read (not while loading or between characters); plugins can compare it
    /// with their last seen value.
    /// </summary>
    public int AreaChangeCount => Volatile.Read(ref _areaChangeCount);

    public AreaSummary? Area { get { _wantArea = true; return _area; } }
    public WorldAreaInfo? WorldArea { get { _wantWorldArea = true; return _worldArea; } }
    public ServerDataSnapshot? ServerData { get { _wantServerData = true; return _serverData; } }
    public IReadOnlyList<BuffInfo> Buffs { get { _wantBuffs = true; return _buffs; } }

    /// <summary>
    /// Base type, size, rarity, mods and granted skills of an item. <paramref name="entity"/> may be the item itself or
    /// a ground drop (WorldItem); null when the item inside a drop cannot be read. Inventories and skills are shared
    /// between calls, but the item is read each time: use it from Tick and keep the result.
    /// </summary>
    public ItemDetails? GetItemInfo(Entity entity)
    {
        var item = entity.GetComponent<Poe2Overlay.Core.Entities.Components.WorldItem>() is { } drop
            ? drop.ReadItemEntity(Reader)
            : entity;
        if (item is null) return null;

        var baseComponent = item.GetComponent<Poe2Overlay.Core.Entities.Components.Base>();
        var type = baseComponent?.BaseItemType;
        var repoe = baseComponent?.RePoEItem;
        var slot = FindSlot(item.Address);
        var mods = ReadMods(item);

        return new ItemDetails(
            item.Address,
            item.Path,
            type?.Name is { Length: > 0 } typeName ? typeName : repoe?.Name ?? baseComponent?.Name ?? string.Empty,
            type?.Width is > 0 and var width ? width : repoe?.InventoryWidth ?? 0,
            type?.Height is > 0 and var height ? height : repoe?.InventoryHeight ?? 0,
            item.Rarity,
            slot,
            mods,
            Resolve(repoe, mods, slot),
            type,
            repoe);
    }

    /// <summary>The same for an item entity address, such as <see cref="InventoryItemInfo.ItemEntityAddress"/>.</summary>
    public ItemDetails? GetItemInfo(nint itemAddress) =>
        ReadEntityAt(itemAddress) is { } item ? GetItemInfo(item) : null;

    /// <summary>
    /// The skills an item grants, with their levels while it is equipped. <paramref name="item"/> is the item entity
    /// itself (for a ground drop, the one inside the WorldItem). Use it from Tick and keep the result.
    /// </summary>
    public IReadOnlyList<GrantedSkill> GetGrantedSkills(Entity item) =>
        Resolve(item.GetComponent<Poe2Overlay.Core.Entities.Components.Base>()?.RePoEItem, ReadMods(item), FindSlot(item.Address));

    /// <summary>The granted skills of everything in the gear slots, in slot order. Use it from Tick and keep the result.</summary>
    public IReadOnlyList<EquippedGrantedSkill> GetEquippedGrantedSkills()
    {
        var data = SharedInventories();
        if (data is null) return Array.Empty<EquippedGrantedSkill>();

        var result = new List<EquippedGrantedSkill>();
        foreach (var inventory in data.Inventories.OrderBy(inv => inv.InventoryId))
        {
            var slot = (InventoryId)inventory.InventoryId;
            if (!GrantedSkills.IsGearSlot(slot)) continue;

            foreach (var info in inventory.Items)
            {
                if (ReadEntityAt(info.ItemEntityAddress) is not { } item) continue;
                var repoe = item.GetComponent<Poe2Overlay.Core.Entities.Components.Base>()?.RePoEItem;
                foreach (var skill in Resolve(repoe, ReadMods(item), slot))
                    result.Add(new EquippedGrantedSkill(slot, skill));
            }
        }
        return result;
    }

    // One read of the inventories and skills serves every caller until it is SlowReadIntervalMs old.
    private sealed record Shared<T>(long At, T Value);
    private readonly object _sharedLock = new();
    private Shared<ServerDataSnapshot?>? _sharedInventories;
    private Shared<IReadOnlyList<ActiveSkillLevel>>? _sharedSkills;

    private T ReadShared<T>(ref Shared<T>? cache, Func<T> read)
    {
        lock (_sharedLock)
        {
            var now = Environment.TickCount64;
            if (cache is null || now - cache.At >= SlowReadIntervalMs) cache = new Shared<T>(now, read());
            return cache.Value;
        }
    }

    private ServerDataSnapshot? SharedInventories() =>
        ReadShared(ref _sharedInventories, () => ServerDataReader.Read(Memory, Reader));

    private void ClearShared()
    {
        lock (_sharedLock) { _sharedInventories = null; _sharedSkills = null; }
    }

    private InventoryId? FindSlot(nint itemAddress)
    {
        var inventory = SharedInventories()?.Inventories
            .FirstOrDefault(inv => inv.Items.Any(i => i.ItemEntityAddress == itemAddress));
        return inventory is null ? null : (InventoryId)inventory.InventoryId;
    }

    /// <summary>The weapon set the character has active (1 or 2), or null when it cannot be read.</summary>
    public int? GetActiveWeaponSet()
    {
        var stats = ReadEntityAt(Reader.ReadLocalPlayer())?.GetComponent<Poe2Overlay.Core.Entities.Components.Stats>();
        return stats?.CurrentWeaponIndex switch { 0 => 1, 1 => 2, _ => null };
    }

    private static IReadOnlyList<Poe2Overlay.Core.Entities.Components.ItemMod> ReadMods(Entity item) =>
        item.GetComponent<Poe2Overlay.Core.Entities.Components.Mods>()?.AllMods
        ?? item.GetComponent<Poe2Overlay.Core.Entities.Components.ObjectMagicProperties>()?.AllMods
        ?? Array.Empty<Poe2Overlay.Core.Entities.Components.ItemMod>();

    // Skills are only needed for levels, so they are not read for an item outside the gear slots.
    private IReadOnlyList<GrantedSkill> Resolve(RePoEBaseItem? baseItem,
        IReadOnlyList<Poe2Overlay.Core.Entities.Components.ItemMod> mods, InventoryId? slot) =>
        GrantedSkills.Resolve(
            baseItem is null ? Array.Empty<string>() : RePoEData.GrantedSkillNames(baseItem),
            mods.Select(m => m.Id),
            slot is { } s && GrantedSkills.IsGearSlot(s)
                ? ReadShared(ref _sharedSkills, ReadActiveSkillLevels)
                : Array.Empty<ActiveSkillLevel>(),
            slot);

    private Entity? ReadEntityAt(nint address)
    {
        var view = address == 0 ? null : Reader.ReadEntity(address);
        if (view is null) return null;
        return new Entity(new EntitySnapshot(address, view.Id, view.Path, view.IsValid, Vector3.Zero, view.Components), Memory);
    }

    // Reads the player directly, so it works before anything has asked for the entity list.
    private IReadOnlyList<ActiveSkillLevel> ReadActiveSkillLevels()
    {
        var actor = ReadEntityAt(Reader.ReadLocalPlayer())?.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>();
        return actor is null
            ? Array.Empty<ActiveSkillLevel>()
            : actor.ActiveSkills
                .Select(s => new ActiveSkillLevel(s.DisplayedName, s.SkillLevel, GrantedSkills.WeaponSet(s.IdAndEquipmentInfo)))
                .ToArray();
    }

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

    // Copied once per area, on a background thread because it takes many reads. A failed read (for example mid-load)
    // is retried on the next slow tick.
    private void UpdateTerrain()
    {
        var summary = Reader.ReadAreaSummary();
        if (summary is null) { _terrain = null; _terrainRead = null; _terrainStatus = "not in a game area"; return; }
        var key = (summary.AreaInstance, summary.Hash);
        if (_terrain is not null && key == _terrainArea) return;
        if (_terrainRead is not null && key == _terrainReadKey) return;

        _terrain = null;
        _terrainStatus = "loading";
        _terrainReadKey = key;
        var area = summary.AreaInstance;
        _terrainRead = Task.Run(() =>
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var data = TerrainReader.Read(Memory, Reader, area, out var status);
            return (data, status, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        });
    }

    // Picks up a finished background read. Called every tick.
    private void TakeTerrain()
    {
        if (_terrainRead is not { IsCompleted: true } finished) return;
        _terrainRead = null;
        if (!finished.IsCompletedSuccessfully)
        {
            _terrainStatus = $"read failed: {finished.Exception?.GetBaseException().Message}";
            return;
        }

        var (data, status, ms) = finished.Result;
        _terrain = data;
        _terrainArea = _terrainReadKey;
        _terrainStatus = status;
        if (data is not null) TerrainRead?.Invoke(ms);
    }

    /// <summary>Applies reloaded offsets to the readers that keep their own copy of them.</summary>
    public void ReloadOffsets()
    {
        lock (_updateLock) ApplyOffsets(); // not in the middle of a tick's reads
    }

    private void ApplyOffsets()
    {
        Reader.ReloadOffsets();
        _ingameReader = new IngameStateReader(Reader, Memory, _uiReader, Offsets);
        _ingame = null;
        _camera = null;
        _map = null;
        _terrainRead = null; // it may be using the old offsets
        ClearShared();
        DropGearRead();
        _lastWeaponSet = null;
    }

    /// <summary>Called by the Host once per tick, after the player tracker, before the plugins' Tick().</summary>
    public void Update()
    {
        lock (_updateLock)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { UpdateSnapshots(); }
            finally { Record(_updateTime, start); }
        }
    }

    private void UpdateSnapshots()
    {
        var previousArea = _areaChangeCount;
        try
        {
            var current = Reader.ReadAreaSummary();
            if (_areaWatch.Update(Reader.AreaChangeCount, current?.AreaInstance ?? 0, current?.Hash ?? 0))
                Volatile.Write(ref _areaChangeCount, previousArea + 1);
        }
        catch { /* keep the previous value */ }
        if (previousArea != _areaChangeCount)
        {
            lock (_wrapLock) { _cache.Clear(); _wrappedFrom = null; _entityObjects = Array.Empty<Entity>(); }
            _entities = Array.Empty<EntitySnapshot>();
            _camera = null;
            _map = null;
            _terrain = null;
            _terrainArea = default;
            _terrainRead = null; // a read of the old area is thrown away
            _area = null;
            _worldArea = null;
            _serverData = null;
            ClearShared();
            _nextEntityRead = 0; // re-read now so plugins never see the old area's entities after AreaChange
            _nextSlowRead = 0;   // re-read area, world area, server data, terrain, and buffs on this same tick
            _lastEntities.Clear();
            SafeRaise(AreaChanged, _areaChangeCount, nameof(AreaChanged));
        }

        // Player lifecycle events (level-up and death).
        var local = LocalPlayer;
        if (local is not null)
        {
            // Another character is not a level-up or a death of the previous one.
            if (local.Name.Length > 0 && local.Name != _lastPlayerName)
            {
                _lastPlayerName = local.Name;
                _lastPlayerLevel = 0;
                _lastPlayerAlive = false;
            }

            var alive = local.LifeCurrent > 0;
            if (_lastPlayerAlive && !alive)
                SafeRaise(PlayerDied, nameof(PlayerDied));
            _lastPlayerAlive = alive;

            if (_lastPlayerLevel > 0 && local.Level > _lastPlayerLevel)
                SafeRaise(PlayerLevelUp, local.Level, nameof(PlayerLevelUp));
            if (local.Level > 0) _lastPlayerLevel = local.Level;
        }

        TakeTerrain();
        TakeGearRead();

        if (TimingStat.Expired(System.Diagnostics.Stopwatch.GetElapsedTime(Volatile.Read(ref _timingsSince))))
        {
            ResetTimings();
            TimingsExpired?.Invoke();
        }

        var now = Environment.TickCount64;
        if (_wantIngame)
        {
            var refreshUi = now >= _nextUiRead;
            if (refreshUi) _nextUiRead = now + SlowReadIntervalMs;
            var uiStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var uiGc = GC.GetTotalPauseDuration();
            try { _ingame = _ingameReader.Read(_ingame, refreshUi); }
            catch (Exception ex)
            {
                if (ex.Message != _lastIngameFault) { _lastIngameFault = ex.Message; _log($"[controller] in-game state read failed: {ex.Message}"); }
            }
            Measure(_uiTime, "Camera and UI", uiStart, uiGc);
        }
        // A subscriber to the entity events counts as a request, also after ResetRequests.
        if ((_wantEntities || EntityAdded is not null || EntityRemoved is not null) && now >= _nextEntityRead)
        {
            var entityStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var entityGc = GC.GetTotalPauseDuration();
            _nextEntityRead = now + EntityReadIntervalMs;
            try
            {
                _entities = _entityReader.ReadAwake(); // empty list while not in a game area
                if (EntityAdded is not null || EntityRemoved is not null)
                    DispatchEntityEvents();
            }
            catch (Exception ex) { _log($"[controller] entity read failed: {ex.Message}"); }
            Measure(_entityTime, "Entities", entityStart, entityGc);
        }
        if (now < _nextSlowRead) return;
        _nextSlowRead = now + SlowReadIntervalMs;

        var slowStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var slowGc = GC.GetTotalPauseDuration();
        var parts = new List<string>();
        var partStart = slowStart;
        void Part(string name)
        {
            var end = System.Diagnostics.Stopwatch.GetTimestamp();
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(partStart, end).TotalMilliseconds;
            if (ms >= 1) parts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name} {ms:0} ms"));
            partStart = end;
        }
        try
        {
            if (_wantArea) _area = Reader.ReadAreaSummary();
            Part("area");
            if (_wantWorldArea && _worldArea is null) _worldArea = WorldAreaReader.Read(Memory, Reader);
            Part("world area");
            if (_wantServerData) _serverData = SharedInventories();
            Part("inventories");
            if (_wantTerrain) UpdateTerrain();
            Part("terrain start");
            DispatchGearEvents();
            Part("gear events");
            if (_wantBuffs)
            {
                _buffs = Reader.ReadPlayerBuffs() ?? (IReadOnlyList<BuffInfo>)Array.Empty<BuffInfo>();
                Volatile.Write(ref _buffsReadAt, Environment.TickCount64);
            }
            Part("buffs");
        }
        catch (Exception ex)
        {
            _log($"[controller] read failed: {ex.Message}");
        }
        SlowReadDetail = string.Join(", ", parts);
        Measure(_slowTime, "Slow reads", slowStart, slowGc);
    }

    // Reads nothing unless a plugin has subscribed.
    private void DispatchGearEvents()
    {
        if (GearChanged is not null) StartGearRead();

        if (WeaponSetChanged is not null && GetActiveWeaponSet() is { } set)
        {
            if (_lastWeaponSet is { } last && last != set)
                SafeRaise(WeaponSetChanged, set, nameof(WeaponSetChanged));
            _lastWeaponSet = set;
        }
    }

    // Reading the inventories and comparing the gear can take over 100 ms just after an area change, so both are done
    // in the background. Only one read runs at a time, and only it uses the tracker.
    private void StartGearRead()
    {
        if (_gearRead is not null) return;
        var tracker = _gearTracker;
        var area = _areaChangeCount;
        _gearRead = Task.Run(() =>
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var data = ServerDataReader.Read(Memory, Reader);
            var read = System.Diagnostics.Stopwatch.GetTimestamp();
            var changes = tracker.Update(data, Fingerprint);
            return new GearRead(data, changes, area,
                System.Diagnostics.Stopwatch.GetElapsedTime(start, read).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(read).TotalMilliseconds);
        });
    }

    // Picks up a finished background read and raises its events. Called every tick.
    private void TakeGearRead()
    {
        if (_gearRead is not { IsCompleted: true } finished) return;
        _gearRead = null;
        if (!finished.IsCompletedSuccessfully)
        {
            _log($"[controller] gear read failed: {finished.Exception?.GetBaseException().Message}");
            return;
        }

        var result = finished.Result;
        BackgroundGearRead?.Invoke(result.ReadMs, result.CompareMs);
        lock (_sharedLock)
        {
            // Other callers can use this read too, unless the area has changed since it started.
            if (result.AreaChange == _areaChangeCount)
                _sharedInventories = new Shared<ServerDataSnapshot?>(Environment.TickCount64, result.Data);
            // Skill levels follow gear, so handlers must not get the ones read before the change.
            if (result.Changes.Count > 0) _sharedSkills = null;
        }
        foreach (var change in result.Changes)
            SafeRaise(GearChanged, change, nameof(GearChanged));
    }

    // For a reset: a read still running keeps the old tracker, and its result is never looked at.
    private void DropGearRead()
    {
        _gearTracker = new GearTracker();
        _gearRead = null;
    }

    // What makes an item the same item across loads: its path, rarity and rolled mods.
    private string? Fingerprint(nint itemAddress)
    {
        if (ReadEntityAt(itemAddress) is not { Path.Length: > 0 } item) return null;
        var mods = ReadMods(item).Select(m => $"{m.Category}:{m.Id}={string.Join(",", m.Values)}");
        return $"{item.Path}|{item.Rarity}|{string.Join(";", mods)}";
    }

    private void DispatchEntityEvents()
    {
        var current = new HashSet<Entity>(EntityList);
        // Compared by Entity object, not address: the game reuses addresses, and the cache keeps one object per entity.
        foreach (var e in _lastEntities)
            if (!current.Contains(e)) SafeRaise(EntityRemoved, e, nameof(EntityRemoved));
        foreach (var e in current)
            if (!_lastEntities.Contains(e)) SafeRaise(EntityAdded, e, nameof(EntityAdded));
        _lastEntities = current;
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
