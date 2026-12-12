import { expect, type Page, type Request, type Route } from '@playwright/test';
import type { WireAccount, WireAccountList } from '../src/api/ledger';
import {
  CORRECT_ACTION,
  DELETE_ACTION,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_NAME_EMPTY,
  HAS_TRANSACTIONS_SENTENCE,
  LIMIT_REACHED_SENTENCE,
  MEMBER_STATEMENT,
  RENAME_ACTION,
  SUBMIT_CORRECT,
  SUBMIT_CREATE,
  futureDateWarning,
  limitRefusedText,
  openingDateTooFarText,
  usageText,
} from '../src/accounts/messages';
import type { AuditedState } from './audited-pages';
import { signIn } from './support';

// Stubbed API answers for the accounts screen (G2 D9, layer 2). Test-only: never imported by
// src/. The bodies are typed against the client's wire types, so a contract drift breaks the
// e2e typecheck. Every stub is registered with page.route before the page loads.

export const ID_EVERYDAY = '3f2b8c1e-9a4d-4e6f-8b1a-0c5d7e9f1a2b';
export const ID_TRAVEL = 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d';

export function account(overrides: Partial<WireAccount> = {}): WireAccount {
  return {
    id: ID_EVERYDAY,
    name: 'Everyday',
    currency: 'EUR',
    openingBalance: { amountMinor: 100000, currency: 'EUR' },
    openingDate: '2026-12-01',
    balance: { amountMinor: 125000, currency: 'EUR' },
    currencyLocked: false,
    openingDateDaysAhead: null,
    ...overrides,
  };
}

export function everyday(): WireAccount {
  return account();
}

export function travel(): WireAccount {
  return account({
    id: ID_TRAVEL,
    name: 'Travel',
    currency: 'JPY',
    openingBalance: { amountMinor: 5000, currency: 'JPY' },
    balance: { amountMinor: 5000, currency: 'JPY' },
  });
}

/** An account whose opening date is 12 days ahead, as the server would say it. */
export function aheadEveryday(): WireAccount {
  return account({ openingDate: '2026-12-19', openingDateDaysAhead: 12 });
}

/** An account whose opening date is 1 day ahead (the singular text). */
export function aheadTravel(): WireAccount {
  return { ...travel(), openingDate: '2026-12-08', openingDateDaysAhead: 1 };
}

export function accountList(accounts: readonly WireAccount[], limit: number | null = 2): WireAccountList {
  return { accounts, usage: { used: accounts.length, limit } } satisfies WireAccountList;
}

export interface Outcome {
  readonly status: number;
  readonly body: unknown;
}

export interface LedgerStub {
  accounts: WireAccount[];
  limit: number | null;
  /** When set, the list answers this instead; 'abort' fails the request at the network. */
  listOutcome: Outcome | 'abort' | null;
  /** When set, decides every POST; the default answers 201 with an account built from the body. */
  postOutcome: ((body: unknown) => Outcome | Promise<Outcome>) | null;
  /** When set, decides every PUT of a name. */
  putOutcome: ((id: string, body: unknown) => Outcome) | null;
  /** When set, decides every PUT of an opening balance; the default applies the correction. */
  correctOutcome: ((id: string, body: unknown) => Outcome | Promise<Outcome>) | null;
  /** When set, decides every DELETE of an account; the default removes it and answers 204. */
  deleteOutcome: ((id: string) => Outcome | 'abort' | Promise<Outcome | 'abort'>) | null;
  readonly posts: unknown[];
  readonly puts: { readonly id: string; readonly body: unknown }[];
  /** Every PUT of an opening balance, with the request's headers. */
  readonly corrections: { readonly id: string; readonly body: unknown; readonly xsrf: boolean }[];
  /** Every DELETE of an account, with whether it carried a body or a content type. */
  readonly deletes: { readonly id: string; readonly xsrf: boolean; readonly hadBody: boolean }[];
  listCount: number;
}

/** Whether the browser sent the antiforgery header (its value is never read or kept). */
export async function hasXsrfHeader(request: Request): Promise<boolean> {
  const value = (await request.allHeaders())['x-xsrf-token'];
  return value !== undefined && value !== '';
}

function contentTypeOf(status: number): string {
  return status >= 400 ? 'application/problem+json' : 'application/json';
}

async function fulfil(route: Route, outcome: Outcome): Promise<void> {
  if (outcome.status === 204) {
    await route.fulfill({ status: 204 });
    return;
  }
  await route.fulfill({
    status: outcome.status,
    contentType: contentTypeOf(outcome.status),
    body: JSON.stringify(outcome.body),
  });
}

let created = 0;

function accountFromRequest(body: unknown): WireAccount {
  const request = body as {
    name: string;
    currency: string;
    openingBalance?: { amountMinor: number; currency: string };
    openingDate?: string;
  };
  created += 1;
  const id = `00000000-0000-4000-8000-${String(created).padStart(12, '0')}`;
  const opening = request.openingBalance ?? { amountMinor: 0, currency: request.currency };
  return {
    id,
    name: request.name.trim(),
    currency: request.currency,
    openingBalance: opening,
    openingDate: request.openingDate ?? null,
    balance: opening,
    currencyLocked: false,
    openingDateDaysAhead: null,
  };
}

export async function stubLedger(
  page: Page,
  initial: { accounts: readonly WireAccount[]; limit?: number | null },
): Promise<LedgerStub> {
  const stub: LedgerStub = {
    accounts: [...initial.accounts],
    limit: initial.limit === undefined ? 2 : initial.limit,
    listOutcome: null,
    postOutcome: null,
    putOutcome: null,
    correctOutcome: null,
    deleteOutcome: null,
    posts: [],
    puts: [],
    corrections: [],
    deletes: [],
    listCount: 0,
  };

  await page.route('**/api/ledger/accounts', async (route) => {
    const request = route.request();
    if (request.method() === 'GET') {
      stub.listCount += 1;
      if (stub.listOutcome === 'abort') {
        await route.abort('failed');
        return;
      }
      await fulfil(route, stub.listOutcome ?? { status: 200, body: accountList(stub.accounts, stub.limit) });
      return;
    }
    if (request.method() === 'POST') {
      const body = request.postDataJSON() as unknown;
      stub.posts.push(body);
      const outcome = stub.postOutcome !== null ? await stub.postOutcome(body) : null;
      if (outcome !== null) {
        await fulfil(route, outcome);
        return;
      }
      const made = accountFromRequest(body);
      stub.accounts.push(made);
      await fulfil(route, { status: 201, body: made });
      return;
    }
    await route.fallback();
  });

  await page.route('**/api/ledger/accounts/*/name', async (route) => {
    const url = new URL(route.request().url());
    const id = url.pathname.split('/').at(-2) ?? '';
    const body = route.request().postDataJSON() as { name: string };
    stub.puts.push({ id, body });
    if (stub.putOutcome !== null) {
      await fulfil(route, stub.putOutcome(id, body));
      return;
    }
    const index = stub.accounts.findIndex((candidate) => candidate.id === id);
    const current = stub.accounts[index];
    if (current === undefined) {
      await fulfil(route, { status: 404, body: { status: 404, title: 'Not Found', traceId: 'x' } });
      return;
    }
    const renamed = { ...current, name: body.name.trim() };
    stub.accounts[index] = renamed;
    await fulfil(route, { status: 200, body: renamed });
  });

  await page.route('**/api/ledger/accounts/*/opening-balance', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const id = url.pathname.split('/').at(-2) ?? '';
    const body = request.postDataJSON() as {
      openingBalance: { amountMinor: number; currency: string } | null;
      openingDate: string | null;
    };
    stub.corrections.push({ id, body, xsrf: await hasXsrfHeader(request) });
    if (stub.correctOutcome !== null) {
      await fulfil(route, await stub.correctOutcome(id, body));
      return;
    }
    const index = stub.accounts.findIndex((candidate) => candidate.id === id);
    const current = stub.accounts[index];
    if (current === undefined) {
      await fulfil(route, { status: 404, body: { status: 404, title: 'Not Found', traceId: 'x' } });
      return;
    }
    const opening = body.openingBalance ?? { amountMinor: 0, currency: current.currency };
    const corrected: WireAccount = {
      ...current,
      openingBalance: opening,
      openingDate: body.openingDate,
      balance: opening,
    };
    stub.accounts[index] = corrected;
    await fulfil(route, { status: 200, body: corrected });
  });

  await page.route('**/api/ledger/accounts/*', async (route) => {
    const request = route.request();
    if (request.method() !== 'DELETE') {
      await route.fallback();
      return;
    }
    const id = new URL(request.url()).pathname.split('/').at(-1) ?? '';
    const headers = await request.allHeaders();
    stub.deletes.push({
      id,
      xsrf: await hasXsrfHeader(request),
      hadBody: request.postData() !== null || headers['content-type'] !== undefined,
    });
    if (stub.deleteOutcome !== null) {
      const outcome = await stub.deleteOutcome(id);
      if (outcome === 'abort') {
        await route.abort('failed');
        return;
      }
      await fulfil(route, outcome);
      return;
    }
    const index = stub.accounts.findIndex((candidate) => candidate.id === id);
    if (index < 0) {
      await fulfil(route, { status: 404, body: { status: 404, title: 'Not Found', traceId: 'x' } });
      return;
    }
    stub.accounts.splice(index, 1);
    await fulfil(route, { status: 204, body: null });
  });

  return stub;
}

export type RoleStub = 'owner' | 'member' | 'no-membership' | 'wrong-case' | 'error' | 'abort' | 'hang';

/** Stubs GET /api/tenancy/me. 'hang' never answers: the role stays unknown. */
export async function stubRole(page: Page, role: RoleStub): Promise<void> {
  await page.route('**/api/tenancy/me', async (route) => {
    const tenant = { id: '11111111-1111-4111-8111-111111111111' };
    switch (role) {
      case 'owner':
        await fulfil(route, { status: 200, body: { tenant, membership: { role: 'Owner' } } });
        return;
      case 'member':
        await fulfil(route, { status: 200, body: { tenant, membership: { role: 'Member' } } });
        return;
      case 'no-membership':
        await fulfil(route, { status: 200, body: {} });
        return;
      case 'wrong-case':
        await fulfil(route, { status: 200, body: { tenant, membership: { role: 'owner' } } });
        return;
      case 'error':
        await fulfil(route, { status: 500, body: { status: 500, title: 'x', traceId: 'x' } });
        return;
      case 'abort':
        await route.abort('failed');
        return;
      case 'hang':
        return;
    }
  });
}

/** The capability manifest, so the stubbed states do not depend on the live plan. */
export async function stubCapabilities(page: Page, transactions = true): Promise<void> {
  await page.route('**/api/capabilities', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        capabilities: { 'ledger.transactions': transactions, 'forecasting.scenarios': false },
      }),
    }),
  );
}

/** Signs in as dev-alice behind the stubs and opens /accounts. */
export async function openAccounts(page: Page, baseURL: string): Promise<void> {
  await signIn(page, baseURL, 'dev-alice');
  await page.goto('/accounts');
  await expect(page.getByRole('heading', { level: 1, name: 'Accounts' })).toBeVisible();
}

/** Brings /accounts into one audited state (G1 Story 6). Returns once the state is on screen. */
export async function reachAccountsState(
  page: Page,
  baseURL: string,
  state: Extract<AuditedState, `accounts-${string}`>,
): Promise<void> {
  await stubCapabilities(page);
  const body = page.getByRole('main');
  switch (state) {
    case 'accounts-empty-owner': {
      await stubLedger(page, { accounts: [] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(body.getByText(usageText(0, 2))).toBeVisible();
      await expect(page.getByRole('button', { name: SUBMIT_CREATE })).toBeVisible();
      return;
    }
    case 'accounts-two-owner': {
      await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(body.getByText(usageText(2, 2))).toBeVisible();
      await expect(page.getByRole('button', { name: `${RENAME_ACTION} Everyday`, exact: true })).toBeVisible();
      return;
    }
    case 'accounts-two-member': {
      await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'member');
      await openAccounts(page, baseURL);
      await expect(body.getByText(usageText(2, 2))).toBeVisible();
      await expect(body.getByText(MEMBER_STATEMENT)).toBeVisible();
      return;
    }
    case 'accounts-future-warning-owner': {
      await stubLedger(page, { accounts: [aheadEveryday(), aheadTravel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(body.getByText(futureDateWarning(12))).toBeVisible();
      await expect(body.getByText(futureDateWarning(1))).toBeVisible();
      await expect(page.getByRole('button', { name: `${CORRECT_ACTION} of Everyday`, exact: true })).toBeVisible();
      return;
    }
    case 'accounts-correct-open': {
      await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await page.getByRole('button', { name: `${CORRECT_ACTION} of Everyday`, exact: true }).click();
      await expect(page.getByLabel('New opening balance for Everyday', { exact: true })).toBeFocused();
      await expect(page.getByLabel('New opening date for Everyday', { exact: true })).toHaveValue('2026-12-01');
      return;
    }
    case 'accounts-correct-errors': {
      const stub = await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await page.getByRole('button', { name: `${CORRECT_ACTION} of Everyday`, exact: true }).click();
      const balance = page.getByLabel('New opening balance for Everyday', { exact: true });
      await balance.fill('abc');
      await page.getByRole('button', { name: SUBMIT_CORRECT, exact: true }).click();
      await expect(body.getByText(FIELD_AMOUNT_NOT_A_NUMBER)).toBeVisible();
      // Then the server's date refusal, shown next to the date field with the server's number.
      stub.correctOutcome = () => ({
        status: 400,
        body: { status: 400, title: 'x', traceId: 'x', code: 'ledger.opening_date_too_far_ahead', maxDaysAhead: 45 },
      });
      await balance.fill('980.00');
      await page.getByLabel('New opening date for Everyday', { exact: true }).fill('2031-01-01');
      await page.getByRole('button', { name: SUBMIT_CORRECT, exact: true }).click();
      await expect(body.getByText(openingDateTooFarText(45))).toBeVisible();
      await expect(page.getByLabel('New opening date for Everyday', { exact: true })).toBeFocused();
      return;
    }
    case 'accounts-delete-confirm-open': {
      await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await page.getByRole('button', { name: `${DELETE_ACTION} Everyday`, exact: true }).click();
      await expect(page.getByRole('dialog', { name: 'Delete Everyday?' })).toBeVisible();
      await expect(page.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
      return;
    }
    case 'accounts-has-transactions-owner': {
      await stubLedger(page, { accounts: [account({ currencyLocked: true }), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(body.getByText(HAS_TRANSACTIONS_SENTENCE)).toBeVisible();
      await expect(page.getByRole('button', { name: `${DELETE_ACTION} Everyday`, exact: true })).toHaveCount(0);
      return;
    }
    case 'accounts-two-member-warning': {
      await stubLedger(page, { accounts: [aheadEveryday(), aheadTravel()] });
      await stubRole(page, 'member');
      await openAccounts(page, baseURL);
      await expect(body.getByText(futureDateWarning(12))).toBeVisible();
      await expect(body.getByText(MEMBER_STATEMENT)).toBeVisible();
      return;
    }
    case 'accounts-form-errors': {
      await stubLedger(page, { accounts: [] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await page.getByRole('button', { name: SUBMIT_CREATE }).click();
      await expect(body.getByText(FIELD_NAME_EMPTY)).toBeVisible();
      return;
    }
    case 'accounts-rename-open': {
      await stubLedger(page, { accounts: [everyday(), travel()] });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await page.getByRole('button', { name: `${RENAME_ACTION} Everyday`, exact: true }).click();
      await expect(page.getByLabel('New name for Everyday')).toBeFocused();
      return;
    }
    case 'accounts-limit-refused': {
      const stub = await stubLedger(page, { accounts: [everyday(), travel()] });
      stub.postOutcome = () => ({
        status: 409,
        body: { status: 409, title: 'Conflict', traceId: 'x', code: 'ledger.account_limit_reached', limit: 2 },
      });
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(body.getByText(LIMIT_REACHED_SENTENCE)).toBeVisible();
      await page.getByLabel('Name', { exact: true }).fill('Third');
      await page.getByLabel('Currency', { exact: true }).selectOption('EUR');
      await page.getByRole('button', { name: SUBMIT_CREATE }).click();
      await expect(page.getByRole('alert').filter({ hasText: limitRefusedText(2) })).toBeVisible();
      return;
    }
    case 'accounts-list-failed': {
      const stub = await stubLedger(page, { accounts: [] });
      stub.listOutcome = { status: 500, body: { status: 500, title: 'x', traceId: 'x' } };
      await stubRole(page, 'owner');
      await openAccounts(page, baseURL);
      await expect(page.getByRole('alert')).toBeVisible();
      return;
    }
  }
}
