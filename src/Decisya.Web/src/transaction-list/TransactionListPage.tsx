import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactElement } from 'react';
import { Link } from 'react-router';
import { apiFetch } from '../api/bff';
import {
  DEFAULT_TRANSACTION_PAGE_SIZE,
  listAccounts,
  listCategories,
  searchTransactions,
  type Account,
  type LedgerDeps,
  type LedgerFailure,
  type TransactionFilters,
  type TransactionPageSize,
  type TransactionSearchItem,
} from '../api/ledger';
import { PageHeading } from '../PageHeading';
import { ProblemAlert } from '../shared/ProblemAlert';
import { loadFailureView, type AlertView } from '../transactions/alert-view';
import { hasMissing, type CategoryListState } from '../transactions/category-model';
import { END_OF_LIST, LOADING, SHOW_MORE } from '../transactions/messages';
import {
  EMPTY_DRAFT,
  NO_FILTERS,
  checkDraft,
  correctDraft,
  isFiltered,
  type FilterDraft,
  type FilterErrors,
  type IncompleteDates,
} from './filter-model';
import { appendPage, moreAnnouncement, resultAnnouncement, viewOf, type ListView } from './list-model';
import {
  ACCOUNTS_LINK,
  FIELD_DATE_ORDER,
  FIELD_PAYEE_FILTER_INVALID,
  FILTER_GONE,
  HEADING_RESULTS,
  MORE_FAILED,
  NO_MATCH,
  NO_TRANSACTIONS,
  countText,
} from './messages';
import { TransactionFilterForm } from './TransactionFilterForm';
import { TransactionTable } from './TransactionTable';

/** A shown result keeps the filters it was read with: "Show more" uses those, never the controls. */
type Result =
  | { readonly kind: 'loading' }
  | { readonly kind: 'failed'; readonly failure: LedgerFailure }
  | { readonly kind: 'ready'; readonly view: ListView; readonly filters: TransactionFilters };

type Ready = Extract<Result, { kind: 'ready' }>;

const FAILURE_ORDER: readonly LedgerFailure['kind'][] = ['session-ended', 'forbidden', 'rate-limited', 'failed'];

export interface TransactionListPageProps {
  /** The h1 text of the route. */
  readonly heading: string;
  /** A 403 on a ledger call: the shell re-fetches the capability manifest once (ADR-0008). */
  readonly onForbidden: () => void;
}

/**
 * The space's transactions across its accounts, read only (#477). Every value, the filters included,
 * is state of this component and gone when it is: nothing reaches the address, the history entry, the
 * title or a store.
 */
export function TransactionListPage(props: TransactionListPageProps): ReactElement {
  const { heading, onForbidden } = props;
  const [accounts, setAccounts] = useState<readonly Account[] | null>(null);
  const [categories, setCategories] = useState<CategoryListState>({ kind: 'unavailable' });
  const [result, setResult] = useState<Result>({ kind: 'loading' });
  const [draft, setDraft] = useState<FilterDraft>(EMPTY_DRAFT);
  const [errors, setErrors] = useState<FilterErrors>({});
  const [pageSize, setPageSize] = useState<TransactionPageSize>(DEFAULT_TRANSACTION_PAGE_SIZE);
  const [announcement, setAnnouncement] = useState('');
  const [alert, setAlert] = useState<AlertView | null>(null);
  const [reading, setReading] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [focusId, setFocusId] = useState<string | null>(null);
  const resultsId = useId();
  /** A newer first-page read supersedes every answer still on its way. */
  const sequence = useRef(0);
  const readingRef = useRef(false);
  const moreInFlight = useRef(false);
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

  const onFocused = useCallback((): void => {
    setFocusId(null);
  }, []);

  /** A line names a category the held list does not hold: the list is read once more. */
  const checkNames = useCallback(
    async (items: readonly TransactionSearchItem[], held: CategoryListState): Promise<void> => {
      if (held.kind !== 'ready' || !hasMissing(items, held.list)) {
        return;
      }
      const mine = sequence.current;
      const read = await listCategories(deps);
      if (mine === sequence.current && read.kind === 'ok') {
        setCategories({ kind: 'ready', list: read.list });
      }
    },
    [deps],
  );

  // Three reads at once. The accounts are required; the categories may fail.
  useEffect(() => {
    sequence.current += 1;
    const mine = sequence.current;
    void Promise.all([
      listAccounts(deps),
      listCategories(deps),
      searchTransactions(NO_FILTERS, DEFAULT_TRANSACTION_PAGE_SIZE, null, deps),
    ]).then(([accountRead, categoryRead, search]) => {
      if (mine !== sequence.current) {
        return;
      }
      const held: CategoryListState =
        categoryRead.kind === 'ok' ? { kind: 'ready', list: categoryRead.list } : { kind: 'unavailable' };
      setCategories(held);
      if (accountRead.kind === 'ok') {
        setAccounts(accountRead.list.accounts);
      }
      if (accountRead.kind === 'ok' && search.kind === 'ok') {
        setResult({ kind: 'ready', view: viewOf(search.page), filters: NO_FILTERS });
        setAnnouncement(resultAnnouncement(search.page.count, false));
        void checkNames(search.page.items, held);
        return;
      }
      const failures: LedgerFailure[] = [];
      for (const answer of [accountRead, search]) {
        const kind = FAILURE_ORDER.find((candidate) => candidate === answer.kind);
        if (kind !== undefined) {
          failures.push({ kind });
        }
      }
      const first = FAILURE_ORDER.find((kind) => failures.some((failure) => failure.kind === kind));
      setResult({ kind: 'failed', failure: { kind: first ?? 'failed' } });
    });
    return () => {
      sequence.current += 1;
    };
  }, [deps, checkNames]);

  /** A chosen account or category is gone: the choices are read again and the missing one reset. */
  async function filterGone(mine: number): Promise<void> {
    setAlert({ text: FILTER_GONE, signIn: false });
    const [accountRead, categoryRead] = await Promise.all([listAccounts(deps), listCategories(deps)]);
    if (mine !== sequence.current) {
      return;
    }
    const nextAccounts = accountRead.kind === 'ok' ? accountRead.list.accounts : (accounts ?? []);
    const nextCategories: CategoryListState =
      categoryRead.kind === 'ok' ? { kind: 'ready', list: categoryRead.list } : { kind: 'unavailable' };
    setAccounts(nextAccounts);
    setCategories(nextCategories);
    setDraft((current) => correctDraft(current, nextAccounts, nextCategories));
  }

  /** The first page of the given filters. The shown result stays until the answer is in. */
  async function read(filters: TransactionFilters, size: TransactionPageSize): Promise<void> {
    sequence.current += 1;
    const mine = sequence.current;
    readingRef.current = true;
    moreInFlight.current = false;
    setReading(true);
    setLoadingMore(false);
    setFocusId(null);
    setAlert(null);
    // Emptied first, so that the same count is announced again after the next apply.
    setAnnouncement('');
    const answer = await searchTransactions(filters, size, null, deps);
    if (mine !== sequence.current) {
      return;
    }
    readingRef.current = false;
    setReading(false);
    switch (answer.kind) {
      case 'ok':
        setResult({ kind: 'ready', view: viewOf(answer.page), filters });
        setAnnouncement(resultAnnouncement(answer.page.count, isFiltered(filters)));
        await checkNames(answer.page.items, categories);
        return;
      case 'not-found':
        await filterGone(mine);
        return;
      case 'date-range-invalid':
        setErrors({ to: FIELD_DATE_ORDER });
        return;
      case 'payee-invalid':
        setErrors({ payee: FIELD_PAYEE_FILTER_INVALID });
        return;
      default:
        // Nothing is shown as current after a failed read.
        setResult({ kind: 'failed', failure: answer });
    }
  }

  /** Checks the controls, then reads the first page; a refused draft sends nothing. */
  function apply(size: TransactionPageSize, incomplete: IncompleteDates): void {
    const check = checkDraft(draft, incomplete);
    if (check.kind === 'invalid') {
      setErrors(check.errors);
      return;
    }
    setErrors({});
    setPageSize(size);
    void read(check.filters, size);
  }

  function clearFilters(): void {
    setDraft(EMPTY_DRAFT);
    setErrors({});
    void read(NO_FILTERS, pageSize);
  }

  async function showMore(shown: Ready): Promise<void> {
    const cursor = shown.view.nextCursor;
    if (moreInFlight.current || readingRef.current || cursor === null) {
      return;
    }
    moreInFlight.current = true;
    setLoadingMore(true);
    setAlert(null);
    setAnnouncement('');
    const mine = sequence.current;
    const answer = await searchTransactions(shown.filters, shown.view.pageSize, cursor, deps);
    if (mine !== sequence.current) {
      return;
    }
    moreInFlight.current = false;
    setLoadingMore(false);
    if (answer.kind === 'ok') {
      const joined = appendPage(shown.view, answer.page);
      setResult({ kind: 'ready', view: joined.view, filters: shown.filters });
      setAnnouncement(moreAnnouncement(joined.added.length, joined.view.nextCursor));
      setFocusId(joined.added[0]?.id ?? null);
      await checkNames(joined.added, categories);
    } else if (answer.kind === 'not-found') {
      await filterGone(mine);
    } else if (answer.kind === 'session-ended' || answer.kind === 'rate-limited' || answer.kind === 'forbidden') {
      setAlert(loadFailureView(answer));
    } else {
      setAlert({ text: MORE_FAILED, signIn: false });
    }
  }

  const failedAlert = result.kind === 'failed' ? loadFailureView(result.failure) : null;
  const shown = result.kind === 'ready' ? result : null;

  return (
    <>
      <PageHeading heading={heading} />
      {result.kind === 'loading' ? <p>{LOADING}</p> : null}
      {result.kind !== 'loading' && accounts !== null ? (
        <TransactionFilterForm
          accounts={accounts}
          categories={categories}
          draft={draft}
          errors={errors}
          pageSize={pageSize}
          onDraft={setDraft}
          onApply={(incomplete) => {
            apply(pageSize, incomplete);
          }}
          onClear={clearFilters}
          onPageSize={apply}
        />
      ) : null}

      {/* The one polite region of the page: always in the DOM, so a change is announced. */}
      <div role="status" className="visually-hidden list-announcer">
        {announcement}
      </div>
      {alert !== null ? <ProblemAlert text={alert.text} signIn={alert.signIn} /> : null}
      {failedAlert !== null ? <ProblemAlert text={failedAlert.text} signIn={failedAlert.signIn} /> : null}

      {shown !== null && accounts !== null ? (
        <div aria-busy={reading ? true : undefined}>
          <h2 id={resultsId}>{HEADING_RESULTS}</h2>
          {shown.view.count === 0 && shown.view.items.length === 0 ? (
            isFiltered(shown.filters) ? (
              <p>{NO_MATCH}</p>
            ) : (
              <>
                <p>{NO_TRANSACTIONS}</p>
                <p>
                  <Link to="/accounts">{ACCOUNTS_LINK}</Link>
                </p>
              </>
            )
          ) : (
            <>
              <p className="result-count">{countText(shown.view.count)}</p>
              <TransactionTable
                items={shown.view.items}
                accounts={accounts}
                categories={categories}
                labelledBy={resultsId}
                focusId={focusId}
                onFocused={onFocused}
              />
              {shown.view.nextCursor !== null ? (
                <button
                  type="button"
                  className="secondary"
                  aria-disabled={loadingMore || reading ? 'true' : undefined}
                  onClick={() => {
                    void showMore(shown);
                  }}
                >
                  {SHOW_MORE}
                </button>
              ) : (
                <p>{END_OF_LIST}</p>
              )}
            </>
          )}
        </div>
      ) : null}
    </>
  );
}
