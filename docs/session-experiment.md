# Walkthrough experiment record

This is a sanitized snapshot of one walkthrough, not a live view of its
Azure resources. Results were last observed on November 30, 2026. Other runs,
models, evaluator versions, and Azure environments can produce different results.

Environment files, connection strings, resource and job identifiers, raw
traces, review decisions, training data, and the conversation transcript are
not included. Those files remain private under `.azure/`; this record alone
cannot restore the original cloud environment or resume its jobs.

## Setup and evaluation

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

## Optimizer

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

## Fine-tuning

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

### Observed REST workaround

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
