# Kubernetes smoke proof of concept: research

## Outcome and scope

The project lead wants to explore a less expensive and potentially more
enterprise-relevant path to running a complete DeepSWE K=4 evaluation than a
244-core VM. The eventual concept is a Wharf controller using an existing
Kubernetes context to distribute work, with evidence retained on the
controller. Spare enterprise cluster capacity might reduce incremental compute
cost, but its availability, opportunity cost, and operational constraints
are unknown.

The first experiment is deliberately smaller: use a local **single-node k3d
cluster**, run the .NET smoke task twice with Docker and twice with Kubernetes,
and compare cold and warm behavior. Do not run prebuild for this experiment.
This tests the Kubernetes execution integration before introducing multi-host
networking, distributed preparation, and cache coordination. It does not
establish that a multi-node or 452-concurrent deployment works.

The project lead's preferred interface is an explicit `--kube-context` to
select Kubernetes, with no separate `--backend`; without it, local Docker
remains the default. This is a proposed interface, not a currently available
flag. The preferred future direction is standard Kubernetes and the existing
Wharf application, not a separate operator CLI or a requirement to publish
Wharf-generated cache images to a registry.

## Evidence and current behavior

* Smoke selects one Harbor task and passes it through the real run pipeline;
  its configuration fixes K=N=P=1
  (`src/wharf/Smoke/SmokeService.cs:51`, `:72`, `:102`). Its defaults are
  `./smoke-tasks` and `./jobs` (`src/wharf/Command/CommandTree.cs:903`).
  Smoke has no `-p` flag: low concurrency follows from P=1.
* The .NET smoke agent and verifier Dockerfiles pull a base image, install
  .NET, copy source and restore dependencies; the verifier additionally
  receives the tests (`smoke/smoke-tasks/smoke-dotnet/environment/Dockerfile:1`,
  `smoke/smoke-tasks/smoke-dotnet/tests/Dockerfile:1`). A Kubernetes image pull
  of the base image alone does not reproduce this setup. The task requires a
  separate no-network verifier (`smoke/smoke-tasks/smoke-dotnet/task.toml:16`).
* The current pipeline uses Docker-specific agent and verifier runners
  (`src/wharf/Agent/AgentExecution.cs:245`,
  `src/wharf/Verifier/VerifierExecution.cs:331`). It copies agent and verifier
  evidence out before cleanup and runs the verifier separately
  (`docs/wharf.md:183`). A Kubernetes backend needs its own equivalent
  lifecycle; current smoke also performs Docker-based host checks
  (`src/wharf/Command/CommandTree.cs:955`).
* Docker prebuild retains local agent caches and warms verifier build layers;
  caches are per host, and the same exact CLI version should be used for
  preparation and execution (`docs/wharf.md:136`, `:155`). This mechanism
  does not automatically warm the k3d node's container runtime.
* One operator observation recorded approximately 44 seconds to pull the base
  image, another 90 seconds to prepare smoke, and about 2 seconds to agent start
  on a subsequent warm run (`docs/Continuous-Agent-Improvement.md:671`).
  A historical validation separately recorded 30 seconds for a CLI payload,
  6 seconds for its composed agent cache, and 2 seconds to workspace
  preparation when warm
  (`.github/tracking/2026-10-10-shared-copilot-cli-cache-changes.md:34`).
  These are not a controlled comparison with Kubernetes or a universal baseline.
* Run evidence and retained configuration are written under the controller's
  job directory (`src/wharf/Run/RunService.cs:137`). Current resume expects
  retained state and a task root (`src/wharf/Recovery/RetainedRunResumePlanner.cs:47`,
  `:91`). Batch continuation restores immutable policy
  (`src/wharf/Command/CommandTree.cs:300`).

## Improvement hypothesis and evaluation

**Hypothesis:** an opt-in single-node Kubernetes execution path can run the
same smoke task and retain equivalent evidence while keeping the familiar
Wharf workflow. Comparing cold and warm starts with Docker will expose its
preparation costs before distributed-cache engineering is justified.

On the same host, compare Docker cold then warm with k3d cold then warm; retain
all four outcomes and do not rerun ordinary failures to obtain a pass. Pin and
record the same task checksum, provider, model, effort, exact CLI version,
source revision, base-image identity where observable, host, resource policy,
and network conditions. Record the Kubernetes version, context, node/runtime,
and the actual initial state of **each** cache. Use isolated test environments
or an explicitly approved setup to establish cold states; never prune shared
or unrelated caches. A newly created container is not proof of a cold image
cache, nor does pulling the same base image prove equivalent preparation.

Record time to agent start, agent duration, verifier duration, total trial
time, exit/status, reward and test counts where available, cost and coverage,
and complete retained evidence. Identify setup, image pulls, and cache hits or
misses separately where measurable. Each first/second pair is a single
observation, not a statistically reliable speed comparison; agent and network
variability and differences in preparation or isolation are confounders.
Live agent trials consume quota or money and require normal authorization.
Long-running commands belong in a named tmux session.

**What would challenge the hypothesis:** inability to prepare an equivalent
environment, isolate the verifier, transfer the exact patch and evidence,
retain failures safely, or start the agent through the Kubernetes path. Large
or unmeasured differences in preparation and runtime prevent a clean
performance comparison; they do not prove Kubernetes is unsuitable.

**Non-regression:** local Docker remains the default and its behavior stays
unchanged. Preserve task content and checksum, exact CLI version, separate
verifier and clean workspace, hidden-test and credential isolation, timeout
and cancellation semantics, failure evidence, logical-trial accounting, and
controller-local `jobs/` evidence. No silent fallback to Docker on an invalid
or unavailable context. Required evidence must be retained before cleanup.

## Open design questions

* How can Wharf reproduce the smoke Dockerfiles' preparation in standard
  Kubernetes without publishing generated cache images or assuming privileged
  runtime-socket access? Installing dependencies during pod setup is a
  candidate to investigate, not proof of equivalent environment or isolation.
* How will agent credentials and permitted agent egress be constrained while
  the verifier remains network-isolated, on a cluster with an appropriate
  network-policy implementation?
* How will patches, complete logs, trajectories, timing and verifier results
  be durably transferred to the controller on success, failure, cancellation,
  and pod or controller interruption? Pod stdout alone is insufficient.
* Which preflight checks apply to Kubernetes rather than local Docker, and how
  will task identity, image identity, effective configuration and execution
  context be retained without credentials?
* How will the backend prevent Kubernetes retries and Wharf retries from
  duplicating logical trials or silently rerunning a completed agent?

## Alternatives and deferred work

* A single large VM retains the simplest existing Docker/cache and evidence
  model, but the project lead reports the 244-core VM exceeds the budget.
* Independent Docker workers are a simpler distributed experiment but do not
  exercise the intended enterprise Kubernetes integration.
* A multi-node K3s cluster and per-node DaemonSet prebuild are plausible later
  directions, not prerequisites for this smoke experiment. DaemonSet pods
  restart on exit; a readiness signal and controller cleanup, or targeted
  per-node Jobs, would be needed. Kubernetes
  [DaemonSets](https://kubernetes.io/docs/concepts/workloads/controllers/daemonset/)
  and [Jobs](https://kubernetes.io/docs/concepts/workloads/controllers/job/)
  have different lifecycle semantics.
* Distribute/prewarm caches, choose cluster-wide and per-node P semantics,
  benchmark the 14-task suite, support multiple nodes, and attempt 113 x 4
  trials only after the single-node lifecycle is established. Kubernetes image
  caches are node-local; see
  [Kubernetes image pull policies](https://kubernetes.io/docs/concepts/containers/images/#image-pull-policy).
* Explicitly switching contexts on resume or batch continuation is a desired
  future possibility, not a v1 smoke requirement. It requires fencing prior
  work, accessible retained evidence, environment validation, and per-trial
  provenance; do not silently migrate or duplicate work.

## Decision and next step

**Decision: research complete; implementation and improvement decision
deferred.** The next RPI phase should turn the single-node experiment and open
questions into a checkable plan. No Kubernetes backend, live comparison, paid
trial, or cost/speed benefit has been demonstrated by this record.
