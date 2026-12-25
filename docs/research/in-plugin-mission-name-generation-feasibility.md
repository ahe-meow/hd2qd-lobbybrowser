# 把「本地游戏提取 + HD2Runtime 对照」搬进插件的可行性

**VERDICT: 技术上部分可行，但产品线不能照搬。** 可搬进 DLL 的只有「按已知文本 ID 从已安装游戏文件读取本地化字符串」这一半——它是纯二进制格式解析（Stingray 归档 / DSAA / DSAR / LZ4 / MurmurHash64A），可以完全用托管代码在**同一个 net48 DLL 内**实现，不额外引用程序集、不携带 exe/dll。另一半「任务 hash → 文本 ID」来自 SkyeShade/HD2Runtime 对 game.dll 原生任务表的**离线逆向成果**，pin 在 build `F5FEE03DCFDB`；现有流水线**不能**在玩家机器上从新版本游戏里重新生成这个映射。因此"用户自己重新生成名字"实际只能得到**已知 hash 的新语言文本**，不能发现新 mission hash；后者需要另做 game.dll 原生表逆向（路径 D）。把 filediver.exe 作为外部进程按需调用在技术上最容易，但会破坏 "single file, nothing beside it" 的产品承诺，且要求用户自行安装并信任一个 40.5 MB 的第三方 Go 二进制。

**日期：** 2026-12-13 (UTC+08:00)
**范围：** 只读调研。未改动产品代码、测试或已有文档；只新增本报告。本机实地测量了 DLL、内嵌资源、游戏目录、filediver 提取过程，并逐条追到 GitHub 一手源码。
**标注：** 【实证】= 本机实际测量/执行；【一手】= 一手源码/许可/官方公告；【推断】= 基于证据的估算，未实跑。字节数凡未注明 "ESTIMATED" 者为 MEASURED。

---

## 1. 现有流水线到底做了什么

### 1.1 步骤、输入、输出

| 步骤 | 输入 | 工具 | 输出 | 网络 | 来源 |
|---|---|---|---|---|---|
| 0 取工具/数据 | GitHub release + 仓库 | 人工下载 | `filediver.exe`【实证】40,518,656 B; `missions.lua`【实证】107,754 B | **需要**（仅取工具/静态数据） | `docs/research/mission-name-filediver-feasibility.md:43-44,106,240-255` |
| 1 提取本地化字符串 | 已安装游戏根目录 (`...\Helldivers 2`)，`data` 下【实证】742 个文件 / 26 GB | filediver CLI（Go 二进制，`go run ./cmd/filediver-cli` 同源） | `localization\strings_missions_{us,cn,tc,...}.strings.json`，15 种语言；本次新提取 us 226,884 B / cn 213,671 B / tc 203,156 B，15 个文件共 3,510,850 B | 否 | [filediver README](https://github.com/xypwn/filediver/blob/master/README.md), `docs/research/mission-name-filediver-feasibility.md:48-57,101-109` |
| 2 解析 HD2Runtime 映射 | `domains/missions.lua` | `tools/build-mission-names.js:47-56` 的正则 | 162 条 `<faction>/<8-hex>` → `{nameId:u32, name, source}`；其中 127 条 `nameSource=game_text` | 否（文件已在本地） | [missions.lua](https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua), `tools/build-mission-names.js:47-56` |
| 3 join + diff | 步骤 1 的 `Items[].Key`（u32）+ 步骤 2 的 `nameText.name`（u32）+ 现有两张表 | `tools/build-mission-names.js:89-189` | `docs/research/mission-name-filediver-diff.md`，【实证】134 键、0 变更；保留 7 个 legacy hash 与 1 条人工条目 | 否 | `docs/research/mission-name-filediver-diff.md:1-32` |
| 4 回写 | diff 经人工审核后 `--apply` | `build-mission-names.js:75-87,191-197` | `src/Data/mission_names.json`【实证】4,940 B / `mission_names_en.json`【实证】5,203 B | 否 | `tools/build-mission-names.js:22-23,191-197` |

`build.bat` 只负责构建与 `Verify.exe --offline` 检查（`build.bat:10-16`），**不运行**任务名流水线；流水线是离线人工步骤。

### 1.2 哪些步骤"严格需要"什么

- **需要 filediver 吗？** 当前脚本需要 filediver *产出的 JSON*（`--strings` 目录，`build-mission-names.js:59-64,95-97`），但**没有任何一步在算法上需要那个 Go 二进制**。filediver 做的事拆开看是：
  1. `OpenDataDir` 打开 `data` 目录（`stingray/dir.go`）；本机没有裸 `9ba626afa44a3aa3` 文件，走 **slim/prod_slim 路径**，读 `bundles.nxa` 的 DSAA 与 30 个 `bundles.*.nxa` 的 DSAR（`stingray/slim_edition.go:openDataDirSlim`；【实证】`find` 见 30 个 NXA、无裸 boot archive）。
  2. 按 `FileID{Name=Sum("localization/strings_missions_cn"), Type=Sum("strings")}` 找文件，读取并按需 **LZ4 block 解压** DSAR chunk（`stingray/slim_edition.go:ReadDSARChunkData`）。
  3. 解析 strings 资源：`Magic/Version/Count/Language` + `Count` 个 u32 ID + `Count` 个 u32 offset + NUL 结尾 UTF-8（`stingray/strings/strings.go:Load`）。
  4. 输出 `{Key:u32, Value:string}` 数组 JSON（`extractor/strings/extractor.go:ExtractStringsJSON`）。
  这四步都是纯字节操作，没有密钥、没有驱动、没有游戏进程交互。
- **"必须带 cracked.txt 吗？" 不必须。** filediver 的 `-i "*strings_missions*"` 依赖 `hashes/cracked.txt`【实证】3,830,080 B 来把 hash 翻成名字；但目标资源名是**已知字面量**，可直接算：`Sum("localization/strings_missions_cn") = 0x346135ae487b3cc5`、`Sum("strings") = 0x0d972bab10b40fd3`【实证，用 [hash.go](https://github.com/xypwn/filediver/blob/master/stingray/hash.go) 的 MurmurHash64A seed 0 重算，与 filediver 输出文件名 `0x346135ae487b3cc5.0x0d972bab10b40fd3` 完全一致】。所以一个专用解析器**不需要**携带 3.8 MB 的全局名称表。
- **需要 HD2Runtime 吗？** 需要它的**研究结果**，不是它的运行时。`domains/missions.lua` 是生成物，头部写明 `build=F5FEE03DCFDB`、`gameDllSha256=2E2C3B7C...74727424`、`layout` 的偏移/RVA/guards；生成器 `scripts/generate_missions.py` 读的是私有 `research/mission-timers-F5FEE03DCFDB.json`，外人无法再生。
- **需要网络吗？** 提取与 join 都**离线**；只在下载 filediver / 拉取 HD2Runtime 静态文件时联网。没有任何官方 API 发布 mission-hash → 名称表（`docs/research/mission-name-sources.md:3-16,121-128`；`docs/research/upstream-unknown-mission-naming.md:129-146`）。

---

## 2. net48 单 DLL 内逐步可行性

### 2.1 `Verify.cs` 四个守卫的确切语义

| 守卫 | 实际检查（`tests/Verify.cs`） | 对"搬进来"的判定 |
|---|---|---|
| `carries no exe or dll, and no PE header` (:2026-2053) | 资源白名单只允许 `Ui.xaml`、`app.ico`、`Lang.*.json`、`Data.*.json`；**逐个读完全部资源字节**查开头 `M Z`；扩展名 `.exe`/`.dll` 也算 | 内嵌 `filediver.exe` → **失败**（扩展名 + MZ + 白名单三重）；内嵌 `missions.lua` 用逻辑名 `Data.missions.lua` → **失败**（白名单只认 `.json`）。把映射做成 `Data.mission_text_ids.json` → **通过**。 |
| `nothing is loaded from a program at run time` (:2059-2062) | 对 `src/*.cs` 与 `standalone/*.cs` 做**源码文本**扫描，只要出现 `Assembly.Load`（同时命中 `LoadFrom`/`LoadFile`）就失败 | 用 `Assembly.Load*` 动态加载托管解析器 → **失败**；静态编进同一程序集、或 `Process.Start` 外部 exe → 此守卫**不拦**。 |
| `references the framework only` (:2064-2066) | `asm.GetReferencedAssemblies()` 必须全在 `Framework` 数组里（:28-33：`mscorlib, System, System.Core, System.Runtime, System.Web.Extensions, PresentationCore, PresentationFramework, WindowsBase, System.Xaml, System.Xml, System.Drawing, System.Data, System.Configuration, System.Net.Http, System.Web`） | 加 NuGet LZ4/Newtonsoft 之类会引入新引用 → **失败**。必须把所需算法源码直接编进本 DLL。 |
| `no other file needed beside it` (:2067-2069) | `Directory.GetFiles(dll目录, "*.dll")` 中除本 DLL 外必须为空；**不检查 `.exe`** | 旁边放 `filediver.exe` 不会被这一行抓到，但与 `README.md:188-191,264-266` 的"one file, nothing beside them"和"DLL 不内嵌任何程序，也不向磁盘写任何程序"（`README.md:216`）直接冲突。 |

另外 `src/HD2QD.LobbyBrowser.csproj:14-16` 是 net48 + WPF；`:61-71` 定义内嵌资源；`:30-32` 只有 `Microsoft.NETFramework.ReferenceAssemblies`（`PrivateAssets=all`，不进引用表）。宿主契约见 [plugin-authors.md](https://github.com/ahe-meow/hd2qd-plugins/blob/main/docs/plugin-authors.md)：插件以管理员权限运行、"Read and write only what the plugin needs"，且 `host["data"]` 直接给游戏 `data` 路径（无需猜 Steam 注册表）。

### 2.2 三条实现路线的技术判定

1. **托管重写（可行，推荐用于"如果用户坚持要"的情形）**：DSAA 头/条目表、DSAR chunk 表、LZ4 block 解压、Stingray archive header/type/file 表、strings 表、MurmurHash64A——全部是 `BinaryReader`/`Span` 级代码，无原生依赖。一手源码规模：`slim_edition.go` 593 行、`archive.go` 245 行、`strings/strings.go` 158 行、`hash.go` 193 行。做一个**只取 `strings_missions_*`** 的专用读取器可以大幅裁剪（不必构建全量 `FileID → FileInfo` 索引），【推断】约 500–800 行 C#。BSD-3-Clause 允许改写与再分发，但要在源码/文档保留版权声明与免责声明（[LICENSE](https://github.com/xypwn/filediver/blob/master/LICENSE) 条款 1）。
2. **Vendored Go 源码**：Go 不能直接编进 net48；必须翻译或做成 cgo/可执行文件，后者回到外部 exe 问题。**不推荐**。
3. **外部 filediver.exe 按需调用**：`host["run_command"]` 的签名是 `Func<string,string,string[],string,Process>`，且 `src/Plugin.cs:36-38,55-61` 把它固定用于 `"HD2QD.LobbyBrowser.dll" / "scan"`——即**重启管理器自己的程序执行插件命令**，不是"运行任意 exe"。要跑 filediver 只能在插件命令里 `Process.Start` 一个用户自装的二进制。四个守卫未必报错，但：用户必须自己下载/信任 40.5 MB 第三方工具；杀软/EAC 误报面扩大；离线用户直接不可用；与 README 冲突。

---

## 3. HD2Runtime 映射：静态表还是需要运行时查 game.dll？

**结论：静态表。** 现在用的是发布好的生成物（`domains/missions.lua` / `sdk/MissionCapabilities.json`），不是运行时 API。`hd2.text.game(id)` 确实会在游戏进程内读当前语言的文本（`docs/game-text.md`），但那是 HD2Runtime 作为**游戏内 mod** 的能力；插件的构建流水线只解析 Lua 文本（`build-mission-names.js:47-56`），从不接触 game.dll。

- 【实证】本机解析本地 `missions.lua`：162 条记录、127 条 `nameSource=game_text`、162 个唯一 hash；与插件 134 个键重合 **126** 个；另有 7 个 legacy hash 完全不在 HD2Runtime 中（`docs/research/mission-name-filediver-feasibility.md:146-153`）。
- 【实证】映射 pin 在 build `F5FEE03DCFDB` / `gameDllSha256=2E2C3B7C...`；`MissionCapabilities.json` 中 35 条 `unresolved`。新补丁后这些文本 ID 可能变，`docs/game-text.md` 自己写明 "A game update can change text ids... until the catalogues are regenerated"。**所以表是静态可嵌入的，但不是永久正确的。**

### 表大小（全部为本机从真实 `missions.lua` 生成/测量）

| 形态 | 字节 | 说明 |
|---|---:|---|
| 原始 `domains/missions.lua` | 107,754 | 【实证】含 guards/RVA/layout 等插件不需要的字段 |
| 原始 `sdk/MissionCapabilities.json` | 189,644 | 【实证】curl 实测 |
| 紧凑 JSON：`{hash: textId}`，127 条 game_text | 2,770 | 【实证，hypothetical】按现有正则生成后 `Buffer.byteLength` |
| 同上，只保留与插件重合的 126 条 | 2,748 | 【实证，hypothetical】 |
| JSON 带英文 name：`{hash:[id,name]}` | 6,189 | 【实证，hypothetical】 |
| 纯二进制 hash(4)+id(4) | 1,016 | 【实证，hypothetical】127×8 |
| 二进制 + 1 字节 game_text 标记 | 1,143 | 【实证，hypothetical】 |

→ **内嵌 ~2.8–6.2 KB 即可**，用 `Data.mission_text_ids.json` 逻辑名可通过白名单；直接内嵌 108 KB 的 `.lua` **不能**通过白名单。

---

## 4. 运行时资源开销

### 4.1 MEASURED：本机实跑 filediver CLI（只读提取到 `%TEMP%`）

```
filediver.exe --gamedir "C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2" \
              -i "*strings_missions*" -T strings -o <temp>
```

| 指标 | 实测值 |
|---|---:|
| wall time | **14.86 s** |
| peak working set | **595,537,920 B ≈ 568 MiB** |
| disk read (`Win32_Process.ReadTransferCount`) | **209,105,129 B ≈ 199 MiB** |
| disk write counter | 0 B（写都留在缓存；输出文件另计） |
| 输出 | 15 个 `.strings.json`，共 **3,510,850 B**；us/cn/tc 三份见 §1.1 |
| exit code | 0 |

峰值内存来自 `openDataDirSlim` 为**全部归档**建立 `FileID → FileInfo` 索引并反复把 DSAR chunk 拼进 `bytes.Buffer`（`stingray/slim_edition.go`），不是因为读了 26 GB 游戏文件。

### 4.2 ESTIMATED：专用托管解析器（只取 2–3 种语言）

- CPU：LZ4 block 解压 + 解析约 200 KB 字符串表；【推断】**1–3 s**（现代 CPU 单核，非游戏运行时的空闲窗口）。
- peak working set：【推断】**50–150 MB**，若只解析 `bundles.nxa` 的 DSAA + 目标 DSAR chunk 而不建全量索引，可远低于 filediver 的 568 MiB。
- disk I/O：【推断】**<20 MB** 顺序/随机读（DSAA + 若干 chunk），输出 ~0.7 MB（3 语言）；最坏仍受 30 个 NXA 的索引元数据牵制。
- **可按需运行**：`MissionNames.Load(home)` 在扫描子进程启动时读玩家自定义表（`src/ScanCommand.cs:63`）；重生成应在 UI 上做成独立按钮/命令，走与 `scan` 同样的子进程模式，只在用户点击且确认后跑一次，写 `mission_names_generated.json` 到 `home/lobbybrowser`。绝不能放进每次 Refresh / 每次扫描的路径（`README.md:229-250` 的联网/读写清单要同步更新）。

---

## 5. 架构方案排名

| # | 方案 | 可行性 | DLL 增量 | 主要风险 |
|---|---|---|---:|---|
| 1 | **维持构建期生成**（现状 `tools/build-mission-names.js`） | 最高，已端到端验证 | **0** | 用户不能用自己的新游戏版本刷新；需维护者重跑。许可/EAC/联网风险为零。 |
| 2 | **内嵌静态映射 + 进程内托管解析游戏文件，按需触发** | 中高；算法均为纯字节解析，可静态编入同一 DLL | 【推断】**+25–60 KB IL/metadata** + **2.8–6.2 KB** 数据 → DLL ~335–370 KB | 开发量最大；游戏更新后纹理/文本 ID 漂移；必须显式 consent；读游戏目录要更新 README 的"Reads"清单。BSD-3 保留声明；HD2Runtime 必须显示署名（见下）。离线完全可用。 |
| 3 | **按需外部 filediver.exe（`Process.Start`）** | 技术上最省事，产品上最差 | 【推断】**+2–5 KB** 仅启动器 | 用户自装 40.5 MB Go 二进制、杀软/EAC 误报、离线不可用、破坏 "single file, nothing beside it"；`run_command` 不能直接跑任意 exe（`src/Plugin.cs:36-38`）。BSD-3 对二进制再分发有署名义务。 |
| 4 | **运行时从官方/社区源下载映射** | 最低 | 【推断】**+5–15 KB** | **没有**官方 mission-name 端点（`docs/research/mission-name-sources.md:121-128`）；HD2Runtime 是自定义许可且 `research` 子模块私有，不能当作稳定 API；增加联网、缓存、429/离线降级；仍解决不了新 hash。 |

### 许可 / 合规要点

- **HD2Runtime 自定义许可**（[LICENSE](https://github.com/SkyeShade/HD2Runtime/blob/master/LICENSE) 全文已核对）：复制其 Findings 必须在用户可见处给出明确署名，形如 `Uses research from HD2Runtime by SkyeShade / https://github.com/SkyeShade/HD2Runtime`；**不得整体或大量再分发其仓库**。现状 README 已署名（`README.md:13-16,289-292`），把 2.8 KB 派生表嵌进 DLL 属于"复制 Findings"，保留署名即可；把 108 KB `missions.lua` 原文整份塞进 DLL 风险高得多。
- **filediver BSD-3-Clause**（[LICENSE](https://github.com/xypwn/filediver/blob/master/LICENSE) 条款 1–3）：源码改写需保留版权声明/条件/免责声明；二进制分发要在文档里复现同样文字；不得用作者名背书。
- **游戏字符串本身**是 Arrowhead 的游戏资产；建议只分发**小的派生 hash→名称表**，不要随插件批量分发 15 语言全表（`docs/research/mission-name-filediver-feasibility.md:194`）。
- **EAC / 反作弊**：官方 2026-10-20 公告 [Changing anti-cheat in HELLDIVERS 2](https://store.steampowered.com/news/app/553850/view/713415392836453548) 明确从 GameGuard 切到 EAC，并称"mods are part of the DNA of PC gaming"、欣赏 cosmetic/non-gameplay mods，但反对"software manipulation to tamper with our game"；FAQ 说 "Using mods is done at your own discretion, and so we cannot determine what's safe vs. unsafe."。本方案**只读静态游戏数据、不改文件、不碰游戏进程/内存**（与当前 README 的承诺一致，`README.md:234,436`），因此【推断】属于低风险侧；但官方不背书 mod，且 EAC 是移动目标，必须在 UI 上让用户主动确认。
- **游戏更新漂移**：HD2Runtime pin 在旧 build；本机 `bin` 下 `helldivers2.exe`/`runtime.dll` 时间戳为 2026-12-09/10【实证】，与 pin 的 build 不一定一致。每次重生成都要记录游戏 build/`data` 文件时间戳与所用映射 SHA-256，并在文本 ID 命中率下降时提示用户，不能静默替换显示名（`docs/research/mission-name-filediver-diff.md:8` 记录了映射 SHA-256）。
- **离线行为**：方案 2 完全离线；方案 3/4 离线退化到现有内置表 + 主目标推断 + `mission_names_custom.json`（`docs/research/upstream-unknown-mission-naming.md:41-71`）。
- **用户同意**：必须显式 opt-in（按钮 + 一句话说明"读取已安装游戏的 data 目录、不修改任何游戏文件"），不能随插件启动自动跑；这与插件契约 "Read and write only what the plugin needs" 一致。

---

## 6. 数字汇总

| 项 | 值 | 标注 |
|---|---:|---|
| 当前 DLL | **309,760 B** (302.5 KiB) | MEASURED `src/bin/Release/net48/HD2QD.LobbyBrowser.dll` |
| 当前独立 EXE | 352,256 B | MEASURED `release/HD2QD.LobbyBrowser.exe` |
| 当前内嵌资源合计 | **131,229 B** | MEASURED：Data JSON 53,116 + Lang JSON 20,931 + `Ui.xaml` 20,153 + `app.ico` 37,029 |
| 两张任务名表 | 4,940 + 5,203 B | MEASURED |
| 新增映射（推荐 JSON） | 2,770–6,189 B | MEASURED（由真实 `missions.lua` 生成） |
| 新增 IL（托管解析器） | **25–60 KB** | ESTIMATED；DLL → ~335–370 KB（+8–20%） |
| 新增 IL（外部 exe 启动器） | 2–5 KB | ESTIMATED |
| filediver CLI 二进制 | 40,518,656 B (38.6 MiB) | MEASURED |
| cracked.txt（可避免携带） | 3,830,080 B | MEASURED（curl） |
| 游戏 `data` 目录 | 742 文件 / 26 GB / 30 个 NXA；无裸 boot archive | MEASURED |
| filediver 全量提取 | 14.86 s / 595,537,920 B peak WS / 209,105,129 B read / 3.51 MB 输出 | MEASURED |
| 专用托管解析器 | 1–3 s / 50–150 MB WS / <20 MB read | ESTIMATED |

---

## 7. 来源

**一手（GitHub / 官方文档）**
- HD2Runtime LICENSE：<https://github.com/SkyeShade/HD2Runtime/blob/master/LICENSE>
- HD2Runtime `domains/missions.lua`：<https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua>
- HD2Runtime `scripts/hd2_text.py`：<https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/hd2_text.py>
- HD2Runtime `scripts/generate_missions.py`：<https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/generate_missions.py>
- HD2Runtime `docs/game-text.md`：<https://github.com/SkyeShade/HD2Runtime/blob/master/docs/game-text.md>
- HD2Runtime `sdk/MissionCapabilities.json`：<https://github.com/SkyeShade/HD2Runtime/blob/master/sdk/MissionCapabilities.json>
- filediver LICENSE / README：<https://github.com/xypwn/filediver/blob/master/LICENSE>、<https://github.com/xypwn/filediver/blob/master/README.md>
- filediver `extractor/strings/extractor.go`、`extractor/context.go`、`stingray/hash.go`、`stingray/strings/strings.go`、`stingray/archive.go`、`stingray/fat_edition.go`、`stingray/slim_edition.go`、`hashes/cracked.txt`（均在 `https://github.com/xypwn/filediver/blob/master/<path>`）
- HD2QD 插件契约：<https://github.com/ahe-meow/hd2qd-plugins/blob/main/docs/plugin-authors.md>
- Arrowhead 官方反作弊公告：<https://store.steampowered.com/news/app/553850/view/713415392836453548>

**本地一手 / 实证**
- `src/HD2QD.LobbyBrowser.csproj:14-16,30-32,61-71`
- `tests/Verify.cs:28-33,2026-2069`
- `README.md:13-16,186-203,216,229-250,264-266,289-292,436`
- `build.bat:10-16`
- `tools/build-mission-names.js:16-23,47-64,89-189,191-197`
- `docs/research/mission-name-filediver-feasibility.md:43-57,101-109,146-153,194,240-257`
- `docs/research/mission-name-filediver-diff.md:7-32`
- `docs/research/mission-name-sources.md:3-16,71-101,121-128`
- `docs/research/upstream-unknown-mission-naming.md:41-71,129-146`
- `src/Plugin.cs:36-38,55-61`；`src/Helper.cs:22-34,61`；`src/ScanCommand.cs:63`
- 游戏目录：`C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\data`
- filediver CLI：`C:\Users\madma\Documents\AI Workspace\qd-plugins\.analysis\filediver\filediver-cli\filediver.exe`
- 本次提取输出：`%TEMP%\fd-perf-a29853c3fbdd4d329ee334362df0a599\localization\`
