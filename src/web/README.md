# Travel Concierge Portal

> **How can I see whether an agent change helped the user?**
>
> The Travel Concierge Portal replays the same requests against the active `contoso-travel` Hosted Agent and makes its decisions, tool evidence, version, latency, and token usage visible.

[`ContosoTravel.Web/`](ContosoTravel.Web/) is a Blazor Web App with Interactive Server rendering, built with Fluent UI Blazor 5 in a Swiss Modernism 2.0 style: the Inter font (bundled in `wwwroot/fonts/`), a 12-column grid, and a red accent. It runs in Azure Container Apps as the `web` service of [`azure.yaml`](../../azure.yaml).

| On screen | What it tells you |
|---|---|
| Hosted Agent runtime (header) | The agent, its active and latest version, model, configuration, and instruction SHA, with a **LIVE** tag once the lookup succeeded, or **UNAVAILABLE** and the reason. |
| Your trip | The four sample requests from [`data/portal-prompts.json`](../../data/portal-prompts.json), the request text, and the receipt fixtures to attach. |
| Decision banner | Booked (dry run), checked, reimbursable, blocked by policy, partly done, or not confirmed, worked out from what the tools returned rather than from the reply. |
| Travel recommendation | The agent's reply. |
| How your request was checked | Which deterministic tools ran, in order. |
| Policy review | The policy rules behind the decision, and gaps such as a booking that didn't go through or a missing policy check. |
| Service details | Agent, versions, model, configuration, instruction SHA, response ID, latency, and token usage. |

[`instructions/img/HERO-01.png`](../../instructions/img/HERO-01.png) shows the page after a review.

## How it works

- The portal sends each request to the agent's endpoint in the Foundry project (`{project}/agents/contoso-travel/endpoint/protocols/openai`) through the Responses API, with `store=false`. It never names a version, so the endpoint's active version answers ([`Services/FoundryProject.cs`](ContosoTravel.Web/Services/FoundryProject.cs), [`Services/ConciergeService.cs`](ContosoTravel.Web/Services/ConciergeService.cs)).
- On every page load and after every answer, it reads the agent, the endpoint's version selector, and the active version, and takes the model, configuration, and instruction SHA from that version's metadata or environment ([`Core/AgentRuntime.cs`](ContosoTravel.Web/Core/AgentRuntime.cs)). After a switch with step 11 `go-live`, reload the page and start a new request.
- The decision banner, tool timeline, and policy review come from `EvidenceSummarizer` in [`src/shared/ContosoTravel.Shared`](../shared/ContosoTravel.Shared/), which reads the tool calls and results in the raw response.
- `GET /healthz` answers without calling Foundry, for the Container Apps probes. `GET /api/health` looks up the runtime and returns it as JSON; step 03 reads it.
- Receipt images are served from the fixtures at `/receipts/<id>.png`. The build copies `data/fixtures/` and `data/portal-prompts.json` next to the app, in `bin/` locally and in `/app` in the image.

## Settings

| Variable | Purpose |
|---|---|
| `FOUNDRY_PROJECT_ENDPOINT` | Foundry project endpoint (required). `AZURE_AI_PROJECT_ENDPOINT` is accepted as a fallback. |
| `CONTOSO_AGENT_NAME` | Hosted Agent name; defaults to `contoso-travel`. |
| `CONTOSO_FIXTURES_DIR` | Fixture root; defaults to `fixtures/` next to the app, then the repository's `data/fixtures`. |
| `CONTOSO_PORTAL_PROMPTS_FILE` | Sample prompts; defaults to `portal-prompts.json` next to the app, then the repository's `data/portal-prompts.json`. |
| `CONTOSO_MODEL_DEPLOYMENT`, `CONTOSO_CONFIGURATION`, `CONTOSO_INSTRUCTION_SHA` | Shown when the active version records no model, configuration, or instruction SHA. |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Optional. When set, the portal exports traces and metrics to Azure Monitor with its credential, which needs **Monitoring Metrics Publisher**. |
| `AZURE_TOKEN_CREDENTIALS` | The credential `DefaultAzureCredential` uses: `ManagedIdentityCredential` in Azure, `AzureCliCredential` locally. |

In Azure, Bicep sets these on the container app and the app uses its system-assigned identity; see [Web app in `infra/README.md`](../../infra/README.md#web-app). `azure.yaml` declares no `env` for `web` on purpose, because `azd deploy web` would overwrite the Bicep settings with it. Authentication uses `DefaultAzureCredential`; the app stores no API keys.

## Run it locally

You need a deployed environment (setup's), your Azure CLI sign-in with the presenter roles that setup assigns, and the selected azd environment. From the repository root:

```bash
export FOUNDRY_PROJECT_ENDPOINT="$(azd env get-value FOUNDRY_PROJECT_ENDPOINT)"
export AZURE_TOKEN_CREDENTIALS=AzureCliCredential
dotnet run --project src/web/ContosoTravel.Web
```

```powershell
$env:FOUNDRY_PROJECT_ENDPOINT = azd env get-value FOUNDRY_PROJECT_ENDPOINT
$env:AZURE_TOKEN_CREDENTIALS = 'AzureCliCredential'
dotnet run --project src/web/ContosoTravel.Web
```

Open `http://localhost:5164` (the `http` profile in [`Properties/launchSettings.json`](ContosoTravel.Web/Properties/launchSettings.json), which also sets `ASPNETCORE_ENVIRONMENT=Development`). The local portal calls the same agent endpoint as the deployed one, so its reviews are billable model calls and change nothing else. Leave `APPLICATIONINSIGHTS_CONNECTION_STRING` unset locally. To debug, open `ContosoTravel.slnx` in your editor and start `ContosoTravel.Web` with the same two variables. If the header shows **UNAVAILABLE** with a sign-in error, see [A local run signs in with the wrong account](../../docs/troubleshooting.md#a-local-run-signs-in-with-the-wrong-account).

## Test

The page logic in `Core/` (runtime lookup, decision banner, policy lines, service details) is compiled into the test project, so the tests need neither ASP.NET Core nor Azure. From the repository root, in bash or PowerShell:

```bash
dotnet test --solution ContosoTravel.slnx
```

## Image

[`ContosoTravel.Web/Dockerfile`](ContosoTravel.Web/Dockerfile) publishes the app for `linux-x64` on the ASP.NET 11 image, listening on port 8080 as a non-root user. Its build context is the repository root (`docker.context: ../../..` in `azure.yaml`), limited by the allowlist [`Dockerfile.dockerignore`](ContosoTravel.Web/Dockerfile.dockerignore). `azd deploy web` builds it in the environment's container registry; [`scripts/README.md`](../../scripts/README.md#container-images-and-acr-tasks) covers building locally instead.

Speakers should follow the main [`instructions/`](../../instructions/README.md) and the numbered [`scripts/`](../../scripts/README.md) rather than running this app directly.
