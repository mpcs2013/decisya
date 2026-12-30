// The shown result of the space's list as pure functions (#477 G2 Q4, Q9): how pages are joined and
// what the page says about a result. No balance and no sum: nothing is computed from amounts.

import type { TransactionSearchItem, TransactionSearchPage } from '../api/ledger';
import { END_OF_LIST, moreShown } from '../transactions/messages';
import { NO_MATCH, NO_TRANSACTIONS, countText } from './messages';

export interface ListView {
  readonly items: readonly TransactionSearchItem[];
  /** The last successful answer's count of every match, on all pages. */
  readonly count: number;
  readonly nextCursor: string | null;
  readonly pageSize: TransactionSearchPage['pageSize'];
}

export function viewOf(page: TransactionSearchPage): ListView {
  return { items: page.items, count: page.count,nextCursor: page.nextCursor, pageSize: page.pageSize };
}

/** Joins the next page. A line already shown is dropped (an edit of its date can move it). */
export function appendPage(
  current: ListView,
  next: TransactionSearchPage,
): { readonly view: ListView; readonly added: readonly TransactionSearchItem[] } {
  const shown = new Set(current.items.map((line) => line.id));
  const added: TransactionSearchItem[] = [];
  for (const line of next.items) {
    if (!shown.has(line.id)) {
      shown.add(line.id);
      added.push(line);
    }
  }
  return {
    added,
    view: {
      items: [...current.items, ...added],
      count: next.count,
      nextCursor: next.nextCursor,
      pageSize: current.pageSize,
    },
  };
}

/** What the live region says once after a first page. */
export function resultAnnouncement(count: number, filtered: boolean): string {
  if (count === 0) {
    return filtered ? NO_MATCH : NO_TRANSACTIONS;
  }
  return countText(count);
}

/** What the live region says once after "Show more". */
export function moreAnnouncement(added: number, nextCursor: string | null): string {
  return nextCursor === null ? `${moreShown(added)} ${END_OF_LIST}` : moreShown(added);
}
