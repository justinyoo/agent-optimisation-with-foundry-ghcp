<a name="start-building"></a>

<p align="center">
<img src="img/banner-frontier-tour-27.png" alt="Microsoft Frontier Tour 2027" width="100%"/>
</p>

# [Microsoft Frontier Tour 2027](https://aitour.microsoft.com)

## 🔥 BRK330: Optimize agents with Microsoft Foundry & GitHub Copilot

### Session description

You need agents to meet cost & quality targets, but model choices & costs keep shifting. Watch GitHub Copilot run a hill-climbing loop on a travel concierge built on Microsoft Foundry. Build a repeatable model optimization playbook for your AI agents.

> **Storyline:** Contoso is a fictional company whose travel program needs an AI concierge that can keep meeting quality, policy, latency, and cost targets as models and requirements change. Contoso Travel, the company's in-house travel desk, is building that concierge on Microsoft Foundry. In this breakout, we follow the AI engineer's optimization journey in four acts:
> - **Make it work** with GitHub Copilot, Foundry skills, and a Hosted Agent
> - **Understand where it struggles** with traces and Insights in Foundry
> - **Make it better** with a trace-based scorecard, Model Router, and fine-tuning
> - **Make it scale** with Agent Optimizer, with a person deciding what goes live

### 🚀 Getting started

If you will be delivering this session, see the [`delivery-resources/`](delivery-resources/README.md) folder for the checklist and presenter materials. If you want to reproduce the demos, pick a path below.

#### In a guided session

1. Fork this repository and open it in a supported Codespace or dev container.
2. Authenticate with Azure CLI and Azure Developer CLI using the provided Azure
    subscription.
3. Follow the [instructions](instructions/README.md). Your presenter
    may have completed the environment setup before the guided session.

#### On your own

1. Fork this repository and open it in a supported Codespace or dev container.
2. Authenticate with Azure CLI and Azure Developer CLI using your own Azure
    subscription.
3. Follow the [instructions](instructions/README.md) from the beginning to deploy
    the isolated environment, run the four acts, and clean up the
    resources you create.

### 🎯 Learning outcomes

By the end of this session, you will be able to:

- Use Microsoft Foundry observability to optimize hosted agents.
- Use GitHub Copilot to streamline AgentOps with repeatable workflows.
- Build a hill-climbing optimizer and create custom optimization playbooks.

### 💻 Technologies used

- [Microsoft Foundry](https://learn.microsoft.com/azure/foundry/what-is-foundry) — Hosted Agent runtime, projects, models, evaluation, and optimization.
- [Agent Optimizer](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/agent-optimizer-overview) — automated candidate generation and ranking.
- [Rubric Evaluator](https://learn.microsoft.com/azure/foundry/concepts/evaluation-evaluators/rubric-evaluators) — versioned quality and policy evaluation contract.
- [Model Router](https://learn.microsoft.com/azure/foundry/openai/concepts/model-router) — dynamic model selection behind one deployment.
- [GitHub Copilot](https://docs.github.com/en/copilot) — coding-agent orchestration for the repeatable optimization workflow.
- [Insights in Foundry](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights) — trace-driven findings and optimization evidence.

### 📚 Continue your learning

Pick your next step based on your learning style:

| Resource | What you'll get |
|----------|-----------------|
| **[Session recording](https://aka.ms/ft27/brk330/youtube)** | A recording of session BRK330 by the session creator |
| Slides: **[English](https://aka.ms/ft27/brk330/slides/en)** \| **[German](https://aka.ms/ft27/brk330/slides/de)** | Session slides for BRK330 |
| **[Microsoft Learn](https://learn.microsoft.com)** | Official documentation and guided learning paths on these topics |
| **[Frontier Tour 2027 Resource Center](https://aka.ms/FrontierTour27)** | Additional session repos and materials from Frontier Tour 2027 |
| **[Microsoft Foundry Community](https://aka.ms/MicrosoftFoundryDiscord-ft27)** | Connect with other learners and experts in our Discord community |

### 🌟 Microsoft Learn MCP Server

The Microsoft Learn MCP Server gives your AI agent direct access to Microsoft's official documentation — grounded, up-to-date answers about the topics in this session.

**GitHub Copilot CLI** — Install with:

```shell
copilot plugin install microsoftdocs/mcp
```

**VS Code** — One-click install:  
[![Install in VS Code](https://img.shields.io/badge/VS_Code-Install_Microsoft_Learn_MCP-0098FF?style=flat-square&logo=visualstudiocode&logoColor=white)](https://vscode.dev/redirect/mcp/install?name=microsoft-learn&config=%7B%22type%22%3A%22http%22%2C%22url%22%3A%22https%3A%2F%2Flearn.microsoft.com%2Fapi%2Fmcp%22%7D)

For more information, visit the [Learn MCP Server repo](https://aka.ms/learnmcp).

### 👥 Content owners

<table>
<tr>
    <td align="center"><a href="https://github.com/nitya">
        <img src="https://github.com/nitya.png" width="100px;" alt="Nitya Narasimhan"/><br />
        <sub><b>Nitya Narasimhan</b></sub></a><br />
            <a href="https://github.com/nitya" title="talk">📢</a>
            <a href="https://linkedin.com/in/nityan" title="LinkedIn">LinkedIn</a>
    </td>
</tr></table>

### 🤝 Contributing

This project welcomes contributions and suggestions. Most contributions require you to agree to a Contributor License Agreement (CLA) declaring that you have the right to, and actually do, grant us the rights to use your contribution. For details, visit [Contributor License Agreements](https://cla.opensource.microsoft.com).

When you submit a pull request, a CLA bot will automatically determine whether you need to provide a CLA and decorate the PR appropriately. Simply follow the instructions provided by the bot. You will only need to do this once across all repos.

This project has adopted the [Microsoft Open Source Code of Conduct](https://opensource.microsoft.com/codeofconduct/). For more information see the [Code of Conduct FAQ](https://opensource.microsoft.com/codeofconduct/faq/) or contact [opencode@microsoft.com](mailto:opencode@microsoft.com) with any questions or comments.

### ⚖️ Trademarks

This project may contain trademarks or logos for projects, products, or services. Authorized use of Microsoft trademarks or logos is subject to and must follow [Microsoft's Trademark & Brand Guidelines](https://www.microsoft.com/legal/intellectualproperty/trademarks/usage/general). Use of Microsoft trademarks or logos in modified versions of this project must not cause confusion or imply Microsoft sponsorship.

Any use of third-party trademarks or logos are subject to those third-party's policies.
