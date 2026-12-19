// The typed opening-balance entry, shared by the account screen and the set-balance dialog (#394
// D10; moved unchanged from src/accounts/form-model.ts so that src/transactions/ need not import
// src/accounts/, R-W24). The amount is signed; amounts go through ../money only.

import { exponentOf } from '../money/currencies';
import { parseMajorToMinor } from '../money/minor-units';
import { decimalsText, FIELD_AMOUNT_NOT_A_NUMBER, FIELD_AMOUNT_TOO_LARGE } from './messages';

/** The error of the typed opening balance in this currency, or null. Empty text is no error. */
export function validateBalance(text: string, currency: string): string | null {
  if (text.trim() === '') {
    return null;
  }
  const exponent = exponentOf(currency);
  if (exponent === null) {
    // No currency chosen yet: the currency field carries the error.
    return null;
  }
  const parsed = parseMajorToMinor(text, exponent);
  if (parsed.ok) {
    return null;
  }
  switch (parsed.reason) {
    case 'too-many-decimals':
      return decimalsText(currency, exponent);
    case 'out-of-range':
      return FIELD_AMOUNT_TOO_LARGE;
    default:
      return FIELD_AMOUNT_NOT_A_NUMBER;
  }
}
