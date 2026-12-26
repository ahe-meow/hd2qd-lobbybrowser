# HD2QD Lobby Browser

Shared vocabulary for the lobby browser plugin: the host-tag system and the filter row's terms.

## Host tags

**标签 (Tag)**:
A named, coloured entry in the shared tag library. One tag can be attached to any number of hosts. A tag has a stable identity, a name unique within the library (trimmed, case-insensitive, at most 20 characters) and one colour from the fixed ten-colour palette (yellow, blue, green, purple, orange, teal, red, pink, sky, lime); its name and colour may be changed without affecting host attachments.
_Avoid_: 关注, 标签位, 分组, 语言标签

**标签库 (Tag library)**:
The global set of tags shared by every host, capped at 30 tags whether attached or not.
_Avoid_: 关注列表, 关注文档

**房主标签列表 (Host's tags)**:
The ordered tags attached to one host, at most 10. The first tag is shown in the table's tag column as a coloured chip sized to its name (trimmed to the column width), followed by a +N count of the remaining tags when there is more than one; removing a tag from this list detaches it from that host only, not from the library.
_Avoid_: 关注, 槽位号

**房主标识 (Host id)**:
The stable key a host is tagged by: SteamID64, or `e:` followed by the PlayFab entity id for any crossplay lobby host (Steam, PlayStation or Xbox). A host whose lobby publishes neither cannot be tagged.
_Avoid_: 用户hash, hash

**标签卡片 (Tag card)**:
The card for one host opened from its tag cell: host name and host id, the host's tag list, and the add button while the host has fewer than 10 tags. Hovering or clicking the host's first tag (or the add link when the host has no tags) opens it; it stays open while the pointer is over the card, and closes shortly after the pointer leaves both the cell and the card, or on Escape or a click elsewhere.
_Avoid_: 关注菜单, 标签对话框

**移除标签 (Detach)**:
Removing a tag from one host's tag list without deleting the tag from the library. In the tag card the tag's ✕ is faint Tape Ink and two-step: the first click arms it (larger bold Tape Ink ✕), the second click detaches the tag from that host; the card stays open. The armed state resets when the pointer leaves that tag chip, when the card closes, or on Escape.
_Avoid_: 删除标签, 取消关注

**删除标签 (Delete tag)**:
Removing a tag from the shared tag library from the tag filter card's edit panel: the Delete button turns into a red Confirm delete button, and a second click deletes the tag; it disappears from every host's tag list and from the include/exclude filter selection.
_Avoid_: 删除词条, 移除标签

**标签筛选 (Tag filter)**:
The filter card for host tags. Each library tag is unselected, included or excluded; a host matches when none of its tags are excluded and, if any tag is included, at least one of its tags is included. With nothing selected or excluded every host matches; untagged hosts are hidden only while some tag is included. Selection is kept by tag identity, so renaming or recolouring a tag does not change it. The same card opens an edit panel for a tag's name and colour, and deletes a tag from the library after confirmation.
_Avoid_: 关注筛选

**标签导出文件 (Tag export)**:
A JSON document holding the tag library (each tag's id, name and palette colour) and the ordered tags of every tagged host. Importing it either merges by tag name (reusing existing tags and appending new tags to hosts) or overwrites the local library and host tags.
_Avoid_: follows.json, 关注文档

**添加面板 (Add panel)**:
The in-card state opened by the tag card's + button: a search and new-tag field over the library tags not yet on the host. Picking one attaches it at the end of the host's tag list; a typed name that matches no library tag offers creating a new tag with a palette colour and attaching it. Creating is unavailable while the library holds 30 tags; the same tag cannot be attached twice to one host.
_Avoid_: 标签下拉框, 标签选择器

**旧关注数据导入 (Upstream follows import)**:
The tag filter's Import button accepts both this plugin's tag export file and an upstream follows file (tag slot names plus host ids, including the older host array). Importing an upstream file converts its slots into tags and converts old preset follow-slot choices as well; importing the plugin's own old follows.json also deletes that file after success. A follows file on disk no longer triggers a startup prompt.
_Avoid_: 关注兼容模式, 双轨, 迁移提示

## Filters

**预设 (Preset)**:
A named set of filter choices kept across sessions. Tag choices are stored by tag identity; an older preset that stored follow tag slots is read by resolving each slot through the old tag name, and slots with no matching tag are dropped. Mission choices are stored by display name; an older preset that stored mission hashes is read by resolving each hash to its current-language name, dropping what cannot be named and ignoring excluded missions.
_Avoid_: 关注预设

**任务 (Mission)**:
The single mission a lobby runs, named in the manager's language by the mission-name tables, the primary-objective inference, or the player's own saved name. A room with no name is grouped under 未识别任务.
_Avoid_: 任务hash, 多任务

**任务筛选 (Mission filter)**:
The filter card for missions, grouping every hash that shares a display name into one checkbox item. A room matches when its displayed mission name is checked; with no name checked every room matches. There is no exclude or invert mode.
_Avoid_: 按hash筛选, 排除任务

**跨平台筛选 (Crossplay filter)**:
A three-state filter button beside the SOS switch: no filter, only crossplay-enabled hosts, or exclude crossplay-enabled hosts. Its label stays fixed and only its appearance shows the state; each click cycles the three states and filters at once.
_Avoid_: 跨平台卡片, 跨平台菜单

**平台筛选 (Platform filter)**:
The filter card for the host's platform: Steam, PSN, Xbox or Unknown, multi-select include only; Unknown collects rooms whose platform lookup gave no answer. While the crossplay filter excludes crossplay-enabled rooms, the platform filter is fixed to Steam and Unknown and cannot be changed.
_Avoid_: 系统筛选, OS 筛选

**昵称结论 (Nickname resolution)**:
Whether a host's nickname lookup has finished for the current scan: success, failure, or still pending. A host with a host id can be tagged only once its nickname conclusion is reached; a failed conclusion still allows tagging, and the tag card shows — in place of the nickname, as the list does.
_Avoid_: 名字缓存, 昵称状态
