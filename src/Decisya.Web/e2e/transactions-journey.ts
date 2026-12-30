// The path choice and the proof sets of the real-stack transactions journey (#417 G2 D10, R-W33).
// Pure data and functions: no Playwright import, so Vitest can load this file and pin every branch.
// The shape is the accounts journey's (accounts-journey.ts, R-W16).

export type TransactionsJourneyPath = 'own-accounts' | 'existing-account';

/** A fact is added to the journey's set only right after the assertion that proves it. */
export type TransactionsJourneyFact =
  | 'accounts-created'
  | 'row-link-opens-page'
  | 'register-loaded'
  | 'add-post-exact'
  | 'add-listed'
  | 'edit-put-version'
  | 'edit-listed'
  | 'move-sentence'
  | 'move-put-200'
  | 'move-listed'
  /** #477: the space list, filtered by part of a payee and by "Uncategorised", and its account link. */
  | 'space-list-filtered'
  /** #477: lines of two accounts in one list, newest first. */
  | 'space-list-two-accounts'
  /** #394 method 2 on the journey's own EUR account, before its first transaction. */
  | 'set-balance-opening'
  /** #394 method 1 later, with X-XSRF-TOKEN observed; the adjustment is then deleted. */
  | 'set-balance-adjustment'
  | 'delete-request-exact'
  | 'undo-offer-shown'
  | 'undo-restored'
  | 'extend-200'
  | 'final-delete-pending'
  | 'storage-clean'
  | 'isolation'
  | 'writes-only-own'
  /** #461: the category leg, on both paths; skipped only when the space has no free category place. */
  | 'category-created'
  | 'subcategory-created'
  /** #463: on the category the leg creates; deleting it later removes any mark. */
  | 'favourite-marked'
  | 'favourite-first-in-form'
  | 'favourite-unmarked'
  | 'choice-assigned-listed'
  | 'subcategory-deleted-keeps-category'
  | 'category-deleted-uncategorised'
  /** #462: read-only, at the category leg, only while the space's starter offer is open. */
  | 'starter-offer-shown'
  | 'starter-offer-withdrawn';

export const STARTER_OFFER_FACTS: readonly TransactionsJourneyFact[] = [
  'starter-offer-shown',
  'starter-offer-withdrawn',
];
export const STARTER_OFFER_SKIPPED_REASON = 'skipped: the space has no open starter offer';

export const CATEGORY_LEG_FACTS: readonly TransactionsJourneyFact[] = [
  'category-created',
  'subcategory-created',
  'favourite-marked',
  'favourite-first-in-form',
  'favourite-unmarked',
  'choice-assigned-listed',
  'subcategory-deleted-keeps-category',
  'category-deleted-uncategorised',
];

export const CATEGORY_ROOM_REQUIRED_MESSAGE =
  'The category leg of the transactions journey needs a free category place here: this user’s space has none.';
export const CATEGORY_LEG_SKIPPED_REASON = 'skipped: the space has no free category place';

export type CategoryLegChoice =
  | { readonly ok: true; readonly run: boolean }
  | { readonly ok: false; readonly message: string };

/**
 * Whether the category leg runs, from the list's usage (`limit` null = none). With a free place it
 * runs. Without one, a run that requires the full path (CI) fails before the leg writes, and a
 * persistent local stack skips it with a named reason.
 */
export function chooseCategoryLeg(used: number, limit: number | null, requiresFull: boolean): CategoryLegChoice {
  if (limit === null || used < limit) {
    return { ok: true, run: true };
  }
  return requiresFull ? { ok: false, message: CATEGORY_ROOM_REQUIRED_MESSAGE } : { ok: true, run: false };
}

export const OWN_ACCOUNTS_REQUIRED_MESSAGE =
  'The transactions journey needs the own-accounts path here: this user’s space has no room for two more accounts.';
export const NEEDS_ACCOUNT_OR_ROOM_MESSAGE =
  'The transactions journey needs an existing account or room for two new ones.';

export type TransactionsPathChoice =
  | { readonly ok: true; readonly path: TransactionsJourneyPath }
  | { readonly ok: false; readonly message: string };

/**
 * Picks the path from what the space holds: `accounts` listed and the plan's `limit` (null = none).
 * Never guesses. Room for two new accounts takes `own-accounts`. When the run requires it (CI's fresh
 * stack), any other outcome fails before a single write. Otherwise a space with an account takes
 * `existing-account` and an empty space with no room for two fails.
 */
export function chooseTransactionsPath(
  accounts: number,
  limit: number | null,
  requiresFull: boolean,
): TransactionsPathChoice {
  const hasRoomForTwo = limit === null || limit - accounts >= 2;
  if (hasRoomForTwo) {
    return { ok: true, path: 'own-accounts' };
  }
  if (requiresFull) {
    return { ok: false, message: OWN_ACCOUNTS_REQUIRED_MESSAGE };
  }
  if (accounts >= 1) {
    return { ok: true, path: 'existing-account' };
  }
  return { ok: false, message: NEEDS_ACCOUNT_OR_ROOM_MESSAGE };
}

const ALL_FACTS: readonly TransactionsJourneyFact[] = [
  'accounts-created',
  'row-link-opens-page',
  'register-loaded',
  'add-post-exact',
  'add-listed',
  'edit-put-version',
  'edit-listed',
  'move-sentence',
  'move-put-200',
  'move-listed',
  'space-list-filtered',
  'space-list-two-accounts',
  'set-balance-opening',
  'set-balance-adjustment',
  'delete-request-exact',
  'undo-offer-shown',
  'undo-restored',
  'extend-200',
  'final-delete-pending',
  'storage-clean',
  'isolation',
  'writes-only-own',
  ...CATEGORY_LEG_FACTS,
  ...STARTER_OFFER_FACTS,
];

/**
 * The exact set each path must have proved when it ends. The existing-account path creates no
 * account and moves nothing: it has one account only to hold its own transactions. It does not set a
 * balance either: method 2 needs an account that holds no transaction, which only an account the
 * journey created itself is known to be, and the adjustment is written on that same canary account
 * only (S393-01, M417-05 b, M394-05 e).
 */
export const REQUIRED_TRANSACTIONS_FACTS: Readonly<
  Record<TransactionsJourneyPath, readonly TransactionsJourneyFact[]>
> = {
  'own-accounts': ALL_FACTS,
  'existing-account': ALL_FACTS.filter(
    (fact) =>
      ![
        'accounts-created',
        'move-sentence',
        'move-put-200',
        'move-listed',
        'space-list-two-accounts',
        'set-balance-opening',
        'set-balance-adjustment',
      ].includes(fact),
  ),
};

/**
 * What an observed set lacks and what it holds beyond the path's set; both must be empty. A skipped
 * category leg takes its eight facts out of the set: proving one of them then counts as extra. A
 * space with no open starter offer takes the two offer facts out the same way.
 */
export function compareTransactionsFacts(
  path: TransactionsJourneyPath,
  proved: ReadonlySet<TransactionsJourneyFact>,
  categoryLeg = true,
  starterOffer = true,
): { readonly missing: TransactionsJourneyFact[]; readonly extra: TransactionsJourneyFact[] } {
  const required = REQUIRED_TRANSACTIONS_FACTS[path].filter(
    (fact) =>
      (categoryLeg || !CATEGORY_LEG_FACTS.includes(fact)) && (starterOffer || !STARTER_OFFER_FACTS.includes(fact)),
  );
  return {
    missing: required.filter((fact) => !proved.has(fact)),
    extra: [...proved].filter((fact) => !required.includes(fact)),
  };
}

/** How many accounts the path creates in the space: two canary accounts, or none. */
export function expectedAccountCreates(path: TransactionsJourneyPath): number {
  return path === 'own-accounts' ? 2 : 0;
}

const TRANSACTION_WRITE_PATH =
  /^\/api\/ledger\/transactions\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(\/undo|\/undo-extension)?$/;

/** The id of a transaction's own address (its item, undo or extension address), or null. */
export function idOfTransactionPath(pathname: string): string | null {
  return TRANSACTION_WRITE_PATH.exec(pathname)?.[1] ?? null;
}

/**
 * The observed write addresses whose id the run did not take from one of its own 201 answers. An
 * address that is not a transaction's own address counts too. Must be empty (M417-05).
 */
export function writesOutsideRun(createdIds: readonly string[], observedPaths: readonly string[]): string[] {
  const own = new Set(createdIds);
  return observedPaths.filter((path) => {
    const id = idOfTransactionPath(path);
    return id === null || !own.has(id);
  });
}

/** The synthetic texts the journey types: random per run, never a real name or note (M417-05). */
export function payeeCanary(token: string): string {
  return `Payee-${token}`;
}
export function noteCanary(token: string): string {
  return `Note-${token}`;
}

/** The one line the run reports: a test annotation and a console line carry the same text. */
export function transactionsPathReport(
  path: TransactionsJourneyPath,
  browser: string,
  accounts: number,
  limit: number | null,
  requiresFull: boolean,
): string {
  const limitText = limit === null ? 'no limit' : String(limit);
  return `${path} (${browser}, ${String(accounts)} accounts, limit ${limitText} at start, own-accounts path required: ${String(requiresFull)})`;
}
