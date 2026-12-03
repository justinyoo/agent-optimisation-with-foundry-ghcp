import assert from 'node:assert/strict';
import { pathToFileURL, fileURLToPath } from 'node:url';
import path from 'node:path';
import { describe, it } from 'node:test';
import { createMarkdownProcessor } from '@astrojs/markdown-remark';
import { rehypeWorkshop, type WorkshopData } from './rehype-workshop.ts';

const repoRoot = fileURLToPath(new URL('../../..', import.meta.url));
const processor = await createMarkdownProcessor({
  smartypants: false,
  rehypePlugins: [[rehypeWorkshop, { repoRoot, base: '/', repoUrl: 'https://github.com/owner/repo', branch: 'main' }]],
});

async function render(repoPath: string, markdown: string): Promise<{ html: string; data: WorkshopData }> {
  const result = await processor.render(markdown, { fileURL: pathToFileURL(path.join(repoRoot, repoPath)) });
  return { html: result.code, data: result.metadata.frontmatter.workshop as WorkshopData };
}

const guide = `🌐 **English** | [한국어](README.ko.md)

# Optimize agents

**Participant guide**

This guide takes the concierge from "it works" to "we know it's better."

## 📋 Before you start

> [!IMPORTANT]
> These steps cost money. See [Clean up](#clean-up).

> 💬 **Ask Copilot (optional):** *"Summarize \`findings.json\`."*

---

## Act 1: Make it work

#### Step 7b (optional). Try Model Router

\`\`\`bash
# zsh/bash
./scripts/02-setup.sh
\`\`\`

\`\`\`powershell
# PowerShell
./scripts/02-setup.ps1
\`\`\`

| A | B |
|---|---|
| 1 | 2 |

See the [facilitator notes](facilitator-notes.md#close) and [the scripts](../scripts/README.md).

## Clean up
`;

describe('rehypeWorkshop', () => {
  it('moves the title and subtitle into page data and drops the language line', async () => {
    const { html, data } = await render('instructions/README.md', guide);
    assert.equal(data.title, 'Optimize agents');
    assert.equal(data.subtitle, 'Participant guide');
    assert.equal(data.description, 'This guide takes the concierge from "it works" to "we know it\'s better."');
    assert.doesNotMatch(html, /<h1|🌐|Participant guide|<hr/);
  });

  it('keeps the heading IDs GitHub generates', async () => {
    const { data } = await render('instructions/README.md', guide);
    assert.deepEqual(data.headingIds, ['-before-you-start', 'act-1-make-it-work', 'step-7b-optional-try-model-router', 'clean-up']);
  });

  it('builds the route from sections, acts, and steps', async () => {
    const { data } = await render('instructions/README.md', guide);
    assert.deepEqual(
      data.route.map(({ id, act, step, text }) => ({ id, act, step, text })),
      [
        { id: '-before-you-start', act: undefined, step: undefined, text: '📋 Before you start' },
        { id: 'act-1-make-it-work', act: '1', step: undefined, text: 'Make it work' },
        { id: 'step-7b-optional-try-model-router', act: undefined, step: '7b', text: 'Try Model Router' },
        { id: 'clean-up', act: undefined, step: undefined, text: 'Clean up' },
      ],
    );
    assert.deepEqual(data.steps, ['7b']);
  });

  it('draws alerts, Ask Copilot prompts, act and step headings', async () => {
    const { html } = await render('instructions/README.md', guide);
    assert.match(html, /<div class="alert alert-important" role="note"><p class="alert-title">.*Important<\/p>\s*<p>These steps cost money/s);
    assert.match(html, /class="copy-btn copy-prompt" data-copy="Summarize findings.json."/);
    assert.match(html, /<h2 id="act-1-make-it-work" data-act="1"><span class="act-label">Act 1<\/span>/);
    assert.match(
      html,
      /<div class="step-head" data-step="7b"><h4 id="step-7b-optional-try-model-router"[^>]*><span class="step-num" aria-hidden="true">7b<\/span>.*<span class="visually-hidden">Step 7b \(optional\)\. <\/span><span class="step-title">Try Model Router<\/span>/s,
    );
    assert.match(html, /<button type="button" class="step-check" data-step="7b" aria-pressed="false" aria-label="Step 7b done">/);
    assert.match(html, /<section class="md-section" data-act="1">/);
  });

  it('pairs bash and PowerShell blocks into shell tabs', async () => {
    const { html } = await render('instructions/README.md', guide);
    assert.match(html, /<div class="code-group"><div class="code-tabs" role="tablist" aria-label="Shell">/);
    assert.match(html, /id="cg-1-bash" role="tabpanel" aria-labelledby="cg-1-bash-tab" data-shell="bash"/);
    assert.match(html, /id="cg-1-powershell" role="tabpanel" aria-labelledby="cg-1-powershell-tab" data-shell="powershell"/);
    assert.match(html, /<div class="table-wrap"><table>/);
  });

  it('floats Copy in unlabelled text blocks and hangs each wrapped line under its own text', async () => {
    const markdown = [
      '# Troubleshooting',
      '',
      '```text',
      'contoso-travel (the agent)',
      ' ├─ endpoint ── one stable URL',
      ' │   └─ nested branch',
      '    + CategoryInfo          : ResourceUnavailable',
      '- Azure CLI 2.81.0 does not meet >= 2.93.0.',
      '1. Tell me what the step does.',
      '  Microsoft.CognitiveServices/accounts <account ID>',
      '```',
    ].join('\n');
    const { html } = await render('docs/troubleshooting.md', markdown);
    assert.match(html, /<div class="code-block code-bare" data-lang="text">/);
    assert.deepEqual(
      [...html.matchAll(/<span class="line" style="--hang:(\d+)ch">/g)].map((match) => Number(match[1])),
      [2, 4, 8, 6, 2, 3, 4],
    );
  });

  it('rewrites links to site pages and to GitHub', async () => {
    const { html } = await render('instructions/README.md', guide);
    assert.match(html, /href="\/facilitator\/#close"/);
    assert.match(html, /href="https:\/\/github.com\/owner\/repo\/blob\/main\/scripts\/README.md" class="is-external"/);
    assert.match(html, /href="#clean-up"/);
  });

  it('uses the Korean interface text on Korean pages', async () => {
    const { html } = await render('instructions/README.ko.md', '## 1막: 작동하게 만들기\n\n#### 1단계. 모든 것 빌드하기\n\n> [!NOTE]\n> 참고하세요.\n');
    assert.match(html, /aria-label="1단계 완료"/);
    assert.match(html, /<span class="step-check-label">완료<\/span>/);
    assert.match(html, /<p class="alert-title">.*참고<\/p>/s);
  });

  it('lifts the start page lede, storyline acts, and repository note into page data', async () => {
    const start = `# Optimize agents

> [!NOTE]
> This repository is a snapshot.

## Workshop description

You need agents to meet targets.

> **Storyline:** Contoso needs a concierge:
> - **Make it work** with Copilot
> - **Make it better** with a scorecard

## 📋 Prerequisites

- An Azure subscription
`;
    const { html, data } = await render('README.md', start);
    assert.equal(data.introId, 'workshop-description');
    assert.equal(data.lede, 'You need agents to meet targets.');
    assert.equal(data.storyIntro, 'Contoso needs a concierge:');
    assert.deepEqual(data.acts, ['<strong>Make it work</strong> with Copilot', '<strong>Make it better</strong> with a scorecard']);
    assert.match(data.repoNote ?? '', /^<div class="alert alert-note" role="note">.*This repository is a snapshot\./s);
    assert.doesNotMatch(html, /Workshop description|md-intro|Storyline/);
    assert.match(html, /<section class="md-section"><h2 id="-prerequisites">/);
  });

  it('leaves files that are not site pages alone', async () => {
    const result = await processor.render('# Title\n\n> [!NOTE]\n> Hi', { fileURL: pathToFileURL(path.join(repoRoot, 'docs/README.md')) });
    assert.match(result.code, /<h1 id="title">Title<\/h1>/);
    assert.equal(result.metadata.frontmatter.workshop, undefined);
  });
});
