# LiveBoard

LiveBoard is a real-time collaboration layer over the CaseFlow case-management API. Open a
case and you see who else is viewing it, watch status changes and edits land live, and get a
clear warning the moment someone else's change would collide with yours — instead of
discovering it as a failed save. It's built to run as more than one instance behind a load
balancer, which is where most "it works on my laptop" real-time demos fall over.

The interesting parts are the ones that only matter once you have multiple servers and
unreliable clients: a typed SignalR hub, a Redis backplane so a message published on one
instance reaches clients connected to another, presence that survives a dropped connection,
and missed-message recovery so a client that was offline for a minute catches up instead of
silently missing events.

- **Backend:** .NET 10, ASP.NET Core, SignalR, StackExchange.Redis
- **Frontend:** React 19, TypeScript, Vite, Tailwind, `@microsoft/signalr`
- **Infrastructure:** Redis (backplane + presence + recovery streams), Docker Compose for the
  multi-instance run, Kubernetes manifests for deployment

## Running it locally

You need .NET 10, Node 20+, and Docker.

The quickest path is the multi-instance Compose stack, which is also the only way to see the
backplane actually do its job:

```bash
docker compose up --build
```

That starts Redis plus two API replicas — `api-a` on `http://localhost:5080` and `api-b` on
`http://localhost:5081` — both sharing the one Redis. Each replica exposes `/health`.

To run the API directly instead (single instance, in-memory stores, no Redis required):

```bash
cp .env.sample .env
cd src/LiveBoard.Api
dotnet run
```

With no Redis connection string configured, the API falls back to in-memory presence and
recovery stores and skips the backplane — fine for a single instance and for tests, but you
won't see cross-instance delivery. See [docs/scale-out.md](docs/scale-out.md).

Run the frontend in a second terminal:

```bash
cd web
npm install
npm run dev
```

The app is at `http://localhost:5173` and connects to the API at `VITE_API_BASE_URL`
(`http://localhost:5080` by default).

## The demo

LiveBoard doesn't own any case data — it reflects CaseFlow. Out of the box it runs against a
**fake** event source (`CaseFlow__SourceMode=Fake`) that produces a deterministic simulated
stream, so you can see the whole thing work with nothing else running. Point it at a real
CaseFlow instance by setting `CaseFlow__SourceMode=Http` and `CaseFlow__BaseUrl`.

To watch it live:

1. Open the app in two browser windows (or two profiles) so they're two different users.
2. Both open the same case — each window shows the other as a viewer.
3. Trigger activity. The app's "simulate" button calls `POST /cases/simulate`, which pushes a
   status transition through the event pipeline; both windows see it arrive in real time.
4. Start editing in one window — the other shows an "editing" indicator. If a change lands
   that would make your in-progress edit stale, you get a live conflict notice with the
   specific fields that changed, not a 412 after you hit save.
5. Kill one window's network briefly and restore it — it reconnects and replays the events it
   missed.

## Configuration

Everything is environment-driven; `.env.sample` lists every key with safe local defaults.

| Key | Purpose |
|-----|---------|
| `JWT__SIGNINGKEY` | HMAC signing key for demo tokens (must be at least 32 bytes) |
| `JWT__ISSUER` / `JWT__AUDIENCE` | Token issuer/audience, validated on every request |
| `JWT__DEMOTOKENMINUTES` | Demo-token lifetime (default 15) |
| `REDIS__CONNECTIONSTRING` | Redis connection; omit to use in-memory stores and no backplane |
| `CASEFLOW__SOURCEMODE` | `Fake` (default) or `Http` |
| `CASEFLOW__BASEURL` | CaseFlow API base URL when `SourceMode=Http` |
| `VITE_API_BASE_URL` | API base URL the frontend connects to |

## How it fits together

```
src/
  LiveBoard.Contracts        ICaseClient + the realtime DTOs (the wire contract)
  LiveBoard.Api              the hub, endpoints, JWT auth, and the Redis/in-memory stores
  LiveBoard.Infrastructure   reserved for infrastructure that outgrows Api/Services
tests/                       xUnit hub/integration tests (in-process SignalR, fake stores)
web/                         the React app + the connection manager
  src/realtime               connection lifecycle, reconnect, and message handling
k8s/                         deployment, HPA, Redis, and the ArgoCD app (text only)
docs/                        design notes and ADRs
```

### Real-time contract
Clients talk to one strongly-typed hub, `CaseHub<ICaseClient>`, mapped at `/hubs/cases`.
Rooms are scoped per organization and case (`org-{orgId}:case-{caseId}`), every join is
authorized against the caller's org claim before the connection is added to the group, and
the recovery cursor is an opaque string the client stores and replays on reconnect. See
[docs/signalr-design.md](docs/signalr-design.md) and
[ADR 0001](docs/decisions/0001-signalr-over-raw-websockets.md).

### Source of truth
CaseFlow owns cases; LiveBoard subscribes to changes through an `ICaseEventSource` seam
(`FakeCaseEventSource` by default, `HttpCaseEventSource` for a real backend) and only stores
the latest snapshot per case so a recovering client has a baseline to fall back to. See
[ADR 0003](docs/decisions/0003-caseflow-events-as-source-of-truth.md).

### Scale-out
A SignalR Redis backplane fans messages across instances; the same Redis holds presence and
the per-room recovery streams, separated by key prefix. The Compose stack runs two replicas
so you can prove cross-instance delivery. See [docs/scale-out.md](docs/scale-out.md) and
[ADR 0002](docs/decisions/0002-redis-backplane-for-scaleout.md).

### Presence and recovery
Presence is Redis-backed with short TTLs so a dropped connection self-cleans; missed-message
recovery replays from a per-room Redis Stream, and a client whose cursor has aged out of the
stream gets a fresh snapshot instead of a misleadingly partial replay. See
[docs/presence.md](docs/presence.md), [docs/reconnection.md](docs/reconnection.md),
[ADR 0004](docs/decisions/0004-presence-tracking-strategy.md).

### Conflict UX
Case snapshots carry an ETag; when a change lands that supersedes a viewer's in-progress
edit, the server sends a targeted `EditConflict` with the changed fields so the user resolves
it live rather than at save time. See [docs/conflict-resolution.md](docs/conflict-resolution.md)
and [ADR 0005](docs/decisions/0005-live-conflict-resolution-ux.md).

## Testing

```bash
dotnet test                      # backend: xUnit hub + integration tests
cd web && npm test               # frontend: TypeScript type-check / build gate
cd web && npm run test:e2e       # Playwright multi-client end-to-end (needs the app running)
cd web && npm run test:scaleout  # proves cross-instance delivery against the Compose stack
```

The backend tests run entirely in-process: SignalR runs in-memory and the presence/recovery
stores use their in-memory implementations, so no Redis is required. The backplane is only
exercised by the scale-out check, which expects the two-replica Compose stack to be up.

## Docs

- [architecture.md](docs/architecture.md) — boundaries and runtime components
- [signalr-design.md](docs/signalr-design.md) — the hub, contract, rooms, and authorization
- [presence.md](docs/presence.md) — online users, viewers, editing heartbeat, Redis keys
- [scale-out.md](docs/scale-out.md) — the backplane and how to verify cross-instance delivery
- [reconnection.md](docs/reconnection.md) — backoff, recovery cursor, token refresh
- [conflict-resolution.md](docs/conflict-resolution.md) — ETags and the live conflict UX
- [security.md](docs/security.md) — handshake auth, room authorization, abuse limits
- [demo-hosting.md](docs/demo-hosting.md) — how the hosted demo is wired
- [docs/decisions](docs/decisions) — architecture decision records
