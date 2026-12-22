# Poe2Overlay

From-scratch overlay framework for Path of Exile 2.

Design rules: The overlay is click-through. The framework has read and write access to the game's memory.

The overlay is an ImGui/DirectX 11 window (ClickableTransparentOverlay, vendored in `ThirdParty/`, Apache-2.0). Run the Host with `--gdi` to use the older GDI window instead. Everything (Host, Core, GameOffsets and plugins) targets .NET 10 (`net10.0-windows`).

## Build
    dotnet build Poe2Overlay.slnx -c Release
Each plugin project automatically copies its built DLL into the Host output's `plugins/` folder via its `CopyToHost` target. The game must run in windowed or borderless mode for the overlay to show. If the game runs elevated, `Poe2Overlay.Host` will detect `Access Denied` on attach and prompt you to restart it as Administrator.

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
(`Life`, `Render`, `Positioned`, `Targetable`, `Chest`, `ObjectMagicProperties`, `Mods`, `Player`, `Base`, `Buffs`, `Stats`,
`WorldItem`, `Stack`, `Charges`, `Shrine`, `RenderItem`, `StateMachine`, `Actor`, `Transitionable`, `TriggerableBlockage`, `Monolith`); the class name is the
game's component name, and values are read live through the GameOffsets structs, so fixing a struct fixes every plugin.
`EntityKind` includes `Player`, `Monster`, `Npc`, `WorldItem`, `Chest`, `Terrain`, `Portal`, `Shrine`, and `AreaTransition`.
`GameController.ServerData` gives a lazy snapshot of the local player's `ServerDataStructure` and `PlayerInventories` (including `Base`, RePoE metadata, `Stack`, and `Charges` for flasks).
As in ExileCore, an `Entity` object lasts as long as the entity does, `Pos` is read live, and plugins can override
`EntityAdded` / `EntityRemoved` (see `plugins/MonsterOverlay`). `AreaChange` runs first and should clear the plugin's collections.
`GameController.Terrain` is the area's walkable grid (`IsWalkable(x, y)`); `plugins/TerrainOverlay` draws it around
the character. Turn it off in the menu once you have checked it.
`GameController.LargeMap` gives the open map's centre and grid-to-pixel scale; `plugins/MapOverlay` draws the walls
and monsters on it. `TerrainData.HeightAt(x, y)` gives ground height.
To add a component: write `public sealed class Foo : EntityComponent` in `Entities/Components.cs`. `plugins/MonsterOverlay` is the example.

`Buffs.StatusEffects` lists an entity's effects (name, time left, charges, source id, flask slot), enriched with RePoE display name/description/category when `data/repoe/buffs.json` is loaded; `HasBuff(name)` and `GetBuff(name)` are shortcuts.
`Stats` holds the (key, value) pairs the game keeps for an entity: `StatsChangedByItems`, `StatsChangedByBuffsAndActions`, `AllStats`, `GetValue`, `GetNamedStats`.
`Base` exposes `RePoEItem` and `DisplayName` (live name with RePoE fallback).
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
Press **Insert** (configurable) in game to open the settings window (it includes the overlay FPS limit); it is click-through the rest of the time. Plugins written against the
older `IPlugin` interface keep working unchanged.

## Porting ExileCore2 plugins (compatibility layer)
`src/Poe2Overlay.Compat.ExileCore2` provides the `ExileCore2.*` namespaces on top of Core, so an ExileCore2 plugin can be ported by pointing
its project at this one (see `plugins/ExileCore2Demo`) instead of `ExileCore2.dll`. It is source compatible, not binary compatible.
What exists so far: `ExileCore2.BaseSettingsPlugin<T>` (`OnLoad`, `Initialise`, `AreaChange(AreaInstance)`, `EntityAdded/EntityRemoved(Entity)`,
`Tick`, `Render`, `DrawSettings`, `OnClose`, `LocalPlayer`, `LogMessage`, `LogError`, `DirectoryFullName`, `ConfigDirectory`), `ExileCore2.GameController`
(`Game`, `IngameState`, `Data`, `Camera`, `EntityListWrapper`, `Area`, `Player`, `WorldToScreen`, `Core`), `ExileCore2.Shared.Interfaces.ISettings`,
the setting nodes in `ExileCore2.Shared.Nodes` (`ToggleNode`, `RangeNode<T>`, `ColorNode`, `HotkeyNode`, `TextNode`, `ListNode`, `ButtonNode`),
attributes in `ExileCore2.Shared.Attributes` (`MenuAttribute`, `SubmenuAttribute`, `ConditionalDisplayAttribute` — all handled at runtime by `SettingsUi` and `SettingsStore`), `MonsterRarity` in `ExileCore2.Shared.Enums`,
`AreaInstance` / `Entity` (with `GetComponent<T>()`, `TryGetComponent<T>()`, `HasComponent<T>()`, and `Rarity`) in `ExileCore2.PoEMemory.MemoryObjects`,
and typed component wrappers in `ExileCore2.PoEMemory.Components` (`Life`, `Render`, `Positioned`, `Targetable`, `Chest`, `ObjectMagicProperties`, `Mods`, `Player`, `Base`, `Buffs`, `Stats`, `WorldItem`, `Stack`, `Charges`, `Shrine`, `RenderItem`, `StateMachine`, `Actor`, `Transitionable`, `TriggerableBlockage`, `Monolith`).
Thin shims for `ExileCore2.Graphics`, `ExileCore2.Input`, and live UI tree reading via `ExileCore2.PoEMemory.Element` (`IngameUi.GetElement(name)`) are also included.
`AreaInstance.Area` (`Id`, `Name`, `Act`, `AreaLevel`, `IsTown`, `HasWaypoint`, `IsPeaceful`, `Tags`) is read defensively from `WorldAreas.dat` via `WorldAreaReader` and enriched from `RePoEData` when loaded; if the patch offsets do not validate, `IsKnown` stays false.
`AreaInstance.Area.Id` / `Name` are empty and `IsPeaceful` is false until WorldAreas.dat is read.
Any settings class works with Core's base class if it has a public `ToggleNode Enable` property, so `ISettings` is no longer required there.

## Porting GameHelper2 plugins (compatibility layer)
`src/Poe2Overlay.Compat.GameHelper2` provides a source-compatibility layer for MordWraith/Gordin GameHelper2 plugins on top of Core:
`GameHelper.Plugin.IPSettings`, `GameHelper.Plugin.PCore<TSettings>` (`OnEnable`, `OnDisable`, `DrawUI`, `DrawSettings`, `DllDirectory`, `Core`),
and `GameHelper.RemoteObjects` (`GameHelperCore` with `GetLocalPlayerLife`/`GetLocalPlayerBuffs`/`GetLocalPlayerStats`/`GetLocalPlayerNamedStats`/`GetLocalPlayerActor`/`GetLocalPlayerPlayer` and RePoE lookups, `GameStates`, `InGameStateObject` with `HoveredEntity`/`IsUiOpen`/`GameUi` (`ImportantUiElements` + live `UiElement`), `AreaInstance` with `CurrentAreaName`/`CurrentAreaId`/`IsTown`/`AreaTags`/`ValidEntities`/`ServerData`/`PlayerInventories`/`GetInventory`, `WorldData`).
See `plugins/GameHelper2Demo` for a minimal template.

## RePoE PoE2 static data
Run `scripts/update-repoe.ps1` to download `world_areas.json`, `base_items.json`, and `buffs.json` (plus optional `mods.json` and `stats.json`) from `https://repoe-fork.github.io/poe2/` into `data/repoe/`.
The Host loads whichever files exist at startup via `RePoEData` (no network calls at runtime). Use `repoe`, `repoe area <id>`, `repoe item <metadataId>`, or `repoe buff <id>` in the console to inspect loaded entries.

## PoE2 Schema v7 Structs & Readers
`src/GameOffsets/Objects/FilesStructures/` includes typed PoE2 schema v7 layouts (`WorldAreaDatOffsets`, `BuffDefinitionsOffset`, `GrantedEffectsDatOffset`, `GrantedEffectsPerLevelDatOffset`, `ActiveSkillsDatOffset`, `StatsDatOffset`, `BaseItemTypesDatOffset`, `ModsDatOffset`) and generated enums (`PoE2SchemaEnums.cs`).
- `WorldAreaReader` reads live `AreaLevel`, `IsMapArea`, `MaxLevel`, and `Hash16` from `WorldAreas.dat` (with RePoE fallback).
- `Buffs.StatusEffects` reads live `DisplayName`, `Description`, `Invisible`, `Removable`, `CancelOnDeath`, `BuffLimit`, and `IsRecovery` from `BuffDefinitions.dat` (with RePoE fallback).
- `Base.BaseItemType` reads typed `BaseItemTypes.dat` row metadata.
- `Mods` and `ObjectMagicProperties` decode all 5 mod arrays (`Implicit`, `Explicit`, `Enchant`, `Hellscape`, `Crucible`) via `Mods.dat`.
- `Actor.ActiveSkills` and `Actor.Cooldowns` read skill/granted-effect metadata and cooldown buckets (cached with a 4 ms TTL alongside `Buffs.StatusEffects`, `Stats.AllStats`, and `AllMods`).
- `GameController` exposes safe tick-thread events: `AreaChanged`, `EntityAdded`, `EntityRemoved`, `PlayerLevelUp`, and `PlayerDied`.
- `PluginLoader` supports optional `IPluginMetadata` (`PluginApiKind`, `PluginCapabilities`), automatic disable after 10 consecutive faults (`IsDisabled`, `ResetFaults`, `ResetAllFaults`), runtime diagnostics (`GetDiagnostics` with `LastTickMs`/`MaxTickMs`/`LastRenderMs`/`MaxRenderMs`/`TotalFaults`/`LastError`, plus `ResetTimings`), and collectible in-memory hot-reload (`LoadFromCollectible`, `ReloadCollectible`) with shared-batch sibling assembly resolution for compat plugins.
- `OverlayMenu` includes a sidebar plugin filter (when 4+ plugins are loaded) and a **Diagnostics** tab with live FPS, offset/game status, **Reload offsets**, **Reload plugins**, **Auto-reload** (debounced `plugins/` DLL watcher), **Reset timings**, per-plugin fault/timing table with **Reset** / **Reset all faults**, and a filterable **Recent Logs** viewer with **Copy logs** and **Clear logs**.
- `BaseSettingsPlugin<TSettings>` exposes `Storage` (`PluginStorage`) and `Notifier` (`PluginNotifier`) from `OnLoad` onward. Built-in plugins: `XpBar` includes rolling XP/hour, time-to-level, session XP, and a reset button; `BuffList` supports opt-in low-time flask and wildcard-matched buff alerts (`alerts` in `data/BuffList.json`); `LootHighlighter` highlights ground drops by rarity/currency with opt-in drop alerts; `MinionTracker` shows active deployed entities grouped by skill name with optional drop alerts; `MonsterOverlay` highlights rare/unique monsters with optional proximity alerts.
- Stateful / interactive plugin services (`PluginServices.cs`) are wired into `PluginContext` per plugin by `PluginLoader.CreatePluginContext`:
  - `Storage` (`PluginStorage`) — sandboxed local storage under `data/plugin-storage/<plugin>/` with atomic writes, JSON helpers, and path-traversal guards.
  - `Notifier` (`PluginNotifier`) — rate-limited audio/console alerts (`TryBeep`, `TrySystemAlert`, `Log`).
  - `Http` (`PluginHttpClient`) — opt-in outbound HTTP helper populated when a plugin declares `PluginCapabilities.Network` (for webhooks, price-check APIs, or dashboards).
- `UiElementReader` (plus `ExileCore2.PoEMemory.Element` and `GameHelper.RemoteObjects.UiElement`) includes `ReadChildByPath` / `GetChildByPath` and `FindChildByStringId`.

## Writing memory
`Memory.Write<T>(resolve, value, expect)` and `Memory.WriteBytes(resolve, bytes)` are available through `PluginContext.Memory`
and `GameController.Memory` (also in the ExileCore2 layer). The framework itself never writes.

`resolve` follows the pointers to the address and is run twice right before writing, so do the lookup inside it:

    var result = Memory.Write<float>(
        () => { var owner = Memory.ReadPointer(rootAddress); return owner == 0 ? 0 : owner + fieldOffset; },
        newValue,
        expect: current => current is > 0f and < 100f);

The write is refused unless both lookups agree, the whole range is committed and writable, and `expect` (optional)
accepts the current value. The `WriteResult` says which check failed. No check can guarantee the game will not crash.
Changes are to the client's copy only, so values the server owns are not changed on the server.

## Offline Tests
Run the zero-dependency verification suite (`tests/Poe2Overlay.Tests`) to check all 89 `Marshal.OffsetOf` struct assertions, `RePoEData` loading and O(1) name lookups, `OffsetStore` / `SettingsStore` round-trips (including `.bak` recovery and `.corrupt` fallback), `LogBuffer`, `PluginStorage` concurrency, `PluginLoader` fault isolation/diagnostics/capabilities, and collectible sibling assembly resolution (139 checks total):
    dotnet run --project tests/Poe2Overlay.Tests -c Release

## Plugin data folder
Plugin settings and logs (for example `BuffList.json`) live in `data/` at the project root, not in the build output, so rebuilding
or deleting `bin/` never touches them. The Host finds the project root by walking up from the executable. To use another folder,
pass `--data <path>` or set the `POE2OVERLAY_DATA` environment variable. If no project root is found (for example a copied
build folder), it falls back to a `data` folder next to the executable.

## Debug console
    state                 game state, area, entity counts, area-change counter
    player                local player entity, its components, and vitals
    ebuffs [hexaddr]      buffs of the hovered entity (or one by address)
    stats [max]           player stat key/value pairs
    skills [raw|dump <name>] local player Actor.ActiveSkills and cooldown buckets (raw: record ids; dump: one skill's bytes)
    mods [hexaddr]        BaseItemType and decoded mods on hovered entity (or by address)
    plugins [reload|resetall|reset <name>] list loaded plugins, metadata, timings, and fault/disabled state (reload, reset all, or re-enable one)
    reloadoffsets         reload config/offsets.json at runtime without restarting
    serverdata            local player ServerData, inventories, and items (with RePoE, stack, charges)
    inventory [id]        same as serverdata, optionally filtered to one inventory id
    inspect <mode>        live component checks: worlditems | shrines | portals | actor | monoliths | doors
    uihover [sec]         scan InGameState for UI-hover candidates while hovering an inventory item or loot label
    repoe [area|item|buff <id>]  inspect loaded offline RePoE PoE2 data
    entities [max]        awake entities with metadata path and component count
    heapscan              legacy heap scan for Life component objects
    unique [hexaddr]      field diff between one heapscan hit and the others
    read <hexaddr> <type> typed reads (int, uint, long, float, ptr, str16, str8)
    base                  module base and size
    stamp [version]       record the running game's version and module size in offsets.json (only works once the player reads correctly)

## After a game patch
1. Run `state`. If it says the signature is outdated, update the pattern in `signatures.GameStates` and re-run.
2. Run `player`. The status line names the first failing hop; fix that struct in `offsets.json`.
3. Once everything reads correctly, type `stamp`. It writes `gameVersion` and `moduleSize` into both `config/offsets.json` and the build copy, and the Host then warns at startup when the game's module size no longer matches (a likely patch). Restart the Host to pick the values up.

## What you must supply
The values in `config/offsets.json` come from observing a live client (debugger or ReClass) and from published
layouts; they are unverified until you have run `state` and `player` against your own client.
