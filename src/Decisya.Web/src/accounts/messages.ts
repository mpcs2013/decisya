// Every fixed text of the accounts screen (G2 D5, D6). English, the interface language. The only
// server value ever shown is the limit number of a limit refusal, passed in as an argument.

export const HEADING_LIST = 'Your accounts';
export const HEADING_CREATE = 'Add an account';
export const LOADING = 'Loading your accounts.';
export const EMPTY_LIST = 'There is no account yet.';
export const LIMIT_REACHED_SENTENCE = 'You have reached the account limit of your plan.';
export const MEMBER_STATEMENT = 'Only the owner of this space can add, change or delete accounts.';

export const LIST_FAILED = 'Your accounts could not be loaded. Reload the page to try again.';
export const SESSION_ENDED = 'Your session has ended. Sign in again to continue.';
export const SIGN_IN_LABEL = 'Sign in';
export const LIST_FORBIDDEN = 'Accounts are not available to you.';

export const CREATE_INVALID =
  'The account could not be created. Check the name, the currency and the opening balance, then try again.';
export const WRITE_FORBIDDEN =
  'Only the owner of this space can add, change or delete accounts. If you are the owner, reload the page and try again.';
export const CREATE_FAILED = 'The account could not be created. Please try again.';
export const CREATE_LIMIT_UNNAMED =
  'You have reached the account limit of your plan, so this account was not created.';

export const RENAME_INVALID = 'The name could not be saved. Check the name and try again.';
export const RENAME_NOT_FOUND = 'That account was not found. The list has been reloaded.';
export const RENAME_FAILED = 'The name could not be saved. Please try again.';

export const CORRECT_ACTION = 'Correct opening balance';
export const DELETE_ACTION = 'Delete';
export const SUBMIT_CORRECT = 'Save opening balance';
export const CANCEL_CORRECT = 'Cancel';
export const CONFIRM_DELETE = 'Delete account';
export const CANCEL_DELETE = 'Cancel';

export const CORRECT_INVALID =
  'The opening balance could not be saved. Check the amount and the date, then try again.';
export const CORRECT_UNCHANGED =
  'Nothing was changed: the opening balance and date are the same as before.';
export const CORRECT_HAS_TRANSACTIONS =
  'The opening balance cannot be changed because the account has transactions.';
export const CORRECT_FAILED = 'The opening balance could not be saved. Please try again.';
export const DELETE_HAS_TRANSACTIONS =
  'This account has transactions, so it cannot be deleted here.';
export const DELETE_FAILED = 'The account could not be deleted. Please try again.';
export const HAS_TRANSACTIONS_SENTENCE =
  'This account has transactions, so its opening balance cannot be corrected and it cannot be deleted here.';
export const DELETE_CONFIRM_BODY =
  'No transactions go with this account. Its opening balance and opening date are deleted with it. This cannot be undone.';
export const OPENING_DATE_TOO_FAR_UNNAMED = 'The opening date is too far in the future.';

export const FIELD_NAME_EMPTY = 'Enter a name for the account.';
export const FIELD_NAME_TOO_LONG = 'The name can have at most 80 characters.';
export const FIELD_CURRENCY_EMPTY = 'Choose a currency.';
export const FIELD_AMOUNT_NOT_A_NUMBER =
  'Enter the opening balance as a number, for example 1250.00.';
export const FIELD_AMOUNT_TOO_LARGE = 'The opening balance is too large.';
export const FIELD_DATE_NEEDED = 'Enter the opening date for the opening balance.';
export const FIELD_AMOUNT_NEEDED = 'Enter the opening balance for the opening date.';
export const FIELD_DATE_FORMAT = 'Enter the date as YYYY-MM-DD, for example 2026-12-01.';

export const LABEL_NAME = 'Name';
export const LABEL_CURRENCY = 'Currency';
export const LABEL_BALANCE = 'Opening balance';
export const LABEL_DATE = 'Opening date';
export const CURRENCY_PLACEHOLDER = 'Choose a currency';
export const HINT_CURRENCY =
  'Required. Pick the currency by its three-letter code, for example EUR.';
export const HINT_BALANCE =
  'Optional. If you enter one, also enter the opening date. Use digits and a full stop for decimals, for example 1250.00 or -45.50.';
export const HINT_DATE =
  'Required with an opening balance. Format YYYY-MM-DD, for example 2026-12-01.';
export const SUBMIT_CREATE = 'Add account';
export const SUBMIT_RENAME = 'Save';
export const CANCEL_RENAME = 'Cancel';
export const RENAME_ACTION = 'Rename';

/** "{used} of {limit} accounts used", or the use alone when there is no limit. */
export function usageText(used: number, limit: number | null): string {
  if (limit !== null) {
    return `${String(used)} of ${String(limit)} accounts used`;
  }
  return used === 1 ? '1 account used' : `${String(used)} accounts used`;
}

/** The limit text of a refusal; the number is the server's. */
export function limitRefusedText(limit: number | null): string {
  if (limit === null) {
    return CREATE_LIMIT_UNNAMED;
  }
  return `You can have at most ${String(limit)} accounts on your plan, so this account was not created.`;
}

/** The warning under an account whose opening date is ahead; the number is the server's. */
export function futureDateWarning(daysAhead: number): string {
  return daysAhead === 1
    ? 'The opening date is 1 day in the future.'
    : `The opening date is ${String(daysAhead)} days in the future.`;
}

/** The field error of a refused date; the number is the server's, or null when it was unusable. */
export function openingDateTooFarText(maxDaysAhead: number | null): string {
  if (maxDaysAhead === null) {
    return OPENING_DATE_TOO_FAR_UNNAMED;
  }
  return `The opening date can be at most ${String(maxDaysAhead)} days in the future.`;
}

/** The status text after a deletion, in two parts so the page can wrap the name in bdi. */
export const DELETED_BEFORE_NAME = 'The account ';
export const DELETED_AFTER_NAME = ' was deleted.';

/** The same text as one string. */
export function deletedText(name: string): string {
  return `${DELETED_BEFORE_NAME}${name}${DELETED_AFTER_NAME}`;
}

export function decimalsText(code: string, places: number): string {
  return `${code} allows at most ${String(places)} decimal places.`;
}
