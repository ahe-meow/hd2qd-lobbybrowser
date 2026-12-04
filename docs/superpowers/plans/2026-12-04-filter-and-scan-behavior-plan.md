# 筛选与扫描行为变更 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 扫描数量改为随战线数变化的总数并按优先级平分，难度首行改为"所有难度"且互斥，地图/变种改为勾选-排除-未选三态并在筛选与预设中生效。

**Architecture:** 扫描层把每战线数改成绝对总数：`ScanSettings` 按战线数夹取，`Live.Choose` 按虫族→机器人→光能族分配余数，`Scanner` 上限提到 45。UI 层共用 `Picker`：新增可测试的静态互斥/三态辅助函数供难度和地图/变种复用；排除集只进本地匹配与预设，不进 helper 协议。

**Tech Stack:** C# / .NET Framework 4.8 / WPF，HD2QD 插件；`dotnet build` + `tests/Verify.exe --offline`（反射 + 源码契约断言）。

**Spec:** `docs/superpowers/specs/2026-12-04-filter-and-scan-behavior-design.md`

## Global Constraints

- 每战线范围 5–15；总数 = 战线数 × 每战线数；全选三线为 15–45；默认 = 战线数 × 5。
- 余数按终结族→机器人→光能族依次多发 1 个；`Scanner.MaxQueries = 45`。
- 旧 `scanPerFront` 迁移：`scanPerFront × 3`，再夹到当前 `[5n, 15n]`；新键 `scanTotal`。
- 估算公式 `round(5 + 1.2 × 总数)`；默认 15 → 23 秒。
- `Picker` 正文宽 330px；短标签 ≤ 4 汉字 / ≤ 16 英文字符；批量动作只作用于搜索命中的行。
- 不使用宿主可能没有的自定义颜色键；`✓` 黄色，`✕` Muted；`Ui.xaml` 仅作宿主资源回退。
- 排除集不进入 `Filters` JSON、不改变扫描目标；只有勾选的变种调用 `War.PlanetsFor`。
- 不改版本号、不打 tag、不推送、不发布；每任务本地提交。

## Review Focus

- 切换战线后未夹取已存总数 → 按钮显示与实际扫描不一致；Task 2 源码契约断言 `ScanSettings.Save` 在战线回调与预设套用中出现。
- 旧用户的 `scanPerFront` 被当成总数 → 扫描量从 15 骤降到 5；Task 1 断言读取旧键 `5` 得 15。
- 同一项同时勾选与排除 → 筛选自相矛盾；Task 5 断言 `TriMatch` 排除优先，且重建集合时先清两侧。
- 搜索后"全排除"清掉未命中行 → 用户不知情的状态丢失；Task 4 断言 `ChooseTri` 只改命中行。
- "所有难度"与具体难度同时生效 → 筛选互相打架；Task 3 断言 `ApplyExclusive` 双向清理。
- 45 星球被旧上限 30 截断 → 滑块上限无意义；Task 1 断言 `MaxQueries = 45` 且 `Choose(45)` 返回 45。

---

### Task 1: 扫描总数设置、分配与上限

**Files:**
- Modify: `src/ScanSettings.cs:11-58`
- Modify: `src/Live.cs:79-99,170-187`
- Modify: `src/Scanner.cs` (`MaxQueries`)
- Test: `tests/Verify.cs:696-789`

**Interfaces:**
- Consumes: `_counts` / `_fronts` / `Tables.PlanetFront`（`Live` 现有静态字段）。
- Produces: `ScanSettings.MinPerFront=5`、`MaxPerFront=15`、`DefaultPerFront=5`；`ScanSettings.Load(string home, int fronts) -> int`；`Save(string home, int total, int fronts) -> void`；`EstimateSeconds(int total) -> int`；`Live.Pick(List<string> fronts, int difficulty, string home, string lang, int total, out string note) -> List<int>`；`Live.Choose(List<string> fronts, int difficulty, int total) -> List<int>`（private static，参数仍为 3 个）；`Scanner.MaxQueries = 45`。

- [ ] **Step 1: 写红断言** 在 `tests/Verify.cs` 的 `CheckScanSettings` 里把 `Load/Save` 反射调用改为两参数（home, 3），断言：无文件 → 15；存 30 → 30；写 `{"scanTotal":999}` → 45；写 `{"scanTotal":2}` → 15；写 `{"scanPerFront":5}` → 15；坏 JSON → 15；`EstimateSeconds(5)==11`、`(15)==23`、`(45)==59`；`Scanner.cs` 含 `const int MaxQueries = 45;`。保留 `Choose` 三参数检查。
- [ ] **Step 2: 跑红** `dotnet build tests\Verify.csproj -c Release && tests\bin\Release\net48\Verify.exe release\HD2QD.LobbyBrowser.dll --offline`；期望"scan settings and scan range"失败。
- [ ] **Step 3: 在 `CheckScanChooseCount` 写红断言** 每条战线种 12 个星球；断言 `Choose([Terminids, Automatons, Illuminate], 0, 7)` 返回 7 且依战线顺序为 3/2/2；`Choose([Terminids, Automatons], 0, 5)` 为 3/2；`Choose([Illuminate], 0, 15)` 为 15；`Choose(三线, 0, 45)` 为 45；`Choose(三线, 0, 60)` 截到 45。断言 `Choose` 参数仍为 3 个。
- [ ] **Step 4: 跑红** 同 Step 2 命令；期望"scan choose honors per-front count"失败。
- [ ] **Step 5: 实现** `ScanSettings` 按 `[5×fronts, 15×fronts]` 夹取，优先读 `scanTotal`、缺失时读 `scanPerFront × 3`；`EstimateSeconds(total) = round(5 + 1.2 × total)`。`Live.Choose` 先把战线按 `Terminids, Automatons, Illuminate` 排序，`share = total/n`、`remainder = total%n`，第 i 条配额 `share + (i < remainder ? 1 : 0)`，各取最热门星球，最终 `Take(45)`；`Pick` 把 `perFront` 参数改名为 `total` 并透传。`Scanner.MaxQueries` 改为 45。
- [ ] **Step 6: 跑绿** 同 Step 2 命令；期望两条断言均 PASS。
- [ ] **Step 7: 提交** `git add src/ScanSettings.cs src/Live.cs src/Scanner.cs tests/Verify.cs && git commit -m "feat: scan a total planet count split across filtered fronts"`

### Task 2: 扫描按钮、实时估算与战线驱动目标

**Files:**
- Modify: `src/BrowserWindow.cs:223,235-237,554-597,1018-1042,1351-1356`
- Modify: `src/Lang/en.json:17,23-26`、`src/Lang/zh-CN.json:17,23-26`
- Modify: `README.md`
- Test: `tests/Verify.cs:1024-1034`

**Interfaces:**
- Consumes: Task 1 的 `ScanSettings.Load/Save/EstimateSeconds`、`Live.Pick(..., total, ...)`。
- Produces: `BrowserWindow.SelectedFronts() -> List<string>`（private，按虫族→机器人→光能族排序；`_fronts` 空或三线全选时返回三线）；`_scanTotal` 字段；`_scanRangeButton` 文案 = `scan_range + " " + _scanTotal`。

- [ ] **Step 1: 写红断言** 在 `CheckTabAndUpstream` 的"scan range slider menu"里断言：`pageText.Contains("Minimum = 5 *")` 与 `"Maximum = 15 *"`、不再含 `Minimum = 3` / `Maximum = 10`、`pageText.Contains("SelectedFronts()")`、`!pageText.Contains("Live.Pick(new List<string> { \"Terminids\", \"Automatons\", \"Illuminate\" }")`、`pageText.Contains("ScanSettings.Save(_home, _scanTotal")`、`pageText.Contains("_scanTotal = ScanSettings.Load(_home")`、`pageText.Contains("List<string> SelectedFronts()")`；`Words.Get` 断言 `Label("zh-CN","scan_range")=="总计扫描"`、`Label("en","scan_range")=="Total scan"`。
- [ ] **Step 2: 跑红** 同 Task 1 Step 2；期望"scan range slider menu"失败。
- [ ] **Step 3: 实现** `_scanTotal = ScanSettings.Load(_home, SelectedFronts().Count)`；新增 `SelectedFronts()`；`PickScanRange()` 滑块 `Minimum = 5 * SelectedFronts().Count`、`Maximum = 15 * SelectedFronts().Count`、`Value = _scanTotal`，`ValueChanged` 写 `_scanTotal`、调 `ScanSettings.Save(_home, _scanTotal, n)`、刷新按钮和估算；`PickFronts()` 的 `changed` 回调与 `ApplyPreset()` 里重新夹取 `_scanTotal` 并刷新标签；`Refresh()` 用 `SelectedFronts()` 与 `_scanTotal` 调 `Live.Pick`。语言文件改 `scan_range` / `scan_tip`（说明总数随战线数变化）；README 中英文同步。
- [ ] **Step 4: 跑绿** 同 Step 2；期望 PASS。
- [ ] **Step 5: 提交** `git add src/BrowserWindow.cs src/Lang/en.json src/Lang/zh-CN.json README.md tests/Verify.cs && git commit -m "feat: show total scan count and scan only selected fronts"`

### Task 3: 难度"所有难度"互斥行

**Files:**
- Modify: `src/Picker.cs:16-46,63-93`
- Modify: `src/BrowserWindow.cs:647-674`
- Modify: `src/Lang/en.json:17`、`src/Lang/zh-CN.json:17`
- Test: `tests/Verify.cs:126-159,1019-1023`

**Interfaces:**
- Consumes: `Picker.Item.Key` / `Item.On`。
- Produces: `Picker.ApplyExclusive(List<Item> items, string exclusiveKey) -> void`（internal static，可反射测试）；`Picker.Show` 的完整签名为 `Show(FrameworkElement anchor, string title, string hint, string clear, string all, string invert, string empty, List<Item> items, Action changed, bool grouped = false, string exclusiveKey = null, bool triState = false, string filterExclude = null)`；`PickDifficulty()` 传 `exclusiveKey: "0"`。

- [ ] **Step 1: 写红断言** 在 `CheckPicker` 里用反射取 `Picker.ApplyExclusive`，构造 key 为 `0..3` 的 `Item` 列表：全 `On=true` 时调用后仅 `0` 为 On；再设 `0` 与 `2` 为 On 后调用后仅 `2` 为 On。断言 `Label("zh-CN","diff_any")=="所有难度"`、`Label("en","diff_any")=="All difficulties"`；`pageText.Contains("exclusiveKey: \"0\"")`。
- [ ] **Step 2: 跑红** 同 Task 1 Step 2；期望 `picker all and invert` 或"default filter labels are short"失败。
- [ ] **Step 3: 实现** `ApplyExclusive`：若专属行为 On 则其余全关；否则若有其余行 On 则专属行关闭。`Picker.Show` 在行点击后调用它并 `Paint()`（对所有弹窗安全：无专属键时不做事）。`PickDifficulty()` 传 `exclusiveKey: "0"`；语言文件改首行文案；把"default filter labels are short"的英文长度上限从 10 改成 16。
- [ ] **Step 4: 跑绿** 同 Step 2；期望 PASS。
- [ ] **Step 5: 提交** `git add src/Picker.cs src/BrowserWindow.cs src/Lang/en.json src/Lang/zh-CN.json tests/Verify.cs && git commit -m "feat: make all-difficulties an exclusive picker row"`

### Task 4: 三态 Picker 与勾选框样式

**Files:**
- Modify: `src/Picker.cs:18-27,44-46,63-93,206-222`
- Modify: `src/Ui.xaml`（新增 `TriTick`，基于 `Tick`）
- Modify: `src/Lang/en.json:100-102`、`src/Lang/zh-CN.json:99-101`
- Test: `tests/Verify.cs:126-159,989-999`

**Interfaces:**
- Consumes: `Picker.Item`。
- Produces: `Picker.Item.State`（int，0 未选 / 1 勾选 / 2 排除）；`Picker.Cycle(int state) -> int`（internal static，`0→1→2→0`）；`Picker.ChooseTri(List<Item> items, string needle, int state) -> void`（internal static，只改 `Matches` 命中的行）；`Picker.Show(..., bool triState = false, string filterExclude = null)` 两个可选尾参数；`Ui.xaml` 的 `x:Key="TriTick"`。

- [ ] **Step 1: 写红断言** 在 `CheckPicker` 里反射断言 `Cycle(0)==1`、`Cycle(1)==2`、`Cycle(2)==0`；构造 4 项，`Text` 分别为 `a/b/c/d`，搜索词 `a`，`ChooseTri(items,"a",2)` 后仅 `a` 的 `State==2`，其余保持 0。源码断言 `Ui.xaml` 含 `x:Key="TriTick"` 与 `Value="{x:Null}"`，`Picker.cs` 含 `IsThreeState = triState`；语言文件含 `filter_exclude`。
- [ ] **Step 2: 跑红** 同 Task 1 Step 2；期望失败。
- [ ] **Step 3: 实现** `Item.State` 默认 0；`Show` 在三态时用 `Style = Theme.S("TriTick")`、`IsThreeState = true`、`IsChecked = item.State == 1 ? true : item.State == 2 ? (bool?)null : false`，点击用 `Cycle(item.State)` 写回、重绘；三态顶栏批量动作依次为"清空/全排除/全选"，映射 `ChooseTri(items, needle, 0/2/1)`；`Ui.xaml` 的 `TriTick` 复制 `Tick` 并给 `{x:Null}` 加 `✕` 路径与 Muted 前景。
- [ ] **Step 4: 跑绿** 同 Step 2；期望 PASS。
- [ ] **Step 5: 提交** `git add src/Picker.cs src/Ui.xaml src/Lang/en.json src/Lang/zh-CN.json tests/Verify.cs && git commit -m "feat: add three-state include/exclude picker rows"`

### Task 5: 地图/变种三态筛选、预设与全量验证

**Files:**
- Modify: `src/BrowserWindow.cs:170-171,678-746,961-1007,1018-1042,1081-1085`
- Modify: `src/Presets.cs:11-79`；`CollectPreset`/`ApplyPreset` 在 `src/BrowserWindow.cs:961-1007`
- Modify: `src/Lang/en.json:137-148`、`src/Lang/zh-CN.json:136-147`
- Test: `tests/Verify.cs:80-120,965-981,1001-1010`

**Interfaces:**
- Consumes: Task 4 的 `Item.State`、`triState: true`、`ChooseTri`；Picker.Show 完整签名见 Task 3 Interfaces。
- Produces: `_mapEx : HashSet<int>`、`_varEx : HashSet<string>`；`BrowserWindow.TriMatch<T>(IEnumerable<T> values, HashSet<T> include, HashSet<T> exclude) -> bool`（internal static，可反射测试，排除优先）；`Preset.MapExcludes : List<int>`、`Preset.VarExcludes : List<string>` 与 JSON 键 `mapExcludes`/`varExcludes`。

- [ ] **Step 1: 写红断言** 反射 `TriMatch`：int 版断言 `TriMatch([1,2],{1},{2})==false`、`TriMatch([1],{},{2})==false`、`TriMatch([1],{3},{})==false`、`TriMatch([1],{},{})==true`；string 版同形。在 `CheckPresets` 里给预设塞入 `mapExcludes=[3]`、`varExcludes=["jet"]`，往返后断言两集合保留。源码断言 `PickMaps()`/`PickVariants()` 含 `triState: true`、`MatchesMap(r)` 与 `MatchesVariant(r)` 含排除判断、`_varSel` 仍是传给 `War.PlanetsFor` 的唯一集合。
- [ ] **Step 2: 跑红** 同 Task 1 Step 2；期望失败。
- [ ] **Step 3: 实现** `PickMaps`/`PickVariants` 用 `State` 构造条目，回调先清 `_mapSel`/`_mapEx`（`_varSel`/`_varEx`）再按 `State` 重建；`MatchesMap`/`MatchesVariant` 走 `TriMatch`；按钮标签显示勾选与排除计数（新增 `filter_map_tri_n`/`filter_variant_tri_n`，中英文都写 `"{0}"` 与 `"{1}"`）；`Preset` 增两字段与 JSON 键，`CollectPreset`/`ApplyPreset` 同步；`Refresh()` 的 `War.PlanetsFor` 只吃 `_varSel`。
- [ ] **Step 4: 跑绿** 同 Step 2；期望 PASS。
- [ ] **Step 5: 全量验证** `build.bat`；期望 DLL/EXE/Verify 全部构建且 `Verify --offline` 全绿。人工复核项按 Spec 的"验证"节：在 HD2QD 宿主里看三态图标可辨、第一排不换行、文字不截断（本轮无法自动断言，需宿主确认）。
- [ ] **Step 6: 提交** `git add src/BrowserWindow.cs src/Presets.cs src/Lang/en.json src/Lang/zh-CN.json tests/Verify.cs docs/superpowers/specs/2026-12-04-filter-and-scan-behavior-design.md && git commit -m "feat: tri-state map and variant filters with preset persistence"`
