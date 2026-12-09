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
