// The transaction forms as pure functions (#417 D8): validation, and the conversion of the typed
// amount to minor units. Amounts go through ../money only; the amount is unsigned and the direction
// gives the sign (Q8). The server's answer is final: nothing here knows a date range or a balance.

import type { AdjustmentEditInput, Direction, TransactionInput } from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { parseMajorToMinor } from '../money/minor-units';
import { isValidCalendarDate } from '../shared/calendar-date';
import {
  FIELD_AMOUNT_EMPTY,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_SIGNED,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_AMOUNT_ZERO,
  FIELD_DATE_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DIRECTION_MISSING,
  FIELD_NOTE_TOO_LONG,
  FIELD_PAYEE_EMPTY,
  FIELD_PAYEE_TOO_LONG,
  decimalsText,
} from './messages';

export const PAYEE_MAX_CODE_POINTS = 80;
export const NOTE_MAX_CODE_POINTS = 500;

export type FieldName = 'date' | 'direction' | 'amount' | 'payee' | 'note' | 'category' | 'subcategory';
/**
 * Field order, which is also the order focus goes to the first invalid field. The two category
 * controls are not in it: nothing is validated for them here, only the server refuses a choice.
 */
export const FIELD_ORDER: readonly FieldName[] = ['date', 'direction', 'amount', 'payee', 'note'];

export interface TransactionValues {
  readonly date: string;
  /** No default (Q8): the empty text means nothing is chosen. */
  readonly direction: Direction | '';
  readonly amount: string;
  readonly payee: string;
  readonly note: string;
  /** The category choice, carried through as it is: the two controls set it (#461). */
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}

export const EMPTY_VALUES: TransactionValues = {
  date: '',
  direction: '',
  amount: '',
  payee: '',
  note: '',
  categoryId: null,
  subcategoryId: null,
};

export type FieldErrors = Partial<Record<FieldName, string>>;

/** The account the request is for: its id and the currency the amount is read in, both read now. */
export interface ValidationTarget {
  readonly accountId: string;
  readonly currency: string;
}

export type TransactionValidation =
  | { readonly ok: true; readonly input: TransactionInput }
  | { readonly ok: false; readonly errors: FieldErrors; readonly first: FieldName };

/** The error of the typed amount in this currency, or null when it is a usable amount. */
export function validateAmount(text: string, currency: string): string | null {
  const trimmed = text.trim();
  if (trimmed === '') {
    return FIELD_AMOUNT_EMPTY;
  }
  if (trimmed.startsWith('-') || trimmed.startsWith('+')) {
    return FIELD_AMOUNT_SIGNED;
  }
  const exponent = exponentOf(currency);
  if (exponent === null) {
    return FIELD_AMOUNT_NOT_A_NUMBER;
  }
  const parsed = parseMajorToMinor(trimmed, exponent);
  if (!parsed.ok) {
    switch (parsed.reason) {
      case 'too-many-decimals':
        return decimalsText(currency, exponent);
      case 'out-of-range':
        return FIELD_AMOUNT_TOO_LARGE;
      default:
        // Not a number (an empty text was refused above).
        return FIELD_AMOUNT_NOT_A_NUMBER;
    }
  }
  return parsed.minor === 0n ? FIELD_AMOUNT_ZERO : null;
}

/** Counts code points of the trimmed text (astral characters count once). */
export function validatePayee(payee: string): string | null {
  const length = [...payee.trim()].length;
  if (length === 0) {
    return FIELD_PAYEE_EMPTY;
  }
  return length > PAYEE_MAX_CODE_POINTS ? FIELD_PAYEE_TOO_LONG : null;
}

export function validateNote(note: string): string | null {
  return [...note.trim()].length > NOTE_MAX_CODE_POINTS ? FIELD_NOTE_TOO_LONG : null;
}

export function validateDate(date: string): string | null {
  const trimmed = date.trim();
  if (trimmed === '') {
    return FIELD_DATE_EMPTY;
  }
  return isValidCalendarDate(trimmed) ? null : FIELD_DATE_FORMAT;
}

export type AdjustmentEditValidation =
  | { readonly ok: true; readonly input: AdjustmentEditInput }
  | { readonly ok: false; readonly errors: FieldErrors; readonly first: FieldName };

/**
 * The edit of a balance adjustment (#394 A17): the rules of validateTransaction for the date, the
 * direction and the amount, and nothing for a payee or a note, which an adjustment does not have.
 */
export function validateAdjustmentEdit(values: TransactionValues, target: ValidationTarget): AdjustmentEditValidation {
  const errors: { -readonly [K in FieldName]?: string } = {};

  const dateError = validateDate(values.date);
  if (dateError !== null) {
    errors.date = dateError;
  }
  if (values.direction === '') {
    errors.direction = FIELD_DIRECTION_MISSING;
  }
  const amountError = validateAmount(values.amount, target.currency);
  if (amountError !== null) {
    errors.amount = amountError;
  }

  const first = FIELD_ORDER.find((field) => errors[field] !== undefined);
  const exponent = exponentOf(target.currency);
  if (first !== undefined || values.direction === '' || exponent === null) {
    return { ok: false, errors, first: first ?? 'amount' };
  }
  const parsed = parseMajorToMinor(values.amount.trim(), exponent);
  if (!parsed.ok) {
    return { ok: false, errors: { ...errors, amount: FIELD_AMOUNT_NOT_A_NUMBER }, first: 'amount' };
  }
  return {
    ok: true,
    input: {
      accountId: target.accountId,
      date: values.date.trim(),
      direction: values.direction,
      amount: { minor: parsed.minor, currency: target.currency },
    },
  };
}

/**
 * Validates at submit and converts again from the typed text with the currency of the account the
 * request goes to: no earlier parse result is ever reused (A1). The payee goes exactly as typed and
 * a note that is blank after trimming goes as null.
 */
export function validateTransaction(values: TransactionValues, target: ValidationTarget): TransactionValidation {
  const errors: { -readonly [K in FieldName]?: string } = {};

  const dateError = validateDate(values.date);
  if (dateError !== null) {
    errors.date = dateError;
  }
  if (values.direction === '') {
    errors.direction = FIELD_DIRECTION_MISSING;
  }
  const amountError = validateAmount(values.amount, target.currency);
  if (amountError !== null) {
    errors.amount = amountError;
  }
  const payeeError = validatePayee(values.payee);
  if (payeeError !== null) {
    errors.payee = payeeError;
  }
  const noteError = validateNote(values.note);
  if (noteError !== null) {
    errors.note = noteError;
  }

  const first = FIELD_ORDER.find((field) => errors[field] !== undefined);
  const exponent = exponentOf(target.currency);
  if (first !== undefined || values.direction === '' || exponent === null) {
    return { ok: false, errors, first: first ?? 'amount' };
  }
  const parsed = parseMajorToMinor(values.amount.trim(), exponent);
  if (!parsed.ok) {
    return { ok: false, errors: { ...errors, amount: FIELD_AMOUNT_NOT_A_NUMBER }, first: 'amount' };
  }
  return {
    ok: true,
    input: {
      accountId: target.accountId,
      date: values.date.trim(),
      direction: values.direction,
      amount: { minor: parsed.minor, currency: target.currency },
      payee: values.payee,
      note: values.note.trim() === '' ? null : values.note,
      categoryId: values.categoryId,
      subcategoryId: values.subcategoryId,
    },
  };
}
