import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import { auditedPages, TRANSACTIONS_STATES, type AuditedPage, type AuditedState } from './audited-pages';
import { expect, test } from './fixtures';
import { reachAccountsState } from './ledger-stubs';
import { signIn } from './support';
import { reachTransactionsState, type TransactionsAxeState } from './transaction-stubs';

// NFR-40: axe with the five WCAG tags and no rule disabled, excluded or filtered, on every
// page and state in audited-pages.ts. Keycloak's hosted pages are third-party and out of scope.

const wcagTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

/** The address to open: legal rows carry their language in the query. */
function targetOf(audited: AuditedPage): string {
  return audited.kind === 'legal' && audited.lang !== undefined
    ? `${audited.path}?lang=${audited.lang}`
    : audited.path;
}

/** The eleven states of the transactions page and the state of its denial page. */
function isTransactionsState(state: AuditedState): state is TransactionsAxeState {
  return state === 'alice-transactions-denied' || (TRANSACTIONS_STATES as readonly string[]).includes(state);
}

async function reachState(page: Page, baseURL: string, audited: AuditedPage): Promise<void> {
  const target = targetOf(audited);
  if (isTransactionsState(audited.state)) {
    // Stubbed API answers, the page clock for the undo states, and the interaction the state names
    // (transaction-stubs.ts). Each one asserts its own state before axe runs, so none passes vacuously.
    await reachTransactionsState(page, baseURL, audited.state);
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
  test(`axe: ${audited.name}`, async ({ page, baseURL, monitor }) => {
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
      audited.state === 'transactions-not-found'; // the stubbed 404 of the register

    await reachState(page, baseURL, audited);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();

    const results = await new AxeBuilder({ page }).withTags(wcagTags).analyze();
    expect(
      results.violations.map((violation) => `${violation.id}: ${violation.help}`),
    ).toEqual([]);
  });
}
