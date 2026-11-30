# Single-node k3d setup: plan

Research: [k8s setup](2026-11-29-k8s-setup-research.md); the existing
[smoke research](2026-11-29-kubernetes-smoke-research.md) covers the future
experiment. The baseline is no k3d or kubectl on this host's PATH; no live
cluster or performance baseline has been established.

1. [x] Add `setup/k8s.sh`: validate prerequisites, install only missing pinned
   tools with checksums, and refuse collisions; create exactly one server and
   no agents, with a loopback API and isolated kubeconfig. Verify readiness.
   Never overwrite existing configuration, change the current context, or
   delete unrelated resources.
2. [x] Document invocation, dependencies, kubeconfig usage, cleanup, and the
   fact that Wharf cannot yet run smoke on Kubernetes.
3. [x] Validate syntax and ShellCheck, and exercise success and error paths
   with isolated mocks. Record actual outcomes and remaining live evidence.

**Exit criteria:** setup completes only after one node reports Ready; failures
are explicit and preserve resources for inspection. Existing Docker and kube
contexts are unaffected. A live setup is a separate operator action, and a
smoke/performance comparison is deferred to the Kubernetes backend work.

## Follow-up: default kubeconfig

The operator requested the standard config instead of isolation.

1. [x] Merge into `~/.kube/config` and select `k3d-wharf`; reject matching
   cluster, context, or user entries and retain unrelated entries.
2. [x] Update usage and validate missing/existing config, collisions and
   failure paths with isolated tests. Live creation remains deferred.

## Follow-up: wharf context and no Traefik

1. [x] Reject context-name collisions and rename the newly created
   `k3d-wharf` context to `wharf`; pass `--disable=traefik` to the server.
2. [x] Update setup tests and README, including manual context removal on
   cluster deletion. Preserve the in-progress Kubernetes probe changes.
3. [x] Validate syntax, ShellCheck and focused setup tests. With the
   operator's approval, recreate only the existing `wharf` cluster; verify
   the real context, single Ready node, probe, and absence of Traefik.
