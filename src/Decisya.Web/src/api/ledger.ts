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
