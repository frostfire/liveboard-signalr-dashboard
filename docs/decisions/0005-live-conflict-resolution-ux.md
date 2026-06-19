# 0005 — Live conflict-resolution UX

## Status

Accepted

## Context

Two people editing the same case will eventually collide. Optimistic concurrency over ETags is
the correct mechanism to *prevent the overwrite* — the stale save is rejected with a 412 — but
on its own it delivers the bad news at the worst time: after the user has done the work and
pressed save. LiveBoard already knows, in real time, when a case changes and who is editing
it. That information is enough to warn the user *before* they waste the effort.

## Decision

Keep ETag-based optimistic concurrency as the correctness backstop, and add a **live
`EditConflict` notice** that fires when a change supersedes a user's in-progress edit.

- `CaseSnapshot` carries the case's `Etag`, so client and server can both tell when a view has
  gone stale.
- When a change lands for a case a user is actively editing (known via the editing heartbeat),
  the server sends that user a **user-targeted** `EditConflict` containing `currentEtag`, who
  made the change, and a `FieldChange[]` of what changed (field, before, after). Showing the
  specific field-level diff is the point — the user can reason about it, not just see "this
  changed."
- The user resolves it live: reapply their edit on the new version, or discard and reload.
  Viewers who aren't editing simply receive the normal group `CaseUpdated`.
- The CaseFlow **412** remains the hard guarantee: any save against a stale ETag is rejected
  at the API regardless of whether the live notice was delivered.

## Consequences

- Conflicts surface at the moment they happen, with actionable detail, instead of as a failed
  save. The common case becomes "you were warned and adjusted," not "your save was rejected."
- The live notice is a UX layer, not a correctness layer: it depends on the editor being
  connected and known to be editing, so it can miss edge cases (an editor who just connected, a
  race at the instant of saving). Those fall through to the 412, which still prevents the
  overwrite — the system fails safe.
- `EditConflict` is targeted to the affected user, so the conflict signal doesn't spam the
  whole room; everyone else gets the ordinary update.
- This depends on the editing-presence signal, which is eventually consistent
  ([ADR 0004](0004-presence-tracking-strategy.md)). That's fine precisely because correctness
  never rests on it — only the timeliness of the warning does.
