# Incremental K for hypothesis-driven evaluations

Status: idea for later implementation; not approved or implemented.

## Motivation

The operator wants to evaluate a hypothesis cheaply at K=1, review the
evidence, and, when warranted, extend the same canary or DeepSWE experiment
to K=2, 3, or 4. Most experiments may stop at K=1. The existing `-b` batch
limit should still bound how much work is admitted in an invocation.

## Current behavior

- K is part of the retained run policy and cannot be changed during batch
  continuation. B counts admitted logical trials, including failures, not
  successes or retries. See [subscription-aware batches](../../README.md#subscription-aware-batches).
- A new run can be planned at K=4 and started with `-b` equal to the task
  count, because admission is ordered by attempt wave. Subsequent invocations
  can continue the plan, but the run remains incomplete until its planned
  slots finish. Quota interruptions or cancellation can leave slots pending.
- Canonical analytics export skips incomplete runs; planning K=4 is therefore
  not equivalent to completing and exporting a K=1 experiment. See
  [analytics](../../docs/ANALYTICS.md#exporting-retained-wharf-runs).
- Existing K=1 runs cannot be extended by changing the retained K. Recovery
  validates K against the original plan and log. K=1 trial directories also
  lack the `__attempt-1` suffix used when K is greater than one; see
  [resume planning](../../src/wharf/Recovery/RetainedRunResumePlanner.cs).

## Proposed capability

Support an explicit operator-requested increase in a retained run's target K,
then allow `-b` to bound admissions as usual. Preserve the exact selected task
IDs and checksums, provider, model, effort, resolved CLI version, and other
run policy. A later wave is a new logical attempt, not a retry or a replacement
for an earlier failed trial. Do not silently rerun completed attempts.

The implementation must preserve existing trial identity, raw evidence, retry
and quota accounting, and the original experiment history, including K=1
directory paths. It needs a durable, auditable expansion decision, single
writer and crash-safe recovery, and a read-only preview. Missing or changed
required inputs must fail explicitly.

Reporting must distinguish completed waves and pending work, preserve the
previous completed K=1 result as a correctly labeled historical snapshot, and
avoid presenting a partial wave as a completed comparison. Review how
expansion affects canonical exports, manifest discovery, and previously
published summaries before choosing a storage or migration design.

## Evaluation considerations

- Compare models on the same task checksums and K depth. Report trial-level
  PASS@1 separately from task-level success and retain all terminal failures.
- Record that further waves were selected after earlier results were reviewed.
  An adaptively selected follow-up is not the same as a fully prespecified
  experiment.
- B40 is the current leading canary candidate, but choosing the suite is
  separate from this capability.

## Decisions for later research and planning

Decide the CLI syntax, whether expansion is allowed before a wave finishes,
how old K=1 runs are represented without moving or overwriting evidence, and
how completed exports and snapshots are managed after expansion. Assess
compatibility with existing run-plan, event, batch, resume, and analytics
contracts before implementation.
