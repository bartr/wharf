# WharfSWE: Copilot versus same-model native CLIs

Research snapshot: 2026-12-02. Sources are retained WharfSWE jobs and their
portable trial exports, not the potentially lagging README table.

## Summary

For the latest completed native CLI version of each model, paired with the
closest-dated same-model Copilot run:

- **Copilot improves quality most clearly on GPT-6 Luna:** 51/56 versus
  Codex's 38/56, a 23.21 percentage-point PASS@1 advantage, with 3 rather
  than 18 P2P-error trials. It costs approximately 3.16 times the estimated
  Codex API-equivalent cost and takes 2.47 times as long.
- **Copilot also leads on GPT-6 Astra:** 55/56 versus 52/56, with zero
  rather than two P2P-error trials. Cost is 33.6% higher and mean agent
  time is 13.6% longer.
- **GPT-6.1 Sol is close:** Copilot passes 55/56 versus 54/56, with zero
  rather than one P2P-error trial. Cost is 29.4% higher and mean agent time
  is 74.1% longer. Earlier versions include a 55/56 tie.
- **Claude Opus 5.5 ties on passes:** both pass 50/56. Copilot has one
  fewer P2P-error trial, but costs 15.9% more and takes approximately
  twice as long. This pair is separated by 5.25 days, so it is the weakest
  temporal match.

The observed tradeoff is **usually higher quality with Copilot, not lower
cost or latency**. Across all 13 nearest-date pairings, Copilot wins on
passes in 10, ties in two, and loses in one. These are descriptive
comparisons, not 13 independent experiments: several native versions reuse
the same closest Copilot run.

## Matching and evaluation contract

1. Include completed, exported native Claude/Codex arms. The in-progress
   Codex Luna 0.173.0 arm is excluded from this snapshot, not scored as a
   completed benchmark.
2. Match each native arm independently to the same-model Copilot arm with
   the smallest absolute difference in **first retained run timestamp**,
   from `all-1/run.jsonl:1`. Use UTC throughout. Do not select by pass rate,
   cost, CLI version number, filesystem modification time, or last resume.
3. Treat `claude-opus-5.5` and `claude-opus-5-5` as the two harnesses'
   names for Opus 5.5. This is a model-family match, not proof of an
   identical provider snapshot.
4. Every selected arm has 56 logical trials, 14 identical task/checksum
   pairs, four attempts per task, and configured `default` effort.
   Matched runs also agree on N/P: 56/12 for the older comparisons and
   56/16 for the newer comparisons.
5. PASS@1 is positive-reward trials divided by all 56 logical trials.
   No failed or exception-labeled trial is dropped. A P2P error means a
   trial with `p2p_passed < p2p_total`, not the number of failed tests.
   Score is `passes / 56 - p2p_errors * 0.0025`.
6. Cost per trial uses all 56 trials here because every selected Copilot
   and Claude trial has retained cost evidence, and every selected Codex
   trial has complete token evidence for the separate estimate.
   Agent time is mean actual agent-command duration, summed over retained
   retries; it excludes preparation, copying and verification.

This follows the [analytics contract](../../docs/ANALYTICS.md). No exports,
manifests, raw jobs, or canonical billed-cost fields were changed.

## Latest native versions: quality

Values separated by `/` below are **Copilot / native**, except the explicit
passes column, which shows both fractions.

| Model | Copilot CLI | Native CLI | Passes: Copilot vs native | PASS@1 | P2P errors | Score |
|---|---|---|---|---|---|---|
| Opus 5.5 | 1.0.116 | Claude 2.1.333 | 50/56 vs 50/56 | 89.29% / 89.29% | 2 / 3 | 88.79% / 88.54% |
| GPT-6.1 Sol | 1.0.115 | Codex 0.172.0 | 55/56 vs 54/56 | 98.21% / 96.43% | 0 / 1 | 98.21% / 96.18% |
| GPT-6 Astra | 1.0.116 | Codex 0.172.0 | 55/56 vs 52/56 | 98.21% / 92.86% | 0 / 2 | 98.21% / 92.36% |
| GPT-6 Luna | 1.0.115 | Codex 0.172.0 | 51/56 vs 38/56 | 91.07% / 67.86% | 3 / 18 | 90.32% / 63.36% |

### Cost and time for those pairs

Codex dollar values are **Standard API-equivalent estimates**, not observed
subscription charges. Copilot and Claude use retained provider cost evidence.

| Model | Copilot cost/trial | Native cost/trial | Copilot cost premium | Copilot mean agent time | Native mean agent time |
|---|---:|---:|---:|---:|---:|
| Opus 5.5 | $0.5240 | $0.4521 | 15.9% | 209.4 s | 103.4 s |
| GPT-6.1 Sol | $0.1958 | $0.1513 estimated | 29.4% | 313.6 s | 180.1 s |
| GPT-6 Astra | $1.1409 | $0.8537 estimated | 33.6% | 295.6 s | 260.3 s |
| GPT-6 Luna | $0.0148 | $0.0047 estimated | 216.5% | 209.2 s | 84.7 s |

### Exact temporal matches

All dates are 2026 UTC. Gaps use unrounded timestamps.

| Model | Copilot run starts | Native run starts | Absolute gap |
|---|---|---|---:|
| Opus 5.5 | Nov 25 21:54 | Dec 1 03:55 | 126.02 h |
| GPT-6.1 Sol | Nov 24 17:17 | Nov 24 23:27 | 6.17 h |
| GPT-6 Astra | Nov 25 21:45 | Nov 25 22:06 | 0.35 h |
| GPT-6 Luna | Nov 24 17:10 | Nov 24 23:23 | 6.21 h |

## All nearest-date version comparisons

Each passes entry has denominator 56. Cost and mean agent seconds are
**Copilot / native**. All Codex costs in this table are estimates.
The Opus and GPT names refer to the same models as above.

| Model | Native version | Copilot version | Start gap | Passes C / N | P2P errors C / N | Cost/trial C / N | Agent seconds C / N |
|---|---|---|---:|---:|---:|---:|---:|
| Opus 5.5 | Claude 2.1.326 | 1.0.113 | 0.19 h | 51 / 55 | 2 / 0 | $0.4935 / $0.3582 | 206.6 / 124.6 |
| Opus 5.5 | Claude 2.1.332 | 1.0.116 | 0.40 h | 50 / 48 | 2 / 4 | $0.5240 / $0.4645 | 209.4 / 120.0 |
| Opus 5.5 | Claude 2.1.333 | 1.0.116 | 126.02 h | 50 / 50 | 2 / 3 | $0.5240 / $0.4521 | 209.4 / 103.4 |
| GPT-6 Astra | Codex 0.169.0 | 1.0.113 | 26.12 h | 56 / 55 | 0 / 0 | $1.1352 / $0.7185 | 296.5 / 160.0 |
| GPT-6 Astra | Codex 0.172.0 | 1.0.116 | 0.35 h | 55 / 52 | 0 / 2 | $1.1409 / $0.8537 | 295.6 / 260.3 |
| GPT-6 Luna | Codex 0.169.0 | 1.0.113 | 4.87 h | 53 / 40 | 1 / 11 | $0.0157 / $0.0051 | 274.6 / 95.8 |
| GPT-6 Luna | Codex 0.170.0 | 1.0.115 | 5.85 h | 51 / 38 | 3 / 12 | $0.0148 / $0.0055 | 209.2 / 96.3 |
| GPT-6 Luna | Codex 0.171.0 | 1.0.115 | 6.04 h | 51 / 34 | 3 / 16 | $0.0148 / $0.0048 | 209.2 / 83.7 |
| GPT-6 Luna | Codex 0.172.0 | 1.0.115 | 6.21 h | 51 / 38 | 3 / 18 | $0.0148 / $0.0047 | 209.2 / 84.7 |
| GPT-6.1 Sol | Codex 0.169.0 | 1.0.113 | 3.00 h | 56 / 54 | 0 / 1 | $0.2082 / $0.1454 | 330.5 / 165.5 |
| GPT-6.1 Sol | Codex 0.170.0 | 1.0.115 | 5.82 h | 55 / 53 | 0 / 0 | $0.1958 / $0.1689 | 313.6 / 186.1 |
| GPT-6.1 Sol | Codex 0.171.0 | 1.0.115 | 6.00 h | 55 / 55 | 0 / 0 | $0.1958 / $0.1656 | 313.6 / 186.1 |
| GPT-6.1 Sol | Codex 0.172.0 | 1.0.115 | 6.17 h | 55 / 54 | 0 / 1 | $0.1958 / $0.1513 | 313.6 / 180.1 |

The pattern is not a monotonic CLI-version improvement:

- Claude moves from 55 to 48 to 50 passes; Copilot loses the earliest pair,
  wins the next, then ties the latest.
- Codex Sol stays within 53-55 passes, close to Copilot's 55-56.
- Codex Astra falls from 55 to 52 passes; Copilot moves from 56 to 55.
- Codex Luna stays at 34-40 passes, versus 51-53 in the paired Copilot arms.
  Its native runs are substantially cheaper and shorter, but break more
  pre-existing behavior.

## Codex token pricing

[OpenAI Standard pricing](https://developers.openai.com/api/docs/pricing.md),
checked 2026-12-02, agrees with the rates in the
[existing estimator](../../scripts/estimate-wharf-swe-codex-costs.py).
Prices below are USD per million tokens, short context:

| Model | Uncached input | Cached input | Output |
|---|---:|---:|---:|
| GPT-6 Astra | $10.00 | $1.00 | $50.00 |
| GPT-6.1 Sol | $2.00 | $0.10 | $10.00 |
| GPT-6 Luna | $0.10 | $0.01 | $0.50 |

```text
estimated USD =
  ((input - cached_input) * input_rate
   + cached_input * cached_rate
   + output * output_rate) / 1,000,000
```

Cached tokens are a subset of input, not additional input. Sum retained
agent executions, including infrastructure and whole-trial retries, before
reporting per-logical-trial cost. Retained Codex output usage is used as
reported; the separate reasoning counter is not charged a second time.
All selected Codex executions report zero cache-write tokens.

For example, the latest Luna arm retains 9,657,845 input tokens, of which
8,861,824 are cached, and 187,280 output tokens. That is $0.26186034 for
56 trials, or $0.00467608 per trial, under this pricing scenario.

These are API-equivalent estimates under the existing assumption of no
request exceeding 272,000 input tokens. Aggregate trial usage does not
prove that per-request condition. Long-context pricing would raise estimates.
No subscription allocation, volume discount, Batch/Flex discount, tool
charge, or tax is included. Canonical Codex `cost_usd` remains null.
Copilot credits convert to USD at $0.01 per credit; Claude uses retained
`usage.costUsd`. These are different charging systems, not invoice-matched
cost measurements.

## Validation and limitations

- Reconciled all 1,176 rows across the 21 distinct selected arms against
  retained verifier reward/F2P/P2P counts and summed agent-command durations.
- Reconciled all 560 selected Codex rows against retained input, cached-input
  and output usage; independently recomputed costs with decimal arithmetic.
  All match existing separate estimates. Token-estimate coverage is 560/560.
- Reconciled all 616 selected Copilot/Claude rows against retained credits
  or USD usage. Retained-cost coverage is 616/616.
- Checked unique logical-trial identities, 14-task/K=4 coverage and identical
  task checksums within every comparison. Retries never become extra trials.
- Used raw run timestamps, not batch timestamps: some batch records begin
  after earlier retained execution. Opus 2.1.326 and Sol 0.169.0 span
  Nov 17-18; Opus 2.1.332 spans Nov 25-26; Opus 2.1.333 spans Dec 1-2.
  First-start matching is reproducible but does not make resumed runs
  simultaneous.
- Historical exports sometimes retain `AgentExecution` exception labels
  on subsequently passing trials: 44 in Claude 2.1.326, four in Codex
  Astra 0.169.0, and five in Codex Luna 0.169.0. Their retained rewards,
  costs and timing remain included; an exception label is not an extra
  exclusion or an automatic replacement for verifier reward.
- `default` effort is a configured label, not evidence that the harnesses
  spend equal reasoning effort. Tooling, prompts, subagent availability,
  provider routing and run timing can differ. This compares complete
  model/harness configurations, not the isolated model.
- Only 14 tasks are represented, with repeated attempts. One pass changes
  the arm's PASS@1 by 1.79 percentage points. The small Sol/Astra differences
  are descriptive, not a significance or causal claim. Do not pool reused
  Copilot controls into a synthetic independent aggregate.

### Primary evidence

For each linked arm, dates come from `all-1/run.jsonl:1`, policy from
`all-1/run-plan.json`, outcomes from each trial's `verifier/reward.json`,
and token/cost/timing evidence from `agent/result.json` plus retained retries.
Portable rows live in [WharfSWE data](../../wharf-swe/data/).

| Model | Latest native evidence | Matched Copilot evidence |
|---|---|---|
| Opus 5.5 | [Claude 2.1.333](../../wharf-swe/jobs/claude-claude-opus-5-5-default-2.1.333/all-1/) | [Copilot 1.0.116](../../wharf-swe/jobs/copilot-claude-opus-5.5-default-1.0.116/all-1/) |
| GPT-6.1 Sol | [Codex 0.172.0](../../wharf-swe/jobs/codex-gpt-6.1-sol-default-0.172.0/all-1/) | [Copilot 1.0.115](../../wharf-swe/jobs/copilot-gpt-6.1-sol-default-1.0.115/all-1/) |
| GPT-6 Astra | [Codex 0.172.0](../../wharf-swe/jobs/codex-gpt-6-astra-default-0.172.0/all-1/) | [Copilot 1.0.116](../../wharf-swe/jobs/copilot-gpt-6-astra-default-1.0.116/all-1/) |
| GPT-6 Luna | [Codex 0.172.0](../../wharf-swe/jobs/codex-gpt-6-luna-default-0.172.0/all-1/) | [Copilot 1.0.115](../../wharf-swe/jobs/copilot-gpt-6-luna-default-1.0.115/all-1/) |

Recommendation: present this as a quality/cost/time tradeoff, retain all
version pairs, and update the incomplete Luna arm only after completion.
Do not substitute latest-numbered Copilot versions for the date-matched
controls or reinterpret token estimates as billed native costs.
