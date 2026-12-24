using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Game;

/// <summary>Order matches the game's state table (GameState.StatesArray).</summary>
public enum GameStateKind
{
    AreaLoading, ChangePassword, Credits, Escape, InGame, PreGame, Login,
    Waiting, CreateCharacter, SelectCharacter, DeleteCharacter, Loading, Unknown,
}

/// <param name="Current">The state on top of the game's state stack (for example Escape while the menu is open).</param>
/// <param name="InGameActive">True while the in-game state is somewhere on the stack, so its data is live.</param>
public sealed record StateInfo(GameStateKind Current, bool InGameActive, nint InGameState);

public sealed record AreaSummary(nint AreaInstance, int Level, uint Hash);

/// <summary>Who applied an effect, judged by comparing its source entity id with the local player's id.</summary>
public enum BuffSource { Unknown, Self, Other, Mixed }

/// <summary>
/// Classification of the raw <c>BuffDefinitionsOffset.BuffType</c> byte (corresponds to <c>BuffDefinitions.BuffCategory</c>
/// in PoE2's dat schema). Cross-referenced 100% against <c>data/repoe/buffs.json</c> across all 27 live-observed player
/// and monster effects:
/// 1 = Buff (all matched RePoE category "Buff", e.g. forged_in_flame, minion_resummon_timer),
/// 2 = Debuff (all matched RePoE category "Debuff", e.g. ignited, bleeding, poison, mud_slow, caustic_cloud),
/// 4 = Flask (all matched RePoE category "Flask", e.g. flask_effect_life, flask_effect_mana),
/// 5 = Hex, 13 = Herald, 17 = Charm (curse_vulnerability, curse_enfeeble; herald_of_blood, _ice, _thunder; utility_charm_fire_resistance),
/// 14 = Mark (freezing_mark),
/// 18 = Internal (all matched RePoE category None / uncategorized, e.g. sprint/stun tracking, grace_period, track_movement).
/// </summary>
public enum BuffKind : byte
{
    Unknown = 0,
    Buff = 1,
    Debuff = 2,
    Flask = 4,
    Hex = 5,
    Herald = 13,
    Mark = 14,
    Charm = 17,
    Internal = 18,
}

/// <summary>
/// One active buff or debuff. Name is the game's internal id, not the text shown in game.
/// BuffType is the raw type byte from the buff definition (classified by <see cref="Kind"/>).
/// RawStage is the effect's raw stage value (meaning depends on the effect). FlaskSlot is 0-4 for a flask effect
/// applied by the player, otherwise -1. Source says whether the player or something else applied it
/// (Mixed when same-named effects from different sources were merged).
/// Entries is how many separate status effects with this name were merged into this one: Stacks is the sum of their
/// charge counts, so Entries = 1 with Stacks = 3 is one effect holding a count of 3, while Entries = 3 with
/// Stacks = 3 is three separate effects.
/// </summary>
public sealed record BuffInfo(
    string Name, float TimeLeft, float TotalTime, int Stacks, bool IsFlask, byte BuffType = 0,
    uint RawStage = 0, short FlaskSlot = -1, BuffSource Source = BuffSource.Unknown, int Entries = 1)
{
    public BuffKind Kind => Enum.IsDefined(typeof(BuffKind), BuffType) ? (BuffKind)BuffType : BuffKind.Unknown;
    public bool IsBuff => Kind == BuffKind.Buff;
    public bool IsDebuff => Kind is BuffKind.Debuff or BuffKind.Hex or BuffKind.Mark;
    public bool IsInternal => Kind == BuffKind.Internal;
}

/// <summary>
/// Walks the game's own pointer chain, read-only:
///   "GameStates" static -> game-state object -> InGameState -> area instance -> local player entity -> components.
/// Everything game-specific comes from offsets.json, and each hop is validated, so a stale offset after a patch
/// shows up as a clear <see cref="Status"/> message instead of garbage values.
/// </summary>
public sealed class GameReader
{
    private readonly MemoryReader _mem;
    private readonly OffsetStore _off;
    private readonly SignatureScanner _scanner;
    private readonly Action<string> _log;

    private int _curStates, _statesArray, _stateStride, _stateCount, _inGameIndex;
    private int _areaInstanceAt, _areaLevel, _areaHash, _localPlayer, _awake, _sleeping;
    private int _mapSize, _nodeLeft, _nodeParent, _nodeRight, _nodeIsNil, _nodeKey, _nodeValue;
    private int _entDetails, _entComponents, _entId, _entValid;
    private int _detName, _detLookup;
    private int _lookNames, _recSize, _recName, _recIndex;
    private int _hdrEntity;
    private int _lifeHealth, _lifeMana, _lifeEs, _vitalTotal, _vitalCurrent;
    private int _playerName, _playerLevel;
    private int? _playerExperience; // optional: older offsets.json files do not have it
    private int _buffsList, _effDef, _effTotal, _effLeft, _effCharges, _effSource, _effStage, _effFlaskSlot, _defName, _defType;
    private const byte FlaskBuffType = 4;
    private const int MaxComponents = 1024; // more than this in an entity's component list means a stale offset
    private const int MaxEffects = 256;     // same for the Buffs component's effect list
    private readonly Dictionary<nint, (string Name, byte Type)> _buffDefCache = new();
    private readonly HashSet<string> _buffIssues = new(); // buff problems currently being reported (guarded by _lock)

    private readonly object _lock = new();
    private readonly object _staticsLock = new(); // signature scans are slow, so they do not hold up the reader's lock
    private readonly Dictionary<nint, Dictionary<string, int>> _componentIndexCache = new();
    private readonly HashSet<string> _failedSignatures = new();
    private nint _gameStatesStatic, _areaChangeStatic;
    private DateTime _nextResolve = DateTime.MinValue;
    private int _lastAreaChange = -1;

    public GameReader(MemoryReader mem, OffsetStore off, SignatureScanner scanner, Action<string> log)
    {
        _mem = mem; _off = off; _scanner = scanner; _log = log;
        LoadOffsets();
    }

    /// <summary>
    /// Re-applies the offsets store after <see cref="OffsetStore.Reload"/>: copies the offsets again, re-runs the
    /// signature scans on next use and drops everything cached from the old layout.
    /// </summary>
    public void ReloadOffsets()
    {
        using (Lock("offset reload"))
        {
            LoadOffsets();
            _gameStatesStatic = 0;
            _areaChangeStatic = 0;
            lock (_staticsLock) _statics.Clear();
            lock (_failedSignatures) _failedSignatures.Clear();
            _componentIndexCache.Clear();
            _buffDefCache.Clear();
            _buffIssues.Clear();
            _nextResolve = DateTime.MinValue;
            _lastAreaChange = -1;
        }
    }

    private void LoadOffsets()
    {
        var off = _off;

        _curStates = off.Offset("GameState", "CurrentStateVector");
        _statesArray = off.Offset("GameState", "StatesArray");
        _stateStride = off.Offset("GameState", "StateStride");
        _stateCount = off.Offset("GameState", "StateCount");
        _inGameIndex = off.Offset("GameState", "InGameStateIndex");

        _areaInstanceAt = off.Offset("InGameState", "AreaInstance");
        _areaLevel = off.Offset("AreaInstance", "AreaLevel");
        _areaHash = off.Offset("AreaInstance", "AreaHash");
        _localPlayer = off.Offset("AreaInstance", "LocalPlayer");
        _awake = off.Offset("AreaInstance", "AwakeEntities");
        _sleeping = off.Offset("AreaInstance", "SleepingEntities");

        _mapSize = off.Offset("StdMap", "Size");
        _nodeLeft = off.Offset("StdMap", "NodeLeft");
        _nodeParent = off.Offset("StdMap", "NodeParent");
        _nodeRight = off.Offset("StdMap", "NodeRight");
        _nodeIsNil = off.Offset("StdMap", "NodeIsNil");
        _nodeKey = off.Offset("StdMap", "NodeKey");
        _nodeValue = off.Offset("StdMap", "NodeValue");

        _entDetails = off.Offset("Entity", "Details");
        _entComponents = off.Offset("Entity", "ComponentList");
        _entId = off.Offset("Entity", "Id");
        _entValid = off.Offset("Entity", "IsValid");
        _detName = off.Offset("EntityDetails", "Name");
        _detLookup = off.Offset("EntityDetails", "ComponentLookup");
        _lookNames = off.Offset("ComponentLookup", "NameIndexVector");
        _recSize = off.Offset("ComponentLookup", "RecordSize");
        _recName = off.Offset("ComponentLookup", "RecordName");
        _recIndex = off.Offset("ComponentLookup", "RecordIndex");
        _hdrEntity = off.Offset("ComponentHeader", "Entity");

        _lifeHealth = off.Offset("Life", "Health");
        _lifeMana = off.Offset("Life", "Mana");
        _lifeEs = off.Offset("Life", "EnergyShield");
        _vitalTotal = off.Offset("Vital", "Total");
        _vitalCurrent = off.Offset("Vital", "Current");
        _playerName = off.Offset("Player", "Name");
        _playerLevel = off.Offset("Player", "Level");
        _playerExperience = off.TryOffset("Player", "Experience");

        _buffsList = off.Offset("Buffs", "StatusEffects");
        _effDef = off.Offset("StatusEffect", "Definition");
        _effTotal = off.Offset("StatusEffect", "TotalTime");
        _effLeft = off.Offset("StatusEffect", "TimeLeft");
        _effCharges = off.Offset("StatusEffect", "Charges");
        _effSource = off.Offset("StatusEffect", "SourceEntityId");
        _effStage = off.Offset("StatusEffect", "RawStage");
        _effFlaskSlot = off.Offset("StatusEffect", "FlaskSlot");
        _defName = off.Offset("BuffDefinition", "Name");
        _defType = off.Offset("BuffDefinition", "BuffType");
    }

    // ---- lock timing -----------------------------------------------------------------------------------------

    private const double SlowLockMs = 20;
    private string _lockHolder = "nothing"; // for the report only: what last took the lock and has not left it

    /// <summary>Told about a wait for the reader's lock, or a hold of it, that took 20 ms or more.</summary>
    public Action<string>? SlowLock { get; set; }

    private LockScope Lock(string who) => new(this, who);

    private readonly struct LockScope : IDisposable
    {
        private readonly GameReader _reader;
        private readonly string _who, _behind, _previous;
        private readonly double _waited;
        private readonly long _entered;

        public LockScope(GameReader reader, string who)
        {
            _reader = reader;
            _who = who;
            _behind = Volatile.Read(ref reader._lockHolder);
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            Monitor.Enter(reader._lock);
            _entered = System.Diagnostics.Stopwatch.GetTimestamp();
            _waited = System.Diagnostics.Stopwatch.GetElapsedTime(start, _entered).TotalMilliseconds;
            _previous = reader._lockHolder; // not "nothing" when this thread already holds the lock
            Volatile.Write(ref reader._lockHolder, who);
        }

        public void Dispose()
        {
            var held = System.Diagnostics.Stopwatch.GetElapsedTime(_entered).TotalMilliseconds;
            Volatile.Write(ref _reader._lockHolder, _previous);
            Monitor.Exit(_reader._lock);
            // Reported after leaving, so that writing the report does not lengthen the hold.
            if (_waited >= SlowLockMs)
                _reader.SlowLock?.Invoke(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{_who} waited {_waited:0} ms, behind {_behind}"));
            if (held >= SlowLockMs)
                _reader.SlowLock?.Invoke(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{_who} held it for {held:0} ms"));
        }
    }

    /// <summary>Human-readable reason for the most recent failure (or "ok").</summary>
    public string Status { get; private set; } = "starting";

    public bool IsResolved => _gameStatesStatic != 0;
    public nint GameStatesStatic => _gameStatesStatic;

    // ---- static addresses ------------------------------------------------------------------------------------

    /// <summary>Finds the static addresses via signatures. Retries every few seconds until it succeeds.</summary>
    public bool EnsureResolved()
    {
        using (Lock("signature resolve"))
        {
            if (_gameStatesStatic != 0) return true;
            if (DateTime.UtcNow < _nextResolve) return false;
            _nextResolve = DateTime.UtcNow.AddSeconds(3);

            _gameStatesStatic = ResolveSignature("GameStates");
            if (_areaChangeStatic == 0) _areaChangeStatic = ResolveSignature("AreaChangeCounter");
            if (_gameStatesStatic == 0) Status = "GameStates signature not resolved (placeholder or outdated pattern)";
            return _gameStatesStatic != 0;
        }
    }

    private readonly Dictionary<string, nint> _statics = new();

    /// <summary>Address found by a named signature (0 if not found); scanned once.</summary>
    public nint StaticAddress(string name)
    {
        lock (_staticsLock)
        {
            if (!_statics.TryGetValue(name, out var address)) _statics[name] = address = ResolveSignature(name);
            return address;
        }
    }

    // offsets.json wins; otherwise GH2's pattern of the same name from GameOffsets.
    // Ignore spaces and casing so "GameStates" matches GH2's "Game States" (and "FileRoot" matches "File Root").
    private SignatureEntry? FindSignature(string name)
    {
        if (_off.Signature(name) is { } own) return own;
        var normalized = name.Replace(" ", "");
        foreach (var p in GameOffsets.StaticOffsetsPatterns.Patterns)
        {
            if (!string.Equals(p.Name.Replace(" ", ""), normalized, StringComparison.OrdinalIgnoreCase)) continue;
            return new SignatureEntry
            {
                Pattern = string.Join(' ', p.Data.Select((b, i) => p.Mask[i] ? b.ToString("X2") : "??")),
                OperandOffset = p.BytesToSkip,
                InstructionLength = p.BytesToSkip + 4,
            };
        }
        return null;
    }

    private nint ResolveSignature(string name)
    {
        var sig = FindSignature(name);
        if (sig is null) { LogOnce(name, $"[sig] {name}: not defined in offsets.json"); return 0; }
        try
        {
            var address = _scanner.FindRipRelative(sig.Pattern, sig.OperandOffset, sig.InstructionLength);
            if (address is null) { LogOnce(name, $"[sig] {name}: NOT FOUND (pattern outdated?)"); return 0; }
            _log($"[sig] {name}: 0x{address.Value:X}");
            return address.Value;
        }
        catch (FormatException) { LogOnce(name, $"[sig] {name}: pattern is still a placeholder."); return 0; }
    }

    private void LogOnce(string key, string message)
    {
        bool first;
        lock (_failedSignatures) first = _failedSignatures.Add(key);
        if (first) _log(message);
    }

    /// <summary>Counter that increases on every area change. Used to drop caches that depend on the area.</summary>
    public int AreaChangeCount => _areaChangeStatic == 0 ? 0 : _mem.Read<int>(_areaChangeStatic);

    private void DropCachesOnAreaChange()
    {
        var counter = AreaChangeCount;
        if (counter == _lastAreaChange) return;
        _lastAreaChange = counter;
        using (Lock("area cache clear")) { _componentIndexCache.Clear(); _buffDefCache.Clear(); }
    }

    // ---- state -> area -> player -----------------------------------------------------------------------------

    public StateInfo? ReadStates()
    {
        if (!EnsureResolved()) return null;

        var stateObject = _mem.ReadPointer(_gameStatesStatic);
        if (stateObject == 0) { Status = "game-state object pointer is null"; return null; }

        var table = stateObject + _statesArray;
        var inGame = _mem.ReadPointer(table + _inGameIndex * _stateStride);
        if (inGame == 0) { Status = "InGameState pointer is null"; return null; }

        // The state stack is a vector of fixed-size records; the first 8 bytes of each is the state pointer.
        var begin = _mem.ReadPointer(stateObject + _curStates);
        var end = _mem.ReadPointer(stateObject + _curStates + 8);
        var count = begin == 0 || end <= begin ? 0 : (int)((end - begin) / _stateStride);
        if (count is < 1 or > 32) { Status = "state stack looks invalid (GameState offsets stale?)"; return null; }

        var inGameActive = false;
        nint top = 0;
        for (var i = 0; i < count; i++)
        {
            top = _mem.ReadPointer(begin + i * _stateStride);
            if (top == inGame) inGameActive = true;
        }

        var kind = GameStateKind.Unknown;
        for (var i = 0; i < _stateCount && i <= (int)GameStateKind.Unknown; i++)
        {
            if (_mem.ReadPointer(table + i * _stateStride) == top) { kind = (GameStateKind)i; break; }
        }
        return new StateInfo(kind, inGameActive, inGame);
    }

    /// <summary>Area instance pointer, or 0 when not in a game area (menus, loading screens).</summary>
    public nint ReadAreaInstance()
    {
        var states = ReadStates();
        if (states is null) return 0;
        if (!states.InGameActive) { Status = $"not in game (state: {states.Current})"; return 0; }
        var area = _mem.ReadPointer(states.InGameState + _areaInstanceAt);
        if (area == 0) Status = "area instance pointer is null";
        return area;
    }

    public AreaSummary? ReadAreaSummary()
    {
        var area = ReadAreaInstance();
        if (area == 0) return null;
        return new AreaSummary(area, _mem.Read<byte>(area + _areaLevel), _mem.Read<uint>(area + _areaHash));
    }

    public nint ReadLocalPlayer()
    {
        var area = ReadAreaInstance();
        if (area == 0) return 0;
        var player = _mem.ReadPointer(area + _localPlayer);
        if (player == 0) Status = "local player pointer is null (still loading?)";
        return player;
    }

    // ---- entities --------------------------------------------------------------------------------------------

    /// <summary>Number of entries in the awake / sleeping entity maps.</summary>
    public (int Awake, int Sleeping) ReadEntityCounts()
    {
        var area = ReadAreaInstance();
        if (area == 0) return (0, 0);
        return (_mem.Read<int>(area + _awake + _mapSize), _mem.Read<int>(area + _sleeping + _mapSize));
    }

    /// <summary>Walks the entity std::map (a red-black tree). Debug-grade speed: several reads per node.</summary>
    public IEnumerable<(uint Id, nint Entity)> EnumerateEntities(bool sleeping = false, int maxNodes = 20_000)
    {
        var area = ReadAreaInstance();
        if (area == 0) yield break;

        var map = area + (sleeping ? _sleeping : _awake);
        var head = _mem.ReadPointer(map);
        var size = _mem.Read<int>(map + _mapSize);
        if (head == 0 || size <= 0 || size > maxNodes) yield break;

        var root = _mem.ReadPointer(head + _nodeParent);
        var stack = new Stack<nint>();
        var visited = new HashSet<nint>();
        stack.Push(root);

        // Each node is read in one call: one call per field would be five per entity.
        var block = new byte[Math.Max(Math.Max(_nodeLeft, _nodeRight) + 8, Math.Max(_nodeValue + 8, Math.Max(_nodeKey + 4, _nodeIsNil + 1)))];

        while (stack.Count > 0 && visited.Count < maxNodes)
        {
            var node = stack.Pop();
            if (node == 0 || !visited.Add(node)) continue;
            if (!_mem.TryReadInto(node, block) || block[_nodeIsNil] != 0) continue;

            var left = (nint)BitConverter.ToInt64(block, _nodeLeft);
            var right = (nint)BitConverter.ToInt64(block, _nodeRight);
            yield return (BitConverter.ToUInt32(block, _nodeKey), (nint)BitConverter.ToInt64(block, _nodeValue));
            stack.Push(left);
            stack.Push(right);
        }
    }

    public EntityView? ReadEntity(nint address)
    {
        if (address == 0) return null;
        var details = _mem.ReadPointer(address + _entDetails);
        if (details == 0) return null;

        var components = new Dictionary<string, nint>();
        var lookup = _mem.ReadPointer(details + _detLookup);
        var index = lookup == 0 ? null : GetComponentIndex(lookup);
        var list = _mem.ReadStdVector<nint>(address + _entComponents, MaxComponents);
        if (list.Length > MaxComponents) return null;
        if (index is not null)
        {
            foreach (var (name, i) in index)
                if (i >= 0 && i < list.Length && list[i] != 0) components[name] = list[i];
        }

        var validByte = _mem.Read<byte>(address + _entValid);
        return new EntityView
        {
            Address = address,
            Id = _mem.Read<uint>(address + _entId),
            IsValid = (validByte & 0x01) == 0, // bit 0 set means invalid
            Path = _mem.ReadStdWString(details + _detName),
            Components = components,
        };
    }

    private Dictionary<string, int>? GetComponentIndex(nint lookup)
    {
        using (Lock("component index"))
        {
            if (_componentIndexCache.TryGetValue(lookup, out var cached)) return cached;
            if (_componentIndexCache.Count > 512) _componentIndexCache.Clear();

            var begin = _mem.ReadPointer(lookup + _lookNames);
            var end = _mem.ReadPointer(lookup + _lookNames + 8);
            if (begin == 0 || end <= begin) return null;
            var count = (int)((end - begin) / _recSize);
            if (count is <= 0 or > 512) return null;

            var map = new Dictionary<string, int>(count);
            for (var i = 0; i < count; i++)
            {
                var record = begin + i * _recSize;
                var name = _mem.ReadUtf8(_mem.ReadPointer(record + _recName), 64);
                var slot = _mem.Read<int>(record + _recIndex);
                if (name.Length > 0 && slot >= 0) map[name] = slot;
            }
            if (map.Count == 0) return null;
            _componentIndexCache[lookup] = map;
            return map;
        }
    }

    // ---- local player ----------------------------------------------------------------------------------------

    /// <summary>
    /// Reads the local player's vitals. Returns null (and sets <see cref="Status"/>) if any validation fails,
    /// including a Life component that does not point back at the player entity.
    /// </summary>
    public EntityInfo? ReadLocalPlayerInfo()
    {
        if (!EnsureResolved()) return null;
        DropCachesOnAreaChange();

        var address = ReadLocalPlayer();
        if (address == 0) return null;

        var entity = ReadEntity(address);
        if (entity is null) { Status = "could not read the player entity (Entity offsets stale?)"; return null; }
        if (!entity.IsValid) { Status = "player entity is flagged invalid"; return null; }
        if (!entity.TryGetComponent("Life", out var life)) { Status = "player entity has no Life component (lookup offsets stale?)"; return null; }
        if (_mem.ReadPointer(life + _hdrEntity) != address) { Status = "Life component does not point back at the player entity"; return null; }

        var (healthCur, healthMax) = ReadVital(life + _lifeHealth);
        var (manaCur, manaMax) = ReadVital(life + _lifeMana);
        var (esCur, esMax) = ReadVital(life + _lifeEs);
        if (healthMax is <= 0 or > 10_000_000) { Status = $"implausible max life ({healthMax}); Vital offsets stale?"; return null; }

        var name = string.Empty;
        var level = 0;
        uint experience = 0;
        if (entity.TryGetComponent("Player", out var player))
        {
            name = _mem.ReadStdWString(player + _playerName, 64);
            level = _mem.Read<byte>(player + _playerLevel);
            if (_playerExperience is { } xp) experience = _mem.Read<uint>(player + xp);
        }

        Status = "ok";
        return new EntityInfo(address, healthCur, healthMax, manaCur, manaMax, true, esCur, esMax, name, level, experience);
    }

    // ---- buffs -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Reads the local player's active buffs and debuffs from the Buffs component. Same-named effects are merged
    /// (stacks added, longest time left kept). Returns null while the player is unavailable.
    /// </summary>
    public List<BuffInfo>? ReadPlayerBuffs()
    {
        if (!EnsureResolved()) return null;
        DropCachesOnAreaChange();

        var address = ReadLocalPlayer();
        if (address == 0) return null;

        var entity = ReadEntity(address);
        if (entity is null || !entity.IsValid) return null;
        if (!entity.TryGetComponent("Buffs", out var buffs))
        {
            // If the player's other components resolved but Buffs did not, the component name or lookup probably
            // changed. Without any Life component the entity is just not ready, which is not worth reporting.
            SetBuffIssue("no-component", entity.TryGetComponent("Life", out _)
                ? "[buffs] the player entity has no Buffs component although its other components were found (component list changed?)"
                : null);
            return new List<BuffInfo>();
        }
        SetBuffIssue("no-component", null);

        var effects = _mem.ReadStdVector<nint>(buffs + _buffsList, MaxEffects);
        if (effects.Length > MaxEffects)
        {
            SetBuffIssue("implausible-count",
                $"[buffs] the effect list looks implausible (more than {MaxEffects} entries); Buffs.StatusEffects offset is probably stale");
            return null;
        }
        SetBuffIssue("implausible-count", null);

        var byName = new Dictionary<string, BuffInfo>();
        var unnamed = 0;
        var playerId = entity.Id;
        foreach (var effect in effects)
        {
            if (effect == 0) continue;
            var definition = _mem.ReadPointer(effect + _effDef);
            if (definition == 0) continue;

            var (name, type) = GetBuffDefinition(definition);
            if (name.Length == 0) { unnamed++; continue; }

            var total = _mem.Read<float>(effect + _effTotal);
            var left = _mem.Read<float>(effect + _effLeft);
            var charges = _mem.Read<short>(effect + _effCharges);
            var stacks = charges > 0 ? charges : 1;

            var sourceId = _mem.Read<uint>(effect + _effSource);
            var rawStage = _mem.Read<uint>(effect + _effStage);
            var source = sourceId == 0 ? BuffSource.Unknown
                       : sourceId == playerId ? BuffSource.Self
                       : BuffSource.Other;

            // The flask slot only means something for a flask effect that the player applied.
            var isFlask = type == FlaskBuffType;
            short flaskSlot = -1;
            if (isFlask && source == BuffSource.Self)
            {
                var slot = _mem.Read<short>(effect + _effFlaskSlot);
                if (slot is >= 0 and < 5) flaskSlot = slot;
            }

            if (byName.TryGetValue(name, out var existing))
            {
                // Keep the longest time left, together with the total time and stage of that same effect.
                var longer = left > existing.TimeLeft;
                byName[name] = existing with
                {
                    Stacks = existing.Stacks + stacks,
                    TimeLeft = longer ? left : existing.TimeLeft,
                    TotalTime = longer ? total : existing.TotalTime,
                    RawStage = longer ? rawStage : existing.RawStage,
                    FlaskSlot = existing.FlaskSlot >= 0 ? existing.FlaskSlot : flaskSlot,
                    Source = existing.Source == source ? source : BuffSource.Mixed,
                    Entries = existing.Entries + 1,
                };
            }
            else
                byName[name] = new BuffInfo(name, left, total, stacks, isFlask, type, rawStage, flaskSlot, source);
        }

        // Effects were read but none had a readable name: the definition/name offsets are probably stale.
        SetBuffIssue("unreadable-names", byName.Count == 0 && unnamed > 0
            ? $"[buffs] {unnamed} effect(s) were read but none had a readable name; BuffDefinition.Name offset is probably stale"
            : null);

        return byName.Values.OrderByDescending(b => b.IsFlask).ThenBy(b => b.Name).ToList();
    }

    /// <summary>
    /// Reports a buff-reading problem once when it starts, and again only if it clears and comes back.
    /// Pass null as the message to say the problem is not present. Does not touch <see cref="Status"/>.
    /// </summary>
    private void SetBuffIssue(string key, string? message)
    {
        bool report;
        using (Lock("buff issue report"))
        {
            if (message is null) { _buffIssues.Remove(key); return; }
            report = _buffIssues.Add(key);
        }
        if (report) _log(message);
    }

    private (string Name, byte Type) GetBuffDefinition(nint definition)
    {
        using (Lock("buff definition"))
        {
            if (_buffDefCache.TryGetValue(definition, out var cached)) return cached;
            if (_buffDefCache.Count > 1024) _buffDefCache.Clear();

            var name = _mem.ReadUtf16(_mem.ReadPointer(definition + _defName), 64);
            if (name.Any(char.IsControl)) name = string.Empty; // garbage: not a real name
            var type = _mem.Read<byte>(definition + _defType);
            if (name.Length > 0) _buffDefCache[definition] = (name, type);
            return (name, type);
        }
    }

    private (int Current, int Total) ReadVital(nint vital) =>
        (_mem.Read<int>(vital + _vitalCurrent), _mem.Read<int>(vital + _vitalTotal));
}
