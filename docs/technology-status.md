# Technology status

The capability and model status below was last verified against current Microsoft documentation and a live learner-selected subscription in **East US 2 (`eastus2`)** on **October 6, 2026**. The toolchain and package versions were verified on **November 30, 2026**. Preview and rollout status can change; presenters must rerun preflight and verify the target tenant before recording or delivery.

| Capability | Status at verification | Use in this session |
|---|---|---|
| GitHub Copilot Agent mode | Generally available; Copilot license required | Demo 1 build workflow, Demo 2 engineering changes, Demo 3 optimizer orchestration. |
| Microsoft Foundry Skill | Supported coding-agent workflow content; no separate service lifecycle label | Deployment, evaluation, tracing, RBAC, and optimizer guidance. |
| Foundry Toolkit for VS Code | Active extension; current optimizer workflow requires a recent/pre-release version | Agent/project inspection and optional visual review in Demos 1 and 3. |
| [Microsoft Learn MCP Server](https://learn.microsoft.com/en-us/training/support/mcp) | Current hosted MCP documentation service; current page has no preview banner | Authoritative documentation grounding during build and presenter rebuild. |
| [Foundry MCP Server](https://learn.microsoft.com/en-us/azure/foundry/mcp/get-started) | **Preview** | Live Foundry model/project/resource discovery and preflight. Agent Optimizer execution uses the Foundry Skill and azd instead. |
| [Foundry Hosted Agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents) | Current production capability; individual protocols can have separate preview status | Core `contoso-travel` runtime in container mode, immutable versions, endpoint rerouting, and rollback. |
| Responses API and Agent Framework | Current recommended hosted-agent implementation path | Agent orchestration and deterministic tool calls in all demos; the .NET agent uses the Foundry hosting package. |
| Application Insights and OpenTelemetry | Generally available platform components | Traces, tool evidence, version correlation, and Insights input. |
| Insights in Foundry | **Public preview** | Act 2: groups v1's traces into findings that feed the scorecard. |
| [Rubric Evaluator](https://learn.microsoft.com/en-us/azure/foundry/concepts/evaluation-evaluators/rubric-evaluators) | **Preview** | Act 3: scorecard drafted from v1's traces, reviewed, then used unchanged for every version. |
| [Model Router](https://learn.microsoft.com/en-us/azure/foundry/openai/concepts/model-router) | Generally available; underlying model availability remains regional | Act 3 lever v2: the router picks a model per request. |
| [`gpt-4.1-mini` fine-tuning](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/fine-tuning) | Live East US 2 catalog: Legacy, Responses/Agents v2 support, `globalFineTune` and `devTierFineTune`, retirement April 14, 2027 | Act 3 lever v2-alt: supervised student base through the December 2026 delivery. Revalidate immediately before training. |
| Foundry Fine Tuning azd extension | `azure.ai.finetune` `0.0.17-preview`; output and config contracts remain preview | Submit, inspect, and deploy the v2-alt student. |
| Synthetic and traces-to-dataset generation | Rollout and regional availability vary; verify the target tenant | Optional acceleration for Demo 2 data curation; versioned manual provenance remains the fallback. |
| [Agent Optimizer](https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/quickstart-optimize-hosted-agent) | Generally available | Act 4: proposes instruction changes from practice questions; a person reviews, retests, and promotes v3. |
| Azure Container Apps | Generally available | Hosts the Blazor portal, which replays the same scenarios across sequential agent versions. |

## Delivery rule

Never change labels merely to match a slide. Update this table, recordings, screenshots, and presenter notes from authoritative documentation and observed tenant capability together.

## Toolchain

Verified on November 30, 2026 on a Windows machine, with `dotnet --version`, `az version`, `az bicep version`, `azd version`, `azd extension list --installed`, and `pwsh --version`. `scripts/01-validate` checks every minimum below.

| Tool | Verified | Minimum | Set in |
|---|---|---|---|
| .NET SDK | 11.0.100 | 11.0.100, rolling forward to later 11.0 feature bands | [`global.json`](../global.json) |
| Azure CLI | 2.93.0 | 2.93.0 | `src/scripts/validate-repo.cs` |
| Bicep CLI | 0.49.2 | None; `az bicep build` installs it when needed, and azd uses its own | |
| Azure Developer CLI | 1.40.0 | 1.40.0 | [`azure.yaml`](../azure.yaml) `requiredVersions.azd` |
| azd extension `azure.ai.agents` (Foundry agents) | 1.2.0 | 1.2.0 | `azure.yaml` `requiredVersions.extensions` |
| azd extension `azure.ai.projects` (Foundry Projects) | 1.1.1 | 1.1.1 | `azure.yaml` `requiredVersions.extensions` |
| azd extension `azure.ai.finetune` (Foundry Fine Tuning, preview) | 0.0.17-preview | 0.0.17-preview | `azure.yaml` `requiredVersions.extensions` |
| PowerShell | 7.7.0 | 7.6, required on Windows | `#Requires -Version 7.6` in every `.ps1` |

The other azd extensions on the verification machine (`azure.ai.connections`, `azure.ai.inspector`, `azure.ai.routines`, `azure.ai.skills`, `azure.ai.toolboxes`, and `microsoft.foundry`) are not required. The Dev Container uses the `mcr.microsoft.com/devcontainers/dotnet:3-11.0` image with the latest Azure CLI (with Bicep), azd, GitHub CLI, PowerShell, and Node.js LTS features; its setup installs or updates the required azd extensions and runs `scripts/01-validate --quick`.

## NuGet packages

[`Directory.Packages.props`](../Directory.Packages.props) lets package versions float within a major version: `N.*` takes the latest stable release of major N, and `N.*-*` also takes previews, for packages that are still in preview. Every restore can therefore resolve newer versions than the ones below. CI lists what each run resolved (`dotnet package list --include-transitive`), and a weekly CI run catches a new release that breaks the build or the tests.

Resolved on November 30, 2026 with `dotnet package list --project ContosoTravel.slnx` after a restore, and with `dotnet package list --file` for the file-based apps:

| Package | Requested | Resolved | Used by |
|---|---|---|---|
| `Microsoft.Agents.AI.Foundry.Hosting` | `1.*-*` | 1.28.0-preview.261106.1 | Agent host (Foundry hosting for Agent Framework) |
| `Microsoft.Agents.AI` (Agent Framework) | transitive | 1.28.0 | Agent host |
| `Microsoft.Agents.AI.Foundry` | transitive | 1.28.0-preview.261106.1 | Agent host |
| `Azure.AI.AgentServer.Core`, `Azure.AI.AgentServer.Responses` | transitive | 1.0.0-beta.30, 1.0.0-beta.9 | Agent host |
| `Azure.AI.Projects` | `3.*` | 3.0.0; the agent host gets 3.0.0-beta.5 through the hosting package | Portal, session apps, agent host |
| `OpenAI` | `2.*` | 2.15.0; the agent host gets 2.14.0 through the hosting package | Session apps, agent host |
| `Azure.Identity` | `1.*` | 1.21.0 | All |
| `Microsoft.Extensions.AI` | `11.*` | 11.0.1 | Agent tools |
| `Microsoft.FluentUI.AspNetCore.Components` | `5.*` | 5.1.0 | Portal |
| `Azure.Monitor.OpenTelemetry.AspNetCore` | `1.*` | 1.6.0 | Portal |
| `YamlDotNet` | `18.*` | 18.1.0 | Agent tools, session apps |
| `System.CommandLine` | `3.*` | 3.0.0 | Session apps |
| `SkiaSharp`, `SkiaSharp.NativeAssets.Linux.NoDependencies` | `4.*` | 4.157.0 | `src/scripts/generate-receipts.cs` |
| `xunit.v3` | `4.*` | 4.0.3 | Tests (Microsoft.Testing.Platform) |

## Recording model plan

Live quota check against the learner-selected subscription in East US 2 on October 6, 2026. Setup deploys every model below; the capacity column is what [`infra/main.parameters.json`](../infra/main.parameters.json) requests.

| Role | Deployment | Model/version | Lifecycle | Capacity deployed | Remaining quota at check | Earliest model-level retirement |
|---|---|---|---|---:|---:|---|
| v1 and optimizer reasoning | `gpt-5.4` | `gpt-5.4` `2026-03-05` | Generally available | 300 | 12,697 | September 2, 2027 |
| Scorecard judge | `gpt-5.4-mini` | `gpt-5.4-mini` `2026-03-17` | Generally available | 300 | 38,199 | September 21, 2027 |
| Insights judge | `insights-judge` | `gpt-5.6-sol` `2026-07-09` | Generally available | 500 | 750 | January 11, 2028 |
| v2 | `model-router` | `model-router` `2025-11-18` | Generally available | 300 | 11,439 | May 20, 2027 |
| v2-alt base | `gpt-4.1-mini` | `gpt-4.1-mini` `2025-04-14` | Legacy; `globalFineTune` and `devTierFineTune` | 100 | 449,610 (500 fine-tuning units) | April 14, 2027 |

Quota is subscription-specific and can change after this check. Preflight (`scripts/preflight`, which setup and the `preprovision` hook run) is the source of truth before every rebuild or recording. `gpt-4.1-mini` is intentionally accepted for the December 2026 delivery because it remains supported until April 14, 2027. `gpt-oss` models are intentionally excluded from this session.
