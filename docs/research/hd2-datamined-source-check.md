# hd2-datamined source check — can it refresh our mission-name tables?

**VERDICT: USE AS A LEAD ONLY.** `deepseekv41flash/hd2-datamined` is a well-cited, MIT-licensed
datamine notebook with real generators, and it is *fresher* than our HD2Runtime pin (latest build
`27243501`, matching the installed game). But it **does not contain a mission-hash → text-ID mapping
for our 134 lobby hashes**: an exhaustive scan of all 597 files found exactly **1/134** of our hashes
anywhere in the repo, and that one hit is an `objectives[].id` row with a *different* name
(`815891913` = `DISRUPT EXOSPIRE CORE`, our `0x30a185c9` = `Destroy Exospire`). What the repo does
have is (i) a 152-row **objective-definition** table in a different ID namespace, pinned to build
`26251122` (its offsets match **0/152** rows in the installed `27243501` game.dll), and (ii) an
English-only `locid → text` export that resolves **116/127** of HD2Runtime's game-text IDs. It can
therefore cross-check the *string half* of our pipeline, not replace the HD2Runtime *hash half*.

**What primary source we would still need:** a regenerated, current-build (`27243501`) game-file-
derived **lobby mission hash → mission-name text ID** table — i.e. HD2Runtime's catalogue rebuilt
against the current `game.dll`, or an equivalent RE of the native mission table — then the already-
validated join to `strings_missions_{us,cn,tc}` via filediver. Until that exists, hd2-datamined is a
corroborating clue and a better-maintained *method* reference, not an authority for new names.

**Date:** 2026-12-13. **Scope:** primary sources first (GitHub repo tree, raw files, commit history,
shallow clone with exhaustive local grep, read-only inspection of the installed game); local research
notes read as leads only. No product code, tests, or existing docs changed.
**Labels:** `MEASURED` = counted/read/executed in this investigation; `ESTIMATED` = inference.
All byte counts are `MEASURED` unless marked otherwise.

---

## 1. What exactly is in the repo

`gh api repos/deepseekv41flash/hd2-datamined/git/trees/master?recursive=1` returned
`truncated: false`; `MEASURED`: **597 blobs, 17,894,018 bytes**. Directory breakdown (`MEASURED`,
from blob sizes):

| Path | Files | Bytes | What it is |
|---|---:|---:|---|
| `docs/` | 133 | 3,407,968 | Markdown findings: `tables/`, `builds/`, `engine/`, `cases/`, `explosions/`, `boundaries/`, `tools/` |
| `refs/` | 266 | 5,958,532 | JSON/TXT/CSV indexes: field dictionary, table geometry, locid names, wiki mirror |
| `tools/` | 170 | 1,568,800 | Python 3 scripts (offline parsers, hash tools, generators, patch experiments) |
| `exports/` | 8 | 6,489,801 | Generated `locid → text`, field dictionary, table-map JSON/MD |
| `tables/` | 6 | 286,688 | Three tiny plaintext `.dl_bin` parameter tables for parser tests |
| `skills/`, `examples/`, `baselines/` | 8 | 66,371 | Method skill docs, runnable examples, one baseline snapshot |

Source: <https://github.com/deepseekv41flash/hd2-datamined> (description: "Helldivers 2 离线数据表
逆向笔记与工具（跨 build）… 当前验证 build 26251122；不含密钥与游戏资产"), [README](https://github.com/deepseekv41flash/hd2-datamined/blob/master/README.md),
[BUILDS.md](https://github.com/deepseekv41flash/hd2-datamined/blob/master/BUILDS.md).

**It is both a datamine dump and a tool set**, but the *dump* is mostly Markdown findings and
derived indexes, not a wholesale game-file dump. Formats shipped (`MEASURED` from the tree): Markdown,
JSON (locid/field/table/geometry/name indexes), CSV (settings exports), `.dl_bin` test tables,
`.wikitext` wiki mirror, and Python scripts. The README states the repo's "only purpose" is publishing
reverse-engineering results and that it is no longer a mod-making repo. Tools are Python 3.11+
"with no third-party dependencies" for the core set, with optional PyNaCl/Pillow/lupa/`srkit`
dependencies ([README](https://github.com/deepseekv41flash/hd2-datamined/blob/master/README.md));
`tools/build_manifest.py`, `tools/build_diff.py`, `tools/doc_refresh.py`, and
`tools/extract_locid_strings.py` are genuine generators for the shipped artifacts.

---

## 2. Direct answers about mission data

### (a) mission hash → text ID? **No, not in our hash space.**

The closest artifact is
[`docs/tables/MISSION-OBJECTIVES-26251122.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/MISSION-OBJECTIVES-26251122.md)
(26,252 B). It documents a `game.dll` `.data` table at `0x2CA65D0`, stride `0xA0`, **152 rows** with
12 blank names. Its reported structure (quoted from §1 of that file):

```text
| 表起点 | 0x2CA65D0 (game.dll 文件偏移) |
| 记录长度 | 0xA0 (152 条) |
| +0x00 | 目标 hash = API objectives[].id (u32) |
| +0x34 / +0x38 | 名称 locid（两槽同值，重复存放） |
| +0x3C | 描述 locid |
```

This **is** a hash → name-locid map — but for `Mission/end objectives[].id`, not for the 8-hex lobby
mission hash our table is keyed by. `MEASURED` comparisons:

- Overlap with our 134 keys: **1/134** — `0x30a185c9` = decimal `815891913`, doc row 98
  `DISRUPT EXOSPIRE CORE`, while our value is `摧毁异界尖塔 / Destroy Exospire` (different name, and
  our hash is a native mission-row ID per `docs/research/mission-name-sources.md:92-95`).
- By *name value* only, 40/134 of our English values coincide with one of the 152 objective names
  (`Search and Destroy`, `Activate Oil Pumps`, …) — expected for a shared game vocabulary, but this
  is not a join key.
- Grepping all 597 cloned files for all 134 hex hashes and their decimal forms found **no other
  occurrence** (the only hit is row 98 above). `01c642ad`, `026fbf14`, `cf059878`, `a6503b8e` occur
  zero times.

There is no file resembling `mission_names*.json`, no 134-key table, and no 162-key HD2Runtime-style
catalogue. `MISSION-OBJECTIVES` is the only mission-hash table in the repo.

### (b) localized mission strings? **English only, and by text ID, not by our hash.**

[`docs/engine/STRINGS-LOCID-26926980.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/engine/STRINGS-LOCID-26926980.md)
and [`exports/`](https://github.com/deepseekv41flash/hd2-datamined/tree/master/exports) ship
(`MEASURED`):

| File | Bytes | Entries | Build |
|---|---:|---:|---|
| `exports/locid-strings-us.json` | 1,308,790 | 20,275 | 26926980 (UI text only) |
| `exports/locid-strings-us-full.json` | 2,375,949 | 24,613 | 26926980 (incl. 4,338 timeline/lip-sync rows) |

Keys are **decimal-string u32 locids**; values are raw game text including `<c=…>` markup. `MEASURED`
join test against HD2Runtime's published text IDs (parsed from
[`domains/missions.lua`](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua)):

- `3657147869` → `"SABOTAGE SUPPLY BASES"`, `2262724740` → its description — the exact IDs HD2Runtime
  publishes for `automatons/01c642ad` (`docs/research/mission-name-sources.md:71-79`). So our text-ID
  space and this repo's are compatible.
- **116/127** HD2Runtime `game_text` records resolve (**79 unique** locids), **115/126** of the
  records overlapping our keys resolve; **106/116** resolved values equal the HD2Runtime name after
  case/space normalization.
- **11/127** records do not resolve, and the missing strings are absent *by value* too in both
  exports (`CONFISCATE ASSETS` / id `3141709354`, `ERADICATE TERMINID SWARM` / `3662324321`,
  `SABOTAGE ORGO-PLASMA SYNTHESIS` / `2219413559`, `EMERGENCY EVACUATION` / `144546756` are all
  missing at both ID and value level). This is build drift, not a formatting quirk.
- **No `cn` or `tc` export is shipped.** The generator supports `--lang cn` and lists 31 language
  codes, but only US JSONs exist in the tree. So this repo cannot directly supply Chinese names.

Derived-size check (`MEASURED`, hypothetical subsets): the 79 resolved unique IDs as a flat
`{id: text}` JSON are **2,887 B**; a `{hash: [id, text]}` form for the 116 records is **5,569 B**.
These are the *string* half only — without a hash bridge they cannot produce a 134-key name table.

### (c) how current is it?

`MEASURED` from GitHub APIs and local files:

| Marker | Value | Source |
|---|---|---|
| Latest commit | `30a982ff7f` — **2026-12-11T17:56:47Z** | `gh api .../commits` |
| Repo created / last push | 2026-10-22T05:26:14Z / 2026-12-11T17:56:52Z | `gh api repos/...` |
| Tags / releases | **none / none** | `gh api .../tags`, `.../releases` |
| Latest build marker | **27243501** ("data tables zero change vs 26926980"; commit `bfb7a9f7de`, 2026-12-11T15:50:30Z) | [`BUILDS.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/BUILDS.md), [`refs/build.json`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/refs/build.json), [`BUILD-27243501-DIFF.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/builds/BUILD-27243501-DIFF.md) |
| README doc build | 26926980 ("8.0.0 Wings of Annihilation") — **stale relative to BUILDS.md** | [README](https://github.com/deepseekv41flash/hd2-datamined/blob/master/README.md) |
| Objective-table build | 26251122; content commit `2d5e780fa1` **2026-11-01T15:54:09Z**; auto-refresh block `1c9e1b24ac` 2026-12-08 | `docs/tables/MISSION-OBJECTIVES-26251122.md` commit history |
| String-export build | 26926980 | `STRINGS-LOCID-26926980.md` |
| Installed game build | **27243501**, Steam `appmanifest_553850.acf` `buildid`, `LastUpdated` epoch `1796911196` = **2026-12-10T13:59:56Z**; `game.dll` 51,106,392 B | local `C:\Program Files (x86)\Steam\steamapps\appmanifest_553850.acf` |
| HD2Runtime pin | `F5FEE03DCFDB`, `gameDllSha256=2E2C3B7C…718F51E`; `missions.lua` last changed **2026-10-14T18:53:17Z**, master HEAD **2026-10-23T22:16:19Z** | [missions.lua header](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua), `gh api` commit history |

So hd2-datamined is **~49 days newer by HEAD date** and is on the *same build ID as the installed
game*, whereas our HD2Runtime mapping is pinned to an older build. Freshness is real — but it applies
to a different table. Critical caveat (`MEASURED`): reading the installed `game.dll` at the doc's
pinned `0x2CA65D0 + i*0xA0` matched **0/152** documented objective hashes (row 1: doc `3397563563`,
actual `1889530989` = `0x709ff46d`). `BUILD-27243501-DIFF §3.1` itself reports `game.dll` changed
content while keeping its size, and its "zero change" claim is about the 56 `.dl_bin` tables, not
the `game.dll` `.data` tables. The objective table therefore needs re-derivation on `27243501` too.

Separately (`MEASURED`), **22/134** of our hashes do occur as u32 words in the current `game.dll`,
e.g. `0x2e97368…0x2e973f8`, but they sit in a `(hash, 0x3f800000 /*1.0f*/)` weight-array pattern, not
next to text IDs; `01c642ad` is absent. `ESTIMATED`: these arrays are mission scoring/weight rows, not
a name table — i.e. even the live DLL does not hand us the bridge without RE work.

### (d) can it refresh our 134-key `mission_names.json` / `mission_names_en.json`?

**Not as a replacement.** `MEASURED` local baselines: 134 keys in each table, 4,940 B and 5,203 B
(`src/Data/mission_names.json`, `src/Data/mission_names_en.json`); 7 keys are hand-added and absent
from HD2Runtime (`docs/research/mission-name-sources.md:113-119`). hd2-datamined supplies neither
those 7 hashes nor any of the other 133 bridges. It can only corroborate English wording for the
**115** overlapping keys whose HD2Runtime text IDs happen to resolve in its US export — and 11
HD2Runtime IDs/strings are missing there, so it would *lose* names if used blindly.

---

## 3. License and provenance

**LICENSE** — exact text (`MEASURED`, 1,087 B; SPDX `MIT`; GitHub API reports `spdx_id: "MIT"`):

> MIT License
>
> Copyright (c) 2026 hd2-datamined deepseekv41flash
>
> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

[README §许可证](https://github.com/deepseekv41flash/hd2-datamined/blob/master/README.md) says
"MIT License — 代码、文档、索引一并用 MIT" (code, docs and index all MIT).

**Provenance of the mission data:** game-file-derived, not community-translated. The objective table
is derived from installed `game.dll` `.data` plus six MITM `Mission/end` captures and a locid table;
the doc states all 17 observed `objectives[].id` hit the table and that names come from strings. The
string exports are parsed from the game's own `.strings` resources by
[`tools/extract_locid_strings.py`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/tools/extract_locid_strings.py),
which documents the blob layout it solved itself (magic `AE F3 85 3E`, `ThinHash` language field).
That is the right side of the trust boundary for our purposes. Two qualifications:

1. **The repo's wiki material is explicitly community data.** [`refs/wiki/README.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/refs/wiki/README.md)
   identifies `stratagemdata.json` as a snapshot of `helldivers.wiki.gg` and says most wiki data
   modules (~1.3 MB) are *not* redistributed; it warns the wiki data comes from a different build and
   must not be used as a numeric baseline. `MEASURED`: no wiki file contains our mission hashes. So
   even here community data is a clue, not authority — consistent with our constraint.
2. **"No game assets" vs shipped strings.** The README states "不包含任何游戏资产", yet
   `exports/locid-strings-us{,-full}.json` contain **3,704,739 B** of extracted game text
   (`MEASURED`). MIT covers the repo's code/docs/index; the extracted strings themselves are
   Arrowhead game assets. `ESTIMATED`: copying a small derived `hash → name` subset with attribution
   is much lower risk than vendoring those exports, but it is not zero-risk and should stay build-
   pinned and credited rather than being called "official Arrowhead data".

**Reproducible by a third party with only public tools? Partly.**

- `extract_locid_strings.py` needs `srkit` (public sibling repo `deepseekv41flash/hd2-srkit`) **and**
  an installed game; it hardcodes `sys.path.insert(0, r"C:\Users\Admin\HD2SDK-CommunityEdition")`
  and `DEFAULT_DATA = r"D:\SteamLibrary\steamapps\common\Helldivers 2\data"` — an outsider must edit
  paths and install `srkit`. Its `.strings` logic is public and we already have an equivalent
  validated path via filediver (`docs/research/mission-name-filediver-feasibility.md:39-97`).
- `MISSION-OBJECTIVES §7`'s reproduction snippet reads `D:\mod\refs\strings-en-26088801.json`
  (`MEASURED`: **no `strings-en-*` file exists anywhere in the repo**) and the hard-coded
  `0x2CA65D0` offset, which is **0/152 valid** on the installed build. Not reproducible as shipped.
- No tags/releases; `ESTIMATED`: pin `30a982ff7f` if citing this repo.
- Contrast: HD2Runtime's published JSON is regenerable only partly — its `research` submodule is
  private (`docs/research/mission-name-sources.md:97-101,175-178`). Both sources have a private or
  personal-machine link in the chain; hd2-datamined is more open but not turnkey.

---

## 4. Feasibility under our constraints (net48 single DLL, no runtime downloads, small derived `Data.*.json`, Verify.cs guards)

- **What would pass the guards:** a small derived `Data.<name>.json` is inside the resource
  whitelist; no `.exe`/`.dll`, no `Assembly.Load*`, framework-only references are the other guards
  (`docs/research/in-plugin-mission-name-generation-feasibility.md:41-50`). `ESTIMATED`: embedding
  2,887 B of resolved locid→text or 5,569 B of hash→[id,text] is mechanically fine. But neither file
  is a hash→mission-name table, so it would not change what the plugin displays.
- **What would not help:** embedding `exports/locid-strings-us.json` (1,308,790 B, `MEASURED`) or the
  full export (2,375,949 B) is both far outside "small derived table" and unnecessary; the existing
  build-time pipeline (`tools/build-mission-names.js:47-64,89-189`) already joins text IDs to
  filediver's CN/US/TC tables and produced a diff with **0 cell changes** over 134 keys
  (`docs/research/mission-name-filediver-diff.md:12-22`). hd2-datamined offers no new capability on
  that half.
- **No runtime downloads needed:** the repo is static data, so it would not force network code into
  the DLL; but there is also no endpoint that could refresh missing hashes at runtime, and adding
  one would violate the "no runtime downloads" constraint anyway.
- **License integration:** MIT is compatible with shipping a derived table provided the copyright
  notice is reproduced; HD2Runtime's custom license still requires visible credit if its IDs/names
  remain the bridge (`docs/research/mission-name-sources.md:142-146`). `ESTIMATED`: adding a third
  attribution line for a table we do not actually use has no product value.

---

## 5. Compact comparison

| Dimension | HD2Runtime (current source) | hd2-datamined |
|---|---|---|
| Hash → text-ID for our 134 keys | **126/134** overlapping; 127 `game_text` name IDs; 162 IDs total; 35 unresolved (`mission-name-sources.md:3-16,60-63`) | **1/134** (`815891913`, different name); 152-row table is *objective* IDs, different namespace; 12/152 blank names |
| Localized strings | Ships **no** text; `nameText` IDs only, read from installed game at runtime (`docs/game-text.md`) | Ships **US only**: 20,275 / 24,613 entries; resolves **116/127** of HD2Runtime's IDs; no CN/TC export |
| Freshness | Build **`F5FEE03DCFDB`**; HEAD 2026-10-23; catalogue commit 2026-10-14 | Build **`27243501`** = installed game (2026-12-10); HEAD 2026-12-11; but string exports are 26926980 and objective table is 26251122 (0/152 offsets still valid) |
| License | Custom HD2Runtime License: visible credit mandatory, no whole/large redistribution; `research` submodule private | **MIT** (SPDX MIT, 1,087 B); attribute + reproduce notice; game-text exports remain Arrowhead assets |
| Reproducibility | Published JSON + generator public, **private** research submodule blocks full regen | Generators public but personal paths + external `srkit` + installed game; objective snippet needs a file not in repo; no tags/releases |
| Measured artifact size | 189,644 B JSON / 107,754 B Lua; derived 2,770 B (127 IDs) or 6,189 B (with names) | 1,308,790 B / 2,375,949 B exports; 26,252 B objective doc; derived 79-ID subset 2,887 B |
| Fit for replacing our table | Already integrated; 7 hand-added keys remain community-only | **No** — cannot produce a single new key for our table |

(`HD2Runtime` sizes are `MEASURED` here by `curl`; derived sizes from
`docs/research/in-plugin-mission-name-generation-feasibility.md:67-79`.)

---

## 6. Verdict

**Use as a lead only — do not replace or extend the HD2Runtime mapping with it.** Reasons tied to
sources: the only hash column in the repo is `objectives[].id` from
`MISSION-OBJECTIVES-26251122.md §1`, and it intersects our 134 keys in exactly one row with a
different name; its offsets are stale on the installed build (0/152). The repo's US locid export is
a genuinely useful, game-file-derived *cross-check* of HD2Runtime's text IDs (116/127 resolve,
including `3657147869` → `SABOTAGE SUPPLY BASES`) and is MIT-licensed, but it is keyed by text ID, not
our hash, ships no Chinese, misses 11 HD2Runtime strings, and must not be presented as an official
Arrowhead publication.

**Primary source still required:** a current-build (`27243501`) game-file-derived native mission
table mapping the lobby 8-hex mission hash → mission-name text ID (HD2Runtime's catalogue regenerated
on that build, or an equivalent `game.dll` RE). Then join it to filediver-extracted
`strings_missions_{us,cn,tc}` as already implemented in `tools/build-mission-names.js`, and re-verify
the 7 hand-added hashes plus the 11 drifted text IDs. hd2-datamined's `tools/gamedll_data_survey.py`
and `docs/tables/LOCID-NAMES-25988413.md` are useful *method* references for that RE, not the data.

---

## 7. Reproduction

```bash
REPO=https://github.com/deepseekv41flash/hd2-datamined

# tree, license, metadata, history
gh api repos/deepseekv41flash/hd2-datamined/git/trees/master?recursive=1
gh api repos/deepseekv41flash/hd2-datamined/contents/LICENSE -H 'Accept: application/vnd.github.raw'
gh api 'repos/deepseekv41flash/hd2-datamined/commits?per_page=30' --jq '.[]|[.sha[0:10],.commit.author.date]|@tsv'
gh api repos/deepseekv41flash/hd2-datamined/tags        # empty
gh api repos/deepseekv41flash/hd2-datamined/releases    # empty

# mission data and string export
curl -fsSL $REPO/raw/master/docs/tables/MISSION-OBJECTIVES-26251122.md
curl -fsSL $REPO/raw/master/docs/engine/STRINGS-LOCID-26926980.md
curl -fsSL $REPO/raw/master/exports/locid-strings-us.json
curl -fsSL $REPO/raw/master/tools/extract_locid_strings.py
curl -fsSL https://raw.githubusercontent.com/SkyeShade/HD2Runtime/master/domains/missions.lua

# exhaustive local check (shallow clone outside the repo)
git clone -q --depth 1 $REPO.git /tmp/hd2dt-clone
# grep all 134 hex keys + decimal forms from src/Data/mission_names.json over /tmp/hd2dt-clone

# installed build and stale-offset check
grep buildid "/c/Program Files (x86)/Steam/steamapps/appmanifest_553850.acf"
node -e "const b=require('fs').readFileSync('C:/Program Files (x86)/Steam/steamapps/common/Helldivers 2/data/game/game.dll');console.log(b.readUInt32LE(0x2CA65D0))"
```

---

## 8. Sources

**Primary (GitHub / raw files)**
- Repo root and description: <https://github.com/deepseekv41flash/hd2-datamined>
- README: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/README.md>
- LICENSE: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/LICENSE>
- BUILDS.md: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/BUILDS.md>
- `refs/build.json`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/refs/build.json>
- `docs/builds/BUILD-27243501-DIFF.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/builds/BUILD-27243501-DIFF.md>
- `docs/tables/MISSION-OBJECTIVES-26251122.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/MISSION-OBJECTIVES-26251122.md>
- `docs/tables/OPERATION-MISSION-API-26088801.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/OPERATION-MISSION-API-26088801.md>
- `docs/engine/STRINGS-LOCID-26926980.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/engine/STRINGS-LOCID-26926980.md>
- `docs/tables/LOCID-NAMES-25988413.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/LOCID-NAMES-25988413.md>
- `exports/locid-strings-us.json`, `exports/locid-strings-us-full.json`: <https://github.com/deepseekv41flash/hd2-datamined/tree/master/exports>
- `tools/extract_locid_strings.py`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/tools/extract_locid_strings.py>
- `tools/gamedll_catalog_extract.py`, `tools/gamedll_data_survey.py`: <https://github.com/deepseekv41flash/hd2-datamined/tree/master/tools>
- `refs/wiki/README.md`: <https://github.com/deepseekv41flash/hd2-datamined/blob/master/refs/wiki/README.md>
- HD2Runtime `domains/missions.lua`: <https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua>

**Local (read-only evidence)**
- `C:\Program Files (x86)\Steam\steamapps\appmanifest_553850.acf` (`buildid 27243501`)
- `C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\data\game\game.dll` (51,106,392 B)
- `src/Data/mission_names.json`, `src/Data/mission_names_en.json` (134 keys each)
- `docs/research/mission-name-sources.md:3-16,60-63,71-79,92-101,113-119,142-146,175-178`
- `docs/research/mission-name-filediver-feasibility.md:39-97`
- `docs/research/in-plugin-mission-name-generation-feasibility.md:41-50,67-79`
- `docs/research/mission-name-filediver-diff.md:12-22`
- `tools/build-mission-names.js:47-64,89-189`
