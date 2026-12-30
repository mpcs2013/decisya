import { useCallback, useEffect, useMemo, useRef, useState, type ReactElement } from 'react';
import { apiFetch } from '../api/bff';
import {
  createCategory,
  createSubcategory,
  listCategories,
  moveSubcategory,
  renameCategory,
  renameSubcategory,
  setFavourite,
  type CategoryList as CategoryListModel,
  type CategoryListResult,
  type DeleteEntryResult,
  type FavouriteLevel,
  type LedgerDeps,
} from '../api/ledger';
import { fetchOwnRole, type OwnRole } from '../api/tenancy';
import { PageHeading } from '../PageHeading';
import { ProblemAlert } from '../shared/ProblemAlert';
import {
  ENTRY_GONE_VIEW,
  STARTER_UNAVAILABLE_VIEW,
  isFieldRefusal,
  listFailureView,
  writeFailureView,
  type AlertView,
} from './alert-view';
import { CategoryList, type Editing } from './CategoryList';
import { CategoryNameForm } from './CategoryNameForm';
import { deleteSummary, usageText, type DeleteEntry, type EntryOutcome } from './category-model';
import { DeleteCategoryDialog, type DeleteTarget } from './DeleteCategoryDialog';
import {
  ADDED_CATEGORY,
  ADDED_SUBCATEGORY,
  DELETED,
  EMPTY_LIST,
  HEADING_CREATE,
  HEADING_LIST,
  HIDDEN_TO,
  LABEL_CATEGORY_NAME,
  LOADING,
  MOVED,
  RENAMED,
  SENTENCE_END,
  STARTER_ADDED,
  STARTER_DECLINED,
  SUBMIT_CREATE_CATEGORY,
} from './messages';
import { StarterSetOffer, type StarterSetAnswer } from './StarterSetOffer';

type View =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ok'; readonly list: CategoryListModel }
  | { readonly kind: 'failed'; readonly alert: AlertView };

/** What the one polite status region says after a write that succeeded: a fixed text or an entry. */
type Status =
  | { readonly text: string }
  | {
      readonly before: string;
      readonly name: string;
      /** The category a sub-category was moved to. */
      readonly target: string | null;
    };

/** The part of the list that takes focus when an entry is gone. */
const LIST_HEADING = 'list-heading';

export interface CategoriesPageProps {
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
}

/**
 * The route element. All state is in this component and gone when it is: no store, no context, no
 * storage, no portal. The whole list is read again after every write but a field refusal; nothing is
 * merged from a write's answer. The dialog and the status region live inside this subtree, so the
 * page-cache handler that unmounts the page clears them too.
 */
export function CategoriesPage(props: CategoriesPageProps): ReactElement {
  const { heading, onForbidden } = props;
  const [view, setView] = useState<View>({ kind: 'loading' });
  const [role, setRole] = useState<'unknown' | OwnRole>('unknown');
  const [editing, setEditing] = useState<Editing | null>(null);
  const [deleting, setDeleting] = useState<DeleteTarget | null>(null);
  const [status, setStatus] = useState<Status | null>(null);
  const [pageAlert, setPageAlert] = useState<AlertView | null>(null);
  const [focusKey, setFocusKey] = useState<string | null>(null);
  const [favouriteBusy, setFavouriteBusy] = useState<ReadonlySet<string>>(new Set<string>());
  const favouritesInFlight = useRef(new Set<string>());
  const listHeadingRef = useRef<HTMLHeadingElement>(null);
  const elements = useRef(new Map<string, HTMLElement>());
  const alive = useRef(false);
  const loadSequence = useRef(0);
  const roleReread = useRef<Promise<OwnRole> | null>(null);
  const forbiddenRef = useRef(onForbidden);

  useEffect(() => {
    forbiddenRef.current = onForbidden;
  }, [onForbidden]);

  const deps = useMemo<LedgerDeps>(
    () => ({
      fetch: apiFetch,
      onForbidden: () => {
        forbiddenRef.current();
      },
    }),
    [],
  );

  /** Null when a later read, or the end of the page, made this one moot. */
  const reload = useCallback(async (): Promise<CategoryListResult | null> => {
    loadSequence.current += 1;
    const sequence = loadSequence.current;
    const result = await listCategories(deps);
    if (!alive.current || sequence !== loadSequence.current) {
      return null;
    }
    setView(
      result.kind === 'ok'
        ? { kind: 'ok', list: result.list }
        : { kind: 'failed', alert: listFailureView(result) },
    );
    return result;
  }, [deps]);

  useEffect(() => {
    alive.current = true;
    void reload();
    void fetchOwnRole().then((own) => {
      if (alive.current) {
        setRole(own);
      }
    });
    return () => {
      alive.current = false;
      loadSequence.current += 1;
    };
  }, [reload]);

  // A requested part that is gone hands focus to the list heading: it never falls to the body.
  useEffect(() => {
    if (focusKey !== null) {
      (elements.current.get(focusKey) ?? listHeadingRef.current)?.focus();
      setFocusKey(null);
    }
  }, [focusKey]);

  const keep = useCallback((key: string, element: HTMLElement | null): void => {
    if (element === null) {
      elements.current.delete(key);
    } else {
      elements.current.set(key, element);
    }
  }, []);

  /** After a write 403 the role is read once more: the page may have shown controls by mistake. */
  const rereadRole = useCallback((): Promise<OwnRole> => {
    roleReread.current ??= fetchOwnRole().then((own) => {
      if (alive.current) {
        setRole(own);
      }
      return own;
    });
    return roleReread.current;
  }, []);

  /** A write starts: what the status region said before is no longer true. */
  const onSubmitStart = useCallback((): void => {
    setStatus(null);
  }, []);

  async function sendCreateCategory(name: string): Promise<EntryOutcome> {
    const result = await createCategory(name, deps);
    return result.kind === 'created'
      ? { kind: 'done', id: result.category.id, name: result.category.name }
      : result;
  }

  async function sendAddSubcategory(categoryId: string, name: string): Promise<EntryOutcome> {
    const result = await createSubcategory(categoryId, name, deps);
    return result.kind === 'created'
      ? { kind: 'done', id: result.subcategory.id, name: result.subcategory.name }
      : result;
  }

  async function sendRenameCategory(categoryId: string, name: string): Promise<EntryOutcome> {
    const result = await renameCategory(categoryId, name, deps);
    return result.kind === 'renamed'
      ? { kind: 'done', id: result.category.id, name: result.category.name }
      : result;
  }

  async function sendRenameSubcategory(subcategoryId: string, name: string): Promise<EntryOutcome> {
    const result = await renameSubcategory(subcategoryId, name, deps);
    return result.kind === 'renamed'
      ? { kind: 'done', id: result.subcategory.id, name: result.subcategory.name }
      : result;
  }

  /** The name of the category a move went to, for the status. */
  const movedTo = useRef<string | null>(null);

  async function sendMove(subcategoryId: string, targetId: string): Promise<EntryOutcome> {
    movedTo.current =
      view.kind === 'ok'
        ? (view.list.categories.find((category) => category.id === targetId)?.name ?? null)
        : null;
    const result = await moveSubcategory(subcategoryId, targetId, deps);
    return result.kind === 'moved'
      ? { kind: 'done', id: result.subcategory.id, name: result.subcategory.name }
      : result;
  }

  function statusOf(open: Editing | null, name: string): Status {
    if (open === null) {
      return { before: ADDED_CATEGORY, name, target: null };
    }
    switch (open.kind) {
      case 'add':
        return { before: ADDED_SUBCATEGORY, name, target: null };
      case 'rename':
        return { before: RENAMED, name, target: null };
      case 'move':
        return { before: MOVED, name, target: movedTo.current };
    }
  }

  /** Every outcome of a create (open is null), a rename, a move or an added sub-category. */
  async function handleOutcome(open: Editing | null, outcome: EntryOutcome): Promise<void> {
    if (isFieldRefusal(outcome)) {
      return;
    }
    if (outcome.kind === 'done' || outcome.kind === 'not-found') {
      if (open !== null) {
        setEditing(null);
      }
      setPageAlert(outcome.kind === 'not-found' ? ENTRY_GONE_VIEW : null);
      await reload();
      if (!alive.current) {
        return;
      }
      if (outcome.kind === 'done') {
        setStatus(statusOf(open, outcome.name));
        setFocusKey(`${outcome.id}:name`);
      } else {
        setFocusKey(LIST_HEADING);
      }
      return;
    }
    if (outcome.kind === 'forbidden') {
      void rereadRole();
    }
    await reload();
  }

  /**
   * Every answer to the starter set's offer reads the list once; nothing is sent again. A failure's
   * text is the page's, so it stays when the read hides the offer; focus stays on the button while
   * the offer is shown and goes to the list heading when it is not.
   */
  async function handleStarterAnswer(answer: StarterSetAnswer): Promise<void> {
    if (answer.kind === 'accepted' || answer.kind === 'declined' || answer.kind === 'unavailable') {
      setPageAlert(answer.kind === 'unavailable' ? STARTER_UNAVAILABLE_VIEW : null);
      await reload();
      if (!alive.current) {
        return;
      }
      if (answer.kind !== 'unavailable') {
        setStatus({ text: answer.kind === 'accepted' ? STARTER_ADDED : STARTER_DECLINED });
      }
      setFocusKey(LIST_HEADING);
      return;
    }
    setPageAlert(writeFailureView(answer));
    const reread = answer.kind === 'forbidden' ? rereadRole() : null;
    const read = await reload();
    const own = reread === null ? null : await reread;
    if (!alive.current) {
      return;
    }
    const offerGone = read !== null && (read.kind !== 'ok' || read.list.starterSet === null);
    if (offerGone || own === 'not-owner') {
      setFocusKey(LIST_HEADING);
    }
  }

  /**
   * A star toggle (#463). Nothing changes on screen before the list is read again: the pressed state
   * is the server's. A success says nothing in the status region; the pressed state is the answer.
   */
  async function handleFavourite(level: FavouriteLevel, id: string, marked: boolean): Promise<void> {
    if (favouritesInFlight.current.has(id)) {
      return;
    }
    favouritesInFlight.current.add(id);
    setFavouriteBusy(new Set(favouritesInFlight.current));
    setStatus(null);
    setPageAlert(null);
    try {
      const result = await setFavourite(level, id, marked, deps);
      if (!alive.current) {
        return;
      }
      if (result.kind === 'not-found') {
        setPageAlert(ENTRY_GONE_VIEW);
      } else if (result.kind !== 'saved') {
        setPageAlert(writeFailureView(result));
        if (result.kind === 'forbidden') {
          void rereadRole();
        }
      }
      await reload();
      if (!alive.current) {
        return;
      }
      // A toggle that the read took away hands focus to the list heading.
      setFocusKey(result.kind === 'not-found' ? LIST_HEADING : `${id}:favourite`);
    } finally {
      favouritesInFlight.current.delete(id);
      setFavouriteBusy(new Set(favouritesInFlight.current));
    }
  }

  async function handleDeleted(target: DeleteTarget, result: DeleteEntryResult): Promise<void> {
    if (result.kind === 'deleted' || result.kind === 'not-found') {
      setDeleting(null);
      setEditing(null);
      setPageAlert(result.kind === 'not-found' ? ENTRY_GONE_VIEW : null);
      await reload();
      if (!alive.current) {
        return;
      }
      if (result.kind === 'deleted') {
        setStatus({ before: DELETED, name: target.summary.name, target: null });
      }
      setFocusKey(LIST_HEADING);
      return;
    }
    // The dialog stays open with its own alert; the write may have happened, so read again.
    if (result.kind === 'forbidden') {
      void rereadRole();
    }
    await reload();
  }

  function startDelete(entry: DeleteEntry): void {
    setPageAlert(null);
    setDeleting({
      id: entry.level === 'category' ? entry.category.id : entry.subcategory.id,
      summary: deleteSummary(entry),
    });
  }

  return (
    <>
      <PageHeading heading={heading} focusOnMount />
      {/* One polite region, always in the DOM so that a change is announced; emptied when a write starts. */}
      <div role="status" className="status-message">
        {status === null ? null : 'text' in status ? (
          status.text
        ) : (
          <>
            {status.before}
            <bdi>{status.name}</bdi>
            {status.target !== null ? (
              <>
                {HIDDEN_TO}
                <bdi>{status.target}</bdi>
              </>
            ) : null}
            {SENTENCE_END}
          </>
        )}
      </div>
      {view.kind === 'ok' ? (
        <p className="limit-use">{usageText(view.list.usage.used, view.list.usage.limit, 'categories')}</p>
      ) : null}
      {pageAlert !== null ? <ProblemAlert text={pageAlert.text} signIn={pageAlert.signIn} /> : null}

      <h2 ref={listHeadingRef} tabIndex={-1}>
        {HEADING_LIST}
      </h2>
      {view.kind === 'loading' ? <p>{LOADING}</p> : null}
      {view.kind === 'failed' ? (
        <ProblemAlert text={view.alert.text} signIn={view.alert.signIn} />
      ) : null}
      {view.kind === 'ok' && view.list.categories.length === 0 ? <p>{EMPTY_LIST}</p> : null}
      {view.kind === 'ok' && view.list.starterSet !== null && role === 'owner' ? (
        <StarterSetOffer
          starterSet={view.list.starterSet}
          deps={deps}
          onSubmitStart={() => {
            setStatus(null);
            setPageAlert(null);
          }}
          onOutcome={handleStarterAnswer}
        />
      ) : null}
      {view.kind === 'ok' && view.list.categories.length > 0 ? (
        <CategoryList
          list={view.list}
          canManage={role === 'owner'}
          editing={editing}
          onStart={(open) => {
            setPageAlert(null);
            setEditing(open);
          }}
          onCancel={(open) => {
            setEditing(null);
            setFocusKey(`${open.id}:${open.kind}`);
          }}
          onStartDelete={startDelete}
          addSubcategory={sendAddSubcategory}
          renameCategory={sendRenameCategory}
          renameSubcategory={sendRenameSubcategory}
          moveSubcategory={sendMove}
          onSubmitStart={onSubmitStart}
          onOutcome={(open, outcome) => {
            void handleOutcome(open, outcome);
          }}
          favouriteBusy={favouriteBusy}
          onFavourite={(level, id, marked) => {
            void handleFavourite(level, id, marked);
          }}
          keep={keep}
        />
      ) : null}

      {view.kind === 'ok' ? (
        <>
          <h2>{HEADING_CREATE}</h2>
          <CategoryNameForm
            label={LABEL_CATEGORY_NAME}
            submitLabel={SUBMIT_CREATE_CATEGORY}
            initialName=""
            send={sendCreateCategory}
            onSubmitStart={onSubmitStart}
            onOutcome={(outcome) => {
              void handleOutcome(null, outcome);
            }}
          />
        </>
      ) : null}

      {deleting !== null ? (
        <DeleteCategoryDialog
          key={deleting.id}
          target={deleting}
          deps={deps}
          onSubmitStart={onSubmitStart}
          onCancel={() => {
            setDeleting(null);
            setFocusKey(`${deleting.id}:delete`);
          }}
          onOutcome={(result) => {
            void handleDeleted(deleting, result);
          }}
        />
      ) : null}
    </>
  );
}
