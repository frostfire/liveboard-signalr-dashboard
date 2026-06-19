# SignalR design

LiveBoard exposes one strongly-typed hub. Keeping it to a single hub is deliberate: presence
and case events are always scoped to the same room, so splitting them across two hubs would
just double the number of connections and backplane subscriptions per user for no real
separation.

## One typed hub

`CaseHub : Hub<ICaseClient>` is mapped at `/hubs/cases`. Typing the hub against `ICaseClient`
means the server-to-client calls are checked at compile time and the contract lives in one
place, `LiveBoard.Contracts.Realtime`, shared in spirit with the TypeScript client.

Server-to-client (`ICaseClient`):

| Method | When |
|--------|------|
| `CaseUpdated(CaseSnapshot)` | A case's current state changed, or a recovering client needs a baseline. |
| `CaseTransitioned(CaseTransitionedMessage)` | A status transition (`from` → `to`). |
| `PresenceChanged(PresenceChangedMessage)` | The set of viewers/editors for a case changed. |
| `EditConflict(EditConflictMessage)` | A change has made the caller's in-progress edit stale. |
| `RecoveryEvents(IReadOnlyList<CaseRealtimeEvent>)` | The replay of events a client missed. |

Client-to-server (`CaseHub`):

| Method | Purpose |
|--------|---------|
| `JoinCase(caseId, lastEventId?)` | Join a case room; if a cursor is supplied, catch up first. |
| `LeaveCase(caseId)` | Leave a case room. |
| `CatchUp(caseId, lastEventId)` | Replay events after a cursor without re-joining. |
| `JoinPresence(caseId)` / `LeavePresence(caseId)` | Be present on a case without the full event subscription. |
| `EditingHeartbeat(caseId)` / `StopEditing(caseId)` | Maintain / clear the "editing" indicator. |

The presence methods live on the same hub. `JoinCase` implies presence, but the explicit
presence methods let a client be a viewer without committing to recovery semantics.

## Rooms

The group convention is `org-{orgId}:case-{caseId}`. The org prefix matters: case IDs are not
guaranteed unique across tenants, and scoping the group name by org guarantees no cross-tenant
fan-out even if two organizations ever share a case ID. The Redis presence and recovery keys
use the same `org:{orgId}:case:{caseId}` scoping so the naming is consistent everywhere.

## Cursors are opaque strings

The recovery cursor — `eventId` on messages, `lastEventId` on `CaseSnapshot`, the argument to
`JoinCase`/`CatchUp` — is a **string**, not a numeric counter. It maps directly onto a Redis
Stream ID, which is what backs recovery; introducing a parallel app-assigned integer sequence
would mean keeping a second identifier monotonic across instances, which is exactly the
problem Redis Streams already solve. The client treats the cursor as opaque and never parses
it. (The in-memory store used in tests mimics the same `millis-sequence` string shape, with a
zero-padded sequence so ordinal comparison matches chronological order.)

## Message targeting

- `CaseUpdated`, `CaseTransitioned`, and `PresenceChanged` are **group-targeted** to the case
  room — everyone viewing the case gets them.
- `EditConflict` is **user-targeted**: it's tied to one user's stale edit attempt, so only
  that user is notified. Conflict-relevant changes that everyone should see are carried by the
  group `CaseUpdated` instead.
- `RecoveryEvents` is **caller-targeted**, sent only to the connection that asked to catch up,
  before normal group delivery resumes.

## Authorization

The hub requires an authenticated connection (`[Authorize]`), and the handshake reads the JWT
from the `access_token` query parameter on `/hubs` paths — the standard SignalR pattern, since
a browser WebSocket can't send an `Authorization` header. The server derives `userId` and
`orgId` from the token's claims; it never trusts a client-supplied identity.

Every room join is authorized **before** the connection is added to the group: `JoinCase`,
`JoinPresence`, `EditingHeartbeat`, and `CatchUp` all call `ICaseAccessService` first, and an
unauthorized attempt throws `HubException` without ever adding the connection. There is no
path where a client lands in a room it isn't allowed to see. See [security.md](security.md).
