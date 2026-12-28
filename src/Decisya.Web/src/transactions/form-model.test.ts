import { describe, expect, it } from 'vitest';
import {
  FIELD_ORDER,
  validateAdjustmentEdit,
  validateAmount,
  validateDate,
  validateNote,
  validatePayee,
  validateTransaction,
  type TransactionValues,
} from './form-model';
import {
  FIELD_AMOUNT_EMPTY,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_SIGNED,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_AMOUNT_ZERO,
  FIELD_DATE_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DIRECTION_MISSING,
  FIELD_NOTE_TOO_LONG,
  FIELD_PAYEE_EMPTY,
  FIELD_PAYEE_TOO_LONG,
} from './messages';

// R-W31 (G1 Story 2): every field error, signs refused before parsing, the exponent table, the
// code-point limits, and the currency read from the account selected at validation time.

const ACCOUNT = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
const OTHER_ACCOUNT = 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d';
const EUR = { accountId: ACCOUNT, currency: 'EUR' };

function values(overrides: Partial<TransactionValues> = {}): TransactionValues {
  return {
    date: '2026-12-10',
    direction: 'spending',
    amount: '45.50',
    payee: 'Albert Heijn',
    note: 'weekly shop',
    categoryId: null,
    subcategoryId: null,
    ...overrides,
  };
}

describe('validateAmount', () => {
  it.each([
    ['', FIELD_AMOUNT_EMPTY],
    ['   ', FIELD_AMOUNT_EMPTY],
    ['abc', FIELD_AMOUNT_NOT_A_NUMBER],
    ['12.5e3', FIELD_AMOUNT_NOT_A_NUMBER],
    ['1,000.00', FIELD_AMOUNT_NOT_A_NUMBER],
    ['.5', FIELD_AMOUNT_NOT_A_NUMBER],
    ['4 5', FIELD_AMOUNT_NOT_A_NUMBER],
    ['0', FIELD_AMOUNT_ZERO],
    ['0.00', FIELD_AMOUNT_ZERO],
    ['000', FIELD_AMOUNT_ZERO],
    ['12.505', 'EUR allows at most 2 decimal places.'],
    ['12.500', 'EUR allows at most 2 decimal places.'],
    ['99999999999999999', FIELD_AMOUNT_TOO_LARGE],
  ])('refuses "%s" in EUR', (text, message) => {
    expect(validateAmount(text, 'EUR')).toBe(message);
  });

  it.each(['-45.50', '+45.50', '-0', '+0', ' -45.50', '  +1', '-', '+'])('refuses the sign of "%s" before parsing', (text) => {
    expect(validateAmount(text, 'EUR')).toBe(FIELD_AMOUNT_SIGNED);
  });

  it.each([
    ['5000', 'JPY'],
    ['12.50', 'EUR'],
    ['12.345', 'KWD'],
    ['0.01', 'EUR'],
    ['  45.50  ', 'EUR'],
    ['90071992547409.91', 'EUR'],
  ])('accepts "%s" in %s', (text, currency) => {
    expect(validateAmount(text, currency)).toBeNull();
  });

  it.each([
    ['12.5', 'JPY', 'JPY allows at most 0 decimal places.'],
    ['12.3456', 'KWD', 'KWD allows at most 3 decimal places.'],
    ['12.345', 'EUR', 'EUR allows at most 2 decimal places.'],
  ])('refuses "%s" in %s with the exponent of that currency', (text, currency, message) => {
    expect(validateAmount(text, currency)).toBe(message);
  });

  it('refuses a currency the table does not hold', () => {
    expect(validateAmount('5', 'XXX')).toBe(FIELD_AMOUNT_NOT_A_NUMBER);
  });
});

describe('validatePayee', () => {
  it.each(['', '   ', '\t\n'])('refuses the empty payee "%j"', (payee) => {
    expect(validatePayee(payee)).toBe(FIELD_PAYEE_EMPTY);
  });

  it('accepts 80 code points and refuses 81', () => {
    expect(validatePayee('a'.repeat(80))).toBeNull();
    expect(validatePayee('a'.repeat(81))).toBe(FIELD_PAYEE_TOO_LONG);
  });

  it('counts an astral character once', () => {
    expect(validatePayee('\u{1F600}'.repeat(80))).toBeNull();
    expect(validatePayee('\u{1F600}'.repeat(81))).toBe(FIELD_PAYEE_TOO_LONG);
  });

  it('counts the trimmed text', () => {
    expect(validatePayee(`  ${'a'.repeat(80)}  `)).toBeNull();
  });
});

describe('validateNote', () => {
  it('accepts an empty note, 500 code points and a note with line breaks', () => {
    expect(validateNote('')).toBeNull();
    expect(validateNote('a'.repeat(500))).toBeNull();
    expect(validateNote('line one\nline two\r\nline three')).toBeNull();
  });

  it('refuses 501 code points, counting an astral character once', () => {
    expect(validateNote('a'.repeat(501))).toBe(FIELD_NOTE_TOO_LONG);
    expect(validateNote('\u{1F600}'.repeat(500))).toBeNull();
    expect(validateNote('\u{1F600}'.repeat(501))).toBe(FIELD_NOTE_TOO_LONG);
  });
});

describe('validateDate', () => {
  it.each([
    ['', FIELD_DATE_EMPTY],
    ['   ', FIELD_DATE_EMPTY],
    ['2026-02-30', FIELD_DATE_FORMAT],
    ['2026-13-01', FIELD_DATE_FORMAT],
    ['10-12-2026', FIELD_DATE_FORMAT],
    ['2026/12/10', FIELD_DATE_FORMAT],
    ['2026-12-10T00:00', FIELD_DATE_FORMAT],
  ])('refuses "%s"', (date, message) => {
    expect(validateDate(date)).toBe(message);
  });

  it.each(['2026-12-10', '2024-02-29', ' 2026-12-10 '])('accepts "%s"', (date) => {
    expect(validateDate(date)).toBeNull();
  });
});

describe('validateTransaction', () => {
  it('converts a valid spending to unsigned minor units in the account currency', () => {
    const result = validateTransaction(values(), EUR);
    expect(result).toEqual({
      ok: true,
      input: {
        accountId: ACCOUNT,
        date: '2026-12-10',
        direction: 'spending',
        amount: { minor: 4550n, currency: 'EUR' },
        payee: 'Albert Heijn',
        note: 'weekly shop',
        categoryId: null,
        subcategoryId: null,
      },
    });
  });

  it('carries the stored choice into the input unchanged', () => {
    const categoryId = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d21';
    const subcategoryId = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d22';
    const result = validateTransaction(values({ categoryId, subcategoryId }), EUR);
    expect(result.ok && result.input).toMatchObject({ categoryId, subcategoryId });
  });

  it.each([
    ['JPY', '5000', 5000n],
    ['EUR', '12.50', 1250n],
    ['KWD', '12.345', 12345n],
  ])('uses the exponent of %s: "%s" is %s minor units', (currency, typed, minor) => {
    const result = validateTransaction(values({ amount: typed }), { accountId: ACCOUNT, currency });
    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.input.amount).toEqual({ minor, currency });
    }
  });

  it('sends the payee exactly as typed and trims only the date', () => {
    const result = validateTransaction(values({ payee: '  ACME  ', date: ' 2026-12-10 ' }), EUR);
    expect(result.ok && result.input.payee).toBe('  ACME  ');
    expect(result.ok && result.input.date).toBe('2026-12-10');
  });

  it('sends a blank note as null and keeps line breaks in a note exactly as typed', () => {
    const blank = validateTransaction(values({ note: '  \n ' }), EUR);
    expect(blank.ok && blank.input.note).toBeNull();
    const lines = validateTransaction(values({ note: 'one\ntwo' }), EUR);
    expect(lines.ok && lines.input.note).toBe('one\ntwo');
  });

  it('refuses a missing direction: there is no default', () => {
    const result = validateTransaction(values({ direction: '' }), EUR);
    expect(result).toEqual({ ok: false, errors: { direction: FIELD_DIRECTION_MISSING }, first: 'direction' });
  });

  it('refuses a signed amount whatever the direction', () => {
    for (const direction of ['income', 'spending'] as const) {
      for (const amount of ['-45.50', '+45.50']) {
        const result = validateTransaction(values({ direction, amount }), EUR);
        expect(result).toEqual({ ok: false, errors: { amount: FIELD_AMOUNT_SIGNED }, first: 'amount' });
      }
    }
  });

  it('reports every error and the first in field order', () => {
    const result = validateTransaction(
      values({ date: '2026-02-30', direction: '', amount: '0', payee: '', note: 'a'.repeat(501) }),
      EUR,
    );
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.first).toBe('date');
      expect(Object.keys(result.errors).sort()).toEqual([...FIELD_ORDER].sort());
      expect(result.errors).toEqual({
        date: FIELD_DATE_FORMAT,
        direction: FIELD_DIRECTION_MISSING,
        amount: FIELD_AMOUNT_ZERO,
        payee: FIELD_PAYEE_EMPTY,
        note: FIELD_NOTE_TOO_LONG,
      });
    }
  });

  it('points at the first invalid field after the valid ones', () => {
    const result = validateTransaction(values({ amount: '12.505', payee: '' }), EUR);
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.first).toBe('amount');
    }
  });

  it('reads the currency at validation time: the same text is checked against the account selected now', () => {
    const typed = values({ amount: '45.50' });
    const eur = validateTransaction(typed, EUR);
    expect(eur.ok).toBe(true);
    const yen = validateTransaction(typed, { accountId: OTHER_ACCOUNT, currency: 'JPY' });
    expect(yen.ok).toBe(false);
    if (!yen.ok) {
      expect(yen.errors.amount).toBe('JPY allows at most 0 decimal places.');
      expect(yen.first).toBe('amount');
    }
    const whole = validateTransaction(values({ amount: '4550' }), { accountId: OTHER_ACCOUNT, currency: 'JPY' });
    expect(whole.ok && whole.input.accountId).toBe(OTHER_ACCOUNT);
    expect(whole.ok && whole.input.amount).toEqual({ minor: 4550n, currency: 'JPY' });
  });

  it('refuses an amount above the largest the API accepts', () => {
    const result = validateTransaction(values({ amount: '99999999999999999' }), EUR);
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.errors.amount).toBe(FIELD_AMOUNT_TOO_LARGE);
    }
  });
});

// #394 A17: the edit of a balance adjustment has the rules of the date, the direction and the amount,
// and no payee and no note to check or to send.
describe('validateAdjustmentEdit', () => {
  it('converts a valid edit to exactly the four members of the adjustment edit', () => {
    const result = validateAdjustmentEdit(values({ direction: 'income', amount: '245.50', payee: '', note: '' }), EUR);
    expect(result).toEqual({
      ok: true,
      input: {
        accountId: ACCOUNT,
        date: '2026-12-10',
        direction: 'income',
        amount: { minor: 24550n, currency: 'EUR' },
      },
    });
    expect(result.ok && Object.keys(result.input).sort()).toEqual(['accountId', 'amount', 'date', 'direction']);
  });

  it('ignores whatever a payee or a note field would hold: an adjustment has neither', () => {
    const typed = validateAdjustmentEdit(values({ payee: 'x'.repeat(200), note: 'y'.repeat(900) }), EUR);
    expect(typed.ok).toBe(true);
    expect(typed.ok && 'payee' in typed.input).toBe(false);
    expect(typed.ok && 'note' in typed.input).toBe(false);
  });

  it('reports the date, the direction and the amount, never a payee or a note error', () => {
    const result = validateAdjustmentEdit(values({ date: '2026-02-30', direction: '', amount: '0', payee: '', note: '' }), EUR);
    expect(result).toEqual({
      ok: false,
      errors: { date: FIELD_DATE_FORMAT, direction: FIELD_DIRECTION_MISSING, amount: FIELD_AMOUNT_ZERO },
      first: 'date',
    });
  });

  it('refuses a signed amount and an amount in the wrong exponent, with the same words as the ordinary edit', () => {
    expect(validateAdjustmentEdit(values({ amount: '-5' }), EUR)).toEqual({
      ok: false,
      errors: { amount: FIELD_AMOUNT_SIGNED },
      first: 'amount',
    });
    const yen = validateAdjustmentEdit(values({ amount: '45.50' }), { accountId: OTHER_ACCOUNT, currency: 'JPY' });
    expect(yen.ok).toBe(false);
    expect(!yen.ok && yen.errors.amount).toBe('JPY allows at most 0 decimal places.');
  });

  it('reads the currency of the account it is sent to, so a move to another currency re-converts', () => {
    const whole = validateAdjustmentEdit(values({ amount: '4550' }), { accountId: OTHER_ACCOUNT, currency: 'JPY' });
    expect(whole.ok && whole.input.accountId).toBe(OTHER_ACCOUNT);
    expect(whole.ok && whole.input.amount).toEqual({ minor: 4550n, currency: 'JPY' });
  });
});
