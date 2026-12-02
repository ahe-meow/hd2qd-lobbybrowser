# 2026-12-02 大厅搜索器筛选行优化设计

## 意图

第一排控件太挤。把三个种族从常驻 chip 收进筛选菜单，像任务/地图/地区菜单一样显示当前结果数并即时过滤；把四个开关改成 toggle 按钮；刷新改为与加入同色并放到第一排最右；界面语言完全跟随 HD2QD，不再给本窗口单独选项。

## 目标

1. 第一排在常见窗口宽度下不换行。
2. 种族菜单有 3 项，每项右侧显示当前结果中的房间数，勾选后列表立即变化。
3. 公开房、有会话、未满员、SOS 是黄色高亮的 toggle 按钮。
4. 刷新按钮与加入同为 `Primary` 黄色，位于第一排最右。
5. 语言只读 HD2QD 的 `gui.json` / 管理器传入标签，不再有切换按钮、菜单或 `language.txt`。

## 非目标

- 不新增主题色或自定义控件语言。
- 不自动触发扫描，不改其他筛选菜单的行为。
- 不改版本号、不打包、不发布。

## 约束

- 复用 `Picker`、`Theme`、`Words`/`Lang`、`Presets` 现有模式。
- 管理器的 `Chip` 样式 `TargetType="CheckBox"`，不能直接套在 `ToggleButton` 上；在 `Ui.xaml` 增加同外观的 `ToggleChip`（`TargetType="ToggleButton"`），管理器有同名样式时仍优先用管理器的。
- 种族沿用现有术语“战线”；菜单项仍是虫族 / 机器人 / 光能族。
- 用户已确认：种族勾选**只过滤当前列表**，不再影响扫描目标；没有手选星球时扫描固定为一次全球列表查询。

## 方案比较

| 方案 | 做法 | 取舍 |
| --- | --- | --- |
| A（采用） | 种族进 `Picker`，用 `_rooms` 计数，本地 `ShowRows()` 过滤；`Filters.Fronts` 不再写入，`Refresh()` 不再按种族选星球 | 零请求，和任务/地图/地区一致；代价是种族不再缩小扫描范围（用户已选） |
| B | 种族进菜单，勾选后自动 `Refresh()` | 扫描范围与列表同步，但每次勾选都开 Steam 会话并等待 |
| C | 保留三枚 chip，只压缩间距 | 改动最小，但不满足菜单、房间数和即时筛选要求 |

## 效果示意

```
现状
[刷新][星球][难度][任务][地图][变种][地区][预设] | [虫][机][光] | [公开][会话][未满][SOS] [语言]

改后
[星球][战线][难度][任务][地图][变种][地区][预设] | [公开房][有会话][未满员][SOS] ·············· [刷新]
```

战线菜单：

```
按战线筛选          搜索…
────────────────────────────
☑ 虫族                12 个房间
☑ 机器人               8 个房间
☐ 光能族               3 个房间
清空   全选   反选
```

四个 toggle 未选中为描边、选中为黄底深字；刷新与加入同为黄底深字。

## 实现要点

1. `src/BrowserWindow.cs`：新增 `_frontButton` 与 `PickFronts()`；`_fronts` 从 `List<CheckBox>` 改为 `HashSet<string>`，默认三项全选；`Save`/`Restore`/`CollectPreset`/`ApplyPreset` 同步改成集合读写。
2. `ShowRows()` 增加 `MatchesFront`；“全选或清空”都表示不过滤，避免未知战线的房间被误隐藏。
3. `Read()` 不再填充 `filters.Fronts`；`Refresh()` 无手选星球时不再调用 `Live.Pick()`，让 helper 走一次全球查询；星球菜单的实时人数(`Live.Counts()`)保留。
4. 四个开关由 `CheckBox`+`Tick` 改为 `ToggleButton`+`ToggleChip`，仍读 `tick_*` 文案与 `*_on` 提示。
5. 刷新用 `Theme.S("Primary")`，从 `bar` 移到 `top` 的 `Dock.Right`；语言按钮与 `PickLanguage()` 删除。
6. `src/LobbyShell` 删除 `Switch()` 与 `State`/`Save()`/`Restore()` 语言切换链路；`src/Language.cs` 只保留 `Tag`/`Manager`，删除 `Choose`/`Chosen`/`PathOf`/`Folder`。
7. `src/Lang/en.json`、`src/Lang/zh-CN.json`：增加 `filter_front_all`/`filter_front_n`/`front_pick`/`front_count`，删除 `language`/`lang_follow`。
8. `src/Ui.xaml`：新增 `ToggleChip` 样式，外观与 `Chip` 一致。
9. `tests/Verify.cs`：语言测试只验证 `Tag`/`Manager`；补充源码断言，覆盖战线菜单、本地过滤、刷新位置与颜色、toggle 按钮、无语言按钮。
10. `README.md`：更新英文/中文的筛选行、语言与主题说明。

## 验证

- `dotnet test tests/Verify.csproj`（或项目现有的 `build.bat` 测试步骤）通过。
- 启动 standalone 窗口，确认第一排不换行、菜单即时生效、toggle 黄底状态、刷新在右、无语言按钮。
