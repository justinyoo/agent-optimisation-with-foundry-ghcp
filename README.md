# Optimize agents with Microsoft Foundry and GitHub Copilot

> [!NOTE]
> This repository is based on a snapshot of the upstream repository [microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot), and it's maintained separately. See [About this repository](#-about-this-repository) for the snapshot commit, credits, changes, and licenses.

## Workshop description

You need agents to meet cost and quality targets, but model choices and costs keep shifting. In this workshop, you run a hill-climbing loop on a travel concierge built on Microsoft Foundry, with GitHub Copilot as your guide, and build a repeatable model optimization playbook for your AI agents.

> **Storyline:** Contoso is a fictional company whose travel program needs an AI concierge that can keep meeting quality, policy, latency, and cost targets as models and requirements change. Contoso Travel, the company's in-house travel desk, is building that concierge on Microsoft Foundry. In this workshop, you follow the AI engineer's optimization journey in four acts:
> - **Make it work** with GitHub Copilot, Foundry skills, and a Hosted Agent
> - **Understand where it struggles** with traces and Insights in Foundry
> - **Make it better** with a locked scorecard, Rubric Evaluator, Model Router, and fine-tuning
> - **Make it scale** with Agent Optimizer and fixed tools, climbing one measured step at a time, with a person deciding what goes live

## 📋 Prerequisites

- An **Azure subscription** with billing, and permission to create resources and assign roles (for example, Owner on the subscription). Setup also needs model quota in East US 2; see [Before you start](instructions/README.md#before-you-start).
- A **GitHub account**, to create your repository from this template.
- **One of these environments:**
  - [GitHub Codespaces](https://docs.github.com/en/codespaces/overview) or the [Dev Container](https://code.visualstudio.com/docs/devcontainers/containers) ([`.devcontainer/`](.devcontainer/)). Both have every tool below.
  - Your own machine with these tools:
    - [.NET SDK](https://dotnet.microsoft.com/download/dotnet/11.0): the version that [`global.json`](global.json) asks for, 11.0.100 or a later 11.0 feature band
    - [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) 2.93.0 or later
    - [Azure Developer CLI (azd)](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd) 1.40.0 or later, with the `azure.ai.agents`, `azure.ai.projects`, and `azure.ai.finetune` extensions that [`azure.yaml`](azure.yaml) lists. Install each one with `azd extension install <id>`.
    - [Git](https://git-scm.com/downloads)
    - bash 3.2 or later (macOS, Linux, or [WSL](https://learn.microsoft.com/windows/wsl/install)), or, on Windows, [PowerShell](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) 7.6 or later

## 🚀 Getting started

1. Create your own repository from this template (**Use this template** → **Create a new repository**), then open it in GitHub Codespaces or the Dev Container, or on your own machine with the tools listed under [Prerequisites](#-prerequisites).
2. Sign in to Azure CLI and Azure Developer CLI (`az login`, `azd auth login`) with your Azure subscription.
3. Follow the [instructions](instructions/README.md) from the beginning to deploy the isolated environment, run the four acts, and clean up the resources you create.

### Run it

The concierge is a .NET 11 Hosted Agent in Microsoft Foundry, and the Travel Concierge Portal is a Blazor web app in Azure Container Apps. From the repository root, run setup in bash or in PowerShell:

```bash
# zsh/bash
bash scripts/02-setup.sh
```

```powershell
# PowerShell
pwsh -File scripts/02-setup.ps1
```

Setup checks your tools, signs you in if needed, checks model quota, and runs `azd up` in a new environment named `contoso-travel-NNNNNN` (resource group `rg-contoso-travel-NNNNNN`). It prints the portal's URL when it finishes. Plain `azd up` works too, in an environment you create with `azd env new contoso-travel-NNNNNN --subscription <subscription-id> --location eastus2`. The resources cost money; run step 12, `scripts/12-teardown`, and check any resources that remain for potential charges. The [instructions](instructions/README.md) cover every step, and [`scripts/README.md`](scripts/README.md) lists the scripts.

## 🎯 Learning outcomes

By the end of this workshop, you will be able to:

- Use Microsoft Foundry observability to optimize hosted agents.
- Use GitHub Copilot to streamline AgentOps with repeatable workflows.
- Build a hill-climbing optimizer and create custom optimization playbooks.

## 💻 Technologies used

- [Microsoft Foundry](https://learn.microsoft.com/azure/foundry/what-is-foundry) — Hosted Agent runtime, projects, models, evaluation, and optimization.
- [Agent Optimizer](https://learn.microsoft.com/azure/foundry/agents/concepts/agent-optimizer-overview) — automated candidate generation and ranking.
- [Rubric Evaluator](https://learn.microsoft.com/azure/foundry/concepts/evaluation-evaluators/rubric-evaluators) — versioned quality and policy evaluation contract.
- [Model Router](https://learn.microsoft.com/azure/foundry/openai/concepts/model-router) — dynamic model selection behind one deployment.
- [GitHub Copilot](https://docs.github.com/en/copilot) — coding-agent orchestration for the repeatable optimization workflow.
- [Insights in Foundry](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights) — trace-driven findings and optimization evidence.
- [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/) — the .NET 11 concierge that runs as a [Foundry Hosted Agent](https://learn.microsoft.com/azure/foundry/agents/concepts/hosted-agents).
- [Azure Developer CLI](https://learn.microsoft.com/azure/developer/azure-developer-cli/overview) — `azd up` provisions the Bicep template and deploys the agent and the [Blazor](https://learn.microsoft.com/aspnet/core/blazor/) portal.

## 📚 Continue your learning

For official documentation and guided learning paths on these topics, see [Microsoft Learn](https://learn.microsoft.com).

## 🌟 Microsoft Learn MCP Server

The Microsoft Learn MCP Server gives your AI agent direct access to Microsoft's official documentation — grounded, up-to-date answers about the topics in this workshop.

**GitHub Copilot CLI** — Install with:

```shell
copilot plugin install microsoftdocs/mcp
```

**VS Code** — One-click install:  
[![Install in VS Code](https://img.shields.io/badge/VS_Code-Install_Microsoft_Learn_MCP-0098FF?style=flat-square&logo=visualstudiocode&logoColor=white)](https://vscode.dev/redirect/mcp/install?name=microsoft-learn&config=%7B%22type%22%3A%22http%22%2C%22url%22%3A%22https%3A%2F%2Flearn.microsoft.com%2Fapi%2Fmcp%22%7D)

For more information, visit the [Learn MCP Server repo](https://aka.ms/learnmcp).

## 📌 About this repository

This repository is based on a snapshot of the upstream repository [microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot) at commit [`e1016a8`](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot/tree/e1016a8c7494ce78a3520dca80eb1129d7c88e6a) (November 24, 2026). It's maintained separately: changes made upstream after the snapshot aren't included.

- **Credits:** The upstream content is by Microsoft Corporation. Its content owner is [Nitya Narasimhan](https://github.com/nitya).
- **Changes:** This repository has changed since the snapshot. For example, the concierge, the portal, and the apps that the step scripts call moved from Python to .NET 11, setup deploys with `azd up`, and the event-specific content was removed. The commit history records every change.
- **Licenses:** As in the upstream repository, the code is licensed under the [MIT License](LICENSE), and the documentation under the [Creative Commons Attribution-ShareAlike 4.0 International License](LICENSE-DOCS).

## ⚖️ Trademarks

This project may contain trademarks or logos for projects, products, or services. Authorized use of Microsoft trademarks or logos is subject to and must follow [Microsoft's Trademark & Brand Guidelines](https://www.microsoft.com/legal/intellectualproperty/trademarks/usage/general). Use of Microsoft trademarks or logos in modified versions of this project must not cause confusion or imply Microsoft sponsorship.

Any use of third-party trademarks or logos are subject to those third-party's policies.
