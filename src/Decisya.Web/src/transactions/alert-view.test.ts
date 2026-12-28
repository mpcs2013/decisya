import { describe, expect, it } from 'vitest';
import type { LedgerFailure } from '../api/ledger';
import {
  createFailureView,
  deleteFailureView,
  editFailureView,
  extendFailureView,
  listFailureView,
  loadFailureView,
  setBalanceFailureView,
  undoFailureView,
  type SetBalancePlace,
} from './alert-view';
import * as messages from './messages';
import {
  ACCOUNT_GONE,
  BALANCE_ADJUSTMENT_LABEL,
  BALANCE_CHANGED,
  BALANCE_OUT_OF_RANGE,
  CATEGORY_STALE,
  CHANGED,
  CURRENCY_MISMATCH,
  DELETE_CHANGED,
  DELETION_GONE,
  GONE,
  INVALID,
  KIND_CHANGED,
  LEGEND_METHOD,
  LIMIT_SENTENCE,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  METHOD_ADJUSTMENT_LABEL,
  METHOD_OPENING_LABEL,
  NOT_CONFIRMED,
  OPENING_HAS_TRANSACTIONS_REASON,
  OPENING_HAS_TRANSACTIONS_REFUSED,
  OPENING_OWNER_ONLY_REASON,
  SAME_BALANCE,
  TOO_LATE,
  UNCHANGED,
  UNDO_PENDING_NOTE,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  adjustmentTooLarge,
  balanceSetMessage,
  openingDateTooFar,
  plainText,
  previewMessage,
} from './messages';
import { SESSION_ENDED, TOO_MANY_REQUESTS } from '../shared/messages';
import type { UndoLabel } from './undo-model';

// R-W32 (G1 Story 8, D7): each outcome maps to its fixed text; no text holds server detail; the
// announcer texts are built from their arguments only; and no text says a transaction is erased.

type Row<T> = [T, string, boolean];

/** The two failures every call shares; the fixed text of the others is per call. */
function shared(): Row<LedgerFailure>[] {
  return [
    [{ kind: 'session-ended' }, SESSION_ENDED, true],
    [{ kind: 'rate-limited' }, TOO_MANY_REQUESTS, false],
  ];
}

describe('the load view', () => {
  const rows: Row<LedgerFailure>[] = [
    [{ kind: 'failed' }, LOAD_FAILED, false],
    [{ kind: 'forbidden' }, LOAD_FORBIDDEN, false],
    ...shared(),
  ];

  it.each(rows)('maps %j to its text', (failure, text, signIn) => {
    expect(loadFailureView(failure)).toEqual({ text, signIn });
    expect(listFailureView(failure)).toEqual({ text, signIn });
  });
});

describe('the add form', () => {
  const rows: Row<Parameters<typeof createFailureView>[0]>[] = [
    [{ kind: 'category-unavailable' }, CATEGORY_STALE, false],
    [{ kind: 'invalid' }, INVALID, false],
    [{ kind: 'currency-mismatch' }, CURRENCY_MISMATCH, false],
    [{ kind: 'balance-out-of-range' }, BALANCE_OUT_OF_RANGE, false],
    [{ kind: 'not-found' }, GONE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];

  it.each(rows)('maps %j to its text', (result, text, signIn) => {
    expect(createFailureView(result)).toEqual({ text, signIn });
  });
});

describe('the edit dialog', () => {
  const rows: Row<Parameters<typeof editFailureView>[0]>[] = [
    [{ kind: 'invalid' }, INVALID, false],
    [{ kind: 'currency-mismatch' }, CURRENCY_MISMATCH, false],
    [{ kind: 'balance-out-of-range' }, BALANCE_OUT_OF_RANGE, false],
    [{ kind: 'changed' }, CHANGED, false],
    [{ kind: 'unchanged' }, UNCHANGED, false],
    [{ kind: 'kind-mismatch' }, KIND_CHANGED, false],
    [{ kind: 'category-unavailable' }, CATEGORY_STALE, false],
    [{ kind: 'not-found' }, GONE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];

  it.each(rows)('maps %j to its text', (result, text, signIn) => {
    expect(editFailureView(result)).toEqual({ text, signIn });
  });

  it('says that the transaction changed and the list was reloaded for a kind that does not match (G1 Story 6)', () => {
    expect(KIND_CHANGED).toBe('This transaction changed. The list has been reloaded.');
  });
});

// R-W38 (#394): every row of G1 Story 6 and the status of a success map to their fixed text.
describe('the set-balance dialog', () => {
  type Failure = Parameters<typeof setBalanceFailureView>[0];
  const rows: [Failure, 'adjustment' | 'opening', SetBalancePlace, string, boolean][] = [
    [{ kind: 'invalid' }, 'adjustment', 'dialog', INVALID, false],
    [{ kind: 'invalid' }, 'opening', 'dialog', INVALID, false],
    [{ kind: 'currency-mismatch' }, 'adjustment', 'balance', CURRENCY_MISMATCH, false],
    [{ kind: 'balance-changed' }, 'adjustment', 'dialog', BALANCE_CHANGED, false],
    [{ kind: 'balance-unchanged' }, 'adjustment', 'balance', SAME_BALANCE, false],
    [{ kind: 'adjustment-out-of-range' }, 'adjustment', 'balance', adjustmentTooLarge(true), false],
    [{ kind: 'balance-out-of-range' }, 'adjustment', 'balance', BALANCE_OUT_OF_RANGE, false],
    [{ kind: 'has-transactions' }, 'opening', 'dialog', OPENING_HAS_TRANSACTIONS_REFUSED, false],
    [{ kind: 'unchanged' }, 'opening', 'balance', UNCHANGED, false],
    [{ kind: 'date-too-far', maxDaysAhead: 45 }, 'opening', 'date', openingDateTooFar(45), false],
    [{ kind: 'date-too-far', maxDaysAhead: null }, 'opening', 'date', openingDateTooFar(null), false],
    [{ kind: 'forbidden' }, 'opening', 'dialog', OPENING_OWNER_ONLY_REASON, false],
    [{ kind: 'forbidden' }, 'adjustment', 'dialog', WRITE_FORBIDDEN, false],
    [{ kind: 'not-found' }, 'adjustment', 'dialog', ACCOUNT_GONE, false],
    [{ kind: 'not-found' }, 'opening', 'dialog', ACCOUNT_GONE, false],
    [{ kind: 'failed' }, 'adjustment', 'dialog', WRITE_FAILED, false],
    [{ kind: 'failed' }, 'opening', 'dialog', WRITE_FAILED, false],
    [{ kind: 'rate-limited' }, 'adjustment', 'dialog', TOO_MANY_REQUESTS, false],
    [{ kind: 'rate-limited' }, 'opening', 'dialog', TOO_MANY_REQUESTS, false],
    [{ kind: 'session-ended' }, 'adjustment', 'dialog', SESSION_ENDED, true],
  ];

  it.each(rows)('maps %j of %s to %s: %s', (result, method, place, text, signIn) => {
    expect(setBalanceFailureView(result, method, true)).toEqual({ place, text, signIn });
  });

  it('writes the words of G1 Story 6 exactly', () => {
    expect(INVALID).toBe('Check the fields and try again.');
    expect(CURRENCY_MISMATCH).toBe('This account uses a different currency. Reload the page and try again.');
    expect(BALANCE_CHANGED).toBe(
      'The balance changed while this dialog was open. Check the current balance and try again.',
    );
    expect(SAME_BALANCE).toBe('The new balance is the same as the current balance. Nothing was changed.');
    expect(BALANCE_OUT_OF_RANGE).toBe('This would take the balance beyond the largest amount that can be kept.');
    expect(OPENING_OWNER_ONLY_REASON).toBe('Only the owner can change an opening balance.');
    expect(ACCOUNT_GONE).toBe('This account no longer exists.');
    expect(TOO_MANY_REQUESTS).toBe('Too many requests. Wait a moment and try again.');
    expect(WRITE_FAILED).toBe('Something went wrong. Try again.');
    expect(UNCHANGED).toBe('Nothing was changed.');
    expect(openingDateTooFar(45)).toBe('The opening date can be at most 45 days in the future.');
  });

  it('points to the other method in the too-large text only when it is on offer', () => {
    const offered = setBalanceFailureView({ kind: 'adjustment-out-of-range' }, 'adjustment', true).text;
    const withheld = setBalanceFailureView({ kind: 'adjustment-out-of-range' }, 'adjustment', false).text;
    expect(withheld).toBe('The difference is too large for one adjustment.');
    expect(offered.startsWith(withheld)).toBe(true);
    expect(offered).toContain(METHOD_OPENING_LABEL);
  });

  it('says the balance was set with the amount of the answer, and the preview in the words of A10', () => {
    expect(balanceSetMessage('1,200.00 EUR')).toBe('Balance set to 1,200.00 EUR.');
    expect(previewMessage('income', '245.50 EUR', '1,200.00 EUR')).toBe(
      'An income of 245.50 EUR will be added. The new balance will be 1,200.00 EUR.',
    );
    expect(previewMessage('spending', '454.50 EUR', '500.00 EUR')).toBe(
      'A spending of 454.50 EUR will be added. The new balance will be 500.00 EUR.',
    );
  });

  it('holds the words of the dialog, so the screen and the specs say the same thing', () => {
    expect(METHOD_ADJUSTMENT_LABEL).toBe('Add an adjustment transaction');
    expect(METHOD_OPENING_LABEL).toBe('Change the opening balance');
    expect(LEGEND_METHOD).toBe('How to set the balance');
    expect(UNDO_PENDING_NOTE).toBe('Undoing a pending deletion on this page will change the balance again.');
    expect(OPENING_HAS_TRANSACTIONS_REASON).toBe(
      'This account has transactions, so its opening balance cannot be changed here. Add an adjustment transaction instead.',
    );
    expect(messages.labelNewBalance('EUR')).toBe('New balance in EUR');
    expect(BALANCE_ADJUSTMENT_LABEL).toBe('Balance adjustment');
    expect(messages.HEADING_EDIT_ADJUSTMENT).toBe('Edit balance adjustment');
  });
});

describe('the delete dialog', () => {
  const rows: Row<Parameters<typeof deleteFailureView>[0]>[] = [
    [{ kind: 'not-confirmed' }, NOT_CONFIRMED, false],
    [{ kind: 'not-found' }, GONE, false],
    [{ kind: 'changed' }, DELETE_CHANGED, false],
    [{ kind: 'balance-out-of-range' }, BALANCE_OUT_OF_RANGE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];

  it.each(rows)('maps %j to its text', (result, text, signIn) => {
    expect(deleteFailureView(result)).toEqual({ text, signIn });
  });
});

describe('the undo panel entry', () => {
  const undoRows: Row<Parameters<typeof undoFailureView>[0]>[] = [
    [{ kind: 'expired' }, TOO_LATE, false],
    [{ kind: 'not-found' }, DELETION_GONE, false],
    [{ kind: 'balance-out-of-range' }, BALANCE_OUT_OF_RANGE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];
  const extendRows: Row<Parameters<typeof extendFailureView>[0]>[] = [
    [{ kind: 'expired' }, TOO_LATE, false],
    [{ kind: 'limit' }, LIMIT_SENTENCE, false],
    [{ kind: 'not-found' }, DELETION_GONE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];

  it.each(undoRows)('maps an undo of %j to its text', (result, text, signIn) => {
    expect(undoFailureView(result)).toEqual({ text, signIn });
  });

  it.each(extendRows)('maps an extension of %j to its text', (result, text, signIn) => {
    expect(extendFailureView(result)).toEqual({ text, signIn });
  });
});

describe('the texts', () => {
  const payee: UndoLabel = { kind: 'payee', payee: 'Albert Heijn' };
  const details: UndoLabel = { kind: 'details', payee: 'Albert Heijn', date: '2026-12-10', amountText: '45.50 EUR' };
  const ordinal: UndoLabel = {
    kind: 'ordinal',
    payee: 'Albert Heijn',
    date: '2026-12-10',
    amountText: '45.50 EUR',
    position: 2,
    of: 2,
  };

  // A balance adjustment has no payee: its label parts say the fixed words (#394 A16).
  const adjustment: UndoLabel = { kind: 'payee', payee: null };
  const adjustmentDetails: UndoLabel = {
    kind: 'details',
    payee: null,
    date: '2026-12-13',
    amountText: '+245.50 EUR',
  };

  const constants: [string, string][] = Object.entries(messages).flatMap(([key, value]) =>
    typeof value === 'string' ? [[key, value] as [string, string]] : [],
  );

  const built: string[] = [
    ...[payee, details, ordinal, adjustment, adjustmentDetails].flatMap((label) => [
      plainText(messages.deletedAnnouncement(label, '1 minute')),
      plainText(messages.warningAnnouncement(label, true)),
      plainText(messages.warningAnnouncement(label, false)),
      plainText(messages.extendedAnnouncement(label, '1 minute 25 seconds', 9)),
      plainText(messages.limitAnnouncement(label)),
      plainText(messages.expiredAnnouncement(label)),
      plainText(messages.tooLateAnnouncement(label)),
      plainText(messages.goneAnnouncement(label)),
      plainText(messages.restoredAnnouncement(label)),
    ]),
    plainText(messages.addedMessage('Albert Heijn', '2026-12-10', '+45.50 EUR')),
    messages.moreShown(1),
    messages.moreShown(25),
    messages.extensionsLeftText(1),
    messages.extensionsLeftText(0),
    messages.extensionsLeftText(7),
    messages.decimalsText('JPY', 0),
    messages.moveSentence('JPY', '45.50', 'EUR'),
    messages.moveSentence('JPY', '', 'EUR'),
    messages.labelAmount('EUR'),
    // #394: the builders of the set-balance dialog.
    messages.labelNewBalance('EUR'),
    messages.methodOpeningEffect(true),
    messages.methodOpeningEffect(false),
    messages.adjustmentTooLarge(true),
    messages.adjustmentTooLarge(false),
    messages.previewMessage('income', '245.50 EUR', '1,200.00 EUR'),
    messages.previewMessage('spending', '454.50 EUR', '500.00 EUR'),
    messages.balanceSetMessage('1,200.00 EUR'),
    messages.openingDateTooFar(45),
    messages.openingDateTooFar(null),
    plainText(messages.addedMessage(null, '2026-12-13', '+245.50 EUR')),
  ];

  it('reads a non-vacuous set of constants and builders', () => {
    expect(constants.length).toBeGreaterThan(60);
    expect(built.length).toBeGreaterThan(25);
  });

  it('holds no status number, code, title, detail, trace id or header name', () => {
    const forbidden = /\bstatus\b|\bhttp\b|\bcode\b|\btitle\b|\bdetail\b|trace|ledger\.|decisya-|x-xsrf/i;
    for (const [name, text] of constants) {
      expect(text, name).not.toMatch(forbidden);
    }
    for (const text of built) {
      expect(text).not.toMatch(forbidden);
    }
  });

  it('never says a transaction is erased or removed', () => {
    const words = /\b(?:erase|erased|erasing|remove|removed|removing|permanent|permanently|purge|purged|destroyed|wiped)\b/i;
    for (const [name, text] of constants) {
      expect(text, name).not.toMatch(words);
    }
    for (const text of built) {
      expect(text).not.toMatch(words);
    }
  });

  it('builds the announcer texts from the label and the arguments only', () => {
    expect(plainText(messages.deletedAnnouncement(payee, '1 minute'))).toBe(
      'Transaction deleted: Albert Heijn. You can undo it for 1 minute.',
    );
    expect(plainText(messages.warningAnnouncement(payee, true))).toBe(
      'The undo of Albert Heijn ends in 30 seconds. You can add one more minute.',
    );
    expect(plainText(messages.warningAnnouncement(payee, false))).toBe(
      'The undo of Albert Heijn ends in 30 seconds and cannot be extended.',
    );
    expect(plainText(messages.extendedAnnouncement(payee, '1 minute 25 seconds', 9))).toBe(
      'Added one minute. The undo of Albert Heijn ends in 1 minute 25 seconds. 9 extensions left.',
    );
    expect(plainText(messages.extendedAnnouncement(payee, '1 minute 25 seconds', 1))).toContain('1 extension left.');
    expect(plainText(messages.limitAnnouncement(payee))).toBe('You cannot add more time to the undo of Albert Heijn.');
    expect(plainText(messages.expiredAnnouncement(payee))).toBe(
      'The undo window of Albert Heijn has ended. The transaction is deleted.',
    );
    expect(plainText(messages.restoredAnnouncement(payee))).toBe('Transaction restored: Albert Heijn.');
    expect(plainText(messages.addedMessage('Albert Heijn', '2026-12-10', '+45.50 EUR'))).toBe(
      'Transaction added: Albert Heijn, 2026-12-10, +45.50 EUR.',
    );
  });

  it('names an entry by date and amount, then by ordinal, when the payee repeats', () => {
    expect(plainText(messages.restoredAnnouncement(details))).toBe(
      'Transaction restored: Albert Heijn, 2026-12-10, 45.50 EUR.',
    );
    expect(plainText(messages.restoredAnnouncement(ordinal))).toBe(
      'Transaction restored: Albert Heijn, 2026-12-10, 45.50 EUR, second of two.',
    );
  });

  it('keeps the payee a member part, so the screen wraps it in bdi', () => {
    const parts = messages.restoredAnnouncement(payee);
    expect(parts.some((part) => typeof part !== 'string' && part.member === 'Albert Heijn')).toBe(true);
  });

  it('says "Balance adjustment" as plain text in every announcement and status of an adjustment (NFR-394-e)', () => {
    const texts = [
      plainText(messages.deletedAnnouncement(adjustment, '1 minute')),
      plainText(messages.warningAnnouncement(adjustment, true)),
      plainText(messages.extendedAnnouncement(adjustment, '1 minute 25 seconds', 9)),
      plainText(messages.limitAnnouncement(adjustment)),
      plainText(messages.expiredAnnouncement(adjustment)),
      plainText(messages.tooLateAnnouncement(adjustment)),
      plainText(messages.goneAnnouncement(adjustment)),
      plainText(messages.restoredAnnouncement(adjustment)),
      plainText(messages.restoredAnnouncement(adjustmentDetails)),
      plainText(messages.addedMessage(null, '2026-12-13', '+245.50 EUR')),
    ];
    for (const text of texts) {
      expect(text).toContain('Balance adjustment');
    }
    expect(plainText(messages.deletedAnnouncement(adjustment, '1 minute'))).toBe(
      'Transaction deleted: Balance adjustment. You can undo it for 1 minute.',
    );
    expect(plainText(messages.restoredAnnouncement(adjustmentDetails))).toBe(
      'Transaction restored: Balance adjustment, 2026-12-13, +245.50 EUR.',
    );
    // The fixed words are a plain string part, never a member part (they are not a member's own text).
    for (const part of messages.restoredAnnouncement(adjustment)) {
      expect(typeof part).toBe('string');
    }
    expect(plainText(messages.addedMessage(null, '2026-12-13', '+245.50 EUR'))).toBe(
      'Transaction added: Balance adjustment, 2026-12-13, +245.50 EUR.',
    );
  });

  it('keeps the thirty-second text in step with the lead time', () => {
    expect(plainText(messages.warningAnnouncement(payee, true))).toContain('30 seconds');
  });

  it('names the limit and the end of the window without a clock time', () => {
    expect(LIMIT_SENTENCE).toBe('You cannot add more time. The undo ends when the countdown reaches 0:00.');
    expect(TOO_LATE).toBe('It is too late to undo. The transaction stays deleted.');
  });

  it('builds the move sentence from the typed text, never a converted value', () => {
    expect(messages.moveSentence('JPY', '45.50', 'EUR')).toBe(
      'This account uses JPY. The amount is not converted: 45.50 EUR becomes 45.50 JPY.',
    );
    expect(messages.moveSentence('JPY', '', 'EUR')).toBe('This account uses JPY. The amount is not converted.');
  });

  it('counts the lines shown', () => {
    expect(messages.moreShown(1)).toBe('1 more line shown.');
    expect(messages.moreShown(25)).toBe('25 more lines shown.');
  });
});
