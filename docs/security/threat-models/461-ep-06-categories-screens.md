<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #461 -->
# Threat delta: categories screens, transaction controls and the delete dialog (issue #461, EP-06, slice S2)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/461.md` (Full tier, every gate, host run; Marco's G0);
  - G1 `docs/requirements/461-ep-06-categories-screens.md` (PASS) and the #460 stories it narrows;
  - G2 `docs/architecture/461-ep-06-categories-screens.md` (PASS-WITH-NOTES: D1 to D8, R-W41 to R-W47, the ten points under "G3 threat delta");
  - parent models `460-ep-06-categories.md` (S460-04, R-460-HOUSEHOLD; M460-01 to M460-05 still bind the server) and `417-transactions-page.md` (M417-01 to M417-05, `isolatedText`, T417-10). This file adds only what #461 changes. The #460 API, the BFF and the existing pages are not re-audited.
  - Code checked for facts only: `src/Decisya.Web/src/api/bff.ts` (`apiFetch` adds `X-XSRF-TOKEN` on every non-GET and never retries), `api/ledger.ts` (`CANONICAL_UUID`, `failureOf`, `CONFIRM_HEADER` used only by `deleteTransaction` today; the category wire types exist with no function), `api/tenancy.ts` (`fetchOwnRole` fails to `not-owner`), `shared/isolated-text.ts`, `shared/ProblemAlert.tsx` (fixed text only), `App.tsx` (the pagehide handler drops the whole session tree), `transactions/transactions-boundary.test.ts` (R-W26 banned list), `transactions/EditTransactionDialog.tsx` (the edit already restates the stored choice), `e2e/accounts.spec.ts` (the pagehide canary pattern).
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and the G2 notes; `git status --porcelain` shows the manifest modified (the orchestrator's). No code exists yet.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level, as in the parent models; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T461-xx (threats), M461-xx (MUSTs), S461-xx (SHOULDs).
- Dependency audit: no `npm audit` output was given in my brief, so it is reported missing. #461 adds no package (G2, "Packages: none"), so this does not change G3. G6 needs the orchestrator's `npm audit` output from `src/Decisya.Web`.
- Key change: none (no trust file, `lock.*` or `usage.project_id` in the diff).
- Reviewer: security-reviewer agent, 2026-12-28, G3. Reads only; no network fetch; the manifest is not edited.

## Verdict

**PASS-WITH-NOTES.** No High exists, and nothing blocks G4.

- The server is the control for everything here, and #460 proved it: BOLA, `Ledger.Owner` on rename, move and delete, the limits, name validation, antiforgery and the confirmation header (M460-01 to M460-05). The SPA adds no trust: it renders what the API returns and sends what the person chose.
- The SPA's own risks are therefore integrity and availability bugs, not authorization: a delete that hits another entry than the one confirmed (T461-03), a re-read loop that drains the person's BFF rate-limit budget (T461-05), and an edit that drops or changes a stored choice the person did not touch (T461-06). G2 already designs against all three. Five MUSTs turn the design into tests.
- One gap in the design, Low (S461-02): after "reload latest" in the edit dialog, a stored choice the held list does not know is passed through `correctChoice` and silently cleared, which undoes another member's fresh assignment on the next save.
- Ratings of G2's ten points are in the last section. No decision is open for Marco, and no residual is new: R-460-HOUSEHOLD covers look-alike names and the irreversible delete.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted renderer of member text)"]
    cp["/categories: CategoriesPage, CategoryList,<br/>CategoryNameForm, MoveSubcategoryForm,<br/>DeleteCategoryDialog (native dialog), role=status"]
    tp["/transactions: TransactionsPage (+ CategoryListState,<br/>refreshCategories), CategoryFields, TransactionCategory"]
    cl["api/ledger.ts: 8 functions, 3 parsers<br/>ids canonical before path; fail closed; no module state"]
    af["apiFetch: cookie, X-XSRF-TOKEN on non-GET;<br/>Decisya-Confirm only from the two delete functions"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    bff["antiforgery, rate limit, copies Decisya-Confirm"]
  end
  subgraph TB3["Decisya.Api (unchanged, #460)"]
    api["/api/ledger/categories*, /subcategories*,<br/>transaction create/edit with the choice;<br/>Ledger.Owner on rename, move, delete"]
  end
  cp --> cl
  tp --> cl
  cl --> af
  af -- "ids in paths, names only in JSON bodies" --> bff --> api
  api -- "names, counts, usage, limit (member text)" --> bff --> af --> cl
```

- **TB1** is where the new risk sits. Names from other members of the space arrive as data and reach new sinks: the category list, register lines, `<option>` labels, the delete dialog, the status region and visually hidden accessible names.
- **TB1 to TB2:** unchanged. Every write goes through `apiFetch`, so the cookie and `X-XSRF-TOKEN` travel as on the existing pages, and `SameSite=Strict` holds.
- **TB2 to TB3:** unchanged since #460. URLs carry ids only; names travel only in `POST`/`PUT` bodies and answers.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T461-01 | Names to the DOM: list, line, options, dialog text, status region, hidden accessible names (G2 point 1) | T, S | Markup in a name runs (stored XSS from another member), or bidi, zero-width or tag characters reorder the text around a name, so a line or a dialog reads as another entry. A name becomes an attribute (`title`, `aria-label`, `href`, `id`). | Low (CSP `script-src 'self'`; React text; the server refuses `Cc`/`Cf`, U+2028/U+2029 since M460-04) | D7: React text inside `<bdi>`; `isolatedText` for `<option>` labels; no HTML sink, no portal; no name in an attribute except React's `<input value>`. Bound by M461-01 | V1.2, V3.2 | Mitigated by design; M461-01 |
| T461-02 | Names leaving the screen: title, URL, history state, web storage, form autofill, console, bfcache (G2 point 7) | I | A name stays on the device or in a shared record: in `document.title`, a route parameter or query, `history.state` through a router `navigate(…, { state })` or `<Link state>`, web storage, the browser's form history, a console line, or the bfcache snapshot of an open dialog or status message. | Low (one device, the person's own space) | D1: no route parameter, no query, fixed title. R-W42: R-W26's banned list over `src/categories`, `autoComplete="off"` on every input. The `App.tsx` pagehide handler drops the whole tree, and no portal exists. **Gap:** R-W26's list does not name the router's `navigate`/`state` path. Bound by M461-01 | V14.3, V16.2 | Mitigated by design; M461-01 closes the gap |
| T461-03 | The delete dialog (G2 points 1, 2, 8) | T, R | A delete removes another entry than the one confirmed: the id is taken by list index after a re-read changed the order, a second activation sends a second request, or a delete is sent without the dialog. A sub-category of the same name under another category (allowed: names are unique per parent) is confirmed by mistake. The count shown is stale at confirm time. | Medium (inherent: irreversible, D4, no undo) | D6: the target's id and `deleteSummary` are bound when the dialog opens; one call site per delete, in the confirm handler; a second activation is ignored; Cancel and Escape send nothing; the dialog and the hidden accessible names name the parent. The count comes from the list and the server deletes what exists at that time (accepted: D4, R-460-HOUSEHOLD). `Decisya-Confirm` is intent only, set in the two functions. Bound by M461-02 | V2.3, V8.3 | Mitigated by design; M461-02 |
| T461-04 | Role-based controls (G2 point 3) | E | A member sees rename, move or delete through a stale or failed role read, or a 403 loops between the write, the role read and the manifest refresh. | Low (display only: `Ledger.Owner` is the control, M460-01 (c)) | `fetchOwnRole` fails to `not-owner`; rename, move and delete only for `owner`; a 403 gives the form's alert and one role re-read; `apiFetch`'s manifest refresh runs once per page load (ADR-0008); no write is retried | V8.2, V8.3 | Mitigated (existing pattern); S461-01 tests the 403 path |
| T461-05 | Re-reads of the category list (G2 point 5) | D | An effect re-reads whenever a line holds an id the list does not hold, and the id is still missing after the re-read (a deleted entry, a stale page), so the page loops on `GET /categories` until the BFF rate limit answers 429. That locks the person out of every screen for the window and loads the API. | Medium (inherent: a common React effect bug; the effect is a self-inflicted denial of service) | D2: five bounded re-read rules (every `load()`; once per register load; once per "Show more" page; once per 409; once per "reload latest" whose choice the list does not hold, rule 5 from S461-02; wording corrected at G6), a sequence counter, no automatic retry, a failed re-read sets `unavailable` and stops; the categories page re-reads once per write outcome. Bound by M461-03 | V2.4, V15.4 | Mitigated by design; M461-03 |
| T461-06 | The choice sent with a transaction create or edit (G2 point 6) | T | An edit drops or changes a stored choice the person did not change: the controls are not rendered (`unavailable`), so the payload falls back to null; a 409 triggers a resend; a balance adjustment's payload gains category members; "reload latest" brings a choice the held list does not know, and `correctChoice` clears it. | Low (classification only; no amount or account changes; the server refuses a bad choice with 409) | D3's form invariant and D6's double-failure rule: add holds none, edit holds its stored choice while `unavailable`; nothing is sent until the person saves; `CategoryFields` only for `ordinary`; the adjustment payload keys stay `WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS`. **Gap:** the reload case (S461-02). Bound by M461-04 | V2.3 | Mitigated by design; M461-04; S461-02 (fix-now) |
| T461-07 | Answers and request paths (G2 points 4, 9, 10) | T, S | A faulty or tampered answer drives a write to a path the person did not choose: a non-canonical id from the list (`../…`) reaches a `DELETE` path that carries `Decisya-Confirm`. Duplicate ids give two rows one React key and one delete target. A success answer about another entry is shown as this one. A write leaves through `fetch` without `X-XSRF-TOKEN`. An id in an `<option value>` is read as a secret. | Low (needs a faulty server; the BFF refuses a write without the antiforgery token, M460-01 (e)) | D4: `CANONICAL_UUID` on every id before a path or a body; parsers fail closed on a missing key, a bad id, a non-count, a sub-category whose `categoryId` differs from its parent and any duplicate id; success answers must be about what was asked; other 400s are `FAILED`; every call through `deps.fetch` (`apiFetch`); R-W41 bans `fetch(` in the screens. Ids in `value` attributes are opaque, same-space and checked by the server: acceptable. Bound by M461-05 | V1.2, V3.5, V4.1, V15.3 | Mitigated by design; M461-05 |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12, V13 (no configuration or package change), V17.

## MUSTs (bind G4 and G5 in this issue)

G5's mapping note: frontend-dev writes these tests (the test-engineer has no lane in `src/Decisya.Web/**`, as in #417); G5 maps them by the names below.

**M461-01 (T461-01, T461-02; fix-now): a name stays text, stays on the screen and leaves no trace on the device.**
G4 frontend-dev (`src/categories/**`, `CategoryFields.tsx`, `TransactionCategory.tsx`, `categories-boundary.test.ts`, `e2e/storage.spec.ts`, `e2e/categories.spec.ts`).
- (a) R-W42 and R-W45 as written: every name rendered as JSX text sits in `<bdi>`, every `<option>` label built from a name uses `isolatedText(`, no `title=`/`aria-label=` with an expression, no name in `href`, `id` or `title`, `autoComplete="off"` on every input.
- (b) **Added to R-W42's banned list** for `src/categories/**` and the category files of `src/transactions/`: `useNavigate`, `<Navigate`, `navigate(` and a `state=` prop, besides R-W26's list. This closes the `history.state` path (T461-02).
- (c) E2E, both browsers (`storage.spec.ts`): the canary names `<img src=x onerror=…>` and a right-to-left name, at both levels, are absent from `document.title`, `location.href`, `history.state`, `localStorage` and `sessionStorage` after every action of D8. The markup canary renders as text: no `img` element appears in the list, the line or the dialog.
- (d) E2E (`categories.spec.ts`, the `accounts.spec.ts` pagehide pattern): with the delete dialog open, and again with a delete outcome in the status region, a synthetic `pagehide` with `persisted: true` leaves the canary name nowhere in `document.documentElement.outerHTML`, and no `DELETE` is sent.

**M461-02 (T461-03; fix-now): a delete removes exactly the entry the person confirmed, once.**
G4 frontend-dev (`DeleteCategoryDialog.tsx`, `CategoriesPage.tsx`, `category-model.ts`); tests in `categories-boundary.test.ts`, `categories/category-model.test.ts`, `e2e/categories.spec.ts`.
- (a) R-W44 as written: `deleteCategory(` and `deleteSubcategory(` each have one call site, in `DeleteCategoryDialog.tsx`'s confirm handler, with the id bound when the dialog opened (never an index into the list); `CONFIRM_HEADER` appears only in `ledger.ts`; `<dialog>`, `showModal()`, `event.preventDefault();`, focus on Cancel, no `autoFocus`.
- (b) E2E "same name, other parent": the list holds "Water" under "Bills" and "Water" under "Travel". Deleting the one under "Travel" sends exactly one `DELETE /api/ledger/subcategories/{id}` with Travel's Water id, and the dialog text and the Delete button's accessible name both name "Travel".
- (c) E2E "one request": a double click and Enter pressed twice on Confirm while the request is in flight send exactly one `DELETE`. Cancel, Escape and the backdrop send none.
- (d) E2E: `Decisya-Confirm: delete` is present on the two deletes and absent from the five other category writes (D8 already asserts the first half).
- (e) Unit: `deleteSummary` takes the name, the parent's name and `transactionCount` from the entry it is given, and states "its 1 sub-category" or no clause, as G1 says.

**M461-03 (T461-05; fix-now): the SPA never loops on the category list.**
G4 frontend-dev (`TransactionsPage.tsx`, `CategoriesPage.tsx`, `transactions/category-model.ts`); tests in `transactions-boundary.test.ts`, `transactions/category-model.test.ts`, `e2e/transactions.spec.ts`, `e2e/categories.spec.ts`.
- (a) R-W45 as written: `listCategories(` is called only in `TransactionsPage.tsx` and `CategoriesPage.tsx`; `refreshCategories` is defined once.
- (b) E2E counts on the transactions page, each with a wait for one more render (a page-size change or a focus move) before counting:
  - a line with an id the list does not hold, still missing after the re-read: exactly 2 `GET /categories`, and no third;
  - the list answers 429, and again 500: exactly 1 `GET /categories` per load, the "could not be loaded" state shows, no retry;
  - "Show more" bringing such a line: exactly one more `GET`;
  - a 409 `category_unavailable`: exactly one `GET` per save the person makes.
- (c) E2E on the categories page: each write outcome causes exactly one list `GET`, and a field refusal causes none.
- (d) Unit: `hasMissing` is pure and is true for a missing category id and for a missing sub-category id, false otherwise.

**M461-04 (T461-06; fix-now): an edit keeps the stored choice unless the person changes it, and nothing is resent on its own.**
G4 frontend-dev (`AddTransactionForm.tsx`, `EditTransactionDialog.tsx`, `CategoryFields.tsx`, `transactions/category-model.ts`); tests in `transactions/category-model.test.ts`, `transactions/form-model.test.ts`, `e2e/transactions.spec.ts`.
- (a) Unit: `correctChoice` and `lineChoice` over G1's four stale rows, the missing-id case and the `unavailable` case (R-W45).
- (b) E2E, list `unavailable`: an edit that changes only the amount sends a `PUT` whose `categoryId` and `subcategoryId` equal the stored ones exactly; an add sends neither member.
- (c) E2E, the double failure (409 `category_unavailable`, then the re-read fails): the G1 text shows in the form's alert, the edit keeps its stored choice, and no second `POST` or `PUT` is sent until the person saves again.
- (d) E2E: a balance adjustment's edit dialog shows no category control, and its `PUT` body holds exactly `WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS`.

**M461-05 (T461-07; fix-now): the client checks every id before it is sent and fails closed on every answer.**
G4 frontend-dev (`api/ledger.ts`); tests in `api/ledger.test.ts`, `api/ledger-contract.test.ts`, `e2e/categories.spec.ts`.
- (a) R-W46 as written. Also: a non-canonical id gives `FAILED` with **no request made** (the fake `deps.fetch` is not called), for every by-id function, for the move target and for the parent of `createSubcategory`.
- (b) The parsers fail closed: a missing key, a bad id, a non-count `transactionCount`, `used` or `limit`, a sub-category whose `categoryId` differs from its parent, and a duplicate id (two categories, two sub-categories in one category, one sub-category id under two categories) each fail the whole answer.
- (c) A success answer about another entry is `FAILED`: rename with another `id`, `createSubcategory` with another `categoryId`, move with another `id` or a `categoryId` other than the target.
- (d) Every new function calls `deps.fetch` with a fixed path and method, and a name only in the JSON body, never in a path. E2E asserts `X-XSRF-TOKEN` on each of the seven category writes and on a transaction create and edit that carry a choice (G2 point 9).

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S461-01 | **The 403 path (T461-04).** E2E: a member's view shows create but no rename, move or delete; a failed `/api/tenancy/me` shows the member view; a rename answered 403 shows the form's alert, re-reads the role exactly once, hides the owner controls when the role is now `not-owner`, and sends no second `PUT`. | **fix-now** (Low; a few cases in the new `categories.spec.ts`) |
| S461-02 | **"Reload latest" keeps a choice the list does not know yet (T461-06).** When the edit dialog takes a reloaded transaction (`transaction_changed`) whose stored choice the ready list does not hold, it calls `refreshCategories()` once, as re-read rule 4 does, before `correctChoice` runs. If the entry is still missing, it is gone and the correction stands. Without this, the next save silently clears another member's fresh assignment, which the `transaction_changed` check exists to protect. G2 records it as re-read rule 5 (once per reload), and M461-03 (b) gains its count. | **fix-now** (Low; a few lines in `EditTransactionDialog.tsx`, a file this PR changes) |

## The ten G2 points, rated

| # | Point | Rating | Needs |
| --- | --- | --- | --- |
| 1 | New name sinks; look-alikes in the delete dialog | Low (T461-01). The parent name in the dialog text and the hidden accessible name suffices for the case the server allows (the same name under two parents). Cross-script look-alikes stay accepted under R-460-HOUSEHOLD; nothing the screen can add would remove them without a confusables table | **MUST** M461-01 (sinks), M461-02 (b) (same name, other parent) |
| 2 | The delete count from the list can be stale | Low. The text states what the list held when read; the server deletes what exists then; no transaction is lost (D4) | Nothing beyond M461-02 (e) |
| 3 | Role-based controls are display hints; the 403 path | Low (T461-04). The server's `Ledger.Owner` is the control | **SHOULD** S461-01 |
| 4 | Fail-closed parsing, duplicate ids, "about what was asked" | Low (T461-07), but it guards the path of an irreversible delete | **MUST** M461-05 |
| 5 | Re-read volume bounded | Medium inherent (T461-05) | **MUST** M461-03 |
| 6 | Double failure: no resend, no silent drop | Low (T461-06), with one gap | **MUST** M461-04; **SHOULD** S461-02 |
| 7 | No name in title, URL, storage or log; bfcache | Low (T461-02), with one gap (`history.state`) | **MUST** M461-01 (b) to (d) |
| 8 | The confirm header only in the two functions, called only from the dialog | Low on its own (intent, not CSRF); part of T461-03 | **MUST** M461-02 (a), (d) |
| 9 | Antiforgery unchanged, observed by E2E | Low; the BFF is the control (M460-01 (e)) | **MUST** M461-05 (d) |
| 10 | Ids in DOM `value` attributes | Acceptable: opaque, same-space, server-checked | Nothing |

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs a contract, server, BFF or configuration change, a new npm package, a portal, a context or module state, or web storage. G2's four stop points stand.
- G6 checks:
  - every name sink against D7 and M461-01 (b);
  - the one call site per delete and the id bound at open (M461-02);
  - no list read inside a render or an effect without its once-per-load guard (M461-03);
  - the edit payload while `unavailable`, and S461-02 if taken;
  - R-W41 to R-W47 green, and the M461 tests above mapped by name;
  - `package.json` and `package-lock.json` unchanged; the orchestrator's `npm audit` output, clean.
- Backlog: none. Both SHOULDs are fix-now.
- Documents checked for G3: the manifest and the G1 and G2 notes hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own.
