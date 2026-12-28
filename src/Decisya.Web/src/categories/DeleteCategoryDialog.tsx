import {
  useEffect,
  useId,
  useRef,
  useState,
  type ReactElement,
  type SyntheticEvent,
} from 'react';
import { deleteCategory, deleteSubcategory, type DeleteEntryResult, type LedgerDeps } from '../api/ledger';
import { ProblemAlert } from '../shared/ProblemAlert';
import { writeFailureView, type AlertView } from './alert-view';
import type { DeleteSummary } from './category-model';
import {
  CANCEL_DELETE,
  CONFIRM_DELETE,
  NO_TRANSACTION_DELETED,
  STAY_IN_BEFORE,
  SENTENCE_END,
  transactionsUseText,
} from './messages';

/** The entry the dialog names and deletes, fixed when "Delete" was activated. */
export interface DeleteTarget {
  readonly id: string;
  readonly summary: DeleteSummary;
}

export interface DeleteCategoryDialogProps {
  readonly target: DeleteTarget;
  readonly deps: LedgerDeps;
  /** Escape or "No, keep it": no request is sent; the page puts focus back on the Delete control. */
  readonly onCancel: () => void;
  /** A write is about to be sent. */
  readonly onSubmitStart: () => void;
  /** Every answer of the server; the page closes the dialog and moves focus. */
  readonly onOutcome: (result: DeleteEntryResult) => void;
}

/**
 * The delete confirmation of both levels: a native modal dialog, focus on "No, keep it", never on the
 * confirm button. The request uses the id bound in `target`, never a list position or a lookup.
 * There is no undo.
 */
export function DeleteCategoryDialog(props: DeleteCategoryDialogProps): ReactElement {
  const { target, deps, onCancel, onSubmitStart, onOutcome } = props;
  const { summary } = target;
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
    let result: DeleteEntryResult;
    try {
      result =
        summary.level === 'category'
          ? await deleteCategory(target.id, deps)
          : await deleteSubcategory(target.id, deps);
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
    // A success or a gone entry closes the dialog; every failure is said here and focus stays.
    if (result.kind !== 'deleted' && result.kind !== 'not-found') {
      setAlert(writeFailureView(result));
    }
    onOutcome(result);
  }

  return (
    <dialog
      ref={dialogRef}
      className="confirm-dialog"
      aria-labelledby={titleId}
      aria-describedby={bodyId}
      onCancel={onDialogCancel}
    >
      <h2 id={titleId}>
        Delete <bdi>{summary.name}</bdi>
        {summary.level === 'subcategory' ? (
          <>
            {' from '}
            <bdi>{summary.parentName}</bdi>
          </>
        ) : null}
        {summary.level === 'category' && summary.subcategoryClause !== null
          ? ` and ${summary.subcategoryClause}`
          : null}
        ?
      </h2>
      <div id={bodyId}>
        <p>{transactionsUseText(summary.transactionCount)}</p>
        {summary.level === 'subcategory' ? (
          <p>
            {STAY_IN_BEFORE}
            <bdi>{summary.parentName}</bdi>
            {SENTENCE_END}
          </p>
        ) : null}
        <p>{NO_TRANSACTION_DELETED}</p>
      </div>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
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
