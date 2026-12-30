import { useMemo, useRef, type ReactElement, type RefObject } from 'react';
import type { Direction, TransactionKind } from '../api/ledger';
import { CategoryFields, type FavouriteHooks } from './CategoryFields';
import type { CategoryListState } from './category-model';
import type { FieldErrors, FieldName, TransactionValues } from './form-model';
import {
  HINT_DATE,
  LABEL_DATE,
  LABEL_INCOME,
  LABEL_NOTE,
  LABEL_PAYEE,
  LABEL_SPENDING,
  LEGEND_DIRECTION,
  labelAmount,
} from './messages';

/** The fields a form focuses: the first invalid one after a refused submit. */
export interface FieldRefs {
  readonly date: RefObject<HTMLInputElement | null>;
  /** The first radio button of the direction. */
  readonly direction: RefObject<HTMLInputElement | null>;
  readonly amount: RefObject<HTMLInputElement | null>;
  readonly payee: RefObject<HTMLInputElement | null>;
  readonly note: RefObject<HTMLTextAreaElement | null>;
  readonly category: RefObject<HTMLSelectElement | null>;
  readonly subcategory: RefObject<HTMLSelectElement | null>;
}

/** One stable set of refs for a form. */
export function useFieldRefs(): FieldRefs {
  const date = useRef<HTMLInputElement>(null);
  const direction = useRef<HTMLInputElement>(null);
  const amount = useRef<HTMLInputElement>(null);
  const payee = useRef<HTMLInputElement>(null);
  const note = useRef<HTMLTextAreaElement>(null);
  const category = useRef<HTMLSelectElement>(null);
  const subcategory = useRef<HTMLSelectElement>(null);
  return useMemo(
    () => ({ date, direction, amount, payee, note, category, subcategory }),
    [date, direction, amount, payee, note, category, subcategory],
  );
}

const DIRECTION_CHOICES: readonly (readonly [Direction, string])[] = [
  ['income', LABEL_INCOME],
  ['spending', LABEL_SPENDING],
];

export function focusField(refs: FieldRefs, field: FieldName): void {
  refs[field].current?.focus();
}

export interface TransactionFieldsProps {
  /** Unique within the page: makes the ids of this field set distinct from every other form's. */
  readonly idPrefix: string;
  readonly values: TransactionValues;
  readonly errors: FieldErrors;
  /** The currency of the account the amount is read in: part of the amount's label. */
  readonly currency: string;
  readonly refs: FieldRefs;
  /** The category list the page holds, for the two controls of an ordinary transaction. */
  readonly categories: CategoryListState;
  /** For the star toggles beside the two controls (#463). */
  readonly favourites: FavouriteHooks;
  readonly onChange: (next: TransactionValues) => void;
  /**
   * The kind of the transaction the fields are for (#394 A16, A17). A balance adjustment has no
   * payee and no note, so neither field exists for it. The add form is always ordinary.
   */
  readonly kind?: TransactionKind;
}

/**
 * The shared field set of the add form and the edit dialog. It holds no state of its own: values
 * and errors come in, a change goes out. The amount takes no sign; the direction is chosen with no
 * default; there is no currency control (the currency is the account's).
 */
export function TransactionFields(props: TransactionFieldsProps): ReactElement {
  const { idPrefix, values, errors, currency, refs, categories, favourites, onChange, kind = 'ordinary' } = props;
  const ids = {
    date: `${idPrefix}-date`,
    dateHint: `${idPrefix}-date-hint`,
    direction: `${idPrefix}-direction`,
    amount: `${idPrefix}-amount`,
    payee: `${idPrefix}-payee`,
    note: `${idPrefix}-note`,
  };
  const errorId = (field: FieldName): string => `${idPrefix}-${field}-error`;
  const invalid = (field: FieldName): 'true' | undefined => (errors[field] !== undefined ? 'true' : undefined);
  const describedBy = (field: FieldName, hint?: string): string | undefined => {
    const parts: string[] = [];
    if (hint !== undefined) {
      parts.push(hint);
    }
    if (errors[field] !== undefined) {
      parts.push(errorId(field));
    }
    return parts.length === 0 ? undefined : parts.join(' ');
  };
  const errorText = (field: FieldName): ReactElement | null => {
    const text = errors[field];
    return text === undefined ? null : (
      <p className="field-error" id={errorId(field)}>
        {text}
      </p>
    );
  };

  return (
    <>
      <div className="field">
        <label htmlFor={ids.date}>{LABEL_DATE}</label>
        <p className="hint" id={ids.dateHint}>
          {HINT_DATE}
        </p>
        <input
          id={ids.date}
          ref={refs.date}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          value={values.date}
          aria-invalid={invalid('date')}
          aria-describedby={describedBy('date', ids.dateHint)}
          onChange={(event) => {
            onChange({ ...values, date: event.target.value });
          }}
        />
        {errorText('date')}
      </div>

      <fieldset className="choice" aria-describedby={describedBy('direction')}>
        <legend>{LEGEND_DIRECTION}</legend>
        <div className="choice-options">
          {DIRECTION_CHOICES.map(([value, label]) => (
            <span className="choice-option" key={value}>
              <input
                id={`${ids.direction}-${value}`}
                ref={value === 'income' ? refs.direction : undefined}
                type="radio"
                name={ids.direction}
                value={value}
                autoComplete="off"
                checked={values.direction === value}
                onChange={() => {
                  onChange({ ...values, direction: value });
                }}
              />
              <label htmlFor={`${ids.direction}-${value}`}>{label}</label>
            </span>
          ))}
        </div>
        {errorText('direction')}
      </fieldset>

      <div className="field">
        <label htmlFor={ids.amount}>{labelAmount(currency)}</label>
        <input
          id={ids.amount}
          ref={refs.amount}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={values.amount}
          aria-invalid={invalid('amount')}
          aria-describedby={describedBy('amount')}
          onChange={(event) => {
            onChange({ ...values, amount: event.target.value });
          }}
        />
        {errorText('amount')}
      </div>

      {kind === 'ordinary' ? (
        <>
          <div className="field">
            <label htmlFor={ids.payee}>{LABEL_PAYEE}</label>
            <input
              id={ids.payee}
              ref={refs.payee}
              type="text"
              autoComplete="off"
              value={values.payee}
              aria-invalid={invalid('payee')}
              aria-describedby={describedBy('payee')}
              onChange={(event) => {
                onChange({ ...values, payee: event.target.value });
              }}
            />
            {errorText('payee')}
          </div>

          <div className="field">
            <label htmlFor={ids.note}>{LABEL_NOTE}</label>
            <textarea
              id={ids.note}
              ref={refs.note}
              rows={3}
              autoComplete="off"
              value={values.note}
              aria-invalid={invalid('note')}
              aria-describedby={describedBy('note')}
              onChange={(event) => {
                onChange({ ...values, note: event.target.value });
              }}
            />
            {errorText('note')}
          </div>

          <CategoryFields
            idPrefix={idPrefix}
            categories={categories}
            choice={values}
            error={errors.category}
            refs={refs}
            favourites={favourites}
            onChange={(choice) => {
              onChange({ ...values, ...choice });
            }}
          />
        </>
      ) : null}
    </>
  );
}
