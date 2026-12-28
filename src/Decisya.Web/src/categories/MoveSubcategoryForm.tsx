import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactElement,
} from 'react';
import type { Category, Subcategory } from '../api/ledger';
import { isolatedText } from '../shared/isolated-text';
import { ProblemAlert } from '../shared/ProblemAlert';
import { fieldRefusalText, isFieldRefusal, writeFailureView, type AlertView } from './alert-view';
import type { EntryOutcome } from './category-model';
import {
  CANCEL_ACTION,
  LABEL_MOVE_AFTER,
  LABEL_MOVE_BEFORE,
  NO_MOVE_TARGET,
  SUBMIT_MOVE,
} from './messages';

export interface MoveSubcategoryFormProps {
  readonly subcategory: Subcategory;
  /** The other categories, in the server's order. */
  readonly targets: readonly Category[];
  readonly send: (targetId: string) => Promise<EntryOutcome>;
  readonly onSubmitStart: () => void;
  readonly onOutcome: (outcome: EntryOutcome) => void;
  /** Escape or Cancel: nothing is sent. */
  readonly onCancel: () => void;
}

/** The inline move control. With nowhere to go it says so, offers only Cancel and sends nothing. */
export function MoveSubcategoryForm(props: MoveSubcategoryFormProps): ReactElement {
  const { subcategory, targets, send, onSubmitStart, onOutcome, onCancel } = props;
  const baseId = useId();
  const selectId = `${baseId}-target`;
  const errorId = `${baseId}-error`;
  const noneId = `${baseId}-none`;
  const [selected, setSelected] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [busy, setBusy] = useState(false);
  const inFlight = useRef(false);
  const selectRef = useRef<HTMLSelectElement>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const chosen = targets.some((target) => target.id === selected) ? selected : (targets[0]?.id ?? '');

  useEffect(() => {
    (selectRef.current ?? cancelRef.current)?.focus();
  }, []);

  async function submit(): Promise<void> {
    if (inFlight.current || chosen === '') {
      return;
    }
    setError(null);
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let outcome: EntryOutcome;
    try {
      outcome = await send(chosen);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (isFieldRefusal(outcome)) {
      setError(fieldRefusalText(outcome));
      selectRef.current?.focus();
    } else if (outcome.kind !== 'done' && outcome.kind !== 'not-found') {
      setAlert(writeFailureView(outcome));
    }
    onOutcome(outcome);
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

  const cancel = (
    <button
      type="button"
      className="secondary"
      ref={cancelRef}
      aria-describedby={targets.length === 0 ? noneId : undefined}
      onClick={onCancel}
      onKeyDown={onKeyDown}
    >
      {CANCEL_ACTION}
    </button>
  );

  if (targets.length === 0) {
    return (
      <div className="account-form category-form">
        <p id={noneId}>{NO_MOVE_TARGET}</p>
        <div className="actions">{cancel}</div>
      </div>
    );
  }

  return (
    <form noValidate onSubmit={onSubmit} className="account-form category-form">
      <div className="field">
        <label htmlFor={selectId}>
          {LABEL_MOVE_BEFORE}
          <bdi>{subcategory.name}</bdi>
          {LABEL_MOVE_AFTER}
        </label>
        <select
          id={selectId}
          ref={selectRef}
          value={chosen}
          aria-invalid={error !== null ? 'true' : undefined}
          aria-describedby={error !== null ? errorId : undefined}
          onChange={(event) => {
            setSelected(event.target.value);
          }}
          onKeyDown={onKeyDown}
        >
          {targets.map((target) => (
            <option key={target.id} value={target.id}>
              {isolatedText(target.name)}
            </option>
          ))}
        </select>
        {error !== null ? (
          <p className="field-error" id={errorId}>
            {error}
          </p>
        ) : null}
      </div>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      <div className="actions">
        <button type="submit" aria-disabled={busy ? 'true' : undefined} onKeyDown={onKeyDown}>
          {SUBMIT_MOVE}
        </button>
        {cancel}
      </div>
    </form>
  );
}
