# Docs

> Reference material supporting the attendee and presenter workflows. This is useful reading only if you plan to reproduce the demos from scratch (note: your outcomes may vary).

| Document | Purpose |
|---|---|
| [`session-source-of-truth.md`](session-source-of-truth.md) | The four-act story, the rules that keep comparisons fair, and what each demo shows. |
| [`technology-status.md`](technology-status.md) | Date-stamped lifecycle status of the Foundry and Copilot capabilities, the models, and the verified toolchain and package versions. |
| [`troubleshooting.md`](troubleshooting.md) | Verified failure modes and fixes: shells and tools, provisioning and image builds, Agent Insights prerequisites, RBAC scope guidance, and teardown. |
| [`session-experiment.md`](session-experiment.md) | Sanitized results, optimizer candidates, and fine-tuning observations from one walkthrough. |

> **Where you are:** `docs/` contains supporting context and troubleshooting. Speakers should start in [`delivery-resources/`](../delivery-resources/README.md), choose the recorded-demo or live-reproduction path, and return here when they need deeper reference material.

The core folders to know are:

1. **Deliver the session** - start under [`../delivery-resources/`](../delivery-resources/README.md).
2. **Reproduce the demo** - follow [`../instructions/`](../instructions/README.md).
3. **Set up infrastructure and RBAC** - run the numbered steps under [`../scripts/`](../scripts/README.md) in bash or PowerShell; [`../infra/`](../infra/README.md) describes what they deploy and who gets which role.
4. **See what the agent is asked** - read the question sets and fixtures under [`../data/`](../data/README.md).
