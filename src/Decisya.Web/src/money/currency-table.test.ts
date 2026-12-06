import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import table from './currency-exponents.json';
import { CURRENCY_CODES, currencyLabel, exponentOf } from './currencies';

// R-W5 (spa lane): the client table equals the server's IsoCurrencies, both directions. The
// dotnet lane has its own check (SpaCurrencyTableTests); a change on either side fails a test.

const isoFile = fileURLToPath(new URL('../../../Decisya.SharedKernel/Money/IsoCurrencies.cs', import.meta.url));
const source = readFileSync(isoFile, 'utf8');

function codesOf(arrayName: string): string[] {
  const match = new RegExp(`${arrayName}\\s*=\\s*\\[([^\\]]*)\\]`).exec(source);
  expect(match, `the array ${arrayName} is found in IsoCurrencies.cs`).not.toBeNull();
  const codes = [...(match?.[1] ?? '').matchAll(/"([A-Z]{3})"/g)].map((m) => m[1] ?? '');
  expect(codes.length, `${arrayName} is not empty`).toBeGreaterThan(0);
  return codes;
}

const server: Record<string, number> = {};
for (const [name, exponent] of [
  ['ZeroDecimalCodes', 0],
  ['TwoDecimalCodes', 2],
  ['ThreeDecimalCodes', 3],
  ['FourDecimalCodes', 4],
] as const) {
  for (const code of codesOf(name)) {
    expect(server[code], `${code} appears in one array only`).toBeUndefined();
    server[code] = exponent;
  }
}

describe('the client currency table', () => {
  it('is schema version 1', () => {
    expect(table.version).toBe(1);
    expect(Object.keys(table).sort()).toEqual(['exponents', 'version']);
  });

  it('is not vacuous', () => {
    expect(Object.keys(server).length).toBeGreaterThan(150);
    expect(server.EUR).toBe(2);
    expect(server.JPY).toBe(0);
    expect(server.KWD).toBe(3);
    expect(server.CLF).toBe(4);
  });

  it('equals the server table, codes and exponents, in both directions', () => {
    expect(table.exponents).toEqual(server);
    expect(Object.keys(table.exponents).sort()).toEqual(Object.keys(server).sort());
  });

  it('holds only three-letter upper-case codes and the four exponents', () => {
    for (const [code, exponent] of Object.entries(table.exponents)) {
      expect(code).toMatch(/^[A-Z]{3}$/);
      expect([0, 2, 3, 4]).toContain(exponent);
    }
  });
});

describe('currencies.ts', () => {
  it('lists the codes sorted and answers the exponent of each', () => {
    expect(CURRENCY_CODES).toEqual([...CURRENCY_CODES].sort());
    expect(CURRENCY_CODES.length).toBe(Object.keys(server).length);
    for (const code of CURRENCY_CODES) {
      expect(exponentOf(code), code).toBe(server[code]);
    }
  });

  it('answers null for a code it does not hold, never a guess', () => {
    for (const code of ['', 'eur', 'XXX', 'XTS', 'ABC', 'toString', '__proto__', 'constructor']) {
      expect(exponentOf(code), code).toBeNull();
    }
  });

  it('labels a currency with its code, and falls back to the code', () => {
    expect(currencyLabel('EUR').startsWith('EUR')).toBe(true);
    expect(currencyLabel('ZZZ')).toBe('ZZZ');
  });
});
