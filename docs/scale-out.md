# Scale-out

A real-time server that only works as a single process isn't very interesting — the first
load balancer in front of it breaks it, because a message published on the instance handling
user A's connection never reaches user B if user B is connected to a different instance.
LiveBoard solves this the standard SignalR way, with a Redis backplane, and ships a two-replica
Compose stack so you can actually watch it work.

## The backplane

SignalR is configured with `AddStackExchangeRedis`, channel-prefixed `liveboard`:

```csharp
signalR.AddStackExchangeRedis(redisConnectionString, options =>
{
    options.Configuration.ChannelPrefix = RedisChannel.Literal("liveboard");
});
```

With the backplane in place, every instance publishes its hub messages to Redis and subscribes
to the others'. A `CaseUpdated` sent to the `org-…:case-…` group reaches every connection in
that group regardless of which instance holds it. The channel prefix keeps SignalR's pub/sub
traffic from colliding with the presence and recovery keys in the same Redis.

The backplane is wired only when a Redis connection string is present. With none configured,
the API runs single-instance with in-memory stores and no backplane — correct for one process,
and the mode the tests use.

## Local replicas

`docker compose up --build` starts:

- **Redis** on `6379`
- **`api-a`** on `http://localhost:5080`
- **`api-b`** on `http://localhost:5081`

Both replicas share the one Redis. `api-a` is what the frontend connects to by default
(`VITE_API_BASE_URL`).

## Verifying cross-instance delivery

The point of two replicas is to prove a message crosses between them. The check is automated:

```bash
cd web && npm run test:scaleout
```

It connects one client to `api-a` and another to `api-b`, joins them to the same case room,
publishes activity on one instance, and asserts the other instance's client receives it — for
example `cross-instance fan-out ok: CASE-1001 1781831332957-0`. If that passes, the backplane
is doing its job; if it fails, either Redis isn't reachable from both instances or the channel
prefix is misconfigured.

## Failure modes

- **Redis unavailable.** The backplane and the Redis-backed stores depend on it. The intended
  posture for a demo is fail-fast: if Redis is configured but unreachable, that's a deployment
  problem to surface, not something to silently degrade around — degrading to per-instance
  delivery would look like it works while quietly dropping cross-instance messages.
- **An instance restarts.** Its connections drop; clients reconnect (with backoff) to whichever
  instance the load balancer gives them, re-join their rooms, and replay missed events from the
  recovery stream. Presence keys for the dead connections expire on their TTL. See
  [reconnection.md](reconnection.md).

See [ADR 0002](decisions/0002-redis-backplane-for-scaleout.md) for why the backplane, and why
one shared Redis for all three jobs.
