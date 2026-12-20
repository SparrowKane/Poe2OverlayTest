using System.Globalization;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;
using Poe2Overlay.Core.Plugins;
using Poe2Overlay.Host;

var baseDir = AppContext.BaseDirectory;
var offsets = OffsetStore.Load(Path.Combine(baseDir, "config", "offsets.json"));

Console.WriteLine($"Offsets file game version: {offsets.GameVersion}");
Console.WriteLine($"Waiting for {string.Join(" / ", offsets.ProcessNames)}...");
GameProcess? game;
while ((game = GameProcess.Attach(offsets.ProcessNames)) is null) Thread.Sleep(1000);
Console.WriteLine($"Attached to {game.Process.ProcessName}. Base 0x{game.BaseAddress:X}, size 0x{game.ModuleSize:X}");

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
var ctx = new PluginContext
{
    Memory = memory,
    Offsets = offsets,
    Player = tracker,
    Game = reader,
    DataDirectory = Path.Combine(baseDir, "data"),
    Log = Console.WriteLine,
};

var loader = new PluginLoader();
loader.LoadFrom(Path.Combine(baseDir, "plugins"), ctx);

var lastEntities = new List<EntityInfo>();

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
                case "base": Console.WriteLine($"Base 0x{game!.BaseAddress:X}, size 0x{game.ModuleSize:X}"); break;
                case "state": StateCommand(); break;
                case "player": PlayerCommand(); break;
                case "buffs": BuffsCommand(); break;
                case "entities": EntitiesCommand(parts); break;
                case "heapscan": HeapScanCommand(); break;
                case "unique": UniqueCommand(parts); break;
                case "read": ReadCommand(parts); break;
                default: PrintHelp(); break;
            }
        }
        catch (Exception ex) { Console.WriteLine($"Error: {ex.Message}"); }
    }
}

void PrintHelp() => Console.WriteLine(
    "Commands:  state | player | buffs | entities [max] | heapscan | unique [hexaddr] | read <hexaddr> <int|uint|long|float|ptr|str16|str8> | base");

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
        Console.WriteLine($"  {b.Name,-40} left {Seconds(b.TimeLeft),8}   total {Seconds(b.TotalTime),8}   x{b.Stacks}{(b.IsFlask ? "   flask" : "")}");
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

// ---- Overlay + plugin loop ----
OverlayWindow? overlay = null;

var tickThread = new Thread(() =>
{
    while (game.IsAlive) { tracker.Update(); loader.Tick(); Thread.Sleep(50); }

    // The game closed: shut the overlay down on its own (UI) thread.
    var window = overlay;
    if (window is { IsHandleCreated: true }) window.BeginInvoke(new Action(Application.Exit));
    else Application.Exit();
}) { IsBackground = true };
tickThread.Start();

var uiThread = new Thread(() =>
{
    Application.EnableVisualStyles();
    overlay = new OverlayWindow(game.GetWindowHandle, loader.Render);
    Application.Run(overlay);
});
uiThread.SetApartmentState(ApartmentState.STA);
uiThread.Start();
uiThread.Join();
loader.ShutdownAll();
