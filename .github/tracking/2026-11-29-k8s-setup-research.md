# Single-node k3d setup: research

The operator requested `setup/k8s.sh` for this host and chose installation of
missing tools plus cluster creation. Reuse the
[Kubernetes smoke research](2026-11-29-kubernetes-smoke-research.md): this is
only cluster setup, not a Kubernetes backend or a benchmark.

Existing scripts in `setup/` provision the host or Wharf itself
(`setup/base.sh:1`, `setup/wharf.sh:1`); the host bootstrap modifies system
configuration and is inappropriate for this isolated experiment. Docker is
available here; k3d and kubectl were absent on PATH when inspected.

The [k3d create command](https://k3d.io/stable/usage/commands/k3d_cluster_create/)
supports one server, zero agents, an API host binding, and flags disabling
default kubeconfig updates and context switches. The
[k3d kubeconfig command](https://k3d.io/stable/usage/commands/k3d_kubeconfig_get/)
prints a cluster-specific config. Kubernetes documents
[user-local installation and checksum verification](https://kubernetes.io/docs/tasks/tools/install-kubectl-linux/),
and requires kubectl within one minor version of the cluster. The k3d
[v5.9.0 release](https://github.com/k3d-io/k3d/releases/tag/v5.9.0) publishes
Linux binaries and checksums; k3s v1.37.2 and kubectl v1.37.3 were available
when researched.

Use pinned, checksum-verified user-local binaries when missing, a pinned k3s
image, an isolated kubeconfig, a loopback API, and explicit readiness checks.
Do not install Docker, change a current context, overwrite an existing
cluster/config, run smoke, or alter existing resources. An existing kubectl
must be version-compatible; the operator may need to update it.

**Evaluation:** verify script error handling and command construction with
isolated mocks, syntax and ShellCheck. A real cluster startup and readiness
remain unproven until an operator runs the script; no benchmark improvement
is implied.

## Follow-up decision

The operator subsequently requested the standard `~/.kube/config` instead of
an isolated file. k3d's
[kubeconfig implementation](https://github.com/k3d-io/k3d/blob/v5.9.0/pkg/client/kubeconfig.go)
merges cluster `k3d-wharf`, context `k3d-wharf`, and user
`admin@k3d-wharf`. Protect existing entries with those names before creating
the cluster; selecting the new current context is intentional. The earlier
isolation recommendation is superseded.

## Context and Traefik follow-up

The operator requested a context named `wharf` in `~/.kube/config` and
approved recreating the current test cluster without Traefik. k3d creates
the context `k3d-wharf` by default; `kubectl config rename-context` can
rename it. The upstream
[k3d cleanup code](https://github.com/k3d-io/k3d/blob/v5.9.0/pkg/client/kubeconfig.go)
removes its own `k3d-wharf` context by name, not a renamed context, so
document explicit removal of `wharf` when deleting the cluster.
[K3s packaged-component documentation](https://docs.k3s.io/installation/packaged-components#using-the---disable-flag)
specifies `--disable=traefik`; k3d's `--k3s-arg` passes it to the server.
Preflight must reject an existing `wharf` context as well as k3d's own names
so the rename cannot overwrite an unrelated context.
