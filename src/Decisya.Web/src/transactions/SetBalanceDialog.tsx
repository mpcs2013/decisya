import { useEffect, useId, useRef, useState, type FormEvent, type ReactElement, type SyntheticEvent } from 'react';
import {
  correctOpeningBalance,
  createBalanceAdjustment,
  type Account,
  type CorrectResult,
  type CreateBalanceAdjustmentResult,
  type LedgerDeps,
  type Money,
} from '../api/ledger';
import type { OwnRole } from '../api/tenancy';
import { ProblemAlert } from '../shared/ProblemAlert';
import { setBalanceFailureView, type AlertView, type SetBalanceAlert } from './alert-view';
import {
  CANCEL_ACTION,
  HEADING_BALANCE,
  HINT_DATE,
  LABEL_OPENING_DATE,
  LEGEND_METHOD,
  METHOD_ADJUSTMENT_EFFECT,
  METHOD_ADJUSTMENT_LABEL,
  METHOD_OPENING_LABEL,
  SET_BALANCE_TITLE_BEFORE,
  SUBMIT_SET_BALANCE,
  UNDO_PENDING_NOTE,
  labelNewBalance,
  methodOpeningEffect,
} from './messages';
import { amountText } from './register-model';
import {
  methodTwoAvailability,
  methodTwoReason,
  previewOf,
  validateSetBalance,
  type SetBalanceContext,
  type SetBalanceErrors,
  type SetBalanceField,
  type SetBalanceMethod,
  type SetBalanceValues,
} from './set-balance-model';

/** The answer of the write that was sent, with the method it was sent for: the page decides what follows. */
export type SetBalanceOutcome =
  | { readonly method: 'adjustment'; readonly result: CreateBalanceAdjustmentResult }
  | { readonly method: 'opening'; readonly result: CorrectResult };

export interface SetBalanceDialogProps {
  /** The account the page shows; its id is bound when the dialog opens. */
  readonly account: Account;
  /** The register's balance as the server last said it: the balance the person sees (A2). */
  readonly current: Money;
  /** The caller's own role: a display hint, never the control. */
  readonly role: 'unknown' | OwnRole;
  /** The page holds a pending deletion: undoing it will change the balance again (Q5). */
  readonly hasPendingUndo: boolean;
  /** The person's local date, YYYY-MM-DD: the prefill of the opening date, read once when the dialog opens (Q7). */
  readonly localDate: string;
  readonly deps: LedgerDeps;
  /** Escape or Cancel: nothing is sent; the page puts focus back on the "Set balance" control. */
  readonly onCancel: () => void;
  /** A write is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; the page closes the dialog or keeps it open. */
  readonly onOutcome: (outcome: SetBalanceOutcome) => void;
}

/**
 * The set-balance dialog: a native modal. The new balance is typed in major units in the account's
 * own currency (never a currency control); no method is chosen for the person (A4). Method 2 is a
 * disabled choice, with its reason as text, unless the caller is the owner and the account holds no
 * transaction. Refusals keep what was typed and keep the dialog open.
 */
export function SetBalanceDialog(props: SetBalanceDialogProps): ReactElement {
  const { account, current, role, hasPendingUndo, localDate, deps, onCancel, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const titleId = `${baseId}-title`;
  const currentId = `${baseId}-current`;
  const ids = {
    balance: `${baseId}-balance`,
    method: `${baseId}-method`,
    adjustment: `${baseId}-method-adjustment`,
    adjustmentEffect: `${baseId}-method-adjustment-effect`,
    opening: `${baseId}-method-opening`,
    openingEffect: `${baseId}-method-opening-effect`,
    openingReason: `${baseId}-method-opening-reason`,
    date: `${baseId}-date`,
    dateHint: `${baseId}-date-hint`,
    pending: `${baseId}-pending`,
  };
  const errorId = (field: SetBalanceField): string => `${baseId}-${field}-error`;
  const dialogRef = useRef<HTMLDialogElement>(null);
  const balanceRef = useRef<HTMLInputElement>(null);
  const methodRef = useRef<HTMLInputElement>(null);
  const dateRef = useRef<HTMLInputElement>(null);
  const inFlight = useRef(false);
  const [values, setValues] = useState<SetBalanceValues>(() => ({ balance: '', method: null, date: localDate }));
  const [errors, setErrors] = useState<SetBalanceErrors>({});
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);

  // Everything below is read from the props of this render: the balance and the account are the
  // reloaded ones after a refusal that asked the page to read again.
  const methodTwo = methodTwoAvailability(role, account.holdsTransaction);
  const reason = methodTwoReason(methodTwo);
  const context: SetBalanceContext = {
    currency: account.currency,
    current,
    openingDate: account.openingDate,
    methodTwo,
  };
  const preview = previewOf(values, context);
  const needsDate = values.method === 'opening' && account.openingDate === null;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog !== null && !dialog.open) {
      dialog.showModal();
    }
    balanceRef.current?.focus();
  }, []);

  function focusField(field: SetBalanceField): void {
    const target = field === 'balance' ? balanceRef : field === 'date' ? dateRef : methodRef;
    target.current?.focus();
  }

  function change(next: SetBalanceValues): void {
    // A field that was edited no longer shows the error it had.
    setErrors((previous) => {
      const copy: { -readonly [K in SetBalanceField]?: string } = { ...previous };
      if (next.method !== values.method) {
        delete copy.method;
      }
      if (next.balance !== values.balance) {
        delete copy.balance;
      }
      if (next.date !== values.date) {
        delete copy.date;
      }
      return copy;
    });
    setValues(next);
  }

  function choose(method: SetBalanceMethod): void {
    change({ ...values, method });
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

  function show(failure: SetBalanceAlert): void {
    if (failure.place === 'dialog') {
      setAlert({ text: failure.text, signIn: failure.signIn });
      return;
    }
    setAlert(null);
    const next: { -readonly [K in SetBalanceField]?: string } = {};
    next[failure.place] = failure.text;
    setErrors(next);
    focusField(failure.place);
  }

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    const validation = validateSetBalance(values, context);
    if (!validation.ok) {
      setErrors(validation.errors);
      setAlert(null);
      focusField(validation.first);
      return;
    }
    setErrors({});
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    const { request } = validation;
    const openingAvailable = methodTwo === 'available';
    let outcome: SetBalanceOutcome;
    try {
      outcome =
        request.method === 'adjustment'
          ? {
              method: 'adjustment',
              result: await createBalanceAdjustment(
                account.id,
                { newBalance: request.newBalance, expectedBalance: request.expectedBalance },
                deps,
              ),
            }
          : { method: 'opening', result: await correctOpeningBalance(account.id, request.opening, deps) };
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (outcome.method === 'adjustment') {
      if (outcome.result.kind !== 'adjusted') {
        show(setBalanceFailureView(outcome.result, 'adjustment', openingAvailable));
      }
    } else if (outcome.result.kind !== 'corrected') {
      show(setBalanceFailureView(outcome.result, 'opening', openingAvailable));
    }
    onOutcome(outcome);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  const fieldError = (field: SetBalanceField): ReactElement | null => {
    const text = errors[field];
    return text === undefined ? null : (
      <p className="field-error" id={errorId(field)}>
        {text}
      </p>
    );
  };
  const describedBy = (field: SetBalanceField, hint?: string): string | undefined => {
    const parts: string[] = [];
    if (hint !== undefined) {
      parts.push(hint);
    }
    if (errors[field] !== undefined) {
      parts.push(errorId(field));
    }
    return parts.length === 0 ? undefined : parts.join(' ');
  };
  const invalid = (field: SetBalanceField): 'true' | undefined => (errors[field] !== undefined ? 'true' : undefined);
  // The group is described by the reason an option is unavailable and by its own error, so both are
  // read when the group is entered.
  const groupDescribedBy = [reason !== null ? ids.openingReason : null, errors.method !== undefined ? errorId('method') : null]
    .filter((part): part is string => part !== null)
    .join(' ');

  return (
    <dialog
      ref={dialogRef}
      className="confirm-dialog edit-dialog"
      aria-labelledby={titleId}
      aria-describedby={currentId}
      onCancel={onDialogCancel}
    >
      <h2 id={titleId}>
        {SET_BALANCE_TITLE_BEFORE}
        <bdi>{account.name}</bdi>
      </h2>
      <p id={currentId} className="dialog-balance">
        {HEADING_BALANCE}
        {amountText(current)}
      </p>
      {hasPendingUndo ? (
        <p className="hint" id={ids.pending}>
          {UNDO_PENDING_NOTE}
        </p>
      ) : null}
      <form noValidate onSubmit={onSubmit} className="account-form">
        <div className="field">
          <label htmlFor={ids.balance}>{labelNewBalance(account.currency)}</label>
          <input
            id={ids.balance}
            ref={balanceRef}
            type="text"
            inputMode="decimal"
            autoComplete="off"
            value={values.balance}
            aria-invalid={invalid('balance')}
            aria-describedby={describedBy('balance')}
            onChange={(event) => {
              change({ ...values, balance: event.target.value });
            }}
          />
          {fieldError('balance')}
        </div>

        <fieldset className="choice" aria-describedby={groupDescribedBy === '' ? undefined : groupDescribedBy}>
          <legend>{LEGEND_METHOD}</legend>
          <div className="choice-options method-options">
            <div className="method-option">
              <input
                id={ids.adjustment}
                ref={methodRef}
                type="radio"
                name={ids.method}
                value="adjustment"
                autoComplete="off"
                checked={values.method === 'adjustment'}
                aria-describedby={ids.adjustmentEffect}
                onChange={() => {
                  choose('adjustment');
                }}
              />
              <label htmlFor={ids.adjustment}>{METHOD_ADJUSTMENT_LABEL}</label>
              <p className="hint" id={ids.adjustmentEffect}>
                {METHOD_ADJUSTMENT_EFFECT}
              </p>
            </div>
            <div className="method-option">
              <input
                id={ids.opening}
                type="radio"
                name={ids.method}
                value="opening"
                autoComplete="off"
                checked={values.method === 'opening'}
                disabled={reason !== null}
                aria-describedby={reason === null ? ids.openingEffect : `${ids.openingEffect} ${ids.openingReason}`}
                onChange={() => {
                  choose('opening');
                }}
              />
              <label htmlFor={ids.opening}>{METHOD_OPENING_LABEL}</label>
              <p className="hint" id={ids.openingEffect}>
                {methodOpeningEffect(account.openingDate !== null)}
              </p>
              {reason !== null ? (
                <p className="hint" id={ids.openingReason}>
                  {reason}
                </p>
              ) : null}
            </div>
          </div>
          {fieldError('method')}
        </fieldset>

        {needsDate ? (
          <div className="field">
            <label htmlFor={ids.date}>{LABEL_OPENING_DATE}</label>
            <p className="hint" id={ids.dateHint}>
              {HINT_DATE}
            </p>
            <input
              id={ids.date}
              ref={dateRef}
              type="text"
              inputMode="numeric"
              autoComplete="off"
              value={values.date}
              aria-invalid={invalid('date')}
              aria-describedby={describedBy('date', ids.dateHint)}
              onChange={(event) => {
                change({ ...values, date: event.target.value });
              }}
            />
            {fieldError('date')}
          </div>
        ) : null}

        {/* Always in the DOM, so that a sentence added later is announced (polite). Display only. */}
        <div role="status" className="status-message">
          {/* One new paragraph per sentence, so a change of the sentence is announced as a new message. */}
          {preview === null ? null : <p key={preview}>{preview}</p>}
        </div>

        {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
        <div className="actions">
          <button type="button" className="secondary" onClick={cancel}>
            {CANCEL_ACTION}
          </button>
          <button type="submit" aria-disabled={busy ? 'true' : undefined}>
            {SUBMIT_SET_BALANCE}
          </button>
        </div>
      </form>
    </dialog>
  );
}
