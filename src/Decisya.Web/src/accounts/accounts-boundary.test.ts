import { readdirSync, readFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// R-W10, R-W11, S342-02, S342-03 and M342-04 a: the import boundaries of the accounts screen
// (G2 D6) and the source rules that keep the limit, names and the lock files where they belong.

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

interface Source {
  readonly name: string;
  readonly file: string;
  readonly text: string;
}

const sources: Source[] = walk(srcRoot)
  .filter((file) => /\.(ts|tsx)$/.test(file) && !file.endsWith('.test.ts'))
  .map((file) => ({ name: rel(file), file, text: readFileSync(file, 'utf8') }));

const accounts = sources.filter((source) => source.name.startsWith('src/accounts/'));

function specifiersOf(text: string): string[] {
  return [...text.matchAll(/(?:from|import)\s*\(?\s*['"]([^'"]+)['"]/g)].map((m) => m[1] ?? '');
}

describe('R-W10: import boundaries of src/accounts', () => {
  const allowed = new Set([
    'react',
    'react-router',
    '../api/ledger',
    '../api/tenancy',
    '../api/bff',
    '../PageHeading',
  ]);

  it('scans a non-vacuous set of files', () => {
    const names = accounts.map((source) => source.name);
    expect(names).toContain('src/accounts/AccountsPage.tsx');
    expect(names).toContain('src/accounts/CreateAccountForm.tsx');
    expect(names).toContain('src/accounts/form-model.ts');
    expect(names.length).toBeGreaterThan(8);
  });

  it('finds the specifiers it is meant to ban', () => {
    expect(specifiersOf("import { x } from '../session';")).toEqual(['../session']);
    expect(specifiersOf("const m = import('../legal/pages');")).toEqual(['../legal/pages']);
  });

  it('imports only react, the router, the three api modules, the heading, money and itself', () => {
    const offenders = accounts.flatMap((source) =>
      specifiersOf(source.text)
        .filter((spec) => !(allowed.has(spec) || spec.startsWith('./') || spec.startsWith('../money/')))
        .map((spec) => `${source.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('never imports the session, the legal pages or the capability module', () => {
    const offenders = accounts.flatMap((source) =>
      specifiersOf(source.text)
        .filter((spec) => /session|legal|capabilities/.test(spec))
        .map((spec) => `${source.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('is imported only by App.tsx', () => {
    const importers = sources
      .filter((source) => !source.name.startsWith('src/accounts/'))
      .filter((source) => specifiersOf(source.text).some((spec) => /(^|\/)accounts(\/|$)/.test(spec)))
      .map((source) => source.name);
    expect(importers).toEqual(['src/App.tsx']);
  });

  it('calls fetch only under src/api', () => {
    const offenders = sources
      .filter((source) => /\bfetch\s*\(/.test(source.text) && !source.name.startsWith('src/api/'))
      .map((source) => source.name);
    expect(offenders).toEqual([]);
    expect(sources.some((source) => source.name === 'src/api/bff.ts' && /\bfetch\s*\(/.test(source.text))).toBe(true);
  });

  it('has no console call, no document title and no inline style in the accounts or money code', () => {
    const scanned = sources.filter(
      (source) => source.name.startsWith('src/accounts/') || source.name.startsWith('src/money/'),
    );
    expect(scanned.length).toBeGreaterThan(10);
    for (const source of scanned) {
      expect(source.text, source.name).not.toMatch(/\bconsole\./);
      expect(source.text, source.name).not.toMatch(/document\.title/);
      expect(source.text, source.name).not.toMatch(/\bstyle\s*=\s*\{/);
    }
  });
});

describe('R-W11: no limit in the screen source', () => {
  // A line that mentions the limit holds no numeric literal; the numbers come from the server.
  const mention = /limit/i;
  const numeral = /\b\d+\b/;
  const scanned = sources.filter(
    (source) => source.name.startsWith('src/accounts/') || source.name === 'src/api/ledger.ts',
  );

  it('recognises a line that breaks the rule', () => {
    const bad = 'const accountLimit = ' + '2;';
    expect(mention.test(bad) && numeral.test(bad)).toBe(true);
    expect(mention.test('const cap = body.limit;') && numeral.test('const cap = body.limit;')).toBe(false);
  });

  it('scans a non-vacuous set, with some lines that mention the limit', () => {
    const lines = scanned.flatMap((source) => source.text.split('\n').filter((line) => mention.test(line)));
    expect(scanned.length).toBeGreaterThan(8);
    expect(lines.length).toBeGreaterThan(10);
  });

  it('has no numeric literal on a line that mentions the limit', () => {
    const offenders = scanned.flatMap((source) =>
      source.text
        .split('\n')
        .map((line, index) => ({ line, number: index + 1 }))
        .filter(({ line }) => mention.test(line) && numeral.test(line))
        .map(({ line, number }) => `${source.name}:${String(number)}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });

  it('builds the limit text from its argument only', () => {
    const messages = accounts.find((source) => source.name === 'src/accounts/messages.ts');
    expect(messages?.text).toContain('${String(limit)}');
  });
});

describe('S342-02: no browser form history for account names', () => {
  it('gives every input autoComplete off', () => {
    const inputs = accounts.flatMap((source) =>
      [...source.text.matchAll(/<input\b[\s\S]*?\/>/g)].map((match) => ({ name: source.name, text: match[0] })),
    );
    expect(inputs.length).toBeGreaterThanOrEqual(4);
    for (const input of inputs) {
      expect(input.text, input.name).toContain('autoComplete="off"');
    }
  });
});

describe('S342-03: test-only files stay out of the bundle', () => {
  it('imports no lock file, no e2e file and nothing outside src/Decisya.Web/src', () => {
    const offenders = sources.flatMap((source) =>
      specifiersOf(source.text)
        .filter((spec) => spec.startsWith('.'))
        .filter((spec) => {
          const target = resolve(dirname(source.file), spec);
          return (
            /ledger-contract\.lock/.test(spec) ||
            /(^|\/)e2e(\/|$)/.test(spec) ||
            relative(srcRoot, target).startsWith('..')
          );
        })
        .map((spec) => `${source.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('imports the currency table from currencies.ts only', () => {
    const importers = sources
      .filter((source) => specifiersOf(source.text).some((spec) => spec.endsWith('currency-exponents.json')))
      .map((source) => source.name);
    expect(importers).toEqual(['src/money/currencies.ts']);
  });

  it('holds no repository path of the backend in the shipped code', () => {
    const offenders = sources
      .filter((source) => /Modules\/Ledger|IsoCurrencies/.test(source.text))
      .map((source) => source.name);
    expect(offenders).toEqual([]);
  });
});
