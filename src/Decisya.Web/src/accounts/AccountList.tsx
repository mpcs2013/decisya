import { useEffect, useRef, type ReactElement } from 'react';
import type { Account, LedgerDeps, RenameResult } from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { formatMoney } from '../money/minor-units';
import { RENAME_ACTION } from './messages';
import { RenameAccountForm } from './RenameAccountForm';

/** Where focus goes once the account is on screen: after a create, or after a rename or cancel. */
export interface FocusTarget {
  readonly kind: 'heading' | 'rename-button';
  readonly accountId: string;
}

export interface AccountListProps {
  readonly accounts: readonly Account[];
  /** True only for a known owner with a loaded list: the one place rename controls come from. */
  readonly canRename: boolean;
  readonly renamingId: string | null;
  readonly focusTarget: FocusTarget | null;
  readonly deps: LedgerDeps;
  readonly onStartRename: (accountId: string) => void;
  readonly onCancelRename: (accountId: string) => void;
  readonly onRenameOutcome: (accountId: string, result: RenameResult) => void;
  readonly onFocused: () => void;
}

interface ItemProps {
  readonly account: Account;
  readonly canRename: boolean;
  readonly renaming: boolean;
  readonly focusTarget: FocusTarget | null;
  readonly deps: LedgerDeps;
  readonly onStartRename: (accountId: string) => void;
  readonly onCancelRename: (accountId: string) => void;
  readonly onRenameOutcome: (accountId: string, result: RenameResult) => void;
  readonly onFocused: () => void;
}

function AccountItem(props: ItemProps): ReactElement {
  const { account, canRename, renaming, focusTarget, deps } = props;
  const { onStartRename, onCancelRename, onRenameOutcome, onFocused } = props;
  const headingRef = useRef<HTMLHeadingElement>(null);
  const renameRef = useRef<HTMLButtonElement>(null);
  const exponent = exponentOf(account.balance.currency);
  const mine = focusTarget !== null && focusTarget.accountId === account.id ? focusTarget.kind : null;

  useEffect(() => {
    if (mine === 'heading' && headingRef.current !== null) {
      headingRef.current.focus();
      onFocused();
    } else if (mine === 'rename-button' && renameRef.current !== null) {
      renameRef.current.focus();
      onFocused();
    }
  }, [mine, renaming, onFocused]);

  return (
    <li className="account">
      {/* The name is text only; dir="auto" and bdi keep a bidi control inside the name. */}
      <h3 ref={headingRef} tabIndex={-1} dir="auto">
        {account.name}
      </h3>
      <p>Currency: {account.currency}</p>
      <p>
        Balance:{' '}
        {exponent === null ? account.balance.currency : formatMoney(account.balance.minor, exponent, account.balance.currency)}
      </p>
      {canRename && !renaming ? (
        <button
          type="button"
          ref={renameRef}
          onClick={() => {
            onStartRename(account.id);
          }}
        >
          {RENAME_ACTION}
          <span className="visually-hidden">
            {' '}
            <bdi>{account.name}</bdi>
          </span>
        </button>
      ) : null}
      {canRename && renaming ? (
        <RenameAccountForm
          account={account}
          deps={deps}
          onCancel={() => {
            onCancelRename(account.id);
          }}
          onOutcome={(result) => {
            onRenameOutcome(account.id, result);
          }}
        />
      ) : null}
    </li>
  );
}

export function AccountList(props: AccountListProps): ReactElement {
  const { accounts, renamingId, ...rest } = props;
  return (
    <ul className="account-list">
      {accounts.map((account) => (
        <AccountItem
          key={account.id}
          account={account}
          renaming={renamingId === account.id}
          canRename={rest.canRename}
          focusTarget={rest.focusTarget}
          deps={rest.deps}
          onStartRename={rest.onStartRename}
          onCancelRename={rest.onCancelRename}
          onRenameOutcome={rest.onRenameOutcome}
          onFocused={rest.onFocused}
        />
      ))}
    </ul>
  );
}
