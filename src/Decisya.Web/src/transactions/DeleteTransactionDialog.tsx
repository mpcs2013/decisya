import { useEffect, useId, useRef, useState, type ReactElement, type SyntheticEvent } from 'react';
import { ProblemAlert } from '../shared/ProblemAlert';
import { deleteTransaction, type DeleteTransactionResult, type LedgerDeps } from '../api/ledger';
import { deleteFailureView, type AlertView } from './alert-view';
import {
  CANCEL_ACTION,
  CONFIRM_DELETE,
  DELETE_DESCRIPTION_TAIL,
  DELETE_TITLE,
} from './messages';
import { TransactionSubject } from './TransactionSubject';
import type { UndoSubject } from './undo-model';

/** The transaction the dialog names and deletes, fixed when "Delete" was activated (S393-02). */
export interface DeleteTarget {
  readonly id: string;
  readonly subject: UndoSubject;
}

export interface DeleteTransactionDialogProps {
  readonly target: DeleteTarget;
  readonly deps: LedgerDeps;
  /** The page-clock reading, taken as the request is sent: the countdown starts from it (D4). */
  readonly now: () => number;
  /** Escape or Cancel: no request is sent; the page puts focus back on that line's Delete button. */
  readonly onCancel: () => void;
  /** A write is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server, with the instant the request was sent; the page closes the dialog or not. */
  readonly onOutcome: (result: DeleteTransactionResult, sentAt: number) => void;
}

/**
 * The delete confirmation: a native modal dialog. showModal() makes the rest of the page inert, so
 * focus stays inside it with no trap of our own. Initial focus is on Cancel, never on the confirm
 * button. The request uses the id bound in `target`, never a list position or a lookup. This
 * dialog's confirm handler is the only place that sends a deletion (M417-03 a).
 */
export function DeleteTransactionDialog(props: DeleteTransactionDialogProps): ReactElement {
  const { target, deps, now, onCancel, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const titleId = `${baseId}-title`;
  const bodyId = `${baseId}-body`;
  const dialogRef = useRef<HTMLDialogElement>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const inFlight = useRef(false);
  const [busy, setBusy] = useState(false);
  const [alert, setAlert] = useState<AlertView | null>(null);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog !== null && !dialog.open) {
      dialog.showModal();
    }
    cancelRef.current?.focus();
  }, []);

  function cancel(): void {
    if (!inFlight.current) {
      onCancel();
    }
  }

  function onDialogCancel(event: SyntheticEvent<HTMLDialogElement>): void {
    // Escape: the page closes the dialog; the browser must not close it on its own.
    event.preventDefault();
    cancel();
  }

  async function confirm(): Promise<void> {
    if (inFlight.current) {
      return;
    }
    setAlert(null);
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    const sentAt = now();
    let result: DeleteTransactionResult;
    try {
      result = await deleteTransaction(target.id, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    if (result.kind !== 'deleted') {
      setAlert(deleteFailureView(result));
    }
    onOutcome(result, sentAt);
  }

  return (
    <dialog
      ref={dialogRef}
      className="confirm-dialog"
      aria-labelledby={titleId}
      aria-describedby={bodyId}
      onCancel={onDialogCancel}
    >
      <h2 id={titleId}>{DELETE_TITLE}</h2>
      <p id={bodyId}>
        {target.subject.date}, <TransactionSubject subject={target.subject} />, {target.subject.amountText}
        {DELETE_DESCRIPTION_TAIL}
      </p>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      <div className="actions">
        <button type="button" className="secondary" ref={cancelRef} onClick={cancel}>
          {CANCEL_ACTION}
        </button>
        <button
          type="button"
          aria-disabled={busy ? 'true' : undefined}
          onClick={() => {
            void confirm();
          }}
        >
          {CONFIRM_DELETE}
        </button>
      </div>
    </dialog>
  );
}
