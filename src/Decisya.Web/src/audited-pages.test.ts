import { matchPath } from 'react-router';
import { describe, expect, it } from 'vitest';
import {
  ACCOUNTS_STATES,
  CATEGORIES_STATES,
  TRANSACTIONS_STATES,
  TRANSACTION_LIST_STATES,
  auditedPages,
  type AuditedPage,
} from '../e2e/audited-pages';
import { LEGAL_LANGUAGES, legalPages } from './legal/pages';
import { CATEGORIES_PATH, TRANSACTIONS_ROUTE, routes } from './routes';

// R-W29: a parameterised route is matched by its pattern, so it needs a concrete audited row.
function audits(path: string, page: AuditedPage): boolean {
  return matchPath({ path, end: true }, page.path) !== null;
}

describe('the axe audited-page list', () => {
  it.each(routes.map((route) => route.path))('audits the route %s', (path) => {
    expect(auditedPages.some((page) => audits(path, page) && page.kind === 'route')).toBe(true);
  });

  it('audits the denial page and the not-found page', () => {
    expect(auditedPages.some((page) => page.kind === 'denied')).toBe(true);
    expect(auditedPages.some((page) => page.kind === 'not-found')).toBe(true);
  });

  it('audits every gated route as denied or as allowed', () => {
    for (const route of routes.filter((candidate) => candidate.feature !== null)) {
      const kinds = auditedPages.filter((page) => audits(route.path, page)).map((p) => p.kind);
      expect(kinds, route.path).toContain('route');
    }
  });

  it('has unique names', () => {
    const names = auditedPages.map((page) => page.name);
    expect(new Set(names).size).toBe(names.length);
  });
});

describe('the route table (R-W29)', () => {
  it('lists exactly five routes in the primary navigation: Home, Accounts, Transactions, Categories, Scenarios (R-W47)', () => {
    expect(routes.filter((route) => route.navigation).map((route) => route.label)).toEqual([
      'Home',
      'Accounts',
      'Transactions',
      'Categories',
      'Scenarios',
    ]);
  });

  it('gates /categories by the key of Accounts and gives it no parameter and no query (R-W47)', () => {
    const page = routes.find((route) => route.view === 'categories');
    expect(page?.path).toBe(CATEGORIES_PATH);
    expect(CATEGORIES_PATH).toBe('/categories');
    expect(CATEGORIES_PATH).not.toMatch(/[:*?]/);
    expect(page?.heading).toBe('Categories');
    expect(page?.feature).toBe(routes.find((route) => route.path === '/accounts')?.feature);
  });

  it('keeps the account transactions page out of the navigation, behind the same key as Accounts', () => {
    const page = routes.find((route) => route.path === TRANSACTIONS_ROUTE);
    expect(page).toBeDefined();
    expect(page?.navigation).toBe(false);
    expect(page?.view).toBe('transactions');
    expect(page?.feature).toBe(routes.find((route) => route.path === '/accounts')?.feature);
  });

  it('matches a concrete address by its pattern and nothing shorter', () => {
    const concrete = '/accounts/5b0c1d2e-3f40-4a51-8b62-7c83d94ea5f6/transactions';
    expect(matchPath({ path: TRANSACTIONS_ROUTE, end: true }, concrete)).not.toBeNull();
    expect(matchPath({ path: '/accounts', end: true }, concrete)).toBeNull();
    expect(matchPath({ path: TRANSACTIONS_ROUTE, end: true }, '/accounts')).toBeNull();
  });
});

describe('the audited list covers the accounts screen in every state (#342, R-W14)', () => {
  it('names thirteen distinct states', () => {
    expect(ACCOUNTS_STATES).toHaveLength(13);
    expect(new Set(ACCOUNTS_STATES).size).toBe(13);
  });

  it('names the six states of #393 (R-W21)', () => {
    for (const state of [
      'accounts-future-warning-owner',
      'accounts-correct-open',
      'accounts-correct-errors',
      'accounts-delete-confirm-open',
      'accounts-has-transactions-owner',
      'accounts-two-member-warning',
    ] as const) {
      expect(ACCOUNTS_STATES, state).toContain(state);
    }
  });

  it.each(ACCOUNTS_STATES)('audits /accounts in the state %s', (state) => {
    expect(
      auditedPages.some(
        (page) => page.path === '/accounts' && page.kind === 'route' && page.state === state,
      ),
    ).toBe(true);
  });

  it('audits no other state of /accounts', () => {
    const states = auditedPages.filter((page) => page.path === '/accounts').map((page) => page.state);
    expect([...states].sort()).toEqual([...ACCOUNTS_STATES].sort());
  });
});

describe('the audited list covers the transactions page in every state (#417, R-W29; #394, R-W40)', () => {
  it('names twenty-eight distinct states: eleven of #417, ten of #394, four of #461 and three of #463 (R-W47)', () => {
    expect(TRANSACTIONS_STATES).toHaveLength(28);
    expect(new Set(TRANSACTIONS_STATES).size).toBe(28);
    expect(TRANSACTIONS_STATES.slice(25)).toEqual([
      'transactions-favourites-add',
      'transactions-favourites-edit',
      'transactions-favourite-gone',
    ]);
  });

  it('names the four states of #461 (R-W47)', () => {
    expect(TRANSACTIONS_STATES.slice(21, 25)).toEqual([
      'transactions-category-controls',
      'transactions-category-lines',
      'transactions-category-stale',
      'transactions-categories-unavailable',
    ]);
  });

  it('names the ten states of #394 D10, in the fixed names of the interface (R-W40)', () => {
    for (const state of [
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
    ] as const) {
      expect(TRANSACTIONS_STATES, state).toContain(state);
    }
    expect(TRANSACTIONS_STATES.slice(11, 21)).toHaveLength(10);
  });

  it('names the states of D10', () => {
    for (const state of [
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
    ] as const) {
      expect(TRANSACTIONS_STATES, state).toContain(state);
    }
  });

  it.each(TRANSACTIONS_STATES)('audits the page in the state %s once', (state) => {
    const rows = auditedPages.filter(
      (page) => audits(TRANSACTIONS_ROUTE, page) && page.kind === 'route' && page.state === state,
    );
    expect(rows).toHaveLength(1);
  });

  it('audits no other state of the page', () => {
    const states = auditedPages
      .filter((page) => audits(TRANSACTIONS_ROUTE, page) && page.kind === 'route')
      .map((page) => page.state);
    expect([...states].sort()).toEqual([...TRANSACTIONS_STATES].sort());
  });

  it('audits the denial page of the address once, with its own state', () => {
    const rows = auditedPages.filter((page) => audits(TRANSACTIONS_ROUTE, page) && page.kind === 'denied');
    expect(rows.map((row) => row.name)).toEqual(['transactions, denial page']);
    expect(rows.map((row) => row.state)).toEqual(['alice-transactions-denied']);
  });
});

describe('the audited list covers the categories page in every state (#461, R-W47)', () => {
  it('names twenty-one distinct states: eleven of #461, seven of #462 and three of #463 (R-W47)', () => {
    expect(CATEGORIES_STATES).toHaveLength(21);
    expect(new Set(CATEGORIES_STATES).size).toBe(21);
    expect(CATEGORIES_STATES.slice(18)).toEqual([
      'categories-favourites-owner',
      'categories-favourites-member',
      'categories-favourite-gone',
    ]);
    expect(CATEGORIES_STATES.slice(11, 18)).toEqual([
      'categories-offer-en',
      'categories-offer-de',
      'categories-offer-fr',
      'categories-offer-pt',
      'categories-offer-stale',
      'categories-offer-failed',
      'categories-member-offer-hidden',
    ]);
  });

  it.each(CATEGORIES_STATES)('audits /categories in the state %s once', (state) => {
    const rows = auditedPages.filter(
      (page) => page.path === CATEGORIES_PATH && page.kind === 'route' && page.state === state,
    );
    expect(rows).toHaveLength(1);
  });

  it('audits no other state of /categories', () => {
    const states = auditedPages.filter((page) => page.path === CATEGORIES_PATH).map((page) => page.state);
    expect([...states].sort()).toEqual([...CATEGORIES_STATES].sort());
  });
});

describe('the audited list covers the space’s transaction list in every state (#477, R-W47)', () => {
  it('names eight distinct states', () => {
    expect(TRANSACTION_LIST_STATES).toHaveLength(8);
    expect(new Set(TRANSACTION_LIST_STATES).size).toBe(8);
  });

  it.each(TRANSACTION_LIST_STATES)('audits /transactions in the state %s once', (state) => {
    const rows = auditedPages.filter((page) => page.path === '/transactions' && page.state === state);
    expect(rows).toHaveLength(1);
    expect(rows[0]?.kind).toBe(state === 'transaction-list-denied' ? 'denied' : 'route');
  });

  it('audits no other state of /transactions', () => {
    const states = auditedPages.filter((page) => page.path === '/transactions').map((page) => page.state);
    expect([...states].sort()).toEqual([...TRANSACTION_LIST_STATES].sort());
  });
});

describe('the audited list covers the legal pages (#338)', () => {
  const legalRows = auditedPages.filter((page) => page.kind === 'legal');

  it.each(legalPages.flatMap((page) => LEGAL_LANGUAGES.map((lang) => [page.path, lang] as const)))(
    'audits %s in %s signed out',
    (path, lang) => {
      expect(
        legalRows.some(
          (page) => page.path === path && page.lang === lang && page.state === 'signed-out',
        ),
      ).toBe(true);
    },
  );

  it('gives every legal row a supported language and a legal path, and no other row a language', () => {
    for (const page of auditedPages) {
      if (page.kind === 'legal') {
        expect(legalPages.map((legal) => legal.path), page.name).toContain(page.path);
        expect(LEGAL_LANGUAGES, page.name).toContain(page.lang);
      } else {
        expect(page.lang, page.name).toBeUndefined();
      }
    }
  });

  it('audits a legal page signed in and with the session lookup rate-limited', () => {
    expect(legalRows.some((page) => page.state === 'alice')).toBe(true);
    expect(legalRows.some((page) => page.state === 'me-rate-limited')).toBe(true);
  });
});
