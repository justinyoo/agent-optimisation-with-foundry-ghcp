# Source

Implementation for the Contoso Travel Concierge and its continuous-improvement workflow, in .NET 11.

> This folder contains implementation internals. Speakers and attendees should run the documented workflow from [`../instructions/`](../instructions/README.md) using the numbered steps under [`../scripts/`](../scripts/README.md), rather than invoking source files directly.

| Folder | Purpose |
|---|---|
| [`agent/`](agent/README.md) | The Microsoft Foundry Hosted Agent in container mode: the Agent Framework host `ContosoTravel.Agent` (Responses protocol, port 8088), the deterministic tools, policy engine, and fixture loading in `ContosoTravel.Agent.Tools`, and the optimizer-ready configurations. |
| [`web/`](web/README.md) | The Travel Concierge Portal, a Blazor Web App that replays the same scenarios against whichever agent version is live. |
| [`shared/`](shared/ContosoTravel.Shared/) | `ContosoTravel.Shared`: the evidence summarizer behind the portal's decision banner, the question-set models and checks, the portal prompts, and JSON helpers. |
| [`scripts/`](scripts/README.md) | The .NET file-based apps that the numbered steps and the azd hooks call: question runner, scorecard builder, score comparison, Insights runner, deployment checks, and repository checks. |
| [`training/`](training/) | `trace-dataset.cs`, a file-based app that turns reviewed teacher answers into fine-tuning files (step 09). |
| [`../tests/`](../tests/ContosoTravel.Tests/) | `ContosoTravel.Tests`, xUnit v3 on Microsoft.Testing.Platform, for all of the above. |
| [`../data/fixtures/`](../data/fixtures/README.md) | Canonical runtime catalogs, traveler profiles, policy, receipts, and itineraries. |
| [`../scripts/`](../scripts/README.md) | The numbered steps, as bash and PowerShell scripts: validation, setup, scoring, optimization, routing, and cleanup. |

## Build and test

[`ContosoTravel.slnx`](../ContosoTravel.slnx) holds the four projects and the tests; the file-based apps in `scripts/` and `training/` build on their own with `dotnet run --file`. From the repository root, the same in bash and PowerShell:

```bash
dotnet build ContosoTravel.slnx
dotnet test --solution ContosoTravel.slnx
```

- [`global.json`](../global.json) selects the .NET SDK (11.0.100, rolling forward to later 11.0 feature bands) and the Microsoft.Testing.Platform runner for `dotnet test`.
- [`Directory.Build.props`](../Directory.Build.props) sets `net11.0`, nullable reference types, and implicit usings for every project.
- [`Directory.Packages.props`](../Directory.Packages.props) manages package versions centrally. They float within a major version (for example `3.*`, or `1.*-*` for packages that are still in preview), so a restore picks up new minor releases; CI lists the versions it resolved, and [`docs/technology-status.md`](../docs/technology-status.md) records the last verified set.
- The full `scripts/01-validate` builds the solution in Release, runs the tests, and builds every file-based app without warnings.

Each component's README describes how to run and debug it locally: the [agent](agent/README.md#run-it-locally), the [portal](web/README.md#run-it-locally), and the [apps](scripts/README.md#run-an-app).
