# Session source of truth

This is the working source of truth for delivering the session. It is based on:

- The session deck (PDF), especially the outline, demo transitions after slides 15, 29, and 35, and the closing principles.
- [Ship agents faster with expanded model choice, voice agents, and continuous optimization](https://azure.microsoft.com/en-us/blog/ship-agents-faster-with-expanded-model-choice-voice-agents-and-continuous-optimization/), especially "Turn production evidence into continuous improvement."

## The story

Contoso has one travel concierge and three people who define success:

- **Krystal, the traveler:** useful, policy-compliant travel help.
- **Andre, the CFO:** quality he can defend, at a cost and speed he can live with.
- **Lydia, the architect:** an improvement process that keeps up as models and requirements change.

The session follows four acts:

| Act | Question | What we do | Product moments |
|---|---|---|---|
| 1. Make it work | Can we ship it? | Build and deploy the concierge on one frontier model (`gpt-5.4`) with day-one instructions and the original tools (toolset 1). This is **v1**. | GitHub Copilot, Foundry skills, Hosted Agents |
| 2. Understand where it struggles | Where does it go wrong, and why? | Ask v1 the exploring questions several times, read the traces, and let Insights group the patterns. | Traces, Agent Insights |
| 3. Make it better | Is a change actually better? | Score v1 with the locked scorecard on testing questions it has never seen, and see Rubric Evaluator draft a scorecard from the traces. Change one thing at a time: Model Router (**v2**), optionally a fine-tuned smaller model (**v2-alt**). Keep what clearly helps. | Evaluations, Model Router, fine-tuning |
| 4. Make it scale | Can we keep improving without doing it all by hand? | Let Agent Optimizer propose instruction changes from the best version so far. A person reviews them and retests the one they trust (**v3**). Fix the tools the traces pointed at (**v3-tools**), then run the optimizer again (**v4**). Every step is retested on the testing questions, and a person decides what goes live. | Agent Optimizer |

"Scale" means scaling the improvement process, not traffic.

Underneath all four acts is one loop: **observe → understand → measure → change one thing → retest → decide → repeat**. Production is where improvement starts, not where it ends.

## Rules that keep the comparison fair

1. **Separate the questions.** Exploring questions are for learning, training questions are for teaching, and testing questions are for grading. They never share a question, and the testing set uses scenarios (cities, receipts) that appear nowhere else. [`src/scripts/validate-questions.cs`](../src/scripts/validate-questions.cs) enforces this.
2. **Grade with a reviewed, locked scorecard.** [`data/scorecard.json`](../data/scorecard.json) was reviewed against v1's traces and the Insights findings and stays the same in every environment, so scores from different runs mean the same thing. Rubric Evaluator also drafts a scorecard from v1's own traces, the agent, the exploring questions, and the Insights findings in every run; a person compares the draft with the locked one.
3. **Use the same test for every version.** Same 24 testing questions, same scorecard version (the one [`src/agent/eval.yaml`](../src/agent/eval.yaml) pins), same judge (`gpt-5.4-mini`), same pass threshold (0.7). If any of these change, rescore every version.
4. **Ask more than once, and don't move on noise.** Questions run three times in steps 04 and 07, so one noisy answer does not decide anything. A version becomes the best so far only when the 95% interval of its paired difference from the current best is above zero and no policy dimension went down.
5. **Change one thing per version.** v2 changes only the model. v2-alt changes only the model, to a smaller one trained on reviewed v1 answers. v3 and v4 change only the instructions. v3-tools changes only the tools, from toolset 1 to toolset 2.
6. **Report quality, speed, and cost separately.** A faster or cheaper version is only better if it keeps the policy decisions right. `07-score compare` shows the cost per answer next to the climb.
7. **A person decides.** Nothing goes live without a human choosing it with step 11 `go-live` (`bash scripts/11-promote.sh go-live --label <label>` or `pwsh -File scripts/11-promote.ps1 go-live -Label <label>`).

## Demo 1: Make it work, and see where it struggles

**After slide 15.**

- GitHub Copilot, with Foundry skills and the Microsoft Learn MCP server, builds, deploys, and tests the hosted concierge.
- One frontier model serves every job.
- v1 starts from day-one instructions: use the tools, check policy, keep bookings dry runs, answer briefly. The four portal scenarios show that the happy path works:
  - **BLOCK** is refused with a CT-11 citation.
  - **EVIDENCE** converts the receipt correctly.
  - **HERO** plans a compliant Paris trip and usually completes the dry-run booking.
  - **ACCESS** finds the accessible hotel and car but no flight fits the time window.
- Everyday questions show where it falls short: about four in ten of v1's exploring answers skip the policy check, and the portal's banner, worked out from the tool results, says "Not confirmed."
- Steps 04 and 05 turn many runs into traces and Insights findings. In earlier runs, Insights found two patterns: v1 treated "nothing was blocked" as proof of compliance, and it presented incomplete results as facts. Exact wording varies between runs, so report what your run shows.

## Demo 2: Make it better

**After slide 29.**

- Show the scorecard Rubric Evaluator drafted from v1's traces (step 06) next to the locked scorecard. Read the dimensions aloud; they should sound like Contoso's needs, not generic quality.
- Show v1's score on the testing questions (step 07).
- Live lever: **v2, Model Router**. Same instructions; the router picks a model per request.
- Reference lever: **v2-alt, fine-tuned student**. A smaller model trained on reviewed v1 answers to the training questions. Run it before the session; show the result.
- Compare with step 07 `compare`: the climb table and the staircase chart. Keep the version that clearly goes up and keeps the policy decisions right at an acceptable speed and cost. Keeping v1 is a valid outcome.

## Demo 3: Make it scale

**After slide 35.**

- Run Agent Optimizer from the best version so far. It practices on the 24 practice questions only, never the testing set.
- Show the four candidates and what each one changed.
- A person reads the candidates, picks one, and turns it into v3 (step 11 `deploy`).
- Retest v3 on the testing questions (step 07). Only then decide whether it goes live.
- Fix the tools: v3's instructions and model with toolset 2 (step 11 `tools`, **v3-tools**), retested the same way.
- Climb again: a second optimizer round from the best version so far, reviewed and deployed as **v4**, retested the same way. The staircase chart shows the whole climb.

The optimizer's own practice scores are hints for review, not results. The only comparable numbers come from step 07.

## Delivery

- Prepare recordings or a live walkthrough for each demo against the current .NET implementation.
- Insights wording, routing choices, scores, training results, and optimizer candidates vary between runs. Report what you measured; never force a canonical outcome.
- Edit out idle cloud time, but never fake continuity or results.
- Target edited lengths: Demo 1 four minutes, Demo 2 six minutes, Demo 3 five minutes.

## Copilot recording prompt

Use GitHub Copilot Agent mode in VS Code from a clean checkpoint, with the Microsoft Learn MCP server enabled. Copilot must pause before creating, deploying, or deleting cloud resources. A new recording follows the .NET stack below.

```text
Build the "Make it work" checkpoint for the Contoso Travel concierge.

Read the repository's Demo 1 brief, architecture guidance, fixture
documentation, and acceptance criteria before changing files. Use the
Microsoft Learn MCP server to verify all Microsoft Foundry SDK, CLI,
hosting, tracing, and deployment choices against current official
documentation.

Follow the current Microsoft Foundry hosted-agent golden path:
- .NET 11
- Responses protocol
- Agent Framework
- Azure Developer CLI with the azure.ai.agents extension
- Microsoft Foundry hosted agent named contoso-travel, in container mode
- a Blazor web app that calls the hosted agent through the Foundry
  project's agent endpoint
- built-in trace instrumentation connected to Application Insights

Build only the baseline "Make it work" experience:
- one verified frontier model for all tasks
- deterministic Contoso travel fixtures and tools
- travel policy enforced as a hard gate
- the Krystal hero request and one noncompliant request
- one external, version-controlled agent instruction source
- reproducible setup and teardown using a new randomly named resource
   group: rg-contoso-travel-<number>

Never access or modify any other resource group.

First inspect the repository, verify the applicable Foundry quickstarts,
propose the implementation plan and expected files, and stop for review.
Do not provision, deploy, delete, or modify Azure resources until I
explicitly approve that checkpoint.
```

## Session objectives

By the end of the breakout, attendees can:

- Build, deploy, and observe a Microsoft Foundry hosted agent using GitHub Copilot.
- Define what good looks like from real traces and measure versions fairly across quality, speed, and cost.
- Run and automate an improvement loop across models and instructions, with a person deciding what goes live.

## Attendee path

The self-paced path needs Microsoft Foundry in an Azure subscription. There is no local mock.

- **Core:** steps 01–07 and 12. Build v1, study it, score it, clean up.
- **Further:** steps 08–11. Model Router, fine-tuning, and Agent Optimizer, when your subscription, quota, time, and budget allow.

### Prerequisites

- Azure subscription with billing, and permission to create a resource group, deploy resources, and assign roles.
- `eastus2`, or another region that has every model in [`infra/README.md`](../infra/README.md#models-and-capacity) with enough quota. Preflight checks this.
- GitHub Codespaces or the Dev Container. It includes the .NET 11 SDK, Azure CLI with Bicep, the Azure Developer CLI and its extensions, the GitHub CLI, and PowerShell 7. The same tools installed locally work too; on Windows, the scripts need PowerShell 7.6 or later.
- GitHub Copilot and the Microsoft Learn MCP server, to rebuild the recorded Copilot workflow.
- Agent Optimizer in the target project. It's generally available, so no preview sign-up is needed.
- A commitment to run step 12 when finished.

### Safety

- Setup creates a new `rg-contoso-travel-<number>` resource group; teardown deletes only that group, after two confirmations. Azure can leave the group's Foundry account and its default project behind; check the remaining resources and potential charges as described in [troubleshooting](troubleshooting.md#teardown-leaves-the-foundry-account-and-its-project).
- The scripts refuse every other resource group.
- Private outputs (answers, traces, review sheets, job IDs, scores) stay under the ignored `.azure/<environment>/` folder. Do not commit them.

## Repository principles

- `data/` holds `fixtures/`, `questions/`, and small JSON files: the portal prompts, the locked scorecard, the scorecard guidance, the model prices, and the fine-tuning review rules.
- The numbered steps in `scripts/` are the single workflow, each as a bash and a PowerShell script. Everything they call lives in `src/`.
- The agent and portal images copy `data/fixtures/` as it is; no generated copy is tracked.
- Attendee guidance lives in `instructions/`, and reference material in `docs/`.
- Follow the latest Microsoft Foundry quickstarts for SDKs, tooling, deployment, evaluation, optimization, tracing, and cleanup.

## Remaining delivery work

- Run the full flow end to end in `eastus2` and record the three demo segments.
- Review every screenshot for personal information before committing it.
- Add the public deck and recording URLs when available.
- Run the final publication checklist and remove template-only tooling last.
