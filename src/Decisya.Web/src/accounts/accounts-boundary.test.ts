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
  // #417 R-W24: the accounts screen gains the shared folder (the moved files) and the route table
  // (the link to an account's transactions page), and nothing else.
  const allowed = new Set([
    'react',
    'react-router',
    '../api/ledger',
    '../api/tenancy',
    '../api/bff',
    '../PageHeading',
    '../routes',
  ]);

  it('scans a non-vacuous set of files', () => {
    const names = accounts.map((source) => source.name);
    expect(names).toContain('src/accounts/AccountsPage.tsx');
    expect(names).toContain('src/accounts/CreateAccountForm.tsx');
    expect(names).toContain('src/accounts/form-model.ts');
    expect(names).toContain('src/accounts/CorrectOpeningBalanceForm.tsx');
    expect(names).toContain('src/accounts/DeleteAccountDialog.tsx');
    expect(names.length).toBeGreaterThan(8);
  });

  it('keeps the two new components to the ledger client, the money module and their own folder (R-W10)', () => {
    for (const name of ['src/accounts/CorrectOpeningBalanceForm.tsx', 'src/accounts/DeleteAccountDialog.tsx']) {
      const source = accounts.find((candidate) => candidate.name === name);
      expect(source, name).toBeDefined();
      const specs = specifiersOf(source?.text ?? '');
      expect(specs.length, name).toBeGreaterThan(2);
      for (const spec of specs) {
        expect(
          spec === 'react' ||
            spec === '../api/ledger' ||
            spec.startsWith('./') ||
            spec.startsWith('../money/') ||
            spec.startsWith('../shared/'),
          `${name} -> ${spec}`,
        ).toBe(true);
      }
    }
  });

  it('finds the specifiers it is meant to ban', () => {
    expect(specifiersOf("import { x } from '../session';")).toEqual(['../session']);
    expect(specifiersOf("const m = import('../legal/pages');")).toEqual(['../legal/pages']);
  });

  it('imports only react, the router, the three api modules, the heading, money and itself', () => {
    const offenders = accounts.flatMap((source) =>
      specifiersOf(source.text)
        .filter(
          (spec) =>
            !(
              allowed.has(spec) ||
              spec.startsWith('./') ||
              spec.startsWith('../money/') ||
              spec.startsWith('../shared/')
            ),
        )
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

describe('R-W24 (#394): the opening-balance entry has one source, in src/shared', () => {
  const shared = (name: string): string => sources.find((source) => source.name === `src/shared/${name}`)?.text ?? '';
  const movedMessages = [
    'FIELD_AMOUNT_NOT_A_NUMBER',
    'FIELD_AMOUNT_TOO_LARGE',
    'FIELD_DATE_NEEDED',
    'FIELD_AMOUNT_NEEDED',
    'FIELD_DATE_FORMAT',
  ];

  it('defines validateBalance and the moved texts in src/shared, once each', () => {
    expect(shared('balance-entry.ts')).toMatch(/export function validateBalance\(/);
    expect(shared('messages.ts')).toMatch(/export function decimalsText\(/);
    for (const name of movedMessages) {
      expect(shared('messages.ts'), name).toMatch(new RegExp(`export const ${name}\\b`));
    }
  });

  it('no longer defines them in src/accounts (a re-export is not a definition)', () => {
    const offenders = accounts
      .filter((source) =>
        /function validateBalance\b|function decimalsText\b/.test(source.text) ||
        movedMessages.some((name) => new RegExp(`export const ${name}\\b`).test(source.text)),
      )
      .map((source) => source.name);
    expect(offenders).toEqual([]);
    const messages = accounts.find((source) => source.name === 'src/accounts/messages.ts')?.text ?? '';
    expect(messages).toContain("from '../shared/messages'");
    const form = accounts.find((source) => source.name === 'src/accounts/form-model.ts')?.text ?? '';
    expect(form).toContain("import { validateBalance } from '../shared/balance-entry';");
  });

  it('is imported from src/shared/balance-entry only by the account form model and the set-balance model', () => {
    const importers = sources
      .filter((source) => specifiersOf(source.text).some((spec) => /(^|\/)balance-entry$/.test(spec)))
      .map((source) => source.name)
      .sort();
    expect(importers).toEqual(['src/accounts/form-model.ts', 'src/transactions/set-balance-model.ts']);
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

describe('R-W17: no browser clock in the screen, the client or the money code', () => {
  const clockFree = sources.filter(
    (source) =>
      source.name.startsWith('src/accounts/') ||
      source.name === 'src/api/ledger.ts' ||
      source.name.startsWith('src/money/'),
  );
  const clock = /\bDate\b|\bTemporal\b|\bgetTime\b|\btoISOString\b|\bDate\.now\b/;

  it('recognises a clock use', () => {
    expect(clock.test('const now = new ' + 'Date();')).toBe(true);
    expect(clock.test('const t = Temporal' + '.Now.instant();')).toBe(true);
    expect(clock.test('value.toISO' + 'String()')).toBe(true);
    expect(clock.test('const openingDate = body.openingDate;')).toBe(false);
  });

  it('finds no Date, Temporal, getTime, toISOString or Date.now', () => {
    expect(clockFree.length).toBeGreaterThan(10);
    const offenders = clockFree.flatMap((source) =>
      source.text
        .split('\n')
        .map((line, index) => ({ line, number: index + 1 }))
        .filter(({ line }) => clock.test(line))
        .map(({ line, number }) => `${source.name}:${String(number)}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });

  it('keeps the lint rule that bans the globals', () => {
    const config = readFileSync(join(webRoot, 'eslint.config.js'), 'utf8');
    expect(config).toContain("no-restricted-globals");
    expect(config).toContain("name: 'Date'");
    expect(config).toContain("name: 'Temporal'");
  });
});

describe('R-W18: no date limit or day count in the screen source', () => {
  // A line that mentions days holds no numeric literal other than 0 and 1: the numbers are the server's.
  // calendar-date.ts (now in src/shared/, outside this scan) is the one named exception: it is the
  // month-length table of a calendar check.
  const mention = /day/i;
  const bigNumeral = /\b(?!(?:0|1)\b)\d+\b/;
  const scanned = sources.filter(
    (source) => source.name.startsWith('src/accounts/') || source.name === 'src/api/ledger.ts',
  );

  it('recognises a line that breaks the rule', () => {
    const bad = 'const maxDays = ' + '180;';
    expect(mention.test(bad) && bigNumeral.test(bad)).toBe(true);
    const fine = "return daysAhead === 1 ? 'The opening date is 1 day in the future.' : text;";
    expect(mention.test(fine) && bigNumeral.test(fine)).toBe(false);
    expect(bigNumeral.test('value >= 0')).toBe(false);
  });

  it('scans a non-vacuous set, with some lines that mention days', () => {
    const lines = scanned.flatMap((source) => source.text.split('\n').filter((line) => mention.test(line)));
    expect(scanned.length).toBeGreaterThan(8);
    expect(lines.length).toBeGreaterThan(10);
  });

  it('has no numeric literal beyond 0 and 1 on a line that mentions days', () => {
    const offenders = scanned.flatMap((source) =>
      source.text
        .split('\n')
        .map((line, index) => ({ line, number: index + 1 }))
        .filter(({ line }) => mention.test(line) && bigNumeral.test(line))
        .map(({ line, number }) => `${source.name}:${String(number)}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });

  it('builds the day texts from their argument only', () => {
    const messages = accounts.find((source) => source.name === 'src/accounts/messages.ts');
    expect(messages?.text).toContain('${String(daysAhead)}');
    expect(messages?.text).toContain('${String(maxDaysAhead)}');
  });
});

describe('S393-02: the dialog and the form act on the account they name', () => {
  const dialog = accounts.find((source) => source.name === 'src/accounts/DeleteAccountDialog.tsx')?.text ?? '';
  const form = accounts.find((source) => source.name === 'src/accounts/CorrectOpeningBalanceForm.tsx')?.text ?? '';
  const list = accounts.find((source) => source.name === 'src/accounts/AccountList.tsx')?.text ?? '';
  const page = accounts.find((source) => source.name === 'src/accounts/AccountsPage.tsx')?.text ?? '';

  it('sends the request with the id bound when the control was activated', () => {
    expect(dialog).toContain('deleteAccount(target.id, deps)');
    expect(form).toContain('correctOpeningBalance(target.id,');
    expect(list).toContain('onStartDelete(account.id, account.name)');
    expect(page).toContain('setDeleting({ id: accountId, name })');
    // Neither new component reads the list or a position.
    for (const text of [dialog, form]) {
      expect(text).not.toMatch(/\.accounts\b|\.map\(|\.find\(|\.at\(|\bindex\b/);
    }
  });

  it('wraps every inline name in bdi', () => {
    expect(dialog).toContain('<bdi>{target.name}</bdi>');
    expect(form.match(/<bdi>\{target\.name\}<\/bdi>/g)?.length).toBe(2);
    expect(page).toContain('<bdi>{status.name}</bdi>');
    expect(list.match(/<bdi>\{account\.name\}<\/bdi>/g)?.length).toBeGreaterThanOrEqual(3);
  });

  it('renders the dialog and the status region inside the page: no portal, no document.body', () => {
    for (const source of accounts) {
      expect(source.text, source.name).not.toMatch(/createPortal|document\.body|document\.getElementById/);
    }
    expect(page).toContain('<DeleteAccountDialog');
    expect(page).toContain('role="status"');
  });

  it('opens the dialog as a native modal with focus on Cancel, never on the confirm button', () => {
    expect(dialog).toContain('<dialog');
    expect(dialog).toContain('showModal()');
    expect(dialog).toContain('cancelRef.current?.focus()');
    expect(dialog).not.toMatch(/autoFocus|confirmRef/);
    // The confirm control is the one button that sends; Escape and Cancel never do.
    expect(dialog.match(/deleteAccount\(/g)?.length).toBe(1);
    expect(dialog).toContain('event.preventDefault();');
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
