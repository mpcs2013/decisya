// The accounts forms as pure functions (G2 D6, M342-01 b): validation, and the conversion of the
// typed amount to minor units. Amounts go through ../money only. The server's answer is final.

import type { CreateAccountInput } from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { parseMajorToMinor } from '../money/minor-units';
import { isValidCalendarDate } from '../shared/calendar-date';
import {
  decimalsText,
  FIELD_AMOUNT_NEEDED,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_CURRENCY_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  FIELD_NAME_EMPTY,
  FIELD_NAME_TOO_LONG,
} from './messages';

export const NAME_MAX_CODE_POINTS = 80;

export type FieldName = 'name' | 'currency' | 'balance' | 'date';
/** Field order, which is also the order focus goes to the first invalid field. */
export const FIELD_ORDER: readonly FieldName[] = ['name', 'currency', 'balance', 'date'];

export interface CreateValues {
  readonly name: string;
  readonly currency: string;
  readonly balance: string;
  readonly date: string;
}

export type FieldErrors = Partial<Record<FieldName, string>>;

export type CreateValidation =
  | { readonly ok: true; readonly input: CreateAccountInput }
  | { readonly ok: false; readonly errors: FieldErrors; readonly first: FieldName };

export interface CorrectValues {
  readonly balance: string;
  readonly date: string;
}

export type CorrectValidation =
  | {
      readonly ok: true;
      /** Null clears the opening balance and date; both members are then sent as null. */
      readonly opening: { readonly minor: bigint; readonly currency: string; readonly date: string } | null;
    }
  | { readonly ok: false; readonly errors: FieldErrors; readonly first: FieldName };

export type NameValidation =
  | { readonly ok: true; readonly name: string }
  | { readonly ok: false; readonly error: string };

/** Counts code points of the trimmed text (astral characters count once). */
export function validateName(name: string): string | null {
  const length = [...name.trim()].length;
  if (length === 0) {
    return FIELD_NAME_EMPTY;
  }
  return length > NAME_MAX_CODE_POINTS ? FIELD_NAME_TOO_LONG : null;
}

export function validateRename(name: string): NameValidation {
  const error = validateName(name);
  return error === null ? { ok: true, name } : { ok: false, error };
}

/**
 * The correction form: the balance and the date of an account whose currency is fixed. The amount
 * and pairing rules are those of validateCreate; both empty means clear. The server decides the
 * date limit: nothing here knows it.
 */
export function validateCorrection(values: CorrectValues, currency: string): CorrectValidation {
  const errors: { -readonly [K in FieldName]?: string } = {};
  const exponent = exponentOf(currency);
  const balanceText = values.balance.trim();
  const dateText = values.date.trim();
  let minor: bigint | null = null;

  if (balanceText !== '') {
    if (exponent === null) {
      errors.balance = FIELD_AMOUNT_NOT_A_NUMBER;
    } else {
      const parsed = parseMajorToMinor(balanceText, exponent);
      if (parsed.ok) {
        minor = parsed.minor;
      } else {
        errors.balance = validateBalance(balanceText, currency) ?? FIELD_AMOUNT_NOT_A_NUMBER;
      }
    }
    if (dateText === '') {
      errors.date = FIELD_DATE_NEEDED;
    }
  } else if (dateText !== '') {
    errors.balance = FIELD_AMOUNT_NEEDED;
  }

  if (dateText !== '' && !isValidCalendarDate(dateText)) {
    errors.date = FIELD_DATE_FORMAT;
  }

  const first = FIELD_ORDER.find((field) => errors[field] !== undefined);
  if (first !== undefined) {
    return { ok: false, errors, first };
  }
  return { ok: true, opening: minor !== null ? { minor, currency, date: dateText } : null };
}

/** The error of the typed opening balance in this currency, or null. Empty text is no error. */
export function validateBalance(text: string, currency: string): string | null {
  if (text.trim() === '') {
    return null;
  }
  const exponent = exponentOf(currency);
  if (exponent === null) {
    // No currency chosen yet: the currency field carries the error.
    return null;
  }
  const parsed = parseMajorToMinor(text, exponent);
  if (parsed.ok) {
    return null;
  }
  switch (parsed.reason) {
    case 'too-many-decimals':
      return decimalsText(currency, exponent);
    case 'out-of-range':
      return FIELD_AMOUNT_TOO_LARGE;
    default:
      return FIELD_AMOUNT_NOT_A_NUMBER;
  }
}

/**
 * Validates at submit and converts again from the typed text with the exponent of the currency
 * that goes into the same request: no earlier parse result is ever reused.
 */
export function validateCreate(values: CreateValues): CreateValidation {
  const errors: { -readonly [K in FieldName]?: string } = {};

  const nameError = validateName(values.name);
  if (nameError !== null) {
    errors.name = nameError;
  }

  const exponent = exponentOf(values.currency);
  if (exponent === null) {
    errors.currency = FIELD_CURRENCY_EMPTY;
  }

  const balanceText = values.balance.trim();
  const dateText = values.date.trim();
  let minor: bigint | null = null;

  if (balanceText !== '') {
    if (exponent !== null) {
      const parsed = parseMajorToMinor(balanceText, exponent);
      if (parsed.ok) {
        minor = parsed.minor;
      } else {
        const balanceError = validateBalance(balanceText, values.currency);
        errors.balance = balanceError ?? FIELD_AMOUNT_NOT_A_NUMBER;
      }
    }
    if (dateText === '') {
      errors.date = FIELD_DATE_NEEDED;
    }
  } else if (dateText !== '') {
    errors.balance = FIELD_AMOUNT_NEEDED;
  }

  if (dateText !== '' && !isValidCalendarDate(dateText)) {
    errors.date = FIELD_DATE_FORMAT;
  }

  const first = FIELD_ORDER.find((field) => errors[field] !== undefined);
  if (first !== undefined) {
    return { ok: false, errors, first };
  }
  const opening = minor !== null ? { minor, date: dateText } : null;
  return { ok: true, input: { name: values.name, currency: values.currency, opening } };
}
