# Copilot local-provider integration: review

## Disposition

**Keep provisionally the bounded implementation; defer full acceptance and the
effectiveness decision.** No high-confidence implementation defect was identified
in the reviewed scope. This is not a release qualification or permission to
start remote inference, provision infrastructure, or run comparative benchmarks.

Tasks 1–6 and 8 have code and automated/synthetic evidence. Task 6's required
live-smoke corroboration remains outstanding with task 7. **Task 7 is blocked,
not passed.** The hypothesis that the local provider can complete Wharf's
ordinary agent/patch/pristine-verifier pipeline remains **NOT proven**.

## Scope and evidence precedence

This fresh-context Review reused the existing
[research](./2026-12-04-copilot-local-provider-research.md),
[approved plan](./2026-12-04-copilot-local-provider-plan.md), and
[implementation evidence](./2026-12-04-copilot-local-provider-changes.md);
it did not repeat Research or Plan. The RPI workflow is credited to Microsoft
HVE Core through the repository's [RPI skill](../skills/rpi/SKILL.md).

Reviewed the existing dirty `dev` checkout at base commit
`9e50a128853daad62bdcea51c4527bf67141a33e`, including all tracked source/test
changes, directly related documentation, and these four untracked files directly:

- [LocalProviderRelay.cs](../../src/wharf/Copilot/LocalProviderRelay.cs)
- [LocalProviderNetwork.cs](../../src/wharf/Copilot/LocalProviderNetwork.cs)
- [LocalProviderRelayTests.cs](../../tests/wharf.Tests/LocalProviderRelayTests.cs)
- [LocalProviderNetworkTests.cs](../../tests/wharf.Tests/LocalProviderNetworkTests.cs)

The user's current statement, **"I don't have an existing, running remote vm"**,
and **"don't know"** about model evidence supersede the research's historical
description of a running GPU server. Those historical observations are not
evidence of an available endpoint today. No remote endpoint, model identity,
checksum, or runtime settings were inferred.

Only this review document was authored in the repository. No implementation
edits, worktree creation, commit, push, genuine smoke, or benchmark were performed.

## Findings

**No high-confidence code defects found.** This conclusion is limited to direct
code review and the checks below; it does not turn unexercised behavior into
accepted evidence.

### Plan and non-regression assessment

| Task | Reviewed evidence and outcome |
| --- | --- |
| 1: opt-in contract | [Provider validation](../../src/wharf/Copilot/CopilotContracts.cs#L25) pins Copilot 1.0.119, offline operation, valid identity/limits and private endpoint policy. [Environment resolution](../../src/wharf/Configuration/RunConfiguration.cs#L323) requires complete explicit policy; hosted defaults remain separate. Configuration and invalid-dry-run tests passed. |
| 2: immutable, secret-free retention | [Retained metadata](../../src/wharf/Recovery/RetainedRunMetadata.cs#L28) strips credentials and validates provider policy on write/read. [Resume/batch tests](../../tests/wharf.Tests/RetainedRunResumePlannerTests.cs#L14) cover round-trip policy, different current settings, invalid current defaults, and rejection of modified online policy. No new provider-default resolution was added to continuation. |
| 3: adapter and credential transport | [Local invocation settings](../../src/wharf/Copilot/CopilotContracts.cs#L277) use the pinned provider interface. [Adapter guards](../../src/wharf/Copilot/CopilotContracts.cs#L374) reject unsupported credential/routing combinations. [Credential resolution](../../src/wharf/Run/RunService.cs#L1334) selects the separate local bearer file; invocation JSON excludes its value. Adapter and Docker-argument tests passed. |
| 4: smoke propagation | [Smoke allowlist](../../src/wharf/Smoke/SmokeService.cs#L176) admits only the seven explicit Wharf policy variables. [Smoke execution](../../src/wharf/Smoke/SmokeService.cs#L86) still calls the ordinary run pipeline with the selected task. Configuration/hosted-path tests passed; this is not end-to-end local smoke evidence. |
| 5: relay isolation | [Network setup](../../src/wharf/Copilot/LocalProviderNetwork.cs#L38) checks local Docker transport and route overlap, creates an internal uniquely owned bridge, and installs its own UUID table. [Firewall rules](../../src/wharf/Copilot/LocalProviderNetwork.cs#L75) restrict INPUT/FORWARD. [Authorization](../../src/wharf/Copilot/LocalProviderNetwork.cs#L110) admits explicit owned agents. [Relay requests](../../src/wharf/Copilot/LocalProviderRelay.cs#L102) require source plus bearer, restrict routes, strip auth upstream, and refuse redirects. Synthetic positive/negative and creation-failure/cancellation checks passed. |
| 6: offline/no-fallback and hosted behavior | [Docker execution gate](../../src/wharf/Agent/AgentExecution.cs#L266), [credential/override clearing](../../src/wharf/Agent/AgentExecution.cs#L489), and [local DNS setting](../../src/wharf/Agent/AgentExecution.cs#L895) were inspected. The actual pinned CLI succeeded against synthetic inference and failed explicitly with disconnected upstream; source-scoped denial count did not increase during those CLI exchanges. Hosted argument/environment regression tests passed. Genuine smoke corroboration remains missing. |
| 7: genuine Wharf/Qwen Docker smoke | **Blocked.** No running VM/private endpoint or model/checksum/runtime evidence. No genuine model/tool/patch/verifier result was collected. |
| 8: implementation record | The [changes record](./2026-12-04-copilot-local-provider-changes.md) preserves failed compilation/assertion/measurement attempts, subsequent corrections, exact validation commands, the corrected source-scoped measurement, and the missing smoke evidence. The plan leaves task 7 unchecked. |

Additional lifecycle inspection confirmed:

- [Run preparation](../../src/wharf/Run/RunService.cs#L160) creates the managed
  route before output creation and registers agent workspaces, including retries.
  The Docker runner requires the matching in-memory authorization capability.
- [Revocation and disposal](../../src/wharf/Copilot/LocalProviderNetwork.cs#L137)
  target registered sources, the exact owned network identity, and the unique
  table, with explicit cleanup diagnostics. No broad unrelated-resource cleanup
  was added.
- [Local usage handling](../../src/wharf/Agent/AgentExecution.cs#L388) clears
  Copilot credits/USD cost rather than manufacturing a local-inference charge.
- The verifier does not join the relay network, and the existing retained-patch
  and pristine-verifier path was not replaced.

## Review execution versus observed outcomes

Followed the sibling DeepSWE `RUN_MONITORING.md`. SDK **10.0.115** and the
existing xUnit v2 / Microsoft.NET.Test.Sdk project use VSTest filtering; no
applicable global test-runner or shared package/build-property override was
found. No dependency installation was needed.

All commands below ran foreground in the newly created
`wharf-local-review:0.0` tmux pane, with stdout/stderr connected to that pane,
without outer redirection, backgrounding, or a logging pipeline. Explicit
per-command exit markers were observed.

```bash
WHARF_LOCAL_RELAY_INTEGRATION_TESTS=1 dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter "FullyQualifiedName~RunConfigurationTests|FullyQualifiedName~RetainedRunResumePlannerTests|FullyQualifiedName~CopilotAdapterTests|FullyQualifiedName~RunServiceTests|FullyQualifiedName~SmokeServiceTests|FullyQualifiedName~AgentExecutionTests|FullyQualifiedName~LocalProviderRelayTests|FullyQualifiedName~LocalProviderNetworkTests" --no-restore --logger "console;verbosity=detailed"
dotnet format wharf.slnx --verify-no-changes --no-restore --include src/wharf/Agent/AgentContracts.cs src/wharf/Agent/AgentExecution.cs src/wharf/Command/CommandTree.cs src/wharf/Configuration/RunConfiguration.cs src/wharf/Configuration/RunConfigurationRenderer.cs src/wharf/Copilot/CopilotContracts.cs src/wharf/Copilot/LocalProviderNetwork.cs src/wharf/Copilot/LocalProviderRelay.cs src/wharf/Recovery/RetainedRunMetadata.cs src/wharf/Run/RunService.cs src/wharf/Smoke/SmokeService.cs tests/wharf.Tests/AgentExecutionTests.cs tests/wharf.Tests/CopilotAdapterTests.cs tests/wharf.Tests/LocalProviderNetworkTests.cs tests/wharf.Tests/LocalProviderRelayTests.cs tests/wharf.Tests/RetainedRunResumePlannerTests.cs tests/wharf.Tests/RunConfigurationTests.cs tests/wharf.Tests/RunServiceTests.cs tests/wharf.Tests/SmokeServiceTests.cs
dotnet build src/wharf/wharf.csproj --configuration Release --no-restore
git --no-pager diff --check
```

| Check | Execution | Observed outcome |
| --- | --- | --- |
| Focused suite, including authorized synthetic Docker/CLI checks | Completed, exit 0 | **207/207 passed, zero skipped**, reported test-run time 16.1778 seconds. |
| Changed/new C# formatting, 19 files | Completed, exit 0 | No formatting changes required; verify-only. |
| Release build | Completed, exit 0 | Build succeeded. |
| Tracked diff whitespace check | Completed, exit 0 | No whitespace errors reported. |
| Genuine Wharf/Qwen smoke | **Not executed: blocked** | No outcome, tool trace, patch, verifier result, timing, or GPU-cost evidence. |
| Comparative benchmark | **Not executed: out of scope** | No effectiveness/accuracy/cost comparison claimed. |

The synthetic checks observed intended access 200, wrong bearer 403, unrelated
container denial, public egress and public DNS denial, and denial after
revocation. The deliberate blocked host-port probe first activated the
registered-agent denial counter; actual CLI success/failure added zero packets
to that source-scoped counter. This measures the exercised synthetic exchanges,
not every possible CLI/tool behavior or a live model's behavior.

Host and Docker daemon both reported **mini9**, not z01. The fixture was the
existing sanitized `wharf-task-env:smoke-go-7a5305107ba6` image; the copied CLI
was verified as 1.0.119 by the test. The synthetic model and token values were
test fixtures, not operator model evidence.

Post-test read-only inspection found only the baseline Docker nftables tables
(`ip nat/filter/raw`, `ip6 nat/filter`) and no relay-labeled networks.
Original containers `69962572ec2b` (`k3d-wharf-serverlb`) and `ec49492e8e11`
(`k3d-wharf-server-0`) remained running. Their connectivity/workloads were not
probed. The user's `auto` and implementation tmux panes were preserved; the new
review pane finished idle with its validation output retained.

## Acceptance gaps and follow-up destinations

1. **Evidence gap -> named future authorized task-7 smoke.** Obtain an
   operator-provided existing private endpoint/tunnel and exact model identity,
   artifact SHA-256, runtime/template/context settings, or explicit read-only
   permission to collect them. Do not invent these or provision a VM.
2. **Execution gap -> Implement, then fresh Review.** Once those prerequisites
   and execution authorization exist, use only a sanitized public fixture and
   the approved relay boundary. Retain the genuine Wharf container's tool use,
   patch, ordinary pristine-verifier outcome, invocation/network evidence,
   timing, and separate GPU-cost evidence, including failures. Do not substitute
   this synthetic check for that smoke or silently check off task 7.
3. **Comparative effectiveness -> new separately approved task/plan.** Even a
   future passing smoke would establish compatibility for that combination,
   not a comparative model benefit. No comparative run is authorized here.
4. **Code defects -> Implement if subsequently found.** None are raised by
   this review; no speculative implementation changes are requested.

## Evaluation decision and learning

The baseline cited in research is a historical standalone host CLI/API check,
not a Wharf Docker result. Review reproduced stronger but still synthetic
container/relay and pinned-CLI evidence. There is no matched genuine
before/after provider measurement, and no basis for a speed, accuracy, cost,
or model-effectiveness claim.

**Keep** the bounded implementation provisionally on the passing focused and
synthetic evidence; **defer** full outcome acceptance and improvement judgment
until genuine smoke. No release action is taken, and neither a rejection nor
a replan is warranted by the current evidence.

The bounded learning is that container access requires both authenticated
application routing and source/ingress/firewall/DNS controls; a private SSH
tunnel or offline flag alone is insufficient evidence. A denial counter must
be proven active and scoped to the agent to avoid unrelated-traffic confounding.
Compatibility evidence remains specific to the tested CLI/harness/settings,
and does not establish the missing Qwen model's behavior.
