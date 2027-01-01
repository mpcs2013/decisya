import { useEffect, useId, useRef, type FormEvent, type ReactElement, type RefObject } from 'react';
import { TRANSACTION_PAGE_SIZES, type Account, type TransactionPageSize } from '../api/ledger';
import { isolatedText } from '../shared/isolated-text';
import type { CategoryListState } from '../transactions/category-model';
import {
  CATEGORIES_UNAVAILABLE,
  LABEL_ACCOUNT,
  LABEL_CATEGORY,
  LABEL_PAGE_SIZE,
  LABEL_SUBCATEGORY,
} from '../transactions/messages';
import {
  categoryFilterOptions,
  subcategoryFilterOptions,
  withCategory,
  type FilterDraft,
  type FilterErrors,
  type IncompleteDates,
} from './filter-model';
import {
  ALL_ACCOUNTS,
  APPLY_FILTERS,
  CLEAR_FILTERS,
  HEADING_FILTERS,
  LABEL_FROM,
  LABEL_PAYEE_FILTER,
  LABEL_TO,
} from './messages';

export interface TransactionFilterFormProps {
  readonly accounts: readonly Account[];
  readonly categories: CategoryListState;
  readonly draft: FilterDraft;
  /** A new object for every refusal: focus then goes to the first refused field. */
  readonly errors: FilterErrors;
  readonly pageSize: TransactionPageSize;
  readonly onDraft: (draft: FilterDraft) => void;
  readonly onApply: (incomplete: IncompleteDates) => void;
  readonly onClear: () => void;
  readonly onPageSize: (size: TransactionPageSize, incomplete: IncompleteDates) => void;
}

/**
 * The filter controls and "Lines per page". Choosing or typing changes the draft only; "Apply
 * filters" (or Enter) applies it. The values live in React state, never in an address or a store.
 */
export function TransactionFilterForm(props: TransactionFilterFormProps): ReactElement {
  const { accounts, categories, draft, errors, pageSize, onDraft, onApply, onClear, onPageSize } = props;
  const id = useId();
  const payeeRef = useRef<HTMLInputElement>(null);
  const fromRef = useRef<HTMLInputElement>(null);
  const toRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (errors.payee !== undefined) {
      payeeRef.current?.focus();
    } else if (errors.from !== undefined) {
      fromRef.current?.focus();
    } else if (errors.to !== undefined) {
      toRef.current?.focus();
    }
  }, [errors]);

  function incompleteDates(): IncompleteDates {
    return {
      from: fromRef.current?.validity.badInput === true,
      to: toRef.current?.validity.badInput === true,
    };
  }

  function submit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    onApply(incompleteDates());
  }

  function clear(): void {
    // A partly typed date is not in the draft: emptying the control itself removes it.
    for (const control of [fromRef.current, toRef.current]) {
      if (control !== null) {
        control.value = '';
      }
    }
    onClear();
  }

  function dateField(
    name: 'from' | 'to',
    label: string,
    ref: RefObject<HTMLInputElement | null>,
  ): ReactElement {
    const error = errors[name];
    return (
      <div className="field">
        <label htmlFor={`${id}-${name}`}>{label}</label>
        <input
          ref={ref}
          id={`${id}-${name}`}
          type="date"
          min="0001-01-01"
          max="9999-12-31"
          autoComplete="off"
          value={draft[name]}
          aria-invalid={error === undefined ? undefined : true}
          aria-describedby={error === undefined ? undefined : `${id}-${name}-error`}
          onChange={(event) => {
            onDraft({ ...draft, [name]: event.target.value });
          }}
        />
        {error === undefined ? null : (
          <p className="field-error" id={`${id}-${name}-error`}>
            {error}
          </p>
        )}
      </div>
    );
  }

  return (
    <>
      <h2 id={`${id}-heading`}>{HEADING_FILTERS}</h2>
      <form
        className="filter-form"
        aria-labelledby={`${id}-heading`}
        noValidate
        autoComplete="off"
        onSubmit={submit}
      >
        <div className="filter-fields">
          <div className="field">
            <label htmlFor={`${id}-account`}>{LABEL_ACCOUNT}</label>
            <select
              id={`${id}-account`}
              autoComplete="off"
              value={draft.accountId}
              onChange={(event) => {
                onDraft({ ...draft, accountId: event.target.value });
              }}
            >
              <option value="">{ALL_ACCOUNTS}</option>
              {accounts.map((account) => (
                <option key={account.id} value={account.id}>
                  {isolatedText(account.name)}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label htmlFor={`${id}-payee`}>{LABEL_PAYEE_FILTER}</label>
            <input
              ref={payeeRef}
              id={`${id}-payee`}
              type="text"
              autoComplete="off"
              value={draft.payee}
              aria-invalid={errors.payee === undefined ? undefined : true}
              aria-describedby={errors.payee === undefined ? undefined : `${id}-payee-error`}
              onChange={(event) => {
                onDraft({ ...draft, payee: event.target.value });
              }}
            />
            {errors.payee === undefined ? null : (
              <p className="field-error" id={`${id}-payee-error`}>
                {errors.payee}
              </p>
            )}
          </div>
          {categories.kind === 'ready' ? (
            <>
              <div className="field">
                <label htmlFor={`${id}-category`}>{LABEL_CATEGORY}</label>
                <select
                  id={`${id}-category`}
                  autoComplete="off"
                  value={draft.category}
                  onChange={(event) => {
                    onDraft(withCategory(draft, event.target.value));
                  }}
                >
                  {categoryFilterOptions(categories.list).map((option) => (
                    <option key={option.value} value={option.value}>
                      {option.label}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field">
                <label htmlFor={`${id}-subcategory`}>{LABEL_SUBCATEGORY}</label>
                <select
                  id={`${id}-subcategory`}
                  autoComplete="off"
                  value={draft.subcategory}
                  onChange={(event) => {
                    onDraft({ ...draft, subcategory: event.target.value });
                  }}
                >
                  {subcategoryFilterOptions(categories.list, draft.category).map((option) => (
                    <option key={option.value} value={option.value}>
                      {option.label}
                    </option>
                  ))}
                </select>
              </div>
            </>
          ) : null}
          {dateField('from', LABEL_FROM, fromRef)}
          {dateField('to', LABEL_TO, toRef)}
        </div>
        {categories.kind === 'unavailable' ? <p>{CATEGORIES_UNAVAILABLE}</p> : null}
        <div className="actions">
          <button type="submit">{APPLY_FILTERS}</button>
          <button type="button" className="secondary" onClick={clear}>
            {CLEAR_FILTERS}
          </button>
        </div>
      </form>

      <div className="field list-size">
        <label htmlFor={`${id}-size`}>{LABEL_PAGE_SIZE}</label>
        <select
          id={`${id}-size`}
          autoComplete="off"
          value={String(pageSize)}
          onChange={(event) => {
            const chosen = TRANSACTION_PAGE_SIZES.find((size) => String(size) === event.target.value);
            if (chosen !== undefined) {
              onPageSize(chosen, incompleteDates());
            }
          }}
        >
          {TRANSACTION_PAGE_SIZES.map((size) => (
            <option key={size} value={String(size)}>
              {String(size)}
            </option>
          ))}
        </select>
      </div>
    </>
  );
}
