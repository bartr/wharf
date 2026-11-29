# Shared smoke directory: plan

Research: [shared smoke research](2026-11-29-shared-smoke-research.md).

## Hypothesis and evaluation

Running from `smoke/` isolates new smoke evidence from suite jobs while the
shared manifest makes .NET the default and preserves explicit Go selection.
Verify both selections using a blocked host check, parse the command defaults,
and verify task payloads against the original Git contents. These checks do not
establish live provider behavior or cold/warm timing. No paid run is required.

## Tasks

1. [x] Move both fixture directories unchanged into `smoke/smoke-tasks/`;
   create one dataset manifest listing .NET before Go. Verify files and modes
   against their original Git contents.
2. [x] Update affected test paths; retain the run-discovery test's Go
   selection. Add focused tests for default .NET, explicit Go, missing include,
   and relative CLI task/output defaults.
3. [x] Update current operator guidance and the case study to use `smoke/`,
   then return to the suite directory for prebuild. Leave historical records and
   benchmark jobs unchanged.
4. [x] Run focused tests plus build and formatting verification in named tmux
   sessions. Record failures, limitations, and results in changes and review
   artifacts. No claim of live smoke success without a live run.

## Non-regression

Custom smoke datasets and explicit `--tasks`, `--output-directory`, and
`--include` behavior remain unchanged; no pinned benchmark tasks, checksums,
or retained job evidence are rewritten. Smoke remains K=N=P=1.
