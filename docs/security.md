# Security

LiveBoard is a real-time fan-out layer, so its security concerns are mostly about the
handshake and about making sure a connection only ever receives events for cases it's allowed
to see. It holds no durable case data of its own and never accepts case writes, which keeps
the surface small.

## Handshake authentication

The hub requires an authenticated connection. SignalR's WebSocket transport can't send an
`Authorization` header, so the token comes in as the `access_token` query parameter, picked up
only on `/hubs` paths:

```csharp
options.Events = new JwtBearerEvents
{
    OnMessageReceived = context =>
    {
        var accessToken = context.Request.Query["access_token"];
        if (!string.IsNullOrEmpty(accessToken) &&
            context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
        {
            context.Token = accessToken;
        }
        return Task.CompletedTask;
    }
};
```

Tokens are JWTs validated on every request for issuer, audience, signing key, and lifetime,
with a small clock-skew allowance. In the hosted demo, tokens are minted by
`POST /auth/demo-token`; in a real deployment that endpoint is replaced by the surrounding
identity system. The demo tokens are deliberately short-lived and refreshed in-band (see
[reconnection.md](reconnection.md)).

## Identity comes from claims, not the client

The server derives `userId` and `orgId` from the token's claims (`sub`/nameidentifier and
`org`). It never takes a client-supplied user or org id. A client can ask to join a room; it
can't assert who it is.

## Room authorization

Every room join is authorized **before** the connection is added to the group.
`JoinCase`, `JoinPresence`, `EditingHeartbeat`, and `CatchUp` all call `ICaseAccessService`
with the caller's org and the requested case first; an unauthorized attempt throws
`HubException` and the connection is never added to the group and never receives a single event
for that case. Because rooms are scoped `org-{orgId}:case-{caseId}`, even identical case IDs
across organizations can't cross-deliver.

This is the property the tests pin down: a connection authenticated for one org that tries to
join another org's room is rejected (`JoinCaseRejectsDifferentOrgRoom`), and an
unauthenticated handshake never connects at all.

## Abuse limits

For a hosted, sandboxed demo the main exposures are connection churn and message spam from a
single client. The realistic mitigations sit at the edge and the platform: connection and
message rate limits at the ingress/load balancer, and the per-connection presence TTLs that
cap how long abandoned connections can hold state. The short editing TTL (15s) similarly keeps
a misbehaving client from holding an editing claim indefinitely. Hardening the application
itself with per-connection rate limiting is a reasonable next step before any non-demo
exposure; it isn't built in here.
