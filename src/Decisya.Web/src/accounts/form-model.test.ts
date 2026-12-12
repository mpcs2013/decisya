import { describe, expect, it } from 'vitest';
import {
  FIELD_ORDER,
  validateBalance,
  validateCreate,
  validateName,
  validateCorrection,
  validateRename,
  type CorrectValues,
  type CreateValues,
} from './form-model';
import {
  FIELD_AMOUNT_NEEDED,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_CURRENCY_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  FIELD_NAME_EMPTY,
  FIELD_NAME_TOO_LONG,
} from './messages';

// R-W12 and M342-01 b: every field-error row of G1 Stories 2 and 4, the pairing rules, the
// currency re-check, and the conversion at submit.

const valid: CreateValues = { name: 'Everyday', currency: 'EUR', balance: '', date: '' };

function create(overrides: Partial<CreateValues>): ReturnType<typeof validateCreate> {
  return validateCreate({ ...valid, ...overrides });
}

describe('name rules', () => {
  it('refuses an empty name and a name of only spaces', () => {
    expect(validateName('')).toBe(FIELD_NAME_EMPTY);
    expect(validateName('    ')).toBe(FIELD_NAME_EMPTY);
    expect(validateName('  \t')).toBe(FIELD_NAME_EMPTY);
  });

  it('counts 80 code points as fine and 81 as too long, after trimming', () => {
    expect(validateName('a'.repeat(80))).toBeNull();
    expect(validateName('a'.repeat(81))).toBe(FIELD_NAME_TOO_LONG);
    expect(validateName(`  ${'a'.repeat(80)}  `)).toBeNull();
  });

  it('counts an astral character once', () => {
    expect(validateName('\u{1F600}'.repeat(80))).toBeNull();
    expect(validateName('\u{1F600}'.repeat(81))).toBe(FIELD_NAME_TOO_LONG);
  });

  it('accepts markup as an ordinary name', () => {
    expect(validateName('<b>Trip</b> & co')).toBeNull();
  });

  it('sends the rename text exactly as typed', () => {
    expect(validateRename('  Household ')).toEqual({ ok: true, name: '  Household ' });
    expect(validateRename('   ')).toEqual({ ok: false, error: FIELD_NAME_EMPTY });
    expect(validateRename('b'.repeat(81))).toEqual({ ok: false, error: FIELD_NAME_TOO_LONG });
  });
});

describe('validateCreate', () => {
  it('accepts a name and a currency with no opening balance', () => {
    expect(create({})).toEqual({
      ok: true,
      input: { name: 'Everyday', currency: 'EUR', opening: null },
    });
  });

  it('sends the name as typed and the trimmed date', () => {
    const result = create({ name: ' Everyday ', balance: '1250.00', date: ' 2026-12-01 ' });
    expect(result).toEqual({
      ok: true,
      input: { name: ' Everyday ', currency: 'EUR', opening: { minor: 125000n, date: '2026-12-01' } },
    });
  });

  it.each<[string, string, string, bigint]>([
    ['EUR', '1250.00', '2026-12-01', 125000n],
    ['EUR', '0.07', '2026-12-01', 7n],
    ['EUR', '1250', '2026-12-01', 125000n],
    ['EUR', '-45.50', '2026-12-01', -4550n],
    ['JPY', '5000', '2026-12-01', 5000n],
    ['KWD', '1500.000', '2026-12-01', 1500000n],
    ['CLF', '1.2345', '2026-12-01', 12345n],
    ['EUR', '90071992547409.91', '2026-12-01', 9007199254740991n],
  ])('%s %s becomes %s minor units', (currency, balance, date, minor) => {
    expect(create({ currency, balance, date })).toEqual({
      ok: true,
      input: { name: 'Everyday', currency, opening: { minor, date } },
    });
  });

  it('M342-01 b: converts again at submit with the current currency, never a cached result', () => {
    const typed = '5000.50';
    expect(create({ currency: 'EUR', balance: typed, date: '2026-12-01' })).toMatchObject({
      ok: true,
      input: { opening: { minor: 500050n } },
    });
    // Switched to JPY: refused, nothing is sent.
    const jpy = create({ currency: 'JPY', balance: typed, date: '2026-12-01' });
    expect(jpy.ok).toBe(false);
    // Back to EUR: the same text gives 500050 again.
    expect(create({ currency: 'EUR', balance: typed, date: '2026-12-01' })).toMatchObject({
      ok: true,
      input: { opening: { minor: 500050n } },
    });
    // KWD with 1.5 gives 1500.
    expect(create({ currency: 'KWD', balance: '1.5', date: '2026-12-01' })).toMatchObject({
      ok: true,
      input: { currency: 'KWD', opening: { minor: 1500n } },
    });
  });

  it.each<[string, Partial<CreateValues>, string, string]>([
    ['an empty name', { name: '' }, 'name', FIELD_NAME_EMPTY],
    ['a name of only spaces', { name: '   ' }, 'name', FIELD_NAME_EMPTY],
    ['a name of 81 characters', { name: 'a'.repeat(81) }, 'name', FIELD_NAME_TOO_LONG],
    ['no currency', { currency: '' }, 'currency', FIELD_CURRENCY_EMPTY],
    ['a currency the table lacks', { currency: 'ABC' }, 'currency', FIELD_CURRENCY_EMPTY],
    ['an amount with no date', { balance: '10.00' }, 'date', FIELD_DATE_NEEDED],
    ['a date with no amount', { date: '2026-12-01' }, 'balance', FIELD_AMOUNT_NEEDED],
    ['an amount that is not a number', { balance: 'abc', date: '2026-12-01' }, 'balance', FIELD_AMOUNT_NOT_A_NUMBER],
    ['a comma as decimal mark', { balance: '12,50', date: '2026-12-01' }, 'balance', FIELD_AMOUNT_NOT_A_NUMBER],
    ['too many decimals in EUR', { balance: '12.505', date: '2026-12-01' }, 'balance', 'EUR allows at most 2 decimal places.'],
    ['trailing zeros beyond the exponent', { balance: '12.500', date: '2026-12-01' }, 'balance', 'EUR allows at most 2 decimal places.'],
    ['decimals in JPY', { currency: 'JPY', balance: '5000.5', date: '2026-12-01' }, 'balance', 'JPY allows at most 0 decimal places.'],
    ['four decimals in KWD', { currency: 'KWD', balance: '1.0005', date: '2026-12-01' }, 'balance', 'KWD allows at most 3 decimal places.'],
    ['an amount beyond the range', { balance: '90071992547409.92', date: '2026-12-01' }, 'balance', FIELD_AMOUNT_TOO_LARGE],
    ['a date in the wrong format', { balance: '10.00', date: '01/12/2026' }, 'date', FIELD_DATE_FORMAT],
    ['a date that does not exist', { balance: '10.00', date: '2026-02-30' }, 'date', FIELD_DATE_FORMAT],
    ['a year zero', { balance: '10.00', date: '0000-01-01' }, 'date', FIELD_DATE_FORMAT],
    ['a date alone in the wrong format', { date: 'tomorrow' }, 'date', FIELD_DATE_FORMAT],
  ])('refuses %s', (_name, overrides, field, message) => {
    const result = create(overrides);
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.errors[field as keyof typeof result.errors]).toBe(message);
    }
  });

  it('puts focus on the first invalid field in form order', () => {
    const everything = create({ name: '', currency: '', balance: 'x', date: 'y' });
    expect(everything.ok).toBe(false);
    if (!everything.ok) {
      expect(everything.first).toBe('name');
      // The amount is checked against a currency, so with none chosen it waits for the currency.
      expect(Object.keys(everything.errors).sort()).toEqual(['currency', 'date', 'name']);
    }
    const second = create({ currency: '', balance: '1.00', date: '2026-12-01' });
    if (!second.ok) {
      expect(second.first).toBe('currency');
    }
    const third = create({ balance: 'x', date: '2026-12-01' });
    if (!third.ok) {
      expect(third.first).toBe('balance');
    }
    expect(FIELD_ORDER).toEqual(['name', 'currency', 'balance', 'date']);
  });

  it('reports both pairing errors independently of each other', () => {
    const balanceOnly = create({ balance: '10.00' });
    expect(balanceOnly.ok).toBe(false);
    if (!balanceOnly.ok) {
      expect(Object.keys(balanceOnly.errors)).toEqual(['date']);
    }
    const dateOnly = create({ date: '2026-12-01' });
    if (!dateOnly.ok) {
      expect(Object.keys(dateOnly.errors)).toEqual(['balance']);
    }
  });
});

describe('the currency re-check (G1 Story 2a)', () => {
  it('reports too many decimals when 5000.50 meets JPY, and nothing when it meets EUR', () => {
    expect(validateBalance('5000.50', 'EUR')).toBeNull();
    expect(validateBalance('5000.50', 'JPY')).toBe('JPY allows at most 0 decimal places.');
    expect(validateBalance('5000.50', 'KWD')).toBeNull();
  });

  it('has no error for an empty amount or for no currency yet', () => {
    expect(validateBalance('', 'EUR')).toBeNull();
    expect(validateBalance('   ', 'JPY')).toBeNull();
    expect(validateBalance('abc', '')).toBeNull();
  });
});

describe('validateCorrection (R-W20)', () => {
  it.each<[string, string, string, bigint]>([
    ['EUR', '980.00', '2026-11-15', 98000n],
    ['EUR', '0.07', '2026-12-01', 7n],
    ['EUR', '-45.50', '2026-12-01', -4550n],
    ['JPY', '5000', '2026-12-01', 5000n],
    ['KWD', '1500.000', '2026-12-01', 1500000n],
    ['CLF', '1.2345', '2026-12-01', 12345n],
    ['EUR', '90071992547409.91', '2026-12-01', 9007199254740991n],
  ])('%s %s becomes %s minor units in the account currency', (currency, balance, date, minor) => {
    expect(validateCorrection({ balance, date }, currency)).toEqual({
      ok: true,
      opening: { minor, currency, date },
    });
  });

  it('trims the typed text and converts it with the exponent of the account currency', () => {
    expect(validateCorrection({ balance: ' 5000.50 ', date: ' 2026-12-01 ' }, 'EUR')).toEqual({
      ok: true,
      opening: { minor: 500050n, currency: 'EUR', date: '2026-12-01' },
    });
    expect(validateCorrection({ balance: '5000.50', date: '2026-12-01' }, 'JPY').ok).toBe(false);
  });

  it('treats both fields empty as a clear', () => {
    expect(validateCorrection({ balance: '', date: '' }, 'EUR')).toEqual({ ok: true, opening: null });
    expect(validateCorrection({ balance: '  ', date: '   ' }, 'JPY')).toEqual({ ok: true, opening: null });
  });

  it.each<[string, CorrectValues, string, string, string]>([
    ['an amount with no date', { balance: '10.00', date: '' }, 'EUR', 'date', FIELD_DATE_NEEDED],
    ['a date with no amount', { balance: '', date: '2026-12-01' }, 'EUR', 'balance', FIELD_AMOUNT_NEEDED],
    ['an amount that is not a number', { balance: 'abc', date: '2026-12-01' }, 'EUR', 'balance', FIELD_AMOUNT_NOT_A_NUMBER],
    ['a comma as decimal mark', { balance: '12,50', date: '2026-12-01' }, 'EUR', 'balance', FIELD_AMOUNT_NOT_A_NUMBER],
    ['too many decimals in EUR', { balance: '12.505', date: '2026-12-01' }, 'EUR', 'balance', 'EUR allows at most 2 decimal places.'],
    ['decimals in JPY', { balance: '5000.5', date: '2026-12-01' }, 'JPY', 'balance', 'JPY allows at most 0 decimal places.'],
    ['four decimals in KWD', { balance: '1.0005', date: '2026-12-01' }, 'KWD', 'balance', 'KWD allows at most 3 decimal places.'],
    ['an amount beyond the range', { balance: '90071992547409.92', date: '2026-12-01' }, 'EUR', 'balance', FIELD_AMOUNT_TOO_LARGE],
    ['a date in the wrong format', { balance: '10.00', date: '01/12/2026' }, 'EUR', 'date', FIELD_DATE_FORMAT],
    ['a date that does not exist', { balance: '10.00', date: '2026-02-30' }, 'EUR', 'date', FIELD_DATE_FORMAT],
    ['a date alone in the wrong format', { balance: '', date: 'tomorrow' }, 'EUR', 'date', FIELD_DATE_FORMAT],
  ])('refuses %s', (_name, values, currency, field, message) => {
    const result = validateCorrection(values, currency);
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.errors[field as keyof typeof result.errors]).toBe(message);
    }
  });

  it('puts focus on the balance before the date', () => {
    const both = validateCorrection({ balance: 'x', date: 'y' }, 'EUR');
    expect(both.ok).toBe(false);
    if (!both.ok) {
      expect(both.first).toBe('balance');
      expect(Object.keys(both.errors).sort()).toEqual(['balance', 'date']);
    }
  });

  it('knows no date limit: a far future date is as valid as any other', () => {
    expect(validateCorrection({ balance: '1.00', date: '9999-12-31' }, 'EUR')).toEqual({
      ok: true,
      opening: { minor: 100n, currency: 'EUR', date: '9999-12-31' },
    });
  });
});
