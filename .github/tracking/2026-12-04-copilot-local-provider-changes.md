# Copilot local-provider integration: implementation evidence

## Status

Implementation and synthetic validation are complete through tasks 1–6.
The user approved Wharf-managed, narrowly scoped relay/network/firewall
resources and the trusted host/Docker-administrator boundary. Dedicated
synthetic test networks, private relay listeners, and nftables tables were
created and removed; no remote inference route or GPU pod was accessed.
The genuine Qwen smoke remains blocked: the user subsequently confirmed,
**"I don't have an existing, running remote vm"**, and does not have the model
evidence. No VM was provisioned, and no smoke, benchmark, commit, or push ran.
The evidence below separates prior guarded implementation checks from the
subsequently approved relay work. Fresh-context Review is the next code
validation phase; the genuine smoke is still an explicit unmet criterion.

The approved [plan](./2026-12-04-copilot-local-provider-plan.md) and its cited
[research](./2026-12-04-copilot-local-provider-research.md) were read in a fresh
Implement context. Research was reused, not repeated. The plan's outcome,
evaluation method, non-regression criteria, and exclusions remain unchanged.

## Ordered task evidence

1. **Complete — opt-in provider contract.** The research's Observed baseline
   establishes experimental success for CLI 1.0.119, but does not record the
   exact custom-provider environment variable names, value shapes, model
   selection syntax, or provider-authentication interface. It establishes
   `COPILOT_OFFLINE=true`, but that alone does not configure or authenticate
   the provider. Implementing guessed settings would not satisfy task 1's
   requirement to use a verified pinned-CLI interface. After the initial
   pause, the user authorized bounded implementation-time verification.
   `copilot --version` confirmed installed CLI 1.0.119; its own
   `copilot help environment` explicitly documents `COPILOT_OFFLINE`,
   `COPILOT_PROVIDER_BASE_URL`, `COPILOT_PROVIDER_TYPE`,
   `COPILOT_PROVIDER_WIRE_API`, `COPILOT_PROVIDER_WIRE_MODEL`,
   `COPILOT_PROVIDER_MAX_PROMPT_TOKENS`,
   `COPILOT_PROVIDER_MAX_OUTPUT_TOKENS`, and
   `COPILOT_PROVIDER_BEARER_TOKEN`. It states that setting the provider URL
   removes the GitHub-authentication requirement, and offline mode disables
   GitHub authentication, telemetry, web tools, GitHub MCP, and auto-update.
   This is pinned-interface evidence, not proof of actual network isolation.
   Official provider/configuration documentation was consulted only to
   clarify these fields; the installed pinned help is the version-specific
   evidence.
   Added `CopilotLocalProvider` and explicit all-or-none
   `WHARF_LOCAL_PROVIDER_{NAME,URL,MODEL,MAX_PROMPT_TOKENS,MAX_OUTPUT_TOKENS}`
   configuration. Local operation requires `--cli-version 1.0.119`, default
   effort, offline mode, positive limits, and an IP-literal private/loopback
   `/v1` endpoint without embedded credentials. No provider defaults or
   arbitrary host `COPILOT_*` inheritance are introduced.
   Verification: foreground tmux `wharf-local-implement`, task 1 commands
   below; **78/78 tests passed**, exit 0. Tests cover opt-in/hosted defaults,
   incomplete input, unsafe endpoints without secret echo, version/offline
   restrictions, and invalid dry-run without output-directory creation.
2. **Complete — immutable retention.** Provider policy round-trips through
   the existing run-plan configuration; retained reads validate local policy.
   JSON/text rendering includes only non-secret policy; existing credential
   stripping/redaction is preserved. Resume and batch previews identify the
   retained provider without resolving current provider settings or user
   defaults. A modified online retained policy fails without rewriting it.
   Verification: configuration/resume combined filter, **96/96 passed**,
   exit 0. The first execution failed to compile because the new test lacked
   `using Wharf.Run`; that import was fixed before the successful rerun.
3. **Complete — adapter propagation.** The adapter
   emits only the pinned CLI's verified OpenAI/completions, wire-model, limit,
   and offline settings. Local credentials require a separate bearer-token
   file (`~/.wharf/copilot-local-provider` in ordinary run preparation);
   configured GitHub credentials are never reused for it. Secret values use
   the existing process-credential transport, not invocation arguments or the
   non-secret environment dictionary. Invocation JSON excludes credential
   values. Missing/unsupported credential sources fail without a hosted
   version probe. The initial implementation blocked all local execution.
   Following relay validation, `RunService` requires the complete managed
   relay policy before output creation and registers each intended agent
   during preparation, including retries. The Docker runner requires that
   network's in-memory authorization capability, not a bypass flag.
   Verification: adapter/run-service combined filter, **31/31 passed**, exit 0.
4. **Complete — smoke configuration propagation.** Extended smoke's explicit
   environment allowlist with the five Wharf provider-policy variables and
   the subsequently approved two relay-policy variables.
   Raw `COPILOT_*` variables do not select or override local provider policy.
   K=N=P=1 and the ordinary run/verifier pipeline remain unchanged.
   Verification: smoke-service filter, **34/34 passed**, exit 0.
5. **Complete — isolated host relay.** The concrete design and ownership
   approval are recorded below. Implementation checks identified host and
   local Docker daemon as `mini9`, Ubuntu 24.04.4 LTS, not research host `z01`.
   The ordinary `docker0` bridge was not reused as the agent boundary.
   `LocalProviderNetwork` creates a dedicated internal bridge, validates
   non-overlap with host routes, binds the relay only to its private gateway,
   and installs only its own UUID-named nftables table. INPUT and FORWARD
   rules require the registered source/ingress and deny other relay access
   and public/lateral agent egress. `LocalProviderRelay` additionally requires
   the separate bearer, strips it upstream, fixes the loopback destination,
   allowlists routes, streams responses, and refuses redirects.
   Positive registered-agent access returned 200; wrong bearer returned 403;
   unrelated-container, public-egress, and revoked-source access were denied.
   `ss` verified the exact private listener. The two pre-existing running
   containers stayed running; their workloads/connectivity were not probed.
   Test resources were cleaned by exact ownership. No inference route to a
   remote VM was enabled.
6. **Complete — synthetic offline/no-fallback and hosted checks.** Focused
   tests cover pinned offline settings, separate bearer transport, clearing
   GitHub credentials/explicit registry overrides before CLI startup, rejection
   of hosted endpoint/subagent/HydraFusion routing, exact absent-option hosted
   arguments/environment, the independent Docker execution gate, and retained
   synthetic endpoint failure without a manufactured cost or success result.
   Local invocation uses a separate Copilot home, disables system proxies, and
   sets `NO_PROXY=*`. Invocation string/JSON rendering excludes the bearer.
   Initial guarded validation: **188/188 focused tests passed**, exit 0.
   An initial unprivileged no-egress namespace check
   (`unshare --user --map-root-user --net /bin/true`) failed with
   `Operation not permitted`; no namespace was established. No inspected
   public Python/Ubuntu/.NET SDK base-image tag was available under the
   initially inspected filters. Later inspection found an existing sanitized
   public smoke-Go image; no replacement inference route was substituted.
   The actual installed CLI 1.0.119, copied into that image, then succeeded
   against a synthetic OpenAI-compatible provider and failed explicitly after
   the upstream was disconnected. Wire-model identity and upstream removal
   of authentication were checked. A source-scoped counter, first proven
   active with a deliberate blocked host-port probe, recorded zero additional
   denied agent-egress packets across those CLI checks. See the failed
   measurements and correction below. Hosted-path regression remains in the
   combined focused suite. This is not a genuine model or Wharf smoke.
7. **Blocked — genuine Docker smoke.** Tasks 1–6 no longer block it, but the
   user confirmed there is no existing running remote VM and no available
   model evidence. No remote endpoint, exact wire-model identity, GGUF
   checksum, or runtime settings were invented. No infrastructure was
   provisioned. No smoke success or failure, patch/tool/verifier result,
   timing, or GPU cost is claimed.
8. **Complete — implementation evidence and handoff preparation.** This
   record preserves completed checks, failed attempts, and missing live
   measurements; task 7 stays unchecked. Final validation and fresh-context
   Review handoff are recorded below. No Review was performed here.

## Execution versus outcome

- Read-only execution: inspected the plan, cited research, shared evaluation
  contract, configuration, adapter, and existing adapter tests.
- `git --no-pager status --short` and
  `git --no-pager branch --show-current`: completed successfully; branch `dev`;
  the plan and research were already untracked. Those files were preserved.
- Automated validation: task 1 passed:
  `dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter FullyQualifiedName~RunConfigurationTests --no-restore`
  (initial 77/77, then 78/78 after adding the no-output-directory assertion).
  Task 2:
  `dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter "FullyQualifiedName~RunConfigurationTests|FullyQualifiedName~RetainedRunResumePlannerTests" --no-restore`
  (initial compilation failure recorded above; rerun 96/96, exit 0).
  Task 3:
  `dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter "FullyQualifiedName~CopilotAdapterTests|FullyQualifiedName~RunServiceTests" --no-restore`
  (31/31, exit 0).
  Task 4:
  `dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter FullyQualifiedName~SmokeServiceTests --no-restore`
  (34/34, exit 0).
  Task 6 combined:
  `dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter "FullyQualifiedName~RunConfigurationTests|FullyQualifiedName~RetainedRunResumePlannerTests|FullyQualifiedName~CopilotAdapterTests|FullyQualifiedName~RunServiceTests|FullyQualifiedName~SmokeServiceTests|FullyQualifiedName~AgentExecutionTests" --no-restore`
  (initial 186/186, then final 188/188 after additional resume/invocation gate
  bypass tests and defensive checks; both exit 0).
- Guarded implementation Release build, before managed relay work:
  `dotnet build src/wharf/wharf.csproj --configuration Release --no-restore`,
  exit 0.
- Guarded implementation formatting, before managed relay work:
  `dotnet format wharf.slnx --verify-no-changes --no-restore --include <the 14 changed C# files>`,
  exit 0. `git --no-pager diff --check` also passed. All .NET validation ran
  foreground in `wharf-local-implement:0.0`, without output redirection,
  backgrounding, or an outer logging pipeline.
- Genuine smoke evidence: not collected. Model checksum, runtime settings,
  container tool use, patch capture, verifier outcome, timing, and GPU costs
  remain unmeasured. Synthetic relay isolation and actual pinned-CLI
  success/failure were subsequently measured, as recorded below.
- Observed improvement: not established. Focused hosted-behavior,
  immutable-resume, credential-transport, and fail-closed checks passed.
  Live Qwen/provider effectiveness and the ordinary agent/verifier smoke
  remain unverified. Synthetic checks do not establish those outcomes.

## Task 5 design-only proposal and unresolved ownership choice

This section preserves the design proposed before the ownership approval
below. At that point no listener or firewall change had been made.

1. Use one dedicated internal Docker bridge for the authorized local run.
   For the initial smoke, attach only its one intended agent; do not attach
   the verifier or unrelated containers. Provision a non-overlapping subnet
   whose gateway matches the configured endpoint **before** retaining a run
   plan, and retain exact network/container IDs for narrowly scoped cleanup.
   Resume must restore that exact endpoint or fail explicitly, never select
   a new endpoint from current defaults. Never use
   `docker0`, host networking, published container ports, or broad cleanup.
2. Run the host relay with an explicit bind to that dedicated bridge's
   gateway address/port only, never wildcard/public interfaces. Its upstream
   is fixed to the operator's private, host-loopback SSH tunnel. Do not send
   SSH credentials into the agent or turn the relay into an arbitrary proxy.
   Disable redirects/CONNECT; allow only the required model-listing and
   Chat Completions routes. Remote inference stays loopback-only behind SSH.
3. Provision an independent high-entropy relay bearer in the separate private
   provider-credential file, not the hosted credential file. Require it before
   forwarding any request, compare without timing-dependent token
   equality, and never log bodies, authorization headers, or token values.
   Supply it through the existing separate provider credential channel, not
   hosted credentials or retained policy. Do not silently overwrite an
   operator credential file. Retain only sanitized identity/decision evidence,
   and revoke source authorization before cleaning up the trial. A later
   multi-agent run needs explicit source admission for each intended agent;
   do not infer admission from bridge membership alone.
4. Require both the registered agent source IP and its dedicated ingress
   bridge. A host **INPUT** firewall boundary must deny connections to the
   relay socket from all other interfaces/sources; Docker forwarding rules
   alone do not protect a host listener. Keep rules in a narrowly owned,
   reversible boundary without changing existing defaults/rules. An
   application peer-address check and bearer auth provide additional layers,
   not a substitute for ingress isolation.
   Keep the agent network without public inference egress; test actual
   forwarding/DNS behavior rather than inferring it from an `internal` flag.
5. Before any remote inference request, validate using a synthetic upstream:
   intended agent plus correct bearer succeeds; missing/wrong bearer fails;
   an unrelated default-bridge container fails even with a test bearer;
   a host-network/unrelated source is denied; listener inspection shows only
   the dedicated private address. Confirm existing container connectivity
   remains unchanged. Retain sanitized checks and remove only resources
   explicitly created for this validation.

This design assumes Docker/host administrators are trusted. A privileged
container with host networking, host mounts, or a Docker socket can act with
host authority; a bridge/IP/token design cannot isolate against host root.
That threat-model boundary must be explicit, not treated as a successful
negative test against arbitrary Docker administrators.

**Ownership decision resolved:** after the safe implementation checks, the
user explicitly approved Wharf-managed narrowly scoped relay/network/firewall
resources and confirmed the trusted host/Docker-administrator boundary.
Read-only `sudo -A nft list tables` succeeded; existing tables were Docker's
`ip`/`ip6` nat/filter and `ip raw` tables. Implementation then continued within
that approved scope. Live execution gates were retained until the
positive/negative isolation checks passed.

### Relay implementation validation (after ownership approval)

- Added the bounded host relay and dedicated network/firewall lifecycle.
  Loopback tests verify source plus bearer authentication, auth stripping,
  route allowlisting, streaming, explicit upstream failure, and redirect denial:
  **7/7 passed**.
- Approved Docker isolation validation used the existing sanitized public
  smoke-Go base image and a synthetic loopback upstream, never the GPU pod.
  An isolated internal bridge and a new UUID-named `inet wharf_local_*` table
  were created and removed. Existing firewall tables were not edited.
  Positive registered-agent access returned 200; wrong bearer returned 403;
  unrelated default-bridge access, public egress, and revoked access were
  denied. Both previously running containers remained running.
  Combined relay/configuration validation: **88/88 passed**, exit 0.
- Extending this check to the actual copied CLI initially failed during
  fixture setup: `chown` was unavailable under the test container's
  `--cap-drop ALL`. No CLI/provider success was claimed. The test-owned
  synthetic directories now use explicit writable modes instead of adding
  capabilities; cleanup ran for the test containers, network, and table.
  Pinned CLI success/failure verification was then rerun.
- The next isolated run reached actual CLI 1.0.119: local synthetic inference
  succeeded, then the disconnected upstream produced a nonzero CLI exit and
  no successful response. The test incorrectly required literal `502` in
  user-facing CLI output; this pinned CLI reports a generic `Request failed`
  message instead. The assertion now checks the actual explicit-failure
  contract rather than requiring an HTTP code the CLI does not expose.
- The integrated check then passed 195 checks but failed its stricter denied
  packet-counter assertion: the count increased from 26 to 30 while checking
  pinned CLI success/failure. This is not accepted as no-fallback evidence.
  Header-only, bridge-scoped packet metadata capture was used to
  distinguish actual unexpected destinations from prior probe teardown.
  Remote inference/smoke remains blocked; no weaker route was substituted.
- The diagnostic run (counter 26→32) exposed a measurement confounder:
  metadata showed host-origin mDNS multicast and ARP, not agent traffic to
  an external provider. The original counter summed both inbound and outbound
  denies. A dedicated named counter now measures only packets from a
  registered agent source on its dedicated ingress bridge; unrelated inbound
  traffic remains denied but cannot contaminate the agent-egress assertion.
  The temporary header-only capture completed and was removed from the test,
  so tcpdump is not a permanent dependency. No payloads were captured.

### Subsequent verification and lifecycle hardening

- The corrected agent-origin measurement passed: **201/201** focused tests,
  exit 0, including the actual CLI success/failure check. A deliberate blocked
  host-port probe first incremented the named counter; the CLI checks added
  **zero** packets. This avoids treating an unused counter as proof.
- Resource creation now settles each Docker/nft transaction before honoring
  cancellation, preserving ownership metadata for cleanup. Indeterminate
  creation failures recover only the exact network name plus unique ownership
  label, and the UUID-named table; cleanup never expands to broad matching.
  Missing executables and command I/O errors become explicit adapter errors,
  so cleanup warnings do not replace the primary trial outcome.
- Added creation-failure and post-creation cancellation checks. Combined
  relay tests: **9/9 passed**, exit 0; the failed/cancelled networks were
  removed, and the dedicated subnet was reusable.
- Tightened CIDR validation to wholly private ranges and usable gateway
  addresses, excluding network/broadcast addresses and undersized subnets.
  Added boundary tests including a valid `.255` host inside a `/23`.
- Local-only Docker creation supplies `--dns 127.0.0.1`, avoiding the host's
  resolver as an upstream. Hosted creation retains its prior arguments.
  The Docker check also requires actual public-name resolution to fail.
- The final combined check initially failed compilation because the new
  subnet-boundary test lacked `using Wharf.Copilot`; the missing import was
  added before rerunning. No test success is attributed to that failed build.

### Final implementation validation

All commands ran foreground in `wharf-local-implement:0.0`, without an outer
logging pipeline or redirection:

```bash
WHARF_LOCAL_RELAY_INTEGRATION_TESTS=1 dotnet test tests/wharf.Tests/wharf.Tests.csproj --filter "FullyQualifiedName~RunConfigurationTests|FullyQualifiedName~RetainedRunResumePlannerTests|FullyQualifiedName~CopilotAdapterTests|FullyQualifiedName~RunServiceTests|FullyQualifiedName~SmokeServiceTests|FullyQualifiedName~AgentExecutionTests|FullyQualifiedName~LocalProviderRelayTests|FullyQualifiedName~LocalProviderNetworkTests" --no-restore --logger "console;verbosity=detailed"
dotnet format wharf.slnx --verify-no-changes --no-restore --include src/wharf/Agent/AgentContracts.cs src/wharf/Agent/AgentExecution.cs src/wharf/Command/CommandTree.cs src/wharf/Configuration/RunConfiguration.cs src/wharf/Configuration/RunConfigurationRenderer.cs src/wharf/Copilot/CopilotContracts.cs src/wharf/Copilot/LocalProviderNetwork.cs src/wharf/Copilot/LocalProviderRelay.cs src/wharf/Recovery/RetainedRunMetadata.cs src/wharf/Run/RunService.cs src/wharf/Smoke/SmokeService.cs tests/wharf.Tests/AgentExecutionTests.cs tests/wharf.Tests/CopilotAdapterTests.cs tests/wharf.Tests/LocalProviderNetworkTests.cs tests/wharf.Tests/LocalProviderRelayTests.cs tests/wharf.Tests/RetainedRunResumePlannerTests.cs tests/wharf.Tests/RunConfigurationTests.cs tests/wharf.Tests/RunServiceTests.cs tests/wharf.Tests/SmokeServiceTests.cs
dotnet build src/wharf/wharf.csproj --configuration Release --no-restore
```

- Tests: executed, exit 0; **207 passed / 207 total**, no skips, 15.3325
  seconds test time. Actual CLI output recorded local success, explicit
  upstream failure, and zero additional unexpected agent-egress packets.
  Public-name resolution was denied. Failure/cancellation cleanup checks
  also passed.
- Formatting: executed, exit 0, all 19 changed/new C# files.
- Release build: executed, exit 0.
- `git --no-pager diff --check`: exit 0.
- Fixture: existing public smoke-Go image
  `wharf-task-env:smoke-go-7a5305107ba6`, inspected image identity
  `sha256:fe9dace7d01b2eb94bb1fef4b0fa7b3c604b11c7286db73c0cc2386a1c9c09d5`.
  The CLI exchange used a synthetic public text file and synthetic model
  responses; it is not tool/patch/verifier evidence.
- Cleanup inspection: `sudo -A nft list tables` showed only the original
  Docker tables (`ip nat/filter/raw`, `ip6 nat/filter`). No networks with the
  dedicated `com.bartr.wharf.local-relay` ownership label remained. The two
  original running containers remained running. No temporary capture process
  or relay remained; the named implementation pane was idle.
- Outcome: local implementation and bounded synthetic checks passed. The
  genuine Qwen/Wharf smoke, reproducibility evidence, and effectiveness
  hypothesis remain unqualified. No Copilot charge or GPU cost was invented.

## Required input for the remaining genuine smoke

The pinned-interface gap was resolved with the installed CLI's help following
the user's authorization. No additional research artifact or replan was made.

The relay ownership decision and synthetic isolation checks are resolved.
The user's latest response establishes that no remote VM is running.
A future authorized smoke needs an operator-provided private endpoint or
existing SSH alias/loopback API port, exact model identity, GGUF SHA-256,
and runtime settings (or read-only authorization to collect that evidence).
Do not provision paid infrastructure, start a comparative benchmark, or
claim genuine smoke completion from the synthetic tests.
Any significant plan departure must return to the owning phase rather than be
silently implemented here.

## Fresh Review handoff

Implementation changes and this evidence are ready for a separate, fresh
read-only RPI Review context, as requested. Review must read the research,
plan, and this record, validate the code and bounded checks, and keep task 7
explicitly blocked. It must not provision infrastructure, contact a GPU pod,
commit, push, or perform a comparative benchmark. Only the Review artifact
may be written in that phase.
