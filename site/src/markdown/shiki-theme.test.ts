import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { boldParameters } from './shiki-theme.ts';

type Token = Parameters<typeof boldParameters>[0][number];

function tokens(...parts: [content: string, color?: string][]): Token[] {
  let offset = 0;
  return parts.map(([content, color = '#000000']) => {
    const token = { content, offset, color, fontStyle: 0 };
    offset += content.length;
    return token;
  });
}

const bold = (line: Token[]) => line.filter((token) => ((token.fontStyle ?? 0) & 2) !== 0).map((token) => token.content);

describe('boldParameters', () => {
  it('bolds a parameter even when the grammar splits it from its dash and joins it to its value', () => {
    // How the PowerShell grammar splits ./scripts/06-score.ps1 run -Label v1
    const line = tokens(['.'], ['/'], ['scripts'], ['/'], ['06'], ['-'], ['score.ps1 run '], ['-'], ['Label v1']);
    const result = boldParameters(line);

    assert.deepEqual(bold(result), ['-', 'Label']);
    assert.equal(result.map((token) => token.content).join(''), './scripts/06-score.ps1 run -Label v1');
    assert.deepEqual(
      result.map((token) => token.offset),
      result.map((_, index) => result.slice(0, index).reduce((sum, token) => sum + token.content.length, 0)),
    );
  });

  it('bolds the double-dash flags of the CLIs PowerShell calls', () => {
    const line = tokens(['azd ai agent invoke '], ['-'], ['-'], ['no-client v1']);

    assert.deepEqual(bold(boldParameters(line)), ['-', '-', 'no-client']);
  });

  it('leaves hyphenated names, strings, and comments alone', () => {
    const line = tokens(['Get-Content '], ['"-Path"', '#8A1C1C'], [' '], ['# add -Limit 4', '#575757']);

    assert.deepEqual(bold(boldParameters(line)), []);
  });
});
