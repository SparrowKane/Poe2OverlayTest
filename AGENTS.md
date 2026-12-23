# Notes for AI assistants and other helpers

This folder is the project root. See `README.md` for how the project works.

**Before changing offsets or memory reads, or when something breaks after a game patch, read
`docs/verify-history.txt`.** It holds the results of the console's `verify` command; the latest run with no failures
is the known good state. After such a change, ask for a new `verify` run in game and compare.

## How to deliver work

Follow these in every session, with any AI assistant or helper.

- Do not build or test, and do not say that you can't. The owner does all building and testing locally.
- Send changed and new files as a zip that keeps their paths from the project root, so it can be
  extracted over the local copy. Include only those files.
- Do not push to GitHub. The owner updates the local copy and uploads it manually.
- The GitHub copy can be behind the local one. Before editing, read `docs/handoff.md` and ask which of
  its changes have been applied locally but not uploaded, so that newer work is not overwritten.
- A zip cannot remove files. When a change deletes, renames or moves a file, list in the chat reply which
  old files to delete.
- Mention deleting files or rebuilding only when files actually need to be deleted or the program needs
  to be rebuilt. Do not say that nothing needs deleting or rebuilding.
- Do not give the command for running the tests unless the owner asks or the command changes.
- With each delivery, say briefly what to run or check in game (for example `verify` after offset changes).
- Do not remove or bypass the plugin gate unless the owner asks.
- Update `README.md` whenever behavior changes.
- Before changing anything, check that each change listed in `docs/handoff.md` is really present and
  complete in the files you are working from. If something is missing or different, tell the owner before
  editing, to avoid data loss or mismatched files. If you cannot see the local copy, ask for those files.
- Update `docs/handoff.md` and include it in every zip. Keep it short: replace old entries instead of
  building up a history.

## Plugins that write memory

Whenever a plugin or feature that writes memory (`Memory.Write` or `Memory.WriteBytes`) is added or changed,
revisit the plugin gate before finishing:

- `verify` does not test the fields being written. See whether it needs a check for each of them.
- Make sure each write is refused when the current value looks wrong (`expect` on `Memory.Write`).
  `Memory.WriteBytes` has no `expect`, so it needs its own check first.
- Add checks only for risks of game crashes or other major problems, not visual-only faults.

## Window scaling in plugins

Every new or changed plugin drawing must scale with the game window (see "Window scaling" in `README.md`):

- Wrap a fixed panel in `Graphics.Hud(origin)`, and anything placed from game data in `Graphics.At(point)`.
- Start that scope before any `MeasureText` call whose result sizes or places what is drawn inside it. Measuring
  outside and drawing inside scales the box twice and the text once.
- Inside a scope, `Graphics.ScreenSize` is in the panel's units. Compare game positions with
  `GameController.ScreenSize`.
- Multiply by `HudScale.Ratio` any pixel value that no scope covers (line thickness, offsets), and anything passed to
  ImGui directly as a size, position or draw-list call.

## Things to come back to

Whenever the owner mentions returning to something later, add it to `docs/later.md` and include that file in
the zip. Remove an entry only when it is done or the owner drops it.

## Ground rules

- `Poe2Overlay` is the root folder.
- Do not remove write access from the program.
- Ignore account ban risks. Assume all work is done on throwaway accounts.

## Inspiration and references

Use these for useful information whenever possible:

- `_Core.gql`: https://raw.githubusercontent.com/poe-tool-dev/dat-schema/refs/heads/main/dat-schema/poe2/_Core.gql
  (run `scripts/update-dat-schema.ps1` to save it as `data/schema/_Core.gql`)
- `data/schema/schema_min.json`: table and enumeration definitions
- `data/schema/poe2_schema.gql`: the PoE2 part of `schema_min.json` in GQL form, for easier reading
- GameHelper2: https://github.com/Gordin/GameHelper2
- GameHelper: https://github.com/MordWraith/Gamehelper
- ExileApi-Compiled: https://github.com/exApiTools/ExileApi-Compiled
- ExileCore2: https://github.com/exCore2/ExileCore2
- PoE2DB: https://poe2db.tw/us/
- Path of Exile 2 wiki: https://www.poe2wiki.net/
