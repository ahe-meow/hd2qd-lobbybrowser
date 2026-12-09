# 设计：helper 迁移到 host["run_command"]

日期：2026-12-10　分支：`run-command-migration`　目标版本：1.12.0

## 1. 为什么做

社区列表 Requirement 5（2026-11-30 起）禁止 DLL 内嵌任何 `.exe`/`.dll`，也禁止运行时
`Assembly.Load`。当前 1.11.0 把 `HD2QD.LobbyBrowser.Helper.exe` 内嵌在 DLL 里再写到磁盘执行，
PR #6 的 CI 因此失败（唯一失败项）。

上游为这一场景给出了合规路径：`host["run_command"]`（Quick Deploy 0.27.0+）。它用管理器自己的
程序再起一个无窗口进程，加载本插件并调用 `Run(command, args, output, host)`，stdin/stdout 传数据。
初始化 Steamworks 的仍然是那个短命子进程，主窗口不受 Steam Stop 影响——与今天 helper 的安全模型
完全一致。

上游文档（`docs/plugin-authors.md`，"A process of its own"）对这一点的原文是：

> Some work must not run in the manager's process. A scan that initialises Steamworks as
> Helldivers 2 is one example: Steam's Stop ends **the process that did**, and that must not be
> the manager. From Quick Deploy 0.27.0, `host["run_command"]` runs one of the plugin's own
> commands in a new process.

即 Steam 按"哪个进程初始化了该 App ID 的 Steamworks"结束，而不是按镜像名结束所有同名进程。
这是维护者为这一场景设计的函数本身的前提。但子进程的镜像名从
`HD2QD.LobbyBrowser.Helper.exe` 变成 `HD2 Mod Quick Deploy.exe`，**这是本次迁移唯一不可由文档
替代的验证点**，实现第一步就要真机确认（见 §4 第 3 条）；若实测为按镜像名结束，本方案不成立，
必须回到方案 A。

用户决定（2026-12-10）：选方案 B——插件走 `run_command`，独立版改成“自我重启 + `--scan` 参数”，
helper 工程整体删除。

## 2. 目标 / 非目标

目标

- 插件 DLL 不含任何 `.exe` 资源，不调用 `Assembly.Load`，`Run("scan")` 在 `run_command`
  子进程里完成扫描，协议（JSON lines）与今天逐字节一致。
- 删除 `helper/` 工程；扫描实现只有一份，插件与独立版共用。
- 独立版行为与今天一致（窗口、扫描、结果），仅内部换成自我重启子进程。
- `lobbies` 命令行继续可用。
- 测试、README、PRODUCT 与新架构一致；新增“DLL 无 exe 资源”的检查。

非目标

- 不改变扫描内容、筛选、UI、数据表。
- 不改变 join 机制（仍是 `steam://joinlobby`）。
- 不追求兼容 0.25/0.26：插件最低管理器版本提高到 0.27.0，这是本方案的已知代价。
- 不重写 PlayFab/Steam 逻辑。

## 3. 关键设计

### 3.1 一处扫描命令，两个启动者

新增 `src/ScanCommand.cs`：

```
internal static class ScanCommand
{
    // 纯解析，可离线测试
    internal static bool Read(string json, out Filters filters, out string lang, out string home, out string error);

    // 读 Console.In，逐行写 Console.Out，返回退出码（0 成功，1 出错）
    internal static int Run();
}
```

`Run()` 的输出与今天 `helper/Program.cs` 完全相同：先 `{"ready":1}`，每颗星球一行
`{"rooms":[…],"planet":N,"selfLobby":"…"}`，`stage`/`progress` 行，最后 `{"final":1,…,"skipped":N}`。
`error` 行语义不变。

启动者一：插件。`Plugin.Run("scan", …)` 直接调用 `ScanCommand.Run()`。
启动者二：独立版。`standalone/Program.cs` 的 `Main` 第一行检查 `args[0] == "--scan"`，
是则直接 `return ScanCommand.Run()`，不创建 WPF `Application`。

### 3.2 Helper.cs 变成纯传输层

`Helper.Scan(home, filters, lang, stage, progress, rooms)` 保留签名，内部改为：

- 启动器由外部注入：`internal static Func<string, Process> Launch`，在 `Plugin.Open` 里按
  `host` 设置一次（重复 Open 时重设；独立版在 `Program.Main` 里设置）。
  - 插件窗口：`Launch = request => run("HD2QD.LobbyBrowser.dll", "scan", new string[0], request)`。
  - 独立版：`Launch = request => Process.Start(self, "--scan", redirect stdin/stdout)`。
- **stdin 归属不同，这是两条路径唯一的传输差异**：
  - 插件路径：按契约，管理器把 `run_command` 的第 4 个参数写入子进程 stdin 并关闭。
    **插件不得再写 stdin**；返回的 `Process.StandardInput` 已经关闭。
  - 独立版路径：没有管理器代劳，`SelfScan` 自己写 request 并关闭 stdin。
  - 因此 `Launch` 的语义是"给定 request，返回一个已经收到 request 的进程"，两条实现各自负责。
- **stderr 已重定向**：契约写明 "Both are UTF-8, and the `Process` reads them as UTF-8"，
  stdout 与 stderr 都可读。现有 `BeginErrorReadLine()` 保留，但包一层 try/catch：
  若某个管理器版本未重定向，退化为不收集 stderr，而不是让扫描失败。
- 删除 `Ensure()`、`Folder()`、内嵌资源读取、`Process.Start(exe)`。
- stdout 逐行解析、空闲超时看门狗、`started` 回调、`_closed` 终止——全部不变。
- `host` 无 `run_command` 时（Quick Deploy < 0.27.0）：`Plugin.Open` 照常打开窗口（截图与
  离线检查因此不受影响），`Helper.Launch` 保持 null，`Refresh` 在状态栏提示
  `Words.Get(lang,"needs_027")` 并且不发扫描请求。**不在 `Open` 里拒绝打开**——拒绝会让
  Verify 的 `--window/--progress` 截图和所有离屏检查失效，也会让独立版打不开窗口（它自建
  host，没有 `run_command`）。
- **守卫只看 `Helper.Launch == null`，不看 host 里有没有这个键**；`Helper.Launch` 在
  `Plugin.Open` 之前设置：独立版在 `Program.Main` 里先设 `Helper.Launch = SelfScan`，再调
  `Plugin.Open`。
- **每一行输出后 `Console.Out.Flush()`**：管理器边跑边读 stdout（契约原文："one that fills
  the pipe and is not read waits"），今天 `helper/Program.cs` 每行都 flush；迁移必须保留，
  否则所有批次会等到进程退出才出现，增量列表失效。Verify 增加一条对 `ScanCommand.cs`
  含逐行 flush 的检查。

`BrowserWindow` 不需要改签名：`Launch` 是 `Helper` 上的静态委托，`Plugin.Open` 在创建
`BrowserWindow` 之前设置好；`Run("scan")` 子进程直接走 `ScanCommand.Run()`，不经过 `Helper`。

### 3.3 独立版自我重启

`standalone/Program.cs`：

```
Main(args):
  if (args.Length > 0 && args[0] == "--scan") return ScanCommand.Run();
  ... 原窗口逻辑 ...
  Helper.Launch = request => SelfScan(request);
```

`SelfScan`：`Process.Start(Environment.GetCommandLineArgs()[0], "--scan")`，
`UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput/Output/Error=true`，
写 request、关 stdin，返回 Process。父进程继续用现有解析循环。

风险点（实现第一步就验证）：WinExe 子进程的 `Console.In/Out` 在重定向下可读写；
`Console.OutputEncoding = UTF8` 在无控制台时可能抛异常（今天 helper 用 try/catch 包住，保留同样写法）。

### 3.4 工程与文件

| 文件 | 改动 |
|---|---|
| `src/ScanCommand.cs` | 新增，扫描命令（从 helper/Program.cs 迁移） |
| `helper/Program.cs`、`helper/HD2QD.LobbyBrowser.Helper.csproj` | 删除 |
| `src/Helper.cs` | 去掉释放/启动，改为 `Launch` 注入；保留协议解析 |
| `src/Plugin.cs` | `Run` 增加 `scan` 分支；`Open` 把 `host["run_command"]` 存进 `Helper.Launch`；`lobbies` 改为经 `run_command` 启动 scan 子进程，缺失时打印提示并返回 1 |
| `src/BrowserWindow.cs` | 不改构造签名；`Refresh` 在 `Helper.Launch == null` 时状态栏提示并返回 |
| `src/HD2QD.LobbyBrowser.csproj` | 删 helper ProjectReference 与内嵌资源；加 `Steam.cs`、`Scanner.cs`、`Platforms.cs`、`ScanCommand.cs` |
| `standalone/*.csproj` | 删 helper 引用；加 `Steam.cs`、`Scanner.cs`、`Platforms.cs`、`ScanCommand.cs` |
| `src/Lang/en.json`、`src/Lang/zh-CN.json` | 新增 `needs_027` 键；`detail_steam` 里 "one-shot helper" 的说法改为子进程 |
| `.github/workflows/release.yml` | 删“内嵌 helper 所以不能 -o”的注释与相关假设 |
| `build.bat` | 不变（不再构建 helper） |

### 3.5 旧 helper 清理

1.11.0 用户目录里留有 `HD2QD.LobbyBrowser.Helper.1.11.0.exe`。清理放在**扫描任务里**
（`Refresh` 的 `Task.Run` 开头），不在 `Open` 里做：规则禁止阻塞窗口线程，枚举+删除磁盘文件
属于阻塞操作。best-effort 删除 `Files.Folder(home)` 下所有 `HD2QD.LobbyBrowser.Helper.*.exe`，
失败忽略。

## 4. 测试

**真机门禁（发布前必须由用户在 0.27.0+ 管理器上执行；不阻塞代码编写，但阻塞发布）**：

0. 用任意 0.27.0 插件跑一次 `run_command` 扫描，确认：
   (a) 管理器能起第二个实例且不触发单实例拒绝；
   (a2) 中途 `Kill()` 子进程后，管理器还能再次启动（`TerminateProcess` 可能留下 abandoned
   mutex，下一次 `WaitOne` 抛 `AbandonedMutexException`）；
   (b) 扫描中按 Steam 的 Stop 只结束子进程、管理器存活；
   (c) 命令行 `hd2qd.exe` 的 `host` 也带 `run_command`（`lobbies` 依赖它）。
   任何一项不成立：不发布 1.12.0，退回方案 A 并回报。

离线（`Verify --offline`，实现期即可跑）：

- 新增：DLL 的 manifest resources 中没有任何 `*.exe`，**且没有任何资源字节含 PE 头（`MZ`）**——
  与社区检查器的实质一致（它还会解压 zlib/gzip/zip/lzma 后找 `MZ`）。这是新版本通过
  Requirement 5 的离线证据。
- 新增：DLL 里没有 `Assembly.Load` 引用。
- 新增：`ScanCommand.Read` 纯函数——合法请求解出 filters/lang/home；坏 JSON 返回错误。
- 新增：`ScanCommand.cs` 每行输出后有 `Flush()`。
- 改造：现有“steam pings travel”检查不再 `Assembly.LoadFrom(helper.exe)`，改为直接反射插件
  DLL 内的 `Steam`；内嵌资源读取改为反射或读源码文本，**不再 `GetManifestResourceStream`**
  （该资源已删除，旧代码会空引用）。
- 改造：`CheckIncrementalScanProtocol` 改读 `src/ScanCommand.cs`（`helper/Program.cs` 已删除）。
- 改造：`ProbeHelper`（`--helper`）改名为 `--scan`，经 `ScanCommand.Run()` 走一遍完整协议，
  用 `Console.SetIn/SetOut` 重定向到内存；不留死代码。
- 改造：`Verify --window/--progress` 的 host 不依赖 `run_command`（守卫已改为看
  `Helper.Launch`），截图与离屏检查照常工作。
- 保留：其余 100+ 项检查不变。

真机（需要 0.27.0 管理器 + Steam + 游戏，发布前执行）：
1. 管理器打开插件 → Refresh → 结果逐颗星球增量出现。
2. 扫描中途关闭标签 → 子进程结束（任务管理器无残留 `HD2 Mod Quick Deploy.exe`）。
3. 扫描中按 Steam 的 Stop → 只结束子进程，管理器与窗口存活。
4. `lobbies` 命令行输出正常。
5. 独立版：窗口扫描正常；`--scan` 子进程在任务管理器可见、退出后消失。
6. 0.26 管理器：打开插件显示“需要 0.27.0”而非崩溃。

## 5. 兼容与发布

- 版本 1.12.0（API 仍为 2；最低管理器 0.27.0）。
- **`community.json` 的 summary 要改**：社区列表没有最低版本字段，玩家唯一看得到的文字是
  `summary`，而它现在写的是 "Quick Deploy 0.25.0 and later"。新版本必须把 summary 里的
  0.25.0 改成 0.27.0（400 字符以内），否则玩家无从得知。PR 正文也写明。
- 管理器版本现状（2026-12-10 核对 `pat-pat-patrick/hd2-mod-cli`）：所有发布均为
  developer build，`v0.27.0-dev`（2026-11-30）、`v0.28.0-dev`、`v0.29.0-dev`（2026-12-08）
  依次更新，`run_command` 自 0.27.0 起可用。仍在使用 0.25/0.26 构建的用户装上 1.12.0 会看到
  版本提示，这是本方案接受的代价。
- 发布后开新 PR 更新 `community.json`（追加 1.12.0），关闭 #6，正文写明：
  已按 Requirement 5 迁移到 `run_command`，不再内嵌程序；最低版本 0.27.0；
  原 #6 的豁免请求撤回。
- README/PRODUCT：删除内嵌 helper 的说明，改为“扫描在 `run_command` 子进程中进行”，
  最低版本 0.27.0，独立版自我重启。

## 6. 风险

方案 A 的含义（本文件多处引用）：保持 1.11.0 的架构不变——插件继续内嵌 helper，社区 PR 走
bounded waiver 请求，独立版不动；本次分支整体放弃，仅保留“DLL 无 exe 资源”检查的想法留待将来。

| 风险 | 处理 |
|---|---|
| 管理器 exe 第二实例被单实例检查拒绝 | 实现第一步真机验证（门禁 0a）；若拒绝，退回方案 A，并把结论告诉用户 |
| Steam Stop 若按镜像名结束（与文档相反） | 门禁 0b；若按镜像名结束，方案 B 不成立，退回方案 A |
| `hd2qd.exe` 的 host 无 `run_command` | 门禁 0c；若缺失，`lobbies` 保留旧的内嵌路径或降级为提示，并在 PR 说明 |
| WinExe 子进程 stdout 重定向异常 | 独立版先做最小 spike 验证，再接入 |
| `run_command` 子进程的 host 是否含 `run_command`（`lobbies` 的孙进程） | `lobbies` 检测缺失则打印提示并返回 1 |
| 子进程启动比小 exe 慢 | 可接受（几百毫秒），进度条已有 steam 阶段 |
| 0.25/0.26 用户 | 已知代价，文档与 PR 明示 |

## 7. 已定的实现选择

- 传输抽象用静态 `Func<string, Process> Helper.Launch`，而不是接口/类层次（一处使用，YAGNI）。
- 扫描命令与协议解析放在 `ScanCommand`，`Helper` 只做传输，便于测试。
- `Run("scan")` 不进 `Commands`，只给 `run_command` 用；`lobbies` 保留在 `Commands`。
- 不保留内嵌 helper 的兼容分支（`#if` 也不留）：两条路径都会内嵌，等于没迁移。

## 8. 留给实现者的决定

- `SelfScan` 用 `Environment.ProcessPath`（.NET 5+）还是 `Assembly.GetEntryAssembly().Location`；
  net48 用后者，或 `GetCommandLineArgs()[0]` 的绝对化。
- `Helper.Launch` 为空时的兜底错误文案细节。
- 测试里 `ScanCommand.Read` 的用例数量与命名。
