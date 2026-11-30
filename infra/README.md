# Infrastructure

> **What does setup create in Azure, and who gets which role?** This folder holds the Azure template and its reference: the models setup deploys and the roles it assigns. You do not run anything here; the numbered scripts in [`scripts/`](../scripts/README.md) deploy it for you.

> **`scripts/` or `src/scripts/`?** The root [`scripts/`](../scripts/README.md) folder holds the shell entry points you run, one per step (`bash scripts/02-setup.sh`). [`src/scripts/`](../src/scripts/README.md) holds the application code those steps call; you rarely run it directly.

## Templates

- [`azure.yaml`](../azure.yaml) uses the `microsoft.foundry` provider, which creates the Foundry account and project, the model deployments below, the container registry, and monitoring.
- [`supplemental.bicep`](supplemental.bicep) adds the portal and the permissions the provider does not create. [`scripts/deploy-supplemental.sh`](../scripts/deploy-supplemental.sh) deploys it; setup calls it for you.

## Models and capacity

Setup deploys every model the session needs, so nobody waits on a manual deployment later.

| Deployment | Model | Capacity (thousand tokens per minute) | Used for |
|---|---|---:|---|
| `gpt-5.4` | `gpt-5.4` 2026-03-05 | 300 | v1, the optimizer's reasoning |
| `gpt-5.4-mini` | `gpt-5.4-mini` 2026-03-17 | 300 | Scorecard judge |
| `gpt-4.1-mini` | `gpt-4.1-mini` 2025-04-14 | 100 | Base for fine-tuning |
| `model-router` | `model-router` 2025-11-18 | 300 | v2 |
| `insights-judge` | `gpt-5.6-sol` 2026-07-09 | 500 | Agent Insights (reads every trace in the window, so it needs headroom) |

The fine-tuned `contoso-student` is deployed by step 09 on Developer tier. Preflight refuses to start if any core model lacks the quota above.

## RBAC

Roles are resolved by name during deployment so current Azure role-definition IDs are used. The setup principal must be able to create resources and role assignments.

The assignments follow the current [Microsoft Foundry RBAC guidance](https://learn.microsoft.com/azure/foundry/concepts/rbac-foundry?tabs=owner%2Cfoundry#built-in-roles) and [Agent Insights prerequisites](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights#prerequisites). See [`docs/troubleshooting.md`](../docs/troubleshooting.md) for rationale and recovery steps.

| Principal | Scope | Role | Capability validated |
|---|---|---|---|
| Signed-in presenter | Subscription or generated resource group | Owner, or equivalent resource-create plus role-assignment permissions | Provision the isolated environment and assign least-privilege runtime roles. |
| Signed-in presenter | Foundry account | Foundry Project Manager | Required for Hosted Agent Insights and project development workflows. |
| Signed-in presenter | Application Insights | Monitoring Reader | Read traces and monitoring evidence in the portal/query APIs. |
| Foundry project managed identity | Foundry account | Foundry User | Let Agent Insights resolve Hosted Agent data-plane metadata and run analysis. This matches the known-good reference deployment. |
| Foundry project managed identity | Provider-managed resources | Provider-assigned roles | Build and pull Hosted Agent images, invoke models, and connect platform telemetry. The Foundry provider owns these assignments. |
| Hosted Agent version identity | Foundry project/model access | Provider-assigned roles | Invoke configured models/tools. Each immutable version receives its platform identity and provider access. |
| Hosted Agent version identity | Application Insights | Monitoring Reader | Let Insights correlate/read the agent's monitoring evidence. |
| Hosted Agent version identity | Application Insights | Monitoring Metrics Publisher | Emit telemetry when Entra-based monitoring authorization is used. |
| FastAPI system-assigned identity | Foundry project | Foundry Agent Consumer | Invoke `contoso-travel` without broader development access. |
| FastAPI system-assigned identity | Foundry account | Foundry User | Read the endpoint version selector and immutable version metadata displayed by the demo surface. The Hosted Agent data plane evaluates `AIServices/agents/read` at the parent account scope. |
| FastAPI system-assigned identity | Session ACR | AcrPull | Pull the deployed web image from the explicitly configured RBAC-mode registry. |
| FastAPI system-assigned identity | Application Insights | Monitoring Metrics Publisher | Export FastAPI traces and metrics. |

The portal first deploys a public placeholder image with its system-assigned identity, then assigns these runtime roles. Only after that deployment completes does setup enable registry authentication with `identity: 'system'` and deploy the private portal image. `DefaultAzureCredential` selects the system-assigned identity without `AZURE_CLIENT_ID`. The identity is deleted with the Container App; recreating the app requires assigning roles to its new principal.

### Validation

- `scripts/preflight.sh` checks presenter authentication, subscription, model catalog, and core prerequisites before resource creation.
- `scripts/deploy-supplemental.sh` resolves role IDs and deploys runtime assignments idempotently.
- `scripts/03-check.sh` checks the five model deployments, the agent, web health, web identity assignments, and trace ingestion.
- Fine-tuning and evaluation commands use the signed-in presenter identity and the scoped Foundry roles established by setup; preflight stops when required access is unavailable.

Do not copy role GUIDs from the prototype. If a documented role cannot be resolved by name, setup stops rather than substituting a broader role silently.
