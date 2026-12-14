import { describe, expect, it } from 'vitest';
import { isBefore, isValidCalendarDate } from './calendar-date';

describe('isValidCalendarDate (R-W12)', () => {
  it.each([
    '2026-12-01',
    '2024-02-29',
    '2000-02-29',
    '2026-02-28',
    '2026-04-30',
    '2026-12-31',
    '0001-01-01',
    '9999-12-31',
  ])('accepts %s', (text) => {
    expect(isValidCalendarDate(text)).toBe(true);
  });

  it.each([
    '2100-02-29',
    '2026-02-29',
    '2026-04-31',
    '2026-06-31',
    '2026-13-01',
    '2026-00-10',
    '2026-12-00',
    '2026-12-32',
    '0000-01-01',
    '0000-12-31',
    '26-12-01',
    '2026-1-1',
    '2026/12/01',
    '01-12-2026',
    '2026-12-01 ',
    ' 2026-12-01',
    '2026-12-01T00:00:00Z',
    '٢٠٢٦-12-01',
    '',
  ])('refuses "%s"', (text) => {
    expect(isValidCalendarDate(text)).toBe(false);
  });
});

describe('isBefore (R-W31)', () => {
  it.each([
    ['2026-11-30', '2026-12-01'],
    ['2025-12-31', '2026-01-01'],
    ['2026-01-09', '2026-01-10'],
    ['2026-02-28', '2026-03-01'],
  ])('%s is before %s', (first, second) => {
    expect(isBefore(first, second)).toBe(true);
  });

  it.each([
    ['2026-12-01', '2026-12-01'],
    ['2026-12-02', '2026-12-01'],
    ['2027-01-01', '2026-12-31'],
  ])('%s is not before %s', (first, second) => {
    expect(isBefore(first, second)).toBe(false);
  });

  it.each([
    ['2026-02-30', '2026-12-01'],
    ['2026-01-01', '2026-13-01'],
    ['', '2026-12-01'],
    ['2026-01-01', 'not a date'],
  ])('is false when %s or %s is not a valid date', (first, second) => {
    expect(isBefore(first, second)).toBe(false);
  });
});
