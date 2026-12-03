🌐 **English** | [한국어](troubleshooting.ko.md)

# Troubleshooting

Run the commands from the repository root. Where bash and PowerShell differ, both are shown; the step scripts are listed by number, for example step 03 is `./scripts/03-check.sh` or, in PowerShell 7, `./scripts/03-check.ps1`.

As the workshop evolves, record reproducible failures and verified fixes here. Include the symptom, root cause, validation evidence, and automation that prevents recurrence. Do not record credentials, connection strings, access tokens, or sensitive trace content.

**Tools and shells**

- [A PowerShell script stops with a #requires error](#a-powershell-script-stops-with-a-requires-error)
- [01-validate reports a missing or outdated tool](#01-validate-reports-a-missing-or-outdated-tool)
- [A local run signs in with the wrong account](#a-local-run-signs-in-with-the-wrong-account)

**Setup and deployment**

- [Provisioning fails on a built-in role name](#provisioning-fails-on-a-built-in-role-name)
- [Image builds fail because ACR Tasks are unavailable](#image-builds-fail-because-acr-tasks-are-unavailable)
- [The first agent deploy fails because the Foundry project isn't ready](#the-first-agent-deploy-fails-because-the-foundry-project-isnt-ready)
- [Running azd up again adds an agent version](#running-azd-up-again-adds-an-agent-version)

**The workshop steps**

- [Agent Insights scan cannot start](#agent-insights-scan-cannot-start)
- [Insights run fails with TooManyRequests](#insights-run-fails-with-toomanyrequests)
- [Generated rubric says the Hosted Agent has no instructions](#generated-rubric-says-the-hosted-agent-has-no-instructions)
- [Trace generation reuses one conversation](#trace-generation-reuses-one-conversation)
- [Retained v1 invoke cannot determine protocol](#retained-v1-invoke-cannot-determine-protocol)
- [Question runs hit a token rate limit](#question-runs-hit-a-token-rate-limit)
- [Fine-tuning submission rejects model contract](#fine-tuning-submission-rejects-model-contract)
- [Agent Optimizer targets the latest deployed version instead of the selected endpoint](#agent-optimizer-targets-the-latest-deployed-version-instead-of-the-selected-endpoint)
- [Agent Optimizer rewrites the baseline config](#agent-optimizer-rewrites-the-baseline-config)
- [RBAC scope notes](#rbac-scope-notes)

**Teardown**

- [Teardown leaves the Foundry account and its project](#teardown-leaves-the-foundry-account-and-its-project)

<br/>

## A PowerShell script stops with a #requires error

### Symptom

A `.ps1` script stops before it does anything:

```text
The script '02-setup.ps1' cannot be run because it contained a "#requires" statement for Windows PowerShell 7.6.
The version of Windows PowerShell that is required by the script does not match the currently running version of
Windows PowerShell 5.1.26100.9711.
    + CategoryInfo          : ResourceUnavailable: (02-setup.ps1:String) [], ParentContainsErrorRecordException
    + FullyQualifiedErrorId : ScriptRequiresUnmatchedPSVersion
```

PowerShell 7.4 and 7.5 stop with the same error and their own version number.

### Cause

Every `.ps1` in `scripts/` and `infra/hooks/` starts with `#Requires -Version 7.6`, and `scripts/01-validate` checks that it does. Windows PowerShell 5.1, which Windows includes as `powershell.exe`, is a different product from PowerShell 7 (`pwsh`) and is not supported. azd runs the hooks on Windows with `pwsh` as well.

### Fix

Install PowerShell 7.6 or later:

```powershell
# PowerShell
winget install --id Microsoft.PowerShell --source winget
```

Then open PowerShell 7 (`pwsh`) in a new terminal, check that `pwsh --version` shows 7.6 or later, and run the script there:

```powershell
# PowerShell
./scripts/02-setup.ps1
```

On macOS and Linux, see [Shells in `scripts/README.md`](../scripts/README.md#shells); there you can also run the bash scripts. In VS Code, pick **PowerShell** (not **Windows PowerShell**) as the terminal profile.

<br/>

## 01-validate reports a missing or outdated tool

### Symptom

`scripts/01-validate`, or setup, which runs it first, stops at **Checking the tools** with exit code 2:

```text
Tools not ready:
- Azure CLI 2.81.0 does not meet >= 2.93.0. Upgrade it: az upgrade (Windows: winget upgrade Microsoft.AzureCLI; macOS: brew upgrade azure-cli)
- azd extension azure.ai.agents 1.1.0 does not meet >= 1.2.0. Update it: azd extension update azure.ai.agents
- The azd extension azure.ai.finetune is not installed (azure.yaml needs >= 0.0.17-preview). Install it: azd extension install azure.ai.finetune
Local validation: NOT READY.
```

The versions above are examples. The same check reports an Azure Developer CLI older than `requiredVersions.azd`, a missing .NET SDK, and, on Windows, a PowerShell older than 7.6.

### Cause

The check (`src/scripts/validate-repo.cs tools`) compares each tool with its minimum:

| Tool | Minimum | Set in |
|---|---|---|
| .NET SDK | 11.0.100, or a later 11.0 feature band | [`global.json`](../global.json) (`rollForward: latestFeature`) |
| Azure CLI | 2.93.0 | `src/scripts/validate-repo.cs` |
| Azure Developer CLI | 1.40.0 | [`azure.yaml`](../azure.yaml) `requiredVersions.azd` |
| azd extensions `azure.ai.agents`, `azure.ai.projects`, `azure.ai.finetune` | 1.2.0, 1.1.1, 0.0.17-preview | `azure.yaml` `requiredVersions.extensions` |
| PowerShell (Windows only) | 7.6.0 | `src/scripts/validate-repo.cs` |

### Fix

Run the command each line prints, then run `scripts/01-validate` again. Upgrade everything at once with `az upgrade` and `azd extension update --all`, plus the azd installer for azd itself. In Codespaces or the Dev Container, rebuild the container: its setup installs or updates the extensions that `azure.yaml` lists. `--skip-tools` (`-SkipTools`) skips this check for CI runners, which install their own tools; don't use it on your own machine.

<br/>

## A local run signs in with the wrong account

### Symptom

Run locally, the agent (`azd ai agent run`) or the portal (`dotnet run --project src/web/ContosoTravel.Web`) fails its Foundry or model calls with 401 or 403, for example `... does not have permissions for Microsoft.CognitiveServices/accounts/AIServices/agents/write`. The portal can also show `Azure sign-in failed. Running locally? Sign in with az login and set AZURE_TOKEN_CREDENTIALS=AzureCliCredential.` Startup can be slow while the credential probes for a managed identity.

### Cause

Both use `DefaultAzureCredential`. On a developer machine it tries several credentials in turn and uses the first one that returns a token, which can be a Visual Studio sign-in for another tenant rather than your Azure CLI sign-in. In Azure, the portal's settings pin `AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential`, and the hosted agent uses the platform's identity. The step scripts' .NET apps don't use `DefaultAzureCredential`; they use your Azure CLI and azd sign-ins.

### Fix

Sign in with `az login` to the tenant of the subscription, and set `AZURE_TOKEN_CREDENTIALS=AzureCliCredential` for the process you start:

```bash
# zsh/bash
AZURE_TOKEN_CREDENTIALS=AzureCliCredential azd ai agent run --no-client
```

```powershell
# PowerShell
$env:AZURE_TOKEN_CREDENTIALS = 'AzureCliCredential'
azd ai agent run --no-client
```

The PowerShell variable stays set for the rest of that session; remove it with `Remove-Item Env:AZURE_TOKEN_CREDENTIALS`. [`src/agent/README.md`](../src/agent/README.md#run-it-locally) and [`src/web/README.md`](../src/web/README.md#run-it-locally) show the full local runs.

<br/>

## Provisioning fails on a built-in role name

### Symptom

`azd provision`, `azd up`, or setup fails in the nested `platform-roles` or `web-roles` deployment: Azure Resource Manager can't evaluate `roleDefinitions('<role name>')` because no built-in role has that name anymore. Open the failed deployment under the resource group's **Deployments** in the Azure portal to read the full error. Nothing in the template has changed, but a built-in role has a new name.

### Cause

The app's Bicep resolves built-in roles by display name at deployment time with `roleDefinitions('<role name>').id`, not by GUID, and `scripts/01-validate` refuses role GUIDs in those files. When Microsoft renames a built-in role, as **Azure AI User** became **Foundry User**, the old name no longer resolves. The deployment fails instead of falling back to another role.

The role names live in these places; change every place that uses the old name:

| File | Where | Role names |
|---|---|---|
| `infra/modules/platform-roles.bicep` | variables at the top (lines 21 to 23) | Foundry Project Manager, Foundry User, Monitoring Reader |
| `infra/modules/web-roles.bicep` | variables at the top (lines 29 to 31) and the default of `registryPullRoleName` (line 24) | Foundry Agent Consumer, Foundry User, Monitoring Metrics Publisher, AcrPull |
| `infra/modules/web-lookups.bicep` | the type and value of the `registryPullRoleName` output (line 26) | AcrPull, Container Registry Repository Reader |
| `infra/hooks/agent-postdeploy.sh` and `.ps1` | `az role assignment create --role` | Monitoring Reader |
| `src/scripts/_lib/DeploymentChecks.cs` | the role constants that step 03 checks | all of the above |

The ejected modules (the 14 files listed in [`infra/README.md`](../infra/README.md#eject-record)) keep their role GUIDs and are not affected.

### Fix

1. Find the role's current name in [Azure built-in roles](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles). If you know the role's ID, `az role definition list --name <role-id> --query "[].roleName" -o tsv` prints its current name (the same command works in bash and PowerShell).
2. Change the name in every place in the table, run `scripts/01-validate`, and provision again with `azd provision` or setup and `--suffix`.
3. An environment that already has the assignment can then fail with `RoleAssignmentExists`: assignment names are `guid(<scope>, <principal>, '<role name>')`, so the new name gives the same scope, principal, and role a new assignment name. The error names the existing assignment; delete it with `az role assignment delete --ids <assignment-id>` and provision again. A new environment doesn't need this.

<br/>

## Image builds fail because ACR Tasks are unavailable

### Symptom

`azd up`, `azd deploy`, or a step that deploys a new version (02, 08, 09, 11) prints:

```text
ACR refused the build request with TasksOperationsNotAllowed. Building locally with Docker.
```

and then builds locally, or fails when Docker isn't available:

```text
Azure Container Registry refused the remote build, and local fallback could not start because Docker is unavailable.
```

Or preflight stops before setup or `azd provision` creates anything:

```text
Image builds: this subscription runs on credits (offer FreeTrial_2014-09-01, spending limit On), and ACR Tasks don't run on free credits. Set remoteBuild: false for both services in azure.yaml so azd builds the images locally with Docker, then start Docker and try again. See "Container images and ACR Tasks" in scripts/README.md.
```

### Cause

Both services in `azure.yaml` set `docker.remoteBuild: true`, so azd uploads the build context and builds the image with ACR Tasks in the environment's registry. Subscriptions funded by Azure free credits (Free Trial, Azure for Students, promotional credits) can't run ACR Tasks, and the registry refuses the run with `TasksOperationsNotAllowed`. azd 1.40.0 then falls back to a local Docker build and push. Other remote build failures, such as a failing `dotnet publish`, don't fall back; read the build log azd prints.

### Fix

Start Docker Desktop or Docker Engine and run the same command again; `azure.yaml` stays as it is. GitHub Codespaces and the Dev Container run Docker inside the container. To always build locally, set `remoteBuild: false` on both services; preflight asks for this when the subscription runs on credits. [Container images and ACR Tasks in `scripts/README.md`](../scripts/README.md#container-images-and-acr-tasks) shows the exact change and what a local build needs (BuildKit, `linux/amd64`, push rights to the registry). A pay-as-you-go subscription runs ACR Tasks.

<br/>

## The first agent deploy fails because the Foundry project isn't ready

### Symptom

Provisioning succeeds, but the `postprovision` hook stops with:

```text
The Foundry project is not ready for the agent deploy (exit code 3). Fix the problem above, or wait for new role assignments to propagate, then run: azd provision
```

or the first Hosted Agent deploy fails within seconds with `404 NotFound: Project not found`, or with `Identity(object id: ...) does not have permissions for Microsoft.CognitiveServices/accounts/AIServices/agents/read actions.`

### Cause

The Foundry project's Azure resource is complete before its data-plane endpoint has finished registering, and the signed-in account's new **Foundry Project Manager** role takes minutes to propagate. Subscription **Owner** does not include Foundry data-plane actions. An immediate agent deploy races both.

### Fix and recovery

`platform-roles.bicep` assigns the signed-in account's Foundry access during provisioning. The `postprovision` hook then runs `src/scripts/foundry-ready.cs`, which lists the project's agents as you and retries `401`, `403`, `404`, `409`, `429`, `5xx`, and connection failures for up to 10 minutes before the agent deploy starts. Exit code 3 means it was still not ready after 10 minutes; 1 means a non-retryable answer.

Resume the same environment; don't create another one:

```bash
# zsh/bash
./scripts/02-setup.sh --suffix NNNNNN
```

```powershell
# PowerShell
./scripts/02-setup.ps1 -Suffix NNNNNN
```

The environment keeps its subscription and region. Provisioning is idempotent, and the hook waits again before the agent deploy.

<br/>

## Running azd up again adds an agent version

### Symptom

After `azd up` on an environment that already has v1, Foundry lists another `contoso-travel` version, and, because the endpoint starts with **Always use latest**, the portal can switch to it.

### Cause and fix

Every `azd up` deploys the agent, and every agent deploy creates a new immutable version. The postdeploy hook records only the first one as v1, so labels and scores stay right, but the extra version is unlabeled. To update an environment that has v1, rerun setup with `--suffix NNNNNN` (`-Suffix NNNNNN`): it runs `azd provision` and `azd deploy web` instead of `azd up`. Steps 08, 09, and 11 create new versions on purpose, record their labels, and switch the portal back. If the portal moved, run step 11 `go-live` with the label you want.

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
| Signed-in account using a Hosted Agent | **Foundry Project Manager** on the parent Foundry account | `infra/modules/platform-roles.bicep` |
| Signed-in account | **Monitoring Reader** on the connected Application Insights resource | `infra/modules/platform-roles.bicep` |
| Foundry project managed identity | **Foundry User** on the parent Foundry account | `infra/modules/platform-roles.bicep` |
| Foundry project managed identity | **Monitoring Reader** on the connected Application Insights resource | `infra/modules/platform-roles.bicep` |
| Hosted Agent identity | **Monitoring Reader** on the connected Application Insights resource | the agent's `postdeploy` hook (`infra/hooks/agent-postdeploy.*`) |
| Judge model | GPT-5 or newer deployment that the Insights backend supports | `infra/main.parameters.json` deploys `insights-judge` (`gpt-5.6-sol`, GlobalStandard capacity 500) during setup; step 05 selects it |
| Telemetry | Recent representative traces for the exact agent | Step 04 (exploring set, 3 repeats) |
| Project connection | Shared `ApplicationInsights` connection targeting the environment's Application Insights component | `infra/modules/monitoring.bicep` (ejected) |

The signed-in account might also inherit **Foundry User** from a broader scope. That does not replace the documented **Foundry Project Manager** requirement for Hosted Agent Insights.

If `AppGenAIContent` is configured as a protected table, every identity that reads protected content also needs **Privileged Monitoring Data Reader**. Do not assign that privileged role by default. First verify that table protection is enabled, then scope the role to Application Insights for resource-scoped queries or to the Log Analytics workspace for workspace-scoped queries. In the validated test environment, the `protectGenAISensitiveData` feature is not registered, so the privileged role is not required.

### Recovery procedure

1. Reapply the idempotent role assignments with `azd provision` (the same in bash and PowerShell).
2. Check the deployment with step 03. Its roles checks name any role that is still missing.
3. Generate fresh traces with step 04.
4. Run step 05, or in Foundry open `contoso-travel` > **Insights**.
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
- The judge is deployed by setup so nobody loses time deploying it by hand during the workshop. If a region lacks `gpt-5.6-sol`, preflight stops before any resources are created.

<br/>

## Insights run fails with TooManyRequests

### Symptom

> The analysis model remained rate-limited after automatic retries. Try again later.

### Cause and fix

Insights reads every trace in the lookback window with the judge model. About 100 tool-heavy traces overwhelmed `insights-judge` at capacity 200 (200,000 tokens per minute). Setup now deploys it at 500 (`infra/main.parameters.json`), and preflight requires that much `gpt-5.6-sol` quota. If the deployment's capacity was changed by hand, `azd provision` sets it back to 500.

If quota is short, use a smaller window instead: run step 04 with `--repeats 1` (`-Repeats 1`), then step 05 with `--lookback-hours 1` (`-LookbackHours 1`) right after it.

<br/>

## Generated rubric says the Hosted Agent has no instructions

### Symptom

The details of the draft evaluator, `contoso-travel-scorecard-draft`, show:

> `Generated with input-quality warnings: The agent has no instructions.`

### Meaning and mitigation

Foundry can retrieve full instructions from prompt agents, but a Hosted Agent's instructions are packaged inside its deployed code/configuration. The Agent generation source therefore contributes description and tool metadata but cannot expose the complete instruction text.

`src/scripts/build-scorecard.cs` (step 06) supplies the full baseline instructions, Contoso travel policy, scorecard guidance, and saved Insights findings in the Prompt source, alongside v1's exploring traces and the exploring questions. Review the returned draft rather than generating repeatedly to remove a cosmetic warning. Nothing scores with the draft: the locked scorecard, `contoso-travel-scorecard`, is registered from [`data/scorecard.json`](../data/scorecard.json) and doesn't carry the warning. Rerunning step 06 reuses both existing evaluators and never creates a duplicate; the draft request's Operation-Id is a hash of its inputs, so a retry of the same request returns the same job.

Do not clone the evaluator solely to hide the warning. Change the locked scorecard only when a reviewer changes dimensions, descriptions, weights, applicability, or threshold: edit `data/scorecard.json`, register it as a new version, point `src/agent/eval.yaml` at it, and score every version again (see [`src/agent/README.md`](../src/agent/README.md#evalyaml-the-shared-scoring-setup)).

<br/>

## The climb calls a higher score flat

### Symptom

`07-score compare` shows an attempt with a higher mean score than the best version so far, but its verdict is `flat` and the best version doesn't change.

### Cause

The scores wobble from round to round: the agent and the judge are both models. In one of our runs, the same v1 scored 0.70, 0.67, and 0.74 in three rounds of the same 24 testing questions. `compare` pairs every testing question with the same question in the best version so far and computes a 95% bootstrap interval for the difference (4,000 resamples with a fixed seed). Only an interval entirely above zero is `up`.

### Fix

Nothing is broken. Report the step as flat: it may be better, but the scores can't tell yet. A version can also be refused with `stay: policy went down` when a policy dimension of [`data/scorecard.json`](../data/scorecard.json) went clearly down, even if the average rose. To tighten an interval, score both versions with more rounds (`07-score run --label <label> --repeats 3` adds three more rounds to the label); the testing questions stay the same.

<br/>

## Scoring reports errored answers

### Symptom

`07-score run` prints a round as `completed (N passed, M failed, K errored)` with K above zero, and `compare` counts fewer than 72 scored answers for a version.

### Cause

An answer is errored when Foundry couldn't finish it: the agent's response failed (`Agent response '...' ended with status 'failed'`), or the judge marked a scorecard dimension as applying but left its score empty (`'policy_decision'.score must be integer 1-5 when applicable, got None`). Both were rare in our runs, a few answers in a hundred. The locked scorecard asks the judge to always score a dimension that applies, which keeps the second kind rare.

### Fix

Nothing to fix in the scripts. Errored answers are left out of the averages and the climb, not counted as zero, and a question still counts when any of its rounds was scored. If many answers error, read the round's evaluation in Foundry, then score the label again: `07-score run --label <label> --repeats 1` (`-Repeats 1`) adds one round.

<br/>

## The cost per answer shows a dash

### Symptom

The climb table's **Cost / answer** column shows `—` for some versions.

### Cause and fix

The cost comes from the token counts Foundry records with every scored answer and the price of the deployment that answered, from [`data/model-prices.json`](../data/model-prices.json). Foundry reports the deployment name, not the model Model Router picked, so router versions have no price; fine-tuned students aren't listed either. Add a deployment to `model-prices.json`, with its source and date, if you know its price.

<br/>

## Trace generation reuses one conversation

### Symptom

Multiple training prompts report the same `Session` and `Conversation` identifiers.

### Cause and fix

`azd ai agent invoke` persists sessions per agent by default. Reusing one conversation contaminates otherwise independent supervised fine-tuning (SFT) examples with earlier turns.

`src/scripts/run-questions.cs` (used by steps 04 and 09) invokes the pinned version with both `--new-session` and `--new-conversation`. Spot-check the first two saved answers for different conversation IDs before letting a long run continue.

<br/>

## Retained v1 invoke cannot determine protocol

### Symptom

> cannot determine protocol for agent version "1" because deployed protocol metadata reflects version "2"

### Cause and fix

The default endpoint metadata belongs to the newest version even though v1 remains invocable. Version-specific invocation must also specify `--protocol responses`. `run-questions.cs` and the smoke tests of steps 08, 09, and 11 always pass `--version N --protocol responses --new-session --new-conversation`, so the portal stays on its current version while questions run against the pinned one.

<br/>

## Question runs hit a token rate limit

### Symptom

> Model deployment rate limit exceeded ... requests to gpt-5.4 ... exceeded token rate limit

### Cause and fix

Tool-heavy answers use many tokens, and early builds deployed `gpt-5.4` at capacity 10. Setup now deploys `gpt-5.4`, `gpt-5.4-mini`, and `model-router` at capacity 300, and preflight refuses to start without that quota. If you still see limits, rerun the step with `--parallel 1` (`-Parallel 1`); each run writes a fresh time window, so partial runs are not mixed in. For a longer pause between questions than the default 2 seconds, run the app directly, for example `dotnet run --file src/scripts/run-questions.cs -- --set exploring --version 1 --repeats 3 --pause 10` (the same in bash and PowerShell).

<br/>

## Fine-tuning submission rejects model contract

### Standard training type failure

The training and validation files upload, but job creation fails with:

> The specified base model gpt-5.4-mini-2026-03-17 does not support fine-tuning with Standard TrainingType.

The fine-tuning extension's flag-only submission defaults to `Standard`. Step 09 `submit` therefore submits an explicit job YAML with:

```yaml
extra_body:
  trainingType: GlobalStandard
```

### Supervised method failure

After correcting the training type, `gpt-5.4-mini` returns:

> Finetuning with gpt-5.4-mini-2026-03-17 requires the reinforcement method of finetuning.

The live catalog's `globalFineTune=true` capability does not imply that supervised fine-tuning is supported. This trace corpus is reviewed input/output data for SFT, not a calibrated reinforcement dataset and grader.

As of December 2026, this repository uses `gpt-4.1-mini` version `2025-04-14` as the student base. It supports supervised and global fine-tuning, Responses, and Agents v2. Its live catalog retirement date for both fine-tuning and inference is April 14, 2027. Setup deploys a capacity-100 base, preflight checks the `globalFineTune` capability, and step 09 checks the fine-tuning quota before submitting at least 30 training and 6 validation reviewed answers.

If job creation fails, no job ID is persisted. Rerun `curate` after any model-contract change so provenance records the correct student base, then rerun `submit`. Earlier uploaded files may remain in Foundry, but the script never deletes them or mistakes them for a completed training job.

### Fine-tuning status output has text around the JSON

The extension can print warnings, spinner control codes, and a heading before the JSON that `--output json` asks for. The `deploy` phase keeps azd's whole output in `job-status.raw.log`, and `src/scripts/fine-tune-job.cs` saves the JSON part to `job-status.json` and reads the status from it. If there is no JSON at all, the phase stops with exit code 20 and `The fine-tuning output did not contain valid JSON; inspect <file>.` Read the raw log. This happens before any model deployment, so rerunning `deploy` is safe.

The first fine-tuning command in an environment, normally `submit`, initializes `azure.ai.finetune`: it prints `Environment not configured. Running implicit initialization...`, searches the subscription for the project in the endpoint the script passes, and saves `AZURE_ACCOUNT_NAME`, `AZURE_PROJECT_NAME`, `AZURE_RESOURCE_GROUP_NAME`, and `AZURE_TENANT_ID` in the azd environment. Later commands such as `status` and `deploy` then print `Warning: Environment is already configured. The --subscription and --project-endpoint flags are being ignored.` and use the saved values. The warning is expected: the saved values came from the same environment's endpoint. The warning doesn't show the project, so check `azd env get-values` instead: `AZURE_ACCOUNT_NAME` and `AZURE_PROJECT_NAME` should match `AZURE_AI_ACCOUNT_NAME` and `AZURE_AI_PROJECT_NAME`. Don't run `azd ai finetuning init` or submit another job just to remove the warning.

<br/>

## Agent Optimizer targets the latest deployed version instead of the selected endpoint

### Symptom

The endpoint is routed to the version you meant to optimize, but optimizer status reports a different `agent_version` and a baseline score that matches the newest version instead.

### Cause and fix

Endpoint rerouting changes traffic selection but does not rewrite azd's `AGENT_CONTOSO_TRAVEL_VERSION`, which still records the latest deployed version. The optimizer reads that azd value during submission even when its config names another version.

Step 10 `submit` with `--from-label <label>` (`-FromLabel <label>`) temporarily sets the azd value to that label's version, then restores it and puts back every config folder azd rewrote (see [the next entry](#agent-optimizer-rewrites-the-baseline-config)). Step 07 doesn't need this: it names the version in each Foundry evaluation. Cancel any job that reports the wrong `agent_version`, delete only its ignored `.azure/<env>/optimizer/operation-id.txt`, and submit again.

<br/>

## Agent Optimizer rewrites the baseline config

### Symptom

After `azd ai agent optimize` (submit or apply), `git status` shows `src/agent/.agent_configs/baseline/instructions.md` and `metadata.yaml` as changed. They now hold the instructions and model the job started from, for example v3-tools' in a second round.

### Cause

azd writes the job's starting point into `src/agent/.agent_configs/baseline/` on both `submit` and `apply`, whichever version the job started from. Each version deploys from its own config folder, and the Model Router and student folders read `baseline/instructions.md` as well. A rewritten baseline therefore changes any later deploy of v1, v2, v2-quality, or v2-alt without warning. Scores already recorded stay valid, because each one names an immutable agent version.

### Fix

Step 10 copies `src/agent/.agent_configs/` before each `submit` and `apply`, then puts back every folder azd changed and prints `Kept .agent_configs/baseline as it was; ...`. `apply` keeps only the new candidate's folder. If you ran `azd ai agent optimize` yourself, put the folder back before you deploy another version:

```bash
# zsh/bash
git checkout -- src/agent/.agent_configs/baseline/
```

```powershell
# PowerShell
git checkout -- src/agent/.agent_configs/baseline/
```

`tests/ContosoTravel.Tests/Scripts/OptimizeScriptTests.cs` runs both phases in bash and PowerShell against a stand-in for azd that rewrites the baseline the same way.

<br/>

## RBAC scope notes

- Use **Foundry Agent Consumer** at project or agent scope for applications that only invoke an endpoint.
- The Travel Concierge Portal additionally receives **Foundry User** at account scope because it reads the active endpoint selector and immutable version metadata. An invocation-only application should omit that role.
- Do not use **Azure AI Developer** for current Foundry projects or Hosted Agents; Microsoft documents it for Azure Machine Learning workspaces and earlier Foundry hubs.
- Environments from earlier iterations can keep redundant assignments. Fresh deployments follow the [RBAC section of `infra/README.md`](../infra/README.md#rbac). The step scripts never touch resource groups other than `rg-contoso-travel-NNNNNN`.
- The portal pulls its image with its system-assigned identity. `infra/modules/web-lookups.bicep` reads the registry's permissions mode and picks the pull role: **AcrPull** in the default mode, or **Container Registry Repository Reader** when the registry uses **RBAC Registry + ABAC Repository Permissions** (`AbacRepositoryPermissions`), which ignores AcrPull. Step 03 checks the same rule.

<br/>

## Teardown leaves the Foundry account and its project

### Symptom

Step 12 can take up to an hour. Azure may fail to delete the Foundry account and its default project. If the script verifies that only Foundry accounts/projects remain, with no model deployments, and azd succeeded or reported the recognized default-project timeout, it exits 0 with a limited success warning:

```text
rg-contoso-travel-NNNNNN still exists (azd down exit code 1). Remaining resources:
  Microsoft.CognitiveServices/accounts <account ID>
  Microsoft.CognitiveServices/accounts/projects <project ID>
Limited success: only the Foundry accounts/projects above remain in rg-contoso-travel-NNNNNN; no model deployments were listed.
The resource group and these resources still exist and may incur costs (including hosted-agent usage). Check Azure billing and retry cleanup later. azd exit code: 1.
```

The resource group's deletion fails with `ResourceGroupDeletionTimeout` and rolls back. Deleting the resources yourself fails too:

- the project: `CannotDeleteDefaultProject: Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.`
- the account: `CannotDeleteResource: Cannot delete resource while nested resources exist`, followed by the project's ID.

### Cause

An Azure platform issue, verified on 2026-11-30: Azure deletes a Foundry account's default project only as part of deleting the account, and refuses to delete the account while that project exists. So neither a direct deletion nor the resource group's deletion can remove them. It reproduced in `eastus2`, `eastus`, and `swedencentral`, with every API version from `2024-10-01` to `2026-11-15-preview`, and with a minimal account that has no deployments, agents, or connections. Setting the account's `defaultProject` to another value is accepted but ignored, while a project that isn't the default deletes normally. The delete operations have no force or cascade option, and azd's own Foundry provider (`microsoft.foundry`) deletes in the same order and meets the same issue. Neither the template nor the hooks cause it.

Model deployments block the account's deletion as well (`CannotDeleteAccountWithDeployments`), which is why the `predown` hook deletes every model deployment before azd deletes the group.

### What is left

The limited-success message means the resource group and the listed Foundry accounts/projects remain, and the model-deployment queries returned no deployments. It does not guarantee that all charges have stopped: check Azure billing and hosted-agent usage. Other resources, deployments, failed queries, an empty list with the group still present, or an unrecognized azd error cause a nonzero exit instead. azd output is displayed after it finishes.

### What to do

- Check the listed resources and Azure billing, then run step 12 again later if the local azd environment is still available. Once the group is gone and azd succeeds, it prints `Deleted and purged rg-contoso-travel-NNNNNN.`
- Or delete the resource group in the Azure portal once Azure resolves it, then remove the local environment with `azd env remove contoso-travel-NNNNNN`. That deletes only the local files under `.azure/contoso-travel-NNNNNN/`, including the steps' saved outputs.
- Don't retry other deletion paths; the ones above were tested and fail the same way. A new environment gets a new random suffix and new resource names, so the leftover doesn't block another run.

[`infra/README.md`](../infra/README.md#teardown) describes the `predown` hook and the teardown sequence.
