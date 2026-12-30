import { describe, expect, it } from 'vitest';
import type { ApiFetchLike } from './bff';
import {
  parseTransactionSearchPage,
  searchTransactions,
  type LedgerDeps,
  type TransactionFilters,
} from './ledger';

// R-W54 (#477, G2 Q9, G3 M477-02 e): what crosses the wire for the search, and a faulty answer
// fails closed.

const ID = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d0e';
const ACCOUNT = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
const CATEGORY = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d21';
const SUBCATEGORY = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d22';

const none: TransactionFilters = { accountId: null, payee: null, category: { kind: 'any' }, from: null, to: null };

function wireItem(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    id: ID,
    accountId: ACCOUNT,
    date: '2026-12-10',
    direction: 'spending',
    kind: 'ordinary',
    amount: { amountMinor: 4550, currency: 'EUR' },
    payee: 'Albert Heijn',
    categoryId: null,
    subcategoryId: null,
    ...overrides,
  };
}

function wirePage(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { items: [wireItem()], count: 1, pageSize: 50, nextCursor: null, ...overrides };
}

interface Call {
  readonly path: string;
  readonly init: RequestInit;
}

function deps(status: number, body: unknown): { readonly deps: LedgerDeps; readonly calls: Call[] } {
  const calls: Call[] = [];
  const fetch: ApiFetchLike = (path, init = {}) => {
    calls.push({ path, init });
    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  };
  return { deps: { fetch }, calls };
}

function sentBody(call: Call | undefined): unknown {
  const body = call?.init.body;
  if (typeof body !== 'string') {
    throw new Error('The request has no text body.');
  }
  return JSON.parse(body) as unknown;
}

describe('searchTransactions', () => {
  it('posts an empty object to the constant path for no filter and the default size', async () => {
    const fake = deps(200, wirePage());
    const result = await searchTransactions(none, 50, null, fake.deps);
    expect(result.kind).toBe('ok');
    expect(fake.calls[0]?.path).toBe('/api/ledger/transactions/search');
    expect(fake.calls[0]?.init.method).toBe('POST');
    expect(sentBody(fake.calls[0])).toEqual({});
  });

  it('puts every set member in the body and nothing in the path', async () => {
    const fake = deps(200, wirePage({ pageSize: 10 }));
    await searchTransactions(
      {
        accountId: ACCOUNT,
        payee: 'canary',
        category: { kind: 'subcategory', categoryId: CATEGORY, subcategoryId: SUBCATEGORY },
        from: '2026-12-01',
        to: '2026-12-31',
      },
      10,
      'abc',
      fake.deps,
    );
    expect(fake.calls[0]?.path).toBe('/api/ledger/transactions/search');
    expect(sentBody(fake.calls[0])).toEqual({
      accountId: ACCOUNT,
      payee: 'canary',
      categoryId: CATEGORY,
      subcategoryId: SUBCATEGORY,
      from: '2026-12-01',
      to: '2026-12-31',
      pageSize: 10,
      cursor: 'abc',
    });
  });

  it.each([
    [{ kind: 'uncategorised' } as const, { uncategorised: true }],
    [{ kind: 'category', categoryId: CATEGORY } as const, { categoryId: CATEGORY }],
  ])('sends the category filter %o', async (category, body) => {
    const fake = deps(200, wirePage());
    await searchTransactions({ ...none, category }, 50, null, fake.deps);
    expect(sentBody(fake.calls[0])).toEqual(body);
  });

  it.each([
    [{ ...none, accountId: 'x' }, null],
    [{ ...none, accountId: ACCOUNT.toUpperCase() }, null],
    [{ ...none, category: { kind: 'category', categoryId: '../x' } as const }, null],
    [{ ...none, from: '1 May' }, null],
    [{ ...none, to: '2026-12-1' }, null],
    [none, 'a b'],
  ])('sends nothing for %o with the cursor %s', async (filters, cursor) => {
    const fake = deps(200, wirePage());
    expect(await searchTransactions(filters, 50, cursor, fake.deps)).toEqual({ kind: 'failed' });
    expect(fake.calls).toEqual([]);
  });

  it.each([
    [400, { code: 'ledger.date_range_invalid' }, 'date-range-invalid'],
    [400, { code: 'ledger.payee_filter_invalid' }, 'payee-invalid'],
    [400, { code: 'ledger.cursor_invalid' }, 'failed'],
    [400, {}, 'failed'],
    [401, {}, 'session-ended'],
    [403, {}, 'forbidden'],
    [404, {}, 'not-found'],
    [429, {}, 'rate-limited'],
    [500, {}, 'failed'],
  ])('maps %i %o to %s', async (status, body, kind) => {
    expect((await searchTransactions(none, 50, null, deps(status, body).deps)).kind).toBe(kind);
  });
});

describe('parseTransactionSearchPage', () => {
  it('reads a page of both kinds', () => {
    const adjustment = wireItem({ id: CATEGORY, kind: 'balanceAdjustment', payee: null });
    const page = parseTransactionSearchPage(wirePage({ items: [wireItem(), adjustment], count: 2 }), 50);
    expect(page?.items.map((line) => line.payee)).toEqual(['Albert Heijn', null]);
    expect(page?.items[0]?.amount).toEqual({ minor: 4550n, currency: 'EUR' });
  });

  const missing = wirePage();
  delete missing.count;
  const itemMissing = wireItem();
  delete itemMissing.payee;

  it.each([
    ['a missing member', missing],
    ['an extra member', wirePage({ balance: 1 })],
    ['a negative count', wirePage({ count: -1 })],
    ['another page size', wirePage({ pageSize: 10 })],
    ['a bad cursor', wirePage({ nextCursor: 'a b' })],
    ['an item with a missing member', wirePage({ items: [itemMissing] })],
    ['an item with a note', wirePage({ items: [wireItem({ note: null })] })],
    ['an ordinary line with no payee', wirePage({ items: [wireItem({ payee: null })] })],
    ['an adjustment with a payee', wirePage({ items: [wireItem({ kind: 'balanceAdjustment' })] })],
    ['a sub-category with no category', wirePage({ items: [wireItem({ subcategoryId: SUBCATEGORY })] })],
    ['an amount of zero', wirePage({ items: [wireItem({ amount: { amountMinor: 0, currency: 'EUR' } })] })],
    ['a bad id', wirePage({ items: [wireItem({ accountId: 'x' })] })],
  ])('fails on %s', (_name, body) => {
    expect(parseTransactionSearchPage(body, 50)).toBeNull();
  });
});
