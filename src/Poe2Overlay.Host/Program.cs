using System.Globalization;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;
using Poe2Overlay.Core.Plugins;
using Poe2Overlay.Host;

var baseDir = AppContext.BaseDirectory;
var offsets = OffsetStore.Load(Path.Combine(baseDir, "config", "offsets.json"));
var dataDirectory = ResolveDataDirectory();
Console.WriteLine($"Plugin data folder: {dataDirectory}");

Console.WriteLine($"Offsets file game version: {offsets.GameVersion}");
Console.WriteLine($"Waiting for {string.Join(" / ", offsets.ProcessNames)}...");
GameProcess? game;
while ((game = GameProcess.Attach(offsets.ProcessNames)) is null) Thread.Sleep(1000);
Console.WriteLine($"Attached to {game.Process.ProcessName}. Base 0x{game.BaseAddress:X}, size 0x{game.ModuleSize:X}");
CheckGameBuild();

var memory = new MemoryReader(game);
var signatures = new SignatureScanner(game);

GameReader reader;
EntityScanner entityScanner;
try
{
    reader = new GameReader(memory, offsets, signatures, Console.WriteLine);
    entityScanner = new EntityScanner(game, memory, offsets); // debug heap scan only
}
catch (KeyNotFoundException ex)
{
    Console.WriteLine($"offsets.json is incomplete: {ex.Message}");
    return;
}

// Resolve the signatures once now so a bad or outdated pattern is reported right away.
// If it fails, the tick loop below keeps retrying every few seconds.
reader.EnsureResolved();

var tracker = new PlayerTracker(reader, Console.WriteLine);
var controller = new GameController(memory, offsets, reader, tracker, dataDirectory, Console.WriteLine);
Poe2Overlay.Core.Entities.Components.StatNames.TryLoad(Path.Combine(dataDirectory, "stat_names.json"), Console.WriteLine);
RePoEData.LoadFromDirectory(Path.Combine(dataDirectory, "repoe"), Console.WriteLine);
var ctx = new PluginContext
{
    Memory = memory,
    Offsets = offsets,
    Player = tracker,
    Game = reader,
    DataDirectory = dataDirectory,
    Log = Console.WriteLine,
    Controller = controller,
};

var loader = new PluginLoader();
loader.LoadFrom(Path.Combine(baseDir, "plugins"), ctx);
var menu = new OverlayMenu(() => loader.Plugins, dataDirectory, Console.WriteLine);
CrashSave.Install(menu.SaveAll);

var lastEntities = new List<EntityInfo>();
var snapshot = new List<(string Label, nint Address, byte[] Data)>(); // used by the snap / diff commands

// ---- Command prompt (read-only helpers for exploring the game) ----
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
                case "base": Console.WriteLine($"Base 0x{game!.BaseAddress:X}, size 0x{game.ModuleSize:X}"); break;
                case "state": StateCommand(); break;
                case "player": PlayerCommand(); break;
                case "buffs": BuffsCommand(); break;
                case "ebuffs": EntityBuffsCommand(parts); break;
                case "stats": StatsCommand(parts); break;
                case "skills": SkillsCommand(); break;
                case "mods": ModsCommand(parts); break;
                case "plugins": PluginsCommand(parts); break;
                case "reloadoffsets": ReloadOffsetsCommand(); break;
                case "repoe": RepoeCommand(parts); break;
                case "serverdata":
                case "inventory": InventoryCommand(parts); break;
                case "inspect": InspectCommand(parts); break;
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
    "Commands:  state | player | buffs | ebuffs [hexaddr] | stats [max] | skills | mods [hexaddr] | plugins [reset <name>] | reloadoffsets\n" +
    "           repoe [area|item|buff <id>] | serverdata | inventory [id] | inspect <worlditems|shrines|portals|actor|monoliths|doors>\n" +
    "           entities [max] | heapscan | unique [hexaddr] | read <hexaddr> <int|uint|long|float|ptr|str16|str8> | base | stamp [version]\n" +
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
    var stats = controller.Player?.GetComponent<Poe2Overlay.Core.Entities.Components.Stats>();
    if (stats is null) { Console.WriteLine($"Player Stats component unavailable: {controller.Status}"); return; }
    var byItems = stats.StatsChangedByItems;
    var byBuffs = stats.StatsChangedByBuffsAndActions;
    Console.WriteLine($"{byItems.Count} stats from items, {byBuffs.Count} from buffs/actions; weapon set {stats.CurrentWeaponIndex}; shapeshifted {stats.IsShapeshifted}; {Poe2Overlay.Core.Entities.Components.StatNames.Count} names loaded");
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
            Console.WriteLine($"    ({item.SlotX},{item.SlotY})-({item.EndX},{item.EndY}) {label}{extra}");
        }
    }
}

void SkillsCommand()
{
    var player = controller!.Player;
    if (player is null) { Console.WriteLine("Local player not available."); return; }
    var actor = player.GetComponent<Poe2Overlay.Core.Entities.Components.Actor>();
    if (actor is null) { Console.WriteLine("Player has no Actor component."); return; }

    var skills = actor.ActiveSkills;
    Console.WriteLine($"Active skills ({skills.Count}):");
    foreach (var s in skills)
    {
        var label = s.DisplayedName.Length > 0 ? s.DisplayedName : (s.ActiveSkillId.Length > 0 ? s.ActiveSkillId : s.GrantedEffectId);
        Console.WriteLine($"  lvl {s.SkillLevel,2}  {label,-32} id={s.SkillId}  uses={s.TotalUses}  cd={s.CooldownMs}ms  cast={s.CastTimeMs}ms  gem={s.IsGem}  support={s.IsSupport}");
    }

    var cds = actor.Cooldowns;
    Console.WriteLine($"Cooldowns ({cds.Count}):");
    foreach (var c in cds)
        Console.WriteLine($"  skill=0x{(uint)c.ActiveSkillsDatId:X8}  active={c.ActiveCooldownCount}/{c.MaxUses}  total={c.TotalCooldownTimeMs}ms  cannotUse={c.CannotBeUsed}");
}

void ModsCommand(string[] p)
{
    Poe2Overlay.Core.Entities.Entity? target;
    if (p.Length > 1 && long.TryParse(p[1].TrimStart('0', 'x', 'X'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rawAddr))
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
        if (hovered is null) { Console.WriteLine("No hovered entity (pass a hex address or hover an entity in game)."); return; }
        target = controller.EntityList.FirstOrDefault(e => e.Address == hovered.Address);
        if (target is null) { Console.WriteLine($"Hovered entity 0x{hovered.Address:X} is not in EntityList."); return; }
    }

    var baseComp = target.GetComponent<Poe2Overlay.Core.Entities.Components.Base>();
    if (baseComp?.BaseItemType is { } bt)
        Console.WriteLine($"BaseItemType: {bt.Name} ({bt.Id})  size={bt.Width}x{bt.Height}  dropLvl={bt.DropLevel}  domain={bt.ModDomain}  corrupted={bt.IsCorrupted}");

    var mods = target.GetComponent<Poe2Overlay.Core.Entities.Components.Mods>()?.AllMods
        ?? target.GetComponent<Poe2Overlay.Core.Entities.Components.ObjectMagicProperties>()?.AllMods
        ?? Array.Empty<Poe2Overlay.Core.Entities.Components.ItemMod>();

    Console.WriteLine($"Entity 0x{target.Address:X} ({target.Path}) — {mods.Count} mods:");
    foreach (var m in mods)
        Console.WriteLine($"  [{m.Category,-9}] {m.GenerationType,-10} lvl {m.Level,2}  {m.Id,-32} \"{m.Name}\"  values=[{string.Join(", ", m.Values)}]");
}

void PluginsCommand(string[] p)
{
    if (p.Length >= 3 && p[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
    {
        var name = string.Join(' ', p.Skip(2));
        var plugin = loader!.Plugins.FirstOrDefault(pl => pl.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (plugin is null) { Console.WriteLine($"Plugin '{name}' not found."); return; }
        loader.ResetFaults(plugin);
        Console.WriteLine($"Reset fault counter and re-enabled plugin '{plugin.Name}'.");
        return;
    }

    Console.WriteLine($"Loaded plugins ({loader!.Plugins.Count}):");
    foreach (var pl in loader.Plugins)
    {
        var disabled = loader.IsDisabled(pl) ? " [DISABLED]" : "";
        var meta = PluginLoader.GetMetadata(pl);
        var info = meta is null ? "" : $"  v{meta.Version} by {meta.Author} [{meta.ApiKind}] caps={meta.Capabilities}";
        Console.WriteLine($"  {pl.Name}{disabled}{info}");
    }
}

void ReloadOffsetsCommand()
{
    var path = Path.Combine(baseDir, "config", "offsets.json");
    offsets!.Reload(path);
    Console.WriteLine($"Reloaded {path} (gameVersion={offsets.GameVersion}, expectedModuleSize={(offsets.ExpectedModuleSize is { } ms ? $"0x{ms:X}" : "unset")}).");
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
                Console.WriteLine($"  entity={d.EntityId} skill=0x{(uint)d.ActiveSkillsDatId:X8} type={d.DeployedObjectType} count={d.Counter}");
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

// Compares the running game's main module size with offsets.json. Only warns: nothing is blocked.
void CheckGameBuild()
{
    var running = (long)game!.ModuleSize;
    var expected = offsets.ExpectedModuleSize;

    var fileVersion = "";
    try { fileVersion = game.MainModule.FileVersionInfo.FileVersion ?? ""; } catch { /* not available */ }
    if (!string.IsNullOrWhiteSpace(fileVersion)) Console.WriteLine($"Game executable file version: {fileVersion}");

    if (expected is null)
        Console.WriteLine("[build] offsets.json has no gameVersion/moduleSize yet. Once 'player' shows your character correctly, type 'stamp' to record this build and turn on the patch check.");
    else if (expected == running)
        Console.WriteLine($"[build] the game's module size matches offsets.json (0x{running:X}).");
    else
        Console.WriteLine($"[build] WARNING: the game's module size is 0x{running:X} but offsets.json was verified against 0x{expected:X}. " +
                          "The game has probably been patched, so offsets and signatures may be outdated. Plugins will still run.");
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

var tickThread = new Thread(() =>
{
    var sinceSave = System.Diagnostics.Stopwatch.StartNew();
    string? lastTickFault = null;
    while (game.IsAlive)
    {
        // A fault in one update must never end this loop: the autosave below runs on this thread, so a dead loop
        // would silently stop saving settings. Log each distinct fault once and carry on.
        try { tracker.Update(); controller.Update(); loader.Tick(); }
        catch (Exception ex)
        {
            var fault = $"{ex.GetType().Name}: {ex.Message}";
            if (fault != lastTickFault) { lastTickFault = fault; Console.WriteLine($"[tick] update failed, continuing: {ex}"); }
        }

        // Autosave, so a crash or a closed console loses at most the last second. Unchanged files are not rewritten.
        if (sinceSave.ElapsedMilliseconds >= 1000)
        {
            sinceSave.Restart();
            try { menu.SaveAll(); } catch (Exception ex) { Console.WriteLine($"[settings] autosave failed: {ex.Message}"); }
        }
        Thread.Sleep(50);
    }

    // The game closed: shut the overlay down on its own thread.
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
        overlay = new OverlayWindow(game.GetWindowHandle, loader.Render, () => menu.KeepPluginsOnTop);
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
        loader.Render,
        menu.Draw,
        () => menu.IsOpen,
        () => menu.OverlayFps,
        () => menu.KeepGuiOnTop,
        () => menu.KeepPluginsOnTop,
        menu.PollHotkey);
    closeOverlay = imguiOverlay.Close;
    await imguiOverlay.Run();
}
menu.SaveAll();
loader.ShutdownAll();
