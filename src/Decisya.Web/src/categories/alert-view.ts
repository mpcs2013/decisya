// Which fixed text an outcome shows on the categories page (#461 D5). Pure: a status never reaches
// a message, and the only server value used is the number of a limit refusal.

import type { LedgerFailure, NameRefusal } from '../api/ledger';
import { SESSION_ENDED, TOO_MANY_REQUESTS } from '../shared/messages';
import {
  ENTRY_GONE,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  NAME_INVALID,
  NAME_IN_USE,
  STARTER_UNAVAILABLE,
  UNCHANGED,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  categoryLimitText,
  subcategoryLimitText,
} from './messages';

export interface AlertView {
  readonly text: string;
  /** Show the "Sign in" link. */
  readonly signIn: boolean;
}

function view(text: string, signIn = false): AlertView {
  return { text, signIn };
}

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

export function listFailureView(failure: LedgerFailure): AlertView {
  return commonFailure(failure, LOAD_FAILED, LOAD_FORBIDDEN);
}

export function writeFailureView(failure: LedgerFailure): AlertView {
  return commonFailure(failure, WRITE_FAILED, WRITE_FORBIDDEN);
}

export const ENTRY_GONE_VIEW: AlertView = view(ENTRY_GONE);
export const STARTER_UNAVAILABLE_VIEW: AlertView = view(STARTER_UNAVAILABLE);

/** The refusals shown next to the field or control; what was typed or chosen stays. */
export type FieldRefusal = Exclude<NameRefusal, { kind: 'not-found' }>;

export function isFieldRefusal(result: { readonly kind: string }): result is FieldRefusal {
  return (
    result.kind === 'name-invalid' ||
    result.kind === 'name-in-use' ||
    result.kind === 'unchanged' ||
    result.kind === 'limit-reached'
  );
}

export function fieldRefusalText(refusal: FieldRefusal): string {
  switch (refusal.kind) {
    case 'name-invalid':
      return NAME_INVALID;
    case 'name-in-use':
      return NAME_IN_USE;
    case 'unchanged':
      return UNCHANGED;
    case 'limit-reached':
      return refusal.level === 'category'
        ? categoryLimitText(refusal.limit)
        : subcategoryLimitText(refusal.limit);
  }
}
