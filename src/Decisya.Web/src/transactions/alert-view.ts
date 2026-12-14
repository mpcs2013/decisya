// Which fixed text an outcome shows (#417 D7). Pure: a status, a code, a title, a detail or a trace
// id never reaches a message, and no server value is used at all. The page decides where the text
// goes (the form, the dialog, the panel entry or the page).

import type {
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
  BALANCE_OUT_OF_RANGE,
  CHANGED,
  CURRENCY_MISMATCH,
  DELETE_CHANGED,
  DELETION_GONE,
  GONE,
  INVALID,
  LIMIT_SENTENCE,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  NOT_CONFIRMED,
  TOO_LATE,
  UNCHANGED,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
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
    case 'not-found':
      return view(GONE);
    default:
      return commonFailure(result, WRITE_FAILED, WRITE_FORBIDDEN);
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
