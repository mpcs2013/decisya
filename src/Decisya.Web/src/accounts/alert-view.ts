// Which fixed text an outcome shows (G2 D5). Pure: a status never reaches a message, and the only
// server value used is the limit number of a limit refusal.

import { TOO_MANY_REQUESTS_MESSAGE } from '../api/bff';
import type { CreateResult, LedgerFailure, RenameResult } from '../api/ledger';
import {
  CREATE_FAILED,
  CREATE_INVALID,
  LIST_FAILED,
  LIST_FORBIDDEN,
  RENAME_FAILED,
  RENAME_INVALID,
  RENAME_NOT_FOUND,
  SESSION_ENDED,
  WRITE_FORBIDDEN,
  limitRefusedText,
} from './messages';

export interface AlertView {
  readonly text: string;
  /** Show the "Sign in" link. */
  readonly signIn: boolean;
}

function view(text: string, signIn = false): AlertView {
  return { text, signIn };
}

/** The list, and any call, when the session ended or the caller is limited. */
function commonFailure(failure: LedgerFailure, fallback: string, forbidden: string): AlertView {
  switch (failure.kind) {
    case 'session-ended':
      return view(SESSION_ENDED, true);
    case 'rate-limited':
      return view(TOO_MANY_REQUESTS_MESSAGE);
    case 'forbidden':
      return view(forbidden);
    case 'failed':
      return view(fallback);
  }
}

export function listFailureView(failure: LedgerFailure): AlertView {
  return commonFailure(failure, LIST_FAILED, LIST_FORBIDDEN);
}

/** The alert next to the create form for any result that is not a created account. */
export function createFailureView(result: Exclude<CreateResult, { kind: 'created' }>): AlertView {
  switch (result.kind) {
    case 'invalid':
      return view(CREATE_INVALID);
    case 'limit-reached':
      return view(limitRefusedText(result.limit));
    default:
      return commonFailure(result, CREATE_FAILED, WRITE_FORBIDDEN);
  }
}

/** The alert in the rename form (or on the page, for a 404) for a result that is not a rename. */
export function renameFailureView(result: Exclude<RenameResult, { kind: 'renamed' }>): AlertView {
  switch (result.kind) {
    case 'invalid':
      return view(RENAME_INVALID);
    case 'not-found':
      return view(RENAME_NOT_FOUND);
    default:
      return commonFailure(result, RENAME_FAILED, WRITE_FORBIDDEN);
  }
}
