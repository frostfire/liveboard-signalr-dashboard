# Conflict resolution

When two people work the same case, one of them is going to save over the other unless
something stops it. The usual answer is optimistic concurrency: the second save fails with a
412 and the user re-does their work. That's correct, but it's a bad experience — the conflict
surfaces at the worst possible moment, after the user has finished and hit save. LiveBoard
keeps the 412 as the backstop but moves the *notice* earlier, to the moment the conflicting
change actually lands.

## ETags

Each `CaseSnapshot` carries an `Etag` representing the version of the case the client is
looking at. CaseFlow is the authority on versions; LiveBoard carries the ETag through so both
the client and the server can tell when a view has gone stale.

## The live conflict notice

While a user is editing, LiveBoard knows they're editing (the editing heartbeat — see
[presence.md](presence.md)). If a change lands that supersedes the version they started from,
the server sends that user a targeted `EditConflict` with enough detail to act on it
immediately:

```
EditConflictMessage:
  eventId, caseId, orgId
  currentEtag          the version the case is now at
  changedByUserId      who changed it
  changes: FieldChange[]   field, before, after
  occurredAt
```

The `FieldChange[]` is the important part — the user sees *what* changed (which fields, from
what to what, by whom), not just "this case changed." That's the difference between a notice
they can reason about and one they'll dismiss.

`EditConflict` is user-targeted, because it's about one person's stale edit. Other viewers who
aren't mid-edit just see the normal `CaseUpdated` for the room.

## Merge or reload

With the conflict shown live, the user resolves it on their terms before saving: reapply their
change on top of the new version, or discard and reload. Either way they act on current
information.

## The 412 backstop

The live notice is a UX improvement, not a correctness guarantee — it depends on the editor
being connected and known to be editing. The hard guarantee still comes from CaseFlow:
a save against a stale ETag is rejected with a 412. So a conflict that slips past the live
notice (an editor who just connected, a race at the moment of saving) still can't overwrite
newer data — it fails safe at the API. The live UX makes that the rare exception instead of
the normal way users find out. See
[ADR 0005](decisions/0005-live-conflict-resolution-ux.md).
