// Every fixed text of the categories page (#461 G1, D5). English, the interface language. The only
// server values ever shown are entry names (as React text, in bdi), the counts of the list and the
// number of a refusal. A text never holds a status, a code, a title, a detail or a trace id.

export const HEADING_LIST = 'Your categories';
export const HEADING_CREATE = 'Add a category';
export const LOADING = 'Loading your categories.';
export const EMPTY_LIST = 'There is no category yet.';

export const LABEL_CATEGORY_NAME = 'Category name';
export const LABEL_SUBCATEGORY_NAME = 'Sub-category name';
export const LABEL_NEW_NAME = 'New name for ';
export const LABEL_MOVE_BEFORE = 'Move ';
export const LABEL_MOVE_AFTER = ' to';

export const SUBMIT_CREATE_CATEGORY = 'Add category';
export const ADD_SUBCATEGORY_ACTION = 'Add sub-category';
export const SUBMIT_ADD_SUBCATEGORY = 'Save sub-category';
export const RENAME_ACTION = 'Rename';
export const SUBMIT_RENAME = 'Save name';
export const MOVE_ACTION = 'Move';
export const SUBMIT_MOVE = 'Move sub-category';
export const DELETE_ACTION = 'Delete';
export const CANCEL_ACTION = 'Cancel';
export const CONFIRM_DELETE = 'Yes, delete';
export const CANCEL_DELETE = 'No, keep it';
export const HIDDEN_TO = ' to ';
export const HIDDEN_IN = ', in ';

export const NAME_INVALID = 'This name is not allowed. Use 1 to 80 characters with visible text.';
export const NAME_IN_USE = 'That name is already used at this place.';
export const UNCHANGED = 'Nothing changed.';
export const ENTRY_GONE = 'That category or sub-category no longer exists.';
export const NO_MOVE_TARGET = 'There is no other category to move it to.';

export const LOAD_FAILED = 'The categories could not be loaded. Reload the page to try again.';
export const LOAD_FORBIDDEN = 'Categories are not available to you.';
export const WRITE_FAILED = 'Something went wrong. Try again.';
export const WRITE_FORBIDDEN = 'This change could not be made. Reload the page and try again.';

export const NO_TRANSACTION_DELETED = 'No transaction is deleted. This cannot be undone.';
export const STAY_IN_BEFORE = 'Its transactions stay in ';

export const ADDED_CATEGORY = 'Category added: ';
export const ADDED_SUBCATEGORY = 'Sub-category added: ';
export const RENAMED = 'Renamed to ';
export const MOVED = 'Sub-category moved: ';
export const DELETED = 'Deleted: ';
export const SENTENCE_END = '.';

// The starter set (#462 G1). The names themselves are server data and are never written here.
export const STARTER_HEADING = 'Starter categories';
export const STARTER_INTRO = 'Add 4 categories with 3 sub-categories each. You can rename or delete them later.';
export const STARTER_ONCE = 'This is offered once. If you choose No, or add a category yourself, it is not offered again.';
export const STARTER_LANGUAGE_LEGEND = 'Language of the names';
export const STARTER_ACCEPT = 'Add these categories';
export const STARTER_DECLINE = 'No, thanks';
export const STARTER_ADDED = 'Starter categories added.';
export const STARTER_DECLINED = 'Starter categories declined.';
export const STARTER_UNAVAILABLE = 'The starter categories are no longer on offer, so nothing was changed.';

/** The number is the server's own; without a usable one the sentence names none. */
export function categoryLimitText(limit: number | null): string {
  return limit === null
    ? 'Your plan allows no more categories.'
    : `Your plan allows at most ${String(limit)} categories.`;
}

export function subcategoryLimitText(limit: number | null): string {
  return limit === null
    ? 'Your plan allows no more sub-categories in this category.'
    : `Your plan allows at most ${String(limit)} sub-categories in a category.`;
}

export function transactionsUseText(count: number): string {
  if (count === 0) {
    return 'No transaction uses it.';
  }
  return count === 1 ? '1 transaction uses it.' : `${String(count)} transactions use it.`;
}
