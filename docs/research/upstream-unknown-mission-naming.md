# Upstream QLongYan/HD2LobbyBrowser — unknown-mission naming (no auto-fetch)

**VERDICT: No auto-fetch.** Upstream has **no code path that fetches/acquires mission text for an
unrecognized `mission_hash` from any network API**. An unknown hash resolves through exactly two
local mechanisms — (1) a deterministic primary-objective lookup (`OBJ_NAME_FALLBACK`) and (2) a
**manual** naming dialog whose result is written to a local `mission_names_custom.json`. The
built-in `mission_names.json` / `mission_names_en.json` tables are read-only at runtime and only
change when the author ships a new release. The word "自动" ("automatic") appears in the V31
changelog, but it describes *automatic local inference*, not a network fetch.

**Date:** 2026-12-13 (UTC+08:00)
**Scope:** read-only clone `C:\Users\madma\Documents\AI Workspace\qd-plugins\.scratch\qlongyan-upstream`
(`origin` = `https://github.com/QLongYan/HD2LobbyBrowser.git`). After `git fetch origin --prune`,
`origin/main` = `235773bae337ae4751f040371de98f2463fbbe16` (V33, 2026-12-12) and tag `v33` point
to the **same commit with identical trees**; all citations below therefore hold for both
`origin/main` and `v33`. Primary file: `github发布/源码/hd2_lobby_browser.py` (blob `169aad9`,
3925 lines). Companion: `github发布/源码/hd2lobby_app.py`, `github发布/使用说明.txt` (blob
`0e72425`), `github发布/CHANGELOG.md`, and the two `mission_names*.json` data files.
Research only — no product code, tests or existing docs changed.

## Question

Does upstream automatically fetch/acquire text for unrecognized missions (auto-recognition of
unknown mission names), or is it limited to manual naming plus primary-objective inference?

## Method

1. Fetched the clone (`git fetch origin --prune`), confirmed `origin/main` and `v33` are the same
   commit, and dumped the six relevant blobs with `git show origin/main:<path>`. Verified each dump
   is byte-identical to the git object (`git hash-object --no-filters` matches the blob SHA).
2. Read every `MISSION_HASH*` / `OBJ_NAME_FALLBACK` / `primary_objective` / `mis_unknown` /
   `mission_names_custom` site with line numbers.
3. Swept the whole current source for `http`, `urlopen`, `requests`, `api`, `mission`, `hash`,
   `unknown`, `name`, `fetch`, `auto` (case-insensitive), and enumerated every external host.
4. Checked the V31/V32/V33 entries and the usage notes in `github发布/使用说明.txt`, plus
   `github发布/CHANGELOG.md`.

Line references below are `origin/main:` / `v33:` + upstream path + `:line` in the **git blob**,
verified directly with `git show ... | grep -n`.

## How an unknown `mission_hash` is actually handled

The hash is parsed locally from Steam lobby key `10` (`KEY_PACKET = b"10"` at
`origin/main:github发布/源码/hd2_lobby_browser.py:325`; `PACKET_HASH = (52, 60)` at `:329`;
`parse_packet()` at `:352-371`). It is **not** obtained from a mission-name service.

The entire resolution chain is at `origin/main:github发布/源码/hd2_lobby_browser.py:1362-1369`:

```
1362  mname = MISSION_HASH.get(mhash, "") if mhash else ""
1363  mname_en = MISSION_HASH_EN.get(mhash, "")
1364  mname_derived = False
1365  if mhash and not mname:
1366      # 表里没有：用主目标推断（新环境/新目标组合会让 mission_hash 变新，主目标不变）
1367      hit = OBJ_NAME_FALLBACK.get(primary_objective(packet))
1368      if hit:
1369          mname, mname_en, mname_derived = hit[0], hit[1], True
```

There is no `else` branch, no request, and no callback. `mname_derived` is passed through to the UI
as `"mission_derived": mname_derived` (`:1419`). The three tiers, in order:

| Tier | Mechanism | Local or network? | Source |
|---|---|---|---|
| 1. Built-in tables | `MISSION_HASH.get(mhash, "")` / `MISSION_HASH_EN.get(mhash, "")` | Local file read at import only | `origin/main:github发布/源码/hd2_lobby_browser.py:155-168`, `:1362-1363` |
| 2. Primary-objective inference (V31) | `OBJ_NAME_FALLBACK.get(primary_objective(packet))` | Deterministic in-memory dict lookup on bytes already in the lobby packet | `origin/main:github发布/源码/hd2_lobby_browser.py:242-271`, `:332-349`, `:1365-1369` |
| 3. Manual naming | User clicks the "unrecognized" cell, types zh/en names, POSTs them to the local server | Local UI + local JSON write | `origin/main:github发布/源码/hd2_lobby_browser.py:2217-2249`, `:3203-3220`, `:201-234` |

### Tier 1 — built-in static tables, not runtime-fetched

`MISSION_HASH` and `MISSION_HASH_EN` are populated once at module import from packaged JSON files
(`origin/main:github发布/源码/hd2_lobby_browser.py:155-168`). `mission_names.json` is a flat
`"hash": "name"` map (e.g. `"0001c101": "击沉舰队航母"` at
`origin/main:github发布/源码/mission_names.json:2`), likewise `mission_names_en.json`. Searching the
source for `mission_names.json` / `mission_names_en.json` yields **only** those two `open(..., "r")`
calls at `:157` and `:165` — the files are never written and never downloaded at runtime.

### Tier 2 — V31/V32 primary-objective inference is a local lookup, not a fetch

`OBJ_NAME_FALLBACK` is a hard-coded ~28-entry dict literal in the source
(`origin/main:github发布/源码/hd2_lobby_browser.py:239-271`), e.g.
`"0291dd0a": ("启用石油开采", "Enable Oil Extraction")` at `:243`. Its own comment states the
purpose: after a game update the same mission gets a new `mission_hash` because the
environment/objective combination changed, but the primary objective does not, so the name is
"reconnected" to avoid a batch of "unrecognized" labels (`:239-241`).

`primary_objective()` (`origin/main:github发布/源码/hd2_lobby_browser.py:332-349`) simply slices
the first objective hash out of the lobby packet: bytes `[62:64]` = objective count, `[64:72]` = the
first 8-hex objective hash (`:341`, `:346`). No I/O whatsoever.

The UI marks such inferred names distinctly: `"mis_derived": "按主目标推断"` / `"inferred from
primary objective"` (`:498`, `:655`), appended to the hover tip at `:2869` and rendered with class
`misb guess` (`:2870`). Usage notes confirm: "任务名斜体 = 按「主目标」推断的（游戏换环境后
mission_hash 会变，主目标不变），悬停可看 hash" (`origin/main:github发布/使用说明.txt:89`).

### Tier 3 — "unrecognized" means the primary objective is also new; only manual naming remains

If the hash is not in the built-in table **and** `primary_objective()` is not in
`OBJ_NAME_FALLBACK`, `mname` stays empty and the UI renders an explicitly clickable placeholder:

```
2872  if(h) return '<span class="misb none click" data-h="'+h+'" title="'+T('mis_unknown_tip')...+'">'+T('mis_unknown')+'</span>';
```
(`origin/main:github发布/源码/hd2_lobby_browser.py:2872`; strings `"mis_unknown": "未识别任务"`
and `"mis_unknown_tip": "任务哈希 {h} 不在本地名称表里（游戏新增任务），点一下即可命名"` at
`:497` and `:499`; English `"Unknown mission"` / click-to-name tip at `:654` and `:656`.)

The click is handled by a delegated listener calling `openNameModal(h)`
(`origin/main:github发布/源码/hd2_lobby_browser.py:2246-2249`, `:2217-2229`) — a plain dialog with
two empty text inputs (`#nin_zh`, `#nin_en`; declared at `:2039-2041`). Its own help text states the
name is saved locally, not fetched: `"哈希 {h} 不在内置表里。填好名字后保存在本地
（mission_names_custom.json），以后一直有效，升级也不会丢。"`
(`origin/main:github发布/源码/hd2_lobby_browser.py:501`; English at `:658`).

Saving POSTs the **player-typed** strings to the plugin's own local HTTP server:
`fetch('/api/mission_name', ...)` with `body: JSON.stringify({hash:nameHash,zh:zh,en:en})`
(`origin/main:github发布/源码/hd2_lobby_browser.py:2232-2244`). The server handler
(`:3203-3220`, inside `do_POST` at `:3187`) calls `mission_custom_save(h, zh, en)`
(`:201-234`), which writes `mission_names_custom.json` next to the exe via atomic replace
(`:210-228`) and updates the in-memory dicts (`:231-233`). The file is listed in `PKG_DENY` so an
upgrade will not overwrite it (`origin/main:github发布/源码/hd2_lobby_browser.py:172`, `:3418`;
merged back at import by `mission_custom_load()` at `:179-198`, called at `:237`).

The usage notes are unambiguous about the human step: "任务「未识别」：主目标也是新的。点一下这个
格子，填上名字就永久记住（存在同目录 mission_names_custom.json，升级不覆盖）"
(`origin/main:github发布/使用说明.txt:90`) and "mission_names_custom.json：你自己命名的任务（点
「未识别」时生成），升级不覆盖" (`origin/main:github发布/使用说明.txt:140`).

### Network inventory — no endpoint resolves an unknown hash to a name

All external URLs in `origin/main:github发布/源码/hd2_lobby_browser.py` (exhaustive grep of
`https?://`):

| Endpoint | Purpose | Mission names? | Source |
|---|---|---|---|
| `api.github.com/repos/.../releases/latest` + ghproxy mirrors + github.com/ayakamods/bilibili | version check / exe upgrade / manual-download links | No | `:67-70`, `:105-146`, `:3371-3374`, `:3531-3544` |
| `api.helldivers2.dev/api/v1/planets` and official `WarSeason/{id}/status` (PlanetStats) | planet player counts and owners only (`statistics.playerCount`, `currentOwner`) | No | `:799-800`, `:854-873` |
| `api.helldivers2.dev/raw/api/WarSeason/{id}/status` and official `WarSeason/{id}/status` (WarStatus) | reads `planetActiveEffects[].galacticEffectId` → variant key (corrosion/gas) only | No | `:931-932`, `:959-990` |
| `974a9.playfabapi.com` | join a lobby using a local Steam auth ticket | No | `:1482`, `:1505-1506` |
| Steam API via `ctypes` (`steam_api64.dll`) | lobby enumeration and lobby key data, plus `fetch_names()` = **player/persona** names for the host column | No | `:1084-1117`, `:1160-1171`, `:1284-1300` |
| `127.0.0.1:<port>` local HTTP server | serves the UI; `/api/mission_name` is a **write** endpoint for the player's own text | No | `:3173`, `:3203-3220`, `:3905-3906` |

`hd2lobby_app.py` merely starts the same local server and contains no mission-name logic
(`origin/main:github发布/源码/hd2lobby_app.py:134`, `:157`). The runtime logic is entirely local
dict lookups plus local file I/O. There is no `GET` endpoint that returns a resolved name for an
unknown hash, and no code sends a `mission_hash` to any external service for resolution.

### Changelog wording (V31/V32/V33)

`github发布/使用说明.txt` is the maintained changelog (`github发布/CHANGELOG.md` stops at V21):

- V31 (2026-12-08): "补 7.2.0 的 7 个新任务哈希" — hashes were **added by hand** to the built-in
  table (`origin/main:github发布/使用说明.txt:170-172`).
- V31: "新增「主目标推断」：以后游戏再换环境导致 hash 变化，**自动**按主目标接上名字（斜体显示）"
  (`:173`). The "自动" here is the local `OBJ_NAME_FALLBACK` lookup described above — no network
  call.
- V31: "「未识别任务」可点开直接命名，名字存在本地，升级不丢" (`:176`).
- V32 (2026-12-09) covers upgrade/restart/join-highlight/share/auto-start-with-game; V33
  (2026-12-11) covers random join and launch arguments (`:149-168`). Neither introduces any
  mission-name acquisition. (`:149`, `:154`.)

## Conclusion — closest upstream behaviour

There is **no** automatic acquisition of text for unrecognized missions. For an unknown hash,
upstream (a) tries the packaged static tables, (b) infers a name locally from the primary objective
when the objective hash is in the hard-coded `OBJ_NAME_FALLBACK` map (shown in italics and labelled
"inferred from primary objective"), and (c) otherwise shows "未识别任务 / Unknown mission" and
waits for the player to type a name into the dialog, which is stored in
`mission_names_custom.json`. New mission names enter the built-in tables only when the author
publishes a new version. So the closest thing to "auto-recognition" is the deterministic V31
primary-objective inference — explicitly *not* a network fetch.

## Reproduction

```bash
cd "C:/Users/madma/Documents/AI Workspace/qd-plugins/.scratch/qlongyan-upstream"
git fetch origin --prune
git show origin/main:"github发布/源码/hd2_lobby_browser.py" | grep -n 'MISSION_HASH.get(mhash'
git show v33:"github发布/使用说明.txt" | grep -n '未识别\|主目标'
git hash-object --no-filters <dumped-file>   # equals the blob SHA shown above
```
