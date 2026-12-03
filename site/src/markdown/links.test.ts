import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { describe, it } from 'node:test';
import { rewriteHref, type LinkContext } from './links.ts';

const repoRoot = fileURLToPath(new URL('../../..', import.meta.url));
const context = (fromFile: string, base = '/'): LinkContext => ({
  fromFile,
  repoRoot,
  base,
  repoUrl: 'https://github.com/owner/repo',
  branch: 'main',
});

describe('rewriteHref', () => {
  it('turns links to site pages into site paths and keeps the anchor', () => {
    assert.equal(rewriteHref('README.md#reading-the-climb', context('instructions/facilitator-notes.md')), '/guide/#reading-the-climb');
    assert.equal(rewriteHref('../docs/troubleshooting.md', context('instructions/README.md', '/repo/')), '/repo/troubleshooting/');
    assert.equal(rewriteHref('instructions/README.md', context('README.md')), '/guide/');
  });

  it('keeps Korean pages under the Korean prefix', () => {
    assert.equal(rewriteHref('README.ko.md#%EC%A0%95%EB%A6%AC', context('instructions/facilitator-notes.ko.md')), '/ko/guide/#%EC%A0%95%EB%A6%AC');
    assert.equal(rewriteHref('README.ko.md', context('README.md', '/repo/')), '/repo/ko/');
    assert.equal(rewriteHref('README.md', context('README.ko.md')), '/');
  });

  it('sends other repository files to GitHub, and folders to the tree view', () => {
    assert.equal(
      rewriteHref('../scripts/README.md#shells', context('instructions/README.md')),
      'https://github.com/owner/repo/blob/main/scripts/README.md#shells',
    );
    assert.equal(rewriteHref('LICENSE-DOCS', context('README.md')), 'https://github.com/owner/repo/blob/main/LICENSE-DOCS');
    assert.equal(
      rewriteHref('../src/agent/.agent_configs/reference/', context('instructions/README.md')),
      'https://github.com/owner/repo/tree/main/src/agent/.agent_configs/reference',
    );
    assert.equal(rewriteHref('../src/agent', context('instructions/README.md')), 'https://github.com/owner/repo/tree/main/src/agent');
  });

  it('leaves external links, anchors, and absolute paths alone', () => {
    for (const href of ['https://learn.microsoft.com', 'mailto:someone@example.com', '#clean-up', '/already/absolute', '']) {
      assert.equal(rewriteHref(href, context('README.md')), href);
    }
  });

  it('leaves links that climb out of the repository alone', () => {
    assert.equal(rewriteHref('../../elsewhere.md', context('instructions/README.md')), '../../elsewhere.md');
  });
});
