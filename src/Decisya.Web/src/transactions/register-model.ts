// The register as pure functions (#417 D2, D6, D9): how pages are joined, which lines are history,
// and how a line's amount reads. No balance is computed here: every balance shown comes from the
// server's answer (A8). Amounts are formatted by formatMoney and nothing else.

import type {
  Account,
  LedgerFailure,
  ListResult,
  ListTransactionsResult,
  Money,
  TransactionLine,
  TransactionPage,
  TransactionPageSize,
} from '../api/ledger';
import { exponentOf } from '../money/currencies';
import { formatMoney } from '../money/minor-units';
import { isBefore } from '../shared/calendar-date';
import { BALANCE_ADJUSTMENT_LABEL, type Message } from './messages';

/**
 * What a transaction is called on screen (#394): the payee of an ordinary one, nothing for a
 * balance adjustment, whose name is a fixed text (A16). The kind decides; the payee text never does.
 */
export type Subject =
  | { readonly kind: 'ordinary'; readonly payee: string }
  | { readonly kind: 'balanceAdjustment'; readonly payee: null };

/** The subject of a transaction, copied member by member. */
export function subjectOf(transaction: Subject): Subject {
  return transaction.kind === 'balanceAdjustment'
    ? { kind: 'balanceAdjustment', payee: null }
    : { kind: 'ordinary', payee: transaction.payee };
}

/** The subject as message parts: the payee as a member part (the screen wraps it in bdi), or the fixed label. */
export function subjectParts(subject: Subject): Message {
  return subject.kind === 'balanceAdjustment' ? [BALANCE_ADJUSTMENT_LABEL] : [{ member: subject.payee }];
}

/** The lines shown so far, with the register's balance of the snapshot they belong to. */
export interface RegisterView {
  readonly items: readonly TransactionLine[];
  readonly balance: Money;
  readonly nextCursor: string | null;
  readonly pageSize: TransactionPageSize;
}

export type AppendResult =
  | {
      readonly kind: 'appended';
      readonly view: RegisterView;
      /** The lines that were new, in order; empty when every line was already shown. */
      readonly added: readonly TransactionLine[];
    }
  /** The balance differs: the account changed between the two reads (A8). Reload from the start. */
  | { readonly kind: 'snapshot-changed' };

/** What the two parallel reads of the page add up to (D2). */
export type LoadOutcome =
  | {
      readonly kind: 'ready';
      /** The page's own account: its name, currency and opening date. */
      readonly account: Account;
      /** Every account of the space, for the move control. */
      readonly accounts: readonly Account[];
      readonly register: RegisterView;
    }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'failed'; readonly failure: LedgerFailure };

const FAILURE_ORDER: readonly LedgerFailure['kind'][] = ['session-ended', 'forbidden', 'rate-limited', 'failed'];

function failureOf(result: ListResult | ListTransactionsResult): LedgerFailure | null {
  return FAILURE_ORDER.includes(result.kind as LedgerFailure['kind']) ? (result as LedgerFailure) : null;
}

/**
 * The page shows a loaded view only when both answers are usable, the account id is in the account
 * list, and the register's balance currency equals the account's currency. Anything else fails
 * closed: a missing account or a register 404 is "not found", the rest is a failure.
 */
export function combineLoad(
  accounts: ListResult,
  register: ListTransactionsResult,
  accountId: string,
): LoadOutcome {
  const failures = [failureOf(accounts), failureOf(register)].filter(
    (failure): failure is LedgerFailure => failure !== null,
  );
  for (const kind of FAILURE_ORDER) {
    const found = failures.find((failure) => failure.kind === kind);
    if (found !== undefined) {
      return { kind: 'failed', failure: found };
    }
  }
  if (register.kind === 'not-found') {
    return { kind: 'not-found' };
  }
  if (accounts.kind !== 'ok' || register.kind !== 'ok') {
    // A cursor refusal on the first page, or any shape this function does not know.
    return { kind: 'failed', failure: { kind: 'failed' } };
  }
  const account = accounts.list.accounts.find((candidate) => candidate.id === accountId);
  if (account === undefined) {
    return { kind: 'not-found' };
  }
  if (register.page.balance.currency !== account.currency) {
    return { kind: 'failed', failure: { kind: 'failed' } };
  }
  return { kind: 'ready', account, accounts: accounts.list.accounts, register: viewOf(register.page) };
}

export function viewOf(page: TransactionPage): RegisterView {
  return { items: page.items, balance: page.balance, nextCursor: page.nextCursor, pageSize: page.pageSize };
}

export function sameMoney(a: Money, b: Money): boolean {
  return a.minor === b.minor && a.currency === b.currency;
}

/**
 * Joins the next page to the lines shown. When the next page's balance differs from the shown
 * balance, the lines would mix two snapshots, so nothing is joined. A line whose id is already
 * shown is dropped (an edit by another person can move a line across the cursor).
 */
export function appendPage(current: RegisterView, next: TransactionPage): AppendResult {
  if (!sameMoney(current.balance, next.balance)) {
    return { kind: 'snapshot-changed' };
  }
  const shown = new Set(current.items.map((line) => line.id));
  const added: TransactionLine[] = [];
  for (const line of next.items) {
    if (!shown.has(line.id)) {
      shown.add(line.id);
      added.push(line);
    }
  }
  return {
    kind: 'appended',
    added,
    view: {
      items: [...current.items, ...added],
      balance: current.balance,
      nextCursor: next.nextCursor,
      pageSize: current.pageSize,
    },
  };
}

/**
 * A line is history when the account has an opening date and the line lies before it: the server's
 * own counting rule (a transaction counts when its date is on or after the opening date).
 */
export function isHistory(date: string, openingDate: string | null): boolean {
  return openingDate !== null && isBefore(date, openingDate);
}

/** "45.50 EUR": the amount without a sign (formatMoney, English, deterministic). */
export function amountText(money: Money): string {
  const exponent = exponentOf(money.currency);
  return exponent === null ? `${String(money.minor)} ${money.currency}` : formatMoney(money.minor, exponent, money.currency);
}

/** "+10.00 EUR" for an income and "-45.50 EUR" for a spending: the sign is text. */
export function signedAmountText(direction: 'income' | 'spending', money: Money): string {
  return `${direction === 'income' ? '+' : '-'}${amountText(money)}`;
}

export function directionLabel(direction: 'income' | 'spending'): string {
  return direction === 'income' ? 'Income' : 'Spending';
}
