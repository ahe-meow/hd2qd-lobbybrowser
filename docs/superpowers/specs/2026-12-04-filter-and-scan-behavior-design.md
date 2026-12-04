# 2026-12-04 筛选与扫描行为设计

## 意图

三项用户可见行为要改：扫描数量从"每战线 N"变成"总计 N"，且战线筛选从此决定扫描目标；难度首行改成真正的"所有难度"并与具体难度互斥；地图和变种从二选勾选变成"勾选/排除/未选"三态，并在筛选、显示、预设和扫描目标上一致生效。

## 目标

1. 扫描按钮显示"总计扫描 {N}"。范围随所选战线数变化：每战线 5–15，总数 = 战线数 × 5～15；全选三线时 15～45。默认 = 战线数 × 5。
2. 没有手选星球时，扫描目标由战线筛选决定（空选 = 三线）；总数按战线平分，余数按终结族→机器人→光能族依次多发 1 个星球。
3. 难度弹窗首行显示"所有难度"/"All difficulties"，与 1–10 任意行互斥；勾它清空具体难度，勾具体难度自动取消它。
4. 地图、变种弹窗每行三态循环：✓勾选 → ✕排除 → ○未选；顶栏批量动作为"清空/全排除/全选"，只作用于搜索命中的行。
5. 三态同时影响本地行筛选和预设持久化；只有"勾选"的变种把其星球加入扫描目标，排除不加入。

## 非目标

- 不改 helper/Steam 请求协议，不把排除集发给 helper（它本来就不按地图/变种筛房）。
- 不把三态扩展到战线、任务、地区、星球筛选。
- 某战线没有活跃星球时，不把它的配额转给别的战线。
- 不改版本号、不打 tag、不推送、不发布。
- 不保证 45 星球的实际耗时；估算沿用既有近似公式。

## 约束

- 第一排按钮沿用 `Ghost` 样式与 8px 内边距，短标签后追加数字；全三线时文本为"总计扫描 45"，不能把第一排挤到换行。
- `Picker` 弹窗正文宽 330px；三态仍是一行一个勾选框，不增加第二列按钮。
- 沿用 `Theme` 的 `Ink`/`Muted`/`Grid`/`Yellow`；`✓` 用黄色，`✕` 用 Muted，不引入宿主可能覆盖不存在的自定义颜色键。
- `Scanner.MaxQueries` 当前 30，必须提到 45，否则滑块上限 15×3=45 会被截断。
- `tests/Verify.cs` 多处源码契约断言写死旧值（3–10、`scanPerFront`、写死的三线列表、短标签长度），必须同步改；先写红断言再实现。
- 宿主资源环境优先：三态样式写在 `Ui.xaml` 且只在宿主没有同名样式时作回退，离屏截图不足以证明修复，需在宿主复核。

## 方案比较

| 决策 | 采用 | 取舍 |
| --- | --- | --- |
| 扫描数量存储 | 存绝对总数 `scanTotal`，切换战线时夹到 `[5n,15n]` | 余数配给规则真实可达；切换战线可能夹住数值 |
| 扫描数量存储（否） | 存每战线 5–15，总数由乘法得出 | 实现更省，但永远整除，余数规则成死代码 |
| 三态控件 | WPF `IsThreeState` 勾选框，点击循环 ✓→✕→○ | 原生、行宽不变；Indeterminate 需自定义模板区分 |
| 三态控件（否） | 每行两个按钮，或右键排除 | 两个按钮挤爆 330px；右键看不见，等于没有 |
| 排除集去向 | 只在本地 `ShowRows` 与预设持久化 | helper 不用它，零协议改动；helper 侧无法预筛 |
| 排除集去向（否） | 加入 `Filters` JSON 发给 helper | 与现有 helper 行为重复，白做功 |

## 实现要点

1. `src/ScanSettings.cs`：`MinPerFront=5`、`MaxPerFront=15`、`DefaultPerFront=5`；`Load(home, fronts)`/`Save(home, total, fronts)` 按 `[5n,15n]` 夹取；优先读新键 `scanTotal`，缺失时读旧键 `scanPerFront` 并乘 3；`EstimateSeconds(total) = round(5 + 1.2×total)`。
2. `src/BrowserWindow.cs`：`_scanTotal` 与 `SelectedFronts()`（按虫族→机器人→光能族排序；空选/全选 = 三线）；滑块 `Minimum=5n`、`Maximum=15n`、步长 1；`ValueChanged` 实时保存并刷新按钮与估算；战线或预设变化时重新夹取。`Refresh()` 把 `SelectedFronts()` 与 `_scanTotal` 传给 `Live.Pick`。
3. `src/Live.cs`：`Choose(fronts, difficulty, total)` 先按固定优先级排序战线，`share = total/n`、`remainder = total%n`，第 i 条战线配额 = `share + (i<remainder ? 1 : 0)`；各战线取最热门星球，最终 `Take(45)`。
4. `src/Scanner.cs`：`MaxQueries = 45`。
5. `src/Picker.cs`：`Item.State`（0 未选 / 1 勾选 / 2 排除）；`Show(..., bool triState = false, string exclusiveKey = null)`。三态行的 checkbox 用 `IsThreeState`，`✓/✕/○` 映射 `true/null/false`；专属键行勾选时清掉其余行，其余行勾选时清掉专属键行，并立即重绘。三态顶栏动作改为"清空/全排除/全选"，沿用搜索命中范围。
6. `src/Ui.xaml`：新增 `TriTick` 样式，基于 `Tick`，给 `{x:Null}` 加 `✕` 与 Muted 前景。
7. `src/Lang/en.json`、`src/Lang/zh-CN.json`：`diff_any` → "所有难度"/"All difficulties"；`scan_range` → "总计扫描"/"Total scan"；新增 `filter_exclude`、`filter_map_tri_n`、`filter_variant_tri_n`。
8. `src/BrowserWindow.cs`：`_mapEx`/`_varEx`；`MatchesMap`/`MatchesVariant` 先排除后包含；`PickMaps`/`PickVariants` 用三态并重建两集合；按钮标签显示 `+勾选/ −排除` 计数；`War.PlanetsFor` 只吃勾选变种。
9. `src/Presets.cs`：`MapExcludes`/`VarExcludes` 字段与 JSON 键 `mapExcludes`/`varExcludes`；`CollectPreset`/`ApplyPreset` 同步。
10. `tests/Verify.cs`：先改红断言再实现——扫描范围与迁移、总数分配与余数优先级、专属难度互斥、三态循环与批量动作、排除集本地过滤与预设往返、源码契约（滑块范围、战线来源、短标签、45 上限）。
11. `README.md`：更新中英文扫描范围与筛选说明。

## 设计规则（同类组件约束）

1. 三态选项在一行内只放一个勾选框，正文宽固定 330px；`✓`/`✕`/`○` 必须视觉可区分，不得只靠颜色。
2. 批量动作只作用于搜索命中的行；未命中的行保持原状态。
3. 筛选按钮短标签 ≤ 4 汉字 / ≤ 16 英文字符，数值以空格追加在标签之后。
4. 任何改变战线数量的操作，扫描总数必须同步夹到新范围并刷新按钮与估算，不允许界面数值和实际扫描目标不一致。
5. 排除语义只在本地行筛选与预设持久化生效，不进入 helper 请求，也不改变扫描目标。

## 验证

- 先跑红断言，再实现；`build.bat` 全绿（含 `--offline` 契约检查）。
- 直接调用 `Live.Choose` 验证：三线总数 7 → 3/2/2；两线总数 5 → 3/2（多余给虫族）；单线全部归该线；45 不被截断。
- 直接调用本地匹配与预设往返验证排除集：同键不得同时勾选与排除；排除优先于包含。
- 在 HD2QD 宿主资源环境下复核弹窗：三态图标可辨、第一排不换行、文字不截断。
