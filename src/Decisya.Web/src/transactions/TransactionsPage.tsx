import { useCallback, useEffect, useMemo, useReducer, useRef, useState, type ReactElement } from 'react';
import { Link } from 'react-router';
import { apiFetch } from '../api/bff';
import {
  DEFAULT_TRANSACTION_PAGE_SIZE,
  extendTransactionUndo,
  listAccounts,
  listCategories,
  listTransactions,
  undoTransactionDelete,
  type Account,
  type CreateTransactionResult,
  type DeleteTransactionResult,
  type EditTransactionResult,
  type LedgerDeps,
  type TransactionLine,
  type TransactionPageSize,
} from '../api/ledger';
import { fetchOwnRole, type OwnRole } from '../api/tenancy';
import { PageHeading } from '../PageHeading';
import { transactionsPathOf } from '../routes';
import { ProblemAlert } from '../shared/ProblemAlert';
import { AddTransactionForm } from './AddTransactionForm';
import {
  deleteFailureView,
  editFailureView,
  extendFailureView,
  loadFailureView,
  undoFailureView,
  type AlertView,
} from './alert-view';
import { hasMissing, type CategoryListState } from './category-model';
import { DeleteTransactionDialog, type DeleteTarget } from './DeleteTransactionDialog';
import { EditTransactionDialog } from './EditTransactionDialog';
import type { FocusRequest, FocusTarget } from './focus-request';
import {
  BACK_TO_ACCOUNTS,
  CATEGORIES_UNAVAILABLE,
  END_OF_LIST,
  HEADING_ADD,
  HEADING_BALANCE,
  LIST_RELOADED,
  LOADING,
  MOVED_AFTER,
  MOVED_BEFORE,
  NOT_FOUND_HEADING,
  NOT_FOUND_TEXT,
  SET_BALANCE_ACTION,
  SET_BALANCE_HIDDEN_BEFORE,
  addedMessage,
  balanceSetMessage,
  moreShown,
  type Message,
} from './messages';
import { createBrowserClock, type PageClock } from './page-clock';
import {
  amountText,
  appendPage,
  combineLoad,
  signedAmountText,
  subjectOf,
  type LoadOutcome,
  type RegisterView,
} from './register-model';
import { SetBalanceDialog, type SetBalanceOutcome } from './SetBalanceDialog';
import { TransactionList } from './TransactionList';
import { INITIAL_UNDO_STATE, undoReducer, type UndoAction } from './undo-model';
import { MessageView, UndoPanel } from './UndoPanel';

/** The view the page is in: what the two reads add up to, or that they are not in yet. */
type View = { readonly kind: 'loading' } | LoadOutcome;

/** What the one polite status region says: an addition or a paging note, or a move (with a link). */
type Status =
  | { readonly kind: 'message'; readonly message: Message }
  | { readonly kind: 'moved'; readonly accountId: string; readonly name: string };

export interface TransactionsPageProps {
  readonly accountId: string;
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
  /** The page's clock. Tests pass their own; the page creates the browser clock once otherwise. */
  readonly clock?: PageClock;
}

/** The view of an account that does not exist or is not the caller's: the same text for both. */
export function AccountNotFound(): ReactElement {
  return (
    <>
      <PageHeading heading={NOT_FOUND_HEADING} focusOnMount />
      <p>{NOT_FOUND_TEXT}</p>
      <p>
        <Link to="/accounts">{BACK_TO_ACCOUNTS}</Link>
      </p>
    </>
  );
}

/** The id of the pending entry that holds focus, or null. Read from the DOM at the moment of the change. */
function focusedEntryId(): string | null {
  const active = document.activeElement;
  const entry = active instanceof Element ? active.closest('[data-undo-entry]') : null;
  return entry?.getAttribute('data-undo-entry') ?? null;
}

/**
 * The route element of one account's register. All state is in this component and gone when it is:
 * no store, no context, no storage, no portal. The dialogs and both polite regions live inside this
 * subtree, so the page-cache handler that unmounts the page clears them too (M342-03).
 */
export function TransactionsPage(props: TransactionsPageProps): ReactElement {
  const { accountId, heading, onForbidden, clock } = props;
  const [view, setView] = useState<View>({ kind: 'loading' });
  const [pageSize, setPageSize] = useState<TransactionPageSize>(DEFAULT_TRANSACTION_PAGE_SIZE);
  const [status, setStatus] = useState<Status | null>(null);
  const [pageAlert, setPageAlert] = useState<AlertView | null>(null);
  const [editing, setEditing] = useState<TransactionLine | null>(null);
  const [deleting, setDeleting] = useState<DeleteTarget | null>(null);
  const [setBalanceOpen, setSetBalanceOpen] = useState(false);
  const [role, setRole] = useState<'unknown' | OwnRole>('unknown');
  const [loadingMore, setLoadingMore] = useState(false);
  const [entryAlerts, setEntryAlerts] = useState<Readonly<Record<string, AlertView>>>({});
  const [focusRequest, setFocusRequest] = useState<FocusRequest | null>(null);
  const [categories, setCategories] = useState<CategoryListState>({ kind: 'unavailable' });
  const categoriesRef = useRef<CategoryListState>({ kind: 'unavailable' });
  const categorySequence = useRef(0);
  const [undo, dispatchRaw] = useReducer(undoReducer, INITIAL_UNDO_STATE);
  const listHeadingRef = useRef<HTMLHeadingElement>(null);
  const setBalanceRef = useRef<HTMLButtonElement>(null);
  const roleReread = useRef(false);
  const alive = useRef(false);
  const loadSequence = useRef(0);
  const pageSizeRef = useRef<TransactionPageSize>(DEFAULT_TRANSACTION_PAGE_SIZE);
  const focusSequence = useRef(0);
  const cursorRetried = useRef(false);
  const moreInFlight = useRef(false);
  const busyEntries = useRef(new Set<string>());
  const focusedEntry = useRef<string | null>(null);
  const previousPhases = useRef(new Map<string, string>());
  const forbiddenRef = useRef(onForbidden);
  const clockRef = useRef<PageClock | null>(null);
  clockRef.current ??= clock ?? createBrowserClock();
  const pageClock = clockRef.current;

  useEffect(() => {
    forbiddenRef.current = onForbidden;
  }, [onForbidden]);

  const deps = useMemo<LedgerDeps>(
    () => ({
      fetch: apiFetch,
      onForbidden: () => {
        forbiddenRef.current();
      },
    }),
    [],
  );

  const now = useCallback((): number => pageClock.now(), [pageClock]);
  const localDate = useCallback((): string => pageClock.localDate(), [pageClock]);

  const requestFocus = useCallback((target: FocusTarget): void => {
    focusSequence.current += 1;
    setFocusRequest({ seq: focusSequence.current, target });
  }, []);

  const onFocused = useCallback((seq: number): void => {
    setFocusRequest((current) => (current !== null && current.seq === seq ? null : current));
  }, []);

  /**
   * Every change of the undo offer goes through here. Before the clock or an answer ends an entry,
   * the entry that holds focus is remembered: its controls are about to leave the page, and focus
   * then goes to the list heading rather than to the body (D5). Focus elsewhere is never moved.
   */
  const dispatchUndo = useCallback((action: UndoAction): void => {
    if (action.type === 'advance' || action.type === 'ended') {
      focusedEntry.current = focusedEntryId();
    }
    dispatchRaw(action);
  }, []);

  useEffect(() => {
    const phases = previousPhases.current;
    for (const entry of undo.entries) {
      if (
        entry.phase === 'ended' &&
        phases.get(entry.transactionId) !== 'ended' &&
        focusedEntry.current === entry.transactionId
      ) {
        focusedEntry.current = null;
        requestFocus({ kind: 'list-heading' });
      }
    }
    phases.clear();
    for (const entry of undo.entries) {
      phases.set(entry.transactionId, entry.phase);
    }
  }, [undo.entries, requestFocus]);

  /**
   * One read of the category list. `keep` holds the answer for the page unless a newer read was
   * started since; a failed read makes the list unavailable and nothing retries it.
   */
  const readCategories = useCallback(async (): Promise<{ next: CategoryListState; keep: () => void }> => {
    categorySequence.current += 1;
    const sequence = categorySequence.current;
    const result = await listCategories(deps);
    const next: CategoryListState =
      result.kind === 'ok' ? { kind: 'ready', list: result.list } : { kind: 'unavailable' };
    const keep = (): void => {
      if (alive.current && sequence === categorySequence.current) {
        categoriesRef.current = next;
        setCategories(next);
      }
    };
    return { next, keep };
  }, [deps]);

  /** The page's one way to read the list again, for itself and for its two forms (#461 D2). */
  const refreshCategories = useCallback(async (): Promise<CategoryListState> => {
    const { next, keep } = await readCategories();
    keep();
    return next;
  }, [readCategories]);

  /**
   * Three reads in parallel: the space's accounts (name, currency, opening date, the other
   * accounts), the register's first page and the category list. A late answer never overwrites a
   * newer one, and a failed category read never fails the page.
   */
  const load = useCallback(
    async (after: FocusTarget | null = null): Promise<void> => {
      loadSequence.current += 1;
      const sequence = loadSequence.current;
      const [accounts, register, read] = await Promise.all([
        listAccounts(deps),
        listTransactions(accountId, pageSizeRef.current, null, deps),
        readCategories(),
      ]);
      if (!alive.current || sequence !== loadSequence.current) {
        return;
      }
      const outcome = combineLoad(accounts, register, accountId);
      read.keep();
      setView(outcome);
      if (outcome.kind === 'ready' && after !== null) {
        requestFocus(after);
      }
      // Once per register load: a line holds an id the list does not hold.
      if (
        outcome.kind === 'ready' &&
        read.next.kind === 'ready' &&
        hasMissing(outcome.register.items, read.next.list)
      ) {
        void refreshCategories();
      }
    },
    [accountId, deps, readCategories, refreshCategories, requestFocus],
  );

  useEffect(() => {
    alive.current = true;
    void load();
    return () => {
      alive.current = false;
      loadSequence.current += 1;
    };
  }, [load]);

  // The caller's own role, read in parallel with the two reads: a display hint for method 2 of the
  // set-balance dialog. Unknown (not yet answered) offers no owner-only method.
  useEffect(() => {
    void fetchOwnRole().then((own) => {
      if (alive.current) {
        setRole(own);
      }
    });
  }, []);

  /** After a 403 on method 2 the role is read once more, and never in a loop (M394-05 c). */
  const rereadRole = useCallback((): void => {
    if (roleReread.current) {
      return;
    }
    roleReread.current = true;
    void fetchOwnRole().then((own) => {
      if (alive.current) {
        setRole(own);
      }
    });
  }, []);

  // The dialog needs a loaded page: when the page can no longer be shown, it is gone with it.
  useEffect(() => {
    if (view.kind === 'failed' || view.kind === 'not-found') {
      setSetBalanceOpen(false);
    }
  }, [view.kind]);

  // The "Set balance" control belongs to the page itself: focus returns to it here.
  useEffect(() => {
    if (focusRequest !== null && focusRequest.target.kind === 'set-balance') {
      setBalanceRef.current?.focus();
      onFocused(focusRequest.seq);
    }
  }, [focusRequest, onFocused]);

  /** A write starts: what the status region said before is no longer true. */
  const onSubmitStart = useCallback((): void => {
    setStatus(null);
  }, []);

  // ---- add -------------------------------------------------------------------------------

  function handleAdded(result: CreateTransactionResult): void {
    if (result.kind === 'created') {
      setPageAlert(null);
      dispatchUndo({ type: 'clear-ended' });
      setStatus({
        kind: 'message',
        message: addedMessage(
          result.transaction.payee,
          result.transaction.date,
          signedAmountText(result.transaction.direction, result.transaction.amount),
        ),
      });
      requestFocus({ kind: 'add-date' });
      void load();
    } else if (result.kind === 'failed' || result.kind === 'currency-mismatch' || result.kind === 'not-found') {
      // The write may have happened, or the account changed: read the page again.
      void load();
    }
  }

  // ---- edit and move ----------------------------------------------------------------------

  function handleEdited(line: TransactionLine, result: EditTransactionResult, destination: Account): void {
    if (result.kind === 'saved') {
      setEditing(null);
      setPageAlert(null);
      dispatchUndo({ type: 'clear-ended' });
      if (destination.id !== accountId) {
        setStatus({ kind: 'moved', accountId: destination.id, name: destination.name });
        void load({ kind: 'list-heading' });
      } else {
        void load({ kind: 'edit-button', id: line.id });
      }
    } else if (result.kind === 'not-found' || result.kind === 'kind-mismatch') {
      // A kind that does not match the route (A17): the line changed, so the list is read again.
      setEditing(null);
      setPageAlert(editFailureView(result));
      void load({ kind: 'list-heading' });
    } else if (result.kind === 'failed' || result.kind === 'currency-mismatch') {
      void load();
    }
  }

  // ---- set balance -------------------------------------------------------------------------

  /**
   * Both methods end the same way on success: the dialog closes, the page reads the account and the
   * register again from the first page, and the status says what the server answered (A11). Method 1
   * puts focus on the new line, method 2 on the control that opened the dialog. A refusal that means
   * the page is out of date reads again and keeps the dialog open with what was typed.
   */
  function handleSetBalance(outcome: SetBalanceOutcome): void {
    if (outcome.method === 'adjustment') {
      const { result } = outcome;
      if (result.kind === 'adjusted') {
        setSetBalanceOpen(false);
        setPageAlert(null);
        dispatchUndo({ type: 'clear-ended' });
        setStatus({ kind: 'message', message: [balanceSetMessage(amountText(result.balance))] });
        void load({ kind: 'line', id: result.transaction.id });
      } else if (
        result.kind === 'balance-changed' ||
        result.kind === 'currency-mismatch' ||
        result.kind === 'not-found' ||
        result.kind === 'failed'
      ) {
        void load();
      }
      return;
    }
    const { result } = outcome;
    if (result.kind === 'corrected') {
      setSetBalanceOpen(false);
      setPageAlert(null);
      setStatus({ kind: 'message', message: [balanceSetMessage(amountText(result.account.balance))] });
      void load({ kind: 'set-balance' });
    } else if (result.kind === 'has-transactions' || result.kind === 'not-found' || result.kind === 'failed') {
      void load();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  // ---- delete -----------------------------------------------------------------------------

  function handleDeleted(target: DeleteTarget, result: DeleteTransactionResult, sentAt: number): void {
    if (result.kind === 'deleted') {
      setDeleting(null);
      setPageAlert(null);
      dispatchUndo({ type: 'clear-ended' });
      dispatchUndo({
        type: 'deleted',
        id: target.id,
        subject: target.subject,
        sentAt,
        remainingMs: result.deletion.remainingMs,
        extensionsLeft: result.deletion.extensionsLeft,
      });
      requestFocus({ kind: 'undo-button', id: target.id });
      void load();
    } else if (result.kind === 'not-found' || result.kind === 'changed') {
      setDeleting(null);
      setPageAlert(deleteFailureView(result));
      void load({ kind: 'list-heading' });
    } else if (result.kind === 'failed') {
      void load();
    }
  }

  // ---- undo and add time ----------------------------------------------------------------

  function setEntryAlert(id: string, alert: AlertView | null): void {
    setEntryAlerts((previous) => {
      if (alert !== null) {
        return { ...previous, [id]: alert };
      }
      return id in previous ? Object.fromEntries(Object.entries(previous).filter(([key]) => key !== id)) : previous;
    });
  }

  async function handleUndo(id: string): Promise<void> {
    if (busyEntries.current.has(id)) {
      return;
    }
    busyEntries.current.add(id);
    setEntryAlert(id, null);
    dispatchUndo({ type: 'busy', id });
    try {
      const result = await undoTransactionDelete(id, deps);
      if (!alive.current) {
        return;
      }
      if (result.kind === 'restored') {
        dispatchUndo({ type: 'restored', id });
        dispatchUndo({ type: 'clear-ended' });
        void load({ kind: 'line', id });
      } else if (result.kind === 'expired') {
        dispatchUndo({ type: 'ended', id, reason: 'too-late' });
      } else if (result.kind === 'not-found') {
        dispatchUndo({ type: 'ended', id, reason: 'gone' });
        void load();
      } else {
        dispatchUndo({ type: 'idle', id });
        setEntryAlert(id, undoFailureView(result));
        if (result.kind === 'failed') {
          void load();
        }
      }
    } finally {
      busyEntries.current.delete(id);
    }
  }

  async function handleAddTime(id: string): Promise<void> {
    if (busyEntries.current.has(id)) {
      return;
    }
    busyEntries.current.add(id);
    setEntryAlert(id, null);
    dispatchUndo({ type: 'busy', id });
    // The new deadline counts from the instant the request was sent, never from its answer.
    const sentAt = now();
    try {
      const result = await extendTransactionUndo(id, deps);
      if (!alive.current) {
        return;
      }
      if (result.kind === 'extended') {
        dispatchUndo({
          type: 'extended',
          id,
          sentAt,
          remainingMs: result.deletion.remainingMs,
          extensionsLeft: result.deletion.extensionsLeft,
        });
      } else if (result.kind === 'limit') {
        dispatchUndo({ type: 'limit', id });
      } else if (result.kind === 'expired') {
        dispatchUndo({ type: 'ended', id, reason: 'too-late' });
      } else if (result.kind === 'not-found') {
        dispatchUndo({ type: 'ended', id, reason: 'gone' });
        void load();
      } else {
        dispatchUndo({ type: 'idle', id });
        setEntryAlert(id, extendFailureView(result));
      }
    } finally {
      busyEntries.current.delete(id);
    }
  }

  // ---- paging ------------------------------------------------------------------------------

  function changePageSize(size: TransactionPageSize): void {
    pageSizeRef.current = size;
    setPageSize(size);
    setStatus(null);
    void load();
  }

  async function showMore(register: RegisterView): Promise<void> {
    if (moreInFlight.current || register.nextCursor === null) {
      return;
    }
    moreInFlight.current = true;
    setLoadingMore(true);
    setStatus(null);
    try {
      const result = await listTransactions(accountId, pageSizeRef.current, register.nextCursor, deps);
      if (!alive.current) {
        return;
      }
      if (result.kind === 'ok') {
        const joined = appendPage(register, result.page);
        if (joined.kind === 'snapshot-changed') {
          // The account changed between the two reads: the lines would mix two snapshots.
          setStatus({ kind: 'message', message: [LIST_RELOADED] });
          void load();
          return;
        }
        cursorRetried.current = false;
        setView((current) => (current.kind === 'ready' ? { ...current, register: joined.view } : current));
        // Once per page added by "Show more", when it brings such a line.
        const held = categoriesRef.current;
        if (held.kind === 'ready' && hasMissing(joined.added, held.list)) {
          void refreshCategories();
        }
        const first = joined.added[0];
        const ending = joined.view.nextCursor === null ? ` ${END_OF_LIST}` : '';
        setStatus({ kind: 'message', message: [`${moreShown(joined.added.length)}${ending}`] });
        if (first !== undefined) {
          requestFocus({ kind: 'first-new-line', id: first.id });
        }
      } else if (result.kind === 'cursor-invalid') {
        if (cursorRetried.current) {
          setView({ kind: 'failed', failure: { kind: 'failed' } });
        } else {
          // Reload from the first page once, keeping the size; a second refusal is a failure.
          cursorRetried.current = true;
          setStatus({ kind: 'message', message: [LIST_RELOADED] });
          void load();
        }
      } else if (result.kind === 'not-found') {
        setView({ kind: 'not-found' });
      } else {
        setPageAlert(loadFailureView(result));
      }
    } finally {
      moreInFlight.current = false;
      setLoadingMore(false);
    }
  }

  // ---- view --------------------------------------------------------------------------------

  if (view.kind === 'not-found') {
    return <AccountNotFound />;
  }

  const ready = view.kind === 'ready' ? view : null;
  const failedAlert = view.kind === 'failed' ? loadFailureView(view.failure) : null;

  return (
    <>
      <PageHeading heading={heading} subject={ready?.account.name ?? null} />
      <p>
        <Link to="/accounts">{BACK_TO_ACCOUNTS}</Link>
      </p>
      {ready !== null ? (
        <>
          <p className="current-balance">
            {HEADING_BALANCE}
            {amountText(ready.register.balance)}
          </p>
          <div className="actions">
            <button
              type="button"
              ref={setBalanceRef}
              onClick={() => {
                setPageAlert(null);
                setSetBalanceOpen(true);
              }}
            >
              {SET_BALANCE_ACTION}
              <span className="visually-hidden">
                {SET_BALANCE_HIDDEN_BEFORE}
                <bdi>{ready.account.name}</bdi>
              </span>
            </button>
          </div>
        </>
      ) : null}

      {/* The page status region: always in the DOM, so a change is announced. */}
      <div role="status" className="status-message">
        {status?.kind === 'message' ? <MessageView message={status.message} /> : null}
        {status?.kind === 'moved' ? (
          <>
            {MOVED_BEFORE}
            <Link to={transactionsPathOf(status.accountId)}>
              <bdi>{status.name}</bdi>
            </Link>
            {MOVED_AFTER}
          </>
        ) : null}
      </div>
      {pageAlert !== null ? <ProblemAlert text={pageAlert.text} signIn={pageAlert.signIn} /> : null}

      <UndoPanel
        state={undo}
        dispatch={dispatchUndo}
        now={now}
        onUndo={(id) => {
          void handleUndo(id);
        }}
        onAddTime={(id) => {
          void handleAddTime(id);
        }}
        alerts={entryAlerts}
        focusRequest={focusRequest}
        onFocused={onFocused}
      />

      {view.kind === 'loading' ? <p>{LOADING}</p> : null}
      {failedAlert !== null ? <ProblemAlert text={failedAlert.text} signIn={failedAlert.signIn} /> : null}

      {ready !== null ? (
        <>
          <h2>{HEADING_ADD}</h2>
          {categories.kind === 'unavailable' ? <p>{CATEGORIES_UNAVAILABLE}</p> : null}
          <AddTransactionForm
            categories={categories}
            refreshCategories={refreshCategories}
            accountId={ready.account.id}
            currency={ready.account.currency}
            deps={deps}
            localDate={localDate}
            onSubmitStart={onSubmitStart}
            onOutcome={handleAdded}
            focusRequest={focusRequest}
            onFocused={onFocused}
          />
          <TransactionList
            register={ready.register}
            categories={categories}
            openingDate={ready.account.openingDate}
            headingRef={listHeadingRef}
            pageSize={pageSize}
            onPageSize={changePageSize}
            onShowMore={() => {
              void showMore(ready.register);
            }}
            loadingMore={loadingMore}
            onEdit={(line) => {
              setPageAlert(null);
              setEditing(line);
            }}
            onDelete={(line) => {
              setPageAlert(null);
              setDeleting({
                id: line.id,
                subject: {
                  ...subjectOf(line),
                  date: line.date,
                  amountText: signedAmountText(line.direction, line.amount),
                },
              });
            }}
            focusRequest={focusRequest}
            onFocused={onFocused}
          />
        </>
      ) : null}

      {ready !== null && editing !== null ? (
        <EditTransactionDialog
          key={editing.id}
          line={editing}
          accounts={ready.accounts}
          currentAccountId={ready.account.id}
          deps={deps}
          categories={categories}
          refreshCategories={refreshCategories}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            setEditing(null);
            requestFocus({ kind: 'edit-button', id: editing.id });
          }}
          onOutcome={(result, destination) => {
            handleEdited(editing, result, destination);
          }}
        />
      ) : null}

      {ready !== null && setBalanceOpen ? (
        <SetBalanceDialog
          key={ready.account.id}
          account={ready.account}
          current={ready.register.balance}
          role={role}
          hasPendingUndo={undo.entries.some((entry) => entry.phase === 'pending' || entry.phase === 'busy')}
          localDate={localDate()}
          deps={deps}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            setSetBalanceOpen(false);
            requestFocus({ kind: 'set-balance' });
          }}
          onOutcome={handleSetBalance}
        />
      ) : null}

      {ready !== null && deleting !== null ? (
        <DeleteTransactionDialog
          key={deleting.id}
          target={deleting}
          deps={deps}
          now={now}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            setDeleting(null);
            requestFocus({ kind: 'delete-button', id: deleting.id });
          }}
          onOutcome={(result, sentAt) => {
            handleDeleted(deleting, result, sentAt);
          }}
        />
      ) : null}
    </>
  );
}
