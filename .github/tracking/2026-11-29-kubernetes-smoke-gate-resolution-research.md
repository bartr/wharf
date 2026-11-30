# Kubernetes smoke: implementation gate resolutions

## Status, authorization and scope

Research only. The implementation-entry read found that the
[implementation plan](2026-11-29-kubernetes-smoke-implementation-plan.md)
explicitly blocked source changes on six research gates. The operator chose
to close those gates and produce an executable plan before implementation.
This record supplies that phase's evidence and recommended resolutions.
**It is not a completed backend or approval of an implementation plan.**

The operator approved updating setup and recreating the **Wharf test cluster**
with a 1024-PID limit. That approval includes removing the existing cluster's
workloads. The existing cluster has **not** been recreated or reconfigured.
The next plan must include this prerequisite and verification of its actual
effect. Do not remove other clusters, shared Docker images or caches.

Retain the earlier decisions: .NET smoke only, preparation inside pods,
controller-local evidence, no generated-image registry, no paid agent calls,
unchanged default Docker smoke, and experimental tested deny-egress.
`NET_ADMIN`, privileged pods, host runtime sockets, strict-offline equivalence,
generic Harbor Dockerfiles and Kubernetes continuation remain out of scope.

## Observed conditions and live probe results

Context `wharf` had exactly one Ready Linux amd64 node:
`k3d-wharf-server-0`, kubelet `v1.37.2+k3s1`, runtime
`containerd://2.3.7-k3s1`, allocatable memory `63514780Ki`,
pod CIDR `10.42.0.0/24`. Its read-only `configz` returned
`podPidsLimit=-1`, `failSwapOn=false`, and an empty `memorySwap` object.
The base image used by the probe pods resolved to:

```text
public.ecr.aws/x8v8d7g8/mars-base@sha256:c5819cdeced95efdd8fcdb98456e8913e8d476874ad7af9053f277f2017110e5
```

The probes were uncredentialed, foreground jobs in named tmux sessions. They
used temporary, exactly named namespaces. Failed probe resources were retained
for diagnosis and corrected continuation, not discarded to conceal failure.
The corrected runs subsequently deleted their own namespaces.

### Preparation, identity, CLI and actual verifier

* Separate agent and verifier pods copied their respective `app` directories
  and ran the existing Dockerfiles' apt SDK installation, restore and
  deterministic Git initialization commands. Both initial commits were
  `74b986dc75ca692b299b72492e68dcd44770ac58`; observed SDK was 10.0.404.
* Installation and `--version` succeeded without provider calls for Copilot
  1.0.117, Claude 2.1.332 and Codex 0.172.0. Each npm package version matched
  its selected exact version. These observations are not version defaults
  or evidence that a live provider invocation succeeds.
* A process launched with `setpriv --reuid=1000 --regid=1000 --clear-groups
  --no-new-privs --bounding-set=-all` verified UID/GID 1000, no supplementary
  groups, zero effective capabilities and `NoNewPrivs=1`. Attempting
  `setuid(0)` failed. A non-secret synthetic value arrived via exec stdin,
  not arguments, and was consumed without echoing it.
* The first run failed because a **root** Git read of the UID-1000-owned
  workspace triggered Git's dubious-ownership guard. The correction read
  agent Git state as UID 1000, as the existing Docker runner does. Do not
  solve this by weakening Git's ownership checks globally.
* The synthetic agent committed the greeting fix and created an untracked
  256-byte binary. Capture against the initial commit produced an 883-byte
  patch with SHA-256
  `79575728e38bf1bb0800cc52c0121ff4adf870e95821cdbcbc17dbd30cb22e04`.
  The separate verifier applied both changes; the binary matched exactly.
* The **actual verifier pod** connected to a separate pod TCP endpoint before
  isolation. After deny-egress selected it, three fresh connections failed
  with `ECONNREFUSED`, while an unrestricted control connected each time.
  Only then were hidden verifier inputs and the retained patch copied in.
* Running the unchanged `/tests/test.sh` produced reward 1, F2P 1/1 and P2P
  1/1. Post-verification fresh connections still failed for the verifier and
  succeeded for the control. The namespace contained only the owned deny
  policy.
* A final fresh verifier probe repeated pristine preparation, positive control
  and deny-egress admission, then assigned `/app`, `/tests`, `/logs` and the
  sibling home to UID/GID 1000. The unchanged grader ran using the same
  `setpriv` capability-dropping launch as the agent. It passed F2P 1/1 and
  P2P 1/1, applied the exact untracked binary, and remained denied egress
  after execution. This establishes feasibility of a non-root verifier
  command, separately from its trusted root preparation.

This demonstrates feasibility on the recorded cluster. It does not establish
Docker filesystem identity, a production backend, arbitrary fixture support,
cache equivalence, PID enforcement on the current node, or live agent quality.

### Disconnect, stopping, reaping and transfer

A second pod ran a trusted root PID-1 Python reaper, with no service-account
token and `allowPrivilegeEscalation=false`. A UID-1000 process started a
detached-session child. Terminating the exact local kubectl client did **not**
stop either remote process.

A root exec control enumerated UID-1000 processes inside this pod's private
PID namespace, opened Linux pidfds, sent SIGSTOP to the exact process handles,
and confirmed stopped states, including the detached child. SIGKILL through
those handles, followed by the PID-1 reaper, removed both processes; the pod
remained available for evidence transfer.

The first transfer-failure check found a real transport trap:
**this kubectl's `cp` returned exit 0 when the remote tar reported a missing
file.** A separate reproduction confirmed `kubectl-cp-exit=0`, while
`kubectl exec ... cat <missing-file>` returned 1. The corrected probe used
exec/tar, checked the exec exit code, validated archive membership and content,
and transferred the retained heartbeat after the explicit missing-file error.
Do not use a successful `kubectl cp` exit as sufficient evidence retention.

### Watch and UID-fenced deletion

A third namespace verified:

* `kubectl get networkpolicies --watch --output-watch-events` emitted the
  existing owned policy as an initial ADDED event.
* JSONPath output delivered newline-framed type, UID, resourceVersion and
  name for ADDED, MODIFIED and DELETED events. Adding an unexpected allow
  policy, modifying the owned policy and deleting the allow policy were
  each observed.
* `kubectl delete --raw /api/v1/namespaces/<name> -f -`, with a JSON
  `DeleteOptions.preconditions.uid`, refused a deliberately wrong UID with
  Conflict. The namespace remained undeleted with its original UID.
* The same request with the owned UID accepted cleanup.

This is a tested transport primitive, not proof of a production watchdog.
The [kubectl deletion source](https://raw.githubusercontent.com/kubernetes/kubectl/master/pkg/cmd/delete/delete.go)
also confirms raw deletion accepts a local file or stdin as the request body.
Ordinary name-based delete does not supply this protection.

## Gate 1: pipeline, transport and ownership

**Research resolution: adequate for planning.**

Existing agent seams are `IAgentImagePreparer`
(`src/wharf/Image/DockerAgentImagePreparer.cs:13`),
`IAgentWorkspacePreparer` and `IAgentRunner`
(`src/wharf/Agent/AgentContracts.cs:148`). `RunService` already injects them
and `AgentExecutionService` (`src/wharf/Run/RunService.cs:46`).
Verifier construction and image cleanup are embedded in its preparation-gate
callback (`src/wharf/Run/RunService.cs:609`, `:666`).

Recommend one new, explicitly named **verifier preparation seam**, returning
the selected `PristineVerifierService`, `PreparedVerifierRun`, and an async
resource lease. This is a new interface to implement, not an existing API.
Keep the existing Docker construction as the default; Kubernetes preparation
must never enter its image-build or image-removal branches.

Use the existing agent seams as follows: the image preparer admits the
supported fixture and returns the real base-image reference; the workspace
preparer creates a uniquely owned pod, waits for its pull/start and performs
bootstrap and exact CLI installation. Thus P still covers the actual pull,
preparation and retries. Return no fabricated image tag or success-shaped
cache hit. Agent evidence must explain that the recorded image is the pulled
parent, with pod-local preparation, not a Docker-derived image.

Add a kubectl transport with testable JSON/stdin, binary exec transfer and
watch operations using `ProcessStartInfo.ArgumentList`. No Kubernetes client
package currently exists in `src/wharf/wharf.csproj:19`; none is required for
these proven primitives. Every call supplies the chosen context, explicit
namespace where applicable, bounded request/process deadlines, and no TTY.
Do not mutate kubectl's current context.

Create a unique namespace per smoke invocation and record its UID before
admitting execution. Record each pod UID, role and logical-attempt/retry
identity. All cleanup uses exact recorded ownership and UID-precondition
raw deletion; a conflict is a cleanup warning, not permission to delete a
replacement resource. No Kubernetes Job, Deployment, automatic restart or
generic name-matching cleanup is needed.

Context preflight must require one Ready, schedulable Linux amd64 node,
sufficient allocatable memory and a verified PID limit, plus permissions for
namespace create/get/delete/watch; pod create/get/list/delete/watch; pods/exec
create; and NetworkPolicy create/get/list/delete/watch. `nodes/proxy` read is
needed for `configz`. All sampled permissions were allowed here. Actual
admission and enforcement still require the live preparation checks; RBAC
success alone is insufficient.

Smoke selects the task before execution (`src/wharf/Smoke/SmokeService.cs:60`).
Replace only the opt-in probe branch (`src/wharf/Command/CommandTree.cs:958`).
Propagate cancellation through smoke to `RunService.Execute`; current
`SmokeService.Run` does not pass it (`src/wharf/Smoke/SmokeService.cs:77`).
Retain K=N=P=1 and supported options; do not run Docker host checks for the
Kubernetes path.

## Gate 2: fixture bootstrap, admission and resources

**Research resolution: adequate for planning; node configuration is an
approved implementation prerequisite, not yet a tested outcome.**

Admit only task `smoke-dotnet`, schema 1.3, C# and the supported task settings.
The exact UTF-8 Dockerfile SHA-256 values are:

| Input | SHA-256 |
| --- | --- |
| `environment/Dockerfile` | `30de10bcadc81a9428e16bdfe9fd56dceb6a7a61f02c2dad92ed8a6684a37edb` |
| `tests/Dockerfile` | `e9f2adabed9fb61f367c7db5daf2f38d0556b2110df981d5a6cc530ece54e54e` |

Reject different Dockerfile bytes, unexpected Dockerignore behavior,
symlinks/reparse entries in transferred fixture inputs, preseeded Git metadata,
external task images, unsupported manifest environment overrides or mounts,
and unsupported tasks before pod creation. Validate the expected app project
and verifier inputs without logging hidden contents. Use the existing
`HarborTaskLoader` checksum unchanged; it deliberately excludes grader and
patch files (`src/wharf/Task/HarborTaskLoader.cs:13`), so it is **not** a
substitute for preparation-input validation.

Prepare agent `/app` from `environment/app` and verifier `/app` from
`tests/app`, separately. Reproduce both Dockerfiles' installation/restore/Git
order. Agent `/workspace` is a copy of its pristine `/app`; its home remains
the sibling `/home/wharf`. Never copy the task root into the agent.

Use one container per agent/verifier pod, no host network/PID/IPC, no hostPath
or runtime socket, no service-account token, `restartPolicy=Never` and an
8 GiB container memory limit. Root performs trusted preparation; agent
commands and Git capture run as UID/GID 1000 with cleared groups, no effective
capabilities and no new privileges. Verify these properties, not merely an
`id` string. No `NET_ADMIN` or privileged admission exception is required.
A cluster enforcing non-root-only Restricted admission must fail explicitly;
do not relabel it to bypass that policy.

Kubernetes has no Pod-defined PID limit; configure the local node using
K3s `--kubelet-arg=pod-max-pids=1024`, passed by the k3d setup to server 0.
[K3s flags](https://docs.k3s.io/cli/agent#customized-flags) and
[Kubernetes PID limiting](https://kubernetes.io/docs/concepts/policy/pid-limiting/)
establish this mechanism. Verify the node's `configz` PID policy after the
approved recreation: require 1024 in the validated node's
configuration and confirm each pod is placed on that node. Container cgroup
namespaces can hide the parent pod cgroup; do not mistake a child
`pids.max=max` for evidence that the configured parent limit is absent.
Retain any runtime/cgroup observations with their scope, rather than claiming
an unperformed parent-cgroup measurement. Reject an absent or unsuitable node
policy; do not substitute `ulimit -u`.

Using the shared pulled parent with isolated pod writable filesystems is the
operator-selected Kubernetes experiment, intentionally different from
Docker's task-derived child-image lifecycle. Do not claim its image cache,
swap behavior or resource policy is identical. Retain the observed policy
and actual image ID; do not delete the shared parent image.

## Gate 3: credentials and exact CLI selection

**Research resolution: adequate for planning; live provider efficacy deferred.**

Reuse `RunService.PrepareInvocation` and its existing credential resolution
(`src/wharf/Run/RunService.cs:1215`, `:1245`) and `CopilotAdapter` version and
argument rules (`src/wharf/Copilot/CopilotContracts.cs:107`, `:145`).
Credential source metadata remains separate from values.

Deliver the launch payload through redirected exec stdin into a trusted
launcher, never kubectl arguments, Pod environment, a Kubernetes Secret,
retained JSON or command logging. The launcher consumes it without echoing
and launches the unchanged provider arguments with the existing provider's
credential environment. For Codex, preserve the existing private
`CODEX_HOME/auth.json` mechanism and unset the bootstrap credential variable,
as the Docker runner does (`src/wharf/Agent/AgentExecution.cs:471`).
Remove temporary authentication material after stopping the command; never
copy agent home/credentials into the verifier or evidence.

Install only the selected package/version inside that agent pod. Validate its
package version and CLI version as UID 1000 against the adapter's exact
effective version before execution. All three CLI `--version` probes worked;
the probe did not exercise real login, a paid prompt, or model effectiveness.
The synthetic stdin test establishes transport without echo, not an
assurance that arbitrary provider output can never contain sensitive data.
Tests must ensure launch inputs and diagnostics do not expose credential
values, and reject unsupported credential modes rather than guessing.

## Gate 4: actual-verifier enforcement and change detection

**Research resolution: adequate for the approved experimental boundary,
not strict or permanent network isolation.**

Create a separate pristine verifier with no hidden inputs or model patch.
After all network-dependent installation/restore finishes:

1. Close preparation connections and wait for its commands/processes to exit.
   Existing-connection behavior on policy changes is implementation-defined;
   all test connections must be fresh and closed.
2. Establish positive TCP controls from the actual verifier and an unrestricted
   control to a ready endpoint in a separate, non-host-network pod. Check that
   its IP is not a node IP. No Service/DNS path is needed.
3. Create the owned deny-egress policy selecting only this verifier.
4. Start a namespace NetworkPolicy watch. Await the expected owned policy's
   initial ADDED event; reconcile the policy list/spec/UID and reject extras.
   Watch the owned verifier and namespace identity as well. Treat unexpected
   changes, malformed events, watch termination or transport loss as loss of
   proof, not a recoverable success.
5. With bounded propagation waits, require fresh negative verifier and positive
   control connections repeatedly. Accept expected socket denial such as
   refusal or timeout, but distinguish transport/probe execution failure.
   An unreachable control or an inconclusive negative fails closed.
6. Reconcile proof immediately before hidden transfer/execution. Introduce
   patch and tests only after admission succeeds. Keep watches and controls
   alive through verification; on invalidation stop the verifier and retain
   an explicit failure, never accept reward as an isolated result.
7. Repeat controls and reconcile policy/identities before accepting the
   verifier outcome.

The watch primitive and actual-pod controls were tested separately. Production
ordering, races, time bounds, malformed output and policy interference need
focused tests; they are not established by these probes.

There is **no Kubernetes transaction** tying an egress proof to hidden-file
transfer, nor an API proof that CNI enforcement stays active forever.
This design assumes trusted cluster administration and no out-of-band CNI/node
reconfiguration during the trial. Watches detect relevant API changes, not
every possible dataplane change; node traffic remains an exception. These are
explicit limits of the already approved experimental mode, not guarantees.
See [NetworkPolicy propagation and existing connections](https://kubernetes.io/docs/concepts/services-networking/network-policies/).

## Gate 5: evidence, cancellation, retry and cleanup

**Research resolution: adequate for planning, with interruption limits
explicitly retained.**

Use a trusted root PID-1 reaper and a remote command deadline independent
of controller connectivity. The agent's untrusted command/descendants all
run as UID 1000 in that private pod PID namespace. The tested freeze/pidfd
mechanism can stop this process set, including detached sessions, without
deleting the pod or losing its writable filesystem. Stop/freeze before
final patch capture; terminate and reap before accepting completion.
Never assume killing the local kubectl process stops remote work.

Run the Kubernetes verifier command under UID/GID 1000 with the same
capability-dropping launch so the command's process set is distinguishable
from the trusted root supervisor. Its root preparation is separate from
command execution. Existing Docker verifier execution runs as root; this
intentional Kubernetes identity difference must be explicit in the plan and
documentation. The final fresh verifier probe established the fixture's
required access with UID-1000-owned app, tests, logs and sibling home.

Preserve the initial agent Git commit, including committed changes, and reuse
the existing binary/untracked capture rules
(`src/wharf/Agent/AgentExecution.cs:494`). Retain stdout, stderr, trajectory,
debug logs where available, timing, usage/cost and versioned results. Reuse
the existing provider parsers; missing cost stays null, never zero-imputed.
Agent duration is command time, not bootstrap or evidence-copy time.

Use exec-based tar streams, not `kubectl cp` success alone. Stage controller
copies in fresh directories, reject escaping paths and symlink/hardlink
entries, validate required files and patch bytes/checksums, and only then
publish evidence. Missing files, interrupted streams, malformed archives or
required copy failures are explicit retention failures. Do not dispose a
resource lease or delete its namespace while recoverable required evidence
is still only in the pod. Retain resource UIDs and failure diagnosis for
manual recovery. Deletion failure after successful retention is a durable
cleanup warning; it must not replace the primary trial outcome.

`AgentExecutionService.ExecuteWithInfrastructureRetryAsync` currently catches
`AgentExecutionException` and immediately reads retained `result.json`
(`src/wharf/Agent/AgentExecution.cs:97`). A new runner cannot throw a transport
exception before evidence exists and rely on that path. The plan must make
typed transport/retention failure handling explicit, without fabricating a
normal result, losing the primary error or retrying over recoverable evidence.

Retain existing agent retry/terminal rules and verifier-only retry ownership.
`RunService.ShouldRetryVerifier` currently accepts every error starting
`Verifier` (`src/wharf/Run/RunService.cs:916`, `:965`), and its tests cover that
broad contract (`tests/wharf.Tests/RunServiceRetryTests.cs:53`).
New policy, admission and retention errors **must not** accidentally enter
that retry path. Add a backend-specific eligibility predicate/typed terminal
boundary while preserving existing Docker behavior; do not globally change
unrelated retry policy. Timeout/external termination retries reuse the
exact agent patch/cost, archive verifier evidence, and create a fresh verifier
pod under P. No pod/Job automatic retries or agent rerun for verifier failure.

Controller death or node/pod loss cannot guarantee complete final evidence.
The remote deadline prevents indefinite command execution when the controller
disconnects; a surviving pod retains files for manual recovery. A lost pod's
untransferred data may be unrecoverable. Record that failure/missing evidence
explicitly, do not report success or transparently recreate a logical trial,
and do not claim production recovery from these probes.

Finally, `RunResult.Status` describes batch completion, not trial reward
(`src/wharf/Run/RunService.cs:861`), and current Docker smoke returns exit 0
after execution (`src/wharf/Smoke/SmokeService.cs:85`). The new opt-in path
must explicitly distinguish completed execution from a passing, fully
retained smoke trial. Missing required evidence must cause nonzero failure,
not a completed-looking CLI response. Leave the default Docker behavior
unchanged unless a separate change is approved.

## Gate 6: provenance and continuation

**Research resolution: adequate for planning.**

Add compatible optional backend/context provenance to `RetainedRunMetadata`
(`src/wharf/Recovery/RetainedRunMetadata.cs:13`), not to operator defaults.
Absence means legacy Docker; explicit Kubernetes requires a nonempty context;
unknown backend, malformed values or inconsistent combinations fail.
Write it atomically with the selected task identity and secret-free effective
configuration before creating trial resources. Keep metadata readable for
inspection; add context, namespace/pod UIDs, image ID and experimental policy
evidence separately to the run/trial records.

Reject Kubernetes continuation at the common
`RetainedRunResumePlanner.Plan` after metadata read
(`src/wharf/Recovery/RetainedRunResumePlanner.cs:55`), including dry-run.
Both resume (`src/wharf/Command/CommandTree.cs:538`) and batch continuation
(`src/wharf/Run/BatchRunPlanning.cs:15`) reach it. Guard direct execution
resume as well. Do not make metadata reading itself reject a valid Kubernetes
record, since analytics/inspection also reads it
(`src/wharf/Reporting/AnalyticsExportDiscovery.cs:66`).
Use existing `AtomicFile.Replace` for JSON
(`src/wharf/State/AtomicFile.cs:5`). Old Docker records remain readable and
resumable without loading current operator defaults.

## Checkable implementation targets for the next plan

New type/file names below are **proposed targets**, not existing APIs:

* `src/wharf/Kubernetes/KubectlTransport.cs`: safe process/stdin transport,
  validated binary transfer, watch framing and UID-precondition deletion.
* `src/wharf/Kubernetes/KubernetesSmokeBackend.cs`: fixture admission,
  preflight, namespace/pod leases, bootstrap, provider launch, actual-pod
  enforcement and remote deadline/stopping scripts.
* `src/wharf/Run/VerifierPreparation.cs`: minimal verifier preparation/lease
  seam preserving Docker defaults.
* Existing smoke/command/run/agent/recovery files at the cited seams:
  opt-in propagation, terminal failure handling, provenance and continuation
  guards. Do not spread new backend logic into task payloads.
* `setup/k8s.sh` and `README.md`: approved local node PID configuration and
  safe recreation, then accurate experimental operation/limits. Include
  `docs/wharf.md` where current smoke contract requires clarification.
* Existing `SmokeServiceTests`, `RunServiceTests`, `RunServiceRetryTests`,
  `AgentExecutionTests`, `VerifierExecutionTests`,
  `RetainedRunResumePlannerTests` and `BatchRunTests`; add a focused
  `KubernetesSmokeTests` for the new transport/backend behavior.

Require unit/fault-injection checks for stdin non-disclosure, exact CLI
equality/identity, fixture rejection, watcher/probe ordering and invalidation,
archive errors, remote stopping, partial evidence, lease retention, retry
eligibility and continuation rejection. The actual new backend must then run
an uncredentialed deterministic-agent integration on the PID-limited cluster.
These research scripts are **not** a substitute for that integration.

Test platform detection found SDK 10.0.115 and xUnit v2/VSTest packages in
`tests/wharf.Tests/wharf.Tests.csproj:11`; no `global.json`,
`Directory.Build.props` or `Directory.Packages.props` exists. Use filtered
`dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter ...`, Release build
and `dotnet format wharf.slnx --verify-no-changes` with the existing tooling.
Long-running validations run in named tmux sessions. The referenced sibling
DeepSWE monitoring file is unavailable at `/home/bartr/deep-swe`; do not
invent its contents.

**Next phase: Plan in a fresh context.** Replace the blocked, generic gate
tasks with explicit prerequisites, interfaces, identity/retention outcomes
and focused exit criteria based on this evidence. Carry the remaining
production/integration checks as implementation acceptance tests, not claims
already proved. Obtain approval of the resulting executable plan before
source implementation.
