# Upstream Credit Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在项目文档与插件底栏 About 卡片中，准确致谢上游 HD2LobbyBrowser 作者 QLongYan 与 MIT 许可。

**Architecture:** README 统一上游链接和署名；WPF 底栏新增 About 按钮，点击弹出主题化 Popup 卡片，卡片文案全部来自 Lang 资源，外链是固定常量。

**Tech Stack:** C# / WPF / .NET Framework 4.8，`dotnet build` + `Verify.exe --offline`。

**Spec:** `docs/superpowers/specs/2026-12-03-upstream-credit-design.md`

## Global Constraints

- 原项目：`QLongYan/HD2LobbyBrowser`；作者 `QLongYan`；许可证 `MIT`；上游版权 `Copyright (c) 2026 QLongYan`。
- 外链固定为 `https://github.com/QLongYan/HD2LobbyBrowser`，不拼接用户输入。
- 复用 `Ghost`、`Theme.Card`、`Theme.Words`、`Ground700`/`Grid`/`Ink`/`Muted`/`Blue`/`Yellow`，不新增颜色或控件语言。
- 不占用第一排；About 放在底栏 Join 左侧。
- 不改版本号、不打包、不发布、不提交，除非用户明确要求。

## Review Focus

- 中英文都显示完整致谢（项目、作者、MIT、移植说明） — Task 1 断言两组 Lang key 均存在且 README 双语文案一致。
- About 不挤压状态栏，Join 仍在最右 — Task 1 源码断言 DockPanel 顺序 + Task 2 窗口 smoke。
- Popup 从底栏向上打开，不与 Join 或进度条重叠 — Task 1 源码断言 `PlacementMode.Top` + Task 2 smoke。
- 外链必须是原作者仓库，不是 ahe-meow fork — Task 2 断言 README 与 Lang/源码中都出现 `QLongYan/HD2LobbyBrowser` 且不出现英文 README 的 fork 链接。
- 链接点击只打开固定 URL，不执行用户输入 — Task 1 源码断言固定常量与 Process.Start 用法。

---

### Task 1: UI About 卡片与本地化

**Files:**
- Modify: `src/BrowserWindow.cs`
- Modify: `src/Lang/en.json`
- Modify: `src/Lang/zh-CN.json`
- Test: `tests/Verify.cs`

**Interfaces:**
- Consumes: `Theme.Card`, `Theme.Words`, `Theme.S("Ghost")`, `Words.Get/F`, `Popup`。
- Produces: `_aboutButton`, `PickAbout()`, Lang keys `about`, `about_title`, `about_credit`, `about_source`, `about_detail`, `about_open`。

- [ ] **Step 1: Write the failing test** in `tests/Verify.cs`

Add source assertions in `CheckTabAndUpstream`:
- `BrowserWindow.cs` contains `readonly Button _aboutButton`, `void PickAbout()`, `Placement = PlacementMode.Top`, `https://github.com/QLongYan/HD2LobbyBrowser`, and `Process.Start` with the fixed URL;
- bottom `DockPanel` still docks `_join` right and adds `_aboutButton` before `line.Children.Add(info)`;
- both Lang files contain `about`, `about_title`, `about_credit`, `about_source`, `about_detail`, `about_open`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL at the new About-card assertions.

- [ ] **Step 3: Implement the About button and card**

In `src/BrowserWindow.cs`:
- add `_aboutButton` created with `Farm(Words.Get(lang, "about"), "Ghost")`; keep Join docked right first, then dock `_aboutButton` right, then add `info`;
- implement `PickAbout()` following `CloseFloats()`/`WatchPopup()` pattern, with `Popup.Placement = PlacementMode.Top`;
- build card content with `Theme.Card`: title `about_title`, credit `about_credit`, a clickable Hyperlink whose text is `about_source` and `NavigateUri` is the fixed upstream URL, detail `about_detail`, and a tooltip `about_open`;
- handle Hyperlink click with `Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true })`; use only the fixed constant.

Add Lang keys:
- `en.json`: `"about": "About"`, `"about_title": "About this plugin"`, `"about_credit": "Adapted from HD2LobbyBrowser by QLongYan (MIT)."`, `"about_source": "github.com/QLongYan/HD2LobbyBrowser"`, `"about_detail": "Lobby scan, lobby keys and name tables come from the upstream project; this build ports them to HD2QD."`, `"about_open": "Open upstream repository"`.
- `zh-CN.json`: `"about": "关于"`, `"about_title": "关于本插件"`, `"about_credit": "改编自 QLongYan 的 HD2LobbyBrowser（MIT）。"`, `"about_source": "github.com/QLongYan/HD2LobbyBrowser"`, `"about_detail": "大厅扫描、大厅键位和名称表来自上游项目，本插件将其移植到 HD2QD。"`, `"about_open": "打开上游仓库"`.

- [ ] **Step 4: Run the test to verify it passes**

Run: `cmd //c build.bat`
Expected: PASS, including `default filter labels are short` and `refresh is primary and docked right`.

- [ ] **Step 5: No commit**

Leave changes uncommitted unless the user asks.

### Task 2: README 致谢与验收

**Files:**
- Modify: `README.md`
- Test: `tests/Verify.cs`, `build.bat`

**Interfaces:**
- Consumes: Task 1 UI and Lang keys.
- Produces: README English/Chinese credit text and final smoke evidence.

- [ ] **Step 1: Write the failing README test** in `tests/Verify.cs`

Add a `CheckUpstreamCredit(Assembly asm)` reflection/source check:
- read `README.md` from repo root (assembly location parent of `release`);
- English section contains `Adapted from [HD2LobbyBrowser](https://github.com/QLongYan/HD2LobbyBrowser) by QLongYan (MIT)` and does not contain `https://github.com/ahe-meow/HD2LobbyBrowser`;
- Chinese section contains `QLongYan/HD2LobbyBrowser`, `QLongYan`, `MIT`;
- `LICENSE` contains `Copyright (c) 2026 QLongYan`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `cmd //c build.bat`
Expected: FAIL because English README still links the fork.

- [ ] **Step 3: Update README credit**

In English section, replace the first adapted-from paragraph with a credit naming `HD2LobbyBrowser`, `QLongYan`, MIT, the original repo URL, and what was ported. In Chinese section, same content in Chinese. Keep the LICENSE untouched.

- [ ] **Step 4: Run the full offline build and contract check**

Run: `cmd //c build.bat`
Expected: all checks PASS; both DLL and standalone EXE produced.

- [ ] **Step 5: Smoke-check the standalone window**

Run `release\HD2QD.LobbyBrowser.exe`; click the bottom-left-of-Join About button; confirm the card shows both languages' content according to UI language, the link is visible/clickable, the card opens above the bottom bar, and the first row still fits.

- [ ] **Step 6: No commit**

Leave changes uncommitted unless the user asks.
