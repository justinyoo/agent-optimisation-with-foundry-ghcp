// Turns the rendered workshop Markdown into the site's Wayfinding markup. It runs after syntax highlighting and
// assigns GitHub-style heading IDs first, so every anchor that works on GitHub also works on the site.
import path from 'node:path';
import { rehypeHeadingIds } from '@astrojs/markdown-remark';
import type { Element, ElementContent, Root, RootContent, Text } from 'hast';
import { toHtml } from 'hast-util-to-html';
import { toString } from 'hast-util-to-string';
import { h } from 'hastscript';
import { SKIP, visit } from 'unist-util-visit';
import { findSource, UI, type Locale, type PageKey, type UiText } from '../site.ts';
import { ALERT_MARKER, classifyCallout, promptText, type AlertType } from './callouts.ts';
import { parseAct, parseStep, type ActHeading, type StepHeading } from './headings.ts';
import { rewriteHref } from './links.ts';

export interface WorkshopOptions {
  /** Absolute path of the repository root. */
  repoRoot: string;
  base: string;
  repoUrl: string;
  branch: string;
}

/** One stop on a page's route: a section heading or a step. */
export interface RouteItem {
  id: string;
  depth: number;
  /** The heading's own text, such as `Step 1. Build everything`. */
  label: string;
  /** The text the route shows, without the act or step prefix. */
  text: string;
  act?: string;
  step?: string;
  note?: string;
}

/** What the plugin passes to the page, in `remarkPluginFrontmatter.workshop`. */
export interface WorkshopData {
  pageKey: PageKey;
  locale: Locale;
  title: string;
  subtitle: string;
  description: string;
  route: RouteItem[];
  /** Every level 2 to 4 heading ID in order; the language picker maps positions between locales. */
  headingIds: string[];
  steps: string[];
  /** Start page only: the ID of the section the hero replaces, the lede, the storyline, its acts, and the repository note, as HTML. */
  introId?: string;
  lede?: string;
  storyIntro?: string;
  acts?: string[];
  repoNote?: string;
}

interface FileLike {
  path?: string;
  history: string[];
  data: { astro?: { frontmatter?: Record<string, unknown> } };
}

interface HeadingInfo {
  node: Element;
  id: string;
  depth: number;
  text: string;
  act?: ActHeading;
  step?: StepHeading;
}

type Parent = Root | Element;

const LANGUAGE_LABELS: Record<string, string> = {
  bash: 'zsh/bash',
  sh: 'zsh/bash',
  shell: 'zsh/bash',
  powershell: 'PowerShell',
  pwsh: 'PowerShell',
  yaml: 'YAML',
  json: 'JSON',
  csharp: 'C#',
};

const WRAPPED_LANGUAGES = new Set(['text', 'plaintext', 'txt']);

// Indent, then tree branches, a bullet, or a list number: a wrapped line continues under the text that follows them.
const LINE_MARKER = /^( *)((?:[├└│┌╰╭][─━]*\s+)+|[-+*•]\s+|\d+[.)]\s+)?/u;

/** How far, in characters, the wrapped part of a text-block line hangs: under its own text, or 2 past its indent. */
export function hangWidth(line: string): number {
  const [, indent = '', marker] = LINE_MARKER.exec(line) ?? [];
  return indent.length + (marker ? marker.length : 2);
}

const assignHeadingIds = rehypeHeadingIds() as unknown as (tree: Root, file: FileLike) => void;

function isElement(node: unknown, tagName?: string): node is Element {
  return (
    typeof node === 'object' &&
    node !== null &&
    (node as Element).type === 'element' &&
    (tagName === undefined || (node as Element).tagName === tagName)
  );
}

function classList(node: Element): string[] {
  const value = node.properties.className ?? node.properties.class;
  if (Array.isArray(value)) {
    return value.map(String);
  }

  return typeof value === 'string' ? value.split(/\s+/).filter(Boolean) : [];
}

function hasClass(node: unknown, name: string): node is Element {
  return isElement(node) && classList(node).includes(name);
}

function addClass(node: Element, ...names: string[]): void {
  node.properties.className = [...new Set([...classList(node), ...names])];
  delete node.properties.class;
}

function textOf(node: Element | Root): string {
  return toString(node).replace(/\s+/g, ' ').trim();
}

function nextElementIndex(children: (RootContent | ElementContent)[], from: number): number {
  for (let index = from; index < children.length; index++) {
    const child = children[index];
    if (isElement(child)) {
      return index;
    }

    if (child.type !== 'text' || child.value.trim()) {
      return -1;
    }
  }

  return -1;
}

function copyButton(ui: UiText, label: string, ariaLabel: string, extraClasses: string[] = [], copyText?: string): Element {
  return h(
    'button',
    {
      type: 'button',
      className: ['copy-btn', ...extraClasses],
      ariaLabel: ariaLabel === label ? undefined : ariaLabel,
      dataCopy: copyText,
      dataCopied: ui.copied,
    },
    [h('span', { className: ['btn-icon'], ariaHidden: 'true' }), h('span', { className: ['btn-label'] }, label)],
  );
}

function removeLanguageLine(tree: Root): void {
  const index = tree.children.findIndex((node) => isElement(node));
  const first = tree.children[index];
  if (isElement(first, 'p') && textOf(first).startsWith('🌐')) {
    tree.children.splice(index, 1);
  }
}

function extractTitle(tree: Root): { title: string; subtitle: string } {
  const index = tree.children.findIndex((node) => isElement(node, 'h1'));
  if (index < 0) {
    return { title: '', subtitle: '' };
  }

  const title = textOf(tree.children[index] as Element);
  tree.children.splice(index, 1);
  let subtitle = '';
  const nextIndex = nextElementIndex(tree.children, index);
  const next = tree.children[nextIndex];
  if (isElement(next, 'p')) {
    const meaningful = next.children.filter((child) => !(child.type === 'text' && !child.value.trim()));
    if (meaningful.length === 1 && isElement(meaningful[0], 'strong')) {
      subtitle = textOf(next);
      tree.children.splice(nextIndex, 1);
    }
  }

  return { title, subtitle };
}

function collectHeadings(tree: Root): HeadingInfo[] {
  const headings: HeadingInfo[] = [];
  visit(tree, 'element', (node) => {
    const depth = /^h([2-4])$/.exec(node.tagName)?.[1];
    const id = node.properties.id;
    if (!depth || typeof id !== 'string' || !id) {
      return;
    }

    const text = textOf(node);
    const info: HeadingInfo = { node, id, depth: Number(depth), text };
    if (info.depth === 2) {
      info.act = parseAct(text);
    } else if (info.depth === 4) {
      info.step = parseStep(text);
    }

    headings.push(info);
  });
  return headings;
}

function describe(tree: Root): string {
  const paragraph = tree.children.find((node) => isElement(node, 'p'));
  const text = paragraph ? textOf(paragraph as Element) : '';
  if (text.length <= 200) {
    return text;
  }

  const cut = text.lastIndexOf(' ', 197);
  return `${text.slice(0, cut > 0 ? cut : 197)}…`;
}

function rewriteLinks(tree: Root, repoPath: string, options: WorkshopOptions): void {
  visit(tree, 'element', (node) => {
    if (node.tagName !== 'a' || typeof node.properties.href !== 'string') {
      return;
    }

    const href = rewriteHref(node.properties.href, { fromFile: repoPath, ...options });
    node.properties.href = href;
    if (/^https?:\/\//.test(href)) {
      addClass(node, 'is-external');
    }
  });
}

function leadingLabel(paragraph: Element): Element | undefined {
  for (const child of paragraph.children) {
    if (child.type === 'text') {
      if (/^[\p{Extended_Pictographic}\uFE0F\s]*$/u.test(child.value)) {
        continue;
      }

      return undefined;
    }

    return isElement(child, 'strong') ? child : undefined;
  }

  return undefined;
}

function makeAlert(quote: Element, first: Element, type: AlertType, ui: UiText): Element {
  const textNode = first.children.find((child): child is Text => child.type === 'text');
  if (textNode) {
    textNode.value = textNode.value.replace(ALERT_MARKER, '');
  }

  if (!first.children.some((child) => isElement(child) || (child.type === 'text' && child.value.trim()))) {
    quote.children.splice(quote.children.indexOf(first), 1);
  }

  return h('div', { className: ['alert', `alert-${type}`], role: 'note' }, [
    h('p', { className: ['alert-title'] }, [h('span', { className: ['alert-icon'], ariaHidden: 'true' }), ui.alerts[type]]),
    ...quote.children,
  ]);
}

function transformCallouts(tree: Root, ui: UiText): void {
  visit(tree, 'element', (node, index, parent) => {
    if (node.tagName !== 'blockquote' || index === undefined || !parent) {
      return;
    }

    const first = node.children.find((child) => isElement(child));
    if (!isElement(first, 'p')) {
      addClass(node, 'callout', 'callout-aside');
      return;
    }

    const label = leadingLabel(first);
    const callout = classifyCallout(toString(first), label ? toString(label) : undefined);
    if (callout.kind === 'alert' && callout.alert) {
      parent.children[index] = makeAlert(node, first, callout.alert, ui);
      return SKIP;
    }

    addClass(node, 'callout', `callout-${callout.kind}`);
    if (label) {
      addClass(label, 'callout-label');
    }

    if (callout.kind === 'copilot') {
      const emphasis = first.children.find((child) => isElement(child, 'em'));
      const prompt = promptText(emphasis ? toString(emphasis) : toString(first).replace(/^💬\s*/u, ''));
      node.children.push(copyButton(ui, ui.copyPrompt, ui.copyPrompt, ['copy-prompt'], prompt));
    }

    return undefined;
  });
}

function languageOf(node: Element): string | undefined {
  const value = node.properties.dataLanguage;
  return node.tagName === 'pre' && typeof value === 'string' ? value : undefined;
}

function makeCodeBlock(pre: Element, ui: UiText, inGroup: boolean): Element {
  const language = languageOf(pre) ?? 'plaintext';
  const label = LANGUAGE_LABELS[language] ?? '';
  if (WRAPPED_LANGUAGES.has(language)) {
    for (const line of pre.children.flatMap((child) => (isElement(child, 'code') ? child.children : [child]))) {
      if (hasClass(line, 'line')) {
        line.properties.style = `--hang:${hangWidth(toString(line))}ch`;
      }
    }
  }

  const head = h('div', { className: ['code-head'] }, [
    label ? h('span', { className: ['code-lang'] }, label) : undefined,
    copyButton(ui, ui.copy, label ? ui.copyLabel(label) : ui.copyBlockLabel),
  ]);
  const kind = inGroup ? 'code-panel' : label ? undefined : 'code-bare';
  return h('div', { className: kind ? ['code-block', kind] : ['code-block'], dataLang: language }, [head, pre]);
}

function makeCodeGroup(bash: Element, powershell: Element, number: number, ui: UiText): Element {
  const id = `cg-${number}`;
  const shells = [
    { shell: 'bash', label: 'zsh/bash', pre: bash, selected: true },
    { shell: 'powershell', label: 'PowerShell', pre: powershell, selected: false },
  ];
  const tabs = h(
    'div',
    { className: ['code-tabs'], role: 'tablist', ariaLabel: ui.shell },
    shells.map(({ shell, label, selected }) =>
      h(
        'button',
        {
          type: 'button',
          role: 'tab',
          className: ['code-tab'],
          id: `${id}-${shell}-tab`,
          ariaControls: `${id}-${shell}`,
          ariaSelected: selected ? 'true' : 'false',
          tabIndex: selected ? 0 : -1,
          dataShell: shell,
        },
        label,
      ),
    ),
  );
  const panels = shells.map(({ shell, pre }) => {
    const panel = makeCodeBlock(pre, ui, true);
    Object.assign(panel.properties, { id: `${id}-${shell}`, role: 'tabpanel', ariaLabelledBy: `${id}-${shell}-tab`, dataShell: shell });
    return panel;
  });
  return h('div', { className: ['code-group'] }, [tabs, ...panels]);
}

function transformCodeBlocks(tree: Root, ui: UiText): void {
  let groups = 0;
  const walk = (parent: Parent): void => {
    const children = parent.children as (RootContent | ElementContent)[];
    for (let index = 0; index < children.length; index++) {
      const node = children[index];
      if (!isElement(node)) {
        continue;
      }

      const language = languageOf(node);
      if (!language) {
        walk(node);
        continue;
      }

      const nextIndex = nextElementIndex(children, index + 1);
      const next = children[nextIndex];
      if (language === 'bash' && isElement(next) && languageOf(next) === 'powershell') {
        children.splice(index, nextIndex - index + 1, makeCodeGroup(node, next, ++groups, ui));
      } else {
        children[index] = makeCodeBlock(node, ui, false);
      }
    }
  };
  walk(tree);
}

function wrapTables(tree: Root): void {
  visit(tree, 'element', (node, index, parent) => {
    if (node.tagName !== 'table' || index === undefined || !parent) {
      return undefined;
    }

    parent.children[index] = h('div', { className: ['table-wrap'] }, [node]);
    return SKIP;
  });
}

function decorateHeadings(tree: Root, headings: HeadingInfo[], ui: UiText): void {
  for (const heading of headings) {
    const { node, act, step, text } = heading;
    const plain = node.children.every((child) => child.type === 'text');
    if (act) {
      node.properties.dataAct = act.number;
      if (plain && text.endsWith(act.title)) {
        const prefix = text.slice(0, text.length - act.title.length);
        const label = prefix.replace(/\s*[:：]\s*$/u, '');
        node.children = [
          h('span', { className: ['act-label'] }, label),
          h('span', { className: ['act-sep'] }, prefix.slice(label.length)),
          h('span', { className: ['act-title'] }, act.title),
        ];
      }
    }

    if (step) {
      node.properties.dataStep = step.number;
      addClass(node, 'step-heading');
      if (plain && text.endsWith(step.title)) {
        const prefix = text.slice(0, text.length - step.title.length);
        node.children = [
          h('span', { className: ['step-num'], ariaHidden: 'true' }, step.number),
          h('span', { className: ['step-text'] }, [
            h('span', { className: ['visually-hidden'] }, prefix),
            h('span', { className: ['step-title'] }, step.title),
            step.note ? h('span', { className: ['step-note'], ariaHidden: 'true' }, ` ${step.note}`) : undefined,
          ]),
        ];
      }

      const index = tree.children.indexOf(node);
      if (index >= 0) {
        tree.children[index] = h('div', { className: ['step-head'], dataStep: step.number }, [
          node,
          h(
            'button',
            {
              type: 'button',
              className: ['step-check'],
              dataStep: step.number,
              ariaPressed: 'false',
              ariaLabel: ui.stepDoneLabel(step.number),
            },
            [h('span', { className: ['step-check-box'], ariaHidden: 'true' }), h('span', { className: ['step-check-label'] }, ui.stepDone)],
          ),
        ]);
      }
    }
  }
}

function sectionize(tree: Root): void {
  const intro: RootContent[] = [];
  const sections: Element[] = [];
  let current: Element | undefined;
  for (const node of tree.children) {
    if (isElement(node, 'h2')) {
      current = h('section', { className: ['md-section'], dataAct: node.properties.dataAct as string | undefined }, []);
      sections.push(current);
    }

    if (current) {
      current.children.push(node as ElementContent);
    } else {
      intro.push(node);
    }
  }

  const introBlock = intro.some((node) => isElement(node)) ? [h('div', { className: ['md-intro'] }, intro as ElementContent[])] : [];
  tree.children = [...introBlock, ...sections];
}

function removeElement(parent: Parent, node: unknown): void {
  const index = (parent.children as unknown[]).indexOf(node);
  if (index >= 0) {
    parent.children.splice(index, 1);
  }
}

function html(children: ElementContent[] | RootContent[]): string {
  return toHtml({ type: 'root', children: children as RootContent[] }).trim();
}

function extractStart(tree: Root): Partial<WorkshopData> {
  const result: Partial<WorkshopData> = {};
  const intro = tree.children.find((node) => hasClass(node, 'md-intro')) as Element | undefined;
  if (intro) {
    const note = intro.children.find((node) => hasClass(node, 'alert'));
    if (note) {
      result.repoNote = html([note]);
      removeElement(intro, note);
    }

    if (!intro.children.some((node) => isElement(node))) {
      removeElement(tree, intro);
    }
  }

  const section = tree.children.find((node) => isElement(node, 'section')) as Element | undefined;
  if (!section) {
    return result;
  }

  const lede = section.children.find((node) => isElement(node, 'p'));
  if (isElement(lede)) {
    result.lede = html(lede.children);
    removeElement(section, lede);
  }

  const story = section.children.find((node) => hasClass(node, 'callout-storyline'));
  if (isElement(story)) {
    const paragraph = story.children.find((node) => isElement(node, 'p'));
    if (isElement(paragraph)) {
      const label = paragraph.children.find((node) => hasClass(node, 'callout-label'));
      removeElement(paragraph, label);
      const first = paragraph.children[0];
      if (first?.type === 'text') {
        first.value = first.value.trimStart();
      }

      result.storyIntro = html(paragraph.children);
    }

    const list = story.children.find((node) => isElement(node, 'ul'));
    result.acts = isElement(list) ? list.children.filter((node) => isElement(node, 'li')).map((li) => html((li as Element).children)) : [];
    removeElement(section, story);
  }

  const heading = section.children.find((node) => isElement(node, 'h2'));
  if (!section.children.some((node) => isElement(node) && node.tagName !== 'h2')) {
    result.introId = isElement(heading) && typeof heading.properties.id === 'string' ? heading.properties.id : undefined;
    removeElement(tree, section);
  }

  return result;
}

function buildRoute(headings: HeadingInfo[], depths: number[]): RouteItem[] {
  return headings
    .filter((heading) => depths.includes(heading.depth) && (heading.depth !== 4 || heading.step))
    .map((heading) => ({
      id: heading.id,
      depth: heading.depth,
      label: heading.text,
      text: heading.act?.title ?? heading.step?.title ?? heading.text,
      act: heading.act?.number,
      step: heading.step?.number,
      note: heading.step?.note || undefined,
    }));
}

export function rehypeWorkshop(options: WorkshopOptions) {
  return (tree: Root, file: FileLike): void => {
    const repoPath = file.path ? path.relative(options.repoRoot, file.path).split(path.sep).join('/') : '';
    const source = findSource(repoPath);
    if (!source) {
      return;
    }

    const ui = UI[source.locale];
    assignHeadingIds(tree, file);
    removeLanguageLine(tree);
    const { title, subtitle } = extractTitle(tree);
    const headings = collectHeadings(tree);
    const description = describe(tree);
    rewriteLinks(tree, repoPath, options);
    transformCallouts(tree, ui);
    transformCodeBlocks(tree, ui);
    wrapTables(tree);
    tree.children = tree.children.filter((node) => !isElement(node, 'hr'));
    decorateHeadings(tree, headings, ui);
    sectionize(tree);

    const data: WorkshopData = {
      pageKey: source.page.key,
      locale: source.locale,
      title,
      subtitle,
      description,
      route: buildRoute(headings, source.page.routeDepths),
      headingIds: headings.map((heading) => heading.id),
      steps: headings.flatMap((heading) => (heading.step ? [heading.step.number] : [])),
      ...(source.page.key === 'start' ? extractStart(tree) : {}),
    };
    file.data.astro ??= {};
    file.data.astro.frontmatter ??= {};
    file.data.astro.frontmatter.workshop = data;
  };
}
