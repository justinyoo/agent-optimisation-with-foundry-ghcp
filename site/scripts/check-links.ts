// Checks the built site: every internal link reaches a page and, when it has one, an anchor on that page; every asset
// exists; and every GitHub link into this repository points at a file or folder that exists.
// Run it after `npm run build` with the same SITE_BASE.
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { settings } from '../src/settings.ts';

const siteRoot = fileURLToPath(new URL('..', import.meta.url));
const dist = path.join(siteRoot, 'dist');
const repoRoot = path.join(siteRoot, '..');

if (!existsSync(dist)) {
  console.error('dist/ does not exist; run npm run build first.');
  process.exit(2);
}

function htmlFiles(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = path.join(directory, entry.name);
    return entry.isDirectory() ? htmlFiles(full) : entry.name.endsWith('.html') ? [full] : [];
  });
}

function decode(value: string): string {
  return value
    .replace(/&#x([0-9a-f]+);/gi, (_, hex: string) => String.fromCodePoint(Number.parseInt(hex, 16)))
    .replace(/&#(\d+);/g, (_, code: string) => String.fromCodePoint(Number(code)))
    .replace(/&quot;/g, '"')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&amp;/g, '&');
}

function attributes(html: string, tag: string, name: string): string[] {
  const pattern = new RegExp(`<${tag}\\b[^>]*?\\s${name}="([^"]*)"`, 'gi');
  return [...html.matchAll(pattern)].map((match) => decode(match[1]));
}

interface Page {
  html: string;
  ids: Set<string>;
}

const pages = new Map<string, Page>();
for (const file of htmlFiles(dist)) {
  const relative = path.relative(dist, file).split(path.sep).join('/');
  const html = readFileSync(file, 'utf8');
  const ids = new Set([...html.matchAll(/\sid="([^"]*)"/g)].map((match) => decode(match[1])));
  pages.set(`${settings.base}${relative.replace(/(^|\/)index\.html$/, '$1')}`, { html, ids });
}

const repoPrefix = new RegExp(`^${settings.repoUrl.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}/(blob|tree)/${settings.branch}(?:/([^#?]*))?`);
const problems: string[] = [];
let checked = 0;

function checkRepositoryLink(href: string, from: string): void {
  const match = repoPrefix.exec(href);
  if (!match) {
    return;
  }

  const target = path.join(repoRoot, decodeURI(match[2] ?? ''));
  const kind = match[1];
  if (!existsSync(target)) {
    problems.push(`${from}: ${href} points at a repository path that does not exist`);
  } else if ((kind === 'tree') !== statSync(target).isDirectory()) {
    problems.push(`${from}: ${href} uses /${kind}/ for a ${kind === 'tree' ? 'file' : 'folder'}`);
  }
}

function checkSiteLink(href: string, from: string, isAsset: boolean): void {
  const url = new URL(href, `https://site.invalid${from}`);
  if (url.origin !== 'https://site.invalid') {
    return;
  }

  if (!url.pathname.startsWith(settings.base)) {
    problems.push(`${from}: ${href} is outside the site base ${settings.base}`);
    return;
  }

  const pathname = decodeURI(url.pathname);
  const page = pages.get(pathname);
  if (page) {
    const id = url.hash ? decodeURIComponent(url.hash.slice(1)) : '';
    if (id && !page.ids.has(id)) {
      problems.push(`${from}: ${href} links to #${id}, which ${pathname} does not have`);
    }

    return;
  }

  const file = path.join(dist, pathname.slice(settings.base.length));
  if (pathname.endsWith('/') || !existsSync(file)) {
    problems.push(`${from}: ${href} ${isAsset ? 'is a missing asset' : 'is not a page of the site'}`);
  }
}

for (const [from, page] of pages) {
  const links = attributes(page.html, 'a', 'href');
  const assets = [...attributes(page.html, 'img', 'src'), ...attributes(page.html, 'script', 'src'), ...attributes(page.html, 'link', 'href')];
  for (const href of links) {
    checked++;
    if (/^https?:\/\//.test(href)) {
      checkRepositoryLink(href, from);
    } else if (!/^[a-z][a-z0-9+.-]*:/i.test(href)) {
      checkSiteLink(href, from, false);
    }
  }

  for (const href of assets) {
    if (!/^[a-z][a-z0-9+.-]*:/i.test(href)) {
      checked++;
      checkSiteLink(href, from, true);
    }
  }
}

if (problems.length) {
  console.error(`Link check failed: ${problems.length} problem(s) in ${pages.size} pages.`);
  for (const problem of problems) {
    console.error(`- ${problem}`);
  }

  process.exit(1);
}

console.log(`Link check passed: ${checked} links and assets on ${pages.size} pages.`);
