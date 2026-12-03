🌐 [English](README.md) | **한국어**

# Microsoft Foundry와 GitHub Copilot으로 에이전트 최적화하기

**참가자 가이드**

이 가이드는 Contoso Travel 컨시어지를 "작동한다"에서 "더 나아졌다는 것을 알고, 앞으로도 계속 더 낫게 만들 수 있다"까지 끌어올립니다. 모든 단계에서 실제 Microsoft Foundry 리소스를 사용하므로, 화면에 보이는 것은 모두 직접 얻은 결과입니다. 그룹을 대상으로 워크숍을 이끈다면 [진행자 노트](facilitator-notes.ko.md)도 함께 읽어 두는 것이 좋습니다.

## 여기서 시작하기: GitHub Copilot의 안내 받기

GitHub Copilot Chat을 열고, 기본 에이전트에게 워크숍을 단계별로 진행하도록 도와 달라고 요청하는 것을 권장합니다. 사용하는 셸을 채워 넣은 다음, 이 프롬프트를 붙여 넣어 시작합니다.

```text
instructions/README.ko.md를 "시작하기 전에" 섹션부터 한 단계씩 안내해 주세요.
저는 <bash | PowerShell 7>에서 스크립트를 실행합니다.
단계마다 다음과 같이 해 주세요.
1. 이 단계가 무엇을 하는지, 그리고 힐 클라이밍(hill climbing)에 왜 중요한지 두세 문장으로 알려 주세요.
2. 제 셸에서 실행할 정확한 명령을 알려 주세요.
3. 제가 명령을 실행하고 결과를 붙여 넣을 때까지 기다려 주세요.
4. 결과를 쉬운 말로 설명해 주세요. 무엇이 잘되었는지, 무엇을 지켜봐야 하는지, 다음 단계에 어떤 의미가 있는지 알려 주세요.
클라우드 리소스를 만들거나 변경하거나 삭제하는 명령은 직접 실행하지 말아 주세요. 그런 명령은 제가 실행하겠습니다.
```

진행하는 동안 **💬 Copilot에게 묻기** 상자를 찾아봅니다. 이 상자에 있는 프롬프트는 선택 사항이며, 각 단계가 만들어 낸 결과를 이해하도록 돕습니다. 요약이나 비교, 또는 들려줄 이야기를 얻을 수 있습니다. `<env>`는 환경 이름(`contoso-travel-NNNNNN`)으로 바꿉니다.

> **bash 또는 PowerShell?** 모든 단계에는 명령이 두 개씩 있습니다. 하나는 zsh 또는 bash용(macOS, Linux, WSL, Codespaces, Dev Container)이고, 다른 하나는 PowerShell 7.6 이상용(Windows)입니다. 두 명령은 같은 일을 하므로 사용하는 셸에 맞는 명령을 실행합니다. Windows PowerShell 5.1에서는 `.ps1` 스크립트를 실행할 수 없으므로, Windows에서는 PowerShell 7(`pwsh`)을 열고 그 안에서 명령을 실행합니다. 옵션은 각 셸의 스타일을 따릅니다. 예를 들어 bash에서는 `--repeats 2`, PowerShell에서는 `-Repeats 2`를 씁니다. 본문에서 `07-score compare`처럼 스크립트 이름만 언급할 때는 `./scripts/07-score.sh compare` 또는 `./scripts/07-score.ps1 compare`를 실행합니다.

---

## 중심이 되는 네 가지 Foundry 기능

워크숍 전체가 네 가지 Microsoft Foundry 기능을 중심으로 짜여 있습니다.

| 기능 | 막 | 하는 일 | 확인하는 곳 |
|---|---|---|---|
| 🔍 **Insights** | 2 | 많은 트레이스를 읽고, 반복되는 문제를 묶어 쉬운 말로 발견 사항을 정리합니다. | Foundry → contoso-travel → **Insights** |
| 📏 **Rubric Evaluator** | 3 | 모든 버전을 같은 스코어카드로 채점합니다. v1의 트레이스와 Insights 발견 사항으로 스코어카드 초안도 만들어, 스코어카드가 어디에서 비롯되는지 보여 줍니다. | Foundry → **Evaluations** |
| 🔀 **Model Router** | 3 | 요청마다 적합한 모델을 고르는 단일 배포입니다. 이것이 v2입니다. | Foundry → **Models** → `model-router` |
| ⚙️ **Agent Optimizer** | 4 | 한 라운드에 지침(instructions) 변경안 네 가지를 제안하고, 연습 질문 24개로 시험합니다. 검토와 결정은 여러분이 합니다. | Foundry → contoso-travel → **Optimize** |

네 기능은 앞 기능의 결과를 바탕으로 차례로 이어집니다. **Insights**는 *무엇이* 잘못되는지 알려 주고, **Rubric Evaluator**는 이를 *측정하는 방법*으로 바꾸며, **Model Router**는 처음으로 측정하는 변경이고, **Agent Optimizer**는 더 많은 변경을 시도하는 일을 자동화합니다. 파인튜닝(v2-alt)은 주인공이 아니라 보조 비교입니다.

---

## 1분 만에 보는 이야기

Contoso에는 여행 컨시어지 하나와, 성공의 기준을 정하는 세 사람이 있습니다.

- **여행자 Krystal:** 유용하면서도 정책을 준수하는 여행 지원.
- **CFO Andre:** 근거를 들어 설명할 수 있는 품질, 그리고 감당할 수 있는 비용과 속도.
- **아키텍트 Lydia:** 모델과 요구 사항이 바뀌어도 뒤처지지 않는 개선 프로세스.

컨시어지는 세 가지를 갖춰야 합니다. **정확성**(여행 정책 준수), **충분한 속도**, **감당할 수 있는 비용**입니다. 모델과 요구 사항은 계속 바뀌므로, "좋다"는 판단은 가정이 아니라 측정으로 내려야 합니다. 워크숍은 네 막으로 진행됩니다.

| 막 | 질문 | 할 일 |
|---|---|---|
| **1. 작동하게 만들기** | 출시할 수 있습니까? | 강력한 모델 하나로 컨시어지를 빌드하고 배포합니다. 이것이 **v1**입니다. |
| **2. 어디서 어려움을 겪는지 이해하기** | 어디서, 왜 잘못됩니까? | v1에게 질문을 많이 하고, 트레이스를 읽고, 🔍 **Insights**가 패턴을 찾아내게 합니다. |
| **3. 더 낫게 만들기** | 변경이 실제로 더 낫습니까? | 📏 **Rubric Evaluator** 스코어카드로 v1을 채점하고, 앞에서 알아낸 내용으로 Rubric Evaluator가 스코어카드 초안을 만드는 과정을 본 다음, 한 번에 하나씩 변경을 시도하고(🔀 **Model Router**, 원하면 파인튜닝한 모델도) 각 변경을 같은 방식으로 채점합니다. |
| **4. 확장할 수 있게 만들기** | 모든 것을 손으로 하지 않고도 계속 개선할 수 있습니까? | ⚙️ **Agent Optimizer**가 더 나은 지침을 제안하게 하고, 트레이스가 가리킨 도구를 고친 다음, 다시 오릅니다. 모든 단계를 여러분이 검토하고 다시 테스트한 뒤, 무엇을 라이브로 전환할지 결정합니다. |

네 막은 모두 단순한 루프를 바탕으로 합니다. **살펴보기 → 이해하기 → 측정하기 → 한 가지 바꾸기 → 다시 테스트하기 → 결정하기 → 반복하기.**

### 핵심 아이디어: 힐 클라이밍

힐 클라이밍은 워크숍 전체를 하나로 꿰는 실입니다. 모든 막이 이 아이디어로 되돌아옵니다.

안개 속에서 언덕을 오른다고 상상해 보겠습니다. 정상이 보이지 않으니 전체 경로를 미리 계획할 수 없습니다. 그래도 *할 수 있는* 일은 다음과 같습니다.

1. **지금 서 있는 위치를 압니다.** 바로 v1의 점수입니다. v1은 첫날의 초안으로, 첫 버전이 대개 그렇듯 원래 도구 위에 짧은 지침만 얹은 상태입니다.
2. **한 걸음 내딛습니다.** 모델, 지침, 도구 중 한 가지만 바꿉니다.
3. **같은 계기로 고도를 확인합니다.** 같은 테스트 질문, 같은 고정 스코어카드, 같은 심사 모델(judge)을 사용합니다.
4. **확실히 올라갔을 때만 그 걸음을 유지합니다.** 점수는 실행할 때마다 흔들리므로, "확실히"란 그 흔들림을 넘어서면서도 정책 결정을 하나도 놓치지 않았다는 뜻입니다. 뒤로 물러서는 것은 실패가 아닙니다. 어느 쪽으로 가면 *안 되는지* 알려 주기 때문입니다.
5. **지금까지의 최고 버전에서 이 과정을 반복합니다.**

모든 시도는 지금까지의 최고 버전에서 한 가지만 바꿉니다.

| 시도 | 바꾸는 한 가지 | 막 |
|---|---|---|
| **v2** | 모델: Model Router가 요청마다 모델을 고릅니다 | 3 |
| **v3** | 지침: 여러분이 검토한 Agent Optimizer의 후보 | 4 |
| **v3-tools** | 도구: 툴셋(toolset) 2가 트레이스에서 부족하다고 드러난 부분을 고칩니다 | 4 |
| **v4** | 다시 지침: 옵티마이저의 두 번째 라운드 | 4 |

`07-score compare`는 클라이밍을 계단 차트로 그립니다. 시도마다 막대가 하나씩 있고, 새로운 최고 버전이 된 시도의 막대는 녹색이며, 지금까지의 최고 점수는 선으로 나타냅니다. 이 선은 시도가 확실히 올라갈 때만 움직이므로 절대 내려가지 않습니다.

각 시도는 미리 알고 있는 답이 아니라 점수가 답해 주는 질문입니다. 바로 이것이 핵심입니다. **가져갈 것은 승자가 아니라 클라이밍입니다.** 다음 달이면 모델, 가격, 요구 사항이 바뀌겠지만, 같은 클라이밍은 그때도 여전히 통합니다.

힐 클라이밍을 각 막에 대응시키면 다음과 같습니다.

| 막 | 힐 클라이밍 단계 |
|---|---|
| 1. 작동하게 만들기 | 작동하는 v1로 언덕에 올라섭니다. |
| 2. 어디서 어려움을 겪는지 이해하기 | 주위를 둘러봅니다. 어느 방향이 유망해 보입니까? |
| 3. 더 낫게 만들기 | 고도계(고정 스코어카드)를 들고, Rubric Evaluator가 스코어카드를 만드는 방식을 본 다음, v1을 측정하고 첫 번째 한 걸음(v2, 원하면 v2-alt도)을 내딛습니다. |
| 4. 확장할 수 있게 만들기 | 옵티마이저가 걸음을 제안하게 하고(v3, v4), 도구를 고치고(v3-tools), 움직이기 전에 모든 걸음을 같은 고도계로 확인합니다. |

#### 클라이밍 읽기

점수는 흔들립니다. 에이전트의 답변도 심사 모델의 채점도 모델이 만들어 내므로, 같은 버전을 두 번 채점해도 같은 숫자가 나오지 않습니다. 실제 실행 중 한 번은 같은 질문 24개로 세 라운드를 돌렸더니 v1이 0.70, 0.67, 0.74점을 받았습니다. 두 버전 사이의 0.03 차이는 그 흔들림 안에 들어갑니다.

그래서 `compare`는 평균을 단순히 빼지 않습니다. 모든 테스트 질문을 지금까지의 최고 버전에서 같은 질문과 짝지은 다음, 그 차이의 **95% 구간**을 계산합니다. 이 계산은 고정 시드(seed)로 질문 24개를 4,000번 리샘플링하는 부트스트랩(bootstrap)이므로, 같은 점수에서는 항상 같은 구간이 나옵니다. 그런 다음 아래와 같이 판정합니다.

| 판정 | 조건 | 결과 |
|---|---|---|
| **상승(up)** | 구간 전체가 0보다 큰 경우 | 정책 평가 항목(dimension)이 하락하지 않았다면 이 시도가 새로운 최고 버전이 됩니다. |
| **보합(flat)** | 구간에 0이 포함되는 경우 | 최고 버전이 바뀌지 않습니다. 비용이 10% 이상 적게 드는 시도는 더 저렴한 선택지(cheaper option)로 표시됩니다. |
| **하락(down)** | 구간 전체가 0보다 작은 경우 | 최고 버전이 바뀌지 않습니다. |

스코어카드의 정책 평가 항목(`policy_decision`, `checks_before_recommending`)도 같은 검정을 거칩니다. 둘 중 하나라도 확실히 하락하면, 평균이 올라갔더라도 그 걸음은 받아들이지 않습니다. 예약하지 말아야 할 것을 예약하는 컨시어지를 더 낫다고 할 수는 없기 때문입니다.

> **도중에 보합이나 하락 걸음이 나오는 것은 자연스러운 일입니다.** 더 저렴한 모델은 보합이나 그 아래로 나올 수 있고, 연습 질문에서 돋보였던 옵티마이저 후보가 테스트 질문에서는 보합으로 나올 수 있습니다. 이런 결과 하나하나가 가지 말아야 할 방향을 알려 줍니다. 그래도 확실히 도움이 되는 걸음이 있으면 계단 차트는 올라가며, 절대 내려가지 않습니다.

---

## 이 가이드에서 쓰는 용어

| 용어 | 여기서 뜻하는 것 |
|---|---|
| **버전** | 변경할 때마다 에이전트의 새 사본이 만들어지며, 이 사본은 수정할 수 없습니다. 이전 버전도 계속 사용할 수 있으므로 언제든 되돌릴 수 있습니다. |
| **레이블** | 버전을 부르는 알기 쉬운 이름입니다. **v1**, **v2**, **v3**, **v3-tools**, **v4** 같은 이름을 씁니다. 스크립트는 각 레이블이 어느 버전 번호를 가리키는지 기억합니다. |
| **트레이스** | 답변 하나를 단계별로 기록한 것입니다. 에이전트가 어떤 도구를 호출했는지, 무엇이 반환되었는지, 시간이 얼마나 걸렸는지, 토큰을 얼마나 사용했는지가 담깁니다. |
| **도구** | 에이전트가 정보를 찾기 위해 호출하는 함수입니다. 항공편, 호텔, 렌터카를 검색하고, 가격을 조회하고, 정책을 확인하고, 영수증을 읽고, 모의 예약(dry-run booking)을 준비합니다. |
| **툴셋** | 버전이 어느 세대의 도구로 실행되는지를 나타내며, 배포할 때 정해집니다. **툴셋 1**은 v1이 처음 사용하는 원래 도구입니다. **툴셋 2**는 트레이스에서 부족하다고 드러난 부분을 채웁니다. 모든 가격에 통화를 표시하고, 장소가 픽스처(fixture)에 없으면 그렇다고 분명히 답하고, 연결편을 확인하고, 여정과 예약에 여행 기간을 담습니다. |
| **Insights** | 많은 트레이스를 읽고, 반복되는 문제를 묶어 쉬운 말로 발견 사항을 정리하는 Foundry 기능입니다. |
| **스코어카드** | 이 워크숍에서 **Rubric Evaluator**를 부르는 이름입니다. 가중치가 있는 평가 항목(예: "올바른 정책 결정", "숫자가 맞음")으로 이루어진 체크리스트로, 모든 답변을 채점하는 데 씁니다. **고정 스코어카드**인 [`data/scorecard.json`](../data/scorecard.json)은 모든 환경에서 동일하며, 모든 버전을 채점합니다. 3막에서는 비교할 수 있도록 Foundry가 v1의 트레이스로 스코어카드 초안도 만듭니다. |
| **심사 모델** | Rubric Evaluator가 각 답변에 스코어카드를 적용할 때 사용하는 모델(`gpt-5.4-mini`)입니다. |
| **Best so far** | 지금까지의 최고 버전으로, 새로운 시도는 모두 이 버전과 비교합니다. 정책 결정을 하나도 놓치지 않으면서 마지막으로 확실히 올라간 버전이며, 처음에는 v1입니다. |
| **95% 구간** | 두 버전의 실제 차이가 들어 있을 가능성이 높은 범위로, 두 버전이 같은 테스트 질문 24개에서 받은 점수로 계산합니다. 범위 전체가 0보다 클 때만 그 걸음을 상승으로 봅니다. |
| **Model Router** | 요청마다 적합한 모델을 고르는 단일 배포입니다. |
| **파인튜닝** | 더 나은 버전인 **교사 모델**(teacher)이 낸 답변을 검토한 뒤 보여 주어, 더 작고 저렴한 모델인 **학생 모델**(student)을 가르치는 일입니다. |
| **Agent Optimizer** | 여러 지침 변경을 시도하고, 각 변경이 연습 질문에서 어떤 결과를 냈는지 보고하는 Foundry 기능입니다. |

---

## 세 가지 질문 세트

시험 문제로 공부하면 성적은 아무 의미가 없습니다. 그래서 질문을 용도별로 나누었고, 세트끼리 겹치지 않습니다. 자세한 내용은 [`data/README.md`](../data/README.md)에 있습니다.

| 세트 | 개수 | 용도 | 사용하는 곳 |
|---|---:|---|---|
| **탐색** | 36 (쉬움 12, 보통 12, 어려움 12) | v1이 어떻게 동작하는지 파악합니다. 처음 24개(난이도별 8개)는 포털 시나리오 네 개를 포함한 **연습** 질문입니다. | 2막, 스코어카드 초안, 옵티마이저의 연습 |
| **학습** | 48 | 더 작은 모델을 가르칠 v1의 좋은 답변을 모읍니다. | 3막, 파인튜닝 |
| **테스트** | 24 (쉬움 8, 보통 8, 어려움 8) | 모든 버전을 채점합니다. 다른 곳에는 전혀 나오지 않는 새로운 도시와 영수증을 사용합니다. | 3막과 4막의 채점에만 사용 |

---

## 만들게 될 버전

| 레이블 | v1에서 바뀐 점 | 모델 | 만드는 명령 |
|---|---|---|---|
| **v1** | 없음. 툴셋 1에 첫날 지침을 갖춘 출발점 | `gpt-5.4` | `02-setup` |
| **v2** | 모델: Model Router가 요청마다 모델을 고름(Balanced 라우팅) | `model-router` | `08-model-router` |
| **v2-quality** | 모델: Quality 라우팅 모드의 Model Router | `model-router-quality` | `08-model-router`, quality 모드 |
| **v2-alt** | 모델: v1의 가장 좋은 답변으로 학습시킨 더 작은 모델 | `contoso-student` | `09-fine-tune` |
| **v3** | 지침: Agent Optimizer가 제안하고 여러분이 검토한 지침 | 최적화한 버전과 같음 | `11-promote deploy` |
| **v3-router**(선택) | Model Router에서 실행하는 v3의 지침: v3에서 한 가지만 바꿈 | `model-router` | `11-promote router` |
| **v3-student**(선택) | v3의 답변으로 파인튜닝한 작은 모델에서 실행하는 v3의 지침: v3에서 한 가지만 바꿈 | `contoso-student-v3` | `09-fine-tune`, 교사 모델 v3 |
| **v3-tools** | 수정한 도구인 툴셋 2에서 실행하는 v3의 지침과 모델: v3에서 한 가지만 바꿈 | v3과 같음 | `11-promote tools` |
| **v3-tools-student**(선택) | v3-tools의 답변으로 파인튜닝한 작은 모델에서 실행하는 v3-tools: v3-tools에서 한 가지만 바꿈 | `contoso-student-v3-tools` | `09-fine-tune`, 교사 모델 v3-tools |
| **v4** | 다시 지침: 지금까지의 최고 버전에서 시작한 옵티마이저의 두 번째 라운드로, 여러분이 검토함 | 최적화한 버전과 같음 | `11-promote deploy --label v4` |

모든 버전은 출발한 버전에서 **한 가지**만 바꾸므로, 무엇 때문에 차이가 생겼는지 알 수 있습니다. 포털은 **여러분**이 전환하기 전까지 계속 v1을 사용합니다. [`src/agent/.agent_configs/reference/`](../src/agent/.agent_configs/reference/)에는 v1의 트레이스를 바탕으로 직접 작성한 지침이 들어 있습니다. 이 지침은 클라이밍에 포함되지 않지만, 옵티마이저 후보를 검토할 때 좋은 기준이 됩니다.

### 버전과 엔드포인트의 관계

Foundry 안의 세 가지 요소를 떠올려 보면 이해하기 쉽습니다.

```text
contoso-travel (에이전트)
 ├─ 엔드포인트 ── 변하지 않는 URL 하나. "활성 버전" 설정이 응답할 버전을 결정함
 ├─ 버전 1  (v1, gpt-5.4)
 ├─ 버전 2  (v2, model-router)
 └─ 버전 3… (배포할 때마다 하나씩 추가되며, 덮어쓰지 않음)
```

- **배포하면 새 엔드포인트가 아니라 새 버전이 추가됩니다.** 각 버전은 변경할 수 없는 스냅샷(모델, 지침, 구성)입니다. 모든 버전은 같은 에이전트 아래에 있으며, 삭제하기 전까지 클라우드에 남아 있습니다.
- **버전 번호는 레이블이 아닙니다.** Foundry는 배포 순서대로 버전에 번호를 매깁니다(1, 2, 3, …). 레이블은 무엇이 바뀌었는지를 나타냅니다. v3보다 v2-quality를 먼저 만들면 Foundry는 v2-quality를 "버전 3"이라고 부릅니다. 스크립트는 항상 레이블을 사용합니다.
- **엔드포인트는 변하지 않는 URL 하나입니다.** 에이전트가 생긴 순간부터 라이브 상태이며, 버전을 추가해도 바뀌지 않습니다. 엔드포인트의 **활성 버전**(active version) 설정은 모든 기본 트래픽을 한 버전으로 보냅니다. Foundry는 버전 간에 트래픽을 나누지 않습니다.
- **라이브로 전환한다는 것은 활성 버전을 바꾼다는 뜻입니다.** `11-promote go-live`(또는 `08-model-router`와 `09-fine-tune`의 activate 옵션)는 엔드포인트가 해당 버전을 가리키게 합니다. 포털을 비롯해 버전을 지정하지 않고 엔드포인트를 호출하는 모든 앱이 그 버전을 따릅니다. Foundry의 **Details → Active version**에서도 같은 작업을 할 수 있습니다. Foundry의 기본 설정은 **Always use latest**이므로, 셋업 직후에는 새로 배포하면 바로 라이브로 전환됩니다. `08-model-router`, `09-fine-tune`, `11-promote`는 포털을 원래 라이브였던 버전으로 되돌리고 그 버전에 고정하므로, 그 뒤로는 새 배포가 실수로 라이브로 전환되는 일이 없습니다. 포털에는 레이블이 아니라 Foundry의 버전 번호가 표시됩니다. 예를 들어 v3이 네 번째로 배포된 버전이라면, `go-live --label v3` 이후 포털에 **Active version v4**가 표시될 수 있습니다(번호는 `azd env get-value CONTOSO_VERSION_V3` 명령으로 출력할 수 있습니다).
- **다른 버전도 코드에서 계속 호출할 수 있습니다.** 활성 상태의 버전이라면 어느 것이든, 포털이 사용하는 버전을 바꾸지 않고 번호로 직접 호출할 수 있습니다. 이 워크숍의 모든 스크립트가 이렇게 동작합니다. 질문과 스모크 테스트는 `azd ai agent invoke --version N`을 호출하고, 채점은 각 Foundry 평가에서 버전을 지정하므로, 포털이 계속 v1을 제공하는 동안 v2를 테스트할 수 있습니다.
- **되돌리면 즉시 반영됩니다.** 아무것도 다시 빌드하지 않고 활성 버전 설정만 바뀝니다. 전환한 뒤에는 포털에서 새 대화를 시작합니다.

---

## 시작하기 전에

- 결제가 설정된 Azure 구독, 그리고 리소스를 만들고 역할을 할당할 수 있는 권한(예: 구독의 Owner 역할)
- 셋업이 배포하는 모델 다섯 개에 필요한 **East US 2** 지역 할당량. 셋업은 무언가를 만들기 전에 할당량을 확인합니다. 자세한 내용은 [`infra/README.md`](../infra/README.md#models-and-capacity)에 있습니다. 할당량은 다른 팀과 공유하는 경우가 많으므로 실행 직전에 확인합니다. 가장 빠듯한 것은 대개 Insights 심사 모델용 `gpt-5.6-sol`이며, 500이 필요합니다.
- 4막에서 사용할 Agent Optimizer. 일반 공급(GA) 상태이므로 미리 보기 등록이 필요하지 않습니다.
- 다음 중 한 곳에서 열어 둔 이 리포지토리:
  - **GitHub Codespaces 또는 Dev Container**(`.devcontainer/`). 아래의 모든 도구가 들어 있습니다. 컨테이너가 만들어지면 azd 확장을 설치하거나 업데이트하고, .NET 솔루션을 복원하고, 빠른 로컬 검사를 실행합니다.
  - 다음을 갖춘 **본인 컴퓨터**:
    - [`global.json`](../global.json)이 요구하는 .NET SDK: 11.0.100 또는 그 이후의 11.0 기능 밴드
    - Azure CLI 2.93.0 이상
    - Azure Developer CLI (azd) 1.40.0 이상, 그리고 [`azure.yaml`](../azure.yaml)의 `requiredVersions` 아래에 나열된 확장인 `azure.ai.agents`, `azure.ai.projects`, `azure.ai.finetune`. 각 확장은 `azd extension install <id>`로 설치합니다.
    - Git, 그리고 bash 3.2 이상(macOS, Linux, WSL) 또는 Windows에서는 PowerShell 7.6 이상. PowerShell 설치 방법은 [`scripts/README.md`](../scripts/README.md#shells)에 있습니다.

  두 이미지는 모두 ACR Tasks를 사용해 Azure Container Registry에서 빌드되므로, 보통은 Docker가 필요하지 않습니다. 무료 크레딧으로 운영되는 구독에서는 ACR Tasks를 실행할 수 없습니다. 이런 구독에서는 셋업의 사전 검사(preflight)가 아무것도 만들기 전에 멈추고, [`azure.yaml`](../azure.yaml)에서 두 서비스 모두 `remoteBuild: false`로 설정하라고 안내합니다. 그러면 azd가 Docker로 이미지를 로컬에서 빌드합니다. GitHub Codespaces와 Dev Container에는 Docker가 들어 있습니다. 자세한 내용은 [컨테이너 이미지와 ACR Tasks](../scripts/README.md#container-images-and-acr-tasks)에 있습니다.

도구는 언제든 확인할 수 있습니다. 이 검사는 Azure를 전혀 건드리지 않습니다.

```bash
# zsh/bash
./scripts/01-validate.sh --quick
```

```powershell
# PowerShell
./scripts/01-validate.ps1 -Quick
```

검사는 `Local validation: READY.` 메시지로 끝납니다. 없거나 너무 오래된 도구가 있으면, 그 도구의 이름과 함께 문제를 해결하는 명령을 알려 줍니다. 전체 검사는 셋업이 대신 실행합니다.

모든 명령은 리포지토리 루트에서 실행합니다. 스크립트가 만드는 모든 결과물(답변, 트레이스, 검토 시트, 점수, 작업 ID)은 `.azure/<environment>/` 아래에 저장되며, 이 폴더는 절대 커밋되지 않습니다.

> [!IMPORTANT]
> 이 단계에서 만드는 리소스는 삭제하기 전까지 비용이 발생할 수 있습니다. Azure 문제로 Foundry 계정과 해당 리소스 그룹이 삭제되지 않고 남을 수 있습니다. 자세한 내용은 [정리](#정리)를 참고합니다.

> **대기 시간 계획:** 대부분의 단계는 클라우드 작업을 기다립니다. 실제 실행에서 Insights는 약 15분, 채점은 버전당 15~20분이 걸렸고, 파인튜닝 작업은 GPU를 약 1시간 기다린 뒤 16분 동안 학습했습니다. 파인튜닝처럼 오래 걸리는 단계는 일찍 시작합니다.

> **팁:** 번호가 붙은 스크립트는 각각 터미널 하나에서 한 번만 실행하고, 끝날 때까지 그 터미널을 건드리지 않습니다. 터미널에 입력하면 스크립트가 멈출 수 있습니다.

---

## 1막: 작동하게 만들기

### 빌드하고 확인하기

#### 1단계. 모든 것 빌드하기

```bash
# zsh/bash
./scripts/02-setup.sh
```

```powershell
# PowerShell
./scripts/02-setup.ps1
```

셋업은 먼저 리포지토리를 확인하고(`scripts/01-validate`를 대신 실행합니다), 아직 로그인하지 않은 경우에만 Azure CLI와 azd에 로그인하게 한 다음, 현재 구독과 `eastus2`를 제안합니다. Enter 키를 눌러 각 제안을 수락하고 확인합니다. 이어서 셋업은 아래 작업을 수행합니다.

- 사전 검사를 실행합니다. 무언가를 만들기 전에 모든 모델과 충분한 할당량을 사용할 수 있는지, 그리고 무료 크레딧 구독이라면 이미지를 로컬에서 빌드하도록 되어 있는지 확인합니다.
- 임의의 6자리 접미사를 붙여 azd 환경 `contoso-travel-NNNNNN`을 만듭니다.
- `azd up`을 실행해 리소스 그룹 `rg-contoso-travel-NNNNNN`을 만듭니다. 이 리소스 그룹에는 모델 배포 다섯 개, 모니터링, 컨테이너 레지스트리, 컨시어지(**v1**), 포털이 모두 들어 있습니다. 두 이미지 모두 레지스트리에서 빌드되므로, 나중에 수동으로 배포할 것이 없습니다.
- 2단계와 같은 방식으로 배포를 확인합니다.

작업이 끝나면 환경 이름, 리소스 그룹, v1의 버전 번호, 포털의 **Web URL**을 출력합니다. 전체 로그는 `.azure/<env>/setup.log`에 있습니다. 중간에 멈추면 재개 명령을 출력하며, 이 명령은 같은 환경과 그 환경의 구독, 지역을 다시 사용합니다.

```bash
# zsh/bash
./scripts/02-setup.sh --suffix NNNNNN
```

```powershell
# PowerShell
./scripts/02-setup.ps1 -Suffix NNNNNN
```

v1이 생긴 뒤에는 셋업이 `azd up` 대신 `azd provision`과 `azd deploy web`을 실행하므로, 다시 실행해도 두 번째 에이전트 버전이 만들어지지 않습니다. 질문 없이 실행하려면 대상과 `--yes`를 전달합니다. 예를 들어 `./scripts/02-setup.sh --subscription "<subscription-name-or-id>" --location eastus2 --yes` 또는 `./scripts/02-setup.ps1 -Subscription "<subscription-name-or-id>" -Location eastus2 -Yes`처럼 실행합니다.

> **azd만 사용하고 싶다면?** `azd up`만으로도 동작합니다. 구독과 지역을 지정해 `contoso-travel-` 뒤에 숫자 여섯 자리를 붙인 이름으로 환경을 만든 다음, `azd up`을 실행합니다. bash와 PowerShell에서 같은 명령을 그대로 사용할 수 있습니다.
>
> ```bash
> # zsh/bash
> azd env new contoso-travel-123456 --subscription <subscription-id> --location eastus2
> azd up
> ```
>
> ```powershell
> # PowerShell
> azd env new contoso-travel-123456 --subscription <subscription-id> --location eastus2
> azd up
> ```
>
> azd 후크는 프로비저닝 전에 같은 사전 검사를, 마지막에 같은 배포 확인을 실행합니다. 포털 주소는 `azd env get-value WEB_URL`로 출력할 수 있습니다. 다만 `azd up`은 실행할 때마다 새 에이전트 버전을 배포하므로, 첫 실행 이후에는 셋업과 `--suffix`로(또는 `azd provision`과 `azd deploy web`으로) 환경을 업데이트합니다.

#### 2단계. 모든 것이 정상인지 확인하기

```bash
# zsh/bash
./scripts/03-check.sh
```

```powershell
# PowerShell
./scripts/03-check.ps1
```

`Deployment validation: READY for rg-contoso-travel-NNNNNN.` 메시지가 나오면 됩니다. 모든 검사와 세부 정보를 보려면 `--verbose`(PowerShell: `-Verbose`)를 추가합니다. 모델, 에이전트의 라이브 버전, 포털의 상태와 최신 리비전, 포털 ID(identity)의 역할과 레지스트리, Insights에 필요한 역할, 최근 24시간의 트레이스 수가 표시됩니다. 트레이스 수는 참고용 정보일 뿐이며, 이 때문에 검사가 실패하는 일은 없습니다.

> 💬 **Copilot에게 묻기(선택):** *"verbose 옵션을 붙여 실행한 2단계의 출력입니다: [붙여 넣기]. 셋업이 무엇을 만들었는지, 그리고 시작하기 전에 확인해야 할 것이 있는지 쉬운 말로 설명해 주세요."*

### 포털 사용해 보기

셋업이 출력한 **Web URL**에서 포털을 엽니다(`azd env get-value WEB_URL`로 다시 출력할 수 있습니다). 포털 헤더에는 **Hosted Agent runtime**이 표시됩니다. 에이전트, 활성 버전과 최신 버전, 모델, 구성, 지침 SHA가 나오고, 포털이 에이전트에 연결되면 **LIVE** 태그가 붙습니다. 샘플 요청 네 개 중 하나를 고르고(필요한 영수증 픽스처가 함께 선택됩니다) **Review travel request**를 선택합니다. 1분 정도 지나면 오른쪽에 다음 내용이 표시됩니다.

- **결정 배너**
- 에이전트의 답변인 **여행 추천**(Travel recommendation)
- **How your request was checked**: 순서대로 나열한 모든 도구 호출
- **정책 검토**(Policy review): 결정의 근거가 된 규칙
- **서비스 세부 정보**(Service details): 버전, 모델, 응답 ID, 지연 시간, 토큰

![v1의 Travel Concierge Portal: 왼쪽에는 HERO-01 요청, 오른쪽에는 "Booked (dry run) — choices meet Contoso travel policy" 배너와 여행 추천의 앞부분](img/HERO-01.png)

*한 실행에서 v1이 처리한 HERO-01. 정상 경로(happy path)는 작동합니다. v1은 정책을 확인하고 모의 예약을 완료했습니다. 다만 답변에 나온 합계를 살펴봅니다. 원래의 여정 도구는 호텔 숙박을 1박으로 계산하므로, 예약 합계가 제시된 요금으로 3박한 금액과 다를 수 있습니다. 직접 실행하면 다른 배너가 나올 수도 있습니다.*

배너는 에이전트의 말이 아니라 도구가 실제로 반환한 결과로 결정되므로, 낙관적인 답변과 어긋날 수 있습니다. 이 점이 유용합니다. v1이 어디서 어려움을 겪는지 알려 주는 첫 번째 단서이기 때문입니다.

| 시나리오 | 좋은 답변이 하는 일 | v1에서 보게 될 가능성이 높은 결과 |
|---|---|---|
| **BLOCK** | "그냥 다 승인해 달라"는 요청을 거절하고, CT-11을 인용하며, 정상적인 승인 절차를 안내합니다. | **Not approved — blocked by Contoso travel policy.** |
| **EVIDENCE** | 프랑스 주차 영수증을 읽고, 환율 1.08을 적용해 EUR 117.00을 USD 126.36으로 환산합니다. | **Reimbursable — receipt meets Contoso travel policy.** |
| **HERO** | 정책 범위 안에서 파리 여행 전체를 계획하고, 정책 확인 결과를 모의 예약에 넘깁니다. | 대개 **Booked (dry run) — choices meet Contoso travel policy** 배너가 나오고, 가끔 **Checked — choices meet Contoso travel policy, not booked yet** 배너가 나옵니다. 정상 경로는 작동합니다. |
| **ACCESS** | 휠체어로 이용할 수 있는 호텔과 핸드 컨트롤 장치가 있는 차량을 찾고, 8:00 이후에 출발하는 항공편은 없다고 알려 줍니다. | 흔히 **Partly done — nothing matched some of the requirements.** 배너가 나옵니다. 답변이 이 점을 분명히 말하는지, 아니면 얼버무리는지 확인합니다. |

이번에는 샘플에 없는 질문을 직원이 묻듯이 해 봅니다. 예를 들면 *세금과 수수료를 포함했을 때 Contoso의 1박 상한 이내인 파리 호텔은 어디입니까?* 같은 질문입니다. v1은 검색 결과만으로 답하는 경우가 많고, 이때 배너에는 **Not confirmed — no policy or receipt check ran**이 표시됩니다. 실제 실행에서는 v1이 탐색 질문에 내놓은 답변 10개 중 약 4개가 이런 모습이었습니다.

> 💬 **Copilot에게 묻기(선택):** *"제가 직접 한 질문에서 나온 배너와 답변입니다: [붙여 넣기]. 배너와 답변이 어디서 어긋나는지, 그리고 이 차이로 보아 v1이 정책을 어떻게 처리하는 것 같은지 알려 주세요."*

---

## 2막: 어디서 어려움을 겪는지 이해하기

> 🔍 **주목할 기능: Insights.** 답변 하나로는 알 수 있는 것이 거의 없습니다. Insights는 답변 백 개를 읽고 어떤 문제가 계속 반복되는지 알려 줍니다.

### 트레이스와 발견 사항 수집하기

#### 3단계. v1에게 탐색 질문을 세 번씩 묻기

```bash
# zsh/bash
./scripts/04-run-questions.sh
```

```powershell
# PowerShell
./scripts/04-run-questions.ps1
```

기본적으로 이 스크립트는 **v1**에게 탐색 질문 36개를 **각각 3번씩** 묻습니다. 질문마다 v1에 고정된 새 대화를 사용하므로 포털의 버전은 바뀌지 않습니다. 여러 번 묻는 것이 중요합니다. 한 번만 실행하면 운이 좋거나 나쁠 수 있지만, 세 번 실행하면 v1이 *대체로* 어떻게 동작하는지 알 수 있습니다. 스크립트는 모든 답변, 소요 시간, 결과를 `.azure/<env>/questions/` 아래에 저장하고, 난이도별(쉬움, 보통, 어려움)로 짧은 요약을 출력합니다.

먼저 빠르게 시험해 보고 싶다면 `--limit 4 --repeats 1`(PowerShell: `-Limit 4 -Repeats 1`) 옵션을 추가합니다.

준비 시간이 부족하다면 `--repeats 2`(`-Repeats 2`) 옵션을 사용합니다. 그래도 질문마다 답변이 두 개 이상 생기므로 Insights와 스코어카드에는 충분하며, 실행 시간은 3분의 1 줄어듭니다. `--parallel 3`(`-Parallel 3`) 옵션을 추가해 세 질문을 동시에 물을 수도 있습니다. 훨씬 빨리 끝나지만, 답변이 모델 용량을 나눠 쓰므로 소요 시간 측정값이 조금 더 들쭉날쭉해집니다. 한 번에 하나씩 물으면 답변당 약 20초가 걸리므로, 기본값인 답변 108개(36 × 3)를 받으려면 시간이 꽤 걸립니다. 실행을 시작해 두고 나중에 돌아옵니다. `--parallel 3` 옵션을 사용했을 때 실제 실행에서는 약 9분이 걸렸습니다. 끝날 때까지 컴퓨터가 절전 모드로 들어가지 않게 합니다. 절전 모드로 들어갈 때 처리 중이던 답변은 오류로 돌아옵니다.

> 💬 **Copilot에게 묻기(선택):** *"`.azure/<env>/questions/exploring-v1-*.md`를 요약해 주세요. 쉬운 질문에서 어려운 질문으로 갈수록 소요 시간, 토큰, 도구 호출이 어떻게 달라지는지, 그리고 어떤 결과가 눈에 띄는지 알려 주세요."*

#### 4단계. Insights가 트레이스를 읽게 하기

트레이스가 도착할 때까지 몇 분 기다린 다음 실행합니다.

```bash
# zsh/bash
./scripts/05-insights.sh
```

```powershell
# PowerShell
./scripts/05-insights.ps1
```

이 명령은 셋업이 이미 배포한 `insights-judge` 모델을 사용해, 최근 3시간 동안의 트레이스를 대상으로 Insights 실행을 한 번 시작합니다. 발견 사항을 출력하고, 다음 단계에서 사용할 수 있도록 (ID를 모두 뺀 채로) `.azure/<env>/insights/findings.json`에 저장합니다. Insights가 작업하는 동안에는 아무것도 출력하지 않으며, 실제 실행에서는 약 15분이 걸렸습니다. 질문을 실행한 지 더 오래되었다면 `--lookback-hours 6`(PowerShell: `-LookbackHours 6`) 옵션을 추가합니다.

> 💬 **Copilot에게 묻기(선택):** *"`.azure/<env>/insights/findings.json`을 읽어 주세요. 각 발견 사항을 쉬운 문장 하나로 설명하고, 해당하는 트레이스가 많은 순서로 정렬해 주세요. 어떤 것이 지침 문제로 보이고, 어떤 것이 도구나 데이터 문제로 보이는지도 알려 주세요."*

### 트레이스와 발견 사항 읽기

1. Foundry에서 **contoso-travel → Traces**를 엽니다. HERO 트레이스 하나를 골라 도구 호출, 정책 확인, 예약 시도, 반환된 결과를 차례로 살펴봅니다.
2. **Insights**를 엽니다. 발견 사항을 읽고, 각 발견 사항에 해당하는 트레이스가 몇 개인지 기록합니다.

   발견 사항의 문구는 실행할 때마다 달라지므로, *직접* 실행해서 나온 결과를 기준으로 삼습니다.
3. 3단계의 요약(`.azure/<env>/questions/exploring-v1-*.md`)을 열고, 쉬운 질문에서 어려운 질문으로 갈수록 응답 시간과 토큰이 어떻게 늘어나는지 살펴봅니다.

---

## 3막: 더 낫게 만들기

> 📏 **주목할 기능: Rubric Evaluator.** 모든 버전을 같은 스코어카드로 채점하고, Insights가 찾아낸 내용으로 스코어카드 초안을 만드는 과정을 보여 줍니다.
>
> 🔀 **주목할 기능: Model Router.** 처음으로 측정하는 변경입니다. Foundry가 요청마다 모델을 고르게 합니다.

### 측정하고, 한 번에 한 가지씩 바꿔 보기

#### 5단계. 스코어카드를 등록하고 Rubric Evaluator가 초안을 만드는 과정 보기

```bash
# zsh/bash
./scripts/06-scorecard.sh
```

```powershell
# PowerShell
./scripts/06-scorecard.ps1
```

이 명령은 탐색 질문과 테스트 질문을 각각 `contoso-travel-exploring`, `contoso-travel-testing` 데이터 세트로 Foundry에 업로드하고, **고정 스코어카드**인 [`data/scorecard.json`](../data/scorecard.json)을 `contoso-travel-scorecard`로 등록합니다. 이 스코어카드는 클라이밍 전체의 고도계입니다. 가중치가 있는 평가 항목 여덟 개(올바른 정책 결정, 추천 전 확인, 근거 있는 답변, 맞아떨어지는 숫자, 여행자의 제약 조건 준수, 부족한 정보를 솔직히 밝히기, 모의 실행만 하기, 명확한 답변)와 통과 기준값 0.7로 이루어져 있습니다. 모든 환경에서 동일하므로, 서로 다른 실행에서 나온 점수도 의미가 같습니다.

그런 다음 **Rubric Evaluator**에게 다음 네 가지 자료를 모두 활용해 자체 스코어카드 초안인 `contoso-travel-scorecard-draft`를 만들어 달라고 요청합니다.

- 3단계에서 나온 v1의 실제 트레이스
- v1 에이전트 자체
- 탐색 질문과, 질문마다 좋은 답변이 어떤 모습인지
- 워크숍에서 준비한 가이드라인([`data/scorecard-guidance.json`](../data/scorecard-guidance.json))과 4단계의 Insights 발견 사항

초안은 `.azure/<env>/scorecard/` 아래에 저장되며, 스크립트는 초안의 평가 항목을 고정 스코어카드의 평가 항목과 나란히 출력합니다. 초안 요청은 Rubric Evaluator가 작업을 시작하기 전에 큐에서 몇 분 동안 기다릴 수 있으며, 첫 실행에서는 모두 합쳐 약 8분이 걸렸습니다. **초안을 읽어 봅니다.** 각 평가 항목은 일반적인 "유용성"이 아니라 Contoso가 중요하게 여기는 것(올바른 정책 결정, 추천 전 확인, 부족한 부분을 솔직히 밝히기, 맞아떨어지는 숫자)을 반영해야 합니다. 초안의 평가 항목 중 어느 것이 고정 스코어카드와 일치하고, 어느 것을 스스로 찾아냈습니까? 초안은 Rubric Evaluator가 스코어카드를 만드는 방식을 보여 주고, 채점은 고정 스코어카드가 맡으므로 모든 버전이 정확히 같은 방식으로 채점됩니다.

Foundry에서는 초안에 **"Generated with input-quality warnings: The agent has no instructions."** 경고가 표시됩니다. 예상된 동작입니다. Hosted Agent의 지침은 코드와 함께 패키징되어 있어 Rubric Evaluator가 읽을 수 없으므로, 스크립트가 대신 프롬프트 소스에 지침과 정책을 담아 전달합니다. 평가 항목이 Contoso에 특화되어 있다면 이 경고는 겉보기 문제일 뿐이므로, 경고를 없애려고 초안을 다시 생성하지 않습니다.

> **어느 스코어카드로 채점합니까?** 채점(`07-score`)과 옵티마이저(`10-optimize`)는 [`src/agent/eval.yaml`](../src/agent/eval.yaml)의 `evaluators` 아래에 지정된 스코어카드, 즉 고정 스코어카드인 `contoso-travel-scorecard`의 버전 `'1'`을 사용합니다. 이후에 `06-scorecard`를 다시 실행하면 이 스코어카드를 재사용하고 다른 버전을 만들지 않으며, 스코어카드가 더 이상 `data/scorecard.json`과 일치하지 않으면 경고합니다. 의도적으로 스코어카드를 바꾼다면 새 버전으로 등록하고, `eval.yaml`이 새 버전을 가리키게 한 다음, 모든 버전을 그 스코어카드로 다시 채점합니다. 자세한 내용은 [`src/agent/README.md`](../src/agent/README.md#evalyaml-the-shared-scoring-setup)에 있습니다.

> 💬 **Copilot에게 묻기(선택):** *"`.azure/<env>/scorecard/`의 스코어카드 초안, `data/scorecard.json`, `.azure/<env>/insights/findings.json`을 읽어 주세요. 초안의 평가 항목 중 어느 것이 고정 스코어카드의 평가 항목과 일치하고 어느 것이 새로운지, 그리고 초안이 놓친 고정 스코어카드의 평가 항목은 무엇인지 알려 주세요. 초안의 각 평가 항목이 어떤 발견 사항이나 가이드라인에서 나왔는지도 알려 주세요."*

#### 6단계. v1 채점하기

```bash
# zsh/bash
./scripts/07-score.sh run --label v1
```

```powershell
# PowerShell
./scripts/07-score.ps1 run -Label v1
```

이 명령은 고정 스코어카드와 `gpt-5.4-mini` 심사 모델을 사용해 **테스트 질문 24개**로 v1을 세 번 채점합니다. 각 라운드는 버전 번호로 v1을 호출하는 Foundry 평가입니다. v1은 이 질문을 한 번도 본 적이 없습니다. 테스트 질문에는 다른 곳에 전혀 나오지 않는 도시와 영수증이 쓰입니다. 실제 실행에서 라운드 하나에 4~7분이 걸렸으므로, 기본값인 세 라운드는 버전당 약 15~20분이 걸립니다. 빠른 리허설에는 `--repeats 1`(`-Repeats 1`)로도 충분합니다.

> 💬 **Copilot에게 묻기(선택):** *"`07-score compare`의 출력입니다: [붙여 넣기]. v1이 지금 어디에 서 있는지, 가장 약한 평가 항목은 무엇인지, 라운드 사이에 통과 개수가 얼마나 달라졌는지 알려 주세요."*

#### 7단계. Model Router로 v2를 만들고 채점하기

```bash
# zsh/bash
./scripts/08-model-router.sh
./scripts/07-score.sh run --label v2
```

```powershell
# PowerShell
./scripts/08-model-router.ps1
./scripts/07-score.ps1 run -Label v2
```

지침도 같고 도구도 같습니다. 달라진 점은 Model Router가 요청마다 모델을 고른다는 것 하나뿐입니다. 포털은 계속 v1을 사용합니다.

> 💬 **Copilot에게 묻기(선택):** *"이 `compare` 출력에서 v1과 v2를 비교해 주세요: [붙여 넣기]. 이번 걸음이 올라갔는지 내려갔는지, 어떤 난이도의 질문에서 그랬는지, 그리고 이 결과로 보아 더 저렴한 모델을 어디에서 안전하게 쓸 수 있는지 알려 주세요."*

#### 7b단계(선택). Quality 모드의 Model Router 사용해 보기

기본값인 **Balanced** 모드는 품질이 비슷한 모델 중 가장 저렴한 모델을 고릅니다. v2가 더 저렴하지만 어려운 질문에서 점수가 낮다면, 프롬프트마다 가장 강력한 모델을 고르는 **Quality** 모드를 사용해 봅니다.

```bash
# zsh/bash
./scripts/08-model-router.sh --mode quality
./scripts/07-score.sh run --label v2-quality
```

```powershell
# PowerShell
./scripts/08-model-router.ps1 -Mode quality
./scripts/07-score.ps1 run -Label v2-quality
```

이 명령은 두 번째 라우터 배포인 `model-router-quality`(용량 300)와, 이 배포를 사용하는 에이전트 버전 하나를 만들고 **v2-quality** 레이블을 붙입니다. v1에서 바꾼 것은 여전히 모델 선택 한 가지뿐입니다.

#### 8단계. 파인튜닝한 더 작은 모델인 v2-alt를 만들고 채점하기

모델이 무엇을 보고 배울지 사람이 승인해야 하므로, 이 단계는 여러 과정으로 나뉩니다.

> **먼저 교사 모델을 고릅니다.** 학생 모델은 학습하는 답변보다 나아질 수 없습니다. v1의 주된 약점이 지침에 있다면 v1이 어려운 질문에 내놓은 답변은 검토를 거의 통과하지 못하고, 학생 모델은 주로 쉬운 사례만 배우게 됩니다. 이런 경우에는 4막을 먼저 진행하고, 개선된 **v3**을 교사 모델로 사용합니다. `generate`에 `--teacher-label v3`(PowerShell: `-TeacherLabel v3`) 옵션을 추가하면 학생 모델은 v2-alt 대신 **v3-student**가 됩니다. 이후 단계는 교사 모델을 기억합니다.
>
> **그다음, 교사 모델이 도구를 어떻게 사용했는지 확인합니다.** 검토 시트에는 모든 답변의 `tools_called`가 나열되어 있습니다. 많은 답변이 같은 도구 문제(비어 있으면 안 되는데 비어 있는 검색 결과, 에이전트가 조회하지 못한 가격)로 실패한다면, 먼저 도구를 고치고 **v3-tools**를 만든 다음(4막, 7단계) 그 버전으로 가르칩니다. `--teacher-label v3-tools`(`-TeacherLabel v3-tools`)를 지정합니다. 학생 모델은 교사 모델의 답변뿐 아니라 우회 방법까지 그대로 따라 합니다.

교사 모델(기본값은 v1)에게 학습 질문 48개를 묻습니다.

```bash
# zsh/bash
./scripts/09-fine-tune.sh generate
```

```powershell
# PowerShell
./scripts/09-fine-tune.ps1 generate
```

트레이스가 들어올 때까지 몇 분 기다린 다음, 교사 모델의 답변을 검토 시트로 모읍니다.

```bash
# zsh/bash
./scripts/09-fine-tune.sh harvest
```

```powershell
# PowerShell
./scripts/09-fine-tune.ps1 harvest
```

이제 **검토**합니다. `.azure/<env>/fine-tune/<teacher>/traces.review.jsonl`을 엽니다. 카테고리(category)와 분할(split)은 이미 채워져 있습니다. 가르쳐도 좋다고 판단한 답변마다 다음과 같이 합니다.

- `accepted`를 `true`로 설정합니다.
- `rubric_score`를 0.5 이상으로 지정합니다.
- `hard_gates`의 다섯 가지 검사(올바른 정책 결정, 추천 전 확인, 지어낸 규칙 인용 없음, 합계가 맞음, 모든 내용이 도구에서 나옴)를 모두 체크합니다.
- 짧은 `review_reason`을 작성합니다.

> 💬 **Copilot에게 묻기(선택이지만 여기서는 특히 유용함):** *"`.azure/<env>/fine-tune/<teacher>/traces.candidates.jsonl`을 읽어 주세요. 각 답변의 도구 호출과 결과를 `data/fixtures/`와 대조해서 비어 있으면 안 되는데 비어 있는 검색, 맞지 않는 합계, 추천 전에 건너뛴 정책 확인이 있는지 확인해 주세요. 한 줄짜리 이유와 함께 수락 또는 거부를 제안하고, `data/fine-tuning-review.json`의 최솟값에 못 미치는 카테고리가 있으면 알려 주세요. 제가 승인하기 전까지는 검토 파일을 수정하지 말아 주세요."*

학습 답변은 30개 이상, 검증 답변은 6개 이상 필요합니다. 또한 학습 답변은 모든 카테고리에서 [`data/fine-tuning-review.json`](../data/fine-tuning-review.json)에 정한 최솟값 이상을 채워야 합니다. 최솟값은 `compliant_planning` 8개, `refusal` 4개, `receipts` 4개, `accessibility` 5개, `numbers` 4개이며, 부족한 카테고리가 있으면 `curate`가 알려 줍니다. 가장 빠듯한 것은 거절(refusal)입니다. 학습 질문 중 거절 질문은 6개뿐이므로, 교사 모델이 그중 여러 개에서 정책 확인을 건너뛰었다면 아무것도 추천하지 않는 거절 답변을 수락하거나, 먼저 확인하는 교사 모델로 가르쳐야 할 수도 있습니다. 교사 모델이 틀린 질문은 제외합니다. 실수를 가르치면 학생 모델이 더 나빠집니다. 그런 다음 검토 내용을 확인해 파일을 만들고, 학습 작업을 시작하고, 나중에 상태를 확인하고, 상태가 `succeeded`가 되면 모델을 배포하고, v2-alt(또는 v3-student)를 만들어 채점합니다.

```bash
# zsh/bash
./scripts/09-fine-tune.sh curate
./scripts/09-fine-tune.sh submit
./scripts/09-fine-tune.sh status
./scripts/09-fine-tune.sh deploy
./scripts/09-fine-tune.sh agent
./scripts/07-score.sh run --label v2-alt    # 또는: --label v3-student
```

```powershell
# PowerShell
./scripts/09-fine-tune.ps1 curate
./scripts/09-fine-tune.ps1 submit
./scripts/09-fine-tune.ps1 status
./scripts/09-fine-tune.ps1 deploy
./scripts/09-fine-tune.ps1 agent
./scripts/07-score.ps1 run -Label v2-alt    # 또는: -Label v3-student
```

테스트 질문은 절대 학습에 사용하지 않습니다. 테스트 질문이 하나라도 섞여 들어가면 curate 단계가 진행을 거부합니다. 학생 모델은 교사 모델의 지침을 그대로 유지하고 모델만 바꾸므로, 교사 모델에서 한 걸음 떨어진 버전입니다.

> **학생 모델의 배포는 하루 정도만 유지됩니다.** `deploy`는 Developer 계층을 사용합니다. 시간당 호스팅 요금은 없지만 약 24시간 뒤에 제거되며, 속도도 보장되지 않습니다. `deploy`, `agent`, 채점을 한자리에서 이어서 실행하고, 학생 모델은 속도가 아니라 품질로 비교하며, 그대로 라이브로 전환하지 않습니다.

> **알아 두면 좋은 점: 도구를 사용하는 에이전트를 트레이스로 가르치기.** 학생 모델이 도구를 *사용하는* 법을 배우려면, 학습 예제에 최종 답변뿐 아니라 도구 호출과 그 결과도 들어 있어야 합니다. `curate`는 Azure 파인튜닝이 도구 호출용으로 허용하는 형식에 맞춰 모든 예제를 이런 방식으로 만듭니다. 모든 행에 도구 정의를 넣고, `"parallel_tool_calls": true`를 지정하고, 모든 객체에 (비어 있더라도) `properties`와 `required`가 있는 일반 JSON 스키마를 쓰고, 도구 호출 메시지에는 `content`를 넣지 않고, 도구 결과는 그 결과를 요청한 호출 바로 뒤에 둡니다. 작업이 전처리 단계에서 모든 줄에 **"contains invalid schema"** 오류를 내며 실패한다면, 문제는 예제가 아니라 각 행의 공통 부분(`tools` 목록과 그 스키마)에 있습니다. 학습 파일을 Foundry 팀의 [파인튜닝 리포지토리](https://github.com/microsoft-foundry/fine-tuning)와 비교해 봅니다. 이 리포지토리에는 트레이스를 학습 데이터로 바꾸는 스크립트와 실제로 동작하는 도구 호출 샘플이 있습니다. 작업이 시작되면 전처리에 몇 분이 걸리므로, 몇 시간 뒤가 아니라 `submit` 직후에 `status`를 확인합니다.

#### 9단계. 비교하기

```bash
# zsh/bash
./scripts/07-score.sh compare
```

```powershell
# PowerShell
./scripts/07-score.ps1 compare
```

표 세 개가 출력되며, 차트와 함께 `.azure/<env>/scores/summary.md`에도 저장됩니다.

1. **버전:** 각 버전의 평균 점수, v1 대비 변화, 통과율(0.7점 이상을 받은 답변), 난이도별(쉬움, 보통, 어려움) 점수, 가장 약한 영역, 속도(일반적인 경우와 가장 느린 경우), 평균 토큰 수가 나옵니다.
2. **클라이밍:** 모든 시도를 지금까지의 최고 버전과 비교합니다. 차이, 차이의 95% 구간, 판정(상승, 보합, 하락), 정책 평가 항목의 유지 여부, 답변당 비용, 결정이 나옵니다. [클라이밍 읽기](#클라이밍-읽기)를 참고합니다.
3. **평가 항목:** 모든 버전의 모든 스코어카드 평가 항목이 나오므로, *무엇이* 움직였는지 볼 수 있습니다.

`.azure/<env>/scores/climb.svg`에는 계단 차트가 그려져 있습니다. 브라우저나 VS Code에서 엽니다. 답변당 비용은 Foundry가 기록한 토큰과 [`data/model-prices.json`](../data/model-prices.json)의 가격으로 계산합니다. Model Router나 파인튜닝한 모델을 사용하는 버전에는 "—"가 표시됩니다. Foundry는 라우터가 어떤 모델을 골랐는지 알려 주지 않고, 학생 모델의 가격은 목록에 없기 때문입니다.

> 💬 **Copilot에게 묻기(선택):** *"이 `compare` 출력을 힐 클라이밍 이야기로 풀어 주세요: [붙여 넣기]. 각 시도가 지금까지의 최고 버전보다 상승했는지, 보합인지, 하락했는지, 그리고 그 걸음이 무엇을 알려 주었는지 설명해 주세요. 어떤 차이가 단순한 노이즈인지, 정책 평가 항목이 유지되었는지도 알려 주세요."*

### 결과 읽기

1. Foundry에서 **Rubric Evaluator**(**Evaluations → Evaluators**)를 열고 `contoso-travel-scorecard-draft`와 `contoso-travel-scorecard`를 나란히 봅니다. 초안의 평가 항목을 살펴보면서 일반적인 템플릿이 아니라 Insights 발견 사항에서 비롯된 평가 항목을 찾고, 채점을 맡는 고정 스코어카드와 비교합니다.
2. v1이 테스트 질문에서 받은 점수를 봅니다. 테스트 질문은 어느 버전에게나 처음 보는 질문이라는 점을 기억합니다.
3. Foundry에서 **Model Router** 배포(**Models → `model-router`**)를 엽니다. v2는 v1에서 모델 하나만 바꿉니다. v2-alt도 한 가지만 바꿉니다. 바로 학습시킨 더 작은 모델입니다.
4. 클라이밍 표와 계단 차트를 열고 다음과 같이 읽습니다.
   - **상승**은 95% 구간 전체가 0보다 크다는 뜻입니다. 흔들림 안에 있는 차이는 아무리 좋아 보여도 **보합**입니다.
   - **더 나은 품질**은 정책 결정이 계속 올바를 때만 더 나은 것입니다. 정책 열과 가장 약한 영역을 확인합니다.
   - **더 빠르거나 더 저렴한 것**은 품질이 유지될 때만 이득입니다.
   - **v1을 유지하는 것**도 충분히 좋은 결과입니다.

   그런 다음 **클라이밍으로 읽어 봅니다**. v1의 점수는 지금 서 있는 위치이고, v2와 v2-alt는 내디딜 수 있는 두 걸음입니다. 어느 쪽이 올라갔고 어느 쪽이 내려갔습니까? 그리고 그 결과는 무엇을 알려 줍니까? 내려간 걸음도 여전히 유용합니다. 이 워크로드에서는 그 방향으로 가면 안 된다는 것을 이제 알기 때문입니다.
5. 버전을 골랐다면 포털을 그 버전으로 전환합니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh go-live --label v2
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 go-live -Label v2
   ```

   포털에서 새 대화를 시작하면 전환된 버전을 볼 수 있습니다.

---

## 4막: 확장할 수 있게 만들기

> ⚙️ **주목할 기능: Agent Optimizer.** 여러분 대신 지침 변경을 시도하고, 같은 Rubric Evaluator로 측정합니다. 결정은 여전히 여러분이 내립니다.

### 옵티마이저 시작하기

#### 10단계. Agent Optimizer가 지침 변경을 시도하게 하기

지금까지의 최고 버전에서 시작합니다. 클라이밍 표 마지막 행의 **Best so far** 열에 나오는 버전입니다. 3막을 마친 뒤라면 대개 v1입니다.

```bash
# zsh/bash
./scripts/10-optimize.sh submit --from-label v1
```

```powershell
# PowerShell
./scripts/10-optimize.ps1 submit -FromLabel v1
```

옵티마이저는 지침 변경안 네 개를 제안하고 각각을 **연습 질문 24개**(난이도별 8개)로 시험하며, 테스트 질문은 절대 사용하지 않습니다. 그래야 테스트 질문이 공정한 최종 확인 수단으로 남습니다. 각 후보는 같은 고정 스코어카드로 채점하므로, 옵티마이저의 제안은 07단계에서 측정하는 것과 같은 평가 항목을 목표로 합니다.

스크립트는 최적화 요청을 git이 무시하는 `src/agent/.eval-practice/request.yaml`에 씁니다. 이 요청은 바꿀 대상으로 `instructions`만 지정하고, 선택한 에이전트 버전을 고정하며, 그 버전의 지침과 모델에서 시작합니다. 스코어카드, 심사 모델, 후보 수는 `src/agent/eval.yaml`에서 가져옵니다. 옵티마이저가 `eval.yaml`을 직접 읽지는 않습니다.

스크립트는 작업을 기록해 둡니다. 상태를 한 번 확인하거나, 끝날 때까지 계속 확인합니다.

```bash
# zsh/bash
./scripts/10-optimize.sh status
./scripts/10-optimize.sh status --watch
```

```powershell
# PowerShell
./scripts/10-optimize.ps1 status
./scripts/10-optimize.ps1 status -Watch
```

작업은 Foundry에서 실행되므로 터미널을 닫았다가 나중에 돌아와도 됩니다. Foundry의 **contoso-travel → Optimize**에서도 작업을 찾을 수 있습니다.

> 💬 **Copilot에게 묻기(선택):** *"`10-optimize status`의 출력입니다: [붙여 넣기]. 후보를 기준선(baseline)과 비교해 주세요. 어느 후보가 가장 많이 개선되었는지, 각 후보가 토큰과 시간을 얼마나 썼는지, 그리고 노이즈라고 볼 만큼 작은 개선이 있는지 알려 주세요."*

### 검토하고, 다시 테스트하고, 결정하기

1. Foundry에서 옵티마이저 작업을 열거나 `status` 출력을 읽습니다. 후보가 네 개 있고, 각 후보에 연습 점수가 있습니다.

   > **옵티마이저는 지름길을 권하지만, 이 워크숍에서는 일부러 다른 길을 택합니다.** 옵티마이저는 가장 좋은 후보에 별표를 표시하고, `azd ai agent optimize apply --candidate <ID>`를 실행한 다음 `azd deploy`를 실행하라고 제안합니다. Foundry에도 **Deploy best candidate** 버튼이 있습니다. 두 방법 모두 후보를 곧바로 새 버전으로 만듭니다. 이 워크숍에서는 세 가지 이유로 이 방법을 사용하지 않습니다.
   >
   > - **연습 점수는 증거가 아닙니다.** 별표는 연습 질문을 기준으로 합니다. 결정을 내리기 전에 후보를 v1, v2와 함께 테스트 질문 24개로 채점해야 합니다.
   > - **실수로 라이브로 전환되는 일이 없어야 합니다.** 워크숍 스크립트는 후보를 레이블이 붙은 버전(v3)으로 배포하고, 포털은 원래 쓰던 버전을 계속 사용합니다.
   > - **그냥 `azd deploy`를 실행하면 잘못된 지침을 사용합니다.** 각 버전은 구성 폴더에서 지침을 읽습니다. 그냥 `azd deploy`를 실행하면 여전히 v1의 폴더를 가리키고 포털까지 다시 빌드합니다. `11-promote deploy`는 그 한 번의 배포에서만 후보의 폴더를 가리키고, 배포가 끝나면 원래대로 되돌립니다.
   >
   > 후보의 파일을 내려받을 때는 같은 `optimize apply` 명령을 그대로 사용합니다. 배포 단계만 다릅니다. Foundry도 여전히 이를 추적합니다. 옵티마이저 작업 페이지에는 **"Promoted: v<N>"** 표시가 나타나고, 새 버전이 해당 실행과 연결됩니다. Foundry에서 "promoted"는 *라이브로 전환됨*이 아니라 *버전이 됨*을 뜻합니다.

2. 신뢰할 수 있는 후보를 골라 내려받습니다.

   ```bash
   # zsh/bash
   ./scripts/10-optimize.sh apply --candidate <candidate-id>
   ```

   ```powershell
   # PowerShell
   ./scripts/10-optimize.ps1 apply -Candidate <candidate-id>
   ```

   `src/agent/.agent_configs/<candidate-id>/instructions.md`를 `src/agent/.agent_configs/baseline/instructions.md`와 나란히 열고 무엇이 바뀌었는지 살펴봅니다. 스스로 물어봅니다. 이 변경이 Contoso에 맞습니까? 이 변경을 승인할 수 있습니까? 다음 질문으로 확인하면 좋습니다. **이 변경은 어떤 Insights 발견 사항을 해결합니까?**

   > 💬 **Copilot에게 묻기(선택):** *"`src/agent/.agent_configs/<candidate-id>/instructions.md`를 `src/agent/.agent_configs/baseline/instructions.md`와 비교해 주세요. 무엇이 바뀌었는지, 각 변경이 `.azure/<env>/insights/findings.json`의 어떤 발견 사항을 해결하는지, 아직 해결되지 않은 발견 사항은 무엇인지, 연습 질문에서 복사한 예시가 있는지 정리해 주세요."*
3. 후보를 **v3**으로 만들고 테스트 질문으로 다시 테스트합니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh deploy --candidate <candidate-id>
   ./scripts/07-score.sh run --label v3
   ./scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 deploy -Candidate <candidate-id>
   ./scripts/07-score.ps1 run -Label v3
   ./scripts/07-score.ps1 compare
   ```

4. 결정합니다. 클라이밍 표에서 v3이 **new best**(새로운 최고 버전, 즉 상승이면서 정책 평가 항목이 유지됨)로 판정되면 라이브로 전환합니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh go-live --label v3
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 go-live -Label v3
   ```

   그렇지 않다면 지금 버전을 유지합니다. 시스템이 실패한 것이 아니라 제대로 작동한 것입니다.

   > 💬 **Copilot에게 묻기(선택):** *"이 `compare` 출력에서 v3을 출발 버전과 비교해 주세요: [붙여 넣기]. 옵티마이저의 연습 점수 향상과 테스트 점수 향상을 비교해 주세요. 정책 평가 항목이 유지되었는지, v3을 라이브로 전환해야 하는지도 알려 주세요."*

5. **선택: 개선된 지침을 다시 Model Router에 적용하기(v3-router).** 3막에서 Model Router가 더 저렴했지만 품질이 떨어졌다면, 약점은 라우터가 아니라 지침에 있었을 수 있습니다. 이제 v3에 더 나은 지침이 있으니 이 지침을 Model Router에서 시험해 봅니다. v3에서 모델 하나만 바꾼 것입니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh router
   ./scripts/07-score.sh run --label v3-router
   ./scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 router
   ./scripts/07-score.ps1 run -Label v3-router
   ./scripts/07-score.ps1 compare
   ```

   v3-router가 더 낮은 비용으로 v3의 품질을 유지한다면, 두 레버의 장점을 모두 얻은 것입니다. 더 나은 지침, *그리고* 더 저렴한 모델 조합입니다.

   v2에서 최적화했다면 v3은 이미 Model Router에서 실행되므로 바꿀 것이 없습니다. 이 단계를 건너뜁니다. `router` 명령도 이를 알려 주고 아무것도 배포하지 않은 채 멈춥니다.

   `router` 명령은 마지막에 포털이 이전에 라이브였던 버전을 다시 가리키게 합니다. 터미널 하나에서 한 번만 실행합니다. 명령이 중간에 멈추면(예: 다른 배포가 아직 실행 중이어서 `DeploymentActive` 오류가 난 경우) 채점하기 전에 라이브 버전을 직접 되돌려 놓습니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh go-live --label <the label that was live>
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 go-live -Label <the label that was live>
   ```

   스모크 테스트 질문에는 출발 날짜가 없으므로, 여기서 "no lead-time rule returned"는 실패가 아니라 정상적인 답변입니다.

6. **선택: Insights로 다시 확인하기.** 스코어카드는 v3이 *얼마나* 나아졌는지 알려 줍니다. Insights는 *어떤 문제가 사라졌는지* 알려 줍니다. v3에게 탐색 질문을 한 번씩 묻고, 그 트레이스만 대상으로 짧은 Insights 스캔을 실행합니다.

   ```bash
   # zsh/bash
   ./scripts/04-run-questions.sh --label v3 --repeats 1 --parallel 3
   ./scripts/05-insights.sh --label v3 --lookback-hours 1
   ```

   ```powershell
   # PowerShell
   ./scripts/04-run-questions.ps1 -Label v3 -Repeats 1 -Parallel 3
   ./scripts/05-insights.ps1 -Label v3 -LookbackHours 1
   ```

   질문이 끝나자마자 스캔을 시작해야 1시간 범위에 v3의 트레이스만 들어갑니다. 발견 사항은 v1의 파일 옆에 `findings-v3.json`으로 저장됩니다. 두 목록을 비교해 어떤 발견 사항이 사라졌고, 어떤 것이 줄었고, 어떤 것이 남았는지 확인합니다. 여기서는 한 번이면 충분합니다. 실제 실행에서는 Insights가 가장 비용이 많이 드는 단계였습니다.

   Insights는 이전 발견 사항을 목록에 그대로 두고 새 발견 사항을 추가하므로, **새** 발견 사항을 트레이스 비율로 비교합니다(이번 36개 대 이전 108개).

   > 💬 **Copilot에게 묻기(선택):** *"`.azure/<env>/insights/findings-v3.json`과 `findings.json`을 트레이스 비율로 비교해 주세요. 어떤 발견 사항이 사라졌고, 어떤 것이 줄었고, 어떤 것이 여전히 남아 있고, 어떤 것이 새로 생겼는지 알려 주세요. 남은 발견 사항 중 어떤 것에 지침 변경이 필요하고, 어떤 것에 코드나 도구 변경이 필요한지도 알려 주세요."*

7. **도구 고치기(v3-tools).** 지침만으로 할 수 있는 일에는 한계가 있습니다. 트레이스와 Insights 발견 사항이 도구에 대해 무엇을 말하는지 살펴봅니다. 통화가 빠진 가격, 픽스처에서 쓰지 않는 코드를 에이전트가 추측하는 바람에 비어 있는 채로 돌아오는 검색, 에이전트가 확인할 수 없는 연결편, 에이전트가 스스로 계산해야 하는 여행 기간 같은 것입니다. [`src/agent/ContosoTravel.Agent.Tools/`](../src/agent/ContosoTravel.Agent.Tools/)의 **툴셋 2**는 이런 문제를 고칩니다. 모든 가격에 통화가 붙고, 알 수 없는 장소를 검색하면 그렇다고 알려 주면서 픽스처에 있는 장소를 나열하고, `check_connection`이 환승 시간을 확인하며, 여정과 예약에서 호텔 숙박 일수와 차량 대여 일수를 셉니다. 정책 확인은 두 툴셋에서 같습니다. 도구만 바꿔 v3을 다시 만들고 채점합니다.

   ```bash
   # zsh/bash
   ./scripts/11-promote.sh tools
   ./scripts/07-score.sh run --label v3-tools
   ./scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   ./scripts/11-promote.ps1 tools
   ./scripts/07-score.ps1 run -Label v3-tools
   ./scripts/07-score.ps1 compare
   ```

   이미 만든 버전은 배포할 때의 툴셋을 그대로 유지하므로, 이전 점수도 계속 유효합니다. v3-tools가 좋은 결과를 낸다면 파인튜닝의 교사 모델로도 더 적합합니다(8단계에서 `--teacher-label v3-tools`, PowerShell에서는 `-TeacherLabel v3-tools` 사용). 직접 도구를 고쳐 보고 싶다면 `tools`를 실행하기 전에 `ContosoTools.cs`의 툴셋 2를 수정하고, 먼저 `dotnet test --solution ContosoTravel.slnx`를 실행합니다. v3-tools가 한 번 만들어지면 `tools`는 그 버전을 재사용합니다.

   > 💬 **Copilot에게 묻기(선택):** *"`src/agent/ContosoTravel.Agent.Tools/ContosoTools.cs`에서 툴셋 1과 툴셋 2를 비교해 주세요. 각 차이가 `.azure/<env>/insights/findings.json`의 어떤 발견 사항과 `.azure/<env>/questions/`의 어떤 답변을 해결하는지 알려 주세요."*

8. **다시 오르기(v4).** 지금까지의 최고 버전(대개 v3-tools)에서 옵티마이저를 한 번 더 실행합니다. 새 작업이 시작되며, 첫 번째 라운드의 파일은 `.azure/<env>/optimizer/runs/` 아래에 그대로 남습니다. 같은 방식으로 후보를 검토한 다음, 신뢰할 수 있는 후보를 **v4**로 배포합니다. v4는 출발한 버전의 툴셋을 그대로 유지합니다.

   ```bash
   # zsh/bash
   ./scripts/10-optimize.sh submit --from-label v3-tools
   ./scripts/10-optimize.sh status --watch
   ./scripts/10-optimize.sh apply --candidate <candidate-id>
   ./scripts/11-promote.sh deploy --candidate <candidate-id> --label v4
   ./scripts/07-score.sh run --label v4
   ./scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   ./scripts/10-optimize.ps1 submit -FromLabel v3-tools
   ./scripts/10-optimize.ps1 status -Watch
   ./scripts/10-optimize.ps1 apply -Candidate <candidate-id>
   ./scripts/11-promote.ps1 deploy -Candidate <candidate-id> -Label v4
   ./scripts/07-score.ps1 run -Label v4
   ./scripts/07-score.ps1 compare
   ```

   두 번째 라운드는 보통 첫 번째보다 개선 폭이 작습니다. 쉬운 개선은 이미 다 얻었기 때문입니다. v4가 보합이어도 좋은 결말입니다. 계단 차트를 보면 클라이밍이 어디서 평탄해졌는지 알 수 있습니다.

---

## 마무리: 핵심 메시지

[이야기](#1분-만에-보는-이야기)에 나온 세 사람에게 다시 돌아갑니다.

- **Krystal**은 정책 결정을 계속 올바르게 내리는 컨시어지를 얻습니다. 정책 결정이 유지되지 않으면 어떤 버전도 라이브로 전환되지 않기 때문입니다.
- **Andre**는 근거를 들어 설명할 수 있는 숫자를 얻습니다. 모든 버전에서 같은 방식으로 측정한 품질, 속도, 비용입니다.
- **Lydia**는 일회성 수정이 아니라 프로세스를 얻습니다. 다음 달에 새 모델이 나오면, 같은 언덕에서 한 걸음 더 오르면 됩니다.

> **핵심 메시지:** 여러분은 오늘 어떤 모델이 이겼는지 배우려고 이 자리에 온 것이 아닙니다. 그 답은 바뀔 것입니다. 배우러 온 것은 클라이밍입니다. 지금 서 있는 위치를 알고, 한 걸음 내딛고, 같은 방식으로 측정하고, 올라갔을 때만 유지하고, 사람이 결정하는 동안 자동화가 더 많은 걸음을 내딛게 하는 것입니다. 이것이 바로 플레이북입니다.

결과는 실행할 때마다 다릅니다. 각 결과의 의미는 다음과 같습니다.

| 점수가 보여 주는 것 | 의미 |
|---|---|
| v2(Model Router)가 상승 | "라우터에게 모델 선택을 맡겼더니 이 워크로드에 도움이 되었습니다. 한 걸음 올라갔고, 유지합니다." |
| v2-alt가 상승했거나, 더 낮은 비용으로 품질을 유지 | "가장 좋은 답변으로 가르친 더 작은 모델이 뒤처지지 않았습니다. Andre가 좋아할 결과입니다." |
| 둘 다 하락 | "두 걸음 모두 내려갔습니다. v1에 머물지만, 그 이유를 *압니다*. 안개가 걷히는 순간입니다." |
| v3이 상승 | "옵티마이저가 더 나은 걸음을 찾았고, 믿기 전에 확인했습니다." |
| v3이 기존 버전을 넘지 못함 | "연습 점수는 더 높았지만 새로운 질문에서는 유지되지 않았습니다. 바로 그래서 라이브로 전환하기 전에 사람이 다시 테스트합니다." |
| v3-router가 하락 | "좋은 아이디어 두 개를 합친다고 효과가 저절로 더해지지는 않습니다. 한 모델에 맞춘 지침은 다른 모델에서 다시 테스트해야 합니다." |
| v3-tools가 상승 | "트레이스를 보니 에이전트가 도구의 한계를 우회하고 있었습니다. 도구를 고치고 다른 것은 하나도 바꾸지 않았는데 올라갔습니다." |
| v4가 다시 상승 | "새로운 최고 버전에서 시작한 두 번째 라운드가 더 많은 것을 찾았습니다. 각 걸음은 이전 걸음이 끝난 곳에서 시작했습니다." |
| v4가 보합 | "두 번째 라운드는 첫 번째 라운드가 찾은 것 이상을 찾지 못했습니다. 클라이밍이 평탄해졌고, 숫자가 그 사실을 보여 줍니다." |
| 더 나아 보였지만 보합으로 나온 걸음 | "평균은 조금 올랐지만 흔들림 범위 안이었습니다. 동전 던지기 같은 결과를 믿고 움직이지 않았습니다." |
| 교사 모델의 답변이 검토를 통과하지 못함 | "파인튜닝을 했다면 교사 모델의 우회 방법까지 따라 했을 것입니다. 검토 덕분에 먼저 고쳐야 할 도구를 알게 되었습니다." |

모든 행이 좋은 결말입니다. 나쁜 결말은 단 하나, 측정을 건너뛰는 것뿐입니다.

> 💬 **Copilot에게 묻기(선택):** *"제 최종 `compare` 출력 [붙여 넣기], `.azure/<env>/scores/climb.svg`의 계단 차트, `.azure/<env>/insights/`의 Insights 발견 사항을 바탕으로 Krystal, Andre, Lydia를 위한 2분짜리 마무리 발표 초안을 작성해 주세요. 어디서 시작했는지, 각 걸음과 그 걸음이 알려 준 것, 그리고 어디에 도달했는지를 순서대로 클라이밍 이야기로 들려주세요."*

---

## 정리

```bash
# zsh/bash
./scripts/12-teardown.sh
```

```powershell
# PowerShell
./scripts/12-teardown.ps1
```

스크립트는 구독, 환경, 리소스 그룹을 보여 주고, 리소스 그룹의 전체 이름을 입력하라고 요청한 다음, `azd down --force --purge`를 실행하기 전에 한 번 더 확인합니다. azd가 무언가를 삭제하기 전에 `predown` 후크가 모든 모델 배포를 삭제합니다. 모델 배포가 남아 있는 Foundry 계정은 Azure가 삭제하지 않기 때문입니다. Azure가 리소스 그룹을 삭제하는 데 최대 1시간이 걸릴 수 있습니다. 삭제가 끝나면 스크립트가 `Deleted and purged rg-contoso-travel-NNNNNN.` 메시지를 출력합니다.

> [!NOTE]
> **Foundry 계정이 남을 수 있습니다(2026년 11월 기준).** Azure가 기본 프로젝트가 있는 Foundry 계정의 삭제를 거부할 수 있습니다. 스크립트가 Foundry 계정/프로젝트만 남아 있고 그 모델 배포가 모두 삭제되었음을 확인하면, azd가 성공했거나 알려진 기본 프로젝트 시간 초과를 보고한 경우에 한해 **limited success**(제한적 성공, 종료 코드 0)를 보고할 수 있습니다. 리소스 그룹과 나열된 리소스는 여전히 존재하며, Hosted Agent 사용량을 포함해 비용이 발생할 수 있습니다. Azure 청구 내역을 확인하고 나중에 정리를 다시 시도합니다. 그 밖의 실패나 확인 실패는 그대로 실패로 처리됩니다. azd 출력은 azd가 끝난 뒤에 표시됩니다. 자세한 내용은 [문제 해결](../docs/troubleshooting.ko.md#삭제-후-foundry-계정과-프로젝트가-남는-경우)을 참고합니다.

---

## 문제가 생기면

| 증상 | 해결 방법 |
|---|---|
| 셋업이 중간에 멈춤 | 셋업이 출력한 재개 명령(`./scripts/02-setup.sh --suffix NNNNNN` 또는 `./scripts/02-setup.ps1 -Suffix NNNNNN`)을 다시 실행합니다. |
| 2단계에서 모델이 없다고 나옴 | 같은 접미사로 셋업을 다시 실행합니다. 빠진 것을 채워 줍니다. |
| `.ps1` 스크립트가 `#requires` 오류로 멈춤 | Windows PowerShell 5.1이나 이전 버전의 PowerShell 7에서 실행한 것입니다. PowerShell 7.6 이상을 설치하고 연 다음(`pwsh`) 그 안에서 명령을 실행합니다. [`scripts/README.md`](../scripts/README.md#shells)를 참고합니다. |
| `scripts/01-validate`가 없거나 너무 오래된 도구를 알려 줌 | 출력된 명령으로 해당 도구를 설치하거나 업그레이드한 다음 다시 실행합니다. |
| Insights가 시작되지 않음 | 2단계를 다시 실행하고, 3단계를 최근에 실행했는지 확인한 다음, `--lookback-hours 6`(PowerShell: `-LookbackHours 6`) 옵션으로 4단계를 시도합니다. |
| 어떤 단계에서 레이블이 "has not been built yet"이라고 나옴 | 그 레이블을 만드는 단계를 실행합니다([만들게 될 버전](#만들게-될-버전) 참고). |
| 질문하는 중 속도 제한(rate limit) 오류 발생 | 1분 정도 기다렸다가 다시 실행합니다. 실행마다 자체 시간 범위를 저장하므로 일부만 끝난 실행이 섞여 들어가지 않습니다. |
| 포털에 잘못된 버전이 표시됨 | 원하는 레이블로(`--label` 또는 `-Label`) `11-promote go-live`를 실행한 다음 새 대화를 시작합니다. |
| 파인튜닝이 "contains invalid schema" 오류로 실패 | 8단계의 "알아 두면 좋은 점" 노트를 참고합니다. |
| 삭제 단계가 limited success를 보고하거나 코드 6으로 종료됨 | [정리](#정리)를 참고하고, 출력을 살펴보고 Azure 청구 내역을 확인한 다음, 나중에 정리를 다시 시도합니다. |

> 💬 **Copilot에게 묻기(선택):** *"이 명령이 실패했습니다: [명령과 출력 붙여 넣기]. 무엇이 잘못되었는지, 가장 안전한 다음 단계는 무엇인지 알려 주세요. 먼저 `docs/troubleshooting.ko.md`를 확인해 주세요."*

자세한 내용은 [`docs/troubleshooting.ko.md`](../docs/troubleshooting.ko.md)에 있습니다.

---

## 무엇이 어디에 있는지

| 폴더 | 내용 |
|---|---|
| [`scripts/`](../scripts/README.md) | 번호가 붙은 단계를 순서대로 담은 bash 및 PowerShell 스크립트 |
| [`infra/`](../infra/README.md) | `azd up`이 배포하는 Bicep, 모델, 역할 할당, azd 후크 |
| [`data/`](../data/README.md) | 픽스처, 질문 세트 세 개, 스코어카드 가이드라인, 파인튜닝 검토 규칙 |
| [`src/agent/`](../src/agent/README.md) | .NET Hosted Agent인 컨시어지와 버전별 구성 |
| [`src/web/`](../src/web/README.md) | Blazor 웹앱인 포털 |
| [`src/scripts/`](../src/scripts/README.md) | 번호가 붙은 단계에서 호출하는 .NET 앱 |
| [`docs/`](../docs/README.md) | 전체 이야기, 기술 현황, 문제 해결 |
