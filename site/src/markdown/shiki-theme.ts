import type { ShikiConfig } from '@astrojs/markdown-remark';

type ShikiTransformer = NonNullable<ShikiConfig['transformers']>[number];
type ThemedToken = Parameters<NonNullable<ShikiTransformer['tokens']>>[0][number][number];

// A two-ink code theme for the Wayfinding design: black commands and arguments, grey comments, dark red quoted strings,
// and bold flags.
const COMMENT = '#575757';
const STRING = '#8A1C1C';
const BOLD = 2;

export const wayfindingTheme = {
  name: 'wayfinding',
  type: 'light' as const,
  colors: {
    'editor.background': '#F5F5F5',
    'editor.foreground': '#000000',
  },
  tokenColors: [
    {
      scope: ['comment', 'punctuation.definition.comment'],
      settings: { foreground: COMMENT },
    },
    {
      scope: ['string.quoted'],
      settings: { foreground: STRING },
    },
    {
      scope: ['constant.other.option'],
      settings: { fontStyle: 'bold' },
    },
  ],
};

const PARAMETER = /(?<![\w$./\\:-])--?[A-Za-z][\w-]*/g;
const POWERSHELL = new Set(['powershell', 'pwsh', 'ps1', 'ps']);

/**
 * Bolds PowerShell parameters such as `-Label`, and the `--flags` of the CLIs it calls, outside comments and strings,
 * as the bash grammar does for `--label`.
 */
export function boldParameters(line: ThemedToken[]): ThemedToken[] {
  const text = line.map((token) => token.content).join('');
  const ranges = [...text.matchAll(PARAMETER)].map((match) => [match.index, match.index + match[0].length]);
  if (!ranges.length) {
    return line;
  }

  const result: ThemedToken[] = [];
  let start = 0;
  for (const token of line) {
    const end = start + token.content.length;
    const color = token.color?.toUpperCase();
    if (color === COMMENT || color === STRING) {
      result.push(token);
      start = end;
      continue;
    }

    const cuts = new Set([start, end]);
    for (const [from, to] of ranges) {
      for (const point of [from, to]) {
        if (point > start && point < end) {
          cuts.add(point);
        }
      }
    }

    const points = [...cuts].sort((a, b) => a - b);
    for (let index = 0; index < points.length - 1; index++) {
      const [from, to] = [points[index], points[index + 1]];
      const inside = ranges.some(([rangeFrom, rangeTo]) => from >= rangeFrom && to <= rangeTo);
      const style = Math.max(token.fontStyle ?? 0, 0);
      result.push({
        ...token,
        content: token.content.slice(from - start, to - start),
        offset: token.offset + (from - start),
        fontStyle: inside ? style | BOLD : token.fontStyle,
      });
    }

    start = end;
  }

  return result;
}

export function powerShellParameters(): ShikiTransformer {
  return {
    name: 'workshop:powershell-parameters',
    tokens(lines) {
      return POWERSHELL.has(this.options.lang) ? lines.map(boldParameters) : undefined;
    },
  };
}
