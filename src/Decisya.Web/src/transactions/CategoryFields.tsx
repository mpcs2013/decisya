import type { ReactElement, RefObject } from 'react';
import { Link } from 'react-router';
import { CATEGORIES_PATH } from '../routes';
import {
  categoryOptions,
  subcategoryOptions,
  type CategoryChoice,
  type CategoryListState,
} from './category-model';
import { CATEGORIES_UNAVAILABLE, CREATE_CATEGORY_LINK, LABEL_CATEGORY, LABEL_SUBCATEGORY } from './messages';

export interface CategoryFieldsProps {
  readonly idPrefix: string;
  readonly categories: CategoryListState;
  readonly choice: CategoryChoice;
  /** The refusal of the server about the choice, shown on "Category". */
  readonly error: string | undefined;
  readonly refs: {
    readonly category: RefObject<HTMLSelectElement | null>;
    readonly subcategory: RefObject<HTMLSelectElement | null>;
  };
  readonly onChange: (next: CategoryChoice) => void;
}

/** "Category" and "Sub-category" of an ordinary transaction. With no list there is no control. */
export function CategoryFields(props: CategoryFieldsProps): ReactElement {
  const { idPrefix, categories, choice, error, refs, onChange } = props;
  const categoryId = `${idPrefix}-category`;
  const subcategoryId = `${idPrefix}-subcategory`;
  const errorId = `${idPrefix}-category-error`;

  if (categories.kind === 'unavailable') {
    return <p>{CATEGORIES_UNAVAILABLE}</p>;
  }

  return (
    <>
      <div className="field">
        <label htmlFor={categoryId}>{LABEL_CATEGORY}</label>
        <select
          id={categoryId}
          ref={refs.category}
          value={choice.categoryId ?? ''}
          aria-invalid={error !== undefined ? 'true' : undefined}
          aria-describedby={error !== undefined ? errorId : undefined}
          onChange={(event) => {
            // Another category: the sub-category goes back to "None".
            onChange({ categoryId: event.target.value === '' ? null : event.target.value, subcategoryId: null });
          }}
        >
          {categoryOptions(categories.list).map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
        {error !== undefined ? (
          <p className="field-error" id={errorId}>
            {error}
          </p>
        ) : null}
        {categories.list.categories.length === 0 ? (
          <p>
            <Link to={CATEGORIES_PATH}>{CREATE_CATEGORY_LINK}</Link>
          </p>
        ) : null}
      </div>

      <div className="field">
        <label htmlFor={subcategoryId}>{LABEL_SUBCATEGORY}</label>
        <select
          id={subcategoryId}
          ref={refs.subcategory}
          value={choice.subcategoryId ?? ''}
          onChange={(event) => {
            onChange({
              categoryId: choice.categoryId,
              subcategoryId: event.target.value === '' ? null : event.target.value,
            });
          }}
        >
          {subcategoryOptions(categories.list, choice.categoryId).map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      </div>
    </>
  );
}
