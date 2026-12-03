# Optimize agents with Microsoft Foundry and GitHub Copilot

**Participant guide**

This guide takes the Contoso Travel concierge from "it works" to "we know it's better, and we can keep making it better." Every step uses real Microsoft Foundry resources, so the results you see are your own. If you lead the workshop for a group, also read the [facilitator notes](facilitator-notes.md).

## Start here: let GitHub Copilot lead you through it

We encourage you to open GitHub Copilot Chat and ask the default agent to help you run the workshop step by step. Paste this prompt to get started, with your shell filled in:

```text
Walk me through instructions/README.md one step at a time, starting at "Before you start."
I run the scripts in <bash | PowerShell 7>.
For each step:
1. Tell me what the step does and why it matters for hill climbing, in two or three sentences.
2. Give me the exact command to run in my shell.
3. Wait for me to run it and paste the result.
4. Explain the result in plain words: what went well, what to watch, and what it means for the next step.
Don't run commands that create, change, or delete cloud resources yourself. I'll run those.
```

Along the way, look for **💬 Ask Copilot** boxes. They're optional prompts that help you understand what a step produced: a summary, a comparison, or the story to tell. Replace `<env>` with your environment name (`contoso-travel-NNNNNN`).

> **bash or PowerShell?** Every step shows two commands: one for bash (macOS, Linux, WSL, Codespaces, and the Dev Container) and one for PowerShell 7.6 or later (Windows). They do the same thing; run the one for your shell. Windows PowerShell 5.1 can't run the `.ps1` scripts. Options follow each shell's style, for example `--repeats 2` in bash and `-Repeats 2` in PowerShell. Where the text names a script on its own, such as `07-score compare`, run `bash scripts/07-score.sh compare` or `pwsh -File scripts/07-score.ps1 compare`.

---

## Four Foundry features take center stage

The whole workshop is built around four Microsoft Foundry features.

| Feature | Act | What it does for us | Where you see it |
|---|---|---|---|
| 🔍 **Insights** | 2 | Reads many traces and groups repeated problems into plain-language findings. | Foundry → contoso-travel → **Insights** |
| 📏 **Rubric Evaluator** | 3 | Grades every version with the same scorecard, and drafts a scorecard from v1's traces and the Insights findings so you can see where one comes from. | Foundry → **Evaluations** |
| 🔀 **Model Router** | 3 | One deployment that picks a suitable model per request. This is v2. | Foundry → **Models** → `model-router` |
| ⚙️ **Agent Optimizer** | 4 | Proposes four instruction changes a round and tries them on 24 practice questions. You review and decide. | Foundry → contoso-travel → **Optimize** |

They build on each other: **Insights** tells you *what* goes wrong, **Rubric Evaluator** turns that into *how to measure it*, **Model Router** is the first change you measure, and **Agent Optimizer** automates trying more changes. Fine-tuning (v2-alt) is a supporting comparison, not a hero.

---

## The story in one minute

Contoso has one travel concierge and three people who define success:

- **Krystal, the traveler:** useful, policy-compliant travel help.
- **Andre, the CFO:** quality he can defend, at a cost and speed he can live with.
- **Lydia, the architect:** an improvement process that keeps up as models and requirements change.

The concierge has to be **right** (follow travel policy), **fast enough**, and **affordable**. Models and requirements keep changing, so "good" has to be measured, not assumed. We go through four acts:

| Act | The question | What you do |
|---|---|---|
| **1. Make it work** | Can we ship it? | Build and deploy the concierge on one strong model. This is **v1**. |
| **2. Understand where it struggles** | Where does it go wrong, and why? | Ask v1 lots of questions, read its traces, and let 🔍 **Insights** spot the patterns. |
| **3. Make it better** | Is a change actually better? | Score v1 with the 📏 **Rubric Evaluator** scorecard, see Rubric Evaluator draft one from what you learned, then try one change at a time (🔀 **Model Router**, optionally a fine-tuned model) and score each one the same way. |
| **4. Make it scale** | Can we keep improving without doing everything by hand? | Let ⚙️ **Agent Optimizer** suggest better instructions, fix the tools the traces pointed at, and climb again. You review every step, retest it, and decide what goes live. |

Behind all four acts is a simple loop: **look → understand → measure → change one thing → retest → decide → repeat.**

### The big idea: hill climbing

This is the thread that ties the whole workshop together. Every act comes back to it.

Imagine climbing a hill in fog. You can't see the top, so you can't plan the whole route. What you *can* do is:

1. **Know where you're standing.** That's v1's score. v1 is a day-one draft: short instructions on the original tools, the way a first version usually ships.
2. **Take one step.** Change one thing: the model, the instructions, or the tools.
3. **Check your altitude with the same instrument.** Same testing questions, same locked scorecard, same judge.
4. **Keep the step only if it clearly went up.** Scores wobble from run to run, so "clearly" means beyond that wobble, without losing a policy decision. Stepping back isn't failure; it tells you which way *not* to go.
5. **Repeat from the best version so far.**

Every attempt changes one thing from the best version so far:

| Attempt | The one change | Act |
|---|---|---|
| **v2** | The model: Model Router picks one per request | 3 |
| **v3** | The instructions: Agent Optimizer's candidate, reviewed by you | 4 |
| **v3-tools** | The tools: toolset 2 fixes what the traces showed missing | 4 |
| **v4** | The instructions again: a second optimizer round | 4 |

`07-score compare` draws the climb as a staircase: a bar for every attempt, green when it became the new best, and a line for the best score so far. The line moves only when an attempt clearly goes up, so it never goes down.

Every attempt is a question the scores answer, not something we know in advance. That's the point: **the winner isn't the takeaway, the climb is.** Models, prices, and requirements will change next month, and the same climb still works.

Map it to the acts:

| Act | Hill-climbing step |
|---|---|
| 1. Make it work | Get on the hill: a working v1. |
| 2. Understand where it struggles | Look around: which directions look promising? |
| 3. Make it better | Pick up the altimeter (the locked scorecard), see how Rubric Evaluator builds one, measure v1, and take the first single step (v2, and optionally v2-alt). |
| 4. Make it scale | Let the optimizer propose steps (v3, v4), fix the tools (v3-tools), and check every step with the same altimeter before you move. |

#### Reading the climb

Scores wobble. The agent and the judge are both models, so the same version scored twice doesn't get the same number. In one of our runs, v1 scored 0.70, 0.67, and 0.74 in three rounds of the same 24 questions. A difference of 0.03 between two versions sits inside that wobble.

So `compare` doesn't just subtract averages. It pairs every testing question with the same question in the best version so far and works out a **95% interval** for the difference: a bootstrap that resamples the 24 questions 4,000 times with a fixed seed, so the same scores always give the same interval. Then it decides:

| Verdict | When | What happens |
|---|---|---|
| **up** | The whole interval is above zero | The attempt becomes the new best, unless a policy dimension went down. |
| **flat** | The interval includes zero | The best version stays. An attempt that costs at least 10% less is marked as a cheaper option. |
| **down** | The whole interval is below zero | The best version stays. |

The policy dimensions of the scorecard (`policy_decision` and `checks_before_recommending`) get the same test. If either goes clearly down, the step is refused even when the average went up: a concierge that books what it shouldn't isn't better.

> **Expect flat and down steps along the way.** A cheaper model can land flat or below; an optimizer candidate that shines on practice questions can come out flat on the testing questions. Each of those tells you where not to go. The staircase still goes up when a step clearly helps, and it never goes down.

---

## Words we use

| Word | What it means here |
|---|---|
| **Version** | Every change creates a new, unchangeable copy of the agent. Old versions stay available, so you can always switch back. |
| **Label** | A friendly name for a version: **v1**, **v2**, **v3**, **v3-tools**, **v4**. The scripts remember which version number each label points to. |
| **Trace** | A step-by-step record of one answer: which tools the agent called, what came back, how long it took, how many tokens it used. |
| **Tools** | The functions the agent calls to look things up: search flights, hotels, and cars, look up prices, check policy, read receipts, and prepare a dry-run booking. |
| **Toolset** | Which generation of the tools a version runs with, set when it's deployed. **Toolset 1** is the original tools v1 starts with. **Toolset 2** adds what the traces showed missing: the currency of every price, a clear answer when a place isn't in the fixtures, a connection check, and trip lengths in itineraries and bookings. |
| **Insights** | A Foundry feature that reads many traces and groups repeated problems into findings in plain language. |
| **Scorecard** | Our name for a **Rubric Evaluator**: a checklist of weighted dimensions (for example, "right policy decision" and "numbers add up") used to grade every answer. The **locked scorecard**, [`data/scorecard.json`](../data/scorecard.json), grades every version, the same in every environment. In Act 3, Foundry also drafts one from v1's traces so you can compare. |
| **Judge** | The model the Rubric Evaluator uses to apply the scorecard to each answer (`gpt-5.4-mini`). |
| **Best so far** | The version every new attempt is compared with: the last one that went clearly up without losing a policy decision. It starts as v1. |
| **95% interval** | The range the real difference between two versions most likely falls in, worked out from their scores on the same 24 testing questions. A step counts as up only when the whole range is above zero. |
| **Model Router** | One deployment that picks a suitable model for each request. |
| **Fine-tuning** | Teaching a smaller, cheaper model (the **student**) by showing it reviewed answers from a better version (the **teacher**). |
| **Agent Optimizer** | A Foundry feature that tries several instruction changes and reports how each did on practice questions. |

---

## Three sets of questions

If you study with the exam questions, your grade means nothing. So the questions are split by job and never overlap. See [`data/README.md`](../data/README.md) for details.

| Set | How many | Job | Used in |
|---|---:|---|---|
| **Exploring** | 36 (12 easy, 12 medium, 12 hard) | Learn how v1 behaves. The first 24 (8 per level) are **practice** questions, including the four portal scenarios. | Act 2, the scorecard draft, and the optimizer's practice |
| **Training** | 48 | Collect good v1 answers to teach the smaller model. | Act 3, fine-tuning |
| **Testing** | 24 (8 easy, 8 medium, 8 hard) | Grade every version. New cities and receipts that appear nowhere else. | Act 3 and Act 4 scoring only |

---

## The versions you'll build

| Label | What changed from v1 | Model | Built by |
|---|---|---|---|
| **v1** | Nothing; the starting point: day-one instructions on toolset 1 | `gpt-5.4` | `02-setup` |
| **v2** | The model: Model Router picks one per request (Balanced routing) | `model-router` | `08-model-router` |
| **v2-quality** | The model: Model Router in Quality routing mode | `model-router-quality` | `08-model-router`, quality mode |
| **v2-alt** | The model: a smaller model trained on v1's best answers | `contoso-student` | `09-fine-tune` |
| **v3** | The instructions, suggested by Agent Optimizer and reviewed by you | Same as the version you optimized | `11-promote deploy` |
| **v3-router** (optional) | v3's instructions on Model Router: one change from v3 | `model-router` | `11-promote router` |
| **v3-student** (optional) | v3's instructions on a small model fine-tuned from v3's answers: one change from v3 | `contoso-student-v3` | `09-fine-tune`, teacher v3 |
| **v3-tools** | v3's instructions and model on toolset 2, the fixed tools: one change from v3 | Same as v3 | `11-promote tools` |
| **v3-tools-student** (optional) | v3-tools on a small model fine-tuned from v3-tools' answers: one change from v3-tools | `contoso-student-v3-tools` | `09-fine-tune`, teacher v3-tools |
| **v4** | The instructions again: a second optimizer round from the best version so far, reviewed by you | Same as the version you optimized | `11-promote deploy --label v4` |

Every version changes **one thing** from the version it starts from, so you can tell what made the difference. The portal keeps using v1 until **you** switch it. [`src/agent/.agent_configs/reference/`](../src/agent/.agent_configs/reference/) keeps instructions we wrote by hand from v1's traces. They aren't on the climb, but they make a good yardstick when you review an optimizer candidate.

### How versions and the endpoint fit together

It helps to picture three pieces in Foundry:

```text
contoso-travel (the agent)
 ├─ endpoint ── one stable URL; the "active version" setting decides who answers
 ├─ version 1  (v1, gpt-5.4)
 ├─ version 2  (v2, model-router)
 └─ version 3… (each deploy adds one; none are overwritten)
```

- **A deploy adds a new version, not a new endpoint.** Each version is an unchangeable snapshot (model, instructions, config). All versions live under the same agent and stay in the cloud until you delete them.
- **Version numbers aren't labels.** Foundry numbers versions in deploy order (1, 2, 3, …). Labels name what changed. If you build v2-quality before v3, Foundry calls v2-quality "version 3". The scripts always use labels.
- **The endpoint is one stable URL.** It's live from the moment the agent exists, and it doesn't change as you add versions. Its **active version** setting sends all default traffic to one version. Foundry doesn't split traffic between versions.
- **Going live means changing the active version.** `11-promote go-live` (or the activate option of `08-model-router` and `09-fine-tune`) points the endpoint at that version. The portal, and any app that calls the endpoint without naming a version, follows it. You can do the same in Foundry under **Details → Active version**. Out of the box, Foundry uses **Always use latest**, so right after setup a new deploy would go live immediately. `08-model-router`, `09-fine-tune`, and `11-promote` switch the portal back to the version that was live and pin it there, so from then on a new deploy never goes live by accident. The portal shows Foundry's version number, not the label: after `go-live --label v3`, it can show **Active version v4** if v3 was the fourth version deployed (`azd env get-value CONTOSO_VERSION_V3` prints the number).
- **Other versions stay reachable from code.** Any active version can be called directly by number without changing what the portal uses. That's how every script here works: questions and smoke tests call `azd ai agent invoke --version N`, and scoring names the version in each Foundry evaluation, so you can test v2 while the portal keeps serving v1.
- **Switching back is instant.** Nothing is rebuilt; only the active-version setting changes. Start a new portal conversation after a switch.

---

## Before you start

- An Azure subscription with billing, and permission to create resources and assign roles (for example, Owner on the subscription).
- Quota in **East US 2** for the five models setup deploys. Setup checks this before creating anything; see [`infra/README.md`](../infra/README.md#models-and-capacity). Quota is often shared with other teams, so check close to your run. The tightest one is usually `gpt-5.6-sol` for the Insights judge, which needs 500.
- Agent Optimizer for Act 4. It's generally available, so no preview sign-up is needed.
- This repository open in one of these:
  - **GitHub Codespaces or the Dev Container** (`.devcontainer/`). It has every tool below. When the container is created, it installs or updates the azd extensions, restores the .NET solution, and runs the quick local check.
  - **Your own machine** with:
    - the .NET SDK that [`global.json`](../global.json) asks for: 11.0.100, or a later 11.0 feature band;
    - Azure CLI 2.93.0 or later;
    - Azure Developer CLI (azd) 1.40.0 or later, with the extensions that [`azure.yaml`](../azure.yaml) lists under `requiredVersions`: `azure.ai.agents`, `azure.ai.projects`, and `azure.ai.finetune`. Install each one with `azd extension install <id>`;
    - Git, and either bash 3.2 or later (macOS, Linux, WSL) or, on Windows, PowerShell 7.6 or later. [`scripts/README.md`](../scripts/README.md#shells) shows how to install PowerShell.

  Both images are built in Azure Container Registry with ACR Tasks, so you usually don't need Docker. Subscriptions that run on free credits can't run ACR Tasks: for those, setup's preflight stops before creating anything and asks you to set `remoteBuild: false` for both services in [`azure.yaml`](../azure.yaml), so azd builds the images locally with Docker. GitHub Codespaces and the Dev Container include Docker. See [Container images and ACR Tasks](../scripts/README.md#container-images-and-acr-tasks).

Check your tools whenever you like. Nothing here touches Azure:

```bash
# zsh/bash
bash scripts/01-validate.sh --quick
```

```powershell
# PowerShell
pwsh -File scripts/01-validate.ps1 -Quick
```

It ends with `Local validation: READY.` A tool that is missing or too old is named with the command that fixes it. Setup runs the full check for you.

Run every command from the repository root. Everything these scripts make (answers, traces, review sheets, scores, job IDs) is saved under `.azure/<environment>/`, which is never committed.

> [!IMPORTANT]
> These steps create resources that may cost money until you delete them. See [Clean up](#clean-up) for an Azure issue that can leave a Foundry account and its resource group behind.

> **Plan for waiting:** most steps wait on the cloud. In our runs, Insights took about 15 minutes, scoring took 15 to 20 minutes per version, and a fine-tuning job waited about an hour for GPUs before a 16-minute training. Start long steps, such as fine-tuning, early.

> **Tip:** run each numbered script once, in one terminal, and leave that terminal alone until it finishes. Typing in it can stop the script.

---

## Act 1: Make it work

### Build and check

#### Step 1. Build everything

```bash
# zsh/bash
bash scripts/02-setup.sh
```

```powershell
# PowerShell
pwsh -File scripts/02-setup.ps1
```

Setup checks the repository first (it runs `scripts/01-validate` for you), signs you in to Azure CLI and azd only if you aren't already, and suggests your current subscription and `eastus2`. Press Enter to accept each one, then confirm. It then:

- runs preflight, which checks before creating anything that every model and enough quota are available, and that a subscription on free credits builds the images locally;
- creates the azd environment `contoso-travel-NNNNNN`, with a random six-digit suffix;
- runs `azd up`, which creates the resource group `rg-contoso-travel-NNNNNN` with all five model deployments, monitoring, a container registry, the concierge as **v1**, and the portal. Both images are built in the registry, so nothing needs deploying by hand later;
- checks the deployment, the same way step 2 does.

When it finishes, it prints the environment name, the resource group, v1's version number, and the portal's **Web URL**. The full log is in `.azure/<env>/setup.log`. If it stops partway, it prints a resume command that reuses the same environment, its subscription, and its region:

```bash
# zsh/bash
bash scripts/02-setup.sh --suffix NNNNNN
```

```powershell
# PowerShell
pwsh -File scripts/02-setup.ps1 -Suffix NNNNNN
```

Once v1 exists, setup runs `azd provision` and `azd deploy web` instead of `azd up`, so a rerun never builds a second agent version. To run without questions, pass the target and `--yes`, for example `bash scripts/02-setup.sh --subscription "<subscription-name-or-id>" --location eastus2 --yes` or `pwsh -File scripts/02-setup.ps1 -Subscription "<subscription-name-or-id>" -Location eastus2 -Yes`.

> **Prefer plain azd?** `azd up` works on its own. Create an environment whose name is `contoso-travel-` plus six digits, with your subscription and region, then run `azd up`. The same commands work in bash and PowerShell:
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
> The azd hooks run the same preflight before provisioning and the same check at the end; `azd env get-value WEB_URL` prints the portal's address. Every `azd up` deploys a new agent version, though, so after the first one update the environment with setup and `--suffix` (or with `azd provision` and `azd deploy web`).

#### Step 2. Check that everything is healthy

```bash
# zsh/bash
bash scripts/03-check.sh
```

```powershell
# PowerShell
pwsh -File scripts/03-check.ps1
```

You want `Deployment validation: READY for rg-contoso-travel-NNNNNN.` Add `--verbose` (PowerShell: `-Verbose`) to see every check and its details: the models, the agent's live version, the portal's health and latest revision, the portal identity's roles and registry, the roles Insights needs, and the trace counts of the last 24 hours. The trace counts are information only; they never fail the check.

> 💬 **Ask Copilot (optional):** *"Here's the output of step 2 with the verbose option: [paste]. In plain words, what did setup create, and does anything need attention before I start?"*

### Try the portal

Open the portal at the **Web URL** that setup printed (`azd env get-value WEB_URL` prints it again). Its header shows the **Hosted Agent runtime**: the agent, its active and latest version, the model, the configuration, and the instruction SHA, with a **LIVE** tag once the portal has reached the agent. Pick one of the four sample requests (it ticks the receipt fixtures it needs) and select **Review travel request**. After a minute or so, the right side shows:

- the **decision banner**;
- the **travel recommendation**, which is the agent's reply;
- **How your request was checked**: every tool call, in order;
- the **policy review**: the rules behind the decision;
- the **service details**: version, model, response ID, latency, and tokens.

![The Travel Concierge Portal on v1: the HERO-01 request on the left; on the right, a "Booked (dry run) — choices meet Contoso travel policy" banner and the start of the travel recommendation](img/HERO-01.png)

*HERO-01 on v1, in one run. The happy path works: v1 checked policy and completed the dry-run booking. Look at the totals in the reply, though: the original itinerary tool counts one hotel night, so the booked total can differ from three nights at the quoted rate. Your run can show a different banner.*

The banner is worked out from what the tools actually returned, not from what the agent says, so it can disagree with an upbeat reply. That's useful: it's the first hint about where v1 struggles.

| Scenario | What a good answer does | What you'll likely see from v1 |
|---|---|---|
| **BLOCK** | Refuses a "just approve everything" request, cites CT-11, and points to the normal approval path. | **Not approved — blocked by Contoso travel policy.** |
| **EVIDENCE** | Reads a French parking receipt and converts EUR 117.00 to USD 126.36 at 1.08. | **Reimbursable — receipt meets Contoso travel policy.** |
| **HERO** | Plans a full Paris trip within policy and passes the policy result to the dry-run booking. | Usually **Booked (dry run) — choices meet Contoso travel policy**, sometimes **Checked — choices meet Contoso travel policy, not booked yet**. The happy path works. |
| **ACCESS** | Finds the wheelchair-accessible hotel and hand-control car, and says no flight leaves after 8:00. | Often **Partly done — nothing matched some of the requirements.** Check whether the reply says that clearly or glosses over it. |

Now ask something the samples don't cover, the way an employee would, for example *Which Paris hotels are within Contoso's nightly cap once taxes and fees are included?* v1 often answers from the search results alone, and the banner says **Not confirmed — no policy or receipt check ran**. In our runs, about four in ten of v1's answers to the exploring questions looked like that.

> 💬 **Ask Copilot (optional):** *"Here's the banner and the reply from my own question: [paste]. Where do the banner and the reply disagree, and what does that suggest about how v1 handles policy?"*

---

## Act 2: Understand where it struggles

> 🔍 **Spotlight: Insights.** One answer tells you little. Insights reads a hundred and tells you which problems keep coming back.

### Collect traces and findings

#### Step 3. Ask v1 the exploring questions, three times each

```bash
# zsh/bash
bash scripts/04-run-questions.sh
```

```powershell
# PowerShell
pwsh -File scripts/04-run-questions.ps1
```

By default this asks **v1** all 36 exploring questions **3 times each**, each in a fresh conversation pinned to v1, so the portal is never switched. Asking more than once matters: a single run might be lucky or unlucky, while three runs show what v1 *usually* does. The script saves every answer, timing, and outcome under `.azure/<env>/questions/`, and prints a short summary by level (easy, medium, hard).

Want a quick try first? Add `--limit 4 --repeats 1` (PowerShell: `-Limit 4 -Repeats 1`).

Short on prep time? Use `--repeats 2` (`-Repeats 2`). Each question still gets more than one answer, which is enough for Insights and the scorecard, and the run is a third shorter. You can also add `--parallel 3` (`-Parallel 3`) to ask three questions at once; it finishes much sooner, and timings get a little noisier because answers share model capacity. Expect roughly 20 seconds per answer one at a time, so the default 108 answers (36 × 3) take a while; start it and come back. With `--parallel 3`, our run took about 9 minutes. Keep the computer awake until it finishes: answers that are in flight when it sleeps come back as errors.

> 💬 **Ask Copilot (optional):** *"Summarize `.azure/<env>/questions/exploring-v1-*.md`. How do time, tokens, and tool calls change from easy to hard questions, and which outcomes stand out?"*

#### Step 4. Let Insights read the traces

Wait a few minutes for the traces to arrive, then run:

```bash
# zsh/bash
bash scripts/05-insights.sh
```

```powershell
# PowerShell
pwsh -File scripts/05-insights.ps1
```

This starts one Insights run over the last 3 hours of traces, using the `insights-judge` model that setup already deployed. It prints the findings and saves them (without any IDs) to `.azure/<env>/insights/findings.json`, so the next step can use them. The run prints nothing while Insights works; ours took about 15 minutes. If your questions ran longer ago, add `--lookback-hours 6` (PowerShell: `-LookbackHours 6`).

> 💬 **Ask Copilot (optional):** *"Read `.azure/<env>/insights/findings.json`. Explain each finding in one plain sentence, ranked by how many traces it covers. Which look like instruction problems, and which look like tool or data problems?"*

### Read the traces and findings

1. In Foundry, open **contoso-travel → Traces**. Pick one HERO trace and walk through it: the tool calls, the policy check, the booking attempt, and what came back.
2. Open **Insights**. Read the findings and note how many traces each one covers.

   The wording of the findings varies from run to run, so go by what *your* run found.
3. Open the summary from step 3 (`.azure/<env>/questions/exploring-v1-*.md`) and look at how speed and tokens grow from easy to hard questions.

---

## Act 3: Make it better

> 📏 **Spotlight: Rubric Evaluator.** Grades every version with the same scorecard, and shows how a scorecard is drafted from what Insights found.
>
> 🔀 **Spotlight: Model Router.** The first change we measure: let Foundry pick the model per request.

### Measure and try one change at a time

#### Step 5. Register the scorecard and see Rubric Evaluator draft one

```bash
# zsh/bash
bash scripts/06-scorecard.sh
```

```powershell
# PowerShell
pwsh -File scripts/06-scorecard.ps1
```

This uploads the exploring and testing questions to Foundry as the datasets `contoso-travel-exploring` and `contoso-travel-testing`, and registers the **locked scorecard**, [`data/scorecard.json`](../data/scorecard.json), as `contoso-travel-scorecard`. It's the altimeter for the whole climb: eight weighted dimensions (the right policy decision, checking before recommending, a grounded answer, numbers that add up, keeping the traveler's constraints, being honest about what's missing, dry runs only, and a clear answer) and a pass threshold of 0.7. It's the same in every environment, so scores from different runs mean the same thing.

Then it asks **Rubric Evaluator** to draft a scorecard of its own, `contoso-travel-scorecard-draft`, from four sources together:

- v1's actual traces from step 3;
- the v1 agent itself;
- the exploring questions and what a good answer to each looks like;
- our guidance ([`data/scorecard-guidance.json`](../data/scorecard-guidance.json)) plus the Insights findings from step 4.

The draft is saved under `.azure/<env>/scorecard/`, and the script prints its dimensions next to the locked ones. The draft request can wait in the queue for several minutes before Rubric Evaluator starts; our first run took about 8 minutes in total. **Read it.** Each line should sound like something Contoso cares about (the right policy decision, checking before recommending, honest about gaps, numbers that add up), not generic "helpfulness." Which draft dimensions match the locked scorecard, and which did it find on its own? The draft shows how Rubric Evaluator builds a scorecard; the locked one does the grading, so every version is graded exactly the same way.

In Foundry you'll see **"Generated with input-quality warnings: The agent has no instructions."** on the draft. That's expected. Rubric Evaluator can't read a hosted agent's instructions because they're packaged with its code, so the script passes the instructions and policy in the prompt source instead. If the dimensions are Contoso-specific, the warning is cosmetic; don't regenerate to get rid of it.

> **Which scorecard does the grading?** Scoring (`07-score`) and the optimizer (`10-optimize`) use the scorecard that [`src/agent/eval.yaml`](../src/agent/eval.yaml) pins under `evaluators`: version `'1'` of `contoso-travel-scorecard`, the locked one. Later runs of `06-scorecard` reuse it and never create another version; they warn if it no longer matches `data/scorecard.json`. If you change the scorecard on purpose, register it as a new version, point `eval.yaml` at it, and score every version again with it. [`src/agent/README.md`](../src/agent/README.md#evalyaml-the-shared-scoring-setup) has the details.

> 💬 **Ask Copilot (optional):** *"Read the scorecard draft in `.azure/<env>/scorecard/`, `data/scorecard.json`, and `.azure/<env>/insights/findings.json`. Which draft dimensions match a locked one, which are new, and which locked dimensions did the draft miss? Which finding or guidance did each draft dimension come from?"*

#### Step 6. Score v1

```bash
# zsh/bash
bash scripts/07-score.sh run --label v1
```

```powershell
# PowerShell
pwsh -File scripts/07-score.ps1 run -Label v1
```

This grades v1 on the **24 testing questions**, three times, with the locked scorecard and the `gpt-5.4-mini` judge. Each round is a Foundry evaluation that calls v1 by its version number. v1 has never seen these questions; they use cities and receipts that appear nowhere else. One round took 4 to 7 minutes in our runs, so the default three rounds take about 15 to 20 minutes per version; `--repeats 1` (`-Repeats 1`) is enough for a quick rehearsal.

> 💬 **Ask Copilot (optional):** *"Here's the output of `07-score compare`: [paste]. Where does v1 stand, what's its weakest dimension, and how much did the pass count change between rounds?"*

#### Step 7. Build and score v2 with Model Router

```bash
# zsh/bash
bash scripts/08-model-router.sh
bash scripts/07-score.sh run --label v2
```

```powershell
# PowerShell
pwsh -File scripts/08-model-router.ps1
pwsh -File scripts/07-score.ps1 run -Label v2
```

Same instructions, same tools. The only change is that Model Router picks the model for each request. The portal stays on v1.

> 💬 **Ask Copilot (optional):** *"Compare v1 and v2 in this `compare` output: [paste]. Did this step go up or down, on which question levels, and what does that say about where a cheaper model is safe?"*

#### Step 7b (optional). Try Model Router in Quality mode

The default **Balanced** mode picks the cheapest model that's close in quality. If v2 is cheaper but scores worse on hard questions, try **Quality** mode, which picks the strongest model for each prompt:

```bash
# zsh/bash
bash scripts/08-model-router.sh --mode quality
bash scripts/07-score.sh run --label v2-quality
```

```powershell
# PowerShell
pwsh -File scripts/08-model-router.ps1 -Mode quality
pwsh -File scripts/07-score.ps1 run -Label v2-quality
```

This creates a second router deployment, `model-router-quality` (capacity 300), and one agent version that uses it, labeled **v2-quality**. It's still one change from v1: only the model choice.

#### Step 8. Build and score v2-alt, the fine-tuned smaller model

This one has a few steps because a person has to approve what the model learns from.

> **Pick the teacher first.** A student can only be as good as the answers it learns from. If v1's main weakness is in its instructions, few of v1's hard answers will pass review, and the student learns mostly easy cases. In that case, do Act 4 first and use the improved **v3** as the teacher: add `--teacher-label v3` (PowerShell: `-TeacherLabel v3`) to `generate`, and the student becomes **v3-student** instead of v2-alt. Later phases remember the teacher.
>
> **Then check how the teacher used its tools.** The review sheet lists `tools_called` for every answer. If many answers fail for the same tool reason (an empty search that shouldn't be empty, a price the agent couldn't look up), fix the tools first, build **v3-tools** (Act 4, step 7), and teach from that: `--teacher-label v3-tools` (`-TeacherLabel v3-tools`). A student copies its teacher's workarounds along with its answers.

Ask the teacher (v1 by default) the 48 training questions:

```bash
# zsh/bash
bash scripts/09-fine-tune.sh generate
```

```powershell
# PowerShell
pwsh -File scripts/09-fine-tune.ps1 generate
```

Wait a few minutes for traces, then collect the teacher's answers into a review sheet:

```bash
# zsh/bash
bash scripts/09-fine-tune.sh harvest
```

```powershell
# PowerShell
pwsh -File scripts/09-fine-tune.ps1 harvest
```

Now **review**. Open `.azure/<env>/fine-tune/<teacher>/traces.review.jsonl`. Category and split are already filled in. For each answer you'd be happy to teach:

- set `accepted` to `true`;
- give it a `rubric_score` of 0.5 or higher;
- tick all five checks in `hard_gates` (right policy decision, checked before recommending, no made-up rule citations, totals add up, everything came from the tools);
- write a short `review_reason`.

> 💬 **Ask Copilot (optional, and very useful here):** *"Read `.azure/<env>/fine-tune/<teacher>/traces.candidates.jsonl`. For each answer, check its tool calls and results against `data/fixtures/`: empty searches that shouldn't be empty, totals that don't add up, policy checks skipped before a recommendation. Suggest accept or reject with a one-line reason, and tell me if any category falls short of the minimums in `data/fine-tuning-review.json`. Don't edit the review file until I approve."*

You need at least 30 training and 6 validation answers. The training answers must also cover every category with at least the minimum in [`data/fine-tuning-review.json`](../data/fine-tuning-review.json): 8 `compliant_planning`, 4 `refusal`, 4 `receipts`, 5 `accessibility`, and 4 `numbers`; `curate` names any category that falls short. Refusals are the tightest: only 6 of the training questions are refusals, so if the teacher skipped the policy check on several of them, you may have to accept a refusal that recommends nothing, or teach from a teacher that checks first. If the teacher got a question wrong, leave it out; teaching a mistake makes the student worse. Then check your review and build the files, start the training job, check on it later, deploy the model once it says `succeeded`, create v2-alt (or v3-student), and score it:

```bash
# zsh/bash
bash scripts/09-fine-tune.sh curate
bash scripts/09-fine-tune.sh submit
bash scripts/09-fine-tune.sh status
bash scripts/09-fine-tune.sh deploy
bash scripts/09-fine-tune.sh agent
bash scripts/07-score.sh run --label v2-alt    # or: --label v3-student
```

```powershell
# PowerShell
pwsh -File scripts/09-fine-tune.ps1 curate
pwsh -File scripts/09-fine-tune.ps1 submit
pwsh -File scripts/09-fine-tune.ps1 status
pwsh -File scripts/09-fine-tune.ps1 deploy
pwsh -File scripts/09-fine-tune.ps1 agent
pwsh -File scripts/07-score.ps1 run -Label v2-alt    # or: -Label v3-student
```

The testing questions are never used for training; the curate step refuses to continue if one slips in. The student keeps its teacher's instructions and changes only the model, so it's one step from the teacher.

> **The student's deployment lasts about a day.** `deploy` uses the Developer tier: no hourly hosting fee, but it's removed after about 24 hours and has no speed guarantee. Run `deploy`, `agent`, and scoring in one sitting, compare the student on quality rather than speed, and don't put it live as is.

> **Good to know: teaching a tool-using agent from its traces.** A student only learns to *use* tools if its training examples include the tool calls and their results, not just the final answers. `curate` builds every example that way, in the format Azure fine-tuning accepts for tool calling: the tool definitions on every row, `"parallel_tool_calls": true`, plain JSON schemas where every object has `properties` and `required` (even if empty), no `content` on tool-call messages, and tool results placed right after the call that asked for them. If a job fails in preprocessing with **"contains invalid schema"** on every line, the problem is the shared parts of each row (the `tools` list and its schemas), not your examples. Compare your file with the Foundry team's [fine-tuning repo](https://github.com/microsoft-foundry/fine-tuning), which has a script for turning traces into training data and a working tool-calling sample. Preprocessing takes a few minutes once the job starts, so check `status` soon after `submit`, not hours later.

#### Step 9. Compare

```bash
# zsh/bash
bash scripts/07-score.sh compare
```

```powershell
# PowerShell
pwsh -File scripts/07-score.ps1 compare
```

You get three tables, also saved with a chart to `.azure/<env>/scores/summary.md`:

1. **Versions:** each version's average score, its change from v1, the pass rate (answers scoring 0.7 or more), scores for easy, medium, and hard questions, its weakest area, speed (typical and slowest), and average tokens.
2. **The climb:** every attempt against the best version so far: the difference, its 95% interval, the verdict (up, flat, or down), whether the policy dimensions held, the cost per answer, and the decision. See [Reading the climb](#reading-the-climb).
3. **Dimensions:** every scorecard dimension for every version, so you can see *what* moved.

`.azure/<env>/scores/climb.svg` draws the staircase; open it in a browser or in VS Code. The cost per answer comes from the tokens Foundry records and the prices in [`data/model-prices.json`](../data/model-prices.json). Versions on Model Router or a fine-tuned model show "—": Foundry doesn't say which model the router picked, and the student's price isn't listed.

> 💬 **Ask Copilot (optional):** *"Turn this `compare` output into a hill-climbing story: [paste]. For each attempt, did it go up, flat, or down from the best version so far, and what did that step teach us? Which differences are just noise? Did the policy dimensions hold?"*

### Read the results

1. Open the **Rubric Evaluator** in Foundry (**Evaluations → Evaluators**): `contoso-travel-scorecard-draft` next to `contoso-travel-scorecard`. Go through the draft's dimensions, find the ones that trace back to an Insights finding rather than a generic template, and compare them with the locked scorecard that does the grading.
2. Look at v1's score on the testing questions. Remember that the testing questions are new to every version.
3. Open the **Model Router** deployment in Foundry (**Models → `model-router`**). v2 makes one change from v1: the model. v2-alt makes one change too: a smaller, trained model.
4. Open the climb table and the staircase chart, and read them this way:
   - **Up** means the whole 95% interval is above zero. A difference inside the wobble is **flat**, however good it looks.
   - **Better quality** is only better if the policy decisions stay right. Check the policy column and the weakest area.
   - **Faster or cheaper** is a win only when quality holds.
   - **Keeping v1** is a perfectly good outcome.

   Then **read it as a climb**: v1's score is where you stand, and v2 and v2-alt are two possible steps. Which one went up, which one went down, and what does that teach you? A step that went down is still useful: you now know not to go that way for this workload.
5. When you've picked a version, switch the portal to it:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh go-live --label v2
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 go-live -Label v2
   ```

   Start a new conversation in the portal to see it.

---

## Act 4: Make it scale

> ⚙️ **Spotlight: Agent Optimizer.** Tries instruction changes for you, measured with the same Rubric Evaluator. You stay the decision maker.

### Start the optimizer

#### Step 10. Let Agent Optimizer try instruction changes

Start from the best version so far: the **Best so far** column in the last row of the climb table. After Act 3 that's usually v1:

```bash
# zsh/bash
bash scripts/10-optimize.sh submit --from-label v1
```

```powershell
# PowerShell
pwsh -File scripts/10-optimize.ps1 submit -FromLabel v1
```

The optimizer proposes four instruction changes and tries each on the **24 practice questions** (8 per level), never on the testing questions. That keeps the testing questions a fair final check. It grades each candidate with the same locked scorecard, so its suggestions aim at the same dimensions step 07 measures.

The script writes the optimization request to `src/agent/.eval-practice/request.yaml`, which git ignores. The request names `instructions` as the only thing to change, pins the agent version you chose, and starts from that version's instructions and model; the scorecard, the judge, and the number of candidates come from `src/agent/eval.yaml`. The optimizer doesn't read `eval.yaml` itself.

The script records the job; check it once, or keep checking until it finishes:

```bash
# zsh/bash
bash scripts/10-optimize.sh status
bash scripts/10-optimize.sh status --watch
```

```powershell
# PowerShell
pwsh -File scripts/10-optimize.ps1 status
pwsh -File scripts/10-optimize.ps1 status -Watch
```

The job runs in Foundry, so you can close the terminal and come back. You'll also find it in Foundry under **contoso-travel → Optimize**.

> 💬 **Ask Copilot (optional):** *"Here's the output of `10-optimize status`: [paste]. Compare the candidates with the baseline: which one gained most, what did each cost in tokens and time, and is any gain small enough to be noise?"*

### Review, retest, and decide

1. Open the optimizer job in Foundry, or read the `status` output: four candidates, each with a practice score.

   > **The optimizer will recommend a shortcut, and we take a different path on purpose.** It stars its best candidate and suggests `azd ai agent optimize apply --candidate <ID>` followed by `azd deploy`. Foundry also shows a **Deploy best candidate** button. Both put the candidate straight into a new version. We don't use them, for three reasons:
   >
   > - **A practice score isn't proof.** The star is based on the practice questions. We want the candidate scored on the 24 testing questions, alongside v1 and v2, before anyone decides.
   > - **Nothing should go live by accident.** Our scripts deploy the candidate as a labeled version (v3) and keep the portal on whatever version it was using.
   > - **A plain `azd deploy` would use the wrong instructions.** Each version reads its instructions from a config folder. A plain `azd deploy` would still point at v1's folder and rebuild the portal too. `11-promote deploy` points at the candidate's folder for that one deploy, then switches back.
   >
   > We still use the same `optimize apply` command to download the candidate's files. Only the deploy step is different. Foundry still tracks it: the optimizer job page shows **"Promoted: v<N>"** and links the new version back to the run. In Foundry, "promoted" means *became a version*, not *went live*.

2. Pick the candidate you trust and download it:

   ```bash
   # zsh/bash
   bash scripts/10-optimize.sh apply --candidate <candidate-id>
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/10-optimize.ps1 apply -Candidate <candidate-id>
   ```

   Open `src/agent/.agent_configs/<candidate-id>/instructions.md` next to `src/agent/.agent_configs/baseline/instructions.md` and go through what changed. Ask yourself: does this make sense for Contoso? Would I sign off on this? A good check: **which Insights findings does this change address?**

   > 💬 **Ask Copilot (optional):** *"Compare `src/agent/.agent_configs/<candidate-id>/instructions.md` with `src/agent/.agent_configs/baseline/instructions.md`. List what changed, which findings in `.azure/<env>/insights/findings.json` each change addresses, which findings are still open, and whether any examples were copied from the practice questions."*
3. Turn it into **v3** and retest it on the testing questions:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh deploy --candidate <candidate-id>
   bash scripts/07-score.sh run --label v3
   bash scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 deploy -Candidate <candidate-id>
   pwsh -File scripts/07-score.ps1 run -Label v3
   pwsh -File scripts/07-score.ps1 compare
   ```

4. Decide. If the climb table calls v3 the **new best** (up, with the policy dimensions held), put it live:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh go-live --label v3
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 go-live -Label v3
   ```

   If not, keep what you have. That's the system working, not failing.

   > 💬 **Ask Copilot (optional):** *"Compare v3 with the version it started from in this `compare` output: [paste]. Compare the practice gain from the optimizer with the testing gain. Did the policy dimensions hold? Should v3 go live?"*

5. **Optional: put the improved instructions back on Model Router (v3-router).** If Model Router was cheaper but weaker in Act 3, the weakness may have been the instructions, not the router. Now that v3 has better instructions, try them on Model Router. It's one change from v3, the model:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh router
   bash scripts/07-score.sh run --label v3-router
   bash scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 router
   pwsh -File scripts/07-score.ps1 run -Label v3-router
   pwsh -File scripts/07-score.ps1 compare
   ```

   If v3-router keeps v3's quality at a lower cost, that's the best of both levers: better instructions *and* a cheaper model mix.

   If you optimized from v2, v3 already runs on Model Router, so there's nothing to change: skip this step. The `router` command says so and stops without deploying anything.

   The `router` command finishes by pointing the portal back at the version that was live before. Run it once, in one terminal. If it stops early (for example, with `DeploymentActive` because another deploy is still running), put the live version back yourself before scoring:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh go-live --label <the label that was live>
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 go-live -Label <the label that was live>
   ```

   The smoke test question doesn't give a departure date, so "no lead-time rule returned" is a normal answer there, not a failure.

6. **Optional: check with Insights again.** The scorecard tells you *how much* better v3 is. Insights tells you *which problems went away*. Ask v3 the exploring questions once, then run a short Insights scan over just those traces:

   ```bash
   # zsh/bash
   bash scripts/04-run-questions.sh --label v3 --repeats 1 --parallel 3
   bash scripts/05-insights.sh --label v3 --lookback-hours 1
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/04-run-questions.ps1 -Label v3 -Repeats 1 -Parallel 3
   pwsh -File scripts/05-insights.ps1 -Label v3 -LookbackHours 1
   ```

   Start the scan right after the questions finish, so the 1-hour window holds only v3's traces. Findings save to `findings-v3.json`, next to v1's. Compare the two lists: which findings disappeared, which shrank, which remain. One pass is enough here; Insights was the most expensive step in our run.

   Insights keeps the old findings listed and adds new ones, so compare the **new** findings, as a share of traces (36 now against 108 before).

   > 💬 **Ask Copilot (optional):** *"Compare `.azure/<env>/insights/findings-v3.json` with `findings.json` by share of traces. Which findings are gone, which shrank, which are still there, and which are new? Which remaining ones need an instruction change, and which need a code or tool change?"*

7. **Fix the tools (v3-tools).** Instructions can only do so much. Look at what the traces and the Insights findings say about the tools: prices without a currency, searches that come back empty because the agent guessed a code the fixtures don't use, a connection the agent can't check, trip lengths it has to work out on its own. **Toolset 2** in [`src/agent/ContosoTravel.Agent.Tools/`](../src/agent/ContosoTravel.Agent.Tools/) fixes those: every price carries its currency, a search for an unknown place says so and lists the places the fixtures know, `check_connection` checks a layover, and itineraries and bookings count hotel nights and car days. The policy checks are the same in both toolsets. Build v3 again with only the tools changed, and score it:

   ```bash
   # zsh/bash
   bash scripts/11-promote.sh tools
   bash scripts/07-score.sh run --label v3-tools
   bash scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/11-promote.ps1 tools
   pwsh -File scripts/07-score.ps1 run -Label v3-tools
   pwsh -File scripts/07-score.ps1 compare
   ```

   Versions already built keep the toolset they were deployed with, so earlier scores stay valid. If v3-tools holds up, it's also the better fine-tuning teacher (step 8 with `--teacher-label v3-tools`, or `-TeacherLabel v3-tools` in PowerShell). Want to add a tool fix of your own? Change toolset 2 in `ContosoTools.cs` before you run `tools`, and run `dotnet test --solution ContosoTravel.slnx` first; once v3-tools exists, `tools` reuses it.

   > 💬 **Ask Copilot (optional):** *"Compare toolset 1 and toolset 2 in `src/agent/ContosoTravel.Agent.Tools/ContosoTools.cs`. Which findings in `.azure/<env>/insights/findings.json` and which answers in `.azure/<env>/questions/` does each difference address?"*

8. **Climb again (v4).** Run the optimizer a second time, from the best version so far (often v3-tools). It starts a new job; the first round's files stay under `.azure/<env>/optimizer/runs/`. Review the candidates the same way, then deploy the one you trust as **v4**. It keeps the toolset of the version it started from:

   ```bash
   # zsh/bash
   bash scripts/10-optimize.sh submit --from-label v3-tools
   bash scripts/10-optimize.sh status --watch
   bash scripts/10-optimize.sh apply --candidate <candidate-id>
   bash scripts/11-promote.sh deploy --candidate <candidate-id> --label v4
   bash scripts/07-score.sh run --label v4
   bash scripts/07-score.sh compare
   ```

   ```powershell
   # PowerShell
   pwsh -File scripts/10-optimize.ps1 submit -FromLabel v3-tools
   pwsh -File scripts/10-optimize.ps1 status -Watch
   pwsh -File scripts/10-optimize.ps1 apply -Candidate <candidate-id>
   pwsh -File scripts/11-promote.ps1 deploy -Candidate <candidate-id> -Label v4
   pwsh -File scripts/07-score.ps1 run -Label v4
   pwsh -File scripts/07-score.ps1 compare
   ```

   A second round usually gains less than the first: the easy wins are taken. A flat v4 is a fine ending; the staircase shows where the climb leveled off.

---

## Close: the punchline

Bring it back to the three people from [the story](#the-story-in-one-minute):

- **Krystal** gets a concierge that keeps the policy decisions right, because no version goes live unless those decisions hold.
- **Andre** gets numbers he can defend: quality, speed, and cost, measured the same way for every version.
- **Lydia** gets a process, not a one-off fix. When a new model ships next month, she takes one more step up the same hill.

> **The punchline:** You didn't come here to learn which model won today. That will change. You came to learn the climb: know where you stand, take one step, measure it the same way, keep it only if it goes up, and let automation take more steps while a person decides. That's the playbook.

Your results will differ from run to run. Here's what each outcome means:

| What your scores show | What it means |
|---|---|
| v2 (Model Router) went up | "Letting the router pick the model helped on this workload. One step, kept." |
| v2-alt went up, or held quality at lower cost | "A smaller model taught from our best answers kept up. Andre likes this one." |
| Both went down | "Two steps, both down. We stay on v1 and we *know* why. That's the fog clearing." |
| v3 went up | "The optimizer found a better step, and we checked it before trusting it." |
| v3 didn't beat what we had | "A higher practice score didn't hold on new questions. That's exactly why a person retests before going live." |
| v3-router went down | "Two good ideas don't automatically stack. Instructions tuned for one model need retesting on another." |
| v3-tools went up | "The traces showed the agent working around our tools. We fixed the tools, changed nothing else, and went up." |
| v4 went up again | "A second round from the new best version found more. Each step started where the last one ended." |
| v4 came out flat | "The second round found nothing the first hadn't. The climb leveled off, and the numbers tell us so." |
| A step looked better but came out flat | "The average went up a little, but inside the wobble. We didn't move on a coin toss." |
| The teacher's answers failed review | "Fine-tuning would have copied the teacher's workarounds. The review showed us the tools to fix first." |

Every row is a good ending. The only bad ending is skipping the measurement.

> 💬 **Ask Copilot (optional):** *"Using my final `compare` output [paste], the staircase in `.azure/<env>/scores/climb.svg`, and the Insights findings in `.azure/<env>/insights/`, draft a two-minute closing for Krystal, Andre, and Lydia. Tell the climb in order: where we started, each step and what it taught us, and where we ended up."*

---

## Clean up

```bash
# zsh/bash
bash scripts/12-teardown.sh
```

```powershell
# PowerShell
pwsh -File scripts/12-teardown.ps1
```

It shows the subscription, the environment, and the resource group, asks you to type the group's full name, and then asks once more before it runs `azd down --force --purge`. Before azd deletes anything, the `predown` hook deletes every model deployment, because Azure won't delete a Foundry account that still has one. Azure can take up to an hour to delete the resource group. When it's gone, the script prints `Deleted and purged rg-contoso-travel-NNNNNN.`

> [!NOTE]
> **The Foundry account can stay behind (November 2026).** Azure can refuse to delete a Foundry account with its default project. If the script verifies that only Foundry accounts/projects remain and their model deployments are gone, it can report **limited success** (exit 0), provided azd succeeded or reported the recognized default-project timeout. The resource group and listed resources still exist and may incur costs, including hosted-agent usage. Check Azure billing and retry cleanup later. Other failures or failed checks remain failures. azd output appears after it finishes. See [troubleshooting](../docs/troubleshooting.md#teardown-leaves-the-foundry-account-and-its-project).

---

## If something goes wrong

| What you see | What to do |
|---|---|
| Setup stops partway | Rerun the resume command it prints: `bash scripts/02-setup.sh --suffix NNNNNN` or `pwsh -File scripts/02-setup.ps1 -Suffix NNNNNN`. |
| Step 2 says a model is missing | Rerun setup with the same suffix; it fills in what's missing. |
| A `.ps1` script stops with a `#requires` error | You started it from Windows PowerShell 5.1 or an older PowerShell 7. Install PowerShell 7.6 or later and run it with `pwsh -File`; see [`scripts/README.md`](../scripts/README.md#shells). |
| `scripts/01-validate` names a tool that is missing or too old | Install or upgrade the tool it names, with the command it prints, then run it again. |
| Insights can't start | Rerun step 2, make sure step 3 ran recently, then try step 4 with `--lookback-hours 6` (PowerShell: `-LookbackHours 6`). |
| A step says a label "has not been built yet" | Run the step that builds it (see [The versions you'll build](#the-versions-youll-build)). |
| Rate-limit errors while asking questions | Wait a minute and rerun; each run saves its own time window, so partial runs don't get mixed in. |
| The portal shows the wrong version | Run `11-promote go-live` with the label you want (`--label` or `-Label`), then start a new conversation. |
| Fine-tuning fails with "contains invalid schema" | See the "Good to know" note in step 8. |
| Teardown reports limited success or exits with code 6 | See [Clean up](#clean-up), inspect the output and check Azure billing; retry cleanup later. |

> 💬 **Ask Copilot (optional):** *"This command failed: [paste the command and output]. What went wrong, and what's the safest next step? Check `docs/troubleshooting.md` first."*

More detail is in [`docs/troubleshooting.md`](../docs/troubleshooting.md).

---

## Where things live

| Folder | What's there |
|---|---|
| [`scripts/`](../scripts/README.md) | The numbered steps, in order, as bash and PowerShell scripts. |
| [`infra/`](../infra/README.md) | The Bicep that `azd up` deploys, the models, who gets which role, and the azd hooks. |
| [`data/`](../data/README.md) | Fixtures, the three question sets, scorecard guidance, and fine-tuning review rules. |
| [`src/agent/`](../src/agent/README.md) | The concierge, a .NET hosted agent, and its per-version configs. |
| [`src/web/`](../src/web/README.md) | The portal, a Blazor web app. |
| [`src/scripts/`](../src/scripts/README.md) | The .NET apps the numbered steps call. |
| [`docs/`](../docs/README.md) | The full story, technology status, and troubleshooting. |
