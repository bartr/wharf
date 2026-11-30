# Single-node k3d setup: changes

Implemented the [setup plan](2026-11-29-k8s-setup-plan.md) with a Bash script
and README instructions. Bash is used for portability and isolated mock
testing; existing setup scripts use zsh. The script installs missing tools
only, verifies release checksums, refuses cluster/config collisions, and
leaves failed cluster resources for inspection. It never switches the
operator's existing context.

Validation completed:

* `bash -n setup/k8s.sh` and `shellcheck setup/k8s.sh` passed.
* Six isolated Python tests passed: install and create, bad checksum,
  existing resources, creation failure, multiple nodes and readiness failure.
  An intermediate run failed two tests due to incorrect quoting in the mock
  node JSON; the fixture was corrected and the complete suite passed.
* Downloaded k3d v5.9.0 and kubectl v1.37.3 in temporary directories, checked
  their upstream checksums and executed their version commands. The k3d
  create flags and read-only JSON cluster listing were checked against the
  actual binary. The pinned k3s image tag exists in Docker Hub.
* No tools were installed to the user directory, and no cluster or Docker
  resources were created for this validation.

## Follow-up

Changed setup to use k3d's normal kubeconfig merge and context selection in
`~/.kube/config`, after checking for collisions. Existing unrelated entries
are preserved. The script warns when the calling shell has a different
`KUBECONFIG`; it cannot change the calling shell's environment. Seven isolated
tests, Bash syntax, and ShellCheck passed. No live cluster was created.

## Live setup failure and fix

The operator ran setup: tools installed and the `wharf` cluster was created,
but readiness verification failed because kubeconfig pointed to
`https://127.0.0.1:0`. Docker had assigned a real loopback port and the
single node was Ready when queried using that port. k3d v5.9.0 treats literal
`0` as the configured port rather than its random-port sentinel. Changed the
script to `127.0.0.1:random`, which its port parser resolves before cluster
creation. The existing failed cluster and kubeconfig are retained for
inspection; their repair requires a separate decision.

The operator approved recreation. Deleted only the failed `wharf` cluster
and its attached k3d volume, then ran the corrected setup successfully.
`kubectl` using the default config reports context `k3d-wharf` and one Ready
node. The default kubeconfig, Docker's loopback binding, and a regenerated
k3d kubeconfig all reported the same nonzero API port. ShellCheck and all
seven isolated tests passed again.

## Context and Traefik follow-up

The operator approved recreating the `wharf` test cluster with Traefik
disabled and a `wharf` context. Before deletion the existing cluster had one
server, zero agents, and only kube-system pods, including Traefik. Setup was
updated to pass `--disable=traefik` and rename its generated context, while
rejecting an existing context named `wharf`. Bash syntax, ShellCheck and eight
isolated setup tests passed. The approved cluster recreation succeeded: the
current context is `wharf`, the sole node is Ready, and `wharf smoke
--kube-context wharf` lists it. The server container has the persistent
`--disable=traefik` argument and no Traefik deployment, DaemonSet, Job or
HelmChart was found in kube-system.
