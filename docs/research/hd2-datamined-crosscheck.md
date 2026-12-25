# hd2-datamined 英文导出 × 我们的 134 个任务名：只读交叉校验

**日期：** 2026-12-13。**范围：** 只读。没有改产品代码、数据表、构建产物或社区条目；本报告是唯一新增文件。

**结论：不能用它改表。** 134 个键里，115 个能在 hd2-datamined 的英文导出中解析，且**英文措辞 0 冲突**（大小写、空白、`Blitz:` / `Commando:` 前缀归一后全部一致）。剩下 11 个不是「拼写不同」，而是它的导出里根本没有那些文本 ID；另外 7 个是遗留 hash、1 个是人工条目，本来就没有 HD2Runtime 桥接。仓库没有中文/繁中导出，所以中文名完全无法交叉校验。

## 1. 数据来源与方法

- HD2Runtime `domains/missions.lua`：<https://raw.githubusercontent.com/SkyeShade/HD2Runtime/master/domains/missions.lua>，本次抓取 107,754 B，解析出 162 条记录。
- hd2-datamined `exports/locid-strings-us.json`（20,275 条，1,308,790 B）与 `locid-strings-us-full.json`（24,613 条，2,375,949 B）：<https://github.com/deepseekv41flash/hd2-datamined/tree/master/exports>。
- 本地表：`src/Data/mission_names.json` / `mission_names_en.json`，各 134 键（MEASURED）。
- 解析规则沿用 `tools/build-mission-names.js:47-56`、`66-73`：Lua 正则取 `hash → nameText.name(u32) → nameSource`；归一化 = 小写 + 折叠空白 + 去 `Blitz:` / `Commando:` 前缀。只比较 `nameSource === "game_text"` 的记录。

分类计数（MEASURED）：

| 类别 | 键数 |
|---|---:|
| 英文解析成功且措辞一致 | 115 |
| 英文措辞冲突 | **0** |
| HD2Runtime 文本 ID 在两份英文导出中都不存在 | 11 |
| 遗留 hash（无 HD2Runtime 桥接） | 7 |
| 人工条目 `a6503b8e` | 1 |
| 合计 | 134 |

> 早先 `hd2-datamined-source-check.md` 报的 106/116 是对 HD2Runtime 全部 127 条 `game_text` 记录做的；这里只算与我们 134 键重合的 126 条，范围不同，不是矛盾。

## 2. 差异清单：措辞冲突

**空。** 115 个解析成功的键，归一化后与我们 `mission_names_en.json` 的值全部相同。因此没有需要回写的英文名称。

## 3. 差异清单：HD2Runtime 文本 ID 在 hd2-datamined 中缺失（11 键）

两份导出（20,275 / 24,613 条）按 ID 都查不到；最后一列是在 24,613 条导出里按**文本值**搜索的结果。

| hash | 我们的英文名 | HD2Runtime 文本 ID | 20k 按 ID | 24k 按 ID | 24k 按值 |
|---|---|---:|---|---|---|
| `11670381` | Emergency Evacuation | 144546756 | 无 | 无 | `1015910248` = EMERGENCY EVACUATION |
| `11a97e22` | Eradicate Terminid Swarm | 3662324321 | 无 | 无 | 无 |
| `2ae58458` | Sabotage Orgo-Plasma Synthesis | 2219413559 | 无 | 无 | 无 |
| `2ff73a9e` | Blitz: Suppress Toxic Pollination | 2878468283 | 无 | 无 | 无 |
| `30a185c9` | Destroy Exospire | 809026135 | 无 | 无 | 无 |
| `3428204c` | Cleanse Infested District | 2662320096 | 无 | 无 | 无 |
| `39235fda` | Eradicate Terminid Swarm | 3662324321 | 无 | 无 | 无 |
| `485a673c` | Confiscate Assets | 3141709354 | 无 | 无 | 无 |
| `5100f5ba` | Repel Invasion Fleet | 1983239401 | 无 | 无 | 无 |
| `55e02b97` | Collect Meteorological Data | 3946672309 | 无 | 无 | 无 |
| `c6b117f0` | Emergency Evacuation | 144546756 | 无 | 无 | `1015910248` = EMERGENCY EVACUATION |

注意：`3662324321` 和 `144546756` 各对应两个 hash；`485a673c` 用的 `3141709354` 也正是人工条目 `a6503b8e` 的文本 ID。

## 4. 唯一可用的线索（不要直接应用）

`1015910248 = EMERGENCY EVACUATION` 在 24,613 条导出里存在，旧 ID `144546756` 不存在。这像是文本 ID 漂移，可能对应 `11670381` / `c6b117f0`。但 hd2-datamined 没有当前 build 的「大厅任务 hash → 文本 ID」桥接，无法证明这两个 hash 在新 build 里仍指向这条文本；按官方/可复现数据的标准，只能记为线索，不能改表。

## 5. 复现

```bash
curl -fsSL https://raw.githubusercontent.com/SkyeShade/HD2Runtime/master/domains/missions.lua -o /tmp/hd2-crosscheck/missions.lua
curl -fsSL https://raw.githubusercontent.com/deepseekv41flash/hd2-datamined/master/exports/locid-strings-us.json -o /tmp/hd2-crosscheck/locid-strings-us.json
curl -fsSL https://raw.githubusercontent.com/deepseekv41flash/hd2-datamined/master/exports/locid-strings-us-full.json -o /tmp/hd2-crosscheck/locid-strings-us-full.json
# 按本报告 §1 的正则与归一化规则，对 src/Data/mission_names_en.json 的 134 个键逐条比较
```

**边界：** 本次只校验了英文字符串那一半。它不能发现新 hash，也不能替代按当前 build 重新生成的 hash → 文本 ID 表；详见 `docs/research/hd2-datamined-source-check.md` 与 `docs/research/in-plugin-mission-name-generation-feasibility.md`。
