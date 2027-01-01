import { randomBytes } from 'node:crypto';
import type { BrowserContext, Page, Request as PwRequest } from '@playwright/test';
import { SUBMIT_CREATE } from '../src/accounts/messages';
import { APPLY_FILTERS, LABEL_PAYEE_FILTER } from '../src/transaction-list/messages';
import {
  ADD_SUBCATEGORY_ACTION,
  CONFIRM_DELETE as CONFIRM_CATEGORY_DELETE,
  DELETE_ACTION as DELETE_ENTRY_ACTION,
  HIDDEN_IN,
  HIDDEN_TO,
  SUBMIT_ADD_SUBCATEGORY,
  STARTER_HEADING,
  SUBMIT_CREATE_CATEGORY,
} from '../src/categories/messages';
import {
  BALANCE_ADJUSTMENT_LABEL,
  DELETE_ACTION,
  EDIT_ACTION,
  EMPTY_LIST,
  HEADING_PENDING,
  LABEL_OPENING_DATE,
  METHOD_ADJUSTMENT_LABEL,
  METHOD_OPENING_LABEL,
  MOVED_BEFORE,
  NOT_FOUND_HEADING,
  SET_BALANCE_ACTION,
  SUBMIT_ADD,
  SUBMIT_SAVE,
  SUBMIT_SET_BALANCE,
  UNCATEGORISED,
  extensionsLeftText,
  moveSentence,
} from '../src/transactions/messages';
import { expect, test } from './fixtures';
import { isAllowed, readAllowlist } from './legal-data';
import { accountsJourneyRequiresFullPath, accountsOwnerFor, otherAccountsOwnerFor, signIn } from './support';
import {
  CATEGORY_LEG_SKIPPED_REASON,
  STARTER_OFFER_SKIPPED_REASON,
  chooseCategoryLeg,
  chooseTransactionsPath,
  compareTransactionsFacts,
  expectedAccountCreates,
  noteCanary,
  payeeCanary,
  transactionsPathReport,
  writesOutsideRun,
  type TransactionsJourneyFact,
} from './transactions-journey';

// #417 D10, layer 2: one journey on the real stack, through the BFF, in a real browser. It proves the
// round trip the stubbed layer cannot: the POST, the PUT with its version, and the DELETE with the
// antiforgery header and the confirm header, each answered by the real server; one move; one undo; one
// real extension; a final deletion left pending. It runs in the `-ledger` project of each browser,
// after the accounts journey of the same user. No request is faked here: every request is observed,
// never fulfilled. It writes only transactions it created, in accounts it created or, when the space
// has no room for two, in the first account of the space (M417-05).

const ACCOUNTS_PATH = '/api/ledger/accounts';
const REGISTER_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}\/transactions$/;
const CREATE_PATH = '/api/ledger/transactions';
/** A read by POST (#477): not a write, although its method is not GET. */
const SEARCH_PATH = '/api/ledger/transactions/search';
const ITEM_PATH = /^\/api\/ledger\/transactions\/[0-9a-f-]{36}$/;
const UNDO_PATH = /^\/api\/ledger\/transactions\/[0-9a-f-]{36}\/undo$/;
const EXTEND_PATH = /^\/api\/ledger\/transactions\/[0-9a-f-]{36}\/undo-extension$/;
const CORRECT_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}\/opening-balance$/;
const ADJUST_PATH = /^\/api\/ledger\/accounts\/[0-9a-f-]{36}\/balance-adjustments$/;
const TRANSACTIONS_TITLE = 'Transactions – Decisya';

/** The typed amount and its minor units, by the currency's decimal places. Test data only. */
const AMOUNTS: Readonly<Record<number, { readonly typed: string; readonly minor: number }>> = {
  0: { typed: '5', minor: 5 },
  2: { typed: '4.50', minor: 450 },
  3: { typed: '4.500', minor: 4500 },
  4: { typed: '4.5000', minor: 45000 },
};
const EXPONENTS: Readonly<Record<string, number>> = { JPY: 0, KWD: 3, CLF: 4 };

function amountFor(currency: string): { readonly typed: string; readonly minor: number } {
  return AMOUNTS[EXPONENTS[currency] ?? 2] ?? { typed: '4.50', minor: 450 };
}

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

function escapeRegex(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function isRegisterRead(request: PwRequest): boolean {
  return REGISTER_PATH.test(new URL(request.url()).pathname) && request.method() === 'GET';
}
function isCreate(request: PwRequest): boolean {
  return new URL(request.url()).pathname === CREATE_PATH && request.method() === 'POST';
}
function isEdit(request: PwRequest): boolean {
  return ITEM_PATH.test(new URL(request.url()).pathname) && request.method() === 'PUT';
}
function isDelete(request: PwRequest): boolean {
  return ITEM_PATH.test(new URL(request.url()).pathname) && request.method() === 'DELETE';
}
function isUndo(request: PwRequest): boolean {
  return UNDO_PATH.test(new URL(request.url()).pathname) && request.method() === 'POST';
}
function isExtend(request: PwRequest): boolean {
  return EXTEND_PATH.test(new URL(request.url()).pathname) && request.method() === 'POST';
}
function isCorrect(request: PwRequest): boolean {
  return CORRECT_PATH.test(new URL(request.url()).pathname) && request.method() === 'PUT';
}
function isAdjust(request: PwRequest): boolean {
  return ADJUST_PATH.test(new URL(request.url()).pathname) && request.method() === 'POST';
}

async function hasXsrfHeader(request: PwRequest): Promise<boolean> {
  const value = (await request.allHeaders())['x-xsrf-token'];
  return value !== undefined && value !== '';
}

async function readCategoryUsage(page: Page): Promise<{ used: number; limit: number | null }> {
  const answer = await page.evaluate(async () => {
    const response = await fetch('/api/ledger/categories', {
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
    });
    const body = response.status === 200 ? ((await response.json()) as { usage: { used: number; limit: number | null } }) : null;
    return { status: response.status, usage: body?.usage ?? null };
  });
  expect(answer.status, 'the category list answers 200').toBe(200);
  if (answer.usage === null) {
    throw new Error('The transactions journey needs a readable category list.');
  }
  return answer.usage;
}

/** The mark the real list answer holds for one category (#463). */
async function readCategoryFavourite(page: Page, categoryId: string): Promise<boolean | null> {
  const answer = await page.evaluate(async (id) => {
    const response = await fetch('/api/ledger/categories', {
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
    });
    const body =
      response.status === 200
        ? ((await response.json()) as { categories: { id: string; favourite: boolean }[] })
        : null;
    return {
      status: response.status,
      favourite: body?.categories.find((category) => category.id === id)?.favourite ?? null,
    };
  }, categoryId);
  expect(answer.status, 'the category list answers 200').toBe(200);
  return answer.favourite;
}

interface EnglishStarterCategory {
  readonly name: string;
  readonly subcategories: readonly string[];
}

/** The English set of the real list answer, or null when the space has no open offer (#462). */
async function readEnglishStarterSet(page: Page): Promise<readonly EnglishStarterCategory[] | null> {
  const answer = await page.evaluate(async () => {
    const response = await fetch('/api/ledger/categories', {
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
    });
    const body =
      response.status === 200
        ? ((await response.json()) as {
            starterSet: { language: string; categories: { name: string; subcategories: string[] }[] }[] | null;
          })
        : null;
    return {
      status: response.status,
      english: body?.starterSet?.find((set) => set.language === 'en')?.categories ?? null,
    };
  });
  expect(answer.status, 'the category list answers 200').toBe(200);
  return answer.english;
}

/** The click's own write: its request and its answer. */
async function writeBy(
  page: Page,
  method: string,
  path: RegExp,
  act: () => Promise<void>,
): Promise<{ request: PwRequest; status: number; body: unknown }> {
  const responded = page.waitForResponse(
    (response) => path.test(new URL(response.url()).pathname) && response.request().method() === method,
  );
  await act();
  const response = await responded;
  const status = response.status();
  return { request: response.request(), status, body: status === 204 ? null : ((await response.json()) as unknown) };
}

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

/** The account id in a transactions address, or an error: the page the journey is on. */
function accountIdOfUrl(page: Page): string {
  const match = /^\/accounts\/([0-9a-f-]{36})\/transactions$/.exec(new URL(page.url()).pathname);
  const id = match?.[1];
  if (id === undefined) {
    throw new Error('The journey is not on a transactions page.');
  }
  return id;
}

function lineOf(page: Page, payee: string): ReturnType<Page['locator']> {
  return page.locator('li.transaction').filter({ hasText: payee });
}
function lineButton(page: Page, action: string, payee: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: new RegExp(`^${escapeRegex(action)} ${escapeRegex(payee)}, `) });
}
function entryOf(page: Page, id: string): ReturnType<Page['locator']> {
  return page.locator(`[data-undo-entry="${id}"]`);
}

test('transactions journey on the real stack', async ({ page, context, browser, baseURL }, testInfo) => {
  test.setTimeout(300_000);
  const base = requireBase(baseURL);
  const projectName = testInfo.project.name;
  const owner = accountsOwnerFor(projectName);
  const otherUser = otherAccountsOwnerFor(projectName);
  const requiresFull = accountsJourneyRequiresFullPath();
  const proved = new Set<TransactionsJourneyFact>();
  const prove = (fact: TransactionsJourneyFact): void => {
    proved.add(fact);
  };
  // Synthetic random-token texts: never a real name, payee or note (M417-05).
  const token = randomBytes(4).toString('hex');
  const payeeText = payeeCanary(token);
  const editedPayee = `${payeeText}-edited`;
  const noteText = noteCanary(token);
  const eurName = `Ledger EUR ${token}`;
  const jpyName = `Ledger JPY ${token}`;
  // Unique per run, so local leftovers cannot make a name "already used".
  const categoryName = `Cat-${token}`;
  const subcategoryName = `Sub-${token}`;
  let categoryLeg = true;
  let starterOffer = false;
  const everCreatedIds: string[] = [];
  const observedWrites: string[] = [];
  const createdAccountNames: string[] = [];
  let accountCreates = 0;
  page.on('request', (request) => {
    const pathname = new URL(request.url()).pathname;
    // Every write that names a transaction in its address; the create's own address has no id.
    if (request.method() !== 'GET' && pathname.startsWith(`${CREATE_PATH}/`) && pathname !== SEARCH_PATH) {
      observedWrites.push(pathname);
    }
  });

  await signIn(page, base, owner);
  const start = await readUsage(page);
  expect(start.status, 'the account list answers 200 before the journey starts').toBe(200);
  if (start.used === null) {
    throw new Error('The transactions journey needs a readable account list.');
  }
  const choice = chooseTransactionsPath(start.used, start.limit, requiresFull);
  if (!choice.ok) {
    throw new Error(choice.message); // before any write
  }
  const path = choice.path;
  const report = transactionsPathReport(path, projectName, start.used, start.limit, requiresFull);
  testInfo.annotations.push({ type: 'transactions-journey-path', description: report });
  console.log(`transactions-journey-path: ${report}`);

  // ---- the account that holds the journey's transactions ----------------------------------------
  let holderName = '';
  let eurId = '';
  let jpyId = '';
  await page.goto('/accounts');
  await expect(page.getByRole('heading', { level: 1, name: 'Accounts' })).toBeVisible();
  await expect(page.locator('.limit-use')).toBeVisible();

  async function createAccount(name: string, currency: string): Promise<string> {
    await page.getByLabel('Name', { exact: true }).fill(name);
    await page.getByLabel('Currency', { exact: true }).selectOption(currency);
    const responded = page.waitForResponse(
      (response) => new URL(response.url()).pathname === ACCOUNTS_PATH && response.request().method() === 'POST',
    );
    await page.getByRole('button', { name: SUBMIT_CREATE, exact: true }).click();
    const response = await responded;
    expect(response.status(), 'the account is created').toBe(201);
    accountCreates += 1;
    createdAccountNames.push(name);
    // The 201 is not the end of the create: the form resets after it (CreateAccountForm.tsx:146) and
    // the list reloads. Wait for both, or a second fill can land before the reset and be wiped.
    await expect(page.getByLabel('Name', { exact: true })).toHaveValue('');
    await expect(page.getByLabel('Currency', { exact: true })).toHaveValue('');
    await expect(page.locator('.account h3').filter({ hasText: name }).first()).toBeVisible();
    return ((await response.json()) as { id: string }).id;
  }

  await test.step('the accounts the journey writes in', async () => {
    if (path === 'own-accounts') {
      eurId = await createAccount(eurName, 'EUR');
      jpyId = await createAccount(jpyName, 'JPY');
      expect(accountCreates).toBe(expectedAccountCreates(path));
      holderName = eurName;
      prove('accounts-created');
    } else {
      // No room for two: the first account of the space holds the journey's own transactions.
      holderName = ((await page.locator('.account h3').first().textContent()) ?? '').trim();
      expect(holderName, 'the first account has a name').not.toBe('');
      expect(accountCreates).toBe(expectedAccountCreates(path));
    }
  });

  await test.step('the account row opens its transactions page', async () => {
    const registerLoaded = page.waitForResponse((response) => isRegisterRead(response.request()));
    await page.getByRole('link', { name: `Transactions of ${holderName}`, exact: true }).click();
    expect((await registerLoaded).status(), 'the register answers 200').toBe(200);
    await expect(page.getByRole('heading', { level: 1, name: `Transactions: ${holderName}`, exact: true })).toBeFocused();
    await expect(page).toHaveTitle(TRANSACTIONS_TITLE);
    prove('row-link-opens-page');
    if (path === 'own-accounts') {
      expect(accountIdOfUrl(page)).toBe(eurId);
      await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    }
    await expect(page.locator('.current-balance')).toContainText('Current balance');
    prove('register-loaded');
  });

  const holderId = accountIdOfUrl(page);
  const currencyLabel = (await page.locator('label').filter({ hasText: /^Amount in [A-Z]{3}$/ }).first().textContent()) ?? '';
  const currency = currencyLabel.replace('Amount in ', '').trim();
  const amount = amountFor(currency);
  let transactionId = '';
  let currentPayee = payeeText;
  let leftAfterDelete = 0;

  // #394 method 2, on the EUR account this run created, while it holds no transaction: the owner
  // restates the opening balance, with the antiforgery header, and the page says so.
  await test.step('set the opening balance of the new account (method 2)', async () => {
    if (path !== 'own-accounts') {
      return;
    }
    expect(currency, 'the journey created the EUR account first').toBe('EUR');
    const opener = page.getByRole('button', { name: `${SET_BALANCE_ACTION} of ${holderName}`, exact: true });
    await opener.click();
    const dialog = page.getByRole('dialog', { name: `Set the balance of ${holderName}`, exact: true });
    await expect(dialog).toBeVisible();
    await dialog.getByLabel(`New balance in ${currency}`, { exact: true }).fill('250.00');
    await dialog.getByLabel(METHOD_OPENING_LABEL, { exact: true }).check();
    // The new account has no opening date, so the dialog asks for one, prefilled with the local date.
    const openingDate = await dialog.getByLabel(LABEL_OPENING_DATE, { exact: true }).inputValue();
    expect(openingDate, 'the opening date is prefilled with a calendar date').toMatch(/^\d{4}-\d{2}-\d{2}$/);
    const requested = page.waitForRequest(isCorrect);
    const responded = page.waitForResponse((response) => isCorrect(response.request()));
    await dialog.getByRole('button', { name: SUBMIT_SET_BALANCE, exact: true }).click();
    const request = await requested;
    const response = await responded;
    expect(new URL(request.url()).pathname).toBe(`${ACCOUNTS_PATH}/${holderId}/opening-balance`);
    expect(request.postDataJSON() as unknown).toEqual({
      openingBalance: { amountMinor: 25000, currency },
      openingDate,
    });
    expect(await hasXsrfHeader(request), 'the opening-balance correction carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(200);
    await expect(dialog).toHaveCount(0);
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 250.00 EUR');
    await expect(page.locator('.status-message').filter({ hasText: 'Balance set to 250.00 EUR.' })).toBeVisible();
    await expect(opener).toBeFocused();
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    prove('set-balance-opening');
  });

  await test.step('add a transaction', async () => {
    const date = await page.getByLabel('Date', { exact: true }).inputValue();
    expect(date, 'the date field is prefilled with a calendar date').toMatch(/^\d{4}-\d{2}-\d{2}$/);
    await page.getByLabel('Spending', { exact: true }).check();
    await page.getByLabel(`Amount in ${currency}`, { exact: true }).fill(amount.typed);
    await page.getByLabel('Payee', { exact: true }).fill(payeeText);
    await page.getByLabel('Note (optional)', { exact: true }).fill(noteText);
    const requested = page.waitForRequest(isCreate);
    const responded = page.waitForResponse((response) => isCreate(response.request()));
    await page.getByRole('button', { name: SUBMIT_ADD, exact: true }).click();
    const request = await requested;
    const response = await responded;
    expect(request.postDataJSON() as unknown).toEqual({
      accountId: holderId,
      date,
      direction: 'spending',
      amount: { amountMinor: amount.minor, currency },
      payee: payeeText,
      note: noteText,
    });
    expect(String(request.postData())).toContain(`"amountMinor":${String(amount.minor)},`);
    expect(await hasXsrfHeader(request), 'the create carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(201);
    transactionId = ((await response.json()) as { id: string }).id;
    everCreatedIds.push(transactionId);
    prove('add-post-exact');
    await expect(lineOf(page, payeeText)).toContainText(noteText);
    await expect(page.locator('.status-message').filter({ hasText: `Transaction added: ${payeeText}` })).toBeVisible();
    await expect(page.getByLabel('Date', { exact: true })).toBeFocused();
    prove('add-listed');
  });

  // #461: the real serializer against the client's parsers, and the confirm header through the BFF
  // on the new routes. The leg deletes what it creates.
  await test.step('categories: create both levels, assign, then delete each', async () => {
    const holderPath = `/accounts/${holderId}/transactions`;
    async function openCategoriesPage(): Promise<void> {
      await page.goto('/categories');
      await expect(page.getByRole('heading', { level: 1, name: 'Categories', exact: true })).toBeVisible();
      await expect(page.locator('.limit-use')).toBeVisible();
    }
    async function openHolder(): Promise<void> {
      await page.goto(holderPath);
      await expect(lineOf(page, payeeText)).toBeVisible();
    }
    async function deleteEntry(accessibleName: string, path: RegExp): Promise<void> {
      await openCategoriesPage();
      await page.getByRole('button', { name: accessibleName, exact: true }).click();
      const written = await writeBy(page, 'DELETE', path, async () => {
        await page.getByRole('button', { name: CONFIRM_CATEGORY_DELETE, exact: true }).click();
      });
      expect(written.status).toBe(204);
      expect(await hasXsrfHeader(written.request), 'the delete carries X-XSRF-TOKEN').toBe(true);
      expect((await written.request.allHeaders())['decisya-confirm'], 'the delete carries the confirm header').toBe('delete');
      await openHolder();
    }

    await openCategoriesPage();
    const usage = await readCategoryUsage(page);
    const leg = chooseCategoryLeg(usage.used, usage.limit, requiresFull);
    if (!leg.ok) {
      throw new Error(leg.message); // before the leg writes anything
    }
    categoryLeg = leg.run;
    if (!leg.run) {
      testInfo.annotations.push({ type: 'transactions-journey-categories', description: CATEGORY_LEG_SKIPPED_REASON });
      console.log(`transactions-journey-categories: ${CATEGORY_LEG_SKIPPED_REASON}`);
      await openHolder();
      return;
    }

    // #462, read only: the journey never answers the offer, which would be permanent for the space.
    const offer = page.getByRole('region', { name: STARTER_HEADING, exact: true });
    const english = await readEnglishStarterSet(page);
    starterOffer = english !== null;
    if (english === null) {
      testInfo.annotations.push({ type: 'transactions-journey-starter-offer', description: STARTER_OFFER_SKIPPED_REASON });
      console.log(`transactions-journey-starter-offer: ${STARTER_OFFER_SKIPPED_REASON}`);
    } else {
      await expect(offer.locator('.starter-preview > ul > li > bdi')).toHaveText(english.map((entry) => entry.name));
      await expect(offer.locator('.starter-preview li li bdi')).toHaveText(english.flatMap((entry) => entry.subcategories));
      prove('starter-offer-shown');
    }

    await page.getByLabel('Category name', { exact: true }).fill(categoryName);
    const category = await writeBy(page, 'POST', /^\/api\/ledger\/categories$/, async () => {
      await page.getByRole('button', { name: SUBMIT_CREATE_CATEGORY, exact: true }).click();
    });
    expect(category.status).toBe(201);
    expect(await hasXsrfHeader(category.request), 'the create carries X-XSRF-TOKEN').toBe(true);
    const categoryId = (category.body as { id: string }).id;
    await expect(page.getByRole('heading', { level: 3, name: categoryName, exact: true })).toBeFocused();
    prove('category-created');
    if (starterOffer) {
      expect(await readEnglishStarterSet(page), 'the first category withdraws the offer').toBeNull();
      await expect(offer).toHaveCount(0);
      prove('starter-offer-withdrawn');
    }

    await page
      .getByRole('button', { name: `${ADD_SUBCATEGORY_ACTION}${HIDDEN_TO}${categoryName}`, exact: true })
      .click();
    await page.getByLabel('Sub-category name', { exact: true }).fill(subcategoryName);
    const subcategory = await writeBy(page, 'POST', /^\/api\/ledger\/categories\/[0-9a-f-]{36}\/subcategories$/, async () => {
      await page.getByRole('button', { name: SUBMIT_ADD_SUBCATEGORY, exact: true }).click();
    });
    expect(subcategory.status).toBe(201);
    const subcategoryId = (subcategory.body as { id: string }).id;
    await expect(page.locator('.entry-name').filter({ hasText: subcategoryName })).toBeFocused();
    prove('subcategory-created');

    // #463: mark on the page, see it first in the add form, unmark there.
    const favouritePath = /^\/api\/ledger\/categories\/[0-9a-f-]{36}\/favourite$/;
    const star = page.getByRole('button', { name: `Favourite ${categoryName}`, exact: true });
    const marking = await writeBy(page, 'PUT', favouritePath, async () => {
      await star.click();
    });
    expect(marking.status).toBe(204);
    expect(await hasXsrfHeader(marking.request), 'the mark carries X-XSRF-TOKEN').toBe(true);
    await expect(star).toHaveAttribute('aria-pressed', 'true');
    expect(await readCategoryFavourite(page, categoryId), 'the list answer holds the mark').toBe(true);
    prove('favourite-marked');

    await openHolder();
    const addCategory = page.getByLabel('Category', { exact: true });
    await addCategory.selectOption(categoryId);
    const labels = await addCategory.evaluate((element) =>
      Array.from((element as HTMLSelectElement).options, (option) => option.text.replace(/[\u2068\u2069]/g, '')),
    );
    const at = labels.indexOf(`${categoryName} (favourite)`);
    expect(at, 'the marked category is offered with "(favourite)"').toBeGreaterThan(0);
    // The person may hold other marks: everything offered before this one is a favourite too.
    expect(labels.slice(1, at).filter((label) => !label.endsWith(' (favourite)'))).toEqual([]);
    prove('favourite-first-in-form');

    const unmarking = await writeBy(page, 'DELETE', favouritePath, async () => {
      await star.click();
    });
    expect(unmarking.status).toBe(204);
    expect(await hasXsrfHeader(unmarking.request), 'the unmark carries X-XSRF-TOKEN').toBe(true);
    await expect(star).toHaveAttribute('aria-pressed', 'false');
    expect(await readCategoryFavourite(page, categoryId), 'the list answer holds no mark').toBe(false);
    prove('favourite-unmarked');

    await openHolder();
    await lineButton(page, EDIT_ACTION, payeeText).click();
    const dialog = page.getByRole('dialog', { name: 'Edit transaction', exact: true });
    await dialog.getByLabel('Category', { exact: true }).selectOption(categoryId);
    await dialog.getByLabel('Sub-category', { exact: true }).selectOption(subcategoryId);
    const assigned = await writeBy(page, 'PUT', ITEM_PATH, async () => {
      await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    });
    expect(assigned.status).toBe(200);
    expect(assigned.request.postDataJSON() as unknown).toMatchObject({ categoryId, subcategoryId });
    const chosen = lineOf(page, payeeText).locator('.transaction-category span');
    await expect(chosen).toHaveText([categoryName, subcategoryName]);
    prove('choice-assigned-listed');

    await deleteEntry(
      `${DELETE_ENTRY_ACTION} ${subcategoryName}${HIDDEN_IN}${categoryName}`,
      /^\/api\/ledger\/subcategories\/[0-9a-f-]{36}$/,
    );
    await expect(chosen).toHaveText([categoryName]);
    prove('subcategory-deleted-keeps-category');

    await deleteEntry(`${DELETE_ENTRY_ACTION} ${categoryName}`, /^\/api\/ledger\/categories\/[0-9a-f-]{36}$/);
    await expect(lineOf(page, payeeText).locator('.transaction-category')).toHaveText(UNCATEGORISED);
    prove('category-deleted-uncategorised');
  });

  await test.step('edit the payee with the version the server gave', async () => {
    await lineButton(page, EDIT_ACTION, currentPayee).click();
    const dialog = page.getByRole('dialog', { name: 'Edit transaction', exact: true });
    await expect(dialog).toBeVisible();
    await dialog.getByLabel('Payee', { exact: true }).fill(editedPayee);
    const requested = page.waitForRequest(isEdit);
    const responded = page.waitForResponse((response) => isEdit(response.request()));
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    const request = await requested;
    const response = await responded;
    const sent = request.postDataJSON() as { version: unknown; accountId: unknown; payee: unknown };
    expect(typeof sent.version, 'the version is a string, sent as received').toBe('string');
    expect(String(sent.version)).toMatch(/^[1-9][0-9]*$/);
    expect(sent.accountId).toBe(holderId);
    expect(sent.payee).toBe(editedPayee);
    expect(new URL(request.url()).pathname).toBe(`${CREATE_PATH}/${transactionId}`);
    expect(await hasXsrfHeader(request), 'the edit carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(200);
    const saved = (await response.json()) as { version: string };
    expect(saved.version, 'the saved transaction has a new version').not.toBe(sent.version);
    prove('edit-put-version');
    currentPayee = editedPayee;
    await expect(dialog).toHaveCount(0);
    await expect(lineOf(page, editedPayee)).toBeVisible();
    await expect(lineButton(page, EDIT_ACTION, editedPayee)).toBeFocused();
    prove('edit-listed');
  });

  await test.step('move the line to the JPY account, the amount typed again', async () => {
    if (path !== 'own-accounts') {
      return;
    }
    await lineButton(page, EDIT_ACTION, currentPayee).click();
    const dialog = page.getByRole('dialog', { name: 'Edit transaction', exact: true });
    await expect(dialog).toBeVisible();
    await dialog.getByLabel('Account', { exact: true }).selectOption(jpyId);
    await expect(dialog.getByText(moveSentence('JPY', amountFor('EUR').typed, 'EUR'))).toBeVisible();
    prove('move-sentence');
    const yen = amountFor('JPY');
    await dialog.getByLabel('Amount in JPY', { exact: true }).fill(yen.typed);
    const requested = page.waitForRequest(isEdit);
    const responded = page.waitForResponse((response) => isEdit(response.request()));
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    const request = await requested;
    const response = await responded;
    const sent = request.postDataJSON() as { accountId: unknown; amount: unknown };
    expect(sent.accountId).toBe(jpyId);
    expect(sent.amount).toEqual({ amountMinor: yen.minor, currency: 'JPY' });
    expect(await hasXsrfHeader(request), 'the move carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(200);
    prove('move-put-200');
    await expect(dialog).toHaveCount(0);
    await expect(lineOf(page, editedPayee)).toHaveCount(0);
    const moved = page.locator('.status-message').filter({ hasText: MOVED_BEFORE });
    await expect(moved).toContainText(jpyName);
    // The reload of the EUR page may still be answering: wait for the JPY account's own register.
    const registerLoaded = page.waitForResponse(
      (reply) => isRegisterRead(reply.request()) && new URL(reply.url()).pathname === `${ACCOUNTS_PATH}/${jpyId}/transactions`,
    );
    await moved.getByRole('link', { name: jpyName, exact: true }).click();
    expect((await registerLoaded).status()).toBe(200);
    expect(accountIdOfUrl(page)).toBe(jpyId);
    await expect(lineOf(page, editedPayee)).toBeVisible();
    prove('move-listed');
  });

  // #477: the space list, after the legs that wrote. It filters by the run's own payee token, so a
  // local stack's older lines do not change what is asserted. On the own-accounts path a second line
  // is added to the EUR account for it, and deleted again.
  await test.step('the space list: part of a payee, "Uncategorised" and the account link', async () => {
    const start = accountIdOfUrl(page);
    const secondPayee = `${payeeText}-second`;
    let secondId = '';
    if (path === 'own-accounts') {
      await page.goto(`/accounts/${eurId}/transactions`);
      await page.getByLabel('Spending', { exact: true }).check();
      await page.getByLabel('Amount in EUR', { exact: true }).fill('1.00');
      await page.getByLabel('Payee', { exact: true }).fill(secondPayee);
      const added = await writeBy(page, 'POST', /^\/api\/ledger\/transactions$/, async () => {
        await page.getByRole('button', { name: SUBMIT_ADD, exact: true }).click();
      });
      expect(added.status).toBe(201);
      secondId = (added.body as { id: string }).id;
      everCreatedIds.push(secondId);
      await expect(lineOf(page, secondPayee)).toBeVisible();
    }

    await page.goto('/transactions');
    await expect(page.getByRole('heading', { level: 1, name: 'Transactions', exact: true })).toBeVisible();
    // Part of the name, in another case.
    await page.getByLabel(LABEL_PAYEE_FILTER, { exact: true }).fill(token.toUpperCase());
    await page.getByLabel('Category', { exact: true }).selectOption({ label: UNCATEGORISED });
    const searched = await writeBy(page, 'POST', /^\/api\/ledger\/transactions\/search$/, async () => {
      await page.getByRole('button', { name: APPLY_FILTERS, exact: true }).click();
    });
    expect(searched.status).toBe(200);
    expect(await hasXsrfHeader(searched.request), 'the search carries X-XSRF-TOKEN').toBe(true);
    expect(new URL(searched.request.url()).search, 'no query string').toBe('');
    expect(searched.request.postDataJSON() as unknown).toEqual({ payee: token.toUpperCase(), uncategorised: true });
    expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe('/transactions');
    const lines = page.locator('.search-table tbody tr');
    const expected = path === 'own-accounts' ? 2 : 1;
    await expect(page.locator('.result-count')).toHaveText(expected === 1 ? '1 transaction' : '2 transactions');
    await expect(lines).toHaveCount(expected);
    await expect(lines.filter({ hasText: editedPayee })).toHaveCount(1);
    prove('space-list-filtered');
    if (path === 'own-accounts') {
      // Both are dated today, so the one created later is first.
      await expect(lines.nth(0)).toContainText(secondPayee);
      await expect(lines.nth(0).getByRole('link', { name: eurName, exact: true })).toBeVisible();
      await expect(lines.nth(1)).toContainText(editedPayee);
      await expect(lines.nth(1).getByRole('link', { name: jpyName, exact: true })).toBeVisible();
      prove('space-list-two-accounts');

      await page.goto(`/accounts/${eurId}/transactions`);
      await lineButton(page, DELETE_ACTION, secondPayee).click();
      const dialog = page.getByRole('dialog', { name: 'Delete this transaction?', exact: true });
      const deleted = await writeBy(page, 'DELETE', ITEM_PATH, async () => {
        await dialog.getByRole('button', { name: 'Delete transaction', exact: true }).click();
      });
      expect(deleted.status).toBe(200);
      expect(new URL(deleted.request.url()).pathname).toBe(`${CREATE_PATH}/${secondId}`);
      await page.goto('/transactions');
      await page.getByLabel(LABEL_PAYEE_FILTER, { exact: true }).fill(token);
      await page.getByRole('button', { name: APPLY_FILTERS, exact: true }).click();
      await expect(page.locator('.result-count')).toHaveText('1 transaction');
    }

    // The account's name on the line leads to its page, where the journey goes on.
    const link = lines.filter({ hasText: editedPayee }).getByRole('link');
    await link.click();
    await expect(page.getByRole('heading', { level: 1, name: /^Transactions: / })).toBeVisible();
    expect(accountIdOfUrl(page)).toBe(start);
    await expect(lineOf(page, editedPayee)).toBeVisible();
  });

  async function deleteConfirmed(): Promise<{ request: PwRequest; status: number; extensionsLeft: number; remainingMs: number }> {
    await lineButton(page, DELETE_ACTION, currentPayee).click();
    const dialog = page.getByRole('dialog', { name: 'Delete this transaction?', exact: true });
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveAccessibleDescription(/You can undo the deletion for 60 seconds, and only while this page stays open\./);
    await expect(dialog.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
    const requested = page.waitForRequest(isDelete);
    const responded = page.waitForResponse((response) => isDelete(response.request()));
    await dialog.getByRole('button', { name: 'Delete transaction', exact: true }).click();
    const request = await requested;
    const response = await responded;
    const answer = (await response.json()) as {
      transactionId: string;
      undoRemainingMilliseconds: number;
      extensionsLeft: number;
    };
    expect(answer.transactionId).toBe(transactionId);
    return {
      request,
      status: response.status(),
      extensionsLeft: answer.extensionsLeft,
      remainingMs: answer.undoRemainingMilliseconds,
    };
  }

  await test.step('delete: the confirm header, the antiforgery header, no body, and the offer to undo', async () => {
    const { request, status, extensionsLeft, remainingMs } = await deleteConfirmed();
    expect(new URL(request.url()).pathname).toBe(`${CREATE_PATH}/${transactionId}`);
    expect(await hasXsrfHeader(request), 'the delete carries X-XSRF-TOKEN').toBe(true);
    expect((await request.allHeaders())['decisya-confirm'], 'the delete carries the confirm header').toBe('delete');
    expect(request.postData(), 'a delete sends no body').toBeNull();
    expect(status).toBe(200);
    prove('delete-request-exact');
    leftAfterDelete = extensionsLeft;
    expect(remainingMs, 'the server leaves time to undo').toBeGreaterThan(0);
    expect(remainingMs, 'the undo window is at most a minute').toBeLessThanOrEqual(60_000);
    const entry = entryOf(page, transactionId);
    await expect(page.getByRole('heading', { level: 2, name: HEADING_PENDING, exact: true })).toBeVisible();
    await expect(entry.getByRole('timer')).toHaveText(/^(1:00|0:[0-5]\d)$/);
    await expect(entry.getByText(extensionsLeftText(leftAfterDelete), { exact: true })).toBeVisible();
    await expect(lineOf(page, editedPayee)).toHaveCount(0);
    prove('undo-offer-shown');
  });

  await test.step('undo restores the line', async () => {
    const entry = entryOf(page, transactionId);
    const undoButton = page.getByRole('button', { name: `Undo deletion of ${editedPayee}`, exact: true });
    await expect(undoButton).toBeFocused();
    const requested = page.waitForRequest(isUndo);
    const responded = page.waitForResponse((response) => isUndo(response.request()));
    await undoButton.click();
    const request = await requested;
    expect(await hasXsrfHeader(request), 'the undo carries X-XSRF-TOKEN').toBe(true);
    expect((await responded).status()).toBe(200);
    await expect(entry).toHaveCount(0);
    await expect(lineOf(page, editedPayee)).toBeVisible();
    await expect(lineOf(page, editedPayee)).toBeFocused();
    prove('undo-restored');
  });

  // #394 method 1, on the JPY account this run created (the page after the move): one adjustment for
  // the difference, observed with the antiforgery header, then deleted, so the journey leaves no
  // adjustment behind that it did not delete (the residue rule). The write is on a canary account only.
  await test.step('set the balance by an adjustment (method 1), then delete it', async () => {
    if (path !== 'own-accounts') {
      return;
    }
    expect(accountIdOfUrl(page), 'the journey is on the JPY account it created').toBe(jpyId);
    const yen = amountFor('JPY');
    const opener = page.getByRole('button', { name: `${SET_BALANCE_ACTION} of ${jpyName}`, exact: true });
    await opener.click();
    const dialog = page.getByRole('dialog', { name: `Set the balance of ${jpyName}`, exact: true });
    await expect(dialog).toBeVisible();
    await dialog.getByLabel('New balance in JPY', { exact: true }).fill('100');
    await dialog.getByLabel(METHOD_ADJUSTMENT_LABEL, { exact: true }).check();
    const requested = page.waitForRequest(isAdjust);
    const responded = page.waitForResponse((response) => isAdjust(response.request()));
    await dialog.getByRole('button', { name: SUBMIT_SET_BALANCE, exact: true }).click();
    const request = await requested;
    const response = await responded;
    expect(new URL(request.url()).pathname).toBe(`${ACCOUNTS_PATH}/${jpyId}/balance-adjustments`);
    // Exactly the two members: the balance wanted and the balance seen (the line of the move: minus its amount).
    expect(request.postDataJSON() as unknown).toEqual({
      newBalance: { amountMinor: 100, currency: 'JPY' },
      expectedBalance: { amountMinor: -yen.minor, currency: 'JPY' },
    });
    expect(await hasXsrfHeader(request), 'the set-balance write carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(201);
    const answer = (await response.json()) as {
      transaction: { id: string; kind: string; payee: unknown; note: unknown };
      balance: { amountMinor: number; currency: string };
    };
    expect(answer.transaction.kind).toBe('balanceAdjustment');
    expect(answer.transaction.payee).toBeNull();
    expect(answer.transaction.note).toBeNull();
    expect(answer.balance).toEqual({ amountMinor: 100, currency: 'JPY' });
    const adjustmentId = answer.transaction.id;
    everCreatedIds.push(adjustmentId);
    await expect(dialog).toHaveCount(0);
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 100 JPY');
    await expect(page.locator('.status-message').filter({ hasText: 'Balance set to 100 JPY.' })).toBeVisible();
    const adjustmentLine = lineOf(page, BALANCE_ADJUSTMENT_LABEL);
    await expect(adjustmentLine).toBeVisible();
    await expect(adjustmentLine).toBeFocused();
    prove('set-balance-adjustment');

    // The adjustment is deleted again: a deletion pending ends on the server by itself.
    await lineButton(page, DELETE_ACTION, BALANCE_ADJUSTMENT_LABEL).click();
    const deleteDialog = page.getByRole('dialog', { name: 'Delete this transaction?', exact: true });
    await expect(deleteDialog).toBeVisible();
    const deleteResponded = page.waitForResponse((reply) => isDelete(reply.request()));
    await deleteDialog.getByRole('button', { name: 'Delete transaction', exact: true }).click();
    const deleteResponse = await deleteResponded;
    expect(new URL(deleteResponse.url()).pathname).toBe(`${CREATE_PATH}/${adjustmentId}`);
    expect(deleteResponse.status()).toBe(200);
    await expect(entryOf(page, adjustmentId)).toBeVisible();
    await expect(page.locator('.current-balance')).toHaveText(/^Current balance: -?\d+ JPY$/);
  });

  await test.step('delete again, add one minute for real, and leave the deletion pending', async () => {
    const { status, extensionsLeft } = await deleteConfirmed();
    expect(status).toBe(200);
    leftAfterDelete = extensionsLeft;
    const entry = entryOf(page, transactionId);
    await expect(entry.getByRole('timer')).toHaveText(/^(1:00|0:[0-5]\d)$/);
    const extendButton = page.getByRole('button', {
      name: `Add time of 1 minute to the undo of ${editedPayee}`,
      exact: true,
    });
    const requested = page.waitForRequest(isExtend);
    const responded = page.waitForResponse((response) => isExtend(response.request()));
    await extendButton.click();
    const request = await requested;
    const response = await responded;
    expect(await hasXsrfHeader(request), 'the extension carries X-XSRF-TOKEN').toBe(true);
    expect(response.status()).toBe(200);
    const answer = (await response.json()) as { transactionId: string; extensionsLeft: number };
    expect(answer.transactionId).toBe(transactionId);
    expect(answer.extensionsLeft, 'the server counts one extension used').toBe(leftAfterDelete - 1);
    prove('extend-200');
    await expect(entry.getByText(extensionsLeftText(answer.extensionsLeft), { exact: true })).toBeVisible();
    await expect(entry.getByRole('timer')).toHaveText(/^[0-2]:\d\d$/);
    // The offer stays: the last deletion is left pending and ends on the server by itself.
    await expect(page.getByRole('button', { name: `Undo deletion of ${editedPayee}`, exact: true })).toBeVisible();
    await expect(lineOf(page, editedPayee)).toHaveCount(0);
    prove('final-delete-pending');
  });

  await test.step('nothing about the transactions is kept on the device', async () => {
    // The positive anchor first: the pending offer is on screen, so the absence checks look at real data.
    await expect(page.getByRole('heading', { level: 2, name: HEADING_PENDING, exact: true })).toBeVisible();
    const state = await readDeviceState(page, context);
    const allowlist = readAllowlist();
    const haystack = [
      state.url,
      state.title,
      state.cookieText,
      ...state.localEntries,
      ...state.sessionEntries,
      ...state.databases,
    ].join('\n');
    for (const secret of [payeeText, editedPayee, noteText, categoryName, subcategoryName, ...createdAccountNames, holderName]) {
      expect(haystack, 'device state holds a canary text').not.toContain(secret);
    }
    expect(state.title).toBe(TRANSACTIONS_TITLE);
    expect(state.cookieNames.filter((name) => !isAllowed(allowlist, 'cookie', name))).toEqual([]);
    expect(state.localEntries).toEqual([]);
    expect(state.sessionEntries).toEqual([]);
    expect(state.databases).toEqual([]);
    prove('storage-clean');
  });

  await test.step('the other user does not see this account or its lines', async () => {
    const otherContext = await browser.newContext({ baseURL: base, ignoreHTTPSErrors: true });
    try {
      const otherPage = await otherContext.newPage();
      await signIn(otherPage, base, otherUser);
      const accountId = accountIdOfUrl(page);
      await otherPage.goto(`/accounts/${accountId}/transactions`);
      // The positive anchor: the other user's own page has loaded and refused, then the absence is checked.
      await expect(otherPage.getByRole('heading', { level: 1, name: NOT_FOUND_HEADING, exact: true })).toBeVisible();
      for (const text of [payeeText, editedPayee, noteText, holderName]) {
        await expect(otherPage.getByText(text)).toHaveCount(0);
      }
      const content = await otherPage.content();
      for (const text of [payeeText, noteText]) {
        expect(content).not.toContain(text);
      }
      prove('isolation');
    } finally {
      await otherContext.close();
    }
  });

  // Only transactions this run created were written to, found by the ids of its own 201 answers.
  expect(writesOutsideRun(everCreatedIds, observedWrites), 'write addresses of transactions this run did not create').toEqual([]);
  prove('writes-only-own');
  expect(observedWrites.length, 'the journey observed its own writes').toBeGreaterThan(0);

  const { missing, extra } = compareTransactionsFacts(path, proved, categoryLeg, starterOffer);
  expect({ missing, extra }, `facts proved on the ${path} path`).toEqual({ missing: [], extra: [] });
});
