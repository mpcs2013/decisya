import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactElement,
} from 'react';
import { renameAccount, type Account, type LedgerDeps, type RenameResult } from '../api/ledger';
import { renameFailureView, type AlertView } from './alert-view';
import { validateRename } from './form-model';
import { CANCEL_RENAME, SUBMIT_RENAME } from './messages';
import { ProblemAlert } from '../shared/ProblemAlert';

export interface RenameAccountFormProps {
  readonly account: Account;
  readonly deps: LedgerDeps;
  /** Escape or Cancel: the page closes the form and puts focus back on the rename control. */
  readonly onCancel: () => void;
  /** A write is about to be sent (after validation): the page empties its status region. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; the page closes the form, reloads and so on. */
  readonly onOutcome: (result: RenameResult) => void;
}

/** One inline form: the name field only. The currency is plain text in the list item. */
export function RenameAccountForm(props: RenameAccountFormProps): ReactElement {
  const { account, deps, onCancel, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const inputId = `${baseId}-name`;
  const errorId = `${baseId}-error`;
  const [name, setName] = useState(account.name);
  const [error, setError] = useState<string | null>(null);
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const inFlight = useRef(false);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    const validation = validateRename(name);
    if (!validation.ok) {
      setError(validation.error);
      setAlert(null);
      inputRef.current?.focus();
      return;
    }
    setError(null);
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: RenameResult;
    try {
      result = await renameAccount(account.id, validation.name, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (result.kind !== 'renamed') {
      setAlert(renameFailureView(result));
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
    <form noValidate onSubmit={onSubmit} className="account-form rename-form">
      <div className="field">
        <label htmlFor={inputId}>
          New name for <bdi>{account.name}</bdi>
        </label>
        <input
          id={inputId}
          ref={inputRef}
          type="text"
          autoComplete="off"
          value={name}
          aria-invalid={error !== null ? 'true' : undefined}
          aria-describedby={error !== null ? errorId : undefined}
          onChange={(event) => {
            setName(event.target.value);
          }}
          onKeyDown={onKeyDown}
        />
        {error !== null ? (
          <p className="field-error" id={errorId}>
            {error}
          </p>
        ) : null}
      </div>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      <div className="actions">
        <button
          type="submit"
          aria-disabled={busy ? 'true' : undefined}
          onKeyDown={onKeyDown}
        >
          {SUBMIT_RENAME}
        </button>
        <button type="button" className="secondary" onClick={onCancel} onKeyDown={onKeyDown}>
          {CANCEL_RENAME}
        </button>
      </div>
    </form>
  );
}
