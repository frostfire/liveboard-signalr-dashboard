# Reconnection and recovery

Real-time clients disconnect. Laptops sleep, networks flap, an instance restarts during a
deploy. The question isn't how to prevent drops — it's whether the client comes back to a
correct, complete view or silently misses what happened while it was gone. LiveBoard handles
that in three parts: reconnect with backoff, a recovery cursor that replays missed events, and
in-band token refresh so a long-lived session doesn't get dropped just because its token aged.

## Reconnect with backoff

The connection manager (`web/src/realtime`) tracks `connected` / `reconnecting` / `offline`
and shows it in the UI, so the user always knows whether what they're seeing is live. On a
drop it backs off and retries rather than hammering the server, and when it reconnects it
re-establishes its room membership.

## Missed-message recovery

Reconnecting isn't enough on its own — the client also has to fill the gap. Every message it
receives carries an opaque `eventId`; the manager remembers the latest one. On reconnect it
calls `JoinCase(caseId, lastEventId)` with that cursor, and the server replays what came after
it.

The recovery log is a per-room Redis Stream,
`liveboard:org:{orgId}:case:{caseId}:events`, trimmed to roughly the last **500** events
(`MAXLEN ~ 500`, with idle streams expiring after 24 hours). On catch-up the server reads the
stream after the cursor with `XRANGE` and sends the missed events to the caller as
`RecoveryEvents`, then resumes normal group delivery.

### When the cursor is too old

500 events is the replay horizon. If a client was offline long enough that its cursor has
fallen off the back of the trimmed stream, the server can't honestly replay "everything since"
— the events are gone. Rather than send a partial replay that *looks* complete, it sends a
fresh `CaseUpdated(CaseSnapshot)` baseline instead. The snapshot store exists precisely for
this: it holds the latest state per case so a too-far-behind client can resync to a known-good
baseline and carry on. This branch has its own test
(`CursorTooOldSendsFreshBaseline`) because getting it wrong is the subtle failure — a client
that thinks it's caught up but isn't.

## Token refresh

The demo token is intentionally short-lived. The connection manager refreshes it before it
expires and supplies the new token to the connection, so the user isn't dropped mid-session
just because a token rolled over. Combined with backoff and recovery, a client can lose its
connection, get a new token, reconnect to a different instance, and catch up — without the
person using it noticing more than a brief "reconnecting" flash.
