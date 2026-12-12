import table from './currency-exponents.json';
import type { MinorUnitExponent } from './minor-units';

// The client copy of the server's currency table (G2 D4, D7). Two drift checks keep it in step
// with the server's ISO currency table in the shared kernel. Only this file imports the JSON.

const exponents: Readonly<Record<string, number>> = table.exponents;

function isExponent(value: number | undefined): value is MinorUnitExponent {
  return value === 0 || value === 2 || value === 3 || value === 4;
}

export const CURRENCY_CODES: readonly string[] = Object.keys(exponents).sort();

/** The minor-unit exponent of a code, or null for a code the table does not hold. */
export function exponentOf(code: string): MinorUnitExponent | null {
  if (!Object.hasOwn(exponents, code)) {
    return null;
  }
  const value = exponents[code];
  return isExponent(value) ? value : null;
}

let names: Intl.DisplayNames | null | undefined;

function displayNames(): Intl.DisplayNames | null {
  if (names === undefined) {
    try {
      names = new Intl.DisplayNames(['en'], { type: 'currency' });
    } catch {
      names = null;
    }
  }
  return names;
}

/** "EUR – Euro". A label only: values, requests and selectors use the code. */
export function currencyLabel(code: string): string {
  let name: string | undefined;
  try {
    name = displayNames()?.of(code);
  } catch {
    name = undefined;
  }
  return name === undefined || name === code ? code : `${code} – ${name}`;
}
