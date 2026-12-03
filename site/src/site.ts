// The pages the site builds, the Markdown each one renders in place, and the interface text in both languages.

export const LOCALES = ['en', 'ko'] as const;
export type Locale = (typeof LOCALES)[number];
export const DEFAULT_LOCALE: Locale = 'en';

export const PAGE_KEYS = ['start', 'guide', 'facilitator', 'troubleshooting'] as const;
export type PageKey = (typeof PAGE_KEYS)[number];

export interface PageDefinition {
  key: PageKey;
  /** Path after the locale prefix, without slashes; empty for the start page. */
  slug: string;
  /** Repository-relative Markdown file for each locale. */
  source: Record<Locale, string>;
  /** Heading levels that the route (the page's table of contents) lists. Level 4 lists only step headings. */
  routeDepths: number[];
}

export const PAGES: PageDefinition[] = [
  { key: 'start', slug: '', source: { en: 'README.md', ko: 'README.ko.md' }, routeDepths: [] },
  { key: 'guide', slug: 'guide', source: { en: 'instructions/README.md', ko: 'instructions/README.ko.md' }, routeDepths: [2, 4] },
  {
    key: 'facilitator',
    slug: 'facilitator',
    source: { en: 'instructions/facilitator-notes.md', ko: 'instructions/facilitator-notes.ko.md' },
    routeDepths: [2],
  },
  {
    key: 'troubleshooting',
    slug: 'troubleshooting',
    source: { en: 'docs/troubleshooting.md', ko: 'docs/troubleshooting.ko.md' },
    routeDepths: [2],
  },
];

export interface SourceInfo {
  page: PageDefinition;
  locale: Locale;
}

/** Finds the page and locale that a repository-relative Markdown path belongs to. */
export function findSource(repoPath: string): SourceInfo | undefined {
  for (const page of PAGES) {
    for (const locale of LOCALES) {
      if (page.source[locale] === repoPath) {
        return { page, locale };
      }
    }
  }

  return undefined;
}

export function getPage(key: PageKey): PageDefinition {
  const page = PAGES.find((candidate) => candidate.key === key);
  if (!page) {
    throw new Error(`Unknown page ${key}`);
  }

  return page;
}

/** The content collection ID of a page in a locale, such as `ko/guide`. */
export function entryId(key: PageKey, locale: Locale): string {
  return `${locale}/${key}`;
}

/** The site path of a page, under the given base, such as `/base/ko/guide/`. */
export function pagePath(base: string, key: PageKey, locale: Locale, hash = ''): string {
  const page = getPage(key);
  const root = base.endsWith('/') ? base : `${base}/`;
  const segments = [locale === DEFAULT_LOCALE ? '' : locale, page.slug].filter(Boolean);
  const path = `${root}${segments.map((segment) => `${segment}/`).join('')}`;
  return hash ? `${path}#${hash}` : path;
}

/** Interface text. Keys are shared; every locale must define all of them. */
export const UI = {
  en: {
    siteName: 'Optimize agents',
    skip: 'Skip to content',
    pagesLabel: 'Pages',
    nav: { start: 'Start', guide: 'Participant guide', facilitator: 'Facilitator notes', troubleshooting: 'Troubleshooting' },
    language: 'Language',
    projector: 'Projector mode',
    onThisPage: 'On this page',
    close: 'Close',
    startGuide: 'Start the guide',
    act: (n: string) => `Act ${n}`,
    step: (n: string) => `Step ${n}`,
    stepDone: 'Done',
    stepDoneLabel: (n: string) => `Step ${n} done`,
    progressTemplate: '{done} of {total} steps done',
    progressNote: 'Saved in this browser',
    copy: 'Copy',
    copied: 'Copied',
    copyPrompt: 'Copy prompt',
    copyLabel: (what: string) => `Copy the ${what} command`,
    copyBlockLabel: 'Copy the code',
    shell: 'Shell',
    alerts: { note: 'Note', tip: 'Tip', important: 'Important', warning: 'Warning', caution: 'Caution' },
    previous: 'Previous',
    next: 'Next',
    editPage: 'Edit this page on GitHub',
    source: 'Source',
    license: 'Documentation is licensed under CC BY-SA 4.0 and code under the MIT License.',
    licenseDocs: 'CC BY-SA 4.0',
    licenseCode: 'MIT License',
    repository: 'Repository on GitHub',
    noScriptLanguage: 'Read this page in English',
  },
  ko: {
    siteName: '에이전트 최적화',
    skip: '본문으로 건너뛰기',
    pagesLabel: '페이지',
    nav: { start: '시작', guide: '참가자 가이드', facilitator: '진행자 노트', troubleshooting: '문제 해결' },
    language: '언어',
    projector: '프로젝터 모드',
    onThisPage: '이 페이지의 내용',
    close: '닫기',
    startGuide: '실습 시작하기',
    act: (n: string) => `${n}막`,
    step: (n: string) => `${n}단계`,
    stepDone: '완료',
    stepDoneLabel: (n: string) => `${n}단계 완료`,
    progressTemplate: '{total}단계 중 {done}단계 완료',
    progressNote: '이 브라우저에 저장됩니다',
    copy: '복사',
    copied: '복사됨',
    copyPrompt: '프롬프트 복사',
    copyLabel: (what: string) => `${what} 명령 복사`,
    copyBlockLabel: '코드 복사',
    shell: '셸',
    alerts: { note: '참고', tip: '팁', important: '중요', warning: '경고', caution: '주의' },
    previous: '이전',
    next: '다음',
    editPage: 'GitHub에서 이 페이지 편집',
    source: '원본',
    license: '문서에는 CC BY-SA 4.0이, 코드에는 MIT License가 적용됩니다.',
    licenseDocs: 'CC BY-SA 4.0',
    licenseCode: 'MIT License',
    repository: 'GitHub 리포지토리',
    noScriptLanguage: '이 페이지를 한국어로 읽기',
  },
} as const;

export type UiText = (typeof UI)[Locale];
