# Product

<!-- impeccable:product-schema 1 -->

## Platform

adaptive

## Users

Helldivers 2 players using HD2 Mod Quick Deploy (HD2QD) who want to choose a public lobby instead of the game's random matchmaking. They open the browser as a tab in the manager, scan a dense table, compare a few rows, and act with Join. The UI must stay readable at a glance and never hide that primary action.

## Product Purpose

List the public Helldivers 2 lobbies with the facts needed to choose one — planet, front, difficulty, players, mission, region, SOS, relay latency, host, age — and join the chosen lobby. Success means the player sees the relevant lobbies quickly and can join without leaving the manager.

## Positioning

Based on QLongYan's HD2LobbyBrowser — 基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改 — adapted as an HD2QD plugin. Upstream-derived parts follow the HD2LobbyBrowser 二创与分发许可 v1 (`LICENSE`); this plugin's own additions remain MIT (`LICENSE-MIT.txt`). It asks Steam for lobbies planet by planet in a short-lived scan process rather than making one worldwide query, keeps filter choices across sessions as presets, and uses Steam's own lobby invitation URI to join. The game's matchmaking offers no equivalent choice.

## Operating Context

- Opens as a tab of the HD2QD manager (0.27.0 and later); the single-file program opens it in its own window. A manager before 0.27.0 opens the window but says the scan needs 0.27.0.
- Opens idle; the player clicks Refresh. The Steam client must be running and signed in.
- A scan opens a brief Steam session, so Steam shows Helldivers 2 as running for those seconds and then stops showing it.
- Settings and presets live as JSON files in the plugin's folder in the manager's settings directory (`presets.json`, `scan.json`, `planets.json`, `war_effects.json`, `platforms.json`, `location.json`, `mission_names_custom.json`).
- English and Simplified Chinese are both shipped; the manager supplies the active language.
- The manager's own theme is the visual authority. The plugin is a tab and reuses the manager's ground and acrylic texture instead of painting its own.

## Capabilities and Constraints

- Windows native WPF plugin targeting .NET Framework 4.8; `adaptive` is the closest allowed Platform value, not a claim of a mobile form. There is no iOS or Android build.
- Join uses only `steam://joinlobby/553850/<lobby>/<host>`; direct game launch and the EAC route were tested and rejected.
- The community planet API is limited to 5 requests per 10 seconds and reports its own headers; the table is cached for 300 seconds, with the game's WarSeason status as fallback.
- Front ordering is Terminids (终结族) → Automatons (机器人) → Illuminate (光能族).
- The scan process communicates with the manager as JSON lines on stdin/stdout: one room batch per planet while scanning, then one final metadata line.
- HD2QD community certification: upstream Requirement 5 forbids a plugin to embed a program, and this plugin embeds none — no `.exe`/`.dll` resource and no run-time `Assembly.Load`.
- The scan runs in a process of its own: from Quick Deploy 0.27.0, `host["run_command"]` runs the plugin's `scan` command in the manager's own program started again without a window; the stand-alone build restarts itself with `--scan`. Steam's Stop ends that child, not the manager.
- Planet-level variant names in Simplified Chinese come from the game's own localisation data, not paraphrases.
- Mission and map-type data follow upstream V31: the tables carry the seven hashes of game patch 7.2.0, and map type 3 is Megacity / 特大城市.
- Host tags replace upstream V34/V35's single-slot follows: a shared library of at most 30 coloured tags, each host carrying up to 10 ordered tags in `tags.json`; an old `follows.json` is migrated on confirmation and deleted. Mission filtering groups hashes by display name without exclude mode; crossplay is a three-state button beside SOS. Deliberate deviation from upstream parity — `docs/adr/0001-host-tags-replace-follows.md`.
- Mission names: a hash the tables do not know is named from the packet's primary objective — upstream's 28-objective fallback — shown in italic and marked as an inference; a mission neither source names can be named by the player, and that name is saved in `mission_names_custom.json` for both languages and kept across updates.
- Estimate and relay columns are labelled as estimates: the lobby publishes a host coordinate, not a host IP, so no measured host P2P latency exists.
- Themes, tokens and control styles come from the manager (`Ground900`/`Ground700`, `Grid`, `Ink`, `Muted`, `Yellow`, `Blue`; Ghost/Primary/Chip/Tick). No parallel palette or style set.
- Short labels carry tooltips; the primary Join action stays visible; reduced-motion settings are respected.

## Brand Commitments

- Name: HD2QD Lobby Browser. Based on QLongYan's HD2LobbyBrowser — 基于 QLongYan 的大厅搜索器（HD2LobbyBrowser）修改; credited in docs, release pages and the UI, with the full upstream license in `LICENSE` and no claim of being official or by the original author. Commercial use requires prior written authorization from QLongYan.
- Voice: industrial, utilitarian, game-console — concise and confident, no decorative flourishes.
- Feature parity with upstream V26–V35 is an explicit commitment; names and data come from upstream or the game, not invented copy. Parity includes naming a mission no table knows: inferred from its primary objective (labelled as such) or typed in by the player and kept locally.

## Evidence on Hand

- `README.md` documents every shipped behavior, the join mechanism, the rate-limit work, the relay/ping distinction and the uptime of each cache.
- `.impeccable.md` records users, brand personality, aesthetic direction and design principles already in use.
- `docs/window.png`, `docs/presets.png` and `release/standalone.png` are real captures of the shipped interface.
- `tests/Verify.cs` is a live executable contract suite over the built DLL, source files and language files.
- No testimonials, analytics, customer list or measured host-latency data exist; future work must not fabricate them.

## Product Principles

- The player chooses the lobby; never replace that choice with automatic matchmaking or a hidden action.
- Label estimates as estimates. Never present a relay-ping or latitude-derived number as a measured round trip to the host.
- Follow the manager's theme and window identity; the plugin is a tab, not a separate product surface.
- Keep every filter and its current state discoverable, and preserve chosen settings across restarts.
- Preserve upstream feature parity and its credit.

## Accessibility & Inclusion

- English and Simplified Chinese are complete, equal-language surfaces.
- Reduced-motion settings simplify animation without removing information.
- Short labels in the filter row carry full-sentence tooltips.
