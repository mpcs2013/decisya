// The path choice and the proof sets of the real-stack accounts journey (G2 D9, R-W16). Pure
// data and functions: no Playwright import, so Vitest can load this file and pin every branch.

export type JourneyPath = 'full' | 'topped-up' | 'at-limit';

/** A fact is added to the journey's set only right after the assertion that proves it. */
export type JourneyFact =
  | 'empty-state'
  | 'create-request-exact'
  | 'create-listed'
  | 'limit-refused-409'
  | 'limit-message'
  | 'rename-put-200'
  | 'rename-listed'
  | 'rename-restored'
  | 'rename-cancelled'
  | 'storage-clean'
  | 'no-client-cache'
  | 'isolation'
  // #393: the correction, the warning, the deletion and the freed place (G2 D8).
  | 'correct-put-200'
  | 'correct-listed'
  | 'future-warning'
  | 'correct-cancelled'
  | 'delete-cancelled'
  | 'delete-204'
  | 'freed-place-used'
  | 'journey-accounts-removed'
  // #417: on the at-limit path, when every listed account holds transactions, the page offers neither
  // the correction nor the deletion; the journey proves that instead of the two cancellations.
  | 'locked-by-transactions';

/**
 * What the at-limit path found on the account it renames: `controls` when that account offers the
 * Correct and Delete controls, `locked` when every listed account holds transactions (#417).
 */
export type LimitVariant = 'controls' | 'locked';

export const FRESH_STACK_MESSAGE =
  'The accounts journey needs a fresh stack: this user’s space already holds accounts.';
export const NEEDS_LIMITED_PLAN_MESSAGE =
  'The accounts journey needs a plan with an account limit and a readable list.';

export type PathChoice =
  | { readonly ok: true; readonly path: JourneyPath }
  | { readonly ok: false; readonly message: string };

/**
 * Picks the path from what the space holds. Never guesses: a plan with no limit fails. When the
 * run requires the full path (CI's fresh stack), any other path fails before a single write.
 */
export function choosePath(used: number, limit: number | null, requiresFull: boolean): PathChoice {
  if (limit === null) {
    return { ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE };
  }
  let path: JourneyPath;
  if (used >= limit) {
    path = 'at-limit';
  } else if (used === 0) {
    path = 'full';
  } else {
    path = 'topped-up';
  }
  if (requiresFull && path !== 'full') {
    return { ok: false, message: FRESH_STACK_MESSAGE };
  }
  return { ok: true, path };
}

const ALL_FACTS: readonly JourneyFact[] = [
  'empty-state',
  'create-request-exact',
  'create-listed',
  'limit-refused-409',
  'limit-message',
  'rename-put-200',
  'rename-listed',
  'rename-restored',
  'rename-cancelled',
  'storage-clean',
  'no-client-cache',
  'isolation',
  'correct-put-200',
  'correct-listed',
  'future-warning',
  'correct-cancelled',
  'delete-cancelled',
  'delete-204',
  'freed-place-used',
  'journey-accounts-removed',
  'locked-by-transactions',
];

function without(...omitted: readonly JourneyFact[]): readonly JourneyFact[] {
  return ALL_FACTS.filter((fact) => !omitted.includes(fact));
}

/**
 * The exact set each path must have proved when it ends. The journey writes (corrects, deletes) only
 * accounts it created in the same run, so `topped-up` has no restore of Marco's name, and `at-limit`
 * proves only the two cancellations: it sends no DELETE and no PUT of an opening balance.
 */
export const REQUIRED_FACTS: Readonly<Record<JourneyPath, readonly JourneyFact[]>> = {
  full: without('rename-restored', 'locked-by-transactions'),
  'topped-up': without('empty-state', 'rename-restored', 'locked-by-transactions'),
  'at-limit': without(
    'locked-by-transactions',
    'empty-state',
    'create-request-exact',
    'create-listed',
    'correct-put-200',
    'correct-listed',
    'future-warning',
    'delete-204',
    'freed-place-used',
    'journey-accounts-removed',
  ),
};

/**
 * The at-limit set when every listed account holds transactions: the two cancellations cannot run
 * (the controls are absent), so the absence of those controls and the sentence are proved instead.
 */
export const REQUIRED_FACTS_AT_LIMIT_LOCKED: readonly JourneyFact[] = [
  ...REQUIRED_FACTS['at-limit'].filter((fact) => fact !== 'correct-cancelled' && fact !== 'delete-cancelled'),
  'locked-by-transactions',
];

/** The set a path must have proved; the variant matters on the at-limit path only. */
export function requiredFacts(path: JourneyPath, variant: LimitVariant = 'controls'): readonly JourneyFact[] {
  return path === 'at-limit' && variant === 'locked' ? REQUIRED_FACTS_AT_LIMIT_LOCKED : REQUIRED_FACTS[path];
}

/** One listed account and which of the two controls it offers. */
export interface ListedAccountControls {
  readonly name: string;
  readonly offersCorrect: boolean;
  readonly offersDelete: boolean;
}

export type RenameTarget =
  | { readonly ok: true; readonly name: string; readonly variant: LimitVariant }
  | { readonly ok: false; readonly message: string };

export const NO_RENAME_TARGET_MESSAGE =
  'The at-limit path found no account to rename, or accounts whose controls disagree with each other.';

/**
 * Picks the account the at-limit path renames: the first that offers both the Correct and the Delete
 * control (variant `controls`). When no listed account offers either, every account holds transactions
 * and the first is taken (variant `locked`). An empty list, or an account offering only one of the two
 * controls, fails before any write: the page is not in a state the journey understands.
 */
export function chooseRenameTarget(listed: readonly ListedAccountControls[]): RenameTarget {
  const withControls = listed.find((row) => row.offersCorrect && row.offersDelete);
  if (withControls !== undefined) {
    return { ok: true, name: withControls.name, variant: 'controls' };
  }
  const first = listed[0];
  if (first !== undefined && listed.every((row) => !row.offersCorrect && !row.offersDelete)) {
    return { ok: true, name: first.name, variant: 'locked' };
  }
  return { ok: false, message: NO_RENAME_TARGET_MESSAGE };
}

/** What an observed set lacks and what it holds beyond the path's set; both must be empty. */
export function compareFacts(
  path: JourneyPath,
  proved: ReadonlySet<JourneyFact>,
  variant: LimitVariant = 'controls',
): { readonly missing: JourneyFact[]; readonly extra: JourneyFact[] } {
  const required = requiredFacts(path, variant);
  return {
    missing: required.filter((fact) => !proved.has(fact)),
    extra: [...proved].filter((fact) => !required.includes(fact)),
  };
}

/**
 * How many 201 answers the path must observe: all of the limit, or what was still missing, plus the
 * one create into the place a deletion freed. The at-limit path deletes nothing and creates nothing.
 */
export function expectedCreates(path: JourneyPath, used: number, limit: number): number {
  if (path === 'full') {
    return limit + 1;
  }
  return path === 'topped-up' ? limit - used + 1 : 0;
}

/**
 * The listed names this run may delete: exactly those it created (S393-01 c, e). The match is on the
 * whole name: a name of an earlier run, one of Marco's, or one that is a prefix or an extension of a
 * journey name is never returned. Order and repeats follow the list.
 */
export function deletableNames(createdThisRun: readonly string[], listedNames: readonly string[]): string[] {
  const own = new Set(createdThisRun);
  return listedNames.filter((name) => own.has(name));
}

/** The listed names this run did not create. On the full path any such name fails the run. */
export function foreignNames(createdThisRun: readonly string[], listedNames: readonly string[]): string[] {
  const own = new Set(createdThisRun);
  return listedNames.filter((name) => !own.has(name));
}

const DELETE_PATH = /^\/api\/ledger\/accounts\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/;

/** The id of a DELETE address, or null when the path is not an account's own address. */
export function idOfDeletePath(pathname: string): string | null {
  return DELETE_PATH.exec(pathname)?.[1] ?? null;
}

/**
 * The observed DELETE addresses whose id the run did not take from one of its own 201 answers
 * (S393-01 a). An address that is not an account's own address counts too. Must be empty.
 */
export function deletesOutsideRun(createdIds: readonly string[], observedPaths: readonly string[]): string[] {
  const own = new Set(createdIds);
  return observedPaths.filter((path) => {
    const id = idOfDeletePath(path);
    return id === null || !own.has(id);
  });
}

/** The one line the run reports: a test annotation and a console line carry the same text. */
export function pathReport(
  path: JourneyPath,
  browser: string,
  used: number,
  limit: number,
  requiresFull: boolean,
): string {
  return `${path} (${browser}, used ${String(used)} of ${String(limit)} at start, full path required: ${String(requiresFull)})`;
}
