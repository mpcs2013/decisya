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
  | 'isolation';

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
];

function without(...omitted: readonly JourneyFact[]): readonly JourneyFact[] {
  return ALL_FACTS.filter((fact) => !omitted.includes(fact));
}

/** The exact set each path must have proved when it ends. */
export const REQUIRED_FACTS: Readonly<Record<JourneyPath, readonly JourneyFact[]>> = {
  full: without('rename-restored'),
  'topped-up': without('empty-state'),
  'at-limit': without('empty-state', 'create-request-exact', 'create-listed'),
};

/** What an observed set lacks and what it holds beyond the path's set; both must be empty. */
export function compareFacts(
  path: JourneyPath,
  proved: ReadonlySet<JourneyFact>,
): { readonly missing: JourneyFact[]; readonly extra: JourneyFact[] } {
  const required = REQUIRED_FACTS[path];
  return {
    missing: required.filter((fact) => !proved.has(fact)),
    extra: [...proved].filter((fact) => !required.includes(fact)),
  };
}

/** How many 201 answers the path must observe: all of the limit, or what was still missing. */
export function expectedCreates(path: JourneyPath, used: number, limit: number): number {
  if (path === 'full') {
    return limit;
  }
  return path === 'topped-up' ? limit - used : 0;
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
