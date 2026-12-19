import { describe, expect, it } from 'vitest';
import {
  INITIAL_UNDO_STATE,
  nextWakeAt,
  payeeKey,
  undoLabels,
  undoReducer,
  type PendingUndo,
  type UndoAction,
  type UndoEvent,
  type UndoState,
  type UndoSubject,
} from './undo-model';

// R-W30 (NFR-102, Q4, Q9, G3 S417-01): the undo offer under a fake clock. Times are page-clock
// milliseconds; nothing here reads a real clock.

const A = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d01';
const B = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d02';
const C = '0192f6c2-7b1e-7a3c-9d4e-5f6a7b8c9d03';

function subject(payee: string, date = '2026-12-10', amountText = '45.50 EUR'): UndoSubject {
  return { kind: 'ordinary', payee, date, amountText };
}

/** A balance adjustment has no payee: the kind is what names it (#394 A16). */
function adjustment(date = '2026-12-10', amountText = '45.50 EUR'): UndoSubject {
  return { kind: 'balanceAdjustment', payee: null, date, amountText };
}

function run(actions: readonly UndoAction[], from: UndoState = INITIAL_UNDO_STATE): UndoState {
  return actions.reduce(undoReducer, from);
}

function deleted(
  id: string,
  who: UndoSubject,
  sentAt = 0,
  remainingMs = 60_000,
  extensionsLeft = 10,
): UndoAction {
  return { type: 'deleted', id, subject: who, sentAt, remainingMs, extensionsLeft };
}

function entry(state: UndoState, id: string): PendingUndo {
  const found = state.entries.find((candidate) => candidate.transactionId === id);
  if (found === undefined) {
    throw new Error(`no entry ${id}`);
  }
  return found;
}

function eventsAt(state: UndoState): UndoEvent[] {
  return (state.announcement?.events ?? []).map((announced) => announced.event);
}

/** Moves the clock in steps, collecting every announced event with its time. */
function walk(
  from: UndoState,
  start: number,
  end: number,
  step = 1_000,
): { state: UndoState; events: { at: number; event: UndoEvent }[] } {
  let state = from;
  const events: { at: number; event: UndoEvent }[] = [];
  for (let now = start; now <= end; now += step) {
    const before = state.announcement?.seq ?? 0;
    state = undoReducer(state, { type: 'advance', now });
    if ((state.announcement?.seq ?? 0) !== before) {
      for (const event of eventsAt(state)) {
        events.push({ at: now, event });
      }
    }
  }
  return { state, events };
}

describe('deleted', () => {
  it('opens a pending entry whose deadline is the send instant plus the remaining time', () => {
    const state = run([deleted(A, subject('Albert Heijn'), 5_000, 60_000, 10)]);
    const opened = entry(state, A);
    expect(opened.deadline).toBe(65_000);
    expect(opened.phase).toBe('pending');
    expect(opened.generation).toBe(0);
    expect(opened.warnedGeneration).toBeNull();
    expect(opened.extensionsLeft).toBe(10);
    expect(opened.endReason).toBeNull();
  });

  it('announces the deletion once, with the server remaining time', () => {
    const state = run([deleted(A, subject('Albert Heijn'), 0, 60_000)]);
    expect(eventsAt(state)).toEqual([{ kind: 'deleted', id: A, remainingMs: 60_000 }]);
    expect(state.announcement?.seq).toBe(1);
  });

  it('keeps the extension count the server gave, whatever it is', () => {
    expect(entry(run([deleted(A, subject('x'), 0, 60_000, 17)]), A).extensionsLeft).toBe(17);
    expect(entry(run([deleted(A, subject('x'), 0, 60_000, 0)]), A).extensionsLeft).toBe(0);
  });

  it('keeps several entries, each with its own deadline and order', () => {
    const state = run([deleted(A, subject('One'), 0, 60_000), deleted(B, subject('Two'), 20_000, 60_000)]);
    expect(entry(state, A).deadline).toBe(60_000);
    expect(entry(state, B).deadline).toBe(80_000);
    expect(entry(state, A).order).toBeLessThan(entry(state, B).order);
  });

  it('replaces an older entry of the same transaction', () => {
    const state = run([deleted(A, subject('One'), 0), deleted(A, subject('One'), 90_000)]);
    expect(state.entries).toHaveLength(1);
    expect(entry(state, A).deadline).toBe(150_000);
  });
});

describe('advance: the warning (Q4)', () => {
  it('warns once at 30 seconds before the deadline and not before', () => {
    const start = run([deleted(A, subject('Albert Heijn'), 0, 60_000)]);
    const before = run([{ type: 'advance', now: 29_999 }], start);
    expect(before.announcement?.seq).toBe(1);
    expect(entry(before, A).warnedGeneration).toBeNull();
    const at = run([{ type: 'advance', now: 30_000 }], start);
    expect(eventsAt(at)).toEqual([{ kind: 'warning', id: A, canExtend: true }]);
    expect(entry(at, A).warnedGeneration).toBe(0);
    const again = run([{ type: 'advance', now: 31_000 }], at);
    expect(again).toBe(at);
  });

  it('says the offer cannot be extended when no extension is left', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000, 0)]);
    const warned = run([{ type: 'advance', now: 30_000 }], start);
    expect(eventsAt(warned)).toEqual([{ kind: 'warning', id: A, canExtend: false }]);
  });

  it('warns at once when the window is already inside the lead time', () => {
    const start = run([deleted(A, subject('x'), 0, 20_000)]);
    const warned = run([{ type: 'advance', now: 0 }], start);
    expect(eventsAt(warned)).toEqual([{ kind: 'warning', id: A, canExtend: true }]);
  });

  it('announces only the end when one wake passes both points (a sleeping tab)', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000)]);
    const woken = run([{ type: 'advance', now: 75_000 }], start);
    expect(eventsAt(woken)).toEqual([{ kind: 'expired', id: A }]);
    expect(entry(woken, A).phase).toBe('ended');
    expect(entry(woken, A).endReason).toBe('expired');
  });

  it('joins the events of one wake into one announcement', () => {
    const start = run([deleted(A, subject('One'), 0, 60_000), deleted(B, subject('Two'), 0, 60_000)]);
    const woken = run([{ type: 'advance', now: 30_000 }], start);
    expect(woken.announcement?.seq).toBe(3);
    expect(eventsAt(woken)).toEqual([
      { kind: 'warning', id: A, canExtend: true },
      { kind: 'warning', id: B, canExtend: true },
    ]);
  });

  it('gives each of several entries its own warning and end', () => {
    const start = run([deleted(A, subject('One'), 0, 60_000), deleted(B, subject('Two'), 20_000, 60_000)]);
    const { events } = walk(start, 1_000, 90_000);
    expect(events.map(({ at, event }) => `${String(at)}:${event.kind}:${event.id === A ? 'A' : 'B'}`)).toEqual([
      '30000:warning:A',
      '50000:warning:B',
      '60000:expired:A',
      '80000:expired:B',
    ]);
  });
});

describe('advance: the end', () => {
  it('ends exactly at the deadline and not a millisecond before', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000)]);
    const before = run([{ type: 'advance', now: 59_999 }], start);
    expect(entry(before, A).phase).toBe('pending');
    const at = run([{ type: 'advance', now: 60_000 }], before);
    expect(entry(at, A).phase).toBe('ended');
    expect(eventsAt(at)).toEqual([{ kind: 'expired', id: A }]);
  });

  it('ends an entry once: a second wake changes nothing', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000), { type: 'advance', now: 60_000 }]);
    expect(run([{ type: 'advance', now: 61_000 }], start)).toBe(start);
  });

  it('never ends a busy entry on the local clock', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000), { type: 'busy', id: A }]);
    const late = run([{ type: 'advance', now: 120_000 }], start);
    expect(late).toBe(start);
    expect(entry(late, A).phase).toBe('busy');
  });

  it('offers the entry again after a failed request, and ends it on the next wake if it is late', () => {
    const busy = run([deleted(A, subject('x'), 0, 60_000), { type: 'busy', id: A }]);
    const idle = run([{ type: 'idle', id: A }], busy);
    expect(entry(idle, A).phase).toBe('pending');
    const late = run([{ type: 'advance', now: 70_000 }], idle);
    expect(entry(late, A).phase).toBe('ended');
  });
});

describe('extended: the warning re-arms per deadline (Q4)', () => {
  it('re-bases on the send instant of the extension request and raises the generation', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000, 10), { type: 'advance', now: 30_000 }]);
    const extended = run(
      [
        { type: 'busy', id: A },
        { type: 'extended', id: A, sentAt: 35_000, remainingMs: 85_000, extensionsLeft: 9 },
      ],
      start,
    );
    const moved = entry(extended, A);
    expect(moved.deadline).toBe(120_000);
    expect(moved.generation).toBe(1);
    expect(moved.extensionsLeft).toBe(9);
    expect(moved.phase).toBe('pending');
    expect(eventsAt(extended)).toEqual([{ kind: 'extended', id: A, remainingMs: 85_000, extensionsLeft: 9 }]);
  });

  it('warns again 30 seconds before the new deadline (extend at 25 seconds left gives 85, next warning 55 later)', () => {
    let state = run([deleted(A, subject('x'), 0, 60_000, 10)]);
    state = run([{ type: 'advance', now: 30_000 }], state);
    state = run([{ type: 'extended', id: A, sentAt: 35_000, remainingMs: 85_000, extensionsLeft: 9 }], state);
    const quiet = run([{ type: 'advance', now: 89_999 }], state);
    expect(quiet).toBe(state);
    const warned = run([{ type: 'advance', now: 90_000 }], state);
    expect(eventsAt(warned)).toEqual([{ kind: 'warning', id: A, canExtend: true }]);
  });

  it('gives exactly four warnings for a window extended three times', () => {
    let state = run([deleted(A, subject('x'), 0, 60_000, 10)]);
    let warnings = 0;
    let now = 0;
    let deadline = 60_000;
    let extensions = 0;
    const end = 400_000;
    while (now <= end) {
      const before = state.announcement?.seq ?? 0;
      state = run([{ type: 'advance', now }], state);
      if ((state.announcement?.seq ?? 0) !== before) {
        for (const event of eventsAt(state)) {
          if (event.kind === 'warning') {
            warnings += 1;
            // Respond to the first three warnings by adding time at once.
            if (extensions < 3) {
              extensions += 1;
              deadline = now + 60_000 + (deadline - now);
              state = run(
                [
                  { type: 'extended', id: A, sentAt: now, remainingMs: deadline - now, extensionsLeft: 10 - extensions },
                ],
                state,
              );
            }
          }
        }
      }
      now += 1_000;
    }
    expect(warnings).toBe(4);
    expect(entry(state, A).phase).toBe('ended');
    expect(entry(state, A).generation).toBe(3);
  });

  it('takes extensionsLeft only from the response', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000, 12)]);
    const extended = run([{ type: 'extended', id: A, sentAt: 10_000, remainingMs: 110_000, extensionsLeft: 3 }], start);
    expect(entry(extended, A).extensionsLeft).toBe(3);
  });

  it('records the limit: zero left, countdown unchanged, offered again', () => {
    const start = run([deleted(A, subject('x'), 0, 60_000, 1), { type: 'busy', id: A }]);
    const limited = run([{ type: 'limit', id: A }], start);
    const moved = entry(limited, A);
    expect(moved.extensionsLeft).toBe(0);
    expect(moved.deadline).toBe(60_000);
    expect(moved.generation).toBe(0);
    expect(moved.phase).toBe('pending');
    expect(eventsAt(limited)).toEqual([{ kind: 'limit', id: A }]);
  });

  it('ignores an extension answer for an ended or unknown entry', () => {
    const ended = run([deleted(A, subject('x'), 0, 60_000), { type: 'advance', now: 60_000 }]);
    expect(run([{ type: 'extended', id: A, sentAt: 61_000, remainingMs: 60_000, extensionsLeft: 5 }], ended)).toBe(ended);
    expect(run([{ type: 'extended', id: B, sentAt: 0, remainingMs: 60_000, extensionsLeft: 5 }], ended)).toBe(ended);
  });
});

describe('ended and restored', () => {
  it.each(['too-late', 'gone'] as const)('ends an entry as %s and announces it once', (reason) => {
    const start = run([deleted(A, subject('Albert Heijn'), 0, 60_000), { type: 'busy', id: A }]);
    const ended = run([{ type: 'ended', id: A, reason }], start);
    expect(entry(ended, A).phase).toBe('ended');
    expect(entry(ended, A).endReason).toBe(reason);
    expect(eventsAt(ended)).toEqual([{ kind: reason, id: A }]);
    expect(run([{ type: 'ended', id: A, reason }], ended)).toBe(ended);
  });

  it('removes a restored entry and announces it with the label it had', () => {
    const start = run([deleted(A, subject('Albert Heijn'), 0, 60_000), { type: 'busy', id: A }]);
    const restored = run([{ type: 'restored', id: A }], start);
    expect(restored.entries).toHaveLength(0);
    expect(eventsAt(restored)).toEqual([{ kind: 'restored', id: A }]);
    expect(restored.announcement?.events[0]?.label).toEqual({ kind: 'payee', payee: 'Albert Heijn' });
  });

  it('keeps ended entries until they are cleared, and clears only those', () => {
    const state = run([
      deleted(A, subject('One'), 0, 60_000),
      deleted(B, subject('Two'), 0, 90_000),
      { type: 'advance', now: 60_000 },
    ]);
    expect(state.entries.map((e) => e.phase)).toEqual(['ended', 'pending']);
    const cleared = run([{ type: 'clear-ended' }], state);
    expect(cleared.entries.map((e) => e.transactionId)).toEqual([B]);
    expect(run([{ type: 'clear-ended' }], cleared)).toBe(cleared);
  });
});

describe('nextWakeAt', () => {
  it('is null with no entry and with only ended entries', () => {
    expect(nextWakeAt([], 0)).toBeNull();
    const ended = run([deleted(A, subject('x'), 0, 60_000), { type: 'advance', now: 60_000 }]);
    expect(nextWakeAt(ended.entries, 61_000)).toBeNull();
  });

  it('returns the next change of the shown second when that is the earliest', () => {
    const state = run([deleted(A, subject('x'), 0, 60_000)]);
    expect(nextWakeAt(state.entries, 0)).toBe(1_000);
    expect(nextWakeAt(state.entries, 100)).toBe(1_000);
    expect(nextWakeAt(state.entries, 1_000)).toBe(2_000);
  });

  it('returns the warning point when it falls before the next second change', () => {
    const state = run([deleted(A, subject('x'), 0, 60_000)]);
    expect(nextWakeAt(state.entries, 29_500)).toBe(30_000);
  });

  it('returns the deadline once the warning is done and it is the nearest point', () => {
    const state = run([deleted(A, subject('x'), 0, 60_000), { type: 'advance', now: 30_000 }]);
    expect(nextWakeAt(state.entries, 59_500)).toBe(60_000);
  });

  it('returns now when a warning or a deadline is already due', () => {
    const state = run([deleted(A, subject('x'), 0, 20_000)]);
    expect(nextWakeAt(state.entries, 0)).toBe(0);
    expect(nextWakeAt(state.entries, 25_000)).toBe(25_000);
  });

  it('takes the earliest of several entries', () => {
    const state = run([deleted(A, subject('One'), 0, 60_000), deleted(B, subject('Two'), 0, 40_000)]);
    expect(nextWakeAt(state.entries, 9_500)).toBe(10_000);
    // At 10 000 the second entry's warning is due, so the wake is now.
    expect(nextWakeAt(state.entries, 10_000)).toBe(10_000);
    const warned = run([{ type: 'advance', now: 10_000 }], state);
    expect(nextWakeAt(warned.entries, 10_000)).toBe(11_000);
  });

  it('keeps a busy entry on the second boundary only', () => {
    const state = run([deleted(A, subject('x'), 0, 60_000), { type: 'busy', id: A }]);
    expect(nextWakeAt(state.entries, 29_500)).toBe(30_000);
    expect(nextWakeAt(state.entries, 59_500)).toBe(60_000);
    expect(nextWakeAt(state.entries, 60_500)).toBeNull();
  });
});

describe('undoLabels (Q9)', () => {
  function labelsOf(...subjects: UndoSubject[]): ReturnType<typeof undoLabels> {
    const ids = [A, B, C];
    const state = run(subjects.map((who, index) => deleted(ids[index] ?? A, who)));
    return undoLabels(state.entries);
  }

  it('uses the payee alone when it is the only one', () => {
    expect(labelsOf(subject('Albert Heijn')).get(A)).toEqual({ kind: 'payee', payee: 'Albert Heijn' });
  });

  it('adds date and amount when two entries share a payee', () => {
    const labels = labelsOf(subject('Albert Heijn', '2026-12-10', '45.50 EUR'), subject('Albert Heijn', '2026-12-11', '12.00 EUR'));
    expect(labels.get(A)).toEqual({ kind: 'details', payee: 'Albert Heijn', date: '2026-12-10', amountText: '45.50 EUR' });
    expect(labels.get(B)).toEqual({ kind: 'details', payee: 'Albert Heijn', date: '2026-12-11', amountText: '12.00 EUR' });
  });

  it('adds the ordinal by deletion order when payee, date and amount are all equal', () => {
    const labels = labelsOf(subject('Albert Heijn'), subject('Albert Heijn'));
    expect(labels.get(A)).toMatchObject({ kind: 'ordinal', position: 1, of: 2 });
    expect(labels.get(B)).toMatchObject({ kind: 'ordinal', position: 2, of: 2 });
  });

  it('keeps a distinct entry on date and amount when only two of three are equal', () => {
    const labels = labelsOf(subject('Albert Heijn'), subject('Albert Heijn'), subject('Albert Heijn', '2026-12-11', '1.00 EUR'));
    expect(labels.get(A)).toMatchObject({ kind: 'ordinal', position: 1, of: 2 });
    expect(labels.get(B)).toMatchObject({ kind: 'ordinal', position: 2, of: 2 });
    expect(labels.get(C)).toMatchObject({ kind: 'details' });
  });

  it('never gives two entries the same label', () => {
    const labels = labelsOf(subject('Albert Heijn'), subject('Albert Heijn'), subject('Albert Heijn'));
    const texts = [A, B, C].map((id) => JSON.stringify(labels.get(id)));
    expect(new Set(texts).size).toBe(3);
  });

  it('grows a label when a second entry with the same payee arrives, and shrinks it when that one leaves', () => {
    const one = run([deleted(A, subject('ACME'))]);
    expect(undoLabels(one.entries).get(A)?.kind).toBe('payee');
    const two = run([deleted(B, subject('ACME', '2026-12-11', '1.00 EUR'))], one);
    expect(undoLabels(two.entries).get(A)?.kind).toBe('details');
    const back = run([{ type: 'restored', id: B }], two);
    expect(undoLabels(back.entries).get(A)?.kind).toBe('payee');
  });

  // G3 S417-01, T417-04: "same payee" is decided on a normalised key.
  it.each([
    ['a zero-width space', 'ACME', 'ACME​'],
    ['a case difference', 'ACME', 'acme'],
    ['a soft hyphen', 'ACME', 'AC­ME'],
    ['a right-to-left override', 'ACME', '‮ACME'],
    ['a word joiner and a byte order mark', 'ACME', '⁠ACME﻿'],
    ['an NFC and an NFD form', 'café', 'café'],
  ])('treats %s as the same payee and gives both date and amount', (_name, first, second) => {
    const labels = labelsOf(subject(first, '2026-12-10', '1.00 EUR'), subject(second, '2026-12-11', '2.00 EUR'));
    expect(labels.get(A)?.kind).toBe('details');
    expect(labels.get(B)?.kind).toBe('details');
  });

  it('shows the payee exactly as typed, however it is compared', () => {
    const labels = labelsOf(subject('ACME'), subject('ACME​', '2026-12-11', '2.00 EUR'));
    expect(labels.get(B)).toMatchObject({ payee: 'ACME​' });
    expect(labels.get(A)).toMatchObject({ payee: 'ACME' });
  });

  it('gives an ordinal to two payees that differ only in ignorable characters when the rest is equal', () => {
    const labels = labelsOf(subject('ACME'), subject('ACME​'));
    expect(labels.get(A)).toMatchObject({ kind: 'ordinal', position: 1, of: 2 });
    expect(labels.get(B)).toMatchObject({ kind: 'ordinal', position: 2, of: 2 });
  });

  it('keeps different payees apart', () => {
    const labels = labelsOf(subject('ACME'), subject('ACME Ltd'));
    expect(labels.get(A)?.kind).toBe('payee');
    expect(labels.get(B)?.kind).toBe('payee');
  });

  // #394 (R-W35, O-1): an adjustment has no payee; its label is the fixed words, told apart by date and amount.
  it('names an adjustment by the kind alone, with no payee', () => {
    expect(labelsOf(adjustment()).get(A)).toEqual({ kind: 'payee', payee: null });
  });

  it('gives two adjustments their date and amount, and an ordinal when those are equal too', () => {
    const apart = labelsOf(adjustment('2026-12-10', '45.50 EUR'), adjustment('2026-12-11', '12.00 EUR'));
    expect(apart.get(A)).toEqual({ kind: 'details', payee: null, date: '2026-12-10', amountText: '45.50 EUR' });
    expect(apart.get(B)).toEqual({ kind: 'details', payee: null, date: '2026-12-11', amountText: '12.00 EUR' });
    const same = labelsOf(adjustment(), adjustment());
    expect(same.get(A)).toMatchObject({ kind: 'ordinal', position: 1, of: 2 });
    expect(same.get(B)).toMatchObject({ kind: 'ordinal', position: 2, of: 2 });
  });

  it('counts an adjustment and an ordinary payee typed "Balance adjustment" as the same subject, so labels never collide', () => {
    const labels = labelsOf(adjustment('2026-12-10', '45.50 EUR'), subject('Balance adjustment', '2026-12-10', '45.50 EUR'));
    expect(labels.get(A)?.kind).toBe('ordinal');
    expect(labels.get(B)?.kind).toBe('ordinal');
    expect(labels.get(A)).not.toEqual(labels.get(B));
    const differing = labelsOf(adjustment('2026-12-10', '45.50 EUR'), subject('balance ADJUSTMENT', '2026-12-11', '1.00 EUR'));
    expect(differing.get(A)).toMatchObject({ kind: 'details', payee: null });
    expect(differing.get(B)).toMatchObject({ kind: 'details', payee: 'balance ADJUSTMENT' });
  });

  it('keeps an adjustment apart from another payee', () => {
    const labels = labelsOf(adjustment(), subject('Albert Heijn'));
    expect(labels.get(A)?.kind).toBe('payee');
    expect(labels.get(B)?.kind).toBe('payee');
  });

  it('keeps the subject of the entry as it was bound when the deletion was confirmed', () => {
    const state = run([deleted(A, adjustment())]);
    expect(entry(state, A).subject).toEqual({ kind: 'balanceAdjustment', payee: null, date: '2026-12-10', amountText: '45.50 EUR' });
  });
});

describe('payeeKey', () => {
  it('normalises, strips ignorable code points and lower-cases', () => {
    expect(payeeKey('‮AC​ME­')).toBe('acme');
    expect(payeeKey('Café')).toBe(payeeKey('Café'));
  });
});
