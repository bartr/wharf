# Copilot local-provider integration: research

## Outcome and scope

Run Wharf's Docker-backed smoke task with Copilot CLI using the operator's
Qwen model on a private remote GPU, then support reproducible local-provider
benchmark runs. Preserve existing hosted-provider behavior, trial evidence,
credential boundaries, and retained policy. The user authorized investigation
and implementation, including the smoke test; the GPU rental is already
running. This research does not authorize exposing the inference API publicly.

## Observed baseline

- The operator started a Qwen3.8 27B Q6 GGUF model using llama.cpp on a rented
  RTX PRO 6000. The API was verified listening on remote loopback only, with
  a 32,768-token server context. A private SSH tunnel from the Wharf host
  reached the health endpoint.
- An isolated Copilot CLI 1.0.119 process on the Wharf host used that tunnel
  with `COPILOT_OFFLINE=true`, a custom OpenAI-compatible provider and explicit
  prompt/output limits. It returned the requested hello response and invoked
  its `view` tool to read a synthetic fixture. The isolated session evidence
  recorded the successful tool invocation. A separate API probe tested
  streaming and an unstreamed tool-call round trip. None of these tests used
  Wharf's agent container.
- GitHub documents custom OpenAI-compatible providers, including vLLM and
  Ollama, model limits and offline mode. Providers must support streaming and
  tool calling:
  [Copilot CLI provider documentation](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-llm-models).
  Compatibility remains specific to the pinned CLI, server, model, template,
  context, and tool protocol. The documentation describes `providers.json`;
  the environment-variable configuration above was verified experimentally
  for 1.0.119, not established here as a stable interface for other versions.
- The temporary test tunnel was stopped after the standalone checks; the
  operator's GPU server was left running.

## Wharf findings

- Smoke selects one task and invokes the ordinary `RunService` pipeline with
  K=N=P=1: [SmokeService.cs:40](../../src/wharf/Smoke/SmokeService.cs#L40),
  [SmokeService.cs:155](../../src/wharf/Smoke/SmokeService.cs#L155).
  Its environment allowlist does not include local-provider settings:
  [SmokeService.cs:174](../../src/wharf/Smoke/SmokeService.cs#L174).
- `RunConfiguration` and its environment resolver have no provider URL,
  wire model, offline mode, or provider token-limit fields:
  [RunConfiguration.cs:46](../../src/wharf/Configuration/RunConfiguration.cs#L46),
  [RunConfiguration.cs:212](../../src/wharf/Configuration/RunConfiguration.cs#L212).
  Merely setting Copilot provider variables in the host shell does not put
  them in the retained configuration or the agent invocation.
- The adapter creates explicit Copilot arguments and an invocation environment;
  its normal path requires a credential source:
  [CopilotContracts.cs:106](../../src/wharf/Copilot/CopilotContracts.cs#L106),
  [CopilotContracts.cs:181](../../src/wharf/Copilot/CopilotContracts.cs#L181),
  [RunService.cs:1255](../../src/wharf/Run/RunService.cs#L1255).
  The existing `--endpoint` adapter option has its own HTTPS host allowlist;
  it is not evidence that the CLI's separate BYOK provider is configured:
  [CopilotContracts.cs:175](../../src/wharf/Copilot/CopilotContracts.cs#L175),
  [CopilotContracts.cs:283](../../src/wharf/Copilot/CopilotContracts.cs#L283).
- Docker agent execution explicitly supplies its invocation environment and
  uses a bridge-network container, rather than inheriting the host shell:
  [AgentExecution.cs:445](../../src/wharf/Agent/AgentExecution.cs#L445),
  [RunService.cs:382](../../src/wharf/Run/RunService.cs#L382).
  A host-loopback SSH listener is not the container's loopback. A reachable,
  narrowly scoped route is required; opening an unauthenticated listener on
  all host interfaces is not an acceptable shortcut.
- New runs atomically retain task identities and secret-free effective
  configuration; resume and batch continuation restore retained policy:
  [RetainedRunMetadata.cs:25](../../src/wharf/Recovery/RetainedRunMetadata.cs#L25),
  [CommandTree.cs:295](../../src/wharf/Command/CommandTree.cs#L295),
  [batched runs requirements](../../docs/batched-runs-prd.md#11-configuration).
  Provider identity, endpoint and model limits need the same treatment.
  Credentials must not enter plans, command arguments, output, or trial
  evidence; the current credential transport is separate from retained
  configuration. Existing dry-run rendering and startup rules remain in force:
  [RunConfigurationRenderer.cs:13](../../src/wharf/Configuration/RunConfigurationRenderer.cs#L13).
- Existing test boundaries include
  [CopilotAdapterTests.cs](../../tests/wharf.Tests/CopilotAdapterTests.cs),
  [AgentExecutionTests.cs](../../tests/wharf.Tests/AgentExecutionTests.cs),
  [RunConfigurationTests.cs](../../tests/wharf.Tests/RunConfigurationTests.cs),
  and [SmokeServiceTests.cs](../../tests/wharf.Tests/SmokeServiceTests.cs).

## Recommended approach

Add an explicit, opt-in Copilot custom-provider configuration to the normal
run/smoke path, retaining non-secret provider identity and limits and passing
only the required settings to the agent. Offline/no-GitHub-auth behavior
should be explicit rather than faking a GitHub credential. Preserve the
existing hosted path when the option is absent. Require a deliberate secure
network route that the bridge container can use; validate endpoint safety and
separate authentication secrets from retained policy. Keep verification and
its isolation unchanged.

Resolve the exact operator interface and secure route in planning. A bridge
interface listener may be reachable by other local containers, and an SSH
tunnel protects the remote hop but does not by itself authenticate local
clients. Do not equate an encrypted tunnel with complete local isolation.
Consider a loopback-only access design, or a suitably restricted and
authenticated bridge route, and verify the actual Docker host/network.
The host observed during research is `mini9`; do not assume it is `z01`.

## Alternatives not selected

- Setting host provider environment variables alone: the smoke pipeline does
  not propagate or retain them.
- Treating `--endpoint` as the BYOK setting: it is a distinct adapter option.
- Running the agent on the host network, exposing the inference server
  publicly, or placing credentials in arguments or retained files: risks
  isolation, disclosure, or reproducibility.
- Claiming standalone Copilot success proves a Wharf smoke result: the
  container, network, patch capture and pristine verifier have not been tested.

## Evidence gaps

- The secure host-to-container route and authorization for its local exposure
  require a concrete design and validation; no bridge listener was opened.
- The llama.cpp model's behavior with Wharf's full prompt, streaming tool
  calls, larger contexts, timeouts, and generated patches is not established.
- The specific model artifact's checksum and runtime settings must be recorded
  for comparable benchmark results. GPU hardware time is a separate cost from
  provider billing and must not be manufactured as a Copilot credit charge.
