# Infrastructure

> **What does `azd up` create in Azure, and who gets which role?** This folder holds the Bicep that `azd provision` and `azd up` deploy with the core Bicep provider (`infra.provider: bicep` in [`azure.yaml`](../azure.yaml)): the Foundry account and project, the model deployments, the container registry, monitoring, the web portal on Azure Container Apps, and every role assignment. You do not run anything here; the numbered scripts in [`scripts/`](../scripts/README.md) run azd for you.

> **`scripts/` or `src/scripts/`?** The root [`scripts/`](../scripts/README.md) folder holds the shell entry points you run, one bash and one PowerShell script per step (`./scripts/02-setup.sh` or `./scripts/02-setup.ps1`). [`src/scripts/`](../src/scripts/README.md) holds the application code those steps call; you rarely run it directly.

## Files

| Path | Owner | Purpose |
|---|---|---|
| `main.bicep` | app | Subscription scope. Creates `rg-<environmentName>`, calls `resources.bicep` with `scope: rg`, and re-exports its outputs. |
| `main.parameters.json` | app + eject | azd bindings, the baseline model, and the ejected Foundry values, including the model `deployments`. |
| `resources.bicep` | app | Resource group scope. The ejected module calls, moved verbatim from the ejected `main.bicep` (only `scope:` removed), then the app modules and Azure Verified Modules (AVM). |
| `abbreviations.json` | azd | Standard azd name prefixes. Keeps the ejected `cog-` and `cr` values. |
| `modules/*.bicep` (the 14 files in the [eject record](#eject-record)) | eject | Unchanged eject output. Do not edit; re-eject instead. |
| `modules/platform-roles.bicep` | app | Presenter and Foundry project identity roles. |
| `modules/fetch-container-image.bicep` | app | Returns the existing web app's containers so re-provisioning keeps the deployed image. |
| `modules/web-lookups.bicep` | app | Reads the Application Insights connection string (secure output) and the registry permissions mode. |
| `modules/web-roles.bicep` | app | Web identity roles. |
| `hooks/*.sh`, `hooks/*.ps1` | app | azd hooks from `azure.yaml`, one bash and one PowerShell file each: `preprovision` (environment name, preflight, instruction SHA), `postprovision` (Foundry data plane ready), `agent-postdeploy` (record v1, the Hosted Agent identity's Monitoring Reader), `postup` (deployment check), and `predown` (delete the Foundry model deployments before azd down deletes the resource group; see [Teardown](#teardown)). |

Call chain (only `resources.bicep` calls app modules; app modules do not call each other):

```text
main.bicep                                    subscription scope: resource group rg-<environmentName>
└── resources.bicep                           resource group scope
    ├── modules/resources.bicep               ejected: Foundry account, model deployments, project, registry
    ├── modules/monitoring.bicep              ejected: Log Analytics, Application Insights, project connection
    ├── modules/platform-roles.bicep          presenter and project identity roles
    ├── avm/res/app/managed-environment:0.17.1  Container Apps environment
    ├── modules/fetch-container-image.bicep   current web image
    ├── modules/web-lookups.bicep             connection string, registry pull role name
    ├── avm/res/app/container-app:0.23.1      web-bootstrap (first provision only)
    ├── modules/web-roles.bicep               web identity roles
    └── avm/res/app/container-app:0.23.1      web
```

## Parameters

`main.parameters.json` binds azd environment values with `${NAME}` or `${NAME=default}`:

| Parameter | Value | Notes |
|---|---|---|
| `environmentName` | `${AZURE_ENV_NAME}` | Resource group `rg-<environmentName>` and the `azd-env-name` tag. |
| `location` | `${AZURE_LOCATION}` | |
| `principalId`, `principalType` | `${AZURE_PRINCIPAL_ID}`, `${AZURE_PRINCIPAL_TYPE}` | The signed-in account, filled in by azd. Gets the presenter roles. |
| `foundryProjectName` | `${AZURE_AI_PROJECT_NAME=${AZURE_ENV_NAME}}` | |
| `resourceTokenSalt` | `${AZD_RESOURCE_TOKEN_SALT=${AZURE_ENV_NAME}}` | Same default as the `microsoft.foundry` provider, so names match the ones it would create. |
| `webExists` | `${SERVICE_WEB_RESOURCE_EXISTS=false}` | azd sets the variable before every provision ([image upsert](#web-app)). |
| `contosoConfiguration` | `${CONTOSO_CONFIGURATION=baseline}` | Web setting `CONTOSO_CONFIGURATION`. |
| `contosoInstructionSha` | `${CONTOSO_INSTRUCTION_SHA}` | Web setting `CONTOSO_INSTRUCTION_SHA`; not set while empty. |
| `modelDeploymentName` | `gpt-5.4` | Baseline model deployment; must be one of `deployments`. |
| `deployments` | five entries | See [Models and capacity](#models-and-capacity). |
| `includeAcr`, `monitoringMode` | `true`, `create` | Ejected values the app modules rely on: the web pulls from this registry and logs to this monitoring. |
| Network parameters | off | Ejected defaults: public account, no virtual network. |

## Outputs

azd saves every output to the environment (`azd env get-values`). No output carries a secret.

| Output | Value | Read by |
|---|---|---|
| `AZURE_RESOURCE_GROUP`, `AZURE_FOUNDRY_RESOURCE_GROUP` | `rg-<environmentName>` | azd, Foundry extensions, scripts |
| `AZURE_AI_ACCOUNT_NAME`, `AZURE_AI_PROJECT_NAME`, `AZURE_AI_PROJECT_ID` | `cog-<token>`, the project name, the project resource ID | Foundry extensions, scripts |
| `FOUNDRY_PROJECT_ENDPOINT` | `https://cog-<token>.services.ai.azure.com/api/projects/<project>` | `azd ai` commands, scripts, web |
| `AZURE_OPENAI_ENDPOINT` | `https://cog-<token>.openai.azure.com/` | Foundry extensions |
| `AZURE_CONTAINER_REGISTRY_ENDPOINT`, `AZURE_CONTAINER_REGISTRY_RESOURCE_ID` | `cr<token>.azurecr.io`, the registry resource ID | azd remote builds (agent and web), agents extension |
| `AZURE_AI_PROJECT_ACR_CONNECTION_NAME` | `cr<token>-conn` | agents extension |
| `AZURE_APPLICATION_INSIGHTS_RESOURCE_ID`, `AZURE_APPLICATION_INSIGHTS_APP_ID`, `AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID` | monitoring resource IDs and app ID | scripts |
| `AZURE_AI_PROJECT_APPINSIGHTS_CONNECTION_NAME` | `azd-appinsights-<hash>` | Foundry extensions |
| `AZURE_FOUNDRY_NETWORK_MODE`, `AZURE_FOUNDRY_MANAGED_ISOLATION_MODE`, `AZD_FOUNDRY_MONITORING_MODE`, `AZD_MONITORING_PRIVATE_LINK_SCOPE_ID` | `none`, empty, `create`, empty | Foundry extensions |
| `AZURE_AI_MODEL_DEPLOYMENT_NAME` | `modelDeploymentName` (`gpt-5.4`) | agent settings in `azure.yaml` |
| `AZURE_CONTAINER_APPS_ENVIRONMENT_ID`, `AZURE_CONTAINER_APPS_ENVIRONMENT_NAME` | `cae-<token>` | scripts |
| `AZURE_RESOURCE_WEB_ID`, `SERVICE_WEB_NAME` | the web app resource ID, `web` | checks |
| `WEB_URL` | `https://web.<environment domain>` | setup summary, checks |

The first 18 rows keep the names of the ejected template. There is no `AZURE_AI_PROJECT_ENDPOINT` (use `FOUNDRY_PROJECT_ENDPOINT`), no `AZURE_CONTAINER_REGISTRY_NAME` (take the last segment of `AZURE_CONTAINER_REGISTRY_RESOURCE_ID`), and no `APPLICATIONINSIGHTS_CONNECTION_STRING`.

## Names and tags

- Resource group `rg-<environmentName>`. Every resource gets the tags `azd-env-name: <environmentName>` and `product: Contoso Travel Concierge`. The web app also gets `azd-service-name: web`, which is how `azd deploy web` finds it.
- The Foundry account (`cog-<token>`), the registry (`cr<token>`), and the Container Apps environment (`cae-<token>`) share one token, `uniqueString(subscription().id, resourceGroup().id, location, resourceTokenSalt)`, the formula of the ejected `modules/resources.bicep`. The azd scaffold uses the same formula without the salt; the salt keeps every suffix equal and every name identical to what the `microsoft.foundry` provider would create. The ejected monitoring module uses its own token for `log-<token>` and `appi-<token>`.
- The Container App and its container are named `web`, after the `azure.yaml` service.

## Web app

The portal runs as Container App `web` in the Consumption workload profile with a system-assigned identity: external HTTPS ingress on port 8080 (`allowInsecure: false`), single revision mode, sticky sessions (Blazor Server keeps each browser's circuit on one replica), one replica, 0.5 vCPU and 1 GiB. It pulls its image from the shared registry with that identity (`registries[].identity: 'system'`).

**Bootstrap.** Container Apps builds the registry credential as soon as `registries` is set, even for a public image, and a new identity has no pull role yet. Created in one step, the app stays `InProgress` with `FetchingKeyVaultSecretFailed ... 401` until the operation expires after about 20 minutes. So the first provision calls the same AVM module twice: `web-bootstrap` creates the app without `registries` (public placeholder, no settings), `web-roles` assigns the roles to its new identity, and `web` adds the registry, the settings, and the secret. Later provisions skip the bootstrap.

**Image upsert.** azd sets `SERVICE_WEB_RESOURCE_EXISTS` before every provision. When the app exists, `fetch-container-image.bicep` returns its current image and `web` keeps it, so re-provisioning never undoes `azd deploy web`. Until the first deploy the app runs `mcr.microsoft.com/dotnet/samples:aspnetapp`, which listens on 8080 like the portal, so the target port never changes.

**Settings.** Bicep owns the container's environment variables:

| Variable | Value |
|---|---|
| `FOUNDRY_PROJECT_ENDPOINT` | The project endpoint |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Container App secret `appinsights-connection-string` |
| `AZURE_TOKEN_CREDENTIALS` | `ManagedIdentityCredential`, so `DefaultAzureCredential` uses only the system-assigned identity |
| `CONTOSO_AGENT_NAME` | `contoso-travel` |
| `CONTOSO_CONFIGURATION` | `contosoConfiguration` (default `baseline`) |
| `CONTOSO_INSTRUCTION_SHA` | `contosoInstructionSha`; not set while empty |
| `CONTOSO_MODEL_DEPLOYMENT` | `modelDeploymentName` (`gpt-5.4`) |
| `CONTOSO_FIXTURES_DIR` | `/app/fixtures` |
| `CONTOSO_PORTAL_PROMPTS_FILE` | `/app/portal-prompts.json` |

- The portal image must put the fixtures and the sample prompts at these two paths.
- The connection string is not an output: `web-lookups.bicep` returns it as a secure output, and the AVM module declares `secrets[].value` secure, so it stays out of deployment history, outputs, and the azd environment.
- `azd deploy web` merges any `env` that `azure.yaml` declares for the service into the container, overriding same-named values, so keep `env` out of the `web` service in `azure.yaml`.
- Startup, readiness, and liveness probes call `GET /healthz` on port 8080. The portal serves it without calling Foundry, and the placeholder image `mcr.microsoft.com/dotnet/samples:aspnetapp` answers it with `200 Healthy`, so the probes work before the first `azd deploy web`. Never probe `/api/health`; it calls Foundry.

## Models and capacity

Setup deploys every model the session needs, so nobody waits on a manual deployment later. The deployments are declared once, in `main.parameters.json` (`deployments`); with `infra.provider: bicep`, a `deployments` list in `azure.yaml` is not applied. Change models there, then run `azd provision`.

| Deployment | Model | Capacity (thousand tokens per minute) | Used for |
|---|---|---:|---|
| `gpt-5.4` | `gpt-5.4` 2026-03-05 | 300 | v1, the optimizer's reasoning |
| `gpt-5.4-mini` | `gpt-5.4-mini` 2026-03-17 | 300 | Scorecard judge |
| `gpt-4.1-mini` | `gpt-4.1-mini` 2025-04-14 | 100 | Base for fine-tuning |
| `model-router` | `model-router` 2025-11-18 | 300 | v2 |
| `insights-judge` | `gpt-5.6-sol` 2026-07-09 | 500 | Agent Insights (reads every trace in the window, so it needs headroom) |

All use the `GlobalStandard` SKU. `modelDeploymentName` names the baseline deployment (`gpt-5.4`); it becomes `AZURE_AI_MODEL_DEPLOYMENT_NAME`, which the agent uses when its configuration names no model. The fine-tuned `contoso-student` is deployed by step 09 on Developer tier. Preflight refuses to start if any core model lacks the quota above.

## RBAC

Roles are resolved by name: the app role modules call `roleDefinitions('<role name>').id` at deployment time, so no role GUID appears in app modules, and a role name that no longer resolves fails the deployment instead of silently falling back to a broader role. Assignment names are `guid(<scope ID>, <principal ID>, '<role name>')`. The ejected modules keep the assignments they were generated with, including their built-in role IDs.

The assignments follow the current [Microsoft Foundry RBAC guidance](https://learn.microsoft.com/azure/foundry/concepts/rbac-foundry?tabs=owner%2Cfoundry#built-in-roles) and [Agent Insights prerequisites](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights#prerequisites). See [`docs/troubleshooting.md`](../docs/troubleshooting.md) for recovery steps.

| Principal | Scope | Role | Created by | Why |
|---|---|---|---|---|
| Presenter (signed-in account) | Subscription or the resource group | Owner, or resource-create plus role-assignment rights | Prerequisite | Provision the environment and assign the roles below. Also covers remote builds and pushes to the registry in its default `LegacyRegistryPermissions` mode. |
| Presenter | Foundry account | Foundry Project Manager | `platform-roles.bicep` | Deploy the Hosted Agent, run Agent Insights, and use project development workflows. |
| Presenter | Application Insights | Monitoring Reader | `platform-roles.bicep` | Read traces in the portal and through the query APIs. |
| Foundry project identity | Foundry account | Foundry User | `platform-roles.bicep` | Let Agent Insights resolve Hosted Agent data-plane metadata and run analysis. |
| Foundry project identity | Application Insights | Monitoring Reader | `platform-roles.bicep` | Let Agent Insights read the agent's traces. |
| Foundry project identity | Container registry | AcrPull | Ejected `acr.bicep` | Pull the Hosted Agent image. |
| Foundry account identity | Application Insights | Monitoring Reader | `platform-roles.bicep` | Kept from the known-good deployment, where Agent Insights also read monitoring evidence with the account identity. |
| Hosted Agent identity | Application Insights | Monitoring Reader | `agent-postdeploy` hook | Let Agent Insights correlate the agent's monitoring evidence, as in the known-good deployment. Model calls and telemetry work without any assignment. The identity exists only after the first agent deploy, so a hook assigns it by role name. |
| Web identity | Foundry project | Foundry Agent Consumer | `web-roles.bicep` | Invoke `contoso-travel` without broader development access. |
| Web identity | Foundry account | Foundry User | `web-roles.bicep` | Read the endpoint version selector and immutable version metadata; the Hosted Agent data plane checks `AIServices/agents/read` at the account. |
| Web identity | Container registry | AcrPull, or Container Registry Repository Reader when the registry uses `AbacRepositoryPermissions` | `web-roles.bicep` | Pull the portal image. |
| Web identity | Application Insights | Monitoring Metrics Publisher | `web-roles.bicep` | Export traces and metrics with Entra ID authentication. |

- The project identity's principal ID is only known during deployment, so its assignment names use the project resource ID instead.
- The web identity's principal ID is a module parameter, taken from the bootstrap on the first provision and from the existing app later. A recreated app gets a new principal and new assignments instead of `RoleAssignmentUpdateNotPermitted`; the old assignments remain with an unknown principal and can be deleted by ID.
- `DefaultAzureCredential` selects the system-assigned identity without `AZURE_CLIENT_ID`. The identity is deleted with the Container App.

### Validation

- `scripts/preflight` (`.sh` or `.ps1`) checks sign-in, the subscription, the model catalog, and quota before anything is created, and that a subscription that runs on credits builds the images locally.
- `scripts/03-check` (`.sh` or `.ps1`) checks the five model deployments, the agent, web health, and the web identity's assignments, and shows recent trace counts (informational; they never fail the check).
- Fine-tuning and evaluation commands use the presenter's identity and the roles above; preflight stops when required access is unavailable.

Do not copy role GUIDs into app modules.

## Troubleshooting provisioning

- **`Failed to obtain the resource body, because the resource is currently in a 'Failed' provisioning state`.** A `Failed` web app blocks every later provision. Delete it and provision again; `SERVICE_WEB_RESOURCE_EXISTS` becomes `false`, so the bootstrap runs again:

  ```bash
  # zsh/bash
  az containerapp delete -n web -g <resource-group> --yes
  azd provision
  ```

  ```powershell
  # PowerShell
  az containerapp delete -n web -g <resource-group> --yes
  azd provision
  ```

- **`FetchingKeyVaultSecretFailed ... ACR token exchange endpoint returned error status: 401`** in the web app's system logs. The identity cannot pull: its pull role is missing or still propagating, `registries` was set before the role existed (what the bootstrap prevents), or the registry rejects ARM-audience tokens (`az acr config authentication-as-arm show -r <registry>` must report `enabled`). Container Apps retries for about 20 minutes, then leaves the app `Failed`; recover as above.
- **`azd provision --preview` shows no web app changes and no role assignments.** What-if cannot evaluate nested deployments whose parameters are only known during deployment, and azd's summary leaves out role assignments. The preview also does not refresh `SERVICE_WEB_RESOURCE_EXISTS`; it uses the stored value, which is still `false` after the first provision.
- **Deploying this template outside azd** against an existing app with `webExists=false` runs the bootstrap and resets the image to the placeholder.

## Teardown

`scripts/12-teardown` runs `azd down --force --purge`. Before azd deletes anything, the `predown` hook ([`hooks/predown.sh`](hooks/predown.sh), [`hooks/predown.ps1`](hooks/predown.ps1)) deletes the model deployments of every Foundry account in the resource group. Azure does not delete an account that still has model deployments (`CannotDeleteAccountWithDeployments`), not even as part of its resource group; azd's own Foundry provider (`microsoft.foundry`) deletes them first for the same reason, and the core Bicep provider doesn't, hence the hook. The hook refuses environments outside `contoso-travel-NNNNNN` and groups other than `rg-<environment>`, lists the accounts in the group (so it also works when a first provision failed before it recorded outputs), waits for each deletion, and treats a missing account or group as nothing left to delete, so it is safe to run again. azd then deletes the group: the web app, Container Apps environment, registry, monitoring, and role assignments go, and `--purge` force-deletes the Log Analytics workspace and purges soft-deleted accounts.

**Known platform issue (November 2026): the Foundry account and its default project can stay behind.** Azure deletes a default project only together with its account (`CannotDeleteDefaultProject`), and can refuse to delete the account while the project exists (`CannotDeleteResource`). The resource group deletion can time out and roll back. Deleting deployments or unsetting `defaultProject` did not resolve this in the tested minimal account. Remaining resources or hosted-agent usage may incur costs; check Azure billing.

`scripts/12-teardown` says up front that deletion can take up to an hour; it displays azd output once the command finishes. If the group survives, it lists resource IDs and verifies that all remaining accounts are Foundry AIServices accounts with no model deployments. Only when no other resources remain and azd succeeded or reported the recognized default-project timeout does it exit 0 with a **limited success** warning. The group is not deleted. Other failures, failed checks and remaining deployments exit nonzero. Check billing and retry cleanup later, or delete the group in the Azure portal once Azure resolves the issue.

## Eject record

The 14 ejected modules come from the Foundry extensions' eject:

- Command: `azd ai project add --infra=bicep --no-prompt`, run in an empty folder after `azd env new`, with an `azure.yaml` that declares the `ai-project` service (`host: azure.ai.project`) and a docker-mode Hosted Agent, and `infra.provider: microsoft.foundry`.
- Versions: azd 1.40.0, `azure.ai.agents` 1.2.0, `azure.ai.projects` 1.1.1, Bicep 0.49.2 (2026-11-30).
- Changed after the eject: `main.bicep` split into `main.bicep` and `resources.bicep` (module calls, variables, and outputs moved verbatim; `resourceGroupName` and `tags` replaced by the azd conventions); `main.parameters.json` gained the azd bindings, the app values, and the real model list; `abbreviations.json` replaced by the standard azd file; `infra/.azd-foundry` (a `microsoft.foundry` provider marker) not copied.
- Kept as ejected so a re-eject diffs cleanly: every module, including the ones this configuration does not use (network isolation, registry reuse, `foundry-project-identity.bicep`), and the Premium registry SKU.
- Hashes are SHA-256 of the content with LF line endings; a Windows eject writes CRLF.

| File | SHA-256 (LF) |
|---|---|
| `modules/acr-pull-role-assignment.bicep` | `9013fa18e2a1b1b774f505731544f606d1ac4f3388947c46d853266a26df451e` |
| `modules/acr.bicep` | `e19c573fc2cc3fb598a70d2e80a821d9bb69adf6a7ac125e191f8d7ea05f4740` |
| `modules/container-registry.bicep` | `f2ca487e8e216409860779ef12363f62698940f4ff75441f3e7ece7a0abff149` |
| `modules/foundry-project-identity.bicep` | `3f7812d04968fb58c1a001f15929a9a23ec56172991dc7fa90e98fcf7dc6eb67` |
| `modules/foundry-project.bicep` | `049d5003d961525c787ed6e1d3af531b4308a67e5e9f1b90afb218d9091742d7` |
| `modules/monitor-private-link.bicep` | `cafbf52bb92004a1b3b5fd4a9d08ca2d1071b009b944fde10673fb029b668b76` |
| `modules/monitoring-connection.bicep` | `a2047ec9c7434aef90e70ec84fd54e9e20b45efe5482be5228ad402303c95854` |
| `modules/monitoring-resync.bicep` | `878dfabb04dcf54ce9d21eaeefa518f1e0e9ba99af96b533e75b125f9ca6c98a` |
| `modules/monitoring.bicep` | `60e13faea3f8e1f611d6f862b85105b0edfceabc93b34398174db0c5f129455e` |
| `modules/network-approver-role-assignment.bicep` | `dc9e2e211d6e93d7a9f543c65cfd63a0fd8bc5d4b04bc63d9d7cd5da4e4e0f9b` |
| `modules/network.bicep` | `061b66f5e33ce63b5bef772d6632c4ef6f711d8f23cab05126c694da2559936a` |
| `modules/private-endpoint-dns.bicep` | `93107e8bbab33ef482bcd72648e4d3c90b772973e5e623dd90cbfc2c277125d1` |
| `modules/resources.bicep` | `b27632075eb2c49a89ea09a77f0de95be795701260cf0839cfc0885215b7739b` |
| `modules/subnet.bicep` | `7549e8ba59f2bccfda00d2889e2888462d0c9cf95b7234d18bc8284851620c82` |
| `main.bicep` (ejected; split) | `d1ebaff338557d06facbf3fc2f6b09d5a37b50fd939349c23f42e47ec78647dd` |
| `main.parameters.json` (ejected; replaced) | `a1afbd54e4dd08b0b74725c3d33336b51dc3550c2fbebd9e34e9c18eb881fc8f` |
| `abbreviations.json` (ejected; replaced) | `457d50a6a4411668863527e8b0d5e17e682d57fa468d932d493246179afd8ec7` |
| `abbreviations.json` (this folder: azd's `cli/azd/resources/scaffold/base/abbreviations.json`, Azure/azure-dev `134dd04`) | `80a69ddf536c2324fc207c9b73825729b030a139230a9c2075cd1913b6bee778` |

Hash the modules from the repository root:

```bash
# zsh/bash
for f in infra/modules/*.bicep; do printf '%s  %s\n' "$(tr -d '\r' < "$f" | sha256sum | cut -d' ' -f1)" "$f"; done
```

```powershell
# PowerShell
Get-ChildItem infra/modules/*.bicep | ForEach-Object {
  $bytes = [Text.Encoding]::UTF8.GetBytes(((Get-Content -Raw $_) -replace "`r`n", "`n"))
  '{0}  {1}' -f [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLower(), $_.Name
}
```

### Re-eject and compare

1. Run `azd extension update --all`, then eject again the same way in an empty folder. The eject refuses to run in an `infra/` folder that has files but no `main.bicep`.
2. Hash the new modules and diff every file that changed against `modules/`. Compare the new `main.bicep` module calls, variables, and outputs with `resources.bicep`, its parameters with `main.bicep`, and its `main.parameters.json` values with this one. Check that every `abbrs.*` key the ejected modules use still has the same value in `abbreviations.json`.
3. Copy the changed modules, port changed calls, parameters, and outputs, update the hashes above, then run `az bicep build --file infra/main.bicep` and `azd provision --preview`.
