![Continuous agent improvement with evaluations](Continuous-Agent-Improvement-Evaluations.png)

# Continuous System Improvement with Evaluations: Wharf

Milena's Ignite slide uses "agent"; we believe the method is broader. Wharf is
a harbor evaluation platform that demonstrates the loop improves expertise,
software, harnesses, skills, and operating practices.

## Executive takeaway

What began as an engineering question about HVE produced actionable feedback,
a trusted relationship with GitHub's Performance Engineering team, and a
reusable evaluation practice. That relationship did not previously exist in
Frontier Co and is key to turning independent findings into product feedback
and joint customer engagement.

This journey started with HVE: would its engineering guidance improve
outcomes? We tested that hypothesis, and the findings informed our
recommendation to retain the useful discipline in a much smaller form.
The "skills" used to develop Wharf are a **very slimmed-down subset of HVE**,
packaged as reusable workflows and refined locally, not the full HVE offering.

### The full-circle engineering story

1. **Evaluate HVE.** Test whether the guidance improves engineering outcomes,
   rather than assume that more guidance means better results.
2. **Slim it down.** Turn the findings into a recommendation: retain useful
   HVE discipline in a small, reusable skills subset.
3. **Build a real CLI with those skills.** Use them to develop Wharf, retaining
   requirements, decisions, tests, and operational evidence along the way.
4. **Encounter the slide and recognize the method.** The slide arrived after
   the development work. We recognized its improvement loop as a description
   of how we had already developed and refined Wharf.
5. **Use the repositories as the case study.** Wharf and DeepSWE's retained
   engineering records supplied concrete examples of the loop, including
   successful changes, rejected assumptions, and new domain knowledge.
6. **Feed the learning back into the skills.** Incorporate the slide's
   guidance into our HVE-derived skills through the shared evaluation contract,
   so the next engineering effort can reuse what this one taught us.

   The [recent harness-latency and Luna evaluation](#applying-the-updated-skills-to-harness-latency-and-the-luna-hypothesis)
   is one of the first examples where we intentionally applied those updated skills
   and their evaluation contract to a new question, rather than recognizing the
   method retrospectively in work already completed.

This is a **full-circle, 360-degree engineering accomplishment**: evaluation
shaped the skills, the skills helped produce a working platform, the platform's
development supplied evidence, and that evidence improved the skills again.
The outputs are not just a CLI, but also better domain understanding and a
reusable engineering practice. The slide did not cause the original work;
it helped us recognize, explain, and deliberately extend the loop.

Improving an agent-powered engineering system is not limited to selecting a
better model. Outcomes depend on the **model, harness, and skills**, and how
they interact with the user's environment and constraints.

Domain knowledge both informs and benefits from the loop. Expert understanding
helps select a useful change; evaluation can challenge conventional wisdom and
improve that understanding. Findings must retain their tested conditions rather
than becoming universal claims about a model or product.

Wharf's batch execution illustrates the operational value. Understanding
subscription quota windows led to a targeted harness improvement: users can
execute one reproducible benchmark over multiple sessions, retain completed
work, and continue the remaining work after a quota reset.

The demonstrated gain is operational usability and continuity, not a measured
increase in model accuracy. We made the system fit the user's constraints
without changing the benchmark's definition of success.

The way Wharf was developed paid dividends again. Skills guided requirements,
research, planning, implementation, and review; the resulting artifacts now
let us recover the reasoning, evidence, and limitations behind the changes.
That makes the value easier to identify and reuse, rather than leaving it in
the recollection of the engineer who did the work.

The cases below show three kinds of progress: improving the platform, learning
which model-harness-guidance configurations work, and improving the method
used to develop and evaluate them. A useful result can be a retained feature,
a revised assumption, or an actionable finding for a product team.

## Case overview

Start here, then follow the links for evidence and limitations. Research
candidates have starting evidence, not a claim that every benefit is measured.

### Developed cases

- [**HVE: why the journey started**](#hve-why-this-journey-started) — Test whether more guidance improves engineering, then retain useful discipline in a smaller skills subset.
- [**Product partnership**](#product-partnership-a-key-outcome) — Reproducible findings create a feedback path into product engineering and customer engagement.
- [**HydraFusion dogfooding and its long tail**](#the-canary-exposes-hydrafusions-long-tail) — Product use and evaluations expose slow trials that averages conceal and inform model selection.
- [**Auto becomes a learning opportunity**](#auto-turns-a-disappointing-result-into-a-learning-opportunity) — A disappointing configuration result can produce actionable product feedback.
- [**Updated skills evaluate harness latency and Luna**](#applying-the-updated-skills-to-harness-latency-and-the-luna-hypothesis) — Use the evaluation contract to test a latency concern and frame an SME's next model hypothesis.
- [**Subscription-aware batching**](#subscription-aware-batch-execution) — Retain benchmark progress and continue after a quota reset.
- [**A Copilot-capable evaluation harness**](#from-an-evaluation-need-to-a-copilot-capable-harness) — Build the harness around the configuration that needs evaluation.
- [**Execution versus preparation pressure**](#systems-knowledge-separates-execution-from-preparation-pressure) — Control task execution and resource-intensive preparation independently.
- [**Task ordering serves the operator**](#evaluation-know-how-makes-task-ordering-serve-the-operator) — Choose longest-first for the completion tail or shortest-first for early feedback.
- [**An affordable .NET canary**](#enterprise-knowledge-creates-an-affordable-net-canary) — WharfSWE adds enterprise C# coverage as a small complement to DeepSWE.
- [**Skills pay dividends twice**](#skills-paid-dividends-in-development-and-again-in-reuse) — Structured development records make reasoning and lessons reusable.
- [**Repositories generate engineering knowledge**](#repository-evidence-becomes-transferable-engineering-knowledge) — Turn retained decisions, failures, and validation into lessons and exercises.
- [**Compatibility is not capacity**](#wsl-compatibility-is-not-native-linux-capacity) — A working WSL environment need not provide the same practical concurrency as native Linux.
- [**Cloud storage changes preparation capacity**](#cloud-storage-changes-preparation-capacity) — Match Docker storage and preparation concurrency to capacity and I/O performance.
- [**tmux keeps evaluations independent of SSH**](#tmux-keeps-long-running-evaluations-independent-of-ssh) — Separate an evaluation's lifetime from the remote editor and network connection.
- [**Smoke tests reveal cold and warm preparation**](#smoke-tests-reveal-cold-and-warm-preparation) — A small Harbor task checks the full path and makes cache reuse tangible.
- [**Prebuild warms the real path**](#docker-knowledge-makes-prebuild-warm-the-real-execution-path) — Verify that preparation warms the agent and verifier caches actually used.
- [**DeepSWE variability changes evaluation design**](#understanding-deepswe-variability-changes-evaluation-design) — Repeated outcomes and subset bias call for full-suite comparisons and a separate canary.
- [**Models and harnesses challenge assumptions**](#evaluation-revises-assumptions-about-models-and-harnesses) — Evaluate model, harness, and skills together rather than rely on prestige or recency.

### Research candidates

- [**Tool and subagent economics**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Investigate when delegation earns its additional cost and latency.
- [**Agent-free baselines**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Quantify how no-op and oracle runs improve diagnosis or avoid unnecessary paid runs.
- [**Evaluator quality**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Trace how executable behavior and regression tests change what a passing result establishes.
- [**Package-manager recursion**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Show how live evidence overturned a plausible fix for pnpm staging recursion.
- [**Container isolation and ownership**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Investigate the permission, isolation, and cleanup benefits of explicit container lifecycles.
- [**Retry only the failed boundary**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Quantify agent execution avoided by verifier-only retries.
- [**Effective configuration, not labels**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Trace CLI drift and off-model subagents to understand their effects on comparisons.
- [**Execute the packaged product**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Document how running the extracted package changed release qualification.
- [**Cloud-aware preflight**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Show how deployment knowledge corrected the Docker filesystem capacity probe.
- [**Failure evidence and scoring discipline**](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#additional-candidates-worth-keeping) — Trace how durable failure records and predeclared scoring rules improved auditability.
- [**Quota-aware economics**](#research-opportunity-quota-aware-economics) — Compare subscription and usage-priced execution while keeping actual charges separate from API-equivalent estimates.

### Changes we did not keep

These changes were implemented and later retired or paused, rather than merely
proposed and never adopted. Removing or declining to expand complexity is also
an improvement decision.

| Retired or paused change | Why it did not earn its place | Decision / preserved behavior |
|---|---|---|
| [**Container CPU controls**](#container-cpu-controls-remove-a-plausible-hypothesis-without-useful-benefit) | A plausible resource-control hypothesis did not provide useful benefit worth the configuration and affinity machinery. | Remove flag, config, environment input, probing and affinity; retain N/P, memory/PID limits and historical evidence. |
| [**Per-run configuration manifests**](#run-configuration-remove-per-run-manifests-keep-useful-defaults) | Another per-run authoring, validation and precedence surface added unnecessary complexity. | Replace run manifests with user defaults; preserve effective configuration, task checksums and immutable resume policy. |
| [**CLI-version environment variables**](#cli-version-environment-variables-a-completed-correction) | A generic ambient pin could carry one provider's version into another provider's invocation. | Reject retired variables; use an explicit flag or selected-provider latest and retain effective version identity. |
| [**Kubernetes Harbor runtime spike**](#kubernetes-harbor-runtime-pause-a-working-spike-that-does-not-fit-the-operating-contract) | Trusted root preparation conflicted with the intended enterprise posture, while tested deny-egress did not reproduce Docker's network-none isolation. | Disable the CLI flag; preserve backend code, tests and evidence. Investigate distributed Docker execution separately, without treating it as a solution to all root restrictions. |

## Case details

### HVE: why this journey started

**Outcome and domain insight.** The original purpose of the journey was to
evaluate whether HVE improves engineering outcomes. More guidance consumes
context and may help, do nothing, or interfere; its value should be measured.
Customer feedback was positive, but we lacked generated-code evidence.
The [DeepSWE benchmark](https://deepswe.datacurve.ai/) supplied 113 real-world
tasks across five languages, scored by functional and regression tests.
We tested the hypothesis rather than treating the presence of HVE as proof
of better engineering.

**Starting point and evaluation.** Historical DeepSWE research tested a small
always-on note plus invokable skills rather than treating an approximately
22K-token force-injected corpus as the representative integration. An early
eight-task Go panel passed **23/32 trials with and without HVE**. Provenance is
retained in the [research catalog](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md#7-hve-more-guidance-is-a-hypothesis-not-an-automatic-improvement),
including the historical report's commit and line references.

The current retained Copilot 1.0.77 exports provide larger observations on
identical baseline/HVE task-checksum sets, with 452 trials per arm:

| Configuration | Baseline passes | HVE passes |
|---|---:|---:|
| Opus 5 | [322/452](../deep-swe/data/copilot-claude-opus-5-max-1.0.77.jsonl) | [300/452](../deep-swe/data/copilot-claude-opus-5-max-hve-1.0.77.jsonl) |
| GPT-5.6 Luna | [335/452](../deep-swe/data/copilot-gpt-5.6-luna-max-1.0.77.jsonl) | [309/452](../deep-swe/data/copilot-gpt-5.6-luna-max-hve-1.0.77.jsonl) |

**Recommendation and reuse.** These observations did not establish a quality
gain from the tested guidance. The tested hypothesis informed our
recommendation: retain useful HVE engineering practices as a very slimmed-down
skills subset, rather than assume that a larger guidance package delivers
better outcomes. Those skills supplied the discipline used to develop Wharf
and later to identify and reuse its learning.

By "skills" here, we mean this selected subset of HVE's engineering approach,
not every skill in the ecosystem or a wholesale installation of HVE.
The project lead reports that the original campaign has concluded and work
with the HVE team now focuses on "shrinking" HVE. The recommendation is to make
guidance selective and test its marginal value, not equate instruction volume
with quality.

**Evidence boundary.** Historical CLI/subagent confounds and differing
integrations limit causal claims. The recommendation is evidence-informed,
not a measured claim that the slimmed-down skills outperform every tested HVE
integration. HVE-derived skills used to develop Wharf and guidance supplied to
a benchmark agent are distinct uses; success in one does not prove the other
effective. The ongoing HVE reduction work has no measured outcome here.

### Skills paid dividends in development and again in reuse

#### How we developed Wharf

Wharf's development used skills to turn domain knowledge into explicit
requirements, bounded work, research, plans, implementation, and review.
These skills are the very slimmed-down HVE subset described above: the
recommendation from the evaluation put into engineering practice.
The [implementation sessions](wharf-sessions.md) describe the RPI loop,
durable artifacts, scope boundaries, and required release evidence.
[RPI](../.github/skills/rpi/SKILL.md), credited to Microsoft HVE Core, separates
investigation from implementation so a plausible answer is not treated as
verified engineering.

Those records have a second use. While assembling this document, we could
trace preparation-concurrency decisions, cache validation, benchmark protocols,
and failure diagnoses back to retained evidence. The
[case-study research](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md)
identified 18 potential additions, including the examples in this record.

The development method therefore produced more than a working platform: it
left a record we can reuse to explain decisions, challenge assumptions, and
transfer practices to other work. This is an observed reuse of the artifacts,
not a controlled estimate of how much faster or cheaper the skills made
development.

#### The improvement hypothesis

The batch specification already defined precise counting, recovery, and
measurement rules. Reviewing its live execution exposed a useful distinction:
requirements can be ready to implement while evidence for an improvement is
still partial. A successful batch invocation does not establish every quota
or post-reset behavior.

The hypothesis is that making this distinction explicit in our existing
engineering skills will improve framing, evaluation planning, and the accuracy
of completion claims without adding another document-heavy workflow.

#### The targeted change

Added a [shared evaluation contract](../.github/skills/evaluation-contract.md)
with six parts: **outcome, evidence, hypothesis, evaluation, decision, and
learning**. It is carried through existing artifacts, not six new documents.

| Existing skill | Reuse of the slide |
|---|---|
| [Design thinking](../.github/skills/design-thinking/SKILL.md) | Frame the user outcome and domain constraints; separate evidence from assumptions; test the concept and record what discovery taught us. |
| [PRD](../.github/skills/prd/SKILL.md) | Specify the hypothesis, baseline or explicit unknown, comparison method, required evidence levels, and what must not regress. READY means ready to build, not proven effective. |
| [RPI](../.github/skills/rpi/SKILL.md) | Carry the criteria into implementation and review; separate executed checks from observed benefit; decide keep, revise, reject, or defer with evidence. |
| [Sessions](../.github/skills/sessions/SKILL.md) | Record the improvement decision, learned domain knowledge, limitations, and the next observation alongside release status. |

Updated the existing PRD, readiness, requirements-ledger guidance, and session
log templates so generated artifacts preserve the contract. Installation
metadata records these as local customizations; this does not change the
upstream skills repository.

#### What stays invariant

- Source provenance and explicit assumptions remain mandatory.
- Unknown baselines stay unknown; no invented savings, rankings, or numerical
  targets are introduced to fill a template.
- Synthetic checks, integration checks, and live observations are distinct.
- Failures and missing measurements remain part of the evidence.
- Bounded fixes can use a short regression-test result; no new discovery cycle
  or paid benchmark is required just because this contract exists.
- Readiness, demonstrated benefit, and release status remain separate decisions.

#### Evaluation and learning

The immediate evaluation checks that the contract flows through the existing
skills and templates, local links and installation hashes are consistent,
and both batching and a bounded bug fix can use it without extra ceremony.
These checks establish guidance consistency, not improved engineering outcomes.

The next evaluation is to apply the guidance to subsequent work and compare
the clarity of its hypothesis, acceptance evidence, non-regression checks, and
learning record with the earlier batch artifacts. Watch for added overhead or
unsupported completion claims. Keep the guidance where it helps; simplify or
revise it where it does not.

This is reuse of the slide at the process level: domain experience improves
the skills, the skills guide the next change, and evaluations refine both the
system and the team's knowledge. There are two reinforcing loops:

- **Build and retain:** use the skills to deliver changes and preserve their
  decisions and evidence.
- **Learn and reuse:** use those records to identify value, improve the skills,
  and inform the next system or experiment.

It is not a retrospective claim that the
original implementation was defective or that this guidance has already
produced a measured productivity gain.

### Repository evidence becomes transferable engineering knowledge

**Outcome and domain insight.** An AI-assisted repository can produce more than
working code. If decisions, alternatives, failures, and validation stay with
the work, the repository becomes a source of engineering knowledge. This
matters especially when an assistant writes much of the implementation:
producing software and developing the human's judgment are different outcomes.

**Change and evaluation.** This continuous-improvement document is one example.
We used Wharf's retained evidence to reconstruct why changes were made, what
they established, what did not work, and which practices could be reused.
The result is an evidence-linked engineering case study, not a feature list
or a retrospective based only on recollection.

The larger example is the
[Wharf knowledge pack maintained in fe-core](https://github.com/frontier-engineering/fe-core/tree/c4fb665202f92a8570d6017602982a898abd2c40/docs/knowledge).
It turns the same repository experience into a learning package:

- **Fourteen practitioner lessons:** principles, supporting evidence, and
  concrete practices, including separate N/P limits, correct retry boundaries,
  executable release qualification, and retaining failed-run evidence.
- **An eight-module study guide:** source readings and self-check questions,
  beginning with the Harbor trial lifecycle.
- **Foundations and scenario assessments:** checks of understanding and applied
  judgment, with a separate assessor answer key and scoring rationale.
- **Four failure labs and LLM coach prompts:** learners predict, identify
  evidence, diagnose, and propose a safe next action before seeing the debrief.
  The assistant questions and reviews their reasoning rather than immediately
  supplying the solution.

The pack was moved from Wharf into fe-core; its Wharf evidence links are pinned
to commit `fd9c194`, preserving the historical source behind the lessons.
Original tracking artifacts remain with the engineering work.

**Decision and reuse.** Treat software, retained evidence, and transferable
knowledge as three useful outputs of the same engineering effort. Teams can
derive their own lessons, failure labs, and assessments from their repositories,
adapting the principles to their SDLC rather than copying every tool or template.
Wharf becomes a workshop reference example, not a requirement to adopt Wharf.

**Evidence boundary.** The case study and learning materials exist; that does
not prove improved learner performance or productivity. Passing an assessment
is not equivalent to operating a failed benchmark and making a sound recovery
decision. Pair study with bounded practice and evaluate learning separately.
Pinned historical examples also require context when current behavior changes.

### Subscription-aware batch execution

#### The user problem and the domain insight

Claude Code and Codex users can have time-windowed subscription allowances.
A fixed benchmark may require more work than fits into the available window.
Provider availability and benchmark size are therefore separate constraints.

The insight was to separate **the experiment** from **an execution session**.
The experiment retains its tasks, attempts, model, CLI version, and policy.
An execution session admits only as much new work as the user chooses.

This pattern is relevant to other time-based quotas, although provider-specific
quota recognition must be implemented and verified rather than assumed.

#### Applying the evaluation loop

| Slide stage | Application in Wharf |
|---|---|
| **Set the target** | Complete one fixed benchmark across subscription windows without duplicating accepted trials or requiring manual result cleanup. |
| **Find your start** | Identify quota-interrupted runs and recovery friction; distinguish provider limits from model failures and infrastructure errors. |
| **Make improvement** | Add `wharf run -b B`: bound new logical-trial admissions while retaining the experiment and completed results. |
| **Evaluate and compare** | Check batch budgets, identities, retained evidence, pending counts, and read-only continuation plans; retain ordinary failed trials rather than rerunning them until they pass. |
| **Keep the improvement** | Make batching a supported workflow and monitor live runs for accounting, recovery, and quota-handling defects. |

#### What changed, and what did not

- **Bounded work:** `-b` limits newly admitted logical trials, not concurrency,
  passing results, or attempts per task.
- **Continuity:** completed results are banked; subsequent invocations select
  pending slots without repeating accepted trials.
- **Reproducibility:** retained task checksums and immutable configuration
  preserve the original experiment across sessions.
- **Quota safety contract:** recognized Claude/Codex quota exhaustion stops new
  agent starts while in-flight work drains. Interrupted executions are audited
  and rejected, leaving their logical slots pending.
- **Measurement integrity:** ordinary test failures remain terminal results.
  Missing costs remain unknown; retries do not become additional trials.
- **User control:** Wharf does not predict the allowance or automatically wait
  for a reset. The operator chooses when to run another batch.

See the [batch requirements](batched-runs-prd.md) for the complete contract.

#### Live evidence: Claude Opus 5.5

Inspection on November 25, 2026 covered the
[Claude Code 2.1.332 run](../wharf-swe/jobs/claude-claude-opus-5-5-default-2.1.332/all-1)
with a fixed 14-task, K=4 plan: **all 56 logical trials are now complete**.
The operator reports completing the suite across two quota sessions on a
**$25/month plan**.

| Observed measure | Result |
|---|---|
| Actual batch sizes | 14, 4, 10, 5, 1, 1, 1, 20 |
| Accepted trials across eight invocations | 56; each batch stayed within its budget |
| Final invocation | Accepted the remaining 20 trials, within its budget of 28 |
| Duplicate admissions | 0 |
| Remaining logical slots | 0 |
| Agent execution | All 56 completed; no recorded agent exceptions |
| Benchmark outcomes | 48 passing trials, 8 failed trials; PASS@1 85.71% |
| Regression outcomes | 4 P2P-error trials; regression-adjusted score 84.71% |

The earlier seven-invocation snapshot had 32 passes and four failures; the
final invocation added 16 passes and four failures. All eight failed trials
remain in the denominator rather than being rerun until they pass.

The [batch ledger](../wharf-swe/jobs/claude-claude-opus-5-5-default-2.1.332/all-1/batches.json)
reconciled selected, admitted, agent-started, accepted, and pending identities.
The first seven invocations ended with `batch-limit`; the final invocation
ended `completed`. No quota signals or rejected executions were recorded.
The [completed export validation](../.github/tracking/2026-11-25-claude-332-analytics.md)
reconciles all 56 results and their retained evidence.

#### Subscription observations

The operator recorded the following in
[Quota Aware Economics](QuotaAwareEconomics.md):

| Reported measure | Observation |
|---|---|
| Subscription price | $25/month |
| First quota session | 36 trial evaluations; deliberately stopped at 99% usage |
| Second quota session | 20 trial evaluations used 54% of the five-hour quota |
| Full 56-trial WharfSWE run | Used 13% of the weekly quota across two sessions |

These observations connect the batching mechanism to actual allowance usage.
They are operator-reported quota measurements, not counters retained by Wharf
or a general promise about plan capacity. The monthly subscription price is
not the cost of this one run. The export's $26.011176 in retained Claude USD
usage telemetry is also not an allocation of subscription fees; keep those
different accounting bases separate.

#### What the evidence supports

**Verified:** bounded batching, retention of completed results, no duplicate
admissions, all 56 terminal results, and completion of the unchanged experiment
with zero pending slots. The operator's observations additionally establish
the reported allowance use across two sessions.

**Not established by this Claude run:** automatic stopping on a live quota
signal or a controlled estimate of economic savings. The first session was
deliberately stopped at 99% usage, so no quota-stop event was expected.
Earlier exhausted-quota testing is separate evidence.

#### Live evidence: Codex quota rejection and recovery

The retained [Codex quota validation record](../.github/tracking/2026-11-18-codex-quota-apostrophe-changes.md)
documents an operator-initiated `-b 1` invocation under exhausted quota:

- The invocation ended `quota-paused`: one slot admitted and started, zero
  accepted trials.
- Previously banked progress remained 11 completed, 11 passing, and zero
  errors, with 45 slots pending.
- An audited recovery retained 3,566 ms of rejected agent-command time; the
  next read-only plan selected the same interrupted smoke slot.
- A real provider message had exposed an ASCII-only apostrophe parser defect.
  The fix recognized typographic punctuation and retained the dated reset
  without inventing a timezone.

This establishes a live Codex rejection/recovery path, not post-reset
completion or universal quota-message compatibility. It also shows the loop
continuing after release: live evidence found a defect, a targeted fix revised
the implementation, and the operator verified the corrected behavior.

There is no controlled before/after estimate of engineering time saved, cost
reduction, or accuracy improvement. Those benefits should not be quantified
from this observation alone.

#### Research opportunity: quota-aware economics

Batching suggests a further hypothesis: fitting engineering work into
subscription quota windows may improve utilization of allowances users already
pay for and lower actual cost per useful completion. The evidence above
demonstrates continuity, not savings. Evaluating this opportunity requires
actual subscription spend, useful completions, waiting across resets, and
operator effort; API-equivalent token costs must remain separate from actual
charges.

#### Leadership implication and next evaluation

This is a concrete example of **human domain expertise improving the harness**.
The limitation was not a model's reasoning capability; it was a mismatch between
the workload and the way users obtain access to that model.

The improvement turns a fixed experiment into manageable execution sessions
while preserving its evaluation integrity. Leaders should assess that
operational outcome alongside answer quality, rather than using model accuracy
as the only measure of progress.

The completed Claude run now demonstrates continuity of the same pinned plan
across the two reported sessions. Next, collect provider-specific stop/drain
checks where observations leave gaps and evaluate the economics against
actual charges, waiting, and useful completions.
Success means no starts after the quota latch, no accepted interrupted trials,
no duplicated completed work, and completion with unchanged scoring.

### From an evaluation need to a Copilot-capable harness

**Outcome and domain insight.** The project began with a need to evaluate HVE
and coding-agent configurations, not a desire to build another runner.
According to the project lead, Pier did not support the required Copilot CLI
workflow or scale sufficiently for the intended experiments.

**Starting point and change.** DeepSWE added a
[custom Copilot adapter](../../deep-swe/copilot-agent/copilot_agent.py) and
[Pier wrapper](../../deep-swe/scripts/run_pier.sh). Wharf then made Copilot
execution, independent preparation/execution controls, recovery, and durable
trial evidence first-class platform capabilities. The
[Wharf PRD](wharf-prd.md) records the intended boundary and scale.

**Decision and reuse.** The slide's target/start/change sequence applies to
the harness itself: adapt the evaluation system when it cannot test the
product or serve the operator. The reusable outcome is an execution and
evidence platform, not merely another model result.

**Evidence boundary.** The adapter and platform contracts are documented.
The original motivation is the project lead's account, not a universal claim
that Pier cannot support Copilot. A matched throughput comparison is still
needed to quantify the Pier-to-Wharf scaling gain.

### Systems knowledge separates execution from preparation pressure

**Outcome and domain insight.** More concurrent engineering work need not
require one CPU per agent. Long-running commands and bursty Docker/image/
workspace preparation have different resource demands.

**Change and evaluation.** Wharf separated execution concurrency N from
preparation concurrency P, releasing preparation permits before agent or
verifier commands execute. The [retrospective](RETRO.md#preparation-concurrency-is-the-stability-control)
records the operating rationale and gate telemetry. On the 16-core z01 host,
the controlled [K=2 run](../.github/tracking/2026-10-08-controlled-k2-benchmark-result.md)
used **N=32/P=12** and completed 226 logical attempts in 3:16:20, retaining
156 passes, failures, and all four whole-trial retries.

**Decision and reuse.** Systems knowledge supplied the hypothesis; occupancy,
queue, and failure evidence informed a stable operating policy. Control the
resource-intensive phase instead of applying one global CPU-based limit.

**Evidence boundary.** N=32 is twice the host's core count, but it is an
admission setting, not proof of a universal 2x throughput gain. A 56-trial
WharfSWE run configured at N=64 also cannot prove 64 simultaneous executions.
The outcome here is an evidenced operating point, not improved model accuracy.

### Evaluation know-how makes task ordering serve the operator

**Outcome and domain insight.** Evaluation tasks do not take equal time.
Starting historically long tasks late can leave a few stragglers running after
most of the suite finishes. But reducing that completion tail is not always
the operator's immediate goal: during an exploratory run, seeing results
sooner can be more useful than optimizing the time to finish the whole suite.

**Change and evaluation.** We built duration-aware task loading and admission:
the default starts the historically longest tasks first, giving them more
time to finish alongside shorter work. Estimates include both agent and
verifier execution. We also added `--shortest-first` to reverse that order
when early results are the priority. Both policies operate within each K wave,
with deterministic tie-breaking and the same tasks, attempts, and scoring rules.
The [duration-estimate review](../.github/tracking/2026-11-17-wharfswe-duration-review.md)
checked the WharfSWE estimates against 168 unique historical trials and current
task checksums; [ordering tests](../tests/wharf.Tests/HarborTaskTests.cs)
cover both directions.

**Decision and reuse.** Keep both policies because they serve different
operational outcomes: longest-first targets the end-of-run tail;
shortest-first targets time to initial feedback. This is practical evaluation
expertise improving the harness, not a change to the model. Understanding how
evaluations are actually run helps us choose which kind of waiting to reduce.

**Evidence boundary.** Historical duration is an estimate, not a guarantee of
completion order under concurrency. The implementation and ordering checks
establish the mechanism; they do not quantify a wall-clock improvement.
Early results from short tasks are also not a representative whole-suite
quality estimate.

### WSL compatibility is not native Linux capacity

**Outcome and domain insight.** Wharf runs successfully in WSL; compatibility
was not the problem. According to the project lead's testing, WSL introduced
substantial overhead: practical trial concurrency scaled to roughly **1x the
available vCPU count**, versus **over 2x on bare-metal Linux**. A working
environment and an efficient evaluation host are different outcomes.

**Change and evaluation.** We moved local evaluation execution to bare-metal
Linux, using VS Code Remote-SSH to retain the familiar development experience.
The project lead reports using the same procedure and scripts in
[`setup/`](../setup/) on Azure, DigitalOcean, and Hetzner. Provider-specific
cloud-init differed slightly, but the shared setup did not. Cloud VMs are not
bare metal; the reusable choice is a native Linux execution environment.

We also chose, based on operating experience, to run **dockerd locally inside
the Linux execution host**, including cloud VMs, rather than use Docker
Desktop. The [base setup](../setup/base.sh) installs Docker Engine and manages
local Docker/containerd services and storage. DeepSWE's
[shared setup](https://github.com/bartr/deep-swe/blob/7f23215d23352ee0cc8989257e1ea7e9aec9dac1/setup/base.sh#L22-L70)
retains the same host-local approach; its
[platform requirements](https://github.com/bartr/deep-swe/blob/7f23215d23352ee0cc8989257e1ea7e9aec9dac1/wharf.md#L56-L68)
already distinguish WSL2 as lower-throughput and call for shared bootstrap.

**Decision and reuse.** Keep WSL as a supported option, but prefer native Linux
for high-concurrency evaluations and tune capacity on the actual host.
Separate the editor from execution, and reuse provisioning across local and
cloud infrastructure rather than maintain provider-specific runtime setups.
This is systems experience improving the operating model, not model accuracy.

**Evidence boundary.** The scaling ratios and three-provider deployment history
are the project lead's observations. The retained z01 run establishes
N=32/P=12 on 16 cores, not the over-2x observation or a throughput multiplier.
DeepSWE's [cold-start report](https://github.com/bartr/deep-swe/blob/7f23215d23352ee0cc8989257e1ea7e9aec9dac1/docs/cold-start-2026-10-04/README.md#L350-L362)
supports host/storage-specific tuning, but concerns Pier, not a WSL comparison.
No matched WSL/native or Docker Desktop/local-dockerd results were found in the
inspected records; do not attribute all WSL overhead to Docker Desktop.
The [evidence note](../.github/tracking/2026-11-26-wsl-native-linux-evidence.md)
records search scope and the conditions a future comparison must retain.

### Cloud storage changes preparation capacity

**Outcome and domain insight.** The project lead reports that our first cloud
VMs had very fast local NVMe drives. Other VMs combined small boot disks with
network-attached data drives. Reusing the software setup did not make these
hosts equivalent: enough disk space does not imply enough I/O throughput or
low enough latency for the same preparation concurrency.

**Change and evaluation.** We adjusted both **dockerd and containerd** to use
the data drives, rather than fill the small boot disks. The
[shared base setup](../setup/base.sh) configures both storage roots under
`/mnt/data` when mounted, including containerd's image layers and snapshots.
Moving only Docker's data root would leave part of the image storage behind.

We also tuned **`-p` preparation concurrency** to avoid saturating the drive
and triggering Docker build errors as latency and I/O backlog grew. Moving
storage solved the capacity problem; limiting simultaneous preparation
addressed its performance constraints. The
[preparation retrospective](RETRO.md#preparation-concurrency-is-the-stability-control)
records Docker write failures and why P protects the daemon, storage driver,
and disk independently of agent execution concurrency N.

DeepSWE's earlier [data-disk experiments](https://github.com/bartr/deep-swe/blob/7f23215d23352ee0cc8989257e1ea7e9aec9dac1/docs/cold-start-2026-10-04/README.md#L276-L319)
retain saturated I/O, rising latency, and BuildKit context-deadline failures.
They used Pier and varied N, not Wharf's current P gate, but preserve evidence
of the storage pressure that informed the later operating model. An Azure
[preflight correction](../.github/tracking/2026-11-24-docker-storage-preflight.md)
also taught us to check Docker's actual filesystem, not boot-volume free space.

**Decision and reuse.** Keep shared provisioning, but tune preparation to the
host's actual storage. Inspect both Docker and containerd placement, monitor
I/O latency, queue depth, and preparation failures, and choose P with a safe
cold-start margin rather than copy an NVMe host's setting to a network drive.
Cloud deployment expertise changed both configuration and our capacity model.

**Evidence boundary.** The NVMe-to-network-drive deployment sequence is the
project lead's account; the retained reports support storage-sensitive failures
and the adopted controls, not a universal network-disk limit or a measured
NVMe speedup. No single P value is established for every cloud VM, and moving
storage or limiting preparation does not guarantee that all build errors vanish.

### tmux keeps long-running evaluations independent of SSH

**Outcome and domain insight.** Long-running evaluations should not depend on
an uninterrupted editor or SSH connection. We use VS Code Remote-SSH to work
on on-premises machines and cloud VMs, but a dropped connection should not
interrupt hours of evaluation work. Connection continuity and evaluation
continuity are different operational concerns.

**Change and evaluation.** We standardized long-running tests and evaluations
on named `tmux` sessions on the execution host. The job runs in the foreground
with stdout and stderr connected to its pane, independently of the attached
SSH client. If SSH drops or VS Code disconnects, the evaluation continues
while the host and tmux session remain running. After reconnecting, we can
reattach to the same session or inspect it with read-only `capture-pane`
monitoring rather than restarting the job.

The [benchmark execution policy](../.github/copilot-instructions.md#benchmark-execution)
codifies this practice and points to the shared DeepSWE monitoring runbook.
Named sessions and visible foreground output make the running evaluation
inspectable by both humans and assistants.

**Decision and reuse.** Keep tmux as the standard for long-running evaluations.
Treat VS Code and SSH as ways to control and observe the work, not as the
owners of its lifetime. This is a reusable best practice for remote engineering
on local infrastructure or in the cloud, not a model or scoring change.

**Evidence boundary.** The adopted workflow establishes the operating practice;
we have not quantified avoided interruptions, saved cost, or throughput gains.
tmux does not survive a host reboot or replace retained evidence and Wharf's
resume mechanism for interrupted jobs.

### Smoke tests reveal cold and warm preparation

**Outcome and domain insight.** `wharf smoke` runs one small Harbor-compatible
task through the actual agent and separate verifier pipeline, providing a
quick end-to-end check before a larger evaluation. Creating the
[Go](../smoke/smoke-tasks/smoke-go/task.toml) and
[.NET](../smoke/smoke-tasks/smoke-dotnet/task.toml) smoke tasks was also
an early exercise in creating Harbor-compatible tests, not just running them.

**Change and evaluation.** The project lead observed a clean machine spending
about 44 seconds pulling the base image and another 90 seconds preparing the
smoke image. A second smoke run on the warm machine started the agent in about
2 seconds. This makes the cost of cold preparation and the value of reusing
cached work tangible:

```bash
cd smoke
wharf smoke
wharf smoke
cd ../wharf-swe
wharf prebuild -p 12
```

**Decision and reuse.** Smoke checks the end-to-end path; prebuild then warms
the normal WharfSWE suite's 14 agent and 14 verifier preparation paths before
a benchmark. Smoke defaults to .NET; `wharf smoke --include smoke-go` selects
the Go task. Smoke results stay in `smoke/jobs/`, separate from benchmark jobs.
`-p 12` allows up to 12 preparations at a time; tune it to the
host's storage capacity. Cache reuse and preparation concurrency are distinct:
smoke itself uses P=1, so its cold-versus-warm comparison demonstrates caching,
not a measured effect of increasing P.

**Evidence boundary.** Smoke is intended as a roughly under-two-minute
end-to-end verification when warm, not a guaranteed deadline. The observed
cold preparation stages alone total about 134 seconds, before agent execution
and verification. These are operator observations, not a controlled benchmark;
timings depend on the host, network, cache state, and agent.

### Docker knowledge makes prebuild warm the real execution path

**Outcome and domain insight.** Cold and warm benchmarks are different
starting conditions. A successful build command does not prove that the next
agent and verifier will reuse its work.

**Change and evaluation.** Inspection found missing CLI-version-dependent
agent caches and omitted verifier preparation. Wharf corrected the path,
bounded preparation with P, and named the operator workflow `prebuild`.
[Cache validation](../.github/tracking/2026-11-08-build-cache-verification.json)
recorded **14/14 hits** for task-environment, CLI-payload, and composed-agent
caches, plus layer reuse for all 14 verifier builds. Parent images remained
unchanged and no temporary child images remained.

**Decision and reuse.** Verify actual cache reuse, not a command's name.
The [published methodology](published-benchmarks.md#machine-preparation)
now requires warm image caches for recurring comparisons and labels deliberate
cold-start experiments separately.

**Evidence boundary.** The project lead's "night and day" observation explains
why this mattered operationally; no isolated numerical cold/warm speedup is
claimed here. Prebuild cannot precompile an unknown patch or warm every
transient application cache.

### Understanding DeepSWE variability changes evaluation design

**Outcome and domain insight.** Most traditional regression tests aim to produce
the same result for the same code and environment. An LLM evaluation also tests
the process that generates the patch: repeated attempts can take different paths
and produce different outcomes. We observed variation from run to run, CLI
version to CLI version, and model to model. Understanding how LLMs work, where
they fail, and how the harness and guidance influence them changes how we
interpret an evaluation.

**Change and evaluation.** We retained repeated attempts rather than treating
one pass or failure as a stable task classification. Two complete DeepSWE arms
illustrate the lesson, with the same 113 task/checksum pairs, K=4, Copilot CLI
1.0.105, and default effort:

| Retained configuration | 0/4 | 1/4 | 2/4 | 3/4 | 4/4 | Mixed (1-3/4) |
|---|---:|---:|---:|---:|---:|---:|
| [GPT-6 Luna](../deep-swe/data/copilot-gpt-6-luna-default-1.0.105.jsonl) | 28 | 24 | 14 | 20 | 27 | 58/113 |
| [GPT-6 Astra](../deep-swe/data/copilot-gpt-6-astra-default-1.0.105.jsonl) | 25 | 7 | 2 | 12 | 67 | 21/113 |

In the Luna arm, fewer than half the tasks were 0/4 or 4/4: most were 1/4,
2/4, or 3/4. The Astra arm had a very different distribution. The mixed-outcome
majority is therefore a configuration-specific observation, not a universal
DeepSWE property. Even 0/4 or 4/4 describes four observed attempts, not a
guarantee that the task always fails or always passes.

The [sampling research](ANALYTICS.md#why-there-is-no-representative-40-task-subset)
also showed how misleading a small DeepSWE panel can be: only 8% of random
40-task subsets reproduced all three arms within two percentage points.
Selecting tasks to match known results overfit those configurations and
performed worse on a held-out arm. Rerunning a subset adds fresh outcome
variation; it does not repair the tasks omitted from it.

**Decision and reuse.** For cheaper DeepSWE comparisons, reduce K before
reducing task coverage. Avoid choosing an easy, hard, or retrospectively fitted
subset and treating it as representative. This made the
[.NET canary](#enterprise-knowledge-creates-an-affordable-net-canary) more
valuable: WharfSWE provides an affordable, recurring signal on a deliberately
defined enterprise domain, rather than pretending to be a miniature DeepSWE.

**Evidence boundary.** These task-consistency buckets are diagnostics, not
PASS@1; PASS@1 remains passing trials divided by retained logical trials.
Four attempts do not establish a precise success probability, and variation
must not automatically be attributed to randomness instead of systematic
model, harness, version, or environment differences. The canary is also
variable and cannot establish whole-DeepSWE quality or replace broader testing.

### Enterprise knowledge creates an affordable .NET canary

**Outcome and domain insight.** DeepSWE covers Go, Python, TypeScript,
JavaScript, and Rust, but not .NET or Java. Enterprise engineering needs
representative coverage and a feedback loop inexpensive enough to use often.

**Change and evaluation.** Wharf's release history supplied 14 C# tasks.
The Enterprise suite became WharfSWE and a recurring "canary in the coal mine."
The [retrospective](RETRO.md) records one checkpoint: **56 WharfSWE trials,
$15.01, about 9.5 minutes**, versus **452 DeepSWE trials, $546.71, about six
hours**. These are differently sized evaluations of different task suites.

**Decision and reuse.** Use [recurring canary runs](published-benchmarks.md#cadence-and-arms)
for early signals across CLI releases, with fixed-model reference points and
deeper evaluation where needed. Domain knowledge changed the evaluation target,
not just the execution machinery. We are working with GitHub's Performance
Engineering team to include the C# tests in MSBench; inclusion is ongoing
work, not a completed outcome.

**Evidence boundary.** The figures demonstrate the practical size/cost of
these observations, not comparable accuracy or an isolated speedup. WharfSWE
adds .NET coverage; Java remains a coverage gap. A canary complements rather
than replaces broader evaluation.

### The canary exposes HydraFusion's long tail

**Outcome and domain insight.** Strong pass rates and reasonable averages can
conceal slow outliers. Enterprise users also care about predictability and
time to finish the last item.

**Dogfooding and change.** After the first few rounds of testing, we switched
to using HydraFusion as part of dogfooding and providing product feedback.
We were not only evaluating a candidate from the outside; we adopted it in
our own work. The project lead reports that, once we identified the long tail,
we returned to **GPT-6.1-Sol**, a strong performer and our price-performance
leader for this engineering workload.

**Evaluation.** The retained Copilot CLI 1.0.116
[HydraFusion](../wharf-swe/data/copilot-hydrafusion-default-1.0.116.jsonl) and
[Opus 5.5](../wharf-swe/data/copilot-claude-opus-5.5-default-1.0.116.jsonl)
arms each have 56 trials, the same selected tasks/checksums and K/N/P, and
complete agent-time coverage:

| Actual agent-command duration | HydraFusion | Opus 5.5 |
|---|---:|---:|
| Median | 262.6 s | 202.2 s |
| P90, inclusive quantile | 633.4 s | 305.1 s |
| Maximum | 1,584.1 s | 398.0 s |
| Trials over 20 minutes | 4 | 0 |

The [latest WharfSWE comparison](../wharf-swe/README.md#latest-completed-runs)
also supports the practical choice of Sol: under Copilot CLI 1.0.116 it passed
**56/56 trials** at **$0.1901 per costed trial**, versus HydraFusion's
**53/56** at **$0.2594**. Both arms have complete cost coverage. This is strong
quality at a lower observed cost, not a claim that Sol is the cheapest model:
GPT-6 Luna costs less but passes fewer trials.

**Decision and reuse.** The canary turns a suspected user-experience issue
into a distribution and concrete slow trials. The project lead reports that
the earlier HydraFusion long-tail finding was escalated to GitHub.
This is the slide's find-issues loop extending into product-team feedback and
our own operating decisions. Dogfood to learn and contribute feedback, but
retain the freedom to return to a stronger quality/cost configuration when
the experience does not meet the workload's needs.

**Evidence boundary.** The adoption, return to Sol, and price-performance
assessment are the project lead's account. The latest comparisons illustrate
the signal and trade-off; they do not date the earlier switch or escalation,
prove a universal ranking, or measure productivity in our own work.
Neither latency-comparison arm records
exception categories. A latency tail is not by itself a diagnosed routing
defect, and an escalation is not a completed fix. A controlled before/after
evaluation is needed to establish any resulting improvement.

### Auto turns a disappointing result into a learning opportunity

**Outcome and domain insight.** Automatic selection should be tested against
the engineering workload, not assumed to select an effective configuration.

**Recommendation.** Do not use the tested Copilot Auto configuration for
repository-level engineering work; prefer an explicitly selected, evaluated
model-harness configuration. In our discussions, GitHub agreed that Auto's
performance was inadequate for this workload. HydraFusion is being developed
to improve automatic orchestration. This is not a blanket recommendation
against every future routing system or workload.

**Evaluation and response.** The [Auto campaign](ANALYTICS.md#auto-model-selection)
passed **209/565 trials (37.0%)**. Even removing 27 agent timeouts as a
diagnostic exercise raises the rate only to 38.8%; failures remain in the
official denominator. The project lead reports that this finding catalyzed
the GitHub meeting and subsequent HydraFusion evaluation. The retained
[meeting brief](GITHUB_COPILOT_MEETING_BRIEF.md) documents the proposed
diagnosis, access request, and joint experiments.

**Decision and reuse.** Keep the disappointing baseline and use it to ask a
better product question. Later HydraFusion 1.0.98 reached **318/452 (70.35%)**,
but different CLI versions, K depths, and other conditions prevent treating
that difference as an isolated routing improvement.

**Evidence boundary.** The brief is a draft, not meeting minutes. The
collaboration chronology is attributed to the project lead. Auto's per-trial
selected models were not retained, so the evidence cannot distinguish routing,
model capability, effort, or their interactions as the cause.

### Evaluation revises assumptions about models and harnesses

**Outcome and domain insight.** Neither "Claude is best" nor "the newest model
is best" is a sufficient selection rule. Evaluate the configuration's quality,
cost, and operating constraints together.

**Same-model harness observation.** The current retained Opus 5 exports show
[Copilot](../deep-swe/data/copilot-claude-opus-5-max-1.0.77.jsonl) passing
**322/452 (71.24%)**, versus
[Claude Code](../deep-swe/data/cc-claude-opus-5-max-2.1.220.jsonl) at
**291/452 (64.38%)**, on identical task/checksum sets. Cost per costed trial
was **$5.6623 versus $13.4885**, approximately 58% lower for Copilot, with
coverage of **446/452 versus 449/452**.

**Model-generation observation.** Sibling DeepSWE
[GPT-5.6 Luna](../../deep-swe/data/copilot-gpt-5.6-luna-max-1.0.91.jsonl) passed
**316/452 (69.91%)**, while
[GPT-6 Luna](../../deep-swe/data/copilot-gpt-6-luna-max-1.0.91.jsonl) passed
**276/452 (61.06%)**: 40 fewer passes, or 8.85 percentage points.
Both exports have the same 113 task/checksum pairs, K=4, Copilot CLI 1.0.91,
and max effort. GPT-6 was also cheaper per costed trial, approximately
$0.176 versus $0.367, with coverage of 452/452 versus 447/452.

**Decision and reuse.** Evaluation changed our domain knowledge, not just the
software. Select against the observed quality/cost frontier and user outcome;
retain strong configurations rather than automatically preferring model
prestige or recency. Reuse that lesson in future experiment design.

**Evidence boundary.** These are configuration-specific aggregate observations,
not universal rankings or statistical-significance claims. Claude Code's
actual versions span 2.1.220-2.1.222 despite the filename; historical
[subagent confounds](../../deep-swe/CONFOUNDS.md) also matter. Older narrative
Opus figures differ from the current exports; the numbers above use the
retained rows and costed denominators, not a mixture of reporting snapshots.

### Applying the updated skills to harness latency and the Luna hypothesis

**Intentional use of the updated methodology.** This is one of the first
examples deliberately framed using the updated skills and their
[six-part evaluation contract](../.github/skills/evaluation-contract.md),
adapted from Milena's Ignite slide. The skills structured the analysis and
next hypothesis; this does not claim that they were injected into benchmark
agents or independently caused their results.

**Outcome.** For enterprise engineering, seek correct, non-regressing changes
at an acceptable cost and response time. A high pass rate is not enough if
the average or long-tail wait is unacceptable.

**Evidence.** A recent WharfSWE C# canary made GPT-6 Luna interesting: with
Copilot CLI 1.0.119/default it passed
[52/56](../wharf-swe/data/copilot-gpt-6-luna-default-1.0.119.jsonl), versus
[47/56](../wharf-swe/data/codex-gpt-6-luna-default-0.173.0.jsonl) with Codex
0.173.0/default. Copilot also passed slightly more than the native harnesses
for Sol 6.1, Astra, and Opus 5.5, but took longer on average in those
comparisons. The domain expert raised the concern that Copilot's average and
P90 agent times may be materially slower.

The subsequent full DeepSWE comparison used the same 113 task IDs and source
checksums for each arm. These are the first K=1 waves of K=4 plans, with
Copilot 1.0.119 and Codex 0.173.0 at default effort; each row retains all
113 logical trials, including failures:

| Model and retained runs | PASS@1: Copilot / Codex | Mean agent time: Copilot / Codex | P90 agent time: Copilot / Codex | Cost per costed trial: Copilot / Codex |
|---|---:|---:|---:|---:|
| GPT-6 Luna: [Copilot](../deep-swe/jobs/copilot-gpt-6-luna-default-1.0.119/all-1) / [Codex](../deep-swe/jobs/codex-gpt-6-luna-default-0.173.0/all-1) | 57/113 (50.44%) / 15/113 (13.27%) | 12:28 / 3:31 | 24:48 / 6:22 | $0.0867 / $0.0202 |
| GPT-6.1 Sol: [Copilot](../deep-swe/jobs/copilot-gpt-6.1-sol-default-1.0.119/all-1) / [Codex](../deep-swe/jobs/codex-gpt-6.1-sol-default-0.173.0/all-1) | 81/113 (71.68%) / 76/113 (67.26%) | 13:17 / 7:13 | 26:55 / 15:01 | $0.6049 / $0.3920 |
| GPT-6 Astra: [Copilot](../deep-swe/jobs/copilot-gpt-6-astra-default-1.0.119/all-1) / [Codex](../deep-swe/jobs/codex-gpt-6-astra-default-0.173.0/all-1) | 83/113 (73.45%) / 76/113 (67.26%) | 12:12 / 8:09 | 26:34 / 16:46 | $3.5622 / $2.7890 |

Agent time is actual agent-command duration, summed over whole-trial retries;
it excludes preparation and verification. P90 uses linear interpolation.
Copilot was slower on 109, 108, and 97 matched tasks respectively. Copilot
cost uses retained credits at $0.01 per credit; Codex cost uses retained
tokens at [OpenAI Standard short-context rates](https://developers.openai.com/api/docs/pricing),
including cached-input pricing. Cost evidence covers 112/113 Copilot Luna,
112/113 Codex Sol and Astra, and all trials in the other three arms; missing
cost is not imputed. The linked jobs are retained run evidence, not portable
exports.

**Hypotheses.** Harness behavior may contribute to the longer Copilot agent
times, but the measurements do not identify the cause. The SME also
hypothesizes that **GPT-6 Luna/max on Copilot** could deliver the strong
quality previously seen with GPT-5.6 Luna/max while retaining Luna's lower
cost. If quality remains strong, the SME suggests it could become an
alternative to Sol as a price-performance leader for this workload.

The earlier evidence is encouraging but not conclusive. GPT-5.6 Luna/max
passed [335/452 (74.12%)](../deep-swe/data/copilot-gpt-5.6-luna-max-1.0.77.jsonl)
on Copilot 1.0.77. At the same Copilot 1.0.91/max configuration, however,
[GPT-5.6 Luna](../deep-swe/data/copilot-gpt-5.6-luna-max-1.0.91.jsonl)
passed 316/452 (69.91%), while
[GPT-6 Luna](../deep-swe/data/copilot-gpt-6-luna-max-1.0.91.jsonl)
passed 276/452 (61.06%). Thus Luna/max is worth re-evaluating on the current
CLI, not presumed to have already matched the older result.

**Evaluation.** Compare current Luna/default and Luna/max using the same
Copilot version, host, task checksums, N/P settings, and retained policy;
extend to K=4 to assess variability. Compare Sol under the same conditions.
Measure PASS@1, P2P-error trials, cost coverage and cost per costed trial,
mean and P90 agent time, and failures. To investigate latency, compare the
same models across harnesses with host and concurrency held constant, then
inspect observable tool use and completion behavior. Preserve all logical
trials and do not trade away correctness or regression behavior solely to
reduce time.

**Decision and learning.** The current evidence supports investigating
Copilot's latency and testing the Luna/max hypothesis. It does **not** yet
justify declaring Luna/max the price-performance leader or prescribing a
latency fix. Defer those decisions until the matched comparison is run and
reviewed; no additional paid trial is implied by this case.

**Evidence boundary.** The K=1 results are directional. Copilot and Codex
ran on different hosts and with P=16 versus P=12, so they do not isolate
harness causality. Their default effort labels do not establish equal
effective reasoning. The WharfSWE canary covers C# and cannot predict full
DeepSWE scores by itself. Agent elapsed time is not automatically developer
waiting time or productivity loss; routing internals remain unverified.

### What did not work: complexity must earn its place

The loop is not a mechanism for justifying every idea we implement. "Keep the
improvement" also means revising or removing a change that does not demonstrate
useful value. A rejected hypothesis is reusable knowledge, not wasted work.

#### Kubernetes Harbor runtime: pause a working spike that does not fit the operating contract

The intended destination was a Kubernetes runtime for Harbor tasks, with
smoke as the first end-to-end proving ground. The spike worked within that
initial scope: it ran the .NET smoke agent and a separate pristine verifier,
retained binary patches and results, and passed focused unit and live checks.
That established bounded functional feasibility, not a general Harbor runtime,
enterprise suitability or Docker equivalence. The
[implementation review](../.github/tracking/2026-11-29-kubernetes-smoke-implementation-review.md)
records what was qualified and what remained unmeasured.

**Root was an operating-model concern, not just an implementation detail.**
Agent and verifier commands ran as UID 1000 without effective capabilities or
new privileges, but preparation and trusted PID-1 process supervision required
root and selected capabilities. Non-root commands did not make the entire pod
non-root. The project lead identified this as a poor fit for enterprises that
prohibit root containers; successful execution on our own cluster did not
resolve that adoption constraint. This is a target-policy concern, not a
survey finding about every enterprise.

**Networking changed the evaluation contract.** The spike actively tested
verifier deny-egress before hidden inputs arrived and through final acceptance.
That was stronger evidence than merely creating a NetworkPolicy, but it was
not Docker `--network none`: enforcement depended on the CNI, permitted node
traffic, and assumed trusted cluster administration without out-of-band
enforcement changes. There was also no transaction coupling a successful
probe to hidden-input transfer. A proxy sidecar alone would not close that
gap: containers in a pod share networking, so preventing bypass still needs
an independent enforcement boundary.

Repeated preparation was a secondary cost. Two observed runs took about
20.7 seconds from backend start to the agent baseline, with the pod ready in
about 1.3 seconds. Most of the time was repeated pod-local setup and CLI
installation rather than intrinsic Kubernetes startup overhead. Docker's
prepared-image reuse was not carried into the spike. Fixing caching alone
would not address the root and isolation concerns.

**Decision:** pause the Kubernetes execution surface rather than expand a
working prototype into general Harbor support. Comment out registration of
`--kube-context`, reject it at CLI parsing and omit it from help; retain the
backend, setup, historical qualification evidence and backend tests for future
use. The CLI-dependent live test is explicitly skipped while the entry point
is disabled. Ordinary Docker smoke remains available.

The alternative discussed was distributing whole trials across Docker hosts,
potentially splitting the CLI/controller into `wharf` and a host-local
`wharfd` execution service. This is a research direction, not an approved
architecture or a demonstrated simpler implementation. Existing Docker
execution also uses trusted root operations, and daemon access is highly
privileged; changing orchestration does not satisfy a blanket no-root policy
by itself. The precise enterprise policy, authentication, durable ownership,
disconnect recovery and evidence transfer remain open in the
[discussion record](../.github/tracking/2026-11-30-distributed-docker-discussion.md).

**Reusable lesson:** a passing spike can expose the wrong operating model.
Keep the evidence and domain learning without treating implementation effort
as a reason to ship weaker isolation or an unacceptable deployment posture.
This is a fit decision, not a claim that Kubernetes cannot support secure
evaluation or that a Docker-worker alternative has already earned adoption.

#### Container CPU controls: remove a plausible hypothesis without useful benefit

We thought `--container-cpus` would make concurrent execution more predictable
and improve resource use. The project lead's assessment of the experiments
and operating experience is that it did not show useful value. It added a
configuration and tuning complication without earning its place.

That contrasts with `-p`, which addresses preparation pressure at the relevant
resource boundary, and `-b`, which fits fixed experiments into subscription
windows. Their operational value has concrete gate, cache, admission, and
recovery evidence in the cases above; CPU controls did not show a comparable
benefit. This is not a claim that CPU limits are never useful elsewhere.

**Decision:** removed `--container-cpus`, its user-config setting, Docker CPU
probe and agent/verifier/baseline affinity allocation. Obsolete environment
and user-config inputs fail explicitly instead of silently accepting a retired
control. Historical evidence remains readable and unchanged, but resumed
execution no longer applies the old restrictions. N/P concurrency, memory and
PID safety limits remain in place. See [migration guidance](../README.md#operator-defaults).

This is an implemented simplification based on the negative operating finding,
not a quantified performance gain. The reusable lesson is that understanding
the domain also tells us which controls to remove, not just which ones to add.

#### Run configuration: remove per-run manifests, keep useful defaults

`--manifest` offered structured, reusable configuration, but it also introduced
another per-run authoring, validation, and precedence surface. We removed that
option and replaced it with operator defaults in `~/.wharf/config.json`.
Every CLI invocation, even no arguments, help or dry-run, creates missing
directories/config using built-in defaults without overwriting existing files.
Flags and supported environment variables override the file. Timeouts and retries remain configurable without
adding a large new flag surface. Provider/model/effort, CLI version, tasks,
output location and baseline modes stay outside the user file.

**Decision:** removal is implemented. Malformed or unsupported user settings
fail explicitly before new-run output is created; credentials remain separate.
See the [operator-defaults contract](../README.md#operator-defaults).
Initialization is the explicit startup-write exception to otherwise read-only
commands; it does not create run evidence or make resume depend on current defaults.
Simplifying configuration input does not discard the retained effective configuration,
task checksums, run plan, or immutable resume policy. Reproducibility comes
from preserving the actual experiment, not requiring one particular input
format.

This is a simplification judgment, not evidence of measured performance or
productivity improvement. Historical task payloads and run evidence remain unchanged;
Harbor and analytics manifests are unrelated and remain supported.

#### CLI-version environment variables: a completed correction

A CLI version depends on which CLI is selected. A generic ambient version pin
can carry a Copilot version into a Claude Code or Codex invocation. The
[version-policy change](../.github/tracking/2026-11-16-cli-version-policy-review.md)
therefore retired `WHARF_CLI_VERSION` and `CLI_VERSION`, rejecting them with
migration guidance rather than silently ignoring a mismatched pin.

**Current behavior:** `--cli-version` takes precedence over the selected
provider's `latest`. Neither user config nor environment variables pin it.
Exact effective version identity remains part of the retained experiment.

### Product partnership: a key outcome

Sharing reproducible findings established the relationship with GitHub's
Performance Engineering team. It connects our evaluation work to product
engineering and customer needs, rather than ending at a benchmark report.
The team now wants to jointly engage customers and is willing to present at
our HVE workshops.

The team has already delivered a Frontier Co enablement session on evaluations,
introducing [Vally](https://microsoft.github.io/vally/) for repeatable
evaluations, [TOAST](https://aka.ms/evals/toast) for human side-by-side agent
comparisons, and the
[MSBench DeepSWE report](https://msbenchapp.azurewebsites.net/reports/compete?bin=2026-09-28&benchmark=deepswe1-1&metric=avgRate%2CcostP50).

Independent Muse and Claude Code runs closely reproduced Meta's published
aggregate results, providing a cross-check that strengthened confidence in
our evaluation pipeline. As the [results notes](../deep-swe/README.md#cross-evaluation-corroboration)
explain, this is aggregate corroboration, not paired replication.

The original success criterion, actionable HVE feedback, is being met.
The partnership extends it into customer engagements, ongoing work to include
WharfSWE tests in MSBench, and a scalable feedback path into GitHub Copilot
engineering. These relationship milestones reflect the project lead's update;
delivered enablement, willingness to participate, and ongoing benchmark work
are distinct outcomes.

## Leadership implications

The slide's loop has value beyond an individual agent:

- **Expertise chooses the experiment.** Quota windows, Docker behavior,
  systems capacity, and enterprise language needs define useful targets.
- **Evaluation improves expertise.** HVE, Auto, and model-harness comparisons
  revise assumptions about what actually helps.
- **Skills make the learning reusable.** Requirements, research, review, and
  retained evidence support both delivery and later discovery of its value.
- **Complexity must earn its place.** Preserve negative findings and retire
  low-value controls; a plausible hypothesis does not justify keeping a feature.
- **Reuse has several forms.** A platform feature, an operating policy, an
  improved skill, or an actionable product-team finding can each move the
  system forward.

The recommended practice is to retain the conditions, evidence, decision, and
learning together. Keep demonstrated improvements; revise weak assumptions;
evaluate proposed fixes before claiming their benefit. This turns the slide
from a presentation into a repeatable engineering practice.

## Close the loop

- Complete the Dec DeepSWE evaluations to k=4 and verify the results
  - Add Claude Code Opus 5.5 DeepSWE evaluation to the suite
- Create a 244 core Azure VM and run wharf -n 452 - this will test running a complete
  DeepSWE test at k=4 in one pass. The current max concurrency is 160 on a 64 core VM.
- Rerun the HVE tests on the first HVE release in 2027 to evaluate the updated
  guidance against the baseline.
- Work with the HVE team to incorporate the skills changes we adapted from
  Milena's Ignite slide: **outcome, evidence, hypothesis, evaluation, decision, and
  learning**.

## TLT discussion and ask

1. Help identify customer/partner opportunities for joint engagement with
   GitHub's Performance Engineering team.
2. Is there an opportunity to use Wharf as a working example of the approach
   recommended in Milena's Ignite slide?
3. Is there an opportunity to research quota-aware economics as engineering
   shifts from interactive chat to longer-running agent work?

## Extending this record

For each subsequent improvement, capture:

1. The user outcome and domain constraint.
2. The baseline evidence and targeted change.
3. What remained invariant.
4. The measured outcome, limitations, and regression checks.
5. The decision to retain the improvement and the next evidence needed.

This keeps the document focused on an evidence-backed improvement loop rather
than a feature inventory. The
[research catalog](../.github/tracking/2026-11-25-continuous-improvement-candidates-research.md)
retains ten additional candidates and publication gaps for subsequent updates.
Quota-aware economics is a further research proposal arising from the batching
observations in this document.
