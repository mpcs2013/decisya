import type { Page } from '@playwright/test';
import {
  CHANGED,
  DELETION_GONE,
  ENDED_ENTRY,
  END_OF_LIST,
  FIELD_AMOUNT_EMPTY,
  FIELD_AMOUNT_SIGNED,
  FIELD_DIRECTION_MISSING,
  FIELD_PAYEE_EMPTY,
  HEADING_PENDING,
  HISTORY_EXPLANATION,
  HISTORY_TAG,
  LIMIT_SENTENCE,
  LOAD_FAILED,
  SUBMIT_ADD,
  SUBMIT_SAVE,
  TOO_LATE,
  decimalsText,
  extensionsLeftText,
  moreShown,
  moveSentence,
  CATEGORIES_UNAVAILABLE,
  CATEGORY_NOT_AVAILABLE,
  CATEGORY_STALE,
  CREATE_CATEGORY_LINK,
  WRITE_FAILED,
} from '../src/transactions/messages';
import { TRANSACTIONS_MISSING_ACCOUNT_ID, TRANSACTIONS_STUB_ACCOUNT_ID } from './audited-pages';
import {
  ID_BILLS,
  ID_ELECTRICITY,
  ID_GAS,
  ID_TRANSPORT,
  ID_TRAVEL_CATEGORY,
  ID_UNKNOWN,
  ID_WATER,
  billsList,
  seed,
  sub,
  type CategorySeed,
} from './category-stubs';
import { expect, test } from './fixtures';
import { ID_TRAVEL, account, stubRole, travel, type LedgerStub } from './ledger-stubs';
import { signIn } from './support';
import {
  CLOCK_START,
  COFFEE_ENTRY,
  ID_COFFEE,
  ID_RENT,
  LABEL_ADJUSTMENT,
  LABEL_COFFEE,
  LABEL_RENT,
  addTimeButton,
  adjustment,
  announcements,
  coffee,
  coffeeInBills,
  confirmDeleteButton,
  editAdjustmentDialog,
  rentWithWater,
  deleteDialog,
  deleteLine,
  deleteLineButton,
  editButton,
  editDialog,
  installAnnouncementLog,
  listHeading,
  oldEntry,
  openTransactions,
  problem,
  rent,
  stubTransactionsPage,
  transaction,
  transactionsPathFor,
  undoButton,
  undoEntry,
  type OpenOptions,
  type TransactionStub,
} from './transaction-stubs';

// #417: the transactions page. Layer 1 is stubbed API answers, in both browsers, with Playwright's
// page clock for every timing case of Stories 4 and 5. The real stack is the journey's job
// (transactions-journey.spec.ts). Announcements are counted by a MutationObserver (D10).

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

interface Options extends OpenOptions {
  /** Record every message added to a polite region. */
  readonly log?: boolean;
  readonly prepare?: (transactions: TransactionStub, accounts: LedgerStub) => void;
}

/** Stubs the manifest, the accounts and the register, signs in as dev-alice and opens the page. */
async function open(
  page: Page,
  baseURL: string | undefined,
  lines: readonly ReturnType<typeof transaction>[],
  options: Options = {},
): Promise<{ readonly transactions: TransactionStub; readonly accounts: LedgerStub }> {
  const base = requireBase(baseURL);
  if (options.log === true) {
    await installAnnouncementLog(page);
  }
  const stubs = await stubTransactionsPage(page, lines);
  options.prepare?.(stubs.transactions, stubs.accounts);
  await openTransactions(page, base, options);
  return stubs;
}

function lineOf(page: Page, text: string): ReturnType<Page['locator']> {
  return page.locator('li.transaction').filter({ hasText: text });
}
function dateField(page: Page): ReturnType<Page['getByLabel']> {
  return page.getByLabel('Date', { exact: true });
}
function addButton(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name: SUBMIT_ADD, exact: true });
}

// The texts the announcer must say, written out by hand (never built from messages.ts).
const DELETED = 'Transaction deleted: Coffee House. You can undo it for 1 minute.';
const WARNING = 'The undo of Coffee House ends in 30 seconds. You can add one more minute.';
const WARNING_FINAL = 'The undo of Coffee House ends in 30 seconds and cannot be extended.';
const EXPIRED = 'The undo window of Coffee House has ended. The transaction is deleted.';
const RESTORED = 'Transaction restored: Coffee House.';
function extended(left: number): string {
  const count = left === 1 ? '1 extension left' : `${String(left)} extensions left`;
  return `Added one minute. The undo of Coffee House ends in 1 minute. ${count}.`;
}

// ---------------------------------------------------------------------------------------------
// The page, the list, History
// ---------------------------------------------------------------------------------------------

test.describe('the register', () => {
  test('shows the account, the server balance, the lines and the History tag', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee(), rent(), oldEntry()]);
    await expect(page).toHaveTitle('Transactions – Decisya');
    await expect(page.getByRole('heading', { level: 1, name: 'Transactions: Everyday', exact: true })).toBeVisible();
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,250.00 EUR');
    await expect(lineOf(page, 'Coffee House')).toContainText('Spending -4.50 EUR');
    await expect(lineOf(page, 'Coffee House')).toContainText('Balance after: 1,250.00 EUR');
    await expect(lineOf(page, 'Landlord')).toContainText('Balance after: 1,254.50 EUR');
    await expect(lineOf(page, 'Landlord')).toContainText('December');
    await expect(lineOf(page, 'Library')).toContainText(HISTORY_TAG);
    await expect(lineOf(page, 'Library')).toContainText(HISTORY_EXPLANATION);
    await expect(lineOf(page, 'Coffee House')).not.toContainText(HISTORY_TAG);
    // The first request reads the register at the default size, from the first page.
    expect(transactions.registerRequests[0]).toEqual({
      accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
      pageSize: '50',
      cursor: null,
    });
  });

  test('the controls name their line, so each is told apart', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee(), rent()]);
    await expect(editButton(page, LABEL_COFFEE)).toBeVisible();
    await expect(editButton(page, LABEL_RENT)).toBeVisible();
    await expect(deleteLineButton(page, LABEL_COFFEE)).toBeVisible();
    await expect(deleteLineButton(page, LABEL_RENT)).toBeVisible();
  });

  test('page sizes 10, 50 and 100: Show more appends, the size is kept after a write', async ({ page, baseURL }) => {
    const many = Array.from({ length: 12 }, (_, index) =>
      transaction({
        id: `00000000-0000-4000-8000-0000000003${String(index).padStart(2, '0')}`,
        payee: `Shop ${String(index + 1).padStart(2, '0')}`,
      }),
    );
    const { transactions } = await open(page, baseURL, many);
    await expect(page.locator('li.transaction')).toHaveCount(12);
    await expect(page.getByText(END_OF_LIST)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Show more', exact: true })).toHaveCount(0);

    await page.getByLabel('Lines per page', { exact: true }).selectOption('10');
    await expect(page.locator('li.transaction')).toHaveCount(10);
    expect(transactions.registerRequests.at(-1)).toMatchObject({ pageSize: '10', cursor: null });

    await page.getByRole('button', { name: 'Show more', exact: true }).click();
    await expect(page.locator('li.transaction')).toHaveCount(12);
    expect(transactions.registerRequests.at(-1)).toMatchObject({ pageSize: '10', cursor: 'c10' });
    await expect(lineOf(page, 'Shop 11')).toBeFocused();
    await expect(page.locator('.status-message').filter({ hasText: moreShown(2) })).toContainText(END_OF_LIST);
    await expect(page.getByRole('button', { name: 'Show more', exact: true })).toHaveCount(0);

    // A write reloads from the first page and keeps the chosen size.
    await dateField(page).fill('2026-12-10');
    await page.getByLabel('Income', { exact: true }).check();
    await page.getByLabel('Amount in EUR', { exact: true }).fill('1.00');
    await page.getByLabel('Payee', { exact: true }).fill('Tip');
    await addButton(page).click();
    await expect(lineOf(page, 'Tip')).toBeVisible();
    expect(transactions.registerRequests.at(-1)).toMatchObject({ pageSize: '10', cursor: null });
    await expect(page.getByLabel('Lines per page', { exact: true })).toHaveValue('10');
  });
});

// ---------------------------------------------------------------------------------------------
// Add
// ---------------------------------------------------------------------------------------------

test.describe('add', () => {
  test('sends the exact request with the antiforgery header and says what was added', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()]);
    await dateField(page).fill('2026-12-10');
    await page.getByLabel('Income', { exact: true }).check();
    await page.getByLabel('Amount in EUR', { exact: true }).fill('10.00');
    await page.getByLabel('Payee', { exact: true }).fill('Bakery');
    await page.getByLabel('Note (optional)', { exact: true }).fill('Bread');
    await addButton(page).click();
    await expect(lineOf(page, 'Bakery')).toBeVisible();
    expect(transactions.posts).toHaveLength(1);
    expect(transactions.posts[0]?.body).toEqual({
      accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
      date: '2026-12-10',
      direction: 'income',
      amount: { amountMinor: 1000, currency: 'EUR' },
      payee: 'Bakery',
      note: 'Bread',
    });
    expect(transactions.posts[0]?.xsrf, 'the create carries X-XSRF-TOKEN').toBe(true);
    await expect(page.locator('.status-message').filter({ hasText: 'Transaction added:' })).toHaveText(
      'Transaction added: Bakery, 2026-12-10, +10.00 EUR.',
    );
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,260.00 EUR');
    await expect(dateField(page)).toBeFocused();
    // A blank note goes as null, never as an empty string.
    await page.getByLabel('Spending', { exact: true }).check();
    await page.getByLabel('Amount in EUR', { exact: true }).fill('2');
    await page.getByLabel('Payee', { exact: true }).fill('Bus');
    await page.getByLabel('Note (optional)', { exact: true }).fill('   ');
    await addButton(page).click();
    await expect.poll(() => transactions.posts.length).toBe(2);
    expect(transactions.posts[1]?.body).toMatchObject({ direction: 'spending', amount: { amountMinor: 200 }, note: null });
  });

  test('an empty form shows each error next to its field, focuses the first and sends nothing', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()]);
    await addButton(page).click();
    const errors = page.locator('.field-error');
    await expect(errors.filter({ hasText: FIELD_DIRECTION_MISSING })).toBeVisible();
    await expect(errors.filter({ hasText: FIELD_AMOUNT_EMPTY })).toBeVisible();
    await expect(errors.filter({ hasText: FIELD_PAYEE_EMPTY })).toBeVisible();
    await expect(page.getByLabel('Amount in EUR', { exact: true })).toHaveAttribute('aria-invalid', 'true');
    await expect(page.getByLabel('Income', { exact: true })).toBeFocused();
    expect(transactions.posts).toHaveLength(0);
    // A sign is refused before anything is parsed.
    await page.getByLabel('Amount in EUR', { exact: true }).fill('-5');
    await addButton(page).click();
    await expect(errors.filter({ hasText: FIELD_AMOUNT_SIGNED })).toBeVisible();
    expect(transactions.posts).toHaveLength(0);
  });

  test('a second activation while the first request is pending sends no second request', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], {
      prepare: (stub) => {
        // The answer comes 700 ms after the request arrived, so the first request is still pending.
        stub.postOutcome = async (body) => {
          await new Promise((resolve) => setTimeout(resolve, 700));
          const sent = body as { date: string; direction: 'income' | 'spending'; amount: { amountMinor: number; currency: string }; payee: string; note: string | null };
          return {
            status: 201,
            body: transaction({
              id: '00000000-0000-4000-8000-000000000290',
              date: sent.date,
              direction: sent.direction,
              amount: { amountMinor: sent.amount.amountMinor, currency: sent.amount.currency },
              payee: sent.payee,
              note: sent.note,
            }),
          };
        };
      },
    });
    await dateField(page).fill('2026-12-10');
    await page.getByLabel('Income', { exact: true }).check();
    await page.getByLabel('Amount in EUR', { exact: true }).fill('10.00');
    await page.getByLabel('Payee', { exact: true }).fill('Bakery');
    await addButton(page).click();
    await expect.poll(() => transactions.posts.length).toBe(1);
    // While the first request is pending the button says it is unavailable.
    await expect(addButton(page)).toHaveAttribute('aria-disabled', 'true');
    // The button keeps focus and stays in the order; the keyboard activates it twice more.
    await addButton(page).press('Enter');
    await addButton(page).press('Space');
    await expect(page.locator('.status-message').filter({ hasText: 'Transaction added:' })).toBeVisible();
    expect(transactions.posts).toHaveLength(1);
    // The code removes the attribute once the answer is in.
    await expect(addButton(page)).not.toHaveAttribute('aria-disabled', 'true');
  });

  test('the date is prefilled with the local date of the page clock and stays editable', async ({ page, baseURL }) => {
    await open(page, baseURL, [], { clock: true });
    await expect(dateField(page)).toHaveValue('2026-12-14');
    await dateField(page).fill('2026-12-01');
    await expect(dateField(page)).toHaveValue('2026-12-01');
  });
});

// ---------------------------------------------------------------------------------------------
// Edit and move
// ---------------------------------------------------------------------------------------------

test.describe('edit and move', () => {
  test('an edit sends the version and the whole body, then returns focus to that line\'s Edit control', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee(), rent()]);
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog.getByLabel('Date', { exact: true })).toBeFocused();
    await expect(dialog.getByLabel('Payee', { exact: true })).toHaveValue('Coffee House');
    await expect(dialog.getByLabel('Amount in EUR', { exact: true })).toHaveValue('4.50');
    await expect(dialog.getByLabel('Spending', { exact: true })).toBeChecked();
    await dialog.getByLabel('Payee', { exact: true }).fill('Cafe');
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('5.00');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.puts).toHaveLength(1);
    expect(transactions.puts[0]).toMatchObject({
      id: ID_COFFEE,
      xsrf: true,
      body: {
        version: '1',
        accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
        date: '2026-12-05',
        direction: 'spending',
        amount: { amountMinor: 500, currency: 'EUR' },
        payee: 'Cafe',
        note: null,
        categoryId: null,
        subcategoryId: null,
      },
    });
    await expect(lineOf(page, 'Cafe')).toBeVisible();
    await expect(editButton(page, 'Cafe, 2026-12-05, -5.00 EUR')).toBeFocused();
  });

  test('Escape closes the dialog, sends nothing and returns focus to the Edit control', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()]);
    await editButton(page, LABEL_COFFEE).click();
    await expect(editDialog(page)).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(editDialog(page)).toHaveCount(0);
    await expect(editButton(page, LABEL_COFFEE)).toBeFocused();
    expect(transactions.puts).toHaveLength(0);
  });

  test('a move to an account in another currency says so, never converts, and links to the new page', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()]);
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await dialog.getByLabel('Account', { exact: true }).selectOption(ID_TRAVEL);
    await expect(dialog.getByText(moveSentence('JPY', '4.50', 'EUR'))).toBeVisible();
    await expect(dialog.getByLabel('Amount in JPY', { exact: true })).toHaveValue('4.50');
    await expect(dialog.locator('.field-error').filter({ hasText: decimalsText('JPY', 0) })).toBeVisible();
    // Nothing is sent while the amount is refused in the new currency.
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    expect(transactions.puts).toHaveLength(0);
    await dialog.getByLabel('Amount in JPY', { exact: true }).fill('5');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.puts[0]?.body).toMatchObject({
      accountId: ID_TRAVEL,
      amount: { amountMinor: 5, currency: 'JPY' },
    });
    await expect(lineOf(page, 'Coffee House')).toHaveCount(0);
    const moved = page.locator('.status-message').filter({ hasText: 'Moved to' });
    await expect(moved).toHaveText('Moved to Travel.');
    await expect(moved.getByRole('link', { name: 'Travel', exact: true })).toHaveAttribute(
      'href',
      transactionsPathFor(ID_TRAVEL),
    );
    await expect(listHeading(page)).toBeFocused();
  });

  test('a version conflict keeps the dialog, saves nothing and reloads the latest on request', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
    const { transactions } = await open(page, baseURL, [coffee()], {
      prepare: (stub) => {
        stub.putOutcome = () => problem(409, { code: 'ledger.transaction_changed' });
      },
    });
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await dialog.getByLabel('Payee', { exact: true }).fill('Mine');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog.getByRole('alert')).toHaveText(CHANGED);
    // Someone else's newer version is what "Reload the latest version" brings in.
    transactions.putOutcome = null;
    transactions.lines[0] = transaction({ payee: 'Coffee Shop', version: '2' });
    await dialog.getByRole('button', { name: 'Reload the latest version', exact: true }).click();
    await expect(dialog.getByLabel('Payee', { exact: true })).toHaveValue('Coffee Shop');
    await expect(dialog.getByRole('alert')).toHaveCount(0);
    expect(transactions.gets).toEqual([ID_COFFEE]);
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.puts.at(-1)?.body).toMatchObject({ version: '2', payee: 'Coffee Shop' });
  });
});

// ---------------------------------------------------------------------------------------------
// Delete and undo, under the page clock (Stories 4 and 5, NFR-102)
// ---------------------------------------------------------------------------------------------

test.describe('delete, the undo countdown and the page clock', () => {
  test('the dialog asks first; Delete sends the confirm and antiforgery headers and no body', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLineButton(page, LABEL_COFFEE).click();
    const dialog = deleteDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveAccessibleDescription(/for 60 seconds, and only while this page stays open\./);
    await expect(dialog.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    await expect(deleteLineButton(page, LABEL_COFFEE)).toBeFocused();
    expect(transactions.deletes).toHaveLength(0);

    await deleteLine(page, COFFEE_ENTRY);
    expect(transactions.deletes).toEqual([{ id: ID_COFFEE, xsrf: true, confirm: 'delete', hadBody: false }]);
    await expect(undoButton(page, 'Coffee House')).toBeFocused();
    await expect(lineOf(page, 'Coffee House')).toHaveCount(0);
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,254.50 EUR');
  });

  test('a second confirm while the first delete is pending sends no second request', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], {
      prepare: (stub) => {
        // The answer comes 700 ms after the request arrived, so the first delete is still pending.
        stub.deleteOutcome = async (id) => {
          await new Promise((resolve) => setTimeout(resolve, 700));
          stub.lines = stub.lines.filter((line) => line.id !== id);
          return {
            status: 200,
            body: {
              transactionId: id,
              undoUntil: '2026-12-14T09:01:00Z',
              undoRemainingMilliseconds: 60_000,
              extensionsLeft: 10,
            },
          };
        };
      },
    });
    await deleteLineButton(page, LABEL_COFFEE).click();
    const dialog = deleteDialog(page);
    await expect(dialog).toBeVisible();
    const confirm = confirmDeleteButton(page);
    await confirm.click();
    await expect.poll(() => transactions.deletes.length).toBe(1);
    // The dialog stays open and the confirm control says it is unavailable until the answer comes.
    await expect(confirm).toHaveAttribute('aria-disabled', 'true');
    await confirm.press('Enter');
    await confirm.press('Space');
    await expect(dialog).toBeVisible();
    expect(transactions.deletes).toHaveLength(1);
    await expect(undoButton(page, 'Coffee House')).toBeVisible();
    await expect(dialog).toHaveCount(0);
    expect(transactions.deletes).toHaveLength(1);
  });

  test('starts at 1:00 from the server value, still offers Undo at 59.9 s and ends at 60 s', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    const entry = undoEntry(page, ID_COFFEE);
    await expect(entry.getByText(extensionsLeftText(10), { exact: true })).toBeVisible();
    await expect(page.getByRole('heading', { level: 2, name: HEADING_PENDING, exact: true })).toBeVisible();

    await page.clock.runFor(59_900);
    await expect(entry.getByRole('timer')).toHaveText('0:01');
    await expect(undoButton(page, 'Coffee House')).toBeVisible();
    await expect(page.getByText(ENDED_ENTRY)).toHaveCount(0);

    await page.clock.runFor(100);
    await expect(entry.getByText(ENDED_ENTRY)).toBeVisible();
    await expect(undoButton(page, 'Coffee House')).toHaveCount(0);
    await expect(addTimeButton(page, 'Coffee House')).toHaveCount(0);
    // Focus was on Undo when it left the page: it goes to the list heading, never to the body.
    await expect(listHeading(page)).toBeFocused();
    expect(transactions.undos).toHaveLength(0);
    // The announcer: the deletion, the one warning at 30 s, the end. Nothing for any tick between.
    await expect.poll(() => announcements(page)).toEqual([DELETED, WARNING, EXPIRED]);
  });

  test('says 30 seconds before the deadline, once, in text and not by colour alone', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    const entry = undoEntry(page, ID_COFFEE);
    await page.clock.runFor(29_000);
    await expect(entry.getByRole('timer')).toHaveText('0:31');
    await expect(entry.getByText('Ending soon')).toHaveCount(0);
    await expect.poll(() => announcements(page)).toEqual([DELETED]);
    await page.clock.runFor(1_000);
    await expect(entry.getByRole('timer')).toHaveText('0:30');
    await expect(entry.getByText('Ending soon')).toBeVisible();
    await expect.poll(() => announcements(page)).toEqual([DELETED, WARNING]);
    await page.clock.runFor(10_000);
    await expect(entry.getByRole('timer')).toHaveText('0:20');
    await expect.poll(() => announcements(page)).toEqual([DELETED, WARNING]);
  });

  test('three extensions give four warnings, and the last one says it cannot be extended', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], {
      clock: true,
      log: true,
      prepare: (stub) => {
        stub.deleteExtensionsLeft = 3;
      },
    });
    await deleteLine(page, COFFEE_ENTRY);
    const entry = undoEntry(page, ID_COFFEE);
    const add = addTimeButton(page, 'Coffee House');
    for (const left of [2, 1, 0]) {
      await page.clock.runFor(30_000);
      await expect(entry.getByText('Ending soon')).toBeVisible();
      await add.click();
      await expect(entry.getByText(extensionsLeftText(left), { exact: true })).toBeVisible();
      await expect(entry.getByRole('timer')).toHaveText('1:00');
      await expect(entry.getByText('Ending soon')).toHaveCount(0);
    }
    expect(transactions.extensions).toHaveLength(3);
    // No extension is left: the control says so, in the page and in the final warning.
    await expect(entry.getByText(LIMIT_SENTENCE)).toBeVisible();
    await expect(add).toHaveAttribute('aria-disabled', 'true');
    await page.clock.runFor(30_000);
    await expect(entry.getByText('Ending soon')).toBeVisible();
    await expect.poll(() => announcements(page)).toEqual([
      DELETED,
      WARNING,
      extended(2),
      WARNING,
      extended(1),
      WARNING,
      extended(0),
      WARNING_FINAL,
    ]);
    expect((await announcements(page)).filter((text) => text.includes('ends in 30 seconds'))).toHaveLength(4);
  });

  test('ten extensions leave 0, the eleventh is blocked in the page and sends nothing', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    const entry = undoEntry(page, ID_COFFEE);
    const add = addTimeButton(page, 'Coffee House');
    for (let used = 1; used <= 10; used += 1) {
      await add.click();
      await expect(entry.getByText(extensionsLeftText(10 - used), { exact: true })).toBeVisible();
    }
    expect(transactions.extensions).toHaveLength(10);
    await expect(entry.getByText(extensionsLeftText(0), { exact: true })).toBeVisible();
    await expect(entry.getByText(LIMIT_SENTENCE)).toBeVisible();
    await expect(add).toHaveAttribute('aria-disabled', 'true');
    await expect(add).toHaveAccessibleDescription(LIMIT_SENTENCE);
    await add.click({ force: true });
    await page.waitForTimeout(150);
    expect(transactions.extensions, 'the eleventh request is never sent').toHaveLength(10);
  });

  test('a server 409 on Add time ends the offer to extend and says so', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
    await open(page, baseURL, [coffee()], {
      clock: true,
      log: true,
      prepare: (stub) => {
        stub.extendOutcome = () => problem(409, { code: 'ledger.undo_extension_limit' });
      },
    });
    await deleteLine(page, COFFEE_ENTRY);
    const entry = undoEntry(page, ID_COFFEE);
    await addTimeButton(page, 'Coffee House').click();
    await expect(entry.getByText(LIMIT_SENTENCE)).toBeVisible();
    await expect(entry.getByText(extensionsLeftText(0), { exact: true })).toBeVisible();
    await expect(addTimeButton(page, 'Coffee House')).toHaveAttribute('aria-disabled', 'true');
    await expect.poll(() => announcements(page)).toEqual([DELETED, 'You cannot add more time to the undo of Coffee House.']);
  });

  test('a 410 on Undo ends the entry with a fixed text; a 404 on Add time says the deletion is gone', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 410 and 404
    const { transactions } = await open(page, baseURL, [coffee(), rent()], {
      clock: true,
      prepare: (stub) => {
        stub.undoOutcome = () => problem(410);
        stub.extendOutcome = () => problem(404);
      },
    });
    await deleteLine(page, COFFEE_ENTRY);
    await undoButton(page, 'Coffee House').click();
    const entry = undoEntry(page, ID_COFFEE);
    await expect(entry.getByText(TOO_LATE)).toBeVisible();
    await expect(undoButton(page, 'Coffee House')).toHaveCount(0);
    await expect(lineOf(page, 'Coffee House')).toHaveCount(0);

    const rentEntry = { id: ID_RENT, line: LABEL_RENT, entry: 'Landlord' };
    await deleteLine(page, rentEntry);
    const before = transactions.registerRequests.length;
    await addTimeButton(page, 'Landlord').click();
    await expect(undoEntry(page, rentEntry.id).getByText(DELETION_GONE)).toBeVisible();
    await expect.poll(() => transactions.registerRequests.length).toBeGreaterThan(before);
  });

  test('Undo restores the line, puts focus on it and says so once', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [coffee(), rent()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    await undoButton(page, 'Coffee House').click();
    await expect(undoEntry(page, ID_COFFEE)).toHaveCount(0);
    await expect(lineOf(page, 'Coffee House')).toBeVisible();
    await expect(lineOf(page, 'Coffee House')).toBeFocused();
    expect(transactions.undos).toEqual([{ id: ID_COFFEE, xsrf: true }]);
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,250.00 EUR');
    await expect.poll(() => announcements(page)).toEqual([DELETED, RESTORED]);
    // The window the restored line had is over: no timer fires for it later.
    await page.clock.runFor(120_000);
    await expect.poll(() => announcements(page)).toEqual([DELETED, RESTORED]);
  });

  test('several pending deletions each keep their own countdown, Undo and Add time, with labels that differ', async ({ page, baseURL }) => {
    const a = transaction({ id: 'b0516374-8e95-4fa6-80b7-bd28ce39df4a', payee: 'Hair Salon', date: '2026-12-05' });
    const c = transaction({ id: 'd2738596-a0b7-41c8-a2d9-df4ae05bf16c', payee: 'Hair Salon', date: '2026-12-05' });
    const b = transaction({ id: 'c1627485-9fa6-40b7-91c8-ce39df4ae05b', payee: 'Hair Salon', date: '2026-12-04' });
    await open(page, baseURL, [a, c, b], { clock: true, log: true });
    const same = 'Hair Salon, 2026-12-05, -4.50 EUR';
    const other = 'Hair Salon, 2026-12-04, -4.50 EUR';

    await deleteLine(page, { id: b.id, line: other, entry: 'Hair Salon' });
    // The second entry has the same payee: both now say their date and amount.
    await deleteLine(page, { id: a.id, line: same, entry: same });
    await expect(undoButton(page, other)).toBeVisible();
    // The third has the same payee, date and amount as the second: the order of deletion tells them apart.
    await deleteLine(page, { id: c.id, line: same, entry: `${same}, second of two` });
    await expect(undoButton(page, `${same}, first of two`)).toBeVisible();
    await expect(undoButton(page, other)).toBeVisible();
    await expect(page.locator('.undo-entry')).toHaveCount(3);
    await expect(page.getByRole('timer')).toHaveCount(3);

    // Add time on one entry changes that entry only.
    await addTimeButton(page, `${same}, second of two`).click();
    await expect(undoEntry(page, c.id).getByText(extensionsLeftText(9), { exact: true })).toBeVisible();
    await expect(undoEntry(page, a.id).getByText(extensionsLeftText(10), { exact: true })).toBeVisible();
    await expect(undoEntry(page, b.id).getByText(extensionsLeftText(10), { exact: true })).toBeVisible();
    await expect.poll(async () => (await announcements(page)).at(-1)).toContain('second of two');
  });

  test('a sleeping tab: one late wake resolves every due event from the clock, and announces only the end', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    await page.clock.fastForward(90_000);
    await expect(undoEntry(page, ID_COFFEE).getByText(ENDED_ENTRY)).toBeVisible();
    await expect.poll(() => announcements(page)).toEqual([DELETED, EXPIRED]);
  });

  test('a system clock moved forward while the timer clock paused ends the offer at the next wake', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee()], { clock: true, log: true });
    await deleteLine(page, COFFEE_ENTRY);
    // Only the wall clock moves (90 s past the paused clock's reading), as when the system sleeps and
    // the monotonic clock pauses. The paused clock stands at the start plus the 2 s of openTransactions.
    await page.clock.setSystemTime(new Date(CLOCK_START.getTime() + 2_000 + 90_000));
    await page.clock.runFor(1_000);
    await expect(undoEntry(page, ID_COFFEE).getByText(ENDED_ENTRY)).toBeVisible();
    await expect.poll(() => announcements(page)).toEqual([DELETED, EXPIRED]);
  });

  test('the offer is only in the open page: a reload shows no panel and keeps nothing on the device', async ({ page, baseURL, context }) => {
    await open(page, baseURL, [coffee()], { clock: true });
    await deleteLine(page, COFFEE_ENTRY);
    const cookiesBefore = (await context.cookies()).map((cookie) => cookie.name).sort();
    await page.reload();
    await expect(listHeading(page)).toBeVisible();
    await expect(page.getByRole('heading', { level: 2, name: HEADING_PENDING, exact: true })).toHaveCount(0);
    await expect(page.locator('.undo-entry')).toHaveCount(0);
    const device = await page.evaluate(async () => ({
      local: Object.entries(window.localStorage).flat(),
      session: Object.entries(window.sessionStorage).flat(),
      databases: (await indexedDB.databases()).map((database) => database.name ?? '(unnamed)'),
    }));
    expect(device).toEqual({ local: [], session: [], databases: [] });
    expect((await context.cookies()).map((cookie) => cookie.name).sort()).toEqual(cookiesBefore);
  });

  test('keyboard only: delete, undo and the focus that follows each step', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee()]);
    await deleteLineButton(page, LABEL_COFFEE).focus();
    await page.keyboard.press('Enter');
    await expect(deleteDialog(page).getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(confirmDeleteButton(page)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(undoButton(page, 'Coffee House')).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(lineOf(page, 'Coffee House')).toBeFocused();
    await expect(undoEntry(page, ID_COFFEE)).toHaveCount(0);
  });
});

// ---------------------------------------------------------------------------------------------
// The gate, the not-found view, failures and hostile text
// ---------------------------------------------------------------------------------------------

test.describe('the gate and the refusals', () => {
  function watchLedger(page: Page): string[] {
    const seen: string[] = [];
    page.on('request', (request) => {
      const pathname = new URL(request.url()).pathname;
      if (pathname.startsWith('/api/ledger')) {
        seen.push(`${request.method()} ${pathname}`);
      }
    });
    return seen;
  }

  test('a signed-out visitor sees the sign-in prompt and no ledger request is sent', async ({ page }) => {
    const seen = watchLedger(page);
    const me = page.waitForResponse((response) => new URL(response.url()).pathname === '/bff/me');
    await page.goto(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
    await me;
    await expect(page.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', /^\/bff\/login\?returnUrl=/);
    await expect(page.locator('li.transaction')).toHaveCount(0);
    expect(seen).toEqual([]);
  });

  test('a member is offered the same controls as an owner', async ({ page, baseURL }) => {
    await stubRole(page, 'member');
    await open(page, baseURL, [coffee()]);
    await expect(addButton(page)).toBeVisible();
    await expect(addButton(page)).toBeEnabled();
    await expect(editButton(page, LABEL_COFFEE)).toBeVisible();
    await expect(editButton(page, LABEL_COFFEE)).toBeEnabled();
    await expect(deleteLineButton(page, LABEL_COFFEE)).toBeVisible();
    await expect(deleteLineButton(page, LABEL_COFFEE)).toBeEnabled();
  });

  test('without the entitlement the page is the denial page, and no ledger request is sent', async ({ page, baseURL }) => {
    const seen = watchLedger(page);
    await stubTransactionsPage(page, [coffee()], { transactions: false });
    await openTransactions(page, requireBase(baseURL), { ready: 'denied' });
    await expect(page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Accounts' })).toHaveCount(0);
    await expect(page.getByText('Coffee House')).toHaveCount(0);
    expect(seen).toEqual([]);
  });

  test('an id that is not a UUID is the not-found view and sends no request, and the view does not echo it', async ({ page, baseURL }) => {
    const seen = watchLedger(page);
    await stubTransactionsPage(page, [coffee()]);
    await openTransactions(page, requireBase(baseURL), { path: '/accounts/not-an-id/transactions', ready: 'not-found' });
    await expect(page.getByRole('heading', { level: 1, name: 'Account not found', exact: true })).toBeFocused();
    await expect(page.getByText('not-an-id')).toHaveCount(0);
    expect(seen).toEqual([]);
  });

  test('an account of another space is the same not-found view as one that does not exist', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 404
    await open(page, baseURL, [coffee()], {
      path: transactionsPathFor(TRANSACTIONS_MISSING_ACCOUNT_ID),
      ready: 'not-found',
    });
    await expect(page.getByText('This account does not exist or is not available to you.')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Back to accounts', exact: true })).toHaveAttribute('href', '/accounts');
    await expect(page.getByText(TRANSACTIONS_MISSING_ACCOUNT_ID)).toHaveCount(0);
    await expect(page.getByRole('button', { name: SUBMIT_ADD, exact: true })).toHaveCount(0);
  });

  test('a failed register read shows one fixed message and no list', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const { transactions } = await stubTransactionsPage(page, [coffee()]);
    transactions.registerOutcome = problem(500, { detail: 'SECRET DETAIL' });
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
    await expect(page.getByRole('alert')).toHaveText(LOAD_FAILED);
    await expect(page.getByText('SECRET DETAIL')).toHaveCount(0);
    await expect(page.locator('li.transaction')).toHaveCount(0);
  });

  test('the account list links to the page, which takes focus', async ({ page, baseURL }) => {
    await stubTransactionsPage(page, [coffee()]);
    await stubRole(page, 'owner');
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto('/accounts');
    await page.getByRole('link', { name: 'Transactions of Everyday', exact: true }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Transactions: Everyday', exact: true })).toBeFocused();
    expect(new URL(page.url()).pathname).toBe(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
    await expect(lineOf(page, 'Coffee House')).toBeVisible();
  });
});

test.describe('text is text, and the page reflows', () => {
  test('a payee and a note with markup and bidi controls are shown as text everywhere', async ({ page, baseURL }) => {
    const dialogs: string[] = [];
    page.on('dialog', (dialog) => {
      dialogs.push(dialog.message());
      void dialog.dismiss();
    });
    const payee = '<img src=x onerror=alert(1)> ‮evil';
    const note = '<b>bold</b> & more';
    const hostile = transaction({ payee, note });
    await open(page, baseURL, [hostile], { clock: true, log: true });
    await expect(page.locator('.transaction-payee bdi')).toHaveText(payee);
    await expect(page.locator('.transaction-note bdi')).toHaveText(note);
    await expect(page.locator('li.transaction b, li.transaction img')).toHaveCount(0);
    const label = `${payee}, 2026-12-05, -4.50 EUR`;
    await deleteLine(page, { id: hostile.id, line: label, entry: payee });
    await expect(page.locator('.undo-panel b, .undo-panel img, .status-message b, .status-message img')).toHaveCount(0);
    await expect(undoEntry(page, hostile.id).locator('bdi').first()).toHaveText(payee);
    await expect(page).toHaveTitle('Transactions – Decisya');
    expect(dialogs).toEqual([]);
  });

  test('an account name with markup and bidi controls is text in the heading and isolated in the move control', async ({ page, baseURL }) => {
    const dialogs: string[] = [];
    page.on('dialog', (dialog) => {
      dialogs.push(dialog.message());
      void dialog.dismiss();
    });
    // U+2069 (pop isolate) and U+202E (right-to-left override) inside markup.
    const pageName = '<i>Main</i>⁩‮<b>Home</b>';
    const otherName = '<b>Trip</b>⁩‮<i>Away</i>';
    await open(page, baseURL, [coffee()], {
      prepare: (_transactions, accounts) => {
        accounts.accounts = [
          account({ id: TRANSACTIONS_STUB_ACCOUNT_ID, name: pageName, currencyLocked: true }),
          { ...travel(), name: otherName },
        ];
      },
    });
    const heading = page.getByRole('heading', { level: 1 });
    await expect(heading).toHaveText(`Transactions: ${pageName}`);
    await expect(page.locator('h1 i, h1 b, main i, main b')).toHaveCount(0);

    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await expect(dialog).toBeVisible();
    // Playwright's Firefox crashes the page when a locator resolves the options of this select
    // (diagnosed for #417 on 2026-12-13), so the options are read through the select element.
    const labels = await dialog
      .getByLabel('Account', { exact: true })
      .evaluate((select) => Array.from((select as HTMLSelectElement).options, (option) => option.textContent ?? ''));
    // Each label: one isolate at the start, the name without its own controls, one pop at the end.
    expect(labels).toEqual([
      '⁨<i>Main</i><b>Home</b>⁩ (EUR), current',
      '⁨<b>Trip</b><i>Away</i>⁩ (JPY)',
    ]);
    for (const label of labels) {
      expect(label.split('⁨')).toHaveLength(2);
      expect(label.split('⁩')).toHaveLength(2);
      expect(label.startsWith('⁨')).toBe(true);
      expect(label).not.toContain('‮');
    }
    await expect(page.locator('h1 i, h1 b, main i, main b, [role="dialog"] i, [role="dialog"] b')).toHaveCount(0);
    await expect(page).toHaveTitle('Transactions – Decisya');
    expect(dialogs).toEqual([]);
  });

  test('the page, the dialogs and the undo panel need no horizontal scrolling at 320 CSS pixels', async ({ page, baseURL }) => {
    await open(page, baseURL, [coffee(), rent()], { clock: true });
    await page.setViewportSize({ width: 320, height: 800 });
    await expect(lineOf(page, 'Coffee House')).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    await addButton(page).click();
    await expect(page.locator('.field-error').first()).toBeVisible();
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await expect(dialog).toBeVisible();
    const box = await dialog.boundingBox();
    expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 1000)).toBeLessThanOrEqual(320);
    await page.keyboard.press('Escape');
    await deleteLine(page, { id: ID_COFFEE, line: LABEL_COFFEE, entry: 'Coffee House' });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    await expect(undoButton(page, 'Coffee House')).toBeVisible();
  });
});

// ---------------------------------------------------------------------------------------------
// #461: categories on the transactions page
// ---------------------------------------------------------------------------------------------

/** "Bills" with "Electricity", and "Transport": the list of the stale-choice table. */
function staleBefore(): CategorySeed[] {
  return [seed(ID_BILLS, 'Bills', [sub(ID_ELECTRICITY, 'Electricity')]), seed(ID_TRANSPORT, 'Transport')];
}

function chosenLine(): ReturnType<typeof transaction> {
  return transaction({ categoryId: ID_BILLS, subcategoryId: ID_ELECTRICITY });
}

async function openWith(
  page: Page,
  baseURL: string | undefined,
  lines: readonly ReturnType<typeof transaction>[],
  categories: readonly CategorySeed[],
  prepare?: (stubs: CategoryStubs) => void,
): Promise<CategoryStubs> {
  const stubs = await stubTransactionsPage(page, lines, { categories });
  prepare?.(stubs);
  await openTransactions(page, requireBase(baseURL));
  return stubs;
}

type CategoryStubs = Awaited<ReturnType<typeof stubTransactionsPage>>;
type Scope = ReturnType<Page['getByRole']>;

function categorySelect(scope: Scope): ReturnType<Page['getByLabel']> {
  return scope.getByLabel('Category', { exact: true });
}
function subcategorySelect(scope: Scope): ReturnType<Page['getByLabel']> {
  return scope.getByLabel('Sub-category', { exact: true });
}

// Options are read through the select element, never with a locator (Firefox crashes on it).
function optionTexts(select: ReturnType<Page['getByLabel']>): Promise<string[]> {
  return select.evaluate((element) =>
    Array.from((element as HTMLSelectElement).options, (option) =>
      (option.textContent ?? '').replace(/[\u2068\u2069]/g, ''),
    ),
  );
}
function chosenText(select: ReturnType<Page['getByLabel']>): Promise<string> {
  return select.evaluate((element) => {
    const control = element as HTMLSelectElement;
    return (control.options[control.selectedIndex]?.textContent ?? '').replace(/[\u2068\u2069]/g, '');
  });
}

async function fillAdd(page: Page): Promise<void> {
  await dateField(page).fill('2026-12-10');
  await page.getByLabel('Spending', { exact: true }).check();
  await page.getByLabel('Amount in EUR', { exact: true }).fill('3.00');
  await page.getByLabel('Payee', { exact: true }).fill('Typed payee');
}

function categoryTextOf(page: Page, payee: string): ReturnType<Page['locator']> {
  return lineOf(page, payee).locator('.transaction-category');
}

test.describe('categories on the lines and in the forms (#461)', () => {
  test('each kind of line: uncategorised, category only, both levels, a moved sub-category, an adjustment', async ({
    page,
    baseURL,
  }) => {
    await openWith(
      page,
      baseURL,
      [
        coffee(),
        coffeeInBills({ id: '00000000-0000-4000-8000-000000000501', payee: 'Grocer' }),
        rentWithWater(),
        // The stored category is stale: the list's parent of the sub-category is shown.
        rentWithWater({ id: '00000000-0000-4000-8000-000000000502', payee: 'Moved', categoryId: ID_TRAVEL_CATEGORY }),
        adjustment(),
      ],
      billsList(),
    );
    await expect(categoryTextOf(page, 'Coffee House')).toHaveText('Uncategorised');
    await expect(categoryTextOf(page, 'Grocer').locator('span')).toHaveText(['Bills']);
    await expect(categoryTextOf(page, 'Landlord').locator('span')).toHaveText(['Bills', 'Water']);
    await expect(categoryTextOf(page, 'Moved').locator('span')).toHaveText(['Bills', 'Water']);
    await expect(categoryTextOf(page, 'Balance adjustment')).toHaveCount(0);
  });

  test('the controls list the choices, preselect none and reset the sub-category', async ({ page, baseURL }) => {
    await openWith(page, baseURL, [], [
      seed(ID_BILLS, 'Bills', [sub(ID_GAS, 'gas'), sub(ID_WATER, 'Water')]),
      seed(ID_TRANSPORT, 'food'),
      seed(ID_TRAVEL_CATEGORY, 'Travel'),
    ]);
    const main = page.getByRole('main');
    expect(await optionTexts(categorySelect(main))).toEqual(['Uncategorised', 'Bills', 'food', 'Travel']);
    expect(await chosenText(categorySelect(main))).toBe('Uncategorised');
    expect(await optionTexts(subcategorySelect(main))).toEqual(['None']);
    await categorySelect(main).selectOption(ID_BILLS);
    expect(await optionTexts(subcategorySelect(main))).toEqual(['None', 'gas', 'Water']);
    expect(await chosenText(subcategorySelect(main))).toBe('None');
    await subcategorySelect(main).selectOption(ID_WATER);
    await categorySelect(main).selectOption(ID_TRAVEL_CATEGORY);
    expect(await optionTexts(subcategorySelect(main))).toEqual(['None']);
    await expect(subcategorySelect(main)).toHaveValue('');
  });

  test('with no category yet the form offers Uncategorised and a link to the categories page', async ({ page, baseURL }) => {
    await openWith(page, baseURL, [], []);
    const main = page.getByRole('main');
    expect(await optionTexts(categorySelect(main))).toEqual(['Uncategorised']);
    await expect(page.getByRole('link', { name: CREATE_CATEGORY_LINK, exact: true })).toHaveAttribute('href', '/categories');
  });

  test('an add and an edit send the choice with the antiforgery header (M461-05 d)', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [coffee()], billsList());
    const main = page.getByRole('main');
    await fillAdd(page);
    await categorySelect(main).selectOption(ID_BILLS);
    await subcategorySelect(main).selectOption(ID_WATER);
    await addButton(page).click();
    await expect(categoryTextOf(page, 'Typed payee').locator('span')).toHaveText(['Bills', 'Water']);
    expect(stubs.transactions.posts[0]).toMatchObject({
      xsrf: true,
      body: { categoryId: ID_BILLS, subcategoryId: ID_WATER },
    });
    // The form starts again with no choice.
    await expect(categorySelect(main)).toHaveValue('');

    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await categorySelect(dialog).selectOption(ID_TRAVEL_CATEGORY);
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.transactions.puts[0]).toMatchObject({
      xsrf: true,
      body: { categoryId: ID_TRAVEL_CATEGORY, subcategoryId: null },
    });
    await expect(categoryTextOf(page, 'Coffee House').locator('span')).toHaveText(['Travel']);
  });

  const stale = [
    { form: 'add', change: '"Bills" was deleted', after: [seed(ID_TRANSPORT, 'Transport')], category: 'Uncategorised', subcategory: 'None' },
    { form: 'edit', change: '"Bills" was deleted', after: [seed(ID_TRANSPORT, 'Transport')], category: 'Uncategorised', subcategory: 'None' },
    {
      form: 'edit',
      change: '"Electricity" was deleted',
      after: [seed(ID_BILLS, 'Bills'), seed(ID_TRANSPORT, 'Transport')],
      category: 'Bills',
      subcategory: 'None',
    },
    {
      form: 'edit',
      change: '"Electricity" was moved to "Transport"',
      after: [seed(ID_BILLS, 'Bills'), seed(ID_TRANSPORT, 'Transport', [sub(ID_ELECTRICITY, 'Electricity')])],
      category: 'Transport',
      subcategory: 'Electricity',
    },
  ] as const;

  for (const row of stale) {
    test(`a stale choice in the ${row.form} form, ${row.change}: the message, the corrected controls, nothing sent again`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
      const stubs = await openWith(page, baseURL, [chosenLine()], staleBefore());
      const refuse = (): ReturnType<typeof problem> => {
        stubs.categories.categories = [...row.after];
        return problem(409, { code: 'ledger.category_unavailable' });
      };
      stubs.transactions.postOutcome = refuse;
      stubs.transactions.putOutcome = refuse;
      let scope: Scope = page.getByRole('main');
      if (row.form === 'add') {
        await fillAdd(page);
        await categorySelect(scope).selectOption(ID_BILLS);
        await subcategorySelect(scope).selectOption(ID_ELECTRICITY);
      } else {
        await editButton(page, LABEL_COFFEE).click();
        scope = editDialog(page);
        await scope.getByLabel('Payee', { exact: true }).fill('Typed payee');
      }
      const reads = stubs.categories.listCount;
      const sends = (): number => stubs.transactions.posts.length + stubs.transactions.puts.length;
      await scope.getByRole('button', { name: row.form === 'add' ? SUBMIT_ADD : SUBMIT_SAVE, exact: true }).click();
      await expect(scope.locator('.field-error')).toHaveText(CATEGORY_STALE);
      await expect(categorySelect(scope)).toBeFocused();
      await expect(categorySelect(scope)).toHaveAttribute('aria-invalid', 'true');
      expect(await chosenText(categorySelect(scope))).toBe(row.category);
      expect(await chosenText(subcategorySelect(scope))).toBe(row.subcategory);
      await expect(scope.getByLabel('Payee', { exact: true })).toHaveValue('Typed payee');
      await expect(page.getByText(WRITE_FAILED)).toHaveCount(0);
      expect(stubs.categories.listCount).toBe(reads + 1);
      expect(sends()).toBe(1);
      // Only the person's own save sends again, and it causes exactly one more read (M461-03 b).
      await scope.getByRole('button', { name: row.form === 'add' ? SUBMIT_ADD : SUBMIT_SAVE, exact: true }).click();
      await expect.poll(sends).toBe(2);
      await expect.poll(() => stubs.categories.listCount).toBe(reads + 2);
    });
  }

  for (const form of ['add', 'edit'] as const) {
    test(`the double failure in the ${form} form: the message, no controls, nothing sent on its own (M461-04 c)`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 409 and 500
      const stubs = await openWith(page, baseURL, [chosenLine()], staleBefore());
      const refuse = (): ReturnType<typeof problem> => {
        stubs.categories.listOutcome = problem(500);
        return problem(409, { code: 'ledger.category_unavailable' });
      };
      stubs.transactions.postOutcome = refuse;
      stubs.transactions.putOutcome = refuse;
      let scope: Scope = page.getByRole('main');
      if (form === 'add') {
        await fillAdd(page);
        await categorySelect(scope).selectOption(ID_TRANSPORT);
      } else {
        await editButton(page, LABEL_COFFEE).click();
        scope = editDialog(page);
        await categorySelect(scope).selectOption(ID_TRANSPORT);
      }
      const submit = scope.getByRole('button', { name: form === 'add' ? SUBMIT_ADD : SUBMIT_SAVE, exact: true });
      await submit.click();
      await expect(scope.getByRole('alert')).toHaveText(CATEGORY_STALE);
      await expect(scope.getByText(CATEGORIES_UNAVAILABLE).first()).toBeVisible();
      await expect(categorySelect(scope)).toHaveCount(0);
      const sent = form === 'add' ? stubs.transactions.posts : stubs.transactions.puts;
      await page.waitForTimeout(300);
      expect(sent).toHaveLength(1);
      await submit.click();
      await expect.poll(() => sent.length).toBe(2);
      const second = sent[1]?.body as Record<string, unknown>;
      if (form === 'add') {
        expect(second).not.toHaveProperty('categoryId');
        expect(second).not.toHaveProperty('subcategoryId');
      } else {
        expect(second).toMatchObject({ categoryId: ID_BILLS, subcategoryId: ID_ELECTRICITY });
      }
    });
  }

  test('with no list: lines say so, an edit sends the stored choice back and an add sends none (M461-04 b)', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 500
    const stubs = await openWith(page, baseURL, [chosenLine()], [], (prepared) => {
      prepared.categories.listOutcome = problem(500);
    });
    await expect(categoryTextOf(page, 'Coffee House')).toHaveText(CATEGORY_NOT_AVAILABLE);
    await expect(page.getByText(CATEGORIES_UNAVAILABLE).first()).toBeVisible();
    await expect(categorySelect(page.getByRole('main'))).toHaveCount(0);
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await expect(dialog.getByText(CATEGORIES_UNAVAILABLE)).toBeVisible();
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('9.00');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.transactions.puts[0]?.body).toMatchObject({ categoryId: ID_BILLS, subcategoryId: ID_ELECTRICITY });
    await fillAdd(page);
    await addButton(page).click();
    await expect.poll(() => stubs.transactions.posts.length).toBe(1);
    expect(stubs.transactions.posts[0]?.body).not.toHaveProperty('categoryId');
    expect(stubs.transactions.posts[0]?.body).not.toHaveProperty('subcategoryId');
  });

  test('a balance adjustment has no category control and its edit sends the five members only (M461-04 d)', async ({
    page,
    baseURL,
  }) => {
    const stubs = await openWith(page, baseURL, [adjustment()], billsList());
    await editButton(page, LABEL_ADJUSTMENT).click();
    const dialog = editAdjustmentDialog(page);
    await expect(categorySelect(dialog)).toHaveCount(0);
    await expect(subcategorySelect(dialog)).toHaveCount(0);
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('300.00');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    // The members of WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS, written out.
    expect(Object.keys(stubs.transactions.adjustmentPuts[0]?.body as object).sort()).toEqual([
      'accountId',
      'amount',
      'date',
      'direction',
      'version',
    ]);
  });
});

test.describe('choosing, changing and keeping a choice (#461)', () => {
  /** Opens the edit dialog of the coffee line, lets the test choose, saves and waits for the close. */
  async function editCoffee(page: Page, choose: (dialog: Scope) => Promise<unknown>): Promise<void> {
    await editButton(page, LABEL_COFFEE).click();
    const dialog = editDialog(page);
    await choose(dialog);
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
  }

  test('a space above the limits offers and assigns every entry', async ({ page, baseURL }) => {
    const categoryId = (index: number): string => `b4000000-0000-4000-8000-${String(index).padStart(12, '0')}`;
    const subcategoryId = (index: number): string => `b5000000-0000-4000-8000-${String(index).padStart(12, '0')}`;
    const many = Array.from({ length: 7 }, (_, index) =>
      seed(
        categoryId(index),
        `Group ${String(index)}`,
        index === 6
          ? Array.from({ length: 8 }, (_unused, inner) => sub(subcategoryId(inner), `Part ${String(inner)}`))
          : [],
      ),
    );
    const stubs = await openWith(page, baseURL, [], many);
    const main = page.getByRole('main');
    expect(await optionTexts(categorySelect(main))).toEqual([
      'Uncategorised',
      ...Array.from({ length: 7 }, (_, index) => `Group ${String(index)}`),
    ]);
    await fillAdd(page);
    await categorySelect(main).selectOption(categoryId(6));
    expect(await optionTexts(subcategorySelect(main))).toEqual([
      'None',
      ...Array.from({ length: 8 }, (_, index) => `Part ${String(index)}`),
    ]);
    await subcategorySelect(main).selectOption(subcategoryId(7));
    await addButton(page).click();
    await expect(categoryTextOf(page, 'Typed payee').locator('span')).toHaveText(['Group 6', 'Part 7']);
    expect(stubs.transactions.posts[0]?.body).toMatchObject({
      categoryId: categoryId(6),
      subcategoryId: subcategoryId(7),
    });
  });

  test('an add with a category only shows the category alone', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [], billsList());
    await fillAdd(page);
    await categorySelect(page.getByRole('main')).selectOption(ID_BILLS);
    await addButton(page).click();
    await expect(categoryTextOf(page, 'Typed payee').locator('span')).toHaveText(['Bills']);
    expect(stubs.transactions.posts[0]?.body).toMatchObject({ categoryId: ID_BILLS });
    expect(stubs.transactions.posts[0]?.body).not.toHaveProperty('subcategoryId');
  });

  test('a person narrows, changes and removes a choice, and sees it on the line', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [coffeeInBills()], billsList());
    const shown = categoryTextOf(page, 'Coffee House');
    const lastPut = (): unknown => stubs.transactions.puts.at(-1)?.body;

    // Category only to both levels.
    await editCoffee(page, (dialog) => subcategorySelect(dialog).selectOption(ID_WATER));
    await expect(shown.locator('span')).toHaveText(['Bills', 'Water']);
    expect(lastPut()).toMatchObject({ categoryId: ID_BILLS, subcategoryId: ID_WATER });

    // Both levels to the category only.
    await editCoffee(page, (dialog) => subcategorySelect(dialog).selectOption({ value: '' }));
    await expect(shown.locator('span')).toHaveText(['Bills']);
    expect(lastPut()).toMatchObject({ categoryId: ID_BILLS, subcategoryId: null });

    // Both levels to another category.
    await editCoffee(page, (dialog) => subcategorySelect(dialog).selectOption(ID_GAS));
    await expect(shown.locator('span')).toHaveText(['Bills', 'gas']);
    await editCoffee(page, (dialog) => categorySelect(dialog).selectOption(ID_TRAVEL_CATEGORY));
    await expect(shown.locator('span')).toHaveText(['Travel']);
    expect(lastPut()).toMatchObject({ categoryId: ID_TRAVEL_CATEGORY, subcategoryId: null });

    // To no choice.
    await editCoffee(page, (dialog) => categorySelect(dialog).selectOption({ value: '' }));
    await expect(shown).toHaveText('Uncategorised');
    expect(lastPut()).toMatchObject({ categoryId: null, subcategoryId: null });
    expect(stubs.transactions.puts).toHaveLength(5);
  });

  test('a member assigns a category to a transaction', async ({ page, baseURL }) => {
    const stubs = await stubTransactionsPage(page, [transaction({ createdBy: 'member' })], {
      categories: billsList(),
      role: 'member',
    });
    await openTransactions(page, requireBase(baseURL));
    await expect(categorySelect(page.getByRole('main'))).toBeVisible();
    await editCoffee(page, async (dialog) => {
      await expect(subcategorySelect(dialog)).toBeVisible();
      await categorySelect(dialog).selectOption(ID_BILLS);
    });
    await expect(categoryTextOf(page, 'Coffee House').locator('span')).toHaveText(['Bills']);
    expect(stubs.transactions.puts[0]?.body).toMatchObject({ categoryId: ID_BILLS, subcategoryId: null });
  });

  test('an income takes the same list', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [], billsList());
    const main = page.getByRole('main');
    const spendingChoices = await optionTexts(categorySelect(main));
    await fillAdd(page);
    await page.getByLabel('Income', { exact: true }).check();
    expect(await optionTexts(categorySelect(main))).toEqual(spendingChoices);
    await categorySelect(main).selectOption(ID_BILLS);
    await addButton(page).click();
    await expect(categoryTextOf(page, 'Typed payee').locator('span')).toHaveText(['Bills']);
    expect(stubs.transactions.posts[0]?.body).toMatchObject({ direction: 'income', categoryId: ID_BILLS });
  });

  test('the choice stays through an amount change and a move to a JPY account', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [coffeeInBills({ subcategoryId: ID_WATER })], billsList());
    await editCoffee(page, (dialog) => dialog.getByLabel('Amount in EUR', { exact: true }).fill('9.00'));
    const changed = editButton(page, 'Coffee House, 2026-12-05, -9.00 EUR');
    await expect(changed).toBeVisible();
    expect(stubs.transactions.puts[0]?.body).toMatchObject({ categoryId: ID_BILLS, subcategoryId: ID_WATER });

    await changed.click();
    const dialog = editDialog(page);
    await dialog.getByLabel('Account', { exact: true }).selectOption(ID_TRAVEL);
    await dialog.getByLabel('Amount in JPY', { exact: true }).fill('9');
    await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.transactions.puts[1]?.body).toMatchObject({
      accountId: ID_TRAVEL,
      categoryId: ID_BILLS,
      subcategoryId: ID_WATER,
    });
  });

  test('undo brings the line back with its category and sub-category', async ({ page, baseURL }) => {
    await stubTransactionsPage(page, [rentWithWater()], { categories: billsList() });
    await openTransactions(page, requireBase(baseURL), { clock: true });
    await deleteLine(page, { id: ID_RENT, line: LABEL_RENT, entry: 'Landlord' });
    await expect(lineOf(page, 'Landlord')).toHaveCount(0);
    await undoButton(page, 'Landlord').click();
    await expect(categoryTextOf(page, 'Landlord').locator('span')).toHaveText(['Bills', 'Water']);
  });

  test('assign and remove a category by keyboard alone', async ({ page, baseURL }) => {
    const stubs = await openWith(page, baseURL, [coffee()], billsList());
    const dialog = editDialog(page);
    /** From the date field: direction, amount, payee, note, category. */
    async function openAndTabToCategory(): Promise<void> {
      await page.keyboard.press('Enter');
      await expect(dialog.getByLabel('Date', { exact: true })).toBeFocused();
      for (let step = 0; step < 5; step += 1) {
        await page.keyboard.press('Tab');
      }
      await expect(categorySelect(dialog)).toBeFocused();
    }
    /** From the sub-category: its star toggle when one is chosen (#463), account, cancel, save. */
    async function tabToSaveAndPress(steps: number): Promise<void> {
      for (let step = 0; step < steps; step += 1) {
        await page.keyboard.press('Tab');
      }
      await expect(dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true })).toBeFocused();
      await page.keyboard.press('Enter');
      await expect(dialog).toHaveCount(0);
    }

    await editButton(page, LABEL_COFFEE).focus();
    await openAndTabToCategory();
    await page.keyboard.press('ArrowDown');
    await expect(categorySelect(dialog)).toHaveValue(ID_BILLS);
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: 'Favourite Bills', exact: true })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(subcategorySelect(dialog)).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await expect(subcategorySelect(dialog)).toHaveValue(ID_WATER);
    await tabToSaveAndPress(4);
    await expect(categoryTextOf(page, 'Coffee House').locator('span')).toHaveText(['Bills', 'Water']);
    expect(stubs.transactions.puts[0]?.body).toMatchObject({ categoryId: ID_BILLS, subcategoryId: ID_WATER });

    await expect(editButton(page, LABEL_COFFEE)).toBeFocused();
    await openAndTabToCategory();
    await page.keyboard.press('ArrowUp');
    await expect(categorySelect(dialog)).toHaveValue('');
    await expect(subcategorySelect(dialog)).toHaveValue('');
    await page.keyboard.press('Tab');
    await expect(subcategorySelect(dialog)).toBeFocused();
    await tabToSaveAndPress(3);
    await expect(categoryTextOf(page, 'Coffee House')).toHaveText('Uncategorised');
    expect(stubs.transactions.puts[1]?.body).toMatchObject({ categoryId: null, subcategoryId: null });
  });
});

test.describe('the category list is never read in a loop (M461-03 b)', () => {
  test('two lines with unknown ids cause one more read, not one per line', async ({ page, baseURL }) => {
    const stubs = await openWith(
      page,
      baseURL,
      [
        transaction({ categoryId: ID_UNKNOWN }),
        transaction({
          id: '00000000-0000-4000-8000-000000000701',
          payee: 'Grocer',
          categoryId: ID_BILLS,
          subcategoryId: ID_UNKNOWN,
        }),
      ],
      billsList(),
    );
    await expect.poll(() => stubs.categories.listCount).toBe(2);
    await editButton(page, LABEL_COFFEE).click();
    await expect(editDialog(page).getByLabel('Date', { exact: true })).toBeFocused();
    await page.waitForTimeout(300);
    expect(stubs.categories.listCount).toBe(2);
  });


  for (const missing of ['category', 'sub-category'] as const) {
    test(`a line with a ${missing} the list does not hold: one more read and no third`, async ({ page, baseURL }) => {
      const line =
        missing === 'category'
          ? transaction({ categoryId: ID_UNKNOWN })
          : transaction({ categoryId: ID_BILLS, subcategoryId: ID_UNKNOWN });
      const stubs = await openWith(page, baseURL, [line], billsList());
      await expect.poll(() => stubs.categories.listCount).toBe(2);
      await expect(categoryTextOf(page, 'Coffee House')).toHaveText(missing === 'category' ? 'Uncategorised' : 'Bills');
      // One more render and a focus move, then the count.
      await editButton(page, LABEL_COFFEE).click();
      await expect(editDialog(page).getByLabel('Date', { exact: true })).toBeFocused();
      expect(stubs.categories.listCount).toBe(2);
    });
  }

  for (const status of [429, 500] as const) {
    test(`a ${String(status)} of the list: one read per load and no retry`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed answer
      const stubs = await openWith(page, baseURL, [chosenLine()], [], (prepared) => {
        prepared.categories.listOutcome = problem(status);
      });
      await expect(page.getByText(CATEGORIES_UNAVAILABLE).first()).toBeVisible();
      await editButton(page, LABEL_COFFEE).click();
      await expect(editDialog(page).getByLabel('Date', { exact: true })).toBeFocused();
      await page.waitForTimeout(300);
      expect(stubs.categories.listCount).toBe(1);
    });
  }

  test('"Show more" bringing such a line reads exactly once more', async ({ page, baseURL }) => {
    const lines = Array.from({ length: 12 }, (_, index) =>
      transaction({
        id: `00000000-0000-4000-8000-0000000006${String(index).padStart(2, '0')}`,
        payee: `Shop ${String(index + 1).padStart(2, '0')}`,
        categoryId: index === 10 ? ID_UNKNOWN : null,
      }),
    );
    const stubs = await openWith(page, baseURL, lines, billsList());
    await expect.poll(() => stubs.categories.listCount).toBe(2);
    await page.getByLabel('Lines per page', { exact: true }).selectOption('10');
    await expect(page.locator('li.transaction')).toHaveCount(10);
    await expect.poll(() => stubs.categories.listCount).toBe(3);
    await page.getByRole('button', { name: 'Show more', exact: true }).click();
    await expect(lineOf(page, 'Shop 11')).toBeFocused();
    await expect.poll(() => stubs.categories.listCount).toBe(4);
    await page.waitForTimeout(300);
    expect(stubs.categories.listCount).toBe(4);
  });

  const reloads = [
    { name: 'a choice the held list does not hold yet', latest: ID_TRANSPORT, listed: true, reads: 1, shown: 'Transport' },
    { name: 'a choice that is still missing', latest: ID_UNKNOWN, listed: false, reads: 1, shown: 'Uncategorised' },
    { name: 'a choice the held list holds', latest: ID_BILLS, listed: false, reads: 0, shown: 'Bills' },
  ] as const;

  for (const reload of reloads) {
    test(`"reload latest" with ${reload.name} (S461-02)`, async ({ page, baseURL, monitor }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
      const stubs = await openWith(page, baseURL, [coffee()], [seed(ID_BILLS, 'Bills')]);
      stubs.transactions.putOutcome = () => problem(409, { code: 'ledger.transaction_changed' });
      await editButton(page, LABEL_COFFEE).click();
      const dialog = editDialog(page);
      await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
      await expect(dialog.getByRole('alert')).toHaveText(CHANGED);
      // Another member assigns a category meanwhile.
      stubs.transactions.putOutcome = null;
      stubs.transactions.lines[0] = transaction({ version: '2', categoryId: reload.latest });
      if (reload.listed) {
        stubs.categories.categories = [seed(ID_BILLS, 'Bills'), seed(ID_TRANSPORT, 'Transport')];
      }
      const reads = stubs.categories.listCount;
      await dialog.getByRole('button', { name: 'Reload the latest version', exact: true }).click();
      await expect(dialog.getByLabel('Date', { exact: true })).toBeFocused();
      expect(await chosenText(categorySelect(dialog))).toBe(reload.shown);
      await page.waitForTimeout(300);
      expect(stubs.categories.listCount).toBe(reads + reload.reads);
      await dialog.getByRole('button', { name: SUBMIT_SAVE, exact: true }).click();
      await expect(dialog).toHaveCount(0);
      expect(stubs.transactions.puts.at(-1)?.body).toMatchObject({
        version: '2',
        categoryId: reload.latest === ID_UNKNOWN ? null : reload.latest,
      });
    });
  }
});
