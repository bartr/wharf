# Single-node k3d setup: review

The [implementation evidence](2026-11-29-k8s-setup-changes.md) satisfies
the plan's isolated script, safety, documentation, syntax, lint, and mock-test
checks. No .NET code changed, so a .NET build was not run.

**Decision: defer live acceptance.** Mocks do not establish that the pinned
k3d and k3s versions start successfully together on this host, that the API
is reachable, or that a real node becomes Ready. The operator must run
`./setup/k8s.sh` and inspect the resulting cluster. This is setup only: the
Kubernetes execution path and the proposed Docker/Kubernetes smoke comparison
remain future work. There is no measured speed or cost improvement.

The official k3d v5.9.0 binary reports a different default k3s version than
the source's fallback, reinforcing the need for the explicit image pin; the
setup does not rely on that default.

## Follow-up

The operator chose the standard kubeconfig and its selected context instead
of isolation. Tests simulate merging with existing entries and reject all
three conflicting k3d names. Live merge and readiness remain unverified; the
decision to defer live acceptance is unchanged.

## Live setup finding

The original API port `0` failed live: Docker chose a port, but k3d retained
`0` in its metadata and kubeconfig. The node was Ready through the actual
Docker-assigned port. The script now uses k3d's `random` sentinel; a new
live cluster is needed to verify the entire corrected setup and kubeconfig.

With operator approval, the failed test cluster was deleted and recreated.
The corrected script completed and the default kubeconfig reached its one
Ready node. The k3d-regenerated API endpoint matched Docker's loopback
binding. This establishes setup on this host, not the future Kubernetes
smoke backend or any performance improvement.

## Context and Traefik follow-up

The operator-approved recreation completed successfully. The standard
kubeconfig uses context `wharf`, the single node is Ready, the Wharf probe
works, and the server's `--disable=traefik` is present with no Traefik
workloads or charts observed. Eight isolated setup tests, Bash syntax and
ShellCheck passed. k3d-generated kubeconfigs still use `k3d-wharf`, and k3d
does not delete the renamed context; README documents both limitations.
