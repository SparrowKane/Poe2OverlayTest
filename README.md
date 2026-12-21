# Poe2Overlay

Read-only, from-scratch overlay framework for Path of Exile 2.

Design rules: the process handle is opened with PROCESS_VM_READ only, and the overlay is click-through and never takes focus.

The overlay is an ImGui/DirectX 11 window (ClickableTransparentOverlay, vendored in `ThirdParty/`, Apache-2.0). Run the Host with `--gdi` to use the older GDI window instead. The Host targets .NET 10 (`net10.0-windows`); the Core library and plugins still target .NET 8.

## Build
    dotnet new sln -n Poe2Overlay
    dotnet sln add src/Poe2Overlay.Core src/Poe2Overlay.Host plugins/SamplePlugin plugins/BuffList
    dotnet build -c Release
Copy the built SamplePlugin.dll into the Host output's `plugins/` folder. The game must run in windowed or borderless mode for the overlay to show.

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

## Plugin data folder
Plugin settings and logs (for example `BuffList.json`) live in `data/` at the project root, not in the build output, so rebuilding
or deleting `bin/` never touches them. The Host finds the project root by walking up from the executable. To use another folder,
pass `--data <path>` or set the `POE2OVERLAY_DATA` environment variable. If no project root is found (for example a copied
build folder), it falls back to a `data` folder next to the executable.

## Debug console (read-only)
    state                 game state, area, entity counts, area-change counter
    player                local player entity, its components, and vitals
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
