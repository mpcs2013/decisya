// The filters of the space's list as pure functions (#477 G2 Q9): what the controls hold (the draft),
// what is checked before a request, and what the request is built from. No React, no request, no state.

import type { Account, CategoryList, TransactionFilters } from '../api/ledger';
import {
  categoryOptions,
  subcategoryOptions,
  type CategoryListState,
  type CategoryOption,
} from '../transactions/category-model';
import {
  ALL_CATEGORIES,
  ALL_SUBCATEGORIES,
  FIELD_DATE_INCOMPLETE,
  FIELD_DATE_ORDER,
  FIELD_PAYEE_FILTER_TOO_LONG,
} from './messages';

/** The value of the category control for "no category". An id never takes this form. */
export const UNCATEGORISED_VALUE = 'uncategorised';
const MAX_PAYEE_FILTER_LENGTH = 80;
const CALENDAR_DATE = /^[0-9]{4}-[0-9]{2}-[0-9]{2}$/;

/** What the controls hold. The empty string is "all" or "not set" everywhere. */
export interface FilterDraft {
  readonly accountId: string;
  readonly payee: string;
  readonly category: string;
  readonly subcategory: string;
  readonly from: string;
  readonly to: string;
}

export const EMPTY_DRAFT: FilterDraft = {
  accountId: '',
  payee: '',
  category: '',
  subcategory: '',
  from: '',
  to: '',
};

export const NO_FILTERS: TransactionFilters = {
  accountId: null,
  payee: null,
  category: { kind: 'any' },
  from: null,
  to: null,
};

/** The fields that can be refused, in the order of the page. */
export interface FilterErrors {
  readonly payee?: string;
  readonly from?: string;
  readonly to?: string;
}

/** A date control holds a partly typed date: its value is empty, so the control must say so. */
export interface IncompleteDates {
  readonly from: boolean;
  readonly to: boolean;
}

export type DraftCheck =
  | { readonly kind: 'valid'; readonly filters: TransactionFilters }
  | { readonly kind: 'invalid'; readonly errors: FilterErrors };

function categoryFilterOf(draft: FilterDraft): TransactionFilters['category'] {
  if (draft.category === '') {
    return { kind: 'any' };
  }
  if (draft.category === UNCATEGORISED_VALUE) {
    return { kind: 'uncategorised' };
  }
  return draft.subcategory === ''
    ? { kind: 'category', categoryId: draft.category }
    : { kind: 'subcategory', categoryId: draft.category, subcategoryId: draft.subcategory };
}

function dateError(value: string, incomplete: boolean): string | undefined {
  return incomplete || (value !== '' && !CALENDAR_DATE.test(value)) ? FIELD_DATE_INCOMPLETE : undefined;
}

export function checkDraft(draft: FilterDraft, incomplete: IncompleteDates): DraftCheck {
  const payee = draft.payee.trim();
  const from = dateError(draft.from, incomplete.from);
  let to = dateError(draft.to, incomplete.to);
  // Both are yyyy-MM-dd, so the text order is the calendar order.
  if (from === undefined && to === undefined && draft.from !== '' && draft.to !== '' && draft.to < draft.from) {
    to = FIELD_DATE_ORDER;
  }
  // Counted in characters (scalar values), not in UTF-16 units.
  const tooLong = [...payee].length > MAX_PAYEE_FILTER_LENGTH;
  if (tooLong || from !== undefined || to !== undefined) {
    return {
      kind: 'invalid',
      errors: {
        ...(tooLong ? { payee: FIELD_PAYEE_FILTER_TOO_LONG } : {}),
        ...(from === undefined ? {} : { from }),
        ...(to === undefined ? {} : { to }),
      },
    };
  }
  return {
    kind: 'valid',
    filters: {
      accountId: draft.accountId === '' ? null : draft.accountId,
      payee: payee === '' ? null : payee,
      category: categoryFilterOf(draft),
      from: draft.from === '' ? null : draft.from,
      to: draft.to === '' ? null : draft.to,
    },
  };
}

export function isFiltered(filters: TransactionFilters): boolean {
  return (
    filters.accountId !== null ||
    filters.payee !== null ||
    filters.category.kind !== 'any' ||
    filters.from !== null ||
    filters.to !== null
  );
}

/** A new category resets the sub-category choice. */
export function withCategory(draft: FilterDraft, category: string): FilterDraft {
  return { ...draft, category, subcategory: '' };
}

/** The choices that are still offered; anything else goes back to "all". */
export function correctDraft(
  draft: FilterDraft,
  accounts: readonly Account[],
  categories: CategoryListState,
): FilterDraft {
  const accountId = accounts.some((account) => account.id === draft.accountId) ? draft.accountId : '';
  const list = categories.kind === 'ready' ? categories.list : null;
  if (draft.category === UNCATEGORISED_VALUE && list !== null) {
    return { ...draft, accountId, subcategory: '' };
  }
  const found = list?.categories.find((category) => category.id === draft.category);
  if (found === undefined) {
    return { ...draft, accountId, category: '', subcategory: '' };
  }
  const subcategory = found.subcategories.some((entry) => entry.id === draft.subcategory) ? draft.subcategory : '';
  return { ...draft, accountId, subcategory };
}

/** "All categories", then the forms' own order and names: "Uncategorised", favourites, the rest. */
export function categoryFilterOptions(list: CategoryList): CategoryOption[] {
  return [
    { value: '', label: ALL_CATEGORIES },
    // The forms' first option has the empty value and means "no category".
    ...categoryOptions(list).map((option) =>
      option.value === '' ? { value: UNCATEGORISED_VALUE, label: option.label } : option,
    ),
  ];
}

/** "All sub-categories", then the chosen category's own; nothing else for "all" and "Uncategorised". */
export function subcategoryFilterOptions(list: CategoryList, category: string): CategoryOption[] {
  const chosen = category === '' || category === UNCATEGORISED_VALUE ? null : category;
  return [
    { value: '', label: ALL_SUBCATEGORIES },
    ...subcategoryOptions(list, chosen).filter((option) => option.value !== ''),
  ];
}
