# Official Helldivers 2 live API — published limits and terms research

**Date:** 2026-12-03 (UTC)
**Scope:** `https://api.live.prod.thehelldiversgame.com/api/WarSeason/{id}/status` and sibling
official endpoints under that host, as used by `src/Live.cs` (war-season status fallback).
Secondary check: the community endpoint `https://api.helldivers2.dev/api/v1/planets`.
Research only — no production code changed.

## Question

Does the official live API publish any connection limit, request rate limit, quota,
terms-of-use restriction, or rate-limit response headers? Community sources are used
only as labelled corroboration; the main focus is first-party/primary evidence.

## Method — what was searched

1. **Live header probes** of the official endpoint and sibling endpoints (`curl -D -`,
   GET/HEAD, 200/400/405, plus `/robots.txt`, `/`, `/openapi.json`, `/swagger*`).
2. **First-party documents:** official Arrowhead/Playstation support and developer pages,
   the Steam-hosted `HELLDIVERS 2 EULA`, and the API host itself for self-published docs/policy.
3. **Web searches** for official API documentation, rate limits, quotas, terms of use,
   and official maintainer statements (including a `site:arrowhead.games` search).
4. **Community API's own documentation** (`helldivers-2/api` README and its OpenAPI mapping of
   the official API) — read only to confirm the documented 5/10 s rule and to check whether it
   quotes any official restriction. Labelled *secondary* throughout.

## Findings — official endpoint

### 1. No rate-limit / quota headers in any observed response (primary evidence)

Live probe, 2026-12-03 00:32–00:35 UTC, request headers `Accept-Language: en-US`,
`User-Agent: HD2QD.LobbyBrowser` (same stack the plugin uses):

```
GET /api/WarSeason/801/status -> HTTP/1.1 200 OK
Date: Thu, 03 Dec 2026 00:32:40 GMT
Content-Type: application/json; charset=utf-8
Transfer-Encoding: chunked
Connection: keep-alive
Server: Kestrel
Request-Context: appId=cid-v1:0fa09de9-ccd0-42fd-bc64-8656cfd12f6c
st: 1796257960
```

Observed status/header sets:

| Request | Result | Rate-limit / quota / ToU headers |
|---|---|---|
| `GET /api/WarSeason/801/status` | `200 OK` | none |
| `GET /api/WarSeason/current/WarID` | `200 OK` | none |
| `GET /api/NewsFeed/801` | `200 OK` | none |
| `GET /api/WarSeason/999999/status` | `400 Bad Request` | none |
| `HEAD /api/WarSeason/801/status` | `405 Method Not Allowed`, `Allow: GET` | none |

Every response carried only `Date`, `Content-Type` (where a body exists),
`Transfer-Encoding`/`Content-Length`, `Connection: keep-alive`, `Server: Kestrel`,
`Request-Context: appId=cid-v1:0fa09de9-ccd0-42fd-bc64-8656cfd12f6c`, and the game-time
header `st`. No `X-RateLimit-*` / `RateLimit-*` / `Retry-After` / `X-Quota-*` / terms/legal
header on any status code. (The leading `HTTP/1.1 200 Connection Established` line is the
local CONNECT proxy tunnel, not the API response.) Source: direct curl probe of the URLs above.

### 2. No first-party docs, policy or SDK at the API host (primary evidence)

| URL | Result |
|---|---|
| `https://api.live.prod.thehelldiversgame.com/` | `404 Not Found` |
| `https://api.live.prod.thehelldiversgame.com/robots.txt` | `404 Not Found` |
| `https://api.live.prod.thehelldiversgame.com/openapi.json` | `404 Not Found` |
| `https://api.live.prod.thehelldiversgame.com/swagger` | `403 Forbidden` (`Server: Microsoft-Azure-Application-Gateway/v2`) |
| `https://api.live.prod.thehelldiversgame.com/swagger/v1/swagger.json` | `403 Forbidden` (same gateway) |

Source: direct curl probe. No documentation, robots policy, or terms endpoint is published
by the API itself.

### 3. No official documentation, rate limit, quota or terms statement found

Web searches for official API docs / rate limits / terms of use, a `site:arrowhead.games`
search, and the official support pages
(`https://www.playstation.com/en-us/support/games/helldivers-2-support/`,
`https://www.playstation.com/en-us/games/helldivers-2/community-and-support/`) surfaced no
Arrowhead developer-API documentation, no published numeric limit, and no maintainer
statement about third-party use of `api.live.prod.thehelldiversgame.com`.

The first-party game EULA
(`https://store.steampowered.com/eula/553850_eula_0?l=english`, "Software EULA",
"Last Updated: June 2024") contains **no API-specific terms**. Its only `api` string is
Steam's own page config (`WEBAPI_BASE_URL: https://api.steampowered.com/`), and its
restriction reads "reverse engineer, decompile, or disassemble the Software or required
middleware (such as anti-cheat software)" — i.e. it addresses the game software, not the
live API. Do not infer API permission, or an API prohibition, from it.

### 4. Secondary corroboration — the community project says the official API is undocumented

The `helldivers-2/api` README (community, **not** first-party) states that its project is
"**not** an officially endorsed API and is in **no** way affiliated with ArrowHead studios",
that its OpenAPI file for the official API is only "An OpenAPI mapping of the official
Helldivers API", and that users are "strongly encourage[d] ... to use the `/raw` endpoints of
the community wrapper instead of accessing the ArrowHead API directly, as it puts additional
load on their servers". Sources:
`https://github.com/helldivers-2/api/blob/master/README.md`,
`https://helldivers-2.github.io/api/openapi/Helldivers-2-API_arrowhead.json`.
The latter spec lists seven official paths (`/api/WarSeason/801/Status`,
`/api/WarSeason/801/WarInfo`, `/api/Stats/war/801/summary`, `/api/NewsFeed/801`,
`/api/v2/Assignment/War/801`, `/api/v2/SpaceStation/War/801/{index}`,
`/api/WarSeason/current/WarID`) and contains **no** rate-limit, quota, 429, `Retry-After`,
terms or licence text. This is a community request to reduce load, not an official rule.

## Secondary check — community endpoint's own documented rule

The community API's own README, section "Rate limits", documents (exact wording):

- "Currently the rate limit is set at 5 requests/10 seconds. This limit will probably be
  increased in the future, and is used during the transition to our new version."
- "`X-Ratelimit-Limit` contains the total amount of requests you can make in the given timeframe"
- "`X-RateLimit-Remaining` how many requests you can still make in the current window"
- "`Retry-After` only added to 429 requests, the amount of seconds to wait before making a new request"
- `X-Super-Client` is requested ("currently not required" but "**will** be made obligatory in
  the future"), `X-Super-Contact` optional — both for contacting developers about breaking
  changes or abusive apps. Source: `https://github.com/helldivers-2/api/blob/master/README.md#rate-limits`
  and `https://github.com/helldivers-2/api/issues/94`.

A live header probe of `https://api.helldivers2.dev/api/v1/planets` from this environment did
**not** yield headers: first attempt timed out, retry returned `503 Service Unavailable`
(`server: Fly/9bb2ac9a88 (2026-11-23)`, `fly-request-id: 01M8WN3SADPAJJ39JFG0JRW3YN-lax`,
2026-12-03 00:33:56 GMT). The 5/10 s rule above is therefore confirmed from documentation,
not from observed responses. This endpoint is community-run; its rule does **not** apply to
the official host.

## What was not found

- No published official connection limit, request rate limit, quota, or concurrency number.
- No official rate-limit response header on any probed official response (200, 400, 405).
- No observed `429` from the official endpoint. No attempt was made to induce one, to avoid
  imposing load on a service with no published limits.
- No official API terms of use, developer agreement, SDK documentation or maintainer
  statement about third-party polling of the endpoint.
- No first-party documentation endpoint on the official API host.
- No live community-API headers (service returned 503 / timed out from this host).

## Practical implications for this plugin

The plugin polls `api.helldivers2.dev` at most once per 5 minutes, with a cached table and
cooldown, honours `X-RateLimit-Remaining == 0` and `Retry-After` on 429, and sends
`X-Super-Client` / `X-Super-Contact` (`src/Live.cs`). On community failure it falls back to
the official endpoint, probing up to four consecutive war IDs.

- The 5 requests / 10 seconds rule and the `X-RateLimit-*` / `Retry-After` contract are
  **community-API facts only**. At one request per 5 minutes the plugin is ~150x under that
  documented ceiling, even before caching/cooldown.
- No numeric limit should be attributed to the official API in docs or code: none is
  published, and none was observed. "No published limit" is not permission or a guarantee —
  it is simply absence of a published restriction. Do not describe the official API as
  officially supported or endorsed.
- The official fallback returns no rate-limit feedback, so adaptive backoff can only be
  generic HTTP-status handling (e.g. 429/5xx), not header-driven. The current fallback code
  treats any non-success as failure and continues to the next war ID; keep that bounded.
  A 4-ID fallback at a 5-minute cadence is negligible load, but it is unthrottled
  request-by-request and has no published budget to rely on.
- Keep polling conservative and keep the local cache/cooldown. Absence of a published
  official limit is not a reason to raise frequency on either host.
- Keep `X-Super-Client` / `X-Super-Contact` on community calls (requested by its docs, may
  become mandatory); there is no evidence the official endpoint requires or uses them.
- Since the official API is an undocumented internal endpoint, treat its availability and
  response schema as unstable and keep the community API as the primary source.

## Addendum — GitHub ecosystem evidence (2026-12-03)

A follow-up check of public GitHub source code, issues/discussions and commits is recorded in
[`github-official-api-usage.md`](github-official-api-usage.md). It does not change any finding
above; it adds the "is direct official use normal?" question. Headline points:

- Direct official-host use is real and fairly common: at least ~15 distinct public repos
  (Raycast's `helldivers2` extension, Helldivers Training Manual, Helldivers Companion iOS,
  Tidbyt/Tronbyt applets, `EdouardCourty/helldivers2-api`, `travis-stanley/Helldivers2API-NET`,
  `CrosswaveOmega/hd2api.py`, `501st-War-Room`, `Xide/hd2-dashboard`, `helldivers-2/api`'s own
  sync service, and others) call the four endpoints queried here. Every file was opened and
  quoted in the companion note; host strings in ad-block lists, MITM/capture fixtures and
  documentation-only links were excluded.
- The community wrapper `helldivers-2/api` is itself an official-host client (its
  `ArrowHeadSyncService` polls on a 10 s default interval and caches raw payloads), while its
  README still says: "we strongly encourage you to use the `/raw` endpoints of the community
  wrapper instead of accessing the ArrowHead API directly, as it puts additional load on their
  servers". Its 5 requests / 10 seconds limit applies to `api.helldivers2.dev` only.
- `helldivers-2/helldivers-2-api` does not exist (GitHub `404`); the similar repos are
  `EdouardCourty/helldivers2-api`, `CrosswaveOmega/hd2api.py` and the archived
  `travis-stanley/Helldivers2API-NET`.
- `helldivers-2/discord-bot` commented out the official URL and migrated to community APIs in
  commit `cdf131f53e41955166176d39cfd3214e66e44a14` ("no longer calling official AHG APIs");
  `501st-War-Room` explicitly treats official as its backup feed and `SkyeShade/HellForge` says
  "never Arrowhead's servers". So community-first is a clear ecosystem norm even where direct
  use is common.
- No project found publishes a numeric official limit, quota or ToU. A fresh probe of the four
  endpoints (2026-12-03 05:53 UTC) again returned `200 OK` with no `X-RateLimit-*`,
  `Retry-After` or quota header. No numeric limit is inferred from that.
- Recommendation unchanged: keep the plugin's community-first polling with official fallback,
  cache/cooldown and bounded four-ID probing; do not switch priority and do not document a
  made-up official rate limit.
