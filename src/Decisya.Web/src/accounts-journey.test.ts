import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  choosePath,
  compareFacts,
  expectedCreates,
  FRESH_STACK_MESSAGE,
  NEEDS_LIMITED_PLAN_MESSAGE,
  pathReport,
  REQUIRED_FACTS,
  type JourneyFact,
  type JourneyPath,
} from '../e2e/accounts-journey';

// R-W16: the journey cannot pass vacuously. The path choice and the proof sets live in one pure
// module; this test pins every branch and every set.

const webRoot = fileURLToPath(new URL('../', import.meta.url));
const skipped = new Set(['node_modules', 'test-results', 'playwright-report', 'dist']);

function walk(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (skipped.has(entry.name)) {
      return [];
    }
    const full = join(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

describe('choosePath', () => {
  it.each<[number, number | null, boolean, string]>([
    [0, 2, false, 'full'],
    [1, 2, false, 'topped-up'],
    [2, 2, false, 'at-limit'],
    [3, 2, false, 'at-limit'],
    [0, 2, true, 'full'],
    [0, 1, false, 'full'],
    [1, 3, false, 'topped-up'],
    [2, 3, false, 'topped-up'],
  ])('used %i of limit %s (required full: %s) is %s', (used, limit, requiresFull, path) => {
    expect(choosePath(used, limit, requiresFull)).toEqual({ ok: true, path });
  });

  it.each<[number, number, string]>([
    [1, 2, FRESH_STACK_MESSAGE],
    [2, 2, FRESH_STACK_MESSAGE],
    [5, 2, FRESH_STACK_MESSAGE],
  ])('fails used %i of %i when the run requires the full path', (used, limit, message) => {
    expect(choosePath(used, limit, true)).toEqual({ ok: false, message });
  });

  it('fails a plan with no limit, whatever the flag says', () => {
    expect(choosePath(0, null, false)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
    expect(choosePath(0, null, true)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
    expect(choosePath(3, null, false)).toEqual({ ok: false, message: NEEDS_LIMITED_PLAN_MESSAGE });
  });

  it('uses the fixed fresh-stack message', () => {
    expect(FRESH_STACK_MESSAGE).toBe(
      'The accounts journey needs a fresh stack: this user’s space already holds accounts.',
    );
  });
});

describe('the proof sets', () => {
  const all: JourneyFact[] = [
    'empty-state',
    'create-request-exact',
    'create-listed',
    'limit-refused-409',
    'limit-message',
    'rename-put-200',
    'rename-listed',
    'rename-restored',
    'rename-cancelled',
    'storage-clean',
    'no-client-cache',
    'isolation',
  ];

  it('pins the three sets exactly', () => {
    expect([...REQUIRED_FACTS.full].sort()).toEqual(all.filter((f) => f !== 'rename-restored').sort());
    expect([...REQUIRED_FACTS['topped-up']].sort()).toEqual(all.filter((f) => f !== 'empty-state').sort());
    expect([...REQUIRED_FACTS['at-limit']].sort()).toEqual(
      all
        .filter((f) => !['empty-state', 'create-request-exact', 'create-listed'].includes(f))
        .sort(),
    );
  });

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])('accepts exactly the %s set', (path) => {
    expect(compareFacts(path, new Set(REQUIRED_FACTS[path]))).toEqual({ missing: [], extra: [] });
  });

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])(
    'fails the %s set when any one fact is removed (a skipped step or a removed assertion)',
    (path) => {
      for (const fact of REQUIRED_FACTS[path]) {
        const proved = new Set(REQUIRED_FACTS[path].filter((other) => other !== fact));
        expect(compareFacts(path, proved).missing, `without ${fact}`).toEqual([fact]);
      }
    },
  );

  it.each<JourneyPath>(['full', 'topped-up', 'at-limit'])(
    'fails the %s set when a fact of another path is added',
    (path) => {
      for (const fact of all.filter((candidate) => !REQUIRED_FACTS[path].includes(candidate))) {
        const proved = new Set([...REQUIRED_FACTS[path], fact]);
        expect(compareFacts(path, proved).extra, `with ${fact}`).toEqual([fact]);
      }
    },
  );

  it('counts the creates each path must observe', () => {
    expect(expectedCreates('full', 0, 2)).toBe(2);
    expect(expectedCreates('topped-up', 1, 2)).toBe(1);
    expect(expectedCreates('topped-up', 2, 5)).toBe(3);
    expect(expectedCreates('at-limit', 2, 2)).toBe(0);
  });

  it('writes the path report line', () => {
    expect(pathReport('full', 'firefox', 0, 2, true)).toBe(
      'full (firefox, used 0 of 2 at start, full path required: true)',
    );
    expect(pathReport('at-limit', 'chromium', 2, 2, false)).toBe(
      'at-limit (chromium, used 2 of 2 at start, full path required: false)',
    );
  });
});

describe('the journey observes and never fulfils (M342-05 b)', () => {
  const spec = readFileSync(join(webRoot, 'e2e/accounts.spec.ts'), 'utf8');
  const start = spec.indexOf("test('accounts journey on the real stack'");
  const end = spec.indexOf('// Layer 2: stubbed API answers.');

  it('finds the journey in the spec', () => {
    expect(start).toBeGreaterThan(-1);
    expect(end).toBeGreaterThan(start);
  });

  it('registers no route and calls no stub inside the journey', () => {
    const journey = spec.slice(start, end);
    expect(journey.length).toBeGreaterThan(3000);
    expect(journey).not.toMatch(/\.route\(|\.fulfill\(|stubLedger|stubRole|stubCapabilities|openStubbed/);
  });

  it('proves a fact only through prove(), and checks the sets at the end', () => {
    const journey = spec.slice(start, end);
    expect(journey).toContain('compareFacts(path, proved)');
    expect(journey).toContain('accounts-journey-path');
  });
});

describe('the flag that requires the full path', () => {
  const variable = 'GITHUB' + '_ACTIONS';
  const files = walk(webRoot).filter((file) => /\.(ts|tsx|js|json|html)$/.test(file));

  it('is read by accountsJourneyRequiresFullPath exactly as `=== true`', () => {
    const support = readFileSync(join(webRoot, 'e2e/support.ts'), 'utf8');
    const start = support.indexOf('export function accountsJourneyRequiresFullPath');
    expect(start).toBeGreaterThan(-1);
    const end = support.indexOf('\n}\n', start);
    const body = support.slice(start, end);
    expect(body).toContain(`return process.env.${variable} === 'true';`);
    expect(body.split('process.env').length - 1).toBe(1);
  });

  it('is read nowhere else under src/Decisya.Web', () => {
    expect(files.length).toBeGreaterThan(30);
    const holders = files
      .filter((file) => readFileSync(file, 'utf8').includes(variable))
      .map((file) => relative(webRoot, file).replaceAll('\\', '/'));
    expect(holders).toEqual(['e2e/support.ts']);
  });
});
