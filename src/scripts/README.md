# .NET apps for the session steps

> **What do the numbered scripts call under the hood?** The logic of every step lives in a .NET 11 file-based app here: a single `.cs` file that `dotnet run --file` builds and runs, with no project file. The scripts in [`scripts/`](../../scripts/README.md) and the azd hooks in [`infra/hooks/`](../../infra/hooks/) call them in order; you rarely run them yourself.

| App | Used by | What it does | What it changes |
|---|---|---|---|
| [`validate-repo.cs`](validate-repo.cs) | 01 | `tools`, `config`, and `layout`: the tool versions, the settings in `azure.yaml`, `src/agent/eval.yaml`, and `infra/main.parameters.json`, and the repository layout and naming rules. | Nothing. |
| [`validate-questions.cs`](validate-questions.cs) | 01 | Checks the three question sets: sizes, levels, practice rows, no shared questions, test-only scenarios, and the portal prompts in [`data/portal-prompts.json`](../../data/portal-prompts.json). | Nothing. |
| [`validate-fixtures.cs`](validate-fixtures.cs) | 01 | Checks fixture IDs, dates, references, policy rules, receipt totals, currency conversion, and the receipt images. | Nothing. |
| [`generate-receipts.cs`](generate-receipts.cs) | You | Rebuilds the synthetic receipt images from the receipt JSON, with the fonts in [`assets/fonts/`](assets/fonts/). | Rewrites `data/fixtures/receipts/REC-*.png`. |
| [`preflight.cs`](preflight.cs) | `scripts/preflight`, 02, `preprovision` hook | Checks the toolchain, both sign-ins, the subscription, and the region's model catalog and quota, and that a subscription that runs on credits builds the images locally. | Nothing. |
| [`config-info.cs`](config-info.cs) | Most steps, `preprovision` and `postdeploy` hooks | Reads what a version label recorded in the azd environment and what a `.agent_configs` folder deploys, including its instruction SHA. | Nothing. |
| [`foundry-ready.cs`](foundry-ready.cs) | `postprovision` hook | Waits up to 10 minutes until the Foundry project's data plane accepts you. | Nothing. |
| [`agent-status.cs`](agent-status.cs) | Steps 08, 09, and 11, `postdeploy` hook | Reports the agent's latest and live versions and the Hosted Agent identity. | Nothing. |
| [`check-deployment.cs`](check-deployment.cs) | 03, `postup` hook | The deployment checks; prints `Deployment validation: READY` or `NOT READY`. | Nothing. |
| [`run-questions.cs`](run-questions.cs) | 04, 09 `generate` | Asks one agent version a question set through `azd ai agent invoke`. | Billable calls; saves answers and timings under `.azure/<environment>/questions/`. |
| [`run-agent-insights.cs`](run-agent-insights.cs) | 05 | Shows Insights history, or starts a run with `--run`; `--save` writes the findings without IDs. | `--run` starts a billable analysis. |
| [`build-scorecard.cs`](build-scorecard.cs) | 06 | A local check by default; `--apply` uploads the question sets, registers the locked scorecard from [`data/scorecard.json`](../../data/scorecard.json), and lets Rubric Evaluator draft one from v1's traces, then compares the two. | `--apply` creates datasets and two evaluators. |
| [`score-version.cs`](score-version.cs) | 07 `run` | Scores one agent version on the testing questions with the scorecard `src/agent/eval.yaml` pins, the locked one. | Billable evaluations; records them in `.azure/<environment>/scores/runs.jsonl`. |
| [`compare-scores.cs`](compare-scores.cs) | 07 `compare` | Builds the comparison tables from the recorded scoring runs: the versions, the climb (each version against the best so far, with a paired 95% bootstrap interval, the policy dimensions, and the cost per answer at the prices in [`data/model-prices.json`](../../data/model-prices.json)), and the scorecard dimensions. | Nothing in Azure; writes `.azure/<environment>/scores/summary.md` and `climb.svg`. |
| [`fine-tune-job.cs`](fine-tune-job.cs) | 09 | Reads saved `azd ai finetuning` output: a job's status, or the ID of the job submitted with a suffix. | Nothing. |
| [`optimize-request.cs`](optimize-request.cs) | 10 `submit` | Writes the Agent Optimizer request for one version, with the 24 practice questions. | Writes `src/agent/.eval-practice/` (ignored by git). |
| [`switch-agent-version.cs`](switch-agent-version.cs) | 11 `go-live`; 08, 09, and 11 after each deploy | Shows, or with `--apply` changes, which version the agent endpoint and the portal use. | `--apply` changes the endpoint's active version. |

Step 09 also runs [`src/training/trace-dataset.cs`](../training/trace-dataset.cs), which turns the teacher's traces into the review sheet (`transform`) and your review into the training and validation files (`curate`).

## Run an app

From the repository root, the same in bash and PowerShell:

```bash
dotnet run --file src/scripts/validate-fixtures.cs
dotnet run --file src/scripts/agent-status.cs -- --help
```

Arguments for the app go after `--`, and every app prints its options with `--help`. The first run of an app restores its packages and builds it; later runs reuse the build. Apps that call Azure use your Azure CLI sign-in (`az login`) and read the selected azd environment, so select it first with `azd env select contoso-travel-NNNNNN`. Most apps print one JSON line on stdout, or with `--query` only the named fields, and explain what they do on stderr; that is how the scripts read their results. The comment at the top of each file describes its output and exit codes.

## How the apps are built

- The directives at the top of each file pull in what it needs: `#:package` for NuGet packages, whose versions come from the central [`Directory.Packages.props`](../../Directory.Packages.props); `#:project` for [`ContosoTravel.Shared`](../shared/ContosoTravel.Shared/) and [`ContosoTravel.Agent.Tools`](../agent/ContosoTravel.Agent.Tools/); and `#:include` for shared sources.
- [`_common/`](_common/) holds the helpers most apps share: the azd environment (`AzdEnv`), running commands (`Cli`), console output and exit codes (`ConsoleOutput`), the Foundry project client (`Foundry`), and JSON Lines files (`JsonLines`).
- [`_lib/`](_lib/) holds the logic of the apps, one file per topic, without `#:` directives, so the test project compiles these files directly.
- The full `scripts/01-validate` builds every app with warnings treated as errors into the ignored `artifacts/validate/` folder. `dotnet build src/scripts/<app>.cs` compiles one app without running it.

## Test and debug

The tests for `_common/` (except `Foundry.cs`), `_lib/`, and `src/training/` are in [`tests/ContosoTravel.Tests/Scripts/`](../../tests/ContosoTravel.Tests/Scripts/) and [`tests/ContosoTravel.Tests/Training/`](../../tests/ContosoTravel.Tests/Training/). Run them with the rest of the solution:

```bash
dotnet test --solution ContosoTravel.slnx
```

To debug an app, open its file in VS Code with the C# Dev Kit, which supports file-based apps, and start it from there with the same arguments, from the repository root.
