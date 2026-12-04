🌐 **English** | [한국어](README.ko.md) · 📖 [Website](https://justinyoo.github.io/agent-optimisation-with-foundry-ghcp/)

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

- **Azure subscription**: [Get one free](https://aka.ms/azure/free)
- **GitHub Copilot** license: [Get one free](http://github.com/github-copilot/free_signup)
- [GitHub Copilot app](https://gh.io/app)
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- [Azure Developer CLI (azd)](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd)
  - `azure.ai.agents` extension
  - `azure.ai.projects` extension
  - `azure.ai.finetune` extension
- [Docker Desktop](https://www.docker.com/products/docker-desktop/): [free for personal use](https://docs.docker.com/subscription-billing/desktop-license/)
- **Windows**: [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell)

## 🚀 Getting started

### Get ready

1. Create your own repository from this template (**Use this template** → **Create a new repository**), then open it in GitHub Codespaces or the Dev Container, or on your own machine with the tools listed under [Prerequisites](#-prerequisites).

   > [!WARNING]
   > If **Use this template** is unavailable, select **Fork** to create your own copy of this repository instead.

2. Sign in to Azure CLI and Azure Developer CLI (`az login`, `azd auth login`) with your Azure subscription.
3. Follow the [instructions](instructions/README.md) from the beginning to deploy the isolated environment, run the four acts, and clean up the resources you create.

### Run it

The concierge is a .NET 11 Hosted Agent in Microsoft Foundry, and the Travel Concierge Portal is a Blazor web app in Azure Container Apps. From the repository root, run setup in zsh or bash, or in PowerShell 7. On Windows, open PowerShell 7 (`pwsh`), not Windows PowerShell:

```bash
# zsh/bash
./scripts/02-setup.sh
```

```powershell
# PowerShell
./scripts/02-setup.ps1
```

Then follow the [instructions](instructions/README.md).

### Clean up resources

The resources cost money until you delete them. When you finish, delete them all with the teardown script:

```bash
# zsh/bash
./scripts/12-teardown.sh
```

```powershell
# PowerShell
./scripts/12-teardown.ps1
```

If it reports resources that remain, check them for charges. See [Clean up](instructions/README.md#clean-up).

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

To install it in the GitHub Copilot app:

1. Click **Customize** in the app sidebar, then click **MCP**.
2. Search for **Microsoft Learn** (`microsoftdocs/mcp`), select it, and follow the prompts to install it. If it isn't listed, add a custom server with the URL `https://learn.microsoft.com/api/mcp`.

For other tools, such as GitHub Copilot CLI and VS Code, see the [Learn MCP Server repo](https://aka.ms/learnmcp).

## 📌 About this repository

This repository is based on a snapshot of the upstream repository [microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot) at commit [`e1016a8`](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot/tree/e1016a8c7494ce78a3520dca80eb1129d7c88e6a) (November 24, 2026). It's maintained separately: changes made upstream after the snapshot aren't included.

- **Credits:** The upstream content is by Microsoft Corporation. Its content owner is [Nitya Narasimhan](https://github.com/nitya).
- **Changes:** This repository has changed since the snapshot. For example, the concierge, the portal, and the apps that the step scripts call moved from Python to .NET 11, setup deploys with `azd up`, and the event-specific content was removed. The commit history records every change.
- **Licenses:** As in the upstream repository, the code is licensed under the [MIT License](LICENSE), and the documentation under the [Creative Commons Attribution-ShareAlike 4.0 International License](LICENSE-DOCS).

## ⚖️ Trademarks

This project may contain trademarks or logos for projects, products, or services. Authorized use of Microsoft trademarks or logos is subject to and must follow [Microsoft's Trademark & Brand Guidelines](https://www.microsoft.com/legal/intellectualproperty/trademarks/usage/general). Use of Microsoft trademarks or logos in modified versions of this project must not cause confusion or imply Microsoft sponsorship.

Any use of third-party trademarks or logos are subject to those third-party's policies.
