# Temporary testing plugins

The plugins that existed on 2026-12-23. The rules for replacing them are in `AGENTS.md`. Plugins made after that
date are not added unless the owner says so.

| Folder | Name in game | Functions |
| --- | --- | --- |
| `BuffList` | Buff list | Player buff, debuff and flask list with count and timers; hide and rename lists; low-time and new-type alerts; effect name and type logs. |
| `EntityBuffLog` | Entity buff log | Logs monster and hovered entity effects to a file; dump hotkey for the hovered entity's buffs and stats; status line. |
| `EntityOverlay` | Entity overlay | Entity path labels and markers, hovered frame, UI debug frames, status line, diagnostics text and file. |
| `ExileCore2Demo` | ExileCore2 demo | Porting template and layer load check. Draws nothing. |
| `GameHelper2Demo` | GameHelper2 demo | Porting template and layer load check. Draws nothing. |
| `GrantedSkillsOverlay` | Granted skills | Panel of skills granted by equipped items, with levels. |
| `LootHighlighter` | Loot highlighter | Ground drop names by rarity and currency, with drop level and distance; drop alerts. |
| `MapOverlay` | Map overlay | Walls and living monsters on the large map. |
| `MinionTracker` | Minion tracker | Active minions and deployed entities by skill; alert when the count drops. |
| `MonsterOverlay` | Monster overlay | Monster life bars and names by rarity; rare and unique proximity alerts; monster counts. |
| `SamplePlugin` | Status panel | Character name and level, life, mana and energy shield bars, area name, level and hash, entity counts. |
| `TerrainOverlay` | Terrain overlay | Walkable grid around the character, with a cell and height readout. |
| `XpBar` | XP bar | Experience bar and numbers, XP per hour, time to level, session XP and reset. |

## To remove

Functions now covered by a hybrid plugin.

| Temporary plugin | Function | Covered by | Whole plugin? |
| --- | --- | --- | --- |
| `MapOverlay` | Walls and living monsters on the large map | `AreaMap` (Area map) | Yes |
