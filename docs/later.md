# To come back to

Things the owner has mentioned returning to (see `AGENTS.md`).

- Always at the top of the list: general performance, compatibility, functionality and bug fixes.
- Toggle for other players on the area map. "Show players" exists in Area map, but cannot hide the game's own icons.
- Warn about monsters and bosses with dangerous on-death effects, and consider other boss fight aids.
- Check for, or add, access to the character stash and the guild stash (no stash code found on 2026-12-24).
- Porting or adapting ExileCore2 plugins, as well as GameHelper2 ones, into new hybrid plugins for this project.
- In-game checks below are skipped for now (owner, 2026-12-24).
- The performance log (`LogSpikes` in the Host's `Program.cs`) is wanted at least temporarily.
- The plugin gate is there "for now" and may be removed later (`RequireVerifiedBuild` in the Host's `Program.cs`).
- Test graphics device recovery with `dxcap -forcetdr` (administrator prompt, needs Windows' Graphics Tools). The owner could not run it on 2026-12-23.
- In a hideout, run `state` and check that the `WorldArea` id starts with `Hideout` (used by `IsHideout` and `IsPeaceful`). No hideout access on 2026-12-23.
- Check the console's `glory` command in game (current Glory against the skill icons; see `docs/glory-notes.md`). Required Glory can be added once that works. The owner could not test it on 2026-12-23.
- Input Limiter in game: the settings page says it is counting input and watching the game log; the kick line is in the PoE2 `logs/Client.txt` (seen so far only in PoE1 reports); after a real kick, the warning counts look right.
- Remind the owner to send `data/performance.log` after some play time, to check for `Entity buff log Tick` entries.
- Plugin candidates suggested after the map plugin, not yet approved: NinjaPricer with Loot highlighter; HealthBars
  against Monster overlay; PickIt (the sender cannot move the mouse).

- Look into adding controller support (owner, 2026-12-24). The controller layout puts some panels elsewhere in the UI.

- Remind the owner: after meeting an Azmerian Spirit, send `data/AreaMap.log` (needed for spirit labels).

## Ideas

The owner's ideas, not yet implemented. Do not start one until the owner asks.

- **Character build guides**: see whether a build from a guide site (Mobalytics.gg, Maxroll.gg) can be read and shown
  in game, for example highlighting the passive nodes to take, or scoring how closely an equipped item matches the
  guide's required or recommended one (a percentage or similar).
  Possible overlay: the build's skills, each with its intended support gems, and next to each support the minimum
  "Uncut Support Gem" level it needs, for example in brackets.
  Starting point (web search 2026-12-23, not yet verified): the game has its own Build Planner that loads `.build`
  files (JSON) from `Documents\My Games\Path of Exile 2\BuildPlanner`, and both sites offer them. The game already
  shows passive hints from these, so check what it covers first. Item scoring depends on how much item detail the
  build data holds.
