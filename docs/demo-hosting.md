# Demo hosting

LiveBoard is built to be deployed as a horizontally-scaled service behind a load balancer,
which is the configuration the design exists to handle. The Kubernetes manifests in `k8s/`
describe that deployment; this note covers how the hosted demo is meant to hang together. The
manifests are text only — nothing here applies them.

## Deployment shape

The `k8s/` manifests cover:

- `deployment.yaml` — the API at two or more replicas
- `hpa.yaml` — horizontal autoscaling (CPU and/or connection count)
- `redis.yaml` — the shared Redis used for the backplane, presence, and recovery streams
- `argocd-app.yaml` — the ArgoCD application that reconciles the above

Every replica is identical and stateless; all shared state is in Redis, so scaling is just a
replica-count change. This is the same arrangement the local two-replica Compose stack models,
scaled up.

## Demo tokens

The hosted demo mints its own access tokens through `POST /auth/demo-token`, which issues a
short-lived JWT for a given user/org so a visitor can try the collaboration features without a
full sign-up. In a real deployment this endpoint is removed and tokens come from the
surrounding identity provider; the hub's validation doesn't change, only where tokens
originate.

## Ingress notes

Two things the ingress must get right for SignalR:

- **WebSockets** must be allowed to upgrade and stay open; without that, SignalR falls back to
  slower transports or fails outright.
- **Sticky sessions (cookie affinity) are required** with more than one replica. The client
  negotiates a connection, and the negotiate plus the transport connection that follows must
  land on the same pod — the handshake is stateful. So the ingress pins each connection to a
  pod with a session cookie. The Redis backplane is a separate concern: it's what lets a
  message published on one pod reach clients on another, and what lets a client **reconnect to
  any pod** and resume its rooms. Sticky handles one connection's lifetime; the backplane
  handles delivery across pods and reconnection. (Azure SignalR Service, or a WebSockets-only
  client that skips negotiation, would remove the sticky requirement — this demo uses neither.)

TLS terminates at the ingress; the API trusts the forwarded protocol so it runs correctly
behind it.

## Smoke test

After a deploy, the quick confidence check mirrors the local scale-out verification:

1. Hit `/health` on the service — expect `{ "status": "ok" }`.
2. Open the app in two clients, join the same case, and confirm presence shows both.
3. Trigger activity in one and confirm it appears live in the other. If the two clients landed
   on different replicas (the normal case behind a load balancer), this is also the
   cross-instance backplane check.
4. Drop one client's connection briefly and confirm it reconnects and catches up.
