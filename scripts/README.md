# Session scripts

> **Which script do I run next, and what will it change?** The scripts are numbered in the order you use them. Each step is a bash script and a PowerShell script that do the same thing. Each one prints its options with `--help` (bash) or `-Help` (PowerShell), tells you what to run next, and can be run again safely.

```text
Make it work                01 validate -> 02 setup -> 03 check
Understand where it struggles   04 run questions -> 05 insights
Make it better              06 scorecard -> 07 score v1
                            08 model router (v2)   -> 07 score v2
                            09 fine-tune (v2-alt)  -> 07 score v2-alt (optional)
Make it scale               10 optimize -> 11 promote (v3)     -> 07 score v3
                            11 promote tools (v3-tools)        -> 07 score v3-tools
                            10 optimize again -> 11 promote (v4) -> 07 score v4 -> 07 compare
Clean up                    12 teardown
```

Run every script from the repository root: `./scripts/02-setup.sh` in zsh or bash, or `./scripts/02-setup.ps1` in PowerShell 7. The models setup deploys and who needs which role are described in [`infra/README.md`](../infra/README.md).

> **`scripts/` or `src/scripts/`?** This root `scripts/` folder holds the shell entry points you run, one per step. [`src/scripts/`](../src/scripts/README.md) holds the .NET apps those steps call; you rarely run them directly.

## Scripts

| Step | bash | PowerShell | Changes in Azure | What it does |
|---:|---|---|---|---|
| 01 | [`01-validate.sh`](01-validate.sh) | [`01-validate.ps1`](01-validate.ps1) | Nothing | Checks the tools, the `azure.yaml`, `eval.yaml`, and `main.parameters.json` settings, the repository layout and naming rules, the question sets and fixtures, a Release build and the tests of `ContosoTravel.slnx`, a warning-free build of every .NET app, the syntax of every bash and PowerShell script, and `infra/main.bicep`. `--quick` (`-Quick`) skips the builds and tests, and `--skip-tools` (`-SkipTools`), for CI only, skips the Azure CLI, azd, extension, and PowerShell version checks. Setup runs it for you. |
| 02 | [`02-setup.sh`](02-setup.sh) | [`02-setup.ps1`](02-setup.ps1) | Creates billable resources | Signs you in if needed, proposes your current subscription and `eastus2`, runs preflight, creates the azd environment `contoso-travel-NNNNNN`, and runs `azd up`: five model deployments, monitoring, the container registry, Hosted Agent v1, and the portal. Prints the Web URL and keeps a log in `.azure/<environment>/setup.log`. |
| 03 | [`03-check.sh`](03-check.sh) | [`03-check.ps1`](03-check.ps1) | Nothing (reads only) | Checks the environment and resource-group names, the five model deployments, the agent's live version, the portal's health and latest revision, the portal identity's roles and registry, and the roles Agent Insights needs. Shows the trace counts of the last 24 hours, which never fail the check. |
| 04 | [`04-run-questions.sh`](04-run-questions.sh) | [`04-run-questions.ps1`](04-run-questions.ps1) | Billable model calls | Asks one version a whole question set (default: v1, exploring set, 3 times each) so its traces are ready to study. |
| 05 | [`05-insights.sh`](05-insights.sh) | [`05-insights.ps1`](05-insights.ps1) | Billable analysis | Runs Agent Insights over recent traces with `insights-judge` and saves the findings. |
| 06 | [`06-scorecard.sh`](06-scorecard.sh) | [`06-scorecard.ps1`](06-scorecard.ps1) | Uploads datasets, registers the scorecard; billable draft | Registers the locked scorecard, [`data/scorecard.json`](../data/scorecard.json), that step 07 grades every version with, then lets Rubric Evaluator draft one from v1's traces, the agent, the exploring questions, and the Insights findings, and compares the two. Reuses both if they exist. |
| 07 | [`07-score.sh`](07-score.sh) | [`07-score.ps1`](07-score.ps1) | Billable scoring in `run`; reads only in `compare` | Scores one version on the 24 testing questions with the locked scorecard, or prints the comparison tables: the versions, the climb against the best version so far with 95% intervals and cost per answer, and the scorecard dimensions, with a staircase chart. |
| 08 | [`08-model-router.sh`](08-model-router.sh) | [`08-model-router.ps1`](08-model-router.ps1) | New agent version; quality mode also adds a model deployment | Builds v2: same instructions, Model Router picks the model (Balanced). Quality mode builds v2-quality on a Quality-mode router. |
| 09 | [`09-fine-tune.sh`](09-fine-tune.sh) | [`09-fine-tune.ps1`](09-fine-tune.ps1) | Billable job, model deployment, new agent version | Builds a smaller model taught from a teacher's reviewed answers: v2-alt from v1 (default), or v3-student and v3-tools-student from v3 and v3-tools. |
| 10 | [`10-optimize.sh`](10-optimize.sh) | [`10-optimize.ps1`](10-optimize.ps1) | Billable optimizer job | Lets Agent Optimizer propose four instruction changes from the version you pick, using the 24 practice questions only. Run it again from the best version so far for a second round. |
| 11 | [`11-promote.sh`](11-promote.sh) | [`11-promote.ps1`](11-promote.ps1) | New agent version; `go-live` switches the portal | Turns a reviewed candidate into v3 (or v4 after a second optimizer round), runs v3's instructions with toolset 2 (`tools`) or, optionally, on Model Router (`router`), or switches the portal to the version you choose (`go-live`). |
| 12 | [`12-teardown.sh`](12-teardown.sh) | [`12-teardown.ps1`](12-teardown.ps1) | Deletes the environment | Asks twice, then runs `azd down --force --purge` and checks any remaining resources; see [Teardown](#teardown). |

Helpers you do not run directly:

- [`_common.sh`](_common.sh) and [`_common.ps1`](_common.ps1) hold the shared sign-in check, safety checks, version labels, and the helper that runs the .NET apps.
- [`preflight.sh`](preflight.sh) and [`preflight.ps1`](preflight.ps1) check the toolchain, both sign-ins, the region's model catalog, and quota, and that a subscription that runs on credits builds the images locally. Setup and the `preprovision` hook run the same checks.
- The azd hooks in [`infra/hooks/`](../infra/hooks/), one bash and one PowerShell file each, run during azd commands: `preprovision` (environment name, preflight, instruction SHA), `postprovision` (waits for the Foundry data plane), the agent's `postdeploy` (records v1 and gives the Hosted Agent identity its role), `postup` (the deployment check), and `predown` (deletes the model deployments before `azd down`). [`infra/README.md`](../infra/README.md) describes the Bicep they run around.
- [`src/scripts/switch-agent-version.cs`](../src/scripts/switch-agent-version.cs) shows or changes which version the portal uses; step 11 `go-live` runs it.

## Shells

| Shell | Runs | Where |
|---|---|---|
| bash 3.2 or later | the `.sh` scripts | macOS (its default `/bin/bash` is 3.2), Linux, WSL, Codespaces, and the Dev Container |
| PowerShell 7.6 or later | the `.ps1` scripts | Windows, and anywhere else you prefer PowerShell; the Dev Container has it too |

On Windows, use the `.ps1` scripts. Every one of them starts with `#Requires -Version 7.6`, so **Windows PowerShell 5.1 is not supported**, and neither are PowerShell 7.4 and 7.5. (The `.sh` scripts also run in Git Bash on Windows, and a full walkthrough passed there, but azd still runs the PowerShell hooks on Windows, and PowerShell is the path the instructions describe.) Started from Windows PowerShell 5.1, a script stops before it does anything:

```text
The script '01-validate.ps1' cannot be run because it contained a "#requires" statement for Windows PowerShell 7.6.
The version of Windows PowerShell that is required by the script does not match the currently running version of
Windows PowerShell 5.1.26100.9711.
```

Install PowerShell 7.6 or later, check it with `pwsh --version`, and run the scripts in it (`pwsh`):

- **Windows:** `winget install --id Microsoft.PowerShell --source winget`
- **macOS:** `brew install powershell` with [Homebrew](https://brew.sh), or the package from [Install PowerShell on macOS](https://learn.microsoft.com/powershell/scripting/install/install-powershell-on-macos)
- **Linux:** [Install PowerShell on Linux](https://learn.microsoft.com/powershell/scripting/install/install-powershell-on-linux)

Each PowerShell option is the bash option in PascalCase, without the dashes (`--lookback-hours` is `-LookbackHours`), and `-Help` prints the exact list for a script. All of them:

| bash | PowerShell | Scripts |
|---|---|---|
| `--help` | `-Help` | all |
| `--environment contoso-travel-NNNNNN` | `-Environment contoso-travel-NNNNNN` | 03 to 12 |
| `--verbose` | `-Verbose` | 01, 03, preflight |
| `--quick`, `--skip-tools` | `-Quick`, `-SkipTools` | 01 |
| `--subscription`, `--location` | `-Subscription`, `-Location` | 02, preflight |
| `--suffix NNNNNN`, `--yes` | `-Suffix NNNNNN`, `-Yes` | 02 (`--yes`/`-Yes` also 12) |
| `--output FILE` | `-Output FILE` | preflight |
| `--set`, `--label`, `--repeats`, `--parallel`, `--limit` | `-Set`, `-Label`, `-Repeats`, `-Parallel`, `-Limit` | 04 (`--label` also 05, 07, 11; `--repeats` also 07) |
| `--inspect`, `--lookback-hours N` | `-Inspect`, `-LookbackHours N` | 05 |
| `--check` | `-Check` | 06 |
| `--mode balanced\|quality`, `--activate` | `-Mode balanced\|quality`, `-Activate` | 08 (`--activate` also 09) |
| `--teacher-label v1\|v3\|v3-tools` | `-TeacherLabel v1\|v3\|v3-tools` | 09 |
| `--from-label`, `--candidate ID`, `--watch` | `-FromLabel`, `-Candidate ID`, `-Watch` | 10 (`--candidate` also 11) |

Phases and subcommands are the same words in both shells, for example `./scripts/07-score.sh run --label v1` and `./scripts/07-score.ps1 run -Label v1`.

PowerShell binds the parameters itself, so it is a little more forgiving than bash (it accepts unambiguous shortened names, such as `-Rep 1`) and reports some mistakes itself: a parameter without its value, such as `-Repeats` at the end of the line, stops with PowerShell's own error and exit code 1, where bash says which value is missing and exits 2.

## How the scripts call the .NET apps

The shell scripts only check their arguments, select the azd environment, and call the logic in order. The logic lives in .NET file-based apps under [`src/scripts/`](../src/scripts/README.md), plus [`src/training/trace-dataset.cs`](../src/training/trace-dataset.cs) for step 09. `contoso_app` in `_common.sh` and `Invoke-ContosoApp` in `_common.ps1` run one app the same way you would:

```bash
# zsh/bash
dotnet run --file src/scripts/<app>.cs -- <arguments>
```

```powershell
# PowerShell
dotnet run --file src/scripts/<app>.cs -- <arguments>
```

The first run of an app builds it, which takes a few seconds to a minute; later runs reuse the build. Most apps print one JSON line on stdout for the script to read (or, with `--query`, only the fields it names) and explain what they do on stderr. The scripts set `DOTNET_NOLOGO=1` so the SDK's first-run banner stays out of that output. The azd hooks in `infra/hooks/` call the same apps.

## Version labels

Every change creates a new, unchangeable agent version. The scripts remember which version is which in the azd environment (`CONTOSO_VERSION_<LABEL>`, with `CONTOSO_MODEL_<LABEL>`, `CONTOSO_CONFIG_<LABEL>`, and `CONTOSO_TOOLSET_<LABEL>`), so you only need to remember the labels. The toolset is the generation of the agent's tools a version runs with: 1, the original tools, or 2, the fixed tools (see [`src/agent/README.md`](../src/agent/README.md#toolsets)).

| Label | What changed | Built by | Model | Toolset |
|---|---|---|---|---|
| v1 | Starting point: the day-one instructions | 02 | `gpt-5.4` | 1 |
| v2 | Model choice | 08 | `model-router` (Balanced routing) | v1's |
| v2-quality | Model choice, Quality routing | 08, quality mode | `model-router-quality` (Quality routing, capacity 300) | v1's |
| v2-alt | Smaller trained model | 09 | `contoso-student` (fine-tuned `gpt-4.1-mini`) | the teacher's |
| v3 | Instructions, proposed by the optimizer and reviewed by you | 11 `deploy` | The model of the version you optimized | that version's |
| v3-router | v3's instructions on Model Router (optional) | 11 `router` | `model-router` (Balanced) | v3's |
| v3-student | v3's instructions on a model fine-tuned from v3's answers (optional) | 09 with teacher v3 | `contoso-student-v3` (fine-tuned `gpt-4.1-mini`) | v3's |
| v3-tools | v3's instructions and model with the fixed tools | 11 `tools` | The model of v3 | 2 |
| v3-tools-student | v3-tools on a model fine-tuned from v3-tools' answers (optional) | 09 with teacher v3-tools | `contoso-student-v3-tools` (fine-tuned `gpt-4.1-mini`) | 2 |
| v4 | Instructions again, from a second optimizer round | 11 `deploy --label v4` | The model of the version you optimized | that version's |

Every version changes one thing from the version it starts from. Only `go-live` (or the activate option of steps 08 and 09) changes what the portal uses.

## Getting started

```bash
# zsh/bash
./scripts/02-setup.sh
```

```powershell
# PowerShell
./scripts/02-setup.ps1
```

Press Enter to keep the proposed subscription and `eastus2`, then confirm. For automation:

```bash
# zsh/bash
./scripts/02-setup.sh --subscription "<subscription-name-or-id>" --location eastus2 --yes
```

```powershell
# PowerShell
./scripts/02-setup.ps1 -Subscription "<subscription-name-or-id>" -Location eastus2 -Yes
```

`CONTOSO_SUBSCRIPTION` and `CONTOSO_LOCATION` set the defaults too; the options override them. If setup stops partway, rerun it with the suffix it prints (`--suffix NNNNNN`, `-Suffix NNNNNN`). A resumed environment keeps its subscription and region, and once v1 exists setup runs `azd provision` and `azd deploy web` instead of `azd up`, so it never creates a second agent version.

`azd up` also works without the script: create an environment named `contoso-travel-NNNNNN` with `azd env new` and run `azd up`; the hooks run preflight first and the deployment check at the end. Every `azd up` deploys a new agent version, so use setup with the suffix for later updates. See [step 1 of the instructions](../instructions/README.md#step-1-build-everything).

Every later script uses the selected azd environment. Pass `--environment contoso-travel-NNNNNN` (PowerShell: `-Environment contoso-travel-NNNNNN`) if you work with more than one.

## Container images and ACR Tasks

Both images are built from their Dockerfiles in the environment's container registry, so you usually don't need Docker. In [`azure.yaml`](../azure.yaml), both services use `language: docker` and a `docker` block with `remoteBuild: true`; the build context is the repository root, and a `Dockerfile.dockerignore` next to each Dockerfile limits what is uploaded:

```yaml
services:
    contoso-travel:            # the hosted agent, src/agent
        docker:
            path: Dockerfile
            context: ../..
            remoteBuild: true
    web:                       # the portal, src/web/ContosoTravel.Web
        docker:
            path: Dockerfile
            context: ../../..
            remoteBuild: true
```

A remote build uploads the context and runs the build with ACR Tasks. Some subscriptions don't allow ACR Tasks. Then the registry refuses the build with `TasksOperationsNotAllowed`, and azd 1.40.0 falls back to building the image locally with Docker and pushing it: it warns `ACR refused the build request with TasksOperationsNotAllowed. Building locally with Docker.` If Docker isn't running, the deploy fails with `Azure Container Registry refused the remote build, and local fallback could not start because Docker is unavailable.` So the simplest fix is to start Docker and run the same command again; `azure.yaml` stays as it is.

Subscriptions that run on credits are the usual case: ACR doesn't run tasks that free credits pay for. Preflight looks for them before setup or `azd provision` creates anything. When the subscription's spending limit is on, or its offer is a free or promotional one (Free Trial, Azure for Students, Azure Pass, sponsorship), and a service still has `remoteBuild: true`, preflight stops with NOT READY and asks you to build locally.

To always build locally instead, set `remoteBuild: false` on both services and leave `path` and `context` as they are:

```yaml
    contoso-travel:
        docker:
            path: Dockerfile
            context: ../..
            remoteBuild: false
    web:
        docker:
            path: Dockerfile
            context: ../../..
            remoteBuild: false
```

A local build needs:

- Docker Desktop or Docker Engine, running, with BuildKit (the default builder), which reads the `Dockerfile.dockerignore` files. Without it, the whole repository is sent as the build context. GitHub Codespaces and the Dev Container run Docker inside the container (the `docker-in-docker` feature).
- Enough disk and network for the .NET SDK and ASP.NET base images and the NuGet packages.
- `linux/amd64` images: azd builds with `--platform linux/amd64` by default. On Apple silicon, Docker builds them with emulation, which is slower.
- The right to push to the environment's registry. The Owner role that setup needs covers it in the registry's default permissions mode (see [RBAC in `infra/README.md`](../infra/README.md#rbac)), and azd signs in to the registry with your azd account.
- Network access from your machine to the registry. The template keeps its public endpoint on.

`scripts/01-validate` accepts `remoteBuild: true` or `false`, as long as both services use the same value; otherwise its configuration check reports `azure.yaml: services.web.docker should be ...`. This repository keeps `remoteBuild: true`, and the verified runs used remote builds only.

## Safety

- Setup generates environments named `contoso-travel-NNNNNN`, and `infra/main.bicep` names their resource group `rg-<environment>`, so every resource lives in `rg-contoso-travel-NNNNNN`.
- Steps 03 to 12 refuse any other environment name and any resource group that isn't `rg-contoso-travel-NNNNNN`. The `preprovision` hook refuses to provision any other environment, and the `predown` hook and teardown also refuse a group that isn't `rg-` plus the selected environment's name.
- Teardown asks you to type the full resource-group name, then asks for a separate y/N approval, unless you pass `--yes` (`-Yes`).
- Nothing deletes agent versions, jobs, datasets, or traces except step 12.
- Private outputs (answers, traces, review sheets, job IDs, scores) stay under the ignored `.azure/<environment>/` folder.

See [RBAC in `infra/README.md`](../infra/README.md#rbac) for who needs which role and why.

## Teardown

Step 12 shows the subscription, the environment, and the resource group, asks twice, then runs `azd down --force --purge`. Before azd deletes anything, the `predown` hook deletes every model deployment in the group's Foundry accounts, because Azure doesn't delete an account that still has deployments (`CannotDeleteAccountWithDeployments`). The script prints `Azure can take up to an hour to delete rg-contoso-travel-NNNNNN.` first, then:

- **The group is gone:** it prints `Deleted and purged rg-contoso-travel-NNNNNN.` and exits 0. If azd reported an error anyway, the script exits with azd's code.
- **The group is still there:** it lists resource types and IDs and checks the kind and model deployments of every remaining account. If only Foundry AIServices accounts and projects remain, no model deployments are listed, and azd succeeded or reported the recognized default-project deletion timeout, it reports **limited success** and exits 0. The resource group and those resources still exist and may incur costs, including hosted-agent usage. Check Azure billing and retry cleanup later. azd output is displayed after it finishes.
- **Anything else:** remaining deployments, other resources, failed or invalid queries, and other azd failures are not treated as success. The script exits nonzero; investigate its output. An empty resource list while the group exists also exits 6.

Other exit codes: 2 when it needs a terminal for the questions (pass `--yes`), 3 when it refuses the environment or resource group or `--environment` names an azd environment that doesn't exist, 4 when the typed name doesn't match, and 5 when you don't approve the purge. [Teardown leaves the Foundry account and its project](../docs/troubleshooting.md#teardown-leaves-the-foundry-account-and-its-project) and [`infra/README.md`](../infra/README.md#teardown) have the details.

The xUnit `TeardownTests` run both shell implementations with mocked Azure commands and never delete resources. Run them with the existing .NET test suite (Bash and PowerShell must be installed). Timeout recognition intentionally fails closed if azd's output differs from the observed error format.
