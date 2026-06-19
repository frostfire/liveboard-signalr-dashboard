# 0004 — Presence tracking strategy

## Status

Accepted

## Context

Presence — who's viewing a case, who's editing — has to be correct across multiple instances
and has to survive connections that die without a clean disconnect. The naive approach (an
in-memory set per instance, updated on connect/disconnect) fails on both counts: it's
per-instance, so it can't see viewers connected elsewhere, and it leaks "ghost" viewers
whenever a disconnect handler doesn't fire (crash, network drop, killed tab).

## Decision

Track presence in **Redis with short TTLs**, keyed by org and case, behind an
`IPresenceTracker` interface.

- Connection state, case viewers, viewer connection counts, and editing markers all live in
  Redis under the org-scoped prefix `liveboard:org:{orgId}:case:{caseId}:…` (with flat
  `liveboard:conn:{connectionId}` keys for per-connection state). This makes presence shared
  across instances, consistent with the room naming and the backplane's key scheme.
- **Presence keys carry a 90-second TTL**, refreshed by hub activity. **Editing markers carry
  a 15-second TTL**, refreshed by `EditingHeartbeat`.
- A clean disconnect removes the connection from the user/case sets, drops the viewer when
  their last connection leaves, and broadcasts `PresenceChanged`. An unclean disconnect is
  handled by TTL expiry doing the same cleanup a little later.
- `IPresenceTracker` has a Redis implementation for the real path and an in-memory one for
  single-instance runs and tests.

## Consequences

- Presence is self-healing. Correctness no longer depends on the disconnect handler always
  firing — the worst case is a viewer who lingers for up to 90 seconds after a hard drop, then
  disappears on their own. No ghost viewers accumulate.
- The two TTLs encode intent: presence is forgiving (90s) so brief blips don't flicker a
  viewer in and out, while an editing claim is short (15s) so a crashed editor doesn't block
  others on a stale lock.
- Viewer counts per connection let a user with multiple tabs count once and not vanish when
  one tab closes.
- Presence is eventually consistent, not instantaneous, under unclean disconnects — bounded by
  the TTL. For collaboration awareness that's the right trade; presence is a hint, not a
  guarantee, and the conflict flow ([ADR 0005](0005-live-conflict-resolution-ux.md)) doesn't
  rely on it for correctness.
