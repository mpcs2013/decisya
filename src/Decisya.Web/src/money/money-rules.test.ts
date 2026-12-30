import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// R-W2: the belt for the lint block R-W1. If the lint config were weakened, this scan of the
// same files still fails. The banned words are built from pieces so this file never matches.

const webRoot = fileURLToPath(new URL('../../', import.meta.url));

function walk(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = join(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function rel(file: string): string {
  return relative(webRoot, file).replaceAll('\\', '/');
}

const sources = walk(join(webRoot, 'src'))
  .filter((file) => /\.(ts|tsx)$/.test(file) && !file.endsWith('.test.ts'))
  .map((file) => ({ name: rel(file), text: readFileSync(file, 'utf8') }));

/**
 * The files of R-W1 and R-W23. Two files are named exceptions because they handle no amount:
 * calendar-date.ts (the leap-year rule) and undo-time.ts (the countdown's division and Math).
 */
const scanned = sources.filter(
  (file) =>
    (file.name.startsWith('src/money/') ||
      file.name === 'src/api/ledger.ts' ||
      file.name.startsWith('src/accounts/') ||
      file.name.startsWith('src/transactions/') ||
      file.name.startsWith('src/transaction-list/') ||
      file.name.startsWith('src/shared/')) &&
    file.name !== 'src/shared/calendar-date.ts' &&
    file.name !== 'src/transactions/undo-time.ts',
);

const banned = [
  'parse' + 'Float',
  'parse' + 'Int',
  'Math' + '.',
  'to' + 'Fixed',
  'to' + 'Precision',
  'to' + 'LocaleString',
  'Number' + 'Format',
];

describe('R-W2: no floating-point construct in the amount code', () => {
  it('scans a non-vacuous set of files', () => {
    const names = scanned.map((file) => file.name);
    expect(names).toContain('src/money/minor-units.ts');
    expect(names).toContain('src/money/currencies.ts');
    expect(names).toContain('src/api/ledger.ts');
    expect(names).toContain('src/accounts/form-model.ts');
    expect(names).toContain('src/accounts/AccountsPage.tsx');
    expect(names).toContain('src/transactions/form-model.ts');
    expect(names).toContain('src/transactions/TransactionsPage.tsx');
    expect(names).toContain('src/shared/isolated-text.ts');
    expect(names).not.toContain('src/shared/calendar-date.ts');
    expect(names).not.toContain('src/transactions/undo-time.ts');
  });

  it.each(banned)('finds no %s', (word) => {
    expect(scanned.filter((file) => file.text.includes(word)).map((file) => file.name)).toEqual([]);
  });

  it('finds the number conversion exactly once, in toWireAmount', () => {
    const call = 'Number' + '(';
    const holders = scanned.filter((file) => file.text.includes(call));
    expect(holders.map((file) => file.name)).toEqual(['src/money/minor-units.ts']);
    const text = holders[0]?.text ?? '';
    expect(text.split(call).length - 1).toBe(1);
    const start = text.indexOf('export function toWireAmount');
    const end = text.indexOf('export function', start + 1);
    expect(start).toBeGreaterThan(-1);
    expect(text.slice(start, end === -1 ? undefined : end)).toContain(call);
  });

  it('finds only the pinned lint-disable comments, each with its reason', () => {
    const marker = 'eslint' + '-disable';
    const holders = scanned.filter((file) => file.text.includes(marker));
    expect(holders.map((file) => file.name)).toEqual([
      'src/money/minor-units.ts',
      'src/transaction-list/TransactionTable.tsx',
    ]);
    const [minorUnits, table] = holders.map((file) => file.text);
    expect((minorUnits ?? '').split(marker).length - 1).toBe(1);
    expect(minorUnits).toMatch(/eslint-disable-next-line no-restricted-syntax -- \S/);
    // #477 G2 D7: the table's five cell-role exceptions, none of them about an amount.
    const pinned = new RegExp(
      `${marker}-next-line jsx-a11y/no-interactive-element-to-noninteractive-role -- [^\\s*]`,
      'g',
    );
    expect((table ?? '').split(marker).length - 1).toBe(5);
    expect((table ?? '').match(pinned)).toHaveLength(5);
  });

  it('finds no number input in the accounts screen', () => {
    const accounts = scanned.filter((file) => file.name.startsWith('src/accounts/'));
    expect(accounts.length).toBeGreaterThan(5);
    for (const file of accounts) {
      expect(file.text, file.name).not.toMatch(/type\s*=\s*["']number["']|type:\s*["']number["']/);
    }
  });

  it('still names the R-W1 file globs in the lint config', () => {
    const config = readFileSync(join(webRoot, 'eslint.config.js'), 'utf8');
    expect(config).toContain("'src/money/**/*.ts'");
    expect(config).toContain("'src/api/ledger.ts'");
    expect(config).toContain("'src/accounts/**/*.{ts,tsx}'");
    expect(config).toContain("'src/transactions/**/*.{ts,tsx}'");
    expect(config).toContain("'src/transaction-list/**/*.{ts,tsx}'");
    expect(config).toContain("'src/shared/**/*.{ts,tsx}'");
    expect(config).toContain("'src/shared/calendar-date.ts'");
    expect(config).toContain("'src/transactions/undo-time.ts'");
    expect(config).toContain("'src/transactions/page-clock.ts'");
    expect(config).toContain("'no-restricted-syntax'");
    expect(config).toContain("'no-restricted-globals'");
    expect(config).toContain("'no-restricted-properties'");
  });

  it('keeps calendar-date.ts out of every other module', () => {
    const importers = sources
      .filter((file) => /from\s+['"][^'"]*calendar-date['"]/.test(file.text))
      .map((file) => file.name)
      .sort();
    expect(importers).toEqual([
      'src/accounts/form-model.ts',
      'src/transactions/form-model.ts',
      'src/transactions/register-model.ts',
      // #394 D10: the set-balance model checks the opening date method 2 asks for (Q7 A).
      'src/transactions/set-balance-model.ts',
    ]);
    const calendar = sources.find((file) => file.name === 'src/shared/calendar-date.ts');
    expect(calendar?.text).not.toMatch(/^\s*import\b/m);
  });
});
