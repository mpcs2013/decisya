import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import type { ApiFetchLike } from './bff';
import {
  CONFIRM_HEADER,
  TRANSACTION_KINDS,
  createBalanceAdjustment,
  createTransaction,
  deleteTransaction,
  editBalanceAdjustment,
  editTransaction,
  extendTransactionUndo,
  getTransaction,
  listTransactions,
  parseBalanceAdjustment,
  parseDeletion,
  parseTransaction,
  parseTransactionPage,
  undoTransactionDelete,
  type LedgerDeps,
  type TransactionInput,
  type WireTransaction,
  type WireTransactionDeletion,
  type WireTransactionListItem,
  type WireTransactionPage,
} from './ledger';

// R-W27 (#417, G2 D3, G3 M417-03 d): what crosses the wire for the transactions is fixed in both
// directions, and a faulty answer fails closed.

const ACCOUNT = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
const OTHER_ACCOUNT = 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d';
const TX = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d0e';
const OTHER_TX = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d0f';
const ADJUSTMENT_TX = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d11';
const CATEGORY = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d21';
const SUBCATEGORY = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d22';

function wireTransaction(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const base: WireTransaction = {
    id: TX,
    accountId: ACCOUNT,
    date: '2026-12-10',
    direction: 'spending',
    kind: 'ordinary',
    amount: { amountMinor: 4550, currency: 'EUR' },
    payee: 'Albert Heijn',
    note: 'weekly shop',
    createdBy: 'you',
    lastEditedBy: 'member',
    version: '3',
    categoryId: null,
    subcategoryId: null,
  };
  return { ...base, ...overrides };
}

/** A balance adjustment as the server returns it: no payee and no note, both present as null (A16). */
function wireAdjustment(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return wireTransaction({
    id: ADJUSTMENT_TX,
    kind: 'balanceAdjustment',
    direction: 'income',
    amount: { amountMinor: 24550, currency: 'EUR' },
    payee: null,
    note: null,
    ...overrides,
  });
}

function wireBalanceAdjustment(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return { transaction: wireAdjustment(), balance: { amountMinor: 120000, currency: 'EUR' }, ...overrides };
}

function wireItem(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const item: WireTransactionListItem = {
    ...(wireTransaction() as unknown as WireTransaction),
    balanceAfter: { amountMinor: 95450, currency: 'EUR' },
  };
  return { ...item, ...overrides };
}

function wirePage(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const page: WireTransactionPage = {
    items: [wireItem() as unknown as WireTransactionListItem],
    balance: { amountMinor: 95450, currency: 'EUR' },
    pageSize: 50,
    nextCursor: 'abc_DEF-123',
  };
  return { ...page, ...overrides };
}

function wireDeletion(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const base: WireTransactionDeletion = {
    transactionId: TX,
    undoUntil: '2026-12-13T10:01:00Z',
    undoRemainingMilliseconds: 60000,
    extensionsLeft: 10,
  };
  return { ...base, ...overrides };
}

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

interface Recorded {
  path: string;
  init: RequestInit;
}

function fakeDeps(respond: () => Response | Promise<Response>): { deps: LedgerDeps; calls: Recorded[] } {
  const calls: Recorded[] = [];
  const fetchFake: ApiFetchLike = (path, init) => {
    calls.push({ path, init: init ?? {} });
    return Promise.resolve(respond());
  };
  return { deps: { fetch: fetchFake }, calls };
}

function throwingDeps(): { deps: LedgerDeps; calls: Recorded[] } {
  const calls: Recorded[] = [];
  const fetchFake: ApiFetchLike = (path, init) => {
    calls.push({ path, init: init ?? {} });
    return Promise.reject(new Error('network'));
  };
  return { deps: { fetch: fetchFake }, calls };
}

function input(overrides: Partial<TransactionInput> = {}): TransactionInput {
  return {
    accountId: ACCOUNT,
    date: '2026-12-10',
    direction: 'spending',
    amount: { minor: 4550n, currency: 'EUR' },
    payee: 'Albert Heijn',
    note: 'weekly shop',
    categoryId: null,
    subcategoryId: null,
    ...overrides,
  };
}

function bodyOf(call: Recorded | undefined): unknown {
  const body = call?.init.body;
  return typeof body === 'string' ? (JSON.parse(body) as unknown) : undefined;
}

function headerOf(call: Recorded | undefined, name: string): string | undefined {
  const headers = call?.init.headers;
  if (headers === undefined) {
    return undefined;
  }
  return new Headers(headers).get(name) ?? undefined;
}

describe('parseTransaction', () => {
  it('builds a transaction with a bigint amount and drops the actor members', () => {
    const parsed = parseTransaction(wireTransaction());
    expect(parsed).toEqual({
      id: TX,
      accountId: ACCOUNT,
      date: '2026-12-10',
      direction: 'spending',
      kind: 'ordinary',
      amount: { minor: 4550n, currency: 'EUR' },
      payee: 'Albert Heijn',
      note: 'weekly shop',
      version: '3',
      categoryId: null,
      subcategoryId: null,
    });
    expect(parsed).not.toHaveProperty('createdBy');
    expect(parsed).not.toHaveProperty('lastEditedBy');
  });

  it('accepts a null note and ignores unknown members', () => {
    const parsed = parseTransaction(wireTransaction({ note: null, extra: 'x' }));
    expect(parsed?.note).toBeNull();
    expect(parsed).not.toHaveProperty('extra');
  });

  it.each<[string, Record<string, unknown>]>([
    ['a non-UUID id', { id: 'nope' }],
    ['an upper-case id', { id: TX.toUpperCase() }],
    ['a non-UUID account id', { accountId: '123' }],
    ['a date with a time', { date: '2026-12-10T00:00:00Z' }],
    ['a short date', { date: '2026-12-1' }],
    ['an unknown direction', { direction: 'transfer' }],
    ['a zero amount', { amount: { amountMinor: 0, currency: 'EUR' } }],
    ['a negative amount', { amount: { amountMinor: -5, currency: 'EUR' } }],
    ['a fractional amount', { amount: { amountMinor: 45.5, currency: 'EUR' } }],
    ['a string amount', { amount: { amountMinor: '4550', currency: 'EUR' } }],
    ['an unknown currency', { amount: { amountMinor: 4550, currency: 'XXX' } }],
    ['a numeric payee', { payee: 5 }],
    ['a numeric note', { note: 5 }],
    ['an undefined note', { note: undefined }],
    ['a zero version', { version: '0' }],
    ['a leading-zero version', { version: '01' }],
    ['a numeric version', { version: 3 }],
    ['a too long version', { version: '12345678901234567' }],
    ['a non-UUID category id', { categoryId: 'nope' }],
    ['an upper-case category id', { categoryId: CATEGORY.toUpperCase() }],
    ['an undefined category id', { categoryId: undefined }],
    ['a numeric sub-category id', { categoryId: CATEGORY, subcategoryId: 5 }],
    ['an undefined sub-category id', { subcategoryId: undefined }],
    ['a sub-category without its category', { subcategoryId: SUBCATEGORY }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseTransaction(wireTransaction(overrides))).toBeNull();
  });

  it.each<[string, string | null, string | null]>([
    ['no choice', null, null],
    ['a category only', CATEGORY, null],
    ['a category and a sub-category', CATEGORY, SUBCATEGORY],
  ])('reads %s', (_name, categoryId, subcategoryId) => {
    expect(parseTransaction(wireTransaction({ categoryId, subcategoryId }))).toMatchObject({ categoryId, subcategoryId });
  });

  it('reads a balance adjustment: kind balanceAdjustment, payee and note null', () => {
    expect(parseTransaction(wireAdjustment())).toEqual({
      id: ADJUSTMENT_TX,
      accountId: ACCOUNT,
      date: '2026-12-10',
      direction: 'income',
      kind: 'balanceAdjustment',
      amount: { minor: 24550n, currency: 'EUR' },
      payee: null,
      note: null,
      version: '3',
      categoryId: null,
      subcategoryId: null,
    });
  });

  it('names exactly the two kinds of the contract (R-W37)', () => {
    expect([...TRANSACTION_KINDS]).toEqual(['ordinary', 'balanceAdjustment']);
  });

  it.each<[string, Record<string, unknown>]>([
    ['an unknown kind', { kind: 'transfer' }],
    ['a numeric kind', { kind: 1 }],
    ['an upper-case kind', { kind: 'Ordinary' }],
    ['an ordinary line with a null payee', { payee: null }],
    ['an ordinary line with a numeric payee', { payee: 5 }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseTransaction(wireTransaction(overrides))).toBeNull();
  });

  it.each<[string, Record<string, unknown>]>([
    ['a string payee', { payee: 'Someone' }],
    ['an empty payee', { payee: '' }],
    ['a string note', { note: 'x' }],
    ['an empty note', { note: '' }],
    ['an undefined payee', { payee: undefined }],
    ['an undefined note', { note: undefined }],
  ])('refuses an adjustment with %s', (_name, overrides) => {
    expect(parseTransaction(wireAdjustment(overrides))).toBeNull();
  });

  it.each(['createdBy', 'lastEditedBy', 'version', 'note', 'amount', 'payee', 'kind'])(
    'refuses a body without the member %s',
    (member) => {
      const body = wireTransaction();
      delete body[member];
      expect(parseTransaction(body)).toBeNull();
    },
  );

  it.each([null, undefined, 'x', 5, [], [wireTransaction()]])('refuses a non-object body %#', (body) => {
    expect(parseTransaction(body)).toBeNull();
  });

  it('does not treat an inherited member as present', () => {
    const body = Object.create(wireTransaction()) as unknown;
    expect(parseTransaction(body)).toBeNull();
  });
});

describe('parseTransactionPage', () => {
  it('reads the lines, the balance, the size and the cursor', () => {
    const page = parseTransactionPage(wirePage(), ACCOUNT, 50);
    expect(page?.pageSize).toBe(50);
    expect(page?.balance).toEqual({ minor: 95450n, currency: 'EUR' });
    expect(page?.nextCursor).toBe('abc_DEF-123');
    expect(page?.items).toHaveLength(1);
    expect(page?.items[0]?.balanceAfter).toEqual({ minor: 95450n, currency: 'EUR' });
    expect(page?.items[0]).not.toHaveProperty('createdBy');
  });

  it('accepts an empty page with no cursor', () => {
    const page = parseTransactionPage(wirePage({ items: [], nextCursor: null }), ACCOUNT, 50);
    expect(page?.items).toEqual([]);
    expect(page?.nextCursor).toBeNull();
  });

  it.each<[string, Record<string, unknown>]>([
    ['a foreign account id on a line', { items: [wireItem({ accountId: OTHER_ACCOUNT })] }],
    ['a wrong page size echo', { pageSize: 10 }],
    ['a string page size', { pageSize: '50' }],
    ['a mixed currency line', { items: [wireItem({ amount: { amountMinor: 4550, currency: 'JPY' } })] }],
    ['a mixed currency balance after', { items: [wireItem({ balanceAfter: { amountMinor: 1, currency: 'JPY' } })] }],
    ['a mixed currency balance', { balance: { amountMinor: 1, currency: 'JPY' } }],
    ['a bad cursor', { nextCursor: 'has space' }],
    ['a too long cursor', { nextCursor: 'a'.repeat(97) }],
    ['an empty cursor', { nextCursor: '' }],
    ['a numeric cursor', { nextCursor: 5 }],
    ['a malformed line', { items: [wireItem({ version: 'x' })] }],
    ['a line without balanceAfter', { items: [wireTransaction()] }],
    ['items that are not an array', { items: {} }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseTransactionPage(wirePage(overrides), ACCOUNT, 50)).toBeNull();
  });

  it('refuses a page when one of several lines is malformed', () => {
    const items = [wireItem(), wireItem({ id: OTHER_TX, amount: { amountMinor: 0, currency: 'EUR' } })];
    expect(parseTransactionPage(wirePage({ items }), ACCOUNT, 50)).toBeNull();
  });

  it('refuses a page of another requested account', () => {
    expect(parseTransactionPage(wirePage(), OTHER_ACCOUNT, 50)).toBeNull();
  });

  it.each(['items', 'balance', 'pageSize', 'nextCursor'])('refuses a body without %s', (member) => {
    const body = wirePage();
    delete body[member];
    expect(parseTransactionPage(body, ACCOUNT, 50)).toBeNull();
  });
});

describe('parseDeletion (T417-10)', () => {
  it('keeps the id, the remaining time and the extensions, and drops undoUntil', () => {
    const parsed = parseDeletion(wireDeletion(), TX);
    expect(parsed).toEqual({ transactionId: TX, remainingMs: 60000, extensionsLeft: 10 });
    expect(parsed).not.toHaveProperty('undoUntil');
  });

  it('refuses an answer about another transaction', () => {
    expect(parseDeletion(wireDeletion({ transactionId: OTHER_TX }), TX)).toBeNull();
  });

  it.each<[string, Record<string, unknown>]>([
    ['a negative remaining time', { undoRemainingMilliseconds: -1 }],
    ['a fractional remaining time', { undoRemainingMilliseconds: 1.5 }],
    ['a string remaining time', { undoRemainingMilliseconds: '60000' }],
    ['negative extensions', { extensionsLeft: -1 }],
    ['fractional extensions', { extensionsLeft: 0.5 }],
    ['a numeric undoUntil', { undoUntil: 5 }],
    ['a non-UUID id', { transactionId: 'nope' }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseDeletion(wireDeletion(overrides), TX)).toBeNull();
  });

  it('accepts zero remaining time and zero extensions', () => {
    expect(parseDeletion(wireDeletion({ undoRemainingMilliseconds: 0, extensionsLeft: 0 }), TX)).toEqual({
      transactionId: TX,
      remainingMs: 0,
      extensionsLeft: 0,
    });
  });

  it.each(['transactionId', 'undoUntil', 'undoRemainingMilliseconds', 'extensionsLeft'])(
    'refuses a body without %s',
    (member) => {
      const body = wireDeletion();
      delete body[member];
      expect(parseDeletion(body, TX)).toBeNull();
    },
  );
});

describe('listTransactions', () => {
  it('requests the fixed path with the size and no cursor, and returns the parsed page', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wirePage()));
    const result = await listTransactions(ACCOUNT, 50, null, deps);
    expect(result.kind).toBe('ok');
    expect(calls[0]?.path).toBe(`/api/ledger/accounts/${ACCOUNT}/transactions?pageSize=50`);
    expect(calls[0]?.init.method).toBe('GET');
    expect(calls[0]?.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('sends the cursor exactly as received', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wirePage({ pageSize: 10 })));
    await listTransactions(ACCOUNT, 10, 'abc_DEF-123', deps);
    expect(calls[0]?.path).toBe(`/api/ledger/accounts/${ACCOUNT}/transactions?pageSize=10&cursor=abc_DEF-123`);
  });

  it.each(['', 'has space', 'a/b', '../x', 'a'.repeat(97), 'x?y=1', '%2e'])(
    'refuses the cursor "%s" without a request',
    async (cursor) => {
      const { deps, calls } = fakeDeps(() => json(200, wirePage()));
      expect(await listTransactions(ACCOUNT, 50, cursor, deps)).toEqual({ kind: 'cursor-invalid' });
      expect(calls).toHaveLength(0);
    },
  );

  it.each(['..', '%2e%2e', 'a/b', ACCOUNT.toUpperCase(), '', `${ACCOUNT}/../x`, `${ACCOUNT}?x=1`])(
    'sends nothing for the account id "%s"',
    async (accountId) => {
      const { deps, calls } = fakeDeps(() => json(200, wirePage()));
      expect(await listTransactions(accountId, 50, null, deps)).toEqual({ kind: 'failed' });
      expect(calls).toHaveLength(0);
    },
  );

  it.each([
    [400, { code: 'ledger.cursor_invalid' }, { kind: 'cursor-invalid' }],
    [400, { code: 'ledger.page_size_invalid' }, { kind: 'failed' }],
    [400, 'not json', { kind: 'failed' }],
    [404, {}, { kind: 'not-found' }],
    [401, {}, { kind: 'session-ended' }],
    [403, {}, { kind: 'forbidden' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, { title: 'boom' }, { kind: 'failed' }],
    [503, {}, { kind: 'failed' }],
    [200, {}, { kind: 'failed' }],
    [201, wirePage(), { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await listTransactions(ACCOUNT, 50, null, deps)).toEqual(expected);
  });

  it('maps a thrown fetch and a timeout to a failure', async () => {
    const { deps } = throwingDeps();
    expect(await listTransactions(ACCOUNT, 50, null, deps)).toEqual({ kind: 'failed' });
    const timeout = fakeDeps(() => Promise.reject(new DOMException('timed out', 'TimeoutError')));
    expect(await listTransactions(ACCOUNT, 50, null, timeout.deps)).toEqual({ kind: 'failed' });
  });
});

describe('getTransaction', () => {
  it('reads one transaction from the fixed path', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    const result = await getTransaction(TX, deps);
    expect(result.kind).toBe('ok');
    expect(calls[0]?.path).toBe(`/api/ledger/transactions/${TX}`);
    expect(calls[0]?.init.method).toBe('GET');
  });

  it('fails an answer about another transaction', async () => {
    const { deps } = fakeDeps(() => json(200, wireTransaction({ id: OTHER_TX })));
    expect(await getTransaction(TX, deps)).toEqual({ kind: 'failed' });
  });

  it.each(['..', '%2e%2e', 'a/b', TX.toUpperCase(), '', `${TX}?x=1`])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    expect(await getTransaction(id, deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each([
    [404, {}, { kind: 'not-found' }],
    [403, {}, { kind: 'forbidden' }],
    [500, {}, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await getTransaction(TX, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await getTransaction(TX, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('createTransaction', () => {
  it('posts JSON with the explicit content type and the unsigned minor units', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireTransaction()));
    const result = await createTransaction(input(), deps);
    expect(result.kind).toBe('created');
    const call = calls[0];
    expect(call?.path).toBe('/api/ledger/transactions');
    expect(call?.init.method).toBe('POST');
    expect(call?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(call?.init.body).toBe(
      `{"accountId":"${ACCOUNT}","date":"2026-12-10","direction":"spending","amount":{"amountMinor":4550,"currency":"EUR"},"payee":"Albert Heijn","note":"weekly shop"}`,
    );
    expect(call?.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('sends the payee exactly as typed and a blank note as null', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireTransaction()));
    await createTransaction(input({ payee: '  ACME  ', note: '   ' }), deps);
    const body = bodyOf(calls[0]) as { payee: string; note: string | null };
    expect(body.payee).toBe('  ACME  ');
    expect(body.note).toBeNull();
    await createTransaction(input({ note: null }), deps);
    expect((bodyOf(calls[1]) as { note: string | null }).note).toBeNull();
    await createTransaction(input({ note: ' line one\nline two ' }), deps);
    expect((bodyOf(calls[2]) as { note: string | null }).note).toBe(' line one\nline two ');
  });

  it('writes the exponent-specific amounts', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireTransaction({ amount: { amountMinor: 1500000, currency: 'KWD' } })));
    await createTransaction(input({ amount: { minor: 1500000n, currency: 'KWD' } }), deps);
    await createTransaction(input({ amount: { minor: 4550n, currency: 'JPY' } }), deps);
    expect((bodyOf(calls[0]) as { amount: unknown }).amount).toEqual({ amountMinor: 1500000, currency: 'KWD' });
    expect((bodyOf(calls[1]) as { amount: unknown }).amount).toEqual({ amountMinor: 4550, currency: 'JPY' });
  });

  it('fails without a request when the amount is outside the wire range', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireTransaction()));
    const result = await createTransaction(input({ amount: { minor: 9_007_199_254_740_992n, currency: 'EUR' } }), deps);
    expect(result).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it('fails without a request for an account id that is not a canonical UUID', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireTransaction()));
    expect(await createTransaction(input({ accountId: 'x/../y' }), deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it('fails a created answer for another account', async () => {
    const { deps } = fakeDeps(() => json(201, wireTransaction({ accountId: OTHER_ACCOUNT })));
    expect(await createTransaction(input(), deps)).toEqual({ kind: 'failed' });
  });

  it.each([
    [400, { code: 'ledger.currency_mismatch' }, { kind: 'currency-mismatch' }],
    [400, { code: 'ledger.amount_invalid' }, { kind: 'invalid' }],
    [400, 'not json', { kind: 'invalid' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, { code: 'ledger.transaction_changed' }, { kind: 'failed' }],
    [409, {}, { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, { title: 'boom' }, { kind: 'failed' }],
    [200, wireTransaction(), { kind: 'failed' }],
    [201, { id: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await createTransaction(input(), deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await createTransaction(input(), throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('editTransaction', () => {
  it('puts JSON to the transaction with the version exactly as received', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction({ version: '4' })));
    const result = await editTransaction(TX, '3', input(), deps);
    expect(result.kind).toBe('saved');
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/transactions/${TX}`);
    expect(call?.init.method).toBe('PUT');
    expect(call?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(bodyOf(call)).toEqual({
      accountId: ACCOUNT,
      date: '2026-12-10',
      direction: 'spending',
      amount: { amountMinor: 4550, currency: 'EUR' },
      payee: 'Albert Heijn',
      note: 'weekly shop',
      categoryId: null,
      subcategoryId: null,
      version: '3',
    });
  });

  it.each<[string, string | null, string | null]>([
    ['a category only', CATEGORY, null],
    ['a category and a sub-category', CATEGORY, SUBCATEGORY],
  ])('sends %s back unchanged', async (_name, categoryId, subcategoryId) => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction({ categoryId, subcategoryId })));
    await editTransaction(TX, '3', input({ categoryId, subcategoryId }), deps);
    expect(bodyOf(calls[0])).toMatchObject({ categoryId, subcategoryId });
  });

  it('carries the destination account and its currency on a move, never a conversion', async () => {
    const { deps, calls } = fakeDeps(() =>
      json(200, wireTransaction({ accountId: OTHER_ACCOUNT, amount: { amountMinor: 4550, currency: 'JPY' } })),
    );
    const result = await editTransaction(
      TX,
      '3',
      input({ accountId: OTHER_ACCOUNT, amount: { minor: 4550n, currency: 'JPY' } }),
      deps,
    );
    expect(result.kind).toBe('saved');
    const body = bodyOf(calls[0]) as { accountId: string; amount: unknown };
    expect(body.accountId).toBe(OTHER_ACCOUNT);
    expect(body.amount).toEqual({ amountMinor: 4550, currency: 'JPY' });
  });

  it('sends a blank note as null', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    await editTransaction(TX, '3', input({ note: '' }), deps);
    expect((bodyOf(calls[0]) as { note: string | null }).note).toBeNull();
  });

  it.each(['..', '%2e%2e', 'a/b', TX.toUpperCase(), '', `${TX}?x=1`])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    expect(await editTransaction(id, '3', input(), deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it('fails an answer about another transaction or account', async () => {
    expect(await editTransaction(TX, '3', input(), fakeDeps(() => json(200, wireTransaction({ id: OTHER_TX }))).deps)).toEqual({
      kind: 'failed',
    });
    expect(
      await editTransaction(TX, '3', input(), fakeDeps(() => json(200, wireTransaction({ accountId: OTHER_ACCOUNT }))).deps),
    ).toEqual({ kind: 'failed' });
  });

  it.each([
    [400, { code: 'ledger.currency_mismatch' }, { kind: 'currency-mismatch' }],
    [400, { code: 'ledger.payee_invalid' }, { kind: 'invalid' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, { code: 'ledger.transaction_changed' }, { kind: 'changed' }],
    [409, { code: 'ledger.transaction_unchanged' }, { kind: 'unchanged' }],
    [409, { code: 'ledger.something_new' }, { kind: 'failed' }],
    [409, 'not json', { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
    [201, wireTransaction(), { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await editTransaction(TX, '3', input(), deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await editTransaction(TX, '3', input(), throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('deleteTransaction (M417-03 a, R-W27)', () => {
  it('sends DELETE with the confirm header and no body, no content type', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireDeletion()));
    const result = await deleteTransaction(TX, deps);
    expect(result).toEqual({
      kind: 'deleted',
      deletion: { transactionId: TX, remainingMs: 60000, extensionsLeft: 10 },
    });
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/transactions/${TX}`);
    expect(call?.init.method).toBe('DELETE');
    expect(call?.init.body).toBeUndefined();
    expect(call?.init.headers).toEqual({ [CONFIRM_HEADER]: 'delete' });
    expect(headerOf(call, 'Content-Type')).toBeUndefined();
    expect(call?.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('fails an answer about another transaction (T417-10)', async () => {
    const { deps } = fakeDeps(() => json(200, wireDeletion({ transactionId: OTHER_TX })));
    expect(await deleteTransaction(TX, deps)).toEqual({ kind: 'failed' });
  });

  it.each(['..', '%2e%2e', 'a/b', TX.toUpperCase(), '', `${TX}/../x`])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(200, wireDeletion()));
    expect(await deleteTransaction(id, deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each([
    [400, { code: 'ledger.confirmation_required' }, { kind: 'not-confirmed' }],
    [400, { code: 'ledger.body_invalid' }, { kind: 'failed' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.transaction_changed' }, { kind: 'changed' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, { code: 'ledger.undo_extension_limit' }, { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
    [202, {}, { kind: 'failed' }],
    [200, { transactionId: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await deleteTransaction(TX, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await deleteTransaction(TX, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });

  it('keeps the confirm header literal in one place in ledger.ts', () => {
    const source = readFileSync(fileURLToPath(new URL('./ledger.ts', import.meta.url)), 'utf8');
    expect(source.split(CONFIRM_HEADER).length - 1).toBe(1);
  });
});

describe('undoTransactionDelete', () => {
  it('posts with no body and no content type to the undo path', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    const result = await undoTransactionDelete(TX, deps);
    expect(result.kind).toBe('restored');
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/transactions/${TX}/undo`);
    expect(call?.init.method).toBe('POST');
    expect(call?.init.body).toBeUndefined();
    expect(call?.init.headers).toBeUndefined();
  });

  it('fails when the restored transaction is another one (T417-10)', async () => {
    const { deps } = fakeDeps(() => json(200, wireTransaction({ id: OTHER_TX })));
    expect(await undoTransactionDelete(TX, deps)).toEqual({ kind: 'failed' });
  });

  it.each(['..', 'a/b', TX.toUpperCase(), ''])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(200, wireTransaction()));
    expect(await undoTransactionDelete(id, deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each([
    [410, { code: 'ledger.undo_expired' }, { kind: 'expired' }],
    [410, {}, { kind: 'expired' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, {}, { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
    [200, { id: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await undoTransactionDelete(TX, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await undoTransactionDelete(TX, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('extendTransactionUndo', () => {
  it('posts with no body and no content type to the extension path', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireDeletion({ undoRemainingMilliseconds: 85000, extensionsLeft: 9 })));
    const result = await extendTransactionUndo(TX, deps);
    expect(result).toEqual({
      kind: 'extended',
      deletion: { transactionId: TX, remainingMs: 85000, extensionsLeft: 9 },
    });
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/transactions/${TX}/undo-extension`);
    expect(call?.init.method).toBe('POST');
    expect(call?.init.body).toBeUndefined();
    expect(call?.init.headers).toBeUndefined();
  });

  it('fails an answer about another transaction (T417-10)', async () => {
    const { deps } = fakeDeps(() => json(200, wireDeletion({ transactionId: OTHER_TX })));
    expect(await extendTransactionUndo(TX, deps)).toEqual({ kind: 'failed' });
  });

  it.each(['..', 'a/b', TX.toUpperCase(), ''])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(200, wireDeletion()));
    expect(await extendTransactionUndo(id, deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each([
    [410, {}, { kind: 'expired' }],
    [409, { code: 'ledger.undo_extension_limit' }, { kind: 'limit' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'failed' }],
    [404, {}, { kind: 'not-found' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
    [200, {}, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await extendTransactionUndo(TX, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await extendTransactionUndo(TX, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('a register page that holds an adjustment (R-W37)', () => {
  it('reads an ordinary line and an adjustment in one page', () => {
    const items = [
      wireItem(),
      { ...wireAdjustment({ id: OTHER_TX }), balanceAfter: { amountMinor: 120000, currency: 'EUR' } },
    ];
    const page = parseTransactionPage(wirePage({ items }), ACCOUNT, 50);
    expect(page?.items.map((line) => line.kind)).toEqual(['ordinary', 'balanceAdjustment']);
    expect(page?.items[1]?.payee).toBeNull();
  });

  it('fails the whole page when one line is an adjustment with a payee, or an ordinary line without one', () => {
    const bad = { ...wireAdjustment({ id: OTHER_TX, payee: 'Sneaky' }), balanceAfter: { amountMinor: 1, currency: 'EUR' } };
    expect(parseTransactionPage(wirePage({ items: [wireItem(), bad] }), ACCOUNT, 50)).toBeNull();
    const worse = wireItem({ id: OTHER_TX, payee: null });
    expect(parseTransactionPage(wirePage({ items: [wireItem(), worse] }), ACCOUNT, 50)).toBeNull();
  });
});

describe('parseBalanceAdjustment (T417-10, R-W37)', () => {
  const asked = { minor: 120000n, currency: 'EUR' };

  it('reads the adjustment and the balance when both are about what was asked', () => {
    const parsed = parseBalanceAdjustment(wireBalanceAdjustment(), ACCOUNT, asked);
    expect(parsed?.transaction.kind).toBe('balanceAdjustment');
    expect(parsed?.balance).toEqual({ minor: 120000n, currency: 'EUR' });
  });

  it.each<[string, Record<string, unknown>]>([
    ['an ordinary transaction', { transaction: wireTransaction() }],
    ['a transaction of another account', { transaction: wireAdjustment({ accountId: OTHER_ACCOUNT }) }],
    ['a balance that is not the one asked for', { balance: { amountMinor: 120001, currency: 'EUR' } }],
    ['a balance in another currency', { balance: { amountMinor: 120000, currency: 'JPY' } }],
    ['a transaction in another currency than the balance', { transaction: wireAdjustment({ amount: { amountMinor: 5, currency: 'JPY' } }) }],
    ['a malformed transaction', { transaction: wireAdjustment({ version: 'x' }) }],
    ['a malformed balance', { balance: { amountMinor: 1.5, currency: 'EUR' } }],
    ['a body without the balance', { balance: undefined }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseBalanceAdjustment(wireBalanceAdjustment(overrides), ACCOUNT, asked)).toBeNull();
  });

  it('refuses an answer that was asked for another account', () => {
    expect(parseBalanceAdjustment(wireBalanceAdjustment(), OTHER_ACCOUNT, asked)).toBeNull();
  });

  it.each([null, undefined, 'x', 5, []])('refuses a non-object body %#', (body) => {
    expect(parseBalanceAdjustment(body, ACCOUNT, asked)).toBeNull();
  });
});

describe('createBalanceAdjustment (R-W37)', () => {
  const balances = {
    newBalance: { minor: 120000n, currency: 'EUR' },
    expectedBalance: { minor: 95450n, currency: 'EUR' },
  };

  it('posts exactly the new and the expected balance, with the explicit content type', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireBalanceAdjustment()));
    const result = await createBalanceAdjustment(ACCOUNT, balances, deps);
    expect(result.kind).toBe('adjusted');
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/accounts/${ACCOUNT}/balance-adjustments`);
    expect(call?.init.method).toBe('POST');
    expect(call?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(bodyOf(call)).toEqual({
      newBalance: { amountMinor: 120000, currency: 'EUR' },
      expectedBalance: { amountMinor: 95450, currency: 'EUR' },
    });
    expect(Object.keys(bodyOf(call) as object).sort()).toEqual(['expectedBalance', 'newBalance']);
    expect(call?.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('sends a negative balance as a negative number and each currency in its own exponent', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireBalanceAdjustment({ balance: { amountMinor: -4550, currency: 'EUR' } })));
    await createBalanceAdjustment(
      ACCOUNT,
      { newBalance: { minor: -4550n, currency: 'EUR' }, expectedBalance: { minor: 95450n, currency: 'EUR' } },
      deps,
    );
    expect((bodyOf(calls[0]) as { newBalance: unknown }).newBalance).toEqual({ amountMinor: -4550, currency: 'EUR' });
  });

  it('returns the server balance and the adjustment as parsed', async () => {
    const { deps } = fakeDeps(() => json(201, wireBalanceAdjustment()));
    const result = await createBalanceAdjustment(ACCOUNT, balances, deps);
    expect(result).toMatchObject({
      kind: 'adjusted',
      balance: { minor: 120000n, currency: 'EUR' },
      transaction: { id: ADJUSTMENT_TX, kind: 'balanceAdjustment', payee: null, note: null },
    });
  });

  it('fails without a request when an amount is outside the wire range', async () => {
    const { deps, calls } = fakeDeps(() => json(201, wireBalanceAdjustment()));
    const result = await createBalanceAdjustment(
      ACCOUNT,
      { newBalance: { minor: 9_007_199_254_740_992n, currency: 'EUR' }, expectedBalance: balances.expectedBalance },
      deps,
    );
    expect(result).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each(['..', '%2e%2e', 'a/b', ACCOUNT.toUpperCase(), '', `${ACCOUNT}?x=1`])('sends nothing for the id "%s"', async (id) => {
    const { deps, calls } = fakeDeps(() => json(201, wireBalanceAdjustment()));
    expect(await createBalanceAdjustment(id, balances, deps)).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it('fails a created answer whose balance is not the new balance that was sent', async () => {
    const { deps } = fakeDeps(() => json(201, wireBalanceAdjustment({ balance: { amountMinor: 99, currency: 'EUR' } })));
    expect(await createBalanceAdjustment(ACCOUNT, balances, deps)).toEqual({ kind: 'failed' });
  });

  it.each([
    [400, { code: 'ledger.currency_mismatch' }, { kind: 'currency-mismatch' }],
    [400, { code: 'ledger.amount_invalid' }, { kind: 'invalid' }],
    [400, { code: 'ledger.body_invalid' }, { kind: 'invalid' }],
    [400, 'not json', { kind: 'invalid' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.balance_changed' }, { kind: 'balance-changed' }],
    [409, { code: 'ledger.balance_unchanged' }, { kind: 'balance-unchanged' }],
    [409, { code: 'ledger.adjustment_out_of_range' }, { kind: 'adjustment-out-of-range' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, { code: 'ledger.something_new' }, { kind: 'failed' }],
    [409, {}, { kind: 'failed' }],
    [409, 'not json', { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, { title: 'boom' }, { kind: 'failed' }],
    [200, wireBalanceAdjustment(), { kind: 'failed' }],
    [201, { transaction: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await createBalanceAdjustment(ACCOUNT, balances, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await createBalanceAdjustment(ACCOUNT, balances, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });
});

describe('editBalanceAdjustment (R-W37)', () => {
  const edit = {
    accountId: ACCOUNT,
    date: '2026-12-10',
    direction: 'income' as const,
    amount: { minor: 24550n, currency: 'EUR' },
  };

  it('puts exactly the five members to the adjustment route, never a payee, a note or a kind', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireAdjustment({ version: '4' })));
    const result = await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, deps);
    expect(result.kind).toBe('saved');
    const call = calls[0];
    expect(call?.path).toBe(`/api/ledger/transactions/${ADJUSTMENT_TX}/balance-adjustment`);
    expect(call?.init.method).toBe('PUT');
    expect(call?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(bodyOf(call)).toEqual({
      version: '3',
      accountId: ACCOUNT,
      date: '2026-12-10',
      direction: 'income',
      amount: { amountMinor: 24550, currency: 'EUR' },
    });
    expect(Object.keys(bodyOf(call) as object).sort()).toEqual(['accountId', 'amount', 'date', 'direction', 'version']);
  });

  it('carries the destination account and its currency on a move', async () => {
    const { deps, calls } = fakeDeps(() =>
      json(200, wireAdjustment({ accountId: OTHER_ACCOUNT, amount: { amountMinor: 24550, currency: 'JPY' } })),
    );
    const result = await editBalanceAdjustment(
      ADJUSTMENT_TX,
      '3',
      { ...edit, accountId: OTHER_ACCOUNT, amount: { minor: 24550n, currency: 'JPY' } },
      deps,
    );
    expect(result.kind).toBe('saved');
    expect(bodyOf(calls[0])).toMatchObject({ accountId: OTHER_ACCOUNT, amount: { amountMinor: 24550, currency: 'JPY' } });
  });

  it.each(['..', '%2e%2e', 'a/b', ADJUSTMENT_TX.toUpperCase(), '', `${ADJUSTMENT_TX}?x=1`])(
    'sends nothing for the id "%s"',
    async (id) => {
      const { deps, calls } = fakeDeps(() => json(200, wireAdjustment()));
      expect(await editBalanceAdjustment(id, '3', edit, deps)).toEqual({ kind: 'failed' });
      expect(calls).toHaveLength(0);
    },
  );

  it('fails an answer about another transaction, another account or an ordinary transaction', async () => {
    const answer = (overrides: Record<string, unknown>) => fakeDeps(() => json(200, wireAdjustment(overrides))).deps;
    expect(await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, answer({ id: OTHER_TX }))).toEqual({ kind: 'failed' });
    expect(await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, answer({ accountId: OTHER_ACCOUNT }))).toEqual({ kind: 'failed' });
    const ordinary = fakeDeps(() => json(200, wireTransaction({ id: ADJUSTMENT_TX }))).deps;
    expect(await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, ordinary)).toEqual({ kind: 'failed' });
  });

  it.each([
    [400, { code: 'ledger.currency_mismatch' }, { kind: 'currency-mismatch' }],
    [400, { code: 'ledger.body_invalid' }, { kind: 'invalid' }],
    [404, {}, { kind: 'not-found' }],
    [409, { code: 'ledger.transaction_changed' }, { kind: 'changed' }],
    [409, { code: 'ledger.transaction_unchanged' }, { kind: 'unchanged' }],
    [409, { code: 'ledger.transaction_kind_mismatch' }, { kind: 'kind-mismatch' }],
    [409, { code: 'ledger.balance_out_of_range' }, { kind: 'balance-out-of-range' }],
    [409, { code: 'ledger.something_new' }, { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    expect(await editBalanceAdjustment(ADJUSTMENT_TX, '3', edit, throwingDeps().deps)).toEqual({ kind: 'failed' });
  });

  it('is told by the ordinary edit too when the route does not match the kind', async () => {
    const { deps } = fakeDeps(() => json(409, { code: 'ledger.transaction_kind_mismatch' }));
    expect(await editTransaction(TX, '3', input(), deps)).toEqual({ kind: 'kind-mismatch' });
  });

  it('refuses an ordinary edit answer that is an adjustment', async () => {
    const { deps } = fakeDeps(() => json(200, wireAdjustment({ id: TX })));
    expect(await editTransaction(TX, '3', input(), deps)).toEqual({ kind: 'failed' });
  });
});

describe('the transactions client', () => {
  it('hands onForbidden to the fetch, so a 403 reaches it', async () => {
    let received: (() => void) | undefined;
    const fetchFake: ApiFetchLike = (_path, _init, onForbidden) => {
      received = onForbidden;
      return Promise.resolve(json(403, {}));
    };
    const onForbidden = (): void => undefined;
    await deleteTransaction(TX, { fetch: fetchFake, onForbidden });
    expect(received).toBe(onForbidden);
  });
});
