# HD2QD Lobby Browser

A plugin of [HD2 Mod Quick Deploy](https://github.com/pat-pat-patrick/hd2-mod-cli): the public
lobbies of Helldivers 2, listed **as a tab of the manager's window** (Quick Deploy 0.27.0 and
later), so you pick the one you join instead of the game's random matchmaking. The single-file
program opens the same list in a window of its own. It opens idle: click **Refresh** to scan; if
the Steam client is not running, refresh asks you to start it first.

Based on QLongYan's [HD2LobbyBrowser](https://github.com/QLongYan/HD2LobbyBrowser) —
基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改 — the lobby scan, the lobby keys and the name
tables are that program's, ported to a manager plugin. Features are kept in step with upstream; this
build carries V26–V36.

## License

The upstream-derived parts are under the **HD2LobbyBrowser 二创与分发许可 v1** in [`LICENSE`](LICENSE)
(verbatim, including Annex A); this plugin's own additions remain under the MIT license in
[`LICENSE-MIT.txt`](LICENSE-MIT.txt). Free distribution is allowed under that license with the
required attribution; paid content, in-app purchases, ads or sponsor unlocks need prior written
authorization from QLongYan via Bilibili (<https://space.bilibili.com/38739761>).

Original author: QLongYan — Bilibili: <https://space.bilibili.com/38739761>;
Ayakamods: <https://ayakamods.com/mods/hd2lobbybrowser.6133/>;
GitHub: <https://github.com/QLongYan/HD2LobbyBrowser>. This is a modified version, not a release
by the original author.

Mission names are refreshed from the game's own localized strings: the mission-hash → text-ID
mapping is research from [HD2Runtime](https://github.com/SkyeShade/HD2Runtime) by SkyeShade, and
[xypwn/filediver](https://github.com/xypwn/filediver) (BSD-3-Clause) extracts the localized text.
Uses research from HD2Runtime by SkyeShade. Per-entry provenance: `docs/research/mission-name-filediver-diff.md`.

## What it shows

![The lobby list, in the manager's own theme](docs/window.png)

One row per public lobby: planet, front, difficulty, players, mission, region, SOS, **ping**, host,
age. Every column but SOS sorts: click its name, click again to turn it round.

The age column uses the lobby's own creation timestamp and keeps up with the clock while the
window is open: `<1 min`, `N min ago` up to 15, `>15 min` after that, or `Unknown` when Steam
publishes no usable time.

Upstream V36: a room whose host has picked a mission but not started it yet (lobby key 17
difficulty 1–10, key 18 empty or `0`) is still in loadout — its age cell shows a green **Loadout**
badge with a hover note, and sorting by age puts loadout rooms first. **Random join** picks from
the filtered rows by the age range in minutes (0–60, kept in presets); sliding the **Min** slider to
its far-left stop shows **Loadout** and limits the pool to loadout rooms (the **Max** slider is
disabled), then picks by lower ping and fewer players without an age batch. The 0–60 minute range
never includes loadout rooms.

Upstream V26–V30 additions: **Map type** (from the mission hash; a room with several scenes
matches any selected type) and **Variant** (planet-level war effects, cached for five minutes)
join **Difficulty** as tickable multi-selects; the planet picker groups by sector, so one tick
takes a whole sector. All three filter buttons use the same search / select-all / invert panel,
and only one panel or menu stays open at a time. The count above the table follows the filters,
not the raw scan. The room you are already in is pinned to the top, tinted gold, and survives a
refresh; its button reads **You are here**. When the community planet API is unavailable or
returns an all-zero table, the planet choice falls back to the game's own WarSeason status and
caches it, instead of degenerating into one worldwide query. A planet the live table did not label
still gets its front from the bundled game table. The planet cell carries a second line with the
sector and map type; the front cell carries the variants under the front name, in the same small
type, with the front column widened for them. The planet picker is a **sector → planet** tick menu: one tick box
takes a whole sector, children expand underneath it. The war-effect table is warmed at startup as
upstream does; once ready, the variant menu lists every known type with counts from the current
results. Ticking a variant adds its planets to the scan targets. Difficulty is filtered from the
lobby data, as upstream does, rather than in Steam's query. Upstream's **Region** filter is there
too: the seven Steam regions (AS / NA / EU / OC / SA / ME / AF) share one search / select-all /
invert menu, with a count from the current results, and are applied to the rows after the lobby
data is read — never passed into the Steam query. The variant table's Chinese names are the game's
own Simplified Chinese localisation (read out of the game's data files, not paraphrased), and the
table now carries the two late-2026 Terminid strains the upstream data predates: **Caustic Strain**
(effects 1430/1431) and **Noxious Strain** (effects 1433/1434). The tab scans the moment it opens,
as upstream does; when Steam is not running the list area says so instead. The sector → planet
menu shows live player counts — each sector's total next to its name, each planet's count beside
it, both warm yellow when anyone is there — and sorts sectors and planets by them, busiest first.
A background timer keeps those counts fresh, so the menu is right even before a scan.

Upstream V31/V32 additions: the mission tables carry the seven hashes game patch 7.2.0 added,
and map type 3 is **特大城市 / Megacity** — the name 7.2.0 gives it, where the older data said
**城市 / City**. A mission hash no table knows is named by the **primary objective** in its lobby
packet (upstream's fallback, 28 objectives), and such a row shows that name in *italic* with
**inferred from primary objective** (`按主目标推断`) on hover, so a derived name never passes for
one a table gave. While the results hold a mission neither a table nor an objective named, a
**Name unknown missions (N)** button sits between **Mission** and **Map**: it asks for that hash
in the manager's text box (a card of hashes first, when several are unnamed) and writes the answer
to `mission_names_custom.json`, applied to the rows at once; the file survives plugin updates, so
a mission the game adds later reads by the player's own name. A name is saved in the language it
was typed in and still shows in the other.

Upstream V33–V35 additions, with follows replaced by host tags: the **Tags** column right of Host shows
a host's first tag as a coloured chip (with a `+N` count of the remaining tags); hovering or clicking it
opens the host's tag card (host name · host id, ordered tag chips, `+` to add). A host with a stable id
(SteamID64, or `e:` plus the PlayFab entity id for any crossplay lobby host, Steam, PSN or Xbox) can carry up
to 10 tags from a shared library of at most 30 tags; each tag has a stable id, a unique name (up to 20
characters) and one of HD2QD's ten palette colours (six group colours plus red, pink, sky and lime), and can be renamed or recoloured in the tag filter
card. The tag card's ✕ arms in a larger bold ✕ on the first click and detaches the tag on the second; dragging reorders a
host's tags. The **Tags** filter card gives every library tag the tri-state ticks (include, exclude) and
its count in current results; hovering a row shows ✎ for editing or deleting a tag, and **Export** /
**Import** read and write a JSON file (`version`, `tags`, `hosts`) with merge-by-name or overwrite. A
host whose lobby publishes neither id shows a dash; adding tags waits for the host-name lookup to finish
(its failure still allows tagging and shows a dash as the name). Import also accepts an upstream
follows file (tag slot names plus host ids, including the older host array), converting its slots into
tags, converting old preset follow-slot choices, and deleting the plugin's own old `follows.json` when
that is the file imported; a follows file on disk no longer triggers a startup prompt. **Crossplay** is
a three-state button right of SOS: no filter, only crossplay-enabled rooms, or hide them (yellow fill and
hazard stripes); clicking cycles the states at once. The **Platform** picker between Variant and Region
filters locally by Steam, PSN, Xbox or Unknown (rooms whose platform lookup gave no answer); while crossplay
is excluded it is fixed to Steam + Unknown and disabled. The **Mission** picker groups mission hashes by
display name and has no exclude mode. The mission-name table was
re-synced from the game's own Simplified Chinese localisation (no official text changed); text ID
`5b633ea7` still has no Chinese entry in the game files, so its name comes from upstream V35
(**中和异常遗物**), and official text wins again if the game adds one later.

The filter row is one line of two groups with a hairline between them: the menus (Planet, Front,
Scan, Difficulty, Mission, Map, Variant, Platform, Region, Tags, Presets) and the five toggle buttons (Public,
Session, Not full, SOS, Crossplay) — each a short word with the whole sentence in its tip — with a yellow
**Refresh** docked at the far right. The four switches re-filter the rooms already listed as soon
as they change; they still apply to the next scan. The **Front** menu lists the three races with the room count
of the current results; ticking one narrows the visible rows at once and also decides which
fronts the next scan covers. A **planet** picked in the picker (search; **Select all** /
**Invert** for the rows the search shows) makes the scan ask Steam for exactly those planets.
With none picked, the **Total scan** slider asks for five to fifteen planets per selected
front (15–45 with all three; default five per front) and shows a rough scan time as it moves;
the total is split across the selected fronts, with any spare planets going to Terminids
before Automatons before Illuminate. A variant filter still adds the planets carrying it; the
**Total scan** button then shows `(+N variants)` and the status names those extra planets, so the
number actually queried is never a mystery. Only when the planet table is unavailable does the
scan fall back to one worldwide answer. **Mission**, **Map**, **Variant** and **Region** filters narrow the results already in hand,
so they cost no scan.
**Presets** keep a set of all of that under a name (planets, fronts, difficulty, the switches,
the mission names, the tag filter, the regions, the sort) and put it back with one click; they live in
`presets.json` in the plugin's folder in the manager's settings. Each name has its own line with
**Load** and **Delete** beside it, so a long list costs one line a preset — a card of the manager's,
not a menu item per action.

**Refresh** shows its progress in a thin bar pinned to the window's bottom edge. It sits outside
the content flow, so the Join row keeps its 18px bottom frame whether or not a scan is running.
The stage and what is actually happening ("Now: Mars · Steam is returning the lobby list") are one
stack beside Join, not rows that push the button around. A real counter eases the fill toward its
new width; stages without a counter send a short packet in from the left and out to the right,
fading at both edges instead of bouncing off a margin. No percentage is displayed — only the
planet scan has a real counter, and the other stages show a moving packet instead of inventing one.

**Join** — bottom right, or a double-click, or Enter — opens
`steam://joinlobby/553850/<lobby>/<host>` and nothing else. When the game is closed, Steam itself
starts it with `+connect_lobby <lobby>` and the game joins as it boots; that is Valve's own
invitation path (`+connect_lobby` is the argument Helldivers 2's launch options use). Starting the
game first and joining afterwards does **not** work — the client then believes a game already runs
and hands the lobby to the running-game callback, in a process whose Steamworks has not started.

The ping column is **per room**, marked `≈`. A lobby publishes its host's location as keys 22/23
(longitude and latitude in hundredths of a degree — `-12230/3754` is San Francisco, `11415/2224`
Shenzhen), so rooms in the same region but in different cities can be told apart. The number is an
**estimate from that published coordinate and this PC's location**: Steam's own measured latency
to the region's closest relay is the anchor, and the estimate grows with the distance between the
two. Hosts whose published coordinates coincide legitimately show the same number — the lobby does
not publish a host IP, so this is not a measured round trip to the host and never pretends to be.
The column is labelled **Relay** and its tooltip says so plainly: it is the latency to Steam's relay
for the lobby's region, **not** the P2P round trip to the host that the game displays. The two are
not comparable — an accelerator speeds up the game process, not the separate scan process or the
Steam client, so switching it on does not move this column.

The short-lived scan process calls Steamworks `ISteamNetworkingUtils` (`InitRelayNetworkAccess`,
`GetDirectPingToPOP` / `GetPingToDataCenter`, `GetPOPList`) while its Steam session is up and brings
the regional measurements back with the scan. A local TCP handshake or an accelerator accepting
connections locally cannot fake a 0/1 ms value here. This PC's location comes from one cached
lookup (`ipinfo.io`, then `ipwho.is`) in `location.json`, refreshed at most weekly; if neither
answers, the column falls back to the plain measured regional value. An accelerator that changes
your public exit IP can skew the estimate — the `≈` is the reminder that it is a geographic
estimate, not an observed connection.

Regions Steam did not measure fall back to the original's method: ICMP to `sdr_pops.json` nodes,
from the manager, cached five minutes. If a game accelerator's virtual adapter is up (奇游 or any
TUN/TAP one), that echo is sent **from the adapter's address** so the fallback follows the
accelerated route; an unanswered probe retries on the default route. The adapter is looked up when
the plugin loads — start the accelerator before opening the window. There is no process-name
disguise and no Winsock probe: nothing is written or run under the game's file name.

The **platform** column is the original's PlayFab lookup: a crossplay lobby names its host by
PlayFab entity id (lobby key 3), and that id's public profile object `testament_backing_platform`
says 0 = PlayStation, 1 = Steam, 4 = Xbox (its `testament_platform_user_name` fills the host name).
A lobby with crossplay off is Steam by definition and is never asked about. The lookups run in the
scan process **after** its Steam session has closed — the session ticket it needs is taken first, and the
ticket outlives the session — for at most eight seconds a scan, with answers kept 30 minutes in
`platforms.json`. The **privacy** column is the lobby's own key 19: public, friends, private.

### The planet table, and its rate limit

`api.helldivers2.dev` allows **5 requests per 10 seconds** and says so in every answer
(`X-RateLimit-Limit`, `X-RateLimit-Remaining`, and `Retry-After` on a 429). One scan needs exactly
one request, and the plugin asks at most **once every five minutes**: the table is kept in
`planets.json` and reused across refreshes and restarts, and a refresh inside that window reads no
API at all. A 429 is obeyed to the second — `Retry-After`, or sixty seconds when it is not given —
and the status bar says so, with the local time it answers again, instead of retrying into a
longer ban:

> 12 个星球上共 465 个房间。· 星球表被限流，约 07:51:27 后恢复；本次用上次读到的星球表。

The table is read in the manager, not in the scan process, so the scan itself makes no request but
Steam's.

The window speaks **HD2QD's own language**: the manager gives a tag when it opens the window, and
its settings file (`gui.json`, "lang") is read too, so a window opened after the manager's language
was changed follows it. There is no language button or per-window choice.

The plugin ships an icon of its own (`src/app.ico`, a ringed planet against deep space in the manager's colours),
which the manager reads for the 20×20 picture on the plugin's card and for the content of a
title-bar button — a button the manager gives only to the plugins in its own official list
(`PluginFiles.HasButton` asks `OfficialOf`), so a plugin added from a file shows the icon on its
card and no title-bar button.

The window is drawn in the manager's own theme and never in WPF's: the ground and card of
`Ground900`/`Ground700`, `Ghost` and `Primary` buttons, `ToggleChip` for the four switches,
banded rows with the chosen one filled yellow, the thin dark scrollbar. The theme is
taken from the running manager (`Application.Current.TryFindResource`); `Ui.xaml` holds the same
styles with their colours written out, for when it is not the manager drawing — a test window, or
an older manager. The content root paints no ground of its own: the manager's `Ground900` behind a
tab (or a window host's) shows through, so Quick Deploy 0.25's acrylic texture stays visible
instead of being covered by a second layer that turns the centre black.

The scan asks Steam for one planet at a time — the planets the game reports as active, from
`api.helldivers2.dev` — because Steam answers at most 50 lobbies per request. When that API cannot
be read, the scan falls back to one worldwide list.

Scan results now appear **one planet at a time**, as each planet's lobby data comes back, instead
of all at once at the end. The first rows therefore arrive much sooner, and the list keeps growing
while the scan is still running and the progress bar continues. The tradeoff: **finishing the whole
scan can take longer**, because each planet waits for its own lobby data before it is shown. The
**Platform** column is deliberately filled in only at the end, once all rooms are in, so it stays
blank during the scan and populates on completion.

## Install

**On its own:** take `HD2QD.LobbyBrowser.exe` from a release and run it. One file, no HD2QD, no
DLL beside it. The caption and edge are drawn by the program in the same theme as the plugin —
there is no Windows title bar or status bar. It opens the same window, reads the same settings
(`%LOCALAPPDATA%\HD2QD.LobbyBrowser`), and follows the Windows display language.

**As a plugin:**

1. Build it (below) or take `HD2QD.LobbyBrowser.dll` from a release.
2. In HD2 Mod Quick Deploy: **Plugins** page (the jigsaw piece beside the gear) → **Add plugin…**,
   or `hd2qd plugin-add <file>`.
3. Needs manager 0.27.0 or later (plugin Api 2), the Steam client signed in, and Helldivers 2
   installed — the scan runs in a process the manager starts with `host["run_command"]`, and that
   process loads the game's own `steam_api64.dll` to talk to the Steam client (never the manager:
   see below). A manager before 0.27.0 has no `run_command`: the window opens and says which
   version the scan needs instead of scanning.

## Why the scan runs in another process

Steam treats every process that initialises Steamworks for an App ID as part of that game: it
lists the app as running, and its **Stop** (in the library, or the close inside the game) ends
the processes it knows. HD2LobbyBrowser, which initialised Steamworks itself, was ended with the
game for that reason.

A plugin lives in the manager's process, so the same call would put HD2 Mod Quick Deploy itself
on that list — closing the game would close the manager, its deploy and this window.

So the manager never touches Steamworks. It starts the scan in a process of its own: from Quick
Deploy 0.27.0, `host["run_command"]` runs this plugin's `scan` command in the manager's own
program, started again without a window. The DLL embeds no program and writes none to disk. That
scan process is what Steam knows as Helldivers 2, and it lives for one scan: at worst, a Stop
ends a scan, and the next Refresh starts another. The stand-alone program does the same by
restarting itself with `--scan`.

**Steam still shows the game as running while a scan runs** — ten seconds or so. That is what
initialising Steamworks *means*: the lobby list has no read-only door (the same call is what Steam
idlers use to make a game look played). Only two things are ours to choose: how long the session
lives, and what pays for it. So the session covers the lobby requests alone — the planet table is
read before Steam is started — and it is the scan process, never the manager, that a Stop ends. The
Refresh button's tip says as much, and a scan ended that way reports it in one line instead of
Steam's own banner.

## What it reads, what it writes, what it contacts

- **Reads:** `HKCU\Software\Valve\Steam` (`SteamPath`) and `libraryfolders.vdf` only to find
  `steam_api64.dll` in the game's `bin` folder — or the path in the `HD2_STEAM_API` environment
  variable. Then Steam's public lobby list and lobby data through that DLL. Not the game, not its
  memory, not its files.
- **Writes:** all in `%USERPROFILE%\.hd2-mod-cli\lobbybrowser\`: `presets.json`, the
  presets the player saved; `scan.json`, the planets-per-front slider value; `planets.json`, the
  last planet table and any rate-limit cooldown; `war_effects.json`, the war's planet effects for
  the variant menu, with the war id and when they were read;
  `platforms.json`, the host platforms PlayFab named, with when it named them; `location.json`,
  this PC's approximate latitude/longitude for the room estimates, looked up at most weekly;
  `mission_names_custom.json`, the mission names the player typed in for hashes no table knows,
  kept as `{"zh":{"<hash>":"<name>"},"en":{...}}` — deleting that one file loses only the player's
  own names; the rows fall back to the tables, the objective inference or `Unknown`. The first
  scan also deletes any `HD2QD.LobbyBrowser.Helper.*.exe` that 1.11.0 left in that folder. No log.
- **Contacts:** the Steam client on this PC (local); `https://api.helldivers2.dev/api/v1/planets`
  for the planet table (once per five minutes, with the identifying headers that API asks for);
  PlayFab's `974a9` title (`https://974a9.playfabapi.com`) for host platforms, signed in with the
  Steam ticket, one profile request a crossplay host; `ipinfo.io` (then `ipwho.is`) for this PC's
  approximate location, once a week; Steam's relay network itself, for its own POP ping
  measurements; and the relay IPs in `sdr_pops.json`, reached by ICMP as a fallback.

## Not ported

Presets' single-slot behaviour (this keeps several, named), the "unjoinable lobby" blacklist, the
global hotkey and the program's own updater: the manager runs the plugin, so the plugin updates with
the manager and the DLL.

## Build

```
build.bat            :: or: dotnet build src\HD2QD.LobbyBrowser.csproj -c Release
```

`release\HD2QD.LobbyBrowser.dll` is the plugin and `release\HD2QD.LobbyBrowser.exe` is the same
window as a standalone program: both one file, .NET Framework 4.8, nothing beside them. Neither
carries a program of its own: the plugin's scan runs in the manager's `run_command` child, the
stand-alone build restarts itself with `--scan`. 1.12.0 is the first release built
this way. `tests\Verify.exe <dll>` checks the DLL against
the plugin contract of
[docs/plugin-authors.md](https://github.com/ahe-meow/hd2qd-plugins/blob/main/docs/plugin-authors.md);
`--offline` skips the live scan (the scan command is still asked to refuse a broken request,
which opens no Steam session), `--window` opens the window and writes `window.png`.

Released by `.github/workflows/release.yml`: pushing a tag (`git tag v1.10.1 && git push origin v1.10.1`)
builds both files with that version on a runner GitHub hosts, runs the same checks, attests their
build provenance and publishes the release. The community plugin list needs that attestation, so a
file built by `build.bat` locally is not listed; do not replace a release's file by hand.

---

# HD2QD 大厅搜索器

[HD2 Mod Quick Deploy](https://github.com/pat-pat-patrick/hd2-mod-cli) 的插件：在管理器里列出
《绝地潜兵2》的公开大厅，自己挑房间进，不用随机匹配。

本项目基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改，并非原作者发布。原项目：
[HD2LobbyBrowser](https://github.com/QLongYan/HD2LobbyBrowser)。大厅扫描、大厅键位和名称表都来自该项目，
移植为管理器插件。

## 许可

上游派生部分适用 [`LICENSE`](LICENSE) 中的 **HD2LobbyBrowser 二创与分发许可 v1**（全文原样保留，含附件 A）；
本插件新增代码仍适用 [`LICENSE-MIT.txt`](LICENSE-MIT.txt) 中的 MIT 许可。免费分发须保留许可全文与原作者署名，
并满足许可中的署名要求；收费、内购、广告、赞助解锁等商业化行为须先通过 B 站
<https://space.bilibili.com/38739761> 联系 QLongYan 取得书面授权。

原作者：QLongYan｜B 站：<https://space.bilibili.com/38739761>｜
A 网：<https://ayakamods.com/mods/hd2lobbybrowser.6133/>｜
GitHub：<https://github.com/QLongYan/HD2LobbyBrowser>

修改内容及由此产生的任何问题、风险与损失，均由修改者自行负责，与原作者无关。

本版本任务名取自游戏本体本地化文本：任务 hash → 文本 ID 映射是 SkyeShade 的
[HD2Runtime](https://github.com/SkyeShade/HD2Runtime) 研究成果，文本由
[xypwn/filediver](https://github.com/xypwn/filediver)（BSD-3-Clause）从游戏文件提取。
使用 SkyeShade 的 HD2Runtime 研究成果；逐条来源见 `docs/research/mission-name-filediver-diff.md`。

## 能做什么

![管理器主题下的大厅列表](docs/window.png)

每个公开大厅一行：星球、战线、难度、人数、任务、地区、SOS、**延迟**、房主、建立时间。除 SOS 外每一列
都可排序：点列名升序，再点一次反向。

建立时间取自大厅自己公布的创建时间戳，窗口开着时会跟着实际时间走：不足 1 分钟显示 `<1分钟`，
1–15 分钟显示如 `12分钟前`，超过 15 分钟显示 `>15分钟`，Steam 没给出可用时间则显示 `未知`。

上游 V36：房主已选好任务（大厅键 17 难度 1–10）但任务还没开始（键 18 为空或 `0`）的房正在配装——
「建立」列显示绿色**正在配装**徽章（悬停有说明），按「建立」排序时排在最前。**随机加入**按建立时间
范围（0–60 分钟，随预设保存）从已筛选结果里挑房；把**最短**滑块滑到最左一档会显示**正在配装**，
只保留正在配装的房（**最长**滑块禁用），并跳过 30 秒批次直接按延迟低、人数少挑选。0–60 分钟范围
不含正在配装的房。

上游 V33–V35 增补，关注改为房主标签：**标签**列在「房主」右边，显示房主第一个标签的色块（右侧 `+N`
为其余标签数）；悬停或点击打开标签卡片（用户名 · 房主标识、按顺序排列的标签色块、`+` 添加）。有稳定 id
的房主（SteamID64，或任意跨平台房主——Steam / PSN / Xbox——的 `e:` + PlayFab 实体 id）最多挂 10 个标签，标签来自最多
30 个的共享标签库；每个标签有稳定 ID、唯一名称（≤20 字）和十色色板中的一色（原六色加红、粉、天蓝、青柠），可在标签筛选卡片里改名
改色。卡片里的 ✕ 第一次点击进入待删、第二次点击才从该房主移除；按住拖动可排序。**标签**筛选卡片沿用三态
勾选（包含 / 排除）并显示当前结果里的房主数；行悬停出现 ✎ 可编辑或删除标签，底部**导出 / 导入**读写 JSON
文件（`version`、`tags`、`hosts`），可选择按名称合并或覆盖；导入同时接受上游关注文件（标签槽名称 + 房主 id，含旧的房主数组格式），
将槽位转换为标签并转换旧预设里的标签槽选择，导入的就是本插件旧 `follows.json` 时成功后删除该文件；磁盘上存在旧
`follows.json` 时不再弹启动提示。两个标识都没有的房主显示横线；打标签会等房主昵称结论产生（获取失败仍可打标签，昵称显示横线）。**跨平台**变成 SOS 右侧的三态按钮：
不过滤 / 只看开启跨平台 / 不看开启跨平台（黄底与斜纹区分），点击循环并立即筛选。**平台**筛选位于变种与地区之间，
可选 Steam / PSN / Xbox / 未知（未知 = 未获取到平台信息的房间），只作用于已有结果；不看开启跨平台时固定为
Steam + 未知并禁用。**任务**面板按显示名把
同名哈希合并成一项，不再有排除模式。任务名表已按游戏本体官方简中本地化重新同步（官方文本无变化）；文本 ID
`5b633ea7` 在游戏文件里仍没有中文条目，其名称取自上游 V35（**中和异常遗物**），以后游戏补了官方文本仍以官方为准。

筛选行是一整行两组，组间一条细线：能展开的（星球、战线、扫描、难度、任务、地图、变种、平台、地区、标签、预设）和五个
toggle 按钮（公开房 / 有会话 / 未满员 / SOS / 跨平台，完整含义在悬停提示里），最右侧是黄色的**刷新**。
**战线**菜单列出三个种族及当前结果里的房间数，勾选后立即缩小列表，不触发扫描。**星球**选择器
（可搜索，**全选 / 反选**只作用于搜索后可见的行）让扫描只向 Steam 要这些星球；不挑星球时，
**扫描**滑块决定每战线扫几个最热闹的星球（5–15，默认 5），拖动时就显示大致耗时；只有读不到
星球表时才回落到一次全球列表。**任务**、**地图**、**变种**和**地区**筛选只作用于已有结果、不重新扫描。地区沿用上游实现：
Steam 的七个地区（AS / NA / EU / OC / SA / ME / AF）共用一个可搜索、可全选 / 反选的菜单，项旁是当前
结果里的房间数；过滤发生在房间数据读出之后，不会写进 Steam 查询。
变种表的中文取自游戏本体官方简中本地化（从游戏数据文件提取，非转译），并补上上游数据尚未收录的
2026 年末两个虫族变种：**腐蚀变种**（Caustic Strain，效果 1430/1431）与**毒瘴变种**（Noxious Strain，效果 1433/1434）。
打开插件即自动刷新（同上游）；Steam 未启动时列表区域会直接说明。
分区 → 星球菜单显示实时在线人数：分区名旁是分区合计，星球旁是各自人数，有人时以暖黄标出，
分区与星球都按人数从多到少排列；后台定时器保持人数新鲜，未扫描前菜单也是准的。
上游 V31/V32 增补：任务名表补上 7.2.0 补丁新增的七个哈希；地图类型 3 改叫**特大城市 / Megacity**
（7.2.0 给的名字，旧数据里是“城市 / City”）。名表不认识的哈希按大厅包里的**主目标**命名（上游的兜底
逻辑，共 28 个主目标），这类行里的名字以*斜体*显示，悬停写明“按主目标推断”，推导出来的名字不会冒充
名表里的名字。当前结果里出现名表和主目标都认不出的任务时，筛选行**任务**与**地图**之间会多出
**命名未识别任务（N）**按钮：它向管理器的输入框要一个名字（有多个未知任务时先给一张哈希卡片），名字写进
`mission_names_custom.json` 并立刻应用到行上；该文件随插件升级保留，以后游戏新增的任务就能按玩家
自己的名字读出来。名字按输入时的语言保存，另一种语言也同样显示。
**预设**把这些条件
（星球、战线、难度、开关、任务名、标签筛选、地区、排序）连同名字存起来，一键套回；存在管理器设置目录下插件自己的文件夹里的
`presets.json`。每个名字独占一行，**载入**与**删除**就在同一行右侧——预设再多也只占“每套一行”，
不随动作数量翻倍。

**刷新**时在窗口底边显示一条细进度条：它独立于内容排版，所以无论是否正在扫描，「加入」所在的一行都保留 18px 的下边距。
当前阶段和正在做的事（例如"当前：玛尔特 · Steam 正在返回房间列表"）合成「加入」左侧的一组信息，不再把按钮挤到贴底。
有真实计数时（星球扫描）填充会平滑过渡到新宽度；没有计数时，一小段黄条从左边淡入、穿过进度条、到右边淡出，
不会撞到边距再反弹。界面不再显示百分比；只有星球扫描有真实计数，其余阶段用流动光带表示，不编造百分比。

**加入**在右下角（也可双击行、回车）：只做一件事——打开 `steam://joinlobby/553850/<大厅>/<房主>`。
游戏没运行时，Steam 自己会用 `+connect_lobby <大厅>` 启动游戏，游戏启动过程中直接进房；这正是 Valve 文档里
的邀请流程（`+connect_lobby` 也是社区用来跳过《绝地潜兵2》过场动画的启动参数）。**先启动游戏再发 join 是行不通的**：
客户端会以为游戏已在运行，改走“运行中游戏回调”，而那个进程的 Steamworks 还没起来，请求就丢了。

延迟列现在是**每个房间一个值**，带 `≈` 标记。大厅把房主位置写在键 22/23 里（经度、纬度 ×100，
`-12230/3754` 是旧金山，`11415/2224` 是深圳），所以同一区域、不同城市的房间能区分开。
显示的数字是**根据这个房主坐标和本机位置推算的**：以 Steam 实测的该区域最近中继延迟为基准，
按两地距离增减。房主公布的坐标相同，数值自然相同——大厅不公布房主 IP，这不是到房主的实测往返，
`≈` 就是"地理估算"的标记，不冒充实测值。
列头写作**中继**并在悬停提示里讲明：这是到大厅所在地区 Steam 中继的延迟，**不是**游戏里显示的你到房主的
P2P 往返延迟，两者不能对比。加速器加速的是游戏进程，不是独立的扫描进程或 Steam 客户端；
开关加速器不会改变这一列。

短命的扫描进程在 Steam 会话仍开着时调用 Steamworks `ISteamNetworkingUtils`
（`InitRelayNetworkAccess`、`GetDirectPingToPOP` / `GetPingToDataCenter`、`GetPOPList`），把区域实测值随扫描结果带回。
本地 TCP 握手或加速器在本地先 accept 连接都造不出 0/1ms 的假值。本机位置来自每周最多一次的缓存查询
（`ipinfo.io`，失败则 `ipwho.is`），存在 `location.json`；两个服务都不可用时退回纯区域实测值。
如果加速器改变了你的公网出口 IP，估算会偏移——`≈` 就是提醒。

Steam 没测到的区域才回退到原项目的办法：对 `sdr_pops.json` 节点做 ICMP 探测，缓存五分钟，在管理器进程里进行。
如果检测到加速器（奇游或其他 TUN/TAP）的**虚拟网卡**已启用，这个兜底探测会以该网卡的地址为源地址发出，
从而走加速线路；探测无应答时回退默认路由。网卡在插件加载时识别，请先开加速器再打开大厅浏览器。
已彻底移除按进程名伪装的 Winsock 探测：插件不会再写入或以 `Helldivers2.exe` 为名运行任何文件。

**平台**列用的是原项目的 PlayFab 查询：跨平台房间用 PlayFab 实体 id 标识房主（大厅键 3），该 id 的公开资料对象
`testament_backing_platform` 给出 0=PlayStation、1=Steam、4=Xbox（`testament_platform_user_name` 顺带补上房主名）。
关闭跨平台的房间本身就是 Steam 房，不做查询。查询在扫描进程 **关闭 Steam 会话之后**进行（需要的 Steam 票据在关闭前
取好，票据不会随会话失效），每次扫描最多八秒，答案在 `platforms.json` 里保留 30 分钟。**隐私**列是大厅自己的键 19：
公开 / 好友 / 私密。

窗口说的是 **HD2QD 自己的语言**：管理器打开窗口时会给出语言标签，插件还会读它的设置文件（`gui.json` 的
"lang"），所以在管理器里改过语言之后再打开的窗口会跟着变。没有语言按钮，也不提供本窗口单独的语言选择。

插件自带一个图标（`src/app.ico`：管理器配色下的“深空带环行星”），管理器用它画插件卡片上的 20×20 图标，
也用作标题栏按钮的内容——但**标题栏按钮只给官方清单里的插件**（`PluginFiles.HasButton` 要查 `OfficialOf`），
从文件添加的插件只有卡片图标，没有标题栏按钮。

窗口用的是管理器自己的主题，不是 WPF 默认控件：`Ground900`/`Ground700` 的底与卡片、`Ghost` 与
`Primary` 按钮、`ToggleChip` 四个开关、隔行底色与选中行黄底、细窄深色滚动条。主题优先取运行中的
管理器（`Application.Current.TryFindResource`）；`Ui.xaml` 是同一套样式写明颜色的副本，供非管理器
绘制时使用（测试窗口、旧版管理器）。内容区不再自己刷底色：直接透出管理器标签页（或窗口宿主）的
`Ground900`，这样 Quick Deploy 0.25 的亚克力纹理能透上来，不会被第二层底色盖成中间发黑。

### 星球表与它的限流

`api.helldivers2.dev` 限制 **每 10 秒 5 次**，并在每个响应里写明（`X-RateLimit-Limit`、`X-RateLimit-Remaining`，
429 时给 `Retry-After`）。一次扫描只需要一次请求，插件最多**每五分钟**请求一次：星球表存在 `planets.json` 里，
刷新与重启都复用，这五分钟内的刷新完全不碰接口。真的吃到 429 就按 `Retry-After`（没给就 60 秒）等满，
状态栏写明本地恢复时间，而不是重试到更长的封禁：

> 12 个星球上共 465 个房间。· 星球表被限流，约 07:51:27 后恢复；本次用上次读到的星球表。

星球表在管理器里读、不在扫描进程里读，所以扫描本身除 Steam 外不发任何请求。

扫描结果现在**逐星球出现**：每个星球的大厅数据一返回，这个星球的房间就加进列表，不再等到全部
结束才一次性显示。因此前几行会明显更早出现——扫描进行中列表持续生长，进度条照常推进。代价是
**扫描全部完成可能更慢**，因为每个星球都要先等自己的大厅数据返回才显示。**平台**列刻意留到最后、
等所有房间都到齐后才填，所以扫描过程中这一列暂时为空，完成时一次补齐。

## 安装

**独立运行：**从 release 取 `HD2QD.LobbyBrowser.exe` 直接运行。单文件，不需要管理器、旁边不需要
DLL。标题栏和边框由程序按插件同款主题自绘，没有 Windows 原生标题栏和状态栏；界面与插件完全相同，
共用同一份设置（`%LOCALAPPDATA%\HD2QD.LobbyBrowser`）；没有 HD2QD 可读时按 Windows 显示语言取中英文，
同样没有语言按钮。

**作为插件：**

1. 自行构建（见下），或从 release 取 `HD2QD.LobbyBrowser.dll`。
2. 在 HD2 Mod Quick Deploy 的**插件**页（齿轮旁的拼图按钮）点“添加插件…”，或
   `hd2qd plugin-add <文件>`。
3. 需要管理器 0.27.0 以上（插件 Api 2）、Steam 客户端已登录、已安装《绝地潜兵2》——扫描在管理器
   用 `host["run_command"]` 启动的子进程里进行，由它加载游戏自带的 `steam_api64.dll` 与 Steam
   客户端通信（管理器本身不加载，见下）。0.27.0 之前的管理器没有 `run_command`：窗口照常打开，
   扫描处改为提示所需版本。

## 为什么扫描放在另一个进程里

Steam 会把**任何**为某个 App ID 初始化 Steamworks 的进程当作该游戏的一部分：库里显示“运行中”，
点“停止”（或游戏内关闭）时，它认识的那些进程会被一起结束。HD2LobbyBrowser 自己初始化了
Steamworks，所以关游戏时它也被关掉了。

插件运行在管理器的进程里，同样的调用会把 **HD2 Mod Quick Deploy 自己**写进那份名单——于是关游戏
就连带关掉管理器、正在进行的部署和这个窗口。

所以管理器不碰 Steamworks：扫描放在一个独立进程里——从 Quick Deploy 0.27.0 起，管理器的
`host["run_command"]` 会把本插件的 `scan` 命令交给管理器自己的程序、以无窗口方式再起一份来执行。
DLL 不内嵌任何程序，也不向磁盘写任何程序。被 Steam 认作《绝地潜兵2》的是这个扫描子进程，它只活
一次扫描：最坏情况是点“停止”时这次扫描被结束，再点刷新就重来。独立版同理：它用 `--scan` 参数
重启自己。

**扫描期间 Steam 仍会把游戏显示为“运行中”**，大约十秒。这是“初始化 Steamworks”这个动作本身的含义——
大厅列表没有只读通道（Steam 挂机工具正是靠这一点让游戏看起来在运行）。能选的只有两件事：会话活多久、
由谁承担后果。所以会话只覆盖取大厅的那几秒——星球表在启动 Steam 之前就读好了——而被“停止”结束的
永远是扫描进程，不是管理器。刷新的悬停提示写明了这一点；这样被结束的扫描只会显示一行说明，而不是
Steam 自己那串 breakpad 文本。

## 读写与联网

- **读**：`HKCU\Software\Valve\Steam`（`SteamPath`）与 `libraryfolders.vdf`，只为找到游戏
  `bin` 目录里的 `steam_api64.dll`（也可用环境变量 `HD2_STEAM_API` 指定）。随后通过该 DLL 读取
  Steam 的公开大厅列表与大厅数据。不读游戏进程、不读内存、不改游戏文件。
- **写**：都在管理器设置目录 `%USERPROFILE%\.hd2-mod-cli\lobbybrowser` 下：`presets.json`（玩家保存的预设）、`scan.json`（每战线扫描星球数）、
  `planets.json`（上次的星球表与限流冷却）、`war_effects.json`（当前战争的星球效果，供变种菜单用，
  含战争 id 与读取时间）、
  `platforms.json`（PlayFab 给出的房主平台及时间）、`location.json`（本机大致经纬度，用于房间延迟估算，
  每周最多查一次）、`mission_names_custom.json`（玩家给名表不认识的任务起的名字，形如
  `{"zh":{"<哈希>":"<名称>"},"en":{...}}`）——删掉这一个文件只会丢掉玩家自己起的名字，行内名字回落到
  名表、主目标推断或 `未知`。首次扫描还会删除 1.11.0 留在该目录的 `HD2QD.LobbyBrowser.Helper.*.exe`。不写日志。
- **联网**：本机 Steam 客户端（本地）；`https://api.helldivers2.dev/api/v1/planets`（星球表，最多每五分钟一次，
  带该接口要求的标识头）；PlayFab 的 `974a9` 标题（`https://974a9.playfabapi.com`）查房主平台——用 Steam 票据
  登录，每个跨平台房主一次资料请求；`ipinfo.io`（失败则 `ipwho.is`）查本机大致位置，每周最多一次；
  Steam 中继网络本身（Steam 自测各 POP 的延迟）；以及 `sdr_pops.json` 里的中继 IP——仅在 Steam
  未提供测量时用 ICMP 兜底。

## 未移植

预设的“只存一套”行为（这里存多套并各自命名）、“进不去的房”黑名单、全局热键、程序自身的更新器：
插件由管理器加载，随管理器与 DLL 更新。

## 构建

```
build.bat            :: 或：dotnet build src\HD2QD.LobbyBrowser.csproj -c Release
```

`release\HD2QD.LobbyBrowser.dll` 是插件，`release\HD2QD.LobbyBrowser.exe` 是同一窗口的独立程序：
两者均为单文件、.NET Framework 4.8，旁边不需要任何其他文件，也都不带自己的程序——插件的扫描跑在
管理器的 `run_command` 子进程里，独立版用 `--scan` 重启自己。
`tests\Verify.exe <dll>` 按
[docs/plugin-authors.md](https://github.com/ahe-meow/hd2qd-plugins/blob/main/docs/plugin-authors.md)
检查契约；`--offline` 跳过真实扫描（仍会让扫描命令拒绝一个坏请求，不碰 Steam），`--window` 打开窗口并写出 `window.png`。
