# Architecture note – transactions page: add, edit, move and delete with undo (issue #417, EP-04, screen)

## Context

#417 (EP-04, Phase 1, full tier, host run) adds the screen for the transactions API of #413. Each account gets its own page, linked from its row on the accounts page. On that page an owner or a member reads the account's register with the balance after each line. They can add, edit, move and delete a transaction. After a delete they get an undo with a visible countdown, a warning 30 s before each deadline, and "Add time" (NFR-101, NFR-102, WCAG 2.2.1). The work is client-side only: no API, contract, BFF, realm, AppHost or CI change.

- **Done when (manifest):** the Playwright E2E tests pass in Firefox and Chromium with zero axe violations, including the undo countdown, the warning and the extend action under a controlled clock; the API's existing tests stay green; G5 maps EP-04#1 to #5 for the screen, AC-04-3's dialog, countdown and time-limit controls, and NFR-101's WCAG 2.2.1 sentence.
- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/417.md`, with G0 (full tier, host, no new package expected) and Marco's binding G1 decisions Q1 to Q11 of 2026-12-13;
  - `docs/requirements/417-transactions-page.md` (G1 PASS, Stories 1 to 9) and NFR-101/NFR-102 in `docs/requirements/nfr.md`;
  - `docs/architecture/413-ledger-transactions.md` (the routes, codes, register, undo model, R-W17 in the #413 records) and `docs/security/threat-models/413-ledger-transactions.md` (S413-08, T413-20);
  - `docs/architecture/342-account-list-forms.md` (D2 to D9, R-W1 to R-W16), `docs/architecture/393-opening-date-correct-delete.md` (R-W17 to R-W22), `docs/architecture/spa-shell.md`;
  - ADR-0003 (BFF, no token in the SPA), ADR-0008 with amendment 1 (capability manifest, re-fetch on 403), ADR-0027 (money on the wire), ADR-0006 (money and time; its analyzer rules are .NET only, and R-W1/R-W17 carry the intent into the SPA).
- **Code read:**
  - `src/Decisya.Web`: `src/App.tsx`, `src/routes.ts`, `src/PageHeading.tsx`, `src/api/bff.ts`, `src/api/ledger.ts`, `src/api/ledger-contract.test.ts`, `src/accounts/*` (page, list, delete dialog, `ProblemAlert`, `alert-view.ts`, `messages.ts`, `form-model.ts`, `calendar-date.ts`, `accounts-boundary.test.ts`), `src/money/*`, `src/static-rules.test.ts`, `src/audited-pages.test.ts`, `src/legal/device-storage-allowlist.json`, `eslint.config.js`, `playwright.config.ts`, `package.json`;
  - `e2e/audited-pages.ts`, `e2e/ledger-stubs.ts` and `e2e/support.ts` (exports), `e2e/accounts-journey.ts`, `e2e/accounts.spec.ts` (structure);
  - `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json` (paths, schemas, codes);
  - `src/Decisya.Bff/Spa/SpaHosting.cs` (fallback and reserved prefixes), `.github/scripts/fullstack.py` (how Playwright is started).
- **Not run:** `gh issue view 417` (no shell in this session). Scope comes from the manifest and G1.
- **Correction to the brief:** the SPA's ledger client is **hand-kept**, not generated (#342 D3: typed client with runtime parsers, guarded by the drift checks of D7). This note extends it the same way.

**Result in one line:**
- New code:
  - one new web address, `/accounts/{accountId}/transactions`;
  - one new SPA folder, `src/transactions/`, with the page, its components and pure models;
  - one new shared folder, `src/shared/`, where two files move out of `src/accounts/`;
  - seven new functions and their types in `src/api/ledger.ts`.
- Changed code:
  - a "Transactions" link on each account row;
  - an optional `subject` on `PageHeading`;
  - a `navigation` flag on `RouteDef`;
  - two new Playwright projects that run the real-stack journey after the existing ones.
- Unchanged: no new package (Playwright's built-in `page.clock` drives the controlled clock), no API or contract change, and the lock file hash stays the same.
- No ADR.
- Verdict PASS-WITH-NOTES: no answer from Marco is needed to proceed. The notes are G1 wording that this design reads in a stated way, for G5 and the product owner (see "Notes for G1 and G5").

**G3 clarification (2026-12-13).** G3 is `docs/security/threat-models/417-transactions-page.md`. Marco decided T417-05 on 2026-12-13: "keep the account name out of the tab title, NFR-89 unchanged" (recorded in `docs/ai/pipeline/417.md`). This note is updated to match in five places:
1. **D1, M417-02 (a).** `PageHeading`'s `subject` puts the account name in the h1 only, inside `<bdi>`. It never reaches `document.title`, which stays "Transactions – Decisya" ("Account not found – Decisya" for the not-found view). `documentTitle` keeps its one parameter.
2. **D6 and D8, T417-02 and M417-01 (b).** One pure helper, `isolatedText` in `src/shared/isolated-text.ts`, serves every plain-text sink that cannot hold an element. It removes the bidi controls, then wraps the result in FSI…PDI. The move control's `<option>` labels are built with it.
3. **D3 and D4, T417-10 and M417-03 (d).** A deletion, extension or undo answer whose id differs from the requested id fails the answer.
4. **D5, S417-01.** `undoLabels` decides "same payee" on a normalised key.
5. **Rules.** R-W26, R-W27, R-W30 and R-W31 change to match; R-W26 also forbids the title as a sink.

The verdict is unchanged.

## C4 excerpt

```mermaid
flowchart LR
  browser(["Browser (Firefox, Chromium)<br/>no token, no web storage"])
  subgraph bff["Decisya.Bff (no change)"]
    fb["MapSpaFallback: GET /accounts/{id}/transactions -> constant shell"]
    proxy["YARP /api/{**catch-all}: authenticated, antiforgery on non-safe verbs,<br/>Decisya-Confirm copied, 5xx body replaced"]
  end
  subgraph api["Decisya.Api (no change)"]
    accs["GET /api/ledger/accounts"]
    reg["GET /api/ledger/accounts/{id}/transactions?pageSize&cursor"]
    tx["POST /transactions, GET/PUT/DELETE /transactions/{id},<br/>POST .../undo, POST .../undo-extension"]
  end
  subgraph spa["src/Decisya.Web bundle"]
    app["App.tsx: route /accounts/:accountId/transactions (view 'transactions'),<br/>GatedPage (ledger.transactions), key = accountId"]
    accl["src/accounts/AccountList: + 'Transactions' link per row"]
    page["src/transactions/TransactionsPage<br/>(all page state; no store, no context, no portal)"]
    comps["TransactionList, AddTransactionForm, EditTransactionDialog,<br/>DeleteTransactionDialog, TransactionFields, UndoPanel"]
    models["pure: register-model, form-model, undo-model, undo-time, alert-view, messages"]
    clock["page-clock.ts: PageClock (the one browser clock)"]
    lapi["src/api/ledger.ts: + list/get/create/edit/delete/undo/extend"]
    shared["src/shared/: calendar-date.ts, isolated-text.ts, ProblemAlert.tsx, messages.ts"]
    money["src/money/ (#342, unchanged)"]
    bffts["src/api/bff.ts apiFetch (X-XSRF-TOKEN on non-GET)"]
  end
  ledjson[/"Ledger.Contracts openapi/ledger.json (unchanged)"/]

  browser -- "GET /accounts/{id}/transactions" --> fb
  app --> page
  app --> accl
  accl -. "Link (id only)" .-> app
  page --> comps --> models
  comps --> clock
  page --> lapi
  comps --> lapi
  models --> money
  models --> shared
  lapi --> money
  lapi --> bffts -- "same origin, cookie" --> proxy
  proxy -- "Bearer" --> accs
  proxy -- "Bearer" --> reg
  proxy -- "Bearer" --> tx
  lapi -. "Vitest key lists + lock hash" .-> ledjson
```

The C4 container view is unchanged (browser, BFF, Api, migrator, database). This excerpt adds the transactions page, its pure models and clock, and the new ledger client calls.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Decisya.Web/src/transactions/**` (components, pure models, `messages.ts`, `alert-view.ts`, `page-clock.ts`, Vitest files) | new | frontend-dev |
| `src/Decisya.Web/src/shared/calendar-date.ts`, `src/shared/ProblemAlert.tsx`, `src/shared/messages.ts` (moved from `src/accounts/`, plus `isBefore`); `src/shared/isolated-text.ts` (new, G3 clarification 2026-12-13) | moved / new | frontend-dev |
| `src/Decisya.Web/src/api/ledger.ts`, `ledger.test.ts`, `ledger-contract.test.ts` | changed | frontend-dev |
| `src/Decisya.Web/src/routes.ts`, `src/App.tsx`, `src/PageHeading.tsx`, `src/accounts/AccountList.tsx` (link), `src/accounts/*` imports of the moved files, `src/styles.css`, `eslint.config.js`, `src/static-rules.test.ts`, `src/audited-pages.test.ts`, `src/accounts/accounts-boundary.test.ts` | changed | frontend-dev |
| `src/Decisya.Web/e2e/transactions.spec.ts`, `e2e/transactions-journey.spec.ts`, `e2e/transactions-journey.ts`, `e2e/transaction-stubs.ts`, `src/transactions-journey.test.ts` (new); `e2e/audited-pages.ts`, `e2e/axe.spec.ts`, `e2e/support.ts`, `e2e/accounts.spec.ts` (tab order with the new link), `playwright.config.ts` (two dependent projects) | new / changed | frontend-dev (test-engineer has no lane in `src/Decisya.Web/**`, the #26 D7 gap; at G5 it maps the tests and sends any change back through frontend-dev) |
| `src/Modules/**` (Ledger.Contracts and `openapi/ledger.json` included), `src/Decisya.Api/**`, `src/Decisya.Bff/**`, `deploy/**`, AppHost, `.github/**`, `package.json`, the lock file, `vite.config.ts`, `tsconfig.json`, `src/api/ledger-contract.lock.json` | **unchanged** | backend-dev, identity-dev, platform-dev, devops: nothing to do |

**Packages: none.**
- The controlled clock is Playwright's built-in `page.clock` (in `@playwright/test` 1.65.0, already pinned).
- No new npm or NuGet package. Vitest stays in the `node` environment: no jsdom and no Testing Library (#338 rule).
- Component behaviour is proven in Playwright. Every rule that can be a pure function lives in a module without React, so Vitest can test it.
- If an implementer finds a package is needed, it goes back to Marco, with the sandbox question, before any code (G0).

## D1 – Route, navigation, gating and the account-list link

- **Path `/accounts/:accountId/transactions`** (Q1 A). The account id is the only state in the address: no page size, cursor, payee, note or amount (Story 6).
  - The BFF fallback already serves the shell for it, because the pattern `{*path:nonfile}` matches nested paths with no dot and `/accounts` is not a reserved prefix.
  - The sign-in return URL keeps the path (`loginUrl(pathname, search)`; the BFF's `ReturnUrlValidator` stays the control).
- **`routes.ts`:**
  - `RouteView` gains `'transactions'`.
  - `RouteDef` gains `readonly navigation: boolean`: true for the four existing routes, false for the new one. `App.tsx` builds the primary navigation from `routes.filter((r) => r.navigation && …)`. The navigation stays Home, Accounts, Transactions, Scenarios, so `capabilities.spec.ts` and `login-flow.spec.ts` do not change.
  - New entry: `{ path: '/accounts/:accountId/transactions', label: 'Transactions', heading: 'Transactions', feature: FEATURE_KEYS.transactions, view: 'transactions', navigation: false }`.
  - New pure helpers in `routes.ts`: `export const TRANSACTIONS_ROUTE = '/accounts/:accountId/transactions'` and `export function transactionsPathOf(accountId: string): string` (`/accounts/${encodeURIComponent(accountId)}/transactions`). Callers pass only ids from a parsed account list.
- **Gating, unchanged mechanism (Q7 A):** `GatedPage` shows the sign-in prompt to a signed-out visitor and the denial page without `ledger.transactions`. The page mounts only when both checks pass, so no ledger request is sent otherwise.
- **The account-list link exists only on an entitled page.** `/accounts` is gated by the same key, so "no link without the entitlement" (Story 7) holds by construction.
- **`App.tsx`:** for `view === 'transactions'`, `GatedPage` renders `<TransactionsRoute onForbidden={onForbidden} />`.
  - `TransactionsRoute` reads `useParams().accountId`. An id that is not a lower-case canonical UUID renders the page's not-found view with **no request**.
  - Otherwise it renders `<TransactionsPage key={accountId} accountId={accountId} onForbidden={onForbidden} />`. The `key` makes a navigation to another account's page (for example the "moved to" link) a fresh mount: new state, h1 focus, timers cleared.
  - The `/transactions` placeholder route (EP-07's space-wide list) stays as it is (see Note M-3).
- **`PageHeading` gains an optional `subject?: string | null`, used in the h1 only (G3 clarification 2026-12-13, T417-05, M417-02 (a)):**
  - With a subject the h1 reads `{heading}: <bdi>{subject}</bdi>`, for example "Transactions: Everyday".
  - `document.title` stays `documentTitle(heading)`: "Transactions – Decisya" on the transactions page and "Account not found – Decisya" on its not-found view. The account name never enters the title, so NFR-89 applies unchanged. `documentTitle` keeps its single parameter.
  - The focus effect keeps today's dependencies (`heading`, `focusOnMount`, navigation type), and the subject is not among them. A subject that arrives or changes (the account loads, another person renames it) therefore never moves focus and never changes the title.
  - Existing pages pass no subject and behave exactly as today.
- **Account list (#342 screen):** each `AccountItem` gains, right after the balance line, a react-router `<Link to={transactionsPathOf(account.id)}>`.
  - Its visible text is "Transactions", with a visually hidden ` of <bdi>{account.name}</bdi>`, so no two rows have the same accessible name (Story 1).
  - Owners and members both get it, because the page has no owner-only control (#413 Q3 A).
  - Tab order per row becomes: Transactions link, then Rename, Correct and Delete as today.

## D2 – Where the data comes from, and the History tag (Q3)

**On mount, and after every successful write, two reads run in parallel:**
1. `listAccounts()` (existing). It gives the page's own account (name for the h1, `currency` for the forms, `openingDate` for the History tag) and the other accounts of the space for the move control.
2. `listTransactions(accountId, pageSize, null)` (new). It gives the first register page, every `balanceAfter`, and the current `balance`.

**Rules:**
- The page shows a loaded view only when both answers are usable, the account id is in the account list, and the register's `balance.currency` equals the account's `currency`. Otherwise it fails closed:
  - a register 404, or an id missing from the list, gives the not-found view;
  - any other failure gives the fixed message for that failure.
- **Every balance shown comes from the register response** (`balance` and each `balanceAfter`). The `balance` of `AccountDto` is never shown on this page: it is another snapshot (A8, NFR-98). No balance is computed, added or subtracted in the browser.
- **History tag:** a line is history when `account.openingDate !== null && isBefore(line.date, account.openingDate)`.
  - `isBefore` is a new pure function in `src/shared/calendar-date.ts`. It compares two validated `YYYY-MM-DD` texts as text, which is exact for four-digit years, and the server's minimum is 1990.
  - This is the server's own counting rule (#413 "Balance": a transaction counts when `occurred_on >= opening_date`), so **the API gives what the screen needs and no new field is required**.
  - Residual: the account and the register are two snapshots. A line could be mis-tagged only if the opening date changed between the two reads. #393 refuses a correction while the account holds a live or pending transaction, so this needs a correction and a first transaction within the gap between two parallel GETs. Effect: one tag wrong until the next reload; balances are unaffected (the server's).
  - A `history` flag or `openingDate` on `TransactionPageDto` would remove the residual. That is a contract change for Marco. I do not recommend it now (Note M-1).
- **Data kept:** `createdBy` and `lastEditedBy` are required members on the wire. The parser checks that they are present and drops them; they never enter the client model (Q2 B: no display until EP-21). `undoUntil` is checked as a string and dropped (D4).

## D3 – The ledger client additions (`src/api/ledger.ts`, fixed interface)

```ts
// Key lists (ledger.json's schemas); the drift test compares them with the document.
export const WIRE_TRANSACTION_KEYS = ['id', 'accountId', 'date', 'direction', 'amount', 'payee', 'note',
  'createdBy', 'lastEditedBy', 'version'] as const;
export const WIRE_TRANSACTION_ITEM_KEYS = [...WIRE_TRANSACTION_KEYS, 'balanceAfter'] as const;
export const WIRE_TRANSACTION_PAGE_KEYS = ['items', 'balance', 'pageSize', 'nextCursor'] as const;
export const WIRE_DELETION_KEYS = ['transactionId', 'undoUntil', 'undoRemainingMilliseconds', 'extensionsLeft'] as const;
export const WIRE_CREATE_TRANSACTION_KEYS = ['accountId', 'date', 'direction', 'amount', 'payee', 'note'] as const;
export const WIRE_CREATE_TRANSACTION_REQUIRED_KEYS = ['accountId', 'date', 'direction', 'amount', 'payee'] as const;
export const WIRE_EDIT_TRANSACTION_KEYS = ['version', 'accountId', 'date', 'direction', 'amount', 'payee', 'note'] as const;
export const TRANSACTION_PAGE_SIZES = [10, 50, 100] as const;          // = the query enum; the page offers exactly these
export type TransactionPageSize = (typeof TRANSACTION_PAGE_SIZES)[number];
export const DEFAULT_TRANSACTION_PAGE_SIZE: TransactionPageSize = 50;
export const CONFIRM_HEADER = 'Decisya-Confirm';
export const CONFIRM_DELETE_VALUE = 'delete';
export const TRANSACTION_CODES = {                                     // only the codes the client branches on
  currencyMismatch: 'ledger.currency_mismatch', confirmationRequired: 'ledger.confirmation_required',
  transactionChanged: 'ledger.transaction_changed', transactionUnchanged: 'ledger.transaction_unchanged',
  balanceOutOfRange: 'ledger.balance_out_of_range', undoExpired: 'ledger.undo_expired',
  undoExtensionLimit: 'ledger.undo_extension_limit', cursorInvalid: 'ledger.cursor_invalid',
} as const;

export type Direction = 'income' | 'spending';
export interface WireCreateTransactionRequest { readonly accountId: string; readonly date: string; readonly direction: Direction;
  readonly amount: WireMoney; readonly payee: string; readonly note: string | null }
export interface WireEditTransactionRequest extends WireCreateTransactionRequest { readonly version: string }
export interface WireTransaction { /* exactly TransactionDto */ }
export interface WireTransactionListItem extends WireTransaction { readonly balanceAfter: WireMoney }
export interface WireTransactionPage { readonly items: readonly WireTransactionListItem[]; readonly balance: WireMoney;
  readonly pageSize: number; readonly nextCursor: string | null }
export interface WireTransactionDeletion { readonly transactionId: string; readonly undoUntil: string;
  readonly undoRemainingMilliseconds: number; readonly extensionsLeft: number }

/** Client model: amount positive, direction gives the sign; no actor members (Q2 B). */
export interface Transaction { readonly id: string; readonly accountId: string; readonly date: string;
  readonly direction: Direction; readonly amount: Money; readonly payee: string; readonly note: string | null;
  readonly version: string }
export interface TransactionLine extends Transaction { readonly balanceAfter: Money }
export interface TransactionPage { readonly items: readonly TransactionLine[]; readonly balance: Money;
  readonly pageSize: TransactionPageSize; readonly nextCursor: string | null }
/** The answer to a delete or an extension; undoUntil is not kept (D4). */
export interface Deletion { readonly transactionId: string; readonly remainingMs: number; readonly extensionsLeft: number }

export interface TransactionInput { readonly accountId: string; readonly date: string; readonly direction: Direction;
  readonly amount: Money; readonly payee: string; readonly note: string | null }

export type ListTransactionsResult = { readonly kind: 'ok'; readonly page: TransactionPage }
  | { readonly kind: 'not-found' } | { readonly kind: 'cursor-invalid' } | LedgerFailure;
export type GetTransactionResult = { readonly kind: 'ok'; readonly transaction: Transaction } | { readonly kind: 'not-found' } | LedgerFailure;
type WriteRefusal = { readonly kind: 'invalid' } | { readonly kind: 'currency-mismatch' }
  | { readonly kind: 'balance-out-of-range' } | { readonly kind: 'not-found' };
export type CreateTransactionResult = { readonly kind: 'created'; readonly transaction: Transaction } | WriteRefusal | LedgerFailure;
export type EditTransactionResult = { readonly kind: 'saved'; readonly transaction: Transaction } | WriteRefusal
  | { readonly kind: 'changed' } | { readonly kind: 'unchanged' } | LedgerFailure;
export type DeleteTransactionResult = { readonly kind: 'deleted'; readonly deletion: Deletion }
  | { readonly kind: 'not-confirmed' } | { readonly kind: 'not-found' } | { readonly kind: 'changed' }
  | { readonly kind: 'balance-out-of-range' } | LedgerFailure;
export type UndoResult = { readonly kind: 'restored'; readonly transaction: Transaction } | { readonly kind: 'expired' }
  | { readonly kind: 'not-found' } | { readonly kind: 'balance-out-of-range' } | LedgerFailure;
export type ExtendResult = { readonly kind: 'extended'; readonly deletion: Deletion } | { readonly kind: 'expired' }
  | { readonly kind: 'limit' } | { readonly kind: 'not-found' } | LedgerFailure;

export function listTransactions(accountId: string, pageSize: TransactionPageSize, cursor: string | null, deps?: LedgerDeps): Promise<ListTransactionsResult>;
export function getTransaction(transactionId: string, deps?: LedgerDeps): Promise<GetTransactionResult>;
export function createTransaction(input: TransactionInput, deps?: LedgerDeps): Promise<CreateTransactionResult>;
export function editTransaction(transactionId: string, version: string, input: TransactionInput, deps?: LedgerDeps): Promise<EditTransactionResult>;
export function deleteTransaction(transactionId: string, deps?: LedgerDeps): Promise<DeleteTransactionResult>;
export function undoTransactionDelete(transactionId: string, deps?: LedgerDeps): Promise<UndoResult>;
export function extendTransactionUndo(transactionId: string, deps?: LedgerDeps): Promise<ExtendResult>;
export function parseTransaction(body: unknown): Transaction | null;
export function parseTransactionPage(body: unknown, accountId: string, pageSize: TransactionPageSize): TransactionPage | null;
/** G3 clarification 2026-12-13 (T417-10, M417-03 (d)): null unless transactionId equals requestedId. */
export function parseDeletion(body: unknown, requestedId: string): Deletion | null;
```

**Rules** (the #342 D3 rules apply: fixed paths, `apiFetch`, explicit JSON content type, 15 s timeout, read as `unknown`, fail closed, no module state, problem bodies read for `code` only):
- **Paths:**
  - `/api/ledger/accounts/${enc(accountId)}/transactions?pageSize=${size}` plus `&cursor=${enc(cursor)}` when a cursor is given;
  - `/api/ledger/transactions`;
  - `/api/ledger/transactions/${enc(id)}`, `…/undo` and `…/undo-extension`.
  
  Every id must be a lower-case canonical UUID, else `failed` with no request. A cursor must match `^[A-Za-z0-9_-]{1,96}$` (the contract pattern), else `cursor-invalid` with no request. The cursor is sent back exactly as received.
- **Requests:**
  - Bodies are built from `TransactionInput`. `amount` is `{ amountMinor: toWireAmount(minor), currency }`, with the currency of the account in the request (the destination's on a move, Q-2 B of #413).
  - `note` is always sent: `null` when the typed note is empty after trimming, otherwise exactly as typed. `payee` is sent exactly as typed; the server trims and decides.
  - The edit adds `version` exactly as received.
  - `deleteTransaction` sends `DELETE` with header `Decisya-Confirm: delete` and no body. It is the one place that header literal exists. `undo` and `undo-extension` send `POST` with no body and no content type.
- **Parsers:**
  - `id` and `accountId` are canonical UUIDs, and every item's `accountId` equals the requested account.
  - `date` matches `^[0-9]{4}-[0-9]{2}-[0-9]{2}$`, and `direction` is one of the two values.
  - `amount.amountMinor` passes `fromWireAmount` and is at least 1. The amount's currency is known to `exponentOf` and equals `balance.currency` and `balanceAfter.currency`.
  - `payee` is a string. `note` is a string or `null`. `version` matches `^[1-9][0-9]{0,15}$`. `createdBy` and `lastEditedBy` must be present and are dropped.
  - `pageSize` equals the requested size. `nextCursor` is `null` or matches the cursor pattern.
  - `undoRemainingMilliseconds` and `extensionsLeft` are non-negative safe integers. `undoUntil` is a string and is dropped.
  - **The answer must be about the transaction that was asked for** (G3 clarification 2026-12-13, T417-10, M417-03 (d)):
    - `deleteTransaction(id)` and `extendTransactionUndo(id)` call `parseDeletion(body, id)`, which fails when `transactionId !== id`;
    - `undoTransactionDelete(id)` fails when the restored transaction's `id !== id`;
    - each mismatch gives `failed`, so no undo entry opens, an existing entry's deadline is not re-based, and the restore is not reported.
  - Any failure fails the whole answer.
- **Status mapping:**

  | Call | Status and code | Kind |
  | --- | --- | --- |
  | list | 400 `cursor_invalid` | `cursor-invalid` |
  | list | 400 with any other code | `failed` |
  | list | 404 | `not-found` |
  | create, edit | 400 `currency_mismatch` | `currency-mismatch` |
  | create, edit | 400 with any other code | `invalid` |
  | create, edit | 404 | `not-found` |
  | create, edit | 409 `balance_out_of_range` | `balance-out-of-range` |
  | edit | 409 `transaction_changed` | `changed` |
  | edit | 409 `transaction_unchanged` | `unchanged` |
  | delete | 400 `confirmation_required` | `not-confirmed` |
  | delete | 404 | `not-found` |
  | delete | 409 `transaction_changed` | `changed` |
  | delete | 409 `balance_out_of_range` | `balance-out-of-range` |
  | undo | 410 | `expired` |
  | undo | 404 | `not-found` |
  | undo | 409 `balance_out_of_range` | `balance-out-of-range` |
  | extension | 410 | `expired` |
  | extension | 409 `undo_extension_limit` | `limit` |
  | extension | 404 | `not-found` |
  | any | an unknown 409 code, an unusable success body | `failed` |
  | any | 401, 403, 429, 5xx, network error, timeout | `LedgerFailure` as #342 |

## D4 – The undo countdown: server time only, one page clock, event-scheduled

**Decision: the deadline is the server's `undoRemainingMilliseconds`, counted on one local clock that never runs backwards. The server's `undoUntil` is never used.**
- `undoUntil` is a server wall-clock instant. Comparing it with the browser's wall clock needs the two clocks to agree; they do not (skew, time zone, a clock the person moved). `undoRemainingMilliseconds` is relative to the server's own `now` of the same request (#413 R-W17 in the DTO), so it needs no agreement.
- **Local deadline = the page-clock instant at which the request was sent + `undoRemainingMilliseconds`.** The send instant comes before the server's `now`, so the local deadline is never later than the server's: the screen ends a window up to one round trip early, never late. The server still decides: an undo that the screen still offers but the server refuses with 410 shows the fixed "too late" message.
- Each extension response re-bases the deadline the same way (its own send instant + its `undoRemainingMilliseconds`). The page never adds 60 s itself.
- **The entry is the one that was asked about** (G3 clarification 2026-12-13, T417-10). An entry is created only from a delete answer whose `transactionId` equals the id bound in the delete dialog. It is re-based only from an extension answer for its own id, and ended as restored only from an undo answer for its own id. D3's parsers enforce this, so a mismatched answer reaches the reducer as `failed`.

**`src/transactions/page-clock.ts`, the one browser clock of the page (named exception to R-W17):**

```ts
export interface PageClock {
  /** Milliseconds on a clock that never runs backwards (see the rule below). */
  now(): number;
  /** The person's local calendar date, YYYY-MM-DD (Q11: the add form's prefill only). */
  localDate(): string;
}
export function createBrowserClock(): PageClock;
```

- `now()` keeps the last `performance.now()` and `Date.now()` readings. Each call advances by the **larger** of the two deltas, and a negative wall-clock delta counts as 0.
  - Why: in some browsers and operating systems the monotonic clock pauses during system sleep. The wall clock catches that up, so after a laptop lid is closed and opened the panel shows the true remaining time instead of time the server no longer grants.
  - A wall clock moved backwards never adds time.
  - Residual: a wall clock moved *forward* by the person ends a window early on screen. The server may still accept an undo then, but the screen no longer offers it (accepted: rare, and the transaction stays out of the balance as the person asked).
- `localDate()` reads `new Date()` with `getFullYear`/`getMonth`/`getDate` (local zone) and pads the parts. That is Q11's local date; a one-day difference from the server's UTC date is accepted.
- Components receive the clock as a prop (`TransactionsPage` creates one per mount; tests pass their own). Nothing else in `src/transactions/**` reads `Date`, `Temporal` or `performance`.

**`src/transactions/undo-time.ts`** is pure and handles no amount, so it is the named R-W1 exception, like `calendar-date.ts`. It imports nothing and is imported only by `undo-model.ts` and `UndoPanel.tsx`:
- `remainingSeconds(ms)` is `Math.ceil(ms / 1000)` and never negative.
- `clockText(ms)` gives `m:ss`, so 60 000 reads "1:00", 59 900 reads "1:00", 100 reads "0:01" and 0 reads "0:00".
- `spokenDuration(ms)` gives "1 minute 25 seconds", "30 seconds" or "1 minute".
- `nextSecondBoundary(remainingMs)` gives the ms until the displayed second next changes.
- `WARNING_LEAD_MS = 30_000` is Q4's constant: the screen's own rule, not a server value.

**`src/transactions/undo-model.ts`** is a pure reducer and the only state of the undo offer:

```ts
export interface PendingUndo {
  readonly transactionId: string;
  readonly subject: { readonly payee: string; readonly date: string; readonly amountText: string }; // bound at "Delete" (S393-02 pattern)
  readonly order: number;            // local sequence of the deletion, for the ordinal fallback (Q9)
  readonly deadline: number;         // PageClock ms
  readonly generation: number;       // 0 after the delete, +1 per successful extension
  readonly warnedGeneration: number | null;
  readonly extensionsLeft: number;   // the server's; never a constant (Q4)
  readonly phase: 'pending' | 'busy' | 'ended';
  readonly endReason: 'expired' | 'too-late' | 'gone' | null;
}
export type UndoEvent =
  | { kind: 'deleted'; id: string; remainingMs: number } | { kind: 'warning'; id: string; canExtend: boolean }
  | { kind: 'extended'; id: string; remainingMs: number; extensionsLeft: number } | { kind: 'limit'; id: string }
  | { kind: 'expired'; id: string } | { kind: 'too-late'; id: string } | { kind: 'gone'; id: string }
  | { kind: 'restored'; id: string };
export function undoReducer(state: UndoState, action: UndoAction): UndoState; // UndoState = { entries, announcement: { seq, events } | null }
export function nextWakeAt(entries: readonly PendingUndo[], now: number): number | null;
export function undoLabels(entries: readonly PendingUndo[]): ReadonlyMap<string, UndoLabel>; // Q9
```

- **`advance(now)`** is the only action that looks at time. For each `pending` entry (never `busy`):
  - when `deadline - now <= WARNING_LEAD_MS` and `warnedGeneration !== generation`, it emits one `warning` and sets `warnedGeneration = generation`;
  - when `deadline - now <= 0`, it emits one `expired` and sets `phase = 'ended'`;
  - when one wake crosses both points at once (a sleeping tab), only `expired` is emitted.
  
  The events of one wake are announced together as one message (D5).
- **The warning re-arms per deadline (Q4 clarified):** a successful extension sets a new `deadline`, `generation + 1` and `extensionsLeft` from the response. The next warning is therefore due 30 s before the new deadline. Extending at 25 s left gives 85 s, so the next warning comes 55 s later. A window extended three times gets exactly four warnings.
- **In flight:** while Undo or Add time is in flight the entry is `busy`. Its countdown keeps showing, but it does not end on the local clock; the server's answer decides.
- **Several pending deletions (Q9):** entries are keyed by transaction id, each with its own deadline, warning, Undo and Add time. There is no cap (Q9's accepted risk).
- **Ended entries** stay as text (the end message, no controls) until the page's next successful write. Then they are cleared, so the panel does not grow without bound.
- **Nothing outlives the page (Q6):** the state is a `useReducer` in `TransactionsPage`.
  - No storage, no context above the route, no portal, no `history` state, no `beforeunload` and no router blocker. Leaving or reloading never blocks.
  - Unmount clears the timer, and `App`'s `pagehide` handler (M342-03) unmounts the page.
  - Nothing is sent on unmount: the API has no "finalise" route, and an unanswered offer simply expires on the server.

**Scheduler (in `UndoPanel.tsx`; the only `setTimeout` of the folder, and no `setInterval`):**
- One timeout for the whole panel, set to `nextWakeAt(entries, clock.now())`: the earliest of the next displayed-second change of any entry, the next warning point and the next deadline.
- On each wake the panel reads `clock.now()` once, stores it as its own render state (so only the panel re-renders each second, not the list) and dispatches `advance(now)`.
- The panel also wakes on `visibilitychange` to `visible`, because background tabs throttle timers.
- No tick is counted: every value is recomputed from the clock. Throttling, a late timer or a sleeping tab cannot drift the countdown. There is no network polling.

## D5 – Live regions, focus and names (WCAG 2.2.1, 4.1.3, 2.4.3)

**Exactly two polite live regions, both always mounted** (empty until used, Story 9 "mounted before it is filled"), plus the existing alert pattern:

| Region | Element | Says (once per event) |
| --- | --- | --- |
| Page status | `<div role="status">` under the h1 | "Transaction added: …", "Moved to <bdi>account</bdi>." (with a link to that account's page), "N more lines shown.", "The end of the list is reached.", "The list changed and was reloaded from the start." |
| Undo announcer | `<div role="status">` inside the undo section, outside the list of entries | deleted, warning, extended, limit, ended, too late, gone, restored (the texts of D7) |
| Alerts | `ProblemAlert` (`role="alert"`, moved to `src/shared/`) in the form, dialog, panel entry or page it concerns | the refusals of D7 |

- **Announcer mechanics:** each message is rendered as a single new keyed `<p key={seq}>` that replaces the previous one. Screen readers announce an added node, so two equal texts in a row are still announced. The events of one wake (two warnings due at the same instant) are joined into one message, so neither overwrites the other.
- **No per-tick announcement:** each entry's countdown is `<span role="timer">` (implicit `aria-live="off"`) **outside** both live regions. Its text changes every second, visibly, and is never announced.
- **The warning state is also visible as text:** "Ending soon" next to the timer (not colour alone), from the warning point to the end or the next extension.
- **Undo section:** a `<section aria-labelledby>` with an h2 "Pending deletions". It is placed after the current balance and before the add form, so it is near the top. The h2 and the list render only while at least one entry exists; the announcer is always in the DOM. Each entry is an `<li>` holding:
  - the subject (payee in `<bdi>`, date, amount);
  - "Undo available for" with the timer;
  - "N extensions left", or the limit sentence;
  - the "Undo" and "Add time" buttons.
- **Names (Q9, Story 5):** `undoLabels` gives each entry the shortest distinguishing label:
  - the payee alone when no other pending entry has the same payee. **"Same" is decided on a normalised key** (G3 clarification 2026-12-13, S417-01, T417-04): NFC, then the default-ignorable code points removed (U+00AD, U+200B to U+200F, U+202A to U+202E, U+2060 to U+2069, U+FEFF), then lower-cased. So "ACME" and "ACME" + U+200B count as the same payee. The label still shows the payee exactly as typed; the key is used only for this decision;
  - otherwise payee, date and amount;
  - and when those are all equal, "first of two", "second of two" by deletion order.
  
  Buttons render the label in visually hidden text after the visible word, with the payee inside `<bdi>` (the `AccountList` pattern): "Undo deletion of Albert Heijn", "Add 1 minute to the undo of Albert Heijn". Announcer messages use the same label, built from parts with the payee in `<bdi>`. Labels are recomputed on render, so a name can grow when a second same-payee deletion arrives; it never shrinks to a name another entry has.
- **At the limit (Q4):** "Add time" stays in place and in the tab order, with `aria-disabled="true"` and `aria-describedby` pointing to the visible sentence "You cannot add more time. The undo ends when the countdown reaches 0:00." Activating it sends nothing. Keeping the button keeps focus where it was after the last extension and never drops it to the body (`disabled` would, in Firefox: the #342 D6 rule).
- **Focus:**

  | Outcome | Focus goes to |
  | --- | --- |
  | Delete confirmed | the new entry's "Undo" (the row is gone) |
  | Add time succeeded | stays on "Add time" |
  | Undo succeeded | the restored line when it is on the reloaded first page (each line `<li tabIndex={-1}>`), else the list's h2 "Transactions" |
  | An entry ends (expiry, too late, gone) | the list's h2, **only when focus was inside that entry**; otherwise focus is not moved |
  | Edit saved | the line's Edit button when the line is on the reloaded first page, else the list's h2 |
  | Move saved | the list's h2 (the line left this account) |
  | Add succeeded | the form's first field (date), for the next entry |
  | Show more | the first new line |
  | Dialog cancelled (Escape or Cancel) | the control that opened it |

  An entry that ends never moves focus away from someone typing in the add form. G1 Story 4 states the end case without that condition; see Note G-2.
- **One mechanism per success** (#342 D6), with G1's named exceptions:
  - add: status, plus focus to the date field, which reads no new content;
  - edit: focus only;
  - move: status;
  - delete and undo: announcer **and** focus, as G1 Story 4 requires.
- **Dialogs** are native `<dialog>` with `showModal()` (the `DeleteAccountDialog` pattern): the page is inert behind them, so there is no focus trap of our own. Escape is handled by the page through `onCancel` with `preventDefault`. They are rendered inside the page subtree, never in a portal.

## D6 – Components and state

```text
src/Decisya.Web/src/
  shared/                      moved out of accounts/ (both screens use them; no copies)
    calendar-date.ts           isValidCalendarDate (moved, unchanged) + isBefore(a, b); the R-W1 exception moves with it
    ProblemAlert.tsx           moved unchanged
    isolated-text.ts           isolatedText(text): the one helper for plain-text sinks (G3 clarification 2026-12-13,
                               T417-02, M417-01 (b)): removes U+061C, U+200E, U+200F, U+202A to U+202E and U+2066 to
                               U+2069, then wraps the result in U+2068 … U+2069; pure, imports nothing
    messages.ts                SIGN_IN_LABEL, SESSION_ENDED, TOO_MANY_REQUESTS re-used by both screens
  transactions/
    TransactionsRoute.tsx      reads :accountId, canonical-UUID check, keys the page by id
    TransactionsPage.tsx       route element; holds all state: load view, accounts, register, page size,
                               undo reducer, open dialog, page status; one PageClock; the two live regions
    TransactionList.tsx        the lines (ul), History tag, Edit/Delete per line, page-size select, Show more
    AddTransactionForm.tsx     date (prefilled, Q11), direction, amount + currency, payee, note
    EditTransactionDialog.tsx  native modal: the same fields + account select (move), conflict reload
    TransactionFields.tsx      the shared field set (no state of its own)
    DeleteTransactionDialog.tsx native modal: names date, payee, amount; Q6 sentence; focus on Cancel
    UndoPanel.tsx              the pending list, the scheduler, the announcer
    page-clock.ts              D4 (the one browser clock)
    undo-model.ts, undo-time.ts D4 (pure)
    register-model.ts          pure: appendPage (dedupe by id, snapshot check), isHistory, lineLabel, signedAmountText
    form-model.ts              pure: validateTransaction (D8)
    alert-view.ts, messages.ts D7
```

- **State lives in `TransactionsPage`** (`useState` and one `useReducer` for the undo offer). There is no new global store, no context and no module-level state; `ledger.ts` stays stateless. Reason: the page is the only consumer, and Q6 wants everything gone when the page goes. #394's set-balance dialog will be one more dialog in the same page (its input: "Public surface" below).
- **Load sequence guard:** a sequence ref, as `AccountsPage.reload` does, so a late answer never overwrites a newer one. An `alive` ref stops updates after unmount.
- **Page structure (fixed order):**
  1. h1 "Transactions: <name>", then the "Back to accounts" link;
  2. "Current balance: <formatMoney(balance)>";
  3. the page status region;
  4. the undo section (D5);
  5. h2 "Add a transaction" with the form;
  6. h2 "Transactions" with the "Lines per page" select, the list or "There is no transaction yet.", then "Show more" or "The end of the list is reached.".
  
  The add form comes before the list: with 50 to 100 lines of two buttons each, a form after the list would sit behind 100 to 200 tab stops. G5 asserts this order. #342 put its list first; its four-account list is short.
- **The list is a `<ul>`, not a table** (#342 D6: a table does not reflow at 320 CSS px without horizontal scrolling). Each `<li>` reads in G1 Story 9's order:
  1. date;
  2. payee (`<bdi>`);
  3. "Income" or "Spending" and the signed amount ("+10.00 EUR" / "-45.50 EUR", from `formatMoney`, with the sign as text);
  4. "Balance after: …";
  5. the History tag with its explanation (D2), when it applies;
  6. the note (`<bdi>`, CSS `white-space: pre-line`, so line breaks stay text);
  7. "Edit" and "Delete", whose hidden text names payee, date and amount.
- **Text only:** payee, note and account names render as React text nodes inside `<bdi>`. Nothing builds HTML (S413-08, T413-20, Story 6). Long text wraps (`overflow-wrap: anywhere`) so the page has no horizontal scroll at 320 CSS px.

## D7 – Fixed messages per outcome (Story 8)

Every text is a constant or a builder in `src/transactions/messages.ts`, in English (A4). `alert-view.ts` maps each result kind to one view. The only server values shown are the account name, the transaction's own date, payee, note and amount, and the server's numbers of remaining time and extensions left. Never a code, status, title, detail, trace id or header.

| Call | Result | Where | Text and behaviour |
| --- | --- | --- | --- |
| load (accounts and register) | `not-found`, a malformed id, an id missing from the list | page | h1 "Account not found", "This account does not exist or is not available to you.", link back to Accounts; title "Account not found – Decisya"; no retry |
| load | `failed` (5xx, network, timeout, unusable body, currency disagreement) | page | "The transactions could not be loaded. Reload the page to try again." |
| load | `forbidden` | page | "Transactions are not available to you." and `onForbidden()` (the manifest re-fetch, once, ADR-0008 am. 1 point 4): the route becomes the denial page if the key is gone |
| any | `session-ended` | where it happened | `SESSION_ENDED` with the "Sign in" link (`ProblemAlert`) |
| any | `rate-limited` | where it happened | "Too many requests. Wait a moment and try again." (G1 text; no automatic retry) |
| any write | `forbidden` | where it happened | "This change could not be made. Reload the page and try again." and `onForbidden()`. Not #342's owner-only text: members write here (Note G-1) |
| any write | `failed` | where it happened | "Something went wrong. Try again." The list is reloaded once (the write may have happened) |
| create, edit | `invalid` | the form | "Check the fields and try again." Typed values stay |
| create, edit | `currency-mismatch` | the amount field | "This account uses a different currency. Reload the page and try again." The account list is reloaded |
| create, edit, delete, undo | `balance-out-of-range` | the amount field, the dialog or the panel entry | "This would take the balance beyond the largest amount that can be kept." Nothing changes; an undo entry stays pending |
| edit | `changed` | the dialog | "Someone changed this transaction while you were editing it. Nothing was saved." plus a "Reload the latest version" button. The values stay until it is used; it calls `getTransaction` and replaces the form and the `version`, and focus moves to the first field. If that answers `not-found`: the row below |
| edit | `unchanged` | the dialog | "Nothing was changed." The dialog stays open |
| edit, create | `not-found` | dialog or form, then page | "This transaction or account no longer exists." The dialog closes and the list reloads |
| delete | `not-confirmed` | the dialog | "The deletion was not confirmed. Try again." |
| delete | `not-found` or `changed` | page | "This transaction or account no longer exists." / "Someone changed this transaction. The list has been reloaded." The dialog closes, the list reloads and no undo entry opens |
| undo, add time | `expired` (410) | panel entry → ended | "It is too late to undo. The transaction stays deleted." Announced once; controls removed |
| undo, add time | `not-found` (404) | panel entry → ended | "This deletion can no longer be undone here." Announced once; controls removed; list reloaded (Note G-3) |
| add time | `limit` (409) | panel entry | the limit sentence of D5; `extensionsLeft` reads 0; countdown unchanged |
| list (Show more) | `cursor-invalid` | page | reload from the first page once, keeping the size; a second `cursor-invalid` gives the load `failed` text |

**Undo announcer texts:**
- deleted: "Transaction deleted: {label}. You can undo it for {spokenDuration(remainingMs)}." The duration comes from the server's value, so it reads 60 seconds today.
- warning: "The undo of {label} ends in 30 seconds. You can add one more minute.", or at the limit "The undo of {label} ends in 30 seconds and cannot be extended."
- extended: "Added one minute. The undo of {label} ends in {spokenDuration}. {n} extensions left." (singular "1 extension left")
- limit: "You cannot add more time to the undo of {label}."
- ended: "The undo window of {label} has ended. The transaction is deleted." It never says erased or removed (#413 Q-3 C residual).
- restored: "Transaction restored: {label}."

**Delete dialog** (Q6 A):
- name: "Delete this transaction?";
- description: "{date}, {bdi payee}, {amount}. The balance changes at once. You can undo the deletion for 60 seconds, and only while this page stays open.";
- buttons: "Cancel" (initial focus), then "Delete transaction".

"60 seconds" and "1 minute" mirror #413's `TransactionLimits.UndoWindow`, which is not on the wire before a delete (see "Public surface"). The countdown itself always uses the server's value.

## D8 – Amount entry, direction, date, payee and note (Q5, Q8, Q11, A1 to A3)

- **One converter:** `parseMajorToMinor`, `exponentOf`, `formatMoney`, `minorToMajorText` and `toWireAmount` from `src/money/` (the #342 public surface). There is no copy and no floating point (R-W1).
- **`validateTransaction(values, currency)`** in `src/transactions/form-model.ts` is pure and returns field errors in field order or a `TransactionInput`:
  - **Direction:** a `<fieldset>` with legend "Income or spending" and two radio buttons, **none checked** (Q8 A). Missing gives "Choose Income or Spending."
  - **Amount:** the trimmed text starting with `-` or `+` gives "Enter the amount without a sign, and choose Income or Spending." (Q8 A). Otherwise `parseMajorToMinor(text, exponentOf(currency))` decides:
    - `empty` gives "Enter an amount.";
    - `not-a-number` gives "Enter the amount as a number, for example 45.50.";
    - `too-many-decimals` gives "{CODE} allows at most {n} decimal places.";
    - `out-of-range` gives "The amount is too large.";
    - `minor === 0n` gives "Enter an amount greater than 0.".
    
    The text input uses `inputMode="decimal"` and is never `type="number"` (#342 D6).
  - **Currency:** the account's currency is part of the amount's label ("Amount in EUR") and shown as text. There is no currency control. **The currency is read at validation time from the account selected at that moment**, so no parse result outlives an account change (A1).
  - **Date:** `isValidCalendarDate` (moved to `src/shared/`). A text input with the hint "Format YYYY-MM-DD", never `type="date"` (#342 D6). The add form prefills `clock.localDate()` on mount and after each successful add (Q11 A). The server keeps the range (1990-01-01 to its today + 365).
  - **Payee:** trimmed, 1 to 80 code points (`[...text].length`, the `validateName` rule). Plain `<input type="text" autoComplete="off">`, no list and no `maxLength` (Q5 A).
  - **Note:** `<textarea autoComplete="off">`. Trimmed length is 0 to 500 code points; empty after trimming is sent as `null`. Line breaks are allowed.
- **Field errors** are text next to the field, tied by `aria-describedby`, with `aria-invalid="true"`. Focus goes to the first invalid field and nothing is sent. **Double submit:** an in-flight ref plus `aria-disabled="true"` (#342 D6).
- **Move in the edit dialog** (Story 3):
  - An "Account" `<select>` lists the current account first ("Everyday (EUR), current") and then the space's other accounts, each as "{name} ({CODE})" from the loaded account list.
  - An `<option>` label is plain text and cannot hold `<bdi>`. **Each label is built as `` `${isolatedText(account.name)} (${account.currency})` ``, with ", current" for the current account** (G3 clarification 2026-12-13, T417-02, M417-01 (b)). The `<option>` `value` is the account id. No other plain-text sink of member text exists on the page: the title holds no name (D1), and accessible names use visually hidden `<bdi>` text, never `aria-label` or `title`.
  - When the selection changes to an account with another currency, a sentence appears in a polite live region inside the dialog, before Save: "This account uses JPY. The amount is not converted: 45.50 EUR becomes 45.50 JPY." It uses the typed text, never a converted value.
  - The amount label changes to "Amount in JPY", and the amount is checked again at once against the new exponent.
  - The request carries the destination id and `{ amountMinor, currency: 'JPY' }` of the typed text.
  - The current account with nothing else changed is sent as is, and the server's `unchanged` applies.

## D9 – Paging (Q1, Q10)

- **Page size:** a labelled `<select>` "Lines per page" with exactly `TRANSACTION_PAGE_SIZES` (10, 50, 100) and the default 50, held in page state only (a reload of the browser page starts at 50 again). A change reloads from the first page.
- **Show more:** `listTransactions(accountId, size, nextCursor)`, then `register-model.appendPage(current, next)`:
  - **Snapshot check:** if `next.balance` differs from the shown balance (amount or currency), the account changed between the two reads. The loaded lines would then mix two snapshots, so the page discards them, reloads from the first page with the same size and says "The list changed and was reloaded from the start." Without this, older lines' `balanceAfter` could disagree with the shown balance (A8).
  - Otherwise the next lines are appended. A line whose id is already shown is dropped (keyset pages never repeat a row that kept its position; an edit of another person's date can move one).
  - Focus moves to the first new line, and the page status says "{n} more lines shown." With no `nextCursor` the button is removed and "The end of the list is reached." is shown as text (and announced once when reached through Show more).
- **After any successful write** (add, edit, move, delete, undo) the page reloads the account list and the register from the first page, **keeping the selected size** (Q10 A). Loaded pages are dropped. An extension changes no line and reloads nothing.

## D10 – E2E with a controlled clock

**Clock: Playwright's built-in clock API on `page.clock`** (`@playwright/test` 1.65.0, already pinned; no new package). The methods used:
- `page.clock.install({ time })` before `page.goto` of the transactions page, then `page.clock.pauseAt(...)` once the page is loaded. Sign-in uses the existing `signIn` helper before the install, as the #393 test with `page.clock.setFixedTime` does today.
- `page.clock.runFor(ms)` to step through the window, firing each due timer in order: 59 900 ms (Undo still there), then 100 ms (gone); 30 000 ms (the first warning).
- `page.clock.fastForward(ms)` to model a throttled or sleeping tab: one late wake, every due event resolved from the clock.
- `page.clock.setSystemTime(time)` to move only the wall clock, which models a monotonic clock that paused during system sleep (D4's catch-up rule).

**Two layers, as in #342 D9:**
1. **Stubbed states (`page.route`), the main layer, in both browsers:** `e2e/transactions.spec.ts` with `e2e/transaction-stubs.ts`. Bodies are typed with `satisfies WireTransactionPage`, `WireTransaction` and `WireTransactionDeletion`, so a client type drift breaks the e2e typecheck. It covers:
   - every timing scenario of Stories 4 and 5 under the clock: the 1:00 start; the 59.9 s / 60 s edge; four warnings for three extensions; ten extensions with "0 extensions left" and the eleventh blocked; the limit text and warning; a 409 limit; 410 and 404 on undo and on add time; two and three pending entries, same payee, same payee, date and amount;
   - the paging cases, every Story 8 row, the hostile texts of Story 6, the move currency sentence, the version conflict and reload, and double submits;
   - Q6: a reload with a pending entry, then no panel, and storage, IndexedDB and cookies unchanged;
   - the 320 px reflow and the keyboard-only paths.
   - **Announcements are counted:** `page.addInitScript` installs a `MutationObserver` on the two regions that records each added message node into an array the test reads. The tests assert the exact sequence and that no node is added between events (the "never one per tick" sentence of NFR-102).
   - Route stubs for the register must not be swallowed by the accounts stub's pattern (`**/api/ledger/accounts…`): `transaction-stubs.ts` registers its routes after `stubLedger`, with path-exact predicates.
2. **Real-stack journey, small, in both browsers:** `e2e/transactions-journey.spec.ts`, with the path logic in `e2e/transactions-journey.ts` (no Playwright import, so Vitest can pin it, the R-W16 shape).
   - It proves the real round trip through the BFF in a browser: `POST` with `X-XSRF-TOKEN`; `PUT` with `version`; `DELETE` with `X-XSRF-TOKEN` **and** `Decisya-Confirm: delete` (observed with `page.waitForRequest`, answered by the real server); one undo; one real extension; a final delete left pending.
   - **Order is explicit, not alphabetical:** `playwright.config.ts` gains projects `firefox-ledger` and `chromium-ledger` (`testMatch: 'transactions-journey.spec.ts'`, `dependencies: ['firefox']` / `['chromium']`), and the base projects `testIgnore` that file. The journey therefore runs after the accounts journey of the same user. On CI's fresh stack it finds the empty space that journey leaves, so the accounts journey's required `full` path is never disturbed. `support.ts`'s `accountsOwnerFor` maps the two new project names to the same users (`dev-alice`, `dev-bob`).
   - **Paths:**
     - `own-accounts`, when the space has room for two accounts: create EUR and JPY canary accounts, add, edit, move EUR to JPY with the amount re-entered, delete, undo, extend, delete. **CI requires it** (`GITHUB_ACTIONS === 'true'`, the #342 flag).
     - `existing-account`, otherwise: the first listed account, with the same steps and no move.
     
     Each path asserts its exact set of proven facts and prints its path line (the R-W16 rules).
   - **Residue:** every transaction the journey adds ends deleted. The last one expires on the server, and its row is purged at that account's next write (#413 Q-3 C). On CI's throwaway stack nothing remains. On a persistent local stack the canary accounts stay, as #393's leftovers do (Note M-2).
- **Axe (Story 9, NFR-102):** `AuditedState` gains eleven `transactions-*` states: `empty`, `lines-with-history`, `add-errors`, `edit-currency-change`, `edit-conflict`, `delete-open`, `undo-time-left`, `undo-warning`, `undo-limit`, `undo-ended`, `not-found`. Each is reached through the stubs plus the clock. The denial page is already audited, and its new path row is `transactions, denial page`. The audited row path is a concrete stub id path; the completeness test matches route patterns (R-W29). The five WCAG tags stay and no rule is disabled.

## Public surface (deliberate) and breaking changes

| Surface | Consumers | Stability rule |
| --- | --- | --- |
| Web address `/accounts/{accountId}/transactions` | users, the account list, #394, EP-07 links later | Public and stable from this release; the BFF must never reserve it |
| `src/api/ledger.ts` transaction functions, result unions, `Wire*` types, key lists | #394, EP-05, EP-06, EP-07, EP-21 screens | Changes with `ledger.json` only, through the lock and the drift test (#342 D7) |
| `src/shared/` (`isValidCalendarDate`, `isBefore`, `isolatedText`, `ProblemAlert`, shared messages) | accounts, transactions, later screens | Additive changes only; `isolatedText` is the one way member text enters a plain-text sink (T417-02) |
| `TransactionsPage` props (`accountId`, `onForbidden`, `clock?`) and its dialog slot | #394 (set-balance dialog per account on this page) | Additive props only |
| `PageHeading` `subject` prop (h1 only; never the title, G3 clarification 2026-12-13), `RouteDef.navigation` | every page | Optional and additive; existing pages unchanged; `documentTitle` unchanged |
| Screen texts "60 seconds" and "1 minute" | users | Mirror #413 `TransactionLimits.UndoWindow` (60 s, pinned by R-413-15). Changing that window needs these texts changed in the same PR |

Everything else in `src/transactions/` is internal to the screen.

**Breaking changes: none for any user or API caller.**
- The account list gains a link per row, a visible change for the #342 users: the owner and the member.
- `accounts.spec.ts`'s tab-order and per-row control counts change (internal).
- The `calendar-date.ts` and `ProblemAlert.tsx` imports in `src/accounts/` move to `src/shared/` (internal).
- No API, contract, cookie or storage entry changes, and the device-storage allow-list is unchanged.

## Decisions

- **D1** Route `/accounts/:accountId/transactions`, gated by the existing key; `RouteDef.navigation`; the page keyed by account id; a `PageHeading` subject in the h1 only, never in the title (T417-05, Marco 2026-12-13), which never moves focus; a per-row link on the account list. **No ADR:** extends #342 D2 and ADR-0008 amendment 1 as written.
- **D2** Account list and register read in parallel; every balance from the register; History derived from `AccountDto.openingDate` with the server's own rule, so no API field is needed; actor members and `undoUntil` dropped at parse. **No ADR.**
- **D3** Seven hand-kept client functions with runtime parsers and the #342 D3 rules; `Decisya-Confirm` set in one place. **No ADR:** the repository's client pattern.
- **D4** Countdown from `undoRemainingMilliseconds` counted on one page clock (monotonic, caught up by the wall clock, never backwards) from the request's send instant; `undoUntil` never used; a pure reducer; one event-scheduled timeout; warnings re-armed per deadline; nothing outlives the page. **No ADR:** R-W17's intent (the server decides time) is kept. The only browser clock reading is confined to one file, for the countdown and for Marco's Q11 prefill.
- **D5** Two always-mounted polite regions plus alerts; keyed message nodes; batched events; `role="timer"` outside live regions; minimal distinguishing labels; the `aria-disabled` Add time at the limit; focus rules that never steal focus from a form. **No ADR.**
- **D6** All state in the page; list not table; add form before the list; `src/shared/` for two moved files. **No ADR.**
- **D7** Fixed messages per result kind. **No ADR.**
- **D8** Unsigned amount with an explicit direction through the #342 converter; currency read at validation time; move sentence in a dialog-local polite region. **No ADR:** applies ADR-0027 in the browser as #342 D4 does.
- **D9** "Show more" with a balance snapshot check; reload from the first page after writes, keeping the size. **No ADR.**
- **D10** Playwright `page.clock` (built in); stubbed layer plus a small real-stack journey ordered by project dependencies. **No ADR**, no workflow or script change.

## Architecture-test rules to add

No new .NET type, so no NetArchTest rule. The boundaries this issue adds are in the SPA and are enforced by ESLint and Vitest static rules. All rows belong to frontend-dev (test-engineer maps them at G5). The existing S-c rule (`dangerouslySetInnerHTML`, `innerHTML`, `eval(`, `new Function`, `localStorage`, `sessionStorage`), the third-party URL rule, R-W13 (CSS tokens), `SpaPackageTests` and `SpaLedgerClientLockTests` stay unchanged and now cover the new folders.

| # | Rule | Scope | Test |
| --- | --- | --- | --- |
| R-W23 | **No floating point and no browser clock in the screen** (R-W1 and R-W17 extended):<ul><li>the ESLint R-W1/R-W17 block adds `src/transactions/**/*.{ts,tsx}` and `src/shared/**/*.{ts,tsx}` (non-test);</li><li>`src/shared/calendar-date.ts` keeps its R-W1 exception (the path moves);</li><li>`src/transactions/undo-time.ts` is exempt from the arithmetic, `Math` and `Number` entries only;</li><li>`src/transactions/page-clock.ts` is exempt from the `Date` entry only.</li></ul>Vitest belt:<ul><li>no `Date`, `Temporal`, `getTime`, `toISOString` and no `performance` outside `page-clock.ts`;</li><li>no `/`, `%`, `Math.` or `parseFloat` outside `undo-time.ts` and `calendar-date.ts`;</li><li>each exception file imports nothing;</li><li>`undo-time.ts` is imported only by `undo-model.ts` and `UndoPanel.tsx`; `page-clock.ts` only by `TransactionsPage.tsx`; `calendar-date.ts` only by the two `form-model.ts` files and `register-model.ts`;</li><li>`src/shared/isolated-text.ts` imports nothing (G3 clarification 2026-12-13);</li><li>`eslint.config.js` still names the globs and exceptions.</li></ul> | `eslint.config.js`, `src/transactions/transactions-boundary.test.ts` | Vitest + lint |
| R-W24 | **Import boundaries:**<ul><li>`src/transactions/**` imports only `react`, `react-router`, `../api/ledger`, `../api/bff` (constants, `loginUrl`), `../money/*`, `../shared/*`, `../PageHeading`, `../routes` and its own files;</li><li>never `../accounts/**`, `../session`, `../legal/**` or `../api/capabilities`;</li><li>only `App.tsx` imports `src/transactions/`;</li><li>`src/accounts/**` gains only `../shared/*` and `../routes` (for `transactionsPathOf`) in its allowed list;</li><li>`fetch(` stays under `src/api/**`.</li></ul> | `src/transactions/transactions-boundary.test.ts`, `src/accounts/accounts-boundary.test.ts` (R-W10 updated) | Vitest |
| R-W25 | **No limit and no undo instant in the screen** (Q4, D4):<ul><li>in non-test `src/transactions/**`, no numeric literal other than `0` and `1` on a line that mentions `extension` or `limit` (case-insensitive);</li><li>`undoUntil` appears in `src/` only in `src/api/ledger.ts` (key list and parser);</li><li>the only numeric time constants in the folder are `WARNING_LEAD_MS` and the ms-per-second factor in `undo-time.ts`, and the "60 seconds" text in `messages.ts`.</li></ul> | `src/transactions/transactions-boundary.test.ts` | Vitest |
| R-W26 | **Text stays text and nothing stays on the device** (Story 6, Q6, S413-08):<ul><li>no `createPortal`, `document.body`, `document.getElementById`, `insertAdjacentHTML`, `outerHTML`, `document.write`, `indexedDB`, `caches.`, `document.cookie`, `window.name`, `history.pushState`, `history.replaceState`, `beforeunload`, `useBlocker`, `setInterval` or `console.` in `src/transactions/**`;</li><li>`setTimeout` only in `UndoPanel.tsx`;</li><li>every `payee`, `note`, `subject.payee` and account `name` rendered in JSX sits inside `<bdi>` (pattern count per file, the S393-02 shape);</li><li>every `<input>` and `<textarea>` has `autoComplete="off"`;</li><li>no `type="number"` and no `type="date"`;</li><li>**G3 clarification 2026-12-13 (T417-05, M417-01 (a), M417-02 (a)):** `document.title` is never set in `src/transactions/**`; in `src/PageHeading.tsx`, `subject` never appears in the `document.title` assignment, and `documentTitle` in `routes.ts` keeps one parameter; no `title=` or `aria-label=` with an expression in `src/transactions/**`;</li><li>**(T417-02, M417-01 (b)):** every `<option>` built from an account name in `src/transactions/**` calls `isolatedText(`. `isolatedText` is defined only in `src/shared/isolated-text.ts`, and its Vitest case asserts that a name holding `U+2069 U+202E` gives exactly one FSI and one PDI, at the ends.</li></ul> | `src/transactions/transactions-boundary.test.ts`; S-c in `src/static-rules.test.ts` unchanged | Vitest |
| R-W27 | **Client and parsers** (R-W9 extended):<ul><li>each parser refuses each malformed member (non-UUID, foreign `accountId`, zero or fractional amount, mixed currencies, bad `version`, bad cursor, wrong `pageSize` echo, negative remaining or extensions, a missing actor member) and ignores unknown members;</li><li>the parsed model holds no `createdBy`, `lastEditedBy` or `undoUntil`;</li><li>every row of the D3 status table maps, plus a thrown fetch and a timeout;</li><li>`DELETE` carries exactly `Decisya-Confirm: delete` and no body;</li><li>POST and PUT carry `Content-Type: application/json`;</li><li>`note` is `null` when blank;</li><li>a non-UUID id or a bad cursor sends nothing;</li><li>the literal `Decisya-Confirm` appears once in `ledger.ts`;</li><li>**G3 clarification 2026-12-13 (T417-10, M417-03 (d)):** a delete or extension answer whose `transactionId` differs from the requested id, and an undo answer whose restored `id` differs, each give `failed`.</li></ul> | `src/api/ledger.test.ts` | Vitest |
| R-W28 | **Contract drift** (R-W7 extended): the key lists and `required` lists of `TransactionDto`, `TransactionListItemDto`, `TransactionPageDto`, `TransactionDeletionDto`, `CreateTransactionRequest` and `EditTransactionRequest` equal the client's; the register's `pageSize` enum equals `TRANSACTION_PAGE_SIZES` and its default equals 50; the cursor pattern and `maxLength` equal the client's; the delete's `Decisya-Confirm` enum is `["delete"]`; the code enum contains every value of `TRANSACTION_CODES`; the seven operations exist with the statuses D3 handles (410 on undo and extension); the lock hash is unchanged | `src/api/ledger-contract.test.ts` | Vitest |
| R-W29 | **Audited pages:**<ul><li>the completeness test matches each route by pattern (`matchPath(route.path, page.path)` from `react-router`), so a parameterised route needs a concrete audited row;</li><li>`TRANSACTIONS_STATES` holds exactly the eleven states of D10, each audited once;</li><li>the navigation still lists exactly the routes with `navigation: true`.</li></ul> | `src/audited-pages.test.ts`, `e2e/audited-pages.ts` | Vitest |
| R-W30 | **Undo model** (NFR-102, Q4, Q9):<ul><li>a seeded table of times over `undoReducer`: one `warning` per generation at `deadline − 30 000`; none when one wake passes both points (only `expired`); `expired` exactly at `deadline` and never while `busy`; an extension re-bases from the send instant and re-arms; three extensions give four warnings; `extensionsLeft` comes only from responses;</li><li>`nextWakeAt` returns the earliest of second change, warning and deadline;</li><li>`undoLabels` gives payee only, then payee, date and amount, then the ordinal, and never two equal labels;</li><li>**G3 clarification 2026-12-13 (S417-01, T417-04):** "ACME" and "ACME" + U+200B pending at once both get date and amount, and so do "ACME" and "acme" and an NFC/NFD pair. The shown payee stays as typed;</li><li>`clockText` and `spokenDuration` edge values (60 000, 59 900, 30 000, 100, 0, 85 000);</li><li>the page clock never goes backwards and takes the wall step when it is larger (fake readings).</li></ul> | `src/transactions/undo-model.test.ts`, `undo-time.test.ts`, `page-clock.test.ts` | Vitest |
| R-W31 | **Form and register models:**<ul><li>every field-error row of Story 2;</li><li>signs refused before parsing;</li><li>the JPY, EUR and KWD exponent table;</li><li>80/81 and 500/501 code points with astral characters;</li><li>a note with line breaks; a blank note gives `null`;</li><li>the currency read from the selected account;</li><li>`appendPage` drops repeated ids and reports a snapshot change on a different balance;</li><li>`isHistory` before, on and after the opening date, and with `null`;</li><li>`isBefore` cases;</li><li>**G3 clarification 2026-12-13 (T417-02):** the `isolatedText` cases:<ul><li>a plain name gives FSI + name + PDI;</li><li>each listed bidi control is removed;</li><li>`U+2069 U+202E` inside a name leaves exactly one FSI and one PDI, at the ends;</li><li>an empty name gives FSI + PDI.</li></ul></li></ul> | `src/transactions/form-model.test.ts`, `register-model.test.ts`, `src/shared/calendar-date.test.ts` (moved), `src/shared/isolated-text.test.ts` (new) | Vitest |
| R-W32 | **Messages:**<ul><li>each D7 row maps to its text;</li><li>no text holds a status number, `code`, `title`, `detail` or `traceId`;</li><li>the announcer texts are built from their arguments only;</li><li>"erased", "removed" and "permanently" appear in no text (#413 Q-3 C).</li></ul> | `src/transactions/alert-view.test.ts` | Vitest |
| R-W33 | **Journey non-vacuity** (R-W16 shape): `chooseTransactionsPath(accounts, limit, requiresFull)` covers every branch; the exact `REQUIRED_FACTS` per path; `GITHUB_ACTIONS` still read only in `e2e/support.ts`; `playwright.config.ts` has the two dependent projects and the base projects ignore the journey file | `src/transactions-journey.test.ts` | Vitest |

## G5 behaviour tests (map to the Done-when)

| Criterion | Tests |
| --- | --- |
| **EP-04#1** add | Stories 1 and 2 stubbed; exponent table; real-stack add; R-W31 (category part: deferred to EP-06, recorded as deferred) |
| **EP-04#2** field checks and display | every field error with a zero-request counter; the Story 6 hostile texts in list, dialog, panel and status; bidi; 320 px; R-W26, R-W31 |
| **EP-04#3** edit and move | stubbed edit, move with the currency sentence, conflict and reload, unchanged, not found; real-stack edit and move (`own-accounts` path) |
| **EP-04#3** delete with undo | the dialog (name, description, Q6 sentence, focus on Cancel, Escape); the countdown from the server value; the 59.9 s / 60 s edge on `page.clock.runFor`; undo restored with focus; end of window; 410 and 404; Q9 entries; Q6 reload; real-stack delete, undo and extension |
| **NFR-101 / NFR-102** (WCAG 2.2.1) | the four-warnings run; ten extensions with 0 left and the eleventh blocked; the limit text and warning; the 409 limit; zero messages between events (observer count); the five axe undo states; `fastForward` and `setSystemTime` wake cases; R-W30 |
| **EP-04#4** own space, same controls, entitlement | owner and member stubbed views (same controls); the denial page with no ledger request; another space's id (stubbed 404 and on the real stack: the other dev user's account id opens the not-found view); a malformed id with no request |
| **EP-04#5** creator and last editor | stored by #413; display deferred to EP-21 (Marco Q2 B); recorded as deferred, not passed; R-W27 shows the members are dropped |
| **Refusals** (Story 8) | one stubbed test per D7 row; R-W32 |
| **Story 9** | keyboard-only add, edit, move, delete, undo and add time; tab order per D6; heading levels; 24 px targets; 200 % zoom and 320 px; the eleven axe states in both browsers; manual screen-reader and visible-focus checks recorded at G5 with their date (#338 M-1/M-2 practice) |
| **The API's tests stay green** | `dotnet test` unchanged suites (no .NET change); `SpaLedgerClientLockTests` green with the unchanged hash |
| **Journey path** | G5 quotes the binding run's path line per browser, and it must read `own-accounts`; one deliberate red run per path is recorded |

## G4 split and interfaces

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | frontend-dev | <ul><li>`src/shared/**` (the moves, `isBefore`) and the `src/accounts/` import updates.</li><li>`src/api/ledger.ts` additions.</li><li>`src/transactions/**`.</li><li>`routes.ts`, `App.tsx`, `PageHeading.tsx`, the `AccountList` link, `styles.css` (tokens only, R-W13).</li><li>`eslint.config.js` (R-W23).</li><li>The Vitest rules R-W23 to R-W33.</li><li>The E2E specs, stubs, journey module, `support.ts`, `audited-pages.ts`, `axe.spec.ts`, `accounts.spec.ts` tab-order updates and `playwright.config.ts`.</li><li>No npm install or package change.</li></ul> |
| 2 | main session | `npm run typecheck`, `lint`, `test` and `build` in `src/Decisya.Web` (VS Code terminal or CLI); the .NET fast suite to show it unchanged |
| 3 | Marco | The E2E run. The binding run is CI's `e2e` job, whose transactions journey path is `own-accounts` in both browsers (and the accounts journey `full`). A local run on a used stack is a check, not the binding run; the shared-Docker rule applies |
| G5 | test-engineer | Maps the rows above and R-W23 to R-W33; routes any test change through frontend-dev (no lane in `src/Decisya.Web/**`) |
| — | backend-dev, identity-dev, platform-dev, devops | **Nothing** |

**Fixed interface:** D1's path, `RouteView`, `RouteDef.navigation`, `transactionsPathOf` and the `PageHeading` prop; D3's exported types, constants and functions; D4's `PageClock`, `PendingUndo`, `UndoEvent` and `WARNING_LEAD_MS`; D7's texts; D10's project names and audited state names.

**Stop-and-report points for G4:**
- If `page.clock` does not fake `performance.now()` in either browser, or React rendering stalls while the clock is paused, stop and report. Do not add a fake-timer package, and do not replace the page clock with `Date.now()` alone.
- If a state cannot reach zero axe violations without a design change (for example `aria-disabled` Add time, or the keyed announcer node), stop and report. No axe rule is disabled.
- If the project-dependency order does not hold in the CI `e2e` job (the path lines show the transactions journey running before the accounts journey of the same user), stop and report. Changing `.github/**` is devops's lane and Marco's decision.
- If any part needs an API field (for example a history flag), stop: that is a contract change for Marco (Note M-1).

## Notes for G1 and G5 (readings of G1 text; no answer from Marco needed)

- **G-1 (Story 8, 403 row):** "the fixed 403 message of the accounts page" is read as **the same mechanism** (fixed text, manifest re-fetch once, denial page when the key is gone), with transaction texts. #342's write-403 text says only the owner can change accounts, which is false here (members write, #413 Q3 A).
- **G-2 (Story 4, end of window):** "focus moves to the page heading of the list" applies when focus was inside the ending entry. Otherwise focus stays where the person is (WCAG 3.2.x: no context change while typing). The announcement is made in both cases.
- **G-3 (Stories 4 and 5, 404 on undo or add time):** a 410 shows "It is too late to undo. The transaction stays deleted." A 404 shows "This deletion can no longer be undone here." and reloads the list. A 404 can also mean another member already undid it, so "stays deleted" could be false (#413: 404 for undone, purged or never deleted).
- **G-4 (Story 5, limit text):** "The undo ends at <time>" is rendered as "The undo ends when the countdown reaches 0:00." next to the live countdown. A clock time would need the server's `undoUntil` against the browser's wall clock and time zone, which D4 rules out.
- **G-5 (Story 3, account control):** "lists only the other accounts" is read as "only accounts of my space": the current account is listed first, selected, so the "move to the same account" scenario can be performed.
- **G-7 (Story 1, title; G3 clarification 2026-12-13):** "the document title names the page and the account" is narrowed to "the document title names the page" (T417-05, Marco). G5 asserts the title "Transactions – Decisya", and that the canary account name is absent from it (M417-05 (c)).
- **G-6 (Story 2, focus after add):** the "status message" option is taken. "Transaction added: {label}." is announced and focus returns to the date field for the next entry; the new line may lie beyond the first page.

## Notes for Marco (no answer needed to proceed; my recommendation and its risks)

- **M-1 History tag without an API change.** Recommendation: keep D2 (derive from `openingDate`).
  - Risk: a mis-tag in a race of milliseconds, display only, fixed by the next reload.
  - The alternative, a `history` flag on `TransactionListItemDto`, is a contract change with its own G2/G3 delta. It is worth it only if EP-07's space-wide list needs the flag anyway.
- **M-2 Local E2E residue.** On a persistent local stack the transactions journey leaves its canary accounts (no transaction remains live) in dev-alice's and dev-bob's spaces. The next local accounts journey then takes `at-limit`.
  - Recommendation: accept, as with #393's leftovers; the binding run is CI's fresh stack.
  - Risk: local runs prove less until the accounts are deleted by hand.
  - Alternative: a real 61 s wait per browser so the journey can delete its accounts (+2 min CI).
- **M-3 The `/transactions` placeholder.** The primary navigation still shows "Transactions" with "This feature is not built yet." (EP-07's space-wide list).
  - Recommendation: leave it to EP-07 (keeps this issue small).
  - Risk: until then a person may look there first. A one-line text change ("Open an account on the Accounts page to see its transactions.") would be a scope addition in this PR.

## Notes for G3

- **New client surface, no new server surface:**
  - seven existing ledger operations through the existing `/api` forwarding;
  - antiforgery on every non-GET (the BFF);
  - `Decisya-Confirm` set only by `deleteTransaction`;
  - BOLA and the tenant filter stay server-side (#413);
  - ids in paths are canonical UUIDs from parsed answers or the checked route parameter;
  - the cursor is sent back exactly as received, after a pattern check.
- **Address and title:**
  - the address carries the account id: an opaque v7 UUID, and a v7 UUID holds its creation time;
  - **G3 clarification (2026-12-13), decided:** the document title stays "Transactions – Decisya" and holds no account name (T417-05, M417-02 (a), Marco: "keep the account name out of the tab title, NFR-89 unchanged"). The name appears in the h1 only;
  - payee, note, amount and account name never appear in the address or the title.
- **Rendering (S413-08, T413-20):** React text nodes only; `<bdi>` around payee, note and account names; `isolatedText` for the move control's `<option>` labels, the one plain-text sink (T417-02); `white-space: pre-line` for notes; R-W26. Bidi or zero-width characters in a payee remain possible (stored as typed); refusing them is S413-08's optional later decision.
- **Live regions:** payee, date and amount are spoken to the person's own screen reader; nothing is logged or sent.
- **Device:** no storage, IndexedDB, cookie, `window.name` or history state; the pending undo offer is memory-only and lost on reload (Q6); M342-03 bfcache clearing applies (the page unmounts on `pagehide`).
- **Clock:** one browser clock reading, in one file. A manipulated browser clock can only shorten the on-screen offer; the server's 410 decides the rest.
- **Retention wording:** no text says a transaction is erased or removed at the deadline (#413 Q-3 C residual, R-W32).

## Out of scope

As G1 lists:
- category (EP-06);
- payee suggestions, rename and merge (EP-05);
- the space-wide list, filters and search (EP-07);
- set a new balance (#394);
- creator and last-editor display (EP-21, Q2 B);
- transfers, conversion, recurring entries, import, splits, attachments;
- a pending-deletion list or a restored panel after a reload (Q6 C);
- any change to the API, its OpenAPI document, the BFF, the realm, the AppHost or CI;
- a turn-off or adjust control for the time limit;
- printing and export.

Also out of scope: migrating `AccountsPage` to the D5 announcer, and the `/transactions` placeholder text (M-3).

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #417 -->
