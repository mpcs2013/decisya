import type { Page } from '@playwright/test';
import {
  ADD_SUBCATEGORY_ACTION,
  CANCEL_ACTION,
  CANCEL_DELETE,
  CONFIRM_DELETE,
  DELETE_ACTION,
  EMPTY_LIST,
  ENTRY_GONE,
  LOAD_FAILED,
  MOVE_ACTION,
  NAME_INVALID,
  NAME_IN_USE,
  NO_MOVE_TARGET,
  RENAME_ACTION,
  STARTER_ACCEPT,
  STARTER_ADDED,
  STARTER_DECLINE,
  STARTER_DECLINED,
  STARTER_INTRO,
  STARTER_LANGUAGE_LEGEND,
  STARTER_ONCE,
  STARTER_UNAVAILABLE,
  SUBMIT_ADD_SUBCATEGORY,
  SUBMIT_CREATE_CATEGORY,
  SUBMIT_MOVE,
  SUBMIT_RENAME,
  UNCHANGED,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  categoryLimitText,
  subcategoryLimitText,
} from '../src/categories/messages';
import { SESSION_ENDED, SIGN_IN_LABEL, TOO_MANY_REQUESTS } from '../src/shared/messages';
import {
  ID_BILLS,
  ID_GAS,
  ID_TRAVEL_CATEGORY,
  ID_TRAVEL_WATER,
  ID_WATER,
  STARTER_SET,
  billsList,
  categoryHeading,
  categoryProblem,
  categoryStatus,
  control,
  listHeadingOfCategories,
  openCategories,
  openStarterOffer,
  seed,
  starterOffer,
  stubCategories,
  sub,
  type CategorySeed,
  type CategoryStub,
} from './category-stubs';
import { expect, test } from './fixtures';
import { stubCapabilities } from './ledger-stubs';
import { signIn } from './support';

// #461: the categories page, against stubbed answers, in both browsers. The real stack is the
// journey's category leg (transactions-journey.spec.ts). Never resolve an <option> with a locator
// here: Playwright's Firefox crashes the page on it; read options through the select element.

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

function nameField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Category name', { exact: true });
}

function categoryItem(page: Page, name: string): ReturnType<Page['locator']> {
  return page.locator('li.category').filter({ has: categoryHeading(page, name) });
}

function subcategoryName(page: Page, name: string): ReturnType<Page['locator']> {
  return page.locator('.entry-name').filter({ hasText: name });
}

/** "Water" under "Bills" and another "Water" under "Travel": allowed, names are unique per parent. */
function twoWaters(): CategorySeed[] {
  return [
    seed(ID_BILLS, 'Bills', [sub(ID_WATER, 'Water', 2)], 2),
    seed(ID_TRAVEL_CATEGORY, 'Travel', [sub(ID_TRAVEL_WATER, 'Water', 1)], 1),
  ];
}

const OWNER_CONTROLS = /^(Rename|Move|Delete) /;

async function pageHide(page: Page): Promise<string> {
  // A synthetic event: a real Back depends on each browser's cache settings under automation.
  await page.evaluate(() => {
    window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
  });
  return page.evaluate(() => document.documentElement.outerHTML);
}

test.describe('the list', () => {
  test('shows both levels in the server order, with counts, limit use, title and focus', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL));
    await expect(page).toHaveTitle('Categories – Decisya');
    await expect(page.getByRole('heading', { level: 1, name: 'Categories', exact: true })).toBeFocused();
    await expect(page.locator('li.category h3')).toHaveText(['Bills', 'Travel']);
    await expect(page.locator('.entry-name')).toHaveText(['gas', 'Water']);
    await expect(page.locator('.limit-use')).toHaveText('2 of 5 categories used');
    await expect(categoryItem(page, 'Bills')).toContainText('2 of 5 sub-categories used');
    await expect(categoryItem(page, 'Bills')).toContainText('13 transactions use it.');
    await expect(categoryItem(page, 'Bills')).toContainText('12 transactions use it.');
    await expect(categoryItem(page, 'Bills')).toContainText('1 transaction uses it.');
    await expect(categoryItem(page, 'Travel')).toContainText('No transaction uses it.');
    expect(stub.listCount).toBe(1);
  });

  test('an empty space says so and offers the create control', async ({ page, baseURL }) => {
    await openCategories(page, requireBase(baseURL), { categories: [] });
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText('0 of 5 categories used');
    await expect(control(page, SUBMIT_CREATE_CATEGORY)).toBeVisible();
  });

  test('the limits come from the server: of 7', async ({ page, baseURL }) => {
    await openCategories(page, requireBase(baseURL), {
      prepare: (stub) => {
        stub.limit = 7;
        stub.subcategoryLimit = 7;
      },
    });
    await expect(page.locator('.limit-use')).toHaveText('2 of 7 categories used');
    await expect(categoryItem(page, 'Bills')).toContainText('2 of 7 sub-categories used');
  });

  test('a space above the limits lists everything', async ({ page, baseURL }) => {
    const many = Array.from({ length: 7 }, (_, index) =>
      seed(
        `b4000000-0000-4000-8000-${String(index).padStart(12, '0')}`,
        `Group ${String(index)}`,
        index === 0
          ? Array.from({ length: 8 }, (_unused, inner) =>
              sub(`b5000000-0000-4000-8000-${String(inner).padStart(12, '0')}`, `Part ${String(inner)}`),
            )
          : [],
      ),
    );
    await openCategories(page, requireBase(baseURL), { categories: many });
    await expect(page.locator('.limit-use')).toHaveText('7 of 5 categories used');
    await expect(page.locator('li.category h3')).toHaveCount(7);
    await expect(categoryItem(page, 'Group 0').first()).toContainText('8 of 5 sub-categories used');
  });

  test('a list that cannot be read shows one fixed message and no write control', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    await openCategories(page, requireBase(baseURL), {
      prepare: (stub) => {
        stub.listOutcome = categoryProblem(500, { detail: 'SECRET DETAIL' });
      },
    });
    await expect(page.getByRole('alert')).toHaveText(LOAD_FAILED);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
    await expect(control(page, SUBMIT_CREATE_CATEGORY)).toHaveCount(0);
    await expect(page.locator('li.category')).toHaveCount(0);
  });
});

test.describe('controls by role (S461-01)', () => {
  test('an owner has Rename and Delete on every entry and Move on every sub-category', async ({ page, baseURL }) => {
    await openCategories(page, requireBase(baseURL));
    for (const name of ['Bills', 'Travel', 'gas, in Bills', 'Water, in Bills']) {
      await expect(control(page, `${RENAME_ACTION} ${name}`)).toBeVisible();
      await expect(control(page, `${DELETE_ACTION} ${name}`)).toBeVisible();
    }
    await expect(control(page, `${MOVE_ACTION} gas, in Bills`)).toBeVisible();
    await expect(control(page, `${MOVE_ACTION} Water, in Bills`)).toBeVisible();
    await expect(page.getByRole('button', { name: /^Move / })).toHaveCount(2);
  });

  for (const role of ['member', 'error'] as const) {
    test(`${role === 'member' ? 'a member' : 'a failed role lookup'} gets the create controls only`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 500 of the role lookup
      await openCategories(page, requireBase(baseURL), { role });
      await expect(control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`)).toBeVisible();
      await expect(control(page, SUBMIT_CREATE_CATEGORY)).toBeVisible();
      await expect(page.getByRole('button', { name: OWNER_CONTROLS })).toHaveCount(0);
    });
  }

  test('a rename answered 403 shows the alert, reads the role once and sends nothing again', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 403
    await stubCapabilities(page);
    const stub = await stubCategories(page);
    stub.writeOutcome = () => categoryProblem(403);
    let roleReads = 0;
    await page.route('**/api/tenancy/me', async (route) => {
      roleReads += 1;
      // The page showed the owner controls; the second read says member.
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ membership: { role: roleReads === 1 ? 'Owner' : 'Member' } }),
      });
    });
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto('/categories');
    await control(page, `${RENAME_ACTION} Bills`).click();
    await page.getByLabel('New name for Bills', { exact: true }).fill('Invoices');
    await control(page, SUBMIT_RENAME).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
    await expect.poll(() => roleReads).toBe(2);
    await expect(page.getByRole('button', { name: OWNER_CONTROLS })).toHaveCount(0);
    await page.waitForTimeout(300);
    expect(roleReads).toBe(2);
    expect(stub.writes).toHaveLength(1);
    expect(stub.listCount).toBe(2);
  });
});

test.describe('the writes', () => {
  test('the seven writes: exact requests, antiforgery on each, the confirm header on the deletes only, one read after each (M461-02 d, M461-03 c, M461-05 d)', async ({
    page,
    baseURL,
  }) => {
    const stub = await openCategories(page, requireBase(baseURL));
    const typed = '  <b>Food</b> & drink  ';
    const trimmed = '<b>Food</b> & drink';

    await nameField(page).fill(typed);
    await control(page, SUBMIT_CREATE_CATEGORY).click();
    await expect(categoryStatus(page)).toHaveText(`Category added: ${trimmed}.`);
    await expect(categoryHeading(page, trimmed)).toBeFocused();
    await expect(nameField(page)).toHaveValue('');
    await expect(page.locator('main b')).toHaveCount(0);
    expect(stub.listCount).toBe(2);

    await control(page, `${ADD_SUBCATEGORY_ACTION} to Travel`).click();
    await expect(page.getByLabel('Sub-category name', { exact: true })).toBeFocused();
    await page.getByLabel('Sub-category name', { exact: true }).fill('Fuel');
    await control(page, SUBMIT_ADD_SUBCATEGORY).click();
    await expect(categoryStatus(page)).toHaveText('Sub-category added: Fuel.');
    await expect(subcategoryName(page, 'Fuel')).toBeFocused();
    expect(stub.listCount).toBe(3);

    await control(page, `${RENAME_ACTION} Bills`).click();
    await expect(page.getByLabel('New name for Bills', { exact: true })).toBeFocused();
    await page.getByLabel('New name for Bills', { exact: true }).fill('Invoices');
    await control(page, SUBMIT_RENAME).click();
    await expect(categoryStatus(page)).toHaveText('Renamed to Invoices.');
    await expect(categoryHeading(page, 'Invoices')).toBeFocused();
    expect(stub.listCount).toBe(4);

    await control(page, `${RENAME_ACTION} gas, in Invoices`).click();
    await page.getByLabel('New name for gas', { exact: true }).fill('Gas heating');
    await control(page, SUBMIT_RENAME).click();
    await expect(categoryStatus(page)).toHaveText('Renamed to Gas heating.');
    await expect(subcategoryName(page, 'Gas heating')).toBeFocused();
    expect(stub.listCount).toBe(5);

    await control(page, `${MOVE_ACTION} Water, in Invoices`).click();
    await expect(page.getByLabel('Move Water to', { exact: true })).toBeFocused();
    await page.getByLabel('Move Water to', { exact: true }).selectOption(ID_TRAVEL_CATEGORY);
    await control(page, SUBMIT_MOVE).click();
    await expect(categoryStatus(page)).toHaveText('Sub-category moved: Water to Travel.');
    await expect(subcategoryName(page, 'Water')).toBeFocused();
    await expect(categoryItem(page, 'Travel')).toContainText('Water');
    expect(stub.listCount).toBe(6);

    await control(page, `${DELETE_ACTION} Gas heating, in Invoices`).click();
    await control(page, CONFIRM_DELETE).click();
    await expect(categoryStatus(page)).toHaveText('Deleted: Gas heating.');
    await expect(listHeadingOfCategories(page)).toBeFocused();
    expect(stub.listCount).toBe(7);

    await control(page, `${DELETE_ACTION} Invoices`).click();
    await control(page, CONFIRM_DELETE).click();
    await expect(categoryStatus(page)).toHaveText('Deleted: Invoices.');
    await expect(listHeadingOfCategories(page)).toBeFocused();
    await expect(categoryHeading(page, 'Invoices')).toHaveCount(0);
    expect(stub.listCount).toBe(8);

    const createdId = stub.categories.find((category) => category.name === trimmed)?.id;
    expect(createdId).toBeDefined();
    expect(stub.writes).toEqual([
      { method: 'POST', path: '/api/ledger/categories', body: { name: typed }, xsrf: true, confirm: null },
      {
        method: 'POST',
        path: `/api/ledger/categories/${ID_TRAVEL_CATEGORY}/subcategories`,
        body: { name: 'Fuel' },
        xsrf: true,
        confirm: null,
      },
      { method: 'PUT', path: `/api/ledger/categories/${ID_BILLS}/name`, body: { name: 'Invoices' }, xsrf: true, confirm: null },
      {
        method: 'PUT',
        path: `/api/ledger/subcategories/${ID_GAS}/name`,
        body: { name: 'Gas heating' },
        xsrf: true,
        confirm: null,
      },
      {
        method: 'PUT',
        path: `/api/ledger/subcategories/${ID_WATER}/category`,
        body: { categoryId: ID_TRAVEL_CATEGORY },
        xsrf: true,
        confirm: null,
      },
      { method: 'DELETE', path: `/api/ledger/subcategories/${ID_GAS}`, body: null, xsrf: true, confirm: 'delete' },
      { method: 'DELETE', path: `/api/ledger/categories/${ID_BILLS}`, body: null, xsrf: true, confirm: 'delete' },
    ]);
  });

  test('a member creates both levels in an empty space, and the use reads 1 of 5', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), { categories: [], role: 'member' });

    await nameField(page).fill('Bills');
    await control(page, SUBMIT_CREATE_CATEGORY).click();
    await expect(categoryHeading(page, 'Bills')).toBeFocused();
    await control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`).click();
    await page.getByLabel('Sub-category name', { exact: true }).fill('Electricity');
    await control(page, SUBMIT_ADD_SUBCATEGORY).click();
    await expect(subcategoryName(page, 'Electricity')).toBeFocused();

    await expect(categoryHeading(page, 'Bills')).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText('1 of 5 categories used');
    await expect(categoryItem(page, 'Bills')).toContainText('1 of 5 sub-categories used');
    expect(stub.writes.map((write) => write.method)).toEqual(['POST', 'POST']);
  });

  test('deleting at the limit frees a place', async ({ page, baseURL }) => {
    const five = Array.from({ length: 5 }, (_, index) =>
      seed(`b4000000-0000-4000-8000-${String(index).padStart(12, '0')}`, `Group ${String(index)}`),
    );
    const stub = await openCategories(page, requireBase(baseURL), { categories: five });
    await expect(page.locator('.limit-use')).toHaveText('5 of 5 categories used');

    await control(page, `${DELETE_ACTION} Group 2`).click();
    await control(page, CONFIRM_DELETE).click();
    await expect(page.locator('.limit-use')).toHaveText('4 of 5 categories used');

    await nameField(page).fill('New group');
    await control(page, SUBMIT_CREATE_CATEGORY).click();
    await expect(categoryStatus(page)).toHaveText('Category added: New group.');
    await expect(categoryHeading(page, 'New group')).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText('5 of 5 categories used');
    expect(stub.writes.map((write) => write.method)).toEqual(['DELETE', 'POST']);
  });

  test('a delete answered 500 keeps the dialog, reads the list once and sends nothing again', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const stub = await openCategories(page, requireBase(baseURL), {
      prepare: (prepared) => {
        prepared.writeOutcome = () => categoryProblem(500);
      },
    });
    await control(page, `${DELETE_ACTION} Bills`).click();
    const dialog = page.getByRole('dialog', { name: 'Delete Bills and its 2 sub-categories?', exact: true });
    await dialog.getByRole('button', { name: CONFIRM_DELETE, exact: true }).click();
    await expect(dialog.getByRole('alert')).toHaveText(WRITE_FAILED);
    await expect.poll(() => stub.listCount).toBe(2);
    await page.waitForTimeout(300);
    expect(stub.listCount).toBe(2);
    expect(stub.writes).toHaveLength(1);
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole('button', { name: CONFIRM_DELETE, exact: true })).toBeFocused();
  });

  test('a delete answered 401 shows the sign-in prompt in the dialog', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 401
    const stub = await openCategories(page, requireBase(baseURL), {
      prepare: (prepared) => {
        prepared.writeOutcome = () => categoryProblem(401);
      },
    });
    await control(page, `${DELETE_ACTION} Bills`).click();
    const dialog = page.getByRole('dialog', { name: 'Delete Bills and its 2 sub-categories?', exact: true });
    await dialog.getByRole('button', { name: CONFIRM_DELETE, exact: true }).click();
    await expect(dialog.getByRole('alert')).toContainText(SESSION_ENDED);
    await expect(dialog.getByRole('link', { name: SIGN_IN_LABEL, exact: true })).toHaveAttribute(
      'href',
      /^\/bff\/login\?returnUrl=/,
    );
    expect(stub.writes).toHaveLength(1);
  });

  interface Refusal {
    readonly name: string;
    readonly action: 'create' | 'rename' | 'add' | 'move';
    readonly status: number;
    readonly extra: Record<string, unknown>;
    readonly message: string;
  }
  const refusals: readonly Refusal[] = [
    { name: 'create, invalid name', action: 'create', status: 400, extra: { code: 'ledger.category_name_invalid' }, message: NAME_INVALID },
    { name: 'create, name in use', action: 'create', status: 409, extra: { code: 'ledger.category_name_in_use' }, message: NAME_IN_USE },
    {
      name: 'create, category limit',
      action: 'create',
      status: 409,
      extra: { code: 'ledger.category_limit_reached', limit: 5 },
      message: categoryLimitText(5),
    },
    { name: 'create, limit with no number', action: 'create', status: 409, extra: { code: 'ledger.category_limit_reached' }, message: categoryLimitText(null) },
    { name: 'rename, invalid name', action: 'rename', status: 400, extra: { code: 'ledger.category_name_invalid' }, message: NAME_INVALID },
    { name: 'rename, name in use', action: 'rename', status: 409, extra: { code: 'ledger.category_name_in_use' }, message: NAME_IN_USE },
    { name: 'rename, unchanged', action: 'rename', status: 409, extra: { code: 'ledger.category_unchanged' }, message: UNCHANGED },
    {
      name: 'add, sub-category limit',
      action: 'add',
      status: 409,
      extra: { code: 'ledger.subcategory_limit_reached', limit: 5 },
      message: subcategoryLimitText(5),
    },
    { name: 'move, name in use', action: 'move', status: 409, extra: { code: 'ledger.category_name_in_use' }, message: NAME_IN_USE },
    { name: 'move, unchanged', action: 'move', status: 409, extra: { code: 'ledger.category_unchanged' }, message: UNCHANGED },
    {
      name: 'move, sub-category limit',
      action: 'move',
      status: 409,
      extra: { code: 'ledger.subcategory_limit_reached', limit: 5 },
      message: subcategoryLimitText(5),
    },
  ];

  /** Opens the form of an action and returns the control that holds its value, then submits. */
  async function submitAction(page: Page, action: Refusal['action']): Promise<ReturnType<Page['getByLabel']>> {
    if (action === 'create') {
      await nameField(page).fill('Typed');
      await control(page, SUBMIT_CREATE_CATEGORY).click();
      return nameField(page);
    }
    if (action === 'rename') {
      await control(page, `${RENAME_ACTION} Bills`).click();
      const field = page.getByLabel('New name for Bills', { exact: true });
      await field.fill('Typed');
      await control(page, SUBMIT_RENAME).click();
      return field;
    }
    if (action === 'add') {
      await control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`).click();
      const field = page.getByLabel('Sub-category name', { exact: true });
      await field.fill('Typed');
      await control(page, SUBMIT_ADD_SUBCATEGORY).click();
      return field;
    }
    await control(page, `${MOVE_ACTION} Water, in Bills`).click();
    const select = page.getByLabel('Move Water to', { exact: true });
    await control(page, SUBMIT_MOVE).click();
    return select;
  }

  for (const refusal of refusals) {
    test(`${refusal.name}: its message next to the field, what was typed stays, no read`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed refusal
      const stub = await openCategories(page, requireBase(baseURL), {
        prepare: (prepared) => {
          prepared.writeOutcome = () => categoryProblem(refusal.status, refusal.extra);
        },
      });
      const field = await submitAction(page, refusal.action);
      await expect(page.locator('.field-error')).toHaveText(refusal.message);
      await expect(field).toHaveAttribute('aria-invalid', 'true');
      await expect(field).toBeFocused();
      await expect(field).toHaveValue(refusal.action === 'move' ? ID_TRAVEL_CATEGORY : 'Typed');
      expect(stub.writes).toHaveLength(1);
      expect(stub.listCount).toBe(1);
    });
  }

  const failures = [
    { status: 401, message: SESSION_ENDED },
    { status: 429, message: TOO_MANY_REQUESTS },
    { status: 500, message: WRITE_FAILED },
  ] as const;

  for (const failure of failures) {
    test(`a ${String(failure.status)} shows its alert in the form and reads the list once`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed answer
      const stub = await openCategories(page, requireBase(baseURL), {
        prepare: (prepared) => {
          prepared.writeOutcome = () => categoryProblem(failure.status);
        },
      });
      await submitAction(page, 'rename');
      await expect(page.getByRole('alert')).toContainText(failure.message);
      await expect(page.getByLabel('New name for Bills', { exact: true })).toHaveValue('Typed');
      await expect.poll(() => stub.listCount).toBe(2);
      expect(stub.writes).toHaveLength(1);
    });
  }

  const gone: readonly { readonly name: string; readonly run: (page: Page) => Promise<void> }[] = [
    {
      name: 'rename',
      run: async (page) => {
        await submitAction(page, 'rename');
      },
    },
    {
      name: 'move',
      run: async (page) => {
        await submitAction(page, 'move');
      },
    },
    {
      name: 'add a sub-category',
      run: async (page) => {
        await submitAction(page, 'add');
      },
    },
    {
      name: 'delete',
      run: async (page) => {
        await control(page, `${DELETE_ACTION} Bills`).click();
        await control(page, CONFIRM_DELETE).click();
      },
    },
  ];

  for (const entry of gone) {
    test(`${entry.name} of a deleted entry: the message, the list read again, focus on the heading`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 404
      const stub: CategoryStub = await openCategories(page, requireBase(baseURL), {
        prepare: (prepared) => {
          prepared.writeOutcome = () => categoryProblem(404);
        },
      });
      await entry.run(page);
      await expect(page.getByRole('alert')).toHaveText(ENTRY_GONE);
      await expect(listHeadingOfCategories(page)).toBeFocused();
      await expect(page.getByRole('dialog')).toHaveCount(0);
      expect(stub.listCount).toBe(2);
    });
  }
});

test.describe('cancel, move with nowhere to go, and the delete dialog', () => {
  const inline = [
    { opener: `${ADD_SUBCATEGORY_ACTION} to Bills` },
    { opener: `${RENAME_ACTION} Bills` },
    { opener: `${MOVE_ACTION} Water, in Bills` },
  ];

  for (const { opener } of inline) {
    test(`Cancel and Escape of "${opener}" send nothing and return focus`, async ({ page, baseURL }) => {
      const stub = await openCategories(page, requireBase(baseURL));
      await control(page, opener).click();
      await page.getByRole('button', { name: CANCEL_ACTION, exact: true }).click();
      await expect(control(page, opener)).toBeFocused();
      await control(page, opener).click();
      await page.keyboard.press('Escape');
      await expect(control(page, opener)).toBeFocused();
      expect(stub.writes).toHaveLength(0);
      expect(stub.listCount).toBe(1);
    });
  }

  test('with no other category the move form says so, offers Cancel only and sends nothing', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), {
      categories: [seed(ID_BILLS, 'Bills', [sub(ID_WATER, 'Water')])],
    });
    await control(page, `${MOVE_ACTION} Water, in Bills`).click();
    const cancel = page.getByRole('button', { name: CANCEL_ACTION, exact: true });
    await expect(cancel).toBeFocused();
    await expect(cancel).toHaveAccessibleDescription(NO_MOVE_TARGET);
    await expect(control(page, SUBMIT_MOVE)).toHaveCount(0);
    expect(stub.writes).toHaveLength(0);
  });

  for (const [count, statement] of [
    [0, 'No transaction uses it.'],
    [1, '1 transaction uses it.'],
    [12, '12 transactions use it.'],
  ] as const) {
    test(`the confirmation states what a category delete affects: ${String(count)}`, async ({ page, baseURL }) => {
      const stub = await openCategories(page, requireBase(baseURL), {
        categories: [seed(ID_TRAVEL_CATEGORY, 'Travel', [sub(ID_GAS, 'a'), sub(ID_WATER, 'b')], count)],
      });
      await control(page, `${DELETE_ACTION} Travel`).click();
      const dialog = page.getByRole('dialog', { name: 'Delete Travel and its 2 sub-categories?', exact: true });
      await expect(dialog).toContainText(statement);
      await expect(dialog).toContainText('No transaction is deleted. This cannot be undone.');
      await expect(dialog.getByRole('button', { name: CANCEL_DELETE, exact: true })).toBeFocused();
      await dialog.getByRole('button', { name: CANCEL_DELETE, exact: true }).click();
      await expect(control(page, `${DELETE_ACTION} Travel`)).toBeFocused();
      expect(stub.writes).toHaveLength(0);
    });
  }

  test('deleting removes exactly the confirmed "Water", the one under "Travel" (M461-02 b)', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), { categories: twoWaters() });
    await control(page, `${DELETE_ACTION} Water, in Travel`).click();
    const dialog = page.getByRole('dialog', { name: 'Delete Water from Travel?', exact: true });
    await expect(dialog).toContainText('Its transactions stay in Travel.');
    await dialog.getByRole('button', { name: CONFIRM_DELETE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(stub.writes.map((write) => `${write.method} ${write.path}`)).toEqual([
      `DELETE /api/ledger/subcategories/${ID_TRAVEL_WATER}`,
    ]);
  });

  test('a double click and two Enter presses send one DELETE; Cancel, Escape and the backdrop send none (M461-02 c)', async ({
    page,
    baseURL,
  }) => {
    const stub = await openCategories(page, requireBase(baseURL));
    const opener = control(page, `${DELETE_ACTION} Bills`);
    await opener.click();
    await control(page, CANCEL_DELETE).click();
    await opener.click();
    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(opener).toBeFocused();
    await opener.click();
    await page.mouse.click(5, 5);
    expect(stub.writes).toHaveLength(0);

    stub.writeOutcome = async () => {
      await new Promise((resolve) => setTimeout(resolve, 700));
      return null;
    };
    const confirm = control(page, CONFIRM_DELETE);
    await confirm.dblclick();
    await confirm.press('Enter');
    await confirm.press('Enter');
    await expect(page.getByRole('dialog')).toHaveCount(0);
    expect(stub.writes).toHaveLength(1);
  });
});

test.describe('the page leaves nothing behind (M461-01 d)', () => {
  const canary = 'Dialog Canary';

  test('an open delete dialog holds no name after pagehide, and no delete is sent', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), { categories: [seed(ID_BILLS, canary)] });
    await control(page, `${DELETE_ACTION} ${canary}`).click();
    await expect(page.getByRole('dialog')).toBeVisible();
    expect(await pageHide(page)).not.toContain(canary);
    await expect(page.locator('dialog')).toHaveCount(0);
    expect(stub.writes).toHaveLength(0);
  });

  test('a delete outcome in the status region holds no name after pagehide', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL), { categories: [seed(ID_BILLS, canary)] });
    await control(page, `${DELETE_ACTION} ${canary}`).click();
    await control(page, CONFIRM_DELETE).click();
    await expect(categoryStatus(page)).toHaveText(`Deleted: ${canary}.`);
    expect(await pageHide(page)).not.toContain(canary);
    expect(stub.writes).toHaveLength(1);
  });
});

const LANGUAGES = [
  { code: 'en', label: 'English', tag: 'en' },
  { code: 'de', label: 'Deutsch', tag: 'de' },
  { code: 'fr', label: 'Français', tag: 'fr' },
  { code: 'pt', label: 'Português', tag: 'pt-PT' },
] as const;

function starterNames(code: (typeof LANGUAGES)[number]['code']): { categories: string[]; subcategories: string[] } {
  const set = STARTER_SET.find((candidate) => candidate.language === code);
  return {
    categories: (set?.categories ?? []).map((category) => category.name),
    subcategories: (set?.categories ?? []).flatMap((category) => [...category.subcategories]),
  };
}

function languageChoice(page: Page, label: string): ReturnType<Page['getByRole']> {
  return starterOffer(page).getByRole('radio', { name: label, exact: true });
}

async function expectPreview(page: Page, language: (typeof LANGUAGES)[number]): Promise<void> {
  const preview = starterOffer(page).locator('.starter-preview');
  const names = starterNames(language.code);
  await expect(preview).toHaveAttribute('lang', language.tag);
  await expect(preview.locator(':scope > ul > li > bdi')).toHaveText(names.categories);
  await expect(preview.locator('li li bdi')).toHaveText(names.subcategories);
}

// #462: the offer of the starter set, against stubbed answers. The stubbed role is the owner unless
// a test says otherwise.
test.describe('the starter set offer (#462)', () => {
  test('an empty space shows the offer, with English chosen and the page as before', async ({ page, baseURL }) => {
    const stub = await openStarterOffer(page, requireBase(baseURL));
    const offer = starterOffer(page);
    await expect(offer.getByRole('heading', { level: 2, name: 'Starter categories', exact: true })).toBeVisible();
    await expect(offer).toContainText(STARTER_INTRO);
    await expect(offer).toContainText(STARTER_ONCE);
    await expect(offer.getByRole('group', { name: STARTER_LANGUAGE_LEGEND, exact: true })).toBeVisible();
    await expect(offer.getByRole('radio')).toHaveCount(4);
    for (const language of LANGUAGES) {
      await expect(offer.locator('label span').filter({ hasText: language.label })).toHaveAttribute('lang', language.tag);
    }
    await expect(languageChoice(page, 'English')).toBeChecked();
    await expectPreview(page, LANGUAGES[0]);
    await expect(control(page, STARTER_ACCEPT)).toBeVisible();
    await expect(control(page, STARTER_DECLINE)).toBeVisible();
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    await expect(page.locator('.limit-use')).toHaveText('0 of 5 categories used');
    await expect(control(page, SUBMIT_CREATE_CATEGORY)).toBeVisible();
    expect(stub.writes).toHaveLength(0);
  });

  test('the preview follows the choice, declares its language and sends nothing', async ({ page, baseURL }) => {
    const stub = await openStarterOffer(page, requireBase(baseURL));
    for (const language of [...LANGUAGES].reverse()) {
      await languageChoice(page, language.label).check();
      await expectPreview(page, language);
      await expect(page.locator('html')).toHaveAttribute('lang', 'en');
    }
    expect(stub.writes).toHaveLength(0);
    expect(stub.listCount).toBe(1);
  });

  for (const language of LANGUAGES) {
    test(`accepting in ${language.label} sends the language alone and reads the list once`, async ({ page, baseURL }) => {
      const stub = await openStarterOffer(page, requireBase(baseURL));
      await languageChoice(page, language.label).check();
      await control(page, STARTER_ACCEPT).click();

      await expect(categoryStatus(page)).toHaveText(STARTER_ADDED);
      await expect(listHeadingOfCategories(page)).toBeFocused();
      await expect(starterOffer(page)).toHaveCount(0);
      await expect(page.locator('li.category h3')).toHaveText(starterNames(language.code).categories);
      await expect(page.locator('.entry-name')).toHaveText(starterNames(language.code).subcategories);
      await expect(page.locator('.limit-use')).toHaveText('4 of 5 categories used');
      await expect(page.locator('li.category').getByText('3 of 5 sub-categories used')).toHaveCount(4);
      expect(stub.listCount).toBe(2);
      expect(stub.writes).toEqual([
        {
          method: 'POST',
          path: '/api/ledger/category-starter-set/accept',
          body: { language: language.code },
          xsrf: true,
          confirm: null,
        },
      ]);
    });
  }

  test('declining sends no body, removes the offer and it stays away after a reload', async ({ page, baseURL }) => {
    const stub = await openStarterOffer(page, requireBase(baseURL));
    await control(page, STARTER_DECLINE).click();

    await expect(categoryStatus(page)).toHaveText(STARTER_DECLINED);
    await expect(listHeadingOfCategories(page)).toBeFocused();
    await expect(starterOffer(page)).toHaveCount(0);
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    expect(stub.listCount).toBe(2);
    expect(stub.writes).toEqual([
      { method: 'POST', path: '/api/ledger/category-starter-set/decline', body: null, xsrf: true, confirm: null },
    ]);

    await page.reload();
    await expect(page.getByText(EMPTY_LIST)).toBeVisible();
    await expect(starterOffer(page)).toHaveCount(0);
  });

  test('a category created instead ends the offer', async ({ page, baseURL }) => {
    await openStarterOffer(page, requireBase(baseURL));
    await nameField(page).fill('Own');
    await control(page, SUBMIT_CREATE_CATEGORY).click();
    await expect(categoryHeading(page, 'Own')).toBeFocused();
    await expect(starterOffer(page)).toHaveCount(0);
  });

  for (const action of [STARTER_ACCEPT, STARTER_DECLINE]) {
    test(`"${action}" on an offer that ended elsewhere says so and reads the list once`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
      const stub = await openStarterOffer(page, requireBase(baseURL));
      stub.writeOutcome = () => {
        stub.starterSet = null;
        return categoryProblem(409, { code: 'ledger.starter_set_unavailable' });
      };
      await control(page, action).click();
      await expect(page.getByRole('alert')).toHaveText(STARTER_UNAVAILABLE);
      await expect(listHeadingOfCategories(page)).toBeFocused();
      await expect(starterOffer(page)).toHaveCount(0);
      await expect(categoryStatus(page)).toHaveText('');
      await page.waitForTimeout(300);
      expect(stub.listCount).toBe(2);
      expect(stub.writes).toHaveLength(1);
    });
  }

  const offerFailures = [
    { status: 500, message: WRITE_FAILED },
    { status: 429, message: TOO_MANY_REQUESTS },
    { status: 401, message: SESSION_ENDED },
    { status: 403, message: WRITE_FORBIDDEN },
  ] as const;

  for (const failure of offerFailures) {
    for (const action of [STARTER_ACCEPT, STARTER_DECLINE]) {
      test(`"${action}" answered ${String(failure.status)} keeps the offer, reads the list once and resends nothing`, async ({
        page,
        baseURL,
        monitor,
      }) => {
        monitor.allowConsoleErrors = true; // the browser logs the stubbed answer
        const stub = await openStarterOffer(page, requireBase(baseURL), (prepared) => {
          prepared.writeOutcome = () => categoryProblem(failure.status);
        });
        await control(page, action).click();
        await expect(page.getByRole('alert')).toContainText(failure.message);
        await expect.poll(() => stub.listCount).toBe(2);
        await page.waitForTimeout(300);
        expect(stub.listCount).toBe(2);
        expect(stub.writes).toHaveLength(1);
        await expect(starterOffer(page)).toBeVisible();
        await expect(control(page, action)).toBeFocused();
        await expect(control(page, action)).not.toHaveAttribute('aria-disabled', 'true');
      });
    }
  }

  test('a failure whose list read finds the offer closed keeps the message and focuses the heading', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const stub = await openStarterOffer(page, requireBase(baseURL));
    stub.writeOutcome = () => {
      stub.starterSet = null;
      return categoryProblem(500);
    };
    await control(page, STARTER_ACCEPT).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FAILED);
    await expect(listHeadingOfCategories(page)).toBeFocused();
    await expect(starterOffer(page)).toHaveCount(0);
    expect(stub.listCount).toBe(2);
  });

  test('a 403 that shows the role to be a member hides the offer and focuses the heading', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 403
    await stubCapabilities(page);
    const stub = await stubCategories(page, []);
    stub.starterSet = STARTER_SET;
    stub.writeOutcome = () => categoryProblem(403);
    let roleReads = 0;
    await page.route('**/api/tenancy/me', async (route) => {
      roleReads += 1;
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ membership: { role: roleReads === 1 ? 'Owner' : 'Member' } }),
      });
    });
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto('/categories');
    await control(page, STARTER_ACCEPT).click();
    await expect(page.getByRole('alert')).toHaveText(WRITE_FORBIDDEN);
    await expect(starterOffer(page)).toHaveCount(0);
    await expect(listHeadingOfCategories(page)).toBeFocused();
    expect(roleReads).toBe(2);
    expect(stub.writes).toHaveLength(1);
  });

  for (const action of [STARTER_ACCEPT, STARTER_DECLINE]) {
    test(`a second activation of "${action}" while sending sends nothing (S462-01)`, async ({ page, baseURL }) => {
      const stub = await openStarterOffer(page, requireBase(baseURL));
      stub.writeOutcome = async () => {
        await new Promise((resolve) => setTimeout(resolve, 700));
        return null;
      };
      await control(page, action).dblclick();
      await expect(control(page, STARTER_ACCEPT)).toHaveAttribute('aria-disabled', 'true');
      await expect(control(page, STARTER_DECLINE)).toHaveAttribute('aria-disabled', 'true');
      await control(page, action).press('Enter');
      // Playwright treats aria-disabled as not clickable; the person's click still happens.
      await control(page, STARTER_ACCEPT).click({ force: true });
      await control(page, STARTER_DECLINE).click({ force: true });
      await expect(starterOffer(page)).toHaveCount(0);
      expect(stub.writes).toHaveLength(1);
      expect(stub.listCount).toBe(2);
    });
  }

  test('a member sees no offer and no control of it', async ({ page, baseURL }) => {
    const roleRead = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/tenancy/me');
    await openCategories(page, requireBase(baseURL), {
      categories: [],
      role: 'member',
      prepare: (stub) => {
        stub.starterSet = STARTER_SET;
      },
    });
    await roleRead;
    await expect(control(page, SUBMIT_CREATE_CATEGORY)).toBeVisible();
    await expect(starterOffer(page)).toHaveCount(0);
    await expect(control(page, STARTER_ACCEPT)).toHaveCount(0);
    await expect(control(page, STARTER_DECLINE)).toHaveCount(0);
    await expect(page.getByRole('radio')).toHaveCount(0);
  });

  test('the language is chosen and the set added by keyboard alone, and the offer reflows', async ({ page, baseURL }) => {
    const stub = await openStarterOffer(page, requireBase(baseURL));
    await page.setViewportSize({ width: 320, height: 800 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    await languageChoice(page, 'English').focus();
    await page.keyboard.press('ArrowRight');
    await expect(languageChoice(page, 'Deutsch')).toBeChecked();
    await expect(languageChoice(page, 'Deutsch')).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(control(page, STARTER_ACCEPT)).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(control(page, STARTER_DECLINE)).toBeFocused();
    await page.keyboard.press('Shift+Tab');
    await page.keyboard.press('Enter');
    await expect(listHeadingOfCategories(page)).toBeFocused();
    expect(stub.writes.map((write) => write.body)).toEqual([{ language: 'de' }]);
  });
});

test.describe('keyboard and reflow', () => {
  test('create, rename, move and delete by keyboard alone', async ({ page, baseURL }) => {
    const stub = await openCategories(page, requireBase(baseURL));
    await nameField(page).focus();
    await page.keyboard.type('Home');
    await page.keyboard.press('Enter');
    await expect(categoryHeading(page, 'Home')).toBeFocused();

    await control(page, `${ADD_SUBCATEGORY_ACTION} to Travel`).focus();
    await page.keyboard.press('Enter');
    await expect(page.getByLabel('Sub-category name', { exact: true })).toBeFocused();
    await page.keyboard.type('Fuel');
    await page.keyboard.press('Enter');
    await expect(subcategoryName(page, 'Fuel')).toBeFocused();

    await control(page, `${RENAME_ACTION} Home`).focus();
    await page.keyboard.press('Enter');
    await page.keyboard.press('Control+a');
    await page.keyboard.type('House');
    await page.keyboard.press('Enter');
    await expect(categoryHeading(page, 'House')).toBeFocused();

    await control(page, `${MOVE_ACTION} Water, in Bills`).focus();
    await page.keyboard.press('Enter');
    await page.keyboard.press('Tab');
    await expect(control(page, SUBMIT_MOVE)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(subcategoryName(page, 'Water')).toBeFocused();

    await control(page, `${DELETE_ACTION} House`).focus();
    await page.keyboard.press('Enter');
    await expect(control(page, CANCEL_DELETE)).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(control(page, CONFIRM_DELETE)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(listHeadingOfCategories(page)).toBeFocused();
    expect(stub.writes).toHaveLength(5);
  });

  test('the page and the dialog need no horizontal scrolling at 320 CSS pixels', async ({ page, baseURL }) => {
    await openCategories(page, requireBase(baseURL), { categories: billsList() });
    await page.setViewportSize({ width: 320, height: 800 });
    await control(page, `${MOVE_ACTION} Water, in Bills`).click();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    await control(page, `${DELETE_ACTION} Bills`).click();
    const box = await page.getByRole('dialog').boundingBox();
    expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 1000)).toBeLessThanOrEqual(320);
  });
});
