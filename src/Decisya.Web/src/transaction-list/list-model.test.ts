import { describe, expect, it } from 'vitest';
import type { TransactionSearchItem, TransactionSearchPage } from '../api/ledger';
import { appendPage, moreAnnouncement, resultAnnouncement, viewOf } from './list-model';
import { NO_MATCH, NO_TRANSACTIONS, countText } from './messages';

// R-W55 (#477): joining pages and what the page says about a result.

function item(id: string): TransactionSearchItem {
  return {
    id,
    accountId: 'a',
    date: '2026-12-10',
    direction: 'spending',
    kind: 'ordinary',
    amount: { minor: 1n, currency: 'EUR' },
    payee: id,
    categoryId: null,
    subcategoryId: null,
  };
}

function page(ids: string[], count: number, nextCursor: string | null): TransactionSearchPage {
  return { items: ids.map(item), count, pageSize: 10, nextCursor };
}

describe('appendPage', () => {
  it('appends in order, skips an id already shown and takes the newest count', () => {
    const joined = appendPage(viewOf(page(['1', '2'], 4, 'c')), page(['2', '3'], 3, null));
    expect(joined.view.items.map((line) => line.id)).toEqual(['1', '2', '3']);
    expect(joined.added.map((line) => line.id)).toEqual(['3']);
    expect(joined.view.count).toBe(3);
    expect(joined.view.nextCursor).toBeNull();
  });
});

describe('the texts', () => {
  it('counts in words', () => {
    expect(countText(1)).toBe('1 transaction');
    expect(countText(75)).toBe('75 transactions');
  });

  it('announces the count, or why there is none', () => {
    expect(resultAnnouncement(120, false)).toBe('120 transactions');
    expect(resultAnnouncement(0, true)).toBe(NO_MATCH);
    expect(resultAnnouncement(0, false)).toBe(NO_TRANSACTIONS);
  });

  it('announces the number added, and the end', () => {
    expect(moreAnnouncement(10, 'c')).toBe('10 more lines shown.');
    expect(moreAnnouncement(1, null)).toBe('1 more line shown. The end of the list is reached.');
  });
});
