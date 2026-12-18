import { useCallback, useEffect, useMemo, useRef, useState, type ReactElement } from 'react';
import { apiFetch } from '../api/bff';
import {
  listAccounts,
  type AccountList as AccountListModel,
  type CorrectResult,
  type CreateResult,
  type DeleteResult,
  type LedgerDeps,
  type RenameResult,
} from '../api/ledger';
import { fetchOwnRole, type OwnRole } from '../api/tenancy';
import { PageHeading } from '../PageHeading';
import { AccountList, type EditingForm, type FocusTarget } from './AccountList';
import {
  correctFailureView,
  deleteFailureView,
  listFailureView,
  renameFailureView,
  type AlertView,
} from './alert-view';
import { CreateAccountForm } from './CreateAccountForm';
import { DeleteAccountDialog, type DeleteTarget } from './DeleteAccountDialog';
import { LimitUse } from './LimitUse';
import {
  DELETED_AFTER_NAME,
  DELETED_BEFORE_NAME,
  EMPTY_LIST,
  HEADING_CREATE,
  HEADING_LIST,
  LOADING,
  MEMBER_STATEMENT,
  futureDateWarning,
} from './messages';
import { ProblemAlert } from '../shared/ProblemAlert';

type ListView =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ok'; readonly list: AccountListModel }
  | { readonly kind: 'failed'; readonly alert: AlertView };

/** What the one polite status region says: the warning of a saved date, or a deletion. */
type Status =
  | { readonly kind: 'warning'; readonly daysAhead: number }
  | { readonly kind: 'deleted'; readonly name: string };

export interface AccountsPageProps {
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
}

/**
 * The route element. It loads the list and the caller's own role in parallel and holds all page
 * state in memory only. Write controls exist only for a loaded list and a known owner. The
 * delete dialog and the status region live inside this subtree (no portal), so the page-cache
 * handler that unmounts the page clears them too.
 */
export function AccountsPage(props: AccountsPageProps): ReactElement {
  const { heading, onForbidden } = props;
  const [view, setView] = useState<ListView>({ kind: 'loading' });
  const [role, setRole] = useState<'unknown' | OwnRole>('unknown');
  const [editing, setEditing] = useState<EditingForm | null>(null);
  const [deleting, setDeleting] = useState<DeleteTarget | null>(null);
  const [status, setStatus] = useState<Status | null>(null);
  const [pageAlert, setPageAlert] = useState<AlertView | null>(null);
  const [focusTarget, setFocusTarget] = useState<FocusTarget | null>(null);
  const [listFocusRequested, setListFocusRequested] = useState(false);
  const listHeadingRef = useRef<HTMLHeadingElement>(null);
  const alive = useRef(false);
  const loadSequence = useRef(0);
  const roleReread = useRef(false);
  const forbiddenRef = useRef(onForbidden);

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

  const reload = useCallback(async (): Promise<void> => {
    loadSequence.current += 1;
    const sequence = loadSequence.current;
    const result = await listAccounts(deps);
    if (!alive.current || sequence !== loadSequence.current) {
      return;
    }
    setView(
      result.kind === 'ok'
        ? { kind: 'ok', list: result.list }
        : { kind: 'failed', alert: listFailureView(result) },
    );
  }, [deps]);

  useEffect(() => {
    alive.current = true;
    void reload();
    void fetchOwnRole().then((own) => {
      if (alive.current) {
        setRole(own);
      }
    });
    return () => {
      alive.current = false;
      loadSequence.current += 1;
    };
  }, [reload]);

  // The named place of a deletion or a vanished account: the "Your accounts" heading.
  useEffect(() => {
    if (listFocusRequested) {
      listHeadingRef.current?.focus();
      setListFocusRequested(false);
    }
  }, [listFocusRequested]);

  /** After a write 403 the role is read once more: the page may have shown controls by mistake. */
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

  const onFocused = useCallback((): void => {
    setFocusTarget(null);
  }, []);

  /** A write starts: what the status region said before is no longer true. */
  const onSubmitStart = useCallback((): void => {
    setStatus(null);
  }, []);

  /** The warning is announced once, when a saved account carries a day count. */
  function announceWarning(daysAhead: number | null): void {
    setStatus(daysAhead === null ? null : { kind: 'warning', daysAhead });
  }

  /** Puts a saved account in the list at once; the reload that follows replaces the whole list. */
  function replaceAccount(accountId: string, saved: AccountListModel['accounts'][number]): void {
    setView((previous) =>
      previous.kind === 'ok'
        ? {
            kind: 'ok',
            list: {
              ...previous.list,
              accounts: previous.list.accounts.map((account) =>
                account.id === accountId ? saved : account,
              ),
            },
          }
        : previous,
    );
  }

  function handleCreateOutcome(result: CreateResult): void {
    if (result.kind === 'created') {
      setPageAlert(null);
      setFocusTarget({ kind: 'heading', accountId: result.account.id });
      announceWarning(result.account.openingDateDaysAhead);
      void reload();
    } else if (result.kind === 'limit-reached' || result.kind === 'failed') {
      void reload();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  function handleRenameOutcome(accountId: string, result: RenameResult): void {
    if (result.kind === 'renamed') {
      setEditing(null);
      setPageAlert(null);
      setFocusTarget({ kind: 'rename-button', accountId });
      // The answer already carries the new name: show it at once, then reload the whole list.
      replaceAccount(accountId, result.account);
      void reload();
    } else if (result.kind === 'not-found') {
      setEditing(null);
      setPageAlert(renameFailureView(result));
      void reload();
    } else if (result.kind === 'failed') {
      void reload();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  function handleCorrectOutcome(accountId: string, result: CorrectResult): void {
    if (result.kind === 'corrected') {
      setEditing(null);
      setPageAlert(null);
      setFocusTarget({ kind: 'correct-button', accountId });
      announceWarning(result.account.openingDateDaysAhead);
      replaceAccount(accountId, result.account);
      void reload();
    } else if (result.kind === 'has-transactions') {
      // The account now holds a transaction: the control is gone after the reload.
      setEditing(null);
      setPageAlert(correctFailureView(result));
      setFocusTarget({ kind: 'rename-button', accountId });
      void reload();
    } else if (result.kind === 'not-found') {
      setEditing(null);
      setPageAlert(correctFailureView(result));
      setListFocusRequested(true);
      void reload();
    } else if (result.kind === 'failed') {
      void reload();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  function handleDeleteOutcome(target: DeleteTarget, result: DeleteResult): void {
    setDeleting(null);
    if (result.kind === 'deleted') {
      setEditing((open) => (open !== null && open.accountId === target.id ? null : open));
      setPageAlert(null);
      setStatus({ kind: 'deleted', name: target.name });
      setListFocusRequested(true);
      void reload();
      return;
    }
    setPageAlert(deleteFailureView(result));
    if (result.kind === 'not-found') {
      setListFocusRequested(true);
      void reload();
    } else if (result.kind === 'has-transactions') {
      setFocusTarget({ kind: 'rename-button', accountId: target.id });
      void reload();
    } else {
      setFocusTarget({ kind: 'delete-button', accountId: target.id });
      if (result.kind === 'failed') {
        void reload();
      } else if (result.kind === 'forbidden') {
        rereadRole();
      }
    }
  }

  const loaded = view.kind === 'ok';
  const canWrite = loaded && role === 'owner';

  return (
    <>
      <PageHeading heading={heading} />
      {/* One polite region, always in the DOM so that a change is announced; emptied when a write starts. */}
      <div role="status" className="status-message">
        {status?.kind === 'warning' ? futureDateWarning(status.daysAhead) : null}
        {status?.kind === 'deleted' ? (
          <>
            {DELETED_BEFORE_NAME}
            <bdi>{status.name}</bdi>
            {DELETED_AFTER_NAME}
          </>
        ) : null}
      </div>
      {view.kind === 'ok' ? <LimitUse used={view.list.used} limit={view.list.limit} /> : null}
      {pageAlert !== null ? <ProblemAlert text={pageAlert.text} signIn={pageAlert.signIn} /> : null}

      <h2 ref={listHeadingRef} tabIndex={-1}>
        {HEADING_LIST}
      </h2>
      {view.kind === 'loading' ? <p>{LOADING}</p> : null}
      {view.kind === 'failed' ? (
        <ProblemAlert text={view.alert.text} signIn={view.alert.signIn} />
      ) : null}
      {view.kind === 'ok' && view.list.accounts.length === 0 ? <p>{EMPTY_LIST}</p> : null}
      {view.kind === 'ok' && view.list.accounts.length > 0 ? (
        <AccountList
          accounts={view.list.accounts}
          canWrite={canWrite}
          editing={editing}
          focusTarget={focusTarget}
          deps={deps}
          onStartRename={(accountId) => {
            setPageAlert(null);
            setEditing({ kind: 'rename', accountId });
          }}
          onCancelRename={(accountId) => {
            setEditing(null);
            setFocusTarget({ kind: 'rename-button', accountId });
          }}
          onRenameOutcome={handleRenameOutcome}
          onStartCorrect={(accountId) => {
            setPageAlert(null);
            setEditing({ kind: 'correct', accountId });
          }}
          onCancelCorrect={(accountId) => {
            setEditing(null);
            setFocusTarget({ kind: 'correct-button', accountId });
          }}
          onCorrectOutcome={handleCorrectOutcome}
          onStartDelete={(accountId, name) => {
            setPageAlert(null);
            setDeleting({ id: accountId, name });
          }}
          onSubmitStart={onSubmitStart}
          onFocused={onFocused}
        />
      ) : null}

      {loaded && role === 'not-owner' ? <p>{MEMBER_STATEMENT}</p> : null}

      {canWrite ? (
        <>
          <h2>{HEADING_CREATE}</h2>
          <CreateAccountForm deps={deps} onSubmitStart={onSubmitStart} onOutcome={handleCreateOutcome} />
        </>
      ) : null}

      {canWrite && deleting !== null ? (
        <DeleteAccountDialog
          key={deleting.id}
          target={deleting}
          deps={deps}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            setDeleting(null);
            setFocusTarget({ kind: 'delete-button', accountId: deleting.id });
          }}
          onOutcome={(result) => {
            handleDeleteOutcome(deleting, result);
          }}
        />
      ) : null}
    </>
  );
}
