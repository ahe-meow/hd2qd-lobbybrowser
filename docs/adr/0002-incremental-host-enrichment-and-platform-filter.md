# Host nickname enrichment streams during the scan under conservative API limits

PlayFab platform/name lookups used to run after the whole scan stopped, so crossplay host names appeared only in the final message. The plugin now takes the Steam ticket at scan start, runs PlayFab lookups in the background with 4 workers and a 10 requests/second token bucket, streams incremental `updates` lines to the window, and keeps the final `platforms` map as reconciliation. A 429 pauses everything for `Retry-After` (at least 5 seconds), halves active workers, and persists the cooldown in `platforms.json`; login failures cool down 60 seconds; definitive misses are cached 30 minutes, transient errors retry once, and stale cache entries are used when revalidation fails.

## Consequences

- Tags cover every host with a SteamID64 or PlayFab entity id (`e:`), including PSN/Xbox hosts; adding a tag waits for the nickname conclusion, while existing tags show immediately and a failed nickname shows as `—` in the card.
- The platform filter (Steam, PSN, Xbox, Unknown) stays a local row filter and never changes scan results; when crossplay is excluded it is fixed to Steam + Unknown and disabled.
- A 429 or login cooldown can leave some rooms unknown for the rest of that scan; the next scan resumes from cache and respects the persisted cooldown.
