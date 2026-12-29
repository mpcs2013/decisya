import type { BrowserContext, Locator, Page } from '@playwright/test';
import { SUBMIT_ADD } from '../src/transactions/messages';
import { TRANSACTIONS_STUB_ACCOUNT_ID } from './audited-pages';
import {
  ADD_SUBCATEGORY_ACTION,
  CONFIRM_DELETE,
  DELETE_ACTION,
  MOVE_ACTION,
  RENAME_ACTION,
  STARTER_ACCEPT,
  SUBMIT_ADD_SUBCATEGORY,
  SUBMIT_CREATE_CATEGORY,
  SUBMIT_MOVE,
  SUBMIT_RENAME,
} from '../src/categories/messages';
import {
  ID_BILLS,
  ID_GAS,
  ID_TRAVEL_CATEGORY,
  ID_WATER,
  categoryHeading,
  categoryStatus,
  control,
  openCategories,
  openStarterOffer,
  seed,
  starterOffer,
  sub,
} from './category-stubs';
import { expect, test } from './fixtures';
import {
  LABEL_COFFEE,
  coffeeInBills,
  editButton,
  editDialog,
  openTransactions,
  stubTransactionsPage,
} from './transaction-stubs';
import {
  isAllowed,
  LEGAL_LANGUAGES,
  legalViews,
  readAllowlist,
  titleOf,
  type LegalLanguage,
} from './legal-data';
import { signIn, SESSION_COOKIE, XSRF_COOKIE } from './support';

// #338 Story 7 and NFR-77 with G3's M3: nothing is stored that the allowlist does not name, the
// language choice stores nothing, and no request leaves the application's own origin. Each check
// observes something first, so it cannot pass on an empty read.

const AF_COOKIE = '__Host-decisya-af';
const ME = (url: string): boolean => new URL(url).pathname === '/bff/me';

const allowlist = readAllowlist();

interface DeviceState {
  readonly cookies: string[];
  readonly cookieNames: string[];
  readonly localKeys: string[];
  readonly sessionKeys: string[];
  readonly databases: string[];
}

/** Reads every kind of device storage. IndexedDB must be observable: a missing API fails. */
async function readDeviceState(page: Page, context: BrowserContext): Promise<DeviceState> {
  // Through the context, never document.cookie: it misses the HttpOnly cookies.
  const all = await context.cookies();
  const inPage = await page.evaluate(async () => {
    if (typeof indexedDB.databases !== 'function') {
      throw new Error('indexedDB.databases is not available: the IndexedDB check cannot run.');
    }
    const databases = await indexedDB.databases();
    return {
      localKeys: Object.keys(window.localStorage),
      sessionKeys: Object.keys(window.sessionStorage),
      databases: databases.map((database) => database.name ?? '(unnamed)'),
    };
  });
  return {
    cookies: all.map((cookie) => `${cookie.domain}${cookie.path} ${cookie.name}=${cookie.value}`).sort(),
    cookieNames: all.map((cookie) => cookie.name),
    ...inPage,
  };
}

function unlisted(state: DeviceState): string[] {
  return [
    ...state.cookieNames
      .filter((name) => !isAllowed(allowlist, 'cookie', name))
      .map((name) => `cookie ${name}`),
    ...state.localKeys
      .filter((name) => !isAllowed(allowlist, 'localStorage', name))
      .map((name) => `localStorage ${name}`),
    ...state.sessionKeys
      .filter((name) => !isAllowed(allowlist, 'sessionStorage', name))
      .map((name) => `sessionStorage ${name}`),
    ...state.databases
      .filter((name) => !isAllowed(allowlist, 'indexedDB', name))
      .map((name) => `indexedDB ${name}`),
  ];
}

/** Waits until the cookies named are in the context (they arrive with the /bff/me response). */
async function expectCookies(context: BrowserContext, names: readonly string[]): Promise<void> {
  await expect
    .poll(async () => (await context.cookies()).map((cookie) => cookie.name), {
      message: `cookies ${names.join(', ')} are set`,
    })
    .toEqual(expect.arrayContaining([...names]));
}

// #461 M461-01 c: category and sub-category names stay text, on the screen, and nowhere else.
const MARKUP_NAME = '<img src=x onerror=alert(1)>';
const RTL_NAME = 'שלום עולם';

/** Every place a name must never reach, read as one text. */
async function addressAndDevice(page: Page): Promise<string> {
  return page.evaluate(() =>
    JSON.stringify([
      document.title,
      window.location.href,
      decodeURIComponent(window.location.href),
      window.history.state,
      Object.entries(window.localStorage),
      Object.entries(window.sessionStorage),
    ]),
  );
}

async function expectNoName(page: Page, after: string): Promise<void> {
  const state = await addressAndDevice(page);
  for (const name of [MARKUP_NAME, RTL_NAME, 'onerror']) {
    expect(state, after).not.toContain(name);
  }
}

test('category names are text, and reach no title, address, history state or web storage', async ({ page, baseURL }) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  const dialogs: string[] = [];
  page.on('dialog', (dialog) => {
    dialogs.push(dialog.message());
    void dialog.dismiss();
  });
  await openCategories(page, baseURL, {
    categories: [
      seed(ID_BILLS, MARKUP_NAME, [sub(ID_WATER, RTL_NAME)]),
      seed(ID_TRAVEL_CATEGORY, RTL_NAME, [sub(ID_GAS, MARKUP_NAME)]),
    ],
  });
  const noImage = async (): Promise<void> => {
    await expect(page.locator('main img, main [onerror]')).toHaveCount(0);
  };
  await noImage();
  await expectNoName(page, 'list');

  await page.getByLabel('Category name', { exact: true }).fill(`${MARKUP_NAME} 2`);
  await control(page, SUBMIT_CREATE_CATEGORY).click();
  await expect(categoryHeading(page, `${MARKUP_NAME} 2`)).toBeFocused();
  await expectNoName(page, 'create');

  await control(page, `${RENAME_ACTION} ${RTL_NAME}`).click();
  await page.getByLabel(`New name for ${RTL_NAME}`, { exact: true }).fill(`${RTL_NAME} 2`);
  await control(page, SUBMIT_RENAME).click();
  await expect(categoryHeading(page, `${RTL_NAME} 2`)).toBeFocused();
  await expectNoName(page, 'rename');

  await control(page, `${MOVE_ACTION} ${RTL_NAME}, in ${MARKUP_NAME}`).click();
  await control(page, SUBMIT_MOVE).click();
  await expect(categoryStatus(page)).toContainText('Sub-category moved');
  await noImage();
  await expectNoName(page, 'move');

  const parent = `${MARKUP_NAME} 2`;
  const added = `${MARKUP_NAME} sub`;
  const renamed = `${RTL_NAME} sub 2`;
  await control(page, `${ADD_SUBCATEGORY_ACTION} to ${parent}`).click();
  await page.getByLabel('Sub-category name', { exact: true }).fill(added);
  await control(page, SUBMIT_ADD_SUBCATEGORY).click();
  await expect(categoryStatus(page)).toContainText('Sub-category added');
  await noImage();
  await expectNoName(page, 'add a sub-category');

  await control(page, `${RENAME_ACTION} ${added}, in ${parent}`).click();
  await page.getByLabel(`New name for ${added}`, { exact: true }).fill(renamed);
  await control(page, SUBMIT_RENAME).click();
  await expect(categoryStatus(page)).toContainText('Renamed to');
  await noImage();
  await expectNoName(page, 'rename a sub-category');

  await control(page, `${DELETE_ACTION} ${renamed}, in ${parent}`).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await noImage();
  await expectNoName(page, 'sub-category delete dialog');
  await control(page, CONFIRM_DELETE).click();
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(categoryStatus(page)).toContainText('Deleted');
  await noImage();
  await expectNoName(page, 'delete a sub-category');

  await control(page, `${DELETE_ACTION} ${MARKUP_NAME}`).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await noImage();
  await expectNoName(page, 'delete dialog');
  await control(page, CONFIRM_DELETE).click();
  await expect(categoryStatus(page)).toContainText('Deleted');
  await noImage();
  await expectNoName(page, 'delete');
  expect(dialogs).toEqual([]);
});

test('category names on a line and in the controls are text and stay out of the address and storage', async ({
  page,
  baseURL,
}) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  await stubTransactionsPage(page, [coffeeInBills({ subcategoryId: ID_WATER })], {
    categories: [seed(ID_BILLS, MARKUP_NAME, [sub(ID_WATER, RTL_NAME)])],
  });
  await openTransactions(page, baseURL);
  await expect(page.locator('.category-name bdi')).toHaveText(MARKUP_NAME);
  await expect(page.locator('.subcategory-name bdi')).toHaveText(RTL_NAME);
  await editButton(page, LABEL_COFFEE).click();
  await expect(editDialog(page)).toBeVisible();
  await expect(page.locator('main img')).toHaveCount(0);
  await expectNoName(page, 'transactions page and edit dialog');
});

// #463 S463-01: a mark and an unmark leave no name and no person id in the title, address, history
// state or web storage. The SPA is never sent a person id, so the check is that no id at all is
// there beyond the one account id of the transactions page's own address.
const ANY_UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

async function expectNoNameAndNoId(page: Page, after: string): Promise<void> {
  await expectNoName(page, after);
  const state = await addressAndDevice(page);
  expect(state.replaceAll(TRANSACTIONS_STUB_ACCOUNT_ID, ''), after).not.toMatch(ANY_UUID);
}

async function markAndUnmark(page: Page, scope: Locator, name: string): Promise<void> {
  const toggle = scope.getByRole('button', { name, exact: true });
  for (const pressed of ['true', 'false']) {
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-pressed', pressed);
    await expectNoNameAndNoId(page, `${pressed === 'true' ? 'mark' : 'unmark'} on the page or a form`);
  }
}

test('a mark and an unmark on the categories page leave no name or id behind', async ({ page, baseURL }) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  await openCategories(page, baseURL, { categories: [seed(ID_BILLS, MARKUP_NAME, [sub(ID_WATER, RTL_NAME)])] });
  const main = page.getByRole('main');
  await markAndUnmark(page, main, `Favourite ${MARKUP_NAME}`);
  await markAndUnmark(page, main, `Favourite ${RTL_NAME}, in ${MARKUP_NAME}`);
  await expect(page.locator('main img, main [onerror]')).toHaveCount(0);
});

test('a mark and an unmark in both transaction forms leave no name or id behind', async ({ page, baseURL }) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  await stubTransactionsPage(page, [coffeeInBills({ subcategoryId: ID_WATER })], {
    categories: [seed(ID_BILLS, MARKUP_NAME, [sub(ID_WATER, RTL_NAME)])],
  });
  await openTransactions(page, baseURL);
  const addForm = page
    .locator('form.account-form')
    .filter({ has: page.getByRole('button', { name: SUBMIT_ADD, exact: true }) });
  await addForm.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
  await addForm.getByLabel('Sub-category', { exact: true }).selectOption(ID_WATER);
  await markAndUnmark(page, addForm, `Favourite ${MARKUP_NAME}`);
  await markAndUnmark(page, addForm, `Favourite ${RTL_NAME}, in ${MARKUP_NAME}`);

  await editButton(page, LABEL_COFFEE).click();
  const dialog = editDialog(page);
  await markAndUnmark(page, dialog, `Favourite ${MARKUP_NAME}`);
  await markAndUnmark(page, dialog, `Favourite ${RTL_NAME}, in ${MARKUP_NAME}`);
  await expect(page.locator('main img, main [onerror]')).toHaveCount(0);
});

// #462 S462-01: the chosen language and the starter names stay on the screen.
test('the starter offer writes nothing to the title, address, history state or web storage', async ({ page, baseURL }) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  await openStarterOffer(page, baseURL);
  const before = await addressAndDevice(page);
  const expectUnchanged = async (after: string): Promise<void> => {
    const state = await addressAndDevice(page);
    expect(state, after).toBe(before);
    for (const word of ['pt-PT', 'Português', 'Habitação', 'Faturas e serviços']) {
      expect(state, after).not.toContain(word);
    }
  };

  await starterOffer(page).getByRole('radio', { name: 'Português', exact: true }).check();
  await expect(starterOffer(page).getByText('Habitação', { exact: true })).toBeVisible();
  await expectUnchanged('language change');

  await control(page, STARTER_ACCEPT).click();
  await expect(categoryHeading(page, 'Habitação')).toBeVisible();
  await expectUnchanged('accept');
});

test('the allowlist file is read and holds entries', () => {
  expect(allowlist.length).toBeGreaterThanOrEqual(10);
  expect(allowlist.some((entry) => entry.name === AF_COOKIE)).toBe(true);
});

const anonymousViews: readonly { name: string; url: string }[] = [
  { name: 'home', url: '/' },
  ...legalViews.map((view) => ({ name: view.url, url: view.url })),
  { name: 'not found', url: '/no/such/page' },
];

for (const view of anonymousViews) {
  test(`signed out, ${view.name}: only allowlisted device storage, security cookies present`, async ({
    page,
    context,
  }) => {
    const me = page.waitForResponse((response) => ME(response.url()));
    await page.goto(view.url);
    expect((await me).status()).toBe(200);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    // The positive pin: the test cannot pass by the cookies being absent.
    await expectCookies(context, [AF_COOKIE, XSRF_COOKIE]);

    const state = await readDeviceState(page, context);
    expect(state.cookieNames).toEqual(expect.arrayContaining([AF_COOKIE, XSRF_COOKIE]));
    expect(state.cookieNames).not.toContain(SESSION_COOKIE);
    expect(unlisted(state), 'device storage that is not on the allowlist').toEqual([]);
    expect(state.localKeys).toEqual([]);
    expect(state.sessionKeys).toEqual([]);
    expect(state.databases).toEqual([]);
  });
}

for (const page of ['privacy', 'terms', 'contact'] as const) {
  test(`the language choice on /${page} adds and changes nothing`, async ({
    page: browserPage,
    context,
  }) => {
    const me = browserPage.waitForResponse((response) => ME(response.url()));
    await browserPage.goto(`/${page}`);
    expect((await me).status()).toBe(200);
    await expectCookies(context, [AF_COOKIE, XSRF_COOKIE]);
    const before = await readDeviceState(browserPage, context);
    expect(before.cookies.length).toBeGreaterThanOrEqual(2);

    const choice = browserPage.getByRole('navigation', { name: 'Language of this text' });
    const labels: Record<LegalLanguage, string> = { en: 'English', de: 'Deutsch', fr: 'Français' };
    for (const language of [...LEGAL_LANGUAGES, 'de' as const]) {
      await choice.getByRole('link', { name: labels[language], exact: true }).click();
      // First prove the language really changed, then compare.
      await expect(browserPage).toHaveURL(new RegExp(`/${page}\\?lang=${language}$`));
      await expect(browserPage.locator('html')).toHaveAttribute('lang', language);
      await expect(browserPage.getByRole('heading', { level: 1 })).toHaveText(
        titleOf(page, language),
      );
      const after = await readDeviceState(browserPage, context);
      // Names and values: a changed value would mean a full reload happened.
      expect(after.cookies).toEqual(before.cookies);
      expect(after.localKeys).toEqual([]);
      expect(after.sessionKeys).toEqual([]);
      expect(after.databases).toEqual([]);
    }
  });
}

test('signed in: only allowlisted device storage on home and on each legal page', async ({
  page,
  context,
  baseURL,
}) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  await signIn(page, baseURL, 'dev-alice');

  const urls = ['/', ...legalViews.filter((view) => view.language === 'en').map((v) => v.url)];
  for (const url of urls) {
    const me = page.waitForResponse((response) => ME(response.url()));
    await page.goto(url);
    expect((await me).status()).toBe(200);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    // The session cookie pins that the sign-in happened.
    await expectCookies(context, [AF_COOKIE, XSRF_COOKIE, SESSION_COOKIE]);

    const state = await readDeviceState(page, context);
    expect(state.cookieNames).toEqual(expect.arrayContaining([SESSION_COOKIE]));
    expect(unlisted(state), `device storage on ${url} that is not on the allowlist`).toEqual([]);
    expect(state.localKeys).toEqual([]);
    expect(state.sessionKeys).toEqual([]);
    expect(state.databases).toEqual([]);
  }
});

// No third-party origin. The listener is on the context and attached before the first goto.
function recordRequests(context: BrowserContext): string[] {
  const urls: string[] = [];
  context.on('request', (request) => {
    urls.push(request.url());
  });
  return urls;
}

function expectOnlyOwnOrigin(urls: readonly string[], baseURL: string): void {
  const appOrigin = new URL(baseURL).origin;
  expect(appOrigin).not.toBe('null');
  // The recorded set is not empty and holds the things a legal page must load.
  expect(urls.length).toBeGreaterThan(0);
  const paths = urls.map((url) => new URL(url).pathname);
  expect(paths.some((path) => path.startsWith('/assets/') && path.endsWith('.js'))).toBe(true);
  expect(paths).toContain('/bff/me');
  // Full origins: scheme, host and port. An opaque origin (data:, blob:) is a failure too.
  const foreign = urls.filter((url) => {
    const origin = new URL(url).origin;
    return origin === 'null' || origin !== appOrigin;
  });
  expect(foreign, 'requests to another origin').toEqual([]);
}

for (const view of legalViews) {
  test(`${view.url}: every request stays on the application origin`, async ({
    page,
    context,
    baseURL,
  }) => {
    if (baseURL === undefined) {
      throw new Error('The Playwright config must set baseURL.');
    }
    const urls = recordRequests(context);
    const me = page.waitForResponse((response) => ME(response.url()));
    await page.goto(view.url);
    await me;
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    expectOnlyOwnOrigin(urls, baseURL);
  });
}

test('signed in, after the return from sign-in: every request on legal pages stays on the application origin', async ({
  page,
  context,
  baseURL,
}) => {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  // The navigation to the identity service is user-initiated and lies before the recording.
  await signIn(page, baseURL, 'dev-alice');
  const urls = recordRequests(context);
  for (const view of legalViews.filter((candidate) => candidate.language === 'en')) {
    const me = page.waitForResponse((response) => ME(response.url()));
    await page.goto(view.url);
    await me;
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  }
  expectOnlyOwnOrigin(urls, baseURL);
});
