import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// R-W23 to R-W26 (#417 D4, D5, D6; G3 M417-01 to M417-04): the source rules of the transactions
// screen. They read files only. The words they look for are matched on the code without its
// comments, so a comment that names a banned construct is not an offence.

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

/** The code without its comments and without the content of its string and template literals. */
function codeOnly(text: string): string {
  return withoutComments(text)
    .replace(/`(?:[^`\\]|\\.)*`/g, '``')
    .replace(/'(?:[^'\\\n]|\\.)*'/g, "''")
    .replace(/"(?:[^"\\\n]|\\.)*"/g, '""');
}

interface Source {
  readonly name: string;
  readonly raw: string;
  /** Comments removed, strings kept. */
  readonly text: string;
  /** Comments removed, string contents removed. */
  readonly code: string;
}

const sources: Source[] = walk(srcRoot)
  .filter((file) => /\.(ts|tsx)$/.test(file) && !file.endsWith('.test.ts'))
  .map((file) => {
    const raw = readFileSync(file, 'utf8');
    return { name: rel(file), raw, text: withoutComments(raw), code: codeOnly(raw) };
  });

const transactions = sources.filter((source) => source.name.startsWith('src/transactions/'));
const shared = sources.filter((source) => source.name.startsWith('src/shared/'));
const components = transactions.filter((source) => source.name.endsWith('.tsx'));

function source(name: string): Source {
  const found = sources.find((candidate) => candidate.name === name);
  if (found === undefined) {
    throw new Error(`No source file ${name}`);
  }
  return found;
}

function specifiersOf(text: string): string[] {
  return [...text.matchAll(/(?:from|import)\s*\(?\s*['"]([^'"]+)['"]/g)].map((m) => m[1] ?? '');
}

describe('the scan itself', () => {
  it('reads a non-vacuous set of files', () => {
    const names = transactions.map((candidate) => candidate.name);
    for (const expected of [
      'TransactionsPage.tsx',
      'TransactionsRoute.tsx',
      'TransactionList.tsx',
      'AddTransactionForm.tsx',
      'EditTransactionDialog.tsx',
      'DeleteTransactionDialog.tsx',
      'TransactionFields.tsx',
      'UndoPanel.tsx',
      'undo-model.ts',
      'undo-time.ts',
      'page-clock.ts',
      'register-model.ts',
      'form-model.ts',
      'alert-view.ts',
      'messages.ts',
    ]) {
      expect(names, expected).toContain(`src/transactions/${expected}`);
    }
    expect(shared.map((candidate) => candidate.name)).toEqual(
      expect.arrayContaining([
        'src/shared/calendar-date.ts',
        'src/shared/isolated-text.ts',
        'src/shared/ProblemAlert.tsx',
        'src/shared/messages.ts',
      ]),
    );
  });

  it('strips comments and strings but keeps code', () => {
    expect(codeOnly("const a = 'Date'; // new Date()\nconst b = `x ${y}`;")).not.toMatch(/Date/);
    expect(codeOnly('const c = new Date();')).toMatch(/Date/);
    expect(withoutComments("const u = 'https://x';")).toContain('https://x');
  });
});

describe('R-W23: no floating point and no browser clock in the screen', () => {
  const clock = /\bDate\b|\bTemporal\b|\bgetTime\b|\btoISOString\b|\bperformance\b/;

  it('recognises a clock use', () => {
    expect(clock.test('const now = new ' + 'Date();')).toBe(true);
    expect(clock.test('const t = performance' + '.now();')).toBe(true);
    expect(clock.test('const localDate = clock.localDate();')).toBe(false);
  });

  it('keeps the browser clock in page-clock.ts alone, in the screen and the shared code', () => {
    const offenders = [...transactions, ...shared]
      .filter((candidate) => candidate.name !== 'src/transactions/page-clock.ts')
      .filter((candidate) => clock.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(offenders).toEqual([]);
    const holder = source('src/transactions/page-clock.ts').code;
    expect(holder).toMatch(/\bDate\b/);
    expect(holder).toMatch(/\bperformance\b/);
  });

  it('holds no division, remainder, multiplication, Math or parseFloat outside undo-time.ts', () => {
    const operator = / [*\/%] |\*\*|[*\/%]= /;
    const offenders = [...transactions, ...shared]
      .filter((candidate) => candidate.name !== 'src/transactions/undo-time.ts')
      .filter((candidate) => candidate.name !== 'src/shared/calendar-date.ts')
      .flatMap((candidate) =>
        candidate.code
          .split('\n')
          .map((line, index) => ({ line, number: index + 1 }))
          .filter(({ line }) => operator.test(line) || /\bMath\b|\bparseFloat\b|\bparseInt\b/.test(line))
          .map(({ line, number }) => `${candidate.name}:${String(number)}: ${line.trim()}`),
      );
    expect(offenders).toEqual([]);
    expect(source('src/transactions/undo-time.ts').code).toMatch(/\bMath\b/);
  });

  it('keeps the arithmetic and clock exceptions to files that import nothing', () => {
    for (const name of [
      'src/transactions/undo-time.ts',
      'src/transactions/page-clock.ts',
      'src/shared/calendar-date.ts',
      'src/shared/isolated-text.ts',
    ]) {
      expect(source(name).text, name).not.toMatch(/^\s*import\b/m);
    }
  });

  it('imports undo-time.ts only from undo-model.ts and UndoPanel.tsx', () => {
    const importers = sources
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)undo-time$/.test(spec)))
      .map((candidate) => candidate.name)
      .sort();
    expect(importers).toEqual(['src/transactions/UndoPanel.tsx', 'src/transactions/undo-model.ts']);
  });

  it('imports page-clock.ts only from TransactionsPage.tsx', () => {
    const importers = sources
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)page-clock$/.test(spec)))
      .map((candidate) => candidate.name);
    expect(importers).toEqual(['src/transactions/TransactionsPage.tsx']);
  });

  it('imports calendar-date.ts from the two form models and the register model only', () => {
    const importers = sources
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)calendar-date$/.test(spec)))
      .map((candidate) => candidate.name)
      .sort();
    expect(importers).toEqual([
      'src/accounts/form-model.ts',
      'src/transactions/form-model.ts',
      'src/transactions/register-model.ts',
    ]);
  });

  it('keeps the lint block that names the globs and the three exceptions', () => {
    const config = readFileSync(join(webRoot, 'eslint.config.js'), 'utf8');
    for (const glob of [
      "'src/transactions/**/*.{ts,tsx}'",
      "'src/shared/**/*.{ts,tsx}'",
      "'src/shared/calendar-date.ts'",
      "'src/transactions/undo-time.ts'",
      "'src/transactions/page-clock.ts'",
      "name: 'performance'",
      "name: 'Date'",
    ]) {
      expect(config, glob).toContain(glob);
    }
  });
});

describe('R-W24: import boundaries of src/transactions', () => {
  const allowed = new Set([
    'react',
    'react-router',
    '../api/ledger',
    '../api/bff',
    '../PageHeading',
    '../routes',
  ]);

  it('imports only react, the router, the client, the heading, the routes, money, shared and itself', () => {
    const offenders = transactions.flatMap((candidate) =>
      specifiersOf(candidate.text)
        .filter(
          (spec) =>
            !(
              allowed.has(spec) ||
              spec.startsWith('./') ||
              spec.startsWith('../money/') ||
              spec.startsWith('../shared/')
            ),
        )
        .map((spec) => `${candidate.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('finds the specifiers it is meant to ban', () => {
    expect(specifiersOf("import { x } from '../accounts/messages';")).toEqual(['../accounts/messages']);
    expect(specifiersOf("import { y } from '../api/capabilities';")).toEqual(['../api/capabilities']);
  });

  it('never imports the accounts screen, the session, the legal pages or the capability module', () => {
    const offenders = transactions.flatMap((candidate) =>
      specifiersOf(candidate.text)
        .filter((spec) => /accounts|session|legal|capabilities|tenancy/.test(spec))
        .map((spec) => `${candidate.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('is imported only by App.tsx', () => {
    const importers = sources
      .filter((candidate) => !candidate.name.startsWith('src/transactions/'))
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)transactions(\/|$)/.test(spec)))
      .map((candidate) => candidate.name);
    expect(importers).toEqual(['src/App.tsx']);
  });

  it('calls fetch nowhere in the screen', () => {
    expect(transactions.filter((candidate) => /\bfetch\s*\(/.test(candidate.code)).map((c) => c.name)).toEqual([]);
  });
});

describe('R-W25: no limit and no undo instant in the screen', () => {
  const mention = /extension|limit/i;
  const bigNumeral = /\b(?!(?:0|1)\b)\d+\b/;

  it('recognises a line that breaks the rule', () => {
    const bad = 'const maxExtensions = ' + '10;';
    expect(mention.test(bad) && bigNumeral.test(bad)).toBe(true);
    expect(mention.test('const left = body.extensionsLeft;') && bigNumeral.test('const left = body.extensionsLeft;')).toBe(false);
    expect(bigNumeral.test('value >= 0')).toBe(false);
  });

  it('has no numeric literal beyond 0 and 1 on a line that mentions an extension or the limit', () => {
    const scanned = transactions;
    const lines = scanned.flatMap((candidate) => candidate.code.split('\n').filter((line) => mention.test(line)));
    expect(lines.length).toBeGreaterThan(8);
    const offenders = scanned.flatMap((candidate) =>
      candidate.code
        .split('\n')
        .map((line, index) => ({ line, number: index + 1 }))
        .filter(({ line }) => mention.test(line) && bigNumeral.test(line))
        .map(({ line, number }) => `${candidate.name}:${String(number)}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });

  it('keeps undoUntil in the client alone', () => {
    const holders = sources.filter((candidate) => candidate.raw.includes('undoUntil')).map((c) => c.name);
    expect(holders).toEqual(['src/api/ledger.ts']);
  });

  it('holds the time constants in undo-time.ts and the words of "60 seconds" in the messages', () => {
    const time = /\b(?:1_?000|30_?000|60_?000)\b/;
    const offenders = transactions
      .filter((candidate) => candidate.name !== 'src/transactions/undo-time.ts')
      .filter((candidate) => time.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(offenders).toEqual([]);
    const holder = source('src/transactions/undo-time.ts').code;
    expect(holder.match(/WARNING_LEAD_MS\s*=\s*30_000/g)).toHaveLength(1);
    expect(source('src/transactions/messages.ts').text).toContain('60 seconds');
  });
});

describe('R-W26: text stays text and nothing stays on the device', () => {
  const banned = [
    'createPortal',
    'document.body',
    'document.getElementById',
    'insertAdjacentHTML',
    'outerHTML',
    'innerHTML',
    'dangerouslySetInnerHTML',
    'document.write',
    'indexedDB',
    'caches.',
    'document.cookie',
    'window.name',
    'history.pushState',
    'history.replaceState',
    'beforeunload',
    'useBlocker',
    'setInterval',
    'console.',
    'document.title',
    'localStorage',
    'sessionStorage',
  ];

  it.each(banned)('has no %s in the screen', (word) => {
    expect(transactions.filter((candidate) => candidate.text.includes(word)).map((c) => c.name)).toEqual([]);
  });

  it('uses setTimeout once, in UndoPanel.tsx alone', () => {
    const holders = transactions.filter((candidate) => /\bsetTimeout\b/.test(candidate.code)).map((c) => c.name);
    expect(holders).toEqual(['src/transactions/UndoPanel.tsx']);
    expect(source('src/transactions/UndoPanel.tsx').code.match(/\bsetTimeout\s*\(/g)).toHaveLength(1);
  });

  it('wraps every payee, note and name rendered as JSX text in bdi', () => {
    // A value given to an attribute (value={values.payee}) is set by React and is not shown as text.
    const member = /\{[A-Za-z_.?]*(?:payee|note|name|member)\}/g;
    let count = 0;
    const offenders: string[] = [];
    for (const candidate of components) {
      for (const match of candidate.text.matchAll(member)) {
        const before = candidate.text.slice(0, match.index);
        if (before.endsWith('=')) {
          continue;
        }
        count += 1;
        if (!/<bdi[^>]*>$/.test(before)) {
          offenders.push(`${candidate.name}: ${match[0]}`);
        }
      }
    }
    expect(count).toBeGreaterThan(6);
    expect(offenders).toEqual([]);
  });

  it('gives every input and textarea autoComplete off', () => {
    const fields = components.flatMap((candidate) =>
      [...candidate.text.matchAll(/<(?:input|textarea)\b[\s\S]*?\/>/g)].map((match) => ({
        name: candidate.name,
        text: match[0],
      })),
    );
    expect(fields.length).toBeGreaterThanOrEqual(5);
    for (const field of fields) {
      expect(field.text, field.name).toContain('autoComplete="off"');
    }
  });

  it('uses no number input, no date input, no inline style and no name-bearing attribute', () => {
    for (const candidate of components) {
      expect(candidate.text, candidate.name).not.toMatch(/type\s*=\s*["'](?:number|date)["']/);
      expect(candidate.text, candidate.name).not.toMatch(/\bstyle\s*=\s*\{/);
      expect(candidate.text, candidate.name).not.toMatch(/\b(?:title|aria-label)\s*=\s*\{/);
      expect(candidate.text, candidate.name).not.toMatch(/\bhref\s*=\s*\{[^}]*(?:payee|note|name)/);
    }
  });

  it('builds every option from an account name through isolatedText', () => {
    const withOptions = components.filter((candidate) => /<option\b/.test(candidate.text) && /\.name\b/.test(candidate.text));
    expect(withOptions.map((candidate) => candidate.name)).toEqual(['src/transactions/EditTransactionDialog.tsx']);
    for (const candidate of withOptions) {
      expect(candidate.text, candidate.name).toContain('isolatedText(');
    }
  });

  it('defines isolatedText once, in src/shared/isolated-text.ts', () => {
    const holders = sources.filter((candidate) => /function\s+isolatedText\b/.test(candidate.text)).map((c) => c.name);
    expect(holders).toEqual(['src/shared/isolated-text.ts']);
  });

  it('keeps the account name out of the document title (T417-05, M417-02 a)', () => {
    const heading = source('src/PageHeading.tsx').text;
    expect(heading).toMatch(/document\.title\s*=\s*documentTitle\(heading\);/);
    expect(heading).not.toMatch(/document\.title\s*=[^;]*subject/);
    expect(source('src/routes.ts').text).toMatch(/export function documentTitle\(heading: string\): string/);
    expect(source('src/PageHeading.tsx').text).toContain('<bdi>{subject}</bdi>');
  });
});

describe('M417-03: every write is confirmed, protected and honest', () => {
  it('calls the deletion from the delete dialog alone, with the id bound when it opened', () => {
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => /\bdeleteTransaction\s*\(/.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(callers).toEqual(['src/transactions/DeleteTransactionDialog.tsx']);
    const dialog = source('src/transactions/DeleteTransactionDialog.tsx').text;
    expect(dialog.match(/\bdeleteTransaction\(/g)).toHaveLength(1);
    expect(dialog).toContain('deleteTransaction(target.id, deps)');
    expect(source('src/transactions/TransactionsPage.tsx').text).toContain('id: line.id,');
    expect(source('src/transactions/EditTransactionDialog.tsx').text).toContain(
      'editTransaction(line.id, version, validation.input, deps)',
    );
  });

  it('opens the dialogs as native modals, with focus on Cancel in the delete dialog and no autofocus', () => {
    for (const name of ['DeleteTransactionDialog.tsx', 'EditTransactionDialog.tsx']) {
      const text = source(`src/transactions/${name}`).text;
      expect(text, name).toContain('<dialog');
      expect(text, name).toContain('showModal()');
      expect(text, name).toContain('event.preventDefault();');
      expect(text, name).not.toMatch(/autoFocus/);
    }
    expect(source('src/transactions/DeleteTransactionDialog.tsx').text).toContain('cancelRef.current?.focus()');
  });

  it('renders no dialog and no live region through a portal, and keeps both polite regions mounted', () => {
    const page = source('src/transactions/TransactionsPage.tsx').text;
    const panel = source('src/transactions/UndoPanel.tsx').text;
    expect(page).toContain('<div role="status" className="status-message">');
    expect(panel).toContain('<div role="status" className="status-message">');
    expect(panel).toContain('<Announcer announcement={announcement} />');
  });

  it('keeps the per-second countdown outside the live regions', () => {
    const panel = source('src/transactions/UndoPanel.tsx').text;
    expect(panel).toContain('<span role="timer">');
    const announcer = panel.slice(panel.indexOf('function Announcer'), panel.indexOf('export interface UndoPanelProps'));
    expect(announcer).not.toContain('clockText');
    expect(announcer).not.toContain('role="timer"');
  });

  it('keeps Add time in the tab order at the limit: aria-disabled, never disabled', () => {
    for (const candidate of components) {
      expect(candidate.text, candidate.name).not.toMatch(/\sdisabled(?:=|\s|>)/);
    }
    expect(source('src/transactions/UndoPanel.tsx').text).toContain('aria-describedby={atLimit ? limitId : undefined}');
  });
});
