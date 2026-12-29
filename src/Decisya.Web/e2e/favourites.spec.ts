import type { Locator, Page } from '@playwright/test';
import {
  ADD_SUBCATEGORY_ACTION,
  ENTRY_GONE,
  WRITE_FAILED as PAGE_WRITE_FAILED,
  WRITE_FORBIDDEN as PAGE_WRITE_FORBIDDEN,
} from '../src/categories/messages';
import { SESSION_ENDED, TOO_MANY_REQUESTS } from '../src/shared/messages';
import {
  CANCEL_ACTION,
  CATEGORIES_UNAVAILABLE,
  FAVOURITE_GONE,
  SUBMIT_ADD,
  SUBMIT_SAVE,
  WRITE_FAILED as FORM_WRITE_FAILED,
  WRITE_FORBIDDEN as FORM_WRITE_FORBIDDEN,
} from '../src/transactions/messages';
import {
  ID_BILLS,
  ID_GAS,
  ID_TRAVEL_CATEGORY,
  ID_WATER,
  categoryProblem,
  categoryStatus,
  control,
  favouritesList,
  listHeadingOfCategories,
  marked,
  openCategories,
  seed,
  sub,
  type CategorySeed,
  type CategoryStub,
} from './category-stubs';
import { expect, test } from './fixtures';
import {
  LABEL_ADJUSTMENT,
  adjustment,
  coffee,
  coffeeInBills,
  editAdjustmentDialog,
  editButton,
  editDialog,
  openTransactions,
  problem,
  rentWithWater,
  stubTransactionsPage,
} from './transaction-stubs';

// #463: the star toggles on the categories page and in the two transaction forms, against stubbed
// answers, in both browsers. Never resolve an <option> with a locator here (Playwright's Firefox
// crashes the page on it); read options through the select element.

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

/** The option texts as a person reads them: without the bidi isolate characters. */
async function optionTexts(select: Locator): Promise<string[]> {
  return select.evaluate((element) =>
    Array.from((element as HTMLSelectElement).options, (option) => option.text.replace(/[\u2068\u2069]/g, '')),
  );
}

function addForm(page: Page): Locator {
  return page.locator('form.account-form').filter({ has: page.getByRole('button', { name: SUBMIT_ADD, exact: true }) });
}

function toggleIn(scope: Page | Locator, name: string): Locator {
  return scope.getByRole('button', { name, exact: true });
}

function slow(stub: CategoryStub): void {
  stub.writeOutcome = async () => {
    await new Promise((resolve) => setTimeout(resolve, 700));
    return null;
  };
}

interface FavouriteOperation {
  readonly name: string;
  readonly toggle: string;
  readonly subcategory: boolean;
  /** The mark before the activation; the activation asks for the other one. */
  readonly held: boolean;
  readonly method: 'PUT' | 'DELETE';
  readonly path: string;
}

const CATEGORY_PATH = `/api/ledger/categories/${ID_BILLS}/favourite`;
const SUBCATEGORY_PATH = `/api/ledger/subcategories/${ID_GAS}/favourite`;

const OPERATIONS: readonly FavouriteOperation[] = [
  { name: 'mark a category', toggle: 'Favourite Bills', subcategory: false, held: false, method: 'PUT', path: CATEGORY_PATH },
  { name: 'unmark a category', toggle: 'Favourite Bills', subcategory: false, held: true, method: 'DELETE', path: CATEGORY_PATH },
  {
    name: 'mark a sub-category',
    toggle: 'Favourite gas, in Bills',
    subcategory: true,
    held: false,
    method: 'PUT',
    path: SUBCATEGORY_PATH,
  },
  {
    name: 'unmark a sub-category',
    toggle: 'Favourite gas, in Bills',
    subcategory: true,
    held: true,
    method: 'DELETE',
    path: SUBCATEGORY_PATH,
  },
];

/** "Bills" with "gas", each marked or not as the operation needs. */
function listFor(operation: FavouriteOperation): CategorySeed[] {
  const gas = sub(ID_GAS, 'gas');
  const bills = seed(ID_BILLS, 'Bills', [operation.subcategory && operation.held ? marked(gas) : gas]);
  return [!operation.subcategory && operation.held ? marked(bills) : bills];
}

/** 204 changes nothing here: the toggle must show the list's answer, never the requested state. */
const OUTCOMES = [204, 404, 500, 429, 401, 403] as const;
type OutcomeStatus = (typeof OUTCOMES)[number];

function answer(stub: CategoryStub, status: OutcomeStatus): void {
  stub.writeOutcome = () => (status === 204 ? { status: 204, body: null } : categoryProblem(status));
}

const PAGE_MESSAGES: Readonly<Record<OutcomeStatus, string | null>> = {
  204: null,
  404: ENTRY_GONE,
  500: PAGE_WRITE_FAILED,
  429: TOO_MANY_REQUESTS,
  401: SESSION_ENDED,
  403: PAGE_WRITE_FORBIDDEN,
};
const FORM_MESSAGES: Readonly<Record<OutcomeStatus, string | null>> = {
  204: null,
  404: FAVOURITE_GONE,
  500: FORM_WRITE_FAILED,
  429: TOO_MANY_REQUESTS,
  401: SESSION_ENDED,
  403: FORM_WRITE_FORBIDDEN,
};

test.describe('the categories page', () => {
  for (const role of ['owner', 'member'] as const) {
    test(`${role}: mark and unmark send one bodiless request each, read the list once and keep the order`, async ({
      page,
      baseURL,
    }) => {
      const stub = await openCategories(page, requireBase(baseURL), { role });
      const category = control(page, 'Favourite Travel');
      const subcategory = control(page, 'Favourite Water, in Bills');
      await expect(category).toHaveAttribute('aria-pressed', 'false');

      await category.click();
      await expect(category).toHaveAttribute('aria-pressed', 'true');
      await expect(category).toBeFocused();
      await expect(categoryStatus(page)).toHaveText('');
      await expect(page.locator('li.category h3')).toHaveText(['Bills', 'Travel']);
      expect(stub.listCount).toBe(2);

      await subcategory.click();
      await expect(subcategory).toHaveAttribute('aria-pressed', 'true');
      await expect(control(page, 'Favourite Bills')).toHaveAttribute('aria-pressed', 'false');
      expect(stub.listCount).toBe(3);

      await page.reload();
      await expect(category).toHaveAttribute('aria-pressed', 'true');
      await expect(subcategory).toHaveAttribute('aria-pressed', 'true');

      await category.click();
      await expect(category).toHaveAttribute('aria-pressed', 'false');
      await subcategory.click();
      await expect(subcategory).toHaveAttribute('aria-pressed', 'false');

      const categoryPath = `/api/ledger/categories/${ID_TRAVEL_CATEGORY}/favourite`;
      const subcategoryPath = `/api/ledger/subcategories/${ID_WATER}/favourite`;
      expect(stub.writes).toEqual(
        (
          [
            ['PUT', categoryPath],
            ['PUT', subcategoryPath],
            ['DELETE', categoryPath],
            ['DELETE', subcategoryPath],
          ] as const
        ).map(([method, path]) => ({ method, path, body: null, xsrf: true, confirm: null })),
      );
    });
  }

  for (const operation of OPERATIONS) {
    for (const status of OUTCOMES) {
      test(`${operation.name} answered ${String(status)}: the toggle shows the list, one read, nothing resent`, async ({
        page,
        baseURL,
        monitor,
      }) => {
        monitor.allowConsoleErrors = status !== 204; // the browser logs the stubbed answer
        const stub = await openCategories(page, requireBase(baseURL), { categories: listFor(operation) });
        answer(stub, status);
        const toggle = control(page, operation.toggle);
        await toggle.click();

        await expect.poll(() => stub.listCount).toBe(2);
        await expect(toggle).not.toHaveAttribute('aria-disabled', 'true');
        await expect(toggle).toHaveAttribute('aria-pressed', String(operation.held));
        const message = PAGE_MESSAGES[status];
        if (message === null) {
          await expect(page.getByRole('alert')).toHaveCount(0);
        } else {
          await expect(page.getByRole('alert')).toContainText(message);
        }
        await expect(status === 404 ? listHeadingOfCategories(page) : toggle).toBeFocused();
        await page.waitForTimeout(300);
        expect(stub.listCount).toBe(2);
        expect(stub.writes.map((write) => `${write.method} ${write.path}`)).toEqual([
          `${operation.method} ${operation.path}`,
        ]);
      });
    }
  }

  test('a second activation while sending sends nothing', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL));
    slow(stub);
    const toggle = control(page, 'Favourite Travel');
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-disabled', 'true');
    // Playwright treats aria-disabled as not clickable; the person's click still happens.
    await toggle.click({ force: true });
    await toggle.press('Enter');
    await toggle.press('Space');
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    expect(stub.writes).toHaveLength(1);
    expect(stub.listCount).toBe(2);
  });

  test('keyboard, shape and target size', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), { categories: favouritesList() });
    const bills = control(page, 'Favourite Bills');
    const travel = control(page, 'Favourite Travel');
    await bills.focus();
    await page.keyboard.press('Tab');
    await expect(control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`)).toBeFocused();

    await travel.focus();
    await page.keyboard.press('Space');
    await expect(travel).toHaveAttribute('aria-pressed', 'true');
    await page.keyboard.press('Enter');
    await expect(travel).toHaveAttribute('aria-pressed', 'false');
    expect(stub.writes.map((write) => write.method)).toEqual(['PUT', 'DELETE']);

    // Filled when pressed, outlined when not: not colour alone.
    const fill = (toggle: Locator): Promise<string> =>
      toggle.locator('svg').evaluate((star) => getComputedStyle(star).fill);
    expect(await fill(travel)).toBe('none');
    expect(await fill(bills)).not.toBe('none');
    await expect(travel.locator('svg')).toHaveAttribute('aria-hidden', 'true');
    const box = await travel.boundingBox();
    expect(box?.width ?? 0).toBeGreaterThanOrEqual(24);
    expect(box?.height ?? 0).toBeGreaterThanOrEqual(24);
    await page.setViewportSize({ width: 320, height: 800 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  });
});

/** G1's example, in the server's order, with "Travel", "Food" and "Water" marked. */
function exampleList(): CategorySeed[] {
  const id = (level: string, index: number): string => `b${level}000000-0000-4000-8000-00000000001${String(index)}`;
  return [
    seed(ID_BILLS, 'Bills', [sub(id('2', 1), 'Gas'), sub(id('2', 2), 'Internet'), marked(sub(ID_WATER, 'Water'))]),
    marked(seed(id('1', 1), 'Food')),
    seed(id('1', 2), 'Home'),
    marked(seed(ID_TRAVEL_CATEGORY, 'Travel')),
  ];
}

test.describe('the transaction forms', () => {
  test('favourites come first with "(favourite)", and the preselected values stay', async ({ page, baseURL }) => {
    await stubTransactionsPage(page, [coffee()], { categories: exampleList() });
    await openTransactions(page, requireBase(baseURL));
    const category = addForm(page).getByLabel('Category', { exact: true });
    const subcategory = addForm(page).getByLabel('Sub-category', { exact: true });
    await expect
      .poll(() => optionTexts(category))
      .toEqual(['Uncategorised', 'Food (favourite)', 'Travel (favourite)', 'Bills', 'Home']);
    await expect(category).toHaveValue('');
    await category.selectOption(ID_BILLS);
    await expect.poll(() => optionTexts(subcategory)).toEqual(['None', 'Water (favourite)', 'Gas', 'Internet']);
    await expect(subcategory).toHaveValue('');
  });

  test('the edit form keeps the stored choice', async ({ page, baseURL }) => {
    await stubTransactionsPage(page, [coffeeInBills()], {
      categories: [seed(ID_BILLS, 'Home'), marked(seed(ID_TRAVEL_CATEGORY, 'Travel'))],
    });
    await openTransactions(page, requireBase(baseURL));
    await page.getByRole('button', { name: /^Edit Coffee House, / }).click();
    const category = editDialog(page).getByLabel('Category', { exact: true });
    await expect.poll(() => optionTexts(category)).toEqual(['Uncategorised', 'Travel (favourite)', 'Home']);
    await expect(category).toHaveValue(ID_BILLS);
  });

  test('the toggle follows the choice, and changing the choice sends nothing', async ({ page, baseURL }) => {
    const { categories } = await stubTransactionsPage(page, [coffee()], { categories: favouritesList() });
    await openTransactions(page, requireBase(baseURL));
    const form = addForm(page);
    await expect(form.locator('[aria-pressed]')).toHaveCount(0);
    await form.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
    await expect(form.locator('[aria-pressed]')).toHaveCount(1);
    await expect(toggleIn(form, 'Favourite Bills')).toHaveAttribute('aria-pressed', 'true');
    await form.getByLabel('Sub-category', { exact: true }).selectOption(ID_GAS);
    await expect(toggleIn(form, 'Favourite gas, in Bills')).toHaveAttribute('aria-pressed', 'false');
    await form.getByLabel('Category', { exact: true }).selectOption('');
    await expect(form.locator('[aria-pressed]')).toHaveCount(0);
    expect(categories.writes).toHaveLength(0);
    expect(categories.listCount).toBe(1);
  });

  for (const formName of ['add', 'edit'] as const) {
    test(`mark and unmark from the ${formName} form: the values, the typed text and focus stay`, async ({
      page,
      baseURL,
    }) => {
      const stubs = await stubTransactionsPage(page, [rentWithWater()], {
        categories: [seed(ID_BILLS, 'Bills', [sub(ID_GAS, 'gas'), sub(ID_WATER, 'Water')]), seed(ID_TRAVEL_CATEGORY, 'Alpha')],
      });
      await openTransactions(page, requireBase(baseURL));
      let form = addForm(page);
      if (formName === 'edit') {
        await page.getByRole('button', { name: /^Edit Landlord, / }).click();
        form = editDialog(page);
      }
      const category = form.getByLabel('Category', { exact: true });
      const subcategory = form.getByLabel('Sub-category', { exact: true });
      await category.selectOption(ID_BILLS);
      await subcategory.selectOption(ID_WATER);
      await form.getByLabel('Payee', { exact: true }).fill('Typed payee');
      await form.getByLabel('Note (optional)', { exact: true }).fill('Typed note');

      for (const [name, select, first, plain] of [
        ['Favourite Bills', category, ['Uncategorised', 'Bills (favourite)', 'Alpha'], ['Uncategorised', 'Bills', 'Alpha']],
        ['Favourite Water, in Bills', subcategory, ['None', 'Water (favourite)', 'gas'], ['None', 'gas', 'Water']],
      ] as const) {
        const toggle = toggleIn(form, name);
        await toggle.click();
        await expect(toggle).toHaveAttribute('aria-pressed', 'true');
        await expect(toggle).toBeFocused();
        await expect.poll(() => optionTexts(select)).toEqual([...first]);
        await expect(category).toHaveValue(ID_BILLS);
        await expect(subcategory).toHaveValue(ID_WATER);
        await toggle.click();
        await expect(toggle).toHaveAttribute('aria-pressed', 'false');
        await expect.poll(() => optionTexts(select)).toEqual([...plain]);
      }

      await expect(form.getByLabel('Payee', { exact: true })).toHaveValue('Typed payee');
      await expect(form.getByLabel('Note (optional)', { exact: true })).toHaveValue('Typed note');
      expect(stubs.categories.writes.map((write) => write.method)).toEqual(['PUT', 'DELETE', 'PUT', 'DELETE']);
      expect(stubs.categories.writes.every((write) => write.xsrf && write.confirm === null && write.body === null)).toBe(true);
      expect(stubs.categories.listCount).toBe(5);
      expect(stubs.transactions.posts).toHaveLength(0);
      expect(stubs.transactions.puts).toHaveLength(0);
    });
  }

  for (const operation of OPERATIONS) {
    for (const status of OUTCOMES) {
      test(`${operation.name} in the add form answered ${String(status)}: the toggle shows the list`, async ({
        page,
        baseURL,
        monitor,
      }) => {
        monitor.allowConsoleErrors = status !== 204; // the browser logs the stubbed answer
        const stubs = await stubTransactionsPage(page, [coffee()], { categories: listFor(operation) });
        await openTransactions(page, requireBase(baseURL));
        const form = addForm(page);
        await form.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
        if (operation.subcategory) {
          await form.getByLabel('Sub-category', { exact: true }).selectOption(ID_GAS);
        }
        await form.getByLabel('Payee', { exact: true }).fill('Typed payee');
        answer(stubs.categories, status);
        const toggle = toggleIn(form, operation.toggle);
        await toggle.click();

        // Rule 6: one read after saved, not found and failed; none after the other three.
        const reads = status === 204 || status === 404 || status === 500 ? 2 : 1;
        const message = FORM_MESSAGES[status];
        if (message === null) {
          await expect.poll(() => stubs.categories.listCount).toBe(reads);
          await expect(page.getByRole('alert')).toHaveCount(0);
        } else if (status === 404) {
          await expect(form.locator('.field-error')).toHaveText(message);
        } else {
          await expect(form.getByRole('alert')).toContainText(message);
        }
        await expect(toggle).not.toHaveAttribute('aria-disabled', 'true');
        await expect(toggle).toHaveAttribute('aria-pressed', String(operation.held));
        await expect(status === 404 ? form.getByLabel('Category', { exact: true }) : toggle).toBeFocused();
        await expect(form.getByLabel('Payee', { exact: true })).toHaveValue('Typed payee');
        await page.waitForTimeout(300);
        expect(stubs.categories.listCount).toBe(reads);
        expect(stubs.categories.writes.map((write) => `${write.method} ${write.path}`)).toEqual([
          `${operation.method} ${operation.path}`,
        ]);
        expect(stubs.transactions.posts).toHaveLength(0);
      });
    }
  }

  test('Space and Enter on a toggle do not submit, and a second activation sends nothing', async ({ page, baseURL }) => {
    const stubs = await stubTransactionsPage(page, [coffee()], { categories: favouritesList() });
    await openTransactions(page, requireBase(baseURL));
    const form = addForm(page);
    await form.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
    const toggle = toggleIn(form, 'Favourite Bills');
    await form.getByLabel('Category', { exact: true }).focus();
    await page.keyboard.press('Tab');
    await expect(toggle).toBeFocused();
    await page.keyboard.press('Space');
    await expect(toggle).toHaveAttribute('aria-pressed', 'false');
    await page.keyboard.press('Enter');
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    await expect(toggle).not.toHaveAttribute('aria-disabled', 'true');

    slow(stubs.categories);
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-disabled', 'true');
    await toggle.click({ force: true });
    await toggle.press('Enter');
    await expect(toggle).toHaveAttribute('aria-pressed', 'false');
    expect(stubs.categories.writes).toHaveLength(3);
    expect(stubs.transactions.posts).toHaveLength(0);
  });

  test('cancelling keeps the mark, and a mark does not make the edit stale', async ({ page, baseURL }) => {
    const stubs = await stubTransactionsPage(page, [rentWithWater()], {
      categories: [seed(ID_BILLS, 'Bills', [sub(ID_WATER, 'Water')])],
    });
    await openTransactions(page, requireBase(baseURL));
    const open = page.getByRole('button', { name: /^Edit Landlord, / });
    await open.click();
    const dialog = editDialog(page);
    const toggle = toggleIn(dialog, 'Favourite Bills');
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    await dialog.getByRole('button', { name: CANCEL_ACTION, exact: true }).click();
    expect(stubs.transactions.puts).toHaveLength(0);

    await open.click();
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    await toggleIn(dialog, 'Favourite Water, in Bills').click();
    await expect(toggleIn(dialog, 'Favourite Water, in Bills')).toHaveAttribute('aria-pressed', 'true');
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('801.00');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.transactions.puts).toHaveLength(1);
  });

  test('an entry deleted elsewhere: the message, focus on "Category", the typed values stay', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 404
    const stubs = await stubTransactionsPage(page, [coffee()], { categories: favouritesList() });
    await openTransactions(page, requireBase(baseURL));
    const form = addForm(page);
    await form.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
    await form.getByLabel('Payee', { exact: true }).fill('Typed payee');
    stubs.categories.writeOutcome = () => {
      stubs.categories.categories = stubs.categories.categories.filter((category) => category.id !== ID_BILLS);
      return categoryProblem(404);
    };
    await toggleIn(form, 'Favourite Bills').click();
    await expect(form.locator('.field-error')).toHaveText(FAVOURITE_GONE);
    await expect(form.getByLabel('Category', { exact: true })).toBeFocused();
    await expect(form.getByLabel('Category', { exact: true })).toHaveValue('');
    await expect(form.locator('[aria-pressed]')).toHaveCount(0);
    await expect(form.getByLabel('Payee', { exact: true })).toHaveValue('Typed payee');
    expect(stubs.transactions.posts).toHaveLength(0);
  });

  test('a re-read that fails takes the controls away and focuses the text that replaces them', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const stubs = await stubTransactionsPage(page, [coffee()], { categories: favouritesList() });
    await openTransactions(page, requireBase(baseURL));
    const form = addForm(page);
    await form.getByLabel('Category', { exact: true }).selectOption(ID_BILLS);
    stubs.categories.listOutcome = problem(500);
    await toggleIn(form, 'Favourite Bills').click();
    await expect(form.getByText(CATEGORIES_UNAVAILABLE)).toBeFocused();
    await expect(form.locator('[aria-pressed]')).toHaveCount(0);
  });

  test('no toggle without a list, and none on a balance adjustment', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const stubs = await stubTransactionsPage(page, [adjustment(), coffeeInBills()], { categories: favouritesList() });
    await openTransactions(page, requireBase(baseURL));
    await editButton(page, LABEL_ADJUSTMENT).click();
    const dialog = editAdjustmentDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog.locator('[aria-pressed]')).toHaveCount(0);

    stubs.categories.listOutcome = problem(500);
    await page.reload();
    await expect(addForm(page).getByText(CATEGORIES_UNAVAILABLE)).toBeVisible();
    await expect(page.locator('[aria-pressed]')).toHaveCount(0);
  });
});
