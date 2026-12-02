# Docs

> Reference material supporting the attendee and presenter workflows. This is useful reading only if you plan to reproduce the demos from scratch (note: your outcomes may vary).

| Document | Purpose |
|---|---|
| [`session-source-of-truth.md`](session-source-of-truth.md) | The four-act story, the rules that keep comparisons fair, and what each demo shows. |
| [`technology-status.md`](technology-status.md) | Date-stamped lifecycle status of the Foundry and Copilot capabilities, the models, and the verified toolchain and package versions. |
| [`troubleshooting.md`](troubleshooting.md) | Verified failure modes and fixes: shells and tools, provisioning and image builds, Agent Insights prerequisites, RBAC scope guidance, and teardown. |
| [`session-experiment.md`](session-experiment.md) | Sanitized results of walkthroughs: two .NET pilots of the current climb, and an earlier Python walkthrough with its optimizer candidates and fine-tuning observations. |

> **Where you are:** `docs/` contains supporting context and troubleshooting. Start with the workshop instructions and return here when you need deeper reference material.

The core folders to know are:

1. **Reproduce the demo** - follow [`../instructions/`](../instructions/README.md).
2. **Set up infrastructure and RBAC** - run the numbered steps under [`../scripts/`](../scripts/README.md) in bash or PowerShell; [`../infra/`](../infra/README.md) describes what they deploy and who gets which role.
3. **See what the agent is asked** - read the question sets and fixtures under [`../data/`](../data/README.md).
