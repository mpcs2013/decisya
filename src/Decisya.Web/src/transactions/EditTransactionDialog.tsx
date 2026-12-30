import { useEffect, useId, useRef, useState, type FormEvent, type ReactElement, type SyntheticEvent } from 'react';
import {
  editBalanceAdjustment,
  editTransaction,
  getTransaction,
  type Account,
  type EditTransactionResult,
  type LedgerDeps,
  type Transaction,
  type TransactionLine,
} from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { minorToMajorText } from '../money/minor-units';
import { isolatedText } from '../shared/isolated-text';
import { ProblemAlert } from '../shared/ProblemAlert';
import { editFailureView, favouriteFailureView, type AlertView } from './alert-view';
import type { FavouriteHooks } from './CategoryFields';
import { focusField, TransactionFields, useFieldRefs } from './TransactionFields';
import {
  choiceOf,
  hasMissing,
  heldChoice,
  withoutFavouriteGone,
  type CategoryChoice,
  type CategoryListState,
} from './category-model';
import {
  validateAdjustmentEdit,
  validateAmount,
  validateTransaction,
  type FieldErrors,
  type TransactionValues,
} from './form-model';
import {
  CANCEL_ACTION,
  CATEGORY_STALE,
  FAVOURITE_GONE,
  HEADING_EDIT,
  HEADING_EDIT_ADJUSTMENT,
  LABEL_ACCOUNT,
  RELOAD_LATEST,
  SUBMIT_SAVE,
  moveSentence,
} from './messages';

export interface EditTransactionDialogProps {
  /** The line as it was when "Edit" was activated: its id and version are bound here (S393-02). */
  readonly line: TransactionLine;
  /** Every account of the space, for the move control. */
  readonly accounts: readonly Account[];
  /** The account the page shows: the line sits on it now. */
  readonly currentAccountId: string;
  readonly deps: LedgerDeps;
  /** The category list the page holds. */
  readonly categories: CategoryListState;
  /** The page's one way to read the list again. */
  readonly refreshCategories: () => Promise<CategoryListState>;
  /** Escape or Cancel: nothing is sent;the page puts focus back on that line's Edit button. */
  readonly onCancel: () => void;
  /** A write is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server, with the account the line was sent to; the page closes the dialog or not. */
  readonly onOutcome: (result: EditTransactionResult, destination: Account) => void;
}

function valuesOf(transaction: Transaction): TransactionValues {
  const exponent = exponentOf(transaction.amount.currency);
  return {
    date: transaction.date,
    direction: transaction.direction,
    amount:
      exponent === null ? String(transaction.amount.minor) : minorToMajorText(transaction.amount.minor, exponent),
    // A balance adjustment has neither a payee nor a note; its form has no such fields (A16).
    payee: transaction.payee ?? '',
    note: transaction.note ?? '',
    // The choice of the transaction as read, also after "reload latest": a save sends it back.
    categoryId: transaction.categoryId,
    subcategoryId: transaction.subcategoryId,
  };
}

/** An option label is plain text and cannot hold an element: the name goes through isolatedText (T417-02). */
function optionLabel(account: Account, current: boolean): string {
  return `${isolatedText(account.name)} (${account.currency})${current ? ', current' : ''}`;
}

/**
 * The edit dialog: a native modal with the stored values, the same fields as the add form, and an
 * account control that moves the line. The id and the version are bound when it opens. A move to an
 * account in another currency says so before saving; the typed amount is never converted.
 */
export function EditTransactionDialog(props: EditTransactionDialogProps): ReactElement {
  const { line, accounts, currentAccountId, deps, onCancel, onSubmitStart, onOutcome } = props;
  const { categories, refreshCategories } = props;
  const baseId = useId();
  const titleId = `${baseId}-title`;
  const accountId = `${baseId}-account`;
  const dialogRef = useRef<HTMLDialogElement>(null);
  const refs = useFieldRefs();
  const inFlight = useRef(false);
  const [version, setVersion] = useState(line.version);
  const [values, setValues] = useState<TransactionValues>(() => ({
    ...valuesOf(line),
    ...heldChoice(categories, line, line),
  }));
  // The stored choice of the transaction as read: what is held while there is no category list.
  const [stored, setStored] = useState<CategoryChoice>(() => choiceOf(line));
  const [seenCategories, setSeenCategories] = useState(categories);
  const [selected, setSelected] = useState(currentAccountId);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [conflict, setConflict] = useState(false);
  const [moveNote, setMoveNote] = useState('');
  const [busy, setBusy] = useState(false);
  /** What the last star toggle's failure said (#463), apart from a version conflict's alert. */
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

  const source =accounts.find((account) => account.id === currentAccountId);
  const destination = accounts.find((account) => account.id === selected) ?? source;
  const sourceCurrency = source?.currency ?? line.amount.currency;
  // The currency is read from the account selected now, never from an earlier parse (A1).
  const currency = destination?.currency ?? sourceCurrency;
  const others = accounts.filter((account) => account.id !== currentAccountId);

  // Whenever the list changes, the choice goes through it (#461 D3).
  if (seenCategories !== categories) {
    setSeenCategories(categories);
    setValues((previous) => ({ ...previous, ...heldChoice(categories, previous, stored) }));
  }

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog !== null && !dialog.open) {
      dialog.showModal();
    }
    refs.date.current?.focus();
  }, [refs]);

  /** The live sentence: said when the selection changes (and when the amount is left), not per keystroke. */
  function noteFor(targetCurrency: string, typed: string): string {
    return targetCurrency === sourceCurrency ? '' : moveSentence(targetCurrency, typed.trim(), sourceCurrency);
  }

  function recheckAmount(text: string, targetCurrency: string): void {
    setErrors((previous) => {
      const next: { -readonly [K in keyof FieldErrors]?: string } = { ...previous };
      const message = text.trim() === '' ? null : validateAmount(text, targetCurrency);
      if (message === null) {
        delete next.amount;
      } else {
        next.amount = message;
      }
      return next;
    });
  }

  function changeAccount(id: string): void {
    const next = accounts.find((account) => account.id === id);
    if (next === undefined) {
      return;
    }
    setSelected(id);
    setMoveNote(noteFor(next.currency, values.amount));
    recheckAmount(values.amount, next.currency);
  }

  function cancel(): void {
    if (!inFlight.current) {
      onCancel();
    }
  }

  function onDialogCancel(event: SyntheticEvent<HTMLDialogElement>): void {
    event.preventDefault();
    cancel();
  }

  async function reloadLatest(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    inFlight.current = true;
    setBusy(true);
    let result: Awaited<ReturnType<typeof getTransaction>>;
    let held = categories;
    try {
      result = await getTransaction(line.id, deps);
      // At most one more read of the list per activation, only for a choice it does not hold, and
      // before that choice is corrected: another member's fresh assignment is kept (S461-02).
      if (result.kind === 'ok' && held.kind === 'ready' && hasMissing([result.transaction], held.list)) {
        held = await refreshCategories();
      }
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (result.kind === 'ok') {
      const latest = result.transaction;
      const latestAccount = accounts.find((account) => account.id === latest.accountId) ?? source;
      setVersion(latest.version);
      setStored(choiceOf(latest));
      setValues({ ...valuesOf(latest), ...heldChoice(held, latest, latest) });
      setSelected(latestAccount?.id ?? currentAccountId);
      setMoveNote('');
      setErrors({});
      setAlert(null);
      setConflict(false);
      focusField(refs, 'date');
    } else if (result.kind === 'not-found') {
      if (destination !== undefined) {
        onOutcome({ kind: 'not-found' }, destination);
      }
    } else {
      setAlert(editFailureView(result));
    }
  }

  async function submit(): Promise<void> {
    if (inFlight.current || destination === undefined) {
      return;
    }
    // One route per kind (A17): the line's kind decides which form rules and which call apply.
    const target = { accountId: destination.id, currency };
    let send: () => Promise<EditTransactionResult>;
    if (line.kind === 'balanceAdjustment') {
      const validation = validateAdjustmentEdit(values, target);
      if (!validation.ok) {
        setErrors(validation.errors);
        setAlert(null);
        focusField(refs, validation.first);
        return;
      }
      send = () => editBalanceAdjustment(line.id, version, validation.input, deps);
    } else {
      const validation = validateTransaction(values, target);
      if (!validation.ok) {
        setErrors(validation.errors);
        setAlert(null);
        focusField(refs, validation.first);
        return;
      }
      send = () => editTransaction(line.id, version, validation.input, deps);
    }
    setErrors({});
    setAlert(null);
    setFavouriteAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: EditTransactionResult;
    // Read again while the form is still busy, so nothing is sent before the choice is corrected.
    let reread: CategoryListState | null = null;
    try {
      result = await send();
      if (result.kind === 'category-unavailable') {
        reread = await refreshCategories();
      }
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (reread !== null) {
      const next = reread;
      setValues((previous) => ({ ...previous, ...heldChoice(next, previous, stored) }));
      if (next.kind === 'ready') {
        setErrors({ category: CATEGORY_STALE });
        focusField(refs, 'category');
      } else {
        setAlert({ text: CATEGORY_STALE, signIn: false });
      }
    } else if (result.kind === 'changed') {
      setConflict(true);
      setAlert(editFailureView(result));
    } else if (result.kind === 'currency-mismatch' || result.kind === 'balance-out-of-range') {
      setErrors({ amount: editFailureView(result).text });
      focusField(refs, 'amount');
    } else if (result.kind !== 'saved') {
      setAlert(editFailureView(result));
    }
    onOutcome(result, destination);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  return (
    <dialog
      ref={dialogRef}
      className="confirm-dialog edit-dialog"
      aria-labelledby={titleId}
      onCancel={onDialogCancel}
    >
      <h2 id={titleId}>{line.kind === 'balanceAdjustment' ? HEADING_EDIT_ADJUSTMENT : HEADING_EDIT}</h2>
      <form noValidate onSubmit={onSubmit} className="account-form">
        <TransactionFields
          kind={line.kind}
          idPrefix={baseId}
          values={values}
          errors={errors}
          currency={currency}
          refs={refs}
          categories={categories}
          favourites={favourites}
          onChange={(next) => {
            setValues(next);
            if (errors.amount !== undefined && next.amount !== values.amount) {
              recheckAmount(next.amount, currency);
            }
          }}
        />

        <div className="field">
          <label htmlFor={accountId}>{LABEL_ACCOUNT}</label>
          <select
            id={accountId}
            value={selected}
            onChange={(event) => {
              changeAccount(event.target.value);
            }}
            onBlur={() => {
              // The sentence reads the typed amount again when the person leaves the control.
              setMoveNote(noteFor(currency, values.amount));
            }}
          >
            {source !== undefined ? (
              <option key={source.id} value={source.id}>
                {optionLabel(source, true)}
              </option>
            ) : null}
            {others.map((account) => (
              <option key={account.id} value={account.id}>
                {optionLabel(account, false)}
              </option>
            ))}
          </select>
        </div>
        {/* Always in the DOM so that a sentence added later is announced (polite). */}
        <div role="status" className="status-message">
          {moveNote === '' ? null : <p>{moveNote}</p>}
        </div>

        {conflict ? (
          <div className="actions">
            <button
              type="button"
              className="secondary"
              aria-disabled={busy ? 'true' : undefined}
              onClick={() => {
                void reloadLatest();
              }}
            >
              {RELOAD_LATEST}
            </button>
          </div>
        ) : null}
        {favouriteAlert !== null ? <ProblemAlert text={favouriteAlert.text} signIn={favouriteAlert.signIn} /> : null}
        {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
        <div className="actions">
          <button type="button" className="secondary" onClick={cancel}>
            {CANCEL_ACTION}
          </button>
          <button type="submit" aria-disabled={busy ? 'true' : undefined}>
            {SUBMIT_SAVE}
          </button>
        </div>
      </form>
    </dialog>
  );
}
