# 2026-12-03 增量大厅扫描结果设计

## 意图

当前扫描先把所有星球的大厅 ID 查完，再统一 `AskData`、读取、筛选、排序，最后一次性把房间送给 UI。用户要改成：**每扫描完一个星球，就把该星球得到的房间立刻合并进列表并显示**，而不是等所有星球结束。

目标是缩短“看到第一批房间”的等待，而不是加快整个扫描的完成。

## 现状证据

- [src/Scanner.cs:49](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/src/Scanner.cs#L49) 逐个星球调用 `steam.Query()`，只收集大厅 ID，按 `seen` 去重，最多 900 个。
- [src/Scanner.cs:65](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/src/Scanner.cs#L65) 所有星球查完后才调用一次 `steam.AskData(ids)`，然后逐个 `steam.Read()`。
- [src/Steam.cs:456](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/src/Steam.cs#L456) `AskData` 对所有 ID 发 `RequestLobbyData`，最多等 1.5 秒；只要前 8 个房间里有 `12`（星球）或 `1`（名称）就提前返回。
- [helper/Program.cs:52](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/helper/Program.cs#L52) 只在最后发一条包含全部 `rooms` 的 JSON 行。
- [src/Helper.cs:109](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/src/Helper.cs#L109) 收到 `rooms` 才认为扫描有最终回答。
- [src/BrowserWindow.cs:1378](file:///C:/Users/madma/Documents/AI%20Workspace/qd-plugins/hd2qd-lobbybrowser/src/BrowserWindow.cs#L1378) `Finish()` 后一次性改写 `_rooms`、`Dress()`、`ShowRows()`、`MeasurePings()`。

实测基线：单个全球查询约 5.5 秒；12 星球约 18.5 秒；默认 15 星球约 21.8 秒；30 星球约 21.1 秒（缓存/命中波动很大）。当前用户在约 20 秒前看不到房间。

## 目标

1. 每完成一个星球的 ID 查询与数据读取，就把该批房间推送到 UI。
2. 列表中房间数、筛选结果、排序、自己所在房间置顶随每批更新。
3. 最终仍保留 Steam 自身的 ping、rich presence、平台信息和错误汇总。
4. 中途失败或 Steam 被 Stop 时，保留已经显示的房间，不清空列表。

## 非目标

- 不提高扫描频率，不改每战线星球数滑块。
- 不改变 Steam 查询次数：仍是一星球一次 `Query`（满 50 时按难度补查）。
- 不改变种族筛选语义：仍只过滤当前行，不影响扫描目标。
- 不改版本号、不发布、不 push。

## 约束

- 插件不能在主进程初始化 Steamworks；所有 Steam 调用仍在 helper 进程。
- `AskData` 是在 helper 进程内对 Steam 客户端发异步 `RequestLobbyData`，回调泵每 20ms 跑一次；增量显示必须把 `AskData + Read` 移入每星球循环。
- 房间数据仍要按当前 filters 过滤：`hideNoSession`、`hideFull`、`sosOnly`、难度等；战线/地图/变种/地区等 UI 本地筛选在管理器侧合并后继续生效。
- `steam.Names()` 的房主名请求仍需要；可每批请求，也可最后统一请求，但不能遗漏。
- 房主平台来自 PlayFab，票据只在 helper 末尾取；用户选择“末尾合并”：最终消息附带 `platforms` map，UI 按 lobby ID 合并，平台列在扫描中可短暂为空。
- `selfLobby` 在每个房间批次里发送，UI 立即更新 `_selfLobby`/`_selfRoom`；“你在这里”和 Join 状态不能等到 final。
- 增量阶段的状态只显示当前房间数（新文案 `found_so_far`）；星球数由进度条显示，final 后才用完整“X 房间 / Y 星球”文案。
- 地图类型和战争变种由管理器侧 `Tables.MapTypes()` / `War.Effects()` 派生，增量批次进入 UI 前也要做。
- UI 的 `ShowRows()` 当前会调用 `SetStatus()` 并停止进度动画；增量刷新必须保留进度状态。
- 批量替换 `ItemsSource` 会丢失选中行；需要按 lobby ID 保留选择。

## 用户可感知的时间成本

| 指标 | 当前 | 真·逐星球增量 | 说明 |
|---|---:|---:|---|
| 第一批房间出现 | 约当前扫描总时长，典型约 20 秒 | 约 1 个 `Query` + 1 次 `AskData` 后，预计 2–4 秒 | 这是本改动的主要收益 |
| 每批之间的间隔 | 无 | 每个星球一次，通常 1–3 秒 | 列表会分多次增长 |
| 完成全部扫描 | 默认 15 星球约 21.8 秒 | 会增加；上界约为额外 `(N-1) × 1.5s` | 15 星球最坏额外约 21 秒，30 星球最坏额外约 43.5 秒 |
| 实际增加幅度 | — | 依赖 `AskData` 是否早退 | 代码最多等 1.5 秒/批；实测通常提前返回，但必须实现后用带时间戳的 helper 输出确认 |
| Steam 显示游戏运行 | 当前约 20 秒 | 可能延长到完整扫描结束 | 因为 helper 必须保持 Steamworks 会话更久，逐批 `AskData` 都在会话内完成 |

结论：**首屏明显更快，总完成时间可能明显增加**。如果实测总耗时增幅超过约 50%，应考虑回退到混合式，而不是继续加星球数。

## 方案比较

| 方案 | 做法 | 取舍 |
|---|---|---|
| A（采用） | 每星球 `Query → AskData → Read → 发 rooms 批次`；UI 逐批合并 | 符合“逐个星球后立即显示”；总耗时可能增加，协议和 UI 状态都要改 |
| B | 先查完所有 ID，再一次 `AskData`，然后把 `Read` 结果分批显示 | 总耗时接近现状；首批仍要等所有 Query，约 10–20 秒，不满足用户要求 |
| C | 只在 UI 做假进度/骨架行 | 不改数据链路但用户看不到真实房间；否决 |

## 设计要点

### 1. helper 协议

- 保留 `ready`、`stage`、`progress`。
- 每星球新增一批房间消息：`{"rooms":[…],"planet":<id>,"selfLobby":"…"}`；该消息表示增量批次，不是最终回答。
- 最终消息改为显式 `{"final":1,"planets":N,"self":…,"steamPings":…,"platforms":{<lobby>:{"platform":…,"host":…}},"error":…}`，不再携带全部房间。
- `src/Helper.cs` 识别增量 `rooms` 和 `final`：增量调用 `Read()` 把房间加入结果并回调新 `rooms` 委托；`final` 才设置 `answered=true`。
- 错误行仍设置 `error`；若已有增量房间，不把它们丢弃。

### 2. Scanner

- 把 `AskData/Read/Match/难度过滤/Names/Dress/Sort` 从循环后移入每个星球的循环内。
- 每星球用 `seen` 去重；批次只含该星球新 ID 对应的房间。
- `result.Rooms` 仍作为 helper 侧的累计列表，便于最终统计与兼容现有 `ScanResult`。
- `steam.Names()` 可以在每批 `matched` 后调用；最终不必重复调用，房主名会随 Steam 回调继续填充。`Platforms.Enrich` 仍在 final 阶段、Steam 关闭后执行，结果作为 `platforms` map 发回。
- 最终 `result.Planets` 仍为扫描目标数。

### 3. 管理器 UI

- `Helper.Scan()` 增加一个 `Action<List<Room>> rooms` 回调；现有 `stage/progress` 不变。
- `Refresh()` 在 `Task.Run` 内收到每批房间时，用 `dispatcher.BeginInvoke` 回到 UI 线程：
  - 补 `MapTypes` / `Variants` / `Dress(lang)`；
  - 按 lobby ID 合并进 `_rooms`，去重；同时按批次的 `selfLobby` 更新 `_selfLobby`/`_selfRoom`；
  - 调 `ShowRows()` 的增量版本，保留进度动画、当前选中行和 Join 状态；
  - 进度按 `progress` 推进，状态文本用 `found_so_far` 显示当前可见房间数，不重复报星球数。
- `Finish()` 处理最终元数据：`_self`、`_steamPings`、`_note`、`_missions` 清理；把 `platforms` map 按 lobby ID 合并到 `_rooms`；最后 `MeasurePings()`。
- 最终错误不清空已有 `_rooms`；只显示错误并结束忙碌状态。
- `SetFoundText()` 在增量阶段显示当前可见行数，但不调用 `StopProgress()`。

### 4. 文本与状态

- 新增增量状态文案 `found_so_far`：`Found {0} lobbies…` / `已找到 {0} 个房间…`；星球数由进度条承担。
- 保留 `stage_scan n/N`、`found X rooms on Y planets`、`found_world_ok` 和错误文案。
- 进度条继续按星球数推进；每批房间显示后状态行更新为“已找到 X 个房间”，不打断进度动画。

### 5. 测试与验收

- `tests/Verify.cs`：断言 helper 协议有增量 `rooms` 和 `final`，`Helper.Scan` 有 rooms 回调，`ShowRows` 有保留进度/选择的参数或等价实现。
- helper 直连测试：对同一 15 星球请求记录每行 stdout 的到达时间，确认第一批 `rooms` 早于 `final`，且总数与最终累计一致。
- UI smoke：打开插件刷新，确认列表在扫描进行中增长、选中行不丢失、最终 ping/平台信息补齐。
- README：更新扫描说明，写明“逐星球显示，首批更快，总耗时可能更长”。

## 决策与风险

- 房主平台在 final 阶段合并：用户选择不把 PlayFab 放进首批路径，避免首屏多等最多约 8 秒；代价是平台列在扫描中短暂为空。
- `selfLobby` 每批发送：否则“你在这里”置顶和 Join 状态会滞后到 final，违背增量显示目标。
- 增量状态只报当前房间数：星球数由进度条承担，避免误用上一轮的 `_scannedPlanets`；final 后恢复完整文案。
- 采用 A 是用户明确要求的语义；B 不能满足“逐个星球后立即显示”。
- 最大风险是总耗时增加和 UI 多次重排；设计通过保留选择、不清空错误、保留进度动画来降低影响。
- 另一个风险是 helper 协议变化导致旧 DLL/helper 组合不兼容；插件与 helper 同版本一起构建和写入，不做向后兼容。

## 交给实现者的开放点

- 具体回调签名和参数顺序由实现计划决定。
- `Names()` 放在每批还是最终统一调用，以实现计划中的实测为准；默认每批调用。
- 如果实测总耗时增幅超过约 50%，需要回到用户处确认是否改混合式。
