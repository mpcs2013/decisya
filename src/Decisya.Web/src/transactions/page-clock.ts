// The one browser clock of the transactions page (#417 D4; the named exception to R-W17). It is
// read for two things only: the undo countdown, and the person's local date for the add form's
// prefill (Q11). Nothing else under src/transactions reads Date, Temporal or performance. Pure
// apart from the readings it is given; imports nothing.

export interface PageClock {
  /** Milliseconds on a clock that never runs backwards (see createClock). */
  now(): number;
  /** The person's local calendar date, YYYY-MM-DD (Q11: the add form's prefill only). */
  localDate(): string;
}

/** What the clock reads: injected so a test can feed it readings. */
export interface ClockSource {
  /** A monotonic reading in milliseconds (performance.now). */
  readonly monotonic: () => number;
  /** The wall clock in milliseconds (Date.now). */
  readonly wall: () => number;
  /** The local calendar parts: a full year, a month 1 to 12 and a day of the month. */
  readonly localParts: () => { readonly year: number; readonly month: number; readonly day: number };
}

/**
 * now() keeps the last monotonic and wall readings. Each call advances by the larger of the two
 * steps, and a negative step counts as zero. In some browsers the monotonic clock pauses while the
 * system sleeps; the wall clock catches that up. A wall clock moved backwards never adds time. A
 * wall clock moved forward ends an offer early on screen; the server still decides.
 */
export function createClock(source: ClockSource): PageClock {
  let lastMonotonic = source.monotonic();
  let lastWall = source.wall();
  let elapsed = 0;

  return {
    now(): number {
      const monotonic = source.monotonic();
      const wall = source.wall();
      const monotonicStep = monotonic - lastMonotonic;
      const wallStep = wall - lastWall;
      lastMonotonic = monotonic;
      lastWall = wall;
      const step = wallStep > monotonicStep ? wallStep : monotonicStep;
      if (step > 0) {
        elapsed += step;
      }
      return elapsed;
    },
    localDate(): string {
      const { year, month, day } = source.localParts();
      return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
    },
  };
}

/** The clock of a real page. */
export function createBrowserClock(): PageClock {
  return createClock({
    monotonic: () => performance.now(),
    wall: () => Date.now(),
    localParts: () => {
      const today = new Date();
      return { year: today.getFullYear(), month: today.getMonth() + 1, day: today.getDate() };
    },
  });
}
