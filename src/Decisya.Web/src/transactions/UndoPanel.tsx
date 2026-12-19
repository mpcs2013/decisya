import { useEffect, useId, useRef, useState, type ReactElement } from 'react';
import { ProblemAlert } from '../shared/ProblemAlert';
import type { AlertView } from './alert-view';
import type { FocusRequest } from './focus-request';
import {
  ADD_TIME_ACTION,
  ADD_TIME_HIDDEN_BEFORE,
  DELETED_WORD,
  ENDED_ENTRY,
  ENDING_SOON,
  HEADING_PENDING,
  LIMIT_SENTENCE,
  TOO_LATE,
  DELETION_GONE,
  UNDO_ACTION,
  UNDO_AVAILABLE,
  UNDO_HIDDEN_BEFORE,
  deletedAnnouncement,
  expiredAnnouncement,
  extendedAnnouncement,
  extensionsLeftText,
  goneAnnouncement,
  labelMessage,
  limitAnnouncement,
  restoredAnnouncement,
  tooLateAnnouncement,
  warningAnnouncement,
  type Message,
} from './messages';
import { TransactionSubject } from './TransactionSubject';
import {
  nextWakeAt,
  undoLabels,
  type AnnouncedEvent,
  type PendingUndo,
  type UndoAction,
  type UndoAnnouncement,
  type UndoState,
} from './undo-model';
import { WARNING_LEAD_MS, clockText, spokenDuration } from './undo-time';

/** Renders a message; a member's own text (a payee) is wrapped in bdi, everything else is plain text. */
export function MessageView(props: { message: Message }): ReactElement {
  return (
    <>
      {props.message.map((part, index) =>
        typeof part === 'string' ? (
          <span key={index}>{part}</span>
        ) : (
          <bdi key={index}>{part.member}</bdi>
        ),
      )}
    </>
  );
}

function announcementOf(item: AnnouncedEvent): Message {
  const { event, label } = item;
  switch (event.kind) {
    case 'deleted':
      return deletedAnnouncement(label, spokenDuration(event.remainingMs));
    case 'warning':
      return warningAnnouncement(label, event.canExtend);
    case 'extended':
      return extendedAnnouncement(label, spokenDuration(event.remainingMs), event.extensionsLeft);
    case 'limit':
      return limitAnnouncement(label);
    case 'expired':
      return expiredAnnouncement(label);
    case 'too-late':
      return tooLateAnnouncement(label);
    case 'gone':
      return goneAnnouncement(label);
    case 'restored':
      return restoredAnnouncement(label);
  }
}

/**
 * The undo announcer: one polite region, always in the DOM. Each change is one new keyed paragraph
 * that replaces the previous one, so two equal texts in a row are still announced. The events of one
 * wake are joined into one message. The per-second countdown is never inside it.
 */
function Announcer(props: { announcement: UndoAnnouncement | null }): ReactElement {
  const { announcement } = props;
  return (
    <div role="status" className="status-message">
      {announcement === null || announcement.events.length === 0 ? null : (
        <p key={announcement.seq}>
          {announcement.events.map((item, index) => (
            <span key={`${String(index)}-${item.event.kind}`}>
              {index === 0 ? '' : ' '}
              <MessageView message={announcementOf(item)} />
            </span>
          ))}
        </p>
      )}
    </div>
  );
}

export interface UndoPanelProps {
  readonly state: UndoState;
  readonly dispatch: (action: UndoAction) => void;
  /** The page clock's reading. */
  readonly now: () => number;
  readonly onUndo: (id: string) => void;
  readonly onAddTime: (id: string) => void;
  /** The alert of an entry whose last request did not succeed (a refusal that does not end it). */
  readonly alerts: Readonly<Record<string, AlertView>>;
  readonly focusRequest: FocusRequest | null;
  readonly onFocused: (seq: number) => void;
}

/**
 * The pending deletions with their countdowns, and the announcer. One timeout for the whole panel
 * is set to the next event: the shown second of any entry changing, a warning, or a deadline. On
 * each wake the clock is read once, stored as this panel's own render state (so only the panel
 * re-renders each second) and sent to the reducer. No tick is counted and nothing is polled: every
 * value is recomputed from the clock, so a throttled or sleeping tab cannot drift the countdown.
 */
export function UndoPanel(props: UndoPanelProps): ReactElement {
  const { state, dispatch, now, onUndo, onAddTime, alerts, focusRequest, onFocused } = props;
  const { entries, announcement } = state;
  const headingId = useId();
  const limitId = useId();
  const [shownAt, setShownAt] = useState(() => now());
  const latest = useRef(entries);
  const undoButtons = useRef(new Map<string, HTMLButtonElement>());
  const labels = undoLabels(entries);

  useEffect(() => {
    latest.current = entries;
  }, [entries]);

  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;

    function schedule(): void {
      const current = now();
      const wake = nextWakeAt(latest.current, current);
      if (wake === null) {
        return;
      }
      const delay = wake - current;
      // At least one millisecond: a timer that fires early recomputes and waits again.
      timer = setTimeout(tick, delay > 0 ? delay : 1);
    }

    function tick(): void {
      const current = now();
      setShownAt(current);
      dispatch({ type: 'advance', now: current });
      schedule();
    }

    function onVisible(): void {
      // Background tabs throttle timers: when the tab returns, every due event is resolved from the clock.
      if (document.visibilityState === 'visible') {
        clearTimeout(timer);
        tick();
      }
    }

    // The entries changed: show the true time now, then wait for the next event.
    setShownAt(now());
    schedule();
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      clearTimeout(timer);
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [entries, now, dispatch]);

  useEffect(() => {
    if (focusRequest !== null && focusRequest.target.kind === 'undo-button') {
      undoButtons.current.get(focusRequest.target.id)?.focus();
      onFocused(focusRequest.seq);
    }
  }, [focusRequest, onFocused]);

  return (
    <>
      <Announcer announcement={announcement} />
      {entries.length === 0 ? null : (
        <section aria-labelledby={headingId} className="undo-panel">
          <h2 id={headingId}>{HEADING_PENDING}</h2>
          <ul className="undo-list">
            {entries.map((entry) => (
              <UndoEntry
                key={entry.transactionId}
                entry={entry}
                remainingMs={entry.deadline - shownAt}
                labelMessage={labelMessage(
                  labels.get(entry.transactionId) ?? { kind: 'payee', payee: entry.subject.payee },
                )}
                alert={alerts[entry.transactionId] ?? null}
                limitId={`${limitId}-${entry.transactionId}`}
                keepUndoButton={(element) => {
                  if (element === null) {
                    undoButtons.current.delete(entry.transactionId);
                  } else {
                    undoButtons.current.set(entry.transactionId, element);
                  }
                }}
                onUndo={onUndo}
                onAddTime={onAddTime}
              />
            ))}
          </ul>
        </section>
      )}
    </>
  );
}

interface UndoEntryProps {
  readonly entry: PendingUndo;
  readonly remainingMs: number;
  readonly labelMessage: Message;
  readonly alert: AlertView | null;
  readonly limitId: string;
  readonly keepUndoButton: (element: HTMLButtonElement | null) => void;
  readonly onUndo: (id: string) => void;
  readonly onAddTime: (id: string) => void;
}

function UndoEntry(props: UndoEntryProps): ReactElement {
  const { entry, remainingMs, labelMessage: label, alert, limitId, keepUndoButton, onUndo, onAddTime } = props;
  const { subject } = entry;
  const ended = entry.phase === 'ended';
  const atLimit = entry.extensionsLeft === 0;
  const endText = entry.endReason === 'too-late' ? TOO_LATE : entry.endReason === 'gone' ? DELETION_GONE : ENDED_ENTRY;
  return (
    <li className="undo-entry" data-undo-entry={entry.transactionId}>
      <p className="undo-subject">
        <TransactionSubject subject={subject} />
        {`, ${subject.date}, ${subject.amountText}`}
      </p>
      {ended ? (
        <p>{endText}</p>
      ) : (
        <>
          <p>
            {DELETED_WORD}
            {UNDO_AVAILABLE}
            <span role="timer">{clockText(remainingMs)}</span>
            {remainingMs <= WARNING_LEAD_MS ? <strong className="ending-soon"> {ENDING_SOON}</strong> : null}
          </p>
          <p>{extensionsLeftText(entry.extensionsLeft)}</p>
          {atLimit ? (
            <p id={limitId} className="hint">
              {LIMIT_SENTENCE}
            </p>
          ) : null}
          <div className="actions">
            <button
              type="button"
              ref={keepUndoButton}
              aria-disabled={entry.phase === 'busy' ? 'true' : undefined}
              onClick={() => {
                onUndo(entry.transactionId);
              }}
            >
              {UNDO_ACTION}
              <span className="visually-hidden">
                {UNDO_HIDDEN_BEFORE}
                <MessageView message={label} />
              </span>
            </button>
            <button
              type="button"
              className="secondary"
              aria-disabled={atLimit || entry.phase === 'busy' ? 'true' : undefined}
              aria-describedby={atLimit ? limitId : undefined}
              onClick={() => {
                if (!atLimit) {
                  onAddTime(entry.transactionId);
                }
              }}
            >
              {ADD_TIME_ACTION}
              <span className="visually-hidden">
                {ADD_TIME_HIDDEN_BEFORE}
                <MessageView message={label} />
              </span>
            </button>
          </div>
        </>
      )}
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
    </li>
  );
}
