import { randomBytes } from 'node:crypto';
import type { BrowserContext, Page, Request as PwRequest } from '@playwright/test';
import {
  CANCEL_RENAME,
  CREATE_FAILED,
  CREATE_INVALID,
  EMPTY_LIST,
  FIELD_AMOUNT_NEEDED,
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_CURRENCY_EMPTY,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  FIELD_NAME_EMPTY,
  FIELD_NAME_TOO_LONG,
  HINT_BALANCE,
  HINT_CURRENCY,
  HINT_DATE,
  LIMIT_REACHED_SENTENCE,
  LIST_FAILED,
  LIST_FORBIDDEN,
  MEMBER_STATEMENT,
  RENAME_ACTION,
  RENAME_INVALID,
  RENAME_NOT_FOUND,
  SESSION_ENDED,
  SUBMIT_CREATE,
  SUBMIT_RENAME,
  WRITE_FORBIDDEN,
  decimalsText,
  limitRefusedText,
  usageText,
} from '../src/accounts/messages';
import { TOO_MANY_REQUESTS_MESSAGE } from '../src/api/bff';
import type { WireAccount } from '../src/api/ledger';
import {
  choosePath,
  compareFacts,
  expectedCreates,
  pathReport,
  type JourneyFact,
} from './accounts-journey';
import { ACCOUNTS_STATES } from './audited-pages';
import { expect, test } from './fixtures';
import { isAllowed, readAllowlist } from './legal-data';
import {
  account,
  everyday,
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

async function submitCreate(page: Page): Promise<{ request: PwRequest; status: number }> {
  const requested = page.waitForRequest(isPostRequest);
  const responded = page.waitForResponse((response) => isPostRequest(response.request()));
  await submitButton(page).click();
  return { request: await requested, status: (await responded).status() };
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

test('accounts journey on the real stack', async ({ page, context, browser, baseURL, monitor }, testInfo) => {
  test.setTimeout(300_000);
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
  let observed201 = 0;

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
    const toCreate = expectedCreates(path, start.used ?? 0, limit);
    let used = start.used ?? 0;
    for (let index = 0; index < toCreate; index += 1) {
      const template = specs[index % 2] ?? specs[0];
      const name = index < 2 ? template.name : `${template.name} ${String(index)}`;
      await fillCreate(page, { name, currency: template.currency, balance: template.balance, date: template.date });
      const { request, status } = await submitCreate(page);
      expect(request.postDataJSON() as unknown).toEqual({
        name,
        currency: template.currency,
        openingBalance: { amountMinor: template.minor, currency: template.currency },
        openingDate: template.date,
      });
      expect(String(request.postData())).toContain(`"amountMinor":${String(template.minor)},`);
      expect(await hasXsrfHeader(request), 'the create carries X-XSRF-TOKEN').toBe(true);
      expect(status).toBe(201);
      observed201 += 1;
      used += 1;
      createdNames.push(name);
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
    expect(observed201, 'the 201 answers observed').toBe(expectedCreates(path, start.used ?? 0, limit));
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

  const original = ((await page.locator('.account h3').first().textContent()) ?? '').trim();
  expect(original, 'the first listed account has a name').not.toBe('');

  async function renameFirst(from: string, to: string): Promise<{ request: PwRequest; status: number }> {
    await page.getByRole('button', { name: `${RENAME_ACTION} ${from}`, exact: true }).click();
    const field = page.getByLabel(`New name for ${from}`, { exact: true });
    await expect(field).toBeFocused();
    await field.fill(to);
    const requested = page.waitForRequest(isPutRequest);
    const responded = page.waitForResponse((response) => isPutRequest(response.request()));
    await page.getByRole('button', { name: SUBMIT_RENAME, exact: true }).click();
    return { request: await requested, status: (await responded).status() };
  }

  await test.step('rename the first account to a canary name', async () => {
    const { request, status } = await renameFirst(original, canary);
    expect(request.postDataJSON() as unknown).toEqual({ name: canary });
    expect(await hasXsrfHeader(request), 'the rename carries X-XSRF-TOKEN').toBe(true);
    expect(status).toBe(200);
    prove('rename-put-200');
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

  await test.step('restore the original name', async () => {
    if (path === 'full') {
      return;
    }
    const { request, status } = await renameFirst(canary, original);
    expect(request.postDataJSON() as unknown).toEqual({ name: original });
    expect(status).toBe(200);
    await expect(heading(page, original)).toBeVisible();
    prove('rename-restored');
  });

  const { missing, extra } = compareFacts(path, proved);
  expect({ missing, extra }, `facts proved on the ${path} path`).toEqual({ missing: [], extra: [] });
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
    // Nothing in main takes focus: after the nav, the next tab stop is in the footer.
    await page.getByRole('link', { name: 'Accounts' }).first().focus();
    const stops: boolean[] = [];
    for (let index = 0; index < 4; index += 1) {
      await page.keyboard.press('Tab');
      stops.push(await page.evaluate(() => document.activeElement?.closest('main') !== null));
    }
    expect(stops.every((inMain) => !inMain)).toBe(true);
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

  test('the tab order is skip link, header, navigation, rename controls, the four fields, submit', async ({ page, baseURL }) => {
    await openStubbed(page, baseURL, { accounts: [everyday(), travel()], limit: 5 });
    await expect(page.getByRole('button', { name: 'Rename Everyday', exact: true })).toBeVisible();
    await expect(submitButton(page)).toBeVisible();
    const stops: { label: string; outlined: boolean }[] = [];
    for (let index = 0; index < 12; index += 1) {
      await page.keyboard.press('Tab');
      stops.push(await activeStop(page));
    }
    expect(stops.map((stop) => stop.label)).toEqual([
      'Skip to main content',
      'Sign out',
      'Home',
      'Accounts',
      'Transactions',
      'Rename Everyday',
      'Rename Travel',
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
  };

  for (const state of ACCOUNTS_STATES) {
    test(`${state}: levels are 1 first, rise by at most one, and match the page`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = state === 'accounts-limit-refused' || state === 'accounts-list-failed';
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
