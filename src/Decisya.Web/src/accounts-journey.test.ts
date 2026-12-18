import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  chooseRenameTarget,
  choosePath,
  compareFacts,
  deletableNames,
  deletesOutsideRun,
  expectedCreates,
  foreignNames,
  FRESH_STACK_MESSAGE,
  idOfDeletePath,
  NEEDS_LIMITED_PLAN_MESSAGE,
  NO_RENAME_TARGET_MESSAGE,
  pathReport,
  REQUIRED_FACTS,
  REQUIRED_FACTS_AT_LIMIT_LOCKED,
  requiredFacts,
  type JourneyFact,
  type JourneyPath,
  type ListedAccountControls,
} from '../e2e/accounts-journey';

// R-W16: the journey cannot pass vacuously. The path choice and the proof sets live in one pure
// module; this test pins every branch and every set.

const webRoot = fileURLToPath(new URL('../', import.meta.url));
const skipped = new Set(['node_modules', 'test-results', 'playwright-report', 'dist']);

function walk(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (skipped.has(entry.name)) {
      return [];
    }
    const full = join(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

describe('choosePath', () => {
  it.each<[number, number | null, boolean, string]>([
    [0, 2, false, 'full'],
    [1, 2, false, 'topped-up'],
    [2, 2, false, 'at-limit'],
    [3, 2, false, 'at-limit'],
    [0, 2, true, 'full'],
    [0, 1, false, 'full'],
    [1, 3, false, 'topped-up'],
    [2, 3, false, 'topped-up'],
  ])('used %i of limit %s (required full: %s) is %s', (used, limit, requiresFull, path) => {
    expect(choosePath(used, limit, requiresFull)).toEqual({ ok: true, path });
  });

  it.each<[number, number, string]>([
    [1, 2, FRESH_STACK_MESSAGE],
    [2, 2, FRESH_STACK_MESSAGE],
    [5, 2, FRESH_STACK_MESSAGE],
  ])('fails used %i of %i when the run requires the full path', (used, limit, message) => {
    expect(choosePath(used, limit, true)).toEqual({ ok: false, message });
  });

  it('fails a plan with no limit, whatever the flag says', () => {
    expect(choosePath(0, null, false)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
    expect(choosePath(0, null, true)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
    expect(choosePath(3, null, false)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
  });

  it('uses the fixed fresh-stack message', () => {
    expect(FRESH_STACK_MESSAGE).toBe(
      'The accounts journey needs a fresh stack: this user’s space already holds accounts.',
    );
  });
});

describe('the proof sets', () => {
  const all: JourneyFact[] = [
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

  it('pins the three sets exactly (R-W22)', () => {
    expect([...REQUIRED_FACTS.full].sort()).toEqual(
      all.filter((f) => !['rename-restored', 'locked-by-transactions'].includes(f)).sort(),
    );
    expect([...REQUIRED_FACTS['topped-up']].sort()).toEqual(
      all.filter((f) => !['empty-state', 'rename-restored', 'locked-by-transactions'].includes(f)).sort(),
    );
    expect([...REQUIRED_FACTS['at-limit']].sort()).toEqual(
      all
        .filter(
          (f) =>
            ![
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
            ].includes(f),
        )
        .sort(),
    );
  });

  it('lets the at-limit path prove only the two cancellations of the new writes', () => {
    const atLimit = REQUIRED_FACTS['at-limit'];
    expect(atLimit).toContain('correct-cancelled');
    expect(atLimit).toContain('delete-cancelled');
    expect(atLimit).not.toContain('delete-204');
    expect(atLimit).not.toContain('correct-put-200');
    expect(atLimit).toContain('rename-restored');
  });

  it('pins the at-limit set when every account holds transactions (#417)', () => {
    const locked = requiredFacts('at-limit', 'locked');
    expect([...locked].sort()).toEqual(
      [
        ...REQUIRED_FACTS['at-limit'].filter((f) => f !== 'correct-cancelled' && f !== 'delete-cancelled'),
        'locked-by-transactions',
      ].sort(),
    );
    expect(locked).toContain('locked-by-transactions');
    expect(locked).toContain('rename-restored');
    expect(locked).toContain('rename-put-200');
    expect(locked).not.toContain('correct-cancelled');
    expect(locked).not.toContain('delete-cancelled');
    expect(locked).not.toContain('delete-204');
    expect(locked).not.toContain('correct-put-200');
    expect(REQUIRED_FACTS['at-limit']).not.toContain('locked-by-transactions');
  });

  it('uses the variant on the at-limit path only', () => {
    for (const path of ['full', 'topped-up'] as const) {
      expect(requiredFacts(path, 'locked')).toEqual(REQUIRED_FACTS[path]);
      expect(requiredFacts(path)).toEqual(REQUIRED_FACTS[path]);
    }
    expect(requiredFacts('at-limit')).toEqual(REQUIRED_FACTS['at-limit']);
  });

  it('is never vacuous on the locked variant: each fact is needed and the controls variant fails it', () => {
    for (const fact of REQUIRED_FACTS_AT_LIMIT_LOCKED) {
      const proved = new Set(REQUIRED_FACTS_AT_LIMIT_LOCKED.filter((other) => other !== fact));
      expect(compareFacts('at-limit', proved, 'locked').missing, `without ${fact}`).toEqual([fact]);
    }
    expect(compareFacts('at-limit', new Set(REQUIRED_FACTS_AT_LIMIT_LOCKED), 'locked')).toEqual({ missing: [], extra: [] });
    // A locked run that proves the cancellations, or a controls run that proves the lock, fails.
    expect(compareFacts('at-limit', new Set(REQUIRED_FACTS_AT_LIMIT_LOCKED), 'controls')).toEqual({
      missing: ['correct-cancelled', 'delete-cancelled'],
      extra: ['locked-by-transactions'],
    });
    expect(compareFacts('at-limit', new Set(REQUIRED_FACTS['at-limit']), 'locked')).toEqual({
      missing: ['locked-by-transactions'],
      extra: ['correct-cancelled', 'delete-cancelled'],
    });
    expect(compareFacts('full', new Set([...REQUIRED_FACTS.full, 'locked-by-transactions'])).extra).toEqual([
      'locked-by-transactions',
    ]);
  });

  it('does not restore Marco\'s name on topped-up: the rename targets the journey\'s own account', () => {
    expect(REQUIRED_FACTS['topped-up']).not.toContain('rename-restored');
    expect(REQUIRED_FACTS['topped-up']).toContain('journey-accounts-removed');
    expect(REQUIRED_FACTS.full).toContain('journey-accounts-removed');
  });

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])('accepts exactly the %s set', (path) => {
    expect(compareFacts(path, new Set(REQUIRED_FACTS[path]))).toEqual({ missing: [], extra: [] });
  });

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])(
    'fails the %s set when any one fact is removed (a skipped step or a removed assertion)',
    (path) => {
      for (const fact of REQUIRED_FACTS[path]) {
        const proved = new Set(REQUIRED_FACTS[path].filter((other) => other !== fact));
        expect(compareFacts(path, proved).missing, `without ${fact}`).toEqual([fact]);
      }
    },
  );

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])(
    'fails the %s set when a fact of another path is added',
    (path) => {
      for (const fact of all.filter((candidate) => !REQUIRED_FACTS[path].includes(candidate))) {
        const proved = new Set([...REQUIRED_FACTS[path], fact]);
        expect(compareFacts(path, proved).extra, `with ${fact}`).toEqual([fact]);
      }
    },
  );

  it('counts the creates each path must observe, the create into the freed place included', () => {
    expect(expectedCreates('full', 0, 2)).toBe(3);
    expect(expectedCreates('topped-up', 1, 2)).toBe(2);
    expect(expectedCreates('topped-up', 2, 5)).toBe(4);
    expect(expectedCreates('at-limit', 2, 2)).toBe(0);
  });

  it('writes the path report line', () => {
    expect(pathReport('full', 'firefox', 0, 2, true)).toBe(
      'full (firefox, used 0 of 2 at start, full path required: true)',
    );
    expect(pathReport('at-limit', 'chromium', 2, 2, false)).toBe(
      'at-limit (chromium, used 2 of 2 at start, full path required: false)',
    );
  });
});

describe('chooseRenameTarget: the at-limit rename target (#417)', () => {
  const both = (name: string): ListedAccountControls => ({ name, offersCorrect: true, offersDelete: true });
  const locked = (name: string): ListedAccountControls => ({ name, offersCorrect: false, offersDelete: false });

  it('takes the first account that offers both controls', () => {
    expect(chooseRenameTarget([locked('A'), both('B'), both('C')])).toEqual({ ok: true, name: 'B', variant: 'controls' });
    expect(chooseRenameTarget([both('A'), locked('B')])).toEqual({ ok: true, name: 'A', variant: 'controls' });
  });

  it('takes the first account as locked when no account offers either control', () => {
    expect(chooseRenameTarget([locked('A'), locked('B')])).toEqual({ ok: true, name: 'A', variant: 'locked' });
  });

  it('fails an empty list and an account that offers only one control, before any write', () => {
    expect(chooseRenameTarget([])).toEqual({ ok: false, message: NO_RENAME_TARGET_MESSAGE });
    expect(chooseRenameTarget([{ name: 'A', offersCorrect: true, offersDelete: false }])).toEqual({
      ok: false,
      message: NO_RENAME_TARGET_MESSAGE,
    });
    expect(chooseRenameTarget([locked('A'), { name: 'B', offersCorrect: false, offersDelete: true }])).toEqual({
      ok: false,
      message: NO_RENAME_TARGET_MESSAGE,
    });
  });
});

describe('the at-limit rename is always given back (#417)', () => {
  const spec = readFileSync(join(webRoot, 'e2e/accounts.spec.ts'), 'utf8');

  it('registers a restore before the rename is sent and restores it in an afterEach hook', () => {
    expect(spec).toContain('test.afterEach(');
    expect(spec).toContain('pendingRestore = { from: original, to: canary }');
    expect(spec.indexOf('pendingRestore = { from: original, to: canary }')).toBeLessThan(
      spec.indexOf('await renameFirst(original, canary)'),
    );
    expect(spec).toContain('pendingRestore = null;');
  });

  it('proves the locked variant by the sentence and the absence of both controls', () => {
    expect(spec).toContain('toContainText(HAS_TRANSACTIONS_SENTENCE)');
    expect(spec).toContain("prove('locked-by-transactions')");
    expect(spec).toContain('compareFacts(path, proved, variant)');
  });
});

describe('deletableNames: only what this run created (S393-01 c, e; R-W22)', () => {
  const run = ['Journey EUR abc12345', 'Canary-abc12345', 'Journey Again abc12345'];

  it('returns the listed names that this run created, in the order of the list', () => {
    expect(deletableNames(run, ['Journey Again abc12345', 'Canary-abc12345', 'Journey EUR abc12345'])).toEqual([
      'Journey Again abc12345',
      'Canary-abc12345',
      'Journey EUR abc12345',
    ]);
  });

  it('never returns a name of Marco\'s, of an earlier run or of another space', () => {
    const listed = ['Everyday', 'Savings', 'Journey EUR 0badc0de', 'Journey JPY 0badc0de', ...run];
    expect(deletableNames(run, listed)).toEqual(run);
    expect(deletableNames(run, ['Everyday', 'Savings', 'Journey EUR 0badc0de'])).toEqual([]);
  });

  it('never returns a name that is only a prefix or an extension of a journey name', () => {
    expect(deletableNames(run, ['Journey EUR abc1234', 'Journey EUR abc123456', 'Journey', 'Journey EUR abc12345 '])).toEqual([]);
    expect(deletableNames(['Journey'], ['Journey EUR abc12345', 'Journey'])).toEqual(['Journey']);
    expect(deletableNames(run, ['journey eur abc12345'])).toEqual([]);
  });

  it('returns nothing when the run created nothing, and nothing from an empty list', () => {
    expect(deletableNames([], ['Everyday', 'Journey EUR abc12345'])).toEqual([]);
    expect(deletableNames(run, [])).toEqual([]);
  });

  it('names the foreign accounts of a space, which fail the full path instead of being deleted', () => {
    expect(foreignNames(run, ['Everyday', ...run, 'Journey EUR 0badc0de'])).toEqual(['Everyday', 'Journey EUR 0badc0de']);
    expect(foreignNames(run, run)).toEqual([]);
    expect(foreignNames([], ['Everyday'])).toEqual(['Everyday']);
  });
});

describe('every DELETE addresses an account of this run (S393-01 a)', () => {
  const own = ['3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b', 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d'];

  it('reads the id of an account\'s own address only', () => {
    expect(idOfDeletePath(`/api/ledger/accounts/${own[0] ?? ''}`)).toBe(own[0]);
    expect(idOfDeletePath('/api/ledger/accounts')).toBeNull();
    expect(idOfDeletePath(`/api/ledger/accounts/${own[0] ?? ''}/name`)).toBeNull();
    expect(idOfDeletePath(`/api/ledger/accounts/${(own[0] ?? '').toUpperCase()}`)).toBeNull();
    expect(idOfDeletePath('/api/ledger/accounts/..')).toBeNull();
  });

  it('accepts addresses whose ids this run took from its own 201 answers', () => {
    expect(deletesOutsideRun(own, own.map((id) => `/api/ledger/accounts/${id}`))).toEqual([]);
    expect(deletesOutsideRun(own, [])).toEqual([]);
  });

  it('reports an id of another account, an odd address, and any DELETE when the run created nothing', () => {
    const foreign = '00000000-0000-4000-8000-000000000001';
    expect(deletesOutsideRun(own, [`/api/ledger/accounts/${own[0] ?? ''}`, `/api/ledger/accounts/${foreign}`])).toEqual([
      `/api/ledger/accounts/${foreign}`,
    ]);
    expect(deletesOutsideRun(own, ['/api/ledger/accounts'])).toEqual(['/api/ledger/accounts']);
    expect(deletesOutsideRun([], [`/api/ledger/accounts/${foreign}`])).toEqual([`/api/ledger/accounts/${foreign}`]);
  });
});

describe('the journey deletes only its own accounts, found by exact name (S393-01 b, d)', () => {
  const spec = readFileSync(join(webRoot, 'e2e/accounts.spec.ts'), 'utf8');
  const journey = spec.slice(spec.indexOf("test('accounts journey on the real stack'"), spec.indexOf('// Layer 2: stubbed API answers.'));

  it('locates the delete control by its exact accessible name and never by substring', () => {
    expect(spec).toContain("name: `${DELETE_ACTION} ${name}`, exact: true");
    expect(journey).not.toMatch(/getByRole\('button',\s*\{\s*name:\s*DELETE_ACTION\s*\}/);
    expect(journey).not.toMatch(/getByText\([^)]*Delete/);
  });

  it('deletes through deletableNames and fails on a foreign name on the full path', () => {
    expect(journey).toContain('deletableNames(ownNames, listed)');
    expect(journey).toContain('foreignNames(ownNames, listed)');
    expect(journey).toContain('deletesOutsideRun(everCreatedIds, observedDeletes)');
  });

  it('sends no DELETE and no correction on the at-limit path, and says so', () => {
    expect(journey).toContain("the at-limit path sends no DELETE");
    expect(journey).toContain('expect(observedDeletes, ');
  });

  it('takes each id from the 201 answer of its own create', () => {
    expect(journey).toContain('everCreatedIds.push(id)');
    expect(spec).toContain("status === 201 ? ((await response.json()) as { id: string }).id : null");
  });

  it('does not delete in a loop over every listed account', () => {
    expect(journey).not.toMatch(/\.locator\('\.account'\)\.(all|nth)\(/);
    expect(journey).not.toMatch(/for \(const [a-z]+ of listed\)/);
  });
});

describe('the journey observes and never fulfils (M342-05 b)', () => {
  const spec = readFileSync(join(webRoot, 'e2e/accounts.spec.ts'), 'utf8');
  const start = spec.indexOf("test('accounts journey on the real stack'");
  const end = spec.indexOf('// Layer 2: stubbed API answers.');

  it('finds the journey in the spec', () => {
    expect(start).toBeGreaterThan(-1);
    expect(end).toBeGreaterThan(start);
  });

  it('registers no route and calls no stub inside the journey', () => {
    const journey = spec.slice(start, end);
    expect(journey.length).toBeGreaterThan(3000);
    expect(journey).not.toMatch(/\.route\(|\.fulfill\(|stubLedger|stubRole|stubCapabilities|openStubbed/);
  });

  it('proves a fact only through prove(), and checks the sets at the end', () => {
    const journey = spec.slice(start, end);
    expect(journey).toContain('compareFacts(path, proved, variant)');
    expect(journey).toContain('accounts-journey-path');
  });
});

describe('the flag that requires the full path', () => {
  const variable = 'GITHUB' + '_ACTIONS';
  const files = walk(webRoot).filter((file) => /\.(ts|tsx|js|json|html)$/.test(file));

  it('is read by accountsJourneyRequiresFullPath exactly as `=== true`', () => {
    const support = readFileSync(join(webRoot, 'e2e/support.ts'), 'utf8');
    const start = support.indexOf('export function accountsJourneyRequiresFullPath');
    expect(start).toBeGreaterThan(-1);
    const end = support.indexOf('\n}\n', start);
    const body = support.slice(start, end);
    expect(body).toContain(`return process.env.${variable} === 'true';`);
    expect(body.split('process.env').length - 1).toBe(1);
  });

  it('is read nowhere else under src/Decisya.Web', () => {
    expect(files.length).toBeGreaterThan(30);
    const holders = files
      .filter((file) => readFileSync(file, 'utf8').includes(variable))
      .map((file) => relative(webRoot, file).replaceAll('\\', '/'));
    expect(holders).toEqual(['e2e/support.ts']);
  });
});
