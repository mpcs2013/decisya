import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import {
  auditedPages,
  CATEGORIES_STATES,
  TRANSACTIONS_STATES,
  TRANSACTION_LIST_STATES,
  type AuditedPage,
  type AuditedState,
} from './audited-pages';
import { reachTransactionListState, type TransactionListAxeState } from './transaction-list-stubs';
import { reachCategoriesState, type CategoriesAxeState } from './category-stubs';
import { expect, test } from './fixtures';
import { reachAccountsState } from './ledger-stubs';
import { signIn } from './support';
import { reachTransactionsState, type TransactionsAxeState } from './transaction-stubs';

// NFR-40: axe with the five WCAG tags and no rule disabled, excluded or filtered, on every
// page and state in audited-pages.ts. Keycloak's hosted pages are third-party and out of scope.
// One temporary exception, in Firefox only: the six rules in FIREFOX_UNDO_PANEL_CRASH_RULES, on
// the undo panel of the four undo states and of the adjustment deletion (#394), on the starter
// set offer of the five states that show it (#462), and on the filter form of the four transaction
// list states that have used it (#477, #478) (see the constant).

const wcagTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

// Playwright's Firefox crashes the page when any of these rules runs on the undo panel (diagnosed
// for #417 on 2026-12-14, Playwright 1.65.0, Firefox 159.0, axe-core 4.14.0). The same crash takes
// the page with the starter set offer (#462, 2026-12-29). The page outside the panel or the offer,
// and their other rules, keep the full audit in Firefox; these six rules on the panel and on the
// offer are audited in Chromium only, and Chromium's pass does not establish them in Firefox.
// The same crash takes the transaction list's filter form once it has been filled and applied (#477,
// 2026-12-30), so in those states the six rules on the form are audited in Chromium only.
// Temporary, tracked on backlog issue #243; remove when a Playwright/Firefox update no longer crashes.
const FIREFOX_UNDO_PANEL_CRASH_RULES = [
  'aria-allowed-attr',
  'aria-conditional-attr',
  'aria-prohibited-attr',
  'label-content-name-mismatch',
  'nested-interactive',
  'target-size',
];

// #394: the state that deletes an adjustment ends on the undo panel, so it takes the same path in Firefox.
const UNDO_STATES: readonly AuditedState[] = [
  'transactions-undo-time-left',
  'transactions-undo-warning',
  'transactions-undo-limit',
  'transactions-undo-ended',
  'delete-adjustment-undo',
];

// #462: the states of the categories page that show the starter set offer. The stale and the member
// states show none, so they keep the full audit.
const OFFER_STATES: readonly AuditedState[] = [
  'categories-offer-en',
  'categories-offer-de',
  'categories-offer-fr',
  'categories-offer-pt',
  'categories-offer-failed',
];

// #477: the list states that have used the filter form; the other list states keep the full audit.
const FILTER_FORM_STATES: readonly AuditedState[] = [
  'transaction-list-filtered',
  'transaction-list-folded',
  'transaction-list-no-match',
  'transaction-list-date-range-error',
];

/**
 * The part of the page that takes the Firefox path in this state, or null for the full audit. The
 * offer's class is this scan's hook: axe resolves these selectors itself and knows no `:has`.
 */
function firefoxCrashSelector(state: AuditedState): string | null {
  if (UNDO_STATES.includes(state)) {
    return '.undo-panel';
  }
  if (FILTER_FORM_STATES.includes(state)) {
    return '.filter-form';
  }
  return OFFER_STATES.includes(state) ? '.starter-offer' : null;
}

/** Firefox: the page without the part, then the part without the six crashing rules. */
async function scanAroundInFirefox(page: Page, selector: string) {
  const outside = await new AxeBuilder({ page }).withTags(wcagTags).exclude(selector).analyze();
  // The part must exist, so the second scan cannot pass vacuously.
  await expect(page.locator(selector)).toHaveCount(1);
  const part = await new AxeBuilder({ page })
    .withTags(wcagTags)
    .include(selector)
    .disableRules(FIREFOX_UNDO_PANEL_CRASH_RULES)
    .analyze();
  return [...outside.violations, ...part.violations];
}

/** The address to open: legal rows carry their language in the query. */
function targetOf(audited: AuditedPage): string {
  return audited.kind === 'legal' && audited.lang !== undefined
    ? `${audited.path}?lang=${audited.lang}`
    : audited.path;
}

function isCategoriesState(state: AuditedState): state is CategoriesAxeState {
  return (CATEGORIES_STATES as readonly string[]).includes(state);
}

/** The states of the transactions page (#417, #394, #461) and the state of its denial page. */
function isTransactionsState(state: AuditedState): state is TransactionsAxeState {
  return state === 'alice-transactions-denied' || (TRANSACTIONS_STATES as readonly string[]).includes(state);
}

/** The states of the space's transaction list (#477). */
function isTransactionListState(state: AuditedState): state is TransactionListAxeState {
  return (TRANSACTION_LIST_STATES as readonly string[]).includes(state);
}

/**
 * The state `delete-adjustment-undo` has two screens: the delete dialog and then the undo panel. The
 * dialog is scanned here, with the same tags and no rule disabled (no undo panel exists yet, so no
 * Firefox exception applies); the panel is scanned at the end like every undo state.
 */
async function scanFirstScreen(page: Page): Promise<void> {
  const first = await new AxeBuilder({ page }).withTags(wcagTags).analyze();
  expect(first.violations.map((violation) => `${violation.id}: ${violation.help}`)).toEqual([]);
}

async function reachState(page: Page, baseURL: string, audited: AuditedPage): Promise<void> {
  const target = targetOf(audited);
  if (isCategoriesState(audited.state)) {
    await reachCategoriesState(page, baseURL, audited.state);
    return;
  }
  if (isTransactionListState(audited.state)) {
    await reachTransactionListState(page, baseURL, audited.state);
    return;
  }
  if (isTransactionsState(audited.state)) {
    // Stubbed API answers and the interaction the state names (transaction-stubs.ts); the undo states
    // run on real time. Each one asserts its own state before axe runs, so none passes vacuously.
    await reachTransactionsState(page, baseURL, audited.state, {
      onFirstScreen: async () => {
        await scanFirstScreen(page);
      },
    });
    return;
  }
  switch (audited.state) {
    case 'signed-out':
      await page.goto(target);
      return;
    case 'me-rate-limited':
      await page.route('**/bff/me', (route) =>
        route.fulfill({
          status: 429,
          contentType: 'application/problem+json',
          headers: { 'Retry-After': '10' },
          body: JSON.stringify({ type: 'about:blank', title: 'Too many requests', status: 429 }),
        }),
      );
      await page.goto(target);
      return;
    case 'admin':
      await signIn(page, baseURL, 'dev-admin');
      break;
    case 'alice-stubbed-pro-manifest':
      await page.route('**/api/capabilities', (route) =>
        route.fulfill({
          status: 200,
          contentType: 'application/json',
          body: JSON.stringify({
            capabilities: { 'ledger.transactions': true, 'forecasting.scenarios': true },
          }),
        }),
      );
      await signIn(page, baseURL, 'dev-alice');
      break;
    case 'alice-manifest-failed':
      await page.route('**/api/capabilities', (route) =>
        route.fulfill({ status: 500, contentType: 'application/json', body: '{}' }),
      );
      await signIn(page, baseURL, 'dev-alice');
      break;
    case 'alice-logout-failed':
      await signIn(page, baseURL, 'dev-alice');
      await page.route('**/bff/logout', (route) =>
        route.fulfill({ status: 403, contentType: 'application/json', body: '{}' }),
      );
      await page.getByRole('button', { name: 'Sign out' }).click();
      await expect(page.getByRole('alert')).toBeFocused();
      return;
    case 'accounts-empty-owner':
    case 'accounts-two-owner':
    case 'accounts-two-member':
    case 'accounts-form-errors':
    case 'accounts-rename-open':
    case 'accounts-limit-refused':
    case 'accounts-list-failed':
    case 'accounts-future-warning-owner':
    case 'accounts-correct-open':
    case 'accounts-correct-errors':
    case 'accounts-delete-confirm-open':
    case 'accounts-has-transactions-owner':
    case 'accounts-two-member-warning':
      // Stubbed API answers plus the interaction the state names (ledger-stubs.ts).
      await reachAccountsState(page, baseURL, audited.state);
      return;
    case 'alice':
      if (audited.kind === 'denied') {
        // The live plan may include a trial: stub the browser response so the route is denied.
        await page.route('**/api/capabilities', (route) =>
          route.fulfill({
            status: 200,
            contentType: 'application/json',
            body: JSON.stringify({
              capabilities: { 'ledger.transactions': true, 'forecasting.scenarios': false },
            }),
          }),
        );
      }
      await signIn(page, baseURL, 'dev-alice');
      break;
  }
  if (target !== '/') {
    await page.goto(target);
  }
}

for (const audited of auditedPages) {
  test(`axe: ${audited.name}`, async ({ page, baseURL, monitor, browserName }) => {
    if (baseURL === undefined) {
      throw new Error('The Playwright config must set baseURL.');
    }
    // The stubbed failures are logged by the browsers as console errors.
    monitor.allowConsoleErrors =
      audited.state === 'alice-manifest-failed' ||
      audited.state === 'alice-logout-failed' ||
      audited.state === 'me-rate-limited' ||
      audited.state === 'accounts-limit-refused' ||
      audited.state === 'accounts-list-failed' ||
      audited.state === 'accounts-correct-errors' || // the stubbed 400 date refusal
      audited.state === 'transactions-edit-conflict' || // the stubbed 409 version conflict
      audited.state === 'set-balance-changed' || // the stubbed 409 of a stale balance
      // #461: the stubbed 409s, 404 and 500s of the category states.
      audited.state === 'categories-form-error' ||
      audited.state === 'categories-limit-reached' ||
      audited.state === 'categories-entry-gone' ||
      audited.state === 'categories-list-failed' ||
      audited.state === 'categories-offer-stale' || // #462: the stubbed 409 and 500 of the offer
      audited.state === 'categories-offer-failed' ||
      audited.state === 'transactions-category-stale' ||
      audited.state === 'transactions-categories-unavailable' ||
      audited.state === 'categories-favourite-gone' || // #463: the stubbed 404s of a mark
      audited.state === 'transactions-favourite-gone' ||
      audited.state === 'transaction-list-failed' || // #477: the stubbed 500s of the space list
      audited.state === 'transaction-list-categories-unavailable' ||
      audited.state === 'transactions-not-found'; // the stubbed 404 of the register

    await reachState(page, baseURL, audited);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();

    const selector = browserName === 'firefox' ? firefoxCrashSelector(audited.state) : null;
    const violations =
      selector !== null
        ? await scanAroundInFirefox(page, selector)
        : (await new AxeBuilder({ page }).withTags(wcagTags).analyze()).violations;
    expect(violations.map((violation) => `${violation.id}: ${violation.help}`)).toEqual([]);
  });
}
