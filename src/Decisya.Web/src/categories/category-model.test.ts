import { describe, expect, it } from 'vitest';
import type { Category, CategoryList, Subcategory } from '../api/ledger';
import { fieldRefusalText, isFieldRefusal, listFailureView, writeFailureView } from './alert-view';
import { deleteSummary, moveTargets, usageText } from './category-model';
import { categoryLimitText, subcategoryLimitText, transactionsUseText } from './messages';

// The categories page's pure parts (#461 D3, D5; M461-02 e).

function subcategory(id: string, categoryId: string, name: string, transactionCount = 0): Subcategory {
  return { id, categoryId, name, transactionCount, favourite: false };
}

function category(id: string, name: string, subcategories: Subcategory[] = [], transactionCount = 0): Category {
  return {
    id,
    name,
    transactionCount,
    subcategories,
    subcategoryUsage: { used: subcategories.length, limit: null },
    favourite: false,
  };
}

const water = subcategory('s1', 'c2', 'Water', 4);
const bills = category('c1', 'Bills');
const travel = category('c2', 'Travel', [water], 9);
const list: CategoryList = {
  categories: [bills, travel, category('c3', 'Zoo')],
  usage: { used: 3, limit: null },
  starterSet: null,
};

describe('moveTargets', () => {
  it('offers every other category in the server order, full ones included', () => {
    expect(moveTargets(list, water).map((target) => target.name)).toEqual(['Bills', 'Zoo']);
    expect(moveTargets({ ...list, categories: [travel] }, water)).toEqual([]);
  });

  it('keeps the server order when a target is a favourite (#463, R-W52)', () => {
    const marked = { ...list, categories: [bills, travel, { ...category('c3', 'Zoo'), favourite: true }] };
    expect(moveTargets(marked, water).map((target) => target.name)).toEqual(['Bills', 'Zoo']);
  });
});

describe('deleteSummary (M461-02 e)', () => {
  it('takes the name, the parent and the count from the entry it is given', () => {
    expect(deleteSummary({ level: 'subcategory', category: travel, subcategory: water })).toEqual({
      level: 'subcategory',
      name: 'Water',
      parentName: 'Travel',
      transactionCount: 4,
    });
    expect(deleteSummary({ level: 'category', category: travel })).toEqual({
      level: 'category',
      name: 'Travel',
      transactionCount: 9,
      subcategoryClause: 'its 1 sub-category',
    });
  });

  it('names two sub-categories in the plural and none with no clause', () => {
    const two = category('c4', 'Home', [subcategory('s2', 'c4', 'a'), subcategory('s3', 'c4', 'b')]);
    expect(deleteSummary({ level: 'category', category: two })).toMatchObject({
      subcategoryClause: 'its 2 sub-categories',
    });
    expect(deleteSummary({ level: 'category', category: bills })).toMatchObject({ subcategoryClause: null });
  });
});

describe('the texts that hold a number', () => {
  it('reads the use of a limit, with no limit the used count only', () => {
    expect(usageText(2, 5, 'categories')).toBe('2 of 5 categories used');
    expect(usageText(7, 5, 'categories')).toBe('7 of 5 categories used');
    expect(usageText(0, 7, 'sub-categories')).toBe('0 of 7 sub-categories used');
    expect(usageText(2, null, 'categories')).toBe('Categories used: 2');
    expect(usageText(1, null, 'sub-categories')).toBe('Sub-categories used: 1');
  });

  it('says how many transactions use an entry', () => {
    expect(transactionsUseText(0)).toBe('No transaction uses it.');
    expect(transactionsUseText(1)).toBe('1 transaction uses it.');
    expect(transactionsUseText(12)).toBe('12 transactions use it.');
  });

  it("names the answer's number in a limit refusal, and none without one", () => {
    expect(categoryLimitText(5)).toBe('Your plan allows at most 5 categories.');
    expect(categoryLimitText(null)).not.toMatch(/\d/);
    expect(subcategoryLimitText(7)).toBe('Your plan allows at most 7 sub-categories in a category.');
    expect(subcategoryLimitText(null)).not.toMatch(/\d/);
  });
});

describe('the outcome texts', () => {
  it('puts the four field refusals next to the field and nothing else', () => {
    for (const kind of ['name-invalid', 'name-in-use', 'unchanged', 'limit-reached']) {
      expect(isFieldRefusal({ kind }), kind).toBe(true);
    }
    for (const kind of ['not-found', 'failed', 'forbidden', 'rate-limited', 'session-ended', 'done']) {
      expect(isFieldRefusal({ kind }), kind).toBe(false);
    }
    expect(fieldRefusalText({ kind: 'limit-reached', level: 'subcategory', limit: 5 })).toBe(subcategoryLimitText(5));
  });

  it('offers the sign-in link only for an ended session', () => {
    for (const view of [listFailureView, writeFailureView]) {
      expect(view({ kind: 'session-ended' }).signIn).toBe(true);
      for (const kind of ['forbidden', 'rate-limited', 'failed'] as const) {
        expect(view({ kind }).signIn).toBe(false);
      }
    }
  });
});
