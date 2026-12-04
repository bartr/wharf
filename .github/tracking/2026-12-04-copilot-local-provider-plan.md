# Copilot local-provider integration: plan

## Phase boundary

Plan only. This plan is derived solely from
[`2026-12-04-copilot-local-provider-research.md`](./2026-12-04-copilot-local-provider-research.md)
and the user's route-policy decision below. No code, tests, smoke, benchmark, or
additional research is performed in this phase.

The implementation phase must start in a fresh chat/context with this plan
opened. Review must start in another fresh chat/context with the research,
plan, and implementation evidence opened.

## Outcome and evaluation contract

Enable an explicit opt-in local Copilot custom-provider path through Wharf's
ordinary run and smoke flow, then demonstrate a genuine Wharf Docker smoke
against the operator's Qwen model. Preserve the existing hosted-provider path,
container/verifier isolation, credential boundaries, and retained run policy.
Use only a sanitized public smoke fixture; never send sensitive code to a
third-party provider.

**Improvement hypothesis:** an explicitly configured local provider can
complete Wharf's existing Docker agent and verifier pipeline while preserving
hosted behavior and producing reproducible, secret-free retained evidence.
This is a hypothesis, not a proven benefit. The standalone Copilot CLI success
in the research is not Wharf smoke evidence.

**Evaluation method and evidence levels**

1. Focused automated tests establish configuration, propagation, secrecy,
   offline/no-fallback, resume, hosted-path, and network-boundary behavior they
   specifically exercise.
2. A genuine Wharf Docker smoke establishes that the local-provider settings
   reach the container, the agent can use tools and produce a patch, and the
   pristine verifier pipeline retains its ordinary evidence.
3. Retained smoke evidence records provider/model identity, model artifact
   checksum, runtime settings, pinned CLI version, effective non-secret
   configuration, result, and timing. Keep GPU rental/runtime cost distinct
   from Copilot AI Credits; do not manufacture a Copilot charge.

Do not claim provider effectiveness beyond observed evidence. No numerical
performance target is inferred from the research. A comparative benchmark is
out of scope for this smoke and must not start until this smoke and any
benchmark-specific authorization are complete.

**Non-regression criteria:** absent the opt-in configuration, hosted runs retain
their existing invocation behavior. Resume uses the originally retained
provider policy, not current defaults. Secrets never enter retained plans,
arguments, output, or trial evidence. Offline mode has no GitHub-auth or
public-provider fallback. The inference service is not publicly exposed, and
other local containers cannot use the route.

## User decision and blocking security gate

The user selected: **require a dedicated, authenticated and source-restricted
host relay; block the smoke until implementation design and isolation are
validated.**

The exact relay mechanism and authorization boundary are not established by the
research. Treat them as an implementation security gate, not as permission to
invent a route. Before enabling the route, specify and validate how the Wharf
agent container is authorized, how other local containers are denied, how the
private SSH tunnel is reached, and how the relay avoids public exposure. The
SSH tunnel alone does not authenticate local clients. Do not use host networking,
an unrestricted bridge listener, or a publicly exposed inference endpoint as a
shortcut. If a concrete design cannot meet and demonstrate these conditions,
stop before the live smoke and ask the user; do not weaken the gate.

## Ordered implementation tasks

1. [x] **Define the opt-in provider contract.**
   - **Targets:** [`RunConfiguration.cs`](../../src/wharf/Configuration/RunConfiguration.cs),
     [`CopilotContracts.cs`](../../src/wharf/Copilot/CopilotContracts.cs),
     [`RunConfigurationTests.cs`](../../tests/wharf.Tests/RunConfigurationTests.cs),
     [`CopilotAdapterTests.cs`](../../tests/wharf.Tests/CopilotAdapterTests.cs).
   - Specify the minimal explicit provider identity, endpoint, wire model,
     offline behavior, and prompt/output limits needed by the ordinary run and
     smoke path. Preserve the current hosted-provider defaults when absent.
     Use only a provider configuration interface verified for the pinned CLI;
     the research establishes experimental environment-variable behavior for
     CLI 1.0.119, not a stable interface for other versions.
   - **Exit criteria:** focused tests prove valid local configuration is
     opt-in, invalid/incomplete values fail explicitly before output creation,
     and absence of the option preserves hosted configuration behavior.
   - **Evidence:** research, “Observed baseline” (CLI 1.0.119 compatibility
     caveat); “Wharf findings” (`RunConfiguration.cs:46,212`,
     `CopilotContracts.cs:106,175,181`).

2. [x] **Retain provider policy immutably and without secrets.**
   - **Targets:** [`RetainedRunMetadata.cs`](../../src/wharf/Recovery/RetainedRunMetadata.cs),
     [`RunConfigurationRenderer.cs`](../../src/wharf/Configuration/RunConfigurationRenderer.cs),
     [`CommandTree.cs`](../../src/wharf/Command/CommandTree.cs), and the
     existing retained-run/resume tests.
   - Retain the effective non-secret provider identity, endpoint, model limits,
     and offline policy as part of the run's immutable effective
     configuration. Keep credentials outside retained configuration and
     restore the retained provider policy on resume and batch continuation;
     do not read newer user defaults to change it.
   - **Exit criteria:** tests demonstrate round-trip retention, resume
     immutability when current defaults differ, and absence of credential
     values from run plans/rendered configuration.
   - **Evidence:** research, “Wharf findings” (`RetainedRunMetadata.cs:25`,
     `CommandTree.cs:295`, `docs/batched-runs-prd.md#11-configuration`,
     `RunConfigurationRenderer.cs:13`).

3. [x] **Pass the provider invocation settings through the Copilot adapter.**
   - **Targets:** [`CopilotContracts.cs`](../../src/wharf/Copilot/CopilotContracts.cs),
     [`RunService.cs`](../../src/wharf/Run/RunService.cs),
     [`CopilotAdapterTests.cs`](../../tests/wharf.Tests/CopilotAdapterTests.cs).
   - Pass only the required provider settings to the agent invocation using
     the pinned CLI's verified interface. Keep provider secrets in an
     established separate credential source; never put secrets in arguments,
     retained policy, logs, rendered commands, or trial evidence. Offline
     local-provider operation must not fake a GitHub credential or silently
     fall back to GitHub-hosted inference.
   - **Exit criteria:** adapter tests assert the expected non-secret
     invocation configuration, prove secret redaction/non-retention, and fail
     closed when local offline operation would require an unsupported
     credential or fallback.
   - **Evidence:** research, “Wharf findings”
     (`CopilotContracts.cs:106,181`, `RunService.cs:1255`).

4. [x] **Propagate only the approved settings through smoke.**
   - **Targets:** [`SmokeService.cs`](../../src/wharf/Smoke/SmokeService.cs),
     [`SmokeServiceTests.cs`](../../tests/wharf.Tests/SmokeServiceTests.cs).
   - Extend smoke's ordinary `RunService` path and explicit environment
     handling only as required for the opt-in provider contract. Do not rely on
     arbitrary host-shell environment inheritance.
   - **Exit criteria:** smoke tests show configured provider policy reaches the
     ordinary run invocation and the absent-option path remains unchanged.
     Smoke continues to use the normal verifier path and retains its evidence.
   - **Evidence:** research, “Wharf findings” (`SmokeService.cs:40,155,174`).

5. [x] **Design and validate the isolated host relay before enabling live access.**
   - **Targets:** implementation/network boundary selected only after the
     design gate; corresponding focused tests and/or a non-public,
     non-destructive validation procedure.
   - Produce a concrete design for the user-approved dedicated,
     authenticated, source-restricted host relay. Demonstrate that only the
     intended Wharf agent can reach the private SSH tunnel and that other
     local containers cannot use the relay. Verify the actual Docker host and
     network rather than assuming the research host is `z01`; keep the remote
     inference API private and the local route off public interfaces.
   - **Exit criteria:** recorded positive access from the intended agent
     boundary, negative access from an unrelated local container, and evidence
     that no public listener/exposure is created. If any assertion cannot be
     established, stop and ask the user before smoke; do not substitute a
     weaker route.
   - **Evidence:** research, “Wharf findings” (`AgentExecution.cs:445`,
     `RunService.cs:382`) and “Recommended approach” / “Evidence gaps”.

6. [x] **Prove offline/no-fallback and hosted non-regression.**
   - **Targets:** [`CopilotAdapterTests.cs`](../../tests/wharf.Tests/CopilotAdapterTests.cs),
     [`AgentExecutionTests.cs`](../../tests/wharf.Tests/AgentExecutionTests.cs),
     [`RunConfigurationTests.cs`](../../tests/wharf.Tests/RunConfigurationTests.cs),
     [`SmokeServiceTests.cs`](../../tests/wharf.Tests/SmokeServiceTests.cs).
   - Add focused checks that offline invocation does not require GitHub
     authentication, contact GitHub or another public inference provider, or
     switch providers on local endpoint failure. Verify the failure is
     explicit. Retain a hosted-path regression case.
   - **Exit criteria:** tests distinguish an offline local success from
     endpoint failure and show there is no success-shaped fallback; hosted
     behavior without local-provider options remains covered. The live smoke
     must also retain enough sanitized invocation/network evidence to verify
     the no-fallback requirement without exposing credentials.
   - **Evidence:** research, “Observed baseline” (offline standalone test and
     compatibility limits); “Alternatives not selected”; “Evidence gaps”.

7. [ ] **Run the genuine Wharf Docker smoke with the sanitized fixture.**
   - **Targets/evidence:** existing smoke task under
     [`smoke/smoke-tasks/`](../../smoke/smoke-tasks/), the normal smoke output,
     and a changes/evidence record under `.github/tracking/`.
   - Only proceed after tasks 1–6 pass and the relay gate is satisfied. Use a
     sanitized public fixture, the operator's already-running Qwen GPU pod,
     and the private SSH tunnel. Do not stop or terminate the user's GPU pod.
     Record the exact model artifact checksum and runtime settings; separate
     GPU cost from Copilot billing evidence.
   - Run the smoke foreground inside a named `tmux` session, with stdout and
     stderr connected to its pane; follow `RUN_MONITORING.md` from the sibling
     DeepSWE repository. Do not background, redirect, or wrap the job in an
     outer logging pipeline.
   - **Exit criteria:** evidence proves the Wharf Docker agent—not a
     standalone host CLI—used the local provider, invoked a tool on the
     sanitized fixture, retained a patch, and completed the ordinary pristine
     verifier flow. Report success, failure, or missing evidence truthfully;
     do not treat a unit test or standalone CLI check as smoke success.
   - **Evidence:** research, “Outcome and scope”, “Observed baseline”,
     “Wharf findings” (`SmokeService.cs:40,155`, `AgentExecution.cs:445`,
     `RunService.cs:382`), and “Evidence gaps”.

8. [x] **Record implementation and evaluation evidence for the fresh review.**
   - **Targets:** `.github/tracking/2026-12-04-copilot-local-provider-changes.md`
     and this plan's checkboxes, updated only in the implementation context.
   - Record each task's evidence, executed-command status separately from
     observed outcomes, smoke result, provider compatibility limits, and any
     remaining evidence gaps. Keep failed smoke evidence; do not replace it
     with a later run without recording both.
   - **Exit criteria:** all completed tasks have checkable evidence; unmet
     criteria remain unchecked with an explicit blocker. Open a fresh context
     for review rather than reviewing in the implementation context.
   - **Evidence:** RPI skill's Implement/Review phase contracts and shared
     evaluation contract.

## Implementation checkpoint

Tasks 1–6 and 8 have implementation evidence in the
[changes record](./2026-12-04-copilot-local-provider-changes.md):
207/207 focused tests, including the dedicated Docker relay and actual pinned
CLI against a synthetic provider, changed-file formatting, and a Release build
passed. Task 6's live-smoke corroboration remains part of unchecked task 7;
the synthetic success is not a genuine Wharf/Qwen smoke.

The user approved Wharf-managed narrowly scoped relay/network/firewall
resources and trusted host/Docker administrators. The relay isolation gate
was then implemented and validated. The user subsequently confirmed there
is no existing running remote VM and no model evidence. Task 7 remains blocked
on an authorized private endpoint, exact model/checksum, and runtime settings.
No VM was provisioned and no smoke, benchmark, commit, or push was performed.
Proceed to fresh-context Review of the implementation with this explicit
acceptance-evidence gap, not a claim that the full outcome is qualified.

## Parking lot / stop conditions

- **Relay details:** resolved and validated during Implement within the
  user-approved ownership/trust boundary. Keep the same isolation for any
  future genuine smoke; do not substitute a weaker route.
- **Pinned CLI/provider protocol:** standalone evidence is for Copilot CLI
  1.0.119 and the research does not establish stability across versions.
  Verify only the exact pinned CLI and server/model combination used; do not
  generalize.
- **Model/runtime reproducibility:** blocked because no running VM or model
  evidence is available. Capture checksum and runtime settings during a
  future authorized smoke; do not infer them or provision infrastructure
  without authorization.
- **Benchmarking:** no comparative run is authorized by this smoke plan.
  Consider benchmark execution only after successful smoke evidence and a
  separate approved benchmark plan.

## Explicitly not included

- Public exposure of the inference service, unrestricted host-interface
  listeners, host-network agent execution, or unapproved relay access.
- Sending sensitive or private code to any third-party system.
- Changing verifier isolation or bypassing the pristine verifier pipeline.
- Terminating the operator's GPU pod.
- Comparative benchmark execution, manufactured Copilot costs, or claims of
  model/provider effectiveness beyond the retained smoke evidence.
- Commit or push.
