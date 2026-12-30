// Every fixed text of the space's transaction list (#477 G1). Texts the account page already has are
// taken from src/transactions/messages.ts. No text holds a status, a code, a detail or a trace id.

export const HEADING_FILTERS = 'Filters';
export const HEADING_RESULTS = 'Transaction list';

export const ALL_ACCOUNTS = 'All accounts';
export const LABEL_PAYEE_FILTER = 'Payee contains';
export const ALL_CATEGORIES = 'All categories';
export const ALL_SUBCATEGORIES = 'All sub-categories';
export const LABEL_FROM = 'From';
export const LABEL_TO = 'To';
export const APPLY_FILTERS = 'Apply filters';
export const CLEAR_FILTERS = 'Clear filters';

export const COLUMN_DATE = 'Date';
export const COLUMN_ACCOUNT = 'Account';
export const COLUMN_PAYEE = 'Payee';
export const COLUMN_CATEGORY = 'Category';
export const COLUMN_AMOUNT = 'Amount';

export const ACCOUNT_NOT_AVAILABLE = 'Account not available';
export const NO_TRANSACTIONS = 'There are no transactions yet.';
export const ACCOUNTS_LINK = 'Go to the Accounts page';
export const NO_MATCH = 'No transactions match these filters.';
export const FILTER_GONE = 'A chosen filter is no longer available.';
export const MORE_FAILED = 'The next lines could not be loaded. Try again.';

export const FIELD_PAYEE_FILTER_TOO_LONG = 'The payee filter can have at most 80 characters.';
export const FIELD_PAYEE_FILTER_INVALID =
  'This payee text cannot be used. Use at most 80 characters, without control characters.';
export const FIELD_DATE_INCOMPLETE = 'Enter a complete date, or leave it empty.';
export const FIELD_DATE_ORDER = 'The "To" date must not be before the "From" date.';

export function countText(count: number): string {
  return count === 1 ? '1 transaction' : `${String(count)} transactions`;
}
