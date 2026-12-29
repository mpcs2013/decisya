import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

// R-W41 to R-W44 (#461 G2; G3 M461-01 and M461-02): the source rules of the categories page. They
// read files only and match on the code without its comments.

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

function codeOnly(text: string): string {
  return withoutComments(text)
    .replace(/`(?:[^`\\]|\\.)*`/g, '``')
    .replace(/'(?:[^'\\\n]|\\.)*'/g, "''")
    .replace(/"(?:[^"\\\n]|\\.)*"/g, '""');
}

const sources = walk(srcRoot)
  .filter((file) => /\.(ts|tsx)$/.test(file) && !file.endsWith('.test.ts'))
  .map((file) => {
    const raw = readFileSync(file, 'utf8');
    return { name: rel(file), text: withoutComments(raw), code: codeOnly(raw) };
  });

const categories = sources.filter((source) => source.name.startsWith('src/categories/'));
const components = categories.filter((source) => source.name.endsWith('.tsx'));

function source(name: string) {
  const found = sources.find((candidate) => candidate.name === name);
  if (found === undefined) {
    throw new Error(`No source file ${name}`);
  }
  return found;
}

/**
 * The module specifiers of real statements only: an import or export-from that starts a statement
 * (its clause holds no quote and no semicolon), a side-effect import, and a dynamic import anywhere.
 * The word "from" inside JSX text or a string is not one.
 */
function specifiersOf(text: string): string[] {
  const statement = /(?:^|;)[ \t]*(?:import|export)\b[^'";]*?\bfrom\s*['"]([^'"]+)['"]/gm;
  const sideEffect = /(?:^|;)[ \t]*import\s*['"]([^'"]+)['"]/gm;
  const dynamic = /\bimport\s*\(\s*['"`]([^'"`]+)['"`]/g;
  return [statement, sideEffect, dynamic].flatMap((pattern) =>
    [...text.matchAll(pattern)].map((m) => m[1] ?? ''),
  );
}

describe('the scan itself', () => {
  it('finds every form of import and export-from, and no word of a text', () => {
    const sample = [
      "import a from './a';",
      'import {',
      '  b,',
      "} from '../b';",
      "import type { C } from '../c';",
      "export * from '../d';",
      "export { e } from '../e';",
      "import './f';",
      "const g = 1; import h from '../h';",
      "const i = () => import('../i');",
    ].join('\n');
    expect(specifiersOf(sample).sort()).toEqual(['../b', '../c', '../d', '../e', '../h', '../i', './a', './f']);
    expect(specifiersOf("export function J() {\n  return <p>{' from '}<bdi>{x}</bdi>{y === 'z'}</p>;\n}")).toEqual([]);
  });

  it('reads a non-vacuous set of files', () => {
    const names = categories.map((candidate) => candidate.name);
    for (const expected of [
      'CategoriesPage.tsx',
      'CategoryList.tsx',
      'CategoryNameForm.tsx',
      'MoveSubcategoryForm.tsx',
      'DeleteCategoryDialog.tsx',
      'StarterSetOffer.tsx',
      'starter-languages.ts',
      'category-model.ts',
      'alert-view.ts',
      'messages.ts',
    ]) {
      expect(names, expected).toContain(`src/categories/${expected}`);
    }
  });
});

describe('R-W41: the boundary of the categories page', () => {
  const allowed = new Set([
    'react',
    'react-router',
    '../api/ledger',
    '../api/bff',
    '../api/tenancy',
    '../PageHeading',
    '../routes',
  ]);

  it('imports only react, the router, the three api modules, the heading, the routes, shared and itself', () => {
    const offenders = categories.flatMap((candidate) =>
      specifiersOf(candidate.text)
        .filter((spec) => !(allowed.has(spec) || spec.startsWith('./') || spec.startsWith('../shared/')))
        .map((spec) => `${candidate.name} -> ${spec}`),
    );
    expect(offenders).toEqual([]);
  });

  it('takes from the tenancy client the role lookup and its type only', () => {
    for (const candidate of categories) {
      for (const match of candidate.text.matchAll(/import\s+(?:type\s+)?\{([^}]*)\}\s+from\s+'\.\.\/api\/tenancy'/g)) {
        for (const name of (match[1] ?? '').split(',').map((part) => part.replace(/^\s*type\s+/, '').trim())) {
          expect(['fetchOwnRole', 'OwnRole', ''], `${candidate.name} imports ${name}`).toContain(name);
        }
      }
    }
  });

  it('is imported only by App.tsx, is not imported by the transactions, and calls no fetch', () => {
    const importers = sources
      .filter((candidate) => !candidate.name.startsWith('src/categories/'))
      .filter((candidate) => specifiersOf(candidate.text).some((spec) => /(^|\/)categories(\/|$)/.test(spec)))
      .map((candidate) => candidate.name);
    expect(importers).toEqual(['src/App.tsx']);
    expect(categories.filter((candidate) => /\bfetch\s*\(/.test(candidate.code)).map((c) => c.name)).toEqual([]);
  });

  it('holds no clock and no arithmetic (R-W23)', () => {
    const banned = /\bDate\b|\bTemporal\b|\bgetTime\b|\bperformance\b|\bMath\b|\bparseFloat\b|\bparseInt\b| [*/%] /;
    expect(categories.filter((candidate) => banned.test(candidate.code)).map((c) => c.name)).toEqual([]);
    expect(readFileSync(join(webRoot, 'eslint.config.js'), 'utf8')).toContain("'src/categories/**/*.{ts,tsx}'");
  });
});

describe('R-W42: text stays text on the categories page (M461-01)', () => {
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
    'setTimeout',
    'createContext',
    'console.',
    'document.title',
    'localStorage',
    'sessionStorage',
    // M461-01 b: no name can reach history.state.
    'useNavigate',
    '<Navigate',
    'navigate(',
    'state=',
  ];

  it.each(banned)('has no %s', (word) => {
    expect(categories.filter((candidate) => candidate.text.includes(word)).map((c) => c.name)).toEqual([]);
  });

  it('wraps every name rendered as JSX text in bdi', () => {
    const member = /\{[A-Za-z_.?]*[nN]ame\}/g;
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
    expect(count).toBeGreaterThan(8);
    expect(offenders).toEqual([]);
  });

  it('builds every option from a name through isolatedText', () => {
    const withOptions = components.filter((candidate) => /<option\b/.test(candidate.text));
    expect(withOptions.map((candidate) => candidate.name)).toEqual(['src/categories/MoveSubcategoryForm.tsx']);
    expect(withOptions[0]?.text).toContain('{isolatedText(target.name)}');
  });

  it('puts no name in an attribute, and uses no inline style and no native disabled', () => {
    for (const candidate of components) {
      expect(candidate.text, candidate.name).not.toMatch(/\b(?:title|aria-label)\s*=\s*\{/);
      expect(candidate.text, candidate.name).not.toMatch(/\b(?:href|id)\s*=\s*\{[^}]*[nN]ame\b/);
      expect(candidate.text, candidate.name).not.toMatch(/\bstyle\s*=\s*\{/);
      expect(candidate.text, candidate.name).not.toMatch(/\sdisabled(?:=|\s|>)/);
    }
  });

  it('gives every input autoComplete off', () => {
    const inputs = components.flatMap((candidate) =>
      [...candidate.text.matchAll(/<input\b[\s\S]*?\/>/g)].map((match) => match[0]),
    );
    expect(inputs.length).toBeGreaterThanOrEqual(1);
    for (const input of inputs) {
      expect(input).toContain('autoComplete="off"');
    }
  });
});

describe('R-W50: the star toggle (#463)', () => {
  const toggle = source('src/shared/FavouriteToggle.tsx');
  const holders = ['src/categories/CategoriesPage.tsx', 'src/transactions/CategoryFields.tsx'];
  const renderers = ['src/categories/CategoryList.tsx', 'src/transactions/CategoryFields.tsx'];

  it('writes a mark from the page and the form fields alone, once each', () => {
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => /\bsetFavourite\s*\(/.test(candidate.code))
      .map((candidate) => candidate.name)
      .sort();
    expect(callers).toEqual(holders);
    for (const name of holders) {
      expect(source(name).code.match(/\bsetFavourite\s*\(/g), name).toHaveLength(1);
    }
  });

  it('is the only element with aria-pressed, a plain button with a hidden star and children for its name', () => {
    const pressed = sources.filter((candidate) => candidate.text.includes('aria-pressed')).map((c) => c.name);
    expect(pressed).toEqual(['src/shared/FavouriteToggle.tsx']);
    expect(toggle.text).toContain('type="button"');
    expect(toggle.text).toContain('<svg aria-hidden="true" focusable="false"');
    expect(toggle.text).toContain("aria-disabled={busy ? 'true' : undefined}");
    expect(toggle.text).toContain('<span className="visually-hidden">{children}</span>');
    expect(toggle.text).not.toMatch(/\sdisabled(?:=|\s|>)/);
    expect(toggle.text).not.toMatch(/\b(?:title|aria-label)\s*=/);
    expect(toggle.text).not.toMatch(/\bstyle\s*=/);
  });

  it('takes every name inside bdi', () => {
    for (const name of renderers) {
      const uses = [...source(name).text.matchAll(/<FavouriteToggle\b[\s\S]*?<\/FavouriteToggle>/g)];
      expect(uses, name).toHaveLength(2);
      for (const use of uses) {
        const children = use[0].replace(/<bdi>\{(?:sub)?category\.name\}<\/bdi>/g, '');
        expect(children.slice(children.indexOf('{FAVOURITE_LABEL}')), name).not.toMatch(/\.name\b/);
      }
    }
  });

  it('sends no confirm header with a favourite path', () => {
    const client = source('src/api/ledger.ts').text;
    const body = client.slice(client.indexOf('function setFavourite'), client.indexOf('const STARTER_SET_API_PATH'));
    expect(body).toContain('/favourite`');
    expect(body).not.toMatch(/CONFIRM|Decisya-Confirm/);
  });
});

describe('R-W48: the offer of the starter set (#462)', () => {
  const offer = source('src/categories/StarterSetOffer.tsx');
  const page = source('src/categories/CategoriesPage.tsx');

  it.each(['acceptStarterSet', 'declineStarterSet'])('calls %s once, from the offer alone', (name) => {
    const call = new RegExp(`\\b${name}\\(`, 'g');
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => new RegExp(`\\b${name}\\(`).test(candidate.code))
      .map((candidate) => candidate.name);
    expect(callers).toEqual(['src/categories/StarterSetOffer.tsx']);
    expect(offer.code.match(call)).toHaveLength(1);
  });

  it('is rendered by the page alone, for a known owner with an open offer only', () => {
    const renderers = sources.filter((candidate) => /<StarterSetOffer\b/.test(candidate.code)).map((c) => c.name);
    expect(renderers).toEqual(['src/categories/CategoriesPage.tsx']);
    expect(page.code.match(/<StarterSetOffer\b/g)).toHaveLength(1);
    expect(page.text).toMatch(/view\.list\.starterSet !== null && role === 'owner' \? \(\s*<StarterSetOffer\b/);
  });

  it('takes every lang value from the one table of languages', () => {
    const values = components.flatMap((candidate) =>
      [...candidate.text.matchAll(/\slang=(\{[^}]*\}|"[^"]*")/g)].map((match) => `${candidate.name}: ${match[1] ?? ''}`),
    );
    expect(values.sort()).toEqual([
      'src/categories/StarterSetOffer.tsx: {chosen?.tag}',
      'src/categories/StarterSetOffer.tsx: {option.tag}',
    ]);
    expect(offer.text).toContain('const chosen = STARTER_LANGUAGES.find(');
    expect(offer.text).toContain('{STARTER_LANGUAGES.map((option) =>');
  });

  it('holds no starter name of its own, and renders the names of its prop in bdi', () => {
    expect(offer.text).toContain('const preview = starterSet.find(');
    expect(offer.text).toContain('<bdi>{category.name}</bdi>');
    expect(offer.text).toContain('<bdi>{entry}</bdi>');
  });

  it('has no timer, storage, native disabled or confirm header', () => {
    for (const candidate of [offer, source('src/categories/starter-languages.ts')]) {
      expect(candidate.text, candidate.name).not.toMatch(/setTimeout|Storage|Decisya-Confirm|CONFIRM_HEADER/);
      expect(candidate.text, candidate.name).not.toMatch(/\sdisabled(?:=|\s|>)/);
    }
  });
});

describe('R-W43: the client holds no limit', () => {
  const mention = /limit|used/i;
  const bigNumeral = /\b(?!(?:0|1)\b)\d+\b/;

  it('has no numeric literal beyond 0 and 1 on a line that mentions a limit or a used count', () => {
    const scanned = [
      ...categories,
      source('src/transactions/category-model.ts'),
      source('src/transactions/CategoryFields.tsx'),
      source('src/transactions/TransactionCategory.tsx'),
      source('src/api/ledger.ts'),
    ];
    const lines = scanned.flatMap((candidate) => candidate.code.split('\n').filter((line) => mention.test(line)));
    expect(lines.length).toBeGreaterThan(10);
    const offenders = scanned.flatMap((candidate) =>
      candidate.code
        .split('\n')
        .filter((line) => mention.test(line) && bigNumeral.test(line))
        .map((line) => `${candidate.name}: ${line.trim()}`),
    );
    expect(offenders).toEqual([]);
  });
});

describe('R-W44: a delete is confirmed (M461-02 a)', () => {
  const dialog = source('src/categories/DeleteCategoryDialog.tsx').text;

  it.each(['deleteCategory', 'deleteSubcategory'])('calls %s once, from the dialog alone, with the bound id', (name) => {
    const call = new RegExp(`\\b${name}\\(`, 'g');
    const callers = sources
      .filter((candidate) => candidate.name !== 'src/api/ledger.ts')
      .filter((candidate) => new RegExp(`\\b${name}\\(`).test(candidate.code))
      .map((candidate) => candidate.name);
    expect(callers).toEqual(['src/categories/DeleteCategoryDialog.tsx']);
    expect(dialog.match(call)).toHaveLength(1);
    expect(dialog).toContain(`${name}(target.id, deps)`);
    expect(dialog).not.toMatch(/\.categories\b|\.map\(|\.find\(|\.at\(|\bindex\b/);
  });

  it('keeps the confirm header in the client alone', () => {
    const holders = sources.filter((candidate) => candidate.code.includes('CONFIRM_HEADER')).map((c) => c.name);
    expect(holders).toEqual(['src/api/ledger.ts']);
  });

  it('is a native modal with focus on Cancel and no autofocus', () => {
    expect(dialog).toContain('<dialog');
    expect(dialog).toContain('showModal()');
    expect(dialog).toContain('event.preventDefault();');
    expect(dialog).toContain('cancelRef.current?.focus()');
    expect(dialog).not.toMatch(/autoFocus/);
  });
});
