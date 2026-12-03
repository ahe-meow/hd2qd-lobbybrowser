# Incremental Lobby Results Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把扫描结果改为每完成一个星球就推送并显示一批房间，而不是全部扫描结束后一次性显示。

**Architecture:** helper 协议新增逐星球房间批次和显式 final；Scanner 把 `AskData + Read + 过滤` 移进星球循环；管理器侧按 lobby ID 合并批次、保留选择、更新状态和进度，final 只补齐 ping/平台/自身 ID 等元数据。

**Tech Stack:** C# / WPF / .NET Framework 4.8，JSON-lines helper 协议，`dotnet build` + `Verify.exe --offline`。

**Spec:** `docs/superpowers/specs/2026-12-03-incremental-scan-results-design.md`

## Global Constraints

- 保留 Steam 隔离：Steamworks 只在 helper 进程初始化；manager 不加载 `steam_api64.dll`。
- 每星球仍按 `Query → AskData → Read → 过滤 → Names → Dress` 完成，再发一批 `rooms`。
- `AskData` 每次最多等 1.5 秒，前 8 个房间有 key `12` 或 `1` 就早退；不得声称官方/社区 API 有未公开限制。
- 增量批次包含 `selfLobby`；平台信息在 final 以 `platforms` map 合并，不进入首批路径。
- 增量状态只显示当前房间数（`found_so_far`）；星球数由进度条承担；final 后恢复完整文案。
- 首批目标 2–4 秒；默认 15 星球最坏总耗时增加约 `(N-1)×1.5s`，若实测增幅超过约 50%，停止并回用户确认是否改混合式。
- 不改版本号、不打包、不发布、不提交，除非用户明确要求。

## Review Focus

- 增量批次到达时列表必须增长，且不会等到 final — Task 1 断言 helper 发 `rooms` 批次，Task 3 用带时间戳的 helper stdout 实测。
- 同一房间跨批次重复时必须只显示一次，选中行不能丢失 — Task 2 用 `LobbyPage.MergeRooms` 反射测试 + UI smoke。
- `selfLobby` 必须每批同步，否则“你在这里”和 Join 状态滞后 — Task 1/Task 2 断言批次字段包含 `selfLobby` 且 UI 回调写入 `_selfLobby`。
- final 必须补齐 Steam ping、平台/房主信息，且不再重复清空已显示房间 — Task 2 源码断言 `Finish()` 合并 `platforms` 且不赋值 `_rooms = result.Rooms`。
- 错误或 Steam 被 Stop 时必须保留已显示房间，只显示错误 — Task 2 断言错误分支不清空 `_rooms`，Task 3 smoke/helper 检查。

---

### Task 1: helper 协议与 Scanner 增量批次

**Files:**
- Modify: `src/Scanner.cs`
- Modify: `helper/Program.cs`
- Modify: `src/Helper.cs`
- Modify: `src/Lobby.cs`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Steam.Query/AskData/Read/Names`, `Filters.Match`, `Room.ToJson/FromJson`。
- Produces: `Scanner.Scan(Filters, string, Action<string>, Action<int,int>, Action<List<Room>, int, string>)`；`Helper.Scan(string, Filters, string, Action<string>, Action<int,int>, Action<List<Room>, int, string>)`；`ScanResult.Platforms` 为 `Dictionary<string, Dictionary<string,string>>`。

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs`

Add `CheckIncrementalScanProtocol(Assembly asm)` with reflection/source assertions:
- `Scanner.Scan` has 5 parameters and the fifth is `Action<List<Room>, int, string>`;
- `Helper.Scan` has 6 parameters and the sixth is `Action<List<Room>, int, string>`;
- `ScanResult` has field `Platforms`;
- `helper/Program.cs` contains `["final"]`, `["rooms"]`, `["platforms"]`, and `["selfLobby"]` in room-batch emission;
- `src/Helper.cs` has a branch for `final` and does not require `rooms` to set `answered=true`;
- `src/Scanner.cs` contains `AskData` inside the planet loop.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at `incremental scan protocol` because current protocol has only one final `rooms` line.

- [ ] **Step 3: Implement helper-side incremental protocol**

In `src/Scanner.cs`:
- add `Action<List<Room>, int, string> rooms` parameter;
- move `AskData`, `Read`, `Match`, difficulty filter, `Names`, `Dress` and per-batch sort into the planet loop;
- emit one batch after each planet with newly deduped rooms, planet ID, and `Steam.SelfLobby()` result;
- keep `result.Rooms` as cumulative list for final diagnostics.

In `helper/Program.cs`:
- pass batch callback to `Scanner.Scan()` that writes `{"rooms":[…],"planet":<id>,"selfLobby":"…"}` with `Say()`;
- after existing `Platforms.Enrich(result.Rooms, ticket, home)`, build `platforms` map keyed by lobby ID containing `platform` and `host` strings;
- write final `{"final":1,"planets":N,"self":…,"selfLobby":…,"steamPings":…,"platforms":…,"error":…}` without `rooms`.

In `src/Lobby.cs`: add `ScanResult.Platforms`.

In `src/Helper.cs`:
- add `rooms` callback parameter;
- parse room-batch lines into `List<Room>` and invoke callback with planet ID/selfLobby;
- parse `final` as the final answered message and read metadata/platforms into `ScanResult`;
- preserve partial rooms when an error line arrives.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `helper carries stage events` and `steam pings travel to the manager`.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.

### Task 2: 管理器增量合并与 UI 状态

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Lang/en.json`
- Modify: `src/Lang/zh-CN.json`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: Task 1 `Helper.Scan(..., rooms)` and `ScanResult.Platforms`。
- Produces: `LobbyPage.MergeRooms(List<Room>, IEnumerable<Room>)`, `ShowRows(bool incremental)`, Lang key `found_so_far`。

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs`

Add `CheckIncrementalUiState(Assembly asm)`:
- reflect `LobbyPage.MergeRooms` static method; invoke with target containing lobby `1` and incoming lobbies `1`/`2`; assert target count `2` and no duplicate lobby `1`;
- source assertions: `Helper.Scan(` call in `Refresh()` passes a rooms callback; `MergeRooms(` is called from `Refresh()`; `ShowRows(bool incremental` exists; `found_so_far` appears in both Lang files;
- source assertions: `Finish()` does not contain `_rooms = result.Rooms` and contains `result.Platforms`;
- source assertions: error branch in `Finish()` does not contain `_rooms = new List<Room>()`。

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at `incremental UI state` because manager still waits for a final list.

- [ ] **Step 3: Implement UI merge and state updates**

In `src/BrowserWindow.cs`:
- add `internal static void MergeRooms(List<Room> target, IEnumerable<Room> incoming)` keyed by `room.Lobby`;
- clear `_rooms`/`_list.ItemsSource` at the start of `Refresh()` so a new scan does not show stale rows;
- pass rooms callback to `Helper.Scan`: on UI dispatcher, augment each batch room with `MapTypes`/`Variants`/`Dress(lang)`, set `_selfLobby` from batch, `MergeRooms(_rooms, batch)`, preserve selected lobby by ID, call `ShowRows(true)`;
- add `ShowRows(bool incremental)`: when true, update count/status with `found_so_far` and do not call `StopProgress()`; when false, keep current behavior;
- `Finish()` no longer replaces `_rooms`; merge `result.Platforms` into rooms by lobby ID, refresh `Dress(lang)`, set final metadata, call `ShowRows(false)` and `MeasurePings(lang)`;
- error branch shows error but keeps incremental rooms already in `_rooms`.

Add Lang keys:
- `en.json`: `"found_so_far": "Found {0} lobbies…"`.
- `zh-CN.json`: `"found_so_far": "已找到 {0} 个房间…"`.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `bottom frame survives an idle scan` and `worldwide scan reports a worldwide scan`.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.

### Task 3: 耗时实测、文档与验收

**Files:**
- Modify: `README.md`
- Test: `build.bat`, `.analysis/incremental-timing.ps1` (throwaway, ignored)

**Interfaces:**
- Consumes: Tasks 1–2 outputs.
- Produces: timing evidence for first room batch vs final, README note, final smoke result.

- [ ] **Step 1: Write the timing harness**

Create `.analysis/incremental-timing.ps1`:
- start helper with the existing 15-planet request JSON;
- read stdout line by line with timestamps;
- record time of first `rooms` line, last `rooms` line, `final` line, and total room objects across all `rooms` lines;
- assert first `rooms` occurs before `final`, `final` contains `final:1`, and total room objects is greater than zero.

- [ ] **Step 2: Run the timing harness and record costs**

Run the harness once.
Expected: first `rooms` appears materially earlier than final; record exact seconds. If full-scan duration increases by more than about 50% versus the recorded ~21.8s baseline, stop and ask the user whether to keep A or switch to hybrid B.

- [ ] **Step 3: Update README**

Add a short note in English and Chinese: scan results appear per planet; first rows arrive sooner; full completion may take longer because each planet waits for its own lobby data; platform column fills at the end.

- [ ] **Step 4: Run the full offline build and UI smoke**

Run: `cmd //c build.bat`
Expected: all checks PASS; standalone UI shows rows growing during scan, progress bar continues, selection survives, platform fills at end.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.
