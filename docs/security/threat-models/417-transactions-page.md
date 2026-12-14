<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #417 -->
# Threat delta: transactions page, add, edit, move and delete with undo (issue #417, EP-04, screen)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/417.md` (Full tier, host run; Marco's G0 and G1 decisions Q1 to Q11 of 2026-12-13, binding);
  - G1 `docs/requirements/417-transactions-page.md` (Stories 1 to 9, A1 to A9) and NFR-89, NFR-101, NFR-102 in `docs/requirements/nfr.md`;
  - G2 `docs/architecture/417-transactions-page.md` (D1 to D10, R-W23 to R-W33, "Notes for G3");
  - parent models `413-ledger-transactions.md` (S413-03, S413-08, T413-20), `342-account-list-forms.md` (M342-01 to M342-05, S342-01, S342-02), `393-opening-date-correct-delete.md` (S393-01, S393-02), `spa-shell.md`, `bff-api-forwarding.md`. Their MUSTs still bind; this file adds only what the screen changes. The #413 API is not re-audited.
  - Checked for facts only: `src/Decisya.Web/src/App.tsx` (`GatedPage` order; the M342-03 `pagehide`/`pageshow` handlers act on `persisted` only), `src/PageHeading.tsx`, `src/routes.ts` (`documentTitle` takes the heading only today), `src/api/bff.ts` (`apiFetch` sets `X-XSRF-TOKEN` on every method other than GET and HEAD), `src/static-rules.test.ts` (S-c bans `dangerouslySetInnerHTML`, `innerHTML`, `eval(`, `new Function`, `localStorage`, `sessionStorage` in every non-test `src/` file, `.tsx` included), `src/accounts/*` (`<bdi>` and `dir="auto"` pattern; no `aria-label` or `title` attribute carries a name; the only `<option>` today lists currency codes), `playwright.config.ts` (localhost-only base URL guard; `trace` and `video` off, screenshots on failure), `e2e/accounts.spec.ts` (random-token canaries, device-state check after the canary is on screen), `src/Decisya.Bff/Security/SecurityHeaders.cs` (CSP without `unsafe-*`, `Referrer-Policy: no-referrer`; no Trusted Types directive).
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md` only; nothing is uncommitted.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T417-xx (threats), M417-xx (MUSTs), S417-xx (SHOULDs).
- Reviewer: security-reviewer agent, 2026-12-13, G3. Reads only; no network fetch. No package is added (G0, G2), so the dependency audit is left to G6. The manifest is not edited (caller's instruction); the orchestrator records this path under G3.

## Verdict

**PASS-WITH-NOTES.** No High, no Medium. The screen adds client surface only: no endpoint, header, cookie, CSP, package or contract change. The design already carries the controls a delta would ask for: React text with `<bdi>` for member text, the `Decisya-Confirm` literal in one function, antiforgery through `apiFetch`, ids checked as canonical UUIDs before a path, a countdown that can only end early, nothing kept on the device, and fixed messages.

Two gaps change what G4 builds, both Low and a few lines each:
- **The account name in the document title (T417-05, M417-02).** It contradicts NFR-89 and M342-04 (a), which keep names out of the title. The title is written to the browser's history database, survives sign-out and the M342-03 cache clearing, and is synced to other devices when browser sync is on. **Decision for Marco below**; my recommendation is to keep the name out of the title.
- **Plain-text sinks for member text (T417-02, M417-01).** `<bdi>` works only in element content. The design puts account names into two places where no element is possible: the move control's `<option>` labels and (if kept) the title, where FSI/PDI characters are not enough because a PDI inside the name closes the isolate early.

One more Low is a fix-now SHOULD (S417-01): two payees that differ only by an invisible character get identical undo labels. One SHOULD goes to the backlog (S417-02).

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    other["Another member's stored text<br/>payee, note, account name"]
    user["Keyboard input<br/>date, direction, amount, payee, note"]
    page["/accounts/{id}/transactions<br/>TransactionsPage, undo reducer, PageClock"]
    sinks["DOM text (bdi), option labels,<br/>document.title, live regions, alerts"]
    dev[("Device: address bar, history (URL + title),<br/>cookies, web storage, form history,<br/>back-forward cache")]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["/api/{**catch-all}: session, antiforgery on non-GET,<br/>Decisya-Confirm passed, 5xx body replaced"]
  end
  subgraph TB3["Decisya.Api (unchanged, #413)"]
    led["ledger accounts list, register, transactions,<br/>undo, undo-extension: entitlement, BOLA, tenant filter"]
  end
  edge["Edge access log (S413-03)"]
  e2e["E2E: localhost only, dev-alice / dev-bob,<br/>stubs + real journey, page.clock"]
  user --> page
  page -- "JSON, X-XSRF-TOKEN, Decisya-Confirm on DELETE" --> proxy
  proxy --> led
  led -- "list, register, deletion (remaining ms), problem code" --> page
  other -. "via the register" .-> page
  page --> sinks
  sinks -. "URL and title only" .-> dev
  proxy -. "cursor and ids in URI" .-> edge
  e2e -. "drives" .-> page
```

- **TB1 to TB2:** unchanged in mechanism. New: the first DELETE and the first header-confirmed write from the SPA, the first text typed by *other members* rendered in the browser (#341 names are owner-typed), and a client clock that drives a security-relevant offer (the undo).
- **Inside TB1:** new sinks: the document title with a stored name, `<option>` labels with stored names, live-region announcements with payees.
- **TB2 to TB3:** unchanged (#413).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T417-01 | Payee, note, account name → DOM | T, E | Stored markup or script from another member's payee or note runs in the reader's session (stored XSS), or a `javascript:` text becomes a link. | Low (CSP `script-src 'self'`, React text) | React text nodes only; S-c (no `dangerouslySetInnerHTML`, `innerHTML`); R-W26 (no `insertAdjacentHTML`, `outerHTML`, `document.write`, portal); no autolinking; CSP unchanged. Bound by M417-01 | V1.2, V3.2 | Mitigated by design; M417-01 |
| T417-02 | Member text → plain-text sinks (`<option>`, title, tooltip) | S | A bidi control in an account name reorders an `<option>` label in the move control ("Yen (JPY)" read as another account or currency), where `<bdi>` cannot be used. In the title, `FSI name PDI` is not enough: a U+2069 inside the name closes the isolate and a following U+202E reverses " – Decisya". | Low (same household; the move sentence and the "Amount in JPY" label state the currency before Save) | M417-01 (b): one helper strips bidi controls and wraps in FSI…PDI for every plain-text sink; no member text in `title` or `aria-label` attributes | V1.2 | Gap; M417-01 (fix-now) |
| T417-03 | Payee and note inline (list, dialog, panel, announcer) | S | Bidi or zero-width characters disguise a payee or reorder the date, amount or controls around it (T413-20). | Low | `<bdi>` around every inline use (R-W26 pattern count), `dir="auto"` where a name heads an element, `white-space: pre-line` from the stylesheet for notes. Refusal at the API stays S413-08's optional decision (S417-02) | V1.2 | Mitigated by design; M417-01; S417-02 (backlog) |
| T417-04 | Undo labels (Q9) | S | "ACME" and "ACME" + U+200B are unequal strings, so `undoLabels` gives both the payee-only label. Two pending entries then look and sound the same, and the person undoes the wrong one. | Low (own deletions; the other can still be undone in its window) | S417-01: compare a normalised key when deciding distinctness | V2.3 | SHOULD S417-01 (fix-now) |
| T417-05 | Account name → `document.title` | I | The title is written to the browser's history (and session restore), survives sign-out and the M342-03 cache clearing, and is synced to other devices with browser sync. On a shared device the next person sees account names in history and address-bar suggestions. NFR-89 and M342-04 (a) keep names out of the title for exactly this reason. | Low (names, no amounts) | M417-02: the title stays "Transactions – Decisya"; the name stays in the h1 only. Marco decides | V14.2, V14.3 | Gap; M417-02 (fix-now, Marco's decision) |
| T417-06 | Account id in the address | I | `/accounts/{id}/transactions` puts a v7 UUID, which encodes the account's creation instant, into history, the address bar and the sign-in `returnUrl`. | Low | Accepted: an opaque id, no name, amount, payee or note in the address (D1, Story 6); `Referrer-Policy: no-referrer`; the same exposure the #413 ids already have in the edge log | V14.2 | Accepted |
| T417-07 | Delete and the confirmation | T, R | A code path other than the dialog's confirm calls `deleteTransaction`, which always sends `Decisya-Confirm: delete`, so the server's confirmation guard is satisfied without the person confirming. Or the dialog acts on another line after a list reload (an in-flight undo's 404 reloads the list while the dialog is open). | Low | The literal once in `ledger.ts` (R-W27); M417-03 (a): one call site, the dialog's confirm; the target id bound when the dialog opens (S393-02 pattern); in-flight guard | V2.3, V3.5 | Mitigated by design; M417-03 |
| T417-08 | Writes from the page | S, T | A write bypasses `apiFetch` and goes without `X-XSRF-TOKEN`, or as `text/plain`. | Low | `fetch(` only under `src/api/**`; `apiFetch` adds the header for DELETE and POST with no body too; the BFF check stays the control; the real journey observes the headers (D10) | V3.5, V4.1 | Mitigated (existing control); M417-03 |
| T417-09 | Undo countdown and the client clock | T, R | A wrong or moved clock makes the screen claim an undo or extension succeeded, offer an undo the server no longer grants, or hide that a deletion happened. | Low | D4: deadline = send instant + server's remaining ms on a clock that never runs backwards, so the screen ends early, never late; `busy` entries never end locally; success texts only from a parsed 2xx; 410/404 decide; texts never say "erased". Residual: a clock moved forward ends the on-screen offer early while the server would still accept it (accepted by D4) | V2.3, V15.3 | Mitigated by design; M417-03 |
| T417-10 | Deletion and restore answers | T | `parseDeletion` accepts an answer whose `transactionId` differs from the requested id, so the panel's Undo and Add time act on another transaction. | Low (needs a faulty server) | M417-03 (d): the parsed id must equal the requested id, for delete, extension and undo answers | V15.3 | Gap; M417-03 (fix-now) |
| T417-11 | Pending undo on the device | I | The pending offer, payee or note is kept in storage, `history.state`, `window.name` or a cookie, or survives sign-out in the back-forward cache. | Low | R-W26 (no storage, IndexedDB, cookie, `window.name`, history state, `beforeunload`); S-c; the page sits under the M342-03 shell clearing; `autoComplete="off"` on every field (S342-02) | V14.3 | Mitigated by design; M417-03, M417-05 |
| T417-12 | Gate, route parameter | E, I | The page sends a ledger request without the entitlement, signed out or with a malformed id; or the not-found view echoes the address text (content injection through a crafted link). | Low | D1: the view renders only after `GatedPage`'s session and key checks; UUID check before any request; fixed not-found view. Bound by M417-04 | V8.2, V1.2 | Mitigated by design; M417-04 |
| T417-13 | Refusals and problem bodies | I | `title`, `detail`, `traceId`, a status or code, or the typed input reaches a message. | Low | D7 fixed texts; only `code` is read; the BFF replaces 5xx bodies; R-W32. Bound by M417-04 | V16.5 | Mitigated by design; M417-04 |
| T417-14 | Real-stack journey on a persistent local stack (M-2) | T, I | The journey edits, moves or deletes a transaction it did not create on `existing-account` (a developer's own test data), writes real-looking personal data as canaries, or its absence checks pass vacuously. | Low (localhost guard, seeded dev users) | M417-05: own ids only (S393-01 shape), synthetic random-token canaries, positive anchors, no `page.route` in the journey context | V15.1, V13.2 | MUST M417-05 |
| T417-15 | Register cursor in the edge log | I | The page is the first real caller of the register, so S413-03's exposure (a transaction date in the Caddy access log) now happens in normal use. | Low | Unchanged ruling of #413; S413-03 stays on #243 | V16.2 | Backlog (S413-03, existing) |
| T417-16 | Request loops | D | A failure reloads repeatedly, a 403 re-fetches the manifest repeatedly, or the scheduler polls. | Low | "Reloaded once", one cursor-invalid retry, the refresher once per load, no network polling, one timeout and no `setInterval` (R-W26), BFF rate limit | V2.4 | Mitigated by design |

Not applicable: Repudiation in the audit sense. Every write is audited server-side by #413; the client adds nothing to audit.

## MUSTs (bind G4 and G5 in this issue)

**M417-01 (T417-01 to T417-03; fix-now): member text stays text, in every sink.**
Lands in G4 (frontend-dev: `src/transactions/**`, `src/shared/**`, `PageHeading.tsx`, `routes.ts`) and G5 (R-W26, E2E).
- (a) Payee, note and account names render only as React text inside `<bdi>`, or as React-set attribute values that are not shown as text. They never enter an `href`, `src`, `id`, `class`, `style`, `title` or `aria-label` attribute (accessible names use visually hidden text with `<bdi>`, the `AccountList` pattern). No `style` attribute or React `style` prop in `src/transactions/**`; `white-space: pre-line` and `overflow-wrap: anywhere` come from `styles.css`. R-W26 adds `title=` and `aria-label=` with an expression to its list for `src/transactions/**`.
- (b) Every plain-text sink that cannot hold an element (the move control's `<option>` labels; the document title if Marco keeps the name, M417-02) goes through one pure helper in `src/shared/` (for example `isolatedText`). It removes the bidi controls U+061C, U+200E, U+200F, U+202A to U+202E and U+2066 to U+2069 from the member text, then wraps the result in U+2068 … U+2069. A Vitest case passes a name holding `U+2069 U+202E` and asserts that the output holds exactly one FSI and one PDI, at its ends.
- (c) E2E (stubs, both browsers): the Story 6 hostile texts, plus a payee holding U+202E and a name holding `U+2069 U+202E`, appear in the list, edit dialog, delete dialog, undo panel, announcer, move control and h1. The test asserts the literal text, no element created from them, an empty CSP-violation monitor and no browser dialog (the M342-04 (b) shape).

**M417-02 (T417-05; fix-now, Marco's decision): no account name, payee, note or amount leaves the page.**
Lands in G4 (frontend-dev: `PageHeading.tsx`, `routes.ts`) and G5 (E2E, Vitest).
- (a) As recommended: the title of the transactions page is `documentTitle('Transactions')`, "Transactions – Decisya", and the not-found view's title is "Account not found – Decisya". The `subject` prop sets the h1 only. G1 Story 1's sentence "the document title names the page and the account" becomes "the document title names the page"; NFR-89 then applies to this page as written. WCAG 2.4.2 is met: the title states the page's purpose.
- (b) If Marco keeps the name in the title: the title uses M417-01 (b)'s helper (FSI/PDI alone is not enough), the NFR-89 row is amended in this PR to name the exception (account name in the title of the transactions page), and the residual (names in browser history and synced history after sign-out) is recorded in the PR body.
- (c) Either way: the address holds only the account id; no payee, note, amount or account name enters the address, `history.state`, a cookie, web storage, IndexedDB or a console line (R-W26, S-c). The device-state check of M417-05 (c) asserts it.

**M417-03 (T417-07 to T417-11; fix-now): every write is confirmed, protected and honest.**
Lands in G4 (frontend-dev: `src/api/ledger.ts`, `src/transactions/**`) and G5 (R-W27, R-W30, E2E).
- (a) `deleteTransaction(` is called from exactly one place: the delete dialog's confirm handler, after a user activation. No keyboard shortcut, no "delete without dialog" path, no retry. The dialog binds the transaction id and its subject when it opens, never a list index (S393-02). A Vitest source rule counts the call sites; R-W27 keeps the `Decisya-Confirm` literal once in `ledger.ts`.
- (b) Every request goes through `apiFetch` (`fetch(` only under `src/api/**`); the real journey asserts `X-XSRF-TOKEN` on each observed POST, PUT and DELETE, and `Decisya-Confirm: delete` on the DELETE (D10).
- (c) No optimistic success: "Transaction deleted", "Transaction restored", "Added one minute" and the line leaving or returning come only from a parsed 2xx answer and the reload that follows. The countdown follows D4 exactly (send instant + `undoRemainingMilliseconds`, a page clock that never runs backwards, `busy` entries never end locally, 410 and 404 decide). No text says a transaction is erased or removed (R-W32). The E2E covers `setSystemTime` backwards (no time added) and forwards (ends early, then a server 410 or a successful undo is shown as the server answers).
- (d) `parseDeletion` and the undo parser take the requested id and fail the answer when `transactionId` (or the restored transaction's `id`) differs. R-W27 gains the case.
- (e) The pending offer lives only in the page's reducer (Q6): nothing is written to the device and nothing is sent on unmount. The E2E reload case of D10 asserts storage, IndexedDB and cookies unchanged with a pending entry.

**M417-04 (T417-12, T417-13; fix-now): no request without the gate, and no detail out.**
Lands in G4 (frontend-dev: `App.tsx`, `src/transactions/**`) and G5 (E2E, R-W32).
- (a) The `transactions` view renders only inside `GatedPage`, after the session and `ledger.transactions` checks; the UUID check of `TransactionsRoute` runs before any request. E2E counts zero `/api/ledger/` requests for a signed-out visitor, a missing entitlement and a malformed id, each after a positive anchor (the sign-in prompt, the denial page, the not-found view visible).
- (b) The not-found view never shows the address's id or any part of the path. An id of another space gives the same view as a missing one (Story 7).
- (c) From a problem body only `code` is read. No status, `title`, `detail`, `traceId`, header or typed input appears in a message, the title or the console (R-W32). The only server values shown are those A4 lists.

**M417-05 (T417-14; fix-now): the E2E evidence is real, and the canary data is harmless.**
Lands in G4 (frontend-dev: `e2e/transactions-journey*.ts`, `e2e/transactions.spec.ts`) and G5 (mapping, red runs).
- (a) The localhost guard in `playwright.config.ts` and the seeded dev users stay the only targets; `trace` and `video` stay off. Canaries are synthetic random-token strings (for example `Payee-<hex>`, `Note-<hex>`), never a real-looking name, IBAN or account number.
- (b) The journey edits, moves, deletes, undoes and extends only transactions whose ids came from its own 201 answers, and creates or deletes only accounts it created (S393-01). On `existing-account` it never touches a transaction it did not add; it asserts this from the observed request paths, as the accounts journey does.
- (c) After the canary payee and note are visible, the device-state check of `accounts.spec.ts` runs on the transactions page: URL, title, cookies, localStorage, sessionStorage and IndexedDB hold no canary payee, note, amount text or (under M417-02 (a)) account name.
- (d) The two-tenant step waits for the other user's register or list to answer 200 and shows its own content before it asserts the canaries are absent. No `page.route` is registered in the journey's context. The announcement `MutationObserver` is installed by `page.addInitScript` from `e2e/**` only; nothing of it ships in `src/`.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S417-01 | `undoLabels` decides "same payee" on a normalised key: NFC, default-ignorable code points removed (U+00AD, U+200B to U+200F, U+202A to U+202E, U+2060 to U+2069, U+FEFF), then lower-cased. Labels still show the payee as typed. A Vitest case with "ACME" and "ACME" + U+200B pending at once asserts that both labels carry date and amount (T417-04) | **fix-now** (a few lines in `undo-model.ts`, which this PR adds) |
| S417-02 | S413-08's optional decision, now with a screen that shows other members' text: refuse bidi controls and zero-width characters in payee names (and in account names, S341-01) at the API. A behaviour change for Marco; the render-side controls of M417-01 hold until then (T417-03) | **backlog**: one #243 line at G7 ("ledger: decide refusing bidi and zero-width characters in payee and account names, S413-08 / S341-01") |

## Decision for Marco

**The account name in the document title (M417-02): keep it out, or keep it in with the conditions.**
- **Recommendation: keep it out (M417-02 (a)).** The h1 still names the account and takes focus, so the page stays clear for screen readers. It is a smaller change than the G2 design (the `subject` prop sets the h1 only), and NFR-89 holds unchanged.
  - Risks: two open tabs of different accounts have the same title; a person tells them apart only by switching. G1 Story 1's title sentence is narrowed, and G5 maps the narrowed text.
- **Alternative: keep the name in the title (M417-02 (b)).**
  - Risks: account names stay in the browser's history after sign-out and after the M342-03 clearing, and reach every device where the person's browser history syncs. Nothing in the application can clear them and nothing detects it; only the person clearing their history removes them. NFR-89 needs an amended row, and the title needs the bidi helper.
- Until Marco answers, G4 builds (a); switching to (b) is a few lines.

No other decision is open.

## Answers to the G2 "Notes for G3" and the brief

- **New client surface, no new server surface:** confirmed; T417-07, T417-08, M417-03. BOLA and the tenant filter stay server-side (#413).
- **Address:** the v7 id with its creation time is accepted (T417-06). **Title:** not accepted by default (T417-05, M417-02, decision above).
- **Rendering:** `<bdi>`, React text, `pre-line` and R-W26 hold for element content; the gap is the plain-text sinks (M417-01 (b)). Bidi refusal at the API: S417-02, backlog.
- **Live regions:** they speak payee, date and amount to the person's own screen reader only; nothing is logged or sent. Messages are built from React parts with `<bdi>`; no finding.
- **Device:** T417-11; M417-02 (c), M417-03 (e).
- **Clock:** a wrong clock can only shorten the on-screen offer; it can neither claim success nor hide a deletion, because every success text needs a server answer and the end text says the transaction is deleted, which is true (T417-09, M417-03 (c)).
- **Entitlement (Q7):** T417-12, M417-04 (a).
- **Canary data on shared stacks (M-2):** T417-14, M417-05. Marco's M-2 recommendation (accept the canary accounts on a persistent local stack) is acceptable from the security side under M417-05 (a) and (b).
- **CSP, Trusted Types and static rules:** the CSP constant stays unchanged and no inline style is added (M417-01 (a)). The page keeps S-c, R-W23 to R-W26 and the third-party URL rule. A `require-trusted-types-for` directive would be a BFF-wide change, not this screen's delta; with S-c and React text there is no HTML sink for it to guard, so it is not raised.

## Notes for G4, G5 and G6

- If G4 finds it needs a BFF, CSP, cookie, Api or contract change (including a history flag, G2 Note M-1), the design no longer holds: stop and return to G2 and G3.
- G6 checks: M417-01 to M417-05 and S417-01 in the diff; `SecurityHeaders.cs` unchanged; no `style=` or `style={` under `src/transactions/**`; `package.json` and `package-lock.json` unchanged; `npm audit` clean; the binding CI journey path `own-accounts` in both browsers.
- Documents checked for G3: the manifest, the G1 and G2 notes and the NFR-102 row hold no IP address literal, no secret and no personal data. `dev-alice` and `dev-bob` are seeded development users; the example payees in G1 are synthetic. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting.
