import { describe, expect, it } from 'vitest';
import type { ApiFetchLike } from './bff';
import {
  createAccount,
  listAccounts,
  parseAccount,
  parseAccountList,
  parseLimitRefusal,
  renameAccount,
  type LedgerDeps,
  type WireAccount,
  type WireAccountList,
} from './ledger';

// R-W9 (ledger) and M342-02: what crosses the wire is fixed in both directions.

const ID_A = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
const ID_B = 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d';

function wireAccount(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const base: WireAccount = {
    id: ID_A,
    name: 'Everyday',
    currency: 'EUR',
    openingBalance: { amountMinor: 100000, currency: 'EUR' },
    openingDate: '2026-12-01',
    balance: { amountMinor: 125000, currency: 'EUR' },
    currencyLocked: false,
  };
  return { ...base, ...overrides };
}

function wireList(accounts: unknown[], usage: Record<string, unknown> = { used: 1, limit: 2 }): unknown {
  return { accounts, usage };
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
  onForbidden: (() => void) | undefined;
}

function fakeDeps(respond: () => Response | Promise<Response>): { deps: LedgerDeps; calls: Recorded[] } {
  const calls: Recorded[] = [];
  const fetchFake: ApiFetchLike = (path, init, onForbidden) => {
    calls.push({ path, init: init ?? {}, onForbidden });
    return Promise.resolve(respond());
  };
  return { deps: { fetch: fetchFake }, calls };
}

describe('parseAccount', () => {
  it('builds an account with bigint minor units from a valid body', () => {
    const account = parseAccount(wireAccount());
    expect(account).toEqual({
      id: ID_A,
      name: 'Everyday',
      currency: 'EUR',
      openingBalance: { minor: 100000n, currency: 'EUR' },
      openingDate: '2026-12-01',
      balance: { minor: 125000n, currency: 'EUR' },
    });
  });

  it('accepts a null opening date and ignores members it does not know', () => {
    const account = parseAccount(wireAccount({ openingDate: null, extra: { deep: true } }));
    expect(account?.openingDate).toBeNull();
    expect(account).not.toHaveProperty('extra');
    expect(account).not.toHaveProperty('currencyLocked');
  });

  it('accepts a negative balance and a currency with another exponent', () => {
    const account = parseAccount(
      wireAccount({
        currency: 'KWD',
        openingBalance: { amountMinor: 0, currency: 'KWD' },
        balance: { amountMinor: -1500, currency: 'KWD' },
      }),
    );
    expect(account?.balance).toEqual({ minor: -1500n, currency: 'KWD' });
  });

  it.each<[string, Record<string, unknown>]>([
    ['a non-UUID id', { id: 'not-a-uuid' }],
    ['an upper-case id', { id: ID_A.toUpperCase() }],
    ['a path-like id', { id: '..' }],
    ['a numeric id', { id: 5 }],
    ['a non-string name', { name: 7 }],
    ['an unknown currency code', { currency: 'ABC', openingBalance: { amountMinor: 0, currency: 'ABC' }, balance: { amountMinor: 0, currency: 'ABC' } }],
    ['a lower-case currency', { currency: 'eur' }],
    ['a fraction as amount', { balance: { amountMinor: 12.5, currency: 'EUR' } }],
    ['a string amount', { balance: { amountMinor: '125000', currency: 'EUR' } }],
    ['an amount beyond the safe range', { balance: { amountMinor: 2 ** 53, currency: 'EUR' } }],
    ['a balance currency that differs from the account', { balance: { amountMinor: 1, currency: 'USD' } }],
    ['an opening currency that differs from the account', { openingBalance: { amountMinor: 1, currency: 'USD' } }],
    ['a missing balance', { balance: undefined }],
    ['a null balance', { balance: null }],
    ['a bad opening date', { openingDate: '01/12/2026' }],
    ['a numeric opening date', { openingDate: 20261201 }],
    ['a non-boolean locked flag', { currencyLocked: 'no' }],
  ])('refuses %s', (_name, overrides) => {
    expect(parseAccount(wireAccount(overrides))).toBeNull();
  });

  it.each([null, undefined, 'x', 5, [], [wireAccount()]])('refuses a non-object body %#', (body) => {
    expect(parseAccount(body)).toBeNull();
  });

  it('refuses a body that lacks a member', () => {
    const without = wireAccount();
    delete without.name;
    expect(parseAccount(without)).toBeNull();
  });
});

describe('M342-02 a: hostile members never reach a prototype', () => {
  it('parses a list whose account and body carry __proto__ and constructor members', () => {
    const text = `{"accounts":[{"id":"${ID_A}","name":"Everyday","currency":"EUR",
      "openingBalance":{"amountMinor":0,"currency":"EUR"},"openingDate":null,
      "balance":{"amountMinor":0,"currency":"EUR","__proto__":{"x":1}},"currencyLocked":false,
      "__proto__":{"x":1},"constructor":{"prototype":{"x":1}}}],
      "usage":{"used":1,"limit":2,"__proto__":{"x":1}},"__proto__":{"x":1},"constructor":{"x":1}}`;
    const parsed = parseAccountList(JSON.parse(text) as unknown);
    expect(parsed).not.toBeNull();
    expect(parsed?.accounts).toHaveLength(1);
    expect(parsed).not.toHaveProperty('x');
    expect(parsed?.accounts[0]).not.toHaveProperty('x');
    expect(Object.getPrototypeOf(parsed?.accounts[0])).toBe(Object.prototype);
    expect(({} as Record<string, unknown>).x).toBeUndefined();
  });

  it('does not treat an inherited member as present', () => {
    expect(parseAccountList(Object.create({ accounts: [], usage: { used: 0, limit: 2 } }))).toBeNull();
  });
});

describe('parseAccountList', () => {
  it('reads the accounts and the use', () => {
    const list = parseAccountList(wireList([wireAccount(), wireAccount({ id: ID_B, name: 'Travel' })], { used: 2, limit: 2 }));
    expect(list?.accounts.map((account) => account.name)).toEqual(['Everyday', 'Travel']);
    expect(list?.used).toBe(2);
    expect(list?.limit).toBe(2);
  });

  it('reads a null limit and an empty list', () => {
    const list = parseAccountList(wireList([], { used: 0, limit: null }));
    expect(list).toEqual({ accounts: [], used: 0, limit: null });
  });

  it.each<[string, unknown]>([
    ['a negative used', wireList([], { used: -1, limit: 2 })],
    ['a fractional used', wireList([], { used: 1.5, limit: 2 })],
    ['a string used', wireList([], { used: '1', limit: 2 })],
    ['a negative limit', wireList([], { used: 0, limit: -2 })],
    ['a string limit', wireList([], { used: 0, limit: '2' })],
    ['a missing limit', wireList([], { used: 0 })],
    ['a missing usage', { accounts: [] }],
    ['accounts that is not an array', { accounts: {}, usage: { used: 0, limit: 2 } }],
    ['one bad account among good ones', wireList([wireAccount(), wireAccount({ id: 'x' })])],
    ['a null body', null],
  ])('refuses %s as a whole', (_name, body) => {
    expect(parseAccountList(body)).toBeNull();
  });
});

describe('parseLimitRefusal', () => {
  it('reads only code and limit', () => {
    expect(parseLimitRefusal({ code: 'ledger.account_limit_reached', limit: 5, title: 'x', detail: 'y' })).toEqual({ limit: 5 });
  });

  it.each([
    ['a missing limit', { code: 'ledger.account_limit_reached' }],
    ['a negative limit', { code: 'ledger.account_limit_reached', limit: -1 }],
    ['a fractional limit', { code: 'ledger.account_limit_reached', limit: 1.5 }],
    ['a string limit', { code: 'ledger.account_limit_reached', limit: '5' }],
  ])('gives no number for %s', (_name, body) => {
    expect(parseLimitRefusal(body)).toEqual({ limit: null });
  });

  it.each([null, 'x', [], {}, { code: 'ledger.currency_locked' }, { code: 5 }])(
    'is "other" for %j',
    (body) => {
      expect(parseLimitRefusal(body)).toBe('other');
    },
  );
});

describe('listAccounts', () => {
  it('requests the fixed path with a timeout and returns the parsed list', async () => {
    const body: WireAccountList = {
      accounts: [wireAccount() as unknown as WireAccount],
      usage: { used: 1, limit: 2 },
    };
    const { deps, calls } = fakeDeps(() => json(200, body));
    const result = await listAccounts(deps);
    expect(result.kind).toBe('ok');
    expect(calls).toHaveLength(1);
    expect(calls[0]?.path).toBe('/api/ledger/accounts');
    expect(calls[0]?.init.method).toBe('GET');
    expect(calls[0]?.init.signal).toBeInstanceOf(AbortSignal);
    expect(calls[0]?.init.signal?.aborted).toBe(false);
  });

  it.each([
    [401, 'session-ended'],
    [403, 'forbidden'],
    [429, 'rate-limited'],
    [500, 'failed'],
    [502, 'failed'],
    [404, 'failed'],
    [204, 'failed'],
  ])('maps status %i to %s', async (status, kind) => {
    const { deps } = fakeDeps(() => new Response(status === 204 ? null : '{}', { status }));
    expect(await listAccounts(deps)).toEqual({ kind });
  });

  it('fails the whole list for an unusable body, a non-JSON body and a thrown fetch', async () => {
    expect(await listAccounts(fakeDeps(() => json(200, { accounts: [] })).deps)).toEqual({ kind: 'failed' });
    expect(await listAccounts(fakeDeps(() => new Response('<html>', { status: 200 })).deps)).toEqual({ kind: 'failed' });
    const thrown: LedgerDeps = {
      fetch: () => Promise.reject(new TypeError('network')),
    };
    expect(await listAccounts(thrown)).toEqual({ kind: 'failed' });
  });

  it('treats a timeout as a failure', async () => {
    const timedOut: LedgerDeps = {
      fetch: () => Promise.reject(new DOMException('The operation timed out.', 'TimeoutError')),
    };
    expect(await listAccounts(timedOut)).toEqual({ kind: 'failed' });
  });

  it('hands onForbidden to the fetch, so a 403 reaches it', async () => {
    const seen: string[] = [];
    const fetchFake: ApiFetchLike = (_path, _init, onForbidden) => {
      onForbidden?.();
      return Promise.resolve(json(403, {}));
    };
    const result = await listAccounts({ fetch: fetchFake, onForbidden: () => seen.push('403') });
    expect(result).toEqual({ kind: 'forbidden' });
    expect(seen).toEqual(['403']);
  });

  it('keeps no state between calls (nothing is cached)', async () => {
    let calls = 0;
    const { deps } = fakeDeps(() => {
      calls += 1;
      return json(200, wireList([]));
    });
    await listAccounts(deps);
    await listAccounts(deps);
    expect(calls).toBe(2);
  });
});

describe('createAccount', () => {
  const created = wireAccount();

  it('posts JSON with the explicit content type and the minor units as an integer', async () => {
    const { deps, calls } = fakeDeps(() => json(201, created));
    const result = await createAccount(
      { name: '  Everyday ', currency: 'EUR', opening: { minor: 125000n, date: '2026-12-01' } },
      deps,
    );
    expect(result.kind).toBe('created');
    const call = calls[0];
    expect(call?.path).toBe('/api/ledger/accounts');
    expect(call?.init.method).toBe('POST');
    expect(call?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(call?.init.body).toBe(
      '{"name":"  Everyday ","currency":"EUR","openingBalance":{"amountMinor":125000,"currency":"EUR"},"openingDate":"2026-12-01"}',
    );
    expect(call?.init.signal).toBeInstanceOf(AbortSignal);
  });

  it('sends neither opening member without an opening balance', async () => {
    const { deps, calls } = fakeDeps(() => json(201, created));
    await createAccount({ name: 'Savings', currency: 'CHF', opening: null }, deps);
    expect(calls[0]?.init.body).toBe('{"name":"Savings","currency":"CHF"}');
  });

  it('writes the exponent-specific amounts the form computed', async () => {
    const { deps, calls } = fakeDeps(() => json(201, created));
    await createAccount({ name: 'K', currency: 'KWD', opening: { minor: 1500000n, date: '2026-12-01' } }, deps);
    await createAccount({ name: 'J', currency: 'JPY', opening: { minor: -4550n, date: '2026-12-01' } }, deps);
    const first = calls[0]?.init.body;
    const second = calls[1]?.init.body;
    expect(typeof first).toBe('string');
    expect(typeof second).toBe('string');
    expect(typeof first === 'string' ? first : '').toContain('"amountMinor":1500000,');
    expect(typeof second === 'string' ? second : '').toContain('"amountMinor":-4550,');
  });

  it('fails without a request when the amount is outside the wire range', async () => {
    const { deps, calls } = fakeDeps(() => json(201, created));
    const result = await createAccount(
      { name: 'Big', currency: 'EUR', opening: { minor: 9_007_199_254_740_992n, date: '2026-12-01' } },
      deps,
    );
    expect(result).toEqual({ kind: 'failed' });
    expect(calls).toHaveLength(0);
  });

  it.each([
    [400, { code: 'ledger.name_invalid' }, { kind: 'invalid' }],
    [400, 'not json', { kind: 'invalid' }],
    [409, { code: 'ledger.account_limit_reached', limit: 5 }, { kind: 'limit-reached', limit: 5 }],
    [409, { code: 'ledger.account_limit_reached' }, { kind: 'limit-reached', limit: null }],
    [409, { code: 'ledger.currency_locked' }, { kind: 'failed' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, { title: 'boom' }, { kind: 'failed' }],
    [503, {}, { kind: 'failed' }],
    [200, {}, { kind: 'failed' }],
    [201, { id: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    const result = await createAccount({ name: 'Trip', currency: 'EUR', opening: null }, deps);
    expect(result).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    const result = await createAccount(
      { name: 'Trip', currency: 'EUR', opening: null },
      { fetch: () => Promise.reject(new TypeError('network')) },
    );
    expect(result).toEqual({ kind: 'failed' });
  });
});

describe('renameAccount', () => {
  it('puts JSON to the fixed path of the account', async () => {
    const { deps, calls } = fakeDeps(() => json(200, wireAccount({ name: 'Household' })));
    const result = await renameAccount(ID_A, 'Household', deps);
    expect(result.kind).toBe('renamed');
    expect(calls[0]?.path).toBe(`/api/ledger/accounts/${ID_A}/name`);
    expect(calls[0]?.init.method).toBe('PUT');
    expect(calls[0]?.init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(calls[0]?.init.body).toBe('{"name":"Household"}');
  });

  it.each(['..', '%2e%2e', 'a/b', ID_A.toUpperCase(), '', ' ', `${ID_A}/../x`, `${ID_A}?x=1`])(
    'makes no request for the id "%s" (M342-02 b)',
    async (id) => {
      const { deps, calls } = fakeDeps(() => json(200, wireAccount()));
      expect(await renameAccount(id, 'Name', deps)).toEqual({ kind: 'failed' });
      expect(calls).toHaveLength(0);
    },
  );

  it.each([
    [400, { code: 'ledger.name_invalid' }, { kind: 'invalid' }],
    [404, {}, { kind: 'not-found' }],
    [403, {}, { kind: 'forbidden' }],
    [401, {}, { kind: 'session-ended' }],
    [429, {}, { kind: 'rate-limited' }],
    [500, {}, { kind: 'failed' }],
    [409, {}, { kind: 'failed' }],
    [200, { id: 'nope' }, { kind: 'failed' }],
  ])('maps %i %j to %j', async (status, body, expected) => {
    const { deps } = fakeDeps(() => json(status, body));
    expect(await renameAccount(ID_A, 'Name', deps)).toEqual(expected);
  });

  it('maps a thrown fetch to a failure', async () => {
    const result = await renameAccount(ID_A, 'Name', {
      fetch: () => Promise.reject(new DOMException('timed out', 'TimeoutError')),
    });
    expect(result).toEqual({ kind: 'failed' });
  });
});
