import type { Page } from '@playwright/test';
import type { WireAccount, WireMoney } from '../src/api/ledger';
import {
  FIELD_AMOUNT_NOT_A_NUMBER,
  FIELD_AMOUNT_TOO_LARGE,
  FIELD_DATE_FORMAT,
  FIELD_DATE_NEEDED,
  SESSION_ENDED,
  TOO_MANY_REQUESTS,
  decimalsText,
} from '../src/shared/messages';
import {
  ACCOUNT_GONE,
  BALANCE_CHANGED,
  BALANCE_OUT_OF_RANGE,
  CURRENCY_MISMATCH,
  FIELD_BALANCE_EMPTY,
  FIELD_METHOD_MISSING,
  INVALID,
  KIND_CHANGED,
  LABEL_OPENING_DATE,
  LEGEND_METHOD,
  OPENING_HAS_TRANSACTIONS_REASON,
  OPENING_HAS_TRANSACTIONS_REFUSED,
  OPENING_OWNER_ONLY_REASON,
  SAME_BALANCE,
  UNCHANGED,
  UNDO_PENDING_NOTE,
  WRITE_FAILED,
  WRITE_FORBIDDEN,
  adjustmentTooLarge,
  methodOpeningEffect,
  moveSentence,
  openingDateTooFar,
  previewMessage,
} from '../src/transactions/messages';
import { TRANSACTIONS_STUB_ACCOUNT_ID } from './audited-pages';
import { expect, test } from './fixtures';
import { ID_TRAVEL, account, type LedgerStub, type RoleStub } from './ledger-stubs';
import { signIn } from './support';
import {
  CLOCK_PREFILL_DATE,
  COFFEE_ENTRY,
  EMPTY_BALANCE,
  ID_ADJUSTMENT,
  ID_ADJUSTMENT_TWO,
  LABEL_ADJUSTMENT,
  LABEL_ADJUSTMENT_TWO,
  LABEL_COFFEE,
  adjustment,
  adjustmentTwo,
  announcements,
  coffee,
  deleteDialog,
  deleteLine,
  deleteLineButton,
  editAdjustmentDialog,
  editButton,
  editDialog,
  emptyAccount,
  installAnnouncementLog,
  linkOpeningCorrection,
  methodAdjustment,
  methodOpening,
  newBalanceField,
  oldEntry,
  openSetBalance,
  openTransactions,
  problem,
  rent,
  salary,
  setBalanceButton,
  setBalanceDialog,
  stubTransactionsPage,
  submitSetBalance,
  transaction,
  transactionsPathFor,
  undoButton,
  undoEntry,
  type OpenOptions,
  type TransactionStub,
} from './transaction-stubs';

// #394: the set-balance dialog on the transactions page. Stubbed API answers, in both browsers, with
// the page clock where a date or a countdown is asserted (G1 Stories 1 to 4, 6 and 7). The real stack
// is the journey's job (transactions-journey.spec.ts). Never resolve an <option> with a locator
// here: Playwright's Firefox crashes the page on it (see transactions.spec.ts); selectOption is fine.

function requireBase(baseURL: string | undefined): string {
  if (baseURL === undefined) {
    throw new Error('The Playwright config must set baseURL.');
  }
  return baseURL;
}

function escapeRegex(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

interface Stubs {
  readonly transactions: TransactionStub;
  readonly accounts: LedgerStub;
}

interface Options extends OpenOptions {
  /** The caller's own role; the default is the owner. */
  readonly role?: RoleStub;
  readonly account?: WireAccount;
  readonly balance?: WireMoney;
  /** Record every message added to a polite region. */
  readonly log?: boolean;
  readonly prepare?: (stubs: Stubs) => void;
}

/** The register of #417's page: four lines, the server's balance 1,250.00 EUR. */
function lines(): ReturnType<typeof transaction>[] {
  return [coffee(), rent(), salary(), oldEntry()];
}

async function open(
  page: Page,
  baseURL: string | undefined,
  register: readonly ReturnType<typeof transaction>[],
  options: Options = {},
): Promise<Stubs> {
  const base = requireBase(baseURL);
  if (options.log === true) {
    await installAnnouncementLog(page);
  }
  const stubs = await stubTransactionsPage(page, register, {
    role: options.role ?? 'owner',
    ...(options.account === undefined ? {} : { account: options.account }),
    ...(options.balance === undefined ? {} : { balance: options.balance }),
  });
  options.prepare?.(stubs);
  await openTransactions(page, base, options);
  return stubs;
}

/** An account with no transaction in the given currency, its opening balance and balance both 0. */
function emptyIn(code: string, openingDate: string | null = '2026-12-01'): WireAccount {
  return account({
    id: TRANSACTIONS_STUB_ACCOUNT_ID,
    name: 'Everyday',
    currency: code,
    openingBalance: { amountMinor: 0, currency: code },
    openingDate,
    balance: { amountMinor: 0, currency: code },
    currencyLocked: false,
  });
}

/** An account with no transaction, an opening balance and a stored opening date (Story 4). */
function savings(minor: number): WireAccount {
  return account({
    id: TRANSACTIONS_STUB_ACCOUNT_ID,
    name: 'Everyday',
    openingBalance: { amountMinor: minor, currency: 'EUR' },
    openingDate: '2026-12-01',
    balance: { amountMinor: minor, currency: 'EUR' },
    currencyLocked: false,
  });
}

function eur(minor: number): WireMoney {
  return { amountMinor: minor, currency: 'EUR' };
}

function fieldErrors(page: Page): ReturnType<Page['locator']> {
  return setBalanceDialog(page).locator('.field-error');
}

// ---------------------------------------------------------------------------------------------
// Story 1: open the dialog and see the current balance
// ---------------------------------------------------------------------------------------------

test.describe('Story 1: the dialog opens from the page of its account', () => {
  test('names the account, shows the server balance as text, offers no currency and no chosen method, and focuses the first control', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, lines());
    await expect(setBalanceButton(page)).toBeVisible();
    const dialog = await openSetBalance(page);
    await expect(dialog.getByRole('heading', { level: 2, name: 'Set the balance of Everyday', exact: true })).toBeVisible();
    await expect(dialog.getByText('Current balance: 1,250.00 EUR')).toBeVisible();
    await expect(dialog).toHaveAccessibleDescription(/^Current balance: 1,250\.00 EUR$/);
    // The one text input is the new balance: no currency control, no date field, no pending-undo note.
    await expect(dialog.locator('input:not([type="radio"])')).toHaveCount(1);
    await expect(dialog.getByLabel('Currency')).toHaveCount(0);
    await expect(dialog.getByText(UNDO_PENDING_NOTE)).toHaveCount(0);
    await expect(newBalanceField(page)).toBeFocused();
    await expect(dialog.getByRole('group', { name: LEGEND_METHOD, exact: true })).toBeVisible();
    await expect(methodAdjustment(page)).not.toBeChecked();
    await expect(methodOpening(page)).not.toBeChecked();
    await expect(page).toHaveTitle('Transactions – Decisya');
  });

  for (const how of ['Escape', 'Cancel'] as const) {
    test(`${how} sends nothing, changes nothing and returns focus to the control`, async ({ page, baseURL }) => {
      const { transactions, accounts } = await open(page, baseURL, lines());
      const reads = transactions.registerRequests.length;
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      if (how === 'Escape') {
        await page.keyboard.press('Escape');
      } else {
        await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
      }
      await expect(dialog).toHaveCount(0);
      await expect(setBalanceButton(page)).toBeFocused();
      expect(transactions.adjustments).toHaveLength(0);
      expect(accounts.corrections).toHaveLength(0);
      expect(transactions.registerRequests).toHaveLength(reads);
      await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,250.00 EUR');
    });
  }

  for (const role of ['owner', 'member'] as const) {
    test(`the control is offered to a ${role}, and the dialog opens`, async ({ page, baseURL }) => {
      await open(page, baseURL, lines(), { role });
      await expect(setBalanceButton(page)).toBeEnabled();
      const dialog = await openSetBalance(page);
      await expect(methodAdjustment(page)).toBeEnabled();
      await expect(dialog).toBeVisible();
    });
  }

  test('each control names its own account', async ({ page, baseURL }) => {
    await open(page, baseURL, lines(), {
      prepare: (stubs) => {
        stubs.accounts.accounts[0] = account({ id: TRANSACTIONS_STUB_ACCOUNT_ID, name: 'Joint', currencyLocked: true });
      },
    });
    await expect(setBalanceButton(page, 'Joint')).toBeVisible();
    await expect(setBalanceButton(page, 'Everyday')).toHaveCount(0);
  });

  test('the denial page has no control and no ledger request is sent', async ({ page, baseURL }) => {
    const seen: string[] = [];
    page.on('request', (request) => {
      const pathname = new URL(request.url()).pathname;
      if (pathname.startsWith('/api/ledger')) {
        seen.push(`${request.method()} ${pathname}`);
      }
    });
    await stubTransactionsPage(page, lines(), { transactions: false, role: 'owner' });
    await openTransactions(page, requireBase(baseURL), { ready: 'denied' });
    await expect(setBalanceButton(page)).toHaveCount(0);
    expect(seen).toEqual([]);
  });

  for (const status of [403, 429, 500] as const) {
    test(`a register that did not load (${String(status)}) shows its fixed message and no control`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed answer
      const { transactions } = await stubTransactionsPage(page, lines(), { role: 'owner' });
      transactions.registerOutcome = problem(status);
      await signIn(page, requireBase(baseURL), 'dev-alice');
      await page.goto(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
      await expect(page.getByRole('alert')).toBeVisible();
      await expect(setBalanceButton(page)).toHaveCount(0);
    });
  }

  test('an account that is not found has no control', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 404
    const { transactions } = await stubTransactionsPage(page, lines(), { role: 'owner' });
    transactions.registerOutcome = problem(404);
    await signIn(page, requireBase(baseURL), 'dev-alice');
    await page.goto(transactionsPathFor(TRANSACTIONS_STUB_ACCOUNT_ID));
    await expect(page.getByRole('heading', { level: 1, name: 'Account not found', exact: true })).toBeVisible();
    await expect(setBalanceButton(page)).toHaveCount(0);
  });

  test('shows the server balance, which leaves out a deletion in its undo window, and warns that undoing it changes the balance', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, lines(), { clock: true });
    await deleteLine(page, COFFEE_ENTRY);
    const dialog = await openSetBalance(page);
    // The register read after the delete says 1,254.50 EUR; the screen computes no balance of its own.
    await expect(dialog.getByText('Current balance: 1,254.50 EUR')).toBeVisible();
    await expect(dialog.getByText(UNDO_PENDING_NOTE)).toBeVisible();
  });
});

// ---------------------------------------------------------------------------------------------
// Story 2: the new balance, converted with the currency's own exponent and checked before sending
// ---------------------------------------------------------------------------------------------

test.describe('Story 2: the typed balance', () => {
  const conversions: readonly (readonly [string, string, number])[] = [
    ['EUR', '1200.00', 120000],
    ['EUR', '1200', 120000],
    ['JPY', '5000', 5000],
    ['KWD', '12.345', 12345],
    ['EUR', '-45.50', -4550],
  ];

  for (const [code, typed, minor] of conversions) {
    test(`${code} ${typed} is ${String(minor)} minor units in the request`, async ({ page, baseURL }) => {
      const { transactions } = await open(page, baseURL, [], {
        account: emptyIn(code),
        balance: { amountMinor: 0, currency: code },
      });
      await openSetBalance(page);
      await newBalanceField(page, code).fill(typed);
      await methodAdjustment(page).check();
      await submitSetBalance(page).click();
      await expect.poll(() => transactions.adjustments.length).toBe(1);
      expect(transactions.adjustments[0]?.body).toEqual({
        newBalance: { amountMinor: minor, currency: code },
        expectedBalance: { amountMinor: 0, currency: code },
      });
    });
  }

  interface ErrorCase {
    readonly name: string;
    readonly balance: string;
    readonly message: string;
    /** The control that holds focus afterwards. */
    readonly field: 'method' | 'balance' | 'date';
    readonly method?: 'adjustment' | 'opening';
    readonly date?: string;
    readonly noDate?: boolean;
  }
  const cases: readonly ErrorCase[] = [
    { name: 'no method chosen', balance: '1500.00', message: FIELD_METHOD_MISSING, field: 'method' },
    { name: 'an empty new balance', balance: '', method: 'adjustment', message: FIELD_BALANCE_EMPTY, field: 'balance' },
    { name: 'text that is not a number', balance: 'abc', method: 'adjustment', message: FIELD_AMOUNT_NOT_A_NUMBER, field: 'balance' },
    { name: 'an exponent form', balance: '12.5e3', method: 'adjustment', message: FIELD_AMOUNT_NOT_A_NUMBER, field: 'balance' },
    { name: 'more decimals than EUR allows', balance: '12.505', method: 'adjustment', message: decimalsText('EUR', 2), field: 'balance' },
    {
      name: 'a balance beyond the range',
      balance: '90071992547409.92',
      method: 'adjustment',
      message: FIELD_AMOUNT_TOO_LARGE,
      field: 'balance',
    },
    { name: 'a balance equal to the current one', balance: '1250.00', method: 'adjustment', message: SAME_BALANCE, field: 'balance' },
    {
      name: 'method 2 without an opening date and an empty date',
      balance: '5.00',
      method: 'opening',
      date: '',
      noDate: true,
      message: FIELD_DATE_NEEDED,
      field: 'date',
    },
    {
      name: 'method 2 without an opening date and a date that is not a calendar date',
      balance: '5.00',
      method: 'opening',
      date: '2026-02-30',
      noDate: true,
      message: FIELD_DATE_FORMAT,
      field: 'date',
    },
  ];

  for (const entry of cases) {
    test(`${entry.name}: the error is next to its field, the field is marked and linked, and nothing is sent`, async ({
      page,
      baseURL,
    }) => {
      const stubs =
        entry.noDate === true
          ? await open(page, baseURL, [], { account: emptyAccount(null), balance: EMPTY_BALANCE })
          : await open(page, baseURL, lines());
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill(entry.balance);
      if (entry.method === 'adjustment') {
        await methodAdjustment(page).check();
      } else if (entry.method === 'opening') {
        await methodOpening(page).check();
        if (entry.date !== undefined) {
          await dialog.getByLabel(LABEL_OPENING_DATE, { exact: true }).fill(entry.date);
        }
      }
      await submitSetBalance(page).click();
      await expect(fieldErrors(page).filter({ hasText: entry.message })).toBeVisible();
      const pattern = new RegExp(escapeRegex(entry.message));
      if (entry.field === 'method') {
        await expect(methodAdjustment(page)).toBeFocused();
        await expect(dialog.getByRole('group', { name: LEGEND_METHOD, exact: true })).toHaveAccessibleDescription(pattern);
      } else if (entry.field === 'date') {
        const date = dialog.getByLabel(LABEL_OPENING_DATE, { exact: true });
        await expect(date).toBeFocused();
        await expect(date).toHaveAttribute('aria-invalid', 'true');
        await expect(date).toHaveAccessibleDescription(pattern);
      } else {
        await expect(newBalanceField(page)).toBeFocused();
        await expect(newBalanceField(page)).toHaveAttribute('aria-invalid', 'true');
        await expect(newBalanceField(page)).toHaveAccessibleDescription(pattern);
      }
      expect(stubs.transactions.adjustments).toHaveLength(0);
      expect(stubs.accounts.corrections).toHaveLength(0);
      await expect(dialog).toBeVisible();
    });
  }

  for (const [typed, minor] of [
    ['90071992547409.91', 9007199254740991],
    ['-90071992547409.91', -9007199254740991],
  ] as const) {
    test(`the balance limit ${typed} is accepted by the screen: the request is sent`, async ({ page, baseURL }) => {
      const stubs = await open(page, baseURL, [], { account: emptyIn('EUR'), balance: EMPTY_BALANCE });
      linkOpeningCorrection(stubs);
      await openSetBalance(page);
      await newBalanceField(page).fill(typed);
      await methodOpening(page).check();
      await submitSetBalance(page).click();
      await expect.poll(() => stubs.accounts.corrections.length).toBe(1);
      expect(stubs.accounts.corrections[0]?.body).toMatchObject({ openingBalance: { amountMinor: minor, currency: 'EUR' } });
    });
  }

  test('shows the difference exactly as text in a live region that is mounted first, and recomputes it', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, [], { log: true, account: emptyIn('EUR'), balance: eur(95450) });
    const dialog = await openSetBalance(page);
    const region = dialog.getByRole('status');
    await expect(region).toHaveText('');
    await newBalanceField(page).fill('1200.00');
    await methodAdjustment(page).check();
    await expect(region).toHaveText(previewMessage('income', '245.50 EUR', '1,200.00 EUR'));
    await expect.poll(() => announcements(page)).toContain(previewMessage('income', '245.50 EUR', '1,200.00 EUR'));
    await newBalanceField(page).fill('500.00');
    await expect(region).toHaveText(previewMessage('spending', '454.50 EUR', '500.00 EUR'));
    await expect.poll(() => announcements(page)).toContain(previewMessage('spending', '454.50 EUR', '500.00 EUR'));
    // Nothing is said when the balance is the current one, or when method 2 is chosen.
    await newBalanceField(page).fill('954.50');
    await expect(region).toHaveText('');
  });

  test('refuses a difference too large for one adjustment before sending, and names the other method when it is on offer', async ({
    page,
    baseURL,
  }) => {
    const stubs = await open(page, baseURL, [], {
      account: emptyIn('EUR'),
      balance: eur(-9007199254740991),
    });
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('90071992547409.91');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(fieldErrors(page).filter({ hasText: adjustmentTooLarge(true) })).toBeVisible();
    await expect(dialog.getByText('Change the opening balance', { exact: false }).first()).toBeVisible();
    expect(stubs.transactions.adjustments).toHaveLength(0);
  });

  test('says the same words for a server refusal of the difference', async ({ page, baseURL, monitor }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
    await open(page, baseURL, lines(), {
      prepare: (stubs) => {
        stubs.transactions.adjustOutcome = () => problem(409, { code: 'ledger.adjustment_out_of_range' });
      },
    });
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    // The default page account holds transactions, so method 2 is not on offer: the plain sentence.
    await expect(fieldErrors(page).filter({ hasText: adjustmentTooLarge(false) })).toBeVisible();
    await expect(newBalanceField(page)).toBeFocused();
  });
});

// ---------------------------------------------------------------------------------------------
// Story 3: method 1, the adjustment
// ---------------------------------------------------------------------------------------------

test.describe('Story 3: an adjustment transaction for the difference', () => {
  test('raises the balance by an income: the exact request, the new line as text, the status and the focus', async ({
    page,
    baseURL,
  }) => {
    const { transactions } = await open(page, baseURL, lines());
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.adjustments).toHaveLength(1);
    expect(transactions.adjustments[0]).toEqual({
      accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
      body: { newBalance: eur(150000), expectedBalance: eur(125000) },
      xsrf: true,
    });
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,500.00 EUR');
    await expect(page.locator('.status-message').filter({ hasText: 'Balance set to' })).toHaveText(
      'Balance set to 1,500.00 EUR.',
    );
    // The line reads as an ordinary line does, in the same order, with the words in the payee's place.
    const first = page.locator('li.transaction').first();
    await expect(first.locator('p')).toHaveText([
      '2026-12-13',
      'Balance adjustment',
      'Income +250.00 EUR',
      'Balance after: 1,500.00 EUR',
    ]);
    await expect(first).toBeFocused();
    await expect(first.locator('bdi')).toHaveCount(0);
  });

  test('lowers the balance by a spending, and a negative new balance is allowed', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [], { account: emptyIn('EUR'), balance: eur(95450) });
    await openSetBalance(page);
    await newBalanceField(page).fill('-45.50');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(page.locator('.current-balance')).toHaveText('Current balance: -45.50 EUR');
    expect(transactions.adjustments[0]?.body).toEqual({ newBalance: eur(-4550), expectedBalance: eur(95450) });
    await expect(page.locator('li.transaction').first().locator('p')).toHaveText([
      '2026-12-13',
      'Balance adjustment',
      'Spending -1,000.00 EUR',
      'Balance after: -45.50 EUR',
    ]);
  });

  test('a second activation while the first request is pending sends no second request', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, lines(), {
      prepare: (stubs) => {
        stubs.transactions.adjustDelayMs = 700; // the first request is still pending when the next keys arrive
      },
    });
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    const submit = submitSetBalance(page);
    await submit.click();
    await expect.poll(() => transactions.adjustments.length).toBe(1);
    await expect(submit).toHaveAttribute('aria-disabled', 'true');
    await submit.press('Enter');
    await submit.press('Space');
    await expect(setBalanceDialog(page)).toHaveCount(0);
    expect(transactions.adjustments).toHaveLength(1);
  });

  test('an adjustment can be edited, with no payee and no note, and keeps its kind', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, [adjustment(), coffee()]);
    await editButton(page, LABEL_ADJUSTMENT).click();
    const dialog = editAdjustmentDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole('heading', { level: 2, name: 'Edit balance adjustment', exact: true })).toBeVisible();
    await expect(dialog.getByLabel('Date', { exact: true })).toBeFocused();
    await expect(dialog.getByLabel('Income', { exact: true })).toBeChecked();
    await expect(dialog.getByLabel('Amount in EUR', { exact: true })).toHaveValue('245.50');
    await expect(dialog.getByLabel('Account', { exact: true })).toBeVisible();
    await expect(dialog.getByLabel('Payee', { exact: true })).toHaveCount(0);
    await expect(dialog.getByLabel('Note (optional)', { exact: true })).toHaveCount(0);
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('300.00');
    await dialog.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.puts).toHaveLength(0);
    expect(transactions.adjustmentPuts).toHaveLength(1);
    expect(transactions.adjustmentPuts[0]).toEqual({
      id: ID_ADJUSTMENT,
      xsrf: true,
      body: {
        version: '1',
        accountId: TRANSACTIONS_STUB_ACCOUNT_ID,
        date: '2026-12-13',
        direction: 'income',
        amount: { amountMinor: 30000, currency: 'EUR' },
      },
    });
    const line = page.locator('li.transaction').filter({ hasText: 'Balance adjustment' });
    await expect(line).toContainText('Income +300.00 EUR');
    await expect(editButton(page, 'Balance adjustment, 2026-12-13, +300.00 EUR')).toBeFocused();
  });

  test('a move of an adjustment to another currency says so and re-enters the amount; it stays an adjustment', async ({
    page,
    baseURL,
  }) => {
    const { transactions } = await open(page, baseURL, [adjustment(), coffee()]);
    await editButton(page, LABEL_ADJUSTMENT).click();
    const dialog = editAdjustmentDialog(page);
    await dialog.getByLabel('Account', { exact: true }).selectOption(ID_TRAVEL);
    await expect(dialog.getByText(moveSentence('JPY', '245.50', 'EUR'))).toBeVisible();
    await dialog.getByLabel('Amount in JPY', { exact: true }).fill('300');
    await dialog.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.adjustmentPuts[0]?.body).toMatchObject({
      accountId: ID_TRAVEL,
      amount: { amountMinor: 300, currency: 'JPY' },
    });
    await expect(page.locator('li.transaction').filter({ hasText: 'Balance adjustment' })).toHaveCount(0);
    await expect(page.locator('.status-message').filter({ hasText: 'Moved to' })).toHaveText('Moved to Travel.');
  });

  test('the edit of an adjustment checks the amount with the account rules and sends nothing when wrong', async ({
    page,
    baseURL,
  }) => {
    const { transactions } = await open(page, baseURL, [adjustment()]);
    await editButton(page, LABEL_ADJUSTMENT).click();
    const dialog = editAdjustmentDialog(page);
    await dialog.getByLabel('Amount in EUR', { exact: true }).fill('-5');
    await dialog.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(dialog.locator('.field-error')).toHaveCount(1);
    await expect(dialog.getByLabel('Amount in EUR', { exact: true })).toBeFocused();
    expect(transactions.adjustmentPuts).toHaveLength(0);
  });

  for (const [route, label] of [
    ['the adjustment edit', 'adjustment'],
    ['the ordinary edit', 'ordinary'],
  ] as const) {
    test(`${route} on the other kind says the transaction changed, reloads the list and changes nothing`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
      const mismatch = (): ReturnType<typeof problem> => problem(409, { code: 'ledger.transaction_kind_mismatch' });
      const { transactions } = await open(page, baseURL, [adjustment(), coffee()], {
        prepare: (stubs) => {
          if (label === 'adjustment') {
            stubs.transactions.adjustPutOutcome = mismatch;
          } else {
            stubs.transactions.putOutcome = mismatch;
          }
        },
      });
      const reads = transactions.registerRequests.length;
      await editButton(page, label === 'adjustment' ? LABEL_ADJUSTMENT : LABEL_COFFEE).click();
      const dialog = label === 'adjustment' ? editAdjustmentDialog(page) : editDialog(page);
      await dialog.getByRole('button', { name: 'Save', exact: true }).click();
      await expect(dialog).toHaveCount(0);
      await expect(page.getByRole('alert')).toHaveText(KIND_CHANGED);
      await expect.poll(() => transactions.registerRequests.length).toBeGreaterThan(reads);
    });
  }

  test('the delete dialog, the undo panel and the announcements name an adjustment in text, with no payee', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, [adjustment(), coffee()], { clock: true, log: true });
    await deleteLineButton(page, LABEL_ADJUSTMENT).click();
    const dialog = deleteDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveAccessibleDescription(/^2026-12-13, Balance adjustment, \+245\.50 EUR\. /);
    await expect(dialog.locator('bdi')).toHaveCount(0);
    await page.keyboard.press('Escape');
    await deleteLine(page, { id: ID_ADJUSTMENT, line: LABEL_ADJUSTMENT, entry: 'Balance adjustment' });
    await expect(undoEntry(page, ID_ADJUSTMENT).locator('.undo-subject')).toHaveText(
      'Balance adjustment, 2026-12-13, +245.50 EUR',
    );
    await expect.poll(() => announcements(page)).toEqual([
      'Transaction deleted: Balance adjustment. You can undo it for 1 minute.',
    ]);
    await undoButton(page, 'Balance adjustment').click();
    await expect(page.locator('li.transaction').filter({ hasText: 'Balance adjustment' })).toBeVisible();
    await expect.poll(() => announcements(page)).toEqual([
      'Transaction deleted: Balance adjustment. You can undo it for 1 minute.',
      'Transaction restored: Balance adjustment.',
    ]);
  });

  test('two deleted adjustments are told apart by date and amount', async ({ page, baseURL }) => {
    await open(page, baseURL, [adjustment(), adjustmentTwo(), coffee()], { clock: true });
    await deleteLine(page, { id: ID_ADJUSTMENT, line: LABEL_ADJUSTMENT, entry: 'Balance adjustment' });
    await deleteLine(page, {
      id: ID_ADJUSTMENT_TWO,
      line: LABEL_ADJUSTMENT_TWO,
      entry: LABEL_ADJUSTMENT_TWO,
    });
    await expect(undoButton(page, LABEL_ADJUSTMENT)).toBeVisible();
    await expect(undoButton(page, LABEL_ADJUSTMENT_TWO)).toBeVisible();
    await expect(page.locator('.undo-entry')).toHaveCount(2);
  });

  test('an ordinary payee typed "Balance adjustment" stays an ordinary line: the kind decides, never the words (O-1)', async ({
    page,
    baseURL,
  }) => {
    const typed = transaction({ payee: 'Balance adjustment' });
    const { transactions } = await open(page, baseURL, [typed]);
    await editButton(page, 'Balance adjustment, 2026-12-05, -4.50 EUR').click();
    // The ordinary form: the heading and the fields of an ordinary transaction, payee included.
    const dialog = editDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog.getByLabel('Payee', { exact: true })).toHaveValue('Balance adjustment');
    await expect(editAdjustmentDialog(page)).toHaveCount(0);
    await dialog.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.puts).toHaveLength(1);
    expect(transactions.adjustmentPuts).toHaveLength(0);
  });

  test('a member sets a balance as the owner does', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, lines(), { role: 'member' });
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(setBalanceDialog(page)).toHaveCount(0);
    expect(transactions.adjustments).toHaveLength(1);
    expect(transactions.adjustments[0]?.xsrf).toBe(true);
  });
});

// ---------------------------------------------------------------------------------------------
// Story 4: method 2, the opening balance
// ---------------------------------------------------------------------------------------------

test.describe('Story 4: the opening balance', () => {
  test('the owner sets the opening balance with the stored date, and focus returns to the control', async ({
    page,
    baseURL,
  }) => {
    const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000) });
    linkOpeningCorrection(stubs);
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('980.00');
    await methodOpening(page).check();
    // The effect is stated before saving, and no date is asked for: the account has one.
    await expect(dialog.getByText(methodOpeningEffect(true))).toBeVisible();
    await expect(dialog.getByLabel(LABEL_OPENING_DATE, { exact: true })).toHaveCount(0);
    await submitSetBalance(page).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.accounts.corrections).toHaveLength(1);
    expect(stubs.accounts.corrections[0]).toEqual({
      id: TRANSACTIONS_STUB_ACCOUNT_ID,
      xsrf: true,
      body: { openingBalance: eur(98000), openingDate: '2026-12-01' },
    });
    expect(stubs.transactions.adjustments).toHaveLength(0);
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 980.00 EUR');
    await expect(page.locator('.status-message').filter({ hasText: 'Balance set to' })).toHaveText(
      'Balance set to 980.00 EUR.',
    );
    await expect(setBalanceButton(page)).toBeFocused();
    await expect(page.getByText('There is no transaction yet.')).toBeVisible();
  });

  test('a negative balance is allowed', async ({ page, baseURL }) => {
    const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000) });
    linkOpeningCorrection(stubs);
    await openSetBalance(page);
    await newBalanceField(page).fill('-45.50');
    await methodOpening(page).check();
    await submitSetBalance(page).click();
    await expect(page.locator('.current-balance')).toHaveText('Current balance: -45.50 EUR');
    expect(stubs.accounts.corrections[0]?.body).toMatchObject({ openingBalance: eur(-4550) });
  });

  test('an account with no opening date asks for one, prefilled with the local date, and sends the pair', async ({
    page,
    baseURL,
  }) => {
    const stubs = await open(page, baseURL, [], { account: emptyAccount(null), balance: EMPTY_BALANCE, clock: true });
    linkOpeningCorrection(stubs);
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('250.00');
    await methodOpening(page).check();
    const date = dialog.getByLabel(LABEL_OPENING_DATE, { exact: true });
    await expect(date).toHaveValue(CLOCK_PREFILL_DATE);
    await expect(dialog.getByText(methodOpeningEffect(false))).toBeVisible();
    await date.fill('2026-12-20');
    await submitSetBalance(page).click();
    await expect(dialog).toHaveCount(0);
    expect(stubs.accounts.corrections[0]?.body).toEqual({ openingBalance: eur(25000), openingDate: '2026-12-20' });
  });

  test('a date beyond the limit shows the server\'s number next to the date field and keeps what was typed', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 400
    const stubs = await open(page, baseURL, [], { account: emptyAccount(null), balance: EMPTY_BALANCE, clock: true });
    stubs.accounts.correctOutcome = () =>
      problem(400, { code: 'ledger.opening_date_too_far_ahead', maxDaysAhead: 45 });
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('250.00');
    await methodOpening(page).check();
    await dialog.getByLabel(LABEL_OPENING_DATE, { exact: true }).fill('2031-01-01');
    await submitSetBalance(page).click();
    await expect(fieldErrors(page).filter({ hasText: openingDateTooFar(45) })).toBeVisible();
    await expect(dialog.getByLabel(LABEL_OPENING_DATE, { exact: true })).toBeFocused();
    await expect(dialog.getByLabel(LABEL_OPENING_DATE, { exact: true })).toHaveValue('2031-01-01');
    await expect(newBalanceField(page)).toHaveValue('250.00');
    await expect(methodOpening(page)).toBeChecked();
  });

  test('an account that holds a transaction offers the method as unavailable, with its reason linked, and method 1 stays', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, lines());
    const dialog = await openSetBalance(page);
    await expect(dialog.getByText(OPENING_HAS_TRANSACTIONS_REASON)).toBeVisible();
    await expect(methodOpening(page)).toBeDisabled();
    await expect(methodOpening(page)).not.toBeChecked();
    await expect(methodOpening(page)).toHaveAccessibleDescription(new RegExp(escapeRegex(OPENING_HAS_TRANSACTIONS_REASON)));
    await expect(dialog.getByRole('group', { name: LEGEND_METHOD, exact: true })).toHaveAccessibleDescription(
      new RegExp(escapeRegex(OPENING_HAS_TRANSACTIONS_REASON)),
    );
    await expect(methodAdjustment(page)).toBeEnabled();
  });

  for (const role of ['member', 'hang'] as const) {
    test(`${role === 'member' ? 'a member' : 'a role lookup that never answers'} gets the owner-only reason, and method 1 stays`, async ({
      page,
      baseURL,
    }) => {
      const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000), role });
      const dialog = await openSetBalance(page);
      await expect(dialog.getByText(OPENING_OWNER_ONLY_REASON)).toBeVisible();
      await expect(methodOpening(page)).toBeDisabled();
      await expect(methodAdjustment(page)).toBeEnabled();
      await newBalanceField(page).fill('980.00');
      await methodAdjustment(page).check();
      await submitSetBalance(page).click();
      await expect(dialog).toHaveCount(0);
      expect(stubs.transactions.adjustments).toHaveLength(1);
      expect(stubs.accounts.corrections).toHaveLength(0);
    });
  }

  test('a 403 on method 2 says only the owner can, and reads the role once, never in a loop', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 403
    let roleReads = 0;
    page.on('request', (request) => {
      if (new URL(request.url()).pathname === '/api/tenancy/me') {
        roleReads += 1;
      }
    });
    const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000) });
    stubs.accounts.correctOutcome = () => problem(403);
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('980.00');
    await methodOpening(page).check();
    await expect.poll(() => roleReads).toBe(1);
    await submitSetBalance(page).click();
    await expect(dialog.getByRole('alert')).toHaveText(OPENING_OWNER_ONLY_REASON);
    await expect.poll(() => roleReads).toBe(2);
    // The role stub still says owner, so the control is on offer again: a second 403 reads nothing more.
    await submitSetBalance(page).click();
    await expect.poll(() => stubs.accounts.corrections.length).toBe(2);
    await page.waitForTimeout(300);
    expect(roleReads).toBe(2);
    await expect(dialog).toBeVisible();
  });

  test('an account that gets a transaction while the dialog is open: the refusal keeps what was typed and the page reads again', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
    const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000) });
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('980.00');
    await methodOpening(page).check();
    // Meanwhile another person adds a transaction: the account now holds one.
    stubs.accounts.accounts[0] = account({
      id: TRANSACTIONS_STUB_ACCOUNT_ID,
      name: 'Everyday',
      currencyLocked: true,
    });
    stubs.accounts.correctOutcome = () => problem(409, { code: 'ledger.account_has_transactions' });
    const lists = stubs.accounts.listCount;
    await submitSetBalance(page).click();
    await expect(dialog.getByRole('alert')).toHaveText(OPENING_HAS_TRANSACTIONS_REFUSED);
    await expect.poll(() => stubs.accounts.listCount).toBeGreaterThan(lists);
    await expect(dialog).toBeVisible();
    await expect(newBalanceField(page)).toHaveValue('980.00');
    // The reloaded account says it holds a transaction: the choice stays, disabled, with its reason.
    await expect(methodOpening(page)).toBeChecked();
    await expect(methodOpening(page)).toBeDisabled();
    await expect(dialog.getByText(OPENING_HAS_TRANSACTIONS_REASON)).toBeVisible();
    // A new submit is refused at the method field and sends nothing.
    await submitSetBalance(page).click();
    await expect(fieldErrors(page).filter({ hasText: OPENING_HAS_TRANSACTIONS_REASON })).toBeVisible();
    expect(stubs.accounts.corrections).toHaveLength(1);
  });

  test('the "unchanged" refusal of the correction says nothing was changed, next to the balance field', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 400
    const stubs = await open(page, baseURL, [], { account: savings(125000), balance: eur(125000) });
    stubs.accounts.correctOutcome = () => problem(400, { code: 'ledger.opening_balance_unchanged' });
    await openSetBalance(page);
    await newBalanceField(page).fill('980.00');
    await methodOpening(page).check();
    await submitSetBalance(page).click();
    await expect(fieldErrors(page).filter({ hasText: UNCHANGED })).toBeVisible();
    await expect(newBalanceField(page)).toBeFocused();
  });
});

// ---------------------------------------------------------------------------------------------
// Story 6: every refusal has a fixed message at its place
// ---------------------------------------------------------------------------------------------

test.describe('Story 6: the refusals of method 1', () => {
  interface Refusal {
    readonly name: string;
    readonly outcome: ReturnType<typeof problem>;
    readonly message: string;
    readonly place: 'dialog' | 'balance';
    readonly signIn?: boolean;
  }
  const refusals: readonly Refusal[] = [
    { name: '400 validation', outcome: problem(400, { code: 'ledger.body_invalid' }), message: INVALID, place: 'dialog' },
    {
      name: '400 currency mismatch',
      outcome: problem(400, { code: 'ledger.currency_mismatch' }),
      message: CURRENCY_MISMATCH,
      place: 'balance',
    },
    {
      name: '409 balance unchanged',
      outcome: problem(409, { code: 'ledger.balance_unchanged' }),
      message: SAME_BALANCE,
      place: 'balance',
    },
    {
      name: '409 adjustment out of range',
      outcome: problem(409, { code: 'ledger.adjustment_out_of_range' }),
      message: 'The difference is too large for one adjustment.',
      place: 'balance',
    },
    {
      name: '409 balance out of range',
      outcome: problem(409, { code: 'ledger.balance_out_of_range' }),
      message: BALANCE_OUT_OF_RANGE,
      place: 'balance',
    },
    { name: '403', outcome: problem(403), message: WRITE_FORBIDDEN, place: 'dialog' },
    { name: '429', outcome: problem(429), message: TOO_MANY_REQUESTS, place: 'dialog' },
    { name: '500', outcome: problem(500, { detail: 'SECRET DETAIL' }), message: WRITE_FAILED, place: 'dialog' },
    { name: '401', outcome: problem(401), message: SESSION_ENDED, place: 'dialog', signIn: true },
  ];

  for (const refusal of refusals) {
    test(`${refusal.name}: its fixed message at its place, the dialog open, the typed values kept, no technical detail`, async ({
      page,
      baseURL,
      monitor,
    }) => {
      monitor.allowConsoleErrors = true; // the browser logs the stubbed answer
      await open(page, baseURL, lines(), {
        prepare: (stubs) => {
          stubs.transactions.adjustOutcome = () => refusal.outcome;
        },
      });
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      await methodAdjustment(page).check();
      await submitSetBalance(page).click();
      if (refusal.place === 'balance') {
        await expect(fieldErrors(page).filter({ hasText: refusal.message })).toBeVisible();
        await expect(newBalanceField(page)).toBeFocused();
      } else {
        await expect(dialog.getByRole('alert')).toContainText(refusal.message);
        if (refusal.signIn === true) {
          await expect(dialog.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();
        }
      }
      await expect(dialog).toBeVisible();
      await expect(newBalanceField(page)).toHaveValue('1500.00');
      await expect(methodAdjustment(page)).toBeChecked();
      // Nothing of the answer reaches the screen: no code, no detail, no trace id.
      await expect(dialog.getByText('SECRET DETAIL')).toHaveCount(0);
      await expect(dialog.getByText(/ledger\.|traceId/)).toHaveCount(0);
      await expect(page.locator('li.transaction')).toHaveCount(4);
    });
  }

  test('409 balance changed: the dialog stays open, the current balance becomes the reloaded one, the typed value stays and the difference is recomputed', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 409
    const { transactions } = await open(page, baseURL, lines());
    const dialog = await openSetBalance(page);
    await expect(dialog.getByText('Current balance: 1,250.00 EUR')).toBeVisible();
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await expect(dialog.getByRole('status')).toHaveText(previewMessage('income', '250.00 EUR', '1,500.00 EUR'));
    // Another person spends 10.00 meanwhile: the default answer of the stub is the stale-view refusal.
    transactions.balance = eur(124000);
    await submitSetBalance(page).click();
    await expect(dialog.getByRole('alert')).toHaveText(BALANCE_CHANGED);
    await expect(dialog.getByText('Current balance: 1,240.00 EUR')).toBeVisible();
    await expect(newBalanceField(page)).toHaveValue('1500.00');
    await expect(methodAdjustment(page)).toBeChecked();
    await expect(dialog.getByRole('status')).toHaveText(previewMessage('income', '260.00 EUR', '1,500.00 EUR'));
    expect(transactions.adjustments).toHaveLength(1);
    expect(transactions.adjustments[0]?.body).toEqual({ newBalance: eur(150000), expectedBalance: eur(125000) });
    // A second try carries the balance the person now sees, and succeeds.
    await submitSetBalance(page).click();
    await expect(dialog).toHaveCount(0);
    expect(transactions.adjustments[1]?.body).toEqual({ newBalance: eur(150000), expectedBalance: eur(124000) });
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,500.00 EUR');
  });

  test('404: says the account no longer exists and the page reads into its not-found view', async ({
    page,
    baseURL,
    monitor,
  }) => {
    monitor.allowConsoleErrors = true; // the browser logs the stubbed 404s
    const { transactions } = await open(page, baseURL, lines(), {
      prepare: (stubs) => {
        stubs.transactions.adjustOutcome = () => {
          // From now on the register answers 404, as it does for an account that was deleted.
          stubs.transactions.registerOutcome = problem(404);
          return problem(404);
        };
      },
    });
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Account not found', exact: true })).toBeVisible();
    await expect(setBalanceDialog(page)).toHaveCount(0);
    await expect(setBalanceButton(page)).toHaveCount(0);
    expect(transactions.adjustments).toHaveLength(1);
    expect(ACCOUNT_GONE).toBe('This account no longer exists.');
  });

  test('a refused amount does not close the dialog, and the typed values survive every refusal but a success', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, lines());
    const dialog = await openSetBalance(page);
    await newBalanceField(page).fill('12.505');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(fieldErrors(page)).toHaveCount(1);
    await expect(dialog).toBeVisible();
    await expect(newBalanceField(page)).toHaveValue('12.505');
    await expect(methodAdjustment(page)).toBeChecked();
  });
});

// ---------------------------------------------------------------------------------------------
// Story 7: keyboard, text, reflow, nothing on the device
// ---------------------------------------------------------------------------------------------

test.describe('Story 7: keyboard, text and reflow', () => {
  test('keyboard only: open, type, choose a method, submit, and the dialog traps focus', async ({ page, baseURL }) => {
    const { transactions } = await open(page, baseURL, lines());
    await setBalanceButton(page).focus();
    await page.keyboard.press('Enter');
    const dialog = setBalanceDialog(page);
    await expect(dialog).toBeVisible();
    await expect(newBalanceField(page)).toBeFocused();
    await page.keyboard.type('1500.00');
    // Tab reaches the method group, and Space chooses.
    await page.keyboard.press('Tab');
    await expect(methodAdjustment(page)).toBeFocused();
    await page.keyboard.press('Space');
    await expect(methodAdjustment(page)).toBeChecked();
    // The dialog is a native showModal() dialog: the page behind it is inert, so there is no focus
    // trap of our own (#417 architecture note, line 406). After the last control Tab may leave to the
    // browser's own UI, and document.activeElement is then the body. What must hold is that focus
    // is never on an element of the page behind: it is in the dialog or on the body.
    const focusIsInDialogOrBody = (): Promise<boolean> =>
      dialog.evaluate(
        (element) => element.contains(document.activeElement) || document.activeElement === document.body,
      );
    for (let step = 0; step < 8; step += 1) {
      await page.keyboard.press('Tab');
      expect(await focusIsInDialogOrBody()).toBe(true);
    }
    for (let step = 0; step < 8; step += 1) {
      await page.keyboard.press('Shift+Tab');
      expect(await focusIsInDialogOrBody()).toBe(true);
    }
    await newBalanceField(page).focus();
    await page.keyboard.press('Enter');
    await expect(dialog).toHaveCount(0);
    expect(transactions.adjustments).toHaveLength(1);
  });

  test('an unavailable method is skipped by the keyboard and its reason is read with the group', async ({ page, baseURL }) => {
    await open(page, baseURL, lines());
    const dialog = await openSetBalance(page);
    await newBalanceField(page).focus();
    await page.keyboard.press('Tab');
    await expect(methodAdjustment(page)).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(methodOpening(page)).not.toBeFocused();
    await expect(dialog.getByRole('button', { name: 'Cancel', exact: true })).toBeFocused();
  });

  test('the controls are at least 24 by 24 CSS pixels and the dialog needs no horizontal scrolling at 320 CSS pixels', async ({
    page,
    baseURL,
  }) => {
    await open(page, baseURL, [], { account: emptyAccount(null), balance: EMPTY_BALANCE });
    await page.setViewportSize({ width: 320, height: 800 });
    const dialog = await openSetBalance(page);
    await methodOpening(page).check();
    await submitSetBalance(page).click();
    await expect(fieldErrors(page).first()).toBeVisible();
    const box = await dialog.boundingBox();
    expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 1000)).toBeLessThanOrEqual(320);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
    const controls = [
      newBalanceField(page),
      methodAdjustment(page),
      methodOpening(page),
      dialog.getByRole('button', { name: 'Cancel', exact: true }),
      submitSetBalance(page),
    ];
    for (const control of controls) {
      const size = await control.boundingBox();
      expect(size?.width ?? 0).toBeGreaterThanOrEqual(24);
      expect(size?.height ?? 0).toBeGreaterThanOrEqual(24);
    }
  });

  // WCAG 1.4.4 (resize text to 200 %): a 1280 px wide window at 200 % zoom lays the page out in a
  // 640 by 400 CSS px viewport. Playwright sets deviceScaleFactor per context (not per page), so it is
  // set with test.use; both Firefox and Chromium accept it. The scale factor changes only the
  // device pixel density: the layout is decided by the 640 px viewport.
  test.describe('at 200 % zoom', () => {
    test.use({ deviceScaleFactor: 2 });

    test('the dialog at 200 % zoom (640 CSS px) loses no content or function', async ({ page, baseURL }) => {
      await open(page, baseURL, lines());
      await page.setViewportSize({ width: 640, height: 400 });
      const dialog = await openSetBalance(page);
      await newBalanceField(page).fill('1500.00');
      await methodAdjustment(page).check();
      await expect(dialog.getByRole('status')).toHaveText(previewMessage('income', '250.00 EUR', '1,500.00 EUR'));
      // No horizontal scrolling on the page or in the dialog.
      const box = await dialog.boundingBox();
      expect(box?.x ?? -1).toBeGreaterThanOrEqual(0);
      expect((box?.x ?? 0) + (box?.width ?? 1000)).toBeLessThanOrEqual(640);
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(640);
      expect(await dialog.evaluate((element) => element.scrollWidth <= element.clientWidth)).toBe(true);
      // Every control is reachable (scrolled into view) and at least 24 by 24 CSS px.
      const cancel = dialog.getByRole('button', { name: 'Cancel', exact: true });
      const submit = submitSetBalance(page);
      const controls = [newBalanceField(page), methodAdjustment(page), methodOpening(page), cancel, submit];
      for (const control of controls) {
        await control.scrollIntoViewIfNeeded();
        await expect(control).toBeInViewport();
        const size = await control.boundingBox();
        expect(size?.width ?? 0).toBeGreaterThanOrEqual(24);
        expect(size?.height ?? 0).toBeGreaterThanOrEqual(24);
      }
      await expect(cancel).toBeEnabled();
      await expect(submit).toBeEnabled();
    });
  });

  test('the account name with markup and bidi controls is text in the heading, the control and the title', async ({
    page,
    baseURL,
  }) => {
    const dialogs: string[] = [];
    page.on('dialog', (dialog) => {
      dialogs.push(dialog.message());
      void dialog.dismiss();
    });
    // U+2069 (pop isolate) and U+202E (right-to-left override) inside markup.
    const name = '<i>Main</i>⁩‮<b>Home</b>';
    await open(page, baseURL, lines(), {
      prepare: (stubs) => {
        stubs.accounts.accounts[0] = account({ id: TRANSACTIONS_STUB_ACCOUNT_ID, name, currencyLocked: true });
      },
    });
    const opener = page.getByRole('button', { name: /^Set balance of / });
    await expect(opener).toHaveCount(1);
    await opener.click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('heading', { level: 2 })).toHaveText(`Set the balance of ${name}`);
    await expect(page.locator('h1 i, h1 b, main i, main b, [role="dialog"] i, [role="dialog"] b')).toHaveCount(0);
    await expect(page).toHaveTitle('Transactions – Decisya');
    expect(dialogs).toEqual([]);
  });

  test('nothing about the balance is kept on the device or put in the address or the title', async ({
    page,
    baseURL,
    context,
  }) => {
    const { transactions } = await open(page, baseURL, lines(), { clock: true });
    const cookiesBefore = (await context.cookies()).map((cookie) => cookie.name).sort();
    const address = page.url();
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(page.locator('.current-balance')).toHaveText('Current balance: 1,500.00 EUR');
    expect(transactions.adjustments).toHaveLength(1);
    const device = await page.evaluate(async () => ({
      local: Object.entries(window.localStorage).flat(),
      session: Object.entries(window.sessionStorage).flat(),
      databases: (await indexedDB.databases()).map((database) => database.name ?? '(unnamed)'),
    }));
    expect(device).toEqual({ local: [], session: [], databases: [] });
    expect((await context.cookies()).map((cookie) => cookie.name).sort()).toEqual(cookiesBefore);
    expect(page.url()).toBe(address);
    await expect(page).toHaveTitle('Transactions – Decisya');
  });

  test('the page after a success keeps the delete and undo controls of the new line in text', async ({ page, baseURL }) => {
    await open(page, baseURL, lines());
    await openSetBalance(page);
    await newBalanceField(page).fill('1500.00');
    await methodAdjustment(page).check();
    await submitSetBalance(page).click();
    await expect(
      deleteLineButton(page, 'Balance adjustment, 2026-12-13, +250.00 EUR'),
    ).toBeVisible();
    await expect(editButton(page, 'Balance adjustment, 2026-12-13, +250.00 EUR')).toBeVisible();
    // The ordinary lines are unchanged.
    await expect(editButton(page, LABEL_COFFEE)).toBeVisible();
  });
});
