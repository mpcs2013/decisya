import type { ReactElement } from 'react';
import type { Category, CategoryList as CategoryListModel, FavouriteLevel, Subcategory } from '../api/ledger';
import { FavouriteToggle } from '../shared/FavouriteToggle';
import { FAVOURITE_LABEL } from '../shared/messages';
import { CategoryNameForm } from './CategoryNameForm';
import { moveTargets, usageText, type DeleteEntry, type EntryOutcome } from './category-model';
import {
  ADD_SUBCATEGORY_ACTION,
  DELETE_ACTION,
  HIDDEN_IN,
  HIDDEN_TO,
  LABEL_NEW_NAME,
  LABEL_SUBCATEGORY_NAME,
  MOVE_ACTION,
  RENAME_ACTION,
  SUBMIT_ADD_SUBCATEGORY,
  SUBMIT_RENAME,
  transactionsUseText,
} from './messages';
import { MoveSubcategoryForm } from './MoveSubcategoryForm';

/** The inline forms: at most one is open in the whole list, bound to an entry id. */
export type EditingKind = 'add' | 'rename' | 'move';
export interface Editing {
  readonly kind: EditingKind;
  readonly level: 'category' | 'subcategory';
  readonly id: string;
}

export interface CategoryListProps {
  readonly list: CategoryListModel;
  /** True only for a known owner: rename, move and delete. The server stays the control. */
  readonly canManage: boolean;
  readonly editing: Editing | null;
  readonly onStart: (editing: Editing) => void;
  readonly onCancel: (editing: Editing) => void;
  readonly onStartDelete: (entry: DeleteEntry) => void;
  readonly addSubcategory: (categoryId: string, name: string) => Promise<EntryOutcome>;
  readonly renameCategory: (categoryId: string, name: string) => Promise<EntryOutcome>;
  readonly renameSubcategory: (subcategoryId: string, name: string) => Promise<EntryOutcome>;
  readonly moveSubcategory: (subcategoryId: string, targetId: string) => Promise<EntryOutcome>;
  readonly onSubmitStart: () => void;
  readonly onOutcome: (editing: Editing, outcome: EntryOutcome) => void;
  /** The entries whose mark is being sent or read again; their toggles ignore activation. */
  readonly favouriteBusy: ReadonlySet<string>;
  /** Every role marks for itself (#463). */
  readonly onFavourite: (level: FavouriteLevel, id: string, marked: boolean) => void;
  /** Where the page finds the element to focus, by entry id and part. */
  readonly keep: (key: string, element: HTMLElement | null) => void;
}

function isOpen(editing: Editing | null, kind: EditingKind, id: string): boolean {
  return editing !== null && editing.kind === kind && editing.id === id;
}

function SubcategoryItem(props: CategoryListProps & { category: Category; subcategory: Subcategory }): ReactElement {
  const { list, category, subcategory, canManage, editing, onStart, onCancel, onStartDelete } = props;
  const { renameSubcategory, moveSubcategory, onSubmitStart, onOutcome, keep } = props;
  const { favouriteBusy, onFavourite } = props;
  const id = subcategory.id;
  const rename: Editing = { kind: 'rename', level: 'subcategory', id };
  const move: Editing = { kind: 'move', level: 'subcategory', id };
  const hidden = (
    <span className="visually-hidden">
      {' '}
      <bdi>{subcategory.name}</bdi>
      {HIDDEN_IN}
      <bdi>{category.name}</bdi>
    </span>
  );

  return (
    <li className="subcategory">
      <div className="entry-title">
        <p
          className="entry-name"
          tabIndex={-1}
          ref={(element) => {
            keep(`${id}:name`, element);
          }}
        >
          <bdi>{subcategory.name}</bdi>
        </p>
        <FavouriteToggle
          pressed={subcategory.favourite}
          busy={favouriteBusy.has(id)}
          buttonRef={(element) => {
            keep(`${id}:favourite`, element);
          }}
          onToggle={() => {
            onFavourite('subcategory', id, !subcategory.favourite);
          }}
        >
          {FAVOURITE_LABEL} <bdi>{subcategory.name}</bdi>
          {HIDDEN_IN}
          <bdi>{category.name}</bdi>
        </FavouriteToggle>
      </div>
      <p>{transactionsUseText(subcategory.transactionCount)}</p>
      {canManage ? (
        <div className="actions">
          <button
            type="button"
            className="secondary"
            ref={(element) => {
              keep(`${id}:rename`, element);
            }}
            onClick={() => {
              onStart(rename);
            }}
          >
            {RENAME_ACTION}
            {hidden}
          </button>
          <button
            type="button"
            className="secondary"
            ref={(element) => {
              keep(`${id}:move`, element);
            }}
            onClick={() => {
              onStart(move);
            }}
          >
            {MOVE_ACTION}
            {hidden}
          </button>
          <button
            type="button"
            className="secondary"
            ref={(element) => {
              keep(`${id}:delete`, element);
            }}
            onClick={() => {
              onStartDelete({ level: 'subcategory', category, subcategory });
            }}
          >
            {DELETE_ACTION}
            {hidden}
          </button>
        </div>
      ) : null}
      {/* An open form stays after a refused write, with its alert, even when the role changed. */}
      {isOpen(editing, 'rename', id) ? (
        <CategoryNameForm
          key="rename"
          label={
            <>
              {LABEL_NEW_NAME}
              <bdi>{subcategory.name}</bdi>
            </>
          }
          submitLabel={SUBMIT_RENAME}
          initialName={subcategory.name}
          send={(name) => renameSubcategory(id, name)}
          onSubmitStart={onSubmitStart}
          onOutcome={(outcome) => {
            onOutcome(rename, outcome);
          }}
          onCancel={() => {
            onCancel(rename);
          }}
        />
      ) : null}
      {isOpen(editing, 'move', id) ? (
        <MoveSubcategoryForm
          subcategory={subcategory}
          targets={moveTargets(list, subcategory)}
          send={(targetId) => moveSubcategory(id, targetId)}
          onSubmitStart={onSubmitStart}
          onOutcome={(outcome) => {
            onOutcome(move, outcome);
          }}
          onCancel={() => {
            onCancel(move);
          }}
        />
      ) : null}
    </li>
  );
}

function CategoryItem(props: CategoryListProps & { category: Category }): ReactElement {
  const { category, canManage, editing, onStart, onCancel, onStartDelete } = props;
  const { addSubcategory, renameCategory, onSubmitStart, onOutcome, keep } = props;
  const { favouriteBusy, onFavourite } = props;
  const id = category.id;
  const add: Editing = { kind: 'add', level: 'category', id };
  const rename: Editing = { kind: 'rename', level: 'category', id };
  const hidden = (
    <span className="visually-hidden">
      {' '}
      <bdi>{category.name}</bdi>
    </span>
  );

  return (
    <li className="category">
      <div className="entry-title">
        <h3
          tabIndex={-1}
          ref={(element) => {
            keep(`${id}:name`, element);
          }}
        >
          <bdi>{category.name}</bdi>
        </h3>
        <FavouriteToggle
          pressed={category.favourite}
          busy={favouriteBusy.has(id)}
          buttonRef={(element) => {
            keep(`${id}:favourite`, element);
          }}
          onToggle={() => {
            onFavourite('category', id, !category.favourite);
          }}
        >
          {FAVOURITE_LABEL} <bdi>{category.name}</bdi>
        </FavouriteToggle>
      </div>
      <p>{transactionsUseText(category.transactionCount)}</p>
      <p>{usageText(category.subcategoryUsage.used, category.subcategoryUsage.limit, 'sub-categories')}</p>
      <div className="actions">
        <button
          type="button"
          ref={(element) => {
            keep(`${id}:add`, element);
          }}
          onClick={() => {
            onStart(add);
          }}
        >
          {ADD_SUBCATEGORY_ACTION}
          <span className="visually-hidden">
            {HIDDEN_TO}
            <bdi>{category.name}</bdi>
          </span>
        </button>
        {canManage ? (
          <>
            <button
              type="button"
              className="secondary"
              ref={(element) => {
                keep(`${id}:rename`, element);
              }}
              onClick={() => {
                onStart(rename);
              }}
            >
              {RENAME_ACTION}
              {hidden}
            </button>
            <button
              type="button"
              className="secondary"
              ref={(element) => {
                keep(`${id}:delete`, element);
              }}
              onClick={() => {
                onStartDelete({ level: 'category', category });
              }}
            >
              {DELETE_ACTION}
              {hidden}
            </button>
          </>
        ) : null}
      </div>
      {isOpen(editing, 'add', id) ? (
        <CategoryNameForm
          key="add"
          label={LABEL_SUBCATEGORY_NAME}
          submitLabel={SUBMIT_ADD_SUBCATEGORY}
          initialName=""
          send={(name) => addSubcategory(id, name)}
          onSubmitStart={onSubmitStart}
          onOutcome={(outcome) => {
            onOutcome(add, outcome);
          }}
          onCancel={() => {
            onCancel(add);
          }}
        />
      ) : null}
      {isOpen(editing, 'rename', id) ? (
        <CategoryNameForm
          key="rename"
          label={
            <>
              {LABEL_NEW_NAME}
              <bdi>{category.name}</bdi>
            </>
          }
          submitLabel={SUBMIT_RENAME}
          initialName={category.name}
          send={(name) => renameCategory(id, name)}
          onSubmitStart={onSubmitStart}
          onOutcome={(outcome) => {
            onOutcome(rename, outcome);
          }}
          onCancel={() => {
            onCancel(rename);
          }}
        />
      ) : null}
      {category.subcategories.length > 0 ? (
        <ul className="subcategory-list">
          {category.subcategories.map((subcategory) => (
            <SubcategoryItem key={subcategory.id} {...props} category={category} subcategory={subcategory} />
          ))}
        </ul>
      ) : null}
    </li>
  );
}

/** Both levels, in the server's order. Names are text in bdi, never an attribute. */
export function CategoryList(props: CategoryListProps): ReactElement {
  return (
    <ul className="category-list">
      {props.list.categories.map((category) => (
        <CategoryItem key={category.id} {...props} category={category} />
      ))}
    </ul>
  );
}
