# Shared smoke directory: review

## Decision: keep, with follow-ups

The shared manifest and focused tests establish .NET default selection and
explicit Go selection. Existing relative CLI defaults isolate newly created
smoke jobs when the operator runs from `smoke/`. Blob and executable-mode
comparisons establish that both task payloads survived the move unchanged;
historical job evidence remains in place. The change does not demonstrate a
live provider run or establish a runtime improvement.

Execution evidence: 28 focused tests passed, the Release build passed, and
format verification passed for changed test files. Full solution format
verification completed with a failure: pre-existing IDE0008 at
`src/wharf/Agent/AgentExecution.cs:1003`. It was not changed as part of this
work. The full test suite and Docker/provider tests were not run.

Follow-ups: fix the unrelated formatting issue separately; if live operational
qualification is desired, run smoke from `smoke/` using an authorized provider
and compare the resulting paths and timings. Historical smoke runs retaining an
old task root may need `wharf resume --tasks` pointing to the new root; actual
historical resumption was not tested.

The RPI phase artifacts were written in order in the same assistant session;
the prescribed context reset between phases was not performed.
