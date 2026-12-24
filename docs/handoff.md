# Handoff

Current state of the work, for the next session. Updated with every delivery (see `AGENTS.md`).

Last updated: 2026-12-24. Based on GitHub commit `c468488`.

## Last finished changes

- `performance.log` to 2026-12-24 01:14: no `Entity buff log Tick` stall after 2026-12-23 22:56.
- Checked in game: Diagnostics timings; terrain signature scans use their own lock (no `lock:` lines, no slow gear
  compare). The temporary `lock:` and `memory:` timing lines are kept for now.
- Checked in game: the area shows correctly after changing characters; "Close when the game closes" works.
- Not yet checked: graphics device recovery after a driver reset (see `docs/later.md`).
- Owner requirement: never attach to a new or second game instance without a restart of the Host, whatever the settings.

- `AGENTS.md`: added "Files from the built copy" (ask for files that are created or updated outside the source copy).
- Latest `verify` baseline: 2026-12-23 19:58, 11 of 11 passed (from the built copy's `docs/verify-history.txt`).

- Added `data/stat_names.json` (30201 names) from the owner's latest GameHelper2 zip (`GameStats.cs`; key = Stats.dat row + 1;
  "+", "-", "%" in ids are spelled positive_, negative_, percentage). Regenerate after a patch. In-game check pending.
- Same zip: no `GameOffsets` field or signature differences.

- Unverified Glory tracking info from Discord is saved in `docs/glory-notes.md`. The read-only console
  command `glory` tests it; in-game check pending.

- Owner requirement: in-game testing is very limited. Prefer fixes and changes that need none, beyond at most looking at
  overlay visuals.

- Settings saving: a held file is retried, and an interrupted save is recovered (`SettingsStore.cs`, with offline tests;
  owner's tests passed 2026-12-24).

- Plugin loading: a plugin that fails to start is closed, and no longer hides the others in its DLL
  (`PluginLoader.cs`, with offline tests; owner's tests passed 2026-12-24).

- Temporary testing plugins: duplicate functions condensed, one owner each (`docs/temporary-plugins.md`). `ApiDemo`
  removed; compatibility demos draw nothing; monster counts moved to Monster overlay, item drop level to Loot
  highlighter, area name to Status panel. Checked in game.

- Known friendlies (`KnownFriendlies.cs`, `Entity.IsKnownFriendly`) are hidden on Monster overlay and Map overlay.
  Checked in game. The swarm cannot be targeted. The reaction-byte friendliness test is still unconfirmed.

- Input Limiter and shared sender added: `src/Poe2Overlay.Core/Interaction/`, `plugins/InputLimiter/`, a write gate in
  `MemoryReader` (`WriteResult.Limited`), `Program.cs`, `Poe2Overlay.slnx`, offline tests. Kicks are read from
  `logs/Client.txt`. Owner's tests passed (0 failed, 2026-12-24); the settings page shows it is
  counting and watching the log. A real kick is not yet seen (`docs/later.md`).
- Input hooks are now reinstalled every 2 s (`InputControl.cs`), because Windows can remove them silently. Owner's
  Client.txt confirms the log line layout the watcher expects (checked against other disconnect lines).
- Limiter checked in game with a fake kick line: warning, console line and temporary limit work (the first attempt
  showed nothing; cause unknown).
- Entity buff log: file writes moved off the update thread and monster scans limited to 10 ms per update, after
  128 to 757 ms stalls in `performance.log`.

## Next task (chosen by the owner; step 1 delivered 2026-12-24)

A hybrid map plugin from ExileCore2's Radar (read at 8e228df) and MinimapIcons (read at 25b8c9b). Neither has a license
file: write our own code from their behavior, and do not copy their code or data files.

- Step 1, delivered in `Poe2Overlay-areamap-step1.zip`: `plugins/AreaMap/` (walls, monsters, entity markers,
  remembered when out of range), a `MinimapIcon` component (`Components.cs`, `MinimapIconOffsets.cs`),
  `Poe2Overlay.slnx`, `README.md`, `docs/temporary-plugins.md` (Map overlay marked for removal). Checked in game: draws as intended.
- Follow-up in `Poe2Overlay-areamap-fix1.zip`: used things lose their marker or label, checkpoints are diamonds.
- `Poe2Overlay-areamap-fix4.zip` (includes fix1 to fix3): travel screen = GameUi child 65, completed icons by name,
  exit destinations (searched for in the `AreaTransition` component), spirit paths logged. In-game check pending.
- Owner requirements: usable objects are labelled until used (not ordinary chests); checkpoints only while not active.
- `Poe2Overlay-areamap-fix5.zip` (after fix4): tile names (`TerrainData.Tiles`), named places from an owner-supplied
  `data/targets.json` (`plugins/AreaMap/Targets.cs`), exit labels hidden once on screen, per area instance. In-game
  check pending. Travel screen, checkpoint and mechanic labels: owner confirmed.
- Open: Azmerian Spirit labels wait for their paths from `data/AreaMap.log`.
- Not in step 1: hidden-monster state, special-mod icons, hiding a game icon the game itself has hidden, and the small
  minimap.
- Step 2, delivered in `Poe2Overlay-areamap-step2.zip`: routes to exits and named places on the large map and
  optionally in the world (`plugins/AreaMap/Paths.cs`, `AreaMap.cs`), with "Lines to zone transitions" and a place
  picker. In-game check pending. Not done: automatic naming of places without `data/targets.json`.
- Owner (2026-12-24): the drawings look accurate. New to-do items are at the top of `docs/later.md`.

- Owner confirmed step 2 works. Delivered after it in `Poe2Overlay-flask-colors.zip` (in-game check pending): a colour
  per route; new `plugins/AutoFlask/` (own code, from ReAgent's behaviour; ReAgent has no license file);
  `TryPluginAction` now requires the game to be focused (this completes the mandatory focus item); `Poe2Overlay.slnx`,
  `README.md`.
- Owner confirmed Auto flask works; "paused: chat open" showed with chat closed.
- Delivered in `Poe2Overlay-flask-queue.zip` (in-game check pending): chat open now read from element flag 0x40000
  (`IngameStateReader.cs`, fixes all `IsOpen(Chat)` users); "Queue recovery" and charge cost with modifiers
  (`AutoFlask.cs`); `LifePerUse`/`ManaPerUse` in `RePoEData.cs`; `README.md`, `docs/later.md`.
- Unchecked assumptions: queued uses show as flask effects with time left; RePoE flask duration is in tenths of a
  second; charge cost from the game is before modifiers; item quality is not included.

- Flask amounts verified (2026-12-24): mana 226 is right (belt: 37% increased mana recovery from Flasks). The log showed
  queued uses as separate effects (the newest runs, older ones pause), and no plugin use queued past the maximum.
  Delivered in `Poe2Overlay-flask-clean.zip`: override settings and `AutoFlask.log` removed; the queue now counts only
  the game's effects (one press at 04:23:17 did nothing in game but was counted before).

## Next steps

1. Game patch of 2026-12-23 (build-20261223-022830, module size 0x5406000): `AreaInstance.AreaLevel` moved from
   0xCC to 0xD0. Checked in game: `verify` passes 11 of 11 and the value matches the game's Monster Level (26 in G2_6,
   where the area table says 21). `AreaHash` unchanged. `AtlasNode` and area level offsets match
   Gordin/GameHelper2 179a0a0 (signatures identical; MordWraith not yet updated). A Discord post reports Stats.dat and Animation.dat row shifts.
2. Per-frame drawing: reviewed and closed (120 FPS held; no change needed).
3. General performance, compatibility and bug fixes (not specific plugins, see `docs/later.md`).
4. GameHelper2 layer lacks GameHelper2's namespaces and static `Core`. Ask which plugins to port first.
5. ExileCore2 layer now matches ExileCore2.dll: HP and mana percentages exclude reserved amounts; `IsPeaceful` covers
   towns and hideouts (hideout = area id starting with `Hideout`; matches the area data; in-game check in `docs/later.md`).
