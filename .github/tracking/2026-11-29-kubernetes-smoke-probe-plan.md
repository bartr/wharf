# Kubernetes smoke probe: plan

Research: [Kubernetes smoke probe](2026-11-29-kubernetes-smoke-probe-research.md).
The prior baseline is Docker-only smoke; no Kubernetes smoke execution exists.

1. [x] Add `--kube-context` to smoke in `src/wharf/Command/CommandTree.cs`.
   Before Docker checks, invoke `kubectl --context=<name> get nodes` with
   inherited output and cancellation; return its status, report startup
   failures, and reject empty contexts or other smoke-specific options.
   Omission preserves the existing smoke pipeline.
2. [x] Add focused subprocess tests for exact arguments, success/failure,
   missing kubectl and option conflicts without creating jobs. Update
   README/help to distinguish this probe from a smoke test.
3. [x] Run focused tests, format/build checks, and a live read-only query on
   `k3d-wharf`. Record results separately from broader backend effectiveness.

**Exit criteria:** explicit context selects only the node-listing probe;
errors are nonzero and visible, no Docker checks or job directories occur,
and Docker smoke remains unchanged when the option is omitted. Startup's
existing user-config initialization remains in force. A Kubernetes agent,
verifier, benchmarking and performance claims are out of scope.
