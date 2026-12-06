import { useCallback, useEffect, useMemo, useRef, useState, type ReactElement } from 'react';
import { apiFetch } from '../api/bff';
import {
  listAccounts,
  type AccountList as AccountListModel,
  type CreateResult,
  type LedgerDeps,
  type RenameResult,
} from '../api/ledger';
import { fetchOwnRole, type OwnRole } from '../api/tenancy';
import { PageHeading } from '../PageHeading';
import { AccountList, type FocusTarget } from './AccountList';
import { listFailureView, renameFailureView, type AlertView } from './alert-view';
import { CreateAccountForm } from './CreateAccountForm';
import { LimitUse } from './LimitUse';
import { EMPTY_LIST, HEADING_CREATE, HEADING_LIST, LOADING, MEMBER_STATEMENT } from './messages';
import { ProblemAlert } from './ProblemAlert';

type ListView =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ok'; readonly list: AccountListModel }
  | { readonly kind: 'failed'; readonly alert: AlertView };

export interface AccountsPageProps {
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
}

/**
 * The route element. It loads the list and the caller's own role in parallel and holds all page
 * state in memory only. Write controls exist only for a loaded list and a known owner.
 */
export function AccountsPage(props: AccountsPageProps): ReactElement {
  const { heading, onForbidden } = props;
  const [view, setView] = useState<ListView>({ kind: 'loading' });
  const [role, setRole] = useState<'unknown' | OwnRole>('unknown');
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [pageAlert, setPageAlert] = useState<AlertView | null>(null);
  const [focusTarget, setFocusTarget] = useState<FocusTarget | null>(null);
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

  function handleCreateOutcome(result: CreateResult): void {
    if (result.kind === 'created') {
      setPageAlert(null);
      setFocusTarget({ kind: 'heading', accountId: result.account.id });
      void reload();
    } else if (result.kind === 'limit-reached' || result.kind === 'failed') {
      void reload();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  function handleRenameOutcome(accountId: string, result: RenameResult): void {
    if (result.kind === 'renamed') {
      setRenamingId(null);
      setPageAlert(null);
      setFocusTarget({ kind: 'rename-button', accountId });
      // The answer already carries the new name: show it at once, then reload the whole list.
      setView((previous) =>
        previous.kind === 'ok'
          ? {
              kind: 'ok',
              list: {
                ...previous.list,
                accounts: previous.list.accounts.map((account) =>
                  account.id === accountId ? result.account : account,
                ),
              },
            }
          : previous,
      );
      void reload();
    } else if (result.kind === 'not-found') {
      setRenamingId(null);
      setPageAlert(renameFailureView(result));
      void reload();
    } else if (result.kind === 'failed') {
      void reload();
    } else if (result.kind === 'forbidden') {
      rereadRole();
    }
  }

  const loaded = view.kind === 'ok';
  const canWrite = loaded && role === 'owner';

  return (
    <>
      <PageHeading heading={heading} />
      {view.kind === 'ok' ? <LimitUse used={view.list.used} limit={view.list.limit} /> : null}
      {pageAlert !== null ? <ProblemAlert text={pageAlert.text} signIn={pageAlert.signIn} /> : null}

      <h2>{HEADING_LIST}</h2>
      {view.kind === 'loading' ? <p>{LOADING}</p> : null}
      {view.kind === 'failed' ? (
        <ProblemAlert text={view.alert.text} signIn={view.alert.signIn} />
      ) : null}
      {view.kind === 'ok' && view.list.accounts.length === 0 ? <p>{EMPTY_LIST}</p> : null}
      {view.kind === 'ok' && view.list.accounts.length > 0 ? (
        <AccountList
          accounts={view.list.accounts}
          canRename={canWrite}
          renamingId={renamingId}
          focusTarget={focusTarget}
          deps={deps}
          onStartRename={(accountId) => {
            setPageAlert(null);
            setRenamingId(accountId);
          }}
          onCancelRename={(accountId) => {
            setRenamingId(null);
            setFocusTarget({ kind: 'rename-button', accountId });
          }}
          onRenameOutcome={handleRenameOutcome}
          onFocused={onFocused}
        />
      ) : null}

      {loaded && role === 'not-owner' ? <p>{MEMBER_STATEMENT}</p> : null}

      {canWrite ? (
        <>
          <h2>{HEADING_CREATE}</h2>
          <CreateAccountForm deps={deps} onOutcome={handleCreateOutcome} />
        </>
      ) : null}
    </>
  );
}
