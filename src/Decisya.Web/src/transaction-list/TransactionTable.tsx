import { useEffect, useRef, type ReactElement } from 'react';
import { Link } from 'react-router';
import type { Account, TransactionSearchItem } from '../api/ledger';
import { transactionsPathOf } from '../routes';
import type { CategoryListState } from '../transactions/category-model';
import { directionLabel, signedAmountText } from '../transactions/register-model';
import { TransactionCategory } from '../transactions/TransactionCategory';
import { TransactionSubject } from '../transactions/TransactionSubject';
import {
  ACCOUNT_NOT_AVAILABLE,
  COLUMN_ACCOUNT,
  COLUMN_AMOUNT,
  COLUMN_CATEGORY,
  COLUMN_DATE,
  COLUMN_PAYEE,
} from './messages';

export interface TransactionTableProps {
  readonly items: readonly TransactionSearchItem[];
  readonly accounts: readonly Account[];
  readonly categories: CategoryListState;
  /** The heading that names the table. */
  readonly labelledBy: string;
  /** The line whose first cell takes focus, once. */
  readonly focusId: string | null;
  readonly onFocused: () => void;
}

/** The column's name inside a cell, for the stacked layout only; the header cell names it otherwise. */
function CellLabel(props: { text: string }): ReactElement {
  return (
    <span className="cell-label" aria-hidden="true">
      {props.text}
    </span>
  );
}

/**
 * A real table. Below the narrow breakpoint the stylesheet stacks its rows, which takes the table
 * semantics away in browsers, so the table, row, header and cell roles are stated (#477 D7).
 */
export function TransactionTable(props: TransactionTableProps): ReactElement {
  const { items, accounts, categories, labelledBy, focusId, onFocused } = props;
  const firstCells = useRef(new Map<string, HTMLTableCellElement>());

  useEffect(() => {
    if (focusId !== null) {
      firstCells.current.get(focusId)?.focus();
      onFocused();
    }
  }, [focusId, onFocused]);

  return (
    <table className="search-table" role="table" aria-labelledby={labelledBy}>
      <thead>
        <tr role="row">
          {[COLUMN_DATE, COLUMN_ACCOUNT, COLUMN_PAYEE, COLUMN_CATEGORY, COLUMN_AMOUNT].map((column) => (
            <th key={column} scope="col" role="columnheader">
              {column}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {items.map((line) => {
          const account = accounts.find((candidate) => candidate.id === line.accountId);
          return (
            <tr key={line.id} role="row">
              <td
                // eslint-disable-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: restores cell semantics when the rows stack at 320 px
                role="cell"
                tabIndex={-1}
                ref={(element) => {
                  if (element === null) {
                    firstCells.current.delete(line.id);
                  } else {
                    firstCells.current.set(line.id, element);
                  }
                }}
              >
                <CellLabel text={COLUMN_DATE} />
                <span>{line.date}</span>
              </td>
              {/* eslint-disable-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: restores cell semantics when the rows stack at 320 px */}
              <td role="cell">
                <CellLabel text={COLUMN_ACCOUNT} />
                {account === undefined ? (
                  <span>{ACCOUNT_NOT_AVAILABLE}</span>
                ) : (
                  <Link className="account-link" to={transactionsPathOf(account.id)}>
                    <bdi>{account.name}</bdi>
                  </Link>
                )}
              </td>
              {/* eslint-disable-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: restores cell semantics when the rows stack at 320 px */}
              <td role="cell">
                <CellLabel text={COLUMN_PAYEE} />
                <span>
                  <TransactionSubject subject={line} />
                </span>
              </td>
              {/* eslint-disable-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: restores cell semantics when the rows stack at 320 px */}
              <td role="cell">
                <CellLabel text={COLUMN_CATEGORY} />
                <TransactionCategory line={line} categories={categories} />
              </td>
              {/* eslint-disable-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: restores cell semantics when the rows stack at 320 px */}
              <td role="cell">
                <CellLabel text={COLUMN_AMOUNT} />
                <span className="amount-text">
                  {`${directionLabel(line.direction)} ${signedAmountText(line.direction, line.amount)}`}
                </span>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
