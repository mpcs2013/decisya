import { useEffect, useRef, useState, type ReactElement, type RefObject } from 'react';
import { Link } from 'react-router';
import { setFavourite, type FavouriteLevel, type LedgerDeps, type LedgerFailure } from '../api/ledger';
import { CATEGORIES_PATH } from '../routes';
import { FavouriteToggle } from '../shared/FavouriteToggle';
import { FAVOURITE_IN, FAVOURITE_LABEL } from '../shared/messages';
import {
  categoryOptions,
  subcategoryOptions,
  type CategoryChoice,
  type CategoryListState,
} from './category-model';
import { CATEGORIES_UNAVAILABLE, CREATE_CATEGORY_LINK, LABEL_CATEGORY, LABEL_SUBCATEGORY } from './messages';

/** What a form gives the star toggles (#463). A toggle never saves, changes or closes the form. */
export interface FavouriteHooks {
  readonly deps: LedgerDeps;
  /** The page's one way to read the list again. */
  readonly refreshCategories: () => Promise<CategoryListState>;
  /** The marked entry no longer exists; `next` is the list as read again. */
  readonly onFavouriteGone: (next: CategoryListState) => void;
  /** Null when an activation starts: what an earlier one said is no longer true. */
  readonly onFavouriteFailure: (failure: LedgerFailure | null) => void;
}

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
  readonly favourites: FavouriteHooks;
}

/** "Category" and "Sub-category" of an ordinary transaction. With no list there is no control. */
export function CategoryFields(props: CategoryFieldsProps): ReactElement {
  const { idPrefix, categories, choice, error, refs, onChange } = props;
  const { deps, refreshCategories, onFavouriteGone, onFavouriteFailure } = props.favourites;
  const categoryId = `${idPrefix}-category`;
  const subcategoryId = `${idPrefix}-subcategory`;
  const errorId = `${idPrefix}-category-error`;
  const [busy, setBusy] = useState<ReadonlySet<string>>(new Set<string>());
  const inFlight = useRef(new Set<string>());
  /** A toggle's re-read took the controls away: focus goes to the paragraph that replaces them. */
  const [controlsLost, setControlsLost] = useState(false);
  const unavailableRef = useRef<HTMLParagraphElement>(null);

  useEffect(() => {
    if (controlsLost && categories.kind === 'unavailable') {
      unavailableRef.current?.focus();
      setControlsLost(false);
    }
  }, [controlsLost, categories.kind]);

  /** One activation: one write and at most one read of the list. The pressed state is the list's. */
  async function toggle(level: FavouriteLevel, id: string, marked: boolean): Promise<void> {
    if (inFlight.current.has(id)) {
      return;
    }
    inFlight.current.add(id);
    setBusy(new Set(inFlight.current));
    setControlsLost(false);
    onFavouriteFailure(null);
    try {
      const result = await setFavourite(level, id, marked, deps);
      if (result.kind === 'saved' || result.kind === 'not-found' || result.kind === 'failed') {
        const next = await refreshCategories();
        if (next.kind === 'unavailable') {
          setControlsLost(true);
        }
        if (result.kind === 'not-found') {
          onFavouriteGone(next);
        } else if (result.kind === 'failed') {
          onFavouriteFailure(result);
        }
      } else {
        onFavouriteFailure(result);
      }
    } finally {
      inFlight.current.delete(id);
      setBusy(new Set(inFlight.current));
    }
  }

  if (categories.kind === 'unavailable') {
    return (
      <p ref={unavailableRef} tabIndex={-1}>
        {CATEGORIES_UNAVAILABLE}
      </p>
    );
  }

  const category = categories.list.categories.find((candidate) => candidate.id === choice.categoryId);
  const subcategory = category?.subcategories.find((candidate) => candidate.id === choice.subcategoryId);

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
        {category !== undefined ? (
          <FavouriteToggle
            pressed={category.favourite}
            busy={busy.has(category.id)}
            onToggle={() => {
              void toggle('category', category.id, !category.favourite);
            }}
          >
            {FAVOURITE_LABEL} <bdi>{category.name}</bdi>
          </FavouriteToggle>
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
        {category !== undefined && subcategory !== undefined ? (
          <FavouriteToggle
            pressed={subcategory.favourite}
            busy={busy.has(subcategory.id)}
            onToggle={() => {
              void toggle('subcategory', subcategory.id, !subcategory.favourite);
            }}
          >
            {FAVOURITE_LABEL} <bdi>{subcategory.name}</bdi>
            {FAVOURITE_IN}
            <bdi>{category.name}</bdi>
          </FavouriteToggle>
        ) : null}
      </div>
    </>
  );
}
