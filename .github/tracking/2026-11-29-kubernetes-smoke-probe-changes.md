# Kubernetes smoke probe: changes

Implemented [the probe plan](2026-11-29-kubernetes-smoke-probe-plan.md).
`--kube-context` runs `kubectl --context=<name> get nodes` before Docker
qualification or task loading, inherits kubeconfig and streams, and returns
kubectl's exit status. Missing executables and cancellation are explicit
failures. Smoke-specific options are rejected in probe mode. Without the
option, the existing Docker path is unchanged. Normal CLI startup still
initializes missing Wharf user config.

Validation:

* Focused `SmokeServiceTests` ran in named tmux session `wharf-kube-probe`:
  35 passed, including subprocess argument boundaries, inherited
  `KUBECONFIG`, success/error status, missing executable, incompatible
  options, empty input, pre-start cancellation, and no job creation. The
  test command built the projects with `--no-restore`.
* `dotnet format wharf.slnx --no-restore --verify-no-changes --include
  src/wharf/Command/CommandTree.cs tests/wharf.Tests/SmokeServiceTests.cs`
  passed.
* The built CLI listed the Ready node through `k3d-wharf`; an invalid context
  produced kubectl's error and exit 1. No paid smoke task was run.
