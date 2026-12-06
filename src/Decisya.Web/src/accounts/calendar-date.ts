// A calendar-date check in integer arithmetic (G2 D6). It handles no amount, imports nothing and
// is imported only by form-model.ts: it is the one file the no-float lint block (R-W1) excludes,
// because the leap-year rule needs the remainder operator. The server's strict ISO parse is final.

const DATE_TEXT = /^([0-9]{4})-([0-9]{2})-([0-9]{2})$/;
const DAYS_IN_MONTH = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31] as const;

function isLeapYear(year: number): boolean {
  return (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
}

/** True for YYYY-MM-DD with year 1 to 9999 and a day that exists in that month (Gregorian). */
export function isValidCalendarDate(text: string): boolean {
  const match = DATE_TEXT.exec(text);
  if (match === null) {
    return false;
  }
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  if (year < 1 || month < 1 || month > 12) {
    return false;
  }
  const monthLength = DAYS_IN_MONTH[month - 1] ?? 0;
  const days = month === 2 && isLeapYear(year) ? 29 : monthLength;
  return day >= 1 && day <= days;
}
