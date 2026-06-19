# LiveBoard web

The React frontend for LiveBoard. It connects to the API's SignalR hub, joins a case room,
and renders the live activity feed, presence indicators, and conflict notices.

## Setup

```bash
npm install
npm run dev
```

The dev server runs on `http://localhost:5173`. It connects to the API at
`VITE_API_BASE_URL` (defaults to `http://localhost:5080`, which is `api-a` in the Compose
stack). Start the API first — see the [root README](../README.md).

## Scripts

```bash
npm run dev         # Vite dev server
npm run build       # type-check (tsc -b) and production build
npm run lint        # ESLint
npm test            # type-check gate (tsc -b)
npm run test:e2e    # Playwright multi-client end-to-end (needs the app + API running)
npm run test:scaleout  # verifies cross-instance delivery against the two-replica stack
```

## The connection manager

The real-time logic lives in `src/realtime`. Rather than scatter `HubConnection` calls
through components, a single connection manager owns the lifecycle:

- **Connection state.** It tracks `connected` / `reconnecting` / `offline` and surfaces it to
  the UI, so the user always knows whether what they're looking at is live.
- **Automatic reconnect with backoff.** Drops are expected, not exceptional. The client backs
  off and retries, and re-establishes its room membership when it comes back.
- **The recovery cursor.** Every message the client receives carries an opaque `eventId`; the
  manager remembers the latest one. On reconnect it passes that cursor back to `JoinCase`, and
  the server replays what was missed — or sends a fresh snapshot if the client was gone long
  enough that the cursor aged out. The client treats the cursor as an opaque string and never
  parses it.
- **Token refresh.** The demo token is short-lived; the manager refreshes it without tearing
  down the user's session.

See [docs/signalr-design.md](../docs/signalr-design.md) and
[docs/reconnection.md](../docs/reconnection.md) for the protocol details.
