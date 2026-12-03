# Workshop website

The website renders the workshop guides from their Markdown, where it already lives in the repository. Nothing in this folder copies or edits that Markdown.

| Page | English source and path | Korean source and path |
|---|---|---|
| Start | [`README.md`](../README.md), `/` | [`README.ko.md`](../README.ko.md), `/ko/` |
| Participant guide | [`instructions/README.md`](../instructions/README.md), `/guide/` | [`instructions/README.ko.md`](../instructions/README.ko.md), `/ko/guide/` |
| Facilitator notes | [`instructions/facilitator-notes.md`](../instructions/facilitator-notes.md), `/facilitator/` | [`instructions/facilitator-notes.ko.md`](../instructions/facilitator-notes.ko.md), `/ko/facilitator/` |
| Troubleshooting | [`docs/troubleshooting.md`](../docs/troubleshooting.md), `/troubleshooting/` | [`docs/troubleshooting.ko.md`](../docs/troubleshooting.ko.md), `/ko/troubleshooting/` |

English is the default; the language picker in the header opens the same section in the other language. The site is published at <https://justinyoo.github.io/agent-optimisation-with-foundry-ghcp/>.

## Preview the site

You need Node.js 22.23.4 or later; [`.nvmrc`](.nvmrc) asks for the current LTS release. Run these commands from the repository root:

```bash
# zsh/bash
cd site
npm ci
npm run dev
```

```powershell
# PowerShell
Set-Location site
npm ci
npm run dev
```

Then open <http://localhost:4321>. Changes you save to any of the Markdown files above show up when the page reloads.

| Command | What it does |
|---|---|
| `npm run dev` | Serves the site at <http://localhost:4321>. |
| `npm test` | Tests the Markdown plugins. |
| `npm run check` | Type-checks the site. |
| `npm run build` | Builds the site into `dist/`. |
| `npm run check:links` | Checks every link, anchor, and asset in `dist/`, and that every GitHub link into this repository points at a file that exists. Run it after `npm run build`. |
| `npm run preview` | Serves the built site from `dist/`. |

`dev` and `build` rebuild the content from scratch each time, so a change to the plugins in `src/markdown/` always shows. After you change a plugin while `dev` is running, restart it.

## How the Markdown becomes pages

[`src/content.config.ts`](src/content.config.ts) loads the eight Markdown files from the repository root, and [`src/site.ts`](src/site.ts) maps each one to its page and language. [`src/markdown/rehype-workshop.ts`](src/markdown/rehype-workshop.ts) then reshapes each page. It first gives every heading the anchor GitHub gives it, so links that work on GitHub work on the site, and then:

- moves the title, and the bold subtitle line under it, into the page header, and drops the 🌐 language line, which the language picker replaces;
- turns links to the four pages into site links, and links to any other file in the repository into GitHub links;
- draws GitHub alerts (`> [!NOTE]`), labeled quotes such as **Tip**, **Spotlight**, and **Say this**, and 💬 **Ask Copilot** prompts with a copy button;
- puts each `bash` code block and the `powershell` block right after it into one pair of shell tabs;
- finds the act headings (`## Act 1: …`, `## 1막: …`) and step headings (`#### Step 1. …`, `#### 1단계. …`) that the route in the margin and the step checklist use.

So keep writing the Markdown for GitHub. The site relies on a few conventions the docs already follow:

- Keep the act and step heading formats.
- Follow each `bash` code block directly with its `powershell` block.
- Keep the headings of each English doc and its Korean translation in the same order. The language picker matches sections by their position.

The site stores the reader's shell, projector mode, and completed steps in the browser's local storage. Nothing is sent anywhere.

## Design

[`PRODUCT.md`](PRODUCT.md) describes who the site is for and what it must do, and [`DESIGN.md`](DESIGN.md) records the visual system: Swiss Modernism 2.0 drawn as a transit signage system, with the workshop as a route of acts and steps.

## Publish the site

[`.github/workflows/site.yml`](../.github/workflows/site.yml) builds and checks the site for every pull request that changes these pages or this folder. On `main` in this repository, it also publishes the site to GitHub Pages; repositories made from the template only build it. The first deployment needs GitHub Pages turned on, with **GitHub Actions** as the source: **Settings** → **Pages** → **Build and deployment** → **Source**.
