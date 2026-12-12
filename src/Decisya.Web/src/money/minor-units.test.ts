import { describe, expect, it } from 'vitest';
import {
  formatMoney,
  fromWireAmount,
  MAX_WIRE_MINOR,
  MIN_WIRE_MINOR,
  minorToMajorText,
  parseMajorToMinor,
  toWireAmount,
  type MinorUnitExponent,
} from './minor-units';

// R-W3 and R-W4. No Math.random: a seeded 64-bit generator makes every run the same.

const MASK_64 = (1n << 64n) - 1n;

function seededBigints(seed: bigint): () => bigint {
  let state = seed;
  return () => {
    state = (state * 6364136223846793005n + 1442695040888963407n) & MASK_64;
    return state;
  };
}

/** A value across the whole wire range, with magnitudes from tiny to huge and both signs. */
function wireValues(count: number, seed: bigint): bigint[] {
  const next = seededBigints(seed);
  const values: bigint[] = [0n, 1n, -1n, MAX_WIRE_MINOR, MIN_WIRE_MINOR, MAX_WIRE_MINOR - 1n, MIN_WIRE_MINOR + 1n];
  const span = MAX_WIRE_MINOR - MIN_WIRE_MINOR + 1n;
  while (values.length < count) {
    const shift = next() % 54n;
    const wide = (next() % span) + MIN_WIRE_MINOR;
    const sign = next() % 2n === 0n ? 1n : -1n;
    const magnitude = (wide < 0n ? -wide : wide) >> shift;
    values.push(sign * magnitude);
  }
  return values;
}

const exponents: readonly MinorUnitExponent[] = [0, 2, 3, 4];

describe('R-W3: parse and format round trip', () => {
  it.each(exponents)('round-trips at least 1000 seeded cases for exponent %i', (exponent) => {
    const values = wireValues(1200, 42n + BigInt(exponent));
    expect(values.length).toBeGreaterThanOrEqual(1000);
    for (const minor of values) {
      const text = minorToMajorText(minor, exponent);
      const parsed = parseMajorToMinor(text, exponent);
      expect(parsed, `${text} (exponent ${String(exponent)})`).toEqual({ ok: true, minor });
    }
  });

  it('covers both signs and several magnitudes in the generated set', () => {
    const values = wireValues(1200, 7n);
    expect(values.some((value) => value < 0n)).toBe(true);
    expect(values.some((value) => value > 0n)).toBe(true);
    expect(values.some((value) => value > -1000n && value < 1000n)).toBe(true);
    expect(values.some((value) => value > 1_000_000_000_000n)).toBe(true);
    expect(values).toContain(MAX_WIRE_MINOR);
    expect(values).toContain(MIN_WIRE_MINOR);
  });
});

describe('R-W3: the typed amount becomes exact minor units (G1 Stories 2 and 2a)', () => {
  it.each<[string, MinorUnitExponent, string, bigint]>([
    ['EUR', 2, '1250.00', 125000n],
    ['EUR', 2, '0.07', 7n],
    ['EUR', 2, '1250', 125000n],
    ['EUR', 2, '-45.50', -4550n],
    ['JPY', 0, '5000', 5000n],
    ['KWD', 3, '1500.000', 1500000n],
    ['CLF', 4, '1.2345', 12345n],
    ['EUR', 2, '  12.5 ', 1250n],
    ['EUR', 2, '-0', 0n],
    ['EUR', 2, '-0.00', 0n],
    ['EUR', 2, '0007.5', 750n],
    ['EUR', 2, '90071992547409.91', 9007199254740991n],
    ['EUR', 2, '-90071992547409.91', -9007199254740991n],
    ['JPY', 0, '9007199254740991', 9007199254740991n],
  ])('%s %s "%s" gives %s', (_code, exponent, typed, minor) => {
    expect(parseMajorToMinor(typed, exponent)).toEqual({ ok: true, minor });
  });

  it.each<[string, MinorUnitExponent, string, string]>([
    ['EUR', 2, '12.505', 'too-many-decimals'],
    ['EUR', 2, '0.001', 'too-many-decimals'],
    ['EUR', 2, '12.500', 'too-many-decimals'],
    ['JPY', 0, '5000.5', 'too-many-decimals'],
    ['JPY', 0, '5000.0', 'too-many-decimals'],
    ['KWD', 3, '1.0005', 'too-many-decimals'],
    ['EUR', 2, '1,250.00', 'not-a-number'],
    ['EUR', 2, '1250,00', 'not-a-number'],
    ['EUR', 2, '1e3', 'not-a-number'],
    ['EUR', 2, '+5', 'not-a-number'],
    ['EUR', 2, '.5', 'not-a-number'],
    ['EUR', 2, '5.', 'not-a-number'],
    ['EUR', 2, '-', 'not-a-number'],
    ['EUR', 2, 'abc', 'not-a-number'],
    ['EUR', 2, '1 250', 'not-a-number'],
    ['EUR', 2, '١٢', 'not-a-number'],
    ['EUR', 2, '１２', 'not-a-number'],
    ['EUR', 2, '', 'empty'],
    ['EUR', 2, '   ', 'empty'],
    ['JPY', 0, '9007199254740992', 'out-of-range'],
    ['JPY', 0, '-9007199254740992', 'out-of-range'],
    ['EUR', 2, '90071992547409.92', 'out-of-range'],
    ['EUR', 2, '99999999999999999999999.99', 'out-of-range'],
  ])('%s %s "%s" is refused as %s', (_code, exponent, typed, reason) => {
    expect(parseMajorToMinor(typed, exponent)).toEqual({ ok: false, reason });
  });
});

describe('R-W4: formatting and the wire', () => {
  it.each<[bigint, MinorUnitExponent, string, string]>([
    [125000n, 2, 'EUR', '1,250.00 EUR'],
    [5000n, 0, 'JPY', '5,000 JPY'],
    [1500000n, 3, 'KWD', '1,500.000 KWD'],
    [12345n, 4, 'CLF', '1.2345 CLF'],
    [-4550n, 2, 'EUR', '-45.50 EUR'],
    [7n, 2, 'EUR', '0.07 EUR'],
    [0n, 2, 'CHF', '0.00 CHF'],
    [0n, 0, 'JPY', '0 JPY'],
    [-5n, 2, 'EUR', '-0.05 EUR'],
    [123456789n, 2, 'USD', '1,234,567.89 USD'],
    [-1000n, 0, 'JPY', '-1,000 JPY'],
    [9007199254740991n, 2, 'EUR', '90,071,992,547,409.91 EUR'],
  ])('formats %s (exponent %i, %s) as "%s"', (minor, exponent, code, shown) => {
    expect(formatMoney(minor, exponent, code)).toBe(shown);
  });

  it('writes the typed form without grouping', () => {
    expect(minorToMajorText(125000n, 2)).toBe('1250.00');
    expect(minorToMajorText(-4550n, 2)).toBe('-45.50');
    expect(minorToMajorText(5000n, 0)).toBe('5000');
    expect(minorToMajorText(5n, 4)).toBe('0.0005');
  });

  it('accepts a wire amount only as a safe-integer number', () => {
    expect(fromWireAmount(125000)).toBe(125000n);
    expect(fromWireAmount(-4550)).toBe(-4550n);
    expect(fromWireAmount(0)).toBe(0n);
    expect(fromWireAmount(12.5)).toBeNull();
    expect(fromWireAmount('125000')).toBeNull();
    expect(fromWireAmount(null)).toBeNull();
    expect(fromWireAmount(undefined)).toBeNull();
    expect(fromWireAmount(2 ** 53)).toBeNull();
    expect(fromWireAmount(-(2 ** 53))).toBeNull();
    expect(fromWireAmount(Number.NaN)).toBeNull();
    expect(fromWireAmount(Number.POSITIVE_INFINITY)).toBeNull();
    expect(fromWireAmount(125000n)).toBeNull();
  });

  it('converts to the wire only inside the range, and writes an integer', () => {
    expect(toWireAmount(125000n)).toBe(125000);
    expect(toWireAmount(MAX_WIRE_MINOR)).toBe(Number.MAX_SAFE_INTEGER);
    expect(toWireAmount(MIN_WIRE_MINOR)).toBe(Number.MIN_SAFE_INTEGER);
    expect(() => toWireAmount(MAX_WIRE_MINOR + 1n)).toThrow(RangeError);
    expect(() => toWireAmount(MIN_WIRE_MINOR - 1n)).toThrow(RangeError);
    expect(JSON.stringify({ amountMinor: toWireAmount(125000n) })).toBe('{"amountMinor":125000}');
  });
});
