# 用 filediver 从本地游戏文件获取任务 hash 对照与中英文名列表：可行性调研

**结论：条件可行——技术链路已在本机端到端验证，但是否采用是一个产品决策。**

filediver 可以从已安装的 HD2 游戏文件中提取出 `u32 文本 ID → 本地化文本` 表（含简中 `cn`、繁中 `tc`、英中 `us` 等 15 种语言），且与 HD2Runtime 发布的 `nameText.name` 完全对得上；但 filediver **本身不产出 8 位十六进制的任务 hash**，也不产出 hash→文本 ID 的桥接。桥接来自 HD2Runtime 对 game.dll 原生任务表的逆向结果。因此 filediver 只解决了"拿到游戏原文名称"这一半，不能单独替代现有的对照表。

**日期：** 2026-12-13（UTC+08:00）
**范围：** 只读调研，未改动任何产品代码、测试或已有文档；仅新增本报告。实地检查了本机 HD2 安装目录、filediver CLI 与已提取数据，并把任务字符串重新提取到系统临时目录做交叉验证（未写回游戏目录或仓库源码）。
**标注：** 【实证】= 本机实际执行/比对得到；【一手】= 官方 README/源码/release；【推断】= 基于证据的推理，未直接验证。

---

## 1. 结论摘要

| 问题 | 回答 | 证据等级 |
|---|---|---|
| 本地游戏目录里有没有可用的本地化数据？ | 有。`strings_missions_{us,cn,tc,...}` 共 15 种语言，位于基础归档 `9ba626afa44a3aa3` | 【实证】 |
| filediver 能否直接提取？ | 能。无需密钥/解密库，CLI 一条命令提取 15/15 文件 | 【实证】 |
| 提取结果是否含任务 hash→名称映射？ | **不含**。表结构只有 `Key:u32 → Value:string`，没有 8-hex hash | 【实证】 |
| 文本 ID 与插件 hash 是否同域？ | 不同域，但可桥接：hash 是 game.dll 原生行号；文本 ID 是 MurmurHash64A(key)>>32。桥接表由 HD2Runtime 提供 | 【一手】+【实证】 |
| 中文（简/繁）能否拿到？ | 能。简中原文 126/126 覆盖（对 HD2Runtime 已解析的项）；繁中同样可提取 | 【实证】 |
| 拿到的中文与插件现有表一致吗？ | **不一致：仅 46/126 完全一致，80 条为近义词差异**。若切换，约 2/3 的中文显示名会变 | 【实证】 |
| 英文呢？ | 插件英文表 114/126 与游戏原文一致；12 条差异多为 `Blitz:`/`Commando:` 模式前缀（游戏原文字串本身没有前缀） | 【实证】 |
| 7 个插件独有 hash 能补齐吗？ | 不能由 filediver 直接补：HD2Runtime 没有它们的文本 ID；其中 "Sink the Fleet Carrier"/"Destroy Command Post" 在游戏任务字符串表里根本搜不到 | 【实证】 |

**一句话判断：** 可以把"游戏原文中英文名"做出来并验证，但拿它直接替换现有表会造成大面积中文名变更，且 7 个 hash 仍需人工/逆向补齐；适合做**构建期交叉校验与可选增强**，不适合做插件运行时自动抓取。

---

## 2. 现状回顾（承接 `mission-name-sources.md`）

- 没有官方 API 发布任务 hash→名称表；最佳独立来源是 `SkyeShade/HD2Runtime` 的 `sdk/MissionCapabilities.json`（162 个 ID，127 条 `game_text`，35 条 `unresolved`），其 hash 空间与插件 `src/Data/mission_names.json` 的 133 键重合 126 个。
- `domains/missions.lua` 为每条任务发布 `nameText = {name=<u32>, description=<u32>}`，这是接入本地化文本的连接键；其研究子模块 `HD2Runtime-Research` 私有，目录不可再生。
- 前次报告明确把"用 filediver 提取 `strings_missions_cn` 并按 u32 连接"标为**未验证流程**，理由是"本机没有 filediver 二进制"。本次调研发现该前提已不成立（见 §4），并完成了验证。
- 插件已有 `src/Data/mission_names.json`（中文，133 键）与 `mission_names_en.json`（英文，133 键），其中 7 个键为 V31 手工新增，无来源说明。

---

## 3. filediver 能力（一手来源）

### 3.1 它是什么

`xypwn/filediver`（BSD-3-Clause，Go 编写）是"非官方 Helldivers 2 游戏资源提取器"，提供 CLI 与 GUI；仓库最新 release `v0.7.75`（2026-12-10）。本机 CLI 版本由 Go build info 确认为 `v0.7.69`（构建于 2026-11-26）。
来源：<https://github.com/xypwn/filediver>、<https://github.com/xypwn/filediver/blob/master/README.md>、`C:\Users\madma\Documents\AI Workspace\qd-plugins\.analysis\filediver\filediver-cli\README.md`

### 3.2 输入格式

【实证】它读取的是**已安装游戏的 `data` 目录**（Stingray 归档），不是任意 `.pak`：

- `--gamedir` 应传**游戏根目录**（工具会自己追加 `data`）；传 `...\data` 会报 `OpenDataDir: ...\data\data: 系统找不到指定的路径`。
- 任务字符串资源位于基础归档 `9ba626afa44a3aa3`，文件名形态为 `localization/strings_missions_cn.strings, 0x346135ae487b3cc5.0x0d972bab10b40fd3 <- 9ba626afa44a3aa3`。
- 目录内实际文件类型：`.stream`(169)、`.gpu_resources`(232)、`.patch_0..99`、`.nxa` 等。
- `--archives/-t` 可按归档 ID 选择，`--include/-i` 支持 glob，`--types/-T strings` 只取文本类。

【一手】README 与 CLI 帮助中未见对 `.pak`、mstr-packed、存档文件（`.sav`）的直接输入支持；本次也未发现此类入口。结论：面向"已安装游戏目录"，不是通用解包器。
来源：<https://github.com/xypwn/filediver/wiki/10-CLI-Basics>

### 3.3 输出格式

【一手】`extractor/strings/extractor.go` 定义输出结构：

```go
type SimpleStrings struct {
    Version  uint32
    Language *SimpleStringsLanguage // Hash, KnownName, KnownFriendlyName
    Items    []SimpleStringsItem     // Key uint32, Value string
}
```

【实证】实际文件：

```json
{
  "Version": 1,
  "Language": { "Hash": "0x5942ccf7", "KnownName": "", "KnownFriendlyName": "" },
  "Items": [ { "Key": 7826706, "Value": "15x100mm毒弹" }, ... ]
}
```

来源：<https://github.com/xypwn/filediver/blob/master/extractor/strings/extractor.go>

### 3.4 语言代码的关键细节（解开前次报告的疑问）

【实证 + 一手】前次报告担心 `cn` 与 `sc` 语言代码不一致会导致中文连接失败。本次算清了：

- `Sum("cn").Thin() = 0x5942ccf7`，正是 `strings_missions_cn.strings.json` 的 `Language.Hash`；
- `Sum("sc").Thin() = 0x82874cc2`，是 filediver `LanguageHashToFriendlyName` 里映射到 "Chinese (Simplified)" 的键；
- 因此 `cn` 表的 `KnownFriendlyName` 为空（友好名映射缺 `cn`），但** cracked resource name 明确是 `localization/strings_missions_cn`，内容确为简体中文**（如"破坏补给基地"）。

【一手】HD2Runtime 的 `LANGUAGES = ('us','gb','bp','de','es','fr','it','jp','ko','ms','pl','pt','ru','cn','tc')` 同样使用 `cn`，与游戏内代码一致。结论：`cn/sc` 只是 filediver 友好名表的装饰性缺陷，**不影响提取与连接**。
来源：<https://github.com/xypwn/filediver/blob/master/stingray/strings/strings.go>、<https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/hd2_text.py>

### 3.5 filediver 不做什么

- 【实证】`strings_missions_*.strings.json` 里只有 u32 Key 与文本，没有任何 8-hex 任务 hash；全表也不是以任务为单位组织的，而是按文本 ID 散列。
- 【实证】运行时没有 hash→名称的 join 逻辑；该逻辑必须由外部提供（HD2Runtime 的 `missions.lua` 或自行逆向 game.dll）。
- 【实证】文本提取不需要密钥、不需要 helper scripts；唯一的警告是 "Blender importer not found"，只影响导出 `.blend` 模型，与文本无关。`--strings-language` 只影响名称/描述的元数据导出，本次未传该参数也一次性得到 15 种语言文件。

---

## 4. 本地数据可行性（实证）

### 4.1 本地资产清点

- 游戏目录：`C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2`，`data` 下 748 个文件。
- filediver CLI：`C:\Users\madma\Documents\AI Workspace\qd-plugins\.analysis\filediver\filediver-cli\filediver.exe`（v0.7.69）。
- 已提取结果：`...\.analysis\filediver\extracted\localization\` 下 265 个 `.strings.json`，含全部 15 种 `strings_missions_*`（旧提取，约 2026-11-27）。
- 本次新提取到临时目录：`...\Temp\filediver-verify-1808\localization\`，15/15 成功。

### 4.2 端到端 join 验证（最关键结果）

方法：用 HD2Runtime `domains/missions.lua` 的 162 条记录解析出 `<8-hex hash> → nameText.name`，再在提取出的字符串表中按 `Key` 查找。

单个样例（完全命中）：

| hash | HD2Runtime nameText.name | 游戏英文表 | 游戏简中表 | 游戏繁中表 | 插件现有值 |
|---|---|---|---|---|---|
| `01c642ad` | `3657147869` | `SABOTAGE SUPPLY BASES` | `破坏补给基地` | `毀壞補給基地` | 中 `破坏补给基地` / 英 `Sabotage Supply Bases` |

系统统计（新旧两次提取结果一致）：

| 检查项 | 结果 |
|---|---|
| 解析出的 HD2Runtime 记录（含 nameText） | 162 |
| `nameText.name` 在游戏英文表中找到 | 127；缺失 35 —— 恰好等于发布文档的 35 条 `unresolved` |
| 游戏英文原文 vs HD2Runtime `name`（忽略大小写/空白） | 116/127 一致；11 条差异全部是 `Blitz: ` 前缀（如 HD2Runtime `Blitz: Search And Destroy` vs 游戏 `SEARCH AND DESTROY`） |
| 插件英文表 vs 游戏英文原文 | 114/126 一致；12 条差异 |
| 插件中文表 vs 游戏简中原文（完全相等） | **46/126 一致，80 条不一致** |
| 插件 133 键中 HD2Runtime 覆盖 | 126；另 7 键无文本 ID |
| 新提取表条目数 | us 1777 / cn 1776 / tc 1673；旧提取为 1732/1731/1628（+45，游戏更新所致） |
| 简中表数据质量 | 1776 条中 122 条为占位符/富文本标签/空值，6 条纯 ASCII（未翻译） |

### 4.3 中文差异的性质

差异不是连接错误，而是**翻译措辞不同**（英文侧 116/127 的吻合证明连接键是对的）。例子：

| hash | 插件中文 | 游戏简中原文 | 英文 |
|---|---|---|---|
| `19e3e290` | 取回宝贵数据 | 检索有价值的数据 | Retrieve Valuable Data |
| `026225d7` | 启动石油泵 | 启动油泵 | Activate Oil Pumps |
| `e7950022` | 撤离高价值资产 | 疏散高价值目标 | Evacuate High-Value Assets |
| `05ecd4f2` | 闪电战：守住科研站 | 保障研究地点的安全（无"闪电战："前缀） | Blitz: Secure Research Site |

【推断】现有中文表更像是从英文名人工翻译（或来自旧版本措辞），而非游戏内官方简中文本；这与前次报告"上游未说明中文翻译来源"的发现吻合。

### 4.4 7 个插件独有 hash

`0001c101`、`026fbf14`、`28dc0896`、`a3e68742`、`c17a6e70`、`c62342f1`、`cf059878` 均不在 HD2Runtime 中，因而没有 `nameText.name`。在游戏英文表里按值搜索：

- `Sink the Fleet Carrier`（`0001c101`/`cf059878`）、`Destroy Command Post`（`28dc0896`）：**搜不到完全相同的文本**；
- `Retrieve Valuable Data`、`Launch ICBM`、`Spread Democracy`、`Emergency Evacuation`：能搜到，但每个对应多个文本 ID（词汇复用，无法仅凭名称反推是哪一个 hash）。

结论：这 7 条无法靠 filediver + HD2Runtime 自动补全，仍需逆向 game.dll 原生任务表或保留手工条目。

---

## 5. 中英文列表获取路径

### 路径 A（推荐）：构建期一次性生成，产出小表

1. 安装 filediver CLI（或复用已有二进制），指向游戏根目录，提取 `strings_missions_{us,cn,tc}`：
   `filediver --gamedir "<游戏根目录>" -i "*strings_missions*" -T strings -o "<临时目录>"`
2. 从 HD2Runtime 固定 commit 取 `domains/missions.lua`，解析 `id → nameText.name`。
3. 按 u32 join，产出 `hash → {en, cn, tc}` 精简表（约 162 条、几 KB）。
4. 与现有 `mission_names*.json` 做 diff，人工确认后决定是否替换；带 HD2Runtime 署名。

优点：已验证、可重现、运行时零依赖、体积小。缺点：80 条中文名会变；7 个 hash 与 35 条 unresolved 仍缺；需 pin 游戏 build 与 HD2Runtime commit。

### 路径 B：插件运行时 opt-in 本地提取

让玩家自己提供 filediver 与游戏目录，插件运行时调用并 join。技术上可行但复杂度高（外部进程、Go 二进制、游戏路径探测、权限、每次更新重跑），且把构建期问题包装成运行时功能。**不推荐**。

### 路径 C：维持现状 + 把游戏原文作为校验源

保留现有中英表，构建期用路径 A 的结果做**告警/差异报告**（例如提示"80 条中文措辞与游戏原文不同"），不改显示。风险最低，适合作为第一步。

### 路径 D：自行逆向 game.dll 原生任务表

用 HellForge / REA 等读原生 difficulty/mission 行，直接得到 hash→textID（可覆盖 7 个独有 hash）。工作量与更新成本最高，仅当有强需求时考虑。参考：<https://github.com/SkyeShade/HellForge/blob/main/native/mod-loader/test/stats_test.c>（`a36 = 0x01C642ADu` 注释为 "Sabotage Supply Bases"）。

### 关于"现成工具链"

未发现一个现成工具能直接输出"任务 hash → 中英文名"。最接近的组合是 **HD2Runtime（hash→textID + 英文 name）+ filediver（textID→多语言文本）**，本次已把这两半接起来验证。另有社区项目使用 filediver 建立"明文镜像"与翻译目录（如 `handsomeminions/hd2-lua-mods` 的 `analysis/_env.py` 中 `FD_DIR` / `COMMUNITY_DIR`），但那是 Lua mod/实体数据工作流，不是任务名表。

---

## 6. 风险与局限

1. **hash 域不同（最重要）**：插件的 8-hex hash 是 game.dll 原生任务/难度行 ID；filediver 的 Key 是文本资源名的 `MurmurHash64A >> 32`。两者命名空间完全不同，filediver 单独无法产出 hash 对照。
2. **覆盖率**：35/162 HD2Runtime 条目无文本 ID；插件 7 个 hash 无来源；简中表含 122 条占位符/标签/空值、6 条未翻译。
3. **模式前缀**：`Blitz:`/`Commando:` 是独立模式修饰，游戏任务名文本 ID 不含该前缀；要还原完整显示名需额外拼接模式串【推断】。
4. **build 漂移**：两次提取相差 45 条/语言；目前 127 个任务文本 ID 稳定，但每次游戏更新都必须重验，不能静默更新。
5. **语言代码 quirk**：filediver 友好名表用 `sc`，cracked 资源名用 `cn`；功能无碍，但写脚本时不要依赖 `KnownFriendlyName` 判断简中。
6. **许可与合规**：filediver 为 BSD-3-Clause；HD2Runtime 为自定义许可（允许带可见署名复制 Findings，禁止整体/大量再分发其仓库），必须保留署名；提取出的游戏字符串本身是 Arrowhead 的游戏资产，**批量随插件分发有版权风险**，建议只分发小的派生 hash→名称表并署名，或做本地/构建期使用。2026 年有社区报道称 Arrowhead 在收紧 mod 政策（见 Sources）；离线只读提取文本与"改游戏内存/作弊 mod"性质不同，但仍属移动的目标，需关注官方声明。
7. **体积/性能**：完整单语言字符串表约 200 KB×15；实际只需 2–3 种语言、约 162 键，裁剪后仅几 KB。不应做成每次进大厅的查表请求。
8. **产品风险**：切换中文原文会让约 80 条显示名变化，可能引发用户困惑；建议作为可选项或先只做差异报告。

---

## 7. 推荐下一步

**最关键的一步：把本次已验证的 join 固化成构建期脚本**（输入：filediver 提取的 `strings_missions_{us,cn,tc}` + 固定 commit 的 HD2Runtime `missions.lua`；输出：`hash → EN/CN/TC` 精简表），并立即与 `src/Data/mission_names.json` / `mission_names_en.json` 生成一份 diff 清单，交给用户决定"是否把 80 条中文措辞切换为游戏原文"。这一步不进插件运行时、不改游戏文件，且把前次报告的"未验证流程"升级为可重复验证的资产。

后续（按优先级）：给 7 个独有 hash 标注"手工/未验证"并考虑用路径 D 补证；在 README/About 卡片加入 HD2Runtime 署名；每次游戏大版本更新后重跑脚本并核对 127 个文本 ID 是否仍命中。

---

## 8. 来源清单

**一手 / 官方**
- filediver README：<https://github.com/xypwn/filediver/blob/master/README.md>（本地副本：`...\.analysis\filediver\filediver-cli\README.md`）
- filediver CLI 帮助（本机 `filediver.exe --help`，v0.7.69）
- filediver release（v0.7.75）：<https://github.com/xypwn/filediver/releases/latest>
- strings 提取器源码：<https://github.com/xypwn/filediver/blob/master/extractor/strings/extractor.go>
- 文本哈希源码：<https://github.com/xypwn/filediver/blob/master/stingray/hash.go>
- 语言映射表：<https://github.com/xypwn/filediver/blob/master/stingray/strings/strings.go>
- cracked 资源名：<https://github.com/xypwn/filediver/blob/master/hashes/cracked.txt>
- CLI 基础 wiki：<https://github.com/xypwn/filediver/wiki/10-CLI-Basics>
- HD2Runtime 任务目录：<https://github.com/SkyeShade/HD2Runtime/blob/master/sdk/MissionCapabilities.json>
- HD2Runtime 任务与文本 ID：<https://github.com/SkyeShade/HD2Runtime/blob/master/domains/missions.lua>
- HD2Runtime 文本算法：<https://github.com/SkyeShade/HD2Runtime/blob/master/scripts/hd2_text.py>
- HellForge 原生佐证：<https://github.com/SkyeShade/HellForge/blob/main/native/mod-loader/test/stats_test.c>

**本地实证路径**
- 游戏目录：`C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\data`
- filediver CLI：`C:\Users\madma\Documents\AI Workspace\qd-plugins\.analysis\filediver\filediver-cli\filediver.exe`
- 已提取字符串表：`C:\Users\madma\Documents\AI Workspace\qd-plugins\.analysis\filediver\extracted\localization\`
- 本次新提取（临时）：`%TEMP%\filediver-verify-1808\localization\`
- 插件现有表：`src/Data/mission_names.json`、`src/Data/mission_names_en.json`

**前序研究**
- `docs/research/mission-name-sources.md`
- `docs/research/upstream-unknown-mission-naming.md`

**社区/二手（仅作风险提示，非官方政策文本）**
- PC Gamer 关于 Arrowhead mod 政策收紧的报道：<https://www.pcgamer.com/games/third-person-shooter/after-cracking-down-on-cheat-mods-in-helldivers-2-and-taking-another-steam-review-beating-arrowhead-plans-hotfix-that-should-allow-harmless-cosmetics/>

---

## 9. 已固化的构建期脚本

`tools/build-mission-names.js` 实现了 §7 推荐的 join，默认 dry-run，只在 `--apply` 时写表。

```bash
# 1) 用 filediver 提取任务字符串（--gamedir 传游戏根目录，不是 data 子目录）
filediver.exe --gamedir "<游戏根目录>" -i "*strings_missions*" -T strings -o "<临时目录>"

# 2) 从 SkyeShade/HD2Runtime 固定 commit 取 domains/missions.lua，放到本地

# 3) 生成 diff 报告（默认 docs/research/mission-name-filediver-diff.md）
node tools/build-mission-names.js --strings "<临时目录>/localization" --missions-lua "<本地 missions.lua>"

# 4) 审核报告后写入 src/Data/mission_names.json 与 mission_names_en.json
node tools/build-mission-names.js --strings "<临时目录>/localization" --missions-lua "<本地 missions.lua>" --apply
```

替换规则：7 个 V31 手工 hash（`0001c101` 等）原样保留；游戏简中/英文非空且与现有值不同时替换为官方文本；中文保留 `闪电战：`/`突击行动：` 前缀；英文仅替换措辞实质不同者，大小写/前缀差异保留；游戏文本为空的条目保留原值。每次重跑前记录 `missions.lua` 的 SHA-256 与提取日期，diff 报告会自动写入这些信息。本次结果见 `docs/research/mission-name-filediver-diff.md`。
