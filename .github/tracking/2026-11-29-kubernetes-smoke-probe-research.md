# Kubernetes smoke probe: research

The operator requested a first Kubernetes integration step: on `wharf smoke
--kube-context <name>`, run `kubectl get nodes` for that context and exit.
They chose context names rather than kubeconfig paths; at research time this
host's context was `k3d-wharf` (subsequently renamed `wharf`). The probe is not a smoke task execution or evidence
of a Kubernetes execution backend.

The existing [Kubernetes smoke research](2026-11-29-kubernetes-smoke-research.md)
describes the longer-term experiment and is reused here. Ordinary smoke runs
Docker qualification and then the agent/verifier pipeline
(`src/wharf/Command/CommandTree.cs:946`,
`src/wharf/Smoke/SmokeService.cs:40`); startup initializes Wharf user config
before command parsing (`src/wharf/WharfApp.cs:14`). This startup-write
exception remains unchanged. `kubectl` and a Ready single-node cluster exist
on this host; this is one environment, not a general availability guarantee.

Use the explicit `--kube-context` option to invoke kubectl with a single
`--context=<name>` argument, inheriting standard output/error and propagating
the exit status. Missing kubectl, invalid input and cancellation must be
explicit failures. Execute before Docker qualification, task loading or job
creation. Do not silently interpret `default` as the current context: it is
an ordinary context name. Reject smoke-only options in probe mode rather than
silently suggesting that their semantics were honored.

**Evaluation:** isolated fake kubectl tests must check argument boundaries,
exit/error behavior, option conflicts and no job creation. A live read-only
node query against `k3d-wharf` validates this host only. Preserve existing
Docker smoke behavior and do not run a paid trial. Full Kubernetes execution,
cache behavior and performance are deferred.
