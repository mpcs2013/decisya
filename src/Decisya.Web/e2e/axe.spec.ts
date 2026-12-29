import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import {
  auditedPages,
  CATEGORIES_STATES,
  TRANSACTIONS_STATES,
  type AuditedPage,
  type AuditedState,
} from './audited-pages';
import { reachCategoriesState, type CategoriesAxeState } from './category-stubs';
import { expect, test } from './fixtures';
import { reachAccountsState } from './ledger-stubs';
import { signIn } from './support';
import { reachTransactionsState, type TransactionsAxeState } from './transaction-stubs';

// NFR-40: axe with the five WCAG tags and no rule disabled, excluded or filtered, on every
// page and state in audited-pages.ts. Keycloak's hosted pages are third-party and out of scope.
// One temporary exception: the six rules in FIREFOX_UNDO_PANEL_CRASH_RULES, on the undo panel
// of the four undo states and of the adjustment deletion (#394), in Firefox only (see the constant).

const wcagTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

// Playwright's Firefox crashes the page when any of these rules runs on the undo panel (diagnosed
// for #417 on 2026-12-14, Playwright 1.65.0, Firefox 159.0, axe-core 4.14.0). The page outside the
// panel and the panel's other rules keep the full audit in Firefox; these six rules on the panel
// are audited in Chromium only, and Chromium's pass does not establish them in Firefox.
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

function isUndoState(state: AuditedState): boolean {
  return UNDO_STATES.includes(state);
}

/** Firefox, undo states: the page without the panel, then the panel without the six crashing rules. */
async function scanUndoStateInFirefox(page: Page) {
  const outside = await new AxeBuilder({ page }).withTags(wcagTags).exclude('.undo-panel').analyze();
  // The panel must exist, so the second scan cannot pass vacuously.
  await expect(page.locator('.undo-panel')).toHaveCount(1);
  const panel = await new AxeBuilder({ page })
    .withTags(wcagTags)
    .include('.undo-panel')
    .disableRules(FIREFOX_UNDO_PANEL_CRASH_RULES)
    .analyze();
  return [...outside.violations, ...panel.violations];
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
      audited.state === 'transactions-not-found'; // the stubbed 404 of the register

    await reachState(page, baseURL, audited);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();

    const violations =
      browserName === 'firefox' && isUndoState(audited.state)
        ? await scanUndoStateInFirefox(page)
        : (await new AxeBuilder({ page }).withTags(wcagTags).analyze()).violations;
    expect(violations.map((violation) => `${violation.id}: ${violation.help}`)).toEqual([]);
  });
}
