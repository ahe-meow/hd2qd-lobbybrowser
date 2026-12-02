# Lobby Browser 筛选行优化 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把三线种族收进即时生效的筛选菜单，四个开关改为 toggle 按钮，刷新用黄色并移到第一排最右，界面语言只跟随 HD2QD。

**Architecture:** 全部改动集中在现有 WPF 页面、共享 `Picker`、`Theme`/`Ui.xaml`、语言文件和 README。种族变成 `_fronts` 集合，靠 `ShowRows()` 本地过滤；扫描不再按种族选星球，无手选星球时 helper 走一次全球查询。语言切换链路整体删除。

**Tech Stack:** C# / WPF / .NET Framework 4.8，`dotnet build` + `Verify.exe --offline`。

**Spec:** `docs/superpowers/specs/2026-12-02-lobbybrowser-ui-design.md`

## Global Constraints

- 不新增依赖、不新增主题色、不改版本号、不提交或发布。
- 种族术语沿用“战线”；菜单项仍为虫族 / 机器人 / 光能族。
- 种族勾选只过滤当前列表；`Filters.Fronts` 不再由 UI 写入。
- 没有手选星球时，刷新固定为一次全球列表查询；星球菜单的 `Live.Counts()` 实时人数保留。
- 刷新与加入同为 `Primary` 黄色，停靠第一排最右。
- 语言只从 HD2QD 的 `gui.json` / 管理器传入标签取得；不再提供按钮、菜单或 `language.txt`。

## Review Focus

- 无结果时战线菜单 3 项都显示 0，点击不抛异常，按钮状态保持不变 — Task 2 源码断言 `front_count` + 手动空列表检查。
- 未知战线的房间：全选或清空时必须仍显示，只选部分时才隐藏 — Task 2 断言 `AllFronts` / `MatchesFront` 同现。
- 旧预设 `Fronts` 为空时必须仍表示“全部战线” — Task 2 断言 `AllFronts` 把空集合视为不过滤。
- 第一排在 1120px 最小宽度下不能换行，刷新始终在最右 — Task 3 断言 `DockPanel.SetDock(_refresh, Dock.Right)` + 手动窗口检查。
- 旧版留下的 `language.txt` 必须被忽略 — Task 1 断言 `Language.cs` 无 `Chosen`/`Choose`，且 UI 无 `PickLanguage`。

---

### Task 1: 语言只跟随 HD2QD

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Language.cs`
- Modify: `src/Lang/en.json`
- Modify: `src/Lang/zh-CN.json`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Language.Tag(string)`、`Language.Manager(string home, string handed)`、`Words.Lang(Dictionary<string, object> host)`
- Produces: `LobbyShell.Lang` 只来自 `Language.Manager`；`Language` 只暴露 `Tag`/`Manager`。

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs` `CheckLanguage`

Replace the `Choose`/`Chosen` reflection with assertions that:
- `Language.Tag("zh-TW") == "zh-CN"`, `Language.Tag("fr-FR") == "en"`, and `Language.Manager(home, "zh-CN") == "en"` from a temp `gui.json` containing `{"lang":"en"}`;
- `Language.cs` source contains neither `Choose(` nor `Chosen(`;
- `BrowserWindow.cs` source contains neither `PickLanguage` nor `DockPanel.SetDock(language`.
Rename the check label to `language follows HD2QD`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at `language follows HD2QD` because the old methods and button still exist.

- [ ] **Step 3: Remove the language switch path**

In `src/Language.cs`, keep only `Tag` and `Manager`; delete `PathOf`, `Chosen`, `Choose`, `Folder`, and the unused `System.IO` using. Update the class summary to say the window follows HD2QD only.

In `src/BrowserWindow.cs`:
- `LobbyShell` constructor: `Lang = Language.Manager(_home, Words.Lang(host));` and call `Show()`;
- delete `Switch(string tag)`, `_handed`, `LobbyPage.State`, `Save()`, `Restore()`, and the `state` parameter of `LobbyPage`'s constructor;
- in that constructor, replace the `if (state != null) ...` block with the unconditional ready/status setup used for a first open;
- delete `PickLanguage()` and the language `Button` plus its two `top.Children` lines.

In both Lang JSON files, delete the `language` and `lang_follow` keys.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `language follows HD2QD` and `open refreshes at once, like upstream` after updating that assertion to `pageText.Contains("_page.Refresh();")`.

- [ ] **Step 5: No commit**

Leave the changes uncommitted unless the user asks.

### Task 2: 战线筛选菜单与即时本地过滤

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Lang/en.json`
- Modify: `src/Lang/zh-CN.json`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Picker.Show(...)`, `Picker.Item`, `ShowRows()`, `Words.F(lang, key, arg)`
- Produces: `_fronts` is `HashSet<string>`; `PickFronts()`, `MatchesFront(Room)`, `AllFronts` are available to the rest of `LobbyPage`.

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs` `CheckTabAndUpstream`

Add source assertions on `BrowserWindow.cs` that all become true only with this task:
- `void PickFronts()` exists and `front_count` is used in it;
- `MatchesFront(r)` is passed to `ShowRows()`;
- `AllFronts` is defined and returns true for an empty set or a three-item set;
- `filters.Fronts.Add` and `Live.Pick(` are absent;
- Lang files contain `filter_front_all`, `filter_front_n`, `front_pick`, `front_count`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at the new front-menu assertions.

- [ ] **Step 3: Implement the front menu**

In `src/BrowserWindow.cs`:
- replace `readonly List<CheckBox> _fronts` with `readonly HashSet<string> _fronts = new HashSet<string> { "Terminids", "Automatons", "Illuminate" };`;
- add `readonly Button _frontButton`, created with `Farm(..., "Ghost")` after `_planetButton`, opening `PickFronts()`;
- implement `PickFronts()` using `Picker.Show` with the three keys above, `Tables.FrontShort(...)` text, `Words.F(_lang, "front_count", _rooms.Count(r => r.Front == key))` note, and `On = _fronts.Contains(key)`; its `changed` callback rebuilds `_fronts`, calls `UpdateFilterLabels()` and `ShowRows()`, and never calls `Refresh()`;
- define `bool AllFronts => _fronts.Count == 0 || _fronts.Count == 3;` and `bool MatchesFront(Room room) => AllFronts || (room.Front != null && _fronts.Contains(room.Front));`;
- add `MatchesFront(r)` to the `ShowRows()` predicate;
- in `UpdateFilterLabels()`, set `_frontButton.Content` to `filter_front_all` when `AllFronts`, otherwise `filter_front_n` with `_fronts.Count`;
- replace the `_fronts` reads/writes in `CollectPreset()` and `ApplyPreset()` with `_fronts.ToList()` / `Clear()+Add...`;
- delete the `foreach (var box in _fronts)` block from `Read()` so `Filters.Fronts` stays empty;
- delete the `fronts` variable and the `if (!manual) { Live.Pick(...) }` block from `Refresh()`; leave `note` as `null` so the status uses `found_world`.

Add the four new keys to both Lang files:
- `en.json`: `"filter_front_all": "Front"`, `"filter_front_n": "Front: {0}"`, `"front_pick": "Filter by front"`, `"front_count": "{0} lobbies"`.
- `zh-CN.json`: `"filter_front_all": "战线"`, `"filter_front_n": "战线：{0} 个"`, `"front_pick": "按战线筛选"`, `"front_count": "{0} 个房间"`.
- Default labels for the other menus are short too (`星球`/`Planet`, `难度`/`Difficulty`, `任务`/`Mission`, `地图`/`Map`, `变种`/`Variant`, `地区`/`Region`) and `Farm`/`ToggleChip` paddings are 8, so the first row fits 1120px.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `region filter is a local row filter` and `planet picker is a grouped tick menu` (unchanged behavior).

- [ ] **Step 5: No commit**

Leave the changes uncommitted unless the user asks.

### Task 3: Toggle 开关与刷新按钮布局

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Ui.xaml`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Theme.S(string)`、`Farm(string, string)`、`Words.Get(lang, key)`
- Produces: `_publicOnly`, `_hideNoSession`, `_hideFull`, `_sosOnly` are `ToggleButton`; `Ui.xaml` defines `ToggleChip`.

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs` `CheckTabAndUpstream`

Add source assertions that all become true only with this task:
- `BrowserWindow.cs` contains `new ToggleButton` and `Theme.S("ToggleChip")`;
- it contains `Farm(Words.Get(lang, "refresh"), "Primary")`;
- it contains `DockPanel.SetDock(_refresh, Dock.Right)`, and `_refresh` is no longer added to `bar`;
- `Ui.xaml` contains `x:Key="ToggleChip" TargetType="ToggleButton"` and an `IsChecked` trigger setting yellow;
- `BrowserWindow.cs` no longer defines `CheckBox Tick(`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at the new toggle/layout assertions.

- [ ] **Step 3: Implement toggle buttons and dock the refresh**

In `src/Ui.xaml`, add a `ToggleChip` style that copies the existing `Chip` visual (font, cursor, border, 34px border, yellow fill + `TapeInk` text when `IsChecked`) but declares `TargetType="ToggleButton"` and its control template/triggers accordingly.

In `src/BrowserWindow.cs`:
- change the four fields to `ToggleButton`;
- replace the `Tick(...)` helper with `Toggle(string lang, string key, string tip, bool on)` returning a `ToggleButton` with the same content, tooltip, font size, margin and `Theme.S("ToggleChip")` style;
- update the four construction calls to `Toggle(...)`;
- create `_refresh` with `Farm(Words.Get(lang, "refresh"), "Primary")`;
- remove `bar.Children.Add(_refresh)`;
- in the top `DockPanel`, call `DockPanel.SetDock(_refresh, Dock.Right)`, add `_refresh` before `bar`, and keep the existing margin.

Keep `IsChecked` reads in `Save`-equivalent paths (`Read()`, `CollectPreset()`) unchanged.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `bottom frame survives an idle scan`.

- [ ] **Step 5: No commit**

Leave the changes uncommitted unless the user asks.

### Task 4: 文档与最终验收

**Files:**
- Modify: `README.md`
- Test: `tests/Verify.cs`, `build.bat`

**Interfaces:**
- Consumes: tasks 1–3 outputs.
- Produces: README describes the shipped UI; build and smoke check prove it.

- [ ] **Step 1: Update README copy**

In the English section, rewrite the filter-row paragraph (around lines 51–57) to say: menu buttons, a front menu with room counts and instant local filtering, four toggle buttons, a yellow Refresh at the far right. Rewrite lines 129–132 to say the window always follows HD2QD and has no language button. Rewrite lines 140–142 to replace `Chip` for fronts / `Tick` for switches with `ToggleChip` for switches and remove `language.txt` from the files list near line 375.

Apply the same changes to the Chinese section (around lines 257, 308–310, 316–318, 375).

- [ ] **Step 2: Run the full offline build and contract check**

Run: `cmd //c build.bat`
Expected: all checks PASS; both `release/HD2QD.LobbyBrowser.dll` and `release/HD2QD.LobbyBrowser.exe` are produced.

- [ ] **Step 3: Smoke-check the standalone window**

Run: `release\HD2QD.LobbyBrowser.exe`
Expected: the first row fits without wrapping at its minimum width; the front menu shows three counts; ticking one narrows the visible list immediately without scanning; the four switches are yellow when on; Refresh is yellow at the far right; no language button exists.

- [ ] **Step 4: No commit**

Leave the changes uncommitted unless the user asks.
