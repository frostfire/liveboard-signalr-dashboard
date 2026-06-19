# Architecture

LiveBoard is a real-time layer that sits beside CaseFlow, not in front of it. CaseFlow owns
cases and their lifecycle; LiveBoard's job is to tell connected users what's happening to a
case *right now* and to coordinate concurrent viewers and editors. It deliberately holds as
little state as it can get away with.

## System boundaries

```
        ┌─────────────┐        events         ┌──────────────────────────┐
        │  CaseFlow    │  ───────────────────► │  LiveBoard API (N copies) │
        │  (cases,     │   ICaseEventSource    │  SignalR hub + endpoints  │
        │   the truth) │                       └────────────┬─────────────┘
        └─────────────┘                                     │
                                              backplane,     │  WebSocket
                                              presence,      │  (SignalR)
                                              recovery       ▼
                                          ┌────────┐   ┌──────────────┐
                                          │ Redis  │   │  Browsers     │
                                          └────────┘   │ (React app)   │
                                                       └──────────────┘
```

- **CaseFlow** is upstream and authoritative. LiveBoard reads change events from it through
  the `ICaseEventSource` seam and never writes case data of its own.
- **The LiveBoard API** runs as one or more identical instances. Each terminates SignalR
  connections, authorizes room joins, and fans events to the connected clients. Instances
  share nothing directly — they coordinate only through Redis.
- **Redis** is the connective tissue: the SignalR backplane, the presence store, and the
  per-room recovery streams all live there, separated by key prefix.
- **The browser** runs the React app and one SignalR connection managed by the connection
  manager in `web/src/realtime`.

## Runtime components

| Component | Responsibility |
|-----------|----------------|
| `CaseHub` (`/hubs/cases`) | The one typed hub. Join/leave rooms, presence methods, catch-up. |
| `ICaseEventSource` | Where change events come from — `FakeCaseEventSource` or `HttpCaseEventSource`. |
| `ICaseEventConsumer` | Ingests a source event, appends it to the recovery stream, and fans it to the room. |
| `IPresenceTracker` | Who is connected, who is viewing each case, who is editing. |
| `IRecoveryStore` | The per-room event stream and the "read after this cursor" replay. |
| `ICaseSnapshotStore` | The latest snapshot per case — the baseline a recovering client falls back to. |
| `ICaseAccessService` | Authorizes that a caller's org may join a given case room. |

Each of these has a Redis implementation (used when a Redis connection string is configured)
and an in-memory implementation (used otherwise, and in tests). The hub depends only on the
interfaces, so the same hub logic runs in both modes.

## CaseFlow ownership

LiveBoard treats CaseFlow as the source of truth and keeps no durable copy of case data. The
only case state it stores is the **latest snapshot per case**, and that exists for exactly one
reason: to give a reconnecting client a coherent baseline when its recovery cursor has aged
out of the event stream. Everything else LiveBoard holds is ephemeral coordination state —
presence and a bounded recovery log — that can be rebuilt or simply lost without corrupting
anything in CaseFlow. See
[ADR 0003](decisions/0003-caseflow-events-as-source-of-truth.md).

## Redis responsibilities

One Redis deployment plays three roles, kept apart by key prefix and the SignalR channel
prefix so they never collide:

1. **Backplane** — SignalR's `AddStackExchangeRedis`, channel-prefixed `liveboard`, so a
   message published on one instance reaches subscribers on every instance.
2. **Presence** — connection, viewer, and editing keys with short TTLs, all under
   `liveboard:org:{orgId}:case:{caseId}:…` (with flat `liveboard:conn:{connectionId}` keys
   for connection state).
3. **Recovery** — a per-room Redis Stream, `liveboard:org:{orgId}:case:{caseId}:events`,
   trimmed to a bounded length.

This is the dependency that turns a single-server toy into something that scales horizontally;
[scale-out.md](scale-out.md) covers it in detail.
