import { useEffect, useId, useRef, useState, type FormEvent, type ReactElement } from 'react';
import { createAccount, type CreateResult, type LedgerDeps } from '../api/ledger';
import { CURRENCY_CODES, currencyLabel } from '../money/currencies';
import { createFailureView, type AlertView } from './alert-view';
import { validateBalance, validateCreate, type FieldErrors, type FieldName } from './form-model';
import {
  CURRENCY_PLACEHOLDER,
  HINT_BALANCE,
  HINT_CURRENCY,
  HINT_DATE,
  LABEL_BALANCE,
  LABEL_CURRENCY,
  LABEL_DATE,
  LABEL_NAME,
  SUBMIT_CREATE,
  openingDateTooFarText,
} from './messages';
import { ProblemAlert } from '../shared/ProblemAlert';

interface Values {
  readonly name: string;
  readonly currency: string;
  readonly balance: string;
  readonly date: string;
}

const EMPTY_VALUES: Values = { name: '', currency: '', balance: '', date: '' };

export interface CreateAccountFormProps {
  readonly deps: LedgerDeps;
  /** A write is about to be sent (after validation): the page empties its status region. */
  readonly onSubmitStart: () => void;
  /** Called with every answer of the server so the page can reload, re-read the role, and so on. */
  readonly onOutcome: (result: CreateResult) => void;
}

/** Name, currency, opening balance and opening date. Exactly these four fields (G1 Story 2). */
export function CreateAccountForm(props: CreateAccountFormProps): ReactElement {
  const { deps, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const [values, setValues] = useState<Values>(EMPTY_VALUES);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const [focusRequest, setFocusRequest] = useState<{ readonly field: FieldName } | null>(null);
  const inFlight = useRef(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const currencyRef = useRef<HTMLSelectElement>(null);
  const balanceRef = useRef<HTMLInputElement>(null);
  const dateRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (focusRequest === null) {
      return;
    }
    const target = {
      name: nameRef,
      currency: currencyRef,
      balance: balanceRef,
      date: dateRef,
    }[focusRequest.field];
    target.current?.focus();
  }, [focusRequest]);

  const ids = {
    name: `${baseId}-name`,
    currency: `${baseId}-currency`,
    balance: `${baseId}-balance`,
    date: `${baseId}-date`,
  };
  const errorIds = {
    name: `${baseId}-name-error`,
    currency: `${baseId}-currency-error`,
    balance: `${baseId}-balance-error`,
    date: `${baseId}-date-error`,
  };
  const hintIds = {
    currency: `${baseId}-currency-hint`,
    balance: `${baseId}-balance-hint`,
    date: `${baseId}-date-hint`,
  };

  function describedBy(field: FieldName): string | undefined {
    const parts: string[] = [];
    if (field === 'currency') {
      parts.push(hintIds.currency);
    }
    if (field === 'balance') {
      parts.push(hintIds.balance);
    }
    if (field === 'date') {
      parts.push(hintIds.date);
    }
    if (errors[field] !== undefined) {
      parts.push(errorIds[field]);
    }
    return parts.length === 0 ? undefined : parts.join(' ');
  }

  function invalid(field: FieldName): 'true' | undefined {
    return errors[field] !== undefined ? 'true' : undefined;
  }

  function changeCurrency(currency: string): void {
    setValues((previous) => ({ ...previous, currency }));
    // The typed amount is checked again at once against the new currency (G1 Story 2a).
    if (values.balance.trim() !== '') {
      const message = validateBalance(values.balance, currency);
      setErrors((previous) => {
        const next: { -readonly [K in FieldName]?: string } = { ...previous };
        if (message === null) {
          delete next.balance;
        } else {
          next.balance = message;
        }
        return next;
      });
    }
  }

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    // The amount is converted again here, from the typed text and this currency.
    const validation = validateCreate(values);
    if (!validation.ok) {
      setErrors(validation.errors);
      setAlert(null);
      setFocusRequest({ field: validation.first });
      return;
    }
    setErrors({});
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: CreateResult;
    try {
      result = await createAccount(validation.input, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (result.kind === 'created') {
      setValues(EMPTY_VALUES);
    } else if (result.kind === 'date-too-far') {
      // A field error, not an alert: next to the date, focus there, what was typed is kept.
      setErrors({ date: openingDateTooFarText(result.maxDaysAhead) });
      setFocusRequest({ field: 'date' });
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
      <div className="field">
        <label htmlFor={ids.name}>{LABEL_NAME}</label>
        <input
          id={ids.name}
          ref={nameRef}
          type="text"
          autoComplete="off"
          value={values.name}
          aria-invalid={invalid('name')}
          aria-describedby={describedBy('name')}
          onChange={(event) => {
            setValues({ ...values, name: event.target.value });
          }}
        />
        {errors.name !== undefined ? (
          <p className="field-error" id={errorIds.name}>
            {errors.name}
          </p>
        ) : null}
      </div>

      <div className="field">
        <label htmlFor={ids.currency}>{LABEL_CURRENCY}</label>
        <p className="hint" id={hintIds.currency}>
          {HINT_CURRENCY}
        </p>
        <select
          id={ids.currency}
          ref={currencyRef}
          value={values.currency}
          aria-invalid={invalid('currency')}
          aria-describedby={describedBy('currency')}
          onChange={(event) => {
            changeCurrency(event.target.value);
          }}
        >
          <option value="">{CURRENCY_PLACEHOLDER}</option>
          {CURRENCY_CODES.map((code) => (
            <option key={code} value={code}>
              {currencyLabel(code)}
            </option>
          ))}
        </select>
        {errors.currency !== undefined ? (
          <p className="field-error" id={errorIds.currency}>
            {errors.currency}
          </p>
        ) : null}
      </div>

      <div className="field">
        <label htmlFor={ids.balance}>{LABEL_BALANCE}</label>
        <p className="hint" id={hintIds.balance}>
          {HINT_BALANCE}
        </p>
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
            setValues({ ...values, balance: event.target.value });
          }}
        />
        {errors.balance !== undefined ? (
          <p className="field-error" id={errorIds.balance}>
            {errors.balance}
          </p>
        ) : null}
      </div>

      <div className="field">
        <label htmlFor={ids.date}>{LABEL_DATE}</label>
        <p className="hint" id={hintIds.date}>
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
          aria-describedby={describedBy('date')}
          onChange={(event) => {
            setValues({ ...values, date: event.target.value });
          }}
        />
        {errors.date !== undefined ? (
          <p className="field-error" id={errorIds.date}>
            {errors.date}
          </p>
        ) : null}
      </div>

      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}

      <button type="submit" aria-disabled={busy ? 'true' : undefined}>
        {SUBMIT_CREATE}
      </button>
    </form>
  );
}
