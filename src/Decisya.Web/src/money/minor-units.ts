// The one place that converts amounts in the SPA (G2 D4, ADR-0027). Amounts are bigint minor
// units; typed text and formatted text are handled as strings, digit by digit. No decimal
// arithmetic on a floating-point value happens here: the lint block R-W1 and a source scan
// (money-rules.test.ts) keep it that way. Pure module: no React, no API, no session.

export type MinorUnitExponent = 0 | 2 | 3 | 4;

/** ADR-0027 point 2: the wire range, equal to MoneyDto.MaxAmountMinor. */
export const MAX_WIRE_MINOR = 9_007_199_254_740_991n;
export const MIN_WIRE_MINOR = -9_007_199_254_740_991n;

export type AmountParse =
  | { readonly ok: true; readonly minor: bigint }
  | {
      readonly ok: false;
      readonly reason: 'empty' | 'not-a-number' | 'too-many-decimals' | 'out-of-range';
    };

const ASCII_EDGE_WHITESPACE = /^[ \t\n\r\f\v]+|[ \t\n\r\f\v]+$/g;
// No plus sign, no grouping, no comma, no exponent form, no bare dot, ASCII digits only.
const AMOUNT_TEXT = /^-?[0-9]+(\.[0-9]+)?$/;

export function parseMajorToMinor(text: string, exponent: MinorUnitExponent): AmountParse {
  const trimmed = text.replace(ASCII_EDGE_WHITESPACE, '');
  if (trimmed === '') {
    return { ok: false, reason: 'empty' };
  }
  if (!AMOUNT_TEXT.test(trimmed)) {
    return { ok: false, reason: 'not-a-number' };
  }
  const negative = trimmed.startsWith('-');
  const unsigned = negative ? trimmed.slice(1) : trimmed;
  const dot = unsigned.indexOf('.');
  const integerPart = dot === -1 ? unsigned : unsigned.slice(0, dot);
  const fraction = dot === -1 ? '' : unsigned.slice(dot + 1);
  // Trailing zeros count: "12.500" in a two-place currency is refused, never trimmed.
  if (fraction.length > exponent) {
    return { ok: false, reason: 'too-many-decimals' };
  }
  const magnitude = BigInt(integerPart + fraction.padEnd(exponent, '0'));
  const minor = negative ? -magnitude : magnitude;
  if (minor < MIN_WIRE_MINOR || minor > MAX_WIRE_MINOR) {
    return { ok: false, reason: 'out-of-range' };
  }
  return { ok: true, minor };
}

function split(minor: bigint, exponent: MinorUnitExponent): { sign: string; whole: string; fraction: string } {
  const negative = minor < 0n;
  const digits = String(negative ? -minor : minor);
  const sign = negative ? '-' : '';
  if (exponent === 0) {
    return { sign, whole: digits, fraction: '' };
  }
  const padded = digits.padStart(exponent + 1, '0');
  const cut = padded.length - exponent;
  return { sign, whole: padded.slice(0, cut), fraction: padded.slice(cut) };
}

/** "1250.00", "-45.50", "5000": the typed form, no grouping. */
export function minorToMajorText(minor: bigint, exponent: MinorUnitExponent): string {
  const { sign, whole, fraction } = split(minor, exponent);
  return fraction === '' ? sign + whole : `${sign}${whole}.${fraction}`;
}

function groupThrees(digits: string): string {
  let rest = digits;
  let grouped = '';
  while (rest.length > 3) {
    grouped = `,${rest.slice(-3)}${grouped}`;
    rest = rest.slice(0, -3);
  }
  return rest + grouped;
}

/** "1,250.00 EUR": English, deterministic in every browser, built from the decimal string. */
export function formatMoney(minor: bigint, exponent: MinorUnitExponent, code: string): string {
  const { sign, whole, fraction } = split(minor, exponent);
  const number = fraction === '' ? groupThrees(whole) : `${groupThrees(whole)}.${fraction}`;
  return `${sign}${number} ${code}`;
}

/** The only bigint to number conversion in the SPA; throws RangeError outside the wire range. */
export function toWireAmount(minor: bigint): number {
  if (minor < MIN_WIRE_MINOR || minor > MAX_WIRE_MINOR) {
    throw new RangeError('The amount is outside the range the API accepts.');
  }
  // eslint-disable-next-line no-restricted-syntax -- exact: the range check above keeps the value a safe integer
  return Number(minor);
}

/** A wire amountMinor: a number that is a safe integer, else null. */
export function fromWireAmount(value: unknown): bigint | null {
  return typeof value === 'number' && Number.isSafeInteger(value) ? BigInt(value) : null;
}
