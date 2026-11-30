# Distributed Docker execution: discussion record

Date: 2026-11-30
Status: exploratory discussion for future use; not an approved architecture,
implementation plan, or authorization to expand scope.

## Context and user concerns

The experimental Kubernetes .NET smoke backend is implemented in commit
`772a4db`. Its scope and qualification are recorded in the
[implementation review](2026-11-29-kubernetes-smoke-implementation-review.md)
and [runtime contract](../../docs/wharf.md#experimental-kubernetes-net-smoke).

The user observed approximately 20 seconds before "running agent" on two
Kubernetes smoke runs, compared with approximately one second for warm Docker
smoke. Inspection of the retained events showed:

| Run | Backend start to agent pod ready | Pod ready to agent baseline | Total |
| --- | --- | --- | --- |
| smoke-2 | 1.28 s | 19.40 s | 20.69 s |
| smoke-3 | 1.29 s | 19.44 s | 20.73 s |

These are preparation-boundary measurements, not exact agent-command start
measurements. The Kubernetes path reuses its parent image but repeats
pod-local package/.NET preparation, restore, CLI installation and version
checks. Docker reuses prepared images. This is a current implementation
trade-off, not evidence that Kubernetes inherently needs 20 seconds to start.
The local evidence is under
`smoke/jobs/copilot-hydrafusion-default-1.0.117/{smoke-2,smoke-3}/kubernetes.jsonl`;
it is not a portable benchmark dataset.

The user raised the more important architectural concern:

> the trusted root and network none requirements worry me - most enterprises
> won't let you run containers as root - it's an anti-pattern.

This establishes an enterprise-adoption concern, not a measured statement
about all enterprise policies. The precise target policy remains unknown.

## Alternatives discussed

### Continue Kubernetes, potentially with a sidecar

The user suggested a sidecar might provide the equivalent of network-none
isolation. Discussion identified a constraint: containers in a pod share the
network namespace. A proxy sidecar alone does not prevent bypass; independent
enforcement, such as CNI policy or privileged network configuration, is still
needed. Strict offline equivalence is not established by this concept.

Current Kubernetes deny-egress is implemented and actively tested, not simply
absent. It remains weaker than Docker `--network none`: it depends on CNI
enforcement, permits node traffic, and assumes trusted cluster administration.

Continuing toward general Kubernetes support would also require addressing
non-root preparation/admission compatibility, reusable image distribution,
durable evidence and recovery, rather than only adding scheduling.

### Schedule directly across remote Docker daemons

The user proposed probing multiple Docker hosts and scheduling jobs according
to host capacity instead of fitting Harbor execution into Kubernetes.

This could preserve existing Docker image preparation, caches and network
semantics. However, all Docker operations, event monitoring, cancellation and
cleanup would need explicit, consistent host targeting. Remote Docker access
is highly privileged and must not be exposed as an unauthenticated API.

The existing Docker runtime also performs trusted root operations, although
agent commands run as UID 1000. Remote Docker therefore does not, by itself,
solve a blanket prohibition on root containers or privileged daemon access.
See [agent execution](../../src/wharf/Agent/AgentExecution.cs) and
[verifier execution](../../src/wharf/Verifier/VerifierExecution.cs).

### A Wharf worker on each Docker host

The assistant suggested keeping preparation, agent execution and verification
for an entire logical trial on one host. The controller would assign trials
and retrieve evidence, while execution would continue to use local Docker.
This avoids remote targeting throughout every Docker call and preserves
host-local caches.

The user responded:

> the wharf worker makes sense, but it ends up being a lot of code I think.
> I would probably split wharf into wharf (cli) wharfd (daemon) and communicate
> over web services or something.

This is the leading concept from the discussion, not a finalized protocol or
approval to implement. An earlier assistant suggestion of SSH-launched
workers was an alternative, not a selected requirement.

## Candidate CLI/daemon boundary

The following responsibilities were proposed by the assistant in response to
the user's split. They still require research and user confirmation.

| Component | Proposed responsibility |
| --- | --- |
| `wharf` CLI/controller | User commands, task selection, scheduling across hosts, progress and analytics |
| `wharfd` daemon | Host capability reporting, local execution, cancellation, retained state and evidence retrieval |
| Shared libraries | Existing preparation, agent, verifier and evidence implementation; avoid duplicating runtime logic |

HTTPS with JSON was suggested as sufficient initially. No endpoint schema,
authentication mechanism, deployment model or transport decision was made.
The daemon should be a thin execution boundary, not a second orchestration
platform.

## Candidate invariants and scope controls

These are proposed requirements, not validated acceptance criteria:

- Submit an immutable logical trial under a stable identity. Repeating a
  submission must not start another execution of the same accepted trial.
- A CLI connection loss must not implicitly cancel a running trial.
  Reconnection queries retained daemon state; cancellation is explicit.
- Do not infer that a disconnected worker has stopped. A paid agent may still
  be running; reassignment needs ownership/reconciliation rules that avoid
  duplicate execution and cost.
- Keep preparation, agent and verifier execution for a trial on the same host.
  Do not initially distribute individual phases.
- Start with explicitly configured hosts, polling, one controller and
  authenticated endpoints. Defer discovery, streaming/callbacks and distributed
  controller coordination.
- Preserve existing trial/retry identity, patch integrity, cost accounting,
  evidence retention and scoped cleanup contracts.
- Probe compatibility and capacity before admission; cache-aware placement is
  a possible preference, not permission to override resource limits.

## Suggested incremental evaluation

The assistant recommended a one-CLI/one-daemon local-Docker milestone before
multiple-host scheduling. The purpose would be to test whether a thin service
can reuse the existing runtime without changing execution semantics.

Improvement hypothesis: separating host-local execution from the CLI could
enable multiple-host capacity while preserving Docker behavior with less
translation than a general Kubernetes backend.

That hypothesis is unvalidated. It would be challenged if the service boundary
requires substantial duplicated orchestration, fails enterprise security
requirements, or cannot preserve evidence and execution identity across
disconnects and restarts.

Possible subsequent evidence includes a two-host experiment measuring
placement, warm-cache preparation, controller disconnect/reconnect, daemon
restart and ambiguous submission outcomes. No such experiment or paid
provider run was authorized by this discussion.

## Open questions for future research

1. Is the enterprise constraint non-root workloads on approved Docker hosts,
   or no root containers/privileged daemon access anywhere?
2. Where does durable scheduling ownership live when the CLI exits, restarts,
   or loses connectivity? A single controller does not eliminate this issue.
3. What identity, authentication, authorization and credential-delivery model
   can safely expose an execution service?
4. How are task inputs, images, patches and evidence transferred and verified?
   When is central evidence retention complete enough to permit local cleanup?
5. What are the submission/retry, cancellation, restart and reconciliation
   contracts? How are genuine retries distinguished from repeated requests?
6. Which capacity signals are admission controls, and how are reservations
   reconciled with external workloads on shared hosts?
7. Can a one-host daemon reuse existing boundaries with a small, maintainable
   change, or does the split introduce more complexity than it removes?

## Disposition

Capture only. No code change, daemon implementation, Kubernetes removal,
protocol commitment or scheduling redesign is approved here. The assistant's
recommendation was to retain Kubernetes as experimental smoke and research
the Docker-worker direction before expanding either backend.

Future work should use this record as input to problem framing and RPI
Research, then obtain approval for concrete scope and acceptance criteria.
The requested outcome is scalable, enterprise-acceptable execution that
preserves trustworthy Harbor evaluation, not adoption of a particular
orchestrator.

## Follow-up: Kubernetes CLI paused

The user subsequently requested disabling `--kube-context` while retaining
the implementation. Its command-option registration is commented out;
the CLI rejects it and no longer advertises it in smoke help. Backend code,
setup and historical evidence remain. The CLI-dependent Kubernetes live
integration test is explicitly skipped until the entry point is restored;
other backend tests remain available. No daemon work is authorized.

Validation passed 65 focused smoke/backend tests, the Release build and
format verification. An ordinary Docker smoke invocation with a nonexistent
task directory reached the expected task-validation error without executing
an agent.

An initial, overly broad test selection included `WharfAppTests`, whose
existing `RunCommandExecutesTaskDiscovery` test actually starts Docker agent
execution. It was cancelled after reaching `running-agent`; this was not
an intended provider qualification, and zero provider cost is not established.
Inspection found no running container for that test's exact agent image.
Its surviving output under
`tests/wharf.Tests/bin/Debug/net10.0/run-test/` and the initial pane record
`.validation/tmux-evidence/disable-kube-initial.txt` were preserved.
The same initial selection exposed an outdated assertion expecting application
exit 2 rather than parser exit 1 for the now-unregistered flag. That assertion
was corrected and the bounded test selection passed.
