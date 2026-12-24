using System.Globalization;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Diagnostics;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;
using Poe2Overlay.Core.Plugins;
using Poe2Overlay.Core.Updates;
using Poe2Overlay.Host;

var logBuffer = new LogBuffer(200);
void LogLine(string message)
{
    logBuffer.Add(message);
    Console.WriteLine(message);
}

var baseDir = AppContext.BaseDirectory;
var offsets = OffsetStore.Load(Path.Combine(baseDir, "config", "offsets.json"));
var dataDirectory = ResolveDataDirectory();
LogLine($"Plugin data folder: {dataDirectory}");

LogLine($"Offsets file game version: {offsets.GameVersion}");
LogLine($"Waiting for {string.Join(" / ", offsets.ProcessNames)}...");
GameProcess? game;
var accessDeniedLogged = false;
while ((game = GameProcess.Attach(offsets.ProcessNames)) is null)
{
    if (GameProcess.LastAttachAccessDenied && !accessDeniedLogged)
    {
        accessDeniedLogged = true;
        var procName = GameProcess.LastAttachAccessDeniedProcess ?? "the game";
        LogLine($"[attach] Access denied opening {procName}. If the game is running elevated, restart Poe2Overlay.Host as Administrator.");
    }
    Thread.Sleep(1000);
}
LogLine($"Attached to {game.Process.ProcessName}. Base 0x{game.BaseAddress:X}, size 0x{game.ModuleSize:X}");
var gamePatched = false;
CheckGameBuild();

var memory = new MemoryReader(game);
var gameFolder = Path.GetDirectoryName(game.MainModule.FileName);
Poe2Overlay.Core.Interaction.InputControl.Shared.SetGame(game.Process.Id, gameFolder);
memory.SetWriteGate(Poe2Overlay.Core.Interaction.InputControl.Shared.TryPluginAction);
var signatures = new SignatureScanner(game);

GameReader reader;
EntityScanner entityScanner;
try
{
    reader = new GameReader(memory, offsets, signatures, LogLine);
    entityScanner = new EntityScanner(game, memory, offsets); // debug heap scan only
}
catch (KeyNotFoundException ex)
{
    LogLine($"offsets.json is incomplete: {ex.Message}");
    return;
}

// Resolve the signatures once now so a bad or outdated pattern is reported right away.
// If it fails, the tick loop below keeps retrying every few seconds.
reader.EnsureResolved();

var tracker = new PlayerTracker(reader, LogLine);
var controller = new GameController(memory, offsets, reader, tracker, dataDirectory, LogLine);
controller.GearChanged += c => LogLine($"[gear] {c.Slot}: 0x{c.OldItem:X} -> 0x{c.NewItem:X}");
controller.WeaponSetChanged += set => LogLine($"[gear] weapon set {set}");
Poe2Overlay.Core.Entities.Components.StatNames.TryLoad(Path.Combine(dataDirectory, "stat_names.json"), LogLine);
RePoEData.LoadFromDirectory(Path.Combine(dataDirectory, "repoe"), LogLine);
var updates = args.Contains("--no-update-check") ? null : new UpdateChecker(dataDirectory, LogLine);
if (updates is not null) _ = Task.Run(updates.CheckAsync);
var ctx = new PluginContext
{
    Memory = memory,
    Offsets = offsets,
    Player = tracker,
    Game = reader,
    DataDirectory = dataDirectory,
    Log = LogLine,
    Controller = controller,
};

var pluginsDir = Path.Combine(baseDir, "plugins");
var loader = new PluginLoader();
// Temporary slow-work log in data/performance.log. Set to false to turn it off.
const bool LogSpikes = true;
var spikes = LogSpikes ? new SpikeLog(Path.Combine(dataDirectory, "performance.log")) : null;
if (spikes is not null)
{
    controller.AreaChanged += _ => spikes.NoteAreaChange();
    controller.Timed = (name, ms, gc) => spikes.Report($"core: {name}", ms, SpikeLog.TickLimitMs, gc, name switch
    {
        "Entities" => $"reading the entity list ({controller.EntityCount} entities)",
        "Slow reads" => controller.SlowReadDetail,
        _ => "camera and UI reads",
    });
    loader.Timed = (plugin, phase, ms, gc) => spikes.Report($"plugin: {plugin} {phase}", ms,
        phase == "Render" ? SpikeLog.DrawLimitMs : SpikeLog.TickLimitMs, gc,
        phase == "Render" ? "the plugin's drawing code" : "the plugin's update code, including game reads it makes");
    controller.TerrainRead = ms =>
        spikes.Note(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"terrain: read in {ms:0} ms (in the background)"));
    reader.SlowLock = detail => spikes.Note($"lock: {detail}");
    game!.SlowRead = (ms, bytes) => spikes.Note(string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"memory: one read of {bytes} bytes took {ms:0} ms (thread {Environment.CurrentManagedThreadId})"));
    controller.BackgroundGearRead = (read, compare) =>
    {
        if (read + compare >= SpikeLog.TickLimitMs)
            spikes.Note(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"gear: inventories read in {read:0} ms, compared in {compare:0} ms (in the background)"));
    };
    SettingsStore.Saved = (file, ms, changes) =>
        spikes.Note(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"settings: wrote {file} in {ms:0} ms ({changes})"));
}
// Plugins stay unloaded until 'verify' passes on this build. Set to false to remove the gate.
const bool RequireVerifiedBuild = true;
var gate = new PluginGate(RequireVerifiedBuild && !args.Contains("--no-plugin-gate"),
    Path.Combine(dataDirectory, "verified-build.txt"), BuildFingerprint());
spikes?.NotePluginsLoaded();
if (gate.IsOpen) loader.LoadFromCollectible(pluginsDir, ctx);
else LogLine("[gate] plugins are not loaded: this game build and these offsets have not passed 'verify' yet.");
OverlayMenu menu = null!;
void RenderPlugins(IOverlayCanvas canvas)
{
    menu.ApplyPanelScale(GameProcess.GetMonitorSize(game!.GetWindowHandle()), canvas.ScreenSize);
    // Also scales any ImGui windows and text that plugins create themselves.
    using var scope = canvas.SupportsImGui ? ImGuiScale.Push(HudScale.Ratio(canvas.ScreenSize).Y) : null;
    loader.Render(canvas);
}
void ReloadPluginsCommand()
{
    if (!game!.IsAlive) { LogLine("[plugin] the game is closed; plugins stay unloaded."); return; }
    if (!gate.IsOpen) { LogLine("[gate] plugins stay unloaded until 'verify' passes."); return; }
    LogLine("[plugin] reloading plugins...");
    spikes?.NotePluginsLoaded();
    loader.ReloadCollectible(pluginsDir, ctx, beforeUnload: () => menu?.SaveAll(), afterUnload: controller.ResetRequests);
    LogLine($"[plugin] reload complete ({loader.Plugins.Count} plugins loaded).");
}
controller.TimingsExpired = loader.ResetTimings;
var diagContext = new OverlayDiagnosticsContext
{
    Logs = logBuffer,
    StatusText = () => $"Offsets: {offsets.GameVersion}  |  Game: {reader.Status}"
        + (gamePatched ? "  |  Game patched: check verify" : "")
        + (gate.IsOpen ? "" : "  |  Plugins locked until 'verify' passes")
        + (updates?.PendingCount > 0 ? "  |  Updates: type 'updates'" : ""),
    ReloadOffsets = ReloadOffsetsCommand,
    ReloadPlugins = ReloadPluginsCommand,
    CoreTimings = () => controller.TimingSummary,
    ResetCoreTimings = controller.ResetTimings,
};
menu = new OverlayMenu(() => loader.Plugins, dataDirectory, LogLine, loader, diagContext);
var crashes = new CrashLog(dataDirectory);
crashes.Start(LogLine);
CrashSave.Install(menu.SaveAll, crashes);

// Optional debounced watcher for automatic hot-reload when plugin DLLs are rebuilt.
using FileSystemWatcher? pluginWatcher = Directory.Exists(pluginsDir)
    ? new FileSystemWatcher(pluginsDir, "*.dll")
    {
        IncludeSubdirectories = true,
        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        EnableRaisingEvents = true,
    }
    : null;
var autoReloadGate = new object();
System.Threading.Timer? autoReloadTimer = null;
void ScheduleAutoReload(object sender, FileSystemEventArgs e)
{
    if (!menu.AutoReloadPlugins) return;
    lock (autoReloadGate)
    {
        autoReloadTimer?.Dispose();
        autoReloadTimer = new System.Threading.Timer(_ =>
        {
            if (!menu.AutoReloadPlugins) return;
            try { ReloadPluginsCommand(); }
            catch (Exception ex) { LogLine($"[plugin] auto-reload failed: {ex.Message}"); }
        }, null, 600, Timeout.Infinite);
    }
}
if (pluginWatcher is not null)
{
    pluginWatcher.Changed += ScheduleAutoReload;
    pluginWatcher.Created += ScheduleAutoReload;
    pluginWatcher.Renamed += ScheduleAutoReload;
}

var lastEntities = new List<EntityInfo>();
var snapshot = new List<(string Label, nint Address, byte[] Data)>(); // used by the snap / diff commands
var lastUiHoverSnap = new Dictionary<string, nint>(StringComparer.Ordinal);

// ---- Command prompt (read-only helpers for exploring the game) ----
// After a patch, or while plugins are locked, run 'verify' by itself once the character can be read.
if (gamePatched || !gate.IsOpen) _ = Task.Run(async () =>
{
    for (var second = 0; game.IsAlive; second++)
    {
        if (reader.EnsureResolved() && reader.ReadLocalPlayer() != 0) break;
        if (second == 120) LogLine($"[build] still no readable character ({reader.Status}). If you are in game, run 'state' and 'player'.");
        await Task.Delay(1000);
    }
    if (!game.IsAlive) return;
    await Task.Delay(5000); // let the area finish loading
    LogLine("[build] running 'verify' for this build.");
    try { VerifyCommand(); }
    catch (Exception ex) { LogLine($"[build] verify failed: {ex.Message}"); }
});

var commandThread = new Thread(() => RunCommands()) { IsBackground = true };
commandThread.Start();

void RunCommands()
{
    Console.WriteLine();
    PrintHelp();
    while (true)
    {
        var line = Console.ReadLine();
        if (line is null) return;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) continue;
        try
        {
            switch (parts[0].ToLowerInvariant())
            {
                case "stamp": StampCommand(parts); break;
                case "updates": UpdatesCommand(parts); break;
                case "base": Console.WriteLine($"Base 0x{game!.BaseAddress:X}, size 0x{game.ModuleSize:X}"); break;
                case "state": StateCommand(); break;
                case "verify": VerifyCommand(); break;
                case "player": PlayerCommand(); break;
                case "buffs": BuffsCommand(); break;
                case "ebuffs": EntityBuffsCommand(parts); break;
                case "stats": StatsCommand(parts); break;
                case "skills": SkillsCommand(parts); break;
                case "glory": GloryCommand(parts); break;
                case "mods": ModsCommand(parts); break;
                case "baseprobe": BaseProbeCommand(parts); break;
                case "plugins": PluginsCommand(parts); break;
                case "reloadoffsets": ReloadOffsetsCommand(); break;
                case "repoe": RepoeCommand(parts); break;
                case "serverdata":
                case "inventory": InventoryCommand(parts); break;
                case "inspect": InspectCommand(parts); break;
                case "uihover": UiHoverCommand(parts); break;
                case "entities": EntitiesCommand(parts); break;
                case "heapscan": HeapScanCommand(); break;
                case "unique": UniqueCommand(parts); break;
                case "read": ReadCommand(parts); break;
                case "snap": SnapCommand(parts); break;
                case "diff": DiffCommand(parts); break;
                default: PrintHelp(); break;
            }
        }
        catch (Exception ex) { Console.WriteLine($"Error: {ex.Message}"); }
    }
}

void PrintHelp() => Console.WriteLine(
    "Commands:  verify | state | player | buffs | ebuffs [hexaddr] | stats [max] | skills | glory [hexid] | mods [hexaddr] | baseprobe <hexaddr> | plugins [reload|resetall|reset <name>] | reloadoffsets\n" +
    "           repoe [area|item|buff <id>] | serverdata | inventory [id] | inspect <worlditems|shrines|portals|actor|monoliths|doors> | uihover [sec]\n" +
    "           updates [seen] | entities [max] | heapscan | unique [hexaddr] | read <hexaddr> <int|uint|long|float|ptr|str16|str8> | base | stamp [version]\n" +
    "           snap <component|all|0xaddr> [bytes] | diff [up]    (find which field changes in game, for example experience)");

string Rva(nint address)
{
    var rva = (long)address - (long)game!.BaseAddress;
    return rva >= 0 && rva < game.ModuleSize ? $"module+0x{rva:X}" : "-";
}

void StateCommand()
{
    if (!reader.EnsureResolved()) { Console.WriteLine($"Not resolved yet: {reader.Status}"); return; }
    Console.WriteLine($"GameStates static: 0x{reader.GameStatesStatic:X} ({Rva(reader.GameStatesStatic)})");
    var states = reader.ReadStates();
    if (states is null) { Console.WriteLine($"States unavailable: {reader.Status}"); return; }
    Console.WriteLine($"Current state: {states.Current}   in-game active: {states.InGameActive}   InGameState: 0x{states.InGameState:X}");
    var area = reader.ReadAreaSummary();
    if (area is null) { Console.WriteLine($"No area: {reader.Status}"); return; }
    Console.WriteLine($"Area instance: 0x{area.AreaInstance:X}   level {area.Level}   hash 0x{area.Hash:X}   area changes: {reader.AreaChangeCount}");
    var worldArea = WorldAreaReader.ReadFromInGameState(memory, states.InGameState);
    Console.WriteLine(worldArea is null
        ? "WorldArea: unavailable (offset did not validate)"
        : $"WorldArea: {worldArea.Name} ({worldArea.Id})   act {worldArea.Act}   lvl {worldArea.AreaLevel}   town {worldArea.IsTown}   map {worldArea.IsMapArea}   waypoint {worldArea.HasWaypoint}{(worldArea.Tags is { Count: > 0 } t ? $"   tags [{string.Join(", ", t)}]" : "")}");
    var (awake, sleeping) = reader.ReadEntityCounts();
    Console.WriteLine($"Entities: {awake} awake, {sleeping} sleeping");
}

void PlayerCommand()
{
    var address = reader.ReadLocalPlayer();
    if (address == 0) { Console.WriteLine($"No local player: {reader.Status}"); return; }
    var entity = reader.ReadEntity(address);
    if (entity is null) { Console.WriteLine("Could not read the player entity."); return; }
    Console.WriteLine($"Player entity 0x{address:X}  id {entity.Id}  valid {entity.IsValid}");
    Console.WriteLine($"Path: {entity.Path}");
    Console.WriteLine($"{entity.Components.Count} components:");
    foreach (var (name, component) in entity.Components.OrderBy(c => c.Value))
        Console.WriteLine($"  {name,-28} 0x{component:X}");
    var info = tracker.Current;
    Console.WriteLine(info is null
        ? $"Vitals unavailable: {reader.Status}"
        : $"{info.Name} lvl {info.Level}   life {info.LifeCurrent}/{info.LifeMax}   mana {info.ManaCurrent}/{info.ManaMax}   es {info.EsCurrent}/{info.EsMax}");
}

void BuffsCommand()
{
    var buffs = reader.ReadPlayerBuffs();
    if (buffs is null) { Console.WriteLine($"Buffs unavailable: {reader.Status}"); return; }
    Console.WriteLine($"{buffs.Count} active effects:");
    foreach (var b in buffs)
        Console.WriteLine($"  {b.Name,-40} left {Seconds(b.TimeLeft),8}   total {Seconds(b.TotalTime),8}   x{b.Stacks} ({b.Entries} {(b.Entries == 1 ? "entry" : "entries")})   type {b.BuffType}   stage {b.RawStage}   source {b.Source}{(b.IsFlask ? $"   flask slot {b.FlaskSlot}" : "")}");
}

// Buffs of one entity: the hovered one by default, or any entity address from the entities command.
void EntityBuffsCommand(string[] parts)
{
    var wanted = parts.Length > 1 ? (nint)Convert.ToInt64(parts[1].Replace("0x", ""), 16) : controller.HoveredEntity?.Address ?? 0;
    if (wanted == 0) { Console.WriteLine("Hover an entity in game, or pass its address (see the entities command)."); return; }
    var entity = controller.EntityList.FirstOrDefault(e => e.Address == wanted);
    if (entity is null) { Console.WriteLine($"No awake entity at 0x{wanted:X}."); return; }
    var buffs = entity.GetComponent<Poe2Overlay.Core.Entities.Components.Buffs>();
    if (buffs is null) { Console.WriteLine($"{entity.Path} has no Buffs component."); return; }
    var list = buffs.StatusEffects;
    Console.WriteLine($"{entity.Path}: {list.Count} effects");
    foreach (var b in list)
        Console.WriteLine($"  {b.Name,-40} left {Seconds(b.TimeLeft),8}   total {Seconds(b.TotalTime),8}   x{b.Stacks}   type {b.BuffType}   stage {b.RawStage}   source id {b.SourceEntityId}");
}

// Player stats as (key, value) pairs; names appear when data/stat_names.json is present.
void StatsCommand(string[] parts)
{
    var max = parts.Length > 1 && int.TryParse(parts[1], out var m) ? m : 40;
    var player = controller.Player;
    if (player is null)
    {
        var addr = reader.ReadLocalPlayer();
        var view = addr != 0 ? reader.ReadEntity(addr) : null;
        if (view is not null)
        {
            var snap = new Poe2Overlay.Core.Entities.EntitySnapshot(addr, view.Id, view.Path, view.IsValid, System.Numerics.Vector3.Zero, view.Components);
            player = new Poe2Overlay.Core.Entities.Entity(snap, memory!);
        }
    }
    if (player is null) { Console.WriteLine($"Local player unavailable: {reader.Status}"); return; }
    var stats = player.GetComponent<Poe2Overlay.Core.Entities.Components.Stats>();
    if (stats is null) { Console.WriteLine($"Player entity 0x{player.Address:X} has no Stats component ({player.Snapshot.Components.Count} components)."); return; }
    var byItems = stats.StatsChangedByItems;
    var byBuffs = stats.StatsChangedByBuffsAndActions;
    Console.WriteLine($"Stats 0x{stats.Address:X}: {byItems.Count} stats from items, {byBuffs.Count} from buffs/actions; weapon set {stats.CurrentWeaponIndex}; shapeshifted {stats.IsShapeshifted}; {Poe2Overlay.Core.Entities.Components.StatNames.Count} names loaded");
    foreach (var (label, list) in new[] { ("items", byItems), ("buffs/actions", byBuffs) })
    {
        Console.WriteLine($"-- {label} (first {max})");
        foreach (var (key, value) in list.Take(max))
            Console.WriteLine($"  {key,6}  {value,10}  {Poe2Overlay.Core.Entities.Components.StatNames.NameOf(key) ?? ""}");
    }
}

void RepoeCommand(string[] parts)
{
    if (parts.Length >= 3 && parts[1].Equals("area", StringComparison.OrdinalIgnoreCase))
    {
        var id = parts[2];
        Console.WriteLine(RePoEData.TryGetWorldArea(id, out var area)
            ? $"{area.Name} ({area.Id})   act {area.Act}   lvl {area.AreaLevel}   town {area.IsTown}   waypoint {area.HasWaypoint}   tags [{string.Join(", ", area.Tags)}]"
            : $"No RePoE world area found for '{id}'.");
        return;
    }

    if (parts.Length >= 3 && parts[1].Equals("item", StringComparison.OrdinalIgnoreCase))
    {
        var id = parts[2];
        Console.WriteLine(RePoEData.TryGetBaseItem(id, out var item)
            ? $"{item.Name} ({item.Id})   class {item.ItemClass}   {item.InventoryWidth}x{item.InventoryHeight}   drop lvl {item.DropLevel}   tags [{string.Join(", ", item.Tags)}]"
            : $"No RePoE base item found for '{id}'.");
        return;
    }

    if (parts.Length >= 3 && parts[1].Equals("buff", StringComparison.OrdinalIgnoreCase))
    {
        var id = parts[2];
        Console.WriteLine(RePoEData.TryGetBuff(id, out var buff)
            ? $"{buff.Name} ({buff.Id})   category {buff.Category}   invisible {buff.Invisible}   removable {buff.Removable}   stats [{string.Join(", ", buff.Stats)}]\n  {buff.Description}"
            : $"No RePoE buff found for '{id}'.");
        return;
    }

    Console.WriteLine($"RePoE loaded: {RePoEData.WorldAreas.Count} world areas, {RePoEData.BaseItems.Count} base items, {RePoEData.Buffs.Count} buffs.");
    if (RePoEData.WorldAreas.Count == 0 && RePoEData.BaseItems.Count == 0 && RePoEData.Buffs.Count == 0)
        Console.WriteLine("Run scripts/update-repoe.ps1 to download RePoE PoE2 JSON files into data/repoe/.");
}

void InventoryCommand(string[] p)
{
    var sd = ServerDataReader.Read(memory!, reader!);
    if (sd is null) { Console.WriteLine($"ServerData unavailable: {reader!.Status}"); return; }

    Console.WriteLine($"ServerData: 0x{sd.Address:X}   PlayerServerData[0]: 0x{sd.PlayerServerDataAddress:X}   Inventories: {sd.Inventories.Count}");
    int? filterId = p.Length > 1 && int.TryParse(p[1], out var id) ? id : null;

    foreach (var inv in sd.Inventories)
    {
        if (filterId is not null && inv.InventoryId != filterId.Value) continue;
        var invName = Enum.IsDefined(typeof(InventoryId), inv.InventoryId) ? $" ({(InventoryId)inv.InventoryId})" : "";
        Console.WriteLine($"  Inv {inv.InventoryId,3}{invName}: 0x{inv.Address:X}  {inv.Columns}x{inv.Rows}  items={inv.Items.Count}  req={inv.ServerRequestCounter}");
        if (filterId is null && inv.Items.Count == 0) continue;
        foreach (var item in inv.Items)
        {
            var extra = "";
            if (item.StackSize > 0) extra += $" stack={item.StackSize}";
            if (item.Charges > 0 || item.ChargesPerUse > 0) extra += $" charges={item.Charges}/{item.ChargesPerUse}";
            if (item.RePoE is not null) extra += $" [{item.RePoE.ItemClass}]";
            var label = item.DisplayName.Length > 0 ? item.DisplayName : item.Path;
            Console.WriteLine($"    ({item.SlotX},{item.SlotY})-({item.EndX},{item.EndY}) {label}{extra}  item=0x{item.ItemEntityAddress:X}");
        }
    }
}

void SkillsCommand(string[] parts)
{
    var player = controller!.Player;
    if (player is null)
    {
        var addr = reader.ReadLocalPlayer();
        var view = addr != 0 ? reader.ReadEntity(addr) : null;
        if (view is not null)
        {
            var snap = new Poe2Overlay.Core.Entities.EntitySnapshot(addr, view.Id, view.Path, view.IsValid, System.Numerics.Vector3.Zero, view.Components);
            player = new Poe2Overlay.Core.Entities.Entity(snap, memory!);
        }
    }
    if (player is null) { Console.WriteLine("Local player not available."); return; }
    var actor = player.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>();
    if (actor is null) { Console.WriteLine("Player has no Actor component."); return; }

    if (parts.Length > 1 && parts[1].Equals("raw", StringComparison.OrdinalIgnoreCase))
    {
        ProbeSkillsRaw(actor);
        return;
    }
    if (parts.Length > 1 && parts[1].Equals("dump", StringComparison.OrdinalIgnoreCase))
    {
        if (parts.Length > 2) DumpSkill(actor, parts[2]);
        else Console.WriteLine("Usage: skills dump <name>   (internal name, for example MoltenForge)");
        return;
    }

    var skills = actor.ActiveSkills;
    Console.WriteLine($"Active skills ({skills.Count}):");
    foreach (var s in skills)
    {
        var label = s.DisplayedName.Length > 0 ? s.DisplayedName : s.InternalName;
        if (s.InternalName.Length > 0 && s.InternalName != label) label += $" [{s.InternalName}]";
        var fromRow = s.SkillLevel > 0
            ? $"cast={s.CastTimeMs}ms  gem={s.IsGem}  support={s.IsSupport}"
            : "cast=-  gem=-  support=-";
        Console.WriteLine($"  lvl {(s.SkillLevel > 0 ? s.SkillLevel.ToString() : "-"),2}  {label,-48} id={s.SkillId}  info=0x{s.IdAndEquipmentInfo:X8}  uses={s.TotalUses}  cd={s.CooldownMs}ms  {fromRow}");
    }

    var cds = actor.Cooldowns;
    Console.WriteLine($"Cooldowns ({cds.Count}):");
    foreach (var c in cds)
        Console.WriteLine($"  {skills.FirstOrDefault(s => s.IdAndEquipmentInfo == c.IdAndEquipmentInfo)?.DisplayedName ?? "?",-32} datId=0x{(uint)c.ActiveSkillsDatId:X8}  active={c.ActiveCooldownCount}/{c.MaxUses}  total={c.TotalCooldownTimeMs}ms  cannotUse={c.CannotBeUsed}");
}

// Read-only test of the unverified Glory layout in docs/glory-notes.md. The numbers stay here, not in offsets.json,
// until they are confirmed in game.
void GloryCommand(string[] parts)
{
    const int ListAt = 0x58, EntrySize = 16, MapAt = 0x168, KeyAt = 0x20, ValueAt = 0x3C, MaxEntries = 256, MaxNodes = 1024;

    var componentId = 0xB6A6;
    if (parts.Length > 1)
    {
        var text = parts[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? parts[1][2..] : parts[1];
        if (!ushort.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var given))
        {
            Console.WriteLine("Usage: glory [hexid]   (component id, default B6A6)");
            return;
        }
        componentId = given;
    }

    var address = controller.Player?.Address ?? reader.ReadLocalPlayer();
    if (address == 0) { Console.WriteLine($"Local player unavailable: {reader.Status}"); return; }

    var first = memory!.ReadPointer(address + ListAt);
    var last = memory.ReadPointer(address + ListAt + 8);
    var length = (long)last - (long)first;
    if (first == 0 || length <= 0 || length % EntrySize != 0 || length / EntrySize > MaxEntries)
    {
        Console.WriteLine($"No list at player 0x{address:X} +0x{ListAt:X} (begin 0x{first:X}, end 0x{last:X}).");
        return;
    }

    nint component = 0;
    var ids = new List<string>();
    for (var i = 0; i < length / EntrySize; i++)
    {
        var entry = first + i * EntrySize;
        var id = memory.Read<ushort>(entry);
        ids.Add($"{id:X4}");
        if (id == componentId) component = memory.ReadPointer(entry + 8);
    }
    if (component == 0)
    {
        Console.WriteLine($"Id {componentId:X4} is not in the list. Ids found ({ids.Count}): {string.Join(" ", ids)}");
        return;
    }

    var head = memory.ReadPointer(component + MapAt);
    var size = memory.Read<long>(component + MapAt + 8);
    Console.WriteLine($"Component {componentId:X4} at 0x{component:X}, map size {size}");
    if (head == 0 || size < 0 || size > MaxNodes) { Console.WriteLine($"That does not look like a map at +0x{MapAt:X}."); return; }

    var left = offsets.Offset("StdMap", "NodeLeft");
    var parent = offsets.Offset("StdMap", "NodeParent");
    var right = offsets.Offset("StdMap", "NodeRight");
    var isNil = offsets.Offset("StdMap", "NodeIsNil");

    // The game rebuilds the map, so it is walked from the head on every run.
    var found = new List<(uint Key, uint Value)>();
    var seen = new HashSet<nint>();
    var pending = new Stack<nint>();
    pending.Push(memory.ReadPointer(head + parent));
    while (pending.Count > 0 && seen.Count < MaxNodes)
    {
        var node = pending.Pop();
        if (node == 0 || node == head || !seen.Add(node) || memory.Read<byte>(node + isNil) != 0) continue;
        found.Add((memory.Read<uint>(node + KeyAt), memory.Read<uint>(node + ValueAt)));
        pending.Push(memory.ReadPointer(node + left));
        pending.Push(memory.ReadPointer(node + right));
    }
    if (found.Count != size) Console.WriteLine($"Warning: walked {found.Count} nodes, the map says {size}.");

    var snapshot = controller.Player;
    var skills = snapshot?.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>()?.ActiveSkills;
    if (skills is null) Console.WriteLine("Skill names unavailable.");
    foreach (var (key, value) in found.OrderBy(n => n.Key))
    {
        var skill = skills?.FirstOrDefault(s => s.IdAndEquipmentInfo == key);
        var name = skill is null ? "?" : skill.DisplayedName.Length > 0 ? skill.DisplayedName : skill.InternalName;
        Console.WriteLine($"  0x{key:X8}  {name,-32} glory {value / 100.0,8:0.##}   raw {value}");
    }
}

void ProbeSkillsRaw(Poe2Overlay.Core.Entities.Components.Actor actor)
{
    var skillsOff = (int)System.Runtime.InteropServices.Marshal.OffsetOf<GameOffsets.Objects.Components.ActorOffset>(nameof(GameOffsets.Objects.Components.ActorOffset.ActiveSkillsPtr));
    var entries = memory!.ReadStdVector<GameOffsets.Objects.Components.ActiveSkillStructure>(actor.Address + skillsOff, 256);
    Console.WriteLine($"Actor 0x{actor.Address:X} ActiveSkills: {entries.Length} entries");
    Console.WriteLine("  [i] UnknownId  name  u16  b0,b1 | uses, cooldown");

    for (var i = 0; i < entries.Length; i++)
    {
        var ptr = entries[i].ActiveSkillPtr;
        if (ptr == 0) continue;
        var details = memory.Read<GameOffsets.Objects.Components.ActiveSkillDetails>(ptr);
        var rec = details.GrantedEffectsPerLevelDatRow;
        if (rec == 0)
        {
            Console.WriteLine($"  [{i,2}] 0x{details.UnknownIdAndEquipmentInfo:X8}  (no record)");
            continue;
        }

        var namePtr = memory.ReadPointer(rec);
        var name = namePtr != 0 ? TryReadAsciiUtf16(namePtr) : "";
        var id16 = memory.Read<ushort>(rec + 0x08);
        var b0 = memory.Read<byte>(rec + 0x0A);
        var b1 = memory.Read<byte>(rec + 0x0B);
        Console.WriteLine($"  [{i,2}] 0x{details.UnknownIdAndEquipmentInfo:X8}  {name,-32} 0x{id16:X4}  {b0},{b1} | " +
                          $"{details.TotalUses}, {details.TotalCooldownTimeInMs}ms");
    }

    var cooldowns = actor.Cooldowns;
    Console.WriteLine($"Cooldowns: {cooldowns.Count}");
    foreach (var cd in cooldowns)
        Console.WriteLine($"  UnknownId=0x{cd.IdAndEquipmentInfo:X8}  datId=0x{(uint)cd.ActiveSkillsDatId:X8}  maxUses={cd.MaxUses}  total={cd.TotalCooldownTimeMs}ms  active={cd.ActiveCooldownCount}");
}

void DumpSkill(Poe2Overlay.Core.Entities.Components.Actor actor, string wanted)
{
    var skillsOff = (int)System.Runtime.InteropServices.Marshal.OffsetOf<GameOffsets.Objects.Components.ActorOffset>(nameof(GameOffsets.Objects.Components.ActorOffset.ActiveSkillsPtr));
    var entries = memory!.ReadStdVector<GameOffsets.Objects.Components.ActiveSkillStructure>(actor.Address + skillsOff, 256);
    var found = 0;
    foreach (var entry in entries)
    {
        if (entry.ActiveSkillPtr == 0) continue;
        var details = memory.Read<GameOffsets.Objects.Components.ActiveSkillDetails>(entry.ActiveSkillPtr);
        var rec = details.GrantedEffectsPerLevelDatRow;
        var namePtr = rec != 0 ? memory.ReadPointer(rec) : 0;
        var name = namePtr != 0 ? TryReadAsciiUtf16(namePtr) : "";
        if (!name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) continue;
        found++;

        Console.WriteLine($"\n{name}  UnknownId=0x{details.UnknownIdAndEquipmentInfo:X8}  details=0x{entry.ActiveSkillPtr:X}");
        HexDump("ActiveSkillDetails", entry.ActiveSkillPtr, 0x100);

        // +0x58 is the GrantedEffectsPerLevel row for the skill's level.
        var levelRow = memory.ReadPointer(entry.ActiveSkillPtr + 0x58);
        if (levelRow == 0) { Console.WriteLine("  +0x58 is null"); continue; }
        var level = memory.Read<GameOffsets.Objects.FilesStructures.GrantedEffectsPerLevelDatOffset>(levelRow);
        Console.WriteLine($"  +0x58 row 0x{levelRow:X}: Level={level.Level}  Cooldown={level.Cooldown}  StoredUses={level.StoredUses}");
        if (level.GrantedEffectDatPtr != 0)
        {
            var effect = memory.Read<GameOffsets.Objects.FilesStructures.GrantedEffectsDatOffset>(level.GrantedEffectDatPtr);
            Console.WriteLine($"    GrantedEffect: Id=\"{TryReadAsciiUtf16(effect.Name)}\"  SkillID={effect.SkillId}  CastTime={effect.CastTime}  IsSupport={effect.IsSupport}");
            if (effect.ActiveSkillRowPtr != 0)
            {
                var active = memory.Read<GameOffsets.Objects.FilesStructures.ActiveSkillsDatOffset>(effect.ActiveSkillRowPtr);
                Console.WriteLine($"    ActiveSkill: Id=\"{TryReadAsciiUtf16(active.IdPtr)}\"  DisplayedName=\"{TryReadAsciiUtf16(active.DisplayedNamePtr)}\"  IsGem={active.IsGem}");
            }
        }
        HexDump("+0x58 row", levelRow, 0x78);
    }
    if (found == 0) Console.WriteLine($"No skill named '{wanted}'. Run 'skills' for the names.");

    void HexDump(string title, nint address, int length)
    {
        var bytes = memory!.ReadBytes(address, length);
        if (bytes is null) { Console.WriteLine($"  {title}: could not read"); return; }
        Console.WriteLine($"  {title}:");
        for (var off = 0; off < bytes.Length; off += 16)
            Console.WriteLine($"    +0x{off:X2}  {BitConverter.ToString(bytes, off, Math.Min(16, bytes.Length - off)).Replace('-', ' ')}");
    }
}

string TryReadAsciiUtf16(nint addr)
{
    if ((long)addr is <= 0x10000 or >= 0x7FFFFFFFFFFF) return "";
    var s = memory!.ReadUtf16(addr, 48);
    return s.Length >= 2 && s.All(c => c >= 32 && c < 127) ? s : "";
}

void ModsCommand(string[] p)
{
    Poe2Overlay.Core.Entities.Entity? target;
    if (p.Length > 1 && !p[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(p[1], out var delaySec) && delaySec is >= 1 and <= 15)
    {
        Console.WriteLine($"Hover an entity in game — reading in {delaySec}s...");
        Thread.Sleep(delaySec * 1000);
        var hoveredAfterDelay = controller!.HoveredEntity;
        if (hoveredAfterDelay is null) { Console.WriteLine("No hovered entity after delay."); return; }
        target = controller.EntityList.FirstOrDefault(e => e.Address == hoveredAfterDelay.Address);
        if (target is null) { Console.WriteLine($"Hovered entity 0x{hoveredAfterDelay.Address:X} is not in EntityList."); return; }
    }
    else if (p.Length > 1 && long.TryParse(p[1].TrimStart('0', 'x', 'X'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rawAddr))
    {
        var addr = (nint)rawAddr;
        var view = reader!.ReadEntity(addr);
        if (view is null) { Console.WriteLine($"Could not read entity at 0x{addr:X}."); return; }
        var snap = new Poe2Overlay.Core.Entities.EntitySnapshot(addr, view.Id, view.Path, view.IsValid, System.Numerics.Vector3.Zero, view.Components);
        target = new Poe2Overlay.Core.Entities.Entity(snap, memory!);
    }
    else
    {
        var hovered = controller!.HoveredEntity;
        if (hovered is null) { Console.WriteLine("No hovered entity (pass a hex address, or a delay in seconds like 'mods 3' while hovering in game)."); return; }
        target = controller.EntityList.FirstOrDefault(e => e.Address == hovered.Address);
        if (target is null) { Console.WriteLine($"Hovered entity 0x{hovered.Address:X} is not in EntityList."); return; }
    }

    if (controller!.GetItemInfo(target) is not { } details)
    {
        Console.WriteLine($"World item 0x{target.Address:X}: could not read the item inside it.");
        return;
    }

    if (details.BaseItemType is { } bt)
        Console.WriteLine($"BaseItemType: {bt.Name} ({bt.Id})  size={bt.Width}x{bt.Height}  dropLvl={bt.DropLevel}  domain={bt.ModDomain}  corrupted={bt.IsCorrupted}");
    else if (details.RePoE is { } info)
        Console.WriteLine($"Base item (RePoE): {info.Name} [{info.ItemClass}]  size={info.InventoryWidth}x{info.InventoryHeight}  dropLvl={info.DropLevel}");

    Console.WriteLine($"Item: {details.BaseName}  size={details.Width}x{details.Height}  rarity={details.Rarity}  slot={details.Slot?.ToString() ?? "-"}");

    foreach (var skill in details.GrantedSkills)
        Console.WriteLine($"Grants skill: {skill}");

    Console.WriteLine($"Entity 0x{details.Address:X} ({details.Path}) — {details.Mods.Count} mods:");
    foreach (var m in details.Mods)
        Console.WriteLine($"  [{m.Category,-9}] {m.GenerationType,-10} lvl {m.Level,2}  {m.Id,-32} \"{m.Name}\"  values=[{string.Join(", ", m.Values)}]");
}

// Post-patch check: runs each main read once and reports which ones still give sensible values.
void VerifyCommand()
{
    int failed = 0, skipped = 0;
    var results = new List<string>();

    void Report(string line)
    {
        Console.WriteLine(line);
        results.Add(line);
    }

    // true = pass, false = fail, null = nothing to test it with.
    void Check(string name, Func<(bool? Ok, string Detail)> test)
    {
        (bool? Ok, string Detail) r;
        try { r = test(); }
        catch (Exception ex) { r = (false, ex.Message); }
        if (r.Ok == false) failed++;
        else if (r.Ok is null) skipped++;
        Report($"  {(r.Ok is null ? "SKIP" : r.Ok.Value ? "PASS" : "FAIL")}  {name,-16} {r.Detail}");
    }

    Poe2Overlay.Core.Entities.Entity? Load(nint address)
    {
        var view = address == 0 ? null : reader!.ReadEntity(address);
        return view is null ? null : new Poe2Overlay.Core.Entities.Entity(new Poe2Overlay.Core.Entities.EntitySnapshot(
            address, view.Id, view.Path, view.IsValid, System.Numerics.Vector3.Zero, view.Components), memory!);
    }

    Check("Player", () =>
    {
        var info = reader!.ReadLocalPlayerInfo();
        return info is null
            ? (false, reader.Status)
            : (info.Level is >= 1 and <= 100 && info.LifeMax > 0, $"level {info.Level}, life {info.LifeCurrent}/{info.LifeMax}");
    });

    Check("Area level", () =>
    {
        var area = reader!.ReadAreaSummary();
        return area is null
            ? (false, reader.Status)
            : (area.Level is >= 1 and <= 100, $"level {area.Level}");
    });

    var data = ServerDataReader.Read(memory!, reader!);
    var gear = data?.Inventories
        .Where(inv => GrantedSkills.IsGearSlot((InventoryId)inv.InventoryId))
        .SelectMany(inv => inv.Items)
        .ToList();
    Check("Inventories", () => data is null
        ? (false, reader!.Status)
        : (data.Inventories.Count > 0, $"{data.Inventories.Count} inventories, {gear!.Count} equipped items"));

    Check("Item base types", () =>
    {
        if (gear is not { Count: > 0 }) return (null, "equip some items");
        var good = gear.Count(i => Load(i.ItemEntityAddress) is { } item
            && item.GetComponent<Poe2Overlay.Core.Entities.Components.Base>()?.BaseItemType?.Id == item.Path);
        return (good == gear.Count, $"{good} of {gear.Count} match the item's path");
    });

    Check("RePoE data", () =>
    {
        if (gear is not { Count: > 0 }) return (null, "equip some items");
        var found = gear.Count(i => RePoEData.TryGetBaseItem(i.Path, out _));
        return (found > 0, $"{found} of {gear.Count} equipped bases found");
    });

    Check("Item mods", () =>
    {
        var count = gear?.Sum(i => Load(i.ItemEntityAddress)?.GetComponent<Poe2Overlay.Core.Entities.Components.Mods>()?.AllMods.Count ?? 0) ?? 0;
        return count > 0 ? (true, $"{count} mods on equipped items") : (null, "none read; expected only if no equipped item has mods");
    });

    var player = Load(reader!.ReadLocalPlayer());

    Check("Active skills", () =>
    {
        var skills = player?.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>()?.ActiveSkills;
        if (skills is null) return (false, "no Actor component");
        var levelled = skills.Count(s => s.SkillLevel is > 0 and <= 50 && s.DisplayedName.Length > 0);
        return (levelled > 0, $"{skills.Count} skills, {levelled} with a level and name");
    });

    Check("Weapon set", () => controller!.GetActiveWeaponSet() is { } weaponSet ? (true, $"set {weaponSet}") : (false, "not 0 or 1"));

    Check("Granted skills", () =>
    {
        var granted = controller!.GetEquippedGrantedSkills();
        if (granted.Count == 0) return (null, "equip an item that grants a skill");
        var levelled = granted.Count(g => g.Skill.Levels.Count > 0);
        return (levelled == granted.Count, $"{levelled} of {granted.Count} have a level");
    });

    Check("Stats", () =>
    {
        var count = player?.GetComponent<Poe2Overlay.Core.Entities.Components.Stats>()?.StatsChangedByItems.Count ?? 0;
        return (count > 0, $"{count} stats from items");
    });

    Check("Buffs", () =>
    {
        var buffs = reader!.ReadPlayerBuffs();
        if (buffs is null) return (false, reader.Status);
        if (buffs.Count == 0) return (null, "no active effects");
        var typed = buffs.Count(b => b.BuffType != 0);
        return (typed == buffs.Count, $"{typed} of {buffs.Count} effects have a type");
    });

    Report(failed == 0 ? $"No failures ({skipped} skipped)." : $"{failed} failed, {skipped} skipped.");

    // Append, never overwrite, so earlier good runs stay as the baseline. docs/ is part of the project, unlike data/.
    var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory))) ?? baseDir;
    var historyPath = Path.Combine(root, "docs", "verify-history.txt");
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(historyPath)!);
        var header = string.Create(CultureInfo.InvariantCulture,
            $"== {DateTime.Now:yyyy-MM-dd HH:mm}  offsets {offsets.GameVersion}  module size 0x{game!.ModuleSize:X} ==");
        File.AppendAllLines(historyPath, results.Prepend(header).Append(""));
        Console.WriteLine($"Saved to {historyPath}");
    }
    catch (Exception ex) { Console.WriteLine($"Could not save the results: {ex.Message}"); }

    if (failed == 0 && !gate.IsOpen)
    {
        try { gate.MarkVerified(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LogLine($"[gate] could not save the result: {ex.Message}"); }
        LogLine("[gate] 'verify' passed: loading plugins.");
        ReloadPluginsCommand();
    }
}

string BuildFingerprint()
{
    uint buildTime = 0;
    var dos = game!.ReadBytes(game.BaseAddress, 0x40);
    if (dos is not null && game.ReadBytes(game.BaseAddress + BitConverter.ToInt32(dos, 0x3C), 12) is { } header)
        buildTime = BitConverter.ToUInt32(header, 8);
    return PluginGate.Fingerprint(game.ModuleSize, buildTime,
        File.ReadAllText(Path.Combine(baseDir, "config", "offsets.json")),
        File.ReadAllBytes(Path.Combine(baseDir, "GameOffsets.dll")));
}

// Looks for the BaseItemTypes row near an item's Base component. That table's Id is the item's full metadata path,
// so a row whose first pointer leads to that exact text is the one we want. Read only.
void BaseProbeCommand(string[] p)
{
    if (p.Length < 2 || !long.TryParse(p[1].Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw))
    {
        Console.WriteLine("Usage: baseprobe <item address>   (the item=0x... value from 'inventory')");
        return;
    }
    var view = reader!.ReadEntity((nint)raw);
    if (view is null || !view.Components.TryGetValue("Base", out var baseAddress))
    {
        Console.WriteLine("No item with a Base component at that address.");
        return;
    }

    bool IsRow(nint row)
    {
        var text = row == 0 ? 0 : memory!.ReadPointer(row);
        return text != 0 && memory!.ReadUtf16(text, 256).Equals(view.Path, StringComparison.OrdinalIgnoreCase);
    }

    var found = 0;
    void Report(string route, nint row)
    {
        found++;
        var namePtr = memory!.ReadPointer(row + 0x20);
        Console.WriteLine($"  {route}  row=0x{row:X}  name=\"{(namePtr == 0 ? "" : memory!.ReadUtf16(namePtr, 128))}\"");
    }

    Console.WriteLine($"Base component 0x{baseAddress:X}, looking for {view.Path}");
    for (var a = 0; a < 0x100; a += 8)
    {
        var first = memory!.ReadPointer(baseAddress + a);
        if (first == 0) continue;
        if (IsRow(first)) Report($"Base+0x{a:X}", first);

        var block = memory!.ReadBytes(first, 0x100);
        if (block is null) continue;
        // Every byte offset: pointers inside .dat rows are not 8-byte aligned.
        for (var b = 0; b <= block.Length - 8; b++)
        {
            var second = (nint)BitConverter.ToInt64(block, b);
            if (second > 0x10000 && IsRow(second)) Report($"Base+0x{a:X} -> +0x{b:X}", second);
        }
    }
    Console.WriteLine($"{found} match(es).");
}

void PluginsCommand(string[] p)
{
    if (p.Length >= 2 && p[1].Equals("reload", StringComparison.OrdinalIgnoreCase))
    {
        ReloadPluginsCommand();
        return;
    }

    if (p.Length >= 2 && p[1].Equals("resetall", StringComparison.OrdinalIgnoreCase))
    {
        loader!.ResetAllFaults();
        Console.WriteLine("Reset fault counters and re-enabled all plugins.");
        return;
    }

    if (p.Length >= 3 && p[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
    {
        var name = string.Join(' ', p.Skip(2));
        var plugin = loader!.Plugins.FirstOrDefault(pl => pl.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (plugin is null) { Console.WriteLine($"Plugin '{name}' not found."); return; }
        loader.ResetFaults(plugin);
        Console.WriteLine($"Reset fault counter and re-enabled plugin '{plugin.Name}'.");
        return;
    }

    Console.WriteLine(controller.TimingSummary);
    Console.WriteLine($"Loaded plugins ({loader!.Plugins.Count}):");
    foreach (var pl in loader.Plugins)
    {
        var d = loader.GetDiagnostics(pl);
        var disabled = d.IsDisabled ? " [DISABLED]" : "";
        var meta = PluginLoader.GetMetadata(pl);
        var info = meta is null ? "" : $"  v{meta.Version} by {meta.Author} [{meta.ApiKind}] caps={meta.Capabilities}";
        var stats = $"  tick={d.LastTickMs:0.00}/{d.MaxTickMs:0.00}ms ({d.TickCount}) render={d.LastRenderMs:0.00}/{d.MaxRenderMs:0.00}ms ({d.RenderCount}) faults={d.TotalFaults}";
        var err = string.IsNullOrEmpty(d.LastError) ? "" : $"  lastErr=[{d.LastErrorPhase}] {d.LastError}";
        Console.WriteLine($"  {pl.Name}{disabled}{info}{stats}{err}");
    }
}

void ReloadOffsetsCommand()
{
    var path = Path.Combine(baseDir, "config", "offsets.json");
    try
    {
        // Build a throwaway reader first, so a file with a missing or bad entry leaves the current offsets in place.
        _ = new GameReader(memory, OffsetStore.Load(path), signatures, LogLine);
        offsets!.Reload(path);
        controller.ReloadOffsets();
        // The new offsets need their own 'verify' pass.
        var wasOpen = gate.IsOpen;
        gate.Use(BuildFingerprint());
        if (!gate.IsOpen)
        {
            menu.SaveAll();
            loader.ShutdownAll();
            controller.ResetRequests();
            LogLine("[gate] offsets changed: plugins unloaded until 'verify' passes.");
        }
        else if (!wasOpen)
        {
            LogLine("[gate] these offsets have already passed 'verify': loading plugins.");
            ReloadPluginsCommand();
        }
    }
    catch (Exception ex)
    {
        LogLine($"Offsets not reloaded, keeping the current ones: {ex.Message}");
        return;
    }
    LogLine($"Reloaded {path} (gameVersion={offsets.GameVersion}, expectedModuleSize={(offsets.ExpectedModuleSize is { } ms ? $"0x{ms:X}" : "unset")}).");
}

void UiHoverCommand(string[] p)
{
    var delaySec = p.Length > 1 && int.TryParse(p[1], out var s) ? Math.Clamp(s, 0, 15) : 0;
    if (delaySec > 0)
    {
        Console.WriteLine($"Position mouse in game — snapshotting in {delaySec}s...");
        Thread.Sleep(delaySec * 1000);
    }

    var state = controller!.IngameState;
    if (state is null) { Console.WriteLine("InGameState unavailable."); return; }

    var gameUi = state.GameUiAddress;
    var mouseHost = memory!.ReadPointer(state.Address + 0x2F0);
    var bases = new (string Name, nint Addr, int Size)[]
    {
        ("InGameState", state.Address, 0x900),
        ("MouseOverHost", mouseHost, 0x500),
        ("GameUi", gameUi, 0x600),
    };

    var snap = new Dictionary<string, nint>(StringComparer.Ordinal);
    foreach (var (name, addr, size) in bases)
    {
        if (addr == 0) continue;
        var bytes = memory.ReadBytes(addr, size);
        if (bytes is null) continue;
        for (var off = 0; off < size; off += 8)
            snap[$"{name}+0x{off:X3}"] = (nint)BitConverter.ToInt64(bytes, off);
    }

    if (lastUiHoverSnap.Count == 0)
    {
        lastUiHoverSnap = snap;
        Console.WriteLine($"Baseline captured ({snap.Count} pointer slots across InGameState/MouseOverHost/GameUi).");
        Console.WriteLine("Now hover an inventory item or loot label and run 'uihover 3' again to see exactly which slots changed!");
        return;
    }

    var screen = state.ScreenSize;
    var uiReader = controller.Ui;
    var diffs = 0;
    Console.WriteLine("Changed pointer slots since previous 'uihover':");
    foreach (var (key, val) in snap)
    {
        if (!lastUiHoverSnap.TryGetValue(key, out var prev) || prev == val) continue;
        // Skip module/vtable pointers and tiny integers.
        var isHeap = (long)val is > 0x1000000 and < 0x700000000000;
        var prevIsHeap = (long)prev is > 0x1000000 and < 0x700000000000;
        if (!isHeap && !prevIsHeap) continue;

        string hint = "";
        if (isHeap)
        {
            var el = uiReader.Read(val, screen);
            if (el is { Rect.Width: >= 10, Rect.Height: >= 10 })
                hint = $"  [UI {el.Rect.Width:0}x{el.Rect.Height:0} vis={el.IsVisible}]";
            else
            {
                var view = reader!.ReadEntity(val);
                if (view is { Path.Length: > 4 } && view.Path.StartsWith("Metadata/", StringComparison.Ordinal))
                    hint = $"  [Entity {view.Path}]";
            }
        }
        Console.WriteLine($"  {key,-22} 0x{prev:X} -> 0x{val:X}{hint}");
        if (++diffs >= 40) { Console.WriteLine("  ... (truncated at 40 diffs)"); break; }
    }
    if (diffs == 0) Console.WriteLine("  (no heap pointer changes detected)");
    lastUiHoverSnap = snap;
}

void InspectCommand(string[] p)
{
    var mode = p.Length > 1 ? p[1].ToLowerInvariant() : "";
    if (mode.Length == 0)
    {
        Console.WriteLine("Usage: inspect <worlditems|shrines|portals|actor|monoliths|doors>");
        return;
    }

    var entities = controller!.EntityList;
    switch (mode)
    {
        case "actor":
        {
            var player = controller.Player;
            if (player is null) { Console.WriteLine("Local player not available."); return; }
            var actor = player.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>();
            if (actor is null) { Console.WriteLine("Player has no Actor component."); return; }
            var deployed = actor.DeployedEntities;
            Console.WriteLine($"Actor 0x{actor.Address:X}: anim={actor.AnimationId}  skills={actor.ActiveSkillCount}  cooldowns={actor.CooldownCount}  deployed={deployed.Count}");
            foreach (var d in deployed.Take(20))
                Console.WriteLine($"  entity={d.EntityId} skill={d.ActiveSkillsDatId} type=0x{(uint)d.DeployedObjectType:X8} count={d.Counter}");
            break;
        }
        case "worlditems":
        {
            var items = entities.Where(e => e.Kind == EntityKind.WorldItem || e.HasComponent<Poe2Overlay.Core.Entities.Components.WorldItem>()).ToList();
            Console.WriteLine($"World items: {items.Count}");
            foreach (var e in items.Take(40))
            {
                var wi = e.GetComponent<Poe2Overlay.Core.Entities.Components.WorldItem>();
                var inner = wi?.ReadItemEntity(reader!);
                if (inner is null)
                {
                    var raw = wi is not null && wi.ItemEntityAddress != 0 ? reader!.ReadEntity(wi.ItemEntityAddress) : null;
                    var diag = raw is null ? "ReadEntity=null" : $"valid={raw.IsValid} comps={raw.Components.Count} path=\"{raw.Path}\"";
                    Console.WriteLine($"  0x{e.Address:X} -> 0x{wi?.ItemEntityAddress ?? 0:X}  ({diag})  {e.Path}");
                    continue;
                }
                var baseComp = inner.GetComponent<Poe2Overlay.Core.Entities.Components.Base>();
                var stack = inner.GetComponent<Poe2Overlay.Core.Entities.Components.Stack>();
                var renderItem = inner.GetComponent<Poe2Overlay.Core.Entities.Components.RenderItem>();
                var name = baseComp?.DisplayName;
                if (string.IsNullOrEmpty(name)) name = inner.Path;
                var stackText = stack is { Size: > 0 } ? $" x{stack.Size}" : "";
                var artText = renderItem is { ResourcePath.Length: > 0 } ? $" art={Path.GetFileName(renderItem.ResourcePath)}" : "";
                Console.WriteLine($"  0x{e.Address:X} -> 0x{wi?.ItemEntityAddress ?? 0:X}  {name}{stackText}{artText}  [valid={inner.IsValid} comps={inner.Snapshot.Components.Count}]");
            }
            break;
        }
        case "shrines":
        {
            var shrines = entities.Where(e => e.Kind == EntityKind.Shrine || e.HasComponent<Poe2Overlay.Core.Entities.Components.Shrine>()).ToList();
            Console.WriteLine($"Shrines: {shrines.Count}");
            foreach (var e in shrines.Take(40))
            {
                var s = e.GetComponent<Poe2Overlay.Core.Entities.Components.Shrine>();
                Console.WriteLine($"  0x{e.Address:X}  used={s?.IsUsed}  available={s?.IsAvailable}  {e.Path}");
            }
            break;
        }
        case "portals":
        {
            var portals = entities.Where(e => e.Kind is EntityKind.Portal or EntityKind.AreaTransition).ToList();
            Console.WriteLine($"Portals / transitions: {portals.Count}");
            foreach (var e in portals.Take(40))
                Console.WriteLine($"  0x{e.Address:X}  [{e.Kind}]  {e.Path}");
            break;
        }
        case "monoliths":
        {
            var list = entities.Where(e => e.HasComponent<Poe2Overlay.Core.Entities.Components.Monolith>()).ToList();
            Console.WriteLine($"Monoliths: {list.Count}");
            foreach (var e in list.Take(20))
            {
                var m = e.GetComponent<Poe2Overlay.Core.Entities.Components.Monolith>()!;
                Console.WriteLine($"  0x{e.Address:X}  essences={m.EssenceCount}  [{string.Join(", ", m.EssenceNames)}]");
            }
            break;
        }
        case "doors":
        {
            var list = entities.Where(e =>
                e.HasComponent<Poe2Overlay.Core.Entities.Components.TriggerableBlockage>() ||
                e.HasComponent<Poe2Overlay.Core.Entities.Components.Transitionable>()).ToList();
            Console.WriteLine($"Doors / transitionables: {list.Count}");
            foreach (var e in list.Take(40))
            {
                var b = e.GetComponent<Poe2Overlay.Core.Entities.Components.TriggerableBlockage>();
                var t = e.GetComponent<Poe2Overlay.Core.Entities.Components.Transitionable>();
                Console.WriteLine($"  0x{e.Address:X}  closed={b?.IsClosed}  state={t?.Flag1}  {e.Path}");
            }
            break;
        }
        default:
            Console.WriteLine("Usage: inspect <worlditems|shrines|portals|actor|monoliths|doors>");
            break;
    }
}

// Compares the running game's main module size with offsets.json. Only warns: blocking plugins is PluginGate's job.
void CheckGameBuild()
{
    var running = (long)game!.ModuleSize;
    var expected = offsets.ExpectedModuleSize;
    // A patch can keep the module size, so a stamped build timestamp is compared as well.
    var versionChanged = offsets.GameVersion.StartsWith("build-20", StringComparison.Ordinal) && DetectGameVersion() != offsets.GameVersion;

    var fileVersion = "";
    try { fileVersion = game.MainModule.FileVersionInfo.FileVersion ?? ""; } catch { /* not available */ }
    if (!string.IsNullOrWhiteSpace(fileVersion)) Console.WriteLine($"Game executable file version: {fileVersion}");

    if (expected is null)
        Console.WriteLine("[build] offsets.json has no gameVersion/moduleSize yet. Once 'player' shows your character correctly, type 'stamp' to record this build and turn on the patch check.");
    else if (expected == running && !versionChanged)
        Console.WriteLine($"[build] the game's module size matches offsets.json (0x{running:X}).");
    else
    {
        gamePatched = true;
        LogLine($"[build] WARNING: the running game (size 0x{running:X}) does not match offsets.json ({offsets.GameVersion}, 0x{expected:X}). " +
                "The game has probably been patched, so offsets and signatures may be outdated.");
    }
}

void UpdatesCommand(string[] p)
{
    if (updates is null) { Console.WriteLine("Update checks are off (--no-update-check)."); return; }
    if (p.Length > 1 && p[1].Equals("seen", StringComparison.OrdinalIgnoreCase))
    {
        updates.MarkUpstreamSeen();
        Console.WriteLine("Upstream commits marked as reviewed.");
    }
    updates.CheckAsync().GetAwaiter().GetResult();
}

// stamp: records the running game's version and module size in offsets.json (project copy and the build copy), so the patch
// check above works from then on. It refuses unless the local player can be read, i.e. the offsets are known to work on this build.
void StampCommand(string[] p)
{
    if (!reader.EnsureResolved() || reader.ReadLocalPlayer() == 0)
    {
        Console.WriteLine($"Not stamped: the offsets must be reading your character first (run 'player'). Status: {reader.Status}");
        return;
    }

    var version = p.Length > 1 ? string.Join(' ', p.Skip(1)) : DetectGameVersion();
    var size = (long)game!.ModuleSize;

    var targets = new List<string> { Path.Combine(baseDir, "config", "offsets.json") };
    for (var dir = new DirectoryInfo(baseDir); dir is not null && targets.Count < 2; dir = dir.Parent)
    {
        var source = Path.Combine(dir.FullName, "config", "offsets.json");
        if (Directory.Exists(Path.Combine(dir.FullName, "src")) && File.Exists(source)) targets.Add(source);
    }

    foreach (var path in targets.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
    {
        OffsetStore.Stamp(path, version, size);
        Console.WriteLine($"Stamped {path}");
    }
    Console.WriteLine($"gameVersion = \"{version}\", moduleSize = 0x{size:X}. Takes effect the next time the Host starts.");
    if (targets.Count < 2) Console.WriteLine("Project folder not found from here, so only the build copy was stamped; copy the two values into <project>/config/offsets.json yourself or the next build will overwrite them.");
}

// The executable's file version when it has a real one, otherwise the PE header's build timestamp (read from memory).
string DetectGameVersion()
{
    try
    {
        var info = game!.MainModule.FileVersionInfo;
        foreach (var candidate in new[] { info.ProductVersion, info.FileVersion })
            if (!string.IsNullOrWhiteSpace(candidate) && candidate.Any(char.IsDigit) && candidate.Trim().Trim('0', '.', ',', ' ').Length > 0)
                return candidate.Trim();
    }
    catch { /* fall through */ }

    var dos = game!.ReadBytes(game.BaseAddress, 0x40);
    if (dos is not null)
    {
        var pe = BitConverter.ToInt32(dos, 0x3C);
        var header = game.ReadBytes(game.BaseAddress + pe, 12);
        if (header is not null)
            return "build-" + DateTimeOffset.FromUnixTimeSeconds(BitConverter.ToUInt32(header, 8)).UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    }
    return $"build-0x{game.ModuleSize:X}";
}

bool TryParseNumber(string s, out int value) =>
    s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
        : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

// snap + diff: a read-only way to find which field in memory changes when something happens in game.
//   snap Player            remember the bytes of the player's Player component
//   (gain experience in game)
//   diff                   list the 4-byte fields that changed; 'diff up' lists only the ones that increased
void SnapCommand(string[] p)
{
    if (p.Length < 2)
    {
        Console.WriteLine("Usage: snap <component name | all | 0xaddress> [bytes]   (default 0x800 bytes per region)");
        return;
    }

    var size = 0x800;
    if (p.Length > 2 && !TryParseNumber(p[2], out size)) { Console.WriteLine("Could not read the byte count."); return; }
    size = Math.Clamp(size, 0x40, 0x4000);

    var targets = new List<(string Label, nint Address)>();
    if (p[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase))
    {
        if (!long.TryParse(p[1][2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw)) { Console.WriteLine("Could not read the address."); return; }
        targets.Add((p[1], (nint)raw));
    }
    else
    {
        var playerAddress = reader.ReadLocalPlayer();
        var entity = playerAddress == 0 ? null : reader.ReadEntity(playerAddress);
        if (entity is null) { Console.WriteLine($"No player entity: {reader.Status}"); return; }

        if (p[1].Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (name, component) in entity.Components.OrderBy(c => c.Value)) targets.Add((name, component));
        }
        else
        {
            var match = entity.Components.FirstOrDefault(c => c.Key.Equals(p[1], StringComparison.OrdinalIgnoreCase));
            if (match.Key is null) { Console.WriteLine($"No component named '{p[1]}'. Use 'player' to list them."); return; }
            targets.Add((match.Key, match.Value));
        }
    }

    snapshot.Clear();
    foreach (var (label, address) in targets)
    {
        // A region can run into unreadable memory, so retry with smaller sizes.
        byte[]? data = null;
        for (var s = size; s >= 0x40 && data is null; s /= 2) data = game!.ReadBytes(address, s);
        if (data is null) { Console.WriteLine($"  {label}: could not read 0x{address:X}"); continue; }
        snapshot.Add((label, address, data));
    }
    Console.WriteLine($"Snapshot of {snapshot.Count} region(s), {snapshot.Sum(s => s.Data.Length)} bytes. Do something in game, then run 'diff'.");
    Console.WriteLine("Component addresses can change after an area change, so take a fresh snapshot if you changed area.");
}

void DiffCommand(string[] p)
{
    if (snapshot.Count == 0) { Console.WriteLine("Take a snapshot first: snap <component|all|0xaddr> [bytes]"); return; }
    var onlyUp = p.Length > 1 && p[1].Equals("up", StringComparison.OrdinalIgnoreCase);

    var total = 0;
    foreach (var (label, address, old) in snapshot)
    {
        var now = game!.ReadBytes(address, old.Length);
        if (now is null) { Console.WriteLine($"  {label}: could not read 0x{address:X} again"); continue; }

        for (var o = 0; o + 4 <= old.Length; o += 4)
        {
            var before = BitConverter.ToUInt32(old, o);
            var after = BitConverter.ToUInt32(now, o);
            if (before == after || (onlyUp && after <= before)) continue;
            Console.WriteLine($"  {label,-24} +0x{o:X3}: {before} -> {after}   (0x{before:X8} -> 0x{after:X8}, change {(long)after - before:+#;-#;0})");
            total++;
        }
    }
    Console.WriteLine($"{total} changed 4-byte field(s). 'snap' again to start from a new baseline.");
}

string Seconds(float s) => float.IsNaN(s) || float.IsInfinity(s) || s > 100000f ? "--" : $"{s:0.0}s";

void EntitiesCommand(string[] p)
{
    var max = p.Length > 1 && int.TryParse(p[1], out var m) ? m : 40;
    var (awake, sleeping) = reader.ReadEntityCounts();
    Console.WriteLine($"{awake} awake, {sleeping} sleeping entities (status: {reader.Status}). Listing up to {max} awake:");
    var shown = 0;
    foreach (var (id, address) in reader.EnumerateEntities())
    {
        var entity = reader.ReadEntity(address);
        Console.WriteLine(entity is null
            ? $"  id {id,-10} 0x{address:X}  (unreadable)"
            : $"  id {id,-10} 0x{address:X}  {entity.Components.Count,2} comps  {(entity.IsValid ? "" : "[invalid] ")}{entity.Path}");
        if (++shown >= max) break;
    }
}

void HeapScanCommand()
{
    Console.WriteLine("Scanning the game's memory for Life component objects (this can take several seconds)...");
    var started = DateTime.Now;
    var list = entityScanner.Scan();
    lastEntities = list;
    Console.WriteLine($"Found {list.Count} objects in {(DateTime.Now - started).TotalSeconds:F1}s:");
    foreach (var e in list.OrderBy(e => e.Address))
    {
        var mana = e.ManaMax < 0 ? "-" : $"{e.ManaCurrent}/{e.ManaMax}";
        Console.WriteLine($"  0x{e.Address:X}   life {e.LifeCurrent}/{e.LifeMax}   mana {mana}{(e.InUse ? "   <- in use" : "")}");
    }
}

void UniqueCommand(string[] p)
{
    if (lastEntities.Count < 3) { Console.WriteLine("Run 'heapscan' first."); return; }

    // Default target: the object with the most mana (your character, for now).
    var target = p.Length > 1
        ? (nint)long.Parse(p[1].Replace("0x", ""), NumberStyles.HexNumber)
        : lastEntities.OrderByDescending(e => e.ManaMax).First().Address;

    const int Size = 0x480;
    var mine = game!.ReadBytes(target, Size);
    if (mine is null) { Console.WriteLine("Could not read that address."); return; }

    var others = lastEntities
        .Where(e => e.Address != target)
        .Select(e => game.ReadBytes(e.Address, Size))
        .Where(b => b is not null)
        .Select(b => b!)
        .ToList();
    if (others.Count == 0) { Console.WriteLine("No other objects to compare with."); return; }

    Console.WriteLine($"Comparing 0x{target:X} with {others.Count} others.");
    Console.WriteLine("Showing 4-byte fields where all the others agree with each other but this one differs:");
    var shown = 0;
    for (var o = 0; o + 4 <= Size; o += 4)
    {
        var m = BitConverter.ToUInt32(mine, o);
        var first = BitConverter.ToUInt32(others[0], o);
        if (m == first) continue;
        var allSame = true;
        foreach (var b in others) if (BitConverter.ToUInt32(b, o) != first) { allSame = false; break; }
        if (!allSame) continue;
        Console.WriteLine($"  +0x{o:X3}: this = 0x{m:X8} ({m})   others = 0x{first:X8} ({first})");
        shown++;
    }
    Console.WriteLine($"{shown} fields listed.");
}

void ReadCommand(string[] p)
{
    if (p.Length < 3) { Console.WriteLine("Usage: read <hexaddr> <int|uint|long|float|ptr|str16|str8>"); return; }
    var addr = (nint)long.Parse(p[1].Replace("0x", ""), NumberStyles.HexNumber);
    switch (p[2].ToLowerInvariant())
    {
        case "int": Console.WriteLine(memory.Read<int>(addr)); break;
        case "uint": Console.WriteLine(memory.Read<uint>(addr)); break;
        case "long": Console.WriteLine(memory.Read<long>(addr)); break;
        case "float": Console.WriteLine(memory.Read<float>(addr)); break;
        case "ptr":
            var v = memory.ReadPointer(addr);
            Console.WriteLine(Rva(v) == "-" ? $"0x{v:X}" : $"0x{v:X}  ({Rva(v)})");
            break;
        case "str16": Console.WriteLine(memory.ReadUtf16(addr)); break;
        case "str8": Console.WriteLine(memory.ReadUtf8(addr)); break;
        default: Console.WriteLine("Unknown type."); break;
    }
}

// Plugin data (settings, logs) lives in <project root>\data, outside the build output, so rebuilding or deleting bin\ never touches it.
// Order: --data <path> argument, then the POE2OVERLAY_DATA environment variable, then the project root found by walking up from the
// executable (the folder that contains both "src" and "config/offsets.json"), then a "data" folder next to the executable.
string ResolveDataDirectory()
{
    var argIndex = Array.FindIndex(args, a => a.Equals("--data", StringComparison.OrdinalIgnoreCase));
    if (argIndex >= 0 && argIndex + 1 < args.Length) return Path.GetFullPath(args[argIndex + 1]);

    var fromEnvironment = Environment.GetEnvironmentVariable("POE2OVERLAY_DATA");
    if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment);

    var dir = new DirectoryInfo(baseDir);
    for (var depth = 0; dir is not null && depth < 8; depth++, dir = dir.Parent)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "src")) && File.Exists(Path.Combine(dir.FullName, "config", "offsets.json")))
            return Path.Combine(dir.FullName, "data");
    }
    return Path.Combine(baseDir, "data");
}

// ---- Overlay + plugin loop ----
// Default is the ImGui/DX11 overlay. Pass --gdi to fall back to the old GDI window.
var useGdi = args.Contains("--gdi");
Action closeOverlay = () => { };

// Says how the game ended. Only an exit code that shows a crash is recorded for the next start.
void ReportGameExit()
{
    var code = game.ExitCode;
    if (code is { } value && CrashLog.DescribeCrashCode(value) is { } crash)
    {
        LogLine($"[game] the game crashed: {crash}.");
        spikes?.Note($"game: crashed: {crash}");
        crashes.Record($"The game crashed: {crash}");
    }
    else
    {
        LogLine(code is null ? "[game] the game closed (exit code not available)."
            : $"[game] the game closed (exit code 0x{code:X8}, which does not show a crash).");
    }
}

var tickThread = new Thread(() =>
{
    var sinceSave = System.Diagnostics.Stopwatch.StartNew();
    string? lastTickFault = null;
    while (game.IsAlive)
    {
        // A fault in one update must never end this loop: the autosave below runs on this thread, so a dead loop
        // would silently stop saving settings. Log each distinct fault once and carry on.
        try
        {
            var gcStart = GC.GetTotalPauseDuration();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            tracker.Update();
            spikes?.Report("core: Player", System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                SpikeLog.TickLimitMs, (GC.GetTotalPauseDuration() - gcStart).TotalMilliseconds, "reading the player");
            controller.Update();
            loader.Tick();
        }
        catch (Exception ex)
        {
            var fault = $"{ex.GetType().Name}: {ex.Message}";
            if (fault != lastTickFault) { lastTickFault = fault; Console.WriteLine($"[tick] update failed, continuing: {ex}"); }
        }

        // Autosave, so a crash or a closed console loses at most the last second. Unchanged files are not rewritten.
        if (sinceSave.ElapsedMilliseconds >= 1000)
        {
            sinceSave.Restart();
            try
            {
                var gcStart = GC.GetTotalPauseDuration();
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                menu.SaveAll();
                spikes?.Report("core: Autosave", System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                    SpikeLog.TickLimitMs, (GC.GetTotalPauseDuration() - gcStart).TotalMilliseconds, "preparing settings for saving");
            }
            catch (Exception ex) { Console.WriteLine($"[settings] autosave failed: {ex.Message}"); }
        }
        Thread.Sleep(50);
    }

    ReportGameExit();
    if (!menu.CloseWithGame)
    {
        LogLine("[game] 'Close when the game closes' is off: close this window to quit. Restart the program to attach to the game again.");
        menu.SaveAll();
        loader.ShutdownAll();
        // Keep saving, and close if the option is turned on from the settings window.
        while (!menu.CloseWithGame)
        {
            Thread.Sleep(500);
            menu.SaveAll();
        }
    }

    // Shut the overlay down on its own thread.
    closeOverlay();
}) { IsBackground = true };
tickThread.Start();

if (useGdi)
{
    OverlayWindow? overlay = null;
    closeOverlay = () =>
    {
        var window = overlay;
        if (window is { IsHandleCreated: true }) window.BeginInvoke(new Action(Application.Exit));
        else Application.Exit();
    };

    var uiThread = new Thread(() =>
    {
        Application.EnableVisualStyles();
        overlay = new OverlayWindow(game.GetWindowHandle, RenderPlugins, () => menu.KeepPluginsOnTop);
        Application.Run(overlay);
    });
    uiThread.SetApartmentState(ApartmentState.STA);
    uiThread.Start();
    uiThread.Join();
}
else
{
    using var imguiOverlay = new ImGuiOverlay(
        game.GetWindowHandle,
        RenderPlugins,
        menu.Draw,
        () => menu.IsOpen,
        () => menu.OverlayFps,
        () => menu.KeepGuiOnTop,
        () => menu.KeepPluginsOnTop,
        menu.PollHotkey);
    closeOverlay = imguiOverlay.Close;
    imguiOverlay.DeviceLog = message =>
    {
        LogLine($"[overlay] {message}");
        spikes?.Note($"overlay: {message}");
    };
    await imguiOverlay.Run();
}
lock (autoReloadGate) { autoReloadTimer?.Dispose(); autoReloadTimer = null; }
menu.SaveAll();
loader.ShutdownAll();
if (!SettingsStore.Flush(10_000)) Console.WriteLine("[settings] not every file was saved in time.");
