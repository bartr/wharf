# Kubernetes smoke implementation: research

The operator requested a complete `wharf smoke --kube-context` execution,
replacing the current node-listing probe. The earlier
[smoke research](2026-11-29-kubernetes-smoke-research.md) remains the
baseline: a first single-node .NET experiment, controller-local evidence,
standard Kubernetes where possible, no published cache-image repository,
and unchanged Docker smoke.

## Current boundaries

* Smoke calls the real run pipeline (`src/wharf/Smoke/SmokeService.cs:40`).
  `RunService` injects the agent image, workspace and agent runners, but
  constructs Docker verifier image preparation and the Docker verifier runner
  within its execution path (`src/wharf/Run/RunService.cs:310`, `:612`).
* The .NET smoke agent and verifier Dockerfiles install the SDK, initialize a
  deterministic Git repository, and restore dependencies; the verifier image
  additionally copies hidden tests
  (`smoke/smoke-tasks/smoke-dotnet/environment/Dockerfile:1`,
  `smoke/smoke-tasks/smoke-dotnet/tests/Dockerfile:1`). Kubernetes can pull
  images, but does not execute these Dockerfile build steps.
* The retained patch, raw logs, usage and result summaries are created by the
  existing Docker lifecycle (`src/wharf/Agent/AgentExecution.cs:280`,
  `src/wharf/Verifier/VerifierExecution.cs:331`). A Kubernetes path must
  preserve their semantics and copy them to the controller before cleanup.
* The task explicitly requests a separate verifier with `no-network`
  (`smoke/smoke-tasks/smoke-dotnet/task.toml:16`). Kubernetes
  [NetworkPolicy](https://kubernetes.io/docs/concepts/services-networking/network-policies/)
  requires an enforcing network plugin, combines policies additively, and
  has node-traffic exceptions; creating a deny policy is not proof of Docker
  `--network none` equivalence. K3s documents an embedded controller
  [here](https://docs.k3s.io/networking/networking-services#network-policy-controller);
  this does not establish enforcement for every selected context.
* This host's `wharf` context has one Ready k3d node and permission to create
  pods, exec sessions, Secrets, and NetworkPolicies. Those permissions and
  runtime properties cannot be assumed on arbitrary clusters.

## Preparation decision

There is no general Dockerfile builder in the Kubernetes Pod API. The
alternatives have materially different scope:

1. Prepare the known .NET smoke environment inside pods from the existing
   pulled base image. This avoids an image registry and k3d-specific APIs,
   but needs a task-specific, checked bootstrap and does not implement
   arbitrary Harbor Dockerfiles or the existing warm image cache.
2. Build the unchanged task Dockerfiles on the controller using Docker and
   import the images into k3d. This preserves Dockerfile execution but
   requires local Docker and k3d-specific image transfer.
3. Build and push task images to a registry accessible by the cluster.
   This works with standard Kubernetes image pulls but introduces an image
   registry, contrary to the earlier preference.

The operator selected option 1, limited to pod preparation for the .NET
smoke fixture. Do not silently substitute it for generic Harbor Dockerfile
support or claim equivalent caching. A possible strict-isolation approach is a trusted init
container with `NET_ADMIN` that disables the pod network after preparation,
followed by a verifier container without that capability. This is a
hypothesis, not a validated design: pod filesystem sharing and exact
environment setup still need investigation, and Kubernetes
[Baseline Pod Security](https://kubernetes.io/docs/concepts/security/pod-security-standards/)
does not permit adding `NET_ADMIN`. The operator must explicitly approve any
such elevated capability; unsupported admission must fail closed.

The operator asked to document strict isolation for later evaluation and
approved an experimental verifier using a tested deny-egress NetworkPolicy.
`NET_ADMIN` is not approved. This is intentionally weaker than Docker
`--network none`: disclose the node-traffic exception, test enforcement and
fail closed when it cannot be demonstrated. Do not call it equivalent
isolation or use it for comparative benchmark claims.

## Local uncredentialed probes

On 2026-11-29, in `wharf` on the single-node k3d cluster, a temporary
namespace contained a base-image HTTP server, an unrestricted control pod,
and a pod selected by a deny-egress policy. The first probe treated anything
other than a timeout as failure: the selected pod received connection refused,
so that result was **inconclusive**, not proof of enforcement.

The second probe tested the same selected pod and destination while removing
and reapplying the policy. Its connection failed with `ECONNREFUSED` when the
policy was present, succeeded after policy removal, and failed again after
reapplication; the unrestricted control connected throughout. Both probes
deleted only their own temporary namespaces. This establishes enforcement for
that pod-to-pod TCP path on this cluster at that time, not general isolation,
node-traffic blocking, or enforcement on other contexts. A future
implementation must test the actual verifier pod after selecting it and before
copying hidden material, and fail closed on an inconclusive test.

A separate uncredentialed pod preparation probe copied only the agent's
`environment/app`, ran the .NET Dockerfile's apt installation, restore and
deterministic Git initialization commands, and completed successfully. It
observed .NET SDK 10.0.404, Node v24.22.1, npm 11.19.1, and initial Git commit
`74b986dc75ca692b299b72492e68dcd44770ac58`. It ran as root in a disposable
pod and did not install or execute an agent CLI, prepare a verifier, compare
the Docker-produced filesystem, validate UID 1000 access, or measure warm
startup. The temporary namespace was deleted. These observations show
feasibility of the installation commands, not equivalent execution or cache
behavior.

## Recommended implementation boundary and unresolved evidence

Recommend a dedicated Kubernetes smoke backend, integrated with the run
pipeline rather than a Docker fallback. Constrain it to the validated .NET
fixture and reject changed or unsupported Dockerfile semantics explicitly.
Prepare the agent and a separate pristine verifier from the pulled base image;
do not place verifier tests in the agent pod. Preserve the existing
`1000:1000` agent identity, exact CLI version and provider-specific credential
semantics (`src/wharf/Agent/AgentCli.cs:5`,
`src/wharf/Agent/AgentExecution.cs:460`). Deliver credentials without command
arguments, persistent Kubernetes Secrets, or retained configuration.

Isolate the verifier after network-dependent preparation, verify policy
enforcement before introducing its patch and tests, then copy evidence to the
controller before deleting resources. A fresh namespace avoids unrelated
additive policies but requires explicit permissions and resource-scoped
cleanup. The current agent patch capture includes binary and untracked changes
(`src/wharf/Agent/AgentExecution.cs:494`); copying stdout alone is insufficient.
Verifier retry, cancellation, timeout, policy propagation and failed evidence
copy require targeted tests. Avoid claiming tested isolation from merely
creating the policy.

The existing retained plan contains task identities and effective configuration
but no backend or context (`src/wharf/Recovery/RetainedRunMetadata.cs:13`).
Persist backend provenance and either support Kubernetes resume correctly or
reject it explicitly; never resume it silently as Docker. The current
`--kube-context` action still only lists nodes and rejects other smoke options
(`src/wharf/Command/CommandTree.cs:909`, `:958`).

**Evaluation:** compare with the existing Docker smoke contract using the
same task checksum and exact CLI version, retain complete evidence and
failures, and keep Docker behavior unchanged. Mocks and an uncredentialed
cluster test precede any paid live trial. Preparation equivalence, strict
offline verifier isolation, failure/cancellation evidence, and cache-state
comparability remain unproven.

**Decision:** proceed to a checkable RPI plan in a fresh context. Distributed
cache, multi-node support, arbitrary Harbor Dockerfiles, strict isolation and
performance claims remain deferred. No end-to-end Kubernetes smoke run has
been implemented or demonstrated.

## Implementation-entry research: PID resource-policy gate

The implementation plan explicitly blocks dependent source changes until its
research gates have evidenced and approved resolutions. At implementation
entry, direct inspection identified a resource-policy decision that must be
resolved before the cluster validation can satisfy non-regression:

* Docker agent creation applies `--pids-limit 1024` alongside `--memory 8g`
  (`src/wharf/Agent/AgentExecution.cs:871`). Kubernetes exposes a kubelet
  `podPidsLimit` setting rather than a corresponding per-container Pod field;
  see [Kubernetes PID limiting](https://kubernetes.io/docs/concepts/policy/pid-limiting/).
* A read-only query of
  `/api/v1/nodes/k3d-wharf-server-0/proxy/configz` on context `wharf`
  returned `podPidsLimit: -1`, `failSwapOn: false`, and an empty `memorySwap`
  object on 2026-11-29. The local test node therefore does not currently
  establish the agent's required PID boundary.
* The setup creates the node without an explicit kubelet PID setting
  (`setup/k8s.sh:119`). Node configuration is not a Pod admission setting.
  Reconfiguring or recreating the cluster is an operator-impacting change,
  and must not be done silently on this shared host.

Recommend an explicit Kubernetes preflight requiring an evidenced node PID
limit no greater than 1024 and sufficient capacity, plus setup configuration
for newly created clusters. A one-container agent pod can use that per-pod
limit without sharing its budget with a bootstrap sidecar. Do not replace
the cgroup PID boundary with `ulimit -u` or claim that an unlimited node
preserves it. Applying the setting to the existing test cluster requires
operator approval; otherwise fail preflight there and defer live integration.
This finding keeps the dependent implementation and validation gates open.

## Gate-resolution follow-up

The operator selected research gate closure before source implementation.
The subsequent [gate-resolution research](2026-11-29-kubernetes-smoke-gate-resolution-research.md)
records exact pipeline seams, uncredentialed preparation/CLI/identity and
actual-verifier outcomes, remote disconnect and process stopping, the
`kubectl cp` exit-status failure, tested watch framing and UID-precondition
deletion, and compatible provenance/continuation boundaries. Use that record
to revise the blocked implementation plan in a fresh Plan context. Its
remaining production checks are implementation exit criteria, not claims
that the backend has already been built or qualified.
