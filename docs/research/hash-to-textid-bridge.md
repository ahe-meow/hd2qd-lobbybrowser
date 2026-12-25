# Lobby mission hash → text ID: what the two numbers actually are, and can we bridge them on build 27243501?

**Date:** 2026-12-13. **Scope:** read-only research. No product code, tests, data tables, community files or other docs changed; this file is the only addition. Primary sources were followed to the owning repo/file: the upstream QLongYan scanner, our own `src/*.cs`, HD2Runtime's generated catalogue + generator + RE-tooling docs, HellForge's native test SDK, filediver's Go source, hd2-datamined's table docs, and the installed game files.

**Labels.** **MEASURED** = read, parsed, or executed in this investigation (or previously measured in a cited local note with its own evidence). **ESTIMATED** = inference, not measured. Byte counts and counts are MEASURED unless marked otherwise.

---

## Verdict (short answer)

**The "8-hex lobby mission hash" and the "numeric text ID" are two different u32 fields of the same native mission-definition row.** The 8-hex string is the value of the row's **+0x00** field, sliced out of a hex-encoded Steam lobby packet; the text ID is the value of the row's **+0x340 (decimal 832)** field, the name-locid pointer. They are not derived from one another by any formula — the bridge is a physical column pair in a ~1084-byte `HiveMindComponentData` row of `game.dll`.

**Partially feasible / feasible with work.** A hash→text-ID table is reproducible with public inputs, and we already know the exact field pair, but **there is no ready-made current-build (27243501) bridge to copy**. Producing one requires re-locating that native table on the installed `game.dll` (build drift is real: the F5FEE component header is **absent** from the current DLL, MEASURED). The join from text ID to localized strings — including Simplified Chinese — is already proven end-to-end, so only the *left half* needs new reverse engineering. **Exact missing piece:** a freshly derived current-build `HiveMindComponentData` mission table (its file offset, stride and the +0/+0x340 columns), or an equivalent published current-build dump.

---

## 0. The relationship in one table

| | 8-hex "mission hash" | numeric text ID (`nameText.name`) |
|---|---|---|
| Type | u32, rendered as 8 lowercase hex digits | u32, published as decimal |
| Example | `01c642ad` | `3657147869` = `0xD9FBA5DD` |
| Where it lives (F5FEE build) | `HiveMindComponentData` row **+0x00** | same row **+0x340 / +832** |
| Byte encoding in the row | `ad 42 c6 01` (LE) = `0x01C642AD` | `dd a5 fb d9` (LE) = `0xD9FBA5DD` |
| Where we see it | Steam lobby key **`10`** packet, characters **`[52:60]`** | `domains/missions.lua` `["nameText"]={["name"]=…}`; `Items[].Key` in `.strings.json` |
| Is it a hash of a name? | **No public evidence.** It is a stored opaque row ID. | Yes, in the sense that the *locid* is `MurmurHash64A(key, seed 0) >> 32` (the key is the string's resource key, not the mission name) |
| Relationship | **Neither derives from the other.** Both are authored into the same native row; the game reads them independently. | |

The known pair is established as follows (all MEASURED from the published artifacts): HD2Runtime's record for `automatons/01c642ad` stores `["nameText"]={["name"]=3657147869,["description"]=2262724740}` and `guards = [{offset=0, hex="ad42c601"}, …, {offset=832, hex="dda5fbd9"}, …]`; `Buffer.from("ad42c601","hex").readUInt32LE(0) === 0x01c642ad` and `Buffer.from("dda5fbd9","hex").readUInt32LE(0) === 3657147869`. I parsed all **162/162** records: **162/162** have guard@0 equal to the record's 8-hex ID and **162/162** have guard@832 equal to `nameText.name`. ([HD2Runtime `domains/missions.lua`](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua) — the generated Lua is a single line; search for `automatons/01c642ad`.)

---

## 1. Where the 8-hex hash comes from (primary source)

### 1.1 It is a field inside the Steam lobby key-10 packet

Upstream QLongYan/HD2LobbyBrowser, the origin of our table and parsing logic, declares (`origin/main:github发布/源码/hd2_lobby_browser.py:325-329`, verified in the local clone at `C:\Users\madma\Documents\AI Workspace\qd-plugins\.scratch\qlongyan-upstream\github发布\源码\hd2_lobby_browser.py:325-329`):

```python
KEY_PACKET = b"10"      # 任务数据包（f3fb/f3fc… 十六进制）：含阵营/难度/mission_hash
PACKET_FACTION = (20, 22)
PACKET_DIFF = (22, 24)
PACKET_HASH = (52, 60)      # mission_hash，8 位十六进制
```

and `parse_packet()` slices it (`…hd2_lobby_browser.py:352-371`):

```python
h = packet[PACKET_HASH[0]:PACKET_HASH[1]].lower()   # :364
```

Our C# port says the same thing in `Tables.cs:315-339`:

```csharp
var h = packet.Substring(52, 8).ToLowerInvariant();   // src/Tables.cs:333
...
hash = h;                                             // src/Tables.cs:338
```

The packet is read from Steam lobby data key `"10"` (`src/Steam.cs:482-488`):

```csharp
var packet = Data(lobby, "10");
Packet.Parse(packet, out front, out difficulty, out hash, out objective);
room.MissionHash = hash;
```

So the hash is **not computed by our plugin, not fetched from any service, and not a hash of a name**. It is a 4-byte field at a fixed position in a binary, hex-encoded mission packet that the host publishes to the lobby. Upstream's README calls it "大厅键 10 的 `f3fc…` 数据包，取 53–60 位 `mission_hash`" (1-indexed 53–60 = our `[52:60]`). The adjacent primary objective is sliced from the same packet at `[64:72]` with a count at `[62:64]` (`…hd2_lobby_browser.py:332-349`; our `src/Tables.cs:342-354`), which upstream uses for its V31 fallback. ([upstream-unknown-mission-naming.md:41-58](../upstream-unknown-mission-naming.md))

### 1.2 It is a native mission-row ID, not a Steam-only invention

**MEASURED, independently of the lobby packet:** HellForge's native test writes the same value into a native difficulty/mission row:

```c
/* native/mod-loader/test/stats_test.c:1152 */
uint32_t a50 = 0x88A2290Bu, a36 = 0x01C642ADu, a0 = 0xC8859069u, faction = 3, name = 0xA954D7AAu;
...
memcpy(r36, &a36, 4); memcpy(r36 + 8, &faction, 4); r36[4] = 1; r36[0x34] = 1;   /* :1155 */
memcpy(r0, &a0, 4); memcpy(r0 + 8, &faction, 4); memcpy(r0 + 0x340, &name, 4);  /* :1158 */
```

`native/mod-loader/difficulty_diag.c:16-18` names `0x01C642AD`'s mission "Sabotage Supply Bases", and `native/mod-loader/sdk_fields.h:1463` defines this row family as `{"HiveMind", "HiveMindComponentData", 25480438u, 1084u, kSdkFieldsHiveMind, 95, 0, 212}`. HD2Runtime's docs likewise state "IDs are stable; names are presentation only" ([docs/missions.md:3](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/missions.md#L3)).

**VERIFIED FACT:** the 8-hex string is a stored opaque u32 key of a native mission definition row (written/read as a field). **INFERENCE:** calling it a "hash" is the community's name for the field; no public source shows it being produced by hashing a string, so treat it as an ID.

---

## 2. Where the text ID comes from

### 2.1 It is a u32 locid in the game's `.strings` resources

HD2Runtime's own format note ([scripts/hd2_text.py:1-11](https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/hd2_text.py#L1-L11)):

> A table, as helldivers2.exe 0x321C40 reads it: u32 magic 0x3E85F3AE, u32 language count L, u32 id count N, L language hashes (ascending), N text ids (ascending), L x N u32 offsets … A text id is the upper 32 bits of MurmurHash64A (seed 0) of its key; a language hash the same of its code.

and `text_id(key) = resource_hash(key) >> 32` (`…hd2_text.py:25-30`). Filediver independently uses the same construction: `stingray.Sum` = `murmur64aSum` and `Hash.Thin() = uint32(h.Value >> 32)` ([filediver `stingray/hash.go:73-81`](https://github.com/xypwn/filediver/blob/master/stingray/hash.go#L73-L81)). The `.strings` parser reads `Count` u32 IDs plus `Count` u32 offsets into NUL-terminated UTF-8 ([filediver `stingray/strings/strings.go:65-71,95-128`](https://github.com/xypwn/filediver/blob/master/stingray/strings/strings.go#L65-L128)), and the extractor emits `{"Key":u32,"Value":string}` sorted by Key ([filediver `extractor/strings/extractor.go:19-30,57-65`](https://github.com/xypwn/filediver/blob/master/extractor/strings/extractor.go#L19-L30)). The cracked resource names include `localization/strings_missions_cn`, `_us` and `_tc` ([filediver `hashes/cracked.txt`](https://github.com/xypwn/filediver/blob/master/hashes/cracked.txt)). hd2-datamined independently solved the same blob layout (magic `AE F3 85 3E`, `ThinHash` language field) and publishes 20,275/24,613 decimal-string locid → text entries ([`docs/engine/STRINGS-LOCID-26926980.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/engine/STRINGS-LOCID-26926980.md)).

**MEASURED cross-check:** in the installed hd2-datamined US export, `3657147869 → "SABOTAGE SUPPLY BASES"`, `2262724740 → "Infiltrate Automaton territory and destroy their fuel and munitions stockpiles."`, `2840909738 → "LAUNCH ICBM"`. A filediver extraction on the installed game gives `01c642ad → 3657147869 → EN "SABOTAGE SUPPLY BASES" / CN 破坏补给基地 / TC 毀壞補給基地`, exactly matching our table ([mission-name-filediver-feasibility.md:110-131](../mission-name-filediver-feasibility.md)). So the ID space is compatible and the join is proven, including Chinese.

### 2.2 The game reaches that locid from the mission row

This is the critical half that is easy to miss: **the locid is a field of the mission definition row itself.** HD2Runtime's `guards` show u32@+832 = name locid for 162/162 rows (MEASURED; §3), and HellForge's native test calls the same slot directly by writing `name = 0xA954D7AAu` into `r0 + 0x340` — which is exactly HD2Runtime's `nameText.name` for `c8859069` ("Launch ICBM"), as verified by the export above. That is how the game "references" the string: a pointer-by-value in the row, resolved through the registered string tables in the current language; HD2Runtime notes only one language is loaded at a time and "a game update can change text ids" ([docs/game-text.md:23-26,45-48,106-107](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/game-text.md#L23)).

---

## 3. The bridge: where both values co-occur

### 3.1 The native field pair (primary evidence)

HD2Runtime's published generated catalogue is a research artifact that carries the RE layout. Its header (build `F5FEE03DCFDB`, `gameDllSha256=2E2C3B7C…718F51E`, `imageSize=74727424`) contains:

```
["layout"]={
  ["offset"]=7687560, ["header"]="217220d04c444c4401000000217220d0105700000100000000000000",
  ["index"]=212, ["indices"]=38, ["records"]=20, ["record_offset"]=608,
  ["stride"]=1084, ["type"]=3491787297
}
```

`type` = `0xD0207221`, which is exactly the first u32 of the 28-byte `header` string; the header is `type | 0x444C444C ("LDLD") | 1 | type | 0x5710 | 1 | 0`. Each `sources` entry identifies the owning component as `HiveMindComponentData` with `recordSize=1084`, `indexRow`, `recordIndex`, `recordSha256`, and the timer at `offset=116`; each mission record carries `guards` at offsets **0, 8, 52, 832, 864** and an `rva` (e.g. `01c642ad` → `rva=58176032` = `0x377B220`). ([domains/missions.lua](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua); `docs/live-evidence.md:112` independently records "HiveMindComponentData +116" as the mission-duration member; HellForge `sdk_fields.h:871-873` lists `mission_duration` at 116 and `:1463` component index 212, size 1084.)

**MEASURED parse of all 162 records:**

| check | result |
|---|---:|
| records with guard@0 == 8-hex ID | **162 / 162** |
| records with guard@832 == `nameText.name` | **162 / 162** |
| records with both | **162 / 162** |
| records with `nameSource == "game_text"` | **127** |
| overlap with our 134 keys | **126** (+ `a6503b8e` is a manual entry; 7 legacy hashes absent) |
| overlapping keys whose text ID is missing from hd2-datamined US export | **11** |

This is the bridge: **one 1084-byte row, u32 hash at +0x00, u32 name locid at +0x340.** No join through timers or the operation API is needed — those are alternative *discovery* aids, not the mapping.

### 3.2 How `01c642ad → 3657147869` was established — fact vs inference

**VERIFIED (published artifacts):**
1. HD2Runtime's row for `automatons/01c642ad` contains both values and the guard bytes described in §0; HellForge's native test independently writes a mission hash at row+0 and another mission's name locid at row+0x340; the locid resolves to the expected EN/CN/TC text in filediver exports.
2. HD2Runtime's generator `scripts/generate_missions.py:8-17` copies `layout`, `sources`, `missions` (including `nameText`) verbatim from `research/mission-timers-F5FEE03DCFDB.json`; that research submodule is private (404), `.gitmodules` points at `SkyeShade/HD2Runtime-Research` (MEASURED file contents). So the published Lua is a *generated* result of a native scan of a pinned `game.dll`, not a hand-curated list.

**INFERENCE (not independently re-run here):**
- The exact discovery sequence HD2Runtime used for a given row. Its public method doc describes the tools — `scan/tables.py` (flattened component members, record owners, hidden-name lengths), `scan/strides.py`, `scan/xref.py` (field accesses), and a CONFIRMED/STRONG/PLAUSIBLE/UNKNOWN confidence vocabulary ([docs/research-scanner.md:24-69](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/research-scanner.md#L24)). The pinned snapshot and research JSON that would reproduce this row are private.
- That the F5FEE `game.dll` bytes at the published offsets physically match the guards at runtime (we do not have that build installed).
- That the same offsets/stride still hold on build 27243501 (§4 shows they probably do not).

### 3.3 Alternative joins evaluated and rejected as bridges

- **hd2-datamined `MISSION-OBJECTIVES-26251122.md`:** a real hash→name-locid table at `game.dll +0x2CA65D0`, stride `0xA0`, 152 rows, `+0x00` objective hash, `+0x34/+0x38` name locid, `+0x3C` description locid — but the key namespace is `Mission/end objectives[].id`, **not** our lobby hash. Intersects our 134 keys in exactly **1/134** (`0x30a185c9` = decimal `815891913`, doc row "DISRUPT EXOSPIRE CORE", our "Destroy Exospire"), and its offsets match **0/152** rows on the installed build ([hd2-datamined-source-check.md:61-90,140-151](../hd2-datamined-source-check.md)).
- **Operation API captures:** hd2-datamined's six-game MITM study (`OPERATION-MISSION-API-26088801.md` §2–4) shows `Operation/Create` carries `operationSettingsId`, `Mission/Start` carries a UUID `missionId` and `territoryIndex`, and `Mission/end` carries `objectives[].id` (the objective namespace above). No field in these captures is our 8-hex lobby hash, so they cannot join hash→text ID. They can supply *observed mission instances* for a sanity check if a lobby capture is paired with an API capture.
- **Filediver strings alone:** keyed by locid, no mission hash anywhere ([mission-name-filediver-feasibility.md:93-97](../mission-name-filediver-feasibility.md), MEASURED).

---

## 4. Can we build a current-build (27243501) bridge with public inputs only?

**Answer: yes in principle; not by copying any existing file.** The inputs, tools and the exact column pair are public. What is not public is a current-build relocation of the native table, and simple carry-over fails (MEASURED, below).

### 4.1 Measured blockers to a naive carry-over

I ran read-only scans on the installed `C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\data\game\game.dll` (51,106,392 B; Steam `appmanifest_553850.acf` `buildid 27243501`):

- The F5FEE 28-byte component header `217220d04c444c4401000000217220d0105700000100000000000000` and its 8-byte prefix `217220d04c444c44` are **absent** (MEASURED, `Buffer.indexOf`).
- Of our 134 hashes, **22** occur as aligned u32 words in the DLL (47 hits), **all** in a `(hash, 0x3F800000 /*1.0f*/)` weight-array pattern near `0x2E96Dxx`/`0x2E973xx`; `01c642ad` is absent (MEASURED). The u32 at `hit+832` in those clusters is unrelated data.
- Only **10/117** distinct HD2Runtime name locids appear anywhere in the DLL (19 hits), and for those the u32 832 bytes earlier is zero — i.e. the *old* layout is not present. (MEASURED)
- hd2-datamined's objective table offsets are **0/152** valid on this build, and its own `BUILD-27243501-DIFF` notes `game.dll` content changed while keeping size ([hd2-datamined-source-check.md:140-151](../hd2-datamined-source-check.md)).

**ESTIMATED interpretation:** the mission component table either moved, changed stride/field offsets, or is now in a streamed data table rather than a fixed plaintext `.data` block. Finding it is genuine RE work; it is *not* a file lookup.

### 4.2 Concrete recipe (public inputs only)

1. **Pin the build.** Read `buildid` from `appmanifest_553850.acf`, SHA-256 the installed `data/game/game.dll`, record size and `imageSize`; cross-check [hd2-datamined `BUILDS.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/BUILDS.md) (`27243501`). Keep these in the output header. MEASURED inputs: 27243501 / 51,106,392 B.
2. **Extract the string half.** Run filediver (`xypwn/filediver`, BSD-3-Clause) against the *game root*: `filediver.exe --gamedir "…\Helldivers 2" -i "*strings_missions*" -T strings -o <temp>`. Keep `strings_missions_{us,cn,tc}.strings.json`. MEASURED earlier: us 1,777 / cn 1,776 / tc 1,673 entries; the join was verified end-to-end ([mission-name-filediver-feasibility.md:101-131](../mission-name-filediver-feasibility.md)). Optionally cross-check with hd2-datamined `exports/locid-strings-us.json` (20,275 entries) using `tools/extract_locid_strings.py` (needs public sibling `hd2-srkit` and edited hard-coded paths: `hd2-datamined-source-check.md:213-222`).
3. **Locate the 1084-byte component table on 27243501.** Use HD2Runtime's **public** `scripts/scan/` toolkit — `tables.py` (component tables, flattened members, record owners), `strides.py` (array/stride discovery in raw bytes), `xref.py` (code that reads Candidate offsets), `cli.py` ([docs/research-scanner.md:24-69](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/research-scanner.md#L24)) — seeded with the known signature from HellForge `sdk_fields.h:1463` (`HiveMindComponentData`, size 1084, component index 212, `mission_duration` at 116) and HD2Runtime's F5FEE layout template (`type 0xD0207221`, stride 1084, record_offset 608). A public cheap pre-filter is hd2-datamined's `tools/gamedll_data_survey.py` locid-word scan over `.rdata`/`.data` (it clusters u32 words that are known locids and reports `common_deltas`, i.e. the stride — `…:1-13,44-89`); edit its hard-coded `DLL`/`STRINGS` paths. **Acceptance test for a candidate table:** a run of ≥5 rows at stride S where u32@+0 is unique/nonzero, u32@+8 ∈ {2,3,4}, byte@+52 ∈ {1..8}, u32@+116 is a plausible float duration (60–2500), and u32@+Dname ∈ the locid set for some consistent offset Dname (F5FEE Dname = 832). Confirm with `xref` field accesses and, if possible, a retained snapshot/mission capture.
4. **Read the pairs.** For each accepted row emit `hash = (u32@+0).toString(16).padStart(8,'0')`, `nameId = u32@+Dname`, optionally `descId = u32@+Dname+4` (F5FEE uses 836 per the paired `nameText.description` values, but **this offset is inference**, not guarded — verify before using), `faction = u32@+8`, `nativeKind = byte@+52`.
5. **Join and filter.** Match `nameId` to `Items[].Key` in us/cn/tc tables; discard rows whose text is empty, `#ERROR`, `#MISSING`, `<c=` markup, or placeholder. Keep only hashes observed in lobby key-10 captures (or cross-referenced to the existing 134 keys).
6. **Validate.** (a) known pair `01c642ad → 3657147869 → SABOTAGE SUPPLY BASES / 破坏补给基地` if that row still exists; (b) every retained hash matches one of our 134 keys or an observed capture; (c) US text equals the HD2Runtime name after lowercase/whitespace/`Blitz:`/`Commando:` normalization ([tools/build-mission-names.js:71-73](../../tools/build-mission-names.js)); (d) row count near 162 and all hashes unique; (e) CN text is non-ASCII and plausible; (f) the 11 IDs previously missing from the 26926980 US export (listed in [hd2-datamined-crosscheck.md:31-49](../hd2-datamined-crosscheck.md)) must be re-read from the **current-build** export, not assumed.
7. **Handle drift / special cases.** The 7 legacy hashes (`0001c101`, `026fbf14`, `28dc0896`, `a3e68742`, `c17a6e70`, `c62342f1`, `cf059878`) and the manual `a6503b8e` have no HD2Runtime bridge; if they are absent from the current native table, keep them verbatim as community/manual entries and mark `source: "legacy"`/`"manual"` rather than inventing IDs. Note that upstream itself says mission hashes change when environment/objective combinations change ([upstream-unknown-mission-naming.md:78-94](../upstream-unknown-mission-naming.md)), so a current table may legitimately contain hashes we do not have and lack some we do.
8. **Emit.** Suggested schema (example values from the verified F5FEE pair, not from 27243501):

```json
{
  "build": "27243501",
  "gameDllSha256": "<sha256>",
  "layout": { "fileOffset": "<new>", "stride": "<new>", "nameOffset": "<new>", "typeHash": "<new>" },
  "source": "native HiveMindComponentData u32@+0 -> u32@+0x340; strings via filediver strings_missions_{us,cn,tc}",
  "missions": [
    { "hash": "01c642ad", "nameId": 3657147869, "descId": 2262724740,
      "faction": 3, "nativeKind": 1,
      "us": "Sabotage Supply Bases", "cn": "破坏补给基地", "tc": "毀壞補給基地",
      "source": "native+strings" }
  ]
}
```

A minimal `{hash: textId}` form is sufficient if the existing `tools/build-mission-names.js` pipeline continues to do the string join.

### 4.3 Can this be build-time only?

**Yes.** Steps 1–8 are an offline maintainer action; the result is a small `Data.*.json` embedded in the DLL. Our pipeline already works that way: `build.bat` only builds + runs `Verify.exe --offline` and does not regenerate names ([in-plugin-mission-name-generation-feasibility.md:23](../in-plugin-mission-name-generation-feasibility.md)). An embedded `Data.mission_text_ids.json` passes the `Verify.cs` resource whitelist (only `Ui.xaml`, `app.ico`, `Lang.*.json`, `Data.*.json` allowed) and needs no `Assembly.Load*`, no extra referenced assemblies, and no file beside the DLL (`tests/Verify.cs:2026-2069`, cited at `in-plugin-mission-name-generation-feasibility.md:41-50`). The Runtime-in-process `hd2.text.game(id)` path is *not* needed. What cannot be build-time-only is **keeping up with future patches** without a maintainer rerunning the RE.

---

## 5. Size, effort, risk

| Item | Value | Label |
|---|---|---:|
| Minimal `{hash: textId}` for 127 game_text pairs | **2,770 B** | MEASURED (previous note, generated from real `missions.lua`) |
| Same, only our 126 overlapping keys | 2,748 B | MEASURED |
| `{hash: [id, name]}` | 6,189 B | MEASURED |
| Pure binary hash(4)+id(4) × 127 | 1,016 B | MEASURED |
| Existing tables | 4,940 B / 5,203 B (134 keys each) | MEASURED |
| Current DLL | 309,760 B; embedded resources 131,229 B | MEASURED |
| Full table with hash + nameId + descId + us/cn/tc for ~127 rows | ~15–30 KB | ESTIMATED |
| Effort if the component signature is still present and the public scan tooling works | **1–3 working days** for an experienced RE (locate table, join, validate) | ESTIMATED |
| Effort if the table moved into streamed data / offsets changed / snapshots needed | **1–2 weeks**, with a real chance of no result | ESTIMATED |
| filediver run cost (only for the string half) | 14.86 s / 568 MiB peak WS / 199 MiB read, 3.51 MB output | MEASURED |

**What could make it fail**
- **Build drift (highest risk).** MEASURED: F5FEE header absent from 27243501; old hash/locid offsets do not carry over; hd2-datamined's objective table is 0/152. The component may have been relocated into a `.dl_bin`/entity table, not plaintext `.data`.
- **Hash drift.** New environments/objectives produce new lobby hashes; upstream had to add 7 by hand in V31. A current-build table might not contain all 134 of our keys ([upstream-unknown-mission-naming.md:152-156](../upstream-unknown-mission-naming.md)).
- **Text-ID drift.** 11 of our 126 overlapping IDs are missing from hd2-datamined's 26926980 export; one (`144546756 → 1015910248`, "EMERGENCY EVACUATION") looks like a replaced ID, but without the bridge it is only a lead ([hd2-datamined-crosscheck.md:31-53](../hd2-datamined-crosscheck.md)).
- **Language mapping.** filediver's friendly-name map uses `sc` for Simplified Chinese while the cracked resource is `strings_missions_cn`; `Sum("cn").Thin()=0x5942ccf7` matches the extracted table, so the join works, but do not rely on friendly names ([mission-name-filediver-feasibility.md:82-91](../mission-name-filediver-feasibility.md)).
- **Private pieces.** HD2Runtime's `research` submodule and retained snapshots are private; the public `scripts/scan/*` modules are accurate method docs but pinned data must be re-derived locally. hd2-datamined's `extract_locid_strings.py` needs `srkit` and edited personal paths, and `gamedll_data_survey.py` needs `pefile` and edited paths.
- **Licensing.** HD2Runtime custom license requires visible credit and forbids whole/large redistribution ([docs/research/mission-name-sources.md:142-146](../mission-name-sources.md)); hd2-datamined is MIT; filediver is BSD-3-Clause; extracted game strings are Arrowhead assets — ship only a small derived table with attribution, never the raw exports.
- **Runtime product constraints.** Even a perfect table cannot discover brand-new hashes at runtime: upstream has no auto-fetch, and our plugin must remain a single net48 DLL with no downloads ([upstream-unknown-mission-naming.md:129-171](../upstream-unknown-mission-naming.md), `in-plugin-mission-name-generation-feasibility.md:112-129`).

---

## 6. Verdict

**Partially feasible — the relationship is fully understood and the string half is already solved; the current-build left half is not available as a public file.**

- **Can we produce a hash→text-ID table for build 27243501 ourselves?** **Yes in principle, with public inputs only**, by re-locating the native mission component row on the installed `game.dll` and reading u32@+0 (the lobby hash) and u32@+832 (the name locid), then joining to filediver strings. The recipe in §4 is concrete and the validation set (`01c642ad → 3657147869 → SABOTAGE SUPPLY BASES / 破坏补给基地`, 162-row F5FEE template, 134-key overlap) is already available.
- **Can we do it today by combining the existing public tables?** **No.** HD2Runtime's bridge is pinned to F5FEE03DCFDB and its research submodule is private; hd2-datamined has only the *objective* namespace table (1/134 overlap, stale offsets) and an English-only locid export. A re-validated ~115-pair subset can be produced immediately (HD2Runtime IDs whose text still resolves) but that is a *reuse* of an old-build association, not a freshly derived current-build bridge.
- **Exact missing piece:** a freshly derived **27243501 `HiveMindComponentData` mission table** (file offset / stride / +0 and name-locid column offsets, re-verified by native cross-references), or an equivalent published current-build dump. If that table cannot be found in the DLL's plaintext data, the fully current-build, all-134-pair bridge is **blocked** until either the RE succeeds or a new HD2Runtime-style catalogue is published.

---

## 7. Sources

**Primary — RE artifacts**
- HD2Runtime [`domains/missions.lua`](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua) (layout, guards, 162 records), [`scripts/generate_missions.py`](https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/generate_missions.py#L8), [`docs/game-text.md`](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/game-text.md), [`docs/missions.md`](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/missions.md), [`docs/research-scanner.md`](https://github.com/SkyeShade/HD2Runtime/blob/master/docs/research-scanner.md), [`scripts/hd2_text.py`](https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/hd2_text.py), `sdk/MissionCapabilities.json`, `.gitmodules` (private `HD2Runtime-Research`).
- HellForge [`native/mod-loader/test/stats_test.c:1146-1158`](https://github.com/SkyeShade/HellForge/blob/main/native/mod-loader/test/stats_test.c), [`native/mod-loader/sdk_fields.h:871-873,1463`](https://github.com/SkyeShade/HellForge/blob/main/native/mod-loader/sdk_fields.h), [`native/mod-loader/difficulty_diag.c:16-18`](https://github.com/SkyeShade/HellForge/blob/main/native/mod-loader/difficulty_diag.c).
- filediver [`extractor/strings/extractor.go`](https://github.com/xypwn/filediver/blob/master/extractor/strings/extractor.go), [`stingray/strings/strings.go`](https://github.com/xypwn/filediver/blob/master/stingray/strings/strings.go), [`stingray/hash.go:73-81`](https://github.com/xypwn/filediver/blob/master/stingray/hash.go), [`hashes/cracked.txt`](https://github.com/xypwn/filediver/blob/master/hashes/cracked.txt).
- hd2-datamined [`docs/tables/MISSION-OBJECTIVES-26251122.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/MISSION-OBJECTIVES-26251122.md), [`docs/tables/OPERATION-MISSION-API-26088801.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/tables/OPERATION-MISSION-API-26088801.md), [`docs/engine/STRINGS-LOCID-26926980.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/docs/engine/STRINGS-LOCID-26926980.md), [`tools/gamedll_data_survey.py`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/tools/gamedll_data_survey.py), [`tools/extract_locid_strings.py`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/tools/extract_locid_strings.py), [`BUILDS.md`](https://github.com/deepseekv41flash/hd2-datamined/blob/master/BUILDS.md), `exports/locid-strings-us.json`.
- Upstream scanner (local clone of `QLongYan/HD2LobbyBrowser`): `C:\Users\madma\Documents\AI Workspace\qd-plugins\.scratch\qlongyan-upstream\github发布\源码\hd2_lobby_browser.py:325-329,332-371`; repo <https://github.com/QLongYan/HD2LobbyBrowser>.

**Local — read-only evidence**
- `src/Tables.cs:315-354`, `src/Steam.cs:475-492`, `src/Lobby.cs:9-12,38-42,112-132`, `src/ScanCommand.cs:63`, `src/Helper.cs:120-136`, `src/Plugin.cs:36-38,55-61`, `tools/build-mission-names.js:47-73,89-149`, `src/Data/mission_names.json`, `src/Data/mission_names_en.json`, `tests/Verify.cs` (as cited above).
- `docs/research/mission-name-sources.md:3-16,30-43,45-101,136-188`, `docs/research/mission-name-filediver-feasibility.md:39-97,101-153`, `docs/research/hd2-datamined-source-check.md:59-151,213-226`, `docs/research/hd2-datamined-crosscheck.md:1-64`, `docs/research/upstream-unknown-mission-naming.md:41-58,78-94,129-171`, `docs/research/in-plugin-mission-name-generation-feasibility.md:23-79,112-129,133-149`.
- Installed game: `C:\Program Files (x86)\Steam\steamapps\appmanifest_553850.acf` (`buildid 27243501`), `C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\data\game\game.dll` (51,106,392 B).

**Reproduction of the new MEASURED checks (no files written):**

```bash
# guard column pair in the published catalogue (162/162)
node -e 'const s=require("fs").readFileSync("domains/missions.lua","utf8");const p=s.split(/\["id"\]="([a-z_]+\/[0-9a-f]{8})"/);let a=0,b=0;for(let i=1;i<p.length;i+=2){const c=p[i+1];const n=/\["nameText"\]=\{\["name"\]=(\d+)/.exec(c);if(!n)continue;const g=[...c.matchAll(/\["offset"\]=(\d+),\["hex"\]="([0-9a-f]+)"/g)].map(x=>[+x[1],x[2]]);const h=g.find(x=>x[0]===0),m=g.find(x=>x[0]===832);if(h&&Buffer.from(h[1],"hex").readUInt32LE(0)===parseInt(p[i].split("/")[1],16))a++;if(m&&Buffer.from(m[1],"hex").readUInt32LE(0)===+n[1])b++;}console.log(a,b,"of",(p.length-1)/2)'

# carry-over test on the installed build
node -e 'const d=require("fs").readFileSync("C:/Program Files (x86)/Steam/steamapps/common/Helldivers 2/data/game/game.dll");const h=Buffer.from("217220d04c444c44","hex");console.log("F5FEE header sig in 27243501:",d.indexOf(h));'
```
