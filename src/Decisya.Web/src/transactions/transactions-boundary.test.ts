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
      // #394 (R-W35, R-W36): the set-balance dialog, its model and the one place a subject is shown.
      'SetBalanceDialog.tsx',
      'set-balance-model.ts',
      'TransactionSubject.tsx',
    ]) {
      expect(names, expected).toContain(`src/transactions/${expected}`);
    }
    expect(shared.map((candidate) => candidate.name)).toEqual(
      expect.arrayContaining([
        'src/shared/calendar-date.ts',
        'src/shared/isolated-text.ts',
        'src/shared/ProblemAlert.tsx',
        'src/shared/messages.ts',
        'src/shared/balance-entry.ts',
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

  it('imports calendar-date.ts from the form models, the register model and the set-balance model only', () => {
    const importers = sources
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)calendar-date$/.test(spec)))
      .map((candidate) => candidate.name)
      .sort();
    expect(importers).toEqual([
      'src/accounts/form-model.ts',
      'src/transactions/form-model.ts',
      'src/transactions/register-model.ts',
      'src/transactions/set-balance-model.ts',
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
    // #394 (R-W24 changed): the caller's own role, for method 2 of the set-balance dialog.
    '../api/tenancy',
    '../PageHeading',
    '../routes',
  ]);

  it('imports only react, the router, the client, the role, the heading, the routes, money, shared and itself', () => {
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
        .filter((spec) => /accounts|session|legal|capabilities/.test(spec))
        .map((spec) => `${candidate.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('takes from the tenancy client the role lookup and its type only (R-W24, M394-05 c)', () => {
    const importers = transactions.filter((candidate) =>
      specifiersOf(candidate.text).some((spec) => /tenancy/.test(spec)),
    );
    expect(importers.map((candidate) => candidate.name).sort()).toEqual([
      'src/transactions/SetBalanceDialog.tsx',
      'src/transactions/TransactionsPage.tsx',
      'src/transactions/set-balance-model.ts',
    ]);
    for (const candidate of importers) {
      for (const match of candidate.text.matchAll(/import\s+(?:type\s+)?\{([^}]*)\}\s+from\s+'\.\.\/api\/tenancy'/g)) {
        const names = (match[1] ?? '')
          .split(',')
          .map((name) => name.replace(/^\s*type\s+/, '').trim())
          .filter((name) => name !== '');
        for (const name of names) {
          expect(['fetchOwnRole', 'OwnRole'], `${candidate.name} imports ${name}`).toContain(name);
        }
      }
    }
  });

  it('keeps the shared balance entry to the account form model and the set-balance model (R-W24)', () => {
    const importers = sources
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)balance-entry$/.test(spec)))
      .map((candidate) => candidate.name)
      .sort();
    expect(importers).toEqual(['src/accounts/form-model.ts', 'src/transactions/set-balance-model.ts']);
  });

  it('is imported only by App.tsx and by the space list (#477), which shares its line parts', () => {
    const importers = sources
      .filter((candidate) => !candidate.name.startsWith('src/transactions/'))
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)transactions(\/|$)/.test(spec)))
      .map((candidate) => candidate.name)
      .sort();
    expect(importers).toEqual([
      'src/App.tsx',
      'src/transaction-list/TransactionFilterForm.tsx',
      'src/transaction-list/TransactionListPage.tsx',
      'src/transaction-list/TransactionTable.tsx',
      'src/transaction-list/filter-model.ts',
      'src/transaction-list/list-model.ts',
    ]);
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
    // R-W35 (#394): a payee is rendered only by TransactionSubject, so fewer places remain here.
    expect(count).toBeGreaterThan(3);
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

  it('builds every option from an account or category name through isolatedText', () => {
    // #461: the category options take their labels from category-model.ts, which isolates each name.
    const withOptions = components.filter(
      (candidate) => /<option\b/.test(candidate.text) && /\.name\b|\bcategoryOptions\(/.test(candidate.text),
    );
    expect(withOptions.map((candidate) => candidate.name).sort()).toEqual([
      'src/transactions/CategoryFields.tsx',
      'src/transactions/EditTransactionDialog.tsx',
    ]);
    expect(source('src/transactions/EditTransactionDialog.tsx').text).toContain('isolatedText(');
    const fields = source('src/transactions/CategoryFields.tsx').text;
    expect(fields).toContain('subcategoryOptions(');
    // #463: the one other use of a name there is a star toggle's hidden name, as text in bdi.
    expect(fields.replace(/<bdi>\{(?:sub)?category\.name\}<\/bdi>/g, '')).not.toMatch(/\.name\b/);
    const model = source('src/transactions/category-model.ts').text;
    expect(model.match(/label: isolatedText\([a-z]+\.name\)/g)).toHaveLength(2);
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
    for (const name of ['DeleteTransactionDialog.tsx', 'EditTransactionDialog.tsx', 'SetBalanceDialog.tsx']) {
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
    // The one native disabled control is method 2 of the set-balance dialog (#394 D10): a radio
    // that the person must be able to see as unavailable, with its reason linked as its description.
    for (const candidate of components.filter((item) => item.name !== 'src/transactions/SetBalanceDialog.tsx')) {
      expect(candidate.text, candidate.name).not.toMatch(/\sdisabled(?:=|\s|>)/);
    }
    expect(source('src/transactions/UndoPanel.tsx').text).toContain('aria-describedby={atLimit ? limitId : undefined}');
  });

  it('allows a native disabled attribute in the set-balance dialog on the opening-balance radio alone', () => {
    const dialog = source('src/transactions/SetBalanceDialog.tsx').text;
    const uses = [...dialog.matchAll(/\sdisabled(?:=|\s|>)/g)];
    expect(uses).toHaveLength(1);
    const before = dialog.slice(0, uses[0]?.index ?? 0);
    expect(before.slice(before.lastIndexOf('<input'))).toContain('value="opening"');
    // Every button of the dialog stays focusable: aria-disabled while a write is pending, never disabled.
    expect(dialog).toContain("aria-disabled={busy ? 'true' : undefined}");
  });
});

describe('R-W35 (#394): the kind decides, and the subject is text', () => {
  it('defines the words "Balance adjustment" once, in messages.ts', () => {
    const holders = sources
      .filter((candidate) => /['"`]Balance adjustment['"`]/.test(candidate.text))
      .map((candidate) => candidate.name);
    expect(holders).toEqual(['src/transactions/messages.ts']);
    expect(source('src/transactions/messages.ts').text.match(/BALANCE_ADJUSTMENT_LABEL\s*=/g)).toHaveLength(1);
  });

  it('renders a payee as JSX in TransactionSubject.tsx alone, inside bdi', () => {
    const payee = /\{[A-Za-z_.?]*payee\}/g;
    const holders: string[] = [];
    for (const candidate of components) {
      for (const match of candidate.text.matchAll(payee)) {
        const before = candidate.text.slice(0, match.index);
        if (before.endsWith('=')) {
          continue; // an attribute value (value={values.payee}) is set by React, not shown as text
        }
        holders.push(candidate.name);
        expect(before, candidate.name).toMatch(/<bdi[^>]*>$/);
      }
    }
    expect(holders).toEqual(['src/transactions/TransactionSubject.tsx']);
  });

  it('shows the fixed label as a text node in TransactionSubject.tsx, chosen by the kind', () => {
    const subject = source('src/transactions/TransactionSubject.tsx').text;
    expect(subject).toContain("subject.kind === 'balanceAdjustment'");
    expect(subject).toContain('{BALANCE_ADJUSTMENT_LABEL}');
    expect(subject).toContain('<bdi>{subject.payee}</bdi>');
  });

  it('never decides anything from the words of a payee', () => {
    // A branch on the payee text would let a member type "Balance adjustment" and be counted as one.
    const offenders = transactions
      .filter((candidate) => /payee\s*[!=]==\s*(?:['"`]|BALANCE_ADJUSTMENT_LABEL)|BALANCE_ADJUSTMENT_LABEL\s*[!=]==/.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(offenders).toEqual([]);
  });

  it('compares the kind only with the two values of TRANSACTION_KINDS', () => {
    const allowed = new Set(['ordinary', 'balanceAdjustment']);
    const offenders: string[] = [];
    for (const candidate of transactions) {
      for (const match of candidate.text.matchAll(/\.kind\s*[!=]==\s*'([^']+)'/g)) {
        const value = match[1] ?? '';
        // Other discriminants of this screen (a result, a label, a focus target) are not transaction kinds.
        const isTransactionKindName = /^(?:ordinary|balanceAdjustment|balance_adjustment|adjustment|Ordinary|BalanceAdjustment)$/.test(value);
        if (isTransactionKindName && !allowed.has(value)) {
          offenders.push(`${candidate.name}: ${value}`);
        }
      }
    }
    expect(offenders).toEqual([]);
  });
});

describe('R-W45 (#461): the category side of the screen', () => {
  const categoryFiles = [
    'src/transactions/CategoryFields.tsx',
    'src/transactions/TransactionCategory.tsx',
    'src/transactions/category-model.ts',
  ];

  it('renders the category of a line in TransactionCategory.tsx alone, as two elements in bdi', () => {
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/transactions/category-model.ts')
      .filter((candidate) => /\blineChoice\s*\(/.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(callers).toEqual(['src/transactions/TransactionCategory.tsx']);
    const line = source('src/transactions/TransactionCategory.tsx').text;
    expect(line).toContain('<bdi>{choice.category}</bdi>');
    expect(line).toContain('<bdi>{choice.subcategory}</bdi>');
    expect(line.match(/\{choice\.category\}/g)).toHaveLength(1);
    expect(line.match(/\{choice\.subcategory\}/g)).toHaveLength(1);
    expect(line).toContain('className="category-name"');
    expect(line).toContain('className="subcategory-name"');
  });

  it('renders the two controls for an ordinary transaction only', () => {
    const holders = components
      .filter((candidate) => candidate.text.includes('<CategoryFields'))
      .map((candidate) => candidate.name);
    expect(holders).toEqual(['src/transactions/TransactionFields.tsx']);
    const fields = source('src/transactions/TransactionFields.tsx').text;
    const ordinary = fields.indexOf("{kind === 'ordinary' ? (");
    const end = fields.indexOf(') : null}', ordinary);
    expect(ordinary).toBeGreaterThan(0);
    expect(fields.indexOf('<CategoryFields')).toBeGreaterThan(ordinary);
    expect(fields.indexOf('<CategoryFields')).toBeLessThan(end);
  });

  it('reads the list from the three pages only, and defines refreshCategories once (M461-03 a)', () => {
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => /\blistCategories\s*\(/.test(candidate.code))
      .map((candidate) => candidate.name)
      .sort();
    expect(callers).toEqual([
      'src/categories/CategoriesPage.tsx',
      'src/transaction-list/TransactionListPage.tsx',
      'src/transactions/TransactionsPage.tsx',
    ]);
    const definers = sources
      .filter((candidate) => /\b(?:const|function)\s+refreshCategories\b\s*(?:=|\()/.test(candidate.code))
      .map((candidate) => candidate.name);
    expect(definers).toEqual(['src/transactions/TransactionsPage.tsx']);
    const page = source('src/transactions/TransactionsPage.tsx').code;
    expect(page.match(/\bconst refreshCategories\b/g)).toHaveLength(1);
    // Never from an effect of its own: the load, "Show more" and the two forms are the callers.
    expect(page.match(/\bvoid refreshCategories\(\)/g)).toHaveLength(2);
  });

  it('re-reads after "reload latest" only for a choice the held list does not hold (rule 5)', () => {
    const dialog = source('src/transactions/EditTransactionDialog.tsx').code;
    const reload = dialog.slice(dialog.indexOf('async function reloadLatest'), dialog.indexOf('async function submit'));
    expect(reload.match(/\brefreshCategories\(\)/g)).toHaveLength(1);
    expect(reload).toContain('hasMissing([result.transaction], held.list)');
    expect(reload.indexOf('refreshCategories()')).toBeLessThan(reload.indexOf('inFlight.current = false'));
    expect(reload.indexOf('refreshCategories()')).toBeLessThan(reload.indexOf('heldChoice('));
  });

  it.each(['useNavigate', '<Navigate', 'navigate(', 'state='])(
    'has no %s in the category files (M461-01 b)',
    (word) => {
      expect(categoryFiles.filter((name) => source(name).text.includes(word))).toEqual([]);
    },
  );

  it('puts no name in an attribute in the category files (M461-01 a)', () => {
    for (const name of categoryFiles) {
      expect(source(name).text, name).not.toMatch(/\b(?:title|aria-label|id|href)\s*=\s*\{[^}]*[nN]ame\b/);
    }
  });
});

describe('R-W36 (#394): the set-balance dialog source', () => {
  const dialog = source('src/transactions/SetBalanceDialog.tsx').text;

  it('has no number input, no date input and no inline style', () => {
    expect(dialog).not.toMatch(/type\s*=\s*["'](?:number|date)["']/);
    expect(dialog).not.toMatch(/\bstyle\s*=\s*\{/);
  });

  it('gives every input autoComplete off', () => {
    const inputs = [...dialog.matchAll(/<input\b[\s\S]*?\/>/g)].map((match) => match[0]);
    expect(inputs).toHaveLength(4);
    for (const input of inputs) {
      expect(input).toContain('autoComplete="off"');
    }
  });

  it('has no raw HTML sink and no title or aria-label with an expression', () => {
    expect(dialog).not.toMatch(/dangerouslySetInnerHTML|innerHTML|outerHTML|insertAdjacentHTML|document\.write/);
    expect(dialog).not.toMatch(/\b(?:title|aria-label)\s*=\s*\{/);
  });

  it('shows the account name in bdi, in the heading, and nowhere else as text', () => {
    expect(dialog.match(/<bdi>\{account\.name\}<\/bdi>/g)).toHaveLength(1);
    expect(dialog.match(/\{account\.name\}/g)).toHaveLength(1);
    expect(source('src/transactions/TransactionsPage.tsx').text).toContain('<bdi>{ready.account.name}</bdi>');
  });

  it('offers no choice before the person makes it and links the reason to the unavailable method', () => {
    expect(dialog).toContain("checked={values.method === 'adjustment'}");
    expect(dialog).toContain("checked={values.method === 'opening'}");
    expect(dialog).toContain('aria-describedby={ids.adjustmentEffect}');
    expect(dialog).toContain('ids.openingReason');
    expect(dialog).toMatch(/useState<SetBalanceValues>\(\(\) => \(\{ balance: '', method: null, date: localDate \}\)\)/);
  });

  it('sends only through the two client functions, and only from the submit handler', () => {
    expect(dialog.match(/\bcreateBalanceAdjustment\(/g)).toHaveLength(1);
    expect(dialog.match(/\bcorrectOpeningBalance\(/g)).toHaveLength(1);
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => /\b(?:createBalanceAdjustment|correctOpeningBalance|editBalanceAdjustment)\s*\(/.test(candidate.code))
      .map((candidate) => candidate.name)
      .sort();
    expect(callers).toEqual([
      'src/accounts/CorrectOpeningBalanceForm.tsx',
      'src/transactions/EditTransactionDialog.tsx',
      'src/transactions/SetBalanceDialog.tsx',
    ]);
  });
});
