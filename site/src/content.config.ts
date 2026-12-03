import { defineCollection } from 'astro:content';
import { glob } from 'astro/loaders';
import { entryId, findSource, LOCALES, PAGES } from './site.ts';

// The workshop's Markdown stays where it is in the repository; the site reads it from there.
const docs = defineCollection({
  loader: glob({
    base: '..',
    pattern: PAGES.flatMap((page) => LOCALES.map((locale) => page.source[locale])),
    generateId: ({ entry }) => {
      const source = findSource(entry);
      if (!source) {
        throw new Error(`${entry} is not a site page`);
      }

      return entryId(source.page.key, source.locale);
    },
  }),
});

export const collections = { docs };
