import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactElement,
} from 'react';
import {
  correctOpeningBalance,
  type Account,
  type CorrectResult,
  type LedgerDeps,
} from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { minorToMajorText } from '../money/minor-units';
import { correctFailureView, type AlertView } from './alert-view';
import { validateCorrection, type FieldErrors } from './form-model';
import {
  CANCEL_CORRECT,
  HINT_BALANCE,
  HINT_DATE,
  SUBMIT_CORRECT,
  openingDateTooFarText,
} from './messages';
import { ProblemAlert } from '../shared/ProblemAlert';

export interface CorrectOpeningBalanceFormProps {
  readonly account: Account;
  readonly deps: LedgerDeps;
  /** Escape or Cancel: the page closes the form and puts focus back on the correction control. */
  readonly onCancel: () => void;
  /** A write is about to be sent (after validation): the page empties its status region. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; the page closes the form, reloads and so on. */
  readonly onOutcome: (result: CorrectResult) => void;
}

type Field = 'balance' | 'date';

/** What the form names and acts on, fixed when it opens: never a list position (S393-02 a). */
interface Target {
  readonly id: string;
  readonly name: string;
  readonly currency: string;
  readonly balance: string;
  readonly date: string;
}

function targetOf(account: Account): Target {
  const exponent = exponentOf(account.currency);
  const base = { id: account.id, name: account.name, currency: account.currency };
  // With no opening date there is no opening balance to show: both fields start empty.
  if (account.openingDate === null || exponent === null) {
    return { ...base, balance: '', date: '' };
  }
  return {
    ...base,
    balance: minorToMajorText(account.openingBalance.minor, exponent),
    date: account.openingDate,
  };
}

/** One inline form: the opening balance and the opening date. The currency is plain text. */
export function CorrectOpeningBalanceForm(props: CorrectOpeningBalanceFormProps): ReactElement {
  const { account, deps, onCancel, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const [target] = useState<Target>(() => targetOf(account));
  const [balance, setBalance] = useState(target.balance);
  const [date, setDate] = useState(target.date);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const [focusRequest, setFocusRequest] = useState<{ readonly field: Field } | null>(null);
  const inFlight = useRef(false);
  const balanceRef = useRef<HTMLInputElement>(null);
  const dateRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    balanceRef.current?.focus();
  }, []);

  useEffect(() => {
    if (focusRequest === null) {
      return;
    }
    (focusRequest.field === 'balance' ? balanceRef : dateRef).current?.focus();
  }, [focusRequest]);

  const ids = {
    balance: `${baseId}-balance`,
    date: `${baseId}-date`,
    balanceHint: `${baseId}-balance-hint`,
    dateHint: `${baseId}-date-hint`,
    balanceError: `${baseId}-balance-error`,
    dateError: `${baseId}-date-error`,
  };

  function describedBy(field: Field): string {
    const hint = field === 'balance' ? ids.balanceHint : ids.dateHint;
    const error = field === 'balance' ? ids.balanceError : ids.dateError;
    return errors[field] !== undefined ? `${hint} ${error}` : hint;
  }

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    const validation = validateCorrection({ balance, date }, target.currency);
    if (!validation.ok) {
      setErrors(validation.errors);
      setAlert(null);
      setFocusRequest({ field: validation.first === 'balance' ? 'balance' : 'date' });
      return;
    }
    setErrors({});
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: CorrectResult;
    try {
      result = await correctOpeningBalance(target.id, validation.opening, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (result.kind === 'date-too-far') {
      // A field error next to the date, focus there, what was typed is kept.
      setErrors({ date: openingDateTooFarText(result.maxDaysAhead) });
      setFocusRequest({ field: 'date' });
    } else if (result.kind !== 'corrected') {
      setAlert(correctFailureView(result));
    }
    onOutcome(result);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  function onKeyDown(event: KeyboardEvent<HTMLElement>): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      onCancel();
    }
  }

  return (
    <form noValidate onSubmit={onSubmit} className="account-form correct-form">
      <p>Currency: {target.currency}</p>
      <div className="field">
        <label htmlFor={ids.balance}>
          New opening balance for <bdi>{target.name}</bdi>
        </label>
        <p className="hint" id={ids.balanceHint}>
          {HINT_BALANCE}
        </p>
        <input
          id={ids.balance}
          ref={balanceRef}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={balance}
          aria-invalid={errors.balance !== undefined ? 'true' : undefined}
          aria-describedby={describedBy('balance')}
          onChange={(event) => {
            setBalance(event.target.value);
          }}
          onKeyDown={onKeyDown}
        />
        {errors.balance !== undefined ? (
          <p className="field-error" id={ids.balanceError}>
            {errors.balance}
          </p>
        ) : null}
      </div>
      <div className="field">
        <label htmlFor={ids.date}>
          New opening date for <bdi>{target.name}</bdi>
        </label>
        <p className="hint" id={ids.dateHint}>
          {HINT_DATE}
        </p>
        <input
          id={ids.date}
          ref={dateRef}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          value={date}
          aria-invalid={errors.date !== undefined ? 'true' : undefined}
          aria-describedby={describedBy('date')}
          onChange={(event) => {
            setDate(event.target.value);
          }}
          onKeyDown={onKeyDown}
        />
        {errors.date !== undefined ? (
          <p className="field-error" id={ids.dateError}>
            {errors.date}
          </p>
        ) : null}
      </div>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      <div className="actions">
        <button type="submit" aria-disabled={busy ? 'true' : undefined} onKeyDown={onKeyDown}>
          {SUBMIT_CORRECT}
        </button>
        <button type="button" className="secondary" onClick={onCancel} onKeyDown={onKeyDown}>
          {CANCEL_CORRECT}
        </button>
      </div>
    </form>
  );
}
