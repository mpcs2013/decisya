import { describe, expect, it } from 'vitest';
import type { Account, CategoryList } from '../api/ledger';
import type { CategoryListState } from '../transactions/category-model';
import {
  EMPTY_DRAFT,
  NO_FILTERS,
  UNCATEGORISED_VALUE,
  categoryFilterOptions,
  checkDraft,
  correctDraft,
  isFiltered,
  subcategoryFilterOptions,
  withCategory,
  type FilterDraft,
} from './filter-model';
import {
  ALL_CATEGORIES,
  ALL_SUBCATEGORIES,
  FIELD_DATE_INCOMPLETE,
  FIELD_DATE_ORDER,
  FIELD_PAYEE_FILTER_TOO_LONG,
} from './messages';

// R-W55 (#477): the draft, the checks before a request and the shape of the applied filters.

const ACCOUNT = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
const BILLS = 'b1000000-0000-4000-8000-000000000001';
const TRAVEL = 'b1000000-0000-4000-8000-000000000002';
const WATER = 'b2000000-0000-4000-8000-000000000002';
const GONE = 'b9000000-0000-4000-8000-000000000009';
const complete = { from: false, to: false };

const list: CategoryList = {
  categories: [
    {
      id: BILLS,
      name: 'Bills',
      transactionCount: 0,
      favourite: false,
      subcategoryUsage: { used: 1, limit: null },
      subcategories: [{ id: WATER, categoryId: BILLS, name: 'Water', transactionCount: 0, favourite: false }],
    },
    {
      id: TRAVEL,
      name: 'Travel',
      transactionCount: 0,
      favourite: true,
      subcategoryUsage: { used: 0, limit: null },
      subcategories: [],
    },
  ],
  usage: { used: 2, limit: null },
  starterSet: null,
};
const ready: CategoryListState = { kind: 'ready', list };
const accounts = [{ id: ACCOUNT }] as unknown as readonly Account[];

function draft(overrides: Partial<FilterDraft>): FilterDraft {
  return { ...EMPTY_DRAFT, ...overrides };
}

describe('checkDraft', () => {
  it('gives no filter for an empty draft and for a blank payee', () => {
    expect(checkDraft(EMPTY_DRAFT, complete)).toEqual({ kind: 'valid', filters: NO_FILTERS });
    expect(checkDraft(draft({ payee: '   ' }), complete)).toEqual({ kind: 'valid', filters: NO_FILTERS });
    expect(isFiltered(NO_FILTERS)).toBe(false);
  });

  it('trims the payee and keeps every other value as chosen', () => {
    const check = checkDraft(
      draft({ accountId: ACCOUNT, payee: '  Jumbo ', from: '2026-12-10', to: '2026-12-10' }),
      complete,
    );
    expect(check).toEqual({
      kind: 'valid',
      filters: {
        accountId: ACCOUNT,
        payee: 'Jumbo',
        category: { kind: 'any' },
        from: '2026-12-10',
        to: '2026-12-10',
      },
    });
  });

  it.each([
    [{ category: '' }, { kind: 'any' }],
    [{ category: UNCATEGORISED_VALUE }, { kind: 'uncategorised' }],
    [{ category: BILLS }, { kind: 'category', categoryId: BILLS }],
    [{ category: BILLS, subcategory: WATER }, { kind: 'subcategory', categoryId: BILLS, subcategoryId: WATER }],
  ])('builds the category filter of %o', (values, category) => {
    const check = checkDraft(draft(values), complete);
    expect(check.kind === 'valid' ? check.filters.category : null).toEqual(category);
  });

  it('refuses "To" before "From" on "To"', () => {
    expect(checkDraft(draft({ from: '2026-12-31', to: '2026-12-01' }), complete)).toEqual({
      kind: 'invalid',
      errors: { to: FIELD_DATE_ORDER },
    });
  });

  it('refuses a partly typed date and a year of more than four digits', () => {
    expect(checkDraft(EMPTY_DRAFT, { from: true, to: false })).toEqual({
      kind: 'invalid',
      errors: { from: FIELD_DATE_INCOMPLETE },
    });
    expect(checkDraft(draft({ to: '20261-01-01' }), complete)).toEqual({
      kind: 'invalid',
      errors: { to: FIELD_DATE_INCOMPLETE },
    });
  });

  it('counts the payee in characters after trimming: 80 pass, 81 do not', () => {
    const astral = '\u{1F600}';
    expect(checkDraft(draft({ payee: ` ${astral.repeat(80)} ` }), complete).kind).toBe('valid');
    expect(checkDraft(draft({ payee: astral.repeat(81) }), complete)).toEqual({
      kind: 'invalid',
      errors: { payee: FIELD_PAYEE_FILTER_TOO_LONG },
    });
  });
});

describe('the category controls', () => {
  it('offers "All categories", "Uncategorised", favourites first, then the rest', () => {
    const options = categoryFilterOptions(list);
    expect(options.map((option) => option.value)).toEqual(['', UNCATEGORISED_VALUE, TRAVEL, BILLS]);
    expect(options[0]?.label).toBe(ALL_CATEGORIES);
  });

  it.each(['', UNCATEGORISED_VALUE])('offers only "All sub-categories" for %o', (category) => {
    expect(subcategoryFilterOptions(list, category)).toEqual([{ value: '', label: ALL_SUBCATEGORIES }]);
  });

  it('offers the chosen category’s sub-categories and resets the choice with the category', () => {
    expect(subcategoryFilterOptions(list, BILLS).map((option) => option.value)).toEqual(['', WATER]);
    expect(withCategory(draft({ category: BILLS, subcategory: WATER }), TRAVEL)).toEqual(draft({ category: TRAVEL }));
  });
});

describe('correctDraft', () => {
  it('keeps every choice that is still offered', () => {
    const held = draft({ accountId: ACCOUNT, category: BILLS, subcategory: WATER, payee: 'x' });
    expect(correctDraft(held, accounts, ready)).toEqual(held);
    const uncategorised = draft({ category: UNCATEGORISED_VALUE });
    expect(correctDraft(uncategorised, accounts, ready)).toEqual(uncategorised);
  });

  it('resets what is gone', () => {
    expect(correctDraft(draft({ accountId: GONE }), accounts, ready)).toEqual(EMPTY_DRAFT);
    expect(correctDraft(draft({ category: GONE, subcategory: WATER }), accounts, ready)).toEqual(EMPTY_DRAFT);
    expect(correctDraft(draft({ category: TRAVEL, subcategory: WATER }), accounts, ready)).toEqual(
      draft({ category: TRAVEL }),
    );
    expect(correctDraft(draft({ category: BILLS }), accounts, { kind: 'unavailable' })).toEqual(EMPTY_DRAFT);
  });
});
