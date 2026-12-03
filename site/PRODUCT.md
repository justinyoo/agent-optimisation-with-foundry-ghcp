# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

- **Primary: workshop participants.** Developers and AI engineers running the hands-on lab "Optimize agents with Microsoft Foundry and GitHub Copilot". They read the guide on a laptop next to a terminal (zsh/bash or PowerShell 7) and GitHub Copilot, follow it step by step, copy commands, and paste results back to Copilot, often across hours with long cloud waits. They read English or Korean.
- **Secondary: facilitators.** They prepare the environment ahead of time, show the portal and Foundry on a large screen, and read the "Say this" lines aloud.

## Product Purpose

A readable website for the workshop's four Markdown documents and their Korean translations: the start page (`README.md`), the participant guide (`instructions/README.md`), the facilitator notes (`instructions/facilitator-notes.md`), and troubleshooting (`docs/troubleshooting.md`), each with a `*.ko.md` twin. The Markdown in the repository stays the only source: the site renders it in place and never moves, copies, or edits it.

Success means a reader always knows which act and step they are on, copies the exact command for their shell, and switches between English and Korean without losing their place.

## Positioning

The workshop teaches a hill-climbing loop for AI agents: know where you stand, change one thing, measure it with the same locked scorecard, keep it only if it clearly goes up, and let a person decide what goes live. The site is the participant's companion on that climb, not a product or marketing site.

## Operating Context

- Read on participants' laptops beside a terminal, and on a projector or large screen during the facilitated session; both matter equally.
- English is the default; Korean is offered through a language picker.
- Every step shows two commands, one for zsh/bash and one for PowerShell 7, in adjacent code blocks that start with `# zsh/bash` and `# PowerShell`.
- Optional "💬 Ask Copilot" prompts help participants interpret each step's output.
- Long waits (Insights about 15 minutes, scoring 15 to 20 minutes per version) mean readers leave and come back to the page.

## Capabilities and Constraints

- Source Markdown is GitHub-flavored: alerts (`> [!NOTE]`, `> [!IMPORTANT]`), labeled blockquotes ("Tip", "Say this", "Spotlight"), many tables, fenced code, headings with emoji whose anchors follow GitHub's slugs, and relative links to other repository files.
- Built as a static Astro site that reads the Markdown from its current paths.
- Hosted on GitHub Pages from `.github/workflows/site.yml`, with short slugs: `/`, `/guide/`, `/facilitator/`, and `/troubleshooting/`, and the Korean pages under `/ko/`.

## Brand Commitments

- No visual brand exists. "Contoso" and "Contoso Travel" are fictional names from the storyline.
- Per the README's Trademarks section, the site must not use Microsoft or GitHub logos in a way that causes confusion or implies sponsorship.

## Evidence on Hand

- The eight Markdown files above and `instructions/img/HERO-01.png`, a screenshot of the Travel Concierge Portal.
- There are no testimonials, metrics, customer names, or logos to show; do not fabricate them.

## Product Principles

1. The Markdown is the single source of truth; the site never forks content.
2. Orientation first: which act and step am I on, and what comes next.
3. Commands are exact and copyable for the reader's own shell.
4. English and Korean are equal citizens; English is only the default.
5. Readable up close on a laptop and from the back of a room on a projector.

## Accessibility & Inclusion

- High contrast and scalable type that survive a projector.
- Keyboard- and screen-reader-friendly language picker, shell tabs, and copy buttons, with visible focus and respect for reduced motion.
- Korean text breaks between words (`word-break: keep-all`).
