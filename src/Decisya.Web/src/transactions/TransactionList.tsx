import { useEffect, useId, useRef, type ReactElement, type RefObject } from 'react';
import { TRANSACTION_PAGE_SIZES, type TransactionLine, type TransactionPageSize } from '../api/ledger';
import type { CategoryListState } from './category-model';
import type { FocusRequest } from './focus-request';
import {
  BALANCE_AFTER,
  DELETE_ACTION,
  EDIT_ACTION,
  EMPTY_LIST,
  END_OF_LIST,
  HEADING_LIST,
  HISTORY_EXPLANATION,
  HISTORY_TAG,
  LABEL_PAGE_SIZE,
  SHOW_MORE,
} from './messages';
import { amountText, directionLabel, isHistory, signedAmountText, type RegisterView } from './register-model';
import { TransactionCategory } from './TransactionCategory';
import { TransactionSubject } from './TransactionSubject';

export interface TransactionListProps {
  readonly register: RegisterView;
  /** The category list the page holds, for the category of each line. */
  readonly categories: CategoryListState;
  /** The account's opening date: a line dated before it is history (Q3). */
  readonly openingDate: string | null;
  /** The "Transactions" h2: the page and this list both hand focus to it. */
  readonly headingRef: RefObject<HTMLHeadingElement | null>;
  readonly pageSize: TransactionPageSize;
  readonly onPageSize: (size: TransactionPageSize) => void;
  readonly onShowMore: () => void;
  /** True while "Show more" is in flight: the control tells it is working and sends nothing again. */
  readonly loadingMore: boolean;
  /** The line is bound when the control is activated, never a list position. */
  readonly onEdit: (line: TransactionLine) => void;
  readonly onDelete: (line: TransactionLine) => void;
  readonly focusRequest: FocusRequest | null;
  readonly onFocused: (seq: number) => void;
}

/** Date, payee, direction and amount, balance after, the History tag, the note, and the two controls. */
export function TransactionList(props: TransactionListProps): ReactElement {
  const { register, openingDate, headingRef, pageSize, onPageSize, onShowMore, loadingMore } = props;
  const { onEdit, onDelete, focusRequest, onFocused, categories } = props;
  const sizeId = useId();
  const elements = useRef(new Map<string, HTMLElement>());

  function keep(key: string, element: HTMLElement | null): void {
    if (element === null) {
      elements.current.delete(key);
    } else {
      elements.current.set(key, element);
    }
  }

  useEffect(() => {
    if (focusRequest === null) {
      return;
    }
    const { target } = focusRequest;
    let element: HTMLElement | null | undefined;
    switch (target.kind) {
      case 'list-heading':
        element = headingRef.current;
        break;
      case 'edit-button':
        element = elements.current.get(`${target.id}:edit`) ?? headingRef.current;
        break;
      case 'delete-button':
        element = elements.current.get(`${target.id}:delete`) ?? headingRef.current;
        break;
      case 'line':
      case 'first-new-line':
        element = elements.current.get(`${target.id}:line`) ?? headingRef.current;
        break;
      default:
        // add-date and undo-button belong to other components.
        return;
    }
    element?.focus();
    onFocused(focusRequest.seq);
  }, [focusRequest, headingRef, onFocused]);

  const { items, nextCursor } = register;

  return (
    <>
      <h2 ref={headingRef} tabIndex={-1}>
        {HEADING_LIST}
      </h2>
      <div className="field list-size">
        <label htmlFor={sizeId}>{LABEL_PAGE_SIZE}</label>
        <select
          id={sizeId}
          value={String(pageSize)}
          onChange={(event) => {
            const chosen = TRANSACTION_PAGE_SIZES.find((size) => String(size) === event.target.value);
            if (chosen !== undefined) {
              onPageSize(chosen);
            }
          }}
        >
          {TRANSACTION_PAGE_SIZES.map((size) => (
            <option key={size} value={String(size)}>
              {String(size)}
            </option>
          ))}
        </select>
      </div>

      {items.length === 0 ? (
        <p>{EMPTY_LIST}</p>
      ) : (
        <ul className="transaction-list">
          {items.map((line) => {
            const signed = signedAmountText(line.direction, line.amount);
            return (
              <li
                key={line.id}
                className="transaction"
                tabIndex={-1}
                ref={(element) => {
                  keep(`${line.id}:line`, element);
                }}
              >
                <p className="transaction-date">{line.date}</p>
                <p className="transaction-payee">
                  <TransactionSubject subject={line} />
                </p>
                <TransactionCategory line={line} categories={categories} />
                <p>
                  {directionLabel(line.direction)} {signed}
                </p>
                <p>
                  {BALANCE_AFTER}
                  {amountText(line.balanceAfter)}
                </p>
                {isHistory(line.date, openingDate) ? (
                  <p className="history">
                    <strong>{HISTORY_TAG}</strong> {HISTORY_EXPLANATION}
                  </p>
                ) : null}
                {line.note !== null && line.note !== '' ? (
                  <p className="transaction-note">
                    <bdi>{line.note}</bdi>
                  </p>
                ) : null}
                <div className="actions">
                  <button
                    type="button"
                    className="secondary"
                    ref={(element) => {
                      keep(`${line.id}:edit`, element);
                    }}
                    onClick={() => {
                      onEdit(line);
                    }}
                  >
                    {EDIT_ACTION}
                    <span className="visually-hidden">
                      {' '}
                      <TransactionSubject subject={line} />
                      {`, ${line.date}, ${signed}`}
                    </span>
                  </button>
                  <button
                    type="button"
                    className="secondary"
                    ref={(element) => {
                      keep(`${line.id}:delete`, element);
                    }}
                    onClick={() => {
                      onDelete(line);
                    }}
                  >
                    {DELETE_ACTION}
                    <span className="visually-hidden">
                      {' '}
                      <TransactionSubject subject={line} />
                      {`, ${line.date}, ${signed}`}
                    </span>
                  </button>
                </div>
              </li>
            );
          })}
        </ul>
      )}

      {nextCursor !== null ? (
        <button
          type="button"
          className="secondary"
          aria-disabled={loadingMore ? 'true' : undefined}
          onClick={onShowMore}
        >
          {SHOW_MORE}
        </button>
      ) : items.length > 0 ? (
        <p>{END_OF_LIST}</p>
      ) : null}
    </>
  );
}
