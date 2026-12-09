import { InjectionToken } from '@angular/core';

import { settings } from './settings';

/**
 * The knowledge base category (a path such as `Acme/Faq`) every conversation this page creates is grounded on, or `null`.
 * Unlike a deep-linked reference it is not spent by the first conversation: a new chat stays within the same category.
 * A token rather than a direct `settings` read, so specs can switch it.
 */
export const KNOWLEDGE_CATEGORY = new InjectionToken<string | null>('KNOWLEDGE_CATEGORY', {
  providedIn: 'root',
  factory: () => settings.knowledge_category,
});

/** Whether two category paths are the same, as the server compares them: segments trimmed, empty ones dropped, case-insensitive. */
export function isSameCategory(a: string | null | undefined, b: string | null | undefined): boolean {
  const normalize = (path: string | null | undefined) =>
    (path ?? '')
      .split('/')
      .map((segment) => segment.trim())
      .filter((segment) => segment.length > 0)
      .join('/')
      .toLowerCase();
  return normalize(a) === normalize(b);
}
