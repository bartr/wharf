# Kubernetes smoke implementation review

## Disposition

**Keep the bounded experimental implementation.** Fresh-context read-only
Review found no significant correctness or regression issues. Implementation
and focused qualification are complete; no release, commit, push, or
comparative benchmark decision is implied.

Reviewed against the approved
[plan](2026-11-29-kubernetes-smoke-implementation-plan.md),
[resolved research gates](2026-11-29-kubernetes-smoke-gate-resolution-research.md)
and [implementation evidence](2026-11-29-kubernetes-smoke-implementation-changes.md).
Cluster recreation and its scoped ownership/PID/non-overwrite checks are
recorded separately in
[cluster changes](2026-11-29-kubernetes-smoke-cluster-changes.md).

## Review execution and observed outcomes

- A fresh read-only code-review context examined the new Kubernetes runtime,
  preparation seam, changed integration boundaries and affected tests. It
  reported no significant issues and identified no defect follow-up. It did
  not modify code or duplicate the parent's validation.
- Parent independently reproduced **169/169 affected tests**, with zero
  failures or skips, using the existing VSTest/xUnit runner. The foreground
  job ran in the named `wharf-kube-review` tmux session.
- Parent reproduced the Release build and formatting verification. Build
  succeeded; formatting returned exit zero. tmux 3.4 did not expose the
  requested pane exit-status field, so formatting was additionally checked
  with an explicit command exit status rather than assuming blank meant
  success.
- Independently inspected retained qualification counters: **8/8 Kubernetes
  live tests** and **1/1 Docker live test** passed. These expensive live
  checks were not gratuitously rerun during Review. Together with the affected
  checks, implementation qualification covers 178 selected checks, not the
  entire repository suite.
- Independently inspected the integrated uncredentialed smoke's retained
  `result.json`: `status=passed`, no agent/verifier error, no trial/verifier
  retry, and cost null. The implementation changes artifact records reward 1,
  F2P/P2P 1/1, exact committed and untracked binary retention, and final
  policy acceptance. The internal command substitution exercised the real
  CLI/run/backend preparation and verification pipeline, not a public fake
  agent option or a paid-provider trial.
- Final read-only cluster inspection found one Ready Linux amd64 node,
  kubelet `podPidsLimit=1024`, and only the four standard namespaces. No
  owned smoke/watch namespaces remained.
- README's obsolete node-probe description was replaced with the actual
  .NET-only opt-in command, prerequisites, experimental isolation boundary,
  evidence/recovery semantics and unsupported continuation behavior.
- The completed Review tmux helper and its temporary script were removed.
  Three synthetic quota records created at the reproduced test invocation's
  timestamp were removed from tracking. Retained validation, prior failures,
  trial evidence and pane records were preserved.

Evidence:

- [Review affected TRX](../../.validation/test-results/kubernetes-review-affected.trx)
- [Review pane record](../../.validation/tmux-evidence/wharf-kube-review.txt)
- [Qualified affected TRX](../../.validation/test-results/kubernetes-final-7-affected.trx)
- [Kubernetes live TRX](../../.validation/test-results/kubernetes-final-7-live.trx)
- [Docker live TRX](../../.validation/test-results/kubernetes-final-7-docker.trx)
- [Integrated retained trial](../../.validation/kubernetes-live-20261130035051/copilot-deterministic-uncredentialed-default-1.0.117/smoke-1/smoke-dotnet__0be3b693/result.json)

Reproduced commands:

```bash
export TMPDIR=/home/bartr/wharf/.validation
dotnet test tests/wharf.Tests/wharf.Tests.csproj --no-restore \
  --filter '(FullyQualifiedName~KubernetesSmokeTests|FullyQualifiedName~SmokeServiceTests|FullyQualifiedName~RunServiceTests|FullyQualifiedName~RunServiceRetryTests|FullyQualifiedName~AgentExecutionTests|FullyQualifiedName~VerifierExecutionTests|FullyQualifiedName~RetainedRunResumePlannerTests|FullyQualifiedName~BatchRunTests)&Category!=KubernetesLive&Category!=DockerLive' \
  --logger 'trx;LogFileName=kubernetes-review-affected.trx' \
  --results-directory .validation/test-results
dotnet build wharf.slnx -c Release --no-restore
dotnet format wharf.slnx --verify-no-changes --no-restore
```

## Evaluation and remaining evidence

The baseline was a node-listing probe. The implementation now exercises a
real retained .NET smoke trial through an opt-in Kubernetes backend, while
focused regression and live Docker evidence preserve ordinary Docker smoke.
This supports the approved functional outcome, not an unmeasured performance
or model-effectiveness improvement.

NetworkPolicy remains additive and CNI-dependent, permits node traffic, and
assumes trusted cluster administration with no out-of-band enforcement changes.
No transaction couples proof, hidden transfer and publication. Review accepts
these disclosed experimental constraints; it does not equate them with
Docker `--network none`.

**Deferred evidence, owned by Research if broader support is proposed:**
paid-provider effectiveness, actual destructive node/controller loss,
multi-node execution, strict offline isolation, and cold/warm preparation
comparisons. Transport faults are not destructive-loss measurements. Cluster
recreation reset the node-local image cache; there is no cache-equivalence
claim. Kubernetes resume/batch continuation remains intentionally unsupported.

Domain understanding changed: transport success alone cannot prove evidence
retention, local kubectl termination cannot prove remote process termination,
and a stored passing result cannot by itself release a new preparation lease.
Validated archive content, remote supervision, final policy proof and trusted
publication callbacks are explicit acceptance boundaries.
