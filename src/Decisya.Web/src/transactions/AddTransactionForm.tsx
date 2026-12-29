import { useEffect, useId, useRef, useState, type FormEvent, type ReactElement } from 'react';
import { createTransaction, type CreateTransactionResult, type LedgerDeps } from '../api/ledger';
import { ProblemAlert } from '../shared/ProblemAlert';
import { createFailureView, favouriteFailureView, type AlertView } from './alert-view';
import type { FavouriteHooks } from './CategoryFields';
import { heldChoice, NO_CHOICE, withoutFavouriteGone, type CategoryListState } from './category-model';
import type { FocusRequest } from './focus-request';
import { EMPTY_VALUES, validateAmount, validateTransaction, type FieldErrors, type TransactionValues } from './form-model';
import { CATEGORY_STALE, FAVOURITE_GONE, SUBMIT_ADD } from './messages';
import { focusField, TransactionFields, useFieldRefs } from './TransactionFields';

export interface AddTransactionFormProps {
  readonly accountId: string;
  /** The account's currency: the amount is read in it and the form shows it as text. */
  readonly currency: string;
  readonly deps: LedgerDeps;
  /** The category list the page holds. */
  readonly categories: CategoryListState;
  /** The page's one way to read the list again, after a choice that is no longer available. */
  readonly refreshCategories: () => Promise<CategoryListState>;
  /** The person's local date, YYYY-MM-DD: the prefill of the date field (Q11), on mount and after an add. */
  readonly localDate: () => string;
  /** A write is about to be sent (after validation): the page empties its status region. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server, so the page can reload and move focus. */
  readonly onOutcome: (result: CreateTransactionResult) => void;
  readonly focusRequest: FocusRequest | null;
  readonly onFocused: (seq: number) => void;
}

/** Date, income or spending, amount, payee, note, category and sub-category. */
export function AddTransactionForm(props: AddTransactionFormProps): ReactElement {
  const { accountId, currency, deps, localDate, onSubmitStart, onOutcome, focusRequest, onFocused } = props;
  const { categories, refreshCategories } = props;
  const idPrefix = useId();
  const refs = useFieldRefs();
  const [values, setValues] = useState<TransactionValues>(() => ({ ...EMPTY_VALUES, date: localDate() }));
  const [errors, setErrors] = useState<FieldErrors>({});
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const inFlight = useRef(false);
  const [seenCategories, setSeenCategories] = useState(categories);
  /** What the last star toggle's failure said (#463), apart from the form's own alert. */
  const [favouriteAlert, setFavouriteAlert] = useState<AlertView | null>(null);

  const favourites: FavouriteHooks = {
    deps,
    refreshCategories,
    onFavouriteGone: (next) => {
      if (next.kind === 'ready') {
        setErrors((previous) => ({ ...previous, category: FAVOURITE_GONE }));
        focusField(refs, 'category');
      } else {
        setFavouriteAlert({ text: FAVOURITE_GONE, signIn: false });
      }
    },
    onFavouriteFailure: (failure) => {
      setFavouriteAlert(failure === null ? null : favouriteFailureView(failure));
      if (failure === null) {
        setErrors(withoutFavouriteGone);
      }
    },
  };

  // Whenever the list changes, the choice goes through it (#461 D3): the form never holds an id
  // the list does not hold, and holds none while there is no list.
  if (seenCategories !== categories) {
    setSeenCategories(categories);
    setValues((previous) => ({ ...previous, ...heldChoice(categories, previous, NO_CHOICE) }));
  }

  useEffect(() => {
    if (focusRequest !== null && focusRequest.target.kind === 'add-date') {
      refs.date.current?.focus();
      onFocused(focusRequest.seq);
    }
  }, [focusRequest, onFocused, refs]);

  function change(next: TransactionValues): void {
    // The typed amount is checked again at once when it changes after an error was shown.
    setValues(next);
    if (errors.amount !== undefined && next.amount !== values.amount) {
      const message = validateAmount(next.amount, currency);
      setErrors((previous) => {
        const copy: { -readonly [K in keyof FieldErrors]?: string } = { ...previous };
        if (message === null) {
          delete copy.amount;
        } else {
          copy.amount = message;
        }
        return copy;
      });
    }
  }

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    // The amount is converted again here, from the typed text and the account's currency.
    const validation = validateTransaction(values, { accountId, currency });
    if (!validation.ok) {
      setErrors(validation.errors);
      setAlert(null);
      focusField(refs, validation.first);
      return;
    }
    setErrors({});
    setAlert(null);
    setFavouriteAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: CreateTransactionResult;
    // Read again while the form is still busy, so nothing is sent before the choice is corrected.
    let reread: CategoryListState | null = null;
    try {
      result = await createTransaction(validation.input, deps);
      if (result.kind === 'category-unavailable') {
        reread = await refreshCategories();
      }
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (reread !== null) {
      const next = reread;
      setValues((previous) => ({ ...previous, ...heldChoice(next, previous, NO_CHOICE) }));
      if (next.kind === 'ready') {
        setErrors({ category: CATEGORY_STALE });
        focusField(refs, 'category');
      } else {
        setAlert({ text: CATEGORY_STALE, signIn: false });
      }
    } else if (result.kind === 'created') {
      setValues({ ...EMPTY_VALUES, date: localDate() });
    } else if (result.kind === 'currency-mismatch' || result.kind === 'balance-out-of-range') {
      // A field error next to the amount; what was typed is kept.
      setErrors({ amount: createFailureView(result).text });
      focusField(refs, 'amount');
    } else {
      setAlert(createFailureView(result));
    }
    onOutcome(result);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  return (
    <form noValidate onSubmit={onSubmit} className="account-form">
      <TransactionFields
        categories={categories}
        idPrefix={idPrefix}
        values={values}
        errors={errors}
        currency={currency}
        refs={refs}
        favourites={favourites}
        onChange={change}
      />
      {favouriteAlert !== null ? <ProblemAlert text={favouriteAlert.text} signIn={favouriteAlert.signIn} /> : null}
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      <div className="actions">
        <button type="submit" aria-disabled={busy ? 'true' : undefined}>
          {SUBMIT_ADD}
        </button>
      </div>
    </form>
  );
}
