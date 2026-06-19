# 0001 — SignalR over raw WebSockets

## Status

Accepted

## Context

LiveBoard needs server-to-client push to many connected browsers, with reconnection, fan-out
to groups, and multi-instance delivery. The options on .NET are raw WebSockets, a third-party
real-time library, or ASP.NET Core SignalR.

Raw WebSockets give the most control and the least of everything else: you build your own
framing, reconnection, group membership, backplane, and transport fallback. For a demo whose
whole point is the *hard* parts of real-time (presence, recovery, scale-out), spending the
budget on reimplementing connection plumbing is exactly the wrong place to spend it.

## Decision

Use **ASP.NET Core SignalR**, with a single **strongly-typed hub**, `CaseHub<ICaseClient>`,
mapped at `/hubs/cases`.

- A strongly-typed hub means the server-to-client method surface (`ICaseClient`) is checked at
  compile time and the contract lives in one place (`LiveBoard.Contracts.Realtime`).
- Groups (`org-{orgId}:case-{caseId}`) provide room fan-out; SignalR's Redis backplane (see
  [ADR 0002](0002-redis-backplane-for-scaleout.md)) extends that fan-out across instances.
- The JWT handshake reads the token from the `access_token` query parameter on `/hubs` paths,
  because a browser WebSocket can't send an `Authorization` header.
- The client uses the official `@microsoft/signalr` library, which brings automatic reconnect
  and transport negotiation, so the connection manager only has to add app-level concerns
  (the recovery cursor, token refresh, connection-state UI).

## Consequences

- We get reconnection, groups, transport fallback, and a typed contract without writing them,
  and can spend the effort on presence, recovery, and scale-out instead.
- We take a dependency on SignalR's conventions — notably the `access_token` query-string
  handshake and SignalR's own backplane abstraction. Both are well-trodden and documented.
- A single typed hub keeps each client to one connection. Presence rides the same hub as case
  events rather than a second hub, which would double connections and backplane subscriptions
  per user (see [signalr-design.md](../signalr-design.md)).
- SignalR's group model is in-memory per instance by default; correct multi-instance behavior
  depends on the Redis backplane being configured, which is the subject of the next ADR.
