import { describe, expect, it } from 'vitest';
import type { LedgerFailure } from '../api/ledger';
import {
  createFailureView,
  deleteFailureView,
  editFailureView,
  extendFailureView,
  listFailureView,
  loadFailureView,
  undoFailureView,
} from './alert-view';
import * as messages from './messages';
import {
  BALANCE_OUT_OF_RANGE,
  CHANGED,
  CURRENCY_MISMATCH,
  DELETE_CHANGED,
  DELETION_GONE,
  GONE,
  INVALID,
  LIMIT_SENTENCE,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  NOT_CONFIRMED,
  TOO_LATE,
  UNCHANGED,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  plainText,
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
    [{ kind: 'not-found' }, GONE, false],
    [{ kind: 'forbidden' }, WRITE_FORBIDDEN, false],
    [{ kind: 'failed' }, WRITE_FAILED, false],
    ...shared(),
  ];

  it.each(rows)('maps %j to its text', (result, text, signIn) => {
    expect(editFailureView(result)).toEqual({ text, signIn });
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

  const constants: [string, string][] = Object.entries(messages).flatMap(([key, value]) =>
    typeof value === 'string' ? [[key, value] as [string, string]] : [],
  );

  const built: string[] = [
    ...[payee, details, ordinal].flatMap((label) => [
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
