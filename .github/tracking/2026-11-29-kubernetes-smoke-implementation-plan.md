# Kubernetes smoke implementation: executable plan

## Status, authority and evidence

**Approved for Implement by the operator on 2026-11-29; implemented, qualified
and accepted by fresh-context Review.** This
revision uses only the completed
[gate-resolution research](2026-11-29-kubernetes-smoke-gate-resolution-research.md).
All six gates are adequate for planning; their production checks below are
implementation acceptance tests, not already-proven backend behavior.
No source changes, cluster operations, paid trials or commits occurred in the
planning phase. The approved cluster recreation is now qualified in
[cluster changes](2026-11-29-kubernetes-smoke-cluster-changes.md); runtime
implementation and acceptance checks are recorded in
[implementation changes](2026-11-29-kubernetes-smoke-implementation-changes.md).

The operator approved changing setup and recreating **only the local `wharf`
k3d test cluster**, including its workloads, with a 1024-PID node policy.
Both setup and the specifically approved cluster recreation have completed.
Task 1 records their observed qualification, not a claim that the runtime
backend is already complete.

The research demonstrated all three selected CLI packages' installation and
UID-1000 version probes without provider calls, pristine UID-1000 verifier
F2P/P2P 1/1 with an exact binary patch, actual-verifier TCP deny controls,
remote-disconnect survival, pidfd stopping and PID-1 reaping, framed policy
watch events, and UID-fenced raw deletion. These were separate probes, not an
integrated production backend. Their namespaces and named tmux helpers were
cleaned up; durable outcomes remain in the research artifact.

## Supported outcome and boundaries

Implement explicitly opt-in `wharf smoke --kube-context` through the real run
pipeline, K=N=P=1, for `smoke-dotnet` only, with controller-local evidence.
Default Docker smoke, including its existing exit behavior, remains unchanged.
Kubernetes errors never fall back to Docker.

Use pod-local preparation from the real pulled parent image, not fabricated
derived-image tags, generic Dockerfile execution or a generated-image registry.
Keep agent and pristine verifier separate. Trusted root preparation and PID-1
supervision are permitted; agent commands, Git capture and Kubernetes verifier
commands run as UID/GID 1000 with cleared groups, no effective capabilities
and no new privileges. The non-root verifier is an intentional difference from
Docker's root verifier. No `NET_ADMIN`, privileged pods, host runtime sockets,
host namespaces or service-account tokens.

Verifier isolation is **experimental tested deny-egress**, not strict offline
or Docker `--network none` equivalence. It assumes trusted cluster
administration and no out-of-band CNI/node reconfiguration, permits the
NetworkPolicy node-traffic exception, and has no transaction joining proof to
hidden-input transfer. Watches and repeated controls mitigate observed API
changes; they cannot guarantee permanent dataplane enforcement.

## Execution rules

All tasks remain unchecked until the future
`2026-11-29-kubernetes-smoke-implementation-changes.md` records their checks
and outcomes. Execute in numbered order; prerequisites below identify actual
dependencies. File/line references are those established by the research.
Names marked **NEW** are implementation targets, not existing APIs.

Run the smallest relevant filtered xUnit/VSTest command after each source task:
`dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter '<selectors>'`.
Use named tmux sessions for long-running validations, with the command in the
foreground and stdout/stderr connected directly to the pane. Do not invent
instructions from the unavailable sibling DeepSWE monitoring file.

If a significant seam or assumption differs during implementation, record the
finding and pause dependent work for the owning RPI phase rather than silently
expanding the design.

## Ordered implementation tasks

### 1. [x] Establish the approved local PID-limited test environment

- **Prerequisite:** approval of this plan before entering Implement; cluster
  recreation itself already has the specific operator approval recorded above.
- **Targets:** `setup/k8s.sh`, `README.md`.
- Pass K3s `--kubelet-arg=pod-max-pids=1024` through k3d to server 0.
  Document the exact scoped recreation, then recreate only cluster `wharf`.
  Do not remove other clusters, shared images or caches.
- **Checks/exit:** retain setup/recreation outcomes and read-only node
  `configz` showing `podPidsLimit=1024`; identify the single Ready,
  schedulable Linux amd64 node and its allocatable memory/runtime.
  Later integration must verify each pod's placement on this node.
  Record runtime/cgroup observations with their actual scope: a child
  `pids.max=max` is not parent-pod evidence. Do not invent a measured parent
  limit or substitute `ulimit -u`.
- **Basis:** research Gate 2 and observed cluster conditions.

### 2. [x] Implement bounded kubectl transport and exact resource ownership

- **Prerequisite:** plan approval; independent of live cluster recreation.
- **Targets:** **NEW** `src/wharf/Kubernetes/KubectlTransport.cs`;
  **NEW** `tests/wharf.Tests/KubernetesSmokeTests.cs`.
- Use `ProcessStartInfo.ArgumentList`, explicit chosen context and namespace,
  no TTY, redirected stdin and bounded request/process deadlines. Do not
  mutate current context. Support JSON requests, binary exec/tar transfer,
  newline-framed watch events and raw UID-precondition deletion.
- Stage incoming archives in fresh controller directories. Validate exec exit,
  membership, required files, patch bytes/checksums; reject escaping paths,
  symlinks, hardlinks, truncation and malformed archives before publication.
  A successful `kubectl cp` exit is never proof of retention.
- Record namespace UID and pod UID/role/logical-attempt/retry identity.
  Delete only exact owned resources with recorded UID preconditions;
  conflicts retain the replacement and become cleanup warnings.
- **Focused tests/exit:** fake-process tests for context/namespace arguments,
  timeouts/cancellation, secret-bearing stdin non-disclosure, missing remote
  file despite exit 0, nonzero exec, interrupted/unsafe tar, watch framing and
  malformed/terminated streams, wrong-UID conflict and successful fenced
  cleanup. Required transfer failure is explicit, never an empty success.
- **Basis:** Gates 1/5; disconnect/transfer and watch/deletion observations.

### 3. [x] Add the minimal preparation lease seam and safe failure boundaries

- **Prerequisite:** Task 2 transport/ownership contract.
- **Targets:** **NEW** `src/wharf/Run/VerifierPreparation.cs`;
  `src/wharf/Run/RunService.cs:46`, `:609`, `:666`, `:916`, `:965`;
  `src/wharf/Agent/AgentExecution.cs:97`;
  existing `RunServiceTests`, `RunServiceRetryTests`, `AgentExecutionTests`.
- Introduce a **NEW verifier preparation interface/result** returning the
  selected existing `PristineVerifierService`, `PreparedVerifierRun` and an
  async resource lease. Keep Docker construction/image cleanup the default.
  Use existing `IAgentImagePreparer`, `IAgentWorkspacePreparer`, `IAgentRunner`
  for Kubernetes; no parallel scheduler or replacement execution pipeline.
- Define backend leases with explicit retention state: releasable after
  required evidence is published, held while recoverable required evidence
  remains remote. Generic disposal must not delete held pods/namespaces.
  Invocation cleanup must honor all held child leases.
- Handle typed Kubernetes transport/retention failures in
  `AgentExecutionService` without its unconditional `result.json` read.
  Preserve the primary error and available partial evidence; do not fabricate
  a normal agent result or retry over still-recoverable evidence.
- Add Kubernetes-specific verifier retry eligibility/typed terminal errors.
  Policy, admission, controller-loss and retention failures are terminal,
  even if named `Verifier...`; existing Docker retry behavior is unchanged.
- **Focused tests/exit:** default Docker preparation unchanged, both phases
  reachable through injected seams, release versus held leases, disposal
  after retention failure, absent agent `result.json` with preserved primary
  error, terminal Kubernetes errors excluded from broad prefix retries, and
  existing Docker retry cases still pass.
- **Basis:** Gates 1/5, including the two existing failure-path hazards.

### 4. [x] Admit the fixture and prepare uniquely leased pods under P

- **Prerequisites:** Tasks 2/3; Task 1 for live acceptance.
- **Targets:** **NEW** `src/wharf/Kubernetes/KubernetesSmokeBackend.cs`;
  existing agent preparation interfaces and `KubernetesSmokeTests`.
- Reject unsupported input before pod creation: only `smoke-dotnet`, schema
  1.3, C# and researched settings; validate exact UTF-8 Dockerfile hashes:
  agent `30de10bcadc81a9428e16bdfe9fd56dceb6a7a61f02c2dad92ed8a6684a37edb`,
  verifier `e9f2adabed9fb61f367c7db5daf2f38d0556b2110df981d5a6cc530ece54e54e`.
  Reject unexpected Dockerignore semantics, transfer symlinks/reparse entries,
  preseeded Git, external task images, unsupported overrides/mounts and missing
  expected project/verifier inputs without logging hidden contents.
  Preserve `HarborTaskLoader` checksum; it does not validate grader inputs.
- Preflight requires the chosen single Ready/schedulable Linux amd64 node,
  sufficient allocatable memory and `configz` PID policy 1024. Require the
  researched namespace/pod CRUD/watch, pods/exec, NetworkPolicy and nodes/proxy
  permissions. RBAC success does not replace actual admission/enforcement.
- Create one uniquely owned namespace per smoke invocation, one container per
  agent/verifier pod, `restartPolicy=Never`, 8 GiB memory limit and the security
  restrictions above. Reject incompatible non-root-only admission explicitly;
  do not relabel the namespace to bypass policy.
- Agent image preparation returns the real parent reference; workspace
  preparation owns pull/start/bootstrap/exact CLI installation under P.
  Keep verifier preparation and each preparation retry under the same P gate,
  releasing before commands execute. No Kubernetes Job/controller retries.
- Prepare agent `/app` from `environment/app`, verifier `/app` from `tests/app`,
  following each Dockerfile's installation/restore/Git order. Copy pristine
  agent `/app` to `/workspace`, with sibling `/home/wharf`. Never transfer task
  root or hidden inputs into the agent. Retain actual image ID and placement;
  do not delete the shared parent image or claim Docker cache/swap equivalence.
- **Focused tests/exit:** fixture rejection precedes resource creation,
  permission/PID/admission failures explicit, distinct pristine sources,
  truthful image provenance, security manifest shape and gate ordering.
  Live checks in Task 10 must prove bootstrap, identity and placement.
- **Basis:** Gates 1/2.

### 5. [x] Launch and stop agent commands with exact provider contracts

- **Prerequisites:** Tasks 2-4.
- **Targets:** `KubernetesSmokeBackend.cs`;
  `src/wharf/Run/RunService.cs:1215`, `:1245`;
  `src/wharf/Agent/AgentCli.cs:5`;
  `src/wharf/Agent/AgentExecution.cs:460`, `:471`, `:494`;
  existing `AgentExecutionTests`, new `KubernetesSmokeTests`.
- Reuse `PrepareInvocation`, credential resolution, adapter version/arguments
  and provider parsers. Install only the selected package/version; verify
  package and CLI exact effective version as UID 1000 before execution.
- Deliver credentials through exec stdin to the trusted launcher, never
  arguments, Pod environment, Kubernetes Secrets or retained/logged payloads.
  Launch unchanged provider arguments with existing credential environment;
  preserve private Codex `CODEX_HOME/auth.json` and unset its bootstrap
  variable. Reject unsupported modes. Remove temporary authentication after
  stopping; never export home/credentials to verifier or evidence.
- Use trusted root PID-1 reaping and a controller-independent remote deadline.
  Verify UID/GID, cleared groups, zero capabilities and no-new-privileges.
  Freeze UID-1000 processes via pidfds, including detached descendants, before
  final patch capture; terminate/reap before accepting completion.
  Killing a local kubectl client is not remote cancellation.
- Capture against the initial Git commit as UID 1000, preserving committed,
  binary and untracked changes with existing capture rules; do not weaken
  Git ownership checks. Separate command duration from preparation/copy time.
- **Focused tests/exit:** all three fake-provider launch contracts, mismatch
  and identity rejection, credential/diagnostic redaction, detached children,
  timeout/cancellation and disconnect behavior, exact binary/untracked patch.
  No paid provider invocation; live lifecycle remains Task 10 acceptance.
- **Basis:** Gates 3/5 and actual UID/CLI/disconnect probes.

### 6. [x] Enforce the actual pristine verifier before hidden transfer

- **Prerequisites:** Tasks 2-5.
- **Targets:** `KubernetesSmokeBackend.cs`;
  `src/wharf/Verifier/VerifierExecution.cs:331`;
  existing `VerifierExecutionTests`, new `KubernetesSmokeTests`.
- Finish network-dependent pristine preparation and close its processes and
  connections. Create a ready non-host-network endpoint pod and unrestricted
  control, leased to the invocation; verify endpoint IP is not a node IP.
  Establish fresh positive TCP connections from actual verifier and control.
- Create the owned verifier-selecting deny-egress policy. Start namespace
  policy watch, await the owned initial ADDED handshake, reconcile list/spec/
  UID and reject extras; watch namespace and verifier identity as well.
- Use bounded propagation waits and repeated fresh negative verifier/positive
  control connections. Expected socket refusal/timeout is distinct from
  probe/transport failure; unavailable control or inconclusive proof fails.
- Reconcile immediately before transfer/execution. Only admitted proof permits
  retained patch and hidden tests transfer. Apply to pristine verifier `/app`;
  give UID 1000 access to app/tests/logs/sibling home and run unchanged grader
  with the same capability-dropping command boundary.
- Keep watches and controls active through verification; malformed events,
  transport/watch loss, identity/spec changes or additive policies invalidate
  proof. Stop/freeze verifier, retain explicit terminal failure and do not
  accept reward as isolated. Repeat controls/reconciliation before acceptance.
- **Focused tests/exit:** handshake and full preparation/proof/transfer ordering;
  propagation delay, missing/unenforced policy, unrelated allow policy,
  modification/deletion, identity replacement, unreachable control, transport
  loss and transfer-time invalidation. No pre-admission hidden transfer;
  post-admission invalidation stops execution and rejects outcome.
  The integrated production races/controls require Task 10 live evidence.
- **Basis:** Gate 4; pristine UID-1000 verifier probe in Gates 2/5.

### 7. [x] Publish evidence and integrate bounded retries and cleanup

- **Prerequisites:** Tasks 3-6.
- **Targets:** `KubernetesSmokeBackend.cs`, `RunService.cs:137`;
  existing agent/verifier result paths, `State/AtomicFile.cs:5`;
  `RunServiceRetryTests`, `AgentExecutionTests`, `KubernetesSmokeTests`.
- Validate staged stdout/stderr, patch, trajectory/debug logs where available,
  timing, usage/cost and versioned results before atomic publication.
  Missing cost stays null; required retention failure remains explicit.
- Retry only eligible verifier timeout/external termination at its boundary:
  archive failed evidence under `verifier-retries/retry-N`, keep exact patch/
  cost, prepare a fresh verifier identity/workspace under P and repeat proof.
  Preserve agent retry/terminal rules and whole-trial identity; no reward-zero
  retry, agent rerun for verifier failure or Kubernetes automatic restart.
- Release leases only after required retention succeeds. Held leases retain
  exact resource identities and recovery diagnosis. Deletion failures after
  retention are durable cleanup warnings, not replacement trial outcomes.
- Controller transport loss stops acceptance; use reachable remote stop and
  deadline, retaining surviving pods for manual recovery. Controller death
  cannot promise final local writes; pre-retained ownership plus surviving
  pod files supports manual inspection only. Node/pod loss may destroy
  untransferred evidence: record missing evidence when the controller can,
  never claim success or transparently recreate the logical trial.
- **Focused tests/exit:** partial/interrupted copies, missing required files,
  cancellation, preparation/command timeouts, controller/pod loss, held
  namespace cleanup, verifier-only retry with unchanged patch/cost and fresh
  pod, terminal policy/retention failures, cleanup conflict/warning and
  unchanged Docker cases. No completed-looking success on required loss.
- **Basis:** Gate 5.

### 8. [x] Retain compatible provenance and forbid Kubernetes continuation

- **Prerequisites:** Tasks 3/4/7.
- **Targets:** `src/wharf/Recovery/RetainedRunMetadata.cs:13`;
  `RetainedRunResumePlanner.cs:55`; `src/wharf/Run/BatchRunPlanning.cs:15`;
  direct execution-resume path in `RunService.cs`;
  `RetainedRunResumePlannerTests`, `BatchRunTests`.
- Add optional backend/context metadata: absent means legacy Docker;
  Kubernetes requires nonempty context; unknown/malformed/inconsistent values
  fail. Atomically retain secret-free configuration and task identity before
  trial resources. Retain namespace/pod UIDs, actual image ID and experimental
  policy evidence in run/trial evidence, not operator defaults.
- Reject Kubernetes in the common resume planner, including dry-run and batch
  continuation, and guard direct execution resume. Valid metadata must remain
  readable for inspection/analytics; do not reject in the metadata reader.
- **Focused tests/exit:** Kubernetes inspection succeeds, all continuation
  paths reject before resources, malformed provenance fails, legacy Docker
  remains readable/resumable without current defaults, no secrets or context
  mutation.
- **Basis:** Gate 6.

### 9. [x] Wire opt-in smoke and document its exact acceptance contract

- **Prerequisites:** Tasks 3-8.
- **Targets:** `src/wharf/Command/CommandTree.cs:958`;
  `src/wharf/Smoke/SmokeService.cs:60`, `:77`, `:85`;
  `README.md`, `docs/wharf.md`; `SmokeServiceTests`, `RunServiceTests`.
- Replace only the context probe branch with real Kubernetes backend execution.
  Select/validate the task first, keep supported options and K=N=P=1, propagate
  cancellation into `RunService.Execute`, and skip Docker host checks only on
  this path. Retain metadata before backend resource creation.
- Kubernetes exit 0 requires a passing trial, valid final policy proof and all
  required evidence retained. `RunResult.Status` is batch completion, not
  reward; inspect retained trial outcomes. Reward-zero, unfinished, terminal
  error, cancellation or missing evidence exits nonzero. Do not alter default
  Docker smoke's current completed-execution exit behavior.
- Document supported fixture, context/RBAC/PID prerequisites, root preparation/
  non-root commands, stdin credentials, evidence/held-resource recovery,
  continuation rejection, parent-image/cache differences and experimental
  node/CNI limitations. No generic Harbor, strict isolation, performance or
  live-provider effectiveness claims.
- **Focused tests/exit:** real run seams invoked for both phases, context
  errors never fall back, selection/options/cancellation propagated, reward
  and retention determine Kubernetes exit independently of batch status,
  Docker preflight/options/execution/exit behavior preserved; help/docs match.
- **Basis:** Gates 1/5/6.

### 10. [x] Qualify the integrated backend and hand off to Review

- **Prerequisites:** Tasks 1-9 and their focused checks.
- **Targets:** affected tests and future
  `.github/tracking/2026-11-29-kubernetes-smoke-implementation-changes.md`.
- Run combined affected test selectors, `dotnet build wharf.slnx -c Release`,
  and `dotnet format wharf.slnx --verify-no-changes`; broaden regressions if
  targeted failures require it. Run long checks in named tmux sessions.
- On PID-limited `wharf`, exercise the actual new pipeline with an
  uncredentialed deterministic agent producing committed and untracked binary
  changes, separate pristine verifier and unchanged grader. Require reward 1,
  F2P 1/1, P2P 1/1, exact patch/binary retention and full required evidence.
- Retain context/node/runtime, configz PID policy and actual pod placement,
  resource/security/CLI/image identities, task checksum, proof controls/watch
  handshake, trial outcomes and cleanup. Probe installation/version for all
  three selected packages without paid calls; do not turn historical versions
  into defaults.
- Exercise integrated policy interference/watch loss, remote client disconnect
  with remote deadline/freeze/kill/reaping, missing/truncated transfer and held
  leases, verifier-only retry and wrong-UID deletion. Use deterministic fault
  injection for destructive controller/node/pod-loss cases; distinguish it
  from live evidence. Resolve implementation failures, retain failed outcomes
  and disclose unmeasured production cases.
- Verify default Docker selection and execution with focused regression
  evidence and an uncredentialed Docker fixture path, without paid providers.
  Clean only exactly owned resources whose required evidence is safe;
  deliberately held recovery resources must be reported, not erased.
- **Exit:** required checks pass with persistent evidence; missing acceptance
  evidence is explicitly blocking, not waived by old probes. Record execution
  separately from passing outcomes and propose keep/revise/reject/defer.
  Hand off to Review in a fresh context; no release, commit or paid comparison.

## Evaluation and parking lot

**Hypothesis:** the bounded opt-in Kubernetes path can complete this .NET smoke
workflow and retain inspectable evidence without changing Docker. Unit and
fault-injection tests establish the exercised contracts; Task 10 integration
establishes only the recorded cluster, fixture, lifecycle and tested network
paths. Passing those checks is not proof of production recovery, permanent
isolation or live agent quality.

Docker non-regression includes task checksum, exact CLI/provider contracts,
separate pristine verifier, binary/untracked capture, controller-local
evidence, logical-trial accounting, preparation gates, terminal rules/retries,
cancellation and cleanup. The different Kubernetes preparation, verifier UID,
resource/cache behavior and experimental network boundary are explicit, not
claimed equivalents.

Defer generic Harbor Dockerfiles, multi-node scheduling, distributed caches,
Kubernetes continuation/automatic recovery, strict offline isolation,
`NET_ADMIN`, generated-image registries and benchmark/cost/performance claims.
Cold/warm comparisons and real provider trials require separate authorization;
no numerical improvement target is inferred. Do not modify pinned task
payloads/checksums or shared caches to obtain a passing result.

**Current status: complete; experimental implementation kept by
[fresh-context Review](2026-11-29-kubernetes-smoke-implementation-review.md).**
The latest implementation passed 169 affected checks, 8 Kubernetes live checks
and 1 Docker live check, Release build and formatting. Destructive node or
controller death and paid-provider effectiveness remain explicitly unmeasured;
fault-injection and live evidence are distinguished in the changes artifact.
