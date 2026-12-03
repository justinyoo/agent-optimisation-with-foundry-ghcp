// Build settings. GitHub Actions sets SITE_ORIGIN and SITE_BASE from actions/configure-pages; local builds use the defaults.

const repository = process.env.GITHUB_REPOSITORY || 'justinyoo/agent-optimisation-with-foundry-ghcp';

function normalizeBase(value: string): string {
  const trimmed = value.trim().replace(/^\/+|\/+$/g, '');
  return trimmed ? `/${trimmed}/` : '/';
}

export const settings = {
  origin: process.env.SITE_ORIGIN || 'https://justinyoo.github.io',
  base: normalizeBase(process.env.SITE_BASE || '/'),
  repoUrl: `https://github.com/${repository}`,
  branch: 'main',
};
