# Notes for AI assistants and other helpers

This folder is the project root. See `README.md` for how the project works.

**Before changing offsets or memory reads, or when something breaks after a game patch, read
`docs/verify-history.txt`.** It holds the results of the console's `verify` command; the latest run with no failures
is the known good state. After such a change, ask for a new `verify` run in game and compare.

## Starting a session

Read `docs/handoff.md` first. Its "Next task" section says what the owner chose to work on next, and
`docs/later.md` holds reminders to raise.

## How to deliver work

Follow these in every session, with any AI assistant or helper.

- Do not build or test. The owner does all building and testing locally, so do not say that you can't, or that a
  change is untested or not built.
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

## Files from the built copy

The owner sends the source or pre-built project. Building and running happen in a different folder, so files that are
created or updated there are usually missing or out of date in what you receive. Ask for the current file before
relying on it, whenever the task needs it:

- `docs/verify-history.txt`: always ask for it before using it, as described at the top of this file.
- `config/offsets.json`: after a `stamp` run, the built copy may hold newer values.
- Logs and dumps in `data/`: `crash.log`, `performance.log`, `EntityBuffs.txt`, `EntityDump.txt`,
  `EntityOverlay.diagnostics.txt` and the `BuffList.*.txt` files.
- Settings and saved state in `data/`: `settings/`, `plugin-storage/`, `BuffList.json`.
- Downloaded data: `data/repoe/`.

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

## Temporary testing plugins

`docs/temporary-plugins.md` lists the "Temporary Testing Plugins", what each one does, and what is marked for removal.
The aim is that no two plugins do or draw the same thing.

- The group is the plugins that existed on 2026-12-23. "Temporary" describes their status for now. Do not add to the
  group, or take a plugin out of it, unless the owner says so.
- Each function lives on the one plugin best suited to it. Another plugin keeps a copy only when it needs it to work.
- Before creating a plugin, or adapting one from another source, check the list for functions it shares.
- Where there are shared functions, compare the two sources and write a new hybrid plugin from both.
- When a hybrid plugin covers a temporary plugin's function, add that function to the "To remove" table. If other
  plugins cover all of the temporary plugin's functions, so it is no longer of use, mark the whole plugin.
- Include the updated list in the zip.

## Things to come back to

Whenever the owner mentions returning to something later, add it to `docs/later.md` and include that file in
the zip. Remove an entry only when it is done or the owner drops it.
New ideas the owner wants to keep for later go under "Ideas" in that file.

## Ground rules

- Finish the shared input sender and the Input Limiter plugin before starting work on any plugin that may send input
  to, or otherwise act on, the game (see `docs/later.md`). Every such interaction, memory writes by plugins included,
  goes through that sender and counts towards its limit. The owner's own key presses and mouse clicks count too.
- `Poe2Overlay` is the root folder.
- The repository is public only until the program is finished; then it and its files will not be public.
  `data/targets.json` is in it for reference only for now.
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
- Official patch notes: https://pathofexile2.com/community/patch-notes/new (needs JavaScript; if it cannot be read,
  search the web or ask the owner to paste the notes)
- Maxroll news, patch notes and general game information: https://maxroll.gg/poe2/category/news (direct page reads
  are refused; find its articles with web search)
