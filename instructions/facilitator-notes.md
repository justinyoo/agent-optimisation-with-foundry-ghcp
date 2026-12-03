🌐 **English** | [한국어](facilitator-notes.ko.md)

# Facilitator notes

These notes are for the facilitator who leads the workshop for a group. Participants follow the [participant guide](README.md), which has every step, command, and explanation. These notes add only what the facilitator needs: what to run ahead of time, what to show on screen in each act, and what to say.

## What to do ahead of time

Most steps involve waiting on the cloud. Do them the day before, so that during the workshop you can focus on the story.

| When | Steps | Result |
|---|---|---|
| **The day before** | 01 → 08 (09 if you show fine-tuning) | v1 and v2 built and scored; traces, Insights findings, and both scorecards ready. Submit fine-tuning early: in our run the job waited about an hour for GPUs before a 16-minute training. |
| **A few hours before** | 10 → 11 → 07, then 11 `tools` → 07, then 10 again | v3 and v3-tools scored, and the second optimizer round's candidates waiting for review |
| **During the workshop** | The portal, Foundry, `07-score compare`, `10-optimize status`, `11-promote` | You show and explain; nothing long-running |
| **After** | 12 | Everything deleted |

The step numbers in the table are the numbers of the scripts in [`scripts/`](../scripts/README.md). The participant guide has their commands for bash and PowerShell.

## Throughout the workshop

- Name the four Foundry features out loud when they appear. See [Four Foundry features take center stage](README.md#four-foundry-features-take-center-stage).
- Come back to [the hill-climbing idea](README.md#the-big-idea-hill-climbing) in every act.

## Act 1: Make it work

Show the portal as described in [Try the portal](README.md#try-the-portal), then close the act:

> **Say this:** "It works. We're on the hill. But does it work *every* time, and do we know *why* when it doesn't? One run can't tell us. Let's ask it a lot of questions."

## Act 2: Understand where it struggles

Participants read the same results in [Read the traces and findings](README.md#read-the-traces-and-findings).

1. In Foundry, open **contoso-travel → Traces**. Pick one HERO trace and walk through it: the tool calls, the policy check, the booking attempt, and what came back.
2. Open **Insights**. Read the findings aloud and point out how many traces each one covers.

   Your wording may differ. Report what *your* run found.
3. Show the summary from step 3 (`.azure/<env>/questions/exploring-v1-*.md`): how speed and tokens grow from easy to hard questions.

> **Say this:** "Now we know *where* it struggles, so we know which directions might be uphill. But before we take a step, we need an altimeter: a way to tell whether a change actually helped."

## Act 3: Make it better

Participants read the same results in [Read the results](README.md#read-the-results).

1. Show the **Rubric Evaluator** in Foundry (**Evaluations → Evaluators**): `contoso-travel-scorecard-draft` next to `contoso-travel-scorecard`. Walk through the draft's dimensions, point out which ones trace back to an Insights finding rather than a generic template, and compare them with the locked scorecard that does the grading.
2. Show v1's score on the testing questions. Explain that the testing questions are new to every version.
3. Show the **Model Router** deployment in Foundry (**Models → `model-router`**) and explain v2 (one change: the model). Then v2-alt (one change: a smaller, trained model).
4. Show the climb table and the staircase chart, and talk through them:
   - **Up** means the whole 95% interval is above zero. A difference inside the wobble is **flat**, however good it looks.
   - **Better quality** is only better if the policy decisions stay right. Check the policy column and the weakest area.
   - **Faster or cheaper** is a win only when quality holds.
   - **Keeping v1** is a perfectly good outcome.

   Then **tell it as a climb**: put v1's score on the board as "where we stand," then show v2 and v2-alt as two possible steps. Say which one went up, which one went down, and what that teaches you. A step that went down is still useful: you now know not to go that way for this workload.
5. When you've picked a version, switch the portal to it with `11-promote go-live`, as in item 5 of [Read the results](README.md#read-the-results).

> **Say this:** "We just did one step of hill climbing by hand. We knew where we stood, took one step at a time, measured with the same instrument, and kept only what went up. It works, but every step took us a lot of effort. What if we could take more steps, faster, without giving up control?"

## Act 4: Make it scale

Participants follow the same flow in [Review, retest, and decide](README.md#review-retest-and-decide).

1. Show the optimizer job in Foundry, or the `status` output: four candidates, each with a practice score.
2. After you download the candidate you trust, open `src/agent/.agent_configs/<candidate-id>/instructions.md` next to `src/agent/.agent_configs/baseline/instructions.md` and talk through what changed. Ask out loud: does this make sense for Contoso? Would I sign off on this? A good check: **which Insights findings does this change address?**

> **Say this:** "This is the same climb, automated. The optimizer proposes the steps and tests them on practice questions. We check each one with the same altimeter, the testing questions, before we move. The optimizer does the trying. A person does the deciding."

## Close

Wrap up by bringing it back to the three people from the start: Krystal, Andre, and Lydia, as in [Close: the punchline](README.md#close-the-punchline). Then deliver the line:

> **Say this:** "You didn't come here to learn which model won today. That will change. You came to learn the climb: know where you stand, take one step, measure it the same way, keep it only if it goes up, and let automation take more steps while a person decides. That's the playbook."

Your results will differ from run to run. To tell the story whatever happens, use the outcome table in [Close: the punchline](README.md#close-the-punchline).
