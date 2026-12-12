import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// G1 Story 1: no amount is converted or summed across currencies. The shipped code of the
// accounts screen, the money module and the ledger client holds no total, no sum, no exchange
// rate and no reduce over accounts. Each balance is shown through formatMoney in its own
// currency. The E2E twin is "each balance is shown in its own currency and no total is shown".

const webRoot = fileURLToPath(new URL('../../', import.meta.url));
const srcRoot = join(webRoot, 'src');

function walk(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = join(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function rel(file: string): string {
  return relative(webRoot, file).replaceAll('\\', '/');
}

/** The code without its comments: the words of a comment are not behaviour. */
function withoutComments(text: string): string {
  return text.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:'"`])\/\/.*$/gm, '$1');
}

interface Source {
  readonly name: string;
  readonly code: string;
}

const sources: Source[] = walk(srcRoot)
  .map((file) => ({ file, name: rel(file) }))
  .filter(
    ({ name }) =>
      /\.(ts|tsx)$/.test(name) &&
      !name.endsWith('.test.ts') &&
      (name.startsWith('src/accounts/') || name.startsWith('src/money/') || name === 'src/api/ledger.ts'),
  )
  .map(({ file, name }) => ({ name, code: withoutComments(readFileSync(file, 'utf8')) }));

const banned = /\b(total|totals|subtotal|grandTotal|sum|sums|summed|exchange|exchangeRate|fxRate|reduce)\b/i;

describe('G1 Story 1: no amount is converted or summed across currencies', () => {
  it('scans a non-vacuous set of files', () => {
    const names = sources.map((source) => source.name);
    expect(names).toContain('src/accounts/AccountList.tsx');
    expect(names).toContain('src/accounts/AccountsPage.tsx');
    expect(names).toContain('src/money/minor-units.ts');
    expect(names).toContain('src/api/ledger.ts');
    expect(names.length).toBeGreaterThan(10);
  });

  it('recognises the words of a cross-currency sum', () => {
    expect(banned.test('const total = accounts.reduce((a, b) => a + b, 0);')).toBe(true);
    expect(banned.test('const rate = exchangeRate(from, to);')).toBe(true);
    expect(banned.test('const shown = formatMoney(account.balance.minor, exponent, currency);')).toBe(false);
  });

  it('strips comments but keeps code', () => {
    expect(withoutComments('const a = 1; // a total\n/* a sum */ const b = 2;')).not.toMatch(/total|sum/);
    expect(withoutComments("const u = 'https://x';")).toContain('https://x');
  });

  it('holds no total, sum, exchange rate or reduce in the shipped code', () => {
    const offenders = sources.flatMap((source) =>
      source.code
        .split('\n')
        .map((line, index) => ({ line, number: index + 1 }))
        .filter(({ line }) => banned.test(line))
        .map(({ line, number }) => `${source.name}:${String(number)}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });

  it('shows each balance through formatMoney with the currency of that same account', () => {
    const list = sources.find((source) => source.name === 'src/accounts/AccountList.tsx');
    expect(list?.code).toContain('formatMoney(account.balance.minor, exponent, account.balance.currency)');
    const uses = sources.filter((source) => /\bformatMoney\s*\(/.test(source.code) && source.name.startsWith('src/accounts/'));
    expect(uses.map((source) => source.name)).toEqual(['src/accounts/AccountList.tsx']);
  });
});
