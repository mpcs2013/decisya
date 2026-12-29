// The category choice on the transactions page as pure functions (#461 D3): what a line shows, when
// the list must be read again, how a form's choice follows the list, and the options of the two
// controls. No React, no request and no state.

import type { CategoryList, TransactionKind } from '../api/ledger';
import { isolatedText } from '../shared/isolated-text';
import { FAVOURITE_GONE, FAVOURITE_OPTION_SUFFIX, NO_SUBCATEGORY, UNCATEGORISED } from './messages';

/** The list as the page holds it: read, or not available. */
export type CategoryListState =
  | { readonly kind: 'ready'; readonly list: CategoryList }
  | { readonly kind: 'unavailable' };

export interface CategoryChoice {
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}

export const NO_CHOICE: CategoryChoice = { categoryId: null, subcategoryId: null };

/** The two members of a transaction or of a form's values, copied by name. */
export function choiceOf(item: CategoryChoice): CategoryChoice {
  return { categoryId: item.categoryId, subcategoryId: item.subcategoryId };
}

export type LineChoice =
  /** A balance adjustment carries no category: nothing is shown. */
  | { readonly kind: 'none' }
  | { readonly kind: 'uncategorised' }
  | { readonly kind: 'unavailable' }
  | { readonly kind: 'chosen'; readonly category: string; readonly subcategory: string | null };

function findCategory(list: CategoryList, id: string | null) {
  return list.categories.find((category) => category.id === id);
}

/** The sub-category with the category the list holds it under, which follows a move. */
function findSubcategory(list: CategoryList, id: string | null) {
  for (const category of list.categories) {
    const subcategory = category.subcategories.find((candidate) => candidate.id === id);
    if (subcategory !== undefined) {
      return { category, subcategory };
    }
  }
  return undefined;
}

export function lineChoice(
  line: CategoryChoice & { readonly kind: TransactionKind },
  categories: CategoryListState,
): LineChoice {
  if (line.kind === 'balanceAdjustment') {
    return { kind: 'none' };
  }
  if (line.categoryId === null && line.subcategoryId === null) {
    return { kind: 'uncategorised' };
  }
  if (categories.kind === 'unavailable') {
    return { kind: 'unavailable' };
  }
  const found = findSubcategory(categories.list, line.subcategoryId);
  if (found !== undefined) {
    return { kind: 'chosen', category: found.category.name, subcategory: found.subcategory.name };
  }
  const category = findCategory(categories.list, line.categoryId);
  return category === undefined
    ? { kind: 'uncategorised' }
    : { kind: 'chosen', category: category.name, subcategory: null };
}

/** True when any item holds an id that the list does not hold. */
export function hasMissing(items: ReadonlyArray<CategoryChoice>, list: CategoryList): boolean {
  return items.some(
    (item) =>
      (item.categoryId !== null && findCategory(list, item.categoryId) === undefined) ||
      (item.subcategoryId !== null && findSubcategory(list, item.subcategoryId) === undefined),
  );
}

/** The choice as far as the list holds it: never an id the controls cannot show. */
export function correctChoice(list: CategoryList, choice: CategoryChoice): CategoryChoice {
  const found = findSubcategory(list, choice.subcategoryId);
  if (found !== undefined) {
    return { categoryId: found.category.id, subcategoryId: found.subcategory.id };
  }
  const category = findCategory(list, choice.categoryId);
  return { categoryId: category?.id ?? null, subcategoryId: null };
}

/**
 * What a form holds whenever its list changes: the choice corrected against a list that was read,
 * or, with no list, the stored choice (the edit) or none (the add).
 */
export function heldChoice(
  categories: CategoryListState,
  choice: CategoryChoice,
  stored: CategoryChoice,
): CategoryChoice {
  return categories.kind === 'ready' ? correctChoice(categories.list, choice) : choiceOf(stored);
}

/**
 * The form errors without the "no longer exists" text of a star toggle (#463): a new activation makes
 * it untrue. Any other error of the category control stays.
 */
export function withoutFavouriteGone<T extends { readonly category?: string }>(errors: T): T {
  if (errors.category !== FAVOURITE_GONE) {
    return errors;
  }
  const next = { ...errors };
  delete (next as { category?: string }).category;
  return next;
}

/** An option is plain text: the name goes through isolatedText. The value is the id, or empty. */
export interface CategoryOption {
  readonly value: string;
  readonly label: string;
}

/** The caller's favourites first (#463): a stable partition, so each group keeps the server's order. */
function favouritesFirst<T extends { readonly favourite: boolean }>(entries: readonly T[]): T[] {
  return [...entries.filter((entry) => entry.favourite), ...entries.filter((entry) => !entry.favourite)];
}

function suffixOf(entry: { readonly favourite: boolean }): string {
  return entry.favourite ? FAVOURITE_OPTION_SUFFIX : '';
}

export function categoryOptions(list: CategoryList): CategoryOption[] {
  return [
    { value: '', label: UNCATEGORISED },
    ...favouritesFirst(list.categories).map((category) => ({
      value: category.id,
      label: isolatedText(category.name) + suffixOf(category),
    })),
  ];
}

export function subcategoryOptions(list: CategoryList, categoryId: string | null): CategoryOption[] {
  const subcategories = findCategory(list, categoryId)?.subcategories ?? [];
  return [
    { value: '', label: NO_SUBCATEGORY },
    ...favouritesFirst(subcategories).map((subcategory) => ({
      value: subcategory.id,
      label: isolatedText(subcategory.name) + suffixOf(subcategory),
    })),
  ];
}
