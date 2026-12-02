# 2026-12-03 上游致谢信息设计

## 意图

项目移植自 HD2LobbyBrowser，README 已有一句致谢，但英文链接指向 ahe-meow 的 fork，中文没有作者署名。用户要求在**项目文档和 UI** 中加入上游相关 credit。

## 权威信息

- 原项目：`QLongYan/HD2LobbyBrowser`，描述“大厅搜索器：不再随机匹配，自己挑房间进！EAC 更新后依然可用”。
- 作者：QLongYan。
- 许可证：MIT，上游 LICENSE 写明 `Copyright (c) 2026 QLongYan`。
- 移植内容：大厅扫描逻辑、大厅键位、名称表/数据。
- 当前仓库 LICENSE 已包含 `Copyright (c) 2026 ahe-meow` 与 `Copyright (c) 2026 QLongYan` 两行，MIT 全文保留；不需要新建 THIRD-PARTY-NOTICES。

## 目标

1. README 英文和中文的致谢统一指向原作者 `QLongYan/HD2LobbyBrowser`，写明作者、MIT、移植来源。
2. UI 底栏加入 `About` / `关于` 按钮，点击显示一张小卡片。
3. 卡片包含：标题、原作者与项目链接、MIT、移植说明；链接可点击打开上游仓库。
4. 不改第一排筛选布局；不挤占状态栏文字。

## 非目标

- 不改版本号、不发布、不 push。
- 不新增第三方许可证文件；LICENSE 已有双版权声明。
- 不改扫描、筛选、加入逻辑。

## 约束

- 底栏当前是 `DockPanel`：状态/进度详情在左，Join 靠右。About 放在 Join 左侧，尺寸小于 Join。
- 沿用主题 tokens：`Ghost` 按钮、`Ground700` 卡片、`Grid` 边线、`Ink`/`Muted` 文字、`Blue` 焦点、`Yellow` hover。
- 文案走 `Words`/`Lang`，中英各一组 key。
- 外部链接只能用固定常量 `https://github.com/QLongYan/HD2LobbyBrowser`，不拼接用户输入。

## 方案比较

| 方案 | 做法 | 取舍 |
| --- | --- | --- |
| A（采用） | 底栏 About 按钮 + Popup 卡片 | 可见且不影响第一排；增加一个小按钮 |
| B | 预设菜单顶部静态条目 | 不占底栏，但 discoverability 较差 |
| C | 标题/工具提示 | 最不显眼，插件标签页下可能看不到 |

## 界面效果

```
底栏
Scanning… / status detail                                  [About] [Join]

点击 About
┌──────────────────────────────────────┐
│ About                                │
│ Adapted from HD2LobbyBrowser by      │
│ QLongYan (MIT).                      │
│ github.com/QLongYan/HD2LobbyBrowser  │
│ Lobby scan, lobby keys and name      │
│ tables come from the upstream project│
└──────────────────────────────────────┘
```

## 实现要点

1. `src/BrowserWindow.cs`：新增 `_aboutButton`，在底栏 `DockPanel` 中置于 `_join` 左侧；实现 `PickAbout()` 打开 `Popup` 卡片。
2. `src/Ui.xaml`：无需新样式，复用 `Ghost`、`Theme.Card`、`Theme.Words`。
3. `src/Lang/en.json`、`src/Lang/zh-CN.json`：新增 `about`、`about_title`、`about_credit`、`about_source`、`about_detail`、`about_open`。
4. `README.md`：英文第 9 行改为指向 `QLongYan/HD2LobbyBrowser` 并写明作者/MIT；中文第 247 行补作者和 MIT 措辞。
5. `tests/Verify.cs`：断言 About 按钮、Popup 卡片、上游 URL、中英文 key、README 致谢链接。

## 验证

- `build.bat` 全绿。
- standalone 窗口实测：底栏 About 可见、点击显示卡片、链接可点击、第一排和底栏不换行。
