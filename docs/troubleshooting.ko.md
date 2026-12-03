🌐 [English](troubleshooting.md) | **한국어**

# 문제 해결

명령은 리포지토리 루트에서 실행합니다. bash와 PowerShell의 명령이 다르면 둘 다 보여 줍니다. 단계 스크립트는 번호로 표기합니다. 예를 들어 03단계는 `./scripts/03-check.sh`이고, PowerShell 7에서는 `./scripts/03-check.ps1`입니다.

워크숍이 발전하면서 재현 가능한 실패와 검증된 해결 방법을 이곳에 기록합니다. 증상, 근본 원인, 검증 근거, 재발을 막는 자동화를 함께 적습니다. 자격 증명, 연결 문자열, 액세스 토큰, 민감한 트레이스 내용은 기록하지 않습니다.

**도구와 셸**

- [PowerShell 스크립트가 #requires 오류로 멈추는 경우](#powershell-스크립트가-requires-오류로-멈추는-경우)
- [01-validate가 누락되거나 오래된 도구를 보고하는 경우](#01-validate가-누락되거나-오래된-도구를-보고하는-경우)
- [로컬에서 실행할 때 잘못된 계정으로 로그인하는 경우](#로컬에서-실행할-때-잘못된-계정으로-로그인하는-경우)

**셋업과 배포**

- [기본 제공 역할 이름 때문에 프로비저닝이 실패하는 경우](#기본-제공-역할-이름-때문에-프로비저닝이-실패하는-경우)
- [ACR Tasks를 사용할 수 없어 이미지 빌드가 실패하는 경우](#acr-tasks를-사용할-수-없어-이미지-빌드가-실패하는-경우)
- [Foundry 프로젝트가 준비되지 않아 첫 에이전트 배포가 실패하는 경우](#foundry-프로젝트가-준비되지-않아-첫-에이전트-배포가-실패하는-경우)
- [azd up을 다시 실행해 에이전트 버전이 추가되는 경우](#azd-up을-다시-실행해-에이전트-버전이-추가되는-경우)

**워크숍 단계**

- [Agent Insights 스캔을 시작할 수 없는 경우](#agent-insights-스캔을-시작할-수-없는-경우)
- [Insights 실행이 TooManyRequests로 실패하는 경우](#insights-실행이-toomanyrequests로-실패하는-경우)
- [생성된 루브릭에 Hosted Agent의 지침이 없다고 나오는 경우](#생성된-루브릭에-hosted-agent의-지침이-없다고-나오는-경우)
- [트레이스를 생성할 때 대화 하나를 재사용하는 경우](#트레이스를-생성할-때-대화-하나를-재사용하는-경우)
- [남겨 둔 v1을 호출할 때 프로토콜을 결정할 수 없는 경우](#남겨-둔-v1을-호출할-때-프로토콜을-결정할-수-없는-경우)
- [질문 실행이 토큰 속도 제한에 걸리는 경우](#질문-실행이-토큰-속도-제한에-걸리는-경우)
- [파인튜닝 제출이 모델 계약 때문에 거부되는 경우](#파인튜닝-제출이-모델-계약-때문에-거부되는-경우)
- [Agent Optimizer가 선택한 엔드포인트 대신 가장 최근에 배포한 버전을 대상으로 삼는 경우](#agent-optimizer가-선택한-엔드포인트-대신-가장-최근에-배포한-버전을-대상으로-삼는-경우)
- [Agent Optimizer가 baseline 구성을 덮어쓰는 경우](#agent-optimizer가-baseline-구성을-덮어쓰는-경우)
- [RBAC 범위 참고 사항](#rbac-범위-참고-사항)

**삭제**

- [삭제 후 Foundry 계정과 프로젝트가 남는 경우](#삭제-후-foundry-계정과-프로젝트가-남는-경우)

<br/>

## PowerShell 스크립트가 #requires 오류로 멈추는 경우

### 증상

`.ps1` 스크립트가 아무 작업도 하기 전에 멈춥니다.

```text
The script '02-setup.ps1' cannot be run because it contained a "#requires" statement for Windows PowerShell 7.6.
The version of Windows PowerShell that is required by the script does not match the currently running version of
Windows PowerShell 5.1.26100.9711.
    + CategoryInfo          : ResourceUnavailable: (02-setup.ps1:String) [], ParentContainsErrorRecordException
    + FullyQualifiedErrorId : ScriptRequiresUnmatchedPSVersion
```

PowerShell 7.4와 7.5에서도 버전 번호만 다를 뿐 같은 오류로 멈춥니다.

### 원인

`scripts/`와 `infra/hooks/`의 모든 `.ps1`은 `#Requires -Version 7.6`으로 시작하며, `scripts/01-validate`가 이를 확인합니다. Windows에 `powershell.exe`로 포함된 Windows PowerShell 5.1은 PowerShell 7(`pwsh`)과 다른 제품이며 지원하지 않습니다. azd도 Windows에서 후크를 `pwsh`로 실행합니다.

### 해결 방법

PowerShell 7.6 이상을 설치합니다.

```powershell
# PowerShell
winget install --id Microsoft.PowerShell --source winget
```

그런 다음 새 터미널에서 PowerShell 7(`pwsh`)을 열고, `pwsh --version`에 7.6 이상이 표시되는지 확인한 뒤 그 터미널에서 스크립트를 실행합니다.

```powershell
# PowerShell
./scripts/02-setup.ps1
```

macOS와 Linux에서는 [`scripts/README.md`의 Shells 섹션](../scripts/README.md#shells)을 참고합니다. 이 두 운영 체제에서는 bash 스크립트도 실행할 수 있습니다. VS Code에서는 터미널 프로필로 **Windows PowerShell**이 아닌 **PowerShell**을 선택합니다.

<br/>

## 01-validate가 누락되거나 오래된 도구를 보고하는 경우

### 증상

`scripts/01-validate` 또는 이를 먼저 실행하는 셋업 단계가 **Checking the tools**에서 종료 코드 2로 멈춥니다.

```text
Tools not ready:
- Azure CLI 2.81.0 does not meet >= 2.93.0. Upgrade it: az upgrade (Windows: winget upgrade Microsoft.AzureCLI; macOS: brew upgrade azure-cli)
- azd extension azure.ai.agents 1.1.0 does not meet >= 1.2.0. Update it: azd extension update azure.ai.agents
- The azd extension azure.ai.finetune is not installed (azure.yaml needs >= 0.0.17-preview). Install it: azd extension install azure.ai.finetune
Local validation: NOT READY.
```

위의 버전은 예시입니다. 이 검사는 Azure Developer CLI가 `requiredVersions.azd`보다 오래된 경우, .NET SDK가 없는 경우, Windows에서 PowerShell이 7.6보다 오래된 경우도 보고합니다.

### 원인

이 검사(`src/scripts/validate-repo.cs tools`)는 각 도구를 최소 버전과 비교합니다.

| 도구 | 최소 버전 | 설정 위치 |
|---|---|---|
| .NET SDK | 11.0.100 또는 그 이후의 11.0 기능 밴드 | [`global.json`](../global.json) (`rollForward: latestFeature`) |
| Azure CLI | 2.93.0 | `src/scripts/validate-repo.cs` |
| Azure Developer CLI | 1.40.0 | [`azure.yaml`](../azure.yaml) `requiredVersions.azd` |
| azd 확장 `azure.ai.agents`, `azure.ai.projects`, `azure.ai.finetune` | 1.2.0, 1.1.1, 0.0.17-preview | `azure.yaml` `requiredVersions.extensions` |
| PowerShell(Windows만 해당) | 7.6.0 | `src/scripts/validate-repo.cs` |

### 해결 방법

각 줄에 출력된 명령을 실행한 다음 `scripts/01-validate`를 다시 실행합니다. 한 번에 모두 업그레이드하려면 `az upgrade`와 `azd extension update --all`을 실행하고, azd 자체는 azd 설치 프로그램으로 업그레이드합니다. Codespaces나 Dev Container에서는 컨테이너를 다시 빌드합니다. 컨테이너 설정 과정에서 `azure.yaml`에 나열된 확장을 설치하거나 업데이트합니다. `--skip-tools`(`-SkipTools`)는 도구를 자체적으로 설치하는 CI 실행기에서 이 검사를 건너뛰는 옵션입니다. 본인 컴퓨터에서는 사용하지 않습니다.

<br/>

## 로컬에서 실행할 때 잘못된 계정으로 로그인하는 경우

### 증상

로컬에서 실행한 에이전트(`azd ai agent run`)나 포털(`dotnet run --project src/web/ContosoTravel.Web`)의 Foundry 호출이나 모델 호출이 401 또는 403으로 실패합니다. 예를 들면 `... does not have permissions for Microsoft.CognitiveServices/accounts/AIServices/agents/write`와 같은 오류입니다. 포털에 `Azure sign-in failed. Running locally? Sign in with az login and set AZURE_TOKEN_CREDENTIALS=AzureCliCredential.`이 표시될 수도 있습니다. 자격 증명이 관리 ID를 탐색하는 동안 시작이 느려질 수 있습니다.

### 원인

둘 다 `DefaultAzureCredential`을 사용합니다. 개발자 컴퓨터에서는 여러 자격 증명을 차례로 시도해 가장 먼저 토큰을 반환한 자격 증명을 사용하므로, Azure CLI 로그인 대신 다른 테넌트의 Visual Studio 로그인이 선택될 수 있습니다. Azure에서는 포털 설정에 `AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential`이 고정되어 있고, Hosted Agent는 플랫폼의 ID를 사용합니다. 단계 스크립트의 .NET 앱은 `DefaultAzureCredential`을 사용하지 않고 Azure CLI 로그인과 azd 로그인을 사용합니다.

### 해결 방법

`az login`으로 구독의 테넌트에 로그인하고, 시작하는 프로세스에 `AZURE_TOKEN_CREDENTIALS=AzureCliCredential`을 설정합니다.

```bash
# zsh/bash
AZURE_TOKEN_CREDENTIALS=AzureCliCredential azd ai agent run --no-client
```

```powershell
# PowerShell
$env:AZURE_TOKEN_CREDENTIALS = 'AzureCliCredential'
azd ai agent run --no-client
```

PowerShell에서 설정한 변수는 그 세션이 끝날 때까지 유지됩니다. 제거하려면 `Remove-Item Env:AZURE_TOKEN_CREDENTIALS`를 사용합니다. 로컬에서 실행하는 전체 과정은 [`src/agent/README.md`](../src/agent/README.md#run-it-locally)와 [`src/web/README.md`](../src/web/README.md#run-it-locally)에 나와 있습니다.

<br/>

## 기본 제공 역할 이름 때문에 프로비저닝이 실패하는 경우

### 증상

`azd provision`, `azd up` 또는 셋업 단계가 중첩된 `platform-roles` 또는 `web-roles` 배포에서 실패합니다. Azure Resource Manager가 `roleDefinitions('<role name>')`을 평가하지 못하는데, 그 이름의 기본 제공 역할이 더 이상 없기 때문입니다. 전체 오류는 Azure 포털에서 리소스 그룹의 **Deployments**에 있는 실패한 배포를 열어 확인합니다. 템플릿은 바뀐 것이 없지만 기본 제공 역할의 이름이 바뀌었습니다.

### 원인

앱의 Bicep은 배포 시점에 `roleDefinitions('<role name>').id`를 사용해 기본 제공 역할을 GUID가 아닌 표시 이름으로 찾으며, `scripts/01-validate`는 해당 파일에 역할 GUID가 있으면 거부합니다. **Azure AI User**가 **Foundry User**로 바뀐 것처럼 Microsoft가 기본 제공 역할의 이름을 바꾸면 예전 이름으로는 더 이상 역할을 찾을 수 없습니다. 이때 배포는 다른 역할로 대체하지 않고 실패합니다.

역할 이름은 다음 위치에 있습니다. 예전 이름을 사용하는 위치를 모두 변경합니다.

| 파일 | 위치 | 역할 이름 |
|---|---|---|
| `infra/modules/platform-roles.bicep` | 맨 위의 변수(21~23행) | Foundry Project Manager, Foundry User, Monitoring Reader |
| `infra/modules/web-roles.bicep` | 맨 위의 변수(29~31행)와 `registryPullRoleName`의 기본값(24행) | Foundry Agent Consumer, Foundry User, Monitoring Metrics Publisher, AcrPull |
| `infra/modules/web-lookups.bicep` | `registryPullRoleName` 출력의 형식과 값(26행) | AcrPull, Container Registry Repository Reader |
| `infra/hooks/agent-postdeploy.sh` 및 `.ps1` | `az role assignment create --role` | Monitoring Reader |
| `src/scripts/_lib/DeploymentChecks.cs` | 03단계에서 확인하는 역할 상수 | 위의 모든 역할 |

eject로 내보낸 모듈([`infra/README.md`](../infra/README.md#eject-record)에 나열된 파일 14개)은 역할 GUID를 그대로 유지하므로 영향을 받지 않습니다.

### 해결 방법

1. [Azure 기본 제공 역할](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles)에서 역할의 현재 이름을 찾습니다. 역할 ID를 알고 있다면 `az role definition list --name <role-id> --query "[].roleName" -o tsv`로 현재 이름을 출력할 수 있습니다(bash와 PowerShell에서 같은 명령이 동작합니다).
2. 표의 모든 위치에서 이름을 바꾸고 `scripts/01-validate`를 실행한 다음, `azd provision` 또는 `--suffix`를 지정한 셋업 단계로 다시 프로비저닝합니다.
3. 이미 해당 역할 할당이 있는 환경에서는 이때 `RoleAssignmentExists`로 실패할 수 있습니다. 할당 이름은 `guid(<scope>, <principal>, '<role name>')` 형식입니다. 따라서 범위, 보안 주체, 역할이 같아도 역할 이름이 바뀌면 새 할당 이름이 만들어집니다. 오류 메시지에 기존 할당이 나오므로 `az role assignment delete --ids <assignment-id>`로 삭제하고 다시 프로비저닝합니다. 새 환경에서는 이 작업이 필요하지 않습니다.

<br/>

## ACR Tasks를 사용할 수 없어 이미지 빌드가 실패하는 경우

### 증상

`azd up`, `azd deploy` 또는 새 버전을 배포하는 단계(02, 08, 09, 11)가 다음 메시지를 출력합니다.

```text
ACR refused the build request with TasksOperationsNotAllowed. Building locally with Docker.
```

그런 다음 로컬에서 빌드하거나, Docker를 사용할 수 없으면 다음 메시지와 함께 실패합니다.

```text
Azure Container Registry refused the remote build, and local fallback could not start because Docker is unavailable.
```

또는 셋업 단계나 `azd provision`이 아무것도 만들기 전에 사전 검사(preflight)가 다음 메시지와 함께 멈춥니다.

```text
Image builds: this subscription runs on credits (offer FreeTrial_2014-09-01, spending limit On), and ACR Tasks don't run on free credits. Set remoteBuild: false for both services in azure.yaml so azd builds the images locally with Docker, then start Docker and try again. See "Container images and ACR Tasks" in scripts/README.md.
```

### 원인

`azure.yaml`의 두 서비스 모두 `docker.remoteBuild: true`를 설정하므로, azd는 빌드 컨텍스트를 업로드하고 환경의 레지스트리에서 ACR Tasks로 이미지를 빌드합니다. Azure 무료 크레딧(Free Trial, Azure for Students, 프로모션 크레딧)으로 운영되는 구독은 ACR Tasks를 실행할 수 없으며, 레지스트리가 `TasksOperationsNotAllowed`로 실행을 거부합니다. 그러면 azd 1.40.0은 로컬 Docker 빌드와 푸시로 전환합니다. `dotnet publish` 실패처럼 다른 원인으로 원격 빌드가 실패하면 로컬 빌드로 전환하지 않으므로, azd가 출력하는 빌드 로그를 확인합니다.

### 해결 방법

Docker Desktop이나 Docker Engine을 시작하고 같은 명령을 다시 실행합니다. `azure.yaml`은 그대로 둡니다. GitHub Codespaces와 Dev Container는 컨테이너 안에서 Docker를 실행합니다. 항상 로컬에서 빌드하려면 두 서비스 모두에 `remoteBuild: false`를 설정합니다. 구독이 크레딧으로 운영되면 사전 검사에서 이 설정을 요청합니다. 정확한 변경 내용과 로컬 빌드에 필요한 사항(BuildKit, `linux/amd64`, 레지스트리 푸시 권한)은 [`scripts/README.md`의 Container images and ACR Tasks 섹션](../scripts/README.md#container-images-and-acr-tasks)에 나와 있습니다. 종량제 구독에서는 ACR Tasks를 실행할 수 있습니다.

<br/>

## Foundry 프로젝트가 준비되지 않아 첫 에이전트 배포가 실패하는 경우

### 증상

프로비저닝은 성공하지만 `postprovision` 후크가 다음 메시지와 함께 멈춥니다.

```text
The Foundry project is not ready for the agent deploy (exit code 3). Fix the problem above, or wait for new role assignments to propagate, then run: azd provision
```

또는 첫 Hosted Agent 배포가 몇 초 만에 `404 NotFound: Project not found` 또는 `Identity(object id: ...) does not have permissions for Microsoft.CognitiveServices/accounts/AIServices/agents/read actions.`로 실패합니다.

### 원인

Foundry 프로젝트의 Azure 리소스는 데이터 평면 엔드포인트 등록이 끝나기 전에 생성이 완료되며, 로그인한 계정에 새로 할당된 **Foundry Project Manager** 역할이 전파되는 데에도 몇 분이 걸립니다. 구독 **Owner** 역할은 Foundry 데이터 평면 작업을 포함하지 않습니다. 에이전트를 바로 배포하면 이 두 과정이 끝나기 전에 배포가 진행될 수 있습니다.

### 해결과 복구

`platform-roles.bicep`은 프로비저닝 중에 로그인한 계정에 Foundry 액세스 권한을 할당합니다. 그런 다음 `postprovision` 후크가 `src/scripts/foundry-ready.cs`를 실행합니다. 이 스크립트는 에이전트 배포를 시작하기 전에 로그인한 계정으로 프로젝트의 에이전트 목록을 조회하며, `401`, `403`, `404`, `409`, `429`, `5xx` 응답을 받거나 연결에 실패하면 최대 10분 동안 다시 시도합니다. 종료 코드 3은 10분이 지나도 준비되지 않았다는 뜻이고, 1은 다시 시도할 수 없는 응답을 받았다는 뜻입니다.

새 환경을 만들지 말고 같은 환경에서 이어서 진행합니다.

```bash
# zsh/bash
./scripts/02-setup.sh --suffix NNNNNN
```

```powershell
# PowerShell
./scripts/02-setup.ps1 -Suffix NNNNNN
```

환경은 기존 구독과 지역을 그대로 유지합니다. 프로비저닝은 멱등(idempotent) 작업이며, 후크는 에이전트를 배포하기 전에 다시 기다립니다.

<br/>

## azd up을 다시 실행해 에이전트 버전이 추가되는 경우

### 증상

v1이 이미 있는 환경에서 `azd up`을 실행하면 Foundry에 `contoso-travel` 버전이 하나 더 나타납니다. 엔드포인트의 초기 설정이 **Always use latest**이므로 포털이 이 버전으로 전환될 수도 있습니다.

### 원인과 해결 방법

`azd up`은 실행할 때마다 에이전트를 배포하고, 에이전트를 배포할 때마다 변경할 수 없는 새 버전이 만들어집니다. postdeploy 후크는 첫 번째 버전만 v1으로 기록하므로 레이블과 점수는 올바르게 유지되지만, 추가된 버전에는 레이블이 없습니다. v1이 있는 환경을 업데이트하려면 `--suffix NNNNNN`(`-Suffix NNNNNN`)으로 셋업 단계를 다시 실행합니다. 이렇게 하면 셋업 단계가 `azd up` 대신 `azd provision`과 `azd deploy web`을 실행합니다. 08, 09, 11단계는 의도적으로 새 버전을 만들고 레이블을 기록한 뒤 포털을 원래 버전으로 되돌립니다. 포털이 다른 버전으로 바뀌었다면 원하는 레이블로 11단계 `go-live`를 실행합니다.

<br/>

## Agent Insights 스캔을 시작할 수 없는 경우

### 증상

Microsoft Foundry가 다음 오류를 보고합니다.

> Couldn't start insights run. A required Agent Insights dependency is unavailable.

이 메시지는 특정 원인을 알려 주지 않습니다. 정상 상태의 에이전트, Application Insights 연결, 수집된 트레이스는 Hosted Agent 스캔의 필요조건이지만 충분조건은 아닙니다.

### 현재 공식 사전 요구 사항

이 배포는 [Foundry에서 Insights 사용(미리 보기)](https://learn.microsoft.com/azure/foundry/observability/how-to/agent-insights#prerequisites)와 [Microsoft Foundry RBAC 가이드](https://learn.microsoft.com/azure/foundry/concepts/rbac-foundry?tabs=owner%2Cfoundry#built-in-roles)를 따릅니다.

| 보안 주체 또는 종속성 | 필요한 구성 | 리포지토리 자동화 |
|---|---|---|
| Hosted Agent를 사용하는 로그인한 계정 | 상위 Foundry 계정에 대한 **Foundry Project Manager** | `infra/modules/platform-roles.bicep` |
| 로그인한 계정 | 연결된 Application Insights 리소스에 대한 **Monitoring Reader** | `infra/modules/platform-roles.bicep` |
| Foundry 프로젝트 관리 ID | 상위 Foundry 계정에 대한 **Foundry User** | `infra/modules/platform-roles.bicep` |
| Foundry 프로젝트 관리 ID | 연결된 Application Insights 리소스에 대한 **Monitoring Reader** | `infra/modules/platform-roles.bicep` |
| Hosted Agent ID | 연결된 Application Insights 리소스에 대한 **Monitoring Reader** | 에이전트의 `postdeploy` 후크(`infra/hooks/agent-postdeploy.*`) |
| 심사 모델(judge) | Insights 백엔드가 지원하는 GPT-5 이상 모델의 배포 | 셋업 단계에서 `infra/main.parameters.json`이 `insights-judge`(`gpt-5.6-sol`, GlobalStandard 용량 500)를 배포하고, 05단계에서 이 배포를 선택합니다 |
| 원격 분석 | 해당 에이전트의 최근 대표 트레이스 | 04단계(탐색 질문 세트, 3회 반복) |
| 프로젝트 연결 | 환경의 Application Insights 구성 요소를 대상으로 하는 공유 `ApplicationInsights` 연결 | `infra/modules/monitoring.bicep`(eject로 내보낸 모듈) |

로그인한 계정이 더 넓은 범위에서 **Foundry User**를 상속받을 수도 있습니다. 그렇더라도 이 역할이 문서에 명시된 Hosted Agent Insights의 **Foundry Project Manager** 요구 사항을 대신하지는 않습니다.

`AppGenAIContent`가 보호된 테이블로 구성되어 있으면, 보호된 콘텐츠를 읽는 모든 ID에 **Privileged Monitoring Data Reader**도 필요합니다. 이 권한 있는 역할은 기본으로 할당하지 않습니다. 먼저 테이블 보호가 활성화되어 있는지 확인한 다음, 리소스 범위 쿼리에는 Application Insights로, 작업 영역 범위 쿼리에는 Log Analytics 작업 영역으로 역할의 범위를 지정합니다. 검증에 사용한 테스트 환경에서는 `protectGenAISensitiveData` 기능이 등록되어 있지 않으므로 이 권한 있는 역할이 필요하지 않습니다.

### 복구 절차

1. `azd provision`으로 멱등성이 있는 역할 할당을 다시 적용합니다(bash와 PowerShell에서 같은 명령).
2. 03단계로 배포를 확인합니다. 역할 검사에서 아직 누락된 역할의 이름을 알려 줍니다.
3. 04단계로 새 트레이스를 생성합니다.
4. 05단계를 실행하거나, Foundry에서 `contoso-travel` > **Insights**를 엽니다.
5. 포털의 **Configuration**에서 심사 모델이 `insights-judge`(`gpt-5.6-sol`)인지 확인합니다.
6. RBAC 전파가 끝난 뒤 페이지를 새로 고친 다음 **Run scan now**를 선택합니다.

모든 검사를 통과한 뒤에도 스캔이 계속 실패하면 구독 ID와 프로젝트 ID, 에이전트 이름/버전, 실패 시각(UTC), 스크린샷, 그리고 가능하면 요청 ID를 기록해 둡니다. Agent Insights는 미리 보기 서비스이므로 남은 실패의 원인은 서비스 용량, 지역별 활성화 여부 또는 다른 백엔드 종속성일 수 있습니다. 실행이 진행 중일 때는 모니터를 반복해서 재설정하거나 다시 만들지 않습니다.

### 배운 점

- 프로젝트 관리 ID에 **Foundry User**를 할당하자 문서화된 데이터 평면 액세스 문제는 해결되었지만, Hosted Agent Insights의 사전 요구 사항을 모두 충족하지는 못했습니다.
- Application Insights에 대한 Azure **Reader**는 문서화된 트레이스 역할이 아닙니다. **Monitoring Reader**를 사용합니다.
- Hosted Agent를 대화형으로 이용하는 사용자에게는 **Foundry Project Manager**가 필요하지만, Prompt Agent 사용자에게는 **Foundry User**만 있으면 됩니다.
- 스캔하려면 GPT-5 이상의 심사 모델 배포가 구성되어 있어야 합니다. mini와 nano 변형도 지원하지만, 발견 사항의 품질을 높이려면 더 큰 모델을 권장합니다.
- Insights 조회가 성공했는데 결과가 비어 있다면 발견 사항이 생성되지 않았다는 뜻입니다. 스캔 종속성 실패와는 다릅니다.
- 검증 환경에서는 `gpt-5.4`를 사용한 실행이 `ServiceUnavailable`로 즉시 실패했지만, 모니터를 `gpt-5.6-sol` 기반의 `insights-judge`로 바꾸자 성공했습니다. 문서에 적힌 GPT-5 이상이라는 넓은 조건을 충족하는 모델이라도 미리 보기 Insights 백엔드에서는 사용할 수 없는 경우가 있습니다.
- 워크숍 중에 심사 모델을 직접 배포하느라 시간을 낭비하지 않도록 셋업 단계에서 배포합니다. 지역에 `gpt-5.6-sol`이 없으면 리소스를 만들기 전에 사전 검사에서 멈춥니다.

<br/>

## Insights 실행이 TooManyRequests로 실패하는 경우

### 증상

> The analysis model remained rate-limited after automatic retries. Try again later.

### 원인과 해결 방법

Insights는 조회 기간(lookback window) 안의 모든 트레이스를 심사 모델로 읽습니다. 도구 호출이 많은 트레이스 약 100개가 용량이 200(분당 토큰 200,000개)인 `insights-judge`에 과부하를 일으켰습니다. 이제 셋업 단계에서 용량 500으로 배포하며(`infra/main.parameters.json`), 사전 검사에서는 그만큼의 `gpt-5.6-sol` 할당량을 요구합니다. 배포 용량을 수동으로 바꿨다면 `azd provision`이 다시 500으로 되돌립니다.

할당량이 부족하면 대신 조회 기간을 줄입니다. 04단계를 `--repeats 1`(`-Repeats 1`)로 실행한 다음, 바로 이어서 05단계를 `--lookback-hours 1`(`-LookbackHours 1`)로 실행합니다.

<br/>

## 생성된 루브릭에 Hosted Agent의 지침이 없다고 나오는 경우

### 증상

초안 평가자 `contoso-travel-scorecard-draft`의 세부 정보에 다음 내용이 표시됩니다.

> `Generated with input-quality warnings: The agent has no instructions.`

### 의미와 대응

Foundry는 Prompt Agent에서는 전체 지침을 가져올 수 있지만, Hosted Agent의 지침은 배포된 코드/구성 안에 패키징되어 있습니다. 따라서 생성 소스 중 Agent 소스는 설명과 도구 메타데이터는 제공하지만 전체 지침 텍스트는 노출할 수 없습니다.

`src/scripts/build-scorecard.cs`(06단계)는 baseline 지침 전체, Contoso 여행 정책, 스코어카드 가이드, 저장된 Insights 발견 사항을 Prompt 소스로 제공하며, v1이 탐색 질문에 답한 트레이스와 탐색 질문도 함께 제공합니다. 실질적인 영향이 없는 경고를 없애려고 생성을 반복하기보다는 반환된 초안을 검토합니다. 초안으로는 아무것도 채점하지 않습니다. 고정 스코어카드인 `contoso-travel-scorecard`는 [`data/scorecard.json`](../data/scorecard.json)의 내용으로 등록되며 이 경고가 붙지 않습니다. 06단계를 다시 실행해도 기존 평가자 두 개를 모두 재사용하며 중복을 만들지 않습니다. 초안 요청의 Operation-Id는 입력값의 해시이므로 같은 요청을 다시 시도하면 같은 작업이 반환됩니다.

경고를 숨기려는 목적만으로 평가자를 복제하지 않습니다. 고정 스코어카드는 검토자가 평가 항목(dimension), 설명, 가중치, 적용 여부, 임계값을 바꿀 때만 변경합니다. 이때는 `data/scorecard.json`을 편집하고 새 버전으로 등록한 다음, `src/agent/eval.yaml`이 새 버전을 가리키도록 하고 모든 버전을 다시 채점합니다([`src/agent/README.md`](../src/agent/README.md#evalyaml-the-shared-scoring-setup) 참고).

<br/>

## 힐 클라이밍에서 더 높은 점수가 보합(flat)으로 판정되는 경우

### 증상

`07-score compare`에서 어떤 시도의 평균 점수가 지금까지의 최고 버전보다 높은데도 판정이 `flat`이고 최고 버전이 바뀌지 않습니다.

### 원인

에이전트와 심사 모델이 모두 모델이므로 점수는 라운드마다 오르내립니다. 한 실행 사례에서는 같은 v1이 동일한 테스트 질문 24개로 진행한 세 라운드에서 각각 0.70, 0.67, 0.74를 받았습니다. `compare`는 각 테스트 질문을 지금까지의 최고 버전이 같은 질문에서 받은 결과와 짝지어, 그 차이의 95% 부트스트랩 구간을 계산합니다(고정 시드로 4,000번 리샘플링). 구간 전체가 0보다 클 때만 `up`입니다.

### 해결 방법

문제가 생긴 것이 아닙니다. 이 단계는 보합으로 보고합니다. 더 나아졌을 수도 있지만 점수로는 아직 판단할 수 없습니다. 평균이 올랐더라도 [`data/scorecard.json`](../data/scorecard.json)의 정책 평가 항목이 뚜렷하게 떨어지면 해당 버전이 `stay: policy went down`으로 거부될 수도 있습니다. 구간을 좁히려면 두 버전을 더 많은 라운드로 채점합니다(`07-score run --label <label> --repeats 3`은 해당 레이블에 라운드 3개를 추가합니다). 테스트 질문은 바뀌지 않습니다.

<br/>

## 채점 결과에 오류 답변이 나오는 경우

### 증상

`07-score run`이 라운드를 `completed (N passed, M failed, K errored)`로 출력하는데 K가 0보다 크고, `compare`에서 어떤 버전의 채점된 답변이 72개보다 적게 집계됩니다.

### 원인

Foundry가 답변을 끝까지 처리하지 못하면 그 답변은 오류(errored)로 처리됩니다. 에이전트의 응답이 실패한 경우(`Agent response '...' ended with status 'failed'`)와 심사 모델이 스코어카드 평가 항목을 적용 대상으로 표시하고도 점수를 비워 둔 경우(`'policy_decision'.score must be integer 1-5 when applicable, got None`)가 여기에 해당합니다. 실제 실행에서는 두 경우 모두 드물어서 답변 100개 중 몇 개 정도였습니다. 고정 스코어카드는 적용되는 평가 항목을 항상 채점하도록 심사 모델에 요청하므로 두 번째 경우는 드물게 발생합니다.

### 해결 방법

스크립트에서 고칠 것은 없습니다. 오류 답변은 0점으로 계산하지 않고 평균과 힐 클라이밍에서 제외하며, 질문의 라운드 중 하나라도 채점되었다면 그 질문은 그대로 집계됩니다. 오류 답변이 많으면 Foundry에서 해당 라운드의 평가를 확인한 다음 레이블을 다시 채점합니다. `07-score run --label <label> --repeats 1`(`-Repeats 1`)은 라운드를 하나 추가합니다.

<br/>

## 답변당 비용이 대시로 표시되는 경우

### 증상

클라이밍 표의 **Cost / answer** 열에 일부 버전의 값이 `—`로 표시됩니다.

### 원인과 해결 방법

비용은 Foundry가 채점된 답변마다 기록하는 토큰 수와 답변한 배포의 가격으로 계산하며, 가격은 [`data/model-prices.json`](../data/model-prices.json)에서 가져옵니다. Foundry는 Model Router가 고른 모델이 아니라 배포 이름을 보고하므로 Model Router를 사용하는 버전에는 가격이 없습니다. 파인튜닝한 학생 모델(student)도 목록에 없습니다. 배포 가격을 알고 있다면 가격의 출처와 날짜를 함께 적어 그 배포를 `model-prices.json`에 추가합니다.

<br/>

## 트레이스를 생성할 때 대화 하나를 재사용하는 경우

### 증상

학습 질문 프롬프트 여러 개에서 같은 `Session`과 `Conversation` 식별자가 나옵니다.

### 원인과 해결 방법

`azd ai agent invoke`는 기본적으로 에이전트별로 세션을 유지합니다. 같은 대화를 재사용하면 원래 서로 독립적이어야 하는 지도 파인튜닝(SFT) 예제가 이전 턴으로 오염됩니다.

`src/scripts/run-questions.cs`(04단계와 09단계에서 사용)는 `--new-session`과 `--new-conversation`을 함께 사용해 지정한 버전을 호출합니다. 긴 실행을 계속 진행하기 전에 처음 저장된 답변 두 개의 대화 ID가 서로 다른지 확인합니다.

<br/>

## 남겨 둔 v1을 호출할 때 프로토콜을 결정할 수 없는 경우

### 증상

> cannot determine protocol for agent version "1" because deployed protocol metadata reflects version "2"

### 원인과 해결 방법

v1을 계속 호출할 수 있더라도 기본 엔드포인트 메타데이터는 최신 버전에 속합니다. 특정 버전을 호출할 때는 `--protocol responses`도 지정해야 합니다. `run-questions.cs`와 08, 09, 11단계의 스모크 테스트는 항상 `--version N --protocol responses --new-session --new-conversation`을 전달하므로, 질문은 지정한 버전으로 실행되고 포털은 현재 버전을 그대로 유지합니다.

<br/>

## 질문 실행이 토큰 속도 제한에 걸리는 경우

### 증상

> Model deployment rate limit exceeded ... requests to gpt-5.4 ... exceeded token rate limit

### 원인과 해결 방법

도구 호출이 많은 답변은 토큰을 많이 사용하며, 초기 빌드에서는 `gpt-5.4`를 용량 10으로 배포했습니다. 이제 셋업 단계에서 `gpt-5.4`, `gpt-5.4-mini`, `model-router`를 용량 300으로 배포하며, 이 할당량이 없으면 사전 검사에서 시작을 거부합니다. 그래도 제한에 걸리면 `--parallel 1`(`-Parallel 1`)로 해당 단계를 다시 실행합니다. 실행마다 새로운 시간 범위를 기록하므로 일부만 완료된 실행이 섞이지 않습니다. 질문 사이의 간격을 기본값인 2초보다 길게 두려면 앱을 직접 실행합니다. 예를 들어 `dotnet run --file src/scripts/run-questions.cs -- --set exploring --version 1 --repeats 3 --pause 10`처럼 실행합니다(bash와 PowerShell에서 같은 명령).

<br/>

## 파인튜닝 제출이 모델 계약 때문에 거부되는 경우

### Standard 학습 유형 실패

학습 파일과 검증 파일은 업로드되지만 작업 생성이 다음 메시지와 함께 실패합니다.

> The specified base model gpt-5.4-mini-2026-03-17 does not support fine-tuning with Standard TrainingType.

파인튜닝 확장에서 플래그만으로 제출하면 기본값인 `Standard`가 사용됩니다. 그래서 09단계 `submit`은 다음 내용을 명시한 작업 YAML을 제출합니다.

```yaml
extra_body:
  trainingType: GlobalStandard
```

### 지도 학습 방식 실패

학습 유형을 바로잡은 뒤에는 `gpt-5.4-mini`가 다음 메시지를 반환합니다.

> Finetuning with gpt-5.4-mini-2026-03-17 requires the reinforcement method of finetuning.

실시간 카탈로그에 `globalFineTune=true` 기능이 있다고 해서 지도 파인튜닝을 지원하는 것은 아닙니다. 이 트레이스 코퍼스는 SFT용으로 검토한 입력/출력 데이터이며, 보정된 강화 학습 데이터 세트와 채점기(grader)가 아닙니다.

2026년 12월 기준으로 이 리포지토리는 `gpt-4.1-mini` 버전 `2025-04-14`를 학생 모델의 기본 모델로 사용합니다. 이 모델은 지도 파인튜닝과 글로벌 파인튜닝, Responses, Agents v2를 지원합니다. 실시간 카탈로그 기준으로 파인튜닝과 추론의 사용 중지 날짜는 모두 2027년 4월 14일입니다. 셋업 단계에서 용량 100의 기본 모델을 배포하고, 사전 검사에서 `globalFineTune` 기능을 확인하며, 09단계에서는 검토를 마친 답변을 학습용으로 30개 이상, 검증용으로 6개 이상 제출하기 전에 파인튜닝 할당량을 확인합니다.

작업 생성이 실패하면 작업 ID는 저장되지 않습니다. 모델 계약이 바뀐 뒤에는 출처 정보(provenance)에 올바른 학생 기본 모델이 기록되도록 `curate`를 다시 실행한 다음 `submit`을 다시 실행합니다. 앞서 업로드한 파일이 Foundry에 남아 있을 수 있지만, 스크립트는 이 파일을 절대 삭제하지 않으며 완료된 학습 작업으로 착각하지도 않습니다.

### 파인튜닝 상태 출력에서 JSON 앞뒤로 텍스트가 섞이는 경우

확장은 `--output json`으로 요청한 JSON 앞에 경고, 스피너 제어 코드, 제목을 출력할 수 있습니다. `deploy` 단계는 azd의 전체 출력을 `job-status.raw.log`에 보관하고, `src/scripts/fine-tune-job.cs`는 JSON 부분을 `job-status.json`에 저장한 뒤 이 파일에서 상태를 읽습니다. JSON이 전혀 없으면 이 단계는 종료 코드 20과 함께 `The fine-tuning output did not contain valid JSON; inspect <file>.`을 출력하고 멈춥니다. 원시 로그를 확인합니다. 이 문제는 모델을 배포하기 전에 발생하므로 `deploy`를 다시 실행해도 안전합니다.

환경에서 처음 실행하는 파인튜닝 명령(보통 `submit`)이 `azure.ai.finetune`을 초기화합니다. 이 명령은 `Environment not configured. Running implicit initialization...`을 출력하고, 스크립트가 전달한 엔드포인트의 프로젝트를 구독에서 찾은 다음, `AZURE_ACCOUNT_NAME`, `AZURE_PROJECT_NAME`, `AZURE_RESOURCE_GROUP_NAME`, `AZURE_TENANT_ID`를 azd 환경에 저장합니다. 이후 `status`, `deploy` 같은 명령은 `Warning: Environment is already configured. The --subscription and --project-endpoint flags are being ignored.`를 출력하고 저장된 값을 사용합니다. 이 경고가 나오는 것은 정상입니다. 저장된 값은 같은 환경의 엔드포인트에서 가져온 값이기 때문입니다. 경고에는 프로젝트가 표시되지 않으므로 대신 `azd env get-values`로 확인합니다. `AZURE_ACCOUNT_NAME`과 `AZURE_PROJECT_NAME`이 각각 `AZURE_AI_ACCOUNT_NAME`, `AZURE_AI_PROJECT_NAME`과 일치해야 합니다. 경고를 없애려는 목적만으로 `azd ai finetuning init`을 실행하거나 작업을 하나 더 제출하지 않습니다.

<br/>

## Agent Optimizer가 선택한 엔드포인트 대신 가장 최근에 배포한 버전을 대상으로 삼는 경우

### 증상

엔드포인트는 최적화하려던 버전으로 라우팅되어 있지만, Agent Optimizer 상태에는 다른 `agent_version`과 함께 최신 버전에 해당하는 기준 점수가 표시됩니다.

### 원인과 해결 방법

엔드포인트를 다시 라우팅하면 트래픽 선택은 바뀌지만 azd의 `AGENT_CONTOSO_TRAVEL_VERSION`을 갱신하지는 않으므로, 이 값에는 여전히 가장 최근에 배포한 버전이 기록되어 있습니다. Agent Optimizer는 구성에 다른 버전이 지정되어 있어도 제출할 때 이 azd 값을 읽습니다.

10단계 `submit`에 `--from-label <label>`(`-FromLabel <label>`)을 지정하면 azd 값을 해당 레이블의 버전으로 잠시 바꾼 다음, 원래 값으로 복원하고 azd가 덮어쓴 구성 폴더를 모두 되돌립니다([다음 항목](#agent-optimizer가-baseline-구성을-덮어쓰는-경우) 참고). 07단계는 Foundry 평가마다 버전을 명시하므로 이 작업이 필요하지 않습니다. 잘못된 `agent_version`을 보고하는 작업은 취소하고, 해당 작업의 `.azure/<env>/optimizer/operation-id.txt`(Git이 무시하는 파일)만 삭제한 다음 다시 제출합니다.

<br/>

## Agent Optimizer가 baseline 구성을 덮어쓰는 경우

### 증상

`azd ai agent optimize`(submit 또는 apply)를 실행한 뒤 `git status`에 `src/agent/.agent_configs/baseline/instructions.md`와 `metadata.yaml`이 변경된 것으로 표시됩니다. 이제 두 파일에는 작업의 시작점이 된 지침과 모델이 들어 있습니다. 예를 들어 두 번째 라운드라면 v3-tools의 지침과 모델입니다.

### 원인

azd는 작업이 어느 버전에서 시작했든 `submit`과 `apply` 모두에서 작업의 시작점을 `src/agent/.agent_configs/baseline/`에 씁니다. 각 버전은 자체 구성 폴더에서 배포되며, Model Router 폴더와 학생 모델 폴더도 `baseline/instructions.md`를 읽습니다. 따라서 baseline을 덮어쓰면 이후에 배포하는 v1, v2, v2-quality, v2-alt가 경고 없이 달라집니다. 이미 기록된 점수는 각각 변경할 수 없는 에이전트 버전을 가리키므로 그대로 유효합니다.

### 해결 방법

10단계는 `submit`과 `apply`를 실행할 때마다 먼저 `src/agent/.agent_configs/`를 복사해 두었다가, azd가 변경한 폴더를 모두 되돌리고 `Kept .agent_configs/baseline as it was; ...`를 출력합니다. `apply`는 새 후보의 폴더만 유지합니다. `azd ai agent optimize`를 직접 실행했다면 다른 버전을 배포하기 전에 폴더를 되돌립니다.

```bash
# zsh/bash
git checkout -- src/agent/.agent_configs/baseline/
```

```powershell
# PowerShell
git checkout -- src/agent/.agent_configs/baseline/
```

`tests/ContosoTravel.Tests/Scripts/OptimizeScriptTests.cs`는 실제 azd와 같은 방식으로 baseline을 덮어쓰는 테스트용 가짜 azd를 사용해 bash와 PowerShell에서 두 단계를 모두 실행합니다.

<br/>

## RBAC 범위 참고 사항

- 엔드포인트를 호출하기만 하는 애플리케이션에는 프로젝트 또는 에이전트 범위의 **Foundry Agent Consumer**를 사용합니다.
- Travel Concierge Portal은 활성 엔드포인트 선택기와 변경할 수 없는 버전 메타데이터를 읽으므로 계정 범위의 **Foundry User**도 추가로 할당받습니다. 호출만 하는 애플리케이션에서는 이 역할을 생략해야 합니다.
- 현재 Foundry 프로젝트나 Hosted Agent에는 **Azure AI Developer**를 사용하지 않습니다. Microsoft 문서에서는 이 역할을 Azure Machine Learning 작업 영역과 이전 Foundry 허브용으로 안내합니다.
- 이전 반복(iteration)에서 만든 환경에는 불필요한 역할 할당이 남아 있을 수 있습니다. 새 배포는 [`infra/README.md`의 RBAC 섹션](../infra/README.md#rbac)을 따릅니다. 단계 스크립트는 `rg-contoso-travel-NNNNNN` 이외의 리소스 그룹은 절대 건드리지 않습니다.
- 포털은 시스템 할당 ID로 이미지를 가져옵니다. `infra/modules/web-lookups.bicep`은 레지스트리의 권한 모드를 읽어 가져오기(pull) 역할을 고릅니다. 기본 모드에서는 **AcrPull**을 고르고, 레지스트리가 AcrPull을 무시하는 **RBAC Registry + ABAC Repository Permissions**(`AbacRepositoryPermissions`)를 사용하면 **Container Registry Repository Reader**를 고릅니다. 03단계도 같은 규칙을 확인합니다.

<br/>

## 삭제 후 Foundry 계정과 프로젝트가 남는 경우

### 증상

12단계는 최대 1시간이 걸릴 수 있습니다. Azure가 Foundry 계정과 기본 프로젝트를 삭제하지 못할 수 있습니다. 남은 리소스가 모델 배포 없는 Foundry 계정/프로젝트뿐이라고 확인되고 azd가 성공했거나 알려진 기본 프로젝트 시간 초과를 보고했다면, 스크립트는 제한적 성공 경고와 함께 종료 코드 0으로 끝납니다.

```text
rg-contoso-travel-NNNNNN still exists (azd down exit code 1). Remaining resources:
  Microsoft.CognitiveServices/accounts <account ID>
  Microsoft.CognitiveServices/accounts/projects <project ID>
Limited success: only the Foundry accounts/projects above remain in rg-contoso-travel-NNNNNN; no model deployments were listed.
The resource group and these resources still exist and may incur costs (including hosted-agent usage). Check Azure billing and retry cleanup later. azd exit code: 1.
```

리소스 그룹 삭제는 `ResourceGroupDeletionTimeout`으로 실패하고 롤백됩니다. 리소스를 직접 삭제해도 실패합니다.

- 프로젝트: `CannotDeleteDefaultProject: Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.`
- 계정: `CannotDeleteResource: Cannot delete resource while nested resources exist` 뒤에 프로젝트 ID가 이어집니다.

### 원인

2026-11-30에 확인한 Azure 플랫폼 문제입니다. Azure는 Foundry 계정의 기본 프로젝트를 계정 삭제 과정에서만 삭제하고, 그 프로젝트가 있는 동안에는 계정 삭제를 거부합니다. 그래서 직접 삭제하든 리소스 그룹을 삭제하든 이 리소스를 제거할 수 없습니다. 이 문제는 `eastus2`, `eastus`, `swedencentral` 지역과 `2024-10-01`부터 `2026-11-15-preview`까지의 모든 API 버전에서 재현되었고, 배포, 에이전트, 연결이 전혀 없는 최소 구성 계정에서도 마찬가지였습니다. 계정의 `defaultProject`를 다른 값으로 설정하면 요청은 받아들여지지만 무시되며, 기본 프로젝트가 아닌 프로젝트는 정상적으로 삭제됩니다. 삭제 작업에는 강제 삭제나 연쇄 삭제 옵션이 없습니다. azd 자체의 Foundry 공급자(`microsoft.foundry`)도 같은 순서로 삭제하다가 같은 문제를 겪습니다. 템플릿이나 후크 때문에 생기는 문제가 아닙니다.

모델 배포도 계정 삭제를 막기 때문에(`CannotDeleteAccountWithDeployments`) `predown` 후크는 azd가 리소스 그룹을 삭제하기 전에 모든 모델 배포를 삭제합니다.

### 남는 것

제한적 성공 메시지는 리소스 그룹과 나열된 Foundry 계정/프로젝트가 남아 있고, 모델 배포 쿼리에서 배포가 하나도 반환되지 않았다는 뜻입니다. 모든 요금 부과가 멈췄다고 보장하지는 않으므로 Azure 청구 내역과 Hosted Agent 사용량을 확인합니다. 다른 리소스나 배포가 남아 있거나, 쿼리가 실패했거나, 리소스 그룹이 남아 있는데 목록이 비어 있거나, 알 수 없는 azd 오류가 발생하면 대신 0이 아닌 종료 코드로 끝납니다. azd 출력은 azd가 끝난 뒤에 표시됩니다.

### 할 일

- 나열된 리소스와 Azure 청구 내역을 확인한 다음, 로컬 azd 환경이 아직 있다면 나중에 12단계를 다시 실행합니다. 리소스 그룹이 사라지고 azd가 성공하면 스크립트가 `Deleted and purged rg-contoso-travel-NNNNNN.`을 출력합니다.
- 또는 Azure에서 문제가 해결된 뒤 Azure 포털에서 리소스 그룹을 삭제하고, `azd env remove contoso-travel-NNNNNN`으로 로컬 환경을 제거합니다. 이 명령은 각 단계에서 저장한 출력을 포함해 `.azure/contoso-travel-NNNNNN/` 아래의 로컬 파일만 삭제합니다.
- 다른 삭제 방법으로 다시 시도하지 않습니다. 위의 방법은 모두 테스트했으며 같은 방식으로 실패합니다. 새 환경에는 새 임의 접미사와 새 리소스 이름이 붙으므로 남은 리소스가 다음 실행을 막지 않습니다.

`predown` 후크와 삭제(teardown) 순서는 [`infra/README.md`](../infra/README.md#teardown)에서 설명합니다.
