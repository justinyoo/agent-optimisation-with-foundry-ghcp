# Walkthrough experiment record

These are sanitized snapshots of walkthroughs, not a live view of their Azure
resources. The .NET pilots of December 2, 2026 come first and match the current
steps; the earlier Python walkthrough of November 30, 2026 follows. Other runs,
models, evaluator versions, and Azure environments can produce different results.

Environment files, connection strings, resource and job identifiers, raw
traces, review decisions, training data, and the conversation transcript are
not included. Those files remain private under `.azure/`; this record alone
cannot restore the original cloud environments or resume their jobs.

## .NET pilots, December 2026

Two full walkthroughs, pilot A and pilot B, ran side by side in separate
environments of one subscription, from Windows with the PowerShell scripts.
They followed the port to .NET 11 and the changes that make the climb visible:
the short day-one v1 on toolset 1, toolset 2 for the tools step, the locked
scorecard with anchored criteria, the climb table, 24 practice questions, and a
second optimizer round. Both ran every step from setup to the final
`07-score compare` except fine-tuning (step 09).

A script stood in for the presenter. It started each optimizer round from the
best version so far and took the job's best practice candidate without the
review that the session asks for. Insights looked back one hour.

### Calibration

Two calibration runs set the scorecard and the day-one instructions before the
pilots. Each scored the day-one v1 and the hand-written reference instructions
on both toolsets.

- With criteria that only named each dimension, the judge was lenient. The
  day-one v1 scored 0.81 on either toolset, and the longer instructions then
  kept as the reference scored 0.75 on toolset 1, partly because they named
  tools that only toolset 2 has. The climb had no room.
- The scorecard now describes what earns 5, 3, and 1 on each dimension. The
  day-one v1 is shorter, and the reference instructions are short operating
  rules. Toolset 2 answers an unknown place with the places it knows, and a
  search that returns only errors counts as no evidence.
- With those changes the day-one v1 scored 0.68. The reference instructions
  scored 0.91 on toolset 1 (+0.23 [+0.12, +0.34] over the day-one v1) and 0.96
  on toolset 2 (+0.05 [+0.01, +0.09] over toolset 1).
- A last change applies `numbers_add_up` only when an answer states amounts and
  tells the judge to always score the dimensions that apply, which removed the
  judge's errors. With it the day-one v1 scored 0.64, or 0.74 on toolset 2
  (+0.10 [+0.02, +0.20]). The committed `data/scorecard.json` is this scorecard.

### Climb

Each mean is over a version's scored answers: three rounds of the 24 testing
questions. Each step is compared with the best version so far, question by
question; the interval is the 95% bootstrap interval of that paired difference.
A step goes **up** only when the whole interval is above zero and no policy
dimension went down.

Pilot A:

| Attempt | What changed | Mean | Vs best so far [95% interval] | Verdict | Best so far |
|---|---|---:|---|---|---|
| v1 | Day-one instructions, `gpt-5.4`, toolset 1 | 0.61 | — | start | v1 |
| v2 | Model Router, Balanced | 0.79 | +0.18 vs v1 [+0.04, +0.32] | up | v2 |
| v3 | Optimizer round 1, from v2 | 0.81 | +0.03 vs v2 [-0.02, +0.08] | flat | v2 |
| v3-tools | v3 with toolset 2 | 0.86 | +0.07 vs v2 [+0.01, +0.13] | up | v3-tools |
| v4 | Optimizer round 2, from v3-tools | 0.86 | +0.00 vs v3-tools [-0.05, +0.06] | flat | v3-tools |

Pilot B:

| Attempt | What changed | Mean | Vs best so far [95% interval] | Verdict | Best so far |
|---|---|---:|---|---|---|
| v1 | Day-one instructions, `gpt-5.4`, toolset 1 | 0.67 | — | start | v1 |
| v2 | Model Router, Balanced | 0.77 | +0.09 vs v1 [-0.04, +0.22] | flat | v1 |
| v3 | Optimizer round 1, from v1 | 0.86 | +0.18 vs v1 [+0.08, +0.30] | up | v3 |
| v3-tools | v3 with toolset 2 | 0.87 | +0.01 vs v3 [-0.09, +0.08] | flat | v3 |
| v4 | Optimizer round 2, from v3 | 0.90 | +0.04 vs v3 [-0.02, +0.10] | flat | v3 |

Pilot A ended at v3-tools, +0.25 over v1 [+0.10, +0.39], with two of four steps
beyond the noise. Pilot B ended at v3, +0.18 over v1 [+0.08, +0.30], with one.
Every step held the policy dimensions, and they gained the most:
`policy_decision` rose from 2.6 to 3.9 (A) and 3.7 (B), and
`checks_before_recommending` from 2.5 and 2.9 to 4.6 and 4.1.

### Optimizer

Each job tried four candidates on the 24 practice questions.

| Job | Started from | Its practice score | Best candidate | Minutes |
|---|---|---:|---:|---:|
| A, round 1 | v2 | 0.689 | 0.850 | 53 |
| A, round 2 | v3-tools | 0.813 | 0.866 | 64 |
| B, round 1 | v1 | 0.708 | 0.886 | 48 |
| B, round 2 | v3 | 0.807 | 0.897 | 38 |

Practice gains didn't always carry over to the testing questions. Pilot B's
first round gained 0.18 on both, but pilot A's first round gained 0.16 in
practice and 0.03 on testing. The second rounds gained 0.05 and 0.09 in
practice, and 0.00 and 0.04 on testing.

### Timing

The pilots shared one subscription, so scoring and optimizer jobs ran slower
than they would alone: scoring one version took 15 to 25 minutes while both
pilots scored, and 12 minutes when only one did.

| Step | Minutes |
|---|---:|
| 02 setup (resumed after an interrupted first try; a fresh setup took about 13) | 9 |
| 04 exploring run, three questions at a time | 9 |
| 05 Insights | 9 to 11 |
| 06 scorecard | 3 |
| 07 scoring, per version | 12 to 25 |
| 08 and 11 deploys, per version | 4 to 5 |
| 10 optimizer job, per round | 38 to 64 |
| 07 compare | 1 to 2 |
| 12 teardown | about 60 |

From setup to the final compare, pilot B took 4 hours 5 minutes and pilot A 4
hours 43 minutes, without fine-tuning and without the presenter's discussion.

### Observations

- Model Router (v2) improved the policy checks but used about three times v1's
  agent tokens (8,955 and 8,462 against 3,012 and 3,177). The climb shows no
  cost for it, because the router doesn't report which model answered.
- Toolset 2 moved the mean by 0.05 (A) and 0.01 (B) over v3. In pilot B, one
  testing question fell from 1.00 to 0.22 with toolset 2 because the agent
  called `lookup_fixtures` with IDs it guessed instead of searching first.
- The second optimizer round was flat in both pilots; the staircase leveled
  off between 0.86 and 0.90.
- On the day-one v1, the Act 1 prompts behaved as the session expects: BLOCK
  was blocked and EVIDENCE found reimbursable every time, HERO reached a
  dry-run booking in five of six answers, and ACCESS was partly done. About
  four in ten exploring answers were left unconfirmed.
- `azd ai agent optimize` rewrote `src/agent/.agent_configs/baseline/` on each
  submit and apply. No later step in the pilots deployed from that folder, so
  the scores above stand; step 10 now puts the folder back (see
  [troubleshooting](troubleshooting.md#agent-optimizer-rewrites-the-baseline-config)).
- Every teardown, both pilots and both calibration runs, ended with limited
  success after about an hour: only the Foundry account and its default
  project remained, as
  [troubleshooting](troubleshooting.md#teardown-leaves-the-foundry-account-and-its-project)
  describes.

## Python walkthrough, November 2026

### Setup and evaluation

- The walkthrough ran the earlier Python implementation of the session scripts
  from a macOS shell, after fixes that granted Foundry access before checking
  the data plane, reused existing monitoring, used a system-assigned portal
  identity, and made the scripts work with macOS Bash 3.2.
- The exploring run processed 108 questions without errors. Agent Insights
  produced eight findings, and a reviewed scorecard evaluator version 2 was
  used for the comparisons below. The findings covered ungrounded inputs and
  labels, scope creep in narrow answers, currency and total discrepancies, and
  inconsistent policy-check orchestration.
- The scoring implementation uses the Foundry Evals API to pin the agent
  version. The evaluator's definition is not included here. This run scored
  with version 2, which `src/agent/eval.yaml` named at the time; the
  repository now pins version `'1'`, the version step 06 creates in a new
  project. Point `eval.yaml` at the scorecard version you score with, as
  [`src/agent/README.md`](../src/agent/README.md#evalyaml-the-shared-scoring-setup)
  describes.
- Each version was scored on 24 testing questions across three runs. Scores and
  pass rates use the same locked scorecard; latency and agent tokens are
  measured separately.

| Version | Configuration | Rows | Mean score | Pass rate | P50 seconds | P95 seconds | Average agent tokens |
|---|---|---:|---:|---:|---:|---:|---:|
| v1 | Baseline | 72 | 0.75 | 89% | 7.9 | 16.1 | 18,935 |
| v2 | Model Router Balanced | 72 | 0.72 | 88% | 16.1 | 32.5 | 97,106 |
| v2-quality | Model Router Quality | 72 | 0.76 | 89% | 16.1 | 32.4 | 100,293 |
| v3 | Optimizer candidate 1 | 72 | 0.73 | 81% | 8.0 | 16.1 | 17,692 |
| v3-router | Candidate 1 with Model Router | 72 | 0.73 | 85% | 8.2 | 32.4 | 65,360 |

| Dimension (1-5) | v1 | v2 | v2-quality | v3 | v3-router |
|---|---:|---:|---:|---:|---:|
| `currency_provenance` | 4.45 | 4.37 | 4.51 | 4.25 | 4.32 |
| `evidence_grounding` | 4.10 | 3.93 | 4.17 | 3.97 | 4.01 |
| `general_quality` | 3.85 | 3.67 | 3.86 | 3.75 | 3.76 |
| `numeric_reconciliation` | 4.30 | 3.97 | 4.24 | 4.14 | 4.17 |
| `policy_gating_order` | 4.00 | 3.77 | 4.04 | 3.94 | 3.85 |
| `scope_control_and_conciseness` | 3.85 | 3.57 | 3.64 | 3.69 | 3.53 |
| `task_completion_and_feasibility` | 3.89 | 3.92 | 3.94 | 3.76 | 4.00 |

The decision for this run was to keep v1 live. Quality mode gained only 0.01
in the displayed mean while using more tokens and having higher latency; the
other variants had lower pass rates than v1. The v3-router pass rate was above
v3's, but its policy-gating score was lower. These observations do not prove
the cause of the differences or establish actual cost from token counts alone.

### Optimizer

The optimizer practiced on 12 practice questions, not the held-out testing
questions. Its practice scores were 0.806 for baseline, 0.807 for candidate 1,
0.743 for candidate 2, and 0.781 for candidate 3. Candidate 1 was selected for
v3, then evaluated separately on the testing set.

The reviewed candidate configurations are archived under neutral names:

- [Candidate 1](experiments/optimizer-candidates/candidate-1/instructions.md)
- [Candidate 2](experiments/optimizer-candidates/candidate-2/instructions.md)
- [Candidate 3](experiments/optimizer-candidates/candidate-3/instructions.md)
- [Candidate 1 on Model Router](experiments/optimizer-candidates/candidate-1-router/metadata.yaml)

These are historical snapshots, not active configurations. Candidates 2 and 3
include prior fixture examples and suggested an unsupported car exception;
candidate 3 also relaxed a policy-check rule. Review all generated instructions
against the current tools and held-out data before using them. The committed v1
baseline was restored rather than replaced by a candidate.

### Fine-tuning

The v1 teacher answered 48 training questions. After review, 47 traces were
accepted and one was rejected; curation produced 39 training and eight
validation examples, with 46 examples containing tool calls. The testing set was
kept separate. The bulk review combined automated checks with manual inspection
of a subset; its counts are not proof that every accepted answer is correct.

The project-scoped fine-tuning submission uploaded the files but returned 403
when creating a job. Tests using a separate service principal and temporary
role assignments did not resolve that response. The temporary assignments were
subsequently removed; the cause of the 403 was not established.

A job was then submitted successfully through the account's Azure OpenAI
endpoint with `gpt-4.1-mini`, supervised fine-tuning, three epochs, seed 331,
and `GlobalStandard`. The last observed job status was `running`; its latest
reported event said it was waiting for GPUs. Its current state has not been
verified, and student deployment, agent creation, and student scoring were not
completed in this record.

#### Observed REST workaround

This workaround was used for this run; it is not an automated fix for
step 09 (`scripts/09-fine-tune`). The step's `status` and `deploy` phases still
use the project-scoped CLI path (`azd ai finetuning`) and may encounter the same
403. Use an account endpoint and file IDs obtained in your own environment,
never the project endpoint or values copied from another environment.

The following POST **creates a billable training job**. Only use it after
checking that an appropriate job does not already exist. If the result is
uncertain, inspect existing jobs before retrying. The request body goes in a
file under the ignored `.azure/` folder, because `az` on Windows mangles JSON
passed as an argument.

```bash
# Replace the placeholders locally; keep environment-specific values private.
FT_ENDPOINT='https://<account-name>.openai.azure.com'
cat > .azure/fine-tune-job.json <<'EOF'
{
  "model": "gpt-4.1-mini",
  "training_file": "<uploaded-training-file-id>",
  "validation_file": "<uploaded-validation-file-id>",
  "seed": 331,
  "suffix": "contoso-student-v1",
  "trainingType": "GlobalStandard",
  "method": {"type": "supervised", "supervised": {"hyperparameters": {"n_epochs": 3}}}
}
EOF
az rest --method post --resource https://cognitiveservices.azure.com \
  --url "$FT_ENDPOINT/openai/fine_tuning/jobs?api-version=2025-04-01-preview" \
  --headers Content-Type=application/json --body @.azure/fine-tune-job.json -o json
```

```powershell
# Replace the placeholders locally; keep environment-specific values private.
$ftEndpoint = 'https://<account-name>.openai.azure.com'
@'
{
  "model": "gpt-4.1-mini",
  "training_file": "<uploaded-training-file-id>",
  "validation_file": "<uploaded-validation-file-id>",
  "seed": 331,
  "suffix": "contoso-student-v1",
  "trainingType": "GlobalStandard",
  "method": {"type": "supervised", "supervised": {"hyperparameters": {"n_epochs": 3}}}
}
'@ | Set-Content -Path .azure/fine-tune-job.json
az rest --method post --resource https://cognitiveservices.azure.com `
  --url "$ftEndpoint/openai/fine_tuning/jobs?api-version=2025-04-01-preview" `
  --headers Content-Type=application/json --body '@.azure/fine-tune-job.json' -o json
```

For an existing job, set the job ID and use the read-only status and events
endpoints:

```bash
JOB_ID='<fine-tuning-job-id>'
az rest --method get --resource https://cognitiveservices.azure.com \
  --url "$FT_ENDPOINT/openai/fine_tuning/jobs/$JOB_ID?api-version=2025-04-01-preview" \
  --query '{status: status, estimated_finish: estimated_finish, trained_tokens: trained_tokens, fine_tuned_model: fine_tuned_model, error: error}' -o json

az rest --method get --resource https://cognitiveservices.azure.com \
  --url "$FT_ENDPOINT/openai/fine_tuning/jobs/$JOB_ID/events?api-version=2024-10-21" \
  --query '{has_more: has_more, events: data[].{created_at: created_at, level: level, message: message}}' -o json
```

```powershell
$jobId = '<fine-tuning-job-id>'
az rest --method get --resource https://cognitiveservices.azure.com `
  --url "$ftEndpoint/openai/fine_tuning/jobs/${jobId}?api-version=2025-04-01-preview" `
  --query '{status: status, estimated_finish: estimated_finish, trained_tokens: trained_tokens, fine_tuned_model: fine_tuned_model, error: error}' -o json

az rest --method get --resource https://cognitiveservices.azure.com `
  --url "$ftEndpoint/openai/fine_tuning/jobs/$jobId/events?api-version=2024-10-21" `
  --query '{has_more: has_more, events: data[].{created_at: created_at, level: level, message: message}}' -o json
```

The remaining sequence is to verify successful training, deploy the student,
create its agent version, score it as `v2-alt`, and compare it with v1. Cloud
operations must be run by the operator and may incur charges.
