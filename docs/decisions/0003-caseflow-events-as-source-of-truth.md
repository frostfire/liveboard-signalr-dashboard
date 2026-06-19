# 0003 — CaseFlow events as the source of truth

## Status

Accepted

## Context

LiveBoard shows live activity on cases, but it doesn't own cases — CaseFlow does. There's a
temptation in a real-time layer to start accumulating its own copy of the data so it can serve
it quickly. That way lies two sources of truth that drift apart, and a sync problem nobody
asked for. LiveBoard needs to decide how much case state it keeps and where the truth lives.

## Decision

Treat **CaseFlow as the source of truth** and consume changes through a narrow event seam;
keep only the minimum local state recovery requires.

- Change events arrive through `ICaseEventSource`. The default is `FakeCaseEventSource`, a
  deterministic simulated stream so the demo runs with nothing else deployed; `HttpCaseEventSource`
  polls a real CaseFlow instance and diffs it into events. Which one is active is set by
  `CaseFlow__SourceMode` (`Fake` or `Http`).
- An `ICaseEventConsumer` ingests each source event, appends it to the room's recovery stream,
  and fans it to the case room through the hub.
- The **only** case state LiveBoard stores is the latest `CaseSnapshot` per case, via
  `ICaseSnapshotStore`. It exists solely as the recovery baseline — the coherent state to hand
  a client whose recovery cursor has aged out of the event stream (see
  [reconnection.md](../reconnection.md)). LiveBoard does not store case history or accept case
  writes.

## Consequences

- There is exactly one authority for case data. LiveBoard can be wiped and restarted without
  data loss beyond ephemeral coordination state; nothing it holds can contradict CaseFlow.
- Swapping the simulated source for a real backend is a configuration change, not a code
  change, because both sit behind `ICaseEventSource`. The demo and a real integration share
  the same downstream pipeline.
- The polling `HttpCaseEventSource` infers events by diffing snapshots, so its event fidelity
  and latency are bounded by the poll interval. That's acceptable for this seam; a production
  integration would prefer CaseFlow pushing change events directly, which would slot in behind
  the same interface.
- Keeping a snapshot (rather than nothing) is a deliberate, bounded exception to "store
  nothing": it's what lets a far-behind client resync to a real baseline instead of getting a
  partial replay that looks complete.
