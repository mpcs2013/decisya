// The ledger accounts client (G2 D3). Hand-kept types and runtime parsers, guarded by the drift
// checks of D7. Every response is read as `unknown` and parsed; any unusable member fails the
// whole answer (fail closed). Amounts are bigint minor units; the one bigint to number
// conversion happens in toWireAmount. No module-level state: nothing is cached.

import { apiFetch, type ApiFetchLike } from './bff';
import { exponentOf } from '../money/currencies';
import { fromWireAmount, toWireAmount } from '../money/minor-units';

// Key lists of ledger.json's schemas. The parsers read members through them and the drift test
// compares them with the document.
export const WIRE_ACCOUNT_KEYS = [
  'id',
  'name',
  'currency',
  'openingBalance',
  'openingDate',
  'balance',
  'currencyLocked',
  'openingDateDaysAhead',
] as const;
export const WIRE_ACCOUNT_LIST_KEYS = ['accounts', 'usage'] as const;
export const WIRE_USAGE_KEYS = ['used', 'limit'] as const;
export const WIRE_MONEY_KEYS = ['amountMinor', 'currency'] as const;
export const WIRE_CREATE_KEYS = ['name', 'currency', 'openingBalance', 'openingDate'] as const;
export const WIRE_CREATE_REQUIRED_KEYS = ['name', 'currency'] as const;
export const WIRE_RENAME_KEYS = ['name'] as const;
// Both members are required: a correction always restates the pair (null and null clears).
export const WIRE_CORRECT_KEYS = ['openingBalance', 'openingDate'] as const;
export const LIMIT_REACHED_CODE = 'ledger.account_limit_reached';
export const OPENING_DATE_TOO_FAR_CODE = 'ledger.opening_date_too_far_ahead';
export const OPENING_BALANCE_UNCHANGED_CODE = 'ledger.opening_balance_unchanged';
export const HAS_TRANSACTIONS_CODE = 'ledger.account_has_transactions';

/** Wire shapes, exactly ledger.json's schemas. */
export interface WireMoney {
  readonly amountMinor: number;
  readonly currency: string;
}
export interface WireAccount {
  readonly id: string;
  readonly name: string;
  readonly currency: string;
  readonly openingBalance: WireMoney;
  readonly openingDate: string | null;
  readonly balance: WireMoney;
  readonly currencyLocked: boolean;
  readonly openingDateDaysAhead: number | null;
}
export interface WireAccountList {
  readonly accounts: readonly WireAccount[];
  readonly usage: { readonly used: number; readonly limit: number | null };
}
export interface WireCreateAccountRequest {
  readonly name: string;
  readonly currency: string;
  readonly openingBalance?: WireMoney;
  readonly openingDate?: string;
}
export interface WireRenameAccountRequest {
  readonly name: string;
}
export interface WireCorrectOpeningBalanceRequest {
  readonly openingBalance: WireMoney | null;
  readonly openingDate: string | null;
}

/** Client model: amounts are bigint minor units. */
export interface Money {
  readonly minor: bigint;
  readonly currency: string;
}
export interface Account {
  readonly id: string;
  readonly name: string;
  readonly currency: string;
  readonly openingBalance: Money;
  readonly openingDate: string | null;
  readonly balance: Money;
  /** The wire's currencyLocked: true when the account holds a transaction. */
  readonly holdsTransaction: boolean;
  /** The server's count of whole days ahead, shown as it is; null when none. */
  readonly openingDateDaysAhead: number | null;
}
export interface AccountList {
  readonly accounts: readonly Account[];
  readonly used: number;
  readonly limit: number | null;
}

export type LedgerFailure =
  | { readonly kind: 'session-ended' }
  | { readonly kind: 'forbidden' }
  | { readonly kind: 'rate-limited' }
  | { readonly kind: 'failed' };

export type ListResult = { readonly kind: 'ok'; readonly list: AccountList } | LedgerFailure;
export type CreateResult =
  | { readonly kind: 'created'; readonly account: Account }
  | { readonly kind: 'invalid' }
  | { readonly kind: 'limit-reached'; readonly limit: number | null }
  | { readonly kind: 'date-too-far'; readonly maxDaysAhead: number | null }
  | LedgerFailure;
export type RenameResult =
  | { readonly kind: 'renamed'; readonly account: Account }
  | { readonly kind: 'invalid' }
  | { readonly kind: 'not-found' }
  | LedgerFailure;
export type CorrectResult =
  | { readonly kind: 'corrected'; readonly account: Account }
  | { readonly kind: 'invalid' }
  | { readonly kind: 'date-too-far'; readonly maxDaysAhead: number | null }
  | { readonly kind: 'unchanged' }
  | { readonly kind: 'has-transactions' }
  | { readonly kind: 'not-found' }
  | LedgerFailure;
export type DeleteResult =
  | { readonly kind: 'deleted' }
  | { readonly kind: 'has-transactions' }
  | { readonly kind: 'not-found' }
  | LedgerFailure;

export interface CreateAccountInput {
  /** Sent exactly as typed; the server trims and decides. */
  readonly name: string;
  readonly currency: string;
  readonly opening: { readonly minor: bigint; readonly date: string } | null;
}

export interface LedgerDeps {
  readonly fetch: ApiFetchLike;
  readonly onForbidden?: () => void;
}

const defaultDeps: LedgerDeps = { fetch: apiFetch };
const REQUEST_TIMEOUT_MS = 15_000;
const ACCOUNTS_PATH = '/api/ledger/accounts';
const CANONICAL_UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const CALENDAR_DATE = /^[0-9]{4}-[0-9]{2}-[0-9]{2}$/;

const FAILED: LedgerFailure = { kind: 'failed' };

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function hasKeys(body: Record<string, unknown>, keys: readonly string[]): boolean {
  return keys.every((key) => Object.hasOwn(body, key));
}

function isCount(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;
}

/** A whole count of at least one; the only form the server's day count takes when it is present. */
function isDaysAhead(value: unknown): value is number {
  return isCount(value) && value >= 1;
}

function parseMoney(body: unknown): Money | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_MONEY_KEYS)) {
    return null;
  }
  const minor = fromWireAmount(body.amountMinor);
  const currency = body.currency;
  if (minor === null || typeof currency !== 'string' || exponentOf(currency) === null) {
    return null;
  }
  return { minor, currency };
}

/** Builds the account member by member from checked values; nothing is spread or merged. */
export function parseAccount(body: unknown): Account | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_ACCOUNT_KEYS)) {
    return null;
  }
  const { id, name, currency, openingDate, currencyLocked, openingDateDaysAhead } = body;
  if (typeof id !== 'string' || !CANONICAL_UUID.test(id) || typeof name !== 'string') {
    return null;
  }
  if (typeof currency !== 'string' || exponentOf(currency) === null) {
    return null;
  }
  if (typeof currencyLocked !== 'boolean') {
    return null;
  }
  if (openingDate !== null && (typeof openingDate !== 'string' || !CALENDAR_DATE.test(openingDate))) {
    return null;
  }
  // Present, and either null or a whole count of at least one; anything else fails the answer.
  const daysAhead = openingDateDaysAhead === null || isDaysAhead(openingDateDaysAhead) ? openingDateDaysAhead : undefined;
  if (daysAhead === undefined) {
    return null;
  }
  const openingBalance = parseMoney(body.openingBalance);
  const balance = parseMoney(body.balance);
  if (openingBalance === null || balance === null) {
    return null;
  }
  if (openingBalance.currency !== currency || balance.currency !== currency) {
    return null;
  }
  return {
    id,
    name,
    currency,
    openingBalance,
    openingDate,
    balance,
    holdsTransaction: currencyLocked,
    openingDateDaysAhead: daysAhead,
  };
}

export function parseAccountList(body: unknown): AccountList | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_ACCOUNT_LIST_KEYS)) {
    return null;
  }
  const { accounts: rawAccounts, usage } = body;
  if (!Array.isArray(rawAccounts) || !isRecord(usage) || !hasKeys(usage, WIRE_USAGE_KEYS)) {
    return null;
  }
  const accounts: Account[] = [];
  for (const raw of rawAccounts as unknown[]) {
    const account = parseAccount(raw);
    if (account === null) {
      return null;
    }
    accounts.push(account);
  }
  const used = usage.used;
  const cap = usage.limit;
  if (!isCount(used) || !(cap === null || isCount(cap))) {
    return null;
  }
  return { accounts, used, limit: cap };
}

/** A conflict body: the cap when the code is the refusal at the cap; 'other' for any other conflict. */
export function parseLimitRefusal(body: unknown): { readonly limit: number | null } | 'other' {
  if (!isRecord(body) || body.code !== LIMIT_REACHED_CODE) {
    return 'other';
  }
  const cap = body.limit;
  return { limit: isCount(cap) ? cap : null };
}

/** A 400 body: the server's number when the code is the date refusal (null when unusable); 'other' otherwise. */
export function parseOpeningDateRefusal(body: unknown): { readonly maxDaysAhead: number | null } | 'other' {
  if (!isRecord(body) || body.code !== OPENING_DATE_TOO_FAR_CODE) {
    return 'other';
  }
  const days = body.maxDaysAhead;
  return { maxDaysAhead: isDaysAhead(days) ? days : null };
}

function failureOf(status: number): LedgerFailure {
  if (status === 401) {
    return { kind: 'session-ended' };
  }
  if (status === 403) {
    return { kind: 'forbidden' };
  }
  if (status === 429) {
    return { kind: 'rate-limited' };
  }
  return FAILED;
}

async function readJson(response: Response): Promise<unknown> {
  try {
    return (await response.json()) as unknown;
  } catch {
    return undefined;
  }
}

function jsonRequest(method: 'POST' | 'PUT', payload: unknown): RequestInit {
  return {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
    signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
  };
}

export async function listAccounts(deps: LedgerDeps = defaultDeps): Promise<ListResult> {
  try {
    const response = await deps.fetch(
      ACCOUNTS_PATH,
      { method: 'GET', signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS) },
      deps.onForbidden,
    );
    if (response.status !== 200) {
      return failureOf(response.status);
    }
    const list = parseAccountList(await readJson(response));
    return list === null ? FAILED : { kind: 'ok', list };
  } catch {
    return FAILED;
  }
}

function createPayload(input: CreateAccountInput): WireCreateAccountRequest {
  if (input.opening === null) {
    return { name: input.name, currency: input.currency };
  }
  return {
    name: input.name,
    currency: input.currency,
    openingBalance: { amountMinor: toWireAmount(input.opening.minor), currency: input.currency },
    openingDate: input.opening.date,
  };
}

export async function createAccount(
  input: CreateAccountInput,
  deps: LedgerDeps = defaultDeps,
): Promise<CreateResult> {
  try {
    const response = await deps.fetch(
      ACCOUNTS_PATH,
      jsonRequest('POST', createPayload(input)),
      deps.onForbidden,
    );
    if (response.status === 201) {
      const account = parseAccount(await readJson(response));
      return account === null ? FAILED : { kind: 'created', account };
    }
    if (response.status === 400) {
      const refusal = parseOpeningDateRefusal(await readJson(response));
      return refusal === 'other' ? { kind: 'invalid' } : { kind: 'date-too-far', maxDaysAhead: refusal.maxDaysAhead };
    }
    if (response.status === 409) {
      const refusal = parseLimitRefusal(await readJson(response));
      return refusal === 'other' ? FAILED : { kind: 'limit-reached', limit: refusal.limit };
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

export async function renameAccount(
  accountId: string,
  name: string,
  deps: LedgerDeps = defaultDeps,
): Promise<RenameResult> {
  // Ids only come from a parsed list; anything else never reaches a path.
  if (!CANONICAL_UUID.test(accountId)) {
    return FAILED;
  }
  const payload: WireRenameAccountRequest = { name };
  try {
    const response = await deps.fetch(
      `${ACCOUNTS_PATH}/${encodeURIComponent(accountId)}/name`,
      jsonRequest('PUT', payload),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const account = parseAccount(await readJson(response));
      return account === null ? FAILED : { kind: 'renamed', account };
    }
    if (response.status === 400) {
      return { kind: 'invalid' };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

function isHasTransactions(body: unknown): boolean {
  return isRecord(body) && body.code === HAS_TRANSACTIONS_CODE;
}

/**
 * Restates the opening balance and date of an account that holds no transaction. Both members are
 * always sent: null and null clears. The amount is in the account's own currency (the caller's).
 */
export async function correctOpeningBalance(
  accountId: string,
  opening: { readonly minor: bigint; readonly currency: string; readonly date: string } | null,
  deps: LedgerDeps = defaultDeps,
): Promise<CorrectResult> {
  if (!CANONICAL_UUID.test(accountId)) {
    return FAILED;
  }
  try {
    const payload: WireCorrectOpeningBalanceRequest =
      opening === null
        ? { openingBalance: null, openingDate: null }
        : {
            openingBalance: { amountMinor: toWireAmount(opening.minor), currency: opening.currency },
            openingDate: opening.date,
          };
    const response = await deps.fetch(
      `${ACCOUNTS_PATH}/${encodeURIComponent(accountId)}/opening-balance`,
      jsonRequest('PUT', payload),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const account = parseAccount(await readJson(response));
      return account === null ? FAILED : { kind: 'corrected', account };
    }
    if (response.status === 400) {
      const body = await readJson(response);
      const refusal = parseOpeningDateRefusal(body);
      if (refusal !== 'other') {
        return { kind: 'date-too-far', maxDaysAhead: refusal.maxDaysAhead };
      }
      return isRecord(body) && body.code === OPENING_BALANCE_UNCHANGED_CODE
        ? { kind: 'unchanged' }
        : { kind: 'invalid' };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    if (response.status === 409) {
      return isHasTransactions(await readJson(response)) ? { kind: 'has-transactions' } : FAILED;
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

// ---------------------------------------------------------------------------------------------
// The transactions client (#417 D3). The same rules as above: fixed paths, apiFetch, an explicit
// JSON content type, a timeout, every answer read as unknown, fail closed, no module state.
// ---------------------------------------------------------------------------------------------

// Key lists of ledger.json's schemas; the drift test compares them with the document.
export const WIRE_TRANSACTION_KEYS = [
  'id',
  'accountId',
  'date',
  'direction',
  'kind',
  'amount',
  'payee',
  'note',
  'createdBy',
  'lastEditedBy',
  'version',
  'categoryId',
  'subcategoryId',
] as const;
export const WIRE_TRANSACTION_ITEM_KEYS = [...WIRE_TRANSACTION_KEYS, 'balanceAfter'] as const;
export const WIRE_TRANSACTION_PAGE_KEYS = ['items', 'balance', 'pageSize', 'nextCursor'] as const;
export const WIRE_DELETION_KEYS = [
  'transactionId',
  'undoUntil',
  'undoRemainingMilliseconds',
  'extensionsLeft',
] as const;
export const WIRE_CREATE_TRANSACTION_KEYS = [
  'accountId',
  'date',
  'direction',
  'amount',
  'payee',
  'note',
  'categoryId',
  'subcategoryId',
] as const;
export const WIRE_CREATE_TRANSACTION_REQUIRED_KEYS = [
  'accountId',
  'date',
  'direction',
  'amount',
  'payee',
] as const;
export const WIRE_EDIT_TRANSACTION_KEYS = [
  'version',
  'accountId',
  'date',
  'direction',
  'amount',
  'payee',
  'note',
  // Required and nullable: an edit always restates the choice (#460 D9).
  'categoryId',
  'subcategoryId',
] as const;
// The closed set of a transaction's kind (#394 Q2 C): the wire enum of ledger.json, nothing else.
export const TRANSACTION_KINDS = ['ordinary', 'balanceAdjustment'] as const;
export type TransactionKind = (typeof TRANSACTION_KINDS)[number];
export const WIRE_CREATE_BALANCE_ADJUSTMENT_KEYS = ['newBalance', 'expectedBalance'] as const;
export const WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS = ['version', 'accountId', 'date', 'direction', 'amount'] as const;
export const WIRE_BALANCE_ADJUSTMENT_KEYS = ['transaction', 'balance'] as const;
/** The register's query enum; the page offers exactly these sizes. */
export const TRANSACTION_PAGE_SIZES = [10, 50, 100] as const;
export type TransactionPageSize = (typeof TRANSACTION_PAGE_SIZES)[number];
export const DEFAULT_TRANSACTION_PAGE_SIZE: TransactionPageSize = 50;
/** The cursor's contract pattern and maximum length. */
export const CURSOR_PATTERN = /^[A-Za-z0-9_-]{1,96}$/;
export const CONFIRM_HEADER = 'Decisya-Confirm';
export const CONFIRM_DELETE_VALUE = 'delete';
/** Only the codes the client branches on. */
export const TRANSACTION_CODES = {
  currencyMismatch: 'ledger.currency_mismatch',
  confirmationRequired: 'ledger.confirmation_required',
  transactionChanged: 'ledger.transaction_changed',
  transactionUnchanged: 'ledger.transaction_unchanged',
  balanceOutOfRange: 'ledger.balance_out_of_range',
  undoExpired: 'ledger.undo_expired',
  undoExtensionLimit: 'ledger.undo_extension_limit',
  cursorInvalid: 'ledger.cursor_invalid',
  balanceChanged: 'ledger.balance_changed',
  balanceUnchanged: 'ledger.balance_unchanged',
  adjustmentOutOfRange: 'ledger.adjustment_out_of_range',
  transactionKindMismatch: 'ledger.transaction_kind_mismatch',
} as const;

export type Direction = 'income' | 'spending';
export type WireActor = 'you' | 'member' | 'formerMember';

export interface WireCreateTransactionRequest {
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: WireMoney;
  readonly payee: string;
  readonly note: string | null;
  readonly categoryId?: string | null;
  readonly subcategoryId?: string | null;
}
export interface WireEditTransactionRequest extends WireCreateTransactionRequest {
  readonly version: string;
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}
export interface WireCreateBalanceAdjustmentRequest {
  readonly newBalance: WireMoney;
  readonly expectedBalance: WireMoney;
}
export interface WireEditBalanceAdjustmentRequest {
  readonly version: string;
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: WireMoney;
}
/** payee and note are null exactly when kind is balanceAdjustment (ledger.json, the response conditional). */
export interface WireTransaction {
  readonly id: string;
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly kind: TransactionKind;
  readonly amount: WireMoney;
  readonly payee: string | null;
  readonly note: string | null;
  readonly createdBy: WireActor;
  readonly lastEditedBy: WireActor;
  readonly version: string;
  /** The effective category: the sub-category's parent when there is a sub-category. */
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}
export interface WireBalanceAdjustment {
  readonly transaction: WireTransaction;
  readonly balance: WireMoney;
}
export interface WireTransactionListItem extends WireTransaction {
  readonly balanceAfter: WireMoney;
}
export interface WireTransactionPage {
  readonly items: readonly WireTransactionListItem[];
  readonly balance: WireMoney;
  readonly pageSize: number;
  readonly nextCursor: string | null;
}
export interface WireTransactionDeletion {
  readonly transactionId: string;
  readonly undoUntil: string;
  readonly undoRemainingMilliseconds: number;
  readonly extensionsLeft: number;
}

// The category schemas of ledger.json (#460): wire types and key lists. The client functions and
// parsers of the categories screens (#461) are at the end of this file.

/** The category codes the client branches on. */
export const CATEGORY_CODES = {
  nameInvalid: 'ledger.category_name_invalid',
  nameInUse: 'ledger.category_name_in_use',
  categoryLimitReached: 'ledger.category_limit_reached',
  subcategoryLimitReached: 'ledger.subcategory_limit_reached',
  unchanged: 'ledger.category_unchanged',
  unavailable: 'ledger.category_unavailable',
  starterSetUnavailable: 'ledger.starter_set_unavailable',
} as const;

export const WIRE_CATEGORY_NAME_KEYS = ['name'] as const;
export const WIRE_MOVE_SUBCATEGORY_KEYS = ['categoryId'] as const;
export const WIRE_CATEGORY_USAGE_KEYS = ['used', 'limit'] as const;
export const WIRE_SUBCATEGORY_KEYS = ['id', 'categoryId', 'name', 'transactionCount', 'favourite'] as const;
export const WIRE_CATEGORY_KEYS = [
  'id',
  'name',
  'transactionCount',
  'subcategories',
  'subcategoryUsage',
  'favourite',
] as const;
export const WIRE_CATEGORY_LIST_KEYS = ['categories', 'usage', 'starterSet'] as const;

// The starter set (#462). Its names are server data: the client keeps no copy of any of them.
export const WIRE_ACCEPT_STARTER_SET_KEYS = ['language'] as const;
export const WIRE_STARTER_SET_LANGUAGE_KEYS = ['language', 'categories'] as const;
export const WIRE_STARTER_CATEGORY_KEYS = ['name', 'subcategories'] as const;
/** The closed set of the wire, in the order of the list answer. "pt" is European Portuguese. */
export const STARTER_SET_LANGUAGES = ['en', 'de', 'fr', 'pt'] as const;
export type StarterSetLanguage = (typeof STARTER_SET_LANGUAGES)[number];

export interface WireStarterCategory {
  readonly name: string;
  readonly subcategories: readonly string[];
}
export interface WireStarterSetLanguage {
  readonly language: StarterSetLanguage;
  readonly categories: readonly WireStarterCategory[];
}
export interface WireAcceptStarterSetRequest {
  readonly language: StarterSetLanguage;
}

export interface WireCategoryNameRequest {
  readonly name: string;
}
export interface WireMoveSubcategoryRequest {
  readonly categoryId: string;
}
export interface WireCategoryUsage {
  readonly used: number;
  readonly limit: number | null;
}
export interface WireSubcategory {
  readonly id: string;
  readonly categoryId: string;
  readonly name: string;
  readonly transactionCount: number;
  /** The caller's own mark (#463); it says nothing about another person. */
  readonly favourite: boolean;
}
export interface WireCategory {
  readonly id: string;
  readonly name: string;
  readonly transactionCount: number;
  readonly subcategories: readonly WireSubcategory[];
  readonly subcategoryUsage: WireCategoryUsage;
  readonly favourite: boolean;
}
export interface WireCategoryList {
  readonly categories: readonly WireCategory[];
  readonly usage: WireCategoryUsage;
  /** Null unless the offer of the starter set is open. */
  readonly starterSet: readonly WireStarterSetLanguage[] | null;
}

/**
 * Client model: the amount is positive and the direction gives the sign; no actor members (Q2 B).
 * The kind decides the rest: an ordinary transaction has a payee, a balance adjustment has neither
 * a payee nor a note (A16). Code branches on kind, never on the payee text.
 */
interface TransactionCommon {
  readonly id: string;
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: Money;
  readonly version: string;
  /** The stored choice. A sub-category never comes without its category. */
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}
export type Transaction =
  | (TransactionCommon & { readonly kind: 'ordinary'; readonly payee: string; readonly note: string | null })
  | (TransactionCommon & { readonly kind: 'balanceAdjustment'; readonly payee: null; readonly note: null });
export type TransactionLine = Transaction & { readonly balanceAfter: Money };
export interface TransactionPage {
  readonly items: readonly TransactionLine[];
  readonly balance: Money;
  readonly pageSize: TransactionPageSize;
  readonly nextCursor: string | null;
}
/** The answer to a delete or an extension. undoUntil is not kept (D4). */
export interface Deletion {
  readonly transactionId: string;
  readonly remainingMs: number;
  readonly extensionsLeft: number;
}

export interface TransactionInput {
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: Money;
  readonly payee: string;
  readonly note: string | null;
  /** The choice to store; an edit passes the one that was read, so it is never dropped. */
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}

/** The edit of a balance adjustment: no payee and no note exist for it. */
export interface AdjustmentEditInput {
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: Money;
}

export type ListTransactionsResult =
  | { readonly kind: 'ok'; readonly page: TransactionPage }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'cursor-invalid' }
  | LedgerFailure;
export type GetTransactionResult =
  | { readonly kind: 'ok'; readonly transaction: Transaction }
  | { readonly kind: 'not-found' }
  | LedgerFailure;
type WriteRefusal =
  | { readonly kind: 'invalid' }
  | { readonly kind: 'currency-mismatch' }
  | { readonly kind: 'balance-out-of-range' }
  /** The chosen category or sub-category is deleted, moved or unknown (#461). */
  | { readonly kind: 'category-unavailable' }
  | { readonly kind: 'not-found' };
export type CreateTransactionResult =
  | { readonly kind: 'created'; readonly transaction: Transaction }
  | WriteRefusal
  | LedgerFailure;
export type EditTransactionResult =
  | { readonly kind: 'saved'; readonly transaction: Transaction }
  | WriteRefusal
  | { readonly kind: 'changed' }
  | { readonly kind: 'unchanged' }
  | { readonly kind: 'kind-mismatch' }
  | LedgerFailure;
export type CreateBalanceAdjustmentResult =
  | { readonly kind: 'adjusted'; readonly transaction: Transaction; readonly balance: Money }
  | WriteRefusal
  | { readonly kind: 'balance-changed' }
  | { readonly kind: 'balance-unchanged' }
  | { readonly kind: 'adjustment-out-of-range' }
  | LedgerFailure;
export type DeleteTransactionResult =
  | { readonly kind: 'deleted'; readonly deletion: Deletion }
  | { readonly kind: 'not-confirmed' }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'changed' }
  | { readonly kind: 'balance-out-of-range' }
  | LedgerFailure;
export type UndoResult =
  | { readonly kind: 'restored'; readonly transaction: Transaction }
  | { readonly kind: 'expired' }
  | { readonly kind: 'not-found' }
  | { readonly kind: 'balance-out-of-range' }
  | LedgerFailure;
export type ExtendResult =
  | { readonly kind: 'extended'; readonly deletion: Deletion }
  | { readonly kind: 'expired' }
  | { readonly kind: 'limit' }
  | { readonly kind: 'not-found' }
  | LedgerFailure;

const VERSION_PATTERN = /^[1-9][0-9]{0,15}$/;
const DIRECTIONS: readonly string[] = ['income', 'spending'];
const TRANSACTIONS_PATH = '/api/ledger/transactions';

function isDirection(value: unknown): value is Direction {
  return typeof value === 'string' && DIRECTIONS.includes(value);
}

/** True for a lower-case canonical UUID: the only form of an id that reaches a path. */
export function isCanonicalId(value: unknown): value is string {
  return typeof value === 'string' && CANONICAL_UUID.test(value);
}

/** The code of a problem body: the only member of an error answer the client reads. */
function codeOf(body: unknown): string | null {
  return isRecord(body) && typeof body.code === 'string' ? body.code : null;
}

/** A body member that is a string or null; undefined for anything else. */
function stringOrNull(value: unknown): string | null | undefined {
  if (value === null) {
    return null;
  }
  return typeof value === 'string' ? value : undefined;
}

/** A body member that is a canonical id or null; undefined for anything else. */
function idOrNull(value: unknown): string | null | undefined {
  if (value === null) {
    return null;
  }
  return isCanonicalId(value) ? value : undefined;
}

function isTransactionKind(value: unknown): value is TransactionKind {
  return typeof value === 'string' && (TRANSACTION_KINDS as readonly string[]).includes(value);
}

/**
 * The kind decides what payee and note must be (R-W37): an ordinary line has a string payee, a
 * balance adjustment has neither. Anything else fails the whole answer, so a page with one bad line
 * fails closed.
 */
function parseTransactionMembers(body: Record<string, unknown>): Transaction | null {
  const { id, accountId, date, direction, kind, payee, version } = body;
  if (!isCanonicalId(id) || !isCanonicalId(accountId)) {
    return null;
  }
  if (typeof date !== 'string' || !CALENDAR_DATE.test(date) || !isDirection(direction)) {
    return null;
  }
  if (!isTransactionKind(kind)) {
    return null;
  }
  const note = stringOrNull(body.note);
  if (note === undefined) {
    return null;
  }
  const categoryId = idOrNull(body.categoryId);
  const subcategoryId = idOrNull(body.subcategoryId);
  if (categoryId === undefined || subcategoryId === undefined) {
    return null;
  }
  if (subcategoryId !== null && categoryId === null) {
    return null;
  }
  if (typeof version !== 'string' || !VERSION_PATTERN.test(version)) {
    return null;
  }
  const amount = parseMoney(body.amount);
  // An amount is unsigned and at least one minor unit; the direction gives the sign.
  if (amount === null || amount.minor < 1n) {
    return null;
  }
  const common = { id, accountId, date, direction, amount, version, categoryId, subcategoryId };
  if (kind === 'ordinary') {
    return typeof payee === 'string' ? { ...common, kind, payee, note } : null;
  }
  return payee === null && note === null ? { ...common, kind, payee: null, note: null } : null;
}

/**
 * One transaction. createdBy and lastEditedBy must be present and are dropped (Q2 B: nothing of
 * them is shown until EP-21); unknown members are ignored.
 */
export function parseTransaction(body: unknown): Transaction | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_TRANSACTION_KEYS)) {
    return null;
  }
  return parseTransactionMembers(body);
}

function parseTransactionLine(
  body: unknown,
  accountId: string,
  currency: string,
): TransactionLine | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_TRANSACTION_ITEM_KEYS)) {
    return null;
  }
  const transaction = parseTransactionMembers(body);
  const balanceAfter = parseMoney(body.balanceAfter);
  if (transaction === null || balanceAfter === null) {
    return null;
  }
  if (transaction.accountId !== accountId) {
    return null;
  }
  if (transaction.amount.currency !== currency || balanceAfter.currency !== currency) {
    return null;
  }
  return { ...transaction, balanceAfter };
}

/** One register page of the requested account at the requested size; anything else fails it. */
export function parseTransactionPage(
  body: unknown,
  accountId: string,
  pageSize: TransactionPageSize,
): TransactionPage | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_TRANSACTION_PAGE_KEYS)) {
    return null;
  }
  const rawItems = body.items;
  const nextCursor = stringOrNull(body.nextCursor);
  const balance = parseMoney(body.balance);
  if (balance === null || !Array.isArray(rawItems) || body.pageSize !== pageSize) {
    return null;
  }
  if (nextCursor === undefined || (nextCursor !== null && !CURSOR_PATTERN.test(nextCursor))) {
    return null;
  }
  const items: TransactionLine[] = [];
  for (const raw of rawItems as unknown[]) {
    const line = parseTransactionLine(raw, accountId, balance.currency);
    if (line === null) {
      return null;
    }
    items.push(line);
  }
  return { items, balance, pageSize, nextCursor };
}

/**
 * A deletion or extension answer. It must be about the transaction that was asked for (T417-10):
 * another id fails the answer. undoUntil must be present and is dropped.
 */
export function parseDeletion(body: unknown, requestedId: string): Deletion | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_DELETION_KEYS)) {
    return null;
  }
  const { transactionId, undoUntil, undoRemainingMilliseconds, extensionsLeft } = body;
  if (!isCanonicalId(transactionId) || transactionId !== requestedId) {
    return null;
  }
  if (typeof undoUntil !== 'string') {
    return null;
  }
  if (!isCount(undoRemainingMilliseconds) || !isCount(extensionsLeft)) {
    return null;
  }
  return { transactionId, remainingMs: undoRemainingMilliseconds, extensionsLeft };
}

function transactionPayload(input: TransactionInput): WireCreateTransactionRequest {
  return {
    accountId: input.accountId,
    date: input.date,
    direction: input.direction,
    amount: { amountMinor: toWireAmount(input.amount.minor), currency: input.amount.currency },
    payee: input.payee,
    // Blank after trimming is null; anything else goes exactly as typed.
    note: input.note !== null && input.note.trim() === '' ? null : input.note,
    // Optional on a create: an absent member stores no choice. The edit restates both below.
    ...(input.categoryId === null ? {} : { categoryId: input.categoryId }),
    ...(input.subcategoryId === null ? {} : { subcategoryId: input.subcategoryId }),
  };
}

function bodylessRequest(method: 'GET' | 'POST' | 'PUT' | 'DELETE', headers?: Record<string, string>): RequestInit {
  return { method, ...(headers === undefined ? {} : { headers }), signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS) };
}

/** The outcome of a refused create or edit that both share. */
function writeRefusal(status: number, code: string | null): WriteRefusal | LedgerFailure {
  if (status === 400) {
    return code === TRANSACTION_CODES.currencyMismatch ? { kind: 'currency-mismatch' } : { kind: 'invalid' };
  }
  if (status === 404) {
    return { kind: 'not-found' };
  }
  if (status === 409 && code === TRANSACTION_CODES.balanceOutOfRange) {
    return { kind: 'balance-out-of-range' };
  }
  if (status === 409 && code === CATEGORY_CODES.unavailable) {
    return { kind: 'category-unavailable' };
  }
  return failureOf(status);
}

/** The status of a problem answer whose code decides the outcome. */
function needsCode(status: number): boolean {
  return status === 400 || status === 409;
}

export async function listTransactions(
  accountId: string,
  pageSize: TransactionPageSize,
  cursor: string | null,
  deps: LedgerDeps = defaultDeps,
): Promise<ListTransactionsResult> {
  if (!CANONICAL_UUID.test(accountId)) {
    return FAILED;
  }
  if (cursor !== null && !CURSOR_PATTERN.test(cursor)) {
    return { kind: 'cursor-invalid' };
  }
  const query = `pageSize=${String(pageSize)}${cursor === null ? '' : `&cursor=${encodeURIComponent(cursor)}`}`;
  try {
    const response = await deps.fetch(
      `${ACCOUNTS_PATH}/${encodeURIComponent(accountId)}/transactions?${query}`,
      bodylessRequest('GET'),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const page = parseTransactionPage(await readJson(response), accountId, pageSize);
      return page === null ? FAILED : { kind: 'ok', page };
    }
    if (response.status === 400) {
      return codeOf(await readJson(response)) === TRANSACTION_CODES.cursorInvalid
        ? { kind: 'cursor-invalid' }
        : FAILED;
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

export async function getTransaction(
  transactionId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<GetTransactionResult> {
  if (!CANONICAL_UUID.test(transactionId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}`,
      bodylessRequest('GET'),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const transaction = parseTransaction(await readJson(response));
      return transaction === null || transaction.id !== transactionId
        ? FAILED
        : { kind: 'ok', transaction };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

export async function createTransaction(
  input: TransactionInput,
  deps: LedgerDeps = defaultDeps,
): Promise<CreateTransactionResult> {
  if (!CANONICAL_UUID.test(input.accountId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      TRANSACTIONS_PATH,
      jsonRequest('POST', transactionPayload(input)),
      deps.onForbidden,
    );
    if (response.status === 201) {
      const transaction = parseTransaction(await readJson(response));
      return transaction === null || transaction.accountId !== input.accountId
        ? FAILED
        : { kind: 'created', transaction };
    }
    const code = needsCode(response.status) ? codeOf(await readJson(response)) : null;
    return writeRefusal(response.status, code);
  } catch {
    return FAILED;
  }
}

/**
 * The one edit call of both kinds: the path and the payload differ, the answer rules do not. The
 * answer must be the transaction asked for, on the account it was sent to, and of the kind of the
 * route that was used (the answer is about what was asked, T417-10).
 */
async function sendEdit(
  path: string,
  makePayload: () => WireEditTransactionRequest | WireEditBalanceAdjustmentRequest,
  transactionId: string,
  accountId: string,
  expectedKind: TransactionKind,
  deps: LedgerDeps,
): Promise<EditTransactionResult> {
  try {
    const response = await deps.fetch(path, jsonRequest('PUT', makePayload()), deps.onForbidden);
    if (response.status === 200) {
      const transaction = parseTransaction(await readJson(response));
      return transaction === null ||
        transaction.id !== transactionId ||
        transaction.accountId !== accountId ||
        transaction.kind !== expectedKind
        ? FAILED
        : { kind: 'saved', transaction };
    }
    const code = needsCode(response.status) ? codeOf(await readJson(response)) : null;
    if (response.status === 409 && code === TRANSACTION_CODES.transactionChanged) {
      return { kind: 'changed' };
    }
    if (response.status === 409 && code === TRANSACTION_CODES.transactionUnchanged) {
      return { kind: 'unchanged' };
    }
    if (response.status === 409 && code === TRANSACTION_CODES.transactionKindMismatch) {
      return { kind: 'kind-mismatch' };
    }
    return writeRefusal(response.status, code);
  } catch {
    return FAILED;
  }
}

/** Sends the version exactly as received; the destination account id in the input moves the line. */
export async function editTransaction(
  transactionId: string,
  version: string,
  input: TransactionInput,
  deps: LedgerDeps = defaultDeps,
): Promise<EditTransactionResult> {
  if (!CANONICAL_UUID.test(transactionId) || !CANONICAL_UUID.test(input.accountId)) {
    return FAILED;
  }
  return sendEdit(
    `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}`,
    () => ({
      ...transactionPayload(input),
      categoryId: input.categoryId,
      subcategoryId: input.subcategoryId,
      version,
    }),
    transactionId,
    input.accountId,
    'ordinary',
    deps,
  );
}

/**
 * The edit of a balance adjustment (A17): its own route, and exactly five members. No payee, no
 * note and no kind are ever sent; the kind is fixed for life.
 */
export async function editBalanceAdjustment(
  transactionId: string,
  version: string,
  input: AdjustmentEditInput,
  deps: LedgerDeps = defaultDeps,
): Promise<EditTransactionResult> {
  if (!CANONICAL_UUID.test(transactionId) || !CANONICAL_UUID.test(input.accountId)) {
    return FAILED;
  }
  return sendEdit(
    `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}/balance-adjustment`,
    () => ({
      version,
      accountId: input.accountId,
      date: input.date,
      direction: input.direction,
      amount: { amountMinor: toWireAmount(input.amount.minor), currency: input.amount.currency },
    }),
    transactionId,
    input.accountId,
    'balanceAdjustment',
    deps,
  );
}

/**
 * The answer of a set-balance write must be about what was asked (T417-10): a balance adjustment
 * on the requested account, in one currency, and a balance equal to the new balance that was sent.
 */
export function parseBalanceAdjustment(
  body: unknown,
  accountId: string,
  newBalance: Money,
): { readonly transaction: Transaction; readonly balance: Money } | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_BALANCE_ADJUSTMENT_KEYS)) {
    return null;
  }
  const transaction = parseTransaction(body.transaction);
  const balance = parseMoney(body.balance);
  if (transaction === null || balance === null) {
    return null;
  }
  if (transaction.kind !== 'balanceAdjustment' || transaction.accountId !== accountId) {
    return null;
  }
  if (balance.minor !== newBalance.minor || balance.currency !== newBalance.currency) {
    return null;
  }
  return transaction.amount.currency === balance.currency ? { transaction, balance } : null;
}

/**
 * Sets an account's balance by one adjustment. Exactly two members are sent: the balance the person
 * wants and the balance they saw. The server computes the difference; nothing here does.
 */
export async function createBalanceAdjustment(
  accountId: string,
  input: { readonly newBalance: Money; readonly expectedBalance: Money },
  deps: LedgerDeps = defaultDeps,
): Promise<CreateBalanceAdjustmentResult> {
  if (!CANONICAL_UUID.test(accountId)) {
    return FAILED;
  }
  try {
    const payload: WireCreateBalanceAdjustmentRequest = {
      newBalance: { amountMinor: toWireAmount(input.newBalance.minor), currency: input.newBalance.currency },
      expectedBalance: {
        amountMinor: toWireAmount(input.expectedBalance.minor),
        currency: input.expectedBalance.currency,
      },
    };
    const response = await deps.fetch(
      `${ACCOUNTS_PATH}/${encodeURIComponent(accountId)}/balance-adjustments`,
      jsonRequest('POST', payload),
      deps.onForbidden,
    );
    if (response.status === 201) {
      const adjusted = parseBalanceAdjustment(await readJson(response), accountId, input.newBalance);
      return adjusted === null ? FAILED : { kind: 'adjusted', ...adjusted };
    }
    const code = needsCode(response.status) ? codeOf(await readJson(response)) : null;
    if (response.status === 409) {
      switch (code) {
        case TRANSACTION_CODES.balanceChanged:
          return { kind: 'balance-changed' };
        case TRANSACTION_CODES.balanceUnchanged:
          return { kind: 'balance-unchanged' };
        case TRANSACTION_CODES.adjustmentOutOfRange:
          return { kind: 'adjustment-out-of-range' };
        default:
          break;
      }
    }
    return writeRefusal(response.status, code);
  } catch {
    return FAILED;
  }
}

/**
 * Deletes one transaction: the confirm header and no body. This is the one place the header is set;
 * the page calls this function from the delete dialog's confirm handler only (M417-03 a).
 */
export async function deleteTransaction(
  transactionId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<DeleteTransactionResult> {
  if (!CANONICAL_UUID.test(transactionId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}`,
      bodylessRequest('DELETE', { [CONFIRM_HEADER]: CONFIRM_DELETE_VALUE }),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const deletion = parseDeletion(await readJson(response), transactionId);
      return deletion === null ? FAILED : { kind: 'deleted', deletion };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    if (needsCode(response.status)) {
      const code = codeOf(await readJson(response));
      if (response.status === 400 && code === TRANSACTION_CODES.confirmationRequired) {
        return { kind: 'not-confirmed' };
      }
      if (response.status === 409 && code === TRANSACTION_CODES.transactionChanged) {
        return { kind: 'changed' };
      }
      if (response.status === 409 && code === TRANSACTION_CODES.balanceOutOfRange) {
        return { kind: 'balance-out-of-range' };
      }
      return FAILED;
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

export async function undoTransactionDelete(
  transactionId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<UndoResult> {
  if (!CANONICAL_UUID.test(transactionId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}/undo`,
      bodylessRequest('POST'),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const transaction = parseTransaction(await readJson(response));
      // The restored transaction must be the one that was asked for (T417-10).
      return transaction === null || transaction.id !== transactionId
        ? FAILED
        : { kind: 'restored', transaction };
    }
    if (response.status === 410) {
      return { kind: 'expired' };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    if (response.status === 409) {
      return codeOf(await readJson(response)) === TRANSACTION_CODES.balanceOutOfRange
        ? { kind: 'balance-out-of-range' }
        : FAILED;
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

export async function extendTransactionUndo(
  transactionId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<ExtendResult> {
  if (!CANONICAL_UUID.test(transactionId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${TRANSACTIONS_PATH}/${encodeURIComponent(transactionId)}/undo-extension`,
      bodylessRequest('POST'),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const deletion = parseDeletion(await readJson(response), transactionId);
      return deletion === null ? FAILED : { kind: 'extended', deletion };
    }
    if (response.status === 410) {
      return { kind: 'expired' };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    if (response.status === 409) {
      return codeOf(await readJson(response)) === TRANSACTION_CODES.undoExtensionLimit
        ? { kind: 'limit' }
        : FAILED;
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

// ---------------------------------------------------------------------------------------------
// The space's transaction list (#477 G2 Q9). A read by POST: the filters and the cursor travel in
// the JSON body only, never in an address (NFR-107). The path is constant.
// ---------------------------------------------------------------------------------------------

export const TRANSACTION_SEARCH_PATH = '/api/ledger/transactions/search';

export const WIRE_SEARCH_REQUEST_KEYS = [
  'accountId',
  'payee',
  'categoryId',
  'subcategoryId',
  'uncategorised',
  'from',
  'to',
  'pageSize',
  'cursor',
] as const;
export const WIRE_TRANSACTION_SEARCH_PAGE_KEYS = ['items', 'count', 'pageSize', 'nextCursor'] as const;
export const WIRE_TRANSACTION_SEARCH_ITEM_KEYS = [
  'id',
  'accountId',
  'date',
  'direction',
  'kind',
  'amount',
  'payee',
  'categoryId',
  'subcategoryId',
] as const;
export const SEARCH_CODES = {
  dateRangeInvalid: 'ledger.date_range_invalid',
  payeeFilterInvalid: 'ledger.payee_filter_invalid',
} as const;

export interface WireSearchTransactionsRequest {
  readonly accountId?: string;
  readonly payee?: string;
  readonly categoryId?: string;
  readonly subcategoryId?: string;
  readonly uncategorised?: boolean;
  readonly from?: string;
  readonly to?: string;
  readonly pageSize?: TransactionPageSize;
  readonly cursor?: string;
}
export interface WireTransactionSearchItem {
  readonly id: string;
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly kind: TransactionKind;
  readonly amount: WireMoney;
  readonly payee: string | null;
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}
export interface WireTransactionSearchPage {
  readonly items: readonly WireTransactionSearchItem[];
  readonly count: number;
  readonly pageSize: number;
  readonly nextCursor: string | null;
}

/** The category filter: every transaction, those with no category, one category or one sub-category. */
export type CategoryFilter =
  | { readonly kind: 'any' }
  | { readonly kind: 'uncategorised' }
  | { readonly kind: 'category'; readonly categoryId: string }
  | { readonly kind: 'subcategory'; readonly categoryId: string; readonly subcategoryId: string };

export interface TransactionFilters {
  readonly accountId: string | null;
  readonly payee: string | null;
  readonly category: CategoryFilter;
  readonly from: string | null;
  readonly to: string | null;
}

interface SearchItemCommon {
  readonly id: string;
  readonly accountId: string;
  readonly date: string;
  readonly direction: Direction;
  readonly amount: Money;
  readonly categoryId: string | null;
  readonly subcategoryId: string | null;
}
export type TransactionSearchItem =
  | (SearchItemCommon & { readonly kind: 'ordinary'; readonly payee: string })
  | (SearchItemCommon & { readonly kind: 'balanceAdjustment'; readonly payee: null });
export interface TransactionSearchPage {
  readonly items: readonly TransactionSearchItem[];
  /** Every matching transaction of the space, on all pages. */
  readonly count: number;
  readonly pageSize: TransactionPageSize;
  readonly nextCursor: string | null;
}

export type SearchTransactionsResult =
  | { readonly kind: 'ok'; readonly page: TransactionSearchPage }
  /** A chosen account, category or sub-category is no longer there. */
  | { readonly kind: 'not-found' }
  | { readonly kind: 'date-range-invalid' }
  | { readonly kind: 'payee-invalid' }
  | LedgerFailure;

/** Exactly these members: none missing and none extra. */
function hasExactKeys(body: Record<string, unknown>, keys: readonly string[]): boolean {
  return Object.keys(body).length === keys.length && hasKeys(body, keys);
}

function parseSearchItem(body: unknown): TransactionSearchItem | null {
  if (!isRecord(body) || !hasExactKeys(body, WIRE_TRANSACTION_SEARCH_ITEM_KEYS)) {
    return null;
  }
  const { id, accountId, date, direction, kind, payee } = body;
  if (!isCanonicalId(id) || !isCanonicalId(accountId)) {
    return null;
  }
  if (typeof date !== 'string' || !CALENDAR_DATE.test(date) || !isDirection(direction) || !isTransactionKind(kind)) {
    return null;
  }
  const categoryId = idOrNull(body.categoryId);
  const subcategoryId = idOrNull(body.subcategoryId);
  if (categoryId === undefined || subcategoryId === undefined || (subcategoryId !== null && categoryId === null)) {
    return null;
  }
  const amount = parseMoney(body.amount);
  if (amount === null || amount.minor < 1n) {
    return null;
  }
  const common = { id, accountId, date, direction, amount, categoryId, subcategoryId };
  if (kind === 'ordinary') {
    return typeof payee === 'string' ? { ...common, kind, payee } : null;
  }
  return payee === null ? { ...common, kind, payee: null } : null;
}

/** One page at the requested size; lines span accounts, so each has its own currency. */
export function parseTransactionSearchPage(
  body: unknown,
  pageSize: TransactionPageSize,
): TransactionSearchPage | null {
  if (!isRecord(body) || !hasExactKeys(body, WIRE_TRANSACTION_SEARCH_PAGE_KEYS)) {
    return null;
  }
  const { items: rawItems, count } = body;
  const nextCursor = stringOrNull(body.nextCursor);
  if (!Array.isArray(rawItems) || !isCount(count) || body.pageSize !== pageSize) {
    return null;
  }
  if (nextCursor === undefined || (nextCursor !== null && !CURSOR_PATTERN.test(nextCursor))) {
    return null;
  }
  const items: TransactionSearchItem[] = [];
  for (const raw of rawItems as unknown[]) {
    const item = parseSearchItem(raw);
    if (item === null) {
      return null;
    }
    items.push(item);
  }
  return { items, count, pageSize, nextCursor };
}

function areSendable(filters: TransactionFilters): boolean {
  const { accountId, category, from, to } = filters;
  const ids = [
    accountId,
    category.kind === 'category' || category.kind === 'subcategory' ? category.categoryId : null,
    category.kind === 'subcategory' ? category.subcategoryId : null,
  ];
  return (
    ids.every((id) => id === null || CANONICAL_UUID.test(id)) &&
    [from, to].every((value) => value === null || CALENDAR_DATE.test(value))
  );
}

function categoryMembers(category: CategoryFilter): WireSearchTransactionsRequest {
  switch (category.kind) {
    case 'any':
      return {};
    case 'uncategorised':
      return { uncategorised: true };
    case 'category':
      return { categoryId: category.categoryId };
    case 'subcategory':
      return { categoryId: category.categoryId, subcategoryId: category.subcategoryId };
  }
}

/** Only the members that are set: no filter, the default size and no cursor make an empty object. */
function searchPayload(
  filters: TransactionFilters,
  pageSize: TransactionPageSize,
  cursor: string | null,
): WireSearchTransactionsRequest {
  return {
    ...(filters.accountId === null ? {} : { accountId: filters.accountId }),
    ...(filters.payee === null ? {} : { payee: filters.payee }),
    ...categoryMembers(filters.category),
    ...(filters.from === null ? {} : { from: filters.from }),
    ...(filters.to === null ? {} : { to: filters.to }),
    ...(pageSize === DEFAULT_TRANSACTION_PAGE_SIZE ? {} : { pageSize }),
    ...(cursor === null ? {} : { cursor }),
  };
}

export async function searchTransactions(
  filters: TransactionFilters,
  pageSize: TransactionPageSize,
  cursor: string | null,
  deps: LedgerDeps = defaultDeps,
): Promise<SearchTransactionsResult> {
  if (!areSendable(filters) || (cursor !== null && !CURSOR_PATTERN.test(cursor))) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      TRANSACTION_SEARCH_PATH,
      jsonRequest('POST', searchPayload(filters, pageSize, cursor)),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const page = parseTransactionSearchPage(await readJson(response), pageSize);
      return page === null ? FAILED : { kind: 'ok', page };
    }
    if (response.status === 400) {
      const code = codeOf(await readJson(response));
      if (code === SEARCH_CODES.dateRangeInvalid) {
        return { kind: 'date-range-invalid' };
      }
      return code === SEARCH_CODES.payeeFilterInvalid ? { kind: 'payee-invalid' } : FAILED;
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

/** Deletes an account that holds no transaction: DELETE, no body, no content type. */
export async function deleteAccount(accountId: string, deps: LedgerDeps = defaultDeps): Promise<DeleteResult> {
  if (!CANONICAL_UUID.test(accountId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${ACCOUNTS_PATH}/${encodeURIComponent(accountId)}`,
      { method: 'DELETE', signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS) },
      deps.onForbidden,
    );
    if (response.status === 204) {
      return { kind: 'deleted' };
    }
    if (response.status === 404) {
      return { kind: 'not-found' };
    }
    if (response.status === 409) {
      return isHasTransactions(await readJson(response)) ? { kind: 'has-transactions' } : FAILED;
    }
    return failureOf(response.status);
  } catch {
    return FAILED;
  }
}

// ---------------------------------------------------------------------------------------------
// The categories client (#461 G2 D4). The same rules as above. An id is checked before it reaches
// a path or a body, names go only into a JSON body, every answer fails closed, nothing is cached.
// ---------------------------------------------------------------------------------------------

const CATEGORIES_API_PATH = '/api/ledger/categories';
const SUBCATEGORIES_API_PATH = '/api/ledger/subcategories';

export interface CategoryUsage {
  readonly used: number;
  readonly limit: number | null;
}
export interface Subcategory {
  readonly id: string;
  readonly categoryId: string;
  readonly name: string;
  readonly transactionCount: number;
  readonly favourite: boolean;
}
export interface Category {
  readonly id: string;
  readonly name: string;
  readonly transactionCount: number;
  readonly subcategories: readonly Subcategory[];
  readonly subcategoryUsage: CategoryUsage;
  readonly favourite: boolean;
}
export interface StarterCategory {
  readonly name: string;
  readonly subcategories: readonly string[];
}
export interface StarterLanguageSet {
  readonly language: StarterSetLanguage;
  readonly categories: readonly StarterCategory[];
}
/** The four name sets of an open offer, in the order of STARTER_SET_LANGUAGES. */
export type StarterSetPreview = readonly StarterLanguageSet[];
export interface CategoryList {
  readonly categories: readonly Category[];
  readonly usage: CategoryUsage;
  readonly starterSet: StarterSetPreview | null;
}

export type CategoryLevel = 'category' | 'subcategory';

export type NameRefusal =
  | { readonly kind: 'name-invalid' }
  | { readonly kind: 'name-in-use' }
  | { readonly kind: 'unchanged' }
  | { readonly kind: 'limit-reached'; readonly level: CategoryLevel; readonly limit: number | null }
  | { readonly kind: 'not-found' };

export type CategoryListResult = { readonly kind: 'ok'; readonly list: CategoryList } | LedgerFailure;
export type CreateCategoryResult =
  | { readonly kind: 'created'; readonly category: Category }
  | NameRefusal
  | LedgerFailure;
export type RenameCategoryResult =
  | { readonly kind: 'renamed'; readonly category: Category }
  | NameRefusal
  | LedgerFailure;
export type CreateSubcategoryResult =
  | { readonly kind: 'created'; readonly subcategory: Subcategory }
  | NameRefusal
  | LedgerFailure;
export type RenameSubcategoryResult =
  | { readonly kind: 'renamed'; readonly subcategory: Subcategory }
  | NameRefusal
  | LedgerFailure;
export type MoveSubcategoryResult =
  | { readonly kind: 'moved'; readonly subcategory: Subcategory }
  | NameRefusal
  | LedgerFailure;
export type DeleteEntryResult = { readonly kind: 'deleted' } | { readonly kind: 'not-found' } | LedgerFailure;
export type AcceptStarterSetResult =
  | { readonly kind: 'accepted' }
  | { readonly kind: 'unavailable' }
  | LedgerFailure;
export type DeclineStarterSetResult =
  | { readonly kind: 'declined' }
  | { readonly kind: 'unavailable' }
  | LedgerFailure;

function parseCategoryUsage(body: unknown): CategoryUsage | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_CATEGORY_USAGE_KEYS)) {
    return null;
  }
  const { used, limit: cap } = body;
  if (!isCount(used) || !(cap === null || isCount(cap))) {
    return null;
  }
  return { used, limit: cap };
}

export function parseSubcategory(body: unknown): Subcategory | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_SUBCATEGORY_KEYS)) {
    return null;
  }
  const { id, categoryId, name, transactionCount, favourite } = body;
  if (!isCanonicalId(id) || !isCanonicalId(categoryId) || typeof name !== 'string' || !isCount(transactionCount)) {
    return null;
  }
  if (typeof favourite !== 'boolean') {
    return null;
  }
  return { id, categoryId, name, transactionCount, favourite };
}

/** A category with its sub-categories; each of them must name this category as its parent. */
export function parseCategory(body: unknown): Category | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_CATEGORY_KEYS)) {
    return null;
  }
  const { id, name, transactionCount, subcategories: rawSubcategories, favourite } = body;
  if (!isCanonicalId(id) || typeof name !== 'string' || !isCount(transactionCount)) {
    return null;
  }
  if (typeof favourite !== 'boolean') {
    return null;
  }
  const subcategoryUsage = parseCategoryUsage(body.subcategoryUsage);
  if (subcategoryUsage === null || !Array.isArray(rawSubcategories)) {
    return null;
  }
  const subcategories: Subcategory[] = [];
  for (const raw of rawSubcategories as unknown[]) {
    const subcategory = parseSubcategory(raw);
    if (subcategory === null || subcategory.categoryId !== id) {
      return null;
    }
    subcategories.push(subcategory);
  }
  return { id, name, transactionCount, subcategories, subcategoryUsage, favourite };
}

// The fixed shape of the starter set: the offer's own text states it, so anything else fails.
const STARTER_CATEGORY_COUNT = 4;
const STARTER_SUBCATEGORY_COUNT = 3;

function isStarterName(value: unknown): value is string {
  return typeof value === 'string' && value !== '';
}

function parseStarterCategory(body: unknown): StarterCategory | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_STARTER_CATEGORY_KEYS)) {
    return null;
  }
  const { name, subcategories } = body;
  if (!isStarterName(name) || !Array.isArray(subcategories) || subcategories.length !== STARTER_SUBCATEGORY_COUNT) {
    return null;
  }
  const names = (subcategories as unknown[]).filter(isStarterName);
  return names.length === STARTER_SUBCATEGORY_COUNT ? { name, subcategories: names } : null;
}

function parseStarterLanguage(body: unknown, language: StarterSetLanguage): StarterLanguageSet | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_STARTER_SET_LANGUAGE_KEYS) || body.language !== language) {
    return null;
  }
  const raw = body.categories;
  if (!Array.isArray(raw) || raw.length !== STARTER_CATEGORY_COUNT) {
    return null;
  }
  const categories: StarterCategory[] = [];
  for (const entry of raw as unknown[]) {
    const category = parseStarterCategory(entry);
    if (category === null) {
      return null;
    }
    categories.push(category);
  }
  return { language, categories };
}

/** Exactly the four languages in their order, each with the fixed number of names. */
function parseStarterSet(body: unknown): StarterSetPreview | null {
  if (!Array.isArray(body) || body.length !== STARTER_SET_LANGUAGES.length) {
    return null;
  }
  const sets: StarterLanguageSet[] = [];
  for (const [index, language] of STARTER_SET_LANGUAGES.entries()) {
    const set = parseStarterLanguage((body as unknown[])[index], language);
    if (set === null) {
      return null;
    }
    sets.push(set);
  }
  return sets;
}

/** Both levels in the order received. A duplicate id at either level fails the whole answer. */
export function parseCategoryList(body: unknown): CategoryList | null {
  if (!isRecord(body) || !hasKeys(body, WIRE_CATEGORY_LIST_KEYS)) {
    return null;
  }
  const usage = parseCategoryUsage(body.usage);
  const rawCategories = body.categories;
  if (usage === null || !Array.isArray(rawCategories)) {
    return null;
  }
  const categories: Category[] = [];
  const categoryIds = new Set<string>();
  const subcategoryIds = new Set<string>();
  for (const raw of rawCategories as unknown[]) {
    const category = parseCategory(raw);
    if (category === null || categoryIds.has(category.id)) {
      return null;
    }
    categoryIds.add(category.id);
    for (const subcategory of category.subcategories) {
      if (subcategoryIds.has(subcategory.id)) {
        return null;
      }
      subcategoryIds.add(subcategory.id);
    }
    categories.push(category);
  }
  if (body.starterSet === null) {
    return { categories, usage, starterSet: null };
  }
  // An offer is only ever open for a space with no category.
  const starterSet = parseStarterSet(body.starterSet);
  return starterSet === null || categories.length > 0 ? null : { categories, usage, starterSet };
}

/** Which refusals one write can answer. */
interface RefusalRules {
  readonly named: boolean;
  readonly unchanged: boolean;
  readonly notFound: boolean;
  /** The level a full-space or full-category refusal is about, or null when the write has none. */
  readonly level: CategoryLevel | null;
}

const CATEGORY_CREATE_RULES: RefusalRules = { named: true, unchanged: false, notFound: false, level: 'category' };
const SUBCATEGORY_CREATE_RULES: RefusalRules = { named: true, unchanged: false, notFound: true, level: 'subcategory' };
const RENAME_RULES: RefusalRules = { named: true, unchanged: true, notFound: true, level: null };
const MOVE_RULES: RefusalRules = { named: false, unchanged: true, notFound: true, level: 'subcategory' };

function conflictRefusal(body: unknown, rules: RefusalRules): NameRefusal | LedgerFailure {
  const code = codeOf(body);
  if (code === CATEGORY_CODES.nameInUse) {
    return { kind: 'name-in-use' };
  }
  if (code === CATEGORY_CODES.unchanged && rules.unchanged) {
    return { kind: 'unchanged' };
  }
  const reached =
    rules.level === 'category' ? CATEGORY_CODES.categoryLimitReached : CATEGORY_CODES.subcategoryLimitReached;
  if (rules.level !== null && code === reached && isRecord(body)) {
    const cap = body.limit;
    return { kind: 'limit-reached', level: rules.level, limit: isCount(cap) ? cap : null };
  }
  return FAILED;
}

async function categoryRefusal(response: Response, rules: RefusalRules): Promise<NameRefusal | LedgerFailure> {
  if (response.status === 400) {
    // Only the name code is a field refusal; any other 400 is a defect of this client.
    return rules.named && codeOf(await readJson(response)) === CATEGORY_CODES.nameInvalid
      ? { kind: 'name-invalid' }
      : FAILED;
  }
  if (response.status === 404 && rules.notFound) {
    return { kind: 'not-found' };
  }
  if (response.status === 409) {
    return conflictRefusal(await readJson(response), rules);
  }
  return failureOf(response.status);
}

export async function listCategories(deps: LedgerDeps = defaultDeps): Promise<CategoryListResult> {
  try {
    const response = await deps.fetch(CATEGORIES_API_PATH, bodylessRequest('GET'), deps.onForbidden);
    if (response.status !== 200) {
      return failureOf(response.status);
    }
    const list = parseCategoryList(await readJson(response));
    return list === null ? FAILED : { kind: 'ok', list };
  } catch {
    return FAILED;
  }
}

export async function createCategory(name: string, deps: LedgerDeps = defaultDeps): Promise<CreateCategoryResult> {
  const payload: WireCategoryNameRequest = { name };
  try {
    const response = await deps.fetch(CATEGORIES_API_PATH, jsonRequest('POST', payload), deps.onForbidden);
    if (response.status === 201) {
      const category = parseCategory(await readJson(response));
      return category === null ? FAILED : { kind: 'created', category };
    }
    return await categoryRefusal(response, CATEGORY_CREATE_RULES);
  } catch {
    return FAILED;
  }
}

export async function renameCategory(
  categoryId: string,
  name: string,
  deps: LedgerDeps = defaultDeps,
): Promise<RenameCategoryResult> {
  if (!CANONICAL_UUID.test(categoryId)) {
    return FAILED;
  }
  const payload: WireCategoryNameRequest = { name };
  try {
    const response = await deps.fetch(
      `${CATEGORIES_API_PATH}/${encodeURIComponent(categoryId)}/name`,
      jsonRequest('PUT', payload),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const category = parseCategory(await readJson(response));
      return category === null || category.id !== categoryId ? FAILED : { kind: 'renamed', category };
    }
    return await categoryRefusal(response, RENAME_RULES);
  } catch {
    return FAILED;
  }
}

export async function createSubcategory(
  categoryId: string,
  name: string,
  deps: LedgerDeps = defaultDeps,
): Promise<CreateSubcategoryResult> {
  if (!CANONICAL_UUID.test(categoryId)) {
    return FAILED;
  }
  const payload: WireCategoryNameRequest = { name };
  try {
    const response = await deps.fetch(
      `${CATEGORIES_API_PATH}/${encodeURIComponent(categoryId)}/subcategories`,
      jsonRequest('POST', payload),
      deps.onForbidden,
    );
    if (response.status === 201) {
      const subcategory = parseSubcategory(await readJson(response));
      return subcategory === null || subcategory.categoryId !== categoryId
        ? FAILED
        : { kind: 'created', subcategory };
    }
    return await categoryRefusal(response, SUBCATEGORY_CREATE_RULES);
  } catch {
    return FAILED;
  }
}

export async function renameSubcategory(
  subcategoryId: string,
  name: string,
  deps: LedgerDeps = defaultDeps,
): Promise<RenameSubcategoryResult> {
  if (!CANONICAL_UUID.test(subcategoryId)) {
    return FAILED;
  }
  const payload: WireCategoryNameRequest = { name };
  try {
    const response = await deps.fetch(
      `${SUBCATEGORIES_API_PATH}/${encodeURIComponent(subcategoryId)}/name`,
      jsonRequest('PUT', payload),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const subcategory = parseSubcategory(await readJson(response));
      return subcategory === null || subcategory.id !== subcategoryId ? FAILED : { kind: 'renamed', subcategory };
    }
    return await categoryRefusal(response, RENAME_RULES);
  } catch {
    return FAILED;
  }
}

export async function moveSubcategory(
  subcategoryId: string,
  targetId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<MoveSubcategoryResult> {
  if (!CANONICAL_UUID.test(subcategoryId) || !CANONICAL_UUID.test(targetId)) {
    return FAILED;
  }
  const payload: WireMoveSubcategoryRequest = { categoryId: targetId };
  try {
    const response = await deps.fetch(
      `${SUBCATEGORIES_API_PATH}/${encodeURIComponent(subcategoryId)}/category`,
      jsonRequest('PUT', payload),
      deps.onForbidden,
    );
    if (response.status === 200) {
      const subcategory = parseSubcategory(await readJson(response));
      return subcategory === null || subcategory.id !== subcategoryId || subcategory.categoryId !== targetId
        ? FAILED
        : { kind: 'moved', subcategory };
    }
    return await categoryRefusal(response, MOVE_RULES);
  } catch {
    return FAILED;
  }
}

// ---------------------------------------------------------------------------------------------
// Favourites (#463): one person's own mark on an entry. No body, no confirm header. The answer
// holds no state: the pressed state always comes from the next read of the list.
// ---------------------------------------------------------------------------------------------

export type FavouriteLevel = 'category' | 'subcategory';
export type SetFavouriteResult = { readonly kind: 'saved' } | { readonly kind: 'not-found' } | LedgerFailure;

export async function setFavourite(
  level: FavouriteLevel,
  id: string,
  marked: boolean,
  deps: LedgerDeps = defaultDeps,
): Promise<SetFavouriteResult> {
  if (!CANONICAL_UUID.test(id)) {
    return FAILED;
  }
  const base = level === 'category' ? CATEGORIES_API_PATH : SUBCATEGORIES_API_PATH;
  try {
    const response = await deps.fetch(
      `${base}/${id}/favourite`,
      bodylessRequest(marked ? 'PUT' : 'DELETE'),
      deps.onForbidden,
    );
    if (response.status === 204) {
      return { kind: 'saved' };
    }
    return response.status === 404 ? { kind: 'not-found' } : failureOf(response.status);
  } catch {
    return FAILED;
  }
}

// ---------------------------------------------------------------------------------------------
// The starter set (#462): two answers to one offer. Neither sends the confirm header.
// ---------------------------------------------------------------------------------------------

const STARTER_SET_API_PATH = '/api/ledger/category-starter-set';
export const STARTER_SET_ACCEPT_PATH = `${STARTER_SET_API_PATH}/accept`;
export const STARTER_SET_DECLINE_PATH = `${STARTER_SET_API_PATH}/decline`;

async function starterRefusal(response: Response): Promise<{ readonly kind: 'unavailable' } | LedgerFailure> {
  if (response.status === 409) {
    return codeOf(await readJson(response)) === CATEGORY_CODES.starterSetUnavailable
      ? { kind: 'unavailable' }
      : FAILED;
  }
  return failureOf(response.status);
}

export async function acceptStarterSet(
  language: StarterSetLanguage,
  deps: LedgerDeps = defaultDeps,
): Promise<AcceptStarterSetResult> {
  // A closed set: nothing else reaches a request.
  if (!STARTER_SET_LANGUAGES.includes(language)) {
    return FAILED;
  }
  const payload: WireAcceptStarterSetRequest = { language };
  try {
    const response = await deps.fetch(STARTER_SET_ACCEPT_PATH, jsonRequest('POST', payload), deps.onForbidden);
    return response.status === 204 ? { kind: 'accepted' } : await starterRefusal(response);
  } catch {
    return FAILED;
  }
}

export async function declineStarterSet(deps: LedgerDeps = defaultDeps): Promise<DeclineStarterSetResult> {
  try {
    const response = await deps.fetch(STARTER_SET_DECLINE_PATH, bodylessRequest('POST'), deps.onForbidden);
    return response.status === 204 ? { kind: 'declined' } : await starterRefusal(response);
  } catch {
    return FAILED;
  }
}

function deleteOutcome(status: number): DeleteEntryResult {
  if (status === 204) {
    return { kind: 'deleted' };
  }
  return status === 404 ? { kind: 'not-found' } : failureOf(status);
}

/** The confirm header and no body. The page calls this from the delete dialog's confirm handler only. */
export async function deleteCategory(categoryId: string, deps: LedgerDeps = defaultDeps): Promise<DeleteEntryResult> {
  if (!CANONICAL_UUID.test(categoryId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${CATEGORIES_API_PATH}/${encodeURIComponent(categoryId)}`,
      bodylessRequest('DELETE', { [CONFIRM_HEADER]: CONFIRM_DELETE_VALUE }),
      deps.onForbidden,
    );
    return deleteOutcome(response.status);
  } catch {
    return FAILED;
  }
}

export async function deleteSubcategory(
  subcategoryId: string,
  deps: LedgerDeps = defaultDeps,
): Promise<DeleteEntryResult> {
  if (!CANONICAL_UUID.test(subcategoryId)) {
    return FAILED;
  }
  try {
    const response = await deps.fetch(
      `${SUBCATEGORIES_API_PATH}/${encodeURIComponent(subcategoryId)}`,
      bodylessRequest('DELETE', { [CONFIRM_HEADER]: CONFIRM_DELETE_VALUE }),
      deps.onForbidden,
    );
    return deleteOutcome(response.status);
  } catch {
    return FAILED;
  }
}
