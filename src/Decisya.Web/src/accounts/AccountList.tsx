import { useEffect, useRef, type ReactElement } from 'react';
import { Link } from 'react-router';
import type { Account, CorrectResult, LedgerDeps, RenameResult } from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { formatMoney } from '../money/minor-units';
import { transactionsPathOf } from '../routes';
import { CorrectOpeningBalanceForm } from './CorrectOpeningBalanceForm';
import {
  CORRECT_ACTION,
  DELETE_ACTION,
  HAS_TRANSACTIONS_SENTENCE,
  RENAME_ACTION,
  TRANSACTIONS_ACTION,
  futureDateWarning,
} from './messages';
import { RenameAccountForm } from './RenameAccountForm';

/** Where focus goes once the account is on screen: after a create, a close, a cancel or a refusal. */
export interface FocusTarget {
  readonly kind: 'heading' | 'rename-button' | 'correct-button' | 'delete-button';
  readonly accountId: string;
}

/** The one inline form that is open in the whole list, bound to an account id. */
export interface EditingForm {
  readonly kind: 'rename' | 'correct';
  readonly accountId: string;
}

export interface AccountListProps {
  readonly accounts: readonly Account[];
  /** True only for a known owner with a loaded list: the one place write controls come from. */
  readonly canWrite: boolean;
  readonly editing: EditingForm | null;
  readonly focusTarget: FocusTarget | null;
  readonly deps: LedgerDeps;
  readonly onStartRename: (accountId: string) => void;
  readonly onCancelRename: (accountId: string) => void;
  readonly onRenameOutcome: (accountId: string, result: RenameResult) => void;
  readonly onStartCorrect: (accountId: string) => void;
  readonly onCancelCorrect: (accountId: string) => void;
  readonly onCorrectOutcome: (accountId: string, result: CorrectResult) => void;
  /** The id and the name are bound here, when the control is activated. */
  readonly onStartDelete: (accountId: string, name: string) => void;
  readonly onSubmitStart: () => void;
  readonly onFocused: () => void;
}

interface ItemProps extends Omit<AccountListProps, 'accounts' | 'editing'> {
  readonly account: Account;
  readonly editing: 'rename' | 'correct' | null;
}

function AccountItem(props: ItemProps): ReactElement {
  const { account, canWrite, editing, focusTarget, deps } = props;
  const { onStartRename, onCancelRename, onRenameOutcome } = props;
  const { onStartCorrect, onCancelCorrect, onCorrectOutcome, onStartDelete } = props;
  const { onSubmitStart, onFocused } = props;
  const headingRef = useRef<HTMLHeadingElement>(null);
  const renameRef = useRef<HTMLButtonElement>(null);
  const correctRef = useRef<HTMLButtonElement>(null);
  const deleteRef = useRef<HTMLButtonElement>(null);
  const exponent = exponentOf(account.balance.currency);
  const mine = focusTarget !== null && focusTarget.accountId === account.id ? focusTarget.kind : null;

  useEffect(() => {
    if (mine === null) {
      return;
    }
    const buttons = {
      heading: headingRef,
      'rename-button': renameRef,
      'correct-button': correctRef,
      'delete-button': deleteRef,
    };
    // A control that is gone (the role changed, the account now holds a transaction) hands
    // focus to the account's own heading: it never falls to the body.
    const target = buttons[mine].current ?? headingRef.current;
    if (target !== null) {
      target.focus();
      onFocused();
    }
  }, [mine, editing, onFocused]);

  const offersWrites = canWrite && !account.holdsTransaction;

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
      {/* #417 D1: the link to the account's own page; the name makes each row's link distinct. */}
      <p>
        <Link to={transactionsPathOf(account.id)}>
          {TRANSACTIONS_ACTION}
          <span className="visually-hidden">
            {' of '}
            <bdi>{account.name}</bdi>
          </span>
        </Link>
      </p>
      {/* Text, never colour alone; static, so nothing is announced twice. The number is the server's. */}
      {account.openingDateDaysAhead !== null ? <p>{futureDateWarning(account.openingDateDaysAhead)}</p> : null}
      {account.holdsTransaction ? <p>{HAS_TRANSACTIONS_SENTENCE}</p> : null}
      {canWrite && editing !== 'rename' ? (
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
      {offersWrites && editing !== 'correct' ? (
        <button
          type="button"
          ref={correctRef}
          onClick={() => {
            onStartCorrect(account.id);
          }}
        >
          {CORRECT_ACTION}
          <span className="visually-hidden">
            {' of '}
            <bdi>{account.name}</bdi>
          </span>
        </button>
      ) : null}
      {offersWrites ? (
        <button
          type="button"
          className="secondary"
          ref={deleteRef}
          onClick={() => {
            onStartDelete(account.id, account.name);
          }}
        >
          {DELETE_ACTION}
          <span className="visually-hidden">
            {' '}
            <bdi>{account.name}</bdi>
          </span>
        </button>
      ) : null}
      {canWrite && editing === 'rename' ? (
        <RenameAccountForm
          account={account}
          deps={deps}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            onCancelRename(account.id);
          }}
          onOutcome={(result) => {
            onRenameOutcome(account.id, result);
          }}
        />
      ) : null}
      {offersWrites && editing === 'correct' ? (
        <CorrectOpeningBalanceForm
          account={account}
          deps={deps}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            onCancelCorrect(account.id);
          }}
          onOutcome={(result) => {
            onCorrectOutcome(account.id, result);
          }}
        />
      ) : null}
    </li>
  );
}

export function AccountList(props: AccountListProps): ReactElement {
  const { accounts, editing, ...rest } = props;
  return (
    <ul className="account-list">
      {accounts.map((account) => (
        <AccountItem
          key={account.id}
          account={account}
          editing={editing !== null && editing.accountId === account.id ? editing.kind : null}
          {...rest}
        />
      ))}
    </ul>
  );
}
