# Mission name table refresh — generated diff

Generated: 2026-12-25T13:47:55.551Z

## Inputs

- filediver string tables: `..\..\..\..\AppData\Local\Temp\fd-20261225\localization` (us 1777, cn 1776, tc 1673 items)
- HD2Runtime missions.lua: `C:/Users/madma/AppData/Local/Temp/missions-20261225.lua` (SHA-256 `528b5d37e25782020e20e9a2fba6bdcefd6a4d22f78f3fd7d0c14a54be1065aa`)
- Mission tables: `src/Data/mission_names.json`, `src/Data/mission_names_en.json`
- Name mapping: HD2Runtime `domains/missions.lua` (`nameText.name` = text ID) joined to filediver `strings_missions_*.strings.json` (`Key`). Credits: SkyeShade/HD2Runtime and xypwn/filediver.

## Result

- Plugin keys: 134 (kept unchanged)
- Legacy hashes kept verbatim: 7 (0001c101, 026fbf14, 28dc0896, a3e68742, c17a6e70, c62342f1, cf059878)
- Chinese names replaced with official game text: 0
- Chinese names filled from upstream V35 (no official text): 0
- English names replaced with HD2Runtime game-derived text: 0
- No usable official text, kept: 1
- Manual additions: 0
- Unchanged entries: 134
- Total cell changes: 0

## Changes

| hash | field | old | new | text ID | game tc | source |
|---|---|---|---|---|---|---|

## Manual additions

| hash | zh | en | tc | text ID | source |
|---|---|---|---|---|---|
| a6503b8e | 没收资产 | Confiscate Assets | 沒收物資 | 3141709354 | User-reported in-game name matched by value to official strings_missions_cn (Key 3141709354, us = CONFISCATE ASSETS); absent from HD2Runtime and game.dll static bytes. |

## Upstream fallbacks

| hash | zh | text ID | source |
|---|---|---|---|
| 5b633ea7 | 中和异常遗物 | 59953981 | upstream HD2LobbyBrowser V35; official strings_missions_cn has no usable entry, official text wins if one is added |
