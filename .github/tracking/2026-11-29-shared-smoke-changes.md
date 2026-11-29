# Shared smoke directory: changes

Both fixtures now reside under `smoke/smoke-tasks/`. The combined dataset
selects .NET first and retains explicit Go selection. Existing relative CLI
defaults put new smoke evidence in `smoke/jobs/` when invoked from `smoke/`.
Historical jobs and pinned benchmark tasks were not moved or modified.

Updated current guidance and dependent test paths. The run-discovery test now
explicitly selects Go rather than assuming it is the only fixture.

## Validation

* Compared all 36 moved task files against their original Git blob hashes and
  executable modes: all matched.
* Focused smoke and base-image tests: 28 passed, including .NET default, Go
  selection, missing selection, and command path defaults.
* Release solution build: passed.
* Scoped formatting verification on changed test files: passed.
* `git diff --check`: passed.
* Full solution formatting verification failed on pre-existing `IDE0008` in
  `src/wharf/Agent/AgentExecution.cs:1003`, outside this change.
* Dry-run with the relocated Go task path and include flag: exited zero; its
  output does not demonstrate a live execution.

Validation commands ran in named tmux sessions. The referenced sibling
`deep-swe/RUN_MONITORING.md` was not present on this host. No paid smoke run
or Docker-backed provider tests were performed; live results and timing remain
unmeasured.

Older retained smoke runs can reference a former task root; the README directs
operators to pass the new task root to `wharf resume --tasks`. Actual resumption
of a historical run was not tested.
