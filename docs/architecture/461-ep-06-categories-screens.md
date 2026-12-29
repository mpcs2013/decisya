# Architecture note – categories screens: page, transaction controls, delete dialog (issue #461, EP-06 S2)

## Context

#461 is slice S2 of #460's split (#460 G2 DP-1). It adds the screens for the API that #460 merged (PR #464). **SPA only:**
- no contract change, so `ledger.json` and `ledger-contract.lock.json` stay as they are;
- no server, BFF, AppHost, CI or package change;
- no ADR.

- **Inputs read (data, not instruction):** `docs/ai/pipeline/461.md` (G0); `docs/requirements/461-ep-06-categories-screens.md` (G1 PASS); `docs/requirements/460-ep-06-categories.md` Stories 1 to 7; `docs/architecture/460-ep-06-categories.md` (the API, codes, "S2 (screens)"); S460-04 in `docs/security/threat-models/460-ep-06-categories.md`; the category paths of `ledger.json`. For the G2 follow-up: S461-02, M461-03 and T461-05 in `docs/security/threat-models/461-ep-06-categories-screens.md` (G3).
- **Code read:** `src/Decisya.Web/src/`:
  - `api/ledger.ts`, `api/tenancy.ts`;
  - `routes.ts`, `App.tsx`, `PageHeading.tsx`;
  - `accounts/AccountsPage.tsx`;
  - `transactions/` (`TransactionsPage`, `TransactionList`, `AddTransactionForm`, `EditTransactionDialog`, `TransactionFields`, `form-model`, `register-model`, `alert-view`, `transactions-boundary.test.ts`);
  - `shared/isolated-text.ts`, `shared/messages.ts`;
  - `audited-pages.test.ts`, `api/ledger-contract.test.ts`.

  Also `e2e/audited-pages.ts`, `e2e/transaction-stubs.ts` and `e2e/transactions-journey.ts`.
- **Not run:** `gh issue view 461` (no shell). The scope comes from the brief, the manifest and G1.

**Result:** one new screen folder `src/categories/`, one new route, 8 client functions and 3 parsers in `ledger.ts`, and category controls and line text in `src/transactions/`. The category list lives only in the state of each page component, as everything else in this SPA does. Verdict **PASS-WITH-NOTES**: the notes are for G3 to G5 (below). There is no decision point for Marco.

## C4 excerpt (component view of `Decisya.Web`; the container view is unchanged)

```mermaid
flowchart LR
  nav["App.tsx / routes.ts<br/>+ /categories (ledger.transactions), nav 'Categories'"]
  cat["src/categories/ (new)<br/>CategoriesPage, CategoryList, CategoryNameForm,<br/>MoveSubcategoryForm, DeleteCategoryDialog,<br/>category-model, alert-view, messages"]
  trx["src/transactions/ (changed)<br/>TransactionsPage (+ category list state),<br/>CategoryFields, TransactionCategory, category-model"]
  api["src/api/ledger.ts<br/>+ listCategories, create/rename/delete Category,<br/>create/rename/move/delete Subcategory, parsers"]
  ten["src/api/tenancy.ts (fetchOwnRole, unchanged)"]
  sh["src/shared/ (isolatedText, messages, ProblemAlert; unchanged)"]
  bff["Decisya.Bff → /api/ledger/categories*, /subcategories* (#460, unchanged)"]
  nav --> cat
  nav --> trx
  cat --> api
  cat --> ten
  cat --> sh
  trx --> api
  trx --> sh
  trx -. "Link to /categories (routes.ts constant)" .-> nav
  api -->|"apiFetch: cookie, X-XSRF-TOKEN; Decisya-Confirm on DELETE"| bff
```

`src/categories/` and `src/transactions/` never import each other. Each page reads the list itself.

## Projects and ownership

| Path (under `src/Decisya.Web/`) | Kind | Owner |
| --- | --- | --- |
| `src/api/ledger.ts` (functions, results, parsers, `CATEGORY_CODES`) | changed | frontend-dev |
| `src/routes.ts`, `src/App.tsx` (route, view `'categories'`, `CATEGORIES_PATH`) | changed | frontend-dev |
| `src/categories/**` | new | frontend-dev |
| `src/transactions/*` (page, list, both forms, fields, models, alert-view, messages) | changed | frontend-dev |
| `eslint.config.js` (the R-W23 block also covers `src/categories/**`) | changed | frontend-dev |
| `e2e/category-stubs.ts`, `e2e/categories.spec.ts` (new); `e2e/transaction-stubs.ts`, `e2e/transactions.spec.ts`, `e2e/audited-pages.ts`, `e2e/axe.spec.ts`, `e2e/storage.spec.ts`, `e2e/transactions-journey*.ts` | new / changed | frontend-dev |
| Vitest rules (`*.test.ts` under `src/`) | new / changed | frontend-dev (G5 maps them; test-engineer has no lane in `src/Decisya.Web/**`, as in #417) |
| `ledger.json`, `ledger-contract.lock.json`, everything outside `src/Decisya.Web` | **unchanged** | nobody |

**Packages: none.** Native `<dialog>`, `<select>` and the existing router are enough.

## Contract and server: no change

The merged contract serves every screen need:
- **The list:** both levels in server order, `transactionCount` per entry, `usage` and `subcategoryUsage` with `limit`, and `categoryId` on each sub-category.
- **Writes:** the 7 write routes.
- **Transactions:** `categoryId` (effective) and `subcategoryId` on the transaction DTOs, and 409 `category_unavailable` on create and edit.

`Ledger_GetCategory` gets **no** client function, because no screen needs it and an unused function would only be more surface. Any contract change found at G4 is a stop-and-report and a decision point for Marco.

## D1 – Route and navigation

- `{ path: '/categories', label: 'Categories', heading: 'Categories', feature: FEATURE_KEYS.transactions, view: 'categories', navigation: true }`, inserted **after Transactions**. Navigation: Home, Accounts, Transactions, Categories, Scenarios.
- `export const CATEGORIES_PATH = '/categories'` in `routes.ts`. The transactions forms import it for the "no category yet" link (Story 3), since `../routes` is already allowed by R-W24.
- **No route parameter and no query.** Which entry is being edited is component state only, so a name or id never reaches the URL (S460-04). The title stays `Categories – Decisya` through `documentTitle(heading)`. The h1 uses `PageHeading` with `focusOnMount` (Story 7).
- `GatedPage` renders `<CategoriesPage heading onForbidden />` for the view.

## D2 – Where the list is read and held (no cache beyond the page)

The SPA rule stands: "no module-level state, no store, no context, no storage, no portal; all state dies with the page" (#342 M342-03, #417 D2). **The list is never shared across pages.** Each page reads it and holds it in its own state, and passes it down as props.

**Categories page (`CategoriesPage.tsx`):**
- On mount it reads `listCategories` and `fetchOwnRole` in parallel, in the `AccountsPage` shape.
- After **every** write outcome except a field refusal it re-reads the whole list. Nothing is merged from a write answer, because counts and usage change. Focus and the status are applied after that re-read.
- A sequence counter keeps a late answer from ever overwriting a newer one.

**Transactions page (`TransactionsPage.tsx`):**
- `load()` reads **three** answers in parallel: accounts, the register's first page and `listCategories`.
- The category answer goes into its own state, `CategoryListState = { kind: 'ready'; list } | { kind: 'unavailable' }`, outside `combineLoad`. A category failure never fails the page.
- The page owns the only `refreshCategories(): Promise<CategoryListState>`, with its own sequence counter. The forms call it; they never call `listCategories` themselves.
- **Re-read rules, each bounded:**
  1. every `load()`;
  2. **once per register load**, when a line holds an id that the list does not hold (G1 "a line with an id the list does not hold");
  3. once per page added by "Show more" when it brings such a line;
  4. on a 409 `category_unavailable` from the add form or the edit dialog;
  5. **once per "reload latest"** (`transaction_changed`), when the list is ready and the reloaded transaction's stored `categoryId` or `subcategoryId` is not in the list the page holds: the edit dialog calls `refreshCategories()` once, inside the reload's in-flight window, before `correctChoice` runs on the reloaded choice. No other retry. If the id is still missing after that re-read, the missing-id rule (D3 `correctChoice`) applies. While the list is `unavailable` there is no re-read, and the dialog holds the reloaded stored choice (D3's invariant). (S461-02.)

  The client never retries a re-read on its own. A failed re-read sets `unavailable`.
- **The bound.** Every list `GET` on the transactions page comes from a load, a "Show more" page or a person's own save or "reload latest". At most: 2 per load (rules 1 and 2), 1 per "Show more" page (rule 3), 1 per save answered 409 `category_unavailable` (rule 4), and 1 per "reload latest" activation (rule 5). Rule 5 adds **at most one `GET /api/ledger/categories` per activation**, none when the reloaded ids are in the list, and the reload button is ignored while the reload and its re-read are in flight. A re-read's own answer never triggers another re-read.
- **Props:** the page passes the state down to `AddTransactionForm`, `EditTransactionDialog` and `TransactionList`. There is no context.

## D3 – Pure models (no React; Vitest-pinned)

`src/transactions/category-model.ts`:
- `lineChoice(line, state)` gives one of: `none` (balance adjustment: nothing is shown), `uncategorised`, `unavailable` ("Category not available"), or `{ category, subcategory | null }`. The rules, in order:
  1. The line has no ids: `uncategorised`.
  2. The state is `unavailable`: `unavailable`.
  3. The sub-category is in the list: **its parent in the list** plus the sub-category. This follows a move, as A10 does for stored transactions.
  4. Otherwise the category is in the list: the category only.
  5. Otherwise the line is `missing`. It counts toward re-read rule 2 and shows `uncategorised`.
- `hasMissing(items: ReadonlyArray<{ categoryId: string | null; subcategoryId: string | null }>, list): boolean` decides re-read rules 2 and 3 (over the lines) and rule 5 (over `[latest]`, the reloaded transaction).
- `correctChoice(list, {categoryId, subcategoryId})`:
  - the sub-category is in the list: `(its parent in the list, the sub-category)`;
  - otherwise the category is in the list: `(the category, null)`;
  - otherwise `(null, null)`.

  This yields all four rows of G1's stale-choice table.
- **Form invariant:** whenever the list a form holds changes, its choice goes through `correctChoice`. A form therefore always holds a choice the list holds, or none. While the state is `unavailable`, the add form holds none and the edit dialog holds the stored choice it opened with (or that "reload latest" brought). This is G1's "an edit sends the stored choice back unchanged, an add sends none". After "reload latest", `correctChoice` never runs on the reloaded choice against the list held before re-read rule 5; it runs once that re-read has settled.
- `categoryOptions(list)` and `subcategoryOptions(list, categoryId)` keep the server's order. Each option is `{ value: id, label: isolatedText(name) }`. The fixed first options are "Uncategorised" and "None", with value `''`.

`src/categories/category-model.ts`:
- `moveTargets(list, subcategory)`: every other category in server order. A target that is full stays offered, because the server decides (no client limit).
- `deleteSummary(entry)`: the parts of the confirmation. For a category: its name, `transactionCount` and `subcategories.length`, which gives "its 1 sub-category" or no clause when there are none. For a sub-category: its name, its parent's name and its `transactionCount`. Names are member parts, counts come from the list, and nothing is computed beyond the length.
- `usageText(used, limit)`: `limit === null` gives the used count only.

## D4 – Client functions and parsers (`src/api/ledger.ts`)

The existing rules apply:
- fixed paths, `apiFetch`, an explicit JSON content type and a timeout;
- an id must pass `CANONICAL_UUID` **before** it reaches a path, else `FAILED`;
- every answer is read as `unknown` and any unusable member fails the whole answer;
- names are sent exactly as typed (the server trims);
- no module state.

**Parsers (exported for tests):**
- `parseSubcategory(body)`: `WIRE_SUBCATEGORY_KEYS` present; `id` and `categoryId` canonical; `name` a string; `transactionCount` passes `isCount`.
- `parseCategory(body)`: `WIRE_CATEGORY_KEYS` present, and the same member checks. It also requires:
  - `subcategories` is an array of valid sub-categories, and each one's `categoryId === id`;
  - `subcategoryUsage` is a usage.
- `parseCategoryList(body)`: `WIRE_CATEGORY_LIST_KEYS` present, `usage` valid, and every category valid. **Any duplicate category id or sub-category id anywhere in the list fails it.** The order is kept as received.
- **Usage:** `used` passes `isCount`; `limit` is `null` or passes `isCount`. The client holds **no** limit constant.

**Codes:**
```ts
export const CATEGORY_CODES = {
  nameInvalid: 'ledger.category_name_invalid',
  nameInUse: 'ledger.category_name_in_use',
  categoryLimitReached: 'ledger.category_limit_reached',
  subcategoryLimitReached: 'ledger.subcategory_limit_reached',
  unchanged: 'ledger.category_unchanged',
  unavailable: 'ledger.category_unavailable',
} as const;
```

**Results:** they share `LedgerFailure`. `limit` is the problem body's `limit` when `isCount`, otherwise `null`.

```ts
type NameRefusal =
  | { kind: 'name-invalid' }
  | { kind: 'name-in-use' }
  | { kind: 'unchanged' }
  | { kind: 'limit-reached'; level: 'category' | 'subcategory'; limit: number | null }
  | { kind: 'not-found' };
```

| Function | Request | Success (the answer must be about what was asked, T417-10) | Mapped refusals; anything else goes to `failureOf` or `FAILED` |
| --- | --- | --- | --- |
| `listCategories(deps)` | `GET /api/ledger/categories` | 200, `parseCategoryList` | — |
| `createCategory(name, deps)` | `POST …/categories` `{name}` | 201, `parseCategory` | 400 name code: `name-invalid`; 409: `name-in-use`, `limit-reached` (category) |
| `renameCategory(id, name, deps)` | `PUT …/categories/{id}/name` | 200, `parseCategory` with `id` equal to the one asked | 400 `name-invalid`; 404; 409 `name-in-use`, `unchanged` |
| `deleteCategory(id, deps)` | `DELETE …/categories/{id}` with `Decisya-Confirm: delete` | 204 | 404 |
| `createSubcategory(categoryId, name, deps)` | `POST …/categories/{categoryId}/subcategories` | 201, `parseSubcategory` with `categoryId` equal to the one asked | 400 `name-invalid`; 404 (parent); 409 `name-in-use`, `limit-reached` (sub-category) |
| `renameSubcategory(id, name, deps)` | `PUT …/subcategories/{id}/name` | 200, `id` equal to the one asked | as rename |
| `moveSubcategory(id, targetId, deps)` | `PUT …/subcategories/{id}/category` `{categoryId}` | 200, `id` and `categoryId === targetId` | 400 `FAILED`; 404 (entry or target); 409 `unchanged`, `name-in-use`, `limit-reached` (sub-category) |
| `deleteSubcategory(id, deps)` | `DELETE …/subcategories/{id}` with the confirm header | 204 | 404 |

- **Other 400s:** a 400 other than the name code (`body_invalid`, `confirmation_required`) is `FAILED`. Only a client defect can cause one, and the name message would mislead.
- **Transactions:** `WriteRefusal` gains `{ kind: 'category-unavailable' }`, set from 409 plus `CATEGORY_CODES.unavailable` in `writeRefusal`. Create and edit therefore both get it, and `createFailureView` and `editFailureView` gain the case.
- **The confirm header** is set only inside `deleteCategory` and `deleteSubcategory` (and the existing `deleteTransaction`).

## D5 – Code-to-message mapping and places (texts in `src/categories/messages.ts` and `src/transactions/messages.ts`; G1 wording)

| Outcome | Where | Text / behaviour |
| --- | --- | --- |
| `name-invalid` | field error under the name input (`aria-invalid`, `aria-describedby`); focus goes to the input; the typed text stays | "not allowed (1 to 80 characters, visible text)" |
| `name-in-use` | same | "already used at this place" |
| `unchanged` | under the rename input, or under the move select | "nothing changed" |
| `limit-reached` | under the name input, or under the move select | the category or sub-category limit, naming the number from the answer (`limit` `null` gives the sentence without a number) |
| `not-found` (rename, move, delete, create sub-category) | page alert (`ProblemAlert`); the form or dialog closes; the list is re-read; focus goes to the list heading (h2, `tabIndex={-1}`) | "That category or sub-category no longer exists." |
| `session-ended`, `rate-limited`, `failed` | the form's or dialog's alert, through a `commonFailure` copy in `src/categories/alert-view.ts` (shared texts from `src/shared/messages.ts`) | `failed` also re-reads the list (the write may have happened) |
| `forbidden` | the same alert; the role is read once more (`rereadRole`, as on the accounts page) | `apiFetch` already triggers the manifest refresh |
| list read failed (categories page) | page `ProblemAlert` in place of the list; no write control | the existing load-failure texts |
| transactions `category-unavailable` | the "Category" field error; see D6 | G1's stale-choice text; the generic failure text is not shown |
| category list `unavailable` (transactions) | one fixed paragraph above the add form, and the same text in place of the controls in both forms; lines show "Category not available" | the controls are not rendered |

## D6 – Components, focus and live regions

**Categories page (`src/categories/`):**
- **Regions:** one `role="status"` region, always mounted and emptied when a write starts. It says what succeeded (created, renamed, moved, deleted), with names as `<bdi>` children. Failures use `ProblemAlert`. There is no other live region.
- **Controls by role:** create category and create sub-category are offered when `role` is known **or** unknown, because the server allows members. Rename, Move and Delete are offered only when `role === 'owner'`. `fetchOwnRole` fails to `not-owner`, so it fails closed.
- **Accessible names:** each entry control's accessible name is the visible verb plus a visually hidden `<bdi>` name. For a sub-category the name also gives its parent ("Rename Water, in Bills"), because a sub-category name is unique only within its category. There is never `aria-label={…}` or `title={…}`.
- **Inline forms (`CategoryNameForm`, `MoveSubcategoryForm`):**
  - At most one is open at a time.
  - Opening one moves focus to its field. Cancel or Escape returns focus to the control that opened it.
  - After a success and the re-read, focus goes to the changed entry's name element (`tabIndex={-1}`). The entry may move in the order after a rename.
- **Move with nowhere to go:** the move form shows G1's sentence and only a Cancel button. Focus goes to Cancel, which is described by the sentence (`aria-describedby`). Nothing is sent.
- **Delete (`DeleteCategoryDialog`, one component for both levels):**
  - It is a native `<dialog>` opened with `showModal()`. Its `cancel` event calls `preventDefault()` and then `onCancel`. Focus is on **Cancel** when it opens; there is no `autoFocus`.
  - The target's id and `deleteSummary` are bound when the dialog opens.
  - The only call to `deleteCategory` or `deleteSubcategory` is in its confirm handler. A second activation while a request is in flight is ignored, and the buttons use `aria-disabled`, never `disabled`.
  - Success: the dialog closes, the status announces the delete, focus goes to the list heading and the list is re-read.
  - Cancel: focus goes back to that entry's Delete button.
  - `not-found`: as in D5.
  - There is no undo.
- **Nothing is rendered through a portal.** Every dialog and region sits inside the page subtree, so the bfcache handler in `App.tsx` clears it (M342-03).

**Transactions (`src/transactions/`):**
- **`CategoryFields.tsx`** has two labelled `<select>`s, "Category" and "Sub-category", built from D3's options. The add form preselects "Uncategorised"/"None".
  - "Sub-category" is always rendered. It offers only "None" until a category with sub-categories is chosen.
  - Changing the category resets the sub-category to "None".
  - It is rendered **only for `kind === 'ordinary'`** (D17/DP-2).
  - When the list is ready and empty, "Category" offers only "Uncategorised", followed by a `<Link to={CATEGORIES_PATH}>` (Story 3).
  - `FieldRefs` gains `category` and `subcategory`, and `focusField` accepts them. `validateTransaction` keeps passing the choice through; there is no new client validation.
- **`TransactionCategory.tsx`** is the **only** place a line renders category text. The category and the sub-category are two separate elements, each name in `<bdi>`, with "Uncategorised" and "Category not available" as fixed text. Nothing is rendered for an adjustment.
- **Stale choice** (G1, all four rows):
  1. The form gets `category-unavailable` and calls `await refreshCategories()`.
  2. If the state is ready, the form applies `correctChoice` and sets the G1 text as the **Category field error** (`aria-invalid`, `aria-describedby`). Focus goes to "Category"; the other typed values stay and the edit dialog stays open.
  3. Nothing is sent until the person saves again. The field error is the announcement: focus lands on the control it describes, which is the same pattern as the amount refusals, so no live region is needed.
  4. **Double failure** (G1 is silent): if the re-read fails, the state becomes `unavailable`.
     - The form shows the G1 stale-choice text in its `ProblemAlert` (`role="alert"`), and the controls are replaced by the "could not be loaded" text.
     - D3's invariant applies: add holds none; edit holds its stored choice.
     - Each save is the person's own action, and a repeated 409 re-reads again. Nothing wrong is stored and no choice is dropped silently.
- **"Reload latest"** (re-read rule 5, S461-02): when the reloaded choice names an id the ready list does not hold, the dialog awaits `refreshCategories()` and only then applies the reloaded values and `correctChoice`.
  - Ready and the id is now in the list: the reloaded choice is kept, so another member's fresh assignment survives the next save.
  - Ready and still missing: the entry is gone and the correction stands (D3), which matches what the server holds after a delete.
  - The re-read fails: `unavailable`; the dialog holds the reloaded stored choice (D3's invariant).
  - No new text or live region: the reload's existing status applies, and nothing is sent until the person saves.

## D7 – Name rules (S460-04, kept by rule)

- Names render as React text only, inside `<bdi>`. In plain-text sinks (`<option>` labels) they go through `isolatedText`.
- No `dangerouslySetInnerHTML` or any other HTML sink.
- No name in `document.title`, a URL, `href`, `id`, `title`, `aria-label`, web storage, `console.*` or any client log.
- Ids appear only as `value` and in request paths; names never become an attribute value except `<input value>`, which React sets.

## D8 – E2E and axe

**Layer 1, stubbed in both browsers** (`e2e/category-stubs.ts`, typed against the `Wire*` types, path-exact predicates registered after `stubLedger`, as #417 D10 does):
- **List stubs:** empty; "Bills" with "gas" and "Water" plus "Travel"; seven categories, one with eight sub-categories, at `limit 5`; `limit 7` (G1 "of 7"); a list whose next read differs (for stale and gone); a list that fails with 500.
- **Write stubs:** each write's success and each code of D5. 409 bodies carry `limit` where it applies. 404 gives the generic body.
- **Assertions on every write:** method, exact path, exact body (the name as typed), `X-XSRF-TOKEN` present, and `Decisya-Confirm: delete` on the two deletes only.
- **"Nothing sent" checks:** move with nowhere to go, Cancel or Escape on every form and the dialog, and the stale state before a second save.
- **Count checks:**
  - exactly 2 `GET /categories` in "a line with an id the list does not hold" (load plus one re-read) and none after it;
  - "reload latest" bringing a choice the held list does not hold: exactly one more `GET /categories`, and none after it when the id is still missing; the `PUT` of the next save carries the reloaded choice when the re-read holds it (rule 5);
  - "reload latest" bringing ids the list holds: no list `GET`.
- **`storage.spec.ts`:** canary names (`<img src=x onerror=…>` and a right-to-left name) are absent from web storage, the title and the URL after every action.

**axe, zero violations, Firefox and Chromium.** Add `CATEGORIES_STATES` to `e2e/audited-pages.ts`, each audited once on `/categories`. That gives **11** states, G1's 9 plus 2:
- `categories-empty`, `categories-listed-owner`, `categories-member`;
- `categories-form-error`, `categories-limit-reached`, `categories-rename-open`, `categories-move-open`, `categories-move-nowhere`;
- `categories-delete-open`, `categories-entry-gone`, `categories-list-failed`.

`TRANSACTIONS_STATES` grows from 21 to **25**: `transactions-category-controls` (add form with both chosen), `transactions-category-lines` (uncategorised, category only, both levels, adjustment), `transactions-category-stale` (the edit dialog after the 409), and `transactions-categories-unavailable`.

**Layer 2, real stack.** A short **category leg is added to the existing transactions journey** (`e2e/transactions-journey*.ts`, R-W33 shape). It needs no new job or project; CI cost is a few seconds on the existing `e2e` job.
- **Facts:** `category-created`, `subcategory-created`, `choice-assigned-listed`, `subcategory-deleted-keeps-category`, `category-deleted-uncategorised`.
- **Names:** unique per run, so local leftovers cannot cause `name_in_use`. The leg deletes what it created.
- **Path choice:** required on CI. On a persistent local stack with no free category place, the leg is skipped with a named reason (the `chooseTransactionsPath` pattern).
- **Why:** the leg checks the parsers against the real serializer and the confirm header through the BFF on the new routes, which stubs cannot prove.

## Public surface and breaking changes

| Surface | Change | Affected |
| --- | --- | --- |
| `routes` | new `/categories` route and navigation entry | R-W29 test (4 to 5 entries) |
| `ledger.ts` | 8 functions, 3 parsers, `CATEGORY_CODES`, result types (additive) | — |
| `WriteRefusal` | gains `category-unavailable` | exhaustive switches in `alert-view.ts` and the forms (G4 fix-up) |
| `FieldRefs` / `focusField` | gain `category`, `subcategory` | both transaction forms |
| R-W26 "options through `isolatedText`" list | `[EditTransactionDialog]` becomes `[EditTransactionDialog, CategoryFields]` | test fix-up |

There is no external client, and nothing is breaking outside the SPA.

## Architecture-test rules to add (Vitest source rules; frontend-dev writes them, G5 maps them)

No .NET type changes, so there is no NetArchTest rule. `SpaLedgerClientLockTests`, S-c and the third-party URL rule stay as they are and cover the new folder.

| # | Rule | File |
| --- | --- | --- |
| R-W41 | **Categories boundary.** `src/categories/**` imports only `react`, `react-router`, `../api/ledger`, `../api/bff`, `../api/tenancy` (`fetchOwnRole` and `OwnRole` only), `../PageHeading`, `../routes`, `../shared/*` and `./*`. It never imports accounts, transactions, session, legal or capabilities. It is imported only by `App.tsx`. It calls no `fetch(`. `src/transactions/**` never imports `../categories`. R-W23 (no clock, no arithmetic) and its lint block extend to `src/categories/**`. | `src/categories/categories-boundary.test.ts` |
| R-W42 | **Text stays text** (R-W26 shape over `src/categories`). R-W26's banned list holds (portal, HTML sinks, storage, `console.`, `document.title`, `history.*`, `setInterval`, `beforeunload`). There is no `setTimeout` and no `createContext`. Every `{…name}` JSX text sits inside `<bdi>`. Every `<option>` built from a name uses `isolatedText(`. There is no `title=`/`aria-label=` with an expression, no `href` with a name, no inline style and no native `disabled`. Every input has `autoComplete="off"`. | same |
| R-W43 | **No client limit.** In `src/categories/**`, the category files of `src/transactions/` and the category part of `ledger.ts`, no line that mentions `limit` or `used` holds a numeric literal other than 0 or 1 (R-W25 shape). The limit is read only from `usage.limit`, `subcategoryUsage.limit` and the problem's `limit`. | same, plus `api/ledger.test.ts` |
| R-W44 | **Delete is confirmed.** `deleteCategory(` and `deleteSubcategory(` are each called once, from `DeleteCategoryDialog.tsx` alone, with the id bound when the dialog opened. `CONFIRM_HEADER` is used only in `ledger.ts`. The dialog uses `<dialog>`, `showModal()` and `event.preventDefault();`, focuses Cancel and has no `autoFocus`. | `categories-boundary.test.ts` |
| R-W45 | **Transactions side.** Category text on a line renders only in `TransactionCategory.tsx`, in `<bdi>`, as two elements. `CategoryFields` is rendered only for `kind === 'ordinary'`. `listCategories(` is called only by `TransactionsPage.tsx` and `CategoriesPage.tsx`, and `refreshCategories` is defined once, in `TransactionsPage.tsx`. `correctChoice`, `lineChoice` and `hasMissing` are pinned by unit tests over G1's four stale rows and the missing-id and unavailable cases; `hasMissing` also over a single reloaded choice (re-read rule 5). | `transactions-boundary.test.ts`, `transactions/category-model.test.ts` |
| R-W46 | **Client.** Each new function: an id check before the path; the fixed path and method; the success checks of D4 (the answer is about what was asked); every D4 refusal mapping; any other status goes to `failureOf`. The parsers fail closed on a missing key, a bad id, a count that is not a count, a mismatched sub-category `categoryId` and a duplicate id. Every `CATEGORY_CODES` value is in `ProblemDetails.code.enum`. | `api/ledger.test.ts`, `api/ledger-contract.test.ts` |
| R-W47 | **Routes and audit.** The navigation is exactly Home, Accounts, Transactions, Categories, Scenarios. `/categories` is gated by the Accounts key and has no parameter. The 11 `CATEGORIES_STATES` are each audited once, and no other state of `/categories` is. `TRANSACTIONS_STATES` holds 25. The R-W33 journey facts include D8's five, each added right after its assertion. | `audited-pages.test.ts`, `transactions-journey.test.ts` |

## Notes for later gates

- **G3 threat delta** (input S460-04). To rate:
  1. **New name sinks:** list, line, options, dialog text, status messages, hidden accessible names. Look-alike names (R-460-HOUSEHOLD) in a delete dialog: does the parent name in the accessible name and the dialog text suffice?
  2. **The delete count comes from the list**, so it can be stale at confirm time. The server deletes what exists then.
  3. **Role-based controls are display hints only;** the server enforces `Ledger.Owner`. Weigh the 403 path (role re-read once).
  4. **Fail-closed parsing,** including duplicate ids, and the "answer is about what was asked" checks.
  5. **Re-read volume is bounded** (D2's 5 rules and its bound; no automatic retry), so the SPA cannot loop against the BFF rate limit.
  6. **The double-failure behaviour (D6):** nothing is resent without a user action, and an edit never drops a stored choice silently.
  7. **No name in title, URL, storage or log;** bfcache clearing of the new page and dialog.
  8. **The confirm header** is set only in the two client functions, and they are called only from the dialog.
  9. **Antiforgery** is unchanged (`apiFetch`); E2E observes it on every new write.
  10. **Ids in DOM `value` attributes:** acceptable.
- **G3 follow-up (S461-02):** covered by D2 re-read rule 5, with D3's ordering note and D6's "Reload latest" item. It adds at most one list `GET` per "reload latest" activation. G3's T461-05 text still says "four bounded re-read rules"; G3 owns that file.
- **G4 stop-and-report:**
  - a need for any contract or server change;
  - a new npm package;
  - the R-W26 or R-W29 tests cannot be updated as listed;
  - the journey leg needs a workflow or config change (devops's lane and Marco's decision).
- **G4 fix-ups:**
  - R-W26 option list, R-W29 navigation, `TRANSACTIONS_STATES` count;
  - the exhaustive `alert-view` switches;
  - `e2e/transaction-stubs.ts` lines with category ids, and stubbing `GET /categories` on every existing transactions spec, because the page now reads it. Without it every existing spec hits an unstubbed route.
- **G5:**
  - Map G1's table and the seven added scenarios to D8's specs.
  - Check that the existing transactions E2E stays green with the categories stub added.
  - One interpretation to test: a line whose sub-category moved shows **the list's parent** (D3 rule 3).
  - Map D8's rule-5 count checks (reload latest) with M461-03 (b), next to its other counts, and S461-02 to the same test.
- **G6:**
  - every name sink against D7;
  - no `listCategories` call outside the two pages;
  - no re-read inside a render or an effect without the once-per-load guard;
  - the rule-5 re-read only in the reload handler, inside its in-flight window, before `correctChoice`.
- **G7 / docs:** none beyond the PR body. No package line is needed.

## Out of scope

- Story 6 (#462), Story 8 and every favourite or star (#463), and the offer.
- Filtering and reports (EP-07).
- Creating a category from the transaction form (D9).
- A by-id client read.
- Any EP-03 "no limit" display beyond `limit === null` giving the used count only.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #461 -->
