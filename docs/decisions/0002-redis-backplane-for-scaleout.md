# 0002 — Redis backplane for scale-out

## Status

Accepted

## Context

By default a SignalR hub's group membership and message dispatch are in-memory and local to
one process. The moment LiveBoard runs more than one instance behind a load balancer, that
breaks: a message published to a group on instance A never reaches a client connected to
instance B. Since "works correctly behind a load balancer" is a core goal — not an afterthought
— LiveBoard needs a way for instances to share message delivery.

The options are SignalR's Redis backplane, the Azure SignalR Service, or a custom
message-bus fan-out. Azure SignalR is a managed dependency this demo doesn't want; a custom
bus is reinventing the backplane. The Redis backplane is the standard, well-supported choice,
and LiveBoard already wants Redis for presence and recovery.

## Decision

Use the **SignalR Redis backplane** (`AddStackExchangeRedis`), and use **one shared Redis**
for the backplane, presence, and the recovery streams, separated by key/channel prefix.

- The backplane is configured with the channel prefix `liveboard`
  (`options.Configuration.ChannelPrefix = RedisChannel.Literal("liveboard")`). In current
  StackExchange.Redis the channel prefix is a `RedisChannel`, not a bare string, hence
  `RedisChannel.Literal`.
- Presence keys (`liveboard:org:…`, `liveboard:conn:…`) and recovery streams
  (`liveboard:org:{orgId}:case:{caseId}:events`) live in the same Redis, kept apart from the
  backplane's pub/sub channels by prefix.
- The backplane is wired only when a Redis connection string is configured. With none, the API
  runs single-instance with in-memory stores and no backplane — correct for one process and
  the mode the tests use.
- The local Compose stack runs **two replicas** (`api-a`, `api-b`) sharing one Redis, and
  `npm run test:scaleout` proves a message published on one instance reaches a client on the
  other.

## Consequences

- LiveBoard scales horizontally by changing a replica count: any instance can deliver any
  room's messages, and a client that drops can reconnect to a different instance and resume.
  Within a single connection's lifetime the handshake is stateful, so multi-replica still
  needs **sticky sessions** (cookie affinity) at the ingress to pin negotiate + transport to
  one pod; the backplane covers everything across pods. (See [demo-hosting.md](../demo-hosting.md).)
- Redis becomes a hard dependency in multi-instance mode and a single point of failure for
  real-time delivery. For a demo that's an acceptable, clearly-scoped trade; a production
  deployment would run Redis with appropriate availability.
- Using one Redis for three jobs keeps the footprint small and the local story simple, at the
  cost of needing disciplined key/channel prefixing so the three don't collide — which the
  `liveboard` prefix scheme provides.
- Cross-instance correctness now has an explicit, runnable check
  ([scale-out.md](../scale-out.md)), so a regression in backplane configuration fails a test
  rather than hiding until production.
