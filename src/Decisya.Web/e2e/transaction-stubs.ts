import { expect, type Page, type Route } from '@playwright/test';
import type {
  WireAccount,
  WireMoney,
  WireTransaction,
  WireTransactionDeletion,
  WireTransactionListItem,
  WireTransactionPage,
} from '../src/api/ledger';
import {
  ADD_TIME_ACTION,
  BALANCE_CHANGED,
  CHANGED,
  CONFIRM_DELETE,
  DELETE_ACTION,
  EDIT_ACTION,
  EMPTY_LIST,
  ENDED_ENTRY,
  ENDING_SOON,
  FIELD_BALANCE_EMPTY,
  FIELD_DIRECTION_MISSING,
  FIELD_METHOD_MISSING,
  HEADING_LIST,
  HISTORY_TAG,
  LABEL_OPENING_DATE,
  LIMIT_SENTENCE,
  METHOD_ADJUSTMENT_LABEL,
  METHOD_OPENING_LABEL,
  NOT_FOUND_HEADING,
  OPENING_HAS_TRANSACTIONS_REASON,
  OPENING_OWNER_ONLY_REASON,
  RELOAD_LATEST,
  SET_BALANCE_ACTION,
  SUBMIT_ADD,
  SUBMIT_SAVE,
  SUBMIT_SET_BALANCE,
  moveSentence,
  previewMessage,
  CATEGORIES_UNAVAILABLE,
  CATEGORY_STALE,
  FAVOURITE_GONE,
  UNCATEGORISED,
} from '../src/transactions/messages';
import {
  ID_BILLS,
  ID_GAS,
  ID_TRAVEL_CATEGORY,
  ID_WATER,
  billsList,
  categoryProblem,
  favouritesList,
  marked,
  seed,
  stubCategories,
  sub,
  type CategorySeed,
  type CategoryStub,
} from './category-stubs';
import {
  TRANSACTIONS_MISSING_ACCOUNT_ID,
  TRANSACTIONS_STUB_ACCOUNT_ID,
  type TRANSACTIONS_STATES,
} from './audited-pages';
import {
  ID_TRAVEL,
  account,
  hasXsrfHeader,
  stubCapabilities,
  stubLedger,
  stubRole,
  travel,
  type LedgerStub,
  type Outcome,
  type RoleStub,
} from './ledger-stubs';
import { signIn } from './support';

// Stubbed API answers for the transactions screen (#417 G2 D10, layer 1). Test-only: never imported
// by src/. The bodies are typed against the client's wire types, so a contract drift breaks the e2e
// typecheck. The routes are registered after stubLedger, with path-exact predicates, so no account
// route swallows a register or a transaction request.

export const ID_COFFEE = '7d1e2f30-4a51-4b62-8c73-9d84ea95fb06';
export const ID_RENT = '8e2f3041-5b62-4c73-9d84-ea95fb06ac17';
export const ID_SALARY = '9f304152-6c73-4d84-ae95-fb06ac17bd28';
export const ID_OLD = 'a0415263-7d84-4e95-bf06-ac17bd28ce39';
export const ID_ADJUSTMENT = 'b1627485-9fa6-4cb7-81c8-ce39df4ae05c';
export const ID_ADJUSTMENT_TWO = 'c2738596-a0b7-4dc8-92d9-df4ae05bf16d';

/** The exact accessible label of each stubbed line (payee, date, signed amount). Written by hand, never computed. */
export const LABEL_COFFEE = 'Coffee House, 2026-12-05, -4.50 EUR';
export const LABEL_RENT = 'Landlord, 2026-12-03, -800.00 EUR';
export const LABEL_SALARY = 'Employer, 2026-12-02, +2,500.00 EUR';
export const LABEL_OLD = 'Library, 2026-11-20, -12.50 EUR';
/** A balance adjustment says "Balance adjustment" in the place of a payee (#394 A16). */
export const LABEL_ADJUSTMENT = 'Balance adjustment, 2026-12-13, +245.50 EUR';
export const LABEL_ADJUSTMENT_TWO = 'Balance adjustment, 2026-12-12, -100.00 EUR';

/** The fixed start of the page clock: local time, so the add form's date prefill is 2026-12-14. */
export const CLOCK_START = new Date('2026-12-14T09:00:00');
export const CLOCK_PREFILL_DATE = '2026-12-14';

export function transaction(overrides: Partial<WireTransaction> = {}): WireTransaction {
  return {
    id: ID_COFFEE,
    accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
    date: '2026-12-05',
    direction: 'spending',
    kind: 'ordinary',
    amount: { amountMinor: 450, currency: 'EUR' },
    payee: 'Coffee House',
    note: null,
    createdBy: 'you',
    lastEditedBy: 'you',
    version: '1',
    categoryId: null,
    subcategoryId: null,
    ...overrides,
  };
}

/** A balance adjustment as the server answers it: kind balanceAdjustment, payee and note both null (A16). */
export function adjustment(overrides: Partial<WireTransaction> = {}): WireTransaction {
  return transaction({
    id: ID_ADJUSTMENT,
    date: '2026-12-13',
    direction: 'income',
    kind: 'balanceAdjustment',
    amount: { amountMinor: 24550, currency: 'EUR' },
    payee: null,
    note: null,
    ...overrides,
  });
}

/** A second adjustment, a spending dated the day before: two of them are told apart by date and amount. */
export function adjustmentTwo(): WireTransaction {
  return adjustment({
    id: ID_ADJUSTMENT_TWO,
    date: '2026-12-12',
    direction: 'spending',
    amount: { amountMinor: 10000, currency: 'EUR' },
  });
}

export function coffee(): WireTransaction {
  return transaction();
}

export function rent(): WireTransaction {
  return transaction({
    id: ID_RENT,
    date: '2026-12-03',
    amount: { amountMinor: 80000, currency: 'EUR' },
    payee: 'Landlord',
    note: 'December',
  });
}

export function salary(): WireTransaction {
  return transaction({
    id: ID_SALARY,
    date: '2026-12-02',
    direction: 'income',
    amount: { amountMinor: 250000, currency: 'EUR' },
    payee: 'Employer',
  });
}

/** Dated before the account's opening date (2026-12-01): the History tag. */
export function oldEntry(): WireTransaction {
  return transaction({
    id: ID_OLD,
    date: '2026-11-20',
    amount: { amountMinor: 1250, currency: 'EUR' },
    payee: 'Library',
  });
}

/** A line with a category only, of billsList() (#461). */
export function coffeeInBills(overrides: Partial<WireTransaction> = {}): WireTransaction {
  return transaction({ categoryId: ID_BILLS, ...overrides });
}

/** A line with a category and a sub-category, of billsList() (#461). */
export function rentWithWater(overrides: Partial<WireTransaction> = {}): WireTransaction {
  return { ...rent(), categoryId: ID_BILLS, subcategoryId: ID_WATER, ...overrides };
}

/** The account the stubbed page shows: EUR, opening date 2026-12-01. */
export function stubbedAccount(): ReturnType<typeof account> {
  return account({ id: TRANSACTIONS_STUB_ACCOUNT_ID, name: 'Everyday', currencyLocked: true });
}

/**
 * An account that holds no transaction (method 2 of the set-balance dialog is open to its owner):
 * EUR, the opening balance and the balance both 0. The opening date is the stored one when given.
 */
export function emptyAccount(openingDate: string | null = null): ReturnType<typeof account> {
  return account({
    id: TRANSACTIONS_STUB_ACCOUNT_ID,
    name: 'Everyday',
    openingBalance: { amountMinor: 0, currency: 'EUR' },
    openingDate,
    balance: { amountMinor: 0, currency: 'EUR' },
    currencyLocked: false,
  });
}

/** The register's balance of an account that holds no transaction. */
export const EMPTY_BALANCE: WireMoney = { amountMinor: 0, currency: 'EUR' };

export function problem(status: number, extra: Record<string, unknown> = {}): Outcome {
  return { status, body: { status, title: 'x', traceId: 'x', ...extra } };
}

type Handler<Args extends unknown[]> = ((...args: Args) => Outcome | Promise<Outcome>) | null;

export interface TransactionStub {
  /** The register of the page's account, newest first. */
  lines: WireTransaction[];
  balance: WireMoney;
  /** When set, decides every read of the register; 'abort' fails the request at the network. */
  registerOutcome: Outcome | 'abort' | null;
  postOutcome: Handler<[body: unknown]>;
  putOutcome: Handler<[id: string, body: unknown]>;
  getOutcome: Handler<[id: string]>;
  deleteOutcome: Handler<[id: string]>;
  undoOutcome: Handler<[id: string]>;
  extendOutcome: Handler<[id: string]>;
  /** #394: decides every set-balance write; the default behaves as the server does (stale, unchanged, too large). */
  adjustOutcome: Handler<[body: unknown]>;
  /** #394: decides every edit of a balance adjustment. */
  adjustPutOutcome: Handler<[id: string, body: unknown]>;
  /** The date the stubbed server gives a new adjustment (its own date, or the opening date when later). */
  adjustDate: string;
  /** Milliseconds the default answer of a set-balance write waits, so a test can send a second activation meanwhile. */
  adjustDelayMs: number;
  /** What a delete answers: the remaining time and the extensions left. */
  deleteRemainingMs: number;
  deleteExtensionsLeft: number;
  /** What an extension answers as the remaining time. */
  extendRemainingMs: number;
  readonly registerRequests: { readonly accountId: string; readonly pageSize: string | null; readonly cursor: string | null }[];
  readonly posts: { readonly body: unknown; readonly xsrf: boolean }[];
  readonly puts: { readonly id: string; readonly body: unknown; readonly xsrf: boolean }[];
  readonly gets: string[];
  readonly deletes: {
    readonly id: string;
    readonly xsrf: boolean;
    readonly confirm: string | null;
    readonly hadBody: boolean;
  }[];
  readonly undos: { readonly id: string; readonly xsrf: boolean }[];
  readonly extensions: { readonly id: string; readonly xsrf: boolean }[];
  /** Every set-balance write (POST balance-adjustments), with its body as sent and whether it carried X-XSRF-TOKEN. */
  readonly adjustments: { readonly accountId: string; readonly body: unknown; readonly xsrf: boolean }[];
  /** Every edit of a balance adjustment (PUT balance-adjustment). */
  readonly adjustmentPuts: { readonly id: string; readonly body: unknown; readonly xsrf: boolean }[];
}

function signedMinor(line: WireTransaction): number {
  return line.direction === 'income' ? line.amount.amountMinor : -line.amount.amountMinor;
}

function pageOf(stub: TransactionStub, size: number, cursor: string | null): WireTransactionPage {
  const offset = cursor === null ? 0 : Number.parseInt(cursor.slice(1), 10);
  let running = stub.balance.amountMinor;
  const after = stub.lines.map((line) => {
    const value = running;
    running -= signedMinor(line);
    return value;
  });
  const items: WireTransactionListItem[] = stub.lines.slice(offset, offset + size).map((line, index) => ({
    ...line,
    balanceAfter: { amountMinor: after[offset + index] ?? 0, currency: stub.balance.currency },
  }));
  return {
    items,
    balance: stub.balance,
    pageSize: size,
    nextCursor: offset + size < stub.lines.length ? `c${String(offset + size)}` : null,
  };
}

async function answer(route: Route, outcome: Outcome): Promise<void> {
  await route.fulfill({
    status: outcome.status,
    contentType: outcome.status >= 400 ? 'application/problem+json' : 'application/json',
    body: JSON.stringify(outcome.body),
  });
}

let createdCount = 0;

const REGISTER_PATH = /^\/api\/ledger\/accounts\/([0-9a-f-]{36})\/transactions$/;
const ADJUST_PATH = /^\/api\/ledger\/accounts\/([0-9a-f-]{36})\/balance-adjustments$/;
const ITEM_PATH = /^\/api\/ledger\/transactions\/([0-9a-f-]{36})(\/undo|\/undo-extension|\/balance-adjustment)?$/;

/** Stubs the register, the transaction reads and writes, the undo and the extension of one account. */
export async function stubTransactions(
  page: Page,
  initial: { lines: readonly WireTransaction[]; balance?: WireMoney },
): Promise<TransactionStub> {
  const stub: TransactionStub = {
    lines: [...initial.lines],
    balance: initial.balance ?? { amountMinor: 125000, currency: 'EUR' },
    registerOutcome: null,
    postOutcome: null,
    putOutcome: null,
    getOutcome: null,
    deleteOutcome: null,
    undoOutcome: null,
    extendOutcome: null,
    adjustOutcome: null,
    adjustPutOutcome: null,
    adjustDate: '2026-12-13',
    adjustDelayMs: 0,
    deleteRemainingMs: 60_000,
    deleteExtensionsLeft: 10,
    extendRemainingMs: 60_000,
    registerRequests: [],
    posts: [],
    puts: [],
    gets: [],
    deletes: [],
    undos: [],
    extensions: [],
    adjustments: [],
    adjustmentPuts: [],
  };
  const trash = new Map<string, { line: WireTransaction; index: number }>();
  const left = new Map<string, number>();

  function deletion(id: string, remaining: number, extensionsLeft: number): WireTransactionDeletion {
    return {
      transactionId: id,
      undoUntil: '2026-12-14T09:01:00Z',
      undoRemainingMilliseconds: remaining,
      extensionsLeft,
    };
  }

  /** An edit that stays on the account replaces the line; a move takes it off this register. */
  function commitEdit(index: number, current: WireTransaction, saved: WireTransaction): void {
    if (saved.accountId === current.accountId) {
      stub.lines[index] = saved;
      stub.balance = { ...stub.balance, amountMinor: stub.balance.amountMinor + signedMinor(saved) - signedMinor(current) };
    } else {
      stub.lines.splice(index, 1);
      stub.balance = { ...stub.balance, amountMinor: stub.balance.amountMinor - signedMinor(current) };
    }
  }

  await page.route(
    (url) =>
      REGISTER_PATH.test(url.pathname) ||
      ADJUST_PATH.test(url.pathname) ||
      ITEM_PATH.test(url.pathname) ||
      url.pathname === '/api/ledger/transactions',
    async (route) => {
      const request = route.request();
      const url = new URL(request.url());
      const method = request.method();
      const xsrf = await hasXsrfHeader(request);

      const adjusting = ADJUST_PATH.exec(url.pathname);
      if (adjusting !== null && method === 'POST') {
        const accountId = adjusting[1] ?? '';
        const body = request.postDataJSON() as { newBalance: WireMoney; expectedBalance: WireMoney };
        stub.adjustments.push({ accountId, body, xsrf });
        if (stub.adjustOutcome !== null) {
          await answer(route, await stub.adjustOutcome(body));
          return;
        }
        if (accountId !== TRANSACTIONS_STUB_ACCOUNT_ID) {
          await answer(route, problem(404));
          return;
        }
        if (stub.adjustDelayMs > 0) {
          await new Promise((resolve) => setTimeout(resolve, stub.adjustDelayMs));
        }
        // What the real server does under its lock: a stale view and an unchanged balance are refused.
        if (body.expectedBalance.amountMinor !== stub.balance.amountMinor) {
          await answer(route, problem(409, { code: 'ledger.balance_changed' }));
          return;
        }
        if (body.newBalance.amountMinor === stub.balance.amountMinor) {
          await answer(route, problem(409, { code: 'ledger.balance_unchanged' }));
          return;
        }
        const delta = body.newBalance.amountMinor - stub.balance.amountMinor;
        createdCount += 1;
        const made = adjustment({
          id: `00000000-0000-4000-8000-0000000004${String(createdCount).padStart(2, '0')}`,
          accountId,
          date: stub.adjustDate,
          direction: delta > 0 ? 'income' : 'spending',
          amount: { amountMinor: delta > 0 ? delta : -delta, currency: body.newBalance.currency },
        });
        stub.lines.unshift(made);
        stub.balance = body.newBalance;
        await answer(route, { status: 201, body: { transaction: made, balance: body.newBalance } });
        return;
      }

      const register = REGISTER_PATH.exec(url.pathname);
      if (register !== null && method === 'GET') {
        const accountId = register[1] ?? '';
        stub.registerRequests.push({
          accountId,
          pageSize: url.searchParams.get('pageSize'),
          cursor: url.searchParams.get('cursor'),
        });
        if (stub.registerOutcome === 'abort') {
          await route.abort('failed');
          return;
        }
        if (stub.registerOutcome !== null) {
          await answer(route, stub.registerOutcome);
          return;
        }
        if (accountId !== TRANSACTIONS_STUB_ACCOUNT_ID) {
          await answer(route, problem(404));
          return;
        }
        const size = Number.parseInt(url.searchParams.get('pageSize') ?? '50', 10);
        await answer(route, { status: 200, body: pageOf(stub, size, url.searchParams.get('cursor')) });
        return;
      }

      if (url.pathname === '/api/ledger/transactions' && method === 'POST') {
        const body = request.postDataJSON() as {
          accountId: string;
          date: string;
          direction: 'income' | 'spending';
          amount: WireMoney;
          payee: string;
          note: string | null;
          categoryId?: string | null;
          subcategoryId?: string | null;
        };
        stub.posts.push({ body, xsrf });
        if (stub.postOutcome !== null) {
          await answer(route, await stub.postOutcome(body));
          return;
        }
        createdCount += 1;
        const made = transaction({
          id: `00000000-0000-4000-8000-0000000002${String(createdCount).padStart(2, '0')}`,
          accountId: body.accountId,
          date: body.date,
          direction: body.direction,
          amount: body.amount,
          payee: body.payee,
          note: body.note,
          categoryId: body.categoryId ?? null,
          subcategoryId: body.subcategoryId ?? null,
        });
        stub.lines.unshift(made);
        stub.balance = { ...stub.balance, amountMinor: stub.balance.amountMinor + signedMinor(made) };
        await answer(route, { status: 201, body: made });
        return;
      }

      const item = ITEM_PATH.exec(url.pathname);
      if (item === null) {
        await route.fallback();
        return;
      }
      const id = item[1] ?? '';
      const suffix = item[2] ?? '';

      if (suffix === '' && method === 'GET') {
        stub.gets.push(id);
        if (stub.getOutcome !== null) {
          await answer(route, await stub.getOutcome(id));
          return;
        }
        const found = stub.lines.find((line) => line.id === id);
        await answer(route, found === undefined ? problem(404) : { status: 200, body: found });
        return;
      }

      if (suffix === '' && method === 'PUT') {
        const body = request.postDataJSON() as {
          version: string;
          accountId: string;
          date: string;
          direction: 'income' | 'spending';
          amount: WireMoney;
          payee: string;
          note: string | null;
          categoryId: string | null;
          subcategoryId: string | null;
        };
        stub.puts.push({ id, body, xsrf });
        if (stub.putOutcome !== null) {
          await answer(route, await stub.putOutcome(id, body));
          return;
        }
        const index = stub.lines.findIndex((line) => line.id === id);
        const current = stub.lines[index];
        if (current === undefined) {
          await answer(route, problem(404));
          return;
        }
        if (current.version !== body.version) {
          await answer(route, problem(409, { code: 'ledger.transaction_changed' }));
          return;
        }
        // The ordinary edit on an adjustment: the kind does not match the route, and nothing changes (A17).
        if (current.kind === 'balanceAdjustment') {
          await answer(route, problem(409, { code: 'ledger.transaction_kind_mismatch' }));
          return;
        }
        const saved: WireTransaction = {
          ...current,
          accountId: body.accountId,
          date: body.date,
          direction: body.direction,
          amount: body.amount,
          payee: body.payee,
          note: body.note,
          categoryId: body.categoryId,
          subcategoryId: body.subcategoryId,
          version: String(Number.parseInt(current.version, 10) + 1),
        };
        commitEdit(index, current, saved);
        await answer(route, { status: 200, body: saved });
        return;
      }

      if (suffix === '/balance-adjustment' && method === 'PUT') {
        const body = request.postDataJSON() as {
          version: string;
          accountId: string;
          date: string;
          direction: 'income' | 'spending';
          amount: WireMoney;
        };
        stub.adjustmentPuts.push({ id, body, xsrf });
        if (stub.adjustPutOutcome !== null) {
          await answer(route, await stub.adjustPutOutcome(id, body));
          return;
        }
        const index = stub.lines.findIndex((line) => line.id === id);
        const current = stub.lines[index];
        if (current === undefined) {
          await answer(route, problem(404));
          return;
        }
        if (current.version !== body.version) {
          await answer(route, problem(409, { code: 'ledger.transaction_changed' }));
          return;
        }
        // The adjustment edit on an ordinary transaction would drop its payee: refused, nothing changes.
        if (current.kind !== 'balanceAdjustment') {
          await answer(route, problem(409, { code: 'ledger.transaction_kind_mismatch' }));
          return;
        }
        const saved: WireTransaction = {
          ...current,
          accountId: body.accountId,
          date: body.date,
          direction: body.direction,
          amount: body.amount,
          version: String(Number.parseInt(current.version, 10) + 1),
        };
        commitEdit(index, current, saved);
        await answer(route, { status: 200, body: saved });
        return;
      }

      if (suffix === '' && method === 'DELETE') {
        const headers = await request.allHeaders();
        stub.deletes.push({
          id,
          xsrf,
          confirm: headers['decisya-confirm'] ?? null,
          hadBody: request.postData() !== null || headers['content-type'] !== undefined,
        });
        if (stub.deleteOutcome !== null) {
          await answer(route, await stub.deleteOutcome(id));
          return;
        }
        if (headers['decisya-confirm'] !== 'delete') {
          await answer(route, problem(400, { code: 'ledger.confirmation_required' }));
          return;
        }
        const index = stub.lines.findIndex((line) => line.id === id);
        const current = stub.lines[index];
        if (current === undefined) {
          await answer(route, problem(404));
          return;
        }
        stub.lines.splice(index, 1);
        stub.balance = { ...stub.balance, amountMinor: stub.balance.amountMinor - signedMinor(current) };
        trash.set(id, { line: current, index });
        left.set(id, stub.deleteExtensionsLeft);
        await answer(route, {
          status: 200,
          body: deletion(id, stub.deleteRemainingMs, stub.deleteExtensionsLeft),
        });
        return;
      }

      if (suffix === '/undo' && method === 'POST') {
        stub.undos.push({ id, xsrf });
        if (stub.undoOutcome !== null) {
          await answer(route, await stub.undoOutcome(id));
          return;
        }
        const entry = trash.get(id);
        if (entry === undefined) {
          await answer(route, problem(404));
          return;
        }
        trash.delete(id);
        stub.lines.splice(Math.min(entry.index, stub.lines.length), 0, entry.line);
        stub.balance = { ...stub.balance, amountMinor: stub.balance.amountMinor + signedMinor(entry.line) };
        await answer(route, { status: 200, body: entry.line });
        return;
      }

      if (suffix === '/undo-extension' && method === 'POST') {
        stub.extensions.push({ id, xsrf });
        if (stub.extendOutcome !== null) {
          await answer(route, await stub.extendOutcome(id));
          return;
        }
        const remaining = left.get(id);
        if (remaining === undefined) {
          await answer(route, problem(404));
          return;
        }
        if (remaining === 0) {
          await answer(route, problem(409, { code: 'ledger.undo_extension_limit' }));
          return;
        }
        left.set(id, remaining - 1);
        await answer(route, { status: 200, body: deletion(id, stub.extendRemainingMs, remaining - 1) });
        return;
      }

      await route.fallback();
    },
  );

  return stub;
}

// ---------------------------------------------------------------------------------------------
// Locators and helpers shared by the stubbed specs and the real-stack journey
// ---------------------------------------------------------------------------------------------

export function transactionsPathFor(accountId: string): string {
  return `/accounts/${accountId}/transactions`;
}

export function editButton(page: Page, label: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${EDIT_ACTION} ${label}`, exact: true });
}

export function deleteLineButton(page: Page, label: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${DELETE_ACTION} ${label}`, exact: true });
}

export function confirmDeleteButton(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: CONFIRM_DELETE, exact: true });
}

/** "Undo deletion of <label>": the label is the one the page shows (payee alone while it is unique). */
export function undoButton(page: Page, label: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `Undo deletion of ${label}`, exact: true });
}

/** "Add time of 1 minute to the undo of <label>". */
export function addTimeButton(page: Page, label: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${ADD_TIME_ACTION} of 1 minute to the undo of ${label}`, exact: true });
}

export function undoEntry(page: Page, id: string): ReturnType<Page['locator']> {
  return page.locator(`[data-undo-entry="${id}"]`);
}

export function listHeading(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('heading', { level: 2, name: HEADING_LIST, exact: true });
}

export function editDialog(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('dialog', { name: 'Edit transaction', exact: true });
}

/** The edit dialog of a balance adjustment: its heading and accessible name say so (A17). */
export function editAdjustmentDialog(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('dialog', { name: 'Edit balance adjustment', exact: true });
}

/** The page's "Set balance" control: its hidden text names the account, so each page's differs. */
export function setBalanceButton(page: Page, accountName = 'Everyday'): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${SET_BALANCE_ACTION} of ${accountName}`, exact: true });
}

export function setBalanceDialog(page: Page, accountName = 'Everyday'): ReturnType<Page['getByRole']> {
  return page.getByRole('dialog', { name: `Set the balance of ${accountName}`, exact: true });
}

export function newBalanceField(page: Page, currency = 'EUR'): ReturnType<Page['getByLabel']> {
  return setBalanceDialog(page).getByLabel(`New balance in ${currency}`, { exact: true });
}

export function methodAdjustment(page: Page): ReturnType<Page['getByLabel']> {
  return setBalanceDialog(page).getByLabel(METHOD_ADJUSTMENT_LABEL, { exact: true });
}

export function methodOpening(page: Page): ReturnType<Page['getByLabel']> {
  return setBalanceDialog(page).getByLabel(METHOD_OPENING_LABEL, { exact: true });
}

export function submitSetBalance(page: Page): ReturnType<Page['getByRole']> {
  return setBalanceDialog(page).getByRole('button', { name: SUBMIT_SET_BALANCE, exact: true });
}

/** Opens the set-balance dialog of the page and waits until it is on screen. */
export async function openSetBalance(page: Page, accountName = 'Everyday'): Promise<ReturnType<Page['getByRole']>> {
  await setBalanceButton(page, accountName).click();
  const dialog = setBalanceDialog(page, accountName);
  await expect(dialog).toBeVisible();
  return dialog;
}

/**
 * Makes the stubbed correction of an opening balance behave as the server does for an account that
 * holds no transaction: the account list gets the new pair, and so does the register's balance.
 */
export function linkOpeningCorrection(stubs: { readonly accounts: LedgerStub; readonly transactions: TransactionStub }): void {
  stubs.accounts.correctOutcome = (id, body) => {
    const sent = body as { openingBalance: WireMoney | null; openingDate: string | null };
    const index = stubs.accounts.accounts.findIndex((candidate) => candidate.id === id);
    const current = stubs.accounts.accounts[index];
    if (current === undefined) {
      return problem(404);
    }
    const opening = sent.openingBalance ?? { amountMinor: 0, currency: current.currency };
    const corrected: WireAccount = { ...current, openingBalance: opening, openingDate: sent.openingDate, balance: opening };
    stubs.accounts.accounts[index] = corrected;
    if (id === TRANSACTIONS_STUB_ACCOUNT_ID) {
      stubs.transactions.balance = opening;
    }
    return { status: 200, body: corrected };
  };
}

export function deleteDialog(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('dialog', { name: 'Delete this transaction?', exact: true });
}

/** The two polite regions' announcements, as the observer recorded them (see installAnnouncementLog). */
export async function announcements(page: Page): Promise<string[]> {
  return page.evaluate(() => (window as unknown as { __announcements?: string[] }).__announcements ?? []);
}

/**
 * Records, in page memory, the text of a polite region each time an element is added to it. One
 * record per region and per batch of mutations. Test-only; reads nothing the page does not show.
 * Install before the page loads (an init script), then read with announcements().
 */
export async function installAnnouncementLog(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const log: string[] = [];
    (window as unknown as { __announcements: string[] }).__announcements = log;
    new MutationObserver((records) => {
      const touched = new Set<Element>();
      for (const record of records) {
        const target = record.target;
        if (!(target instanceof Element) || target.getAttribute('role') !== 'status') {
          continue;
        }
        if (Array.from(record.addedNodes).some((node) => node instanceof Element)) {
          touched.add(target);
        }
      }
      for (const region of touched) {
        log.push((region.textContent ?? '').trim());
      }
    }).observe(document, { childList: true, subtree: true });
  });
}

/**
 * Stubs the capability manifest, the account list (this account and a JPY one), the register and the
 * category list (#461: empty unless a test gives one).
 */
export async function stubTransactionsPage(
  page: Page,
  lines: readonly WireTransaction[],
  options: {
    readonly transactions?: boolean;
    /** The account the page shows (#394: an account with no transaction, another currency). */
    readonly account?: WireAccount;
    /** The register's balance when it is not the default 1,250.00 EUR. */
    readonly balance?: WireMoney;
    /** Stubs the caller's own role (GET /api/tenancy/me); unset leaves the request alone. */
    readonly role?: RoleStub;
    /** The category list; empty by default, so no category name collides with a line's text. */
    readonly categories?: readonly CategorySeed[];
  } = {},
): Promise<{
  readonly accounts: LedgerStub;
  readonly transactions: TransactionStub;
  readonly categories: CategoryStub;
}> {
  await stubCapabilities(page, options.transactions ?? true);
  if (options.role !== undefined) {
    await stubRole(page, options.role);
  }
  const accounts = await stubLedger(page, { accounts: [options.account ?? stubbedAccount(), travel()], limit: 5 });
  const transactions = await stubTransactions(page, {
    lines,
    ...(options.balance === undefined ? {} : { balance: options.balance }),
  });
  const categories = await stubCategories(page, options.categories ?? []);
  return { accounts, transactions, categories };
}

export interface OpenOptions {
  /** Install the page clock before the page loads and pause it once the page is ready. */
  readonly clock?: boolean;
  readonly path?: string;
  /** The text that tells the page is loaded; the default is the list heading. */
  readonly ready?: 'list' | 'not-found' | 'denied';
}

/** Signs in as dev-alice behind the stubs and opens the transactions page, loaded. */
export async function openTransactions(page: Page, baseURL: string, options: OpenOptions = {}): Promise<void> {
  const path = options.path ?? transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID);
  await signIn(page, baseURL, 'dev-alice');
  if (options.clock === true) {
    await page.clock.install({ time: CLOCK_START });
  }
  await page.goto(path);
  switch (options.ready ?? 'list') {
    case 'list':
      await expect(listHeading(page)).toBeVisible();
      break;
    case 'not-found':
      await expect(page.getByRole('heading', { level: 1, name: NOT_FOUND_HEADING, exact: true })).toBeVisible();
      break;
    case 'denied':
      await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
      break;
  }
  if (options.clock === true) {
    // No timer fires from now on unless a test moves the clock (runFor, fastForward, setSystemTime).
    await page.clock.pauseAt(new Date(CLOCK_START.getTime() + 2_000));
  }
}

export interface DeletedLine {
  readonly id: string;
  /** The line's accessible label (payee, date, signed amount). */
  readonly line: string;
  /** The label the undo entry shows: the payee alone while it is the only one with that payee. */
  readonly entry: string;
  /** The countdown the entry shows once the panel has started it; the server's remaining time as m:ss. */
  readonly clock?: string;
}

export const COFFEE_ENTRY: DeletedLine = { id: ID_COFFEE, line: LABEL_COFFEE, entry: 'Coffee House' };

/**
 * Opens the delete dialog of one line, confirms, and waits until the countdown shows its first
 * reading. That reading comes from the panel's own effect, which also arms the timer, so a test may
 * move the paused clock from the moment this returns (never before).
 */
export async function deleteLine(page: Page, deleted: DeletedLine): Promise<void> {
  // .first(): two lines can read the same (same payee, date and amount); the first is the one deleted.
  await deleteLineButton(page, deleted.line).first().click();
  await expect(deleteDialog(page)).toBeVisible();
  await confirmDeleteButton(page).click();
  await expect(undoButton(page, deleted.entry)).toBeVisible();
  await expect(undoEntry(page, deleted.id).getByRole('timer')).toHaveText(deleted.clock ?? '1:00');
}

// ---------------------------------------------------------------------------------------------
// The eleven axe states of the transactions page (G2 D10, R-W29)
// ---------------------------------------------------------------------------------------------

export type TransactionsAxeState = (typeof TRANSACTIONS_STATES)[number] | 'alice-transactions-denied';

export interface ReachHooks {
  /**
   * Called once when a state has two screens to audit: the state `delete-adjustment-undo` first shows
   * the delete dialog and then, after the confirmation, the undo panel. The caller scans the first
   * screen here; the second is the state the function returns in.
   */
  readonly onFirstScreen?: () => Promise<void>;
}

type SetBalanceState =
  | 'set-balance-open'
  | 'set-balance-adjustment-preview'
  | 'set-balance-opening-owner'
  | 'set-balance-opening-has-transactions'
  | 'set-balance-opening-member'
  | 'set-balance-errors'
  | 'set-balance-changed';
type AdjustmentState = 'transactions-after-adjustment' | 'edit-adjustment' | 'delete-adjustment-undo';
type CategoryState =
  | 'transactions-category-controls'
  | 'transactions-category-lines'
  | 'transactions-category-stale'
  | 'transactions-categories-unavailable'
  | 'transactions-favourites-add'
  | 'transactions-favourites-edit'
  | 'transactions-favourite-gone';

const CATEGORY_STATES: readonly string[] = [
  'transactions-category-controls',
  'transactions-category-lines',
  'transactions-category-stale',
  'transactions-categories-unavailable',
  'transactions-favourites-add',
  'transactions-favourites-edit',
  'transactions-favourite-gone',
];
function isCategoryState(state: TransactionsAxeState): state is CategoryState {
  return CATEGORY_STATES.includes(state);
}

const SET_BALANCE_STATES: readonly string[] = [
  'set-balance-open',
  'set-balance-adjustment-preview',
  'set-balance-opening-owner',
  'set-balance-opening-has-transactions',
  'set-balance-opening-member',
  'set-balance-errors',
  'set-balance-changed',
];
const ADJUSTMENT_STATES: readonly string[] = ['transactions-after-adjustment', 'edit-adjustment', 'delete-adjustment-undo'];

function isSetBalanceState(state: TransactionsAxeState): state is SetBalanceState {
  return SET_BALANCE_STATES.includes(state);
}
function isAdjustmentState(state: TransactionsAxeState): state is AdjustmentState {
  return ADJUSTMENT_STATES.includes(state);
}

/** Brings the transactions page into one audited state. Returns once the state is on screen. */
export async function reachTransactionsState(
  page: Page,
  baseURL: string,
  state: TransactionsAxeState,
  hooks: ReachHooks = {},
): Promise<void> {
  if (isSetBalanceState(state)) {
    await reachSetBalanceState(page, baseURL, state);
    return;
  }
  if (isAdjustmentState(state)) {
    await reachAdjustmentState(page, baseURL, state, hooks);
    return;
  }
  if (isCategoryState(state)) {
    await reachCategoryState(page, baseURL, state);
    return;
  }
  if (state === 'alice-transactions-denied') {
    await stubCapabilities(page, false);
    await signIn(page, baseURL, 'dev-alice');
    await page.goto(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
    await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
    return;
  }

  const lines = state === 'transactions-empty' ? [] : [coffee(), rent(), salary(), oldEntry()];
  const { transactions } = await stubTransactionsPage(page, lines);
  if (state === 'transactions-undo-limit') {
    transactions.deleteExtensionsLeft = 0;
  }
  if (state === 'transactions-edit-conflict') {
    transactions.putOutcome = () => problem(409, { code: 'ledger.transaction_changed' });
  }

  if (state === 'transactions-not-found') {
    await openTransactions(page, baseURL, {
      path: transactionsPathFor(TRANSACTIONS_MISSING_ACCOUNT_ID),
      ready: 'not-found',
    });
    return;
  }
  await openTransactions(page, baseURL);
  const body = page.getByRole('main');

  switch (state) {
    case 'transactions-empty':
      await expect(body.getByText(EMPTY_LIST)).toBeVisible();
      return;
    case 'transactions-lines-with-history':
      await expect(body.getByText(HISTORY_TAG, { exact: true })).toBeVisible();
      await expect(editButton(page, LABEL_COFFEE)).toBeVisible();
      return;
    case 'transactions-add-errors':
      await page.getByRole('button', { name: SUBMIT_ADD, exact: true }).click();
      await expect(body.getByText(FIELD_DIRECTION_MISSING)).toBeVisible();
      return;
    case 'transactions-edit-currency-change': {
      await editButton(page, LABEL_COFFEE).click();
      const dialog = editDialog(page);
      await expect(dialog).toBeVisible();
      // The option's value is the account id; its label wraps the name in bidi isolates.
      await dialog.getByLabel('Account', { exact: true }).selectOption(ID_TRAVEL);
      await expect(dialog.getByText(moveSentence('JPY', '4.50', 'EUR'))).toBeVisible();
      return;
    }
    case 'transactions-edit-conflict': {
      await editButton(page, LABEL_COFFEE).click();
      const dialog = editDialog(page);
      await expect(dialog).toBeVisible();
      await dialog.getByLabel('Payee', { exact: true }).fill('Coffee House 2');
      await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
      await expect(dialog.getByRole('alert')).toHaveText(CHANGED);
      await expect(dialog.getByRole('button', { name: RELOAD_LATEST, exact: true })).toBeVisible();
      return;
    }
    case 'transactions-delete-open':
      await deleteLineButton(page, LABEL_COFFEE).click();
      await expect(deleteDialog(page)).toBeVisible();
      return;
    // The four undo states run on real time (no page.clock: in Firefox an installed clock crashes the
    // page under axe's frame scan). The stubbed delete answer decides how much time the offer has.
    case 'transactions-undo-time-left':
      // The normal 60 s; real time runs, so the exact reading is not pinned.
      await confirmDeleteOf(page, COFFEE_ENTRY);
      await expect(undoEntry(page, COFFEE_ENTRY.id).getByRole('timer')).toBeVisible();
      return;
    case 'transactions-undo-warning':
      // Starts inside the 30 s warning window: the first advance of the panel announces the warning.
      // 28 s leaves far more than an axe run takes.
      transactions.deleteRemainingMs = 28_000;
      await confirmDeleteOf(page, COFFEE_ENTRY);
      await expect(body.getByText(ENDING_SOON)).toBeVisible();
      await expect(undoEntry(page, COFFEE_ENTRY.id).getByRole('timer')).toBeVisible();
      return;
    case 'transactions-undo-limit':
      await confirmDeleteOf(page, COFFEE_ENTRY);
      await expect(body.getByText(LIMIT_SENTENCE)).toBeVisible();
      await expect(addTimeButton(page, 'Coffee House')).toHaveAttribute('aria-disabled', 'true');
      return;
    case 'transactions-undo-ended':
      // About four seconds left: the offer ends on its own and the web-first assertion waits for it.
      transactions.deleteRemainingMs = 4_000;
      await confirmDeleteOf(page, COFFEE_ENTRY);
      await expect(body.getByText(ENDED_ENTRY)).toBeVisible({ timeout: 10_000 });
      return;
  }
}

/** Deletes one line through the dialog and waits until its undo entry is offered; reads no countdown. */
async function confirmDeleteOf(page: Page, deleted: DeletedLine): Promise<void> {
  await deleteLineButton(page, deleted.line).first().click();
  await expect(deleteDialog(page)).toBeVisible();
  await confirmDeleteButton(page).click();
  await expect(undoButton(page, deleted.entry)).toBeVisible();
}

// ---------------------------------------------------------------------------------------------
// The ten axe states of #394 (G2 D10, R-W40). None installs the page clock (in Firefox an installed
// clock crashes the page under axe's frame scan): the date the dialog prefills is the real local date.
// ---------------------------------------------------------------------------------------------

const REGISTER_LINES = (): WireTransaction[] => [coffee(), rent(), salary(), oldEntry()];

/** The dialog states. Each asserts its own state on screen before axe runs, so none passes vacuously. */
async function reachSetBalanceState(page: Page, baseURL: string, state: SetBalanceState): Promise<void> {
  switch (state) {
    case 'set-balance-open': {
      await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await expect(dialog.getByText('Current balance: 1,250.00 EUR')).toBeVisible();
      await expect(newBalanceField(page)).toBeFocused();
      return;
    }
    case 'set-balance-adjustment-preview': {
      await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      await methodAdjustment(page).check();
      await expect(dialog.getByText(previewMessage('income', '250.00 EUR', '1,500.00 EUR'))).toBeVisible();
      return;
    }
    case 'set-balance-opening-owner': {
      // No transaction and no opening date: the dialog asks for the date too.
      await stubTransactionsPage(page, [], { account: emptyAccount(), balance: EMPTY_BALANCE, role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('980.00');
      await methodOpening(page).check();
      await expect(dialog.getByLabel(LABEL_OPENING_DATE, { exact: true })).toBeVisible();
      return;
    }
    case 'set-balance-opening-has-transactions': {
      await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await expect(dialog.getByText(OPENING_HAS_TRANSACTIONS_REASON)).toBeVisible();
      await expect(methodOpening(page)).toBeDisabled();
      return;
    }
    case 'set-balance-opening-member': {
      await stubTransactionsPage(page, [], { account: emptyAccount(), balance: EMPTY_BALANCE, role: 'member' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await expect(dialog.getByText(OPENING_OWNER_ONLY_REASON)).toBeVisible();
      await expect(methodOpening(page)).toBeDisabled();
      await expect(methodAdjustment(page)).toBeEnabled();
      return;
    }
    case 'set-balance-errors': {
      await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await submitSetBalance(page).click();
      await expect(dialog.getByText(FIELD_METHOD_MISSING)).toBeVisible();
      await expect(dialog.getByText(FIELD_BALANCE_EMPTY)).toBeVisible();
      await expect(newBalanceField(page)).toHaveAttribute('aria-invalid', 'true');
      return;
    }
    case 'set-balance-changed': {
      const { transactions } = await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      transactions.adjustOutcome = () => problem(409, { code: 'ledger.balance_changed' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      await methodAdjustment(page).check();
      await submitSetBalance(page).click();
      await expect(dialog.getByRole('alert')).toHaveText(BALANCE_CHANGED);
      return;
    }
  }
}

/** The four category states of #461 (G2 D8) and the three of #463. Each asserts its own state before axe runs. */
async function reachCategoryState(page: Page, baseURL: string, state: CategoryState): Promise<void> {
  const body = page.getByRole('main');
  switch (state) {
    case 'transactions-category-controls': {
      await stubTransactionsPage(page, [coffee()], { categories: billsList() });
      await openTransactions(page, baseURL);
      await page.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
      await page.getByLabel('Sub-category', { exact: true }).selectOption(ID_WATER);
      await expect(page.getByLabel('Sub-category', { exact: true })).toHaveValue(ID_WATER);
      return;
    }
    case 'transactions-category-lines': {
      await stubTransactionsPage(page, [adjustment(), coffee(), coffeeInBills({ id: ID_OLD }), rentWithWater()], {
        categories: billsList(),
      });
      await openTransactions(page, baseURL);
      // The line's own text: a text search over main would resolve the hidden <option> of the add
      // form's select, which Playwright's Firefox must never do.
      await expect(page.locator('li.transaction .transaction-category').filter({ hasText: UNCATEGORISED })).toBeVisible();
      await expect(page.locator('.subcategory-name')).toHaveText(['Water']);
      return;
    }
    case 'transactions-category-stale': {
      const stubs = await stubTransactionsPage(page, [rentWithWater()], { categories: billsList() });
      stubs.transactions.putOutcome = () => {
        stubs.categories.categories = [];
        return problem(409, { code: 'ledger.category_unavailable' });
      };
      await openTransactions(page, baseURL);
      await page.getByRole('button', { name: /^Edit Landlord, / }).click();
      const dialog = editDialog(page);
      await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
      await expect(dialog.getByText(CATEGORY_STALE)).toBeVisible();
      await expect(dialog.getByLabel('Category', { exact: true })).toBeFocused();
      return;
    }
    case 'transactions-categories-unavailable': {
      const stubs = await stubTransactionsPage(page, [coffeeInBills()]);
      stubs.categories.listOutcome = problem(500);
      await openTransactions(page, baseURL);
      await expect(body.getByText(CATEGORIES_UNAVAILABLE).first()).toBeVisible();
      return;
    }
    case 'transactions-favourites-add': {
      await stubTransactionsPage(page, [coffee()], { categories: favouritesList() });
      await openTransactions(page, baseURL);
      await page.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
      await page.getByLabel('Sub-category', { exact: true }).selectOption(ID_GAS);
      await expect(page.getByRole('button', { name: 'Favourite Bills', exact: true })).toHaveAttribute(
        'aria-pressed',
        'true',
      );
      await expect(page.getByRole('button', { name: 'Favourite gas, in Bills', exact: true })).toHaveAttribute(
        'aria-pressed',
        'false',
      );
      return;
    }
    case 'transactions-favourites-edit': {
      await stubTransactionsPage(page, [rentWithWater()], {
        categories: [
          seed(ID_BILLS, 'Bills', [sub(ID_GAS, 'gas'), marked(sub(ID_WATER, 'Water'))]),
          marked(seed(ID_TRAVEL_CATEGORY, 'Travel')),
        ],
      });
      await openTransactions(page, baseURL);
      await page.getByRole('button', { name: /^Edit Landlord, / }).click();
      const dialog = editDialog(page);
      await expect(dialog.getByRole('button', { name: 'Favourite Bills', exact: true })).toHaveAttribute(
        'aria-pressed',
        'false',
      );
      await expect(dialog.getByRole('button', { name: 'Favourite Water, in Bills', exact: true })).toHaveAttribute(
        'aria-pressed',
        'true',
      );
      return;
    }
    case 'transactions-favourite-gone': {
      const stubs = await stubTransactionsPage(page, [coffee()], { categories: billsList() });
      stubs.categories.writeOutcome = () => {
        stubs.categories.categories = stubs.categories.categories.filter((category) => category.id !== ID_BILLS);
        return categoryProblem(404);
      };
      await openTransactions(page, baseURL);
      await page.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
      await page.getByRole('button', { name: 'Favourite Bills', exact: true }).click();
      await expect(body.getByText(FAVOURITE_GONE)).toBeVisible();
      await expect(page.getByLabel('Category', { exact: true })).toBeFocused();
      return;
    }
  }
}

/** The page after an adjustment, the edit form of one, and its delete dialog and undo panel. */
async function reachAdjustmentState(
  page: Page,
  baseURL: string,
  state: AdjustmentState,
  hooks: ReachHooks,
): Promise<void> {
  const body = page.getByRole('main');
  switch (state) {
    case 'transactions-after-adjustment': {
      await stubTransactionsPage(page, REGISTER_LINES(), { role: 'owner' });
      await openTransactions(page, baseURL);
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      await methodAdjustment(page).check();
      await submitSetBalance(page).click();
      await expect(dialog).toHaveCount(0);
      await expect(page.locator('li.transaction').filter({ hasText: 'Balance adjustment' })).toBeVisible();
      await expect(body.getByText('Balance set to 1,500.00 EUR.')).toBeVisible();
      return;
    }
    case 'edit-adjustment': {
      await stubTransactionsPage(page, [adjustment(), coffee(), rent()], { role: 'owner' });
      await openTransactions(page, baseURL);
      await editButton(page, LABEL_ADJUSTMENT).click();
      const dialog = editAdjustmentDialog(page);
      await expect(dialog).toBeVisible();
      // An adjustment has no payee and no note: the form offers the date, the direction, the amount and the account.
      await expect(dialog.getByLabel('Payee', { exact: true })).toHaveCount(0);
      await expect(dialog.getByLabel('Note (optional)', { exact: true })).toHaveCount(0);
      return;
    }
    case 'delete-adjustment-undo': {
      // Real time, like the four undo states: the stubbed delete answer gives the offer its 60 s.
      await stubTransactionsPage(page, [adjustment(), coffee(), rent()], { role: 'owner' });
      await openTransactions(page, baseURL);
      await deleteLineButton(page, LABEL_ADJUSTMENT).click();
      await expect(deleteDialog(page)).toBeVisible();
      await expect(deleteDialog(page)).toContainText('Balance adjustment');
      // The first screen: the delete dialog. The caller scans it, then the undo panel is reached.
      await hooks.onFirstScreen?.();
      await confirmDeleteButton(page).click();
      await expect(undoButton(page, 'Balance adjustment')).toBeVisible();
      await expect(undoEntry(page, ID_ADJUSTMENT).getByRole('timer')).toBeVisible();
      await expect(undoEntry(page, ID_ADJUSTMENT)).toContainText('Balance adjustment');
      return;
    }
  }
}
