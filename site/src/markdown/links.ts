import { statSync } from 'node:fs';
import path from 'node:path';
import { findSource, pagePath } from '../site.ts';

export interface LinkContext {
  /** Repository-relative path of the Markdown file that holds the link. */
  fromFile: string;
  /** Absolute path of the repository root, to tell folders from files. */
  repoRoot: string;
  /** The site base, such as `/` or `/repo/`. */
  base: string;
  /** The repository's GitHub URL, such as `https://github.com/owner/repo`. */
  repoUrl: string;
  branch: string;
}

const SCHEME = /^[a-z][a-z0-9+.-]*:/i;

function isDirectory(absolutePath: string): boolean {
  try {
    return statSync(absolutePath).isDirectory();
  } catch {
    return false;
  }
}

/**
 * Rewrites a link from one of the site's Markdown files. Links to the other site pages become site paths, links to
 * any other repository file or folder go to GitHub, and external links and same-page anchors stay as they are.
 */
export function rewriteHref(href: string, context: LinkContext): string {
  if (!href || href.startsWith('#') || href.startsWith('/') || SCHEME.test(href)) {
    return href;
  }

  const hashIndex = href.indexOf('#');
  const rawPath = hashIndex >= 0 ? href.slice(0, hashIndex) : href;
  const hash = hashIndex >= 0 ? href.slice(hashIndex + 1) : '';
  const resolved = path.posix.normalize(path.posix.join(path.posix.dirname(context.fromFile), decodeURI(rawPath)));
  if (resolved.startsWith('../') || resolved === '..') {
    return href;
  }

  const clean = resolved.replace(/\/$/, '');
  const target = findSource(clean);
  if (target) {
    return pagePath(context.base, target.page.key, target.locale, hash);
  }

  const kind = rawPath.endsWith('/') || isDirectory(path.join(context.repoRoot, clean)) ? 'tree' : 'blob';
  const suffix = clean === '.' ? '' : `/${encodeURI(clean)}`;
  return `${context.repoUrl}/${kind}/${context.branch}${suffix}${hash ? `#${hash}` : ''}`;
}
