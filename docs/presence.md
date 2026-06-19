# Presence

Presence answers two questions for everyone in a case room: who is here, and who is editing.
It's the kind of feature that looks trivial until a connection drops without a clean
disconnect — then "who is here" quietly fills up with ghosts. LiveBoard leans on Redis TTLs
so presence is self-healing rather than something that needs perfect disconnect handling.

## What's tracked

- **Online users** — the connections a user currently has, per org.
- **Case viewers** — who is viewing each case, and how many connections each viewer has (so a
  user with two tabs counts once but doesn't disappear when they close one).
- **Editing** — who is actively editing a case, surfaced as an "editing" indicator and used by
  the conflict flow.

`PresenceTracker` exposes these through `IPresenceTracker`, with a Redis implementation for
the real multi-instance path and an in-memory one for single-instance runs and tests.

## Redis keys

All case-scoped keys are namespaced by org and case so they line up with the room naming:

| Key | Holds | TTL |
|-----|-------|-----|
| `liveboard:conn:{connectionId}` | connection → user, org, display name | 90s |
| `liveboard:conn:{connectionId}:cases` | the cases this connection has joined | 90s |
| `liveboard:org:{orgId}:case:{caseId}:viewers` | the set of viewer user IDs | 90s |
| `liveboard:org:{orgId}:case:{caseId}:viewer:{userId}:connections` | that viewer's connections | 90s |
| `liveboard:org:{orgId}:case:{caseId}:editing:{userId}` | the editing marker | 15s |

The connection keys are flat because a connection ID is already globally unique; everything
case-scoped carries the org prefix.

## Why the TTLs

The two TTLs encode how forgiving each signal should be:

- **90 seconds for presence.** Hub activity refreshes it, so an active viewer stays present.
  If a connection dies without a clean disconnect, its keys expire within 90 seconds and the
  viewer drops off on their own — no dangling "online" state, no reliance on the disconnect
  handler firing.
- **15 seconds for editing.** Editing is a stronger, more time-sensitive claim, refreshed by
  `EditingHeartbeat`. A short TTL means a crashed or distracted editor's lock clears fast, so
  the indicator doesn't block other people on a stale claim.

## Cleanup and broadcast

On a clean disconnect, the hub removes the connection from the user and case sets, drops the
viewer when their last connection leaves, and broadcasts `PresenceChanged` to the room. On an
unclean disconnect, the TTLs do the same job a little later. Either way the room converges on
the correct viewer set; the difference is only how quickly. See
[ADR 0004](decisions/0004-presence-tracking-strategy.md).
