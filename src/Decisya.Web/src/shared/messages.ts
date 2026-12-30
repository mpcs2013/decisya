// Fixed texts that more than one screen shows (G2 D6). English, the interface language.

export const SIGN_IN_LABEL = 'Sign in';
/** The first word of a star toggle's accessible name (#463); the entry's name follows it. */
export const FAVOURITE_LABEL = 'Favourite';
/** Between a sub-category's name and its category's in a toggle of the transaction forms. */
export const FAVOURITE_IN = ', in ';
export const SESSION_ENDED = 'Your session has ended. Sign in again to continue.';
/** The G1 text of a rate-limited answer on the transactions screen. */
export const TOO_MANY_REQUESTS = 'Too many requests. Wait a moment and try again.';

// The amount and date texts of the opening balance entry. They moved here from src/accounts/ in
// #394 (D10), so the account screen and the set-balance dialog say the same words from one source.
export const FIELD_AMOUNT_NOT_A_NUMBER =
  'Enter the opening balance as a number, for example 1250.00.';
export const FIELD_AMOUNT_TOO_LARGE = 'The opening balance is too large.';
export const FIELD_DATE_NEEDED = 'Enter the opening date for the opening balance.';
export const FIELD_AMOUNT_NEEDED = 'Enter the opening balance for the opening date.';
export const FIELD_DATE_FORMAT = 'Enter the date as YYYY-MM-DD, for example 2026-12-01.';

export function decimalsText(code: string, places: number): string {
  return `${code} allows at most ${String(places)} decimal places.`;
}
