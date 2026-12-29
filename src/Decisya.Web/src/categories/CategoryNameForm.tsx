import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactElement,
  type ReactNode,
} from 'react';
import { ProblemAlert } from '../shared/ProblemAlert';
import { fieldRefusalText, isFieldRefusal, writeFailureView, type AlertView } from './alert-view';
import type { EntryOutcome } from './category-model';
import { CANCEL_ACTION } from './messages';

export interface CategoryNameFormProps {
  readonly label: ReactNode;
  readonly submitLabel: string;
  readonly initialName: string;
  /** The write; the name goes exactly as typed and the server decides. */
  readonly send: (name: string) => Promise<EntryOutcome>;
  /** A write is about to be sent: the page empties its status region. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server, so the page can read the list again and move focus. */
  readonly onOutcome: (outcome: EntryOutcome) => void;
  /** Set for an inline form: it takes focus when it opens, and Escape or Cancel closes it. */
  readonly onCancel?: () => void;
}

/** One name field, used to add a category, to add a sub-category and to rename either. */
export function CategoryNameForm(props: CategoryNameFormProps): ReactElement {
  const { label, submitLabel, initialName, send, onSubmitStart, onOutcome, onCancel } = props;
  const baseId = useId();
  const inputId = `${baseId}-name`;
  const errorId = `${baseId}-error`;
  const [name, setName] = useState(initialName);
  const [error, setError] = useState<string | null>(null);
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const inFlight = useRef(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const inline = onCancel !== undefined;

  useEffect(() => {
    if (inline) {
      inputRef.current?.focus();
    }
  }, [inline]);

  async function submit(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    setError(null);
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let outcome: EntryOutcome;
    try {
      outcome = await send(name);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (isFieldRefusal(outcome)) {
      setError(fieldRefusalText(outcome));
      inputRef.current?.focus();
    } else if (outcome.kind === 'done') {
      setName(initialName);
    } else if (outcome.kind !== 'not-found') {
      setAlert(writeFailureView(outcome));
    }
    onOutcome(outcome);
  }

  function onSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    void submit();
  }

  function onKeyDown(event: KeyboardEvent<HTMLElement>): void {
    if (event.key === 'Escape' && onCancel !== undefined) {
      event.preventDefault();
      onCancel();
    }
  }

  return (
    <form noValidate onSubmit={onSubmit} className="account-form category-form">
      <div className="field">
        <label htmlFor={inputId}>{label}</label>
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
        <button type="submit" aria-disabled={busy ? 'true' : undefined} onKeyDown={onKeyDown}>
          {submitLabel}
        </button>
        {onCancel !== undefined ? (
          <button type="button" className="secondary" onClick={onCancel} onKeyDown={onKeyDown}>
            {CANCEL_ACTION}
          </button>
        ) : null}
      </div>
    </form>
  );
}
