import { describe, expect, it } from 'vitest';
import { createClock, type ClockSource } from './page-clock';

// R-W30: the page clock never goes backwards and takes the wall step when it is larger.

function source(): { source: ClockSource; set: (monotonic: number, wall: number) => void } {
  let monotonic = 1000;
  let wall = 1_700_000_000_000;
  let parts = { year: 2026, month: 12, day: 13 };
  return {
    source: {
      monotonic: () => monotonic,
      wall: () => wall,
      localParts: () => parts,
    },
    set(nextMonotonic: number, nextWall: number): void {
      monotonic = nextMonotonic;
      wall = nextWall;
      parts = { year: 2026, month: 1, day: 5 };
    },
  };
}

describe('createClock.now', () => {
  it('starts at zero', () => {
    const fake = source();
    expect(createClock(fake.source).now()).toBe(0);
  });

  it('advances by the monotonic step when both clocks agree', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(2000, 1_700_000_001_000);
    expect(clock.now()).toBe(1000);
    fake.set(2500, 1_700_000_001_500);
    expect(clock.now()).toBe(1500);
  });

  it('takes the wall step when the monotonic clock paused (system sleep)', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(1100, 1_700_000_600_000);
    expect(clock.now()).toBe(600_000);
  });

  it('adds nothing when the wall clock is moved backwards', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(1500, 1_699_999_000_000);
    expect(clock.now()).toBe(500);
  });

  it('adds nothing when both readings go backwards, and never decreases', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(2000, 1_700_000_001_000);
    const first = clock.now();
    fake.set(1500, 1_699_999_000_000);
    expect(clock.now()).toBe(first);
    fake.set(1600, 1_699_999_000_100);
    expect(clock.now()).toBe(first + 100);
  });

  it('does not count the same step twice', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(2000, 1_700_000_001_000);
    expect(clock.now()).toBe(1000);
    expect(clock.now()).toBe(1000);
  });

  it('takes the wall step again after a forward jump and then follows the monotonic clock', () => {
    const fake = source();
    const clock = createClock(fake.source);
    fake.set(1000, 1_700_000_100_000);
    expect(clock.now()).toBe(100_000);
    fake.set(1700, 1_700_000_100_700);
    expect(clock.now()).toBe(100_700);
  });
});

describe('createClock.localDate', () => {
  it('pads the parts to YYYY-MM-DD', () => {
    const fake = source();
    const clock = createClock(fake.source);
    expect(clock.localDate()).toBe('2026-12-13');
    fake.set(1000, 1_700_000_000_000);
    expect(clock.localDate()).toBe('2026-01-05');
  });
});
