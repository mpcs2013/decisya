import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { MAX_WIRE_MINOR, MIN_WIRE_MINOR } from '../money/minor-units';
import {
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  decimalsText,
} from '../shared/messages';
import {
  FIELD_BALANCE_EMPTY,
  FIELD_METHOD_MISSING,
  OPENING_HAS_TRANSACTIONS_REASON,
  OPENING_OWNER_ONLY_REASON,
  SAME_BALANCE,
  adjustmentTooLarge,
} from './messages';
import {
  differenceOf,
  fitsOneAdjustment,
  methodTwoAvailability,
  methodTwoReason,
  previewOf,
  validateSetBalance,
  type SetBalanceContext,
  type SetBalanceMethod,
  type SetBalanceValues,
} from './set-balance-model';

// R-W34 (#394 G2 D10, NFR-394-b): the set-balance model is exact in bigint, and says in the same
// words as the account screen what is wrong with the typed balance.

function ctx(overrides: Partial<SetBalanceContext> = {}): SetBalanceContext {
  return {
    currency: 'EUR',
    current: { minor: 95450n, currency: 'EUR' },
    openingDate: '2026-12-01',
    methodTwo: 'available',
    ...overrides,
  };
}

function values(overrides: Partial<SetBalanceValues> = {}): SetBalanceValues {
  return { balance: '1200.00', method: 'adjustment', date: '2026-12-14', ...overrides };
}

describe('differenceOf', () => {
  it('is an income when the new balance is higher and a spending when lower, exactly', () => {
    expect(differenceOf(95450n, 120000n)).toEqual({ direction: 'income', amountMinor: 24550n });
    expect(differenceOf(95450n, 50000n)).toEqual({ direction: 'spending', amountMinor: 45450n });
    expect(differenceOf(95450n, -4550n)).toEqual({ direction: 'spending', amountMinor: 100000n });
    expect(differenceOf(-4550n, 95450n)).toEqual({ direction: 'income', amountMinor: 100000n });
  });

  it('is none when the balances are equal', () => {
    expect(differenceOf(0n, 0n)).toBe('none');
    expect(differenceOf(MAX_WIRE_MINOR, MAX_WIRE_MINOR)).toBe('none');
  });

  it('is exact at the bounds of the wire range and beyond 2 to the power 53', () => {
    expect(differenceOf(0n, MAX_WIRE_MINOR)).toEqual({ direction: 'income', amountMinor: 9_007_199_254_740_991n });
    expect(differenceOf(0n, MIN_WIRE_MINOR)).toEqual({ direction: 'spending', amountMinor: 9_007_199_254_740_991n });
    expect(differenceOf(MIN_WIRE_MINOR, MAX_WIRE_MINOR)).toEqual({
      direction: 'income',
      amountMinor: 18_014_398_509_481_982n,
    });
    expect(differenceOf(MAX_WIRE_MINOR, MIN_WIRE_MINOR)).toEqual({
      direction: 'spending',
      amountMinor: 18_014_398_509_481_982n,
    });
    expect(differenceOf(MIN_WIRE_MINOR, MIN_WIRE_MINOR + 1n)).toEqual({ direction: 'income', amountMinor: 1n });
  });
});

describe('fitsOneAdjustment', () => {
  it('holds up to the largest wire amount and not one more', () => {
    expect(fitsOneAdjustment({ direction: 'income', amountMinor: MAX_WIRE_MINOR })).toBe(true);
    expect(fitsOneAdjustment({ direction: 'income', amountMinor: MAX_WIRE_MINOR + 1n })).toBe(false);
    expect(fitsOneAdjustment({ direction: 'spending', amountMinor: 1n })).toBe(true);
  });

  it('refuses no difference', () => {
    expect(fitsOneAdjustment('none')).toBe(false);
  });
});

describe('methodTwoAvailability', () => {
  it.each<['unknown' | 'owner' | 'not-owner', boolean, string]>([
    ['unknown', false, 'owner-only'],
    ['unknown', true, 'owner-only'],
    ['not-owner', false, 'owner-only'],
    ['not-owner', true, 'owner-only'],
    ['owner', true, 'has-transactions'],
    ['owner', false, 'available'],
  ])('role %s, account holds a transaction %s: %s', (role, locked, expected) => {
    expect(methodTwoAvailability(role, locked)).toBe(expected);
  });

  it('gives a reason text for each unavailable state and none when available', () => {
    expect(methodTwoReason('available')).toBeNull();
    expect(methodTwoReason('has-transactions')).toBe(OPENING_HAS_TRANSACTIONS_REASON);
    expect(methodTwoReason('owner-only')).toBe(OPENING_OWNER_ONLY_REASON);
    expect(OPENING_HAS_TRANSACTIONS_REASON).toBe(
      'This account has transactions, so its opening balance cannot be changed here. Add an adjustment transaction instead.',
    );
    expect(OPENING_OWNER_ONLY_REASON).toBe('Only the owner can change an opening balance.');
  });
});

describe('validateSetBalance: the conversion of Story 2', () => {
  it.each<[string, string, string, bigint]>([
    ['EUR', '1200.00', '120000', 120000n],
    ['EUR', '1200', '120000', 120000n],
    ['JPY', '5000', '5000', 5000n],
    ['KWD', '12.345', '12345', 12345n],
    ['EUR', '-45.50', '-4550', -4550n],
  ])('%s %s is %s minor units, by method 1 and by method 2', (currency, typed, _minor, expected) => {
    const context = ctx({ currency, current: { minor: 1n, currency } });
    const adjustment = validateSetBalance(values({ balance: typed }), context);
    expect(adjustment).toEqual({
      ok: true,
      request: {
        method: 'adjustment',
        newBalance: { minor: expected, currency },
        expectedBalance: { minor: 1n, currency },
      },
    });
    const opening = validateSetBalance(values({ balance: typed, method: 'opening' }), context);
    expect(opening).toEqual({
      ok: true,
      request: { method: 'opening', opening: { minor: expected, currency, date: '2026-12-01' } },
    });
  });

  it('accepts the balance limits themselves, by method 2 on a balance of 0', () => {
    const context = ctx({ current: { minor: 0n, currency: 'EUR' } });
    for (const [typed, minor] of [
      ['90071992547409.91', 9_007_199_254_740_991n],
      ['-90071992547409.91', -9_007_199_254_740_991n],
    ] as const) {
      const result = validateSetBalance(values({ balance: typed, method: 'opening' }), context);
      expect(result).toMatchObject({ ok: true, request: { opening: { minor } } });
    }
  });

  it('sends the balance the person saw as the expected balance, exactly as the register parsed it', () => {
    const current = { minor: 95450n, currency: 'EUR' };
    const result = validateSetBalance(values(), ctx({ current }));
    expect(result.ok && result.request.method === 'adjustment' ? result.request.expectedBalance : null).toBe(current);
  });

  it('converts again from the typed text at each call with the currency of that call', () => {
    expect(validateSetBalance(values({ balance: '12.5' }), ctx({ currency: 'EUR' })).ok).toBe(true);
    expect(validateSetBalance(values({ balance: '12.5' }), ctx({ currency: 'JPY', current: { minor: 0n, currency: 'JPY' } }))).toEqual({
      ok: false,
      errors: { balance: decimalsText('JPY', 0) },
      first: 'balance',
    });
  });
});

describe('validateSetBalance: every field error of Story 2', () => {
  it('asks for a method first, and puts the method error before every other (A4)', () => {
    expect(validateSetBalance(values({ method: null, balance: '' }), ctx())).toEqual({
      ok: false,
      errors: { method: FIELD_METHOD_MISSING, balance: FIELD_BALANCE_EMPTY },
      first: 'method',
    });
  });

  it.each<[string, string, string]>([
    ['an empty balance', '', FIELD_BALANCE_EMPTY],
    ['a blank balance', '   ', FIELD_BALANCE_EMPTY],
    ['text', 'abc', FIELD_AMOUNT_NOT_A_NUMBER],
    ['an exponent form', '12.5e3', FIELD_AMOUNT_NOT_A_NUMBER],
    ['a plus sign', '+5', FIELD_AMOUNT_NOT_A_NUMBER],
    ['a grouping comma', '1,200.00', FIELD_AMOUNT_NOT_A_NUMBER],
    ['too many decimals', '12.505', decimalsText('EUR', 2)],
    ['trailing zeros beyond the decimals', '12.500', decimalsText('EUR', 2)],
    ['beyond the wire range', '90071992547409.92', FIELD_AMOUNT_TOO_LARGE],
    ['below the wire range', '-90071992547409.92', FIELD_AMOUNT_TOO_LARGE],
  ])('refuses %s next to the balance field with the account screen\'s words', (_name, typed, message) => {
    expect(validateSetBalance(values({ balance: typed }), ctx())).toEqual({
      ok: false,
      errors: { balance: message },
      first: 'balance',
    });
  });

  it('refuses a balance equal to the current balance for both methods (Q8)', () => {
    for (const method of ['adjustment', 'opening'] as const) {
      expect(validateSetBalance(values({ balance: '954.50', method }), ctx())).toEqual({
        ok: false,
        errors: { balance: SAME_BALANCE },
        first: 'balance',
      });
    }
    expect(SAME_BALANCE).toBe('The new balance is the same as the current balance. Nothing was changed.');
  });

  it('refuses a difference too large for one adjustment, and names the other method only when it is on offer (Q9)', () => {
    const current = { minor: -9_007_199_254_740_991n, currency: 'EUR' };
    const typed = '90071992547409.91';
    expect(validateSetBalance(values({ balance: typed }), ctx({ current }))).toEqual({
      ok: false,
      errors: { balance: adjustmentTooLarge(true) },
      first: 'balance',
    });
    expect(validateSetBalance(values({ balance: typed }), ctx({ current, methodTwo: 'owner-only' }))).toEqual({
      ok: false,
      errors: { balance: adjustmentTooLarge(false) },
      first: 'balance',
    });
    expect(adjustmentTooLarge(false)).toBe('The difference is too large for one adjustment.');
    expect(adjustmentTooLarge(true)).toContain('Change the opening balance');
  });

  it('does not refuse that difference for method 2, which sends no difference', () => {
    const current = { minor: -9_007_199_254_740_991n, currency: 'EUR' };
    const result = validateSetBalance(values({ balance: '90071992547409.91', method: 'opening' }), ctx({ current }));
    expect(result.ok).toBe(true);
  });

  it('accepts a difference of exactly the largest amount', () => {
    const current = { minor: 0n, currency: 'EUR' };
    expect(validateSetBalance(values({ balance: '90071992547409.91' }), ctx({ current })).ok).toBe(true);
  });

  it.each<[string, SetBalanceContext['methodTwo'], string]>([
    ['the account holds a transaction', 'has-transactions', OPENING_HAS_TRANSACTIONS_REASON],
    ['the caller is not the owner or the role is unknown', 'owner-only', OPENING_OWNER_ONLY_REASON],
  ])('refuses method 2 at the method field when %s, so nothing is sent', (_name, methodTwo, reason) => {
    expect(validateSetBalance(values({ method: 'opening' }), ctx({ methodTwo }))).toEqual({
      ok: false,
      errors: { method: reason },
      first: 'method',
    });
  });

  it('keeps method 1 available whatever the state of method 2', () => {
    for (const methodTwo of ['has-transactions', 'owner-only'] as const) {
      expect(validateSetBalance(values(), ctx({ methodTwo })).ok).toBe(true);
    }
  });
});

describe('validateSetBalance: the date of method 2 (Q7)', () => {
  const noDate = ctx({ openingDate: null });

  it('asks for the date only when the account has none, and sends the date typed', () => {
    const result = validateSetBalance(values({ method: 'opening', date: ' 2026-12-14 ' }), noDate);
    expect(result).toMatchObject({ ok: true, request: { opening: { date: '2026-12-14' } } });
  });

  it('keeps the stored date and ignores the field when the account has one', () => {
    const result = validateSetBalance(values({ method: 'opening', date: 'nonsense' }), ctx());
    expect(result).toMatchObject({ ok: true, request: { opening: { date: '2026-12-01' } } });
  });

  it.each<[string, string, string]>([
    ['empty', '', FIELD_DATE_NEEDED],
    ['blank', '   ', FIELD_DATE_NEEDED],
    ['not a calendar date', '2026-02-30', FIELD_DATE_FORMAT],
    ['a wrong format', '14.12.2026', FIELD_DATE_FORMAT],
  ])('refuses a date that is %s with the account screen\'s words', (_name, date, message) => {
    expect(validateSetBalance(values({ method: 'opening', date }), noDate)).toEqual({
      ok: false,
      errors: { date: message },
      first: 'date',
    });
  });

  it('does not check the date for method 1', () => {
    expect(validateSetBalance(values({ method: 'adjustment', date: '' }), noDate).ok).toBe(true);
  });

  it('lists the errors in the order method, balance, date', () => {
    const result = validateSetBalance(values({ method: 'opening', balance: 'x', date: '' }), ctx({ openingDate: null, methodTwo: 'owner-only' }));
    expect(result.ok).toBe(false);
    expect(result.ok ? [] : Object.keys(result.errors)).toEqual(['method', 'balance', 'date']);
    expect(result.ok ? '' : result.first).toBe('method');
  });
});

describe('previewOf (A10)', () => {
  it('says an income and the new balance, exactly', () => {
    expect(previewOf(values(), ctx())).toBe('An income of 245.50 EUR will be added. The new balance will be 1,200.00 EUR.');
  });

  it('says a spending, with a negative new balance', () => {
    expect(previewOf(values({ balance: '-45.50' }), ctx())).toBe(
      'A spending of 1,000.00 EUR will be added. The new balance will be -45.50 EUR.',
    );
  });

  it.each<[string, SetBalanceMethod | null]>([
    ['no method', null],
    ['method 2', 'opening'],
  ])('says nothing for %s', (_name, method) => {
    expect(previewOf(values({ method }), ctx())).toBeNull();
  });

  it.each(['', 'abc', '12.505', '954.50', '90071992547409.92'])('says nothing for the balance "%s"', (typed) => {
    expect(previewOf(values({ balance: typed }), ctx())).toBeNull();
  });

  it('says nothing for a difference too large for one adjustment and is exact beyond 2 to the power 53', () => {
    const wide = ctx({ current: { minor: -9_007_199_254_740_991n, currency: 'EUR' } });
    expect(previewOf(values({ balance: '90071992547409.91' }), wide)).toBeNull();
    const edge = ctx({ current: { minor: 0n, currency: 'EUR' } });
    expect(previewOf(values({ balance: '90071992547409.91' }), edge)).toBe(
      'An income of 90,071,992,547,409.91 EUR will be added. The new balance will be 90,071,992,547,409.91 EUR.',
    );
  });

  it('writes each currency with its own decimals', () => {
    expect(previewOf(values({ balance: '5000' }), ctx({ currency: 'JPY', current: { minor: 1000n, currency: 'JPY' } }))).toBe(
      'An income of 4,000 JPY will be added. The new balance will be 5,000 JPY.',
    );
    expect(previewOf(values({ balance: '12.345' }), ctx({ currency: 'KWD', current: { minor: 1500n, currency: 'KWD' } }))).toBe(
      'An income of 10.845 KWD will be added. The new balance will be 12.345 KWD.',
    );
  });
});

describe('the model holds no floating point (NFR-394-b, R-W34)', () => {
  const source = readFileSync(fileURLToPath(new URL('./set-balance-model.ts', import.meta.url)), 'utf8');
  const code = source
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/(^|[^:'"`])\/\/.*$/gm, '$1')
    .replace(/'(?:[^'\\\n]|\\.)*'/g, "''")
    .replace(/`(?:[^`\\]|\\.)*`/g, '``');

  it('reads the file', () => {
    expect(code).toContain('export function differenceOf');
  });

  it.each([
    ['Number(', /\bNumber\s*\(/],
    ['parseFloat', /\bparseFloat\b/],
    ['parseInt', /\bparseInt\b/],
    ['Math', /\bMath\b/],
    ['Date', /\bDate\b/],
    ['a division, remainder or multiplication', / [*/%] |\*\*|[*/%]=/],
    ['a unary plus', /[=(,]\s*\+[A-Za-z0-9]/],
    ['a number literal with a decimal point or an exponent', /\b\d+\.\d+\b|\b\d+e\d+\b/i],
  ])('has no %s', (_name, pattern) => {
    expect(pattern.test(code)).toBe(false);
  });

  it('types every amount as a bigint', () => {
    expect(code).toMatch(/amountMinor: bigint/);
    expect(code).toMatch(/current: bigint, next: bigint/);
  });
});
