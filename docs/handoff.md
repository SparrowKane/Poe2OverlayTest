# Handoff

Current state of the work, for the next session. Updated with every delivery (see `AGENTS.md`).

Last updated: 2026-12-23. Based on GitHub commit `2ff9778` plus that day's two fix zips, which the owner applied
(191 tests passed) and may not have uploaded.

## Last finished changes

- Delivered, not yet built or tested: Diagnostics timings show averages, previous max and the time since reset
  (auto reset at 999:59:59). Gear inventories are read and compared in the background.
- Checked in game: the area shows correctly after changing characters; "Close when the game closes" works.
- Not yet checked: graphics device recovery after a driver reset (see `docs/later.md`).
- Owner requirement: never attach to a new or second game instance without a restart of the Host, whatever the settings.

## Next steps

1. 28-second stall (00:45:24 to 00:45:52 on 2026-12-23): explained by NVIDIA driver (`nvlddmkm`) errors in Event Viewer
   at the same times. The gear read
   behind the 130 to 175 ms `gear events` delay now runs in the background; the cause of its slowness is unknown.
   Check new `gear:` lines in `data/performance.log`.
2. Per-frame drawing performance: not yet reviewed.
3. General performance, compatibility and bug fixes (not specific plugins, see `docs/later.md`).
4. GameHelper2 layer lacks GameHelper2's namespaces and static `Core`. Ask which plugins to port first.
5. Unchecked: whether `HPPercentage` and `IsPeaceful` (towns only here) behave as in ExileCore2.
