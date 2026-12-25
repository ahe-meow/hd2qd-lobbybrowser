# Host tags replace follows, ending strict parity with upstream V34/V35

The plugin committed to feature parity with QLongYan's HD2LobbyBrowser through V35, where follows are nine shared tag slots holding one host each in `follows.json`. Players asked for several coloured tags per host, tag-based filtering with import/export, and simpler mission and crossplay filters. Upstream's single-slot file cannot express that.

## Decision

- Host tags are a shared library of at most 30 tags. Each tag has a stable id, a unique name (at most 20 characters) and one colour from HD2QD's ten-colour palette (the six group colours plus red, pink, sky and lime). A host has an ordered list of at most 10 tags; the table shows the first tag with a `+N` badge.
- Tags live in `tags.json`, using the same schema as the export file. An existing `follows.json` is migrated only after the player confirms; migration converts old preset follow choices and deletes `follows.json`. No follow interface remains.
- Mission filtering groups hashes by display name and drops the exclude/invert mode. Crossplay becomes a three-state button right of SOS.
- Strict parity with upstream V34/V35 and the old `follows.json` format is deliberately dropped.

## Consequences

- Rolling back to upstream or an older build no longer reads the player's tags.
- Old follows and presets are converted once. Mission filter state and presets store display names, so saved mission names may not match after switching UI language.
- Tag filter state and presets store tag identities, so renaming or recolouring a tag is safe.
