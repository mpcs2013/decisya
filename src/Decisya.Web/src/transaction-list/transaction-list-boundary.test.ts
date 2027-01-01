import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// R-W53 and R-W56 (#477 G2; G3 M477-02 e, S477-01): the source rules of the space's transaction
// list. They read files only and match on the code without its comments.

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

function withoutComments(text: string): string {
  return text.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:'"`])\/\/.*$/gm, '$1');
}

const sources = walk(srcRoot)
  .filter((file) => /\.(ts|tsx)$/.test(file) && !file.endsWith('.test.ts'))
  .map((file) => ({ name: rel(file), text: withoutComments(readFileSync(file, 'utf8')) }));

const list = sources.filter((source) => source.name.startsWith('src/transaction-list/'));
const components = list.filter((source) => source.name.endsWith('.tsx'));

function source(name: string): string {
  const found = sources.find((candidate) => candidate.name === name);
  if (found === undefined) {
    throw new Error(`No source file ${name}`);
  }
  return found.text;
}

// Real module references only, so a `from` inside ordinary code is not read as an import.
const SPECIFIER_PATTERNS = [
  // import ... from '...' and export ... from '...', on one line or several.
  /(?:^|;)[ \t]*(?:import|export)\b[^'"`;=()]*?\bfrom\s*['"]([^'"]+)['"]/gm,
  // import '...'
  /(?:^|;)[ \t]*import\s*['"]([^'"]+)['"]/gm,
  // import('...')
  /\bimport\s*\(\s*['"]([^'"]+)['"]/g,
];

function specifiersOf(text: string): string[] {
  return SPECIFIER_PATTERNS.flatMap((pattern) => [...text.matchAll(pattern)].map((m) => m[1] ?? ''));
}

describe('the scan itself', () => {
  it('reads a non-vacuous set of files', () => {
    expect(list.map((candidate) => candidate.name).sort()).toEqual([
      'src/transaction-list/TransactionFilterForm.tsx',
      'src/transaction-list/TransactionListPage.tsx',
      'src/transaction-list/TransactionTable.tsx',
      'src/transaction-list/filter-model.ts',
      'src/transaction-list/list-model.ts',
      'src/transaction-list/messages.ts',
    ]);
  });

  it('reads every form of module reference and nothing else', () => {
    const code = [
      "import a from 'one';",
      'import {\n  b,\n  type C,\n} from "two";',
      "export * from 'three';",
      "export type { D } from 'four';",
      "import 'five';",
      "const e = await import('six');",
      "{dateField('from', LABEL_FROM, fromRef)} {dateField('to', LABEL_TO, toRef)}",
      "export const f = draft.from === '' ? null : draft.from;",
    ].join('\n');
    expect(specifiersOf(code).sort()).toEqual(['five', 'four', 'one', 'six', 'three', 'two']);
  });
});

describe('R-W53: the filters go in a request body and are kept nowhere', () => {
  it('calls the search from the page alone', () => {
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => /\bsearchTransactions\s*\(/.test(candidate.text))
      .map((candidate) => candidate.name);
    expect(callers).toEqual(['src/transaction-list/TransactionListPage.tsx']);
  });

  it('posts to the constant path, with nothing built on it', () => {
    const client = source('src/api/ledger.ts');
    expect(client).toContain("export const TRANSACTION_SEARCH_PATH = '/api/ledger/transactions/search';");
    expect(client.match(/\bTRANSACTION_SEARCH_PATH\b/g)).toHaveLength(2);
    expect(client).toMatch(/TRANSACTION_SEARCH_PATH,\s*jsonRequest\('POST', searchPayload\(/);
    expect(client).not.toMatch(/\$\{TRANSACTION_SEARCH_PATH\}|TRANSACTION_SEARCH_PATH\s*\+/);
  });

  it.each([
    'useSearchParams',
    'useNavigate',
    '<Navigate',
    'navigate(',
    'state=',
    'history.',
    'localStorage',
    'sessionStorage',
    'indexedDB',
    'document.cookie',
    'document.title',
    'window.name',
    'console.',
    'createContext',
  ])('has no %s in the folder', (word) => {
    expect(list.filter((candidate) => candidate.text.includes(word)).map((c) => c.name)).toEqual([]);
  });

  it('builds a request from a checked draft or the applied snapshot only', () => {
    const page = source('src/transaction-list/TransactionListPage.tsx');
    expect([...page.matchAll(/\bsearchTransactions\(([^,]+),/g)].map((match) => match[1])).toEqual([
      'NO_FILTERS',
      'filters',
      'shown.filters',
    ]);
    expect([...page.matchAll(/void read\(([^,]+),/g)].map((match) => match[1])).toEqual(['check.filters', 'NO_FILTERS']);
  });

  it('gives every input autoComplete off (S477-01)', () => {
    const inputs = components.flatMap((candidate) =>
      [...candidate.text.matchAll(/<input\b[\s\S]*?\/>/g)].map((match) => match[0]),
    );
    expect(inputs.length).toBeGreaterThanOrEqual(2);
    for (const input of inputs) {
      expect(input).toContain('autoComplete="off"');
    }
  });

  it('imports only react, the router, the client, the heading, the routes, shared, the line parts and itself', () => {
    const allowed = new Set([
      'react',
      'react-router',
      '../api/ledger',
      '../api/bff',
      '../PageHeading',
      '../routes',
      '../transactions/alert-view',
      '../transactions/category-model',
      '../transactions/messages',
      '../transactions/register-model',
      '../transactions/TransactionCategory',
      '../transactions/TransactionSubject',
    ]);
    const offenders = list.flatMap((candidate) =>
      specifiersOf(candidate.text)
        .filter((spec) => !(allowed.has(spec) || spec.startsWith('./') || spec.startsWith('../shared/')))
        .map((spec) => `${candidate.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });
});

describe('R-W56: the table holds text', () => {
  const table = source('src/transaction-list/TransactionTable.tsx');

  it('has the five column headers with their scope and the roles of a table', () => {
    expect(table).toContain('[COLUMN_DATE, COLUMN_ACCOUNT, COLUMN_PAYEE, COLUMN_CATEGORY, COLUMN_AMOUNT]');
    expect(table).toContain('<th key={column} scope="col" role="columnheader">');
    for (const role of ['role="table"', 'role="row"', 'role="cell"']) {
      expect(table, role).toContain(role);
    }
  });

  it('shows the account name in bdi and the payee through TransactionSubject alone', () => {
    expect(table).toContain('<bdi>{account.name}</bdi>');
    expect(table.match(/\.name\b/g)).toHaveLength(1);
    expect(table).toContain('<TransactionSubject subject={line} />');
    expect(table).not.toMatch(/\.payee\b/);
  });

  it('writes the direction word and the amount with its code in one text', () => {
    expect(table).toContain('`${directionLabel(line.direction)} ${signedAmountText(line.direction, line.amount)}`');
  });

  it('builds every option from a name through isolatedText', () => {
    const form = source('src/transaction-list/TransactionFilterForm.tsx');
    expect(form).toContain('{isolatedText(account.name)}');
    expect(form.match(/\.name\b/g)).toHaveLength(1);
  });

  it.each(['dangerouslySetInnerHTML', 'innerHTML', 'createPortal', 'document.body'])('has no %s', (word) => {
    expect(list.filter((candidate) => candidate.text.includes(word)).map((c) => c.name)).toEqual([]);
  });

  it('puts no name in an attribute and uses no inline style', () => {
    for (const candidate of components) {
      expect(candidate.text, candidate.name).not.toMatch(/\b(?:title|aria-label)\s*=\s*\{/);
      expect(candidate.text, candidate.name).not.toMatch(/\bstyle\s*=\s*\{/);
    }
  });
});
