// The set-balance dialog as pure functions (#394 D10, R-W34): which method is on offer, the exact
// difference between two balances, and the validation of what was typed. Every amount is a bigint of
// minor units; nothing here converts to a floating-point number and nothing computes a balance the
// server does not already hold. The server's answer is final: this only spares a useless request.

import type { Direction, Money } from '../api/ledger';
import type { OwnRole } from '../api/tenancy';
import { exponentOf } from '../money/currencies';
import { MAX_WIRE_MINOR, parseMajorToMinor } from '../money/minor-units';
import { validateBalance } from '../shared/balance-entry';
import { isValidCalendarDate } from '../shared/calendar-date';
import { FIELD_AMOUNT_NOT_A_NUMBER, FIELD_DATE_FORMAT, FIELD_DATE_NEEDED } from '../shared/messages';
import {
  FIELD_BALANCE_EMPTY,
  FIELD_METHOD_MISSING,
  OPENING_HAS_TRANSACTIONS_REASON,
  OPENING_OWNER_ONLY_REASON,
  SAME_BALANCE,
  adjustmentTooLarge,
  previewMessage,
} from './messages';
import { amountText } from './register-model';

/** Method 1 adds an adjustment transaction; method 2 restates the opening balance (owner only). */
export type SetBalanceMethod = 'adjustment' | 'opening';

export type MethodTwoAvailability = 'available' | 'has-transactions' | 'owner-only';

/**
 * Method 2 is for the owner of an account that holds no transaction. A role that is unknown, failed
 * or is not the owner's offers nothing: the role is a display hint and the server stays the control.
 */
export function methodTwoAvailability(role: 'unknown' | OwnRole, currencyLocked: boolean): MethodTwoAvailability {
  if (role !== 'owner') {
    return 'owner-only';
  }
  return currencyLocked ? 'has-transactions' : 'available';
}

/** The reason text of an unavailable method 2, or null when it is available. */
export function methodTwoReason(availability: MethodTwoAvailability): string | null {
  switch (availability) {
    case 'available':
      return null;
    case 'has-transactions':
      return OPENING_HAS_TRANSACTIONS_REASON;
    case 'owner-only':
      return OPENING_OWNER_ONLY_REASON;
  }
}

export type Difference = { readonly direction: Direction; readonly amountMinor: bigint } | 'none';

/** Exact in bigint, also beyond 2 to the power 53: income when the new balance is higher, spending when lower. */
export function differenceOf(current: bigint, next: bigint): Difference {
  if (next > current) {
    return { direction: 'income', amountMinor: next - current };
  }
  if (next < current) {
    return { direction: 'spending', amountMinor: current - next };
  }
  return 'none';
}

/** One adjustment holds 1 to the largest wire amount; a larger difference is refused before sending (Q9). */
export function fitsOneAdjustment(difference: Difference): boolean {
  return difference !== 'none' && difference.amountMinor <= MAX_WIRE_MINOR;
}

export type SetBalanceField = 'method' | 'balance' | 'date';
/** Field order, which is also the order focus goes to the first invalid field. */
export const SET_BALANCE_FIELD_ORDER: readonly SetBalanceField[] = ['method', 'balance', 'date'];

export type SetBalanceErrors = Partial<Record<SetBalanceField, string>>;

export interface SetBalanceValues {
  readonly balance: string;
  /** No default (A4): null means nothing is chosen. */
  readonly method: SetBalanceMethod | null;
  readonly date: string;
}

export interface SetBalanceContext {
  /** The account's currency, read at validation time. */
  readonly currency: string;
  /** The register's balance as parsed from the server's answer: the balance the person saw. */
  readonly current: Money;
  readonly openingDate: string | null;
  readonly methodTwo: MethodTwoAvailability;
}

export type SetBalanceRequest =
  | { readonly method: 'adjustment'; readonly newBalance: Money; readonly expectedBalance: Money }
  | {
      readonly method: 'opening';
      readonly opening: { readonly minor: bigint; readonly currency: string; readonly date: string };
    };

export type SetBalanceValidation =
  | { readonly ok: true; readonly request: SetBalanceRequest }
  | { readonly ok: false; readonly errors: SetBalanceErrors; readonly first: SetBalanceField };

/** The typed balance in the account's own exponent (a negative balance is allowed), or null. */
function parseTypedBalance(text: string, currency: string): bigint | null {
  const exponent = exponentOf(currency);
  if (exponent === null || validateBalance(text, currency) !== null) {
    return null;
  }
  const parsed = parseMajorToMinor(text, exponent);
  return parsed.ok ? parsed.minor : null;
}

/**
 * Validates at submit and converts again from the typed text with the currency read now: no earlier
 * parse is reused. Errors come in the order method, balance, date. An unavailable method 2 is refused
 * at the method field, so nothing is sent for it.
 */
export function validateSetBalance(values: SetBalanceValues, ctx: SetBalanceContext): SetBalanceValidation {
  const errors: { -readonly [K in SetBalanceField]?: string } = {};

  if (values.method === null) {
    errors.method = FIELD_METHOD_MISSING;
  } else if (values.method === 'opening') {
    const reason = methodTwoReason(ctx.methodTwo);
    if (reason !== null) {
      errors.method = reason;
    }
  }

  const text = values.balance.trim();
  let minor: bigint | null = null;
  if (text === '') {
    errors.balance = FIELD_BALANCE_EMPTY;
  } else {
    const entryError = validateBalance(text, ctx.currency);
    minor = parseTypedBalance(text, ctx.currency);
    if (entryError !== null) {
      errors.balance = entryError;
    } else if (minor === null) {
      errors.balance = FIELD_AMOUNT_NOT_A_NUMBER;
    }
  }
  if (minor !== null) {
    if (minor === ctx.current.minor) {
      errors.balance = SAME_BALANCE;
    } else if (values.method === 'adjustment' && !fitsOneAdjustment(differenceOf(ctx.current.minor, minor))) {
      errors.balance = adjustmentTooLarge(ctx.methodTwo === 'available');
    }
  }

  const dateText = values.date.trim();
  if (values.method === 'opening' && ctx.openingDate === null) {
    if (dateText === '') {
      errors.date = FIELD_DATE_NEEDED;
    } else if (!isValidCalendarDate(dateText)) {
      errors.date = FIELD_DATE_FORMAT;
    }
  }

  const first = SET_BALANCE_FIELD_ORDER.find((field) => errors[field] !== undefined);
  if (first !== undefined || minor === null || values.method === null) {
    return { ok: false, errors, first: first ?? 'balance' };
  }
  if (values.method === 'adjustment') {
    return {
      ok: true,
      request: {
        method: 'adjustment',
        newBalance: { minor, currency: ctx.currency },
        expectedBalance: ctx.current,
      },
    };
  }
  return {
    ok: true,
    request: {
      method: 'opening',
      opening: { minor, currency: ctx.currency, date: ctx.openingDate ?? dateText },
    },
  };
}

/**
 * The sentence under the fields while the adjustment is chosen: display only, built from the same
 * exact difference. Null when nothing can be said yet (no method, an unusable amount, an unchanged
 * balance or a difference too large for one adjustment: those are refused at submit).
 */
export function previewOf(values: SetBalanceValues, ctx: SetBalanceContext): string | null {
  if (values.method !== 'adjustment') {
    return null;
  }
  const minor = parseTypedBalance(values.balance.trim(), ctx.currency);
  if (minor === null) {
    return null;
  }
  const difference = differenceOf(ctx.current.minor, minor);
  if (difference === 'none' || !fitsOneAdjustment(difference)) {
    return null;
  }
  return previewMessage(
    difference.direction,
    amountText({ minor: difference.amountMinor, currency: ctx.currency }),
    amountText({ minor, currency: ctx.currency }),
  );
}
