import { describe, expect, it } from 'vitest';
import {
  WARNING_LEAD_MS,
  clockText,
  nextSecondBoundary,
  remainingSeconds,
  spokenDuration,
} from './undo-time';

// R-W30: the edge values of the countdown text and the spoken duration.

describe('WARNING_LEAD_MS', () => {
  it('is the 30 seconds of Q4', () => {
    expect(WARNING_LEAD_MS).toBe(30_000);
  });
});

describe('remainingSeconds', () => {
  it.each([
    [60_000, 60],
    [59_900, 60],
    [59_000, 59],
    [1_000, 1],
    [100, 1],
    [1, 1],
    [0, 0],
    [-1, 0],
    [-60_000, 0],
  ])('%i ms is %i s', (ms, seconds) => {
    expect(remainingSeconds(ms)).toBe(seconds);
  });
});

describe('clockText', () => {
  it.each([
    [60_000, '1:00'],
    [59_900, '1:00'],
    [59_000, '0:59'],
    [85_000, '1:25'],
    [30_000, '0:30'],
    [9_000, '0:09'],
    [100, '0:01'],
    [0, '0:00'],
    [-500, '0:00'],
    [600_000, '10:00'],
  ])('%i ms reads %s', (ms, text) => {
    expect(clockText(ms)).toBe(text);
  });
});

describe('spokenDuration', () => {
  it.each([
    [60_000, '1 minute'],
    [85_000, '1 minute 25 seconds'],
    [120_000, '2 minutes'],
    [121_000, '2 minutes 1 second'],
    [30_000, '30 seconds'],
    [1_000, '1 second'],
    [100, '1 second'],
    [0, '0 seconds'],
    [-10, '0 seconds'],
  ])('%i ms is spoken as %s', (ms, text) => {
    expect(spokenDuration(ms)).toBe(text);
  });
});

describe('nextSecondBoundary', () => {
  it.each([
    [60_000, 1_000],
    [59_900, 900],
    [59_001, 1],
    [30_001, 1],
    [1_000, 1_000],
    [1, 1],
    [0, 0],
    [-5, 0],
  ])('%i ms remaining: the shown second changes in %i ms', (remaining, wait) => {
    expect(nextSecondBoundary(remaining)).toBe(wait);
  });

  it('changes the shown text exactly at the boundary and not before', () => {
    for (const remaining of [60_000, 59_900, 45_250, 1_001, 5]) {
      const wait = nextSecondBoundary(remaining);
      expect(clockText(remaining - wait)).not.toBe(clockText(remaining));
      expect(clockText(remaining - wait + 1)).toBe(clockText(remaining));
    }
  });
});
