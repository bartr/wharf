# Kubernetes smoke implementation changes

## Authority and scope

Implement only, following the approved
[implementation plan](2026-11-29-kubernetes-smoke-implementation-plan.md) and
[gate-resolution research](2026-11-29-kubernetes-smoke-gate-resolution-research.md).
The parent's cluster recreation/PID evidence is recorded separately in
[cluster changes](2026-11-29-kubernetes-smoke-cluster-changes.md).
No pinned task files, checksums, setup script, README, plan, commits, releases,
paid prompts, shared images or caches were changed by this runtime work.

## Runtime changes

- Explicit-context kubectl ArgumentList/stdin/JSON transport, bounded process
  deadlines, framed watches, exec-tar retention with member/type/required-file
  and remote SHA-256 validation, and raw UID-precondition deletion.
- Rooted PID-1 reaper and protected root command/deadline state; UID-1000
  capability-free/no-new-privileges launch, pidfd stopping of detached
  descendants, reaping, UID-1000 Git capture and separate command timing.
- Actual parent-image/pod-local preparation, exact selected package/version
  probes, stdin-only credential payloads and transient private Codex auth.
- Existing RunService agent seams and new verifier preparation/acceptance
  lease seams; no additional scheduler and no Docker fallback.
- Separate pristine verifier; positive controls, initial policy/pod/namespace
  watch handshakes, repeated deny/allow controls and spec/identity reconciliation
  before hidden transfer, through grading and final retained acceptance.
- Held evidence leases preserve their namespace; cleanup failures are durable
  warnings. A held verifier also holds its deny policy, endpoint and control.
  Kubernetes terminal errors cannot enter broad Docker verifier
  prefix retries, whole-trial retry or an unconditional agent result read.
- Compatible backend/context metadata and guards on planner, batch/direct
  continuation. Inspection remains supported.
- Opt-in smoke runs real phases with K=N=P=1 and requires passing reward plus
  retained evidence/final proof for exit zero (`passed`, otherwise
  `qualification-failed`). Ordinary Docker completion status/exit behavior remains.
- Admitted pod security/resources are validated, including rejection of
  additional init/ephemeral containers. Routine provenance projects observed
  node/pod/configz fields rather than persisting arbitrary annotations or
  environment/configuration payloads. Actual pristine commit and SDK version,
  image ID, command-only duration and OOM-counter evidence are retained.
- Original root-owned stdout/stderr and protected root control state cannot
  be replaced by UID 1000 while commands run. Missing originals are retention
  failures; no helper invents empty output. Reachable transport failure stops
  the remote command and retains partial evidence without a normal result.
- Both agent and verifier leases require an explicit trusted result-publication
  callback. A preexisting or remotely supplied `result.json`/`trial-result.json`
  cannot release a new lease after failed local publication. The verifier
  callback runs only after the existing atomic write, including retained
  timeout results; the default Docker service has no callback.

The additional acceptance-lease method is a narrowly necessary implementation
detail: final proof is checked after the existing verifier has atomically
published its result, not merely when its remote command ends. It does not
claim a transaction between CNI enforcement, hidden transfer and publication.

## Files owned by this implementation

Created:

- `src/wharf/Kubernetes/KubectlTransport.cs`
- `src/wharf/Kubernetes/KubernetesScripts.cs`
- `src/wharf/Kubernetes/KubernetesSmokeBackend.cs`
- `src/wharf/Kubernetes/KubernetesPolicyProof.cs`
- `src/wharf/Kubernetes/KubernetesIdentityWatch.cs`
- `src/wharf/Run/VerifierPreparation.cs`
- `tests/wharf.Tests/KubernetesSmokeTests.cs`
- this changes artifact.

Modified:

- `src/wharf/Agent/AgentContracts.cs`, `AgentExecution.cs`
- `src/wharf/Command/CommandTree.cs`
- `src/wharf/Copilot/CopilotContracts.cs` (reuse existing version normalization)
- `src/wharf/Recovery/RetainedRunMetadata.cs`, `RetainedRunResumePlanner.cs`
- `src/wharf/Run/RunService.cs`
- `src/wharf/Smoke/SmokeService.cs`
- `src/wharf/Verifier/VerifierExecution.cs`
- `tests/wharf.Tests/SmokeServiceTests.cs`, `BatchRunTests.cs`
- `docs/wharf.md`.

The BatchRun test's synthetic `.git` marker makes repository-local TMPDIR
quota-audit discovery hermetic; it changes no batch runtime behavior.

## Validation log (execution versus outcome)

All long commands run in named tmux sessions with foreground commands and
direct pane stdout/stderr. Runtime validation uses a repository-local tmux
socket and TMPDIR under `.validation/`, never an agent-created `/tmp` file.

1. `wharf-kube-build`: initial Release build exited 0.
2. `wharf-kube-unit`: failed compilation (required RunConfiguration constructor
   arguments omitted in a new test). Failure retained in its pane; corrected
   using the existing smoke configuration resolver.
3. `wharf-kube-unit-2`: combined Kubernetes/Smoke/RunServiceRetry/
   RetainedRunResumePlanner selectors excluding live tests: **103/103 pass**,
   exit 0. `.validation/test-results/kubernetes-affected-2.trx`.
4. `wharf-kube-live`: real pipeline failed safely at pod admission because the
   existing Docker execution identity contained Kubernetes-invalid separators.
   Runtime now uses an independent unique DNS-safe pod name while retaining
   the complete logical identity. Failed run:
   `.validation/kubernetes-live-20261130025544/`; TRX:
   `.validation/test-results/kubernetes-live.trx`. Namespace cleanup was
   UID-fenced; no agent command ran.
5. `wharf-kube-live-2`: real preparation installed Copilot 1.0.117 but its
   UID-1000 version probe inherited root HOME and failed extracting into
   `/root/.cache/copilot`. A direct uncredentialed reproduction confirmed
   EACCES. UID-1000 exec now explicitly sets the sibling home/cache.
   Failed run: `.validation/kubernetes-live-20261130025637/`; TRX:
   `.validation/test-results/kubernetes-live-2.trx`. Its preparation pod is
   held for diagnostics, then recovered and UID-fenced cleaned.
6. `wharf-kube-live-3`: a misplaced helper produced compilation errors.
   Corrected its class scope; retained the failed pane.
7. `wharf-kube-live-4`: actual Copilot version text is not a requested-version
   string. Provider-specific output parsing now feeds the existing exact
   three-part normalizer. Failed run:
   `.validation/kubernetes-live-20261130030314/`.
8. `wharf-kube-live-5` and `wharf-kube-watch-test`: live kubectl's tabwriter
   converted JSONPath TAB framing into spaces. A separate subprocess
   reproduction confirmed this. Framing now uses explicit pipe separators.
   Failed run: `.validation/kubernetes-live-20261130030536/`; failed watch:
   `.validation/test-results/kubernetes-watch.trx`.
9. `wharf-kube-live-acceptance`: **4/5 pass**. The real CLI/backend trial
   already returned exit 0 and reward 1/F2P/P2P 1/1; the remaining assertion
   read fractional JSON `1.0` with `GetInt32`. Corrected to `GetDouble`.
   `.validation/test-results/kubernetes-live-acceptance.trx`.
10. `wharf-kube-final`: **165/166 pass**. Repository-local TMPDIR exposed the
    BatchRun test's quota-audit ancestor assumption; fixed the synthetic
    repository marker. Subsequent affected selectors: **167/167**, then
    **168/168** after additional bounded failure coverage.
11. `wharf-kube-final-2` and `-3`: Release builds/affected selectors completed,
    but formatting verification failed. Directory-only formatter include did
    not recursively format the new files. Corrected to explicit C# inputs.
12. `wharf-kube-final-4`: affected **168/168**, Release build and full formatting
    passed; live **6/8**. Both remaining failures were acceptance fixture
    issues, not a failed grader:
    - The CLI/backend again passed reward 1/F2P/P2P 1/1, but host `git apply`
      discovered the enclosing Wharf checkout and silently skipped the
      independent binary fixture. Scoped `GIT_CEILING_DIRECTORIES` fixes this.
      The retained patch independently applied with exact expected 256-byte
      files before rerunning. Run:
      `.validation/kubernetes-live-20261130033045/`.
    - Sending SIGTERM to endpoint PID 1 did not terminate it; Linux PID-1
      signal semantics left the positive control reachable, correctly allowing
      the       trial. The fixture now observes original UID/container termination,
      rather than treating successful signal delivery as termination.
      Run: `.validation/kubernetes-policy-interference-endpoint-loss-20261130033238/`.
13. `wharf-kube-final-5`: affected **168/168**, Release build/full formatting
    passed; live **7/8**. Exact binary acceptance now passed. Endpoint PID 1
    also ignored an in-namespace SIGKILL without a handler. The trusted endpoint
    now installs a SIGTERM handler, and the fixture observes termination before
    checking failed positive controls. The failed namespace was conservatively
    held; all verifier logs/control/pristine files were hash-validated and
    copied before original-UID cleanup. First manual recovery failed safely
    because it misread the cleanup-event shape and tried to inspect an already
    deleted agent; corrected recovery exited 0. Both recovery panes and snapshots
    remain. Failed run:
    `.validation/kubernetes-policy-interference-endpoint-loss-20261130033838/`.
14. `wharf-kube-final-6`: affected **168/168**, Kubernetes live **8/8**,
    Docker live **1/1**, Release build and full formatting passed, exit 0.
    A subsequent tightly coupled retention refinement added explicit verifier
    publication confirmation (instead of trusting disposal plus file existence)
    and a focused stale-result/failed-publication test. This is required to
    apply the same safe publication contract to both phases; it introduces no
    alternate verifier or scheduler.
15. `wharf-kube-final-7`: **169/169 affected**, **8/8 Kubernetes live**,
    **1/1 Docker live**, Release build and full formatting passed; complete
    chain exited **0**. This qualifies the latest frozen runtime source,
    including the trusted verifier-publication callback.

No acceptance is inferred from separate historical research probes.

## Final qualification commands

Platform: .NET SDK 10.0.115, net10.0, xUnit v2/VSTest. No new dependencies.
All commands use `TMPDIR=/home/bartr/wharf/.validation`, direct foreground
tmux output, repository root, and existing project tooling.

```bash
dotnet test tests/wharf.Tests/wharf.Tests.csproj \
  --filter '(FullyQualifiedName~KubernetesSmokeTests|FullyQualifiedName~SmokeServiceTests|FullyQualifiedName~RunServiceTests|FullyQualifiedName~RunServiceRetryTests|FullyQualifiedName~AgentExecutionTests|FullyQualifiedName~VerifierExecutionTests|FullyQualifiedName~RetainedRunResumePlannerTests|FullyQualifiedName~BatchRunTests)&Category!=KubernetesLive&Category!=DockerLive' \
  --logger 'trx;LogFileName=kubernetes-final-7-affected.trx' \
  --results-directory .validation/test-results
dotnet build wharf.slnx -c Release --no-restore
dotnet format wharf.slnx --verify-no-changes --no-restore
WHARF_KUBE_INTEGRATION=1 dotnet test tests/wharf.Tests/wharf.Tests.csproj \
  --no-build --filter 'Category=KubernetesLive' \
  --logger 'trx;LogFileName=kubernetes-final-7-live.trx' \
  --results-directory .validation/test-results
WHARF_DOCKER_INTEGRATION=1 dotnet test tests/wharf.Tests/wharf.Tests.csproj \
  --no-build --filter 'FullyQualifiedName~UncredentialedDockerSmokeStillRunsExistingPipeline' \
  --logger 'trx;LogFileName=kubernetes-final-7-docker.trx' \
  --results-directory .validation/test-results
```

Final outcome: **178/178 selected checks passed**, Release build passed,
formatting verification passed. This is targeted qualification, not a claim
that the entire repository test suite ran. Retained TRX:
`.validation/test-results/kubernetes-final-7-{affected,live,docker}.trx`.
Foreground command/output evidence:
`.validation/tmux-evidence/wharf-kube-final-7.txt`.

Latest integrated passing run:
`.validation/kubernetes-live-20261130035051/copilot-deterministic-uncredentialed-default-1.0.117/smoke-1/`.
Its trial `smoke-dotnet__0be3b693/result.json` is `passed`; the unchanged
verifier retains reward **1**, F2P **1/1**, P2P **1/1**, agent status
`completed`, null cost and final proof. CLI exit **0**, smoke status `passed`.

Latest live fault/retry evidence:

- `.validation/kubernetes-policy-interference-additive-policy-20261130035157/`
- `.validation/kubernetes-policy-interference-endpoint-loss-20261130035242/`
- `.validation/kubernetes-transport-watch-20261130035327/`
- `.validation/kubernetes-transport-poll-20261130035350/`
- `.validation/kubernetes-retry-20261130035417/`
- `.validation/kubernetes-copy-loss-20261130035530/`
- Docker regression: `.validation/docker-smoke-20261130035558/`.

## Integrated acceptance and evidence contract

The actual CLI parser is invoked with:

```text
smoke --kube-context wharf --tasks /home/bartr/wharf/smoke/smoke-tasks --include smoke-dotnet --output-directory <retained-output> --cli copilot --cli-version 1.0.117 --model deterministic-uncredentialed --verbose
```

An internal invocation factory replaces only the provider command with an
explicitly uncredentialed deterministic shell script. It fixes the greeting,
commits `committed.bin`, and creates `untracked.bin`; both binary files contain
256 known bytes. It exercises the actual preparation, RunService scheduler,
agent execution/capture, pristine verifier, unchanged grader, result retention
and CLI exit path. There is no public fake-agent flag or alternate scheduler.
The final invocation's `<retained-output>` is
`/home/bartr/wharf/.validation/kubernetes-live-20261130035051`.

The separate rooted lifecycle control starts a detached UID-1000 child,
expires its 500 ms remote deadline, and observes zero remaining UID-1000
processes after pidfd stopping/PID-1 reaping. It is a control, not an agent
timeout being mislabeled a successful trial.

All three package/version probes are real and uncredentialed:
Copilot **1.0.117**, Claude Code **2.1.332**, Codex **0.172.0**.
Observed SDK is **10.0.404**; agent and verifier initial commit
`74b986dc75ca692b299b72492e68dcd44770ac58`.
Selected task checksum:
`0be3b6936837b4cd4f0a6e35d550500383d97b22f7fb391f21fbb9f727011f5f`.
The actual pulled image ID observed during integrated execution is:
`public.ecr.aws/x8v8d7g8/mars-base@sha256:c5819cdeced95efdd8fcdb98456e8913e8d476874ad7af9053f277f2017110e5`.
Each run records its own pod/namespace UIDs, node placement, image ID,
identity, controls and cleanup; this is not a fabricated child-image identity.

Final passing identities:

| Resource | Name | UID |
| --- | --- | --- |
| Namespace | `wharf-smoke-a83404f4d3cf4a93` | `9c188545-be38-4847-8278-9d1df78da6fc` |
| Agent | `agent-f9966c95f28b4c0a981` | `b7d89331-5708-4cac-acd2-d04b450c68bc` |
| Verifier | `verifier-05021a3871bf4d6d` | `9d58fbed-52c6-4e11-9615-db59f046c1ad` |

All pods were on `k3d-wharf-server-0`, node UID
`945954d1-0edc-4b8a-a05f-cc904e5df7f4`, Linux amd64,
kubelet `v1.37.2+k3s1`, containerd `2.3.7-k3s1`, allocatable memory
`63514780Ki`, verified parent policy `podPidsLimit=1024`.
UID-1000 commands reported cleared groups, `CapEff=0`, `NoNewPrivs=1`;
admitted pods reported the actual 8 GiB limits and security shape.

Independent binary application retained
`binary-patch-validation/validation.json` with exact expected bytes:
committed SHA-256
`40aff2e9d2d8922e47afd4648e6967497158785fbd1da870e7110266bf944880`,
untracked SHA-256
`cd6816b77f68d70001fc3eaa4d42bdd67cb5973b3151cc5292ecc02a3daac6ab`.
The separate remote-deadline control retained exit 137, `timedOut=true`,
502 ms command duration and zero remaining UID-1000 processes.

Live acceptance separates observations from injection:

- Real .NET grading, original-byte binary patch application, exact three CLI
  probes, deadline/reaping, policy ordering and final retained proof.
- Real additive-policy creation and actual endpoint termination, both before
  hidden transfer; no hidden test or patch is transferred on failed proof.
- Real framed watch initial handshake and wrong-UID deletion conflict.
- Injected local kubectl watch EOF/poll exit loss around the real backend.
  Poll loss stops the reachable remote command and retains partial evidence;
  the immediate watch-EOF case fails before agent launch.
- Injected removal of original agent stdout exercises required-copy failure,
  held pod/namespace and explicit partial recovery; no empty file is fabricated.
- Injected verifier `sleep 60` with a 500 ms deadline causes one verifier-only
  retry, two distinct verifier pods, one agent pod, identical retained patch
  and unchanged null agent cost. No cost is imputed. Existing RunService retry
  tests cover non-null cost preservation.
- Uncredentialed Docker smoke exercises the ordinary Docker pipeline.

## Recovery and cleanup

Historical preparation namespaces `wharf-smoke-6582f67984d44291`,
`wharf-smoke-3416223bfec04345` and `wharf-smoke-8ff771afedb64145`
were diagnosed, retained and explicitly UID-fenced cleaned; they are not
still deliberately held.

Fault acceptance snapshots the original UID, copies available logs and
protected control evidence to each run's `explicit-partial-recovery/`, records
`explicit-test-partial-recovery`, then releases only original registered
resources. The failed trial remains failed. Policy/control resources are held
with unreleasable verifier evidence until this explicit recovery.

The final-5 endpoint fixture's recovered namespace was
`wharf-smoke-144aa80837a34c2f`; retained recovery is under its
`smoke-1/explicit-endpoint-fixture-recovery-2/`.

Final read-only inventory `.validation/kubernetes-final-inventory.json` reports
**zero remaining owned smoke/watch namespaces**, exactly one node and
**Ready=true**. No recovery resources remain deliberately held. Only recorded
UID-fenced resources were cleaned; shared parent/cache images were untouched.
Failed TRX, run and pane evidence remain under `.validation/`. Twenty-one exact test-created quota
audits whose run paths were `.validation/wharf-batch-*` were removed from
tracking; unrelated artifacts were untouched.
All 23 completed runtime tmux helpers were captured to
`.validation/tmux-evidence/` and closed by their exact session handles.
Routine local qualification/recovery scripts were removed after evidence
retention; failed run, archive, TRX and pane evidence was preserved.

## Evaluation

**Propose keep and hand off to Review in a fresh context:** the latest source
completed the approved bounded .NET smoke and exercised acceptance checks with
persistent evidence, including Docker non-regression. A release or separate
Review decision is not implied.
Installation/version probes are not evidence of live provider effectiveness.
No paid prompt, destructive node/controller death, general CNI reconfiguration
or strict offline equivalence was measured. Policy mutation/deletion/replacement
are covered by focused validation/fault tests, not all by destructive live
variants. Tested deny-egress remains experimental, with the node-traffic,
trusted-administration and CNI limits in the research/runtime documentation.
Node loss can destroy still-remote evidence. Actual cost stays null for
uncredentialed commands, and no comparative speed/cache/swap claim is made.
Additional destructive loss and policy variants belong to a named Research
follow-up; paid-provider effectiveness requires separate authorization.
