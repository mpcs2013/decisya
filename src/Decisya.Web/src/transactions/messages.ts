// Every fixed text of the transactions screen (#417 D7). English, the interface language. The only
// server values ever shown are the account name, the transaction's own date, payee, note and amount,
// and the server's numbers of remaining time and extensions left, all passed in as arguments. A
// text never holds a status, a code, a title, a detail or a trace id (R-W32). When the undo
// window ends, the texts say that the transaction is deleted and promise nothing more.

import type { UndoLabel } from './undo-model';

/**
 * A text in parts. A member's own text (payee, account name) is its own part so that the screen
 * wraps it in bdi; plainText joins the parts for tests and for any sink that cannot hold elements.
 */
export type MessagePart = string | { readonly member: string };
export type Message = readonly MessagePart[];

export function plainText(message: Message): string {
  return message.map((part) => (typeof part === 'string' ? part : part.member)).join('');
}

// Headings and labels
export const HEADING_BALANCE = 'Current balance: ';
export const HEADING_ADD = 'Add a transaction';
export const HEADING_LIST = 'Transactions';
export const HEADING_PENDING = 'Pending deletions';
export const HEADING_EDIT = 'Edit transaction';
export const HEADING_EDIT_ADJUSTMENT = 'Edit balance adjustment';
export const BACK_TO_ACCOUNTS = 'Back to accounts';
export const LOADING = 'Loading your transactions.';
export const EMPTY_LIST = 'There is no transaction yet.';
export const END_OF_LIST = 'The end of the list is reached.';
export const BALANCE_AFTER = 'Balance after: ';

export const NOT_FOUND_HEADING = 'Account not found';
export const NOT_FOUND_TEXT = 'This account does not exist or is not available to you.';

export const LEGEND_DIRECTION = 'Income or spending';
export const LABEL_INCOME = 'Income';
export const LABEL_SPENDING = 'Spending';
export const LABEL_DATE = 'Date';
export const HINT_DATE = 'Format YYYY-MM-DD';
export const LABEL_PAYEE = 'Payee';
export const LABEL_NOTE = 'Note (optional)';
export const LABEL_ACCOUNT = 'Account';
export const LABEL_PAGE_SIZE = 'Lines per page';

export function labelAmount(code: string): string {
  return `Amount in ${code}`;
}

// Actions
export const SUBMIT_ADD = 'Add transaction';
export const SUBMIT_SAVE = 'Save';
export const CANCEL_ACTION = 'Cancel';
export const EDIT_ACTION = 'Edit';
export const DELETE_ACTION = 'Delete';
export const CONFIRM_DELETE = 'Delete transaction';
export const SHOW_MORE = 'Show more';
export const UNDO_ACTION = 'Undo';
export const ADD_TIME_ACTION = 'Add time';
export const RELOAD_LATEST = 'Reload the latest version';

// History (Q3)
export const HISTORY_TAG = 'History';
export const HISTORY_EXPLANATION =
  'This entry is dated before the opening date of the account. It does not change the current balance.';

// Delete dialog (Q6)
export const DELETE_TITLE = 'Delete this transaction?';
export const DELETE_DESCRIPTION_TAIL =
  '. The balance changes at once. You can undo the deletion for 60 seconds, and only while this page stays open.';

// Refusals and failures (D7)
export const LOAD_FAILED = 'The transactions could not be loaded. Reload the page to try again.';
export const LOAD_FORBIDDEN = 'Transactions are not available to you.';
export const WRITE_FORBIDDEN = 'This change could not be made. Reload the page and try again.';
export const WRITE_FAILED = 'Something went wrong. Try again.';
export const INVALID = 'Check the fields and try again.';
export const CURRENCY_MISMATCH = 'This account uses a different currency. Reload the page and try again.';
export const BALANCE_OUT_OF_RANGE = 'This would take the balance beyond the largest amount that can be kept.';
export const CHANGED = 'Someone changed this transaction while you were editing it. Nothing was saved.';
export const UNCHANGED = 'Nothing was changed.';
export const GONE = 'This transaction or account no longer exists.';
export const NOT_CONFIRMED = 'The deletion was not confirmed. Try again.';
export const DELETE_CHANGED = 'Someone changed this transaction. The list has been reloaded.';
export const TOO_LATE = 'It is too late to undo. The transaction stays deleted.';
export const DELETION_GONE = 'This deletion can no longer be undone here.';
export const LIMIT_SENTENCE = 'You cannot add more time. The undo ends when the countdown reaches 0:00.';

// Field errors (D8)
export const FIELD_DIRECTION_MISSING = 'Choose Income or Spending.';
export const FIELD_AMOUNT_SIGNED = 'Enter the amount without a sign, and choose Income or Spending.';
export const FIELD_AMOUNT_EMPTY = 'Enter an amount.';
export const FIELD_AMOUNT_NOT_A_NUMBER = 'Enter the amount as a number, for example 45.50.';
export const FIELD_AMOUNT_TOO_LARGE = 'The amount is too large.';
export const FIELD_AMOUNT_ZERO = 'Enter an amount greater than 0.';
export const FIELD_DATE_EMPTY = 'Enter the date.';
export const FIELD_DATE_FORMAT = 'Enter the date as YYYY-MM-DD, for example 2026-12-01.';
export const FIELD_PAYEE_EMPTY = 'Enter the payee.';
export const FIELD_PAYEE_TOO_LONG = 'The payee can have at most 80 characters.';
export const FIELD_NOTE_TOO_LONG = 'The note can have at most 500 characters.';

export function decimalsText(code: string, places: number): string {
  return `${code} allows at most ${String(places)} decimal places.`;
}

// Categories (#461 G1). The category and sub-category names themselves are member text, not here.
export const LABEL_CATEGORY = 'Category';
export const LABEL_SUBCATEGORY = 'Sub-category';
export const UNCATEGORISED = 'Uncategorised';
export const NO_SUBCATEGORY = 'None';
/** After a favourite's name in the two controls (#463), outside the name's bidi isolate. */
export const FAVOURITE_OPTION_SUFFIX = ' (favourite)';
export const FAVOURITE_GONE = 'That category or sub-category no longer exists.';
export const CATEGORY_NOT_AVAILABLE = 'Category not available';
export const CATEGORIES_UNAVAILABLE = 'Categories could not be loaded.';
export const CREATE_CATEGORY_LINK = 'Create a category on the Categories page';
export const CATEGORY_STALE =
  'That category or sub-category is no longer available, so nothing was saved. Check the category and save again.';

// The page status region
export const LIST_RELOADED = 'The list changed and was reloaded from the start.';
export const MOVED_BEFORE = 'Moved to ';
export const MOVED_AFTER = '.';

/**
 * The words that stand in the payee's place for a balance adjustment (#394 A16, NFR-394-e): one
 * fixed text node, defined here once. A null payee is the adjustment's (the kind is the marker).
 */
export const BALANCE_ADJUSTMENT_LABEL = 'Balance adjustment';

/** The subject of a message in parts: the payee as a member part, or the fixed label of an adjustment. */
function subjectPart(payee: string | null): MessagePart {
  return payee === null ? BALANCE_ADJUSTMENT_LABEL : { member: payee };
}

export function addedMessage(payee: string | null, date: string, amount: string): Message {
  return ['Transaction added: ', subjectPart(payee), `, ${date}, ${amount}.`];
}

export function moreShown(count: number): string {
  return count === 1 ? '1 more line shown.' : `${String(count)} more lines shown.`;
}

// The move sentence of the edit dialog: the typed text is never converted.
export function moveSentence(destination: string, typed: string, source: string): string {
  const head = `This account uses ${destination}. The amount is not converted`;
  return typed === '' ? `${head}.` : `${head}: ${typed} ${source} becomes ${typed} ${destination}.`;
}

// The set-balance dialog (#394 D10). The only server values ever shown are the account name, the
// balances and amounts as stored, and the server's number of days in the date refusal.
export const SET_BALANCE_ACTION = 'Set balance';
export const SET_BALANCE_HIDDEN_BEFORE = ' of ';
export const SET_BALANCE_TITLE_BEFORE = 'Set the balance of ';
export const SUBMIT_SET_BALANCE = 'Set balance';
export const LEGEND_METHOD = 'How to set the balance';
export const METHOD_ADJUSTMENT_LABEL = 'Add an adjustment transaction';
export const METHOD_OPENING_LABEL = 'Change the opening balance';
export const METHOD_ADJUSTMENT_EFFECT =
  'Adds one transaction for the difference. The list keeps its history. The date is set for you.';
export const LABEL_OPENING_DATE = 'Opening date';
export const UNDO_PENDING_NOTE = 'Undoing a pending deletion on this page will change the balance again.';

export function labelNewBalance(code: string): string {
  return `New balance in ${code}`;
}

/** The effect of the opening-balance method; the date sentence depends on whether the account has one. */
export function methodOpeningEffect(hasOpeningDate: boolean): string {
  return hasOpeningDate
    ? "Changes the account's starting balance, not a transaction. The list stays empty and the opening date stays the same."
    : "Changes the account's starting balance, not a transaction. The list stays empty. The account has no opening date yet, so enter one below.";
}

export const OPENING_HAS_TRANSACTIONS_REASON =
  'This account has transactions, so its opening balance cannot be changed here. Add an adjustment transaction instead.';
export const OPENING_OWNER_ONLY_REASON = 'Only the owner can change an opening balance.';
export const OPENING_HAS_TRANSACTIONS_REFUSED =
  'This account has transactions, so its opening balance cannot be changed here. If you deleted a transaction a moment ago, this can pass when its undo window has ended. Nothing was changed.';

export const FIELD_METHOD_MISSING = 'Choose how to set the balance.';
export const FIELD_BALANCE_EMPTY = 'Enter the new balance.';
export const SAME_BALANCE = 'The new balance is the same as the current balance. Nothing was changed.';
export const BALANCE_CHANGED = 'The balance changed while this dialog was open. Check the current balance and try again.';
export const ACCOUNT_GONE = 'This account no longer exists.';
export const KIND_CHANGED = 'This transaction changed. The list has been reloaded.';

/** The G1 text, with the way out only when the owner's other method is on offer. */
export function adjustmentTooLarge(openingAvailable: boolean): string {
  const head = 'The difference is too large for one adjustment.';
  return openingAvailable ? `${head} You can choose "${METHOD_OPENING_LABEL}" instead.` : head;
}

/** The preview sentence: display only; the server's answer is final. */
export function previewMessage(direction: 'income' | 'spending', amount: string, balance: string): string {
  const article = direction === 'income' ? 'An income' : 'A spending';
  return `${article} of ${amount} will be added. The new balance will be ${balance}.`;
}

/** The status after a successful write; the amount is the server's own answer. */
export function balanceSetMessage(amount: string): string {
  return `Balance set to ${amount}.`;
}

/** The field error of a refused opening date; the number is the server's, or null when it was unusable. */
export function openingDateTooFar(maxDaysAhead: number | null): string {
  return maxDaysAhead === null
    ? 'The opening date is too far in the future.'
    : `The opening date can be at most ${String(maxDaysAhead)} days in the future.`;
}

// The undo panel
export const UNDO_AVAILABLE = 'Undo available for ';
export const ENDING_SOON = 'Ending soon';
export const ENDED_ENTRY = 'The undo window has ended. The transaction is deleted.';
export const DELETED_WORD = 'Deleted. ';
export const UNDO_HIDDEN_BEFORE = ' deletion of ';
export const ADD_TIME_HIDDEN_BEFORE = ' of 1 minute to the undo of ';

export function extensionsLeftText(count: number): string {
  return count === 1 ? '1 extension left' : `${String(count)} extensions left`;
}

// Labels of an undo entry (Q9)
const ORDINALS = ['first', 'second', 'third', 'fourth', 'fifth', 'sixth', 'seventh', 'eighth', 'ninth', 'tenth'];
const COUNTS = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten'];

function ordinalWord(position: number): string {
  return ORDINALS[position - 1] ?? `number ${String(position)}`;
}

function countWord(count: number): string {
  return COUNTS[count] ?? String(count);
}

/** The label of an entry in parts, the payee as its own member part. */
export function labelMessage(label: UndoLabel): Message {
  switch (label.kind) {
    case 'payee':
      return [subjectPart(label.payee)];
    case 'details':
      return [subjectPart(label.payee), `, ${label.date}, ${label.amountText}`];
    case 'ordinal':
      return [
        subjectPart(label.payee),
        `, ${label.date}, ${label.amountText}, ${ordinalWord(label.position)} of ${countWord(label.of)}`,
      ];
  }
}

// The announcer texts, built from their arguments only (D7).
export function deletedAnnouncement(label: UndoLabel, duration: string): Message {
  return ['Transaction deleted: ', ...labelMessage(label), `. You can undo it for ${duration}.`];
}

export function warningAnnouncement(label: UndoLabel, canExtend: boolean): Message {
  return canExtend
    ? ['The undo of ', ...labelMessage(label), ' ends in 30 seconds. You can add one more minute.']
    : ['The undo of ', ...labelMessage(label), ' ends in 30 seconds and cannot be extended.'];
}

export function extendedAnnouncement(label: UndoLabel, duration: string, extensionsLeft: number): Message {
  return [
    'Added one minute. The undo of ',
    ...labelMessage(label),
    ` ends in ${duration}. ${extensionsLeftText(extensionsLeft)}.`,
  ];
}

export function limitAnnouncement(label: UndoLabel): Message {
  return ['You cannot add more time to the undo of ', ...labelMessage(label), '.'];
}

export function expiredAnnouncement(label: UndoLabel): Message {
  return ['The undo window of ', ...labelMessage(label), ' has ended. The transaction is deleted.'];
}

export function tooLateAnnouncement(label: UndoLabel): Message {
  return [`${TOO_LATE} `, ...labelMessage(label), '.'];
}

export function goneAnnouncement(label: UndoLabel): Message {
  return [`${DELETION_GONE} `, ...labelMessage(label), '.'];
}

export function restoredAnnouncement(label: UndoLabel): Message {
  return ['Transaction restored: ', ...labelMessage(label), '.'];
}
