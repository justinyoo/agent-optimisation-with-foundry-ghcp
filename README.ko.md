🌐 [English](README.md) | **한국어** · 📖 [웹사이트](https://justinyoo.github.io/agent-optimisation-with-foundry-ghcp/ko/)

# Microsoft Foundry와 GitHub Copilot으로 에이전트 최적화하기

> [!NOTE]
> 이 리포지토리는 upstream 리포지토리 [microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot)의 스냅샷을 기반으로 하며, 별도로 관리됩니다. 스냅샷 커밋, 크레딧, 변경 사항, 라이선스는 [이 리포지토리 정보](#-이-리포지토리-정보)에서 확인할 수 있습니다.

## 워크숍 소개

에이전트는 비용과 품질 목표를 충족해야 하지만, 모델 선택지와 비용은 계속 바뀝니다. 이 워크숍에서는 GitHub Copilot의 안내를 받으며 Microsoft Foundry로 만든 여행 컨시어지에 힐 클라이밍(hill climbing) 루프를 적용하고, AI 에이전트의 모델 최적화에 반복해서 쓸 수 있는 플레이북을 만듭니다.

> **스토리:** Contoso는 가상의 회사입니다. 이 회사의 출장 프로그램에는 모델과 요구 사항이 바뀌어도 품질, 정책, 지연 시간, 비용 목표를 계속 충족하는 AI 컨시어지가 필요합니다. 사내 출장 지원 부서인 Contoso Travel이 Microsoft Foundry에서 이 컨시어지를 만들고 있습니다. 이 워크숍에서는 AI 엔지니어의 최적화 여정을 네 막으로 따라갑니다.
> - GitHub Copilot, Foundry 스킬, Hosted Agent로 **작동하게 만들기**
> - Foundry의 트레이스와 Insights로 **어디서 어려움을 겪는지 이해하기**
> - 고정 스코어카드, Rubric Evaluator, Model Router, 파인튜닝으로 **더 낫게 만들기**
> - Agent Optimizer와 수정한 도구로 **확장할 수 있게 만들기**: 한 걸음씩 측정하며 오르고, 무엇을 라이브로 전환할지는 사람이 결정합니다

## 📋 사전 요구 사항

- **Azure 구독**: [무료로 받기](https://aka.ms/azure/free)
- **GitHub Copilot** 라이선스: [무료로 받기](http://github.com/github-copilot/free_signup)
- [GitHub Copilot 앱](https://gh.io/app)
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- [Azure Developer CLI (azd)](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd)
  - `azure.ai.agents` 확장
  - `azure.ai.projects` 확장
  - `azure.ai.finetune` 확장
- [Docker Desktop](https://www.docker.com/products/docker-desktop/): [개인 사용자는 무료](https://docs.docker.com/subscription-billing/desktop-license/)
- **Windows**: [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell)

## 🚀 시작하기

### 준비하기

1. 이 템플릿으로 내 리포지토리를 만들고(**Use this template** → **Create a new repository**), GitHub Codespaces나 Dev Container에서 엽니다. 또는 [사전 요구 사항](#-사전-요구-사항)의 도구를 설치한 내 컴퓨터에서 엽니다.

   > [!WARNING]
   > **Use this template** 기능을 사용할 수 없다면, 대신 **Fork**를 선택해 내 리포지토리로 포크합니다.

2. Azure 구독으로 Azure CLI와 Azure Developer CLI에 로그인합니다(`az login`, `azd auth login`).
3. [실습 안내서](instructions/README.ko.md)를 처음부터 따라 하며 격리된 환경을 배포하고, 네 막을 진행하고, 만든 리소스를 정리합니다.

### 실행하기

컨시어지는 Microsoft Foundry의 .NET 11 Hosted Agent로, Travel Concierge Portal은 Azure Container Apps의 Blazor 웹앱으로 실행됩니다. 리포지토리 루트에서 zsh나 bash, 또는 PowerShell 7로 셋업 스크립트를 실행합니다. Windows에서는 Windows PowerShell이 아니라 PowerShell 7(`pwsh`)을 엽니다.

```bash
# zsh/bash
./scripts/02-setup.sh
```

```powershell
# PowerShell
./scripts/02-setup.ps1
```

이어서 [실습 안내서](instructions/README.ko.md)를 따라 합니다.

### 리소스 정리

리소스는 삭제할 때까지 비용이 발생합니다. 실습을 마치면 teardown 스크립트로 리소스를 모두 삭제합니다.

```bash
# zsh/bash
./scripts/12-teardown.sh
```

```powershell
# PowerShell
./scripts/12-teardown.ps1
```

스크립트가 남은 리소스를 알려 주면, 그 리소스에 비용이 발생하는지 확인합니다. 자세한 내용은 [정리](instructions/README.ko.md#정리)에 있습니다.

## 🎯 학습 목표

이 워크숍을 마치면 다음을 할 수 있습니다.

- Microsoft Foundry의 관찰 가능성(observability) 기능으로 Hosted Agent 최적화하기
- GitHub Copilot을 활용해 반복 가능한 워크플로로 AgentOps 간소화하기
- 힐 클라이밍 최적화 도구를 만들고 맞춤형 최적화 플레이북 작성하기

## 💻 사용 기술

- [Microsoft Foundry](https://learn.microsoft.com/azure/foundry/what-is-foundry): Hosted Agent 런타임, 프로젝트, 모델, 평가, 최적화
- [Agent Optimizer](https://learn.microsoft.com/azure/foundry/agents/concepts/agent-optimizer-overview): 후보 자동 생성과 순위 매기기
- [Rubric Evaluator](https://learn.microsoft.com/azure/foundry/concepts/evaluation-evaluators/rubric-evaluators): 버전으로 관리하는 품질 및 정책 평가 기준
- [Model Router](https://learn.microsoft.com/azure/foundry/openai/concepts/model-router): 배포 하나로 이루어지는 동적 모델 선택
- [GitHub Copilot](https://docs.github.com/en/copilot): 반복 가능한 최적화 워크플로를 위한 코딩 에이전트 오케스트레이션
- [Foundry의 Insights](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights): 트레이스 기반 발견 사항과 최적화 근거
- [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/): [Foundry Hosted Agent](https://learn.microsoft.com/azure/foundry/agents/concepts/hosted-agents)로 실행되는 .NET 11 컨시어지
- [Azure Developer CLI](https://learn.microsoft.com/azure/developer/azure-developer-cli/overview): `azd up`으로 Bicep 템플릿을 프로비저닝하고 에이전트와 [Blazor](https://learn.microsoft.com/aspnet/core/blazor/) 포털을 배포

## 📚 계속 학습하기

이 주제에 관한 공식 문서와 단계별 학습 경로는 [Microsoft Learn](https://learn.microsoft.com)에서 확인할 수 있습니다.

## 🌟 Microsoft Learn MCP Server

Microsoft Learn MCP Server를 사용하면 AI 에이전트가 Microsoft 공식 문서에 바로 접근할 수 있어, 이 워크숍의 주제에 관해 근거 있는 최신 답변을 받을 수 있습니다.

GitHub Copilot 앱에서 설치하는 방법은 다음과 같습니다.

1. 앱 사이드바에서 **Customize**를 선택한 다음 **MCP**를 선택합니다.
2. **Microsoft Learn**(`microsoftdocs/mcp`)을 검색해 선택하고, 안내에 따라 설치합니다. 목록에 없으면 URL `https://learn.microsoft.com/api/mcp`로 사용자 지정 서버를 추가합니다.

GitHub Copilot CLI나 VS Code 같은 다른 도구에서 설치하는 방법은 [Learn MCP Server 리포지토리](https://aka.ms/learnmcp)에서 확인할 수 있습니다.

## 📌 이 리포지토리 정보

이 리포지토리는 upstream 리포지토리 [microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot)의 커밋 [`e1016a8`](https://github.com/microsoft/frontiertour27-BRK330-optimize-agents-with-microsoft-foundry-github-copilot/tree/e1016a8c7494ce78a3520dca80eb1129d7c88e6a)(2026년 11월 24일) 시점 스냅샷을 기반으로 합니다. 별도로 관리되므로 스냅샷 이후 upstream에서 바뀐 내용은 포함되지 않습니다.

- **크레딧:** upstream 콘텐츠의 저작자는 Microsoft Corporation이며, 콘텐츠 담당자는 [Nitya Narasimhan](https://github.com/nitya)입니다.
- **변경 사항:** 이 리포지토리는 스냅샷 이후 바뀌었습니다. 예를 들어 컨시어지와 포털, 단계 스크립트가 호출하는 앱을 Python에서 .NET 11로 옮겼고, 셋업이 `azd up`으로 배포하도록 바꿨으며, 행사 관련 내용을 제거했습니다. 모든 변경 사항은 커밋 기록에 남아 있습니다.
- **라이선스:** upstream 리포지토리와 마찬가지로 코드에는 [MIT License](LICENSE)가, 문서에는 [Creative Commons Attribution-ShareAlike 4.0 International License](LICENSE-DOCS)가 적용됩니다.

## ⚖️ 상표

이 프로젝트에는 프로젝트, 제품 또는 서비스의 상표나 로고가 포함될 수 있습니다. Microsoft 상표 또는 로고의 승인된 사용은 [Microsoft의 상표 및 브랜드 가이드라인](https://www.microsoft.com/legal/intellectualproperty/trademarks/usage/general)의 적용을 받으며 이를 따라야 합니다. 이 프로젝트의 수정된 버전에서 Microsoft 상표 또는 로고를 사용할 때는 혼동을 일으키거나 Microsoft의 후원을 암시해서는 안 됩니다.

타사 상표 또는 로고의 사용에는 해당 타사의 정책이 적용됩니다.
