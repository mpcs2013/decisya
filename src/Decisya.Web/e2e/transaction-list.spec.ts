import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import {
  ACCOUNTS_LINK,
  ACCOUNT_NOT_AVAILABLE,
  CLEAR_FILTERS,
  FIELD_DATE_ORDER,
  FIELD_PAYEE_FILTER_TOO_LONG,
  FILTER_GONE,
  LABEL_FROM,
  LABEL_TO,
  MORE_FAILED,
  NO_MATCH,
  NO_TRANSACTIONS,
} from '../src/transaction-list/messages';
import {
  CATEGORIES_UNAVAILABLE,
  CATEGORY_NOT_AVAILABLE,
  END_OF_LIST,
  LOAD_FAILED,
  LOAD_FORBIDDEN,
  SHOW_MORE,
} from '../src/transactions/messages';
import { TOO_MANY_REQUESTS } from '../src/shared/messages';
import { ID_BILLS, ID_GAS, categoryProblem } from './category-stubs';
import { expect, test } from './fixtures';
import { ID_EVERYDAY, stubCapabilities, type Outcome } from './ledger-stubs';
import { signIn } from './support';
import {
  SEARCH_PATH,
  applyButton,
  numberedLines,
  openList,
  payeeFilter,
  searchItem,
} from './transaction-list-stubs';

// #477, layer 1: the space's transaction list against stubbed answers, in both browsers. What the
// server filters and orders is the journey's and the integration tests' to prove.

const wcagTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

function failure(status: number, extra: Record<string, unknown> = {}): Outcome {
  return { status, body: { status, title: 'x', traceId: 'x', ...extra } };
}

function rows(page: Page): ReturnType<Page['locator']> {
  return page.locator('.search-table tbody tr');
}

function announcer(page: Page): ReturnType<Page['locator']> {
  return page.locator('.list-announcer');
}

test('the table has its name, its headers and each line’s amount with direction and currency', async ({
  page,
  baseURL,
}) => {
  await openList(page, requireBase(baseURL));
  const table = page.getByRole('table', { name: 'Transaction list', exact: true });
  await expect(table.getByRole('columnheader')).toHaveText(['Date', 'Account', 'Payee', 'Category', 'Amount']);
  await expect(rows(page)).toHaveCount(3);
  await expect(rows(page).nth(0)).toContainText('2026-12-12');
  await expect(rows(page).nth(0)).toContainText('Uncategorised');
  await expect(rows(page).nth(0).locator('.amount-text')).toHaveText('Income +5,000 JPY');
  await expect(rows(page).nth(1).locator('.amount-text')).toHaveText('Spending -45.50 EUR');
  await expect(rows(page).nth(1).locator('.transaction-category span')).toHaveText(['Bills', 'gas']);
  await expect(rows(page).nth(2)).toContainText('Balance adjustment');
  await expect(rows(page).nth(2).locator('.transaction-category')).toHaveCount(0);
  await expect(page.locator('.result-count')).toHaveText('3 transactions');
  // Read only: no control changes a line.
  await expect(page.getByRole('button', { name: /^(Add|Edit|Delete|Set balance)/ })).toHaveCount(0);
});

test('every search is a POST to the bare path with the set members only, and nothing is kept', async ({
  page,
  baseURL,
}) => {
  const stubs = await openList(page, requireBase(baseURL), { lines: numberedLines(30) });
  await page.getByLabel('Lines per page', { exact: true }).selectOption('10');
  await expect(rows(page)).toHaveCount(10);
  await page.getByLabel('Account', { exact: true }).selectOption(ID_EVERYDAY);
  await payeeFilter(page).fill('  canary-payee ');
  await page.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
  await page.getByLabel('Sub-category', { exact: true }).selectOption(ID_GAS);
  await page.getByLabel(LABEL_FROM, { exact: true }).fill('2026-12-01');
  await page.getByLabel(LABEL_TO, { exact: true }).fill('2026-12-31');
  await applyButton(page).click();
  await expect.poll(() => stubs.search.requests.length).toBe(3);
  await page.getByRole('button', { name: SHOW_MORE, exact: true }).click();
  await expect(rows(page)).toHaveCount(20);

  const filters = {
    accountId: ID_EVERYDAY,
    payee: 'canary-payee',
    categoryId: ID_BILLS,
    subcategoryId: ID_GAS,
    from: '2026-12-01',
    to: '2026-12-31',
    pageSize: 10,
  };
  expect(stubs.search.requests.map((request) => request.body)).toEqual([
    {},
    { pageSize: 10 },
    filters,
    { ...filters, cursor: 'c10' },
  ]);
  for (const request of stubs.search.requests) {
    expect(request.method).toBe('POST');
    expect(request.target).toBe(SEARCH_PATH);
    expect(request.xsrf, 'the search carries X-XSRF-TOKEN').toBe(true);
  }

  expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe('/transactions');
  await expect(page).toHaveTitle('Transactions – Decisya');
  const kept = await page.evaluate(() =>
    [
      JSON.stringify(window.history.state),
      JSON.stringify(Object.entries(window.localStorage)),
      JSON.stringify(Object.entries(window.sessionStorage)),
      document.cookie,
      document.title,
      window.location.href,
    ].join('\n'),
  );
  for (const value of ['canary-payee', ID_EVERYDAY, ID_BILLS, ID_GAS, '2026-12-01', '2026-12-31']) {
    expect(kept).not.toContain(value);
  }

  // A reload shows the unfiltered list.
  await page.reload();
  await expect(payeeFilter(page)).toHaveValue('');
  await expect.poll(() => stubs.search.requests.length).toBe(5);
  expect(stubs.search.requests.at(-1)?.body).toEqual({});
});

test('show more reaches every line, keeps the applied filters and focuses the first new one', async ({
  page,
  baseURL,
}) => {
  const stubs = await openList(page, requireBase(baseURL), { lines: numberedLines(75) });
  await payeeFilter(page).fill('Payee');
  await applyButton(page).click();
  await expect(announcer(page)).toHaveText('75 transactions');
  await expect(rows(page)).toHaveCount(50);
  // A control changed but not applied changes nothing.
  await payeeFilter(page).fill('other');
  await page.getByRole('button', { name: SHOW_MORE, exact: true }).click();
  await expect(rows(page)).toHaveCount(75);
  expect(stubs.search.requests.at(-1)?.body).toEqual({ payee: 'Payee', cursor: 'c50' });
  await expect(rows(page).nth(50).locator('td').first()).toBeFocused();
  await expect(announcer(page)).toHaveText(`25 more lines shown. ${END_OF_LIST}`);
  await expect(page.locator('.result-count')).toHaveText('75 transactions');
  await expect(page.getByRole('button', { name: SHOW_MORE, exact: true })).toHaveCount(0);
  await expect(page.getByText(END_OF_LIST, { exact: true })).toBeVisible();
});

test('show more is reached by Tab and works with Enter and with Space', async ({ page, baseURL }) => {
  const stubs = await openList(page, requireBase(baseURL), { lines: numberedLines(30) });
  const pageSize = page.getByLabel('Lines per page', { exact: true });
  await pageSize.selectOption('10');
  await expect(rows(page)).toHaveCount(10);
  const more = page.getByRole('button', { name: SHOW_MORE, exact: true });

  // Between the select and the button there is one Tab stop per account link of the shown lines.
  const links = await rows(page).getByRole('link').count();
  expect(links).toBe(10);
  await pageSize.focus();
  for (let press = 0; press <= links; press += 1) {
    await page.keyboard.press('Tab');
  }
  await expect(more, `"${SHOW_MORE}" was not reached by ${String(links + 1)} Tab presses`).toBeFocused();

  await page.keyboard.press('Enter');
  await expect(rows(page)).toHaveCount(20);
  expect(stubs.search.requests.at(-1)?.body).toEqual({ pageSize: 10, cursor: 'c10' });
  await expect(rows(page).nth(10).locator('td').first()).toBeFocused();

  await more.focus();
  await expect(more).toBeFocused();
  await page.keyboard.press('Space');
  await expect(rows(page)).toHaveCount(30);
  expect(stubs.search.requests.at(-1)?.body).toEqual({ pageSize: 10, cursor: 'c20' });
  await expect(rows(page).nth(20).locator('td').first()).toBeFocused();
});

test('applying filters or changing the page size starts again from the first page', async ({ page, baseURL }) => {
  const stubs = await openList(page, requireBase(baseURL), { lines: numberedLines(60) });
  const more = page.getByRole('button', { name: SHOW_MORE, exact: true });
  await more.click();
  await expect(rows(page)).toHaveCount(60);

  await payeeFilter(page).fill('Payee');
  await applyButton(page).click();
  await expect(rows(page)).toHaveCount(50);
  expect(stubs.search.requests.at(-1)?.body).toEqual({ payee: 'Payee' });

  await more.click();
  await expect(rows(page)).toHaveCount(60);
  await page.getByLabel('Lines per page', { exact: true }).selectOption('10');
  await expect(rows(page)).toHaveCount(10);
  expect(stubs.search.requests.at(-1)?.body).toEqual({ payee: 'Payee', pageSize: 10 });
});

test('a failed show more keeps the lines and can be tried again', async ({ page, baseURL, monitor }) => {
  monitor.allowConsoleErrors = true;
  const stubs = await openList(page, requireBase(baseURL), { lines: numberedLines(60) });
  stubs.search.outcome = () => failure(500);
  const more = page.getByRole('button', { name: SHOW_MORE, exact: true });
  await more.click();
  await expect(page.getByRole('alert')).toHaveText(MORE_FAILED);
  await expect(rows(page)).toHaveCount(50);
  await expect(page.locator('.result-count')).toHaveText('60 transactions');
  stubs.search.outcome = null;
  await more.click();
  await expect(rows(page)).toHaveCount(60);
  await expect(page.getByRole('alert')).toHaveCount(0);
});

const FAILURES: readonly (readonly [string, Outcome | 'abort', string])[] = [
  ['403', failure(403), LOAD_FORBIDDEN],
  ['429', failure(429), TOO_MANY_REQUESTS],
  ['500', failure(500), LOAD_FAILED],
  ['no answer', 'abort', LOAD_FAILED],
];

for (const [name, outcome, text] of FAILURES) {
  test(`a read that answers ${name} shows a fixed message and no line or count`, async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true;
    const stubs = await openList(page, requireBase(baseURL));
    await expect(rows(page)).toHaveCount(3);
    stubs.search.outcome = () => outcome;
    await applyButton(page).click();
    await expect(page.getByRole('alert')).toHaveText(text);
    await expect(rows(page)).toHaveCount(0);
    await expect(page.locator('.result-count')).toHaveCount(0);
  });
}

test('a failed accounts read shows the failed page: no line, count or filter form', async ({
  page,
  baseURL,
  monitor,
}) => {
  monitor.allowConsoleErrors = true;
  await openList(page, requireBase(baseURL), {
    prepare: (prepared) => {
      prepared.accounts.listOutcome = failure(500);
    },
  });
  await expect(page.getByRole('alert')).toHaveText(LOAD_FAILED);
  await expect(rows(page)).toHaveCount(0);
  await expect(page.locator('.result-count')).toHaveCount(0);
  await expect(applyButton(page)).toHaveCount(0);
});

test('no transaction yet, and no match', async ({ page, baseURL }) => {
  const stubs = await openList(page, requireBase(baseURL), { lines: [] });
  const main = page.getByRole('main');
  await expect(main.locator('p').filter({ hasText: NO_TRANSACTIONS })).toBeVisible();
  await expect(main.getByRole('link', { name: ACCOUNTS_LINK, exact: true })).toHaveAttribute('href', '/accounts');
  await payeeFilter(page).fill('lidl');
  await applyButton(page).click();
  await expect(main.locator('p').filter({ hasText: NO_MATCH })).toBeVisible();
  await expect(announcer(page)).toHaveText(NO_MATCH);
  await expect(applyButton(page)).toBeFocused();
  stubs.search.lines = [searchItem()];
  await page.getByRole('button', { name: CLEAR_FILTERS, exact: true }).click();
  await expect(payeeFilter(page)).toHaveValue('');
  await expect(page.locator('.result-count')).toHaveText('1 transaction');
  expect(stubs.search.requests.at(-1)?.body).toEqual({});
});

test('a refused date range or payee sends nothing, keeps the results and focuses the field', async ({
  page,
  baseURL,
}) => {
  const stubs = await openList(page, requireBase(baseURL));
  const to = page.getByLabel(LABEL_TO, { exact: true });
  await page.getByLabel(LABEL_FROM, { exact: true }).fill('2026-12-31');
  await to.fill('2026-12-01');
  await applyButton(page).click();
  await expect(to).toBeFocused();
  await expect(to).toHaveAttribute('aria-invalid', 'true');
  await expect(to).toHaveAccessibleDescription(FIELD_DATE_ORDER);
  await to.fill('');
  await payeeFilter(page).fill('x'.repeat(81));
  await payeeFilter(page).press('Enter');
  await expect(payeeFilter(page)).toBeFocused();
  await expect(payeeFilter(page)).toHaveAccessibleDescription(FIELD_PAYEE_FILTER_TOO_LONG);
  expect(stubs.search.requests).toHaveLength(1);
  await expect(rows(page)).toHaveCount(3);
});

test('the server’s refusal of a range is shown on "To"', async ({ page, baseURL, monitor }) => {
  monitor.allowConsoleErrors = true;
  const stubs = await openList(page, requireBase(baseURL));
  stubs.search.outcome = () => failure(400, { code: 'ledger.date_range_invalid' });
  await applyButton(page).click();
  await expect(page.getByLabel(LABEL_TO, { exact: true })).toHaveAccessibleDescription(FIELD_DATE_ORDER);
  await expect(rows(page)).toHaveCount(3);
});

test('a chosen filter that is gone is said, read again and reset', async ({ page, baseURL, monitor }) => {
  monitor.allowConsoleErrors = true;
  const stubs = await openList(page, requireBase(baseURL));
  const category = page.getByLabel('Category', { exact: true });
  await category.selectOption(ID_BILLS);
  stubs.categories.categories = [];
  stubs.search.outcome = () => failure(404);
  await applyButton(page).click();
  await expect(page.getByRole('alert')).toHaveText(FILTER_GONE);
  await expect(category).toHaveValue('');
  await expect(rows(page)).toHaveCount(3);
});

test('without category names the lines say so and the other filters work', async ({ page, baseURL, monitor }) => {
  monitor.allowConsoleErrors = true;
  const stubs = await openList(page, requireBase(baseURL), {
    prepare: (prepared) => {
      prepared.categories.listOutcome = categoryProblem(500);
    },
  });
  await expect(page.getByText(CATEGORIES_UNAVAILABLE)).toBeVisible();
  await expect(page.getByLabel('Category', { exact: true })).toHaveCount(0);
  await expect(rows(page).nth(1)).toContainText(CATEGORY_NOT_AVAILABLE);
  await payeeFilter(page).fill('albert');
  await applyButton(page).click();
  await expect.poll(() => stubs.search.requests.at(-1)?.body).toEqual({ payee: 'albert' });
});

test('member text is shown as text, and a line of an unknown account has no link', async ({ page, baseURL }) => {
  const hostile = '<script>alert(1)</script> & Co';
  await openList(page, requireBase(baseURL), {
    lines: [searchItem({ payee: hostile, accountId: 'd0000000-0000-4000-8000-000000000001' })],
  });
  await expect(rows(page).first()).toContainText(hostile);
  await expect(rows(page).first()).toContainText(ACCOUNT_NOT_AVAILABLE);
  await expect(rows(page).first().getByRole('link')).toHaveCount(0);
});

test('the account name leads to its page', async ({ page, baseURL }) => {
  await openList(page, requireBase(baseURL), { lines: [searchItem()] });
  const link = rows(page).first().getByRole('link', { name: 'Everyday', exact: true });
  await expect(link).toHaveAttribute('href', `/accounts/${ID_EVERYDAY}/transactions`);
});

test('without the entitlement the denial page shows and no ledger request is sent', async ({ page, baseURL }) => {
  const sent: string[] = [];
  page.on('request', (request) => {
    const { pathname } = new URL(request.url());
    if (pathname.startsWith('/api/ledger/')) {
      sent.push(pathname);
    }
  });
  await stubCapabilities(page, false);
  await signIn(page, requireBase(baseURL), 'dev-alice');
  await page.goto('/transactions');
  await expect(page.getByRole('heading', { level: 1, name: 'Not available on your plan' })).toBeVisible();
  expect(sent).toEqual([]);
});

test('the filters and the list are reached by Tab in the order of the page', async ({ page, baseURL }) => {
  await openList(page, requireBase(baseURL), { lines: numberedLines(60) });
  await page.getByLabel('Account', { exact: true }).focus();
  const visited: string[] = [];
  // A date control takes several Tab presses, one per segment: a repeat is the same stop.
  for (let press = 0; press < 30 && visited.at(-1) !== 'Everyday'; press += 1) {
    const stop = await page.evaluate(() => {
      const active = document.activeElement;
      if (active instanceof HTMLInputElement || active instanceof HTMLSelectElement) {
        return active.labels?.[0]?.textContent?.trim() ?? '(no label)';
      }
      return active?.textContent?.trim() ?? '(none)';
    });
    if (stop !== visited.at(-1)) {
      visited.push(stop);
    }
    await page.keyboard.press('Tab');
  }
  expect(visited).toEqual([
    'Account',
    'Payee contains',
    'Category',
    'Sub-category',
    'From',
    'To',
    'Apply filters',
    'Clear filters',
    'Lines per page',
    'Everyday',
  ]);
});

test('at 320 px: no sideways scroll, a header for each value, targets of 24 px and no axe violation', async ({
  page,
  baseURL,
}) => {
  await page.setViewportSize({ width: 320, height: 800 });
  await openList(page, requireBase(baseURL));
  await expect(page.getByRole('table', { name: 'Transaction list', exact: true })).toBeVisible();
  await expect(page.getByRole('columnheader')).toHaveCount(5);
  await expect(page.getByRole('cell')).toHaveCount(15);
  await expect(rows(page).first().locator('.cell-label')).toHaveText(['Date', 'Account', 'Payee', 'Category', 'Amount']);
  await expect(rows(page).first().locator('.cell-label').first()).toBeVisible();
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth > document.documentElement.clientWidth,
  );
  expect(overflow).toBe(false);
  for (const control of await page.getByRole('main').locator('a, button, input, select').all()) {
    const box = await control.boundingBox();
    expect(box?.width ?? 0).toBeGreaterThanOrEqual(24);
    expect(box?.height ?? 0).toBeGreaterThanOrEqual(24);
  }
  const { violations } = await new AxeBuilder({ page }).withTags(wcagTags).analyze();
  expect(violations.map((violation) => `${violation.id}: ${violation.help}`)).toEqual([]);
});
