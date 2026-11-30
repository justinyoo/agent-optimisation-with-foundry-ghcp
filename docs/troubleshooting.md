# Troubleshooting

Record reproducible failures and verified fixes here as the session evolves. Include the symptom, root cause, validation evidence, and automation that prevents recurrence. Do not record credentials, connection strings, access tokens, or sensitive trace content.

<br/>

## Agent Insights scan cannot start

### Symptom

Microsoft Foundry reports:

> Couldn't start insights run. A required Agent Insights dependency is unavailable.

The message is generic. A healthy agent, an Application Insights connection, and ingested traces are necessary but not sufficient for a Hosted Agent scan.

### Current official prerequisites

The deployment follows [Use Insights in Foundry (preview)](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights#prerequisites) and the [Microsoft Foundry RBAC guidance](https://learn.microsoft.com/azure/foundry/concepts/rbac-foundry?tabs=owner%2Cfoundry#built-in-roles).

| Principal or dependency | Required configuration | Repository automation |
|---|---|---|
| Interactive presenter using a Hosted Agent | **Foundry Project Manager** on the parent Foundry account | `infra/modules/platform-roles.bicep` |
| Interactive presenter | **Monitoring Reader** on the connected Application Insights resource | `infra/modules/platform-roles.bicep` |
| Foundry project managed identity | **Foundry User** on the parent Foundry account | `infra/modules/platform-roles.bicep` |
| Foundry project managed identity | **Monitoring Reader** on the connected Application Insights resource | `infra/modules/platform-roles.bicep` |
| Judge model | GPT-5 or newer deployment that the Insights backend supports | `infra/main.parameters.json` deploys `insights-judge` (`gpt-5.6-sol`, GlobalStandard capacity 500) during `scripts/02-setup.sh`; `scripts/05-insights.sh` selects it |
| Telemetry | Recent representative traces for the exact agent | `scripts/04-run-questions.sh` (exploring set, 3 repeats) |
| Project connection | Shared `ApplicationInsights` connection targeting the session component | `infra/modules/monitoring.bicep` (ejected) |

The presenter might also inherit **Foundry User** from a broader scope. That does not replace the documented **Foundry Project Manager** requirement for Hosted Agent Insights.

If `AppGenAIContent` is configured as a protected table, every identity that reads protected content also needs **Privileged Monitoring Data Reader**. Do not assign that privileged role by default. First verify that table protection is enabled, then scope the role to Application Insights for resource-scoped queries or to the Log Analytics workspace for workspace-scoped queries. In the validated test environment, the `protectGenAISensitiveData` feature is not registered, so the privileged role is not required.

### Recovery procedure

1. Reapply the idempotent role assignments:

   ```bash
   azd provision
   ```

2. Validate the deployment and telemetry:

   ```bash
   bash scripts/03-check.sh
   ```

3. Generate fresh traces with `bash scripts/04-run-questions.sh`.
4. Run `bash scripts/05-insights.sh`, or in Foundry open `contoso-travel` > **Insights**.
5. In the portal, under **Configuration**, confirm `insights-judge` (`gpt-5.6-sol`) is the judge model.
6. Refresh the page after RBAC propagation, then select **Run scan now**.

If the scan still fails after every check passes, capture the subscription and project IDs, agent name/version, UTC failure time, screenshot, and request ID when available. Agent Insights is a preview service, so the remaining failure can be service capacity, regional enablement, or another backend dependency. Do not repeatedly reset or recreate a monitor while a run is active.

### What we learned

- **Foundry User** for the project identity fixed documented data-plane access but did not satisfy all Hosted Agent Insights prerequisites.
- Azure **Reader** on Application Insights is not the documented trace role. Use **Monitoring Reader**.
- A Hosted Agent's interactive user needs **Foundry Project Manager**, whereas a Prompt Agent user needs only **Foundry User**.
- The scan requires a configured GPT-5-or-newer judge deployment. Mini and nano variants are supported, but a larger model is recommended for insight quality.
- A successful empty Insights retrieval means no findings were generated. It is different from a scan dependency failure.
- In the validated environment, runs using `gpt-5.4` failed immediately with `ServiceUnavailable`; switching the monitor to `insights-judge` backed by `gpt-5.6-sol` succeeded. A model can satisfy the broad GPT-5-or-newer documentation and still be unavailable to the preview Insights backend.
- The judge is now deployed by setup so nobody loses time deploying it by hand during the session. If a region lacks `gpt-5.6-sol`, preflight stops before any resources are created.

<br/>

## Insights run fails with TooManyRequests

### Symptom

> The analysis model remained rate-limited after automatic retries. Try again later.

### Cause and fix

Insights reads every trace in the lookback window with the judge model. About 100 tool-heavy traces overwhelmed `insights-judge` at capacity 200 (200,000 tokens per minute). Setup now deploys it at 500, and preflight requires that much `gpt-5.6-sol` quota.

For an environment created before this change, raise the existing deployment in place (same model and version), then rerun `bash scripts/05-insights.sh`:

```bash
sub=$(azd env get-value AZURE_SUBSCRIPTION_ID)
rg=$(azd env get-value AZURE_RESOURCE_GROUP)
acct=$(azd env get-value AZURE_AI_ACCOUNT_NAME)
az rest --method put \
  --url "https://management.azure.com/subscriptions/$sub/resourceGroups/$rg/providers/Microsoft.CognitiveServices/accounts/$acct/deployments/insights-judge?api-version=2025-06-01" \
  --body '{"sku":{"name":"GlobalStandard","capacity":500},"properties":{"model":{"format":"OpenAI","name":"gpt-5.6-sol","version":"2026-07-09"}}}'
```

If quota is short, use a smaller window instead, for example `--lookback-hours 1` right after a `--repeats 1` run.

<br/>

## Application Insights CLI extension cannot install

### Symptom

Dynamic installation of `application-insights` fails with:

> Pip failed with status code 1.

Azure CLI `2.45.0` in this container runs on `/usr/bin/python3`, which initially has no pip module.

### Fix and automation

`.devcontainer/post-create.sh` refreshes only the signed Debian package sources and installs `python3-pip` when `/usr/bin/python3 -m pip` is unavailable, then installs `application-insights` version `0.1.19` idempotently. Limiting the package refresh prevents an unrelated third-party repository from blocking setup.

The user-level extension is located at:

```text
~/.azure/cliextensions/application-insights
```

Verify it with:

```bash
az extension show --name application-insights \
  --query '{name:name,version:version,path:path}' -o json
```

This extension enables the read-only telemetry query in `scripts/03-check.sh`. Foundry Agent Insights does not depend on the local CLI extension.

<br/>

## Rubric generation poller reports Evaluations preview header missing

### Symptom

The evaluator generation job is created, but the Python SDK poller fails on a GET request:

> `This operation requires ... Foundry-Features: Evaluations=V1Preview`

### Cause and recovery

In `azure-ai-projects 2.6.1`, the evaluator-generation initial request receives the preview header through `allow_preview=True`, but the generic long-running-operation poller can omit it from status GET requests. The server-side job can still succeed and create the evaluator.

`src/scripts/build_scorecard.py` starts generation without SDK polling, then calls `get_generation_job` with the explicit preview header until a terminal state. Rerunning `scripts/06-scorecard.sh` first reuses an existing scorecard and does not create a duplicate.

<br/>

## Generated rubric says the Hosted Agent has no instructions

### Symptom

The evaluator details show:

> `Generated with input-quality warnings: The agent has no instructions.`

### Meaning and mitigation

Foundry can retrieve full instructions from prompt agents, but a Hosted Agent's instructions are packaged inside its deployed code/configuration. The Agent generation source therefore contributes description and tool metadata but cannot expose the complete instruction text.

This repository supplies the full baseline instructions, Contoso travel policy, scorecard guidance, and saved Insights findings in the Prompt source, alongside v1's exploring traces and the exploring questions. Review and keep the returned scorecard rather than generating repeatedly to remove a cosmetic warning.

Do not clone the evaluator solely to hide the warning. Create a new evaluator version only when a reviewer changes dimensions, descriptions, weights, applicability, or threshold.

<br/>

## Trace generation reuses one conversation

### Symptom

Multiple training prompts report the same `Session` and `Conversation` identifiers.

### Cause and fix

`azd ai agent invoke` persists sessions per agent by default. Reusing one conversation contaminates otherwise independent SFT examples with earlier turns.

`src/scripts/run_questions.py` (used by steps 04 and 09) invokes the pinned version with both `--new-session` and `--new-conversation`. Spot-check the first two saved answers for different conversation IDs before letting a long run continue.

<br/>

## Retained v1 invoke cannot determine protocol

### Symptom

> cannot determine protocol for agent version "1" because deployed protocol metadata reflects version "2"

### Cause and fix

The default endpoint metadata belongs to the newest version even though v1 remains invocable. Version-specific invocation must also specify `--protocol responses`. `run_questions.py` always passes `--version N --protocol responses --new-session --new-conversation`, so the portal stays on its current version while questions run against the pinned one.

<br/>

## Question runs hit a token rate limit

### Symptom

> Model deployment rate limit exceeded ... requests to gpt-5.4 ... exceeded token rate limit

### Cause and fix

Tool-heavy answers use many tokens, and early builds deployed `gpt-5.4` at capacity 10. Setup now deploys `gpt-5.4`, `gpt-5.4-mini`, and `model-router` at capacity 300, and preflight refuses to start without that quota. If you still see limits, raise `--pause` in `run_questions.py` or rerun the step; each run writes a fresh time window, so partial runs are not mixed in.

<br/>

## Fine-tuning submission rejects model contract

### Standard training type failure

The training and validation files upload, but job creation fails with:

> The specified base model gpt-5.4-mini-2026-03-17 does not support fine-tuning with Standard TrainingType.

The fine-tuning extension's flag-only submission defaults to `Standard`. Submitting through an explicit job YAML allows:

```yaml
extra_body:
   trainingType: GlobalStandard
```

### Supervised method failure

After correcting the training type, `gpt-5.4-mini` returns:

> Finetuning with gpt-5.4-mini-2026-03-17 requires the reinforcement method of finetuning.

The live catalog's `globalFineTune=true` capability does not imply that supervised fine-tuning is supported. This trace corpus is reviewed input/output data for SFT, not a calibrated reinforcement dataset and grader.

For the December 2026 delivery window, the approved student base is `gpt-4.1-mini` version `2025-04-14`. It supports supervised and global fine-tuning, Responses, and Agents v2. Its live catalog retirement date for both fine-tuning and inference is April 14, 2027. Setup deploys a capacity-100 base, preflight checks the `globalFineTune` capability, and step 09 checks the 500-unit fine-tuning quota before submitting at least 30 training and 6 validation reviewed answers.

If job creation fails, no job ID is persisted. Rerun `curate` after any model-contract change so provenance records the correct student base, then rerun `submit`. Earlier uploaded files may remain in Foundry, but the script never deletes them or mistakes them for a completed training job.

### Fine-tuning status JSON has an invalid numeric literal

The extension can emit environment warnings, animated spinner control codes, and a heading before the JSON requested by `--output json`. Saving stdout directly and parsing it with `jq` produces:

> parse error: Invalid numeric literal at line 1, column 8

The deploy phase now preserves the complete output as `job-status.raw.log`, extracts content beginning at the first JSON object into `job-status.json`, validates it with `jq -e`, and only then reads the job status. This parser error occurs before model deployment and is safe to retry.

The extension can also warn that the environment is already configured and that explicit subscription/project flags are ignored. This is expected when `azure.ai.finetune` was initialized earlier for the same project. Verify the endpoint in the warning, then continue; do not reinitialize or submit another job solely to remove the warning.

<br/>

## Agent Optimizer targets the latest deployed version instead of the selected endpoint

### Symptom

The endpoint is routed to the version you meant to optimize, but optimizer status reports a different `agent_version` and a baseline score that matches the newest version instead.

### Cause and fix

Endpoint rerouting changes traffic selection but does not rewrite azd's `AGENT_CONTOSO_TRAVEL_VERSION`, which still records the latest deployed version. The optimizer reads that azd value during submission even when its config names another version.

`scripts/10-optimize.sh submit --from-label <label>` temporarily pins the azd value to that label's version, then restores it and the config's metadata file. Step 07 does the same while scoring. Cancel any job that reports the wrong `agent_version`, delete only its ignored `operation-id.txt`, and submit again.

<br/>

## RBAC scope notes

- Use **Foundry Agent Consumer** at project or agent scope for applications that only invoke an endpoint.
- The Travel Concierge Portal additionally receives **Foundry User** at account scope because it reads the active endpoint selector and immutable version metadata. An invocation-only application should omit that role.
- Do not use **Azure AI Developer** for current Foundry projects or Hosted Agents; Microsoft documents it for Azure Machine Learning workspaces and earlier Foundry hubs.
- Existing test resources can retain older redundant assignments from iterative development. Fresh deployments follow the [RBAC section of `infra/README.md`](../infra/README.md#rbac). Never remove roles or resources from the protected `rg-brk330-concierge` reference environment.
- The session ACR is explicitly configured for **RBAC Registry Permissions**, so its web identity uses **AcrPull**. Use **Container Registry Repository Reader** only when a registry is explicitly configured for **RBAC Registry + ABAC Repository Permissions**.

<br/>

## Fresh Hosted Agent deploy reports Project not found

### Symptom

Provisioning succeeds, but the first Hosted Agent deployment fails within seconds:

> `create_agent ... 404 NotFound: Project not found`

### Cause

The Foundry project ARM resource is complete before its data-plane endpoint has finished registering. An immediate `azd deploy contoso-travel` can therefore race the new project.

### Fix and recovery

`scripts/02-setup.sh` now waits for `AIProjectClient.agents.list()` to succeed before deploying the initial agent. It retries only transient `404`, `409`, `429`, and `5xx` responses for up to 150 seconds.

Resume the same generated environment by passing its suffix; do not create another environment and do not run the individual deployment commands manually:

```bash
bash scripts/02-setup.sh --suffix NNNNNN
```

The command reuses `BRK330_SUBSCRIPTION` and `BRK330_LOCATION` if set. Export them again first if recovery starts in a new terminal.

Provisioning and supplemental deployment are idempotent. The script selects the existing `brk330-NNNNNN` environment, verifies data-plane readiness, and continues the supported deployment sequence.

<br/>

## First supplemental deployment reports InvalidPrincipalId

### Symptom

The first supplemental deployment fails before Hosted Agent v1 exists:

> `InvalidPrincipalId: The Principal ID 'ERROR: key not found in environment values ...' is not valid.`

### Cause

`azd env get-value` prints missing-key diagnostics to stdout. Command substitution captured that diagnostic as the Hosted Agent principal ID during the pre-agent infrastructure pass.

### Fix and recovery

Setup now provisions with `azd up`. Bicep assigns no Hosted Agent role; the agent's postdeploy hook (`infra/hooks/agent-postdeploy.*`) assigns the Hosted Agent identity's Monitoring Reader role after the first deploy creates the identity, so no deployment reads a missing principal ID.

Resume the same environment through `scripts/02-setup.sh --suffix NNNNNN`; do not run the failed Bicep deployment manually.

<br/>

## Setup fails waiting for the Foundry project data plane

### Symptom

`scripts/02-setup.sh` stops at **Waiting for the Foundry project data plane** with:

> `Identity(object id: ...) does not have permissions for Microsoft.CognitiveServices/accounts/AIServices/agents/read actions.`

### Cause

The readiness check lists agents as the signed-in presenter. Subscription **Owner** does not include Foundry data-plane actions; the presenter needs **Foundry Project Manager** on the Foundry account. Setup previously checked readiness before the supplemental deployment's agent-only pass assigned that role.

### Fix and recovery

Setup now assigns the presenter's Foundry access first, then waits up to 10 minutes and retries `401` and `403` while the role assignment propagates. Resume the same environment through `scripts/02-setup.sh --suffix NNNNNN`.

<br/>

## Supplemental deployment rejects a second App Insights connection

### Symptom

The former supplemental deployment script failed with:

> `Multiple connection with same category (AppInsights) created, we only allow to have 1 connection for category (AppInsights)`

### Cause

The `microsoft.foundry` provider now creates Log Analytics, Application Insights, and the project's `azd-appinsights-*` connection during `azd provision`. Supplemental Bicep used to create a second workspace, component, and connection.

### Fix and recovery

Supplemental Bicep now reuses the provider's resources from `AZURE_APPLICATION_INSIGHTS_RESOURCE_ID` and `AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID` and no longer creates a connection. A failed earlier attempt can leave unused `log-brk330-*` and `appi-brk330-*` resources; teardown removes them with the resource group. Resume through `scripts/02-setup.sh --suffix NNNNNN`.

<br/>

## Portal user-assigned managed identity creation fails

### Symptom

The supplemental deployment fails on `Microsoft.ManagedIdentity/userAssignedIdentities` with `BadRequest: Bad request.` Direct CLI creation can return the same error, even without tags or in another region.

### Recovery

The generic response does not establish a tenant restriction or a specific root cause. If provider registration checks and direct creation still fail, retain the request correlation ID and timestamps for Azure support rather than repeatedly creating probe resources.

The portal now uses the Container App's system-assigned identity, avoiding a separate user-assigned identity resource. Setup creates the app with a public placeholder image, grants its identity registry, Foundry, and telemetry access, then deploys the private portal image. It no longer sets `AZURE_CLIENT_ID`; validation reads `identity.principalId` from `WEB_CONTAINER_APP_RESOURCE_ID`.

This is an alternative deployment path, not a confirmed fix for the original service error. System-assigned identity creation must still succeed in the subscription. Resume the existing environment with `scripts/02-setup.sh --suffix NNNNNN`; the active Hosted Agent v1 is reused.

<br/>

## Placeholder web revision reports Activation failed

### Symptom

The `contoso-travel-web` placeholder revision reports:

> `Deployment Progress Deadline Exceeded. 0/1 replicas ready.`

Its console log says:

> `Listening on :80...`

### Cause

The public `mcr.microsoft.com/k8se/quickstart:latest` placeholder listens on port 80, while the Container App ingress originally targeted the final FastAPI port 8080. Azure could run the container but could not mark its revision ready.

### Fix and recovery

Supplemental Bicep now selects port 80 for the public placeholder and port 8080 for the real portal image. After `azd deploy web`, setup runs one final idempotent supplemental pass to preserve the deployed image and enforce the final registry, identity, ingress, and RBAC configuration.

Let an already-running ARM deployment finish or fail; do not overlap another deployment. Then resume the same environment through `scripts/02-setup.sh --suffix NNNNNN`.

### Preserve agent version on resume

The Hosted Agent can already be active before a later supplemental or portal step fails. Setup checks for an existing active `contoso-travel` agent and reuses it, preserving baseline v1. It deploys the agent only when the project returns `404` for that exact agent name. A non-active existing version stops setup for diagnosis rather than creating another version.