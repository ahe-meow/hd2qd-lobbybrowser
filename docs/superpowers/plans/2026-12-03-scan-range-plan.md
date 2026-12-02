# Scan Range Slider Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在第一排加入水平滑块，让用户选择每战线扫描 3–10 个热门星球（默认 5），并实时显示预计扫描时间。

**Architecture:** `ScanSettings` 负责 `scan.json` 的默认值、clamp 和耗时估算；`Live.Choose` 接受每战线数量，`Scanner.MaxQueries` 放到 30 覆盖最大值；`LobbyPage` 持有当前值和 Ghost 菜单按钮，`Ui.xaml` 增加主题化 Slider。

**Tech Stack:** C# / WPF / .NET Framework 4.8，`dotnet build` + `Verify.exe --offline` + helper 直连实测。

**Spec:** `docs/superpowers/specs/2026-12-02-scan-range-design.md`

## Global Constraints

- 默认每战线 5 个星球；范围 3–10 整数；设置持久化到插件设置目录的 `scan.json`，非法值回落到 5。
- 手选星球优先；没有手选星球时才按滑块值取三线热门星球。
- 种族菜单仍只过滤当前列表，不影响扫描目标。
- 星球表不可用时仍回落到一次全球查询，并保留状态栏提示。
- `Scanner.MaxQueries = 30`；估算公式 `5 + 1.2 × (perFront × 3)` 秒，四舍五入，文案写“约 X 秒”。
- 不新增依赖、不改版本号、不打包发布、不提交，除非用户明确要求。

## Review Focus

- 损坏或越界的 `scan.json` 不能让插件崩溃，必须回落到 5 — Task 1 断言 `Load` 对 0/2/11/999 返回 5 或 clamp 结果。
- 手选星球时不能再自动挑热门星球覆盖玩家选择 — Task 1 源码断言 `Read()` 的 `planets` 仍优先。
- 星球表不可用时状态栏要说明回落全球查询，而不是报错 — Task 1 源码断言 `Live.Pick` 的 `note` 仍走 `SetFoundText`。
- 滑块拖动时预计时间必须跟着变，不能只在打开时算一次 — Task 2 断言 `ValueChanged` 更新估算文本。
- 1120px 最小宽度下第一排不能换行，Slider 不能用 Windows 默认外观 — Task 2 源码断言 + Task 3 窗口 smoke。

---

### Task 1: 扫描数量设置与扫描链路

**Files:**
- Create: `src/ScanSettings.cs`
- Modify: `src/Live.cs`
- Modify: `src/Scanner.cs`
- Modify: `src/BrowserWindow.cs`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Live.Pick` 现有返回值与 `note` 语义。
- Produces: `ScanSettings.Load(string home) -> int`、`ScanSettings.Save(string home, int perFront)`、`ScanSettings.EstimateSeconds(int perFront) -> int`；`Live.Pick(List<string>, int, string, string, int, out string)`；`Live.Choose(List<string>, int, int)`。

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs`

Add `CheckScanSettings(Assembly asm)` with reflection assertions:
- `ScanSettings.Load` on a temp folder with no file returns `5`;
- after `Save(home, 8)`, `Load(home)` returns `8`;
- after writing `{"scanPerFront":999}` and `{"scanPerFront":2}`, `Load` returns `10` and `3` respectively (clamp, no throw);
- `EstimateSeconds(5)` returns `23`, `EstimateSeconds(3)` returns `16`, `EstimateSeconds(10)` returns `41`;
- `Live.Choose` has a third `int` parameter; `Scanner.cs` contains `const int MaxQueries = 30;`.
- `BrowserWindow.cs` still contains `filters.Planets.AddRange(_planets)` before the `Live.Pick` block, and still passes `note` into `SetFoundText` for the planet-table fallback.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at `scan settings and scan range` because `ScanSettings` does not exist.

- [ ] **Step 3: Implement settings and scan-count path**

Create `src/ScanSettings.cs`: `PathOf(home)` mirrors `Presets.PathOf` folder; `Load` reads `scan.json`, clamps 3–10, returns 5 on missing/corrupt; `Save` writes `{"scanPerFront":n}`; `EstimateSeconds` returns `(int)Math.Round(5 + 1.2 * (perFront * 3))`.

In `src/Live.cs`: add `int perFront` to `Pick` and `Choose`; in `Choose`, replace `var per = difficulty > 0 ? 5 : 4;` with `var per = perFront;`. In `src/Scanner.cs`: set `MaxQueries = 30`.

In `src/BrowserWindow.cs`: add `readonly int _scanPerFront`; initialize it with `ScanSettings.Load(_home)`; in `Refresh()`, when no manual planets, call `Live.Pick(new[] { "Terminids", "Automatons", "Illuminate" }, difficulty, _home, lang, _scanPerFront, out note)`. Keep `filters.Planets` from `Read()` as the manual override.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `open refreshes at once, like upstream` and `front menu filters current rows locally`.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.

### Task 2: 第一排滑块菜单

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Ui.xaml`
- Modify: `src/Lang/en.json`
- Modify: `src/Lang/zh-CN.json`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `ScanSettings.Load/Save/EstimateSeconds`, `_scanPerFront` from Task 1.
- Produces: `_scanRangeButton`, `PickScanRange()`, `Theme.S("Range")`.

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs`

Add source assertions in `CheckTabAndUpstream`:
- `BrowserWindow.cs` contains `readonly Button _scanRangeButton`, `void PickScanRange()`, `new Slider`, `Minimum = 3`, `Maximum = 10`, `IsSnapToTickEnabled = true`, and `ValueChanged`;
- `Ui.xaml` contains `x:Key="Range" TargetType="Slider"`;
- both Lang files contain `scan_range`, `scan_per_front`, `scan_estimate`, `scan_tip`;
- `BrowserWindow.cs` contains `ScanSettings.Save` and `ScanSettings.EstimateSeconds`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at the new slider/layout assertions.

- [ ] **Step 3: Implement the slider menu**

In `src/Ui.xaml`, add a `Range` style for `Slider`: dark track (`Grid`/`Ground900`), yellow thumb, no default border, `Height` about 24; reuse theme tokens only.

In `src/BrowserWindow.cs`:
- add `_scanRangeButton` created with `Farm(Words.Get(lang, "scan_range"), "Ghost")`, inserted after `_frontButton`;
- implement `PickScanRange()` using a `Popup` anchored to the button, with title `scan_range`, a horizontal `Slider` (3–10, tick 1, snap on), a value TextBlock formatted with `scan_per_front`, and an estimate TextBlock formatted with `scan_estimate`;
- `ValueChanged` sets `_scanPerFront`, updates button content/value/estimate text live, and calls `ScanSettings.Save(_home, _scanPerFront)`;
- update `UpdateFilterLabels()` to keep the button text in sync.

Add four Lang keys:
- `en.json`: `"scan_range": "Scan"`, `"scan_per_front": "{0}/front"`, `"scan_estimate": "≈ {0}s"`, `"scan_tip": "Planets per front when no planet is picked. More lobbies, but Steam shows the game as running longer."`.
- `zh-CN.json`: `"scan_range": "扫描"`, `"scan_per_front": "{0}/线"`, `"scan_estimate": "约 {0} 秒"`, `"scan_tip": "未手选星球时每战线扫描的星球数。越多房间越全，但 Steam 显示游戏运行的时间越长。"`.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `default filter labels are short` and `refresh is primary and docked right`.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.

### Task 3: 文档与实测验收

**Files:**
- Modify: `README.md`
- Test: `tests/Verify.cs`, `build.bat`

**Interfaces:**
- Consumes: Tasks 1–2 outputs.
- Produces: README describes the slider and `scan.json`; smoke evidence proves room coverage and layout.

- [ ] **Step 1: Update README copy**

In the English section, add the scan-range slider to the filter-row paragraph and state the default 5/line, range 3–10, global fallback when no planet table. Add `scan.json` to the writes list. Apply the same changes to the Chinese section.

- [ ] **Step 2: Run the full offline build and contract check**

Run: `cmd //c build.bat`
Expected: all checks PASS; both DLL and standalone EXE are produced.

- [ ] **Step 3: Verify real scan coverage**

Run the helper twice with identical filters except `planets`:
- default 15 planets (5 per front) — expect far more than 64 rooms;
- 30 planets (10 per front) — expect the response to say `planets: 30`, proving `MaxQueries` no longer truncates.
Record counts and errors in the ledger.

- [ ] **Step 4: Smoke-check the standalone window**

Run `release\HD2QD.LobbyBrowser.exe`, open the new slider menu, drag to 3 and 10, confirm value/estimate update live, close and reopen to confirm persistence, and confirm the first row still fits at minimum width.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.
