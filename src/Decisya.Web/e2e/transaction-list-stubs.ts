import { expect, type Page, type Request } from '@playwright/test';
import type { WireSearchTransactionsRequest, WireTransactionSearchItem } from '../src/api/ledger';
import { APPLY_FILTERS, LABEL_PAYEE_FILTER, LABEL_FROM, LABEL_TO, NO_MATCH, NO_TRANSACTIONS } from '../src/transaction-list/messages';
import { CATEGORIES_UNAVAILABLE } from '../src/transactions/messages';
import type { TRANSACTION_LIST_STATES } from './audited-pages';
import { ID_BILLS, ID_GAS, billsList, categoryProblem, stubCategories, type CategoryStub } from './category-stubs';
import {
  ID_EVERYDAY,
  ID_TRAVEL,
  everyday,
  hasXsrfHeader,
  stubCapabilities,
  stubLedger,
  travel,
  type LedgerStub,
  type Outcome,
} from './ledger-stubs';
import { signIn } from './support';

// Stubbed API answers for the space's transaction list (#477 G2, layer 1). Test-only: never imported
// by src/. The bodies are typed against the client's wire types, so a contract drift breaks the e2e
// typecheck. The stub pages the lines it holds; it does not filter them (the real server does, and the
// journey proves it), except that a test may give its own answer for a request.

export const SEARCH_PATH = '/api/ledger/transactions/search';

function lineId(index: number): string {
  return `c0000000-0000-4000-8000-${String(index).padStart(12, '0')}`;
}

export function searchItem(overrides: Partial<WireTransactionSearchItem> = {}): WireTransactionSearchItem {
  return {
    id: lineId(1),
    accountId: ID_EVERYDAY,
    date: '2026-12-10',
    direction: 'spending',
    kind: 'ordinary',
    amount: { amountMinor: 4550, currency: 'EUR' },
    payee: 'Albert Heijn',
    categoryId: ID_BILLS,
    subcategoryId: ID_GAS,
    ...overrides,
  };
}

/** The two lines of G1's first scenario, newest first, and a balance adjustment. */
export function sampleLines(): WireTransactionSearchItem[] {
  return [
    searchItem({
      id: lineId(2),
      accountId: ID_TRAVEL,
      date: '2026-12-12',
      direction: 'income',
      amount: { amountMinor: 5000, currency: 'JPY' },
      payee: 'Refund',
      categoryId: null,
      subcategoryId: null,
    }),
    searchItem(),
    searchItem({
      id: lineId(3),
      date: '2026-12-09',
      kind: 'balanceAdjustment',
      direction: 'income',
      amount: { amountMinor: 100, currency: 'EUR' },
      payee: null,
      categoryId: null,
      subcategoryId: null,
    }),
  ];
}

export function numberedLines(count: number): WireTransactionSearchItem[] {
  return Array.from({ length: count }, (_, index) =>
    searchItem({ id: lineId(100 + index), payee: `Payee ${String(index + 1)}`, categoryId: null, subcategoryId: null }),
  );
}

export interface SearchRequest {
  readonly method: string;
  /** The path and the query string as sent. */
  readonly target: string;
  readonly body: WireSearchTransactionsRequest;
  readonly xsrf: boolean;
}

export interface SearchStub {
  lines: WireTransactionSearchItem[];
  /** When it returns an answer, that answers the request; 'abort' fails it at the network. */
  outcome: ((body: WireSearchTransactionsRequest) => Outcome | 'abort' | null) | null;
  readonly requests: SearchRequest[];
}

export async function searchRequestOf(request: Request): Promise<SearchRequest> {
  const url = new URL(request.url());
  return {
    method: request.method(),
    target: `${url.pathname}${url.search}`,
    body: request.postDataJSON() as WireSearchTransactionsRequest,
    xsrf: await hasXsrfHeader(request),
  };
}

async function stubSearch(page: Page, lines: readonly WireTransactionSearchItem[]): Promise<SearchStub> {
  const stub: SearchStub = { lines: [...lines], outcome: null, requests: [] };
  // A predicate on the path alone, so a request with a query string would be seen and refused too.
  await page.route(
    (url) => url.pathname === SEARCH_PATH,
    async (route) => {
      const sent = await searchRequestOf(route.request());
      stub.requests.push(sent);
      const chosen = stub.outcome === null ? null : stub.outcome(sent.body);
      if (chosen === 'abort') {
        await route.abort('failed');
        return;
      }
      const size = sent.body.pageSize ?? 50;
      const offset = sent.body.cursor === undefined ? 0 : Number.parseInt(sent.body.cursor.slice(1), 10);
      const outcome = chosen ?? {
        status: 200,
        body: {
          items: stub.lines.slice(offset, offset + size),
          count: stub.lines.length,
          pageSize: size,
          nextCursor: offset + size < stub.lines.length ? `c${String(offset + size)}` : null,
        },
      };
      await route.fulfill({
        status: outcome.status,
        contentType: outcome.status >= 400 ? 'application/problem+json' : 'application/json',
        body: JSON.stringify(outcome.body),
      });
    },
  );
  return stub;
}

export interface ListStubs {
  readonly search: SearchStub;
  readonly accounts: LedgerStub;
  readonly categories: CategoryStub;
}

export interface ListOptions {
  readonly lines?: readonly WireTransactionSearchItem[];
  readonly prepare?: (stubs: ListStubs) => void;
}

/** Stubs the manifest, the accounts, the categories and the search, signs in and opens the page. */
export async function openList(page: Page, baseURL: string, options: ListOptions = {}): Promise<ListStubs> {
  await stubCapabilities(page);
  const accounts = await stubLedger(page, { accounts: [everyday(), travel()] });
  const categories = await stubCategories(page, billsList());
  const search = await stubSearch(page, options.lines ?? sampleLines());
  const stubs = { search, accounts, categories };
  options.prepare?.(stubs);
  await signIn(page, baseURL, 'dev-alice');
  await page.goto('/transactions');
  await expect(page.getByRole('heading', { level: 1, name: 'Transactions', exact: true })).toBeVisible();
  await expect(page.getByText('Loading your transactions.')).toHaveCount(0);
  return stubs;
}

export function applyButton(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: APPLY_FILTERS, exact: true });
}

export function payeeFilter(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel(LABEL_PAYEE_FILTER, { exact: true });
}

export type TransactionListAxeState = (typeof TRANSACTION_LIST_STATES)[number];

/** Brings /transactions into one audited state. Each asserts its own state before axe runs. */
export async function reachTransactionListState(
  page: Page,
  baseURL: string,
  state: TransactionListAxeState,
): Promise<void> {
  switch (state) {
    case 'transaction-list-empty': {
      await openList(page, baseURL, { lines: [] });
      await expect(page.getByRole('main').getByText(NO_TRANSACTIONS).last()).toBeVisible();
      return;
    }
    case 'transaction-list-lines': {
      await openList(page, baseURL);
      await expect(page.getByRole('table')).toBeVisible();
      return;
    }
    case 'transaction-list-filtered': {
      const stubs = await openList(page, baseURL);
      stubs.search.lines = [searchItem()];
      await payeeFilter(page).fill('albert');
      await applyButton(page).click();
      await expect(page.locator('.result-count')).toHaveText('1 transaction');
      return;
    }
    // #478: the server folds the accents; the stub answers as it would, to this body only.
    case 'transaction-list-folded': {
      await openList(page, baseURL, {
        prepare: (stubs) => {
          stubs.search.outcome = (body) =>
            JSON.stringify(body) === JSON.stringify({ payee: 'cafe' })
              ? {
                  status: 200,
                  body: { items: [searchItem({ payee: 'Café Noord' })], count: 1, pageSize: 50, nextCursor: null },
                }
              : null;
        },
      });
      await payeeFilter(page).fill('cafe');
      await applyButton(page).click();
      await expect(page.locator('.result-count')).toHaveText('1 transaction');
      await expect(page.locator('.search-table tbody tr')).toContainText('Café Noord');
      return;
    }
    case 'transaction-list-no-match': {
      const stubs = await openList(page, baseURL);
      stubs.search.lines = [];
      await payeeFilter(page).fill('lidl');
      await applyButton(page).click();
      await expect(page.getByRole('main').locator('p').filter({ hasText: NO_MATCH })).toBeVisible();
      return;
    }
    case 'transaction-list-date-range-error': {
      await openList(page, baseURL);
      await page.getByLabel(LABEL_FROM, { exact: true }).fill('2026-12-31');
      await page.getByLabel(LABEL_TO, { exact: true }).fill('2026-12-01');
      await applyButton(page).click();
      await expect(page.getByLabel(LABEL_TO, { exact: true })).toHaveAttribute('aria-invalid', 'true');
      return;
    }
    case 'transaction-list-failed': {
      await openList(page, baseURL, {
        prepare: (stubs) => {
          stubs.search.outcome = () => ({ status: 500, body: { status: 500, title: 'x', traceId: 'x' } });
        },
      });
      await expect(page.getByRole('alert')).toBeVisible();
      return;
    }
    case 'transaction-list-categories-unavailable': {
      await openList(page, baseURL, {
        prepare: (stubs) => {
          stubs.categories.listOutcome = categoryProblem(500);
        },
      });
      await expect(page.getByText(CATEGORIES_UNAVAILABLE)).toBeVisible();
      return;
    }
    case 'transaction-list-denied': {
      await stubCapabilities(page, false);
      await signIn(page, baseURL, 'dev-alice');
      await page.goto('/transactions');
      await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
      return;
    }
  }
}
