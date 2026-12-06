import { expect, type Page, type Route } from '@playwright/test';
import type { WireAccount, WireAccountList } from '../src/api/ledger';
import {
  FIELD_NAME_EMPTY,
  LIMIT_REACHED_SENTENCE,
  RENAME_ACTION,
  SUBMIT_CREATE,
  limitRefusedText,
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
  readonly posts: unknown[];
  readonly puts: { readonly id: string; readonly body: unknown }[];
  listCount: number;
}

function contentTypeOf(status: number): string {
  return status >= 400 ? 'application/problem+json' : 'application/json';
}

async function fulfil(route: Route, outcome: Outcome): Promise<void> {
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
    posts: [],
    puts: [],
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
      await expect(body.getByText('Only the owner of this space can add or rename accounts.')).toBeVisible();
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
