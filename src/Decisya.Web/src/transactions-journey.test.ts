import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  CATEGORY_LEG_FACTS,
  CATEGORY_LEG_SKIPPED_REASON,
  CATEGORY_ROOM_REQUIRED_MESSAGE,
  chooseCategoryLeg,
  chooseTransactionsPath,
  compareTransactionsFacts,
  expectedAccountCreates,
  idOfTransactionPath,
  NEEDS_ACCOUNT_OR_ROOM_MESSAGE,
  noteCanary,
  OWN_ACCOUNTS_REQUIRED_MESSAGE,
  payeeCanary,
  REQUIRED_TRANSACTIONS_FACTS,
  STARTER_OFFER_FACTS,
  STARTER_OFFER_SKIPPED_REASON,
  transactionsPathReport,
  writesOutsideRun,
  type TransactionsJourneyFact,
  type TransactionsJourneyPath,
} from '../e2e/transactions-journey';

// R-W33: the transactions journey cannot pass vacuously. The path choice and the proof sets live in
// one pure module; this test pins every branch and every set, and reads the config and the spec.

const webRoot = fileURLToPath(new URL('../', import.meta.url));
const paths: readonly TransactionsJourneyPath[] = ['own-accounts', 'existing-account'];

describe('chooseTransactionsPath', () => {
  it.each<[number, number | null, boolean, TransactionsJourneyPath]>([
    [0, 2, false, 'own-accounts'],
    [0, 2, true, 'own-accounts'],
    [0, 3, false, 'own-accounts'],
    [1, 3, false, 'own-accounts'],
    [1, 3, true, 'own-accounts'],
    [0, null, false, 'own-accounts'],
    [7, null, true, 'own-accounts'],
    [1, 2, false, 'existing-account'],
    [2, 2, false, 'existing-account'],
    [3, 4, false, 'existing-account'],
    [5, 5, false, 'existing-account'],
  ])('%i accounts, limit %s, own-accounts required %s: %s', (accounts, limit, requiresFull, path) => {
    expect(chooseTransactionsPath(accounts, limit, requiresFull)).toEqual({ ok: true, path });
  });

  it.each<[number, number | null]>([
    [1, 2],
    [2, 2],
    [3, 4],
    [0, 1],
    [1, 1],
  ])('fails %i accounts, limit %s when the run requires own-accounts', (accounts, limit) => {
    expect(chooseTransactionsPath(accounts, limit, true)).toEqual({
      ok: false,
      message: OWN_ACCOUNTS_REQUIRED_MESSAGE,
    });
  });

  it('fails an empty space with no room for two, whatever else', () => {
    expect(chooseTransactionsPath(0, 1, false)).toEqual({ ok: false, message: NEEDS_ACCOUNT_OR_ROOM_MESSAGE });
    expect(chooseTransactionsPath(0, 0, false)).toEqual({ ok: false, message: NEEDS_ACCOUNT_OR_ROOM_MESSAGE });
  });

  it('uses fixed messages', () => {
    expect(OWN_ACCOUNTS_REQUIRED_MESSAGE).toBe(
      'The transactions journey needs the own-accounts path here: this user’s space has no room for two more accounts.',
    );
    expect(NEEDS_ACCOUNT_OR_ROOM_MESSAGE).toBe('The transactions journey needs an existing account or room for two new ones.');
  });
});

describe('the proof sets', () => {
  const all: TransactionsJourneyFact[] = [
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
    // #461 (R-W47): the category leg, on both paths.
    'category-created',
    'subcategory-created',
    // #463: the three favourite facts of the same leg.
    'favourite-marked',
    'favourite-first-in-form',
    'favourite-unmarked',
    'choice-assigned-listed',
    'subcategory-deleted-keeps-category',
    'category-deleted-uncategorised',
    // #462: the starter offer, read only, on both paths.
    'starter-offer-shown',
    'starter-offer-withdrawn',
    // #477: the space's transaction list on the real stack.
    'space-list-filtered',
    'space-list-two-accounts',
  ];
  // The facts only the own-accounts path proves: it creates, moves and sets a balance on accounts of its own.
  const ownOnly: TransactionsJourneyFact[] = [
    'accounts-created',
    'move-sentence',
    'move-put-200',
    'move-listed',
    'set-balance-opening',
    'set-balance-adjustment',
    'space-list-two-accounts',
  ];

  it('pins both sets exactly (R-W33, R-W40)', () => {
    expect([...REQUIRED_TRANSACTIONS_FACTS['own-accounts']].sort()).toEqual([...all].sort());
    expect([...REQUIRED_TRANSACTIONS_FACTS['existing-account']].sort()).toEqual(
      all.filter((fact) => !ownOnly.includes(fact)).sort(),
    );
  });

  it('sets a balance on the own-accounts path only: method 2 first, the adjustment later (R-W40)', () => {
    expect(REQUIRED_TRANSACTIONS_FACTS['own-accounts']).toContain('set-balance-opening');
    expect(REQUIRED_TRANSACTIONS_FACTS['own-accounts']).toContain('set-balance-adjustment');
    expect(REQUIRED_TRANSACTIONS_FACTS['existing-account']).not.toContain('set-balance-opening');
    expect(REQUIRED_TRANSACTIONS_FACTS['existing-account']).not.toContain('set-balance-adjustment');
  });

  it('proves the real round trip on both paths: the delete with its confirm header, one undo, one extension', () => {
    for (const path of paths) {
      const set = REQUIRED_TRANSACTIONS_FACTS[path];
      for (const fact of [
        'add-post-exact',
        'edit-put-version',
        'delete-request-exact',
        'undo-offer-shown',
        'undo-restored',
        'extend-200',
        'final-delete-pending',
        'storage-clean',
        'isolation',
        'writes-only-own',
      ] as const) {
        expect(set, `${path} proves ${fact}`).toContain(fact);
      }
    }
  });

  it('moves a line only on the own-accounts path', () => {
    expect(REQUIRED_TRANSACTIONS_FACTS['own-accounts']).toContain('move-put-200');
    expect(REQUIRED_TRANSACTIONS_FACTS['existing-account']).not.toContain('move-put-200');
    expect(REQUIRED_TRANSACTIONS_FACTS['existing-account']).not.toContain('accounts-created');
  });

  it.each(paths)('accepts exactly the %s set', (path) => {
    expect(compareTransactionsFacts(path, new Set(REQUIRED_TRANSACTIONS_FACTS[path]))).toEqual({
      missing: [],
      extra: [],
    });
  });

  it.each(paths)('fails the %s set when any one fact is removed (a skipped step or a removed assertion)', (path) => {
    for (const fact of REQUIRED_TRANSACTIONS_FACTS[path]) {
      const proved = new Set(REQUIRED_TRANSACTIONS_FACTS[path].filter((other) => other !== fact));
      expect(compareTransactionsFacts(path, proved).missing, `without ${fact}`).toEqual([fact]);
    }
  });

  it.each(paths)('fails the %s set when a fact of the other path is added', (path) => {
    for (const fact of all.filter((candidate) => !REQUIRED_TRANSACTIONS_FACTS[path].includes(candidate))) {
      const proved = new Set([...REQUIRED_TRANSACTIONS_FACTS[path], fact]);
      expect(compareTransactionsFacts(path, proved).extra, `with ${fact}`).toEqual([fact]);
    }
  });

  it('fails an empty set with every fact missing', () => {
    expect(compareTransactionsFacts('own-accounts', new Set()).missing).toHaveLength(all.length);
  });

  it('counts the accounts each path creates', () => {
    expect(expectedAccountCreates('own-accounts')).toBe(2);
    expect(expectedAccountCreates('existing-account')).toBe(0);
  });

  it('writes the path report line', () => {
    expect(transactionsPathReport('own-accounts', 'firefox-ledger', 0, 2, true)).toBe(
      'own-accounts (firefox-ledger, 0 accounts, limit 2 at start, own-accounts path required: true)',
    );
    expect(transactionsPathReport('existing-account', 'chromium-ledger', 2, null, false)).toBe(
      'existing-account (chromium-ledger, 2 accounts, limit no limit at start, own-accounts path required: false)',
    );
  });
});

describe('the category leg (#461, R-W47)', () => {
  it.each<[number, number | null, boolean, boolean]>([
    [0, 5, true, true],
    [4, 5, false, true],
    [9, null, true, true],
    [5, 5, false, false],
    [7, 5, false, false],
  ])('%i used of %s, full path required %s: runs %s', (used, limit, requiresFull, run) => {
    expect(chooseCategoryLeg(used, limit, requiresFull)).toEqual({ ok: true, run });
  });

  it('fails a required run with no free place', () => {
    expect(chooseCategoryLeg(5, 5, true)).toEqual({ ok: false, message: CATEGORY_ROOM_REQUIRED_MESSAGE });
    expect(CATEGORY_LEG_SKIPPED_REASON).toBe('skipped: the space has no free category place');
  });

  it('takes the eight facts out of the set only when the leg is skipped', () => {
    const rest = REQUIRED_TRANSACTIONS_FACTS['own-accounts'].filter((fact) => !CATEGORY_LEG_FACTS.includes(fact));
    expect(CATEGORY_LEG_FACTS).toHaveLength(8);
    expect(compareTransactionsFacts('own-accounts', new Set(rest), false)).toEqual({ missing: [], extra: [] });
    expect(compareTransactionsFacts('own-accounts', new Set(rest)).missing).toEqual([...CATEGORY_LEG_FACTS]);
    expect(
      compareTransactionsFacts('own-accounts', new Set([...rest, 'category-created']), false).extra,
    ).toEqual(['category-created']);
  });

  it('adds each fact of the leg in the spec right after an assertion', () => {
    const spec = readFileSync(join(webRoot, 'e2e/transactions-journey.spec.ts'), 'utf8');
    expect(spec).toContain('chooseCategoryLeg(');
    for (const fact of CATEGORY_LEG_FACTS) {
      expect(spec, fact).toMatch(new RegExp(`(?:expect[^\\n]*|\\);)\\n\\s*prove\\('${fact}'\\);`));
    }
  });
});

describe('the starter offer facts (#462)', () => {
  it('takes the two facts out of the set only when the space has no open offer', () => {
    const rest = REQUIRED_TRANSACTIONS_FACTS['own-accounts'].filter((fact) => !STARTER_OFFER_FACTS.includes(fact));
    expect(STARTER_OFFER_FACTS).toHaveLength(2);
    expect(compareTransactionsFacts('own-accounts', new Set(rest), true, false)).toEqual({ missing: [], extra: [] });
    expect(compareTransactionsFacts('own-accounts', new Set(rest)).missing).toEqual([...STARTER_OFFER_FACTS]);
    expect(
      compareTransactionsFacts('own-accounts', new Set([...rest, 'starter-offer-shown']), true, false).extra,
    ).toEqual(['starter-offer-shown']);
    expect(STARTER_OFFER_SKIPPED_REASON).toBe('skipped: the space has no open starter offer');
  });

  it('never answers the offer on the real stack: the answer would be permanent', () => {
    const spec = readFileSync(join(webRoot, 'e2e/transactions-journey.spec.ts'), 'utf8');
    expect(spec).not.toMatch(/STARTER_ACCEPT|STARTER_DECLINE|category-starter-set/);
    for (const fact of STARTER_OFFER_FACTS) {
      expect(spec, fact).toContain(`prove('${fact}')`);
    }
  });
});

describe('every write addresses a transaction of this run (M417-05)', () => {
  const own = ['7d1e2f30-4a51-4b62-8c73-9d84ea95fb06', '8e2f3041-5b62-4c73-9d84-ea95fb06ac17'];
  const foreign = '00000000-0000-4000-8000-000000000001';

  it('reads the id of a transaction address only', () => {
    expect(idOfTransactionPath(`/api/ledger/transactions/${own[0] ?? ''}`)).toBe(own[0]);
    expect(idOfTransactionPath(`/api/ledger/transactions/${own[0] ?? ''}/undo`)).toBe(own[0]);
    expect(idOfTransactionPath(`/api/ledger/transactions/${own[0] ?? ''}/undo-extension`)).toBe(own[0]);
    expect(idOfTransactionPath('/api/ledger/transactions')).toBeNull();
    expect(idOfTransactionPath(`/api/ledger/transactions/${own[0] ?? ''}/other`)).toBeNull();
    expect(idOfTransactionPath(`/api/ledger/transactions/${(own[0] ?? '').toUpperCase()}`)).toBeNull();
    expect(idOfTransactionPath('/api/ledger/transactions/..')).toBeNull();
    expect(idOfTransactionPath(`/api/ledger/accounts/${own[0] ?? ''}`)).toBeNull();
  });

  it('accepts addresses whose ids this run took from its own 201 answers', () => {
    const observed = [
      `/api/ledger/transactions/${own[0] ?? ''}`,
      `/api/ledger/transactions/${own[0] ?? ''}/undo`,
      `/api/ledger/transactions/${own[1] ?? ''}/undo-extension`,
    ];
    expect(writesOutsideRun(own, observed)).toEqual([]);
    expect(writesOutsideRun(own, [])).toEqual([]);
  });

  it('reports an id of another transaction, an odd address, and any write when the run created nothing', () => {
    expect(writesOutsideRun(own, [`/api/ledger/transactions/${own[0] ?? ''}`, `/api/ledger/transactions/${foreign}`])).toEqual([
      `/api/ledger/transactions/${foreign}`,
    ]);
    expect(writesOutsideRun(own, ['/api/ledger/transactions'])).toEqual(['/api/ledger/transactions']);
    expect(writesOutsideRun([], [`/api/ledger/transactions/${foreign}`])).toEqual([`/api/ledger/transactions/${foreign}`]);
  });
});

describe('the canaries are synthetic random-token strings (M417-05)', () => {
  it('builds them from the token alone', () => {
    expect(payeeCanary('ab12cd34')).toBe('Payee-ab12cd34');
    expect(noteCanary('ab12cd34')).toBe('Note-ab12cd34');
  });
});

describe('the spec of the journey observes and never fulfils (M417-05)', () => {
  const spec = readFileSync(join(webRoot, 'e2e/transactions-journey.spec.ts'), 'utf8');

  it('registers no route, calls no stub and installs no clock', () => {
    expect(spec.length).toBeGreaterThan(3000);
    expect(spec).not.toMatch(/\.route\(|\.fulfill\(|\.abort\(|\.unroute\(|\.clock\./);
    expect(spec).not.toMatch(/stubLedger|stubRole|stubCapabilities|stubTransactions|openTransactions|reachTransactionsState/);
  });

  it('proves a fact only through prove(), and checks the set at the end', () => {
    expect(spec).toContain('compareTransactionsFacts(path, proved, categoryLeg, starterOffer)');
    expect(spec).toContain('transactions-journey-path');
    expect(spec).toContain('writesOutsideRun(everCreatedIds, observedWrites)');
    expect(spec).toContain('chooseTransactionsPath(');
  });

  it('keeps the guard against secrets: no trace, no video, no screenshot call, no console of a canary', () => {
    expect(spec).not.toMatch(/\.screenshot\(|\.tracing\.|recordVideo|console\.log\([^)]*(payee|note|canary)/i);
  });

  it('checks the payee and the note canaries on the device', () => {
    expect(spec).toContain('payeeText');
    expect(spec).toContain('noteText');
    expect(spec).toContain('indexedDB.databases');
  });

  it('waits for the other user page to load before it checks an absence', () => {
    expect(spec).toContain("name: NOT_FOUND_HEADING");
  });
});

describe('the Playwright config orders the journey after the accounts journey (R-W33)', () => {
  const config = readFileSync(join(webRoot, 'playwright.config.ts'), 'utf8');

  it('has the two dependent projects', () => {
    expect(config).toMatch(/name:\s*'firefox-ledger'[\s\S]*?dependencies:\s*\['firefox'\]/);
    expect(config).toMatch(/name:\s*'chromium-ledger'[\s\S]*?dependencies:\s*\['chromium'\]/);
  });

  it('gives the journey file to those two projects only', () => {
    expect(config).toContain("const transactionsJourney = '**/transactions-journey.spec.ts';");
    expect(config.split('testMatch: transactionsJourney').length - 1).toBe(2);
    expect(config).toMatch(/name:\s*'firefox',\s*testIgnore:\s*transactionsJourney/);
    expect(config).toMatch(/name:\s*'chromium',\s*testIgnore:\s*transactionsJourney/);
    expect(config.split('testIgnore: transactionsJourney').length - 1).toBe(2);
  });

  it('keeps the four project names and nothing else', () => {
    const names = [...config.matchAll(/name:\s*'([^']+)'/g)].map((match) => match[1]);
    expect(names).toEqual(['firefox', 'chromium', 'firefox-ledger', 'chromium-ledger']);
  });

  it('keeps the localhost-only guard and trace and video off', () => {
    expect(config).toContain("const localHosts = new Set(['localhost', '127.0.0.1', '[::1]']);");
    expect(config).toMatch(/trace:\s*'off'/);
    expect(config).toMatch(/video:\s*'off'/);
  });
});

describe('the project names map to the same two dev users', () => {
  const support = readFileSync(join(webRoot, 'e2e/support.ts'), 'utf8');

  it('names the -ledger projects next to their browser project', () => {
    expect(support).toContain("projectName === 'firefox' || projectName === 'firefox-ledger'");
    expect(support).toContain("projectName === 'chromium' || projectName === 'chromium-ledger'");
  });
});
