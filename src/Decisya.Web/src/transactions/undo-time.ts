// The time arithmetic of the undo countdown (#417 D4), as pure functions. It handles no amount and
// imports nothing, so it is the named exception to the arithmetic part of R-W1 (division and the
// remainder operator need Math here), like the calendar check. It is imported only by
// undo-model.ts and UndoPanel.tsx.

/** Q4: the warning comes this long before each deadline. The screen's own rule, not a server value. */
export const WARNING_LEAD_MS = 30_000;

const MS_PER_SECOND = 1000;
const SECONDS_PER_MINUTE = 60;

/** Whole seconds left, rounded up so the clock never reads 0:00 while time remains; never negative. */
export function remainingSeconds(ms: number): number {
  return ms <= 0 ? 0 : Math.ceil(ms / MS_PER_SECOND);
}

/** "m:ss": 60000 and 59900 read "1:00", 100 reads "0:01", 0 reads "0:00". */
export function clockText(ms: number): string {
  const seconds = remainingSeconds(ms);
  const minutes = Math.floor(seconds / SECONDS_PER_MINUTE);
  const rest = seconds % SECONDS_PER_MINUTE;
  return `${String(minutes)}:${String(rest).padStart(2, '0')}`;
}

function unit(count: number, singular: string): string {
  return count === 1 ? `${String(count)} ${singular}` : `${String(count)} ${singular}s`;
}

/** "1 minute 25 seconds", "30 seconds", "1 minute": the spoken form of a remaining time. */
export function spokenDuration(ms: number): string {
  const seconds = remainingSeconds(ms);
  const minutes = Math.floor(seconds / SECONDS_PER_MINUTE);
  const rest = seconds % SECONDS_PER_MINUTE;
  if (minutes === 0) {
    return unit(rest, 'second');
  }
  return rest === 0 ? unit(minutes, 'minute') : `${unit(minutes, 'minute')} ${unit(rest, 'second')}`;
}

/** Milliseconds until the displayed second next changes; 0 when nothing remains. */
export function nextSecondBoundary(remainingMs: number): number {
  if (remainingMs <= 0) {
    return 0;
  }
  const shown = remainingSeconds(remainingMs);
  return remainingMs - (shown - 1) * MS_PER_SECOND;
}
