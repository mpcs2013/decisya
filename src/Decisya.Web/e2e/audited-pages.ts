// The axe page/state list (G1 Story 6). This file imports nothing from the Playwright package so
// that Vitest can load it: a test fails unless every route of src/routes.ts, plus the not-found
// and denial states and every legal page in every language, appears here, so the audited set
// cannot silently shrink.

export type AuditedState =
  | 'signed-out'
  | 'alice'
  | 'admin'
  | 'alice-stubbed-pro-manifest'
  | 'alice-manifest-failed'
  | 'alice-logout-failed'
  /** /bff/me is stubbed to answer 429 (the identity is unknown). */
  | 'me-rate-limited'
  // #342: the accounts screen, each reached through the stubs of ledger-stubs.ts.
  | 'accounts-empty-owner'
  | 'accounts-two-owner'
  | 'accounts-two-member'
  | 'accounts-form-errors'
  | 'accounts-rename-open'
  | 'accounts-limit-refused'
  | 'accounts-list-failed'
  // #393: the warning, the correction form, the delete confirmation and the transaction sentence.
  | 'accounts-future-warning-owner'
  | 'accounts-correct-open'
  | 'accounts-correct-errors'
  | 'accounts-delete-confirm-open'
  | 'accounts-has-transactions-owner'
  | 'accounts-two-member-warning'
  // #417: the transactions screen, each reached through stubbed answers and the page clock.
  | 'transactions-empty'
  | 'transactions-lines-with-history'
  | 'transactions-add-errors'
  | 'transactions-edit-currency-change'
  | 'transactions-edit-conflict'
  | 'transactions-delete-open'
  | 'transactions-undo-time-left'
  | 'transactions-undo-warning'
  | 'transactions-undo-limit'
  | 'transactions-undo-ended'
  | 'transactions-not-found'
  // #394: the set-balance dialog and the balance adjustment on the same page, each reached through
  // stubbed answers (transaction-stubs.ts).
  | 'set-balance-open'
  | 'set-balance-adjustment-preview'
  | 'set-balance-opening-owner'
  | 'set-balance-opening-has-transactions'
  | 'set-balance-opening-member'
  | 'set-balance-errors'
  | 'set-balance-changed'
  | 'transactions-after-adjustment'
  | 'edit-adjustment'
  | 'delete-adjustment-undo'
  // #461: the categories on the transactions page, and the categories page.
  | 'transactions-category-controls'
  | 'transactions-category-lines'
  | 'transactions-category-stale'
  | 'transactions-categories-unavailable'
  | 'categories-empty'
  | 'categories-listed-owner'
  | 'categories-member'
  | 'categories-form-error'
  | 'categories-limit-reached'
  | 'categories-rename-open'
  | 'categories-move-open'
  | 'categories-move-nowhere'
  | 'categories-delete-open'
  | 'categories-entry-gone'
  | 'categories-list-failed'
  // #462: the offer of the starter set on the categories page.
  | 'categories-offer-en'
  | 'categories-offer-de'
  | 'categories-offer-fr'
  | 'categories-offer-pt'
  | 'categories-offer-stale'
  | 'categories-offer-failed'
  | 'categories-member-offer-hidden'
  // #463: the star toggles on both pages.
  | 'categories-favourites-owner'
  | 'categories-favourites-member'
  | 'categories-favourite-gone'
  | 'transactions-favourites-add'
  | 'transactions-favourites-edit'
  | 'transactions-favourite-gone'
  /** The transactions page behind a manifest that says `ledger.transactions: false` (the denial page). */
  | 'alice-transactions-denied'
  // #477: the space's transaction list, each reached through stubbed answers (transaction-list-stubs.ts).
  | 'transaction-list-empty'
  | 'transaction-list-lines'
  | 'transaction-list-filtered'
  | 'transaction-list-folded'
  | 'transaction-list-no-match'
  | 'transaction-list-date-range-error'
  | 'transaction-list-failed'
  | 'transaction-list-categories-unavailable'
  | 'transaction-list-denied';

/** The nine states of /transactions that axe audits (#477 G2 R-W47, one of #478); the last is the denial page. */
export const TRANSACTION_LIST_STATES = [
  'transaction-list-empty',
  'transaction-list-lines',
  'transaction-list-filtered',
  'transaction-list-folded',
  'transaction-list-no-match',
  'transaction-list-date-range-error',
  'transaction-list-failed',
  'transaction-list-categories-unavailable',
  'transaction-list-denied',
] as const satisfies readonly AuditedState[];

/**
 * The states of the transactions page that axe audits: the eleven of #417 (D10, R-W29), the ten of
 * #394 (D10, R-W40), the four of #461 (D8, R-W47) and the three of #463.
 */
export const TRANSACTIONS_STATES = [
  'transactions-empty',
  'transactions-lines-with-history',
  'transactions-add-errors',
  'transactions-edit-currency-change',
  'transactions-edit-conflict',
  'transactions-delete-open',
  'transactions-undo-time-left',
  'transactions-undo-warning',
  'transactions-undo-limit',
  'transactions-undo-ended',
  'transactions-not-found',
  'set-balance-open',
  'set-balance-adjustment-preview',
  'set-balance-opening-owner',
  'set-balance-opening-has-transactions',
  'set-balance-opening-member',
  'set-balance-errors',
  'set-balance-changed',
  'transactions-after-adjustment',
  'edit-adjustment',
  'delete-adjustment-undo',
  'transactions-category-controls',
  'transactions-category-lines',
  'transactions-category-stale',
  'transactions-categories-unavailable',
  'transactions-favourites-add',
  'transactions-favourites-edit',
  'transactions-favourite-gone',
] as const satisfies readonly AuditedState[];

/** The twenty-one states of /categories that axe audits: eleven of #461 (R-W47), seven of #462, three of #463. */
export const CATEGORIES_STATES = [
  'categories-empty',
  'categories-listed-owner',
  'categories-member',
  'categories-form-error',
  'categories-limit-reached',
  'categories-rename-open',
  'categories-move-open',
  'categories-move-nowhere',
  'categories-delete-open',
  'categories-entry-gone',
  'categories-list-failed',
  'categories-offer-en',
  'categories-offer-de',
  'categories-offer-fr',
  'categories-offer-pt',
  'categories-offer-stale',
  'categories-offer-failed',
  'categories-member-offer-hidden',
  'categories-favourites-owner',
  'categories-favourites-member',
  'categories-favourite-gone',
] as const satisfies readonly AuditedState[];

/** The account the stubbed transaction states open, and one the stubs answer 404 for. Synthetic ids. */
export const TRANSACTIONS_STUB_ACCOUNT_ID = '5b0c1d2e-3f40-4a51-8b62-7c83d94ea5f6';
export const TRANSACTIONS_MISSING_ACCOUNT_ID = '6c1d2e3f-4051-4b62-9c73-8d94ea5fb607';

/** The thirteen states of /accounts that axe audits (#342 G1 Story 6 and D9, plus six from #393 G2). */
export const ACCOUNTS_STATES = [
  'accounts-empty-owner',
  'accounts-two-owner',
  'accounts-two-member',
  'accounts-form-errors',
  'accounts-rename-open',
  'accounts-limit-refused',
  'accounts-list-failed',
  'accounts-future-warning-owner',
  'accounts-correct-open',
  'accounts-correct-errors',
  'accounts-delete-confirm-open',
  'accounts-has-transactions-owner',
  'accounts-two-member-warning',
] as const satisfies readonly AuditedState[];

export type AuditedKind = 'route' | 'denied' | 'not-found' | 'legal';

export type AuditedLanguage = 'en' | 'de' | 'fr';

export interface AuditedPage {
  readonly name: string;
  readonly path: string;
  readonly state: AuditedState;
  readonly kind: AuditedKind;
  /** The language of a legal page; the address gets `?lang=<lang>`. */
  readonly lang?: AuditedLanguage;
}

const legalPaths = [
  { path: '/privacy', label: 'privacy notice' },
  { path: '/terms', label: 'terms' },
  { path: '/contact', label: 'contact' },
] as const;
const legalLanguages: readonly AuditedLanguage[] = ['en', 'de', 'fr'];

const legalRows: readonly AuditedPage[] = legalPaths.flatMap(({ path, label }) =>
  legalLanguages.map(
    (lang): AuditedPage => ({
      name: `${label}, ${lang}, signed out`,
      path,
      state: 'signed-out',
      kind: 'legal',
      lang,
    }),
  ),
);

const transactionsPath = `/accounts/${TRANSACTIONS_STUB_ACCOUNT_ID}/transactions`;

const TRANSACTIONS_ROWS: readonly AuditedPage[] = [
  { name: 'transactions page, empty register', path: transactionsPath, state: 'transactions-empty', kind: 'route' },
  {
    name: 'transactions page, lines with a History tag',
    path: transactionsPath,
    state: 'transactions-lines-with-history',
    kind: 'route',
  },
  { name: 'transactions page, add form with errors', path: transactionsPath, state: 'transactions-add-errors', kind: 'route' },
  {
    name: 'transactions page, edit dialog with a currency change',
    path: transactionsPath,
    state: 'transactions-edit-currency-change',
    kind: 'route',
  },
  {
    name: 'transactions page, edit dialog with a version conflict',
    path: transactionsPath,
    state: 'transactions-edit-conflict',
    kind: 'route',
  },
  { name: 'transactions page, delete dialog open', path: transactionsPath, state: 'transactions-delete-open', kind: 'route' },
  {
    name: 'transactions page, undo with time left',
    path: transactionsPath,
    state: 'transactions-undo-time-left',
    kind: 'route',
  },
  { name: 'transactions page, undo warning', path: transactionsPath, state: 'transactions-undo-warning', kind: 'route' },
  {
    name: 'transactions page, undo at the extension limit',
    path: transactionsPath,
    state: 'transactions-undo-limit',
    kind: 'route',
  },
  { name: 'transactions page, undo window ended', path: transactionsPath, state: 'transactions-undo-ended', kind: 'route' },
  {
    name: 'transactions page, account not found',
    path: `/accounts/${TRANSACTIONS_MISSING_ACCOUNT_ID}/transactions`,
    state: 'transactions-not-found',
    kind: 'route',
  },
  // #394 (R-W40): the set-balance dialog in its states, and the page after an adjustment.
  { name: 'transactions page, set-balance dialog open', path: transactionsPath, state: 'set-balance-open', kind: 'route' },
  {
    name: 'transactions page, set-balance dialog with the adjustment and its preview',
    path: transactionsPath,
    state: 'set-balance-adjustment-preview',
    kind: 'route',
  },
  {
    name: 'transactions page, set-balance dialog with the opening balance chosen, owner',
    path: transactionsPath,
    state: 'set-balance-opening-owner',
    kind: 'route',
  },
  {
    name: 'transactions page, set-balance dialog with the opening balance unavailable, account has transactions',
    path: transactionsPath,
    state: 'set-balance-opening-has-transactions',
    kind: 'route',
  },
  {
    name: 'transactions page, set-balance dialog with the opening balance unavailable, member',
    path: transactionsPath,
    state: 'set-balance-opening-member',
    kind: 'route',
  },
  { name: 'transactions page, set-balance dialog with field errors', path: transactionsPath, state: 'set-balance-errors', kind: 'route' },
  {
    name: 'transactions page, set-balance dialog after a balance-changed refusal',
    path: transactionsPath,
    state: 'set-balance-changed',
    kind: 'route',
  },
  {
    name: 'transactions page, after a successful adjustment',
    path: transactionsPath,
    state: 'transactions-after-adjustment',
    kind: 'route',
  },
  { name: 'transactions page, edit dialog of an adjustment', path: transactionsPath, state: 'edit-adjustment', kind: 'route' },
  {
    name: 'transactions page, delete dialog and undo panel of an adjustment',
    path: transactionsPath,
    state: 'delete-adjustment-undo',
    kind: 'route',
  },
  // #461 (R-W47): the categories on the transactions page.
  {
    name: 'transactions page, add form with a category and a sub-category chosen',
    path: transactionsPath,
    state: 'transactions-category-controls',
    kind: 'route',
  },
  {
    name: 'transactions page, lines with each kind of category text',
    path: transactionsPath,
    state: 'transactions-category-lines',
    kind: 'route',
  },
  {
    name: 'transactions page, edit dialog after a choice that is no longer available',
    path: transactionsPath,
    state: 'transactions-category-stale',
    kind: 'route',
  },
  {
    name: 'transactions page, categories not loaded',
    path: transactionsPath,
    state: 'transactions-categories-unavailable',
    kind: 'route',
  },
  // #463: favourites first and the star toggles in the two forms.
  {
    name: 'transactions page, add form with favourites first and a marked category',
    path: transactionsPath,
    state: 'transactions-favourites-add',
    kind: 'route',
  },
  {
    name: 'transactions page, edit dialog with a marked sub-category',
    path: transactionsPath,
    state: 'transactions-favourites-edit',
    kind: 'route',
  },
  {
    name: 'transactions page, a marked entry that no longer exists',
    path: transactionsPath,
    state: 'transactions-favourite-gone',
    kind: 'route',
  },
  // The denial page of the same address, with its own stub: ledger.transactions is false (R-W29).
  { name: 'transactions, denial page', path: transactionsPath, state: 'alice-transactions-denied', kind: 'denied' },
];

export const auditedPages: readonly AuditedPage[] = [
  { name: 'home, signed out', path: '/', state: 'signed-out', kind: 'route' },
  { name: 'home, signed in as dev-alice', path: '/', state: 'alice', kind: 'route' },
  { name: 'home, signed in as dev-admin', path: '/', state: 'admin', kind: 'route' },
  { name: 'accounts, empty space, owner', path: '/accounts', state: 'accounts-empty-owner', kind: 'route' },
  { name: 'accounts, two accounts, owner', path: '/accounts', state: 'accounts-two-owner', kind: 'route' },
  { name: 'accounts, two accounts, member', path: '/accounts', state: 'accounts-two-member', kind: 'route' },
  { name: 'accounts, create form with field errors', path: '/accounts', state: 'accounts-form-errors', kind: 'route' },
  { name: 'accounts, rename form open', path: '/accounts', state: 'accounts-rename-open', kind: 'route' },
  { name: 'accounts, limit refusal shown', path: '/accounts', state: 'accounts-limit-refused', kind: 'route' },
  { name: 'accounts, list request failed', path: '/accounts', state: 'accounts-list-failed', kind: 'route' },
  { name: 'accounts, future-date warning, owner', path: '/accounts', state: 'accounts-future-warning-owner', kind: 'route' },
  { name: 'accounts, correction form open', path: '/accounts', state: 'accounts-correct-open', kind: 'route' },
  { name: 'accounts, correction field errors and date refusal', path: '/accounts', state: 'accounts-correct-errors', kind: 'route' },
  { name: 'accounts, delete confirmation open', path: '/accounts', state: 'accounts-delete-confirm-open', kind: 'route' },
  { name: 'accounts, account with transactions, owner', path: '/accounts', state: 'accounts-has-transactions-owner', kind: 'route' },
  { name: 'accounts, two accounts with warning, member', path: '/accounts', state: 'accounts-two-member-warning', kind: 'route' },
  ...TRANSACTION_LIST_STATES.map(
    (state): AuditedPage => ({
      name: `transaction list, ${state.slice('transaction-list-'.length).replaceAll('-', ' ')}`,
      path: '/transactions',
      state,
      kind: state === 'transaction-list-denied' ? 'denied' : 'route',
    }),
  ),
  ...TRANSACTIONS_ROWS,
  ...CATEGORIES_STATES.map(
    (state): AuditedPage => ({
      name: `categories page, ${state.slice('categories-'.length).replaceAll('-', ' ')}`,
      path: '/categories',
      state,
      kind: 'route',
    }),
  ),
  {
    name: 'scenarios, capability true (stubbed Pro manifest)',
    path: '/scenarios',
    state: 'alice-stubbed-pro-manifest',
    kind: 'route',
  },
  { name: 'scenarios, denial page', path: '/scenarios', state: 'alice', kind: 'denied' },
  { name: 'not found, signed in', path: '/no/such/page', state: 'alice', kind: 'not-found' },
  {
    name: 'home, manifest request failed',
    path: '/',
    state: 'alice-manifest-failed',
    kind: 'route',
  },
  { name: 'home, sign-out failed', path: '/', state: 'alice-logout-failed', kind: 'route' },
  ...legalRows,
  {
    name: 'privacy notice, en, signed in as dev-alice',
    path: '/privacy',
    state: 'alice',
    kind: 'legal',
    lang: 'en',
  },
  {
    name: 'terms, de, session lookup rate-limited',
    path: '/terms',
    state: 'me-rate-limited',
    kind: 'legal',
    lang: 'de',
  },
];
