import { randomBytes } from 'node:crypto';
import type { BrowserContext, Page, Request as PwRequest } from '@playwright/test';
import {
  CANCEL_CORRECT,
  CANCEL_DELETE,
  CANCEL_RENAME,
  CONFIRM_DELETE,
  CORRECT_ACTION,
  CORRECT_FAILED,
  CORRECT_HAS_TRANSACTIONS,
  CORRECT_INVALID,
  CORRECT_UNCHANGED,
  CREATE_FAILED,
  CREATE_INVALID,
  DELETE_ACTION,
  DELETE_CONFIRM_BODY,
  DELETE_FAILED,
  DELETE_HAS_TRANSACTIONS,
  EMPTY_LIST,
  FIELD_AMOUNT_NEEDED,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_CURRENCY_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  FIELD_NAME_EMPTY,
  FIELD_NAME_TOO_LONG,
  HAS_TRANSACTIONS_SENTENCE,
  HEADING_LIST,
  HINT_BALANCE,
  HINT_CURRENCY,
  HINT_DATE,
  LIMIT_REACHED_SENTENCE,
  LIST_FAILED,
  LIST_FORBIDDEN,
  MEMBER_STATEMENT,
  OPENING_DATE_TOO_FAR_UNNAMED,
  RENAME_ACTION,
  RENAME_INVALID,
  RENAME_NOT_FOUND,
  SESSION_ENDED,
  SUBMIT_CORRECT,
  SUBMIT_CREATE,
  SUBMIT_RENAME,
  WRITE_FORBIDDEN,
  decimalsText,
  deletedText,
  futureDateWarning,
  limitRefusedText,
  openingDateTooFarText,
  usageText,
} from '../src/accounts/messages';
import { TOO_MANY_REQUESTS_MESSAGE } from '../src/api/bff';
import type { WireAccount } from '../src/api/ledger';
import {
  chooseRenameTarget,
  choosePath,
  compareFacts,
  deletableNames,
  deletesOutsideRun,
  expectedCreates,
  foreignNames,
  pathReport,
  type JourneyFact,
  type LimitVariant,
  type ListedAccountControls,
} from './accounts-journey';
import { ACCOUNTS_STATES } from './audited-pages';
import { expect, test } from './fixtures';
import { isAllowed, readAllowlist } from './legal-data';
import {
  account,
  aheadEveryday,
  aheadTravel,
  everyday,
  ID_EVERYDAY,
  ID_TRAVEL,
  openAccounts,
  reachAccountsState,
  stubCapabilities,
  stubLedger,
  stubRole,
  travel,
  type LedgerStub,
  type Outcome,
  type RoleStub,
} from './ledger-stubs';
import {
  accountsJourneyRequiresFullPath,
  accountsOwnerFor,
  otherAccountsOwnerFor,
  signIn,
} from './support';

// #342: the accounts screen. Layer 1 is one journey on the real stack, adapted to the space it
// finds (Marco's Q1 (D)); layer 2 is stubbed API answers for every state that needs no data.

const LEDGER_PATH = '/api/ledger/accounts';
const PUT_NAME_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}\/name$/;
const PUT_OPENING_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}\/opening-balance$/;
const DELETE_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}$/;

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

function isListRequest(request: PwRequest): boolean {
  return new URL(request.url()).pathname === LEDGER_PATH && request.method() === 'GET';
}
function isPostRequest(request: PwRequest): boolean {
  return new URL(request.url()).pathname === LEDGER_PATH && request.method() === 'POST';
}
function isPutRequest(request: PwRequest): boolean {
  return PUT_NAME_PATH.test(new URL(request.url()).pathname) && request.method() === 'PUT';
}
function isCorrectRequest(request: PwRequest): boolean {
  return PUT_OPENING_PATH.test(new URL(request.url()).pathname) && request.method() === 'PUT';
}
function isDeleteRequest(request: PwRequest): boolean {
  return DELETE_PATH.test(new URL(request.url()).pathname) && request.method() === 'DELETE';
}

function heading(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('heading', { level: 3, name, exact: true });
}
function itemOf(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('listitem').filter({ has: heading(page, name) });
}
function nameField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Name', { exact: true });
}
function currencyField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Currency', { exact: true });
}
function balanceField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Opening balance', { exact: true });
}
function dateField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Opening date', { exact: true });
}
function submitButton(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: SUBMIT_CREATE, exact: true });
}

interface CreateSpec {
  readonly name: string;
  readonly currency: string;
  readonly balance?: string;
  readonly date?: string;
}

async function fillCreate(page: Page, spec: CreateSpec): Promise<void> {
  await nameField(page).fill(spec.name);
  await currencyField(page).selectOption(spec.currency);
  await balanceField(page).fill(spec.balance ?? '');
  await dateField(page).fill(spec.date ?? '');
}

/** The request, its status and, for a 201, the id of the account the answer carries. */
async function submitCreate(page: Page): Promise<{ request: PwRequest; status: number; id: string | null }> {
  const requested = page.waitForRequest(isPostRequest);
  const responded = page.waitForResponse((response) => isPostRequest(response.request()));
  await submitButton(page).click();
  const response = await responded;
  const status = response.status();
  const id = status === 201 ? ((await response.json()) as { id: string }).id : null;
  return { request: await requested, status, id };
}

function correctButton(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${CORRECT_ACTION} of ${name}`, exact: true });
}
function deleteButton(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${DELETE_ACTION} ${name}`, exact: true });
}
function renameButton(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: `${RENAME_ACTION} ${name}`, exact: true });
}
function correctBalanceField(page: Page, name: string): ReturnType<Page['getByLabel']> {
  return page.getByLabel(`New opening balance for ${name}`, { exact: true });
}
function correctDateField(page: Page, name: string): ReturnType<Page['getByLabel']> {
  return page.getByLabel(`New opening date for ${name}`, { exact: true });
}
function saveCorrection(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: SUBMIT_CORRECT, exact: true });
}
function confirmDelete(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: CONFIRM_DELETE, exact: true });
}
function cancelDelete(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: CANCEL_DELETE, exact: true });
}
function deleteDialog(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('dialog', { name: `Delete ${name}?`, exact: true });
}
function statusRegion(page: Page): ReturnType<Page['locator']> {
  return page.locator('.status-message');
}
function listHeading(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('heading', { level: 2, name: HEADING_LIST, exact: true });
}

async function hasXsrfHeader(request: PwRequest): Promise<boolean> {
  const value = (await request.allHeaders())['x-xsrf-token'];
  return value !== undefined && value !== '';
}

interface OpenOptions {
  readonly accounts?: readonly WireAccount[];
  readonly limit?: number | null;
  readonly role?: RoleStub;
  readonly prepare?: (stub: LedgerStub) => void;
}

/** Stubs the capability manifest, the ledger and the role, signs in as dev-alice, opens /accounts. */
async function openStubbed(page: Page, baseURL: string | undefined, options: OpenOptions = {}): Promise<LedgerStub> {
  await stubCapabilities(page);
  const stub = await stubLedger(page, { accounts: options.accounts ?? [], limit: options.limit });
  options.prepare?.(stub);
  await stubRole(page, options.role ?? 'owner');
  await openAccounts(page, requireBase(baseURL));
  return stub;
}

const problem = (status: number, extra: Record<string, unknown> = {}): Outcome => ({
  status,
  body: { status, title: 'x', traceId: 'x', ...extra },
});

// ---------------------------------------------------------------------------------------------
// Layer 1: the journey on the real stack. No page.route anywhere in this test: every request is
// observed, never fulfilled. One test with steps (not a serial describe) so that the shared page
// keeps the CSP and console monitor of fixtures.ts.
// ---------------------------------------------------------------------------------------------

async function readUsage(page: Page): Promise<{ status: number; used: number | null; limit: number | null }> {
  return page.evaluate(async () => {
    const response = await fetch('/api/ledger/accounts', {
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
    });
    if (response.status !== 200) {
      return { status: response.status, used: null, limit: null };
    }
    const body = (await response.json()) as { usage: { used: number; limit: number | null } };
    return { status: 200, used: body.usage.used, limit: body.usage.limit };
  });
}

interface DeviceState {
  readonly url: string;
  readonly title: string;
  readonly cookieNames: string[];
  readonly cookieText: string;
  readonly localEntries: string[];
  readonly sessionEntries: string[];
  readonly databases: string[];
}

async function readDeviceState(page: Page, context: BrowserContext): Promise<DeviceState> {
  const cookies = await context.cookies(); // never document.cookie: it misses HttpOnly cookies
  const inPage = await page.evaluate(async () => {
    if (typeof indexedDB.databases !== 'function') {
      throw new Error('indexedDB.databases is not available: the IndexedDB check cannot run.');
    }
    const databases = await indexedDB.databases();
    return {
      title: document.title,
      localEntries: Object.entries(window.localStorage).flat(),
      sessionEntries: Object.entries(window.sessionStorage).flat(),
      databases: databases.map((database) => database.name ?? '(unnamed)'),
    };
  });
  return {
    url: page.url(),
    cookieNames: cookies.map((cookie) => cookie.name),
    cookieText: cookies.map((cookie) => `${cookie.name}=${cookie.value}`).join('\n'),
    ...inPage,
  };
}

/**
 * The at-limit path renames an account of Marco's space and must give the name back, also when a later
 * step fails (#417 fix). Set right before the rename is sent, cleared once the name is restored. One
 * journey runs at a time per worker, so a module-level record is safe.
 */
let pendingRestore: { readonly from: string; readonly to: string } | null = null;

async function submitRename(page: Page, from: string, to: string): Promise<{ request: PwRequest; status: number }> {
  await page.getByRole('button', { name: `${RENAME_ACTION} ${from}`, exact: true }).click();
  const field = page.getByLabel(`New name for ${from}`, { exact: true });
  await expect(field).toBeFocused();
  await field.fill(to);
  const requested = page.waitForRequest(isPutRequest);
  const responded = page.waitForResponse((response) => isPutRequest(response.request()));
  await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
  return { request: await requested, status: (await responded).status() };
}

test.afterEach(async ({ page }) => {
  const restore = pendingRestore;
  if (restore === null) {
    return;
  }
  // A fresh load: the failed step may have left a form, a dialog or a stale list open.
  await page.goto('/accounts');
  await expect(page.locator('.limit-use')).toBeVisible();
  if ((await heading(page, restore.to).count()) === 0) {
    pendingRestore = null; // the rename never took effect: nothing to give back
    return;
  }
  const { status } = await submitRename(page, restore.to, restore.from);
  expect(status, `restoring the name "${restore.from}" after a failed journey`).toBe(200);
  await expect(heading(page, restore.from)).toBeVisible();
  pendingRestore = null;
});

test('accounts journey on the real stack', async ({ page, context, browser, baseURL, monitor }, testInfo) => {
  test.setTimeout(300_000);
  pendingRestore = null;
  monitor.allowConsoleErrors = true; // browsers log the real 409 refusal as a console error
  const base = requireBase(baseURL);
  const projectName = testInfo.project.name;
  const owner = accountsOwnerFor(projectName);
  const otherUser = otherAccountsOwnerFor(projectName);
  const requiresFull = accountsJourneyRequiresFullPath();
  const proved = new Set<JourneyFact>();
  const prove = (fact: JourneyFact): void => {
    proved.add(fact);
  };
  const token = randomBytes(4).toString('hex');
  const canary = `Canary-${token}`;
  const createdNames: string[] = [];
  // Only what this run created, found by its own 201 answers; the only accounts it may delete (S393-01).
  const ownAccounts: { id: string; name: string; currency: string }[] = [];
  const everCreatedIds: string[] = [];
  const observedDeletes: string[] = [];
  let observedCorrections = 0;
  let observed201 = 0;
  page.on('request', (request) => {
    if (isDeleteRequest(request)) {
      observedDeletes.push(new URL(request.url()).pathname);
    } else if (isCorrectRequest(request)) {
      observedCorrections += 1;
    }
  });

  await signIn(page, base, owner);
  const start = await readUsage(page);
  expect(start.status, 'the list answers 200 before the journey starts').toBe(200);
  if (start.used === null) {
    throw new Error('The accounts journey needs a readable list.');
  }
  const choice = choosePath(start.used, start.limit, requiresFull);
  if (!choice.ok) {
    throw new Error(choice.message); // before any write
  }
  const path = choice.path;
  const limit = start.limit ?? 0;
  const report = pathReport(path, projectName, start.used, limit, requiresFull);
  testInfo.annotations.push({ type: 'accounts-journey-path', description: report });
  console.log(`accounts-journey-path: ${report}`);

  const listLoaded = page.waitForResponse((response) => isListRequest(response.request()));
  await page.goto('/accounts');
  expect((await listLoaded).status()).toBe(200);
  await expect(page.getByRole('heading', { level: 1, name: 'Accounts' })).toBeVisible();
  const limitUse = page.locator('.limit-use');
  await expect(limitUse).toHaveText(usageText(start.used, limit));

  await test.step('the empty state', async () => {
    if (path !== 'full') {
      return;
    }
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    await expect(submitButton(page)).toBeVisible();
    prove('empty-state');
  });

  await test.step('create accounts until the limit is used', async () => {
    const specs = [
      { name: `Journey EUR ${token}`, currency: 'EUR', balance: '1250.00', date: '2026-12-01', minor: 125000, shown: '1,250.00 EUR' },
      { name: `Journey JPY ${token}`, currency: 'JPY', balance: '5000', date: '2026-12-01', minor: 5000, shown: '5,000 JPY' },
    ] as const;
    // The create into the place a deletion frees comes later, so it is not part of this step.
    const toCreate = path === 'at-limit' ? 0 : expectedCreates(path, start.used ?? 0, limit) - 1;
    let used = start.used ?? 0;
    for (let index = 0; index < toCreate; index += 1) {
      const template = specs[index % 2] ?? specs[0];
      const name = index < 2 ? template.name : `${template.name} ${String(index)}`;
      await fillCreate(page, { name, currency: template.currency, balance: template.balance, date: template.date });
      const { request, status, id } = await submitCreate(page);
      expect(request.postDataJSON() as unknown).toEqual({
        name,
        currency: template.currency,
        openingBalance: { amountMinor: template.minor, currency: template.currency },
        openingDate: template.date,
      });
      expect(String(request.postData())).toContain(`"amountMinor":${String(template.minor)},`);
      expect(await hasXsrfHeader(request), 'the create carries X-XSRF-TOKEN').toBe(true);
      expect(status).toBe(201);
      expect(id, 'the 201 answer carries the id of the new account').not.toBeNull();
      observed201 += 1;
      used += 1;
      createdNames.push(name);
      if (id !== null) {
        ownAccounts.push({ id, name, currency: template.currency });
        everCreatedIds.push(id);
      }
      await expect(heading(page, name)).toBeFocused();
      await expect(itemOf(page, name)).toContainText(template.shown);
      await expect(limitUse).toHaveText(usageText(used, limit));
      if (used >= limit) {
        await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toBeVisible();
      }
    }
    if (toCreate > 0) {
      prove('create-request-exact');
      prove('create-listed');
    }
    expect(observed201, 'the 201 answers observed so far').toBe(toCreate);
  });

  await test.step('the account beyond the limit is refused with the real 409', async () => {
    await expect(limitUse).toHaveText(usageText(limit, limit));
    await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toBeVisible();
    const thirdName = `Third ${token}`;
    createdNames.push(thirdName);
    await fillCreate(page, { name: thirdName, currency: 'EUR' });
    const { request, status } = await submitCreate(page);
    expect(await hasXsrfHeader(request), 'the refused create carries X-XSRF-TOKEN').toBe(true);
    expect(status, 'a real 409: not 403 (antiforgery and the owner policy passed)').toBe(409);
    prove('limit-refused-409');
    await expect(page.getByRole('alert').filter({ hasText: limitRefusedText(limit) })).toBeVisible();
    await expect(page.locator('.account')).toHaveCount(limit);
    await expect(limitUse).toHaveText(usageText(limit, limit));
    await expect(nameField(page)).toHaveValue(thirdName);
    await expect(submitButton(page)).toBeFocused();
    prove('limit-message');
  });

  // The rename targets an account of this run (full, topped-up) so Marco's own is never touched. At
  // the limit the run has none of its own: the first listed one is renamed and restored at the end.
  // Once #417 ships an account may hold transactions: then it offers neither Correct nor Delete. The
  // at-limit path takes an account that offers both when one exists; otherwise every account is locked
  // and the path proves that (variant `locked`) instead of the two cancellations.
  let original = ownAccounts[0]?.name ?? '';
  let variant: LimitVariant = 'controls';
  if (path === 'at-limit') {
    const listedNames = (await page.locator('.account h3').allTextContents()).map((text) => text.trim());
    const rows: ListedAccountControls[] = [];
    for (const name of listedNames) {
      rows.push({
        name,
        offersCorrect: (await correctButton(page, name).count()) > 0,
        offersDelete: (await deleteButton(page, name).count()) > 0,
      });
    }
    const target = chooseRenameTarget(rows);
    if (!target.ok) {
      throw new Error(target.message); // before any rename
    }
    original = target.name;
    variant = target.variant;
    console.log(`accounts-journey-at-limit-variant: ${variant}`);
  }
  expect(original, 'the account the rename targets has a name').not.toBe('');

  async function renameFirst(from: string, to: string): Promise<{ request: PwRequest; status: number }> {
    return submitRename(page, from, to);
  }

  await test.step('rename the first account to a canary name', async () => {
    if (path === 'at-limit') {
      pendingRestore = { from: original, to: canary }; // the afterEach gives the name back on any failure
    }
    const { request, status } = await renameFirst(original, canary);
    expect(request.postDataJSON() as unknown).toEqual({ name: canary });
    expect(await hasXsrfHeader(request), 'the rename carries X-XSRF-TOKEN').toBe(true);
    expect(status).toBe(200);
    prove('rename-put-200');
    const renamed = ownAccounts[0];
    if (path !== 'at-limit' && renamed !== undefined) {
      renamed.name = canary;
    }
    await expect(heading(page, canary)).toBeVisible();
    prove('rename-listed');
    await expect(page.getByRole('button', { name: `${RENAME_ACTION} ${canary}`, exact: true })).toBeFocused();
  });

  await test.step('a cancelled rename changes nothing', async () => {
    await page.getByRole('button', { name: `${RENAME_ACTION} ${canary}`, exact: true }).click();
    await expect(page.getByLabel(`New name for ${canary}`, { exact: true })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(heading(page, canary)).toBeVisible();
    await expect(page.getByRole('button', { name: `${RENAME_ACTION} ${canary}`, exact: true })).toBeFocused();
    await expect(page.getByRole('button', { name: CANCEL_RENAME, exact: true })).toHaveCount(0);
    prove('rename-cancelled');
  });

  await test.step('nothing about the accounts is kept on the device', async () => {
    // The positive anchor first: the canary is on screen, so the absence checks look at real data.
    await expect(heading(page, canary)).toBeVisible();
    const state = await readDeviceState(page, context);
    const allowlist = readAllowlist();
    const secrets = [canary, ...createdNames, '1,250.00', '1250.00', '125000', 'Owner'];
    const haystack = [
      state.url,
      state.title,
      state.cookieText,
      ...state.localEntries,
      ...state.sessionEntries,
      ...state.databases,
    ].join('\n');
    for (const secret of secrets) {
      expect(haystack, `device state holds "${secret}"`).not.toContain(secret);
    }
    expect(state.cookieNames.filter((name) => !isAllowed(allowlist, 'cookie', name))).toEqual([]);
    expect(state.localEntries).toEqual([]);
    expect(state.sessionEntries).toEqual([]);
    expect(state.databases).toEqual([]);
    prove('storage-clean');
  });

  await test.step('leaving the page and returning asks the server again', async () => {
    await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Home' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Decisya' })).toBeVisible();
    const again = page.waitForRequest(isListRequest);
    await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Accounts' }).click();
    await again;
    await expect(heading(page, canary)).toBeVisible();
    prove('no-client-cache');
  });

  await test.step('the other user does not see these accounts', async () => {
    const otherContext = await browser.newContext({ baseURL: base, ignoreHTTPSErrors: true });
    try {
      const otherPage = await otherContext.newPage();
      await signIn(otherPage, base, otherUser);
      const loaded = otherPage.waitForResponse((response) => isListRequest(response.request()));
      await otherPage.goto('/accounts');
      expect((await loaded).status(), 'the other user list answers 200').toBe(200);
      // The positive anchor: the other user's own list has loaded, then the absence is checked.
      await expect(otherPage.locator('.limit-use')).toBeVisible();
      for (const name of [canary, ...createdNames]) {
        await expect(otherPage.getByText(name)).toHaveCount(0);
      }
      expect(await otherPage.content()).not.toContain(canary);
      prove('isolation');
    } finally {
      await otherContext.close();
    }
  });

  await test.step('a cancelled correction changes nothing', async () => {
    if (variant === 'locked') {
      // Every listed account holds transactions: the page says so and offers neither control.
      await expect(itemOf(page, canary)).toContainText(HAS_TRANSACTIONS_SENTENCE);
      await expect(renameButton(page, canary)).toBeVisible();
      await expect(correctButton(page, canary)).toHaveCount(0);
      await expect(deleteButton(page, canary)).toHaveCount(0);
      prove('locked-by-transactions');
      return;
    }
    await correctButton(page, canary).click();
    await expect(correctBalanceField(page, canary)).toBeFocused();
    const before = observedCorrections;
    await page.keyboard.press('Escape');
    await expect(correctBalanceField(page, canary)).toHaveCount(0);
    await expect(correctButton(page, canary)).toBeFocused();
    expect(observedCorrections, 'no PUT of an opening balance was sent').toBe(before);
    prove('correct-cancelled');
  });

  await test.step('a cancelled delete changes nothing', async () => {
    if (variant === 'locked') {
      return; // proved as `locked-by-transactions` in the correction step
    }
    await deleteButton(page, canary).click();
    await expect(deleteDialog(page, canary)).toBeVisible();
    await expect(cancelDelete(page)).toBeFocused();
    await expect(confirmDelete(page)).not.toBeFocused();
    const before = observedDeletes.length;
    await cancelDelete(page).click();
    await expect(deleteDialog(page, canary)).toHaveCount(0);
    await expect(deleteButton(page, canary)).toBeFocused();
    await expect(heading(page, canary)).toBeVisible();
    expect(observedDeletes.length, 'no DELETE was sent').toBe(before);
    prove('delete-cancelled');
  });

  /** Opens the confirmation by the control's exact name, confirms, and returns what the browser sent. */
  async function deleteConfirmed(name: string): Promise<{ request: PwRequest; status: number }> {
    await deleteButton(page, name).click();
    await expect(deleteDialog(page, name)).toBeVisible();
    await expect(page.getByText(DELETE_CONFIRM_BODY)).toBeVisible();
    await expect(cancelDelete(page)).toBeFocused();
    const requested = page.waitForRequest(isDeleteRequest);
    const responded = page.waitForResponse((response) => isDeleteRequest(response.request()));
    await confirmDelete(page).click();
    return { request: await requested, status: (await responded).status() };
  }

  await test.step('correct the last account of this run to a date about 30 days ahead', async () => {
    if (path === 'at-limit') {
      return;
    }
    const target = ownAccounts.at(-1);
    if (target === undefined) {
      throw new Error('The journey has no account of its own to correct.');
    }
    // The test's own clock, in test code only: the page never computes a date.
    const ahead = new Date(Date.now() + 30 * 86_400_000).toISOString().slice(0, 10);
    const [typed, minor, shown] = target.currency === 'JPY' ? (['5100', 5100, '5,100 JPY'] as const) : (['1300.00', 130000, '1,300.00 EUR'] as const);
    await correctButton(page, target.name).click();
    await expect(correctBalanceField(page, target.name)).toBeFocused();
    await correctBalanceField(page, target.name).fill(typed);
    await correctDateField(page, target.name).fill(ahead);
    const requested = page.waitForRequest(isCorrectRequest);
    const responded = page.waitForResponse((response) => isCorrectRequest(response.request()));
    await saveCorrection(page).click();
    const request = await requested;
    const response = await responded;
    expect(request.postDataJSON() as unknown).toEqual({
      openingBalance: { amountMinor: minor, currency: target.currency },
      openingDate: ahead,
    });
    expect(String(request.postData())).toContain(`"amountMinor":${String(minor)},`);
    expect(new URL(request.url()).pathname).toBe(`/api/ledger/accounts/${target.id}/opening-balance`);
    expect(await hasXsrfHeader(request), 'the correction carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(200);
    prove('correct-put-200');
    const answer = (await response.json()) as { id: string; openingDateDaysAhead: number | null };
    expect(answer.id).toBe(target.id);
    const daysAhead = answer.openingDateDaysAhead ?? -1;
    expect(daysAhead, 'about 30 days: exact boundaries are proved in stubs and server tests').toBeGreaterThanOrEqual(29);
    expect(daysAhead).toBeLessThanOrEqual(31);
    await expect(itemOf(page, target.name)).toContainText(shown);
    prove('correct-listed');
    // The page shows the server's count, in the list and once in the polite region.
    await expect(itemOf(page, target.name)).toContainText(futureDateWarning(daysAhead));
    await expect(statusRegion(page)).toHaveText(futureDateWarning(daysAhead));
    await expect(correctButton(page, target.name)).toBeFocused();
    prove('future-warning');
  });

  await test.step('delete one account of this run at the limit', async () => {
    if (path === 'at-limit') {
      return;
    }
    const target = ownAccounts.at(-1);
    if (target === undefined) {
      throw new Error('The journey has no account of its own to delete.');
    }
    await expect(limitUse).toHaveText(usageText(limit, limit));
    const { request, status } = await deleteConfirmed(target.name);
    expect(new URL(request.url()).pathname).toBe(`/api/ledger/accounts/${target.id}`);
    expect(await hasXsrfHeader(request), 'the delete carries X-XSRF-TOKEN').toBe(true);
    expect(request.postData(), 'a delete sends no body').toBeNull();
    expect(status).toBe(204);
    prove('delete-204');
    ownAccounts.pop();
    await expect(heading(page, target.name)).toHaveCount(0);
    await expect(limitUse).toHaveText(usageText(limit - 1, limit));
    await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toHaveCount(0);
    await expect(listHeading(page)).toBeFocused();
    await expect(statusRegion(page)).toHaveText(deletedText(target.name));
  });

  await test.step('the freed place takes a new account', async () => {
    if (path === 'at-limit') {
      return;
    }
    const name = `Journey Again ${token}`;
    await fillCreate(page, { name, currency: 'EUR' });
    const { status, id } = await submitCreate(page);
    expect(status).toBe(201);
    expect(id).not.toBeNull();
    observed201 += 1;
    createdNames.push(name);
    if (id !== null) {
      ownAccounts.push({ id, name, currency: 'EUR' });
      everCreatedIds.push(id);
    }
    await expect(heading(page, name)).toBeFocused();
    await expect(limitUse).toHaveText(usageText(limit, limit));
    prove('freed-place-used');
  });

  await test.step('delete every account of this run, and nothing else', async () => {
    if (path === 'at-limit') {
      return;
    }
    const listed = (await page.locator('.account h3').allTextContents()).map((text) => text.trim());
    const ownNames = ownAccounts.map((own) => own.name);
    if (path === 'full') {
      // A fresh space holds only this run's accounts: any other name fails the run, it is never deleted.
      expect(foreignNames(ownNames, listed), 'names of this space that this run did not create').toEqual([]);
    }
    const names = deletableNames(ownNames, listed);
    expect(names.length, 'every account of this run is listed').toBe(ownAccounts.length);
    for (const name of names) {
      const { request, status } = await deleteConfirmed(name);
      const own = ownAccounts.find((candidate) => candidate.name === name);
      expect(new URL(request.url()).pathname).toBe(`/api/ledger/accounts/${own?.id ?? 'unknown'}`);
      expect(status).toBe(204);
      await expect(heading(page, name)).toHaveCount(0);
    }
    ownAccounts.length = 0;
    const kept = path === 'full' ? 0 : (start.used ?? 0);
    if (path === 'full') {
      await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    }
    await expect(page.locator('.account')).toHaveCount(kept);
    await expect(limitUse).toHaveText(usageText(kept, limit));
    prove('journey-accounts-removed');
  });

  await test.step('restore the original name', async () => {
    if (path !== 'at-limit') {
      return;
    }
    const { request, status } = await renameFirst(canary, original);
    expect(request.postDataJSON() as unknown).toEqual({ name: original });
    expect(status).toBe(200);
    await expect(heading(page, original)).toBeVisible();
    pendingRestore = null;
    prove('rename-restored');
  });

  // Only accounts this run created were deleted, found by the ids of its own 201 answers (S393-01).
  expect(deletesOutsideRun(everCreatedIds, observedDeletes), 'DELETE addresses of accounts this run did not create').toEqual([]);
  if (path === 'at-limit') {
    expect(observedDeletes, 'the at-limit path sends no DELETE').toEqual([]);
    expect(observedCorrections, 'the at-limit path sends no PUT of an opening balance').toBe(0);
  }
  expect(observed201, 'the 201 answers observed').toBe(expectedCreates(path, start.used ?? 0, limit));

  const { missing, extra } = compareFacts(path, proved, variant);
  expect({ missing, extra }, `facts proved on the ${path} path (${variant})`).toEqual({ missing: [], extra: [] });
});

// ---------------------------------------------------------------------------------------------
// Layer 2: stubbed API answers.
// ---------------------------------------------------------------------------------------------

test.describe('amounts become exact minor units', () => {
  const cases: readonly [string, string, string, number, string][] = [
    ['EUR', 'EUR', '1250.00', 125000, '1,250.00 EUR'],
    ['EUR', 'EUR', '0.07', 7, '0.07 EUR'],
    ['EUR', 'EUR', '1250', 125000, '1,250.00 EUR'],
    ['EUR', 'EUR', '-45.50', -4550, '-45.50 EUR'],
    ['JPY', 'JPY', '5000', 5000, '5,000 JPY'],
    ['KWD', 'KWD', '1500.000', 1500000, '1,500.000 KWD'],
    ['CLF', 'CLF', '1.2345', 12345, '1.2345 CLF'],
    ['EUR', 'EUR', '90071992547409.91', 9007199254740991, '90,071,992,547,409.91 EUR'],
  ];
  for (const [label, currency, typed, minor, shown] of cases) {
    test(`${label} ${typed} is sent as ${String(minor)}`, async ({ page, baseURL }) => {
      const stub = await openStubbed(page, baseURL, { limit: 5 });
      const name = `Amount ${typed}`;
      await fillCreate(page, { name, currency, balance: typed, date: '2026-12-01' });
      const { request, status } = await submitCreate(page);
      expect(status).toBe(201);
      expect(request.postDataJSON() as unknown).toEqual({
        name,
        currency,
        openingBalance: { amountMinor: minor, currency },
        openingDate: '2026-12-01',
      });
      expect(String(request.postData())).toContain(`"amountMinor":${String(minor)},`);
      expect(await hasXsrfHeader(request)).toBe(true);
      expect(stub.posts).toHaveLength(1);
      await expect(itemOf(page, name)).toContainText(shown);
      await expect(heading(page, name)).toBeFocused();
    });
  }

  test('an account without an opening balance sends neither opening member and shows 0.00', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { limit: 5 });
    await fillCreate(page, { name: 'Savings', currency: 'CHF' });
    const { request, status } = await submitCreate(page);
    expect(status).toBe(201);
    expect(request.postDataJSON() as unknown).toEqual({ name: 'Savings', currency: 'CHF' });
    await expect(itemOf(page, 'Savings')).toContainText('0.00 CHF');
    await expect(nameField(page)).toHaveValue('');
  });
});

test.describe('field errors send nothing', () => {
  const cases: readonly [string, CreateSpec, string, 'name' | 'currency' | 'balance' | 'date'][] = [
    ['an empty name', { name: '', currency: 'EUR' }, FIELD_NAME_EMPTY, 'name'],
    ['a name of only spaces', { name: '   ', currency: 'EUR' }, FIELD_NAME_EMPTY, 'name'],
    ['a name of 81 characters', { name: 'a'.repeat(81), currency: 'EUR' }, FIELD_NAME_TOO_LONG, 'name'],
    ['no currency', { name: 'Trip', currency: '' }, FIELD_CURRENCY_EMPTY, 'currency'],
    ['an amount with no date', { name: 'Trip', currency: 'EUR', balance: '10.00' }, FIELD_DATE_NEEDED, 'date'],
    ['a date with no amount', { name: 'Trip', currency: 'EUR', date: '2026-12-01' }, FIELD_AMOUNT_NEEDED, 'balance'],
    ['an amount that is not a number', { name: 'Trip', currency: 'EUR', balance: 'abc', date: '2026-12-01' }, FIELD_AMOUNT_NOT_A_NUMBER, 'balance'],
    ['too many decimals in EUR', { name: 'Trip', currency: 'EUR', balance: '12.505', date: '2026-12-01' }, decimalsText('EUR', 2), 'balance'],
    ['0.001 in EUR', { name: 'Trip', currency: 'EUR', balance: '0.001', date: '2026-12-01' }, decimalsText('EUR', 2), 'balance'],
    ['trailing zeros in EUR', { name: 'Trip', currency: 'EUR', balance: '12.500', date: '2026-12-01' }, decimalsText('EUR', 2), 'balance'],
    ['decimals in JPY', { name: 'Trip', currency: 'JPY', balance: '5000.5', date: '2026-12-01' }, decimalsText('JPY', 0), 'balance'],
    ['four decimals in KWD', { name: 'Trip', currency: 'KWD', balance: '1.0005', date: '2026-12-01' }, decimalsText('KWD', 3), 'balance'],
    ['an amount beyond the range', { name: 'Trip', currency: 'EUR', balance: '90071992547409.92', date: '2026-12-01' }, FIELD_AMOUNT_TOO_LARGE, 'balance'],
    ['a date in the wrong format', { name: 'Trip', currency: 'EUR', balance: '10.00', date: '01/12/2026' }, FIELD_DATE_FORMAT, 'date'],
    ['a date that does not exist', { name: 'Trip', currency: 'EUR', balance: '10.00', date: '2026-02-30' }, FIELD_DATE_FORMAT, 'date'],
  ];
  for (const [label, spec, message, field] of cases) {
    test(label, async ({ page, baseURL }) => {
      const stub = await openStubbed(page, baseURL, { limit: 5 });
      await fillCreate(page, spec);
      await submitButton(page).click();
      const target = { name: nameField, currency: currencyField, balance: balanceField, date: dateField }[field](page);
      await expect(page.locator('.field-error').filter({ hasText: message })).toBeVisible();
      await expect(target).toHaveAttribute('aria-invalid', 'true');
      await expect(target).toHaveAccessibleDescription(new RegExp(message.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')));
      await expect(target).toBeFocused();
      expect(stub.posts).toHaveLength(0);
    });
  }

  test('changing the currency checks the typed amount again', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { limit: 5 });
    await fillCreate(page, { name: 'Trip', currency: 'EUR', balance: '5000.50', date: '2026-12-01' });
    await currencyField(page).selectOption('JPY');
    await expect(page.locator('.field-error').filter({ hasText: decimalsText('JPY', 0) })).toBeVisible();
    await expect(balanceField(page)).toHaveAttribute('aria-invalid', 'true');
    await expect(balanceField(page)).toHaveValue('5000.50');
    await submitButton(page).click();
    expect(stub.posts).toHaveLength(0);
    await currencyField(page).selectOption('EUR');
    await expect(page.locator('.field-error')).toHaveCount(0);
    await submitButton(page).click();
    await expect.poll(() => stub.posts.length).toBe(1);
    expect(stub.posts[0]).toMatchObject({ currency: 'EUR', openingBalance: { amountMinor: 500050 } });
  });
});

test('a double submit sends one request and exposes the unavailable state', async ({ page, baseURL }) => {
  let release: () => void = () => undefined;
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  const held = account({ id: '00000000-0000-4000-8000-0000000000aa', name: 'Held' });
  const stub = await openStubbed(page, baseURL, {
    limit: 5,
    prepare: (prepared) => {
      prepared.postOutcome = async () => {
        await gate;
        prepared.accounts.push(held);
        return { status: 201, body: held };
      };
    },
  });
  await fillCreate(page, { name: 'Held', currency: 'EUR' });
  const button = submitButton(page);
  await button.click();
  await expect.poll(() => stub.posts.length).toBe(1);
  await expect(button).toHaveAttribute('aria-disabled', 'true');
  await button.click({ force: true });
  await page.keyboard.press('Enter');
  expect(stub.posts).toHaveLength(1);
  release();
  await expect(heading(page, 'Held')).toBeVisible();
  await expect(button).not.toHaveAttribute('aria-disabled', 'true');
  expect(stub.posts).toHaveLength(1);
});

test('names render as literal text, never as markup (M342-04 b)', async ({ page, baseURL }) => {
  const dialogs: string[] = [];
  page.on('dialog', (dialog) => {
    dialogs.push(dialog.message());
    void dialog.dismiss();
  });
  await openStubbed(page, baseURL, { limit: 5 });
  const names = ['<b>Trip</b> & co', '"><img src=x onerror=alert(1)>', 'Evil ‮name'];
  for (const [index, name] of names.entries()) {
    await fillCreate(page, { name, currency: 'EUR' });
    const { status } = await submitCreate(page);
    expect(status).toBe(201);
    await expect(page.locator('.account h3').nth(index)).toHaveText(name);
  }
  await expect(page.locator('.account-list b, .account-list img')).toHaveCount(0);
  await expect(page.locator('.account h3').first()).toHaveText('<b>Trip</b> & co');
  expect(dialogs).toEqual([]);
  await expect(page).toHaveTitle('Accounts – Decisya');
});

test.describe('refusals and failures use fixed messages', () => {
  test('a 400 shows one fixed message and keeps what was typed', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (stub) => {
        stub.postOutcome = () => problem(400, { code: 'ledger.name_invalid', detail: 'SECRET DETAIL' });
      },
    });
    await fillCreate(page, { name: 'Trip', currency: 'EUR', balance: '10.00', date: '2026-12-01' });
    await submitButton(page).click();
    const alert = page.getByRole('alert');
    await expect(alert).toHaveText(CREATE_INVALID);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
    await expect(nameField(page)).toHaveValue('Trip');
    await expect(balanceField(page)).toHaveValue('10.00');
  });

  test('a write 403 shows the owner-only message and reads the role again', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    let roleReads = 0;
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === '/api/tenancy/me') {
        roleReads += 1;
      }
    });
    await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (stub) => {
        stub.postOutcome = () => problem(403);
      },
    });
    await fillCreate(page, { name: 'Trip', currency: 'EUR' });
    await submitButton(page).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
    await expect.poll(() => roleReads).toBe(2);
  });

  test('a 403 re-fetches the manifest once and turns the page into the denial page when the key is gone', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    let allowed = true;
    await page.route('**/api/capabilities', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ capabilities: { 'ledger.transactions': allowed, 'forecasting.scenarios': false } }),
      }),
    );
    const stub = await stubLedger(page, { accounts: [], limit: 5 });
    stub.postOutcome = () => problem(403);
    await stubRole(page, 'owner');
    await openAccounts(page, requireBase(baseURL));
    await fillCreate(page, { name: 'Trip', currency: 'EUR' });
    allowed = false;
    await submitButton(page).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
  });

  test('a 409 names the limit of the server, not one of the page', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      accounts: [everyday(), travel()],
      limit: 5,
      prepare: (stub) => {
        stub.postOutcome = () => problem(409, { code: 'ledger.account_limit_reached', limit: 5 });
      },
    });
    await fillCreate(page, { name: 'Third', currency: 'EUR' });
    await submitButton(page).click();
    await expect(page.getByRole('alert')).toHaveText(limitRefusedText(5));
    await expect(page.getByRole('alert')).toContainText('at most 5 accounts');
    await expect(submitButton(page)).toBeFocused();
    await expect(nameField(page)).toHaveValue('Third');
  });

  test('another tab created the account first: the refusal is shown and the list is reloaded', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      accounts: [everyday()],
      limit: 2,
      prepare: (stub) => {
        stub.postOutcome = () => {
          stub.accounts.push(travel());
          return problem(409, { code: 'ledger.account_limit_reached', limit: 2 });
        };
      },
    });
    await expect(page.locator('.limit-use')).toHaveText(usageText(1, 2));
    await fillCreate(page, { name: 'Third', currency: 'EUR' });
    await submitButton(page).click();
    await expect(page.getByRole('alert').filter({ hasText: limitRefusedText(2) })).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    await expect(page.locator('.account')).toHaveCount(2);
  });

  test('a 500 shows one generic message, no server text, and reloads the list', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (prepared) => {
        prepared.postOutcome = () => problem(500, { detail: 'SECRET DETAIL' });
      },
    });
    const before = stub.listCount;
    await fillCreate(page, { name: 'Trip', currency: 'EUR' });
    await submitButton(page).click();
    await expect(page.getByRole('alert')).toHaveText(CREATE_FAILED);
    await expect.poll(() => stub.listCount).toBeGreaterThan(before);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('a limit of null shows the use alone', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], limit: null });
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, null));
    await expect(page.locator('.limit-use')).not.toContainText(' of ');
    await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toHaveCount(0);
  });

  test('a negative balance is shown as negative', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, {
      accounts: [account({ balance: { amountMinor: -4550, currency: 'EUR' } })],
    });
    await expect(itemOf(page, 'Everyday')).toContainText('-45.50 EUR');
  });
});

test.describe('rename', () => {
  test('a rename succeeds and focus returns to the control with the new name', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    const field = page.getByLabel('New name for Everyday', { exact: true });
    await expect(field).toBeFocused();
    await expect(field).toHaveValue('Everyday');
    await field.fill('Household');
    const requested = page.waitForRequest(isPutRequest);
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    const request = await requested;
    expect(request.postDataJSON() as unknown).toEqual({ name: 'Household' });
    expect(await hasXsrfHeader(request)).toBe(true);
    await expect(heading(page, 'Household')).toBeVisible();
    await expect(itemOf(page, 'Household')).toContainText('1,250.00 EUR');
    await expect(page.getByRole('button', { name: 'Rename Household', exact: true })).toBeFocused();
    expect(stub.puts).toHaveLength(1);
  });

  test('each rename control names its account, and only the name is editable', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await expect(page.getByRole('button', { name: 'Rename Everyday', exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Rename Travel', exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Rename Travel', exact: true }).click();
    await expect(page.getByLabel('New name for Travel', { exact: true })).toBeFocused();
    await expect(page.locator('.rename-form input, .rename-form select')).toHaveCount(1);
    await expect(itemOf(page, 'Travel')).toContainText('JPY');
  });

  test('Cancel closes the form and returns focus to the rename control', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    await page.getByRole('button', { name: CANCEL_RENAME, exact: true }).click();
    await expect(page.getByRole('button', { name: 'Rename Everyday', exact: true })).toBeFocused();
    expect(stub.puts).toHaveLength(0);
  });

  for (const [label, text, message] of [
    ['an empty name', '   ', FIELD_NAME_EMPTY],
    ['a name of 81 characters', 'a'.repeat(81), FIELD_NAME_TOO_LONG],
  ] as const) {
    test(`${label} is refused next to the field and sends nothing`, async ({ page, baseURL }) => {
      const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
      await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
      const field = page.getByLabel('New name for Everyday', { exact: true });
      await field.fill(text);
      await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
      await expect(page.locator('.field-error').filter({ hasText: message })).toBeVisible();
      await expect(field).toHaveAttribute('aria-invalid', 'true');
      await expect(field).toBeFocused();
      expect(stub.puts).toHaveLength(0);
    });
  }

  test('a 404 closes the form, reloads the list and shows the fixed message', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (prepared) => {
        prepared.putOutcome = () => problem(404);
      },
    });
    const before = stub.listCount;
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    await page.getByLabel('New name for Everyday', { exact: true }).fill('Gone');
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText(RENAME_NOT_FOUND);
    await expect(page.getByRole('button', { name: SUBMIT_RENAME, exact: true })).toHaveCount(0);
    await expect.poll(() => stub.listCount).toBeGreaterThan(before);
  });

  test('a 400 and a 403 stay in the rename form', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    const field = page.getByLabel('New name for Everyday', { exact: true });
    await field.fill('Household');
    stub.putOutcome = () => problem(400, { code: 'ledger.name_invalid' });
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText(RENAME_INVALID);
    await expect(field).toHaveValue('Household');
    stub.putOutcome = () => problem(403);
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
  });
});

test.describe('the member view is read-only', () => {
  const writeControls = ['main input', 'main select', 'main textarea', 'main button'];

  async function expectNoWriteControls(page: Page): Promise<void> {
    for (const selector of writeControls) {
      await expect(page.locator(selector)).toHaveCount(0);
    }
    await expect(page.getByRole('button', { name: SUBMIT_CREATE })).toHaveCount(0);
    await expect(page.getByRole('heading', { level: 2, name: 'Add an account' })).toHaveCount(0);
  }

  test('a member sees the list, the use and the statement, and no control in the page or the tab order', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], role: 'member' });
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    await expect(itemOf(page, 'Everyday')).toContainText('1,250.00 EUR');
    await expect(itemOf(page, 'Travel')).toContainText('5,000 JPY');
    await expect(page.getByText(MEMBER_STATEMENT)).toBeVisible();
    await expectNoWriteControls(page);
    // The only stops in main are each row's link to its transactions (#417): after the nav's own
    // "Transactions" and "Categories" (#461) links come the two row links, then the footer. No
    // control takes focus.
    await page.getByRole('link', { name: 'Accounts' }).first().focus();
    const stops: { label: string; inMain: boolean }[] = [];
    for (let index = 0; index < 6; index += 1) {
      await page.keyboard.press('Tab');
      stops.push(
        await page.evaluate(() => {
          const active = document.activeElement;
          return {
            label: active?.tagName === 'A' ? (active.textContent?.trim() ?? '') : (active?.tagName ?? ''),
            inMain: (active?.closest('main') ?? null) !== null,
          };
        }),
      );
    }
    expect(stops.map((stop) => stop.inMain)).toEqual([false, false, true, true, false, false]);
    expect(stops[0]?.label).toBe('Transactions');
    expect(stops[1]?.label).toBe('Categories');
    expect(stops[2]?.label).toBe('Transactions of Everyday');
    expect(stops[3]?.label).toBe('Transactions of Travel');
  });

  test('an owner is not shown the member statement', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday()], role: 'owner' });
    await expect(submitButton(page)).toBeVisible();
    await expect(page.getByText(MEMBER_STATEMENT)).toHaveCount(0);
  });

  const roles: readonly [string, RoleStub][] = [
    ['an answer with no membership', 'no-membership'],
    ['a role in the wrong case', 'wrong-case'],
    ['a 500', 'error'],
    ['an aborted request', 'abort'],
  ];
  for (const [label, role] of roles) {
    test(`${label} leaves the list shown and no write control`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true;
      await openStubbed(page, baseURL, { accounts: [everyday(), travel()], role });
      await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
      await expect(itemOf(page, 'Everyday')).toBeVisible();
      await expect(page.getByText(MEMBER_STATEMENT)).toBeVisible();
      await expectNoWriteControls(page);
    });
  }

  test('a role lookup that never answers shows the list with no write control meanwhile', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], role: 'hang' });
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    await expectNoWriteControls(page);
  });
});

test.describe('the list fails closed and readable', () => {
  const cases: readonly [string, Outcome | 'abort', string, boolean][] = [
    ['a 401', problem(401), SESSION_ENDED, true],
    ['a 403', problem(403), LIST_FORBIDDEN, false],
    ['a 429', problem(429), TOO_MANY_REQUESTS_MESSAGE, false],
    ['a 500', problem(500, { detail: 'SECRET DETAIL' }), LIST_FAILED, false],
    ['an aborted request', 'abort', LIST_FAILED, false],
    ['a body that is not an account list', { status: 200, body: { accounts: 'nope' } }, LIST_FAILED, false],
  ];
  for (const [label, outcome, message, signInLink] of cases) {
    test(label, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true;
      await openStubbed(page, baseURL, {
        prepare: (stub) => {
          stub.listOutcome = outcome;
        },
      });
      await expect(page.getByRole('heading', { level: 1, name: 'Accounts' })).toBeVisible();
      const alert = page.getByRole('alert');
      await expect(alert).toContainText(message);
      await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
      await expect(page.locator('.account')).toHaveCount(0);
      await expect(page.getByRole('link', { name: 'Sign in' })).toHaveCount(signInLink ? 1 : 0);
      if (signInLink) {
        await expect(page.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/bff/login?returnUrl=%2Faccounts');
      }
    });
  }
});

test.describe('the page as a signed-out visitor, and as a user without the key', () => {
  test('a signed-out visitor sees the sign-in prompt and no account request is sent', async ({ page }) => {
    const calls: string[] = [];
    page.on('request', (request) => {
      const pathname = new URL(request.url()).pathname;
      if (pathname.startsWith('/api/')) {
        calls.push(pathname);
      }
    });
    const me = page.waitForResponse((response) => new URL(response.url()).pathname === '/bff/me');
    await page.goto('/accounts');
    await me;
    await expect(page.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/bff/login?returnUrl=%2Faccounts');
    await expect(page.getByRole('heading', { level: 1, name: 'Decisya' })).toBeVisible();
    expect(calls).toEqual([]);
  });

  test('a user whose plan lacks the key sees the denial page and no ledger request is sent', async ({ page, baseURL }) => {
    const calls: string[] = [];
    page.on('request', (request) => {
      const pathname = new URL(request.url()).pathname;
      if (pathname.startsWith('/api/ledger') || pathname.startsWith('/api/tenancy')) {
        calls.push(pathname);
      }
    });
    await stubCapabilities(page, false);
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto('/accounts');
    await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Accounts' })).toHaveCount(0);
    expect(calls).toEqual([]);
  });
});

test.describe('keyboard, focus and reflow (NFR-88)', () => {
  async function activeStop(page: Page): Promise<{ label: string; outlined: boolean }> {
    return page.evaluate(() => {
      const element = document.activeElement as HTMLElement | null;
      if (element === null) {
        return { label: '(none)', outlined: false };
      }
      const labelled = (element as HTMLInputElement).labels?.[0]?.textContent?.trim();
      const style = getComputedStyle(element);
      return {
        label: labelled ?? element.textContent?.trim() ?? '(none)',
        outlined: style.outlineStyle !== 'none' && style.outlineWidth !== '0px',
      };
    });
  }

  test('the tab order is skip link, header, navigation, each account\'s link and three controls, the four fields, submit', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], limit: 5 });
    await expect(page.getByRole('button', { name: 'Rename Everyday', exact: true })).toBeVisible();
    await expect(submitButton(page)).toBeVisible();
    const stops: { label: string; outlined: boolean }[] = [];
    for (let index = 0; index < 19; index += 1) {
      await page.keyboard.press('Tab');
      stops.push(await activeStop(page));
    }
    expect(stops.map((stop) => stop.label)).toEqual([
      'Skip to main content',
      'Sign out',
      'Home',
      'Accounts',
      'Transactions',
      'Categories',
      'Transactions of Everyday',
      'Rename Everyday',
      'Correct opening balance of Everyday',
      'Delete Everyday',
      'Transactions of Travel',
      'Rename Travel',
      'Correct opening balance of Travel',
      'Delete Travel',
      'Name',
      'Currency',
      'Opening balance',
      'Opening date',
      SUBMIT_CREATE,
    ]);
    // A visible focus indicator on every stop.
    expect(stops.filter((stop) => !stop.outlined).map((stop) => stop.label)).toEqual([]);
  });

  test('an account is created, renamed and a rename cancelled with the keyboard alone', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { limit: 5 });
    await nameField(page).focus();
    await page.keyboard.type('Keyboard');
    await page.keyboard.press('Tab');
    await page.keyboard.type('EUR');
    await expect(currencyField(page)).toHaveValue('EUR');
    await page.keyboard.press('Tab');
    await page.keyboard.press('Tab');
    await page.keyboard.press('Tab');
    await expect(submitButton(page)).toBeFocused();
    const requested = page.waitForRequest(isPostRequest);
    await page.keyboard.press('Enter');
    expect((await requested).postDataJSON() as unknown).toEqual({ name: 'Keyboard', currency: 'EUR' });
    await expect(heading(page, 'Keyboard')).toBeFocused();

    await page.getByRole('button', { name: 'Rename Keyboard', exact: true }).focus();
    await page.keyboard.press('Enter');
    await expect(page.getByLabel('New name for Keyboard', { exact: true })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(page.getByRole('button', { name: 'Rename Keyboard', exact: true })).toBeFocused();

    await page.keyboard.press('Enter');
    await page.keyboard.press('Control+a');
    await page.keyboard.type('Typed');
    await page.keyboard.press('Enter');
    await expect(heading(page, 'Typed')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Rename Typed', exact: true })).toBeFocused();
  });

  test('the list and the forms need no horizontal scrolling at 320 CSS pixels', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], limit: 5 });
    await page.setViewportSize({ width: 320, height: 800 });
    await expect(page.getByRole('heading', { level: 3, name: 'Everyday' })).toBeVisible();
    await submitButton(page).click();
    await expect(page.locator('.field-error').first()).toBeVisible();
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    await expect(page.getByLabel('New name for Everyday', { exact: true })).toBeVisible();
    const width = await page.evaluate(() => document.documentElement.scrollWidth);
    expect(width).toBeLessThanOrEqual(320);
  });
});

function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

// ---------------------------------------------------------------------------------------------
// #393: the future-date warning, the correction form and the delete confirmation. Stubbed answers.
// ---------------------------------------------------------------------------------------------

test.describe('the future-date warning (#393 Story 4)', () => {
  test('owner and member see the count the server sent, as text, singular and plural, and none for a past date', async ({ page, baseURL }) => {
    const past = account({ id: '00000000-0000-4000-8000-0000000000c1', name: 'Past' });
    await openStubbed(page, baseURL, { accounts: [aheadEveryday(), aheadTravel(), past], limit: 5 });
    await expect(itemOf(page, 'Everyday')).toContainText(futureDateWarning(12));
    await expect(itemOf(page, 'Travel')).toContainText('The opening date is 1 day in the future.');
    await expect(itemOf(page, 'Past')).not.toContainText('in the future');
    // The list text is static: nothing is announced on load.
    await expect(statusRegion(page)).toHaveText('');
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('a member sees the same warning and no control', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [aheadEveryday(), aheadTravel()], role: 'member' });
    await expect(itemOf(page, 'Everyday')).toContainText(futureDateWarning(12));
    await expect(itemOf(page, 'Travel')).toContainText(futureDateWarning(1));
    await expect(page.getByText(MEMBER_STATEMENT)).toBeVisible();
    await expect(page.locator('main button')).toHaveCount(0);
  });

  test('a browser clock moved far away changes nothing: the page shows the server count', async ({ page, baseURL }) => {
    await stubCapabilities(page);
    await stubLedger(page, { accounts: [aheadEveryday()] });
    await stubRole(page, 'owner');
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.clock.setFixedTime(new Date('2031-06-01T12:00:00Z'));
    await page.goto('/accounts');
    await expect(page.getByRole('heading', { level: 1, name: 'Accounts' })).toBeVisible();
    expect(await page.evaluate(() => new Date().getFullYear())).toBe(2031);
    await expect(itemOf(page, 'Everyday')).toContainText(futureDateWarning(12));
  });

  test('a saved future date is announced once in the polite region and the next write empties it', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (prepared) => {
        prepared.postOutcome = () => {
          const made = account({
            id: '00000000-0000-4000-8000-0000000000d1',
            name: 'Ahead',
            openingDate: '2027-01-06',
            openingDateDaysAhead: 30,
          });
          prepared.accounts.push(made);
          return { status: 201, body: made };
        };
      },
    });
    await fillCreate(page, { name: 'Ahead', currency: 'EUR', balance: '10.00', date: '2027-01-06' });
    const { status } = await submitCreate(page);
    expect(status).toBe(201);
    await expect(heading(page, 'Ahead')).toBeFocused();
    await expect(itemOf(page, 'Ahead')).toContainText(futureDateWarning(30));
    await expect(page.locator('.status-message[role="status"]')).toHaveText(futureDateWarning(30));
    await expect(page.getByRole('alert')).toHaveCount(0);
    // A write starts: the region is emptied, and a rename announces nothing.
    await renameButton(page, 'Ahead').click();
    await page.getByLabel('New name for Ahead', { exact: true }).fill('Ahead 2');
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    await expect(heading(page, 'Ahead 2')).toBeVisible();
    await expect(statusRegion(page)).toHaveText('');
    expect(stub.puts).toHaveLength(1);
  });

  test('a date beyond the limit is refused next to the field with the number of the server', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (prepared) => {
        prepared.postOutcome = () =>
          problem(400, { code: 'ledger.opening_date_too_far_ahead', maxDaysAhead: 45, detail: 'SECRET DETAIL' });
      },
    });
    await fillCreate(page, { name: 'Far', currency: 'EUR', balance: '10.00', date: '2031-01-01' });
    await submitButton(page).click();
    const message = openingDateTooFarText(45);
    await expect(page.locator('.field-error').filter({ hasText: message })).toBeVisible();
    await expect(page.locator('.field-error')).toContainText('at most 45 days');
    await expect(dateField(page)).toHaveAttribute('aria-invalid', 'true');
    await expect(dateField(page)).toHaveAccessibleDescription(new RegExp(escapeRegExp(message)));
    await expect(dateField(page)).toBeFocused();
    await expect(nameField(page)).toHaveValue('Far');
    await expect(balanceField(page)).toHaveValue('10.00');
    await expect(dateField(page)).toHaveValue('2031-01-01');
    await expect(page.getByRole('alert')).toHaveCount(0);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
    expect(stub.posts).toHaveLength(1);
  });

  test('a refusal without a usable number uses the fixed text, and the account limit member is never read as days', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (prepared) => {
        prepared.postOutcome = () => problem(400, { code: 'ledger.opening_date_too_far_ahead', limit: 9 });
      },
    });
    await fillCreate(page, { name: 'Far', currency: 'EUR', balance: '10.00', date: '2031-01-01' });
    await submitButton(page).click();
    await expect(page.locator('.field-error')).toHaveText(OPENING_DATE_TOO_FAR_UNNAMED);
    await expect(dateField(page)).toBeFocused();
  });

  test('another 400 on create keeps the fixed message of #342', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      limit: 5,
      prepare: (prepared) => {
        prepared.postOutcome = () => problem(400, { code: 'ledger.opening_pair_invalid', maxDaysAhead: 45 });
      },
    });
    await fillCreate(page, { name: 'Trip', currency: 'EUR', balance: '10.00', date: '2026-12-01' });
    await submitButton(page).click();
    await expect(page.getByRole('alert')).toHaveText(CREATE_INVALID);
    await expect(page.locator('.field-error')).toHaveCount(0);
  });
});

test.describe('correcting the opening balance (#393 Stories 5 and 8)', () => {
  test('a form opens with the stored values in the currency notation, focus on the balance, the currency as text', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await correctButton(page, 'Everyday').click();
    await expect(correctBalanceField(page, 'Everyday')).toBeFocused();
    await expect(correctBalanceField(page, 'Everyday')).toHaveValue('1000.00');
    await expect(correctDateField(page, 'Everyday')).toHaveValue('2026-12-01');
    await expect(itemOf(page, 'Everyday').locator('.correct-form')).toContainText('Currency: EUR');
    await expect(page.locator('.correct-form input, .correct-form select')).toHaveCount(2);
    await correctButton(page, 'Travel').click();
    await expect(correctBalanceField(page, 'Travel')).toHaveValue('5000');
    await expect(correctBalanceField(page, 'Everyday')).toHaveCount(0);
  });

  test('an account with no opening date opens with both fields empty', async ({ page, baseURL }) => {
    const bare = account({ openingDate: null, openingBalance: { amountMinor: 0, currency: 'EUR' } });
    await openStubbed(page, baseURL, { accounts: [bare] });
    await correctButton(page, 'Everyday').click();
    await expect(correctBalanceField(page, 'Everyday')).toHaveValue('');
    await expect(correctDateField(page, 'Everyday')).toHaveValue('');
  });

  test('a save sends both members with the header, shows the new balance and returns focus to the control', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    await correctDateField(page, 'Everyday').fill('2026-11-15');
    const requested = page.waitForRequest(isCorrectRequest);
    await saveCorrection(page).click();
    const request = await requested;
    expect(request.method()).toBe('PUT');
    expect(new URL(request.url()).pathname).toBe(`/api/ledger/accounts/${ID_EVERYDAY}/opening-balance`);
    expect(request.postDataJSON() as unknown).toEqual({
      openingBalance: { amountMinor: 98000, currency: 'EUR' },
      openingDate: '2026-11-15',
    });
    expect(String(request.postData())).toContain('"amountMinor":98000,');
    expect(await hasXsrfHeader(request)).toBe(true);
    await expect(itemOf(page, 'Everyday')).toContainText('980.00 EUR');
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    await expect(page.locator('.correct-form')).toHaveCount(0);
    expect(stub.corrections).toHaveLength(1);
  });

  test('a correction that moves the date ahead shows the warning in the list and once in the polite region', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (stub) => {
        stub.correctOutcome = (id, body) => {
          const sent = body as { openingDate: string };
          const saved = account({ id, openingDate: sent.openingDate, openingDateDaysAhead: 12 });
          stub.accounts[0] = saved;
          return { status: 200, body: saved };
        };
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('1000.00');
    await correctDateField(page, 'Everyday').fill('2026-12-19');
    await saveCorrection(page).click();
    await expect(itemOf(page, 'Everyday')).toContainText(futureDateWarning(12));
    await expect(statusRegion(page)).toHaveText(futureDateWarning(12));
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('emptying both fields clears the opening balance: both members are sent as null', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('');
    await correctDateField(page, 'Everyday').fill('');
    await saveCorrection(page).click();
    await expect.poll(() => stub.corrections.length).toBe(1);
    expect(stub.corrections[0]?.body).toEqual({ openingBalance: null, openingDate: null });
    await expect(itemOf(page, 'Everyday')).toContainText('0.00 EUR');
  });

  const fieldCases: readonly [string, string, string, string, 'balance' | 'date'][] = [
    ['an amount with no date', '10.00', '', FIELD_DATE_NEEDED, 'date'],
    ['a date with no amount', '', '2026-12-01', FIELD_AMOUNT_NEEDED, 'balance'],
    ['an amount that is not a number', 'abc', '2026-12-01', FIELD_AMOUNT_NOT_A_NUMBER, 'balance'],
    ['too many decimals in EUR', '12.505', '2026-12-01', decimalsText('EUR', 2), 'balance'],
    ['an amount beyond the range', '90071992547409.92', '2026-12-01', FIELD_AMOUNT_TOO_LARGE, 'balance'],
    ['a date in the wrong format', '10.00', '01/12/2026', FIELD_DATE_FORMAT, 'date'],
    ['a date that does not exist', '10.00', '2026-02-30', FIELD_DATE_FORMAT, 'date'],
  ];
  for (const [label, balance, date, message, field] of fieldCases) {
    test(`${label} is refused next to the field and sends nothing`, async ({ page, baseURL }) => {
      const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
      await correctButton(page, 'Everyday').click();
      await correctBalanceField(page, 'Everyday').fill(balance);
      await correctDateField(page, 'Everyday').fill(date);
      await saveCorrection(page).click();
      const target = field === 'balance' ? correctBalanceField(page, 'Everyday') : correctDateField(page, 'Everyday');
      await expect(page.locator('.field-error').filter({ hasText: message })).toBeVisible();
      await expect(target).toHaveAttribute('aria-invalid', 'true');
      await expect(target).toHaveAccessibleDescription(new RegExp(escapeRegExp(message)));
      await expect(target).toBeFocused();
      expect(stub.corrections).toHaveLength(0);
    });
  }

  test('the amount is read with the exponent of the account currency: decimals in JPY are refused', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [travel()] });
    await correctButton(page, 'Travel').click();
    await correctBalanceField(page, 'Travel').fill('5000.5');
    await saveCorrection(page).click();
    await expect(page.locator('.field-error').filter({ hasText: decimalsText('JPY', 0) })).toBeVisible();
    expect(stub.corrections).toHaveLength(0);
  });

  test('a date beyond the limit is refused next to the date with the server number, and the form stays open', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (stub) => {
        stub.correctOutcome = () =>
          problem(400, { code: 'ledger.opening_date_too_far_ahead', maxDaysAhead: 45, detail: 'SECRET DETAIL' });
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    await correctDateField(page, 'Everyday').fill('2031-01-01');
    await saveCorrection(page).click();
    const message = openingDateTooFarText(45);
    await expect(page.locator('.field-error').filter({ hasText: message })).toBeVisible();
    await expect(correctDateField(page, 'Everyday')).toHaveAttribute('aria-invalid', 'true');
    await expect(correctDateField(page, 'Everyday')).toHaveAccessibleDescription(new RegExp(escapeRegExp(message)));
    await expect(correctDateField(page, 'Everyday')).toBeFocused();
    await expect(correctBalanceField(page, 'Everyday')).toHaveValue('980.00');
    await expect(correctDateField(page, 'Everyday')).toHaveValue('2031-01-01');
    await expect(page.getByRole('alert')).toHaveCount(0);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('"unchanged" and another 400 stay in the form with a fixed message', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('1000.00');
    stub.correctOutcome = () => problem(400, { code: 'ledger.opening_balance_unchanged', detail: 'SECRET DETAIL' });
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(CORRECT_UNCHANGED);
    await expect(correctBalanceField(page, 'Everyday')).toHaveValue('1000.00');
    stub.correctOutcome = () => problem(400, { code: 'ledger.currency_mismatch' });
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(CORRECT_INVALID);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('a 404 closes the form, reloads the list, shows the fixed message and focuses "Your accounts"', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday(), travel()],
      prepare: (prepared) => {
        prepared.correctOutcome = (id) => {
          prepared.accounts.splice(
            prepared.accounts.findIndex((candidate) => candidate.id === id),
            1,
          );
          return problem(404);
        };
      },
    });
    const before = stub.listCount;
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(RENAME_NOT_FOUND);
    await expect(page.locator('.correct-form')).toHaveCount(0);
    await expect.poll(() => stub.listCount).toBeGreaterThan(before);
    await expect(heading(page, 'Everyday')).toHaveCount(0);
    await expect(listHeading(page)).toBeFocused();
  });

  test('a 403 keeps the form, shows the owner-only message and reads the role again', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    let roleReads = 0;
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === '/api/tenancy/me') {
        roleReads += 1;
      }
    });
    await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (stub) => {
        stub.correctOutcome = () => problem(403);
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
    await expect.poll(() => roleReads).toBe(2);
  });

  test('a 409 "has transactions" closes the form, shows one fixed message and the control is gone after the reload', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      accounts: [everyday(), travel()],
      prepare: (stub) => {
        stub.correctOutcome = (id) => {
          const index = stub.accounts.findIndex((candidate) => candidate.id === id);
          const current = stub.accounts[index] ?? everyday();
          stub.accounts[index] = { ...current, currencyLocked: true };
          return problem(409, { code: 'ledger.account_has_transactions', detail: 'SECRET DETAIL' });
        };
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(CORRECT_HAS_TRANSACTIONS);
    await expect(page.locator('.correct-form')).toHaveCount(0);
    await expect(correctButton(page, 'Everyday')).toHaveCount(0);
    await expect(deleteButton(page, 'Everyday')).toHaveCount(0);
    await expect(itemOf(page, 'Everyday')).toContainText(HAS_TRANSACTIONS_SENTENCE);
    await expect(renameButton(page, 'Everyday')).toBeFocused();
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('a 500 shows one generic message, no server text, and reloads the list once', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (prepared) => {
        prepared.correctOutcome = () => problem(500, { detail: 'SECRET DETAIL' });
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    const before = stub.listCount; // the first load is done: the control needed it
    await saveCorrection(page).click();
    await expect(page.getByRole('alert')).toHaveText(CORRECT_FAILED);
    await expect.poll(() => stub.listCount).toBe(before + 1);
    await expect(correctBalanceField(page, 'Everyday')).toHaveValue('980.00');
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('a double submit sends one request and exposes the unavailable state', async ({ page, baseURL }) => {
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (prepared) => {
        prepared.correctOutcome = async (id) => {
          await gate;
          const saved = account({ id, openingBalance: { amountMinor: 98000, currency: 'EUR' } });
          prepared.accounts[0] = saved;
          return { status: 200, body: saved };
        };
      },
    });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('980.00');
    const save = saveCorrection(page);
    await save.click();
    await expect.poll(() => stub.corrections.length).toBe(1);
    await expect(save).toHaveAttribute('aria-disabled', 'true');
    await save.click({ force: true });
    await page.keyboard.press('Enter');
    expect(stub.corrections).toHaveLength(1);
    release();
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    expect(stub.corrections).toHaveLength(1);
  });

  test('Escape and Cancel close the form with focus on the control and send nothing', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await correctButton(page, 'Everyday').click();
    await correctBalanceField(page, 'Everyday').fill('1.00');
    await page.keyboard.press('Escape');
    await expect(page.locator('.correct-form')).toHaveCount(0);
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    await correctButton(page, 'Everyday').click();
    await page.getByRole('button', { name: CANCEL_CORRECT, exact: true }).click();
    await expect(page.locator('.correct-form')).toHaveCount(0);
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    expect(stub.corrections).toHaveLength(0);
    await expect(itemOf(page, 'Everyday')).toContainText('1,250.00 EUR');
  });

  test('only one inline form is open at a time across the list', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await renameButton(page, 'Everyday').click();
    await expect(page.getByLabel('New name for Everyday', { exact: true })).toBeVisible();
    await correctButton(page, 'Travel').click();
    await expect(page.getByLabel('New name for Everyday', { exact: true })).toHaveCount(0);
    await expect(correctBalanceField(page, 'Travel')).toBeFocused();
    await renameButton(page, 'Travel').click();
    await expect(correctBalanceField(page, 'Travel')).toHaveCount(0);
    await expect(page.getByLabel('New name for Travel', { exact: true })).toBeFocused();
    await expect(page.locator('.account-form')).toHaveCount(2); // this form and the create form
  });

  test('an account that holds a transaction offers no correction or deletion, for the owner and the member', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [account({ currencyLocked: true }), travel()] });
    await expect(itemOf(page, 'Everyday')).toContainText(HAS_TRANSACTIONS_SENTENCE);
    await expect(correctButton(page, 'Everyday')).toHaveCount(0);
    await expect(deleteButton(page, 'Everyday')).toHaveCount(0);
    await expect(renameButton(page, 'Everyday')).toBeVisible();
    await expect(correctButton(page, 'Travel')).toBeVisible();
    await expect(itemOf(page, 'Travel')).not.toContainText(HAS_TRANSACTIONS_SENTENCE);
  });

  test('a member sees the sentence for an account with transactions and no control', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [account({ currencyLocked: true })], role: 'member' });
    await expect(itemOf(page, 'Everyday')).toContainText(HAS_TRANSACTIONS_SENTENCE);
    await expect(page.locator('main button')).toHaveCount(0);
  });

  for (const role of ['no-membership', 'wrong-case', 'error', 'abort', 'hang'] as const) {
    test(`an unknown role (${role}) shows the list and neither the correction nor the delete control`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true;
      await openStubbed(page, baseURL, { accounts: [everyday(), travel()], role });
      await expect(itemOf(page, 'Everyday')).toBeVisible();
      await expect(page.locator('main button')).toHaveCount(0);
    });
  }

  test('the whole correction is done with the keyboard alone', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await correctButton(page, 'Everyday').focus();
    await page.keyboard.press('Enter');
    await expect(correctBalanceField(page, 'Everyday')).toBeFocused();
    await page.keyboard.press('Control+a');
    await page.keyboard.type('777.00');
    await page.keyboard.press('Tab');
    await expect(correctDateField(page, 'Everyday')).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(correctButton(page, 'Everyday')).toBeFocused();
    expect(stub.corrections[0]?.body).toEqual({
      openingBalance: { amountMinor: 77700, currency: 'EUR' },
      openingDate: '2026-12-01',
    });
    await expect(itemOf(page, 'Everyday')).toContainText('777.00 EUR');
  });
});

test.describe('deleting an account after a confirmation (#393 Stories 6 and 8)', () => {
  test('each delete control names its account and opens a native modal with focus on Cancel', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await expect(deleteButton(page, 'Everyday')).toBeVisible();
    await expect(deleteButton(page, 'Travel')).toBeVisible();
    await deleteButton(page, 'Everyday').click();
    const dialog = deleteDialog(page, 'Everyday');
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveAccessibleDescription(DELETE_CONFIRM_BODY);
    await expect(cancelDelete(page)).toBeFocused();
    await expect(confirmDelete(page)).not.toBeFocused();
    expect(await page.evaluate(() => document.querySelector('dialog')?.matches(':modal') === true)).toBe(true);
    // A modal dialog does not trap Tab: focus may leave to the browser's own UI, where no element of the
    // page is focused. It never lands on an element of the page behind the dialog (G3 S393-02).
    const focusIsInDialogOrNowhere = () =>
      page.evaluate(() => {
        const active = document.activeElement;
        return (
          active === null ||
          active === document.body ||
          !document.hasFocus() ||
          active.closest('dialog') !== null
        );
      });
    for (let index = 0; index < 4; index += 1) {
      await page.keyboard.press('Tab');
      expect(await focusIsInDialogOrNowhere()).toBe(true);
    }
    await page.keyboard.press('Shift+Tab');
    expect(await focusIsInDialogOrNowhere()).toBe(true);
  });

  test('Enter on the opened dialog does not delete: it activates Cancel', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()] });
    await deleteButton(page, 'Everyday').click();
    await expect(cancelDelete(page)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
    await expect(deleteButton(page, 'Everyday')).toBeFocused();
    expect(stub.deletes).toHaveLength(0);
    await expect(heading(page, 'Everyday')).toBeVisible();
  });

  test('Escape and Cancel close the dialog, send nothing and return focus to that account\'s Delete control', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await deleteButton(page, 'Travel').click();
    await expect(deleteDialog(page, 'Travel')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(deleteDialog(page, 'Travel')).toHaveCount(0);
    await expect(deleteButton(page, 'Travel')).toBeFocused();
    await deleteButton(page, 'Travel').click();
    await cancelDelete(page).click();
    await expect(deleteDialog(page, 'Travel')).toHaveCount(0);
    await expect(deleteButton(page, 'Travel')).toBeFocused();
    expect(stub.deletes).toHaveLength(0);
    await expect(heading(page, 'Travel')).toBeVisible();
  });

  test('a confirm deletes the account the dialog names, the second of the list included, with one DELETE and no body', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toBeVisible();
    await deleteButton(page, 'Travel').click();
    await expect(page.getByRole('heading', { level: 2, name: 'Delete Travel?', exact: true })).toBeVisible();
    await confirmDelete(page).click();
    await expect(heading(page, 'Travel')).toHaveCount(0);
    expect(stub.deletes).toEqual([{ id: ID_TRAVEL, xsrf: true, hadBody: false }]);
    await expect(heading(page, 'Everyday')).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText(usageText(1, 2));
    await expect(page.getByText(LIMIT_REACHED_SENTENCE)).toHaveCount(0);
    await expect(listHeading(page)).toBeFocused();
    await expect(statusRegion(page)).toHaveText(deletedText('Travel'));
    await expect(page.getByRole('alert')).toHaveCount(0);
    // The freed place is usable at once.
    await fillCreate(page, { name: 'Again', currency: 'EUR' });
    const { status } = await submitCreate(page);
    expect(status).toBe(201);
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
  });

  test('a double confirm sends one request and exposes the unavailable state', async ({ page, baseURL }) => {
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (prepared) => {
        prepared.deleteOutcome = async () => {
          await gate;
          prepared.accounts.splice(0, 1);
          return { status: 204, body: null };
        };
      },
    });
    await deleteButton(page, 'Everyday').click();
    const confirm = confirmDelete(page);
    await confirm.click();
    await expect.poll(() => stub.deletes.length).toBe(1);
    await expect(confirm).toHaveAttribute('aria-disabled', 'true');
    await confirm.click({ force: true });
    await page.keyboard.press('Enter');
    await expect(deleteDialog(page, 'Everyday')).toBeVisible(); // no answer yet: the dialog stays
    expect(stub.deletes).toHaveLength(1);
    release();
    await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
    await expect(heading(page, 'Everyday')).toHaveCount(0);
    expect(stub.deletes).toHaveLength(1);
  });

  test('a 404 closes the dialog, reloads the list, shows the fixed message and focuses "Your accounts"', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    const stub = await openStubbed(page, baseURL, {
      accounts: [everyday(), travel()],
      prepare: (prepared) => {
        prepared.deleteOutcome = (id) => {
          prepared.accounts.splice(
            prepared.accounts.findIndex((candidate) => candidate.id === id),
            1,
          );
          return problem(404);
        };
      },
    });
    const before = stub.listCount;
    await deleteButton(page, 'Everyday').click();
    await confirmDelete(page).click();
    await expect(page.getByRole('alert')).toHaveText(RENAME_NOT_FOUND);
    await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
    await expect.poll(() => stub.listCount).toBeGreaterThan(before);
    await expect(heading(page, 'Everyday')).toHaveCount(0);
    await expect(listHeading(page)).toBeFocused();
  });

  test('a 409 "has transactions" shows one fixed message, reloads, and focus goes to that account\'s Rename control', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    await openStubbed(page, baseURL, {
      accounts: [everyday(), travel()],
      prepare: (stub) => {
        stub.deleteOutcome = (id) => {
          const index = stub.accounts.findIndex((candidate) => candidate.id === id);
          const current = stub.accounts[index] ?? everyday();
          stub.accounts[index] = { ...current, currencyLocked: true };
          return problem(409, { code: 'ledger.account_has_transactions', detail: 'SECRET DETAIL' });
        };
      },
    });
    await deleteButton(page, 'Everyday').click();
    await confirmDelete(page).click();
    await expect(page.getByRole('alert')).toHaveText(DELETE_HAS_TRANSACTIONS);
    await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
    await expect(deleteButton(page, 'Everyday')).toHaveCount(0);
    await expect(itemOf(page, 'Everyday')).toContainText(HAS_TRANSACTIONS_SENTENCE);
    await expect(renameButton(page, 'Everyday')).toBeFocused();
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
  });

  test('a 403 shows the owner-only message and reads the role again', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true;
    let roleReads = 0;
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === '/api/tenancy/me') {
        roleReads += 1;
      }
    });
    await openStubbed(page, baseURL, {
      accounts: [everyday()],
      prepare: (stub) => {
        stub.deleteOutcome = () => problem(403);
      },
    });
    await deleteButton(page, 'Everyday').click();
    await confirmDelete(page).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
    await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
    await expect.poll(() => roleReads).toBe(2);
    await expect(heading(page, 'Everyday')).toBeVisible();
  });

  const failures: readonly [string, Outcome | 'abort'][] = [
    ['a 500', problem(500, { detail: 'SECRET DETAIL' })],
    ['a 503', problem(503)],
    ['an aborted request', 'abort'],
  ];
  for (const [label, outcome] of failures) {
    test(`${label} shows one generic message, keeps the account listed and reloads the list once`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true;
      const stub = await openStubbed(page, baseURL, {
        accounts: [everyday()],
        prepare: (prepared) => {
          prepared.deleteOutcome = () => outcome;
        },
      });
      await expect(heading(page, 'Everyday')).toBeVisible();
      const before = stub.listCount; // the first load is done: the account is on screen
      await deleteButton(page, 'Everyday').click();
      await confirmDelete(page).click();
      await expect(page.getByRole('alert')).toHaveText(DELETE_FAILED);
      await expect(deleteDialog(page, 'Everyday')).toHaveCount(0);
      await expect.poll(() => stub.listCount).toBe(before + 1);
      await expect(heading(page, 'Everyday')).toBeVisible();
      await expect(deleteButton(page, 'Everyday')).toBeFocused();
      await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
    });
  }

  test('a name is text in the heading and the status, never markup, and sits inside bdi', async ({ page, baseURL }) => {
    const dialogs: string[] = [];
    page.on('dialog', (dialog) => {
      dialogs.push(dialog.message());
      void dialog.dismiss();
    });
    const hostile = '<b>Trip</b> "><img src=x onerror=alert(1)>';
    await openStubbed(page, baseURL, { accounts: [account({ name: hostile })] });
    await deleteButton(page, hostile).click();
    const dialog = deleteDialog(page, hostile);
    await expect(dialog).toBeVisible();
    await expect(dialog.locator('h2 bdi')).toHaveText(hostile);
    await expect(page.locator('dialog b, dialog img')).toHaveCount(0);
    await confirmDelete(page).click();
    await expect(statusRegion(page).locator('bdi')).toHaveText(hostile);
    await expect(page.locator('.status-message b, .status-message img')).toHaveCount(0);
    expect(dialogs).toEqual([]);
  });

  test('the whole deletion is done with the keyboard alone', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { accounts: [everyday(), travel()] });
    await deleteButton(page, 'Travel').focus();
    await page.keyboard.press('Enter');
    await expect(cancelDelete(page)).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(confirmDelete(page)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(listHeading(page)).toBeFocused();
    expect(stub.deletes.map((sent) => sent.id)).toEqual([ID_TRAVEL]);
    await expect(heading(page, 'Travel')).toHaveCount(0);
  });

  test('the dialog and the forms need no horizontal scrolling at 320 CSS pixels', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], limit: 5 });
    await page.setViewportSize({ width: 320, height: 800 });
    await correctButton(page, 'Everyday').click();
    await expect(correctBalanceField(page, 'Everyday')).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    await page.keyboard.press('Escape');
    await deleteButton(page, 'Everyday').click();
    const dialog = deleteDialog(page, 'Everyday');
    await expect(dialog).toBeVisible();
    const box = await dialog.boundingBox();
    expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 1000)).toBeLessThanOrEqual(320);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  });
});

test.describe('the dialog and the status region hold nothing after pagehide (M342-03, S393-02 c)', () => {
  test('an open delete dialog holds no name after pagehide', async ({ page, baseURL }) => {
    const canaryName = 'Dialog Canary';
    const stub = await openStubbed(page, baseURL, { accounts: [account({ name: canaryName }), travel()] });
    await deleteButton(page, canaryName).click();
    await expect(deleteDialog(page, canaryName)).toBeVisible();
    await page.evaluate(() => {
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
    });
    const snapshot = await page.evaluate(() => document.body.innerText);
    const markup = await page.evaluate(() => document.documentElement.outerHTML);
    for (const content of [snapshot, markup]) {
      expect(content).not.toContain(canaryName);
      expect(content).not.toContain('Travel');
      expect(content).not.toContain(DELETE_CONFIRM_BODY);
    }
    await expect(page.locator('dialog')).toHaveCount(0);
    await expect(page.locator('.account')).toHaveCount(0);
    expect(stub.deletes).toHaveLength(0);
  });

  test('a deletion outcome in the status region holds no name after pagehide', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [account({ name: 'Status Canary' }), travel()] });
    await deleteButton(page, 'Status Canary').click();
    await confirmDelete(page).click();
    await expect(statusRegion(page)).toHaveText(deletedText('Status Canary'));
    await page.evaluate(() => {
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
    });
    const markup = await page.evaluate(() => document.documentElement.outerHTML);
    expect(markup).not.toContain('Status Canary');
    await expect(statusRegion(page)).toHaveCount(0);
  });
});

test.describe('nothing stays in the page after it enters the back-forward cache (M342-03)', () => {
  test('pagehide clears the data synchronously and pageshow loads the session again', async ({ page, baseURL }) => {
    const stub = await openStubbed(page, baseURL, { limit: 5 });
    await fillCreate(page, { name: 'Cached Canary', currency: 'EUR', balance: '1250.00', date: '2026-12-01' });
    const { status } = await submitCreate(page);
    expect(status).toBe(201);
    await expect(heading(page, 'Cached Canary')).toBeVisible();
    await expect(page.getByText('alice@decisya.test')).toBeVisible();

    // A synthetic event: a real Back depends on each browser's cache settings under automation.
    await page.evaluate(() => {
      window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
    });
    const snapshot = await page.evaluate(() => document.body.innerText);
    expect(snapshot).not.toContain('Cached Canary');
    expect(snapshot).not.toContain('1,250.00');
    expect(snapshot).not.toContain('alice@decisya.test');
    // The whole document, not only the visible text: attributes, input values, hidden subtrees and the head.
    const markup = await page.evaluate(() => document.documentElement.outerHTML);
    for (const content of [snapshot, markup]) {
      expect(content).not.toContain('Cached Canary');
      expect(content).not.toContain('1,250.00');
      expect(content).not.toContain('alice@decisya.test');
    }
    await expect(page.locator('.account')).toHaveCount(0);

    const listsBefore = stub.listCount;
    const me = page.waitForRequest((request) => new URL(request.url()).pathname === '/bff/me');
    await page.evaluate(() => {
      window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
    });
    await me;
    await expect(heading(page, 'Cached Canary')).toBeVisible();
    expect(stub.listCount).toBeGreaterThan(listsBefore);
  });
});

// ---------------------------------------------------------------------------------------------
// The five criteria the traceability listed as untested (Marco, 2026-12-06). Each describe name
// carries its criterion number. Stubbed answers only; outside the real-stack journey slice.
// ---------------------------------------------------------------------------------------------

test.describe('criterion 1: the h1 takes focus after a push navigation to Accounts', () => {
  test('clicking the Accounts link in the Primary navigation focuses the level-1 heading', async ({ page, baseURL }) => {
    await stubCapabilities(page);
    await stubLedger(page, { accounts: [everyday()], limit: 5 });
    await stubRole(page, 'owner');
    await signIn(page, requireBase(baseURL), 'dev-alice'); // ends on / (a Pop navigation)
    await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Accounts' }).click();
    const h1 = page.getByRole('heading', { level: 1, name: 'Accounts', exact: true });
    await expect(h1).toBeVisible();
    await expect(h1).toBeFocused();
  });
});

test.describe('criterion 2: no outcome is announced twice', () => {
  const LIVE = '[role="alert"], [role="status"], [aria-live]:not([aria-live="off"])';

  test('a create and a rename announce nothing; the limit refusal is announced once, also after the reload', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the 409 as a console error
    const stub = await openStubbed(page, baseURL, { accounts: [everyday()], limit: 2 });
    await page.evaluate((selector) => {
      const log: string[] = [];
      (window as unknown as { __announced: string[] }).__announced = log;
      const regionOf = (node: Node): Element | null => {
        const element = node instanceof Element ? node : node.parentElement;
        if (element === null) {
          return null;
        }
        return element.closest(selector) ?? (node instanceof Element ? node.querySelector(selector) : null);
      };
      const observer = new MutationObserver((records) => {
        for (const record of records) {
          const touched: Node[] = record.type === 'characterData' ? [record.target] : Array.from(record.addedNodes);
          for (const node of touched) {
            const text = regionOf(node)?.textContent?.trim() ?? '';
            if (text !== '') {
              log.push(text);
            }
          }
        }
      });
      observer.observe(document.body, { childList: true, subtree: true, characterData: true });
    }, LIVE);
    const announced = (): Promise<string[]> =>
      page.evaluate(() => (window as unknown as { __announced: string[] }).__announced.slice());

    // A create: focus moves to the new heading, nothing is announced.
    await fillCreate(page, { name: 'Second', currency: 'EUR' });
    const created = await submitCreate(page);
    expect(created.status).toBe(201);
    await expect(heading(page, 'Second')).toBeFocused();
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    expect(await announced()).toEqual([]);

    // A rename: focus returns to the control, nothing is announced.
    await page.getByRole('button', { name: 'Rename Everyday', exact: true }).click();
    const field = page.getByLabel('New name for Everyday', { exact: true });
    await expect(field).toBeFocused();
    await field.fill('Household');
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    await expect(page.getByRole('button', { name: 'Rename Household', exact: true })).toBeFocused();
    expect(await announced()).toEqual([]);

    // The 409: announced exactly once, and still once after the list reloads.
    stub.postOutcome = () => problem(409, { code: 'ledger.account_limit_reached', limit: 2 });
    const listsBefore = stub.listCount;
    await fillCreate(page, { name: 'Third', currency: 'EUR' });
    await submitButton(page).click();
    await expect(page.getByRole('alert').filter({ hasText: limitRefusedText(2) })).toHaveCount(1);
    await expect.poll(() => stub.listCount).toBeGreaterThan(listsBefore);
    await expect(page.locator('.limit-use')).toHaveText(usageText(2, 2));
    await expect(page.getByRole('alert')).toHaveCount(1);
    await expect.poll(announced).toEqual([limitRefusedText(2)]);
    expect(await announced()).toEqual([limitRefusedText(2)]);
  });
});

test.describe('criterion 3: the heading levels never skip', () => {
  const EXPECTED: Record<(typeof ACCOUNTS_STATES)[number], readonly number[]> = {
    'accounts-empty-owner': [1, 2, 2],
    'accounts-form-errors': [1, 2, 2],
    'accounts-two-owner': [1, 2, 3, 3, 2],
    'accounts-rename-open': [1, 2, 3, 3, 2],
    'accounts-limit-refused': [1, 2, 3, 3, 2],
    'accounts-two-member': [1, 2, 3, 3],
    'accounts-list-failed': [1, 2],
    'accounts-future-warning-owner': [1, 2, 3, 3, 2],
    'accounts-correct-open': [1, 2, 3, 3, 2],
    'accounts-correct-errors': [1, 2, 3, 3, 2],
    // The open dialog's own h2 comes last in the page, inside the accounts subtree.
    'accounts-delete-confirm-open': [1, 2, 3, 3, 2, 2],
    'accounts-has-transactions-owner': [1, 2, 3, 3, 2],
    'accounts-two-member-warning': [1, 2, 3, 3],
  };

  for (const state of ACCOUNTS_STATES) {
    test(`${state}: levels are 1 first, rise by at most one, and match the page`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors =
        state === 'accounts-limit-refused' || state === 'accounts-list-failed' || state === 'accounts-correct-errors';
      await reachAccountsState(page, requireBase(baseURL), state);
      const levels = await page.evaluate(() =>
        Array.from(document.querySelectorAll('h1, h2, h3, h4, h5, h6, [role="heading"]')).map((element) => {
          const explicit = Number(element.getAttribute('aria-level'));
          if (Number.isInteger(explicit) && explicit >= 1) {
            return explicit;
          }
          const tag = /^H([1-6])$/.exec(element.tagName);
          return tag?.[1] !== undefined ? Number(tag[1]) : 2; // role="heading" defaults to level 2
        }),
      );
      expect(levels[0], 'the first heading is the h1').toBe(1);
      levels.forEach((level, index) => {
        if (index > 0) {
          expect(level, `heading ${String(index)} does not skip a level`).toBeLessThanOrEqual((levels[index - 1] ?? 0) + 1);
        }
      });
      expect(levels).toEqual(EXPECTED[state]);
    });
  }
});

test.describe('criterion 4: the format hints are visible before any error', () => {
  test('the currency, balance and date fields are described by their visible hints', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { limit: 5 });
    await expect(page.locator('.field-error')).toHaveCount(0);
    const rows = [
      [currencyField(page), HINT_CURRENCY],
      [balanceField(page), HINT_BALANCE],
      [dateField(page), HINT_DATE],
    ] as const;
    for (const [field, hint] of rows) {
      await expect(field).toHaveAccessibleDescription(hint);
      await expect(page.getByText(hint, { exact: true })).toBeVisible();
    }
  });
});

test.describe('criterion 5: no amount is added across currencies', () => {
  test('each account shows its own amount in its own currency and no combined value appears', async ({ page, baseURL }) => {
    const accounts = [
      account({
        id: '00000000-0000-4000-8000-0000000000b1',
        name: 'Main EUR',
        balance: { amountMinor: 125000, currency: 'EUR' },
      }),
      account({
        id: '00000000-0000-4000-8000-0000000000b2',
        name: 'Spare EUR',
        balance: { amountMinor: 31040, currency: 'EUR' },
      }),
      account({
        id: '00000000-0000-4000-8000-0000000000b3',
        name: 'Trip JPY',
        currency: 'JPY',
        openingBalance: { amountMinor: 5000, currency: 'JPY' },
        balance: { amountMinor: 5000, currency: 'JPY' },
      }),
    ];
    await openStubbed(page, baseURL, { accounts, limit: 3, role: 'member' });
    await expect(page.locator('.limit-use')).toHaveText(usageText(3, 3));
    await expect(itemOf(page, 'Main EUR')).toContainText('1,250.00 EUR');
    await expect(itemOf(page, 'Spare EUR')).toContainText('310.40 EUR');
    await expect(itemOf(page, 'Trip JPY')).toContainText('5,000 JPY');
    await expect(page.getByText(MEMBER_STATEMENT)).toBeVisible();
    const text = await page.getByRole('main').innerText();
    const amounts = text.match(/-?\d[\d,]*(?:\.\d+)? [A-Z]{3}\b/g) ?? [];
    expect([...amounts].sort()).toEqual(['1,250.00 EUR', '310.40 EUR', '5,000 JPY']);
    expect(text).not.toContain('1,560.40');
    expect(text).not.toContain('1560.40');
    expect(text).not.toMatch(/\b(total|sum|subtotal|combined|overall|net worth)\b/i);
  });
});

// ---------------------------------------------------------------------------------------------
// #393 Story 8 (NFR-89, NFR-93): stubbed answers only, outside the real-stack journey slice.
// ---------------------------------------------------------------------------------------------

test.describe('G1 Story 8 (NFR-89): correction and deletion leave nothing on the device', () => {
  test('the correction form, a refused date, a warning and the delete dialog keep no value in the url, title, cookies, storage or IndexedDB', async ({
    page,
    context,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // browsers log the stubbed 400 refusal as a console error
    const accountName = 'Canary-Zephyr-4f9a';
    const accountId = '00000000-0000-4000-8000-0000000000e8';
    const refusedDate = '2031-07-19';
    const acceptedDate = '2033-03-09';
    const refusedMaxDays = 4567;
    const warningDays = 7321;
    // Values distinctive enough to be searched in cookie values as well.
    const strong = [
      accountName,
      '4321.98',
      '4,321.98',
      '432198',
      refusedDate,
      acceptedDate,
      openingDateTooFarText(refusedMaxDays),
      futureDateWarning(warningDays),
    ];
    // Bare day counts: searched everywhere except the cookie values, whose random text may hold four digits.
    const counts = [String(refusedMaxDays), String(warningDays)];

    async function expectNothingKept(label: string): Promise<void> {
      const state = await readDeviceState(page, context);
      const surfaces: readonly [string, string][] = [
        ['url', state.url],
        ['title', state.title],
        ['cookies', state.cookieText],
        ['localStorage', state.localEntries.join('\n')],
        ['sessionStorage', state.sessionEntries.join('\n')],
        ['IndexedDB', state.databases.join('\n')],
      ];
      for (const [surface, text] of surfaces) {
        for (const canary of strong) {
          expect(text, `${label}: ${surface} holds "${canary}"`).not.toContain(canary);
        }
        if (surface !== 'cookies') {
          for (const canary of counts) {
            expect(text, `${label}: ${surface} holds "${canary}"`).not.toContain(canary);
          }
        }
      }
      expect(state.localEntries, `${label}: localStorage is empty`).toEqual([]);
      expect(state.sessionEntries, `${label}: sessionStorage is empty`).toEqual([]);
      expect(state.databases, `${label}: no IndexedDB database exists`).toEqual([]);
    }

    await openStubbed(page, baseURL, {
      accounts: [account({ id: accountId, name: accountName })],
      prepare: (stub) => {
        stub.correctOutcome = (id, body) => {
          const sent = body as { openingDate: string };
          if (sent.openingDate === refusedDate) {
            return problem(400, { code: 'ledger.opening_date_too_far_ahead', maxDaysAhead: refusedMaxDays });
          }
          const saved = account({
            id,
            name: accountName,
            openingBalance: { amountMinor: 432198, currency: 'EUR' },
            openingDate: sent.openingDate,
            balance: { amountMinor: 432198, currency: 'EUR' },
            openingDateDaysAhead: warningDays,
          });
          stub.accounts[0] = saved;
          return { status: 200, body: saved };
        };
        stub.deleteOutcome = () => {
          stub.accounts.splice(0, 1);
          return { status: 204, body: null };
        };
      },
    });

    await expect(heading(page, accountName)).toBeVisible();
    await expectNothingKept('the list');

    // The correction form holds the canary amount and the refused date.
    await correctButton(page, accountName).click();
    await correctBalanceField(page, accountName).fill('4321.98');
    await correctDateField(page, accountName).fill(refusedDate);
    await expect(correctBalanceField(page, accountName)).toHaveValue('4321.98');
    await expectNothingKept('the open correction form');

    // The refusal shows the number of the server.
    await saveCorrection(page).click();
    await expect(
      page.locator('.field-error').filter({ hasText: openingDateTooFarText(refusedMaxDays) }),
    ).toBeVisible();
    await expectNothingKept('the refused date');

    // The accepted date shows the warning with its day count.
    await correctDateField(page, accountName).fill(acceptedDate);
    await saveCorrection(page).click();
    await expect(itemOf(page, accountName)).toContainText(futureDateWarning(warningDays));
    await expect(itemOf(page, accountName)).toContainText('4,321.98 EUR');
    await expectNothingKept('the saved correction and its warning');

    // The delete dialog, then the confirmed delete.
    await deleteButton(page, accountName).click();
    await expect(deleteDialog(page, accountName)).toBeVisible();
    await expectNothingKept('the open delete dialog');
    await confirmDelete(page).click();
    await expect(heading(page, accountName)).toHaveCount(0);
    await expect(statusRegion(page)).toHaveText(deletedText(accountName));
    await expectNothingKept('the deleted account');
  });
});
