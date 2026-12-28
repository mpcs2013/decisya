import { describe, expect, it } from 'vitest';
import type { Account, ListResult, ListTransactionsResult, Money, TransactionLine, TransactionPage } from '../api/ledger';
import {
  amountText,
  appendPage,
  combineLoad,
  directionLabel,
  isHistory,
  sameMoney,
  signedAmountText,
  subjectOf,
  subjectParts,
  viewOf,
} from './register-model';
import { plainText } from './messages';

// R-W31: the register model. No balance is computed: lines and balances are the server's.

const eur = (minor: bigint): Money => ({ minor, currency: 'EUR' });

function line(id: string, date = '2026-12-10', balanceAfter = 95_450n): Extract<TransactionLine, { kind: 'ordinary' }> {
  return {
    id,
    accountId: '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b',
    date,
    direction: 'spending',
    kind: 'ordinary',
    amount: eur(4_550n),
    payee: `Payee ${id}`,
    note: null,
    version: '1',
    categoryId: null,
    subcategoryId: null,
    balanceAfter: eur(balanceAfter),
  };
}

function adjustmentLine(id: string): TransactionLine {
  return {
    id,
    accountId: '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b',
    date: '2026-12-13',
    direction: 'income',
    kind: 'balanceAdjustment',
    amount: eur(24_550n),
    payee: null,
    note: null,
    version: '1',
    categoryId: null,
    subcategoryId: null,
    balanceAfter: eur(120_000n),
  };
}

describe('the subject of a line (#394, R-W35)', () => {
  it('is the payee of an ordinary line, as a member part that the screen wraps in bdi', () => {
    expect(subjectOf(line('a'))).toEqual({ kind: 'ordinary', payee: 'Payee a' });
    expect(subjectParts(line('a'))).toEqual([{ member: 'Payee a' }]);
  });

  it('is the fixed words of a balance adjustment, as plain text', () => {
    expect(subjectOf(adjustmentLine('x'))).toEqual({ kind: 'balanceAdjustment', payee: null });
    expect(subjectParts(adjustmentLine('x'))).toEqual(['Balance adjustment']);
    expect(plainText(subjectParts(adjustmentLine('x')))).toBe('Balance adjustment');
  });

  it('copies the kind and the payee only, never the amount, the note or the balance', () => {
    expect(Object.keys(subjectOf(line('a'))).sort()).toEqual(['kind', 'payee']);
    expect(Object.keys(subjectOf(adjustmentLine('x'))).sort()).toEqual(['kind', 'payee']);
  });

  it('keeps a payee typed "Balance adjustment" a payee: the kind decides, never the words', () => {
    const typed: TransactionLine = { ...line('t'), payee: 'Balance adjustment' };
    expect(subjectParts(typed)).toEqual([{ member: 'Balance adjustment' }]);
    expect(subjectOf(typed).kind).toBe('ordinary');
  });
});

function page(items: TransactionLine[], balance = eur(95_450n), nextCursor: string | null = null): TransactionPage {
  return { items, balance, pageSize: 50, nextCursor };
}

describe('appendPage', () => {
  it('appends the next lines after the shown ones and takes the new cursor', () => {
    const current = viewOf(page([line('a'), line('b')], eur(95_450n), 'c1'));
    const result = appendPage(current, page([line('c'), line('d')], eur(95_450n), 'c2'));
    expect(result.kind).toBe('appended');
    if (result.kind === 'appended') {
      expect(result.view.items.map((item) => item.id)).toEqual(['a', 'b', 'c', 'd']);
      expect(result.added.map((item) => item.id)).toEqual(['c', 'd']);
      expect(result.view.nextCursor).toBe('c2');
      expect(result.view.balance).toEqual(eur(95_450n));
      expect(result.view.pageSize).toBe(50);
    }
  });

  it('drops a line whose id is already shown', () => {
    const current = viewOf(page([line('a'), line('b')], eur(95_450n), 'c1'));
    const result = appendPage(current, page([line('b'), line('c'), line('c')]));
    expect(result.kind).toBe('appended');
    if (result.kind === 'appended') {
      expect(result.view.items.map((item) => item.id)).toEqual(['a', 'b', 'c']);
      expect(result.added.map((item) => item.id)).toEqual(['c']);
      expect(result.view.nextCursor).toBeNull();
    }
  });

  it('reports a snapshot change on a different balance and joins nothing', () => {
    const current = viewOf(page([line('a')]));
    expect(appendPage(current, page([line('b')], eur(95_451n)))).toEqual({ kind: 'snapshot-changed' });
  });

  it('reports a snapshot change on a different currency', () => {
    const current = viewOf(page([line('a')]));
    expect(appendPage(current, page([line('b')], { minor: 95_450n, currency: 'JPY' }))).toEqual({
      kind: 'snapshot-changed',
    });
  });

  it('does not change the shown view in place', () => {
    const current = viewOf(page([line('a')]));
    appendPage(current, page([line('b')]));
    expect(current.items.map((item) => item.id)).toEqual(['a']);
  });
});

describe('combineLoad (D2)', () => {
  const ID = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';

  function account(id: string, currency = 'EUR'): Account {
    return {
      id,
      name: `Account ${id.slice(0, 4)}`,
      currency,
      openingBalance: { minor: 0n, currency },
      openingDate: '2026-12-01',
      balance: { minor: 123n, currency },
      holdsTransaction: true,
      openingDateDaysAhead: null,
    };
  }

  function accountsOk(...list: Account[]): ListResult {
    return { kind: 'ok', list: { accounts: list, used: list.length, limit: null } };
  }

  function registerOk(balance = eur(95_450n)): ListTransactionsResult {
    return { kind: 'ok', page: page([line('a')], balance) };
  }

  it('is ready with the page account, the whole list and the register as shown', () => {
    const other = account('a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d', 'JPY');
    const outcome = combineLoad(accountsOk(other, account(ID)), registerOk(), ID);
    expect(outcome.kind).toBe('ready');
    if (outcome.kind === 'ready') {
      expect(outcome.account.id).toBe(ID);
      expect(outcome.accounts).toHaveLength(2);
      expect(outcome.register.balance).toEqual(eur(95_450n));
      expect(outcome.register.items).toHaveLength(1);
    }
  });

  it('shows the register balance, never the balance of the account answer', () => {
    const outcome = combineLoad(accountsOk(account(ID)), registerOk(eur(7n)), ID);
    expect(outcome.kind === 'ready' && outcome.register.balance).toEqual(eur(7n));
  });

  it('is not found when the register answers 404', () => {
    expect(combineLoad(accountsOk(account(ID)), { kind: 'not-found' }, ID)).toEqual({ kind: 'not-found' });
  });

  it('is not found when the id is missing from the account list', () => {
    expect(combineLoad(accountsOk(account('a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d')), registerOk(), ID)).toEqual({
      kind: 'not-found',
    });
  });

  it('fails closed when the register currency differs from the account currency', () => {
    const outcome = combineLoad(accountsOk(account(ID, 'JPY')), registerOk(), ID);
    expect(outcome).toEqual({ kind: 'failed', failure: { kind: 'failed' } });
  });

  it('fails closed on a cursor refusal of the first page', () => {
    expect(combineLoad(accountsOk(account(ID)), { kind: 'cursor-invalid' }, ID)).toEqual({
      kind: 'failed',
      failure: { kind: 'failed' },
    });
  });

  it.each([
    ['the account list', { kind: 'failed' }, registerOk(), 'failed'],
    ['the register', accountsOk(account(ID)), { kind: 'forbidden' }, 'forbidden'],
    ['the register', accountsOk(account(ID)), { kind: 'rate-limited' }, 'rate-limited'],
    ['the register', accountsOk(account(ID)), { kind: 'session-ended' }, 'session-ended'],
  ] as const)('reports a failure of %s', (_name, accounts, register, kind) => {
    expect(combineLoad(accounts, register, ID)).toEqual({ kind: 'failed', failure: { kind } });
  });

  it('reports the most telling failure when both reads fail', () => {
    expect(combineLoad({ kind: 'failed' }, { kind: 'session-ended' }, ID)).toEqual({
      kind: 'failed',
      failure: { kind: 'session-ended' },
    });
    expect(combineLoad({ kind: 'rate-limited' }, { kind: 'forbidden' }, ID)).toEqual({
      kind: 'failed',
      failure: { kind: 'forbidden' },
    });
  });

  it('prefers a failure of the account list over a not-found register', () => {
    expect(combineLoad({ kind: 'forbidden' }, { kind: 'not-found' }, ID)).toEqual({
      kind: 'failed',
      failure: { kind: 'forbidden' },
    });
  });
});

describe('sameMoney', () => {
  it('compares amount and currency', () => {
    expect(sameMoney(eur(1n), eur(1n))).toBe(true);
    expect(sameMoney(eur(1n), eur(2n))).toBe(false);
    expect(sameMoney(eur(1n), { minor: 1n, currency: 'JPY' })).toBe(false);
  });
});

describe('isHistory (D2, Q3)', () => {
  it('is true before the opening date', () => {
    expect(isHistory('2026-11-30', '2026-12-01')).toBe(true);
  });

  it('is false on the opening date and after it', () => {
    expect(isHistory('2026-12-01', '2026-12-01')).toBe(false);
    expect(isHistory('2026-12-02', '2026-12-01')).toBe(false);
  });

  it('is false when the account has no opening date', () => {
    expect(isHistory('1990-01-01', null)).toBe(false);
  });
});

describe('amount text', () => {
  it('formats an unsigned amount with its exponent and code', () => {
    expect(amountText(eur(4_550n))).toBe('45.50 EUR');
    expect(amountText({ minor: 4_550n, currency: 'JPY' })).toBe('4,550 JPY');
    expect(amountText({ minor: 1_500_000n, currency: 'KWD' })).toBe('1,500.000 KWD');
  });

  it('writes the sign as text: plus for income, minus for spending', () => {
    expect(signedAmountText('income', eur(1_000n))).toBe('+10.00 EUR');
    expect(signedAmountText('spending', eur(4_550n))).toBe('-45.50 EUR');
  });

  it('names the direction in words', () => {
    expect(directionLabel('income')).toBe('Income');
    expect(directionLabel('spending')).toBe('Spending');
  });

  it('shows a negative running balance with its own sign', () => {
    expect(amountText(eur(-1_250n))).toBe('-12.50 EUR');
  });
});
