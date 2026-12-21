# Poe2Overlay

Read-only, from-scratch overlay framework for Path of Exile 2.

Design rules: the process handle is opened with PROCESS_VM_READ only, and the overlay is click-through and never takes focus.

The overlay is an ImGui/DirectX 11 window (ClickableTransparentOverlay, vendored in `ThirdParty/`, Apache-2.0). Run the Host with `--gdi` to use the older GDI window instead. Everything (Host, Core, GameOffsets and plugins) targets .NET 10 (`net10.0-windows`).

## Build
    dotnet build Poe2Overlay.slnx -c Release
Copy the built SamplePlugin.dll into the Host output's `plugins/` folder. The game must run in windowed or borderless mode for the overlay to show.

## GameOffsets (GH2 structs)
`src/GameOffsets` is the typed offset library from Gordin/GameHelper2 (`[FieldOffset]` structs, patterns, helpers such as `EntityFilter`).
Core references it and reads structs through `MemoryReader.Read<T>`; `EntityListReader` is the first user. Signatures and per-patch
overrides remain in `config/offsets.json`, so existing code keeps working while more readers move onto the typed structs.
`GameController.Entities` is a snapshot list of awake entities (path, id, world/ground position, component addresses).
`GameController.IngameState` is a snapshot of the camera, the known UI panels (`UiNames`) and the hovered entity, with
`WorldToScreen(Vector3)` and `HoveredEntity` as shortcuts; `GameController.Ui` reads any UI element or its children on demand.
The `EntityOverlay` plugin is the demo for all of this: entity labels, hovered entity, and UI debug frames to check the camera and
UI maths against what you see in game.

## Entities and components (ExileCore-style)
`GameController.EntityList` gives `Entity` objects (path, id, `Pos`, `Kind`, `Rarity`, `IsAlive`, `DistanceTo`) and
`GameController.Player` is the local player as an `Entity`. Components are typed wrappers found with `GetComponent<T>()`
(`Life`, `Render`, `Positioned`, `Targetable`, `Chest`, `ObjectMagicProperties`, `Mods`, `Player`, `Base`, `Buffs`, `Stats`); the class name is the
game's component name, and values are read live through the GameOffsets structs, so fixing a struct fixes every plugin.
To add a component: write `public sealed class Foo : EntityComponent` in `Entities/Components.cs`. `plugins/MonsterOverlay` is the example.

`Buffs.StatusEffects` lists an entity's effects (name, time left, charges, source id, flask slot); `HasBuff(name)` and `GetBuff(name)` are shortcuts.
`Stats` holds the (key, value) pairs the game keeps for an entity: `StatsChangedByItems`, `StatsChangedByBuffsAndActions`, `AllStats`, `GetValue`.
Keys are Stats.dat row indexes and the process has no names for them, so to look stats up by id put a JSON object such as
`{"1234": "base_maximum_life"}` in `data/stat_names.json`; without it everything still works by number.

## How it finds your character
No memory scanning at runtime. Each tick `GameReader` follows the game's own pointers:

    "GameStates" signature -> static -> game-state object
      -> state table / state stack -> InGameState
      -> area instance (+AreaLevel, +AreaHash, +LocalPlayer, +AwakeEntities, +SleepingEntities)
      -> local player entity -> component list + name lookup -> "Life", "Player", ...

Every hop is validated (for example the Life component must point back at the entity), and `GameReader.Status` says
which hop failed, so a stale offset after a patch gives a clear message instead of wrong numbers.
All game-specific numbers live in `config/offsets.json`; after a patch you edit the JSON, not the source.
MSVC container layouts that are not game-specific (std::wstring) live in code.

## Writing a plugin (ExileCore-style API)
Derive from `BaseSettingsPlugin<TSettings>` (see `plugins/ApiDemo`). `TSettings` implements `ISettings` and declares setting nodes
(`ToggleNode`, `RangeNode<T>`, `ColorNode`, `HotkeyNode`, `TextNode`, `ListNode`, `ButtonNode`). Override `Initialise`, `Tick` (tick thread),
`Render` (UI thread, draw only), `AreaChange`, `DrawSettings`, `OnClose`. Use `GameController` for game data and `Graphics` for drawing; ImGui.NET
is referenced by Core, so `ImGui.*` is available in plugins while `Graphics.SupportsImGui` is true. Settings live in `data/settings/<PluginName>.json`.
Press **Insert** (configurable) in game to open the settings window; it is click-through the rest of the time. Plugins written against the
older `IPlugin` interface keep working unchanged.

## Plugin data folder
Plugin settings and logs (for example `BuffList.json`) live in `data/` at the project root, not in the build output, so rebuilding
or deleting `bin/` never touches them. The Host finds the project root by walking up from the executable. To use another folder,
pass `--data <path>` or set the `POE2OVERLAY_DATA` environment variable. If no project root is found (for example a copied
build folder), it falls back to a `data` folder next to the executable.

## Debug console (read-only)
    state                 game state, area, entity counts, area-change counter
    player                local player entity, its components, and vitals
    ebuffs [hexaddr]      buffs of the hovered entity (or one by address)
    stats [max]           player stat key/value pairs
    entities [max]        awake entities with metadata path and component count
    heapscan              legacy heap scan for Life component objects
    unique [hexaddr]      field diff between one heapscan hit and the others
    read <hexaddr> <type> typed reads (int, uint, long, float, ptr, str16, str8)
    base                  module base and size

## After a game patch
1. Run `state`. If it says the signature is outdated, update the pattern in `signatures.GameStates` and re-run.
2. Run `player`. The status line names the first failing hop; fix that struct in `offsets.json`.
3. Set `gameVersion` once everything reads correctly.

## What you must supply
The values in `config/offsets.json` come from observing a live client (debugger or ReClass) and from published
layouts; they are unverified until you have run `state` and `player` against your own client.
