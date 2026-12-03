import { fileURLToPath } from 'node:url';
import { unified } from '@astrojs/markdown-remark';
import { defineConfig } from 'astro/config';
import { rehypeWorkshop } from './src/markdown/rehype-workshop.ts';
import { powerShellParameters, wayfindingTheme } from './src/markdown/shiki-theme.ts';
import { settings } from './src/settings.ts';

const repoRoot = fileURLToPath(new URL('..', import.meta.url));

export default defineConfig({
  site: settings.origin,
  base: settings.base,
  trailingSlash: 'always',
  markdown: {
    // The Markdown renders as it does on GitHub: no smart quotes, which would also change the prompts people copy.
    processor: unified({
      smartypants: false,
      rehypePlugins: [[rehypeWorkshop, { repoRoot, base: settings.base, repoUrl: settings.repoUrl, branch: settings.branch }]],
    }),
    shikiConfig: { theme: wayfindingTheme, wrap: null, transformers: [powerShellParameters()] },
  },
  vite: {
    // The pages render the repository's Markdown and images from outside this folder.
    server: { fs: { allow: ['..'] } },
  },
});
