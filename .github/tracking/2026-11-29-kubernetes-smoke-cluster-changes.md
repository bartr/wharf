# Kubernetes smoke: approved cluster recreation

## Authorization and scope

The operator approved implementation of the executable smoke plan and
recreation of the local `wharf` k3d cluster. Only that named cluster and its
renamed `wharf` kubeconfig context are in scope. Other clusters, kubeconfig
entries, shared images and caches must not be removed.

This is Task 1 of the
[implementation plan](2026-11-29-kubernetes-smoke-implementation-plan.md).
Runtime implementation and its evidence are tracked separately.

## Before recreation

Read-only inspection found one cluster, `wharf`, with one server and no agents.
Context `wharf` selects cluster `k3d-wharf` and user `admin@k3d-wharf`.
Only kube-system workloads were listed: CoreDNS, local-path provisioner,
metrics-server, and a completed Gateway API CRD installer. No smoke probe
workloads remained.

The earlier gate research measured `podPidsLimit=-1`; the current setup did
not configure a pod PID boundary.

## Change and validation

Setup now passes `--kubelet-arg=pod-max-pids=1024` to server 0 and explicitly
verifies the node's `configz` reports 1024 after readiness. It retains the
existing single-node layout, `wharf` context, Traefik exclusion, refusal to
overwrite existing resources, and installer cleanup behavior.

The README documents exact cluster/context recreation and its destructive
scope.

Validation completed in named tmux session `wharf-k8s-recreate-902db25e`,
with foreground commands and direct pane output:

* `bash -n setup/k8s.sh` and `./setup/k8s.sh --help`: passed.
* `k3d cluster delete wharf`, deletion of its renamed context, and
  `./setup/k8s.sh`: exit 0. Only cluster `wharf` was recreated.
* Read-only `configz`: `podPidsLimit=1024`, `failSwapOn=false`,
  `memorySwap={}`.
* Exactly one Ready, schedulable Linux amd64 node:
  `k3d-wharf-server-0`, UID `945954d1-0edc-4b8a-a05f-cc904e5df7f4`,
  kubelet `v1.37.2+k3s1`, runtime `containerd://2.3.7-k3s1`,
  allocatable memory `63514780Ki`.
* Context `wharf` was restored. The only installed HelmChart was
  `gateway-api-crd`; no Traefik workload or chart was listed.
* Reinvoking setup refused the existing cluster with exit 1 and preserved its
  node UID, confirming the non-overwrite guard still works.

This establishes the configured node PID policy, not an independently measured
parent pod cgroup limit. The new node has a recreated node-local image cache;
no warm-cache equivalence or timing improvement is claimed. Runtime integration
must record its actual pod placement on this node and its own evidence.
