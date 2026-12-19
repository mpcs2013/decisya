// The undo offer as a pure reducer (#417 D4). It is the only state of the offer: it lives in the
// page's memory (Q6), is keyed by transaction id, and looks at time in exactly one action, advance.
// The deadline is the page-clock instant a request was sent plus the server's remaining time; the
// server's own wall-clock instant is never used. A warning is due 30 seconds before every deadline,
// again after each successful extension. The server's count of extensions left is the only count.

import { BALANCE_ADJUSTMENT_LABEL } from './messages';
import type { Subject } from './register-model';
import { WARNING_LEAD_MS, nextSecondBoundary } from './undo-time';

/**
 * What an entry names: bound when "Delete" was confirmed (S393-02), never read from the list again.
 * The subject is the payee of an ordinary transaction, or nothing for a balance adjustment (#394).
 */
export type UndoSubject = Subject & {
  readonly date: string;
  readonly amountText: string;
};

export type UndoPhase = 'pending' | 'busy' | 'ended';
export type UndoEndReason = 'expired' | 'too-late' | 'gone';

export interface PendingUndo {
  readonly transactionId: string;
  readonly subject: UndoSubject;
  /** Local sequence of the deletion, for the ordinal fallback of the labels (Q9). */
  readonly order: number;
  /** A PageClock instant in milliseconds. */
  readonly deadline: number;
  /** 0 after the delete, plus one per successful extension. */
  readonly generation: number;
  readonly warnedGeneration: number | null;
  /** The server's count; never a constant (Q4). */
  readonly extensionsLeft: number;
  readonly phase: UndoPhase;
  readonly endReason: UndoEndReason | null;
}

export type UndoEvent =
  | { readonly kind: 'deleted'; readonly id: string; readonly remainingMs: number }
  | { readonly kind: 'warning'; readonly id: string; readonly canExtend: boolean }
  | {
      readonly kind: 'extended';
      readonly id: string;
      readonly remainingMs: number;
      readonly extensionsLeft: number;
    }
  | { readonly kind: 'limit'; readonly id: string }
  | { readonly kind: 'expired'; readonly id: string }
  | { readonly kind: 'too-late'; readonly id: string }
  | { readonly kind: 'gone'; readonly id: string }
  | { readonly kind: 'restored'; readonly id: string };

/** The shortest label that tells this entry from every other entry (Q9). */
export type UndoLabel =
  | { readonly kind: 'payee'; readonly payee: string | null }
  | { readonly kind: 'details'; readonly payee: string | null; readonly date: string; readonly amountText: string }
  | {
      readonly kind: 'ordinal';
      /** Null for a balance adjustment: the screen then says "Balance adjustment". */
      readonly payee: string | null;
      readonly date: string;
      readonly amountText: string;
      /** From 1, by deletion order among the entries that are otherwise equal. */
      readonly position: number;
      readonly of: number;
    };

/** An event with the label its entry had when it happened, so an entry that leaves can still be named. */
export interface AnnouncedEvent {
  readonly event: UndoEvent;
  readonly label: UndoLabel;
}

/** The events of one change, announced together as one message. */
export interface UndoAnnouncement {
  readonly seq: number;
  readonly events: readonly AnnouncedEvent[];
}

export interface UndoState {
  readonly entries: readonly PendingUndo[];
  readonly announcement: UndoAnnouncement | null;
  readonly nextOrder: number;
}

export const INITIAL_UNDO_STATE: UndoState = { entries: [], announcement: null, nextOrder: 0 };

export type UndoAction =
  | {
      readonly type: 'deleted';
      readonly id: string;
      readonly subject: UndoSubject;
      /** The page-clock instant at which the delete request was sent. */
      readonly sentAt: number;
      readonly remainingMs: number;
      readonly extensionsLeft: number;
    }
  /** Undo or "Add time" was sent: the countdown keeps showing but does not end locally. */
  | { readonly type: 'busy'; readonly id: string }
  /** The request got no usable answer: the entry is offered again. */
  | { readonly type: 'idle'; readonly id: string }
  | {
      readonly type: 'extended';
      readonly id: string;
      readonly sentAt: number;
      readonly remainingMs: number;
      readonly extensionsLeft: number;
    }
  | { readonly type: 'limit'; readonly id: string }
  | { readonly type: 'ended'; readonly id: string; readonly reason: 'too-late' | 'gone' }
  | { readonly type: 'restored'; readonly id: string }
  | { readonly type: 'advance'; readonly now: number }
  | { readonly type: 'clear-ended' };

// ---------------------------------------------------------------------------------------------
// Labels (Q9, S417-01)
// ---------------------------------------------------------------------------------------------

// Default-ignorable and bidirectional code points: U+00AD, U+200B to U+200F, U+202A to U+202E,
// U+2060 to U+2069 and U+FEFF. They are removed from the comparison key only.
const IGNORABLE = /[­​-‏‪-‮⁠-⁩﻿]/g;

/** The key that decides "same payee": NFC, ignorable code points removed, lower-cased. Never shown. */
export function payeeKey(payee: string): string {
  return payee.normalize('NFC').replace(IGNORABLE, '').toLowerCase();
}

/**
 * The text that stands for the subject on screen: the payee, or the fixed words of a balance
 * adjustment. The comparison key of the labels is built from it, so an adjustment and an ordinary
 * payee typed "Balance adjustment" count as the same subject and both get date and amount (O-1).
 */
function shownSubject(subject: Subject): string {
  return subject.kind === 'balanceAdjustment' ? BALANCE_ADJUSTMENT_LABEL : subject.payee;
}

/**
 * The shortest distinguishing label per entry: the payee alone when no other entry has the same
 * payee key; otherwise payee, date and amount; when those are equal too, an ordinal by deletion
 * order. The payee is shown exactly as typed.
 */
export function undoLabels(entries: readonly PendingUndo[]): ReadonlyMap<string, UndoLabel> {
  const byPayee = new Map<string, PendingUndo[]>();
  for (const entry of entries) {
    const key = payeeKey(shownSubject(entry.subject));
    byPayee.set(key, [...(byPayee.get(key) ?? []), entry]);
  }
  const labels = new Map<string, UndoLabel>();
  for (const entry of entries) {
    const { payee, date, amountText } = entry.subject;
    const samePayee = byPayee.get(payeeKey(shownSubject(entry.subject))) ?? [entry];
    if (samePayee.length === 1) {
      labels.set(entry.transactionId, { kind: 'payee', payee });
      continue;
    }
    const sameDetails = samePayee
      .filter((other) => other.subject.date === date && other.subject.amountText === amountText)
      .sort((a, b) => a.order - b.order);
    if (sameDetails.length === 1) {
      labels.set(entry.transactionId, { kind: 'details', payee, date, amountText });
      continue;
    }
    const position = sameDetails.findIndex((other) => other.transactionId === entry.transactionId) + 1;
    labels.set(entry.transactionId, {
      kind: 'ordinal',
      payee,
      date,
      amountText,
      position,
      of: sameDetails.length,
    });
  }
  return labels;
}

// ---------------------------------------------------------------------------------------------
// Time
// ---------------------------------------------------------------------------------------------

/**
 * The next page-clock instant at which something must happen: the shown second of an entry
 * changes, a warning falls due, or a deadline passes. Null when nothing is waiting.
 */
export function nextWakeAt(entries: readonly PendingUndo[], now: number): number | null {
  const candidates: number[] = [];
  for (const entry of entries) {
    if (entry.phase === 'ended') {
      continue;
    }
    const remaining = entry.deadline - now;
    if (remaining > 0) {
      candidates.push(now + nextSecondBoundary(remaining));
    }
    if (entry.phase === 'pending') {
      const warningAt = entry.deadline - WARNING_LEAD_MS;
      if (entry.warnedGeneration !== entry.generation) {
        candidates.push(warningAt > now ? warningAt : now);
      }
      candidates.push(entry.deadline > now ? entry.deadline : now);
    }
  }
  let earliest: number | null = null;
  for (const candidate of candidates) {
    if (earliest === null || candidate < earliest) {
      earliest = candidate;
    }
  }
  return earliest;
}

// ---------------------------------------------------------------------------------------------
// The reducer
// ---------------------------------------------------------------------------------------------

function announce(
  state: UndoState,
  entries: readonly PendingUndo[],
  events: readonly UndoEvent[],
  labelled: readonly PendingUndo[],
): UndoState {
  if (events.length === 0) {
    return { ...state, entries };
  }
  const labels = undoLabels(labelled);
  const announced: AnnouncedEvent[] = [];
  for (const event of events) {
    const label = labels.get(event.id);
    if (label !== undefined) {
      announced.push({ event, label });
    }
  }
  return {
    ...state,
    entries,
    announcement: { seq: (state.announcement?.seq ?? 0) + 1, events: announced },
  };
}

function entryOf(state: UndoState, id: string): PendingUndo | undefined {
  return state.entries.find((entry) => entry.transactionId === id);
}

function replaceEntry(
  entries: readonly PendingUndo[],
  id: string,
  update: (entry: PendingUndo) => PendingUndo,
): PendingUndo[] {
  return entries.map((entry) => (entry.transactionId === id ? update(entry) : entry));
}

function advance(state: UndoState, now: number): UndoState {
  const events: UndoEvent[] = [];
  const entries = state.entries.map((entry): PendingUndo => {
    // A busy entry never ends on the local clock: the server's answer decides.
    if (entry.phase !== 'pending') {
      return entry;
    }
    const remaining = entry.deadline - now;
    if (remaining <= 0) {
      // When one wake crosses both points (a sleeping tab), only the end is announced.
      events.push({ kind: 'expired', id: entry.transactionId });
      return { ...entry, phase: 'ended', endReason: 'expired' };
    }
    if (remaining <= WARNING_LEAD_MS && entry.warnedGeneration !== entry.generation) {
      events.push({ kind: 'warning', id: entry.transactionId, canExtend: entry.extensionsLeft > 0 });
      return { ...entry, warnedGeneration: entry.generation };
    }
    return entry;
  });
  if (events.length === 0) {
    return state;
  }
  return announce(state, entries, events, entries);
}

export function undoReducer(state: UndoState, action: UndoAction): UndoState {
  switch (action.type) {
    case 'deleted': {
      const entry: PendingUndo = {
        transactionId: action.id,
        subject: action.subject,
        order: state.nextOrder,
        deadline: action.sentAt + action.remainingMs,
        generation: 0,
        warnedGeneration: null,
        extensionsLeft: action.extensionsLeft,
        phase: 'pending',
        endReason: null,
      };
      const entries = [...state.entries.filter((other) => other.transactionId !== action.id), entry];
      return announce({ ...state, nextOrder: state.nextOrder + 1 }, entries, [
        { kind: 'deleted', id: action.id, remainingMs: action.remainingMs },
      ], entries);
    }
    case 'busy': {
      const entry = entryOf(state, action.id);
      if (entry?.phase !== 'pending') {
        return state;
      }
      return { ...state, entries: replaceEntry(state.entries, action.id, (e) => ({ ...e, phase: 'busy' })) };
    }
    case 'idle': {
      const entry = entryOf(state, action.id);
      if (entry?.phase !== 'busy') {
        return state;
      }
      return { ...state, entries: replaceEntry(state.entries, action.id, (e) => ({ ...e, phase: 'pending' })) };
    }
    case 'extended': {
      const entry = entryOf(state, action.id);
      if (entry === undefined || entry.phase === 'ended') {
        return state;
      }
      const entries = replaceEntry(state.entries, action.id, (e) => ({
        ...e,
        // Re-based on the send instant of this request; the page never adds the minute itself.
        deadline: action.sentAt + action.remainingMs,
        generation: e.generation + 1,
        extensionsLeft: action.extensionsLeft,
        phase: 'pending',
      }));
      return announce(state, entries, [
        {
          kind: 'extended',
          id: action.id,
          remainingMs: action.remainingMs,
          extensionsLeft: action.extensionsLeft,
        },
      ], entries);
    }
    case 'limit': {
      const entry = entryOf(state, action.id);
      if (entry === undefined || entry.phase === 'ended') {
        return state;
      }
      const entries = replaceEntry(state.entries, action.id, (e) => ({
        ...e,
        extensionsLeft: 0,
        phase: 'pending',
      }));
      return announce(state, entries, [{ kind: 'limit', id: action.id }], entries);
    }
    case 'ended': {
      const entry = entryOf(state, action.id);
      if (entry === undefined || entry.phase === 'ended') {
        return state;
      }
      const entries = replaceEntry(state.entries, action.id, (e) => ({
        ...e,
        phase: 'ended',
        endReason: action.reason,
      }));
      return announce(state, entries, [{ kind: action.reason, id: action.id }], entries);
    }
    case 'restored': {
      if (entryOf(state, action.id) === undefined) {
        return state;
      }
      const entries = state.entries.filter((entry) => entry.transactionId !== action.id);
      // The label is the one the entry had while it was still listed.
      return announce(state, entries, [{ kind: 'restored', id: action.id }], state.entries);
    }
    case 'advance':
      return advance(state, action.now);
    case 'clear-ended': {
      if (!state.entries.some((entry) => entry.phase === 'ended')) {
        return state;
      }
      return { ...state, entries: state.entries.filter((entry) => entry.phase !== 'ended') };
    }
  }
}
