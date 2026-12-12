import {
  useEffect,
  useId,
  useRef,
  useState,
  type ReactElement,
  type SyntheticEvent,
} from 'react';
import { deleteAccount, type DeleteResult, type LedgerDeps } from '../api/ledger';
import { CANCEL_DELETE, CONFIRM_DELETE, DELETE_CONFIRM_BODY } from './messages';

/** The account the dialog names and deletes, fixed when "Delete" was activated (S393-02 a). */
export interface DeleteTarget {
  readonly id: string;
  readonly name: string;
}

export interface DeleteAccountDialogProps {
  readonly target: DeleteTarget;
  readonly deps: LedgerDeps;
  /** Escape or Cancel: no request is sent; the page puts focus back on that account's Delete control. */
  readonly onCancel: () => void;
  /** A write is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; the page closes the dialog and moves focus. */
  readonly onOutcome: (result: DeleteResult) => void;
}

/**
 * The delete confirmation: a native modal dialog. showModal() makes the rest of the page inert, so
 * focus stays inside it with no trap of our own. Initial focus is on Cancel, never on the confirm
 * button. The request uses the id bound in `target`, never a list position or a lookup.
 */
export function DeleteAccountDialog(props: DeleteAccountDialogProps): ReactElement {
  const { target, deps, onCancel, onSubmitStart, onOutcome } = props;
  const baseId = useId();
  const titleId = `${baseId}-title`;
  const bodyId = `${baseId}-body`;
  const dialogRef = useRef<HTMLDialogElement>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const inFlight = useRef(false);
  const [busy, setBusy] = useState(false);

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
    onSubmitStart();
    inFlight.current = true;
    setBusy(true);
    let result: DeleteResult;
    try {
      result = await deleteAccount(target.id, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    onOutcome(result);
  }

  return (
    <dialog ref={dialogRef} className="confirm-dialog" aria-labelledby={titleId} aria-describedby={bodyId} onCancel={onDialogCancel}>
      <h2 id={titleId} dir="auto">
        Delete <bdi>{target.name}</bdi>?
      </h2>
      <p id={bodyId}>{DELETE_CONFIRM_BODY}</p>
      <div className="actions">
        <button type="button" className="secondary" ref={cancelRef} onClick={cancel}>
          {CANCEL_DELETE}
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
