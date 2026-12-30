import { describe, expect, it } from 'vitest';
import type { CategoryList } from '../api/ledger';
import {
  NO_CHOICE,
  categoryOptions,
  correctChoice,
  hasMissing,
  heldChoice,
  lineChoice,
  subcategoryOptions,
  withoutFavouriteGone,
  type CategoryListState,
} from './category-model';
import { FAVOURITE_GONE } from './messages';

// R-W45, M461-03 d and M461-04 a (#461): what a line shows, what a form holds and when the list is
// read again, over G1's four stale rows, the missing-id case and the unavailable case.

const BILLS = 'b1000000-0000-4000-8000-000000000001';
const TRANSPORT = 'b1000000-0000-4000-8000-000000000002';
const ELECTRICITY = 'b2000000-0000-4000-8000-000000000001';
const WATER = 'b2000000-0000-4000-8000-000000000002';
const GONE = 'b9000000-0000-4000-8000-000000000009';

interface Entry {
  readonly id: string;
  readonly name: string;
  readonly subs?: readonly (readonly [string, string])[];
}

function list(...entries: Entry[]): CategoryList {
  return {
    categories: entries.map((entry) => ({
      id: entry.id,
      name: entry.name,
      transactionCount: 0,
      subcategories: (entry.subs ?? []).map(([id, name]) => ({
        id,
        categoryId: entry.id,
        name,
        transactionCount: 0,
        favourite: false,
      })),
      subcategoryUsage: { used: 0, limit: null },
      favourite: false,
    })),
    usage: { used: entries.length, limit: null },
    starterSet: null,
  };
}

function ready(...entries: Entry[]): CategoryListState {
  return { kind: 'ready', list: list(...entries) };
}

const BEFORE = ready(
  { id: BILLS, name: 'Bills', subs: [[ELECTRICITY, 'Electricity']] },
  { id: TRANSPORT, name: 'Transport' },
);
const UNAVAILABLE: CategoryListState = { kind: 'unavailable' };
const CHOSEN = { categoryId: BILLS, subcategoryId: ELECTRICITY };

/** G1's stale-choice table: what changed, and what the controls must show. */
const STALE: readonly [string, CategoryListState, { categoryId: string | null; subcategoryId: string | null }][] = [
  ['add: "Bills" was deleted', ready({ id: TRANSPORT, name: 'Transport' }), NO_CHOICE],
  ['edit: "Bills" was deleted', ready({ id: TRANSPORT, name: 'Transport' }), NO_CHOICE],
  [
    'edit: "Electricity" was deleted',
    ready({ id: BILLS, name: 'Bills' }, { id: TRANSPORT, name: 'Transport' }),
    { categoryId: BILLS, subcategoryId: null },
  ],
  [
    'edit: "Electricity" was moved to "Transport"',
    ready({ id: BILLS, name: 'Bills' }, { id: TRANSPORT, name: 'Transport', subs: [[ELECTRICITY, 'Electricity']] }),
    { categoryId: TRANSPORT, subcategoryId: ELECTRICITY },
  ],
];

describe('correctChoice and heldChoice', () => {
  it.each(STALE)('%s', (_name, categories, expected) => {
    expect(heldChoice(categories, CHOSEN, NO_CHOICE)).toEqual(expected);
    if (categories.kind === 'ready') {
      expect(correctChoice(categories.list, CHOSEN)).toEqual(expected);
    }
  });

  it('drops an id the list does not hold, and keeps a choice it holds', () => {
    expect(heldChoice(BEFORE, { categoryId: GONE, subcategoryId: GONE }, CHOSEN)).toEqual(NO_CHOICE);
    expect(heldChoice(BEFORE, CHOSEN, NO_CHOICE)).toEqual(CHOSEN);
  });

  it('holds the stored choice for an edit and none for an add while there is no list', () => {
    const typed = { categoryId: TRANSPORT, subcategoryId: null };
    expect(heldChoice(UNAVAILABLE, typed, CHOSEN)).toEqual(CHOSEN);
    expect(heldChoice(UNAVAILABLE, typed, NO_CHOICE)).toEqual(NO_CHOICE);
  });

  it('copies the two members only', () => {
    const stored = { ...CHOSEN, payee: 'x' };
    expect(Object.keys(heldChoice(UNAVAILABLE, NO_CHOICE, stored)).sort()).toEqual(['categoryId', 'subcategoryId']);
  });
});

describe('lineChoice', () => {
  const line = (categoryId: string | null, subcategoryId: string | null) =>
    ({ kind: 'ordinary', categoryId, subcategoryId }) as const;

  it('shows nothing for a balance adjustment', () => {
    expect(lineChoice({ kind: 'balanceAdjustment', ...NO_CHOICE }, BEFORE)).toEqual({ kind: 'none' });
    expect(lineChoice({ kind: 'balanceAdjustment', ...NO_CHOICE }, UNAVAILABLE)).toEqual({ kind: 'none' });
  });

  it('says uncategorised only for no id, or ids a read list does not hold', () => {
    expect(lineChoice(line(null, null), BEFORE)).toEqual({ kind: 'uncategorised' });
    expect(lineChoice(line(null, null), UNAVAILABLE)).toEqual({ kind: 'uncategorised' });
    expect(lineChoice(line(GONE, GONE), BEFORE)).toEqual({ kind: 'uncategorised' });
  });

  it('says not available, never uncategorised, for a categorised line with no list', () => {
    expect(lineChoice(line(BILLS, null), UNAVAILABLE)).toEqual({ kind: 'unavailable' });
  });

  it('shows the category, both levels, or the category alone when the sub-category is missing', () => {
    expect(lineChoice(line(BILLS, null), BEFORE)).toEqual({ kind: 'chosen', category: 'Bills', subcategory: null });
    expect(lineChoice(line(BILLS, ELECTRICITY), BEFORE)).toEqual({
      kind: 'chosen',
      category: 'Bills',
      subcategory: 'Electricity',
    });
    expect(lineChoice(line(BILLS, WATER), BEFORE)).toEqual({ kind: 'chosen', category: 'Bills', subcategory: null });
  });

  it('reads a line of the space list the same way (#477, R-W55)', () => {
    const item = { kind: 'ordinary', accountId: 'a', payee: 'x', categoryId: BILLS, subcategoryId: ELECTRICITY } as const;
    expect(lineChoice(item, BEFORE)).toEqual({ kind: 'chosen', category: 'Bills', subcategory: 'Electricity' });
  });

  it('follows a moved sub-category to the parent the list holds', () => {
    const moved = STALE[3]?.[1] ?? UNAVAILABLE;
    expect(lineChoice(line(BILLS, ELECTRICITY), moved)).toEqual({
      kind: 'chosen',
      category: 'Transport',
      subcategory: 'Electricity',
    });
  });
});

describe('hasMissing (M461-03 d)', () => {
  const held = list({ id: BILLS, name: 'Bills', subs: [[ELECTRICITY, 'Electricity']] });

  it.each<[string, string | null, string | null, boolean]>([
    ['no choice', null, null, false],
    ['a held category', BILLS, null, false],
    ['a held sub-category', BILLS, ELECTRICITY, false],
    ['a missing category', GONE, null, true],
    ['a missing sub-category', BILLS, GONE, true],
  ])('%s', (_name, categoryId, subcategoryId, missing) => {
    expect(hasMissing([{ categoryId, subcategoryId }], held)).toBe(missing);
  });

  it('looks at every line, changes nothing and reads a single reloaded choice the same way', () => {
    const lines = [NO_CHOICE, { categoryId: GONE, subcategoryId: null }];
    const before = structuredClone(lines);
    expect(hasMissing(lines, held)).toBe(true);
    expect(hasMissing([], held)).toBe(false);
    expect(lines).toEqual(before);
  });
});

describe('the options of the two controls', () => {
  const held = list({ id: BILLS, name: 'Bi‮lls', subs: [[WATER, 'Water']] }, { id: TRANSPORT, name: 'alpha' });

  it('keep the server order, start with the fixed option and isolate each name', () => {
    expect(categoryOptions(held)).toEqual([
      { value: '', label: 'Uncategorised' },
      { value: BILLS, label: '⁨Bills⁩' },
      { value: TRANSPORT, label: '⁨alpha⁩' },
    ]);
    expect(subcategoryOptions(held, null)).toEqual([{ value: '', label: 'None' }]);
    expect(subcategoryOptions(held, BILLS)).toEqual([
      { value: '', label: 'None' },
      { value: WATER, label: '⁨Water⁩' },
    ]);
  });
});

describe('favourites come first in the two controls (#463, R-W52)', () => {
  /** A label without the isolate characters, as a person reads it. */
  const read = (label: string): string => label.replaceAll('\u2068', '').replaceAll('\u2069', '');

  /** G1's example, in the server's order, with the named entries marked. */
  function example(...marked: string[]): CategoryList {
    const names = ['Bills', 'Food', 'Home', 'Travel'];
    const subs = ['Gas', 'Internet', 'Water'];
    const base = list(
      ...names.map((name) => ({
        id: name,
        name,
        subs: name === 'Bills' ? subs.map((entry) => [entry, entry] as const) : [],
      })),
    );
    return {
      ...base,
      categories: base.categories.map((category) => ({
        ...category,
        favourite: marked.includes(category.name),
        subcategories: category.subcategories.map((entry) => ({ ...entry, favourite: marked.includes(entry.name) })),
      })),
    };
  }

  it("offers G1's order and labels, each group in the server order", () => {
    const held = example('Travel', 'Food', 'Water');
    expect(categoryOptions(held).map((option) => read(option.label))).toEqual([
      'Uncategorised',
      'Food (favourite)',
      'Travel (favourite)',
      'Bills',
      'Home',
    ]);
    expect(subcategoryOptions(held, 'Bills').map((option) => read(option.label))).toEqual([
      'None',
      'Water (favourite)',
      'Gas',
      'Internet',
    ]);
    // The suffix is outside the name's isolate.
    expect(categoryOptions(held)[1]?.label).toBe('\u2068Food\u2069 (favourite)');
    expect(held.categories.map((category) => category.name)).toEqual(['Bills', 'Food', 'Home', 'Travel']);
  });

  it('keeps the server order with no mark, and a favourite sub-category does not lift its category', () => {
    expect(categoryOptions(example()).map((option) => option.value)).toEqual(['', 'Bills', 'Food', 'Home', 'Travel']);
    const onlySub = example('Water');
    expect(categoryOptions(onlySub).map((option) => option.value)).toEqual(['', 'Bills', 'Food', 'Home', 'Travel']);
    expect(categoryOptions(onlySub)[1]?.label).not.toContain('(favourite)');
  });
});

describe('withoutFavouriteGone (#463)', () => {
  it('drops that text alone', () => {
    expect(withoutFavouriteGone({ category: FAVOURITE_GONE, amount: 'a' })).toEqual({ amount: 'a' });
    const other = { category: 'another', amount: 'a' };
    expect(withoutFavouriteGone(other)).toBe(other);
  });
});
