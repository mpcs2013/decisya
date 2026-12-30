// Which fixed text an outcome shows (#417 D7). Pure: a status, a code, a title, a detail or a trace
// id never reaches a message, and no server value is used at all. The page decides where the text
// goes (the form, the dialog, the panel entry or the page).

import type {
  CorrectResult,
  CreateBalanceAdjustmentResult,
  CreateTransactionResult,
  DeleteTransactionResult,
  EditTransactionResult,
  ExtendResult,
  LedgerFailure,
  ListTransactionsResult,
  UndoResult,
} from '../api/ledger';
import { SESSION_ENDED, TOO_MANY_REQUESTS } from '../shared/messages';
import {
  ACCOUNT_GONE,
  BALANCE_CHANGED,
  BALANCE_OUT_OF_RANGE,
  CATEGORY_STALE,
  CHANGED,
  CURRENCY_MISMATCH,
  DELETE_CHANGED,
  DELETION_GONE,
  GONE,
  INVALID,
  KIND_CHANGED,
  LIMIT_SENTENCE,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  NOT_CONFIRMED,
  OPENING_HAS_TRANSACTIONS_REFUSED,
  OPENING_OWNER_ONLY_REASON,
  SAME_BALANCE,
  TOO_LATE,
  UNCHANGED,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  adjustmentTooLarge,
  openingDateTooFar,
} from './messages';

export interface AlertView {
  readonly text: string;
  /** Show the "Sign in" link. */
  readonly signIn: boolean;
}

function view(text: string, signIn = false): AlertView {
  return { text, signIn };
}

/** Any call, when the session ended or the caller is limited; the fixed text otherwise. */
function commonFailure(failure: LedgerFailure, fallback: string, forbidden: string): AlertView {
  switch (failure.kind) {
    case 'session-ended':
      return view(SESSION_ENDED, true);
    case 'rate-limited':
      return view(TOO_MANY_REQUESTS);
    case 'forbidden':
      return view(forbidden);
    case 'failed':
      return view(fallback);
  }
}

/** The form's alert when a star toggle could not be saved (#463). */
export function favouriteFailureView(failure: LedgerFailure): AlertView {
  return commonFailure(failure, WRITE_FAILED, WRITE_FORBIDDEN);
}

/** The page's own alert when the account or the register could not be shown. */
export function loadFailureView(failure: LedgerFailure): AlertView {
  return commonFailure(failure, LOAD_FAILED, LOAD_FORBIDDEN);
}

/** The register's answer is a failure that is not a not-found or a cursor refusal. */
export function listFailureView(result: Exclude<ListTransactionsResult, { kind: 'ok' | 'not-found' | 'cursor-invalid' }>): AlertView {
  return loadFailureView(result);
}

/** The alert next to the add form for any result that is not a created transaction. */
export function createFailureView(result: Exclude<CreateTransactionResult, { kind: 'created' }>): AlertView {
  switch (result.kind) {
    case 'invalid':
      return view(INVALID);
    case 'currency-mismatch':
      return view(CURRENCY_MISMATCH);
    case 'balance-out-of-range':
      return view(BALANCE_OUT_OF_RANGE);
    case 'category-unavailable':
      return view(CATEGORY_STALE);
    case 'not-found':
      return view(GONE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
  }
}

/** The alert in the edit dialog for any result that is not a saved transaction. */
export function editFailureView(result: Exclude<EditTransactionResult, { kind: 'saved' }>): AlertView {
  switch (result.kind) {
    case 'invalid':
      return view(INVALID);
    case 'currency-mismatch':
      return view(CURRENCY_MISMATCH);
    case 'balance-out-of-range':
      return view(BALANCE_OUT_OF_RANGE);
    case 'changed':
      return view(CHANGED);
    case 'unchanged':
      return view(UNCHANGED);
    case 'kind-mismatch':
      return view(KIND_CHANGED);
    case 'category-unavailable':
      return view(CATEGORY_STALE);
    case 'not-found':
      return view(GONE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
  }
}

/** Where a refusal of the set-balance dialog is shown: next to a field, or in the dialog's alert. */
export type SetBalancePlace = 'dialog' | 'balance' | 'date';

export interface SetBalanceAlert extends AlertView {
  readonly place: SetBalancePlace;
}

/** Any result of either method that is not its success (Story 6). Method 2 is #393's route, unchanged. */
export type SetBalanceFailure =
  | Exclude<CreateBalanceAdjustmentResult, { kind: 'adjusted' }>
  | Exclude<CorrectResult, { kind: 'corrected' }>;

/**
 * The fixed text and the place of every refusal of the set-balance dialog. `openingAvailable` only
 * decides whether the too-large text points to the other method. A 403 on method 2 is the owner-only
 * text; on method 1 it is the page's write refusal. No status, code or detail is read.
 */
export function setBalanceFailureView(
  result: SetBalanceFailure,
  method: 'adjustment' | 'opening',
  openingAvailable: boolean,
): SetBalanceAlert {
  const at = (place: SetBalancePlace, text: string): SetBalanceAlert => ({ place, text, signIn: false });
  switch (result.kind) {
    case 'invalid':
      return at('dialog', INVALID);
    case 'currency-mismatch':
      return at('balance', CURRENCY_MISMATCH);
    case 'balance-changed':
      return at('dialog', BALANCE_CHANGED);
    case 'balance-unchanged':
    case 'unchanged':
      return at('balance', result.kind === 'unchanged' ? UNCHANGED : SAME_BALANCE);
    case 'adjustment-out-of-range':
      return at('balance', adjustmentTooLarge(openingAvailable));
    case 'balance-out-of-range':
      return at('balance', BALANCE_OUT_OF_RANGE);
    case 'date-too-far':
      return at('date', openingDateTooFar(result.maxDaysAhead));
    case 'has-transactions':
      return at('dialog', OPENING_HAS_TRANSACTIONS_REFUSED);
    case 'category-unavailable':
      // A set-balance write sends no category, so only a faulty server can answer this.
      return at('dialog', WRITE_FAILED);
    case 'not-found':
      return at('dialog', ACCOUNT_GONE);
    case 'forbidden':
      return at('dialog', method === 'opening' ? OPENING_OWNER_ONLY_REASON : WRITE_FORBIDDEN);
    default:
      return { place: 'dialog', ...commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN) };
  }
}

/** The alert for any result of a deletion but the deletion itself. */
export function deleteFailureView(result: Exclude<DeleteTransactionResult, { kind: 'deleted' }>): AlertView {
  switch (result.kind) {
    case 'not-confirmed':
      return view(NOT_CONFIRMED);
    case 'not-found':
      return view(GONE);
    case 'changed':
      return view(DELETE_CHANGED);
    case 'balance-out-of-range':
      return view(BALANCE_OUT_OF_RANGE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
  }
}

/** The alert of a panel entry for any result of "Undo" but the restore. */
export function undoFailureView(result: Exclude<UndoResult, { kind: 'restored' }>): AlertView {
  switch (result.kind) {
    case 'expired':
      return view(TOO_LATE);
    case 'not-found':
      return view(DELETION_GONE);
    case 'balance-out-of-range':
      return view(BALANCE_OUT_OF_RANGE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
  }
}

/** The alert of a panel entry for any result of "Add time" but the extension. */
export function extendFailureView(result: Exclude<ExtendResult, { kind: 'extended' }>): AlertView {
  switch (result.kind) {
    case 'expired':
      return view(TOO_LATE);
    case 'limit':
      return view(LIMIT_SENTENCE);
    case 'not-found':
      return view(DELETION_GONE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
  }
}
