// The categories page as pure functions (#461 D3): where a sub-category can go, what a delete
// confirmation says, and how the use of a plan limit reads. No limit is known here: every number
// comes from the server's answer.

import type { Category, CategoryList, LedgerFailure, NameRefusal, Subcategory } from '../api/ledger';

/** What any create, rename or move comes to, for the forms: the entry written, or why not. */
export type EntryOutcome =
  | { readonly kind: 'done'; readonly id: string; readonly name: string }
  | NameRefusal
  | LedgerFailure;

/** Every other category, in the server's order. A full one stays offered: the server decides. */
export function moveTargets(list: CategoryList, subcategory: Subcategory): readonly Category[] {
  return list.categories.filter((category) => category.id !== subcategory.categoryId);
}

export type DeleteEntry =
  | { readonly level: 'category'; readonly category: Category }
  | { readonly level: 'subcategory'; readonly category: Category; readonly subcategory: Subcategory };

export type DeleteSummary =
  | {
      readonly level: 'category';
      readonly name: string;
      readonly transactionCount: number;
      /** "its 1 sub-category", or null when there is none. */
      readonly subcategoryClause: string | null;
    }
  | {
      readonly level: 'subcategory';
      readonly name: string;
      readonly parentName: string;
      readonly transactionCount: number;
    };

function subcategoryClause(count: number): string | null {
  if (count === 0) {
    return null;
  }
  return count === 1 ? 'its 1 sub-category' : `its ${String(count)} sub-categories`;
}

export function deleteSummary(entry: DeleteEntry): DeleteSummary {
  if (entry.level === 'category') {
    const { name, transactionCount, subcategories } = entry.category;
    return {
      level: 'category',
      name,
      transactionCount,
      subcategoryClause: subcategoryClause(subcategories.length),
    };
  }
  return {
    level: 'subcategory',
    name: entry.subcategory.name,
    parentName: entry.category.name,
    transactionCount: entry.subcategory.transactionCount,
  };
}

export type UsageNoun = 'categories' | 'sub-categories';

/** "2 of 5 categories used"; with no limit, the used count only. */
export function usageText(used: number, limit: number | null, noun: UsageNoun): string {
  if (limit === null) {
    return noun === 'categories' ? `Categories used: ${String(used)}` : `Sub-categories used: ${String(used)}`;
  }
  return `${String(used)} of ${String(limit)} ${noun} used`;
}
