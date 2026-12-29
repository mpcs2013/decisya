// The languages of the starter set's names (#462 G2 D2): each written in its own language, with the
// only tags this page puts in a lang attribute. "pt" on the wire is European Portuguese. No starter
// name lives here: they come with the category list.

import type { StarterSetLanguage } from '../api/ledger';

export interface StarterLanguage {
  readonly code: StarterSetLanguage;
  readonly label: string;
  readonly tag: string;
}

export const STARTER_LANGUAGES: readonly StarterLanguage[] = [
  { code: 'en', label: 'English', tag: 'en' },
  { code: 'de', label: 'Deutsch', tag: 'de' },
  { code: 'fr', label: 'Français', tag: 'fr' },
  { code: 'pt', label: 'Português', tag: 'pt-PT' },
];
