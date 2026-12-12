<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #342 -->
# Threat delta: account list and forms with the limit shown (issue #342)

- Inputs:
  - manifest `docs/ai/pipeline/342.md` (Full tier, host run; Marco's G0, G1 Q1 (d) and Q2, G2 Q1 (D), all 2026-12-06);
  - G1 `docs/requirements/342-account-list-forms.md` (Stories 1 to 8, R-A2, A1 to A6) and NFR-88, NFR-89 (`docs/requirements/nfr.md`);
  - G2 `docs/architecture/342-account-list-forms.md` (D1 to D9, R-W1 to R-W16, "Notes for G3").
  - For facts only: `src/Decisya.Web/src/App.tsx`, `src/session.ts`, `src/api/bff.ts`, `playwright.config.ts`; `src/Decisya.Bff/Security/SecurityHeaders.cs`; `src/Modules/Tenancy/Decisya.Modules.Tenancy/Endpoints/TenancyEndpoints.cs`; `docs/security/asvs-l2-baseline.md` (V14.3.1 row).
- Parent models, not repeated: `341-ledger-accounts.md` (the API, its authorization, BOLA, limit, input boundary), `338-public-legal-pages.md` (storage allowlist, origin and placeholder tests, M3 non-vacuity rules), `spa-shell.md`, `bff-session.md`, `bff-api-forwarding.md`. The BFF proxy, the Api's authorization and the ledger rules are unchanged and not re-audited.
- Mode: threat delta before code. Branch diff against `origin/main`: the manifest, the G1 and G2 notes and `nfr.md`; no code. Nothing uncommitted.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. The one session-adjacent item (T342-11) is client-side data protection, V14.3. Ids are given at section level; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T342-xx (threats), M342-xx (MUSTs), S342-xx (SHOULDs).
- Reviewer: security-reviewer agent, 2026-12-06, G3. Reads only; no network fetch. No package is added (G0, G2), so the dependency audit is left to G6. The skill's step "record the path in the manifest" is left to the orchestrator: the caller told me not to edit the manifest.

## Verdict

**PASS-WITH-NOTES.** The change adds client surface only. It adds no server endpoint, header, cookie, package or CSP change. The design already holds the controls a delta would ask for:
- amounts stay `bigint` until one range-checked conversion at the wire;
- the parsers fail closed;
- ids are checked as canonical UUIDs before they enter a path;
- only `code` and `limit` are read from a problem body;
- the role is a display hint, compared deny-by-default;
- every write goes through `apiFetch`, which adds the antiforgery header;
- names render as React text.

The server stays the control for authorization, the limit and input validation (#341).

One gap is new with this screen and rated **Medium**: after sign-out, the browser's back-forward cache can restore `/accounts` with names and balances still in the DOM (T342-11, M342-03). It is a few lines in `App.tsx`, which this PR changes. No High.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    user["Keyboard / form input<br/>name, currency, amount text, date"]
    spa["SPA /accounts<br/>form-model, money (bigint), parsers"]
    dom["DOM: list, limit use, fixed messages<br/>(and the back-forward cache snapshot)"]
    dev[("Device: cookies, web storage,<br/>form history")]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["/api/{**catch-all}: auth policy, antiforgery on non-GET,<br/>Bearer attached, 5xx body replaced"]
  end
  subgraph TB3["Decisya.Api (unchanged)"]
    led["/api/ledger/accounts GET, POST; /{id}/name PUT<br/>entitlement, Ledger.Owner, strict JSON"]
    ten["/api/tenancy/me GET<br/>own membership.role"]
  end
  ci["E2E harness: Playwright, localhost only,<br/>GITHUB_ACTIONS flag, dev users"]
  user --> spa
  spa -- "minor units as integer JSON, X-XSRF-TOKEN" --> proxy
  proxy --> led
  proxy --> ten
  led -- "list, 201, 4xx problem (code, limit)" --> spa
  ten -- "membership.role" --> spa
  spa --> dom
  dom -. "must stay empty of account data" .-> dev
  ci -. "real stack and stubs" .-> spa
```

- **TB1 to TB2:** unchanged in mechanism. New are the first tenant-data writes from the SPA and the first financial values rendered in the browser.
- **Inside TB1:** new is the conversion of typed text into minor units. The server cannot tell a mis-scaled but in-range amount from a correct one, so the client is the only control for exponent correctness (T342-01, T342-02).
- **TB2 to TB3:** unchanged (#341, #21).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T342-01 | Typed amount → minor units | T | A float parse, a `type="number"` input, a locale parse or a wrong exponent stores a rounded or mis-scaled opening balance. The server accepts any integer in range, so it cannot detect a scale error. | Medium (inherent) | D4: string parse, `BigInt`, refusal of excess decimals, range check, one `Number()` in `toWireAmount`; R-W1 to R-W4. Bound by M342-01 | V2.2, V15.3 | Mitigated by design; M342-01 |
| T342-02 | Client currency table ↔ `IsoCurrencies` | T | The exponent table drifts from the server's, so amounts are sent or shown with the wrong scale. Or an unknown code is shown with a guessed exponent. | Medium (inherent) | D7 drift pair, one check per CI lane; unknown code fails the list parse. Bound by M342-01 | V2.2, V15.1 | Mitigated by design; M342-01 |
| T342-03 | Response parsers | T, E | A malformed or hostile body gives a partial list. Or a body member reaches an object prototype (`__proto__`) through a spread or merge. Or an `id` such as `..` turns `…/accounts/${id}/name` into another path after URL normalisation. | Low | D3: required members with types, fail closed, canonical UUID before a path, `encodeURIComponent`, fixed path literals. Bound by M342-02 | V1.2, V2.2, V15.3 | Mitigated by design; M342-02 |
| T342-04 | Role from `/api/tenancy/me` | E | The page shows write controls to a member, or a later role value or `{}` reads as owner. | Low | Exact `"Owner"`, anything else is not an owner, the server's `Ledger.Owner` 403 stays the control (#341 M341-01). R-W9, R-W15. Bound by M342-02 | V8.2, V8.3 | Mitigated by design; M342-02 |
| T342-05 | Writes from the SPA | S, T | A write bypasses `apiFetch` (no `X-XSRF-TOKEN`) or goes as `text/plain`. The server refuses it, but the page would then show the owner a misleading 403. | Low | `apiFetch` for every call, explicit `application/json`, `fetch(` only under `src/api/**` (R-W10). The BFF antiforgery check stays the control. Bound by M342-02 | V3.5, V4.1 | Mitigated (existing control); M342-02 |
| T342-06 | Problem bodies and errors | I | `title`, `detail`, `traceId` or a 5xx body is shown, or a status or code reaches the message. | Low | D5 fixed messages; only `code` and a safe-integer `limit` are read; the BFF replaces 5xx bodies. Bound by M342-02 | V16.5 | Mitigated by design; M342-02 |
| T342-07 | Account name → DOM and attributes | T | Stored markup or script through the name, the accessible names "Rename {name}" or "New name for {name}". | Low | React text and attribute escaping; the S-c rule (no `innerHTML`, `dangerouslySetInnerHTML`); CSP `script-src 'self'` with no `unsafe-*`. Bound by M342-04 | V1.2, V3.2 | Mitigated by design; M342-04 |
| T342-08 | Bidi controls in names (#341 S341-01) | S | A name holding U+202E or an isolate reorders text that shares its inline context: the visible or accessible text of a control, or a later inline use. | Low | The name sits in its own `<h3>`, which contains the override. S342-01 isolates every inline use | V1.2 | Partly mitigated; S342-01 |
| T342-09 | Address, title, storage, console | I | A name, amount or the role reaches the URL, `document.title`, a cookie, web storage, IndexedDB or a console line (NFR-89). | Low | D2 (no state in the address), the title from the route only, the S-c storage ban, the storage allowlist test. Bound by M342-04 | V14.2, V14.3 | Mitigated by design; M342-04 |
| T342-10 | Browser form history | I | The browser keeps typed names and amounts in its autofill history, which is device storage that no test of NFR-89 sees. D6 sets `autoComplete="off"` on the amount and date only. | Low | S342-02 | V14.3 | SHOULD S342-02 (fix-now) |
| T342-11 | Sign-out, then Back | I | `signOut` leaves through `window.location.assign`, so `/accounts` stays in history. The shell is `no-cache`, not `no-store`, so the page can enter the back-forward cache (Firefox is the default browser). On a shared device, Back after sign-out can restore the list with names and balances, with no request to the server. `asvs-l2-baseline.md` rates V14.3.1 Pass because "the SPA stores nothing client-side". That rationale stops holding once financial data sits in the DOM. The header's e-mail address has the same exposure today (Low, existing). | Medium | M342-03 | V14.3 | Fix-now; M342-03 |
| T342-12 | Session ends while the page is open | I | An idle or absolute timeout ends the session. The page keeps showing the data until the next call answers 401. | Low | The next call shows the session-ended message (D5). No signal exists for an idle timeout. S342-04 | V14.3 | Accepted; S342-04 (backlog) |
| T342-13 | Client request loops | D | A failure triggers repeated reloads, a 403 re-fetches the manifest repeatedly, or a double submit sends two creates. | Low | D5 "reloaded once", no automatic retry on 429, the refresher limited to one re-fetch per load, the in-flight ref guard, the 15 s timeout. The BFF's per-session rate limit and the server limit stay the controls | V2.4 | Mitigated by design |
| T342-14 | E2E evidence | R (test integrity) | The two-tenant check passes because the other user's list never loaded. The storage check runs before the data exists. Observed requests are fulfilled by a stub. The binding run is a shorter path. NFR-89 and the isolation criterion then hold only on paper. | Low (the server tests of #341 stay the isolation control) | D9 proof sets, R-W16, the `full` path line. Bound by M342-05 | V15.1 | MUST M342-05 |
| T342-15 | Adaptive journey and the `GITHUB_ACTIONS` flag | T | The journey writes to a stack that holds real data, or the flag relaxes a check. | Low | `playwright.config.ts` refuses any base URL that is not localhost. Only the seeded dev users sign in. The flag can only make the journey stricter (R-W16). No delete or reset. The harness drops token-like variables | V15.1, V13.2 | Mitigated by design |
| T342-16 | Bundle content | I | `ledger-contract.lock.json` (it names a repository path), `ledger.json`, `IsoCurrencies.cs` or `e2e/ledger-stubs.ts` end up in the public bundle through an import. | Low | They are read by tests only (D7, D9). S342-03 pins it | V13.4 | SHOULD S342-03 (fix-now) |
| T342-17 | Styling (D8) | T | A token migration or a new component uses an inline `style` attribute and someone "fixes" the CSP violation with `'unsafe-inline'`. | Low | CSP `style-src 'self'` is always overwritten by the BFF (`SecurityHeaders.Apply`). D8 is stylesheet-only. G6 checks that the CSP constant is unchanged | V3.4 | Mitigated (existing) |

Not applicable: Repudiation in the audit sense. The writes are audited server-side by #341 (ledger audit records); the client adds nothing to audit.

## MUSTs (bind G4 and G5 in this issue)

**M342-01 (T342-01, T342-02; fix-now): amounts are exact, and the exponent comes from one source.**
Lands in G4 (frontend-dev: `src/money/**`, `src/accounts/form-model.ts`, `CreateAccountForm`, `eslint.config.js`) and G5 (test-engineer: R-W6).
- (a) R-W1 to R-W6 as G2 lists them. The ESLint block and its Vitest belt R-W2 both land in this PR. The one `eslint-disable` sits in `toWireAmount` only.
- (b) At submit, the minor units are computed again from the typed text with `exponentOf` of the currency value that goes into the same request body. No parse result cached under an earlier currency is sent. A Vitest case types `5000.50` in EUR, switches to JPY and back to EUR, and asserts the body is `500050`. Then it switches to KWD with `1.5` and asserts `1500`.
- (c) Every displayed amount uses the exponent of its own account's `currency`. A response code missing from the table fails the list (fail closed); the page never guesses an exponent. R-W9 holds a case for it.
- (d) The two drift checks of D7 fail when their source file is missing or empty, and are non-vacuous as D7 states.

**M342-02 (T342-03 to T342-06; fix-now): what crosses the wire is fixed in both directions.**
Lands in G4 (frontend-dev: `src/api/ledger.ts`, `src/api/tenancy.ts`, `src/accounts/messages.ts`) and G5 (R-W9, R-W10, R-W15).
- (a) The parsers build each result object member by member from checked values. No spread, `Object.assign`, `structuredClone` or merge of a response body. A Vitest case parses a list whose account and body carry `"__proto__": {"x":1}` and `"constructor"` members, and asserts the result has no `x` and `({}).x` is still undefined.
- (b) A path holds an id only after the lower-case canonical UUID check. A Vitest case passes `..`, `%2e%2e`, `a/b` and an upper-case UUID to `renameAccount` and asserts that no request is made.
- (c) Every ledger and tenancy call goes through `apiFetch`. POST and PUT set `Content-Type: application/json` and a body from `JSON.stringify` of a `Wire*Request`. The E2E journey asserts `X-XSRF-TOKEN` on each observed POST and PUT (D9).
- (d) From a problem body only `code` and `limit` are read. `limit` is used only when it is a non-negative safe integer; anything else gives the limit text without a number (D5). No other server string reaches the DOM, the title or the console.
- (e) `parseOwnRole` returns `'owner'` only for `membership.role === "Owner"`. It never reads `tenant`. Write controls render only when the role is `'owner'` and the list has loaded (D6).

**M342-03 (T342-11; fix-now, Medium): a page restored from the back-forward cache shows no account data before the session is checked again.**
Lands in G4 (frontend-dev: `App.tsx`, the shell level, so the header's e-mail address is covered too) and G5 (E2E).
- (a) On `pagehide` with `event.persisted === true`, the shell drops the session and every gated page's state synchronously (for example `flushSync` from `react-dom`, already a dependency), so the snapshot holds no account name, amount, balance or e-mail. On `pageshow` with `event.persisted === true`, it shows "Loading" and runs `loadSession()` again. The accounts page then mounts afresh and requests the list again.
- (b) The listeners are registered once by `App` and removed on unmount. `src/accounts/**` keeps its import boundary (D6).
- (c) G5, in both browsers: after a create, dispatch a `pagehide` with `persisted: true` and assert that the document holds neither canary name nor the formatted balance. Then dispatch a `pageshow` with `persisted: true` and assert a new `GET /bff/me`. A synthetic event is used because a real Back test depends on each browser's back-forward cache settings under automation.
- Marco's decision (see below): fix now, as recommended, or record it in the backlog.

**M342-04 (T342-07, T342-09; fix-now): names render as text, and nothing about an account or the role leaves the page.**
Lands in G4 (frontend-dev) and G5 (E2E, Vitest).
- (a) Names render only as React text or React-set attribute values. They never enter `document.title`, an `href`, an `id` attribute or a console call (React keys use the account id). The existing S-c rule covers `src/accounts/**` and `src/money/**`, and R-W10 adds that no file there calls `console.`.
- (b) The markup-name E2E case (`<b>Trip</b> & co`) also uses `"><img src=x onerror=alert(1)>` and a name holding U+202E. It asserts the literal text, no `<b>` or `<img>` element inside the list, an empty CSP-violation monitor and no dialog.
- (c) The NFR-89 checks of D9 run after the data exists. They cover `page.url()` after each step, `document.title`, `context.cookies()` (never `document.cookie`), `localStorage`, `sessionStorage` and `indexedDB.databases()`. A missing `indexedDB.databases` fails, as #338 M3 requires. Each check looks for both canary names, the amount and `Owner`.

**M342-05 (T342-14; fix-now): the E2E evidence cannot pass vacuously.**
Lands in G4 (frontend-dev: `e2e/accounts.spec.ts`, `e2e/accounts-journey.ts`) and G5 (mapping and the red runs).
- (a) Each absence check has a positive anchor first:
  - The isolation step waits for the other user's `GET /api/ledger/accounts` to answer 200. It asserts that user's limit-use text is visible, and only then asserts that no canary is present.
  - The storage step first finds the canary name in the DOM. The no-cache step waits on the new request, never on a timeout.
- (b) The real-stack steps use `page.waitForRequest` and `waitForResponse` to observe. No `page.route` is registered in the journey's context; the spec asserts this before the first write.
- (c) G5 quotes the binding run's path line, `full` in both browsers, and records one deliberate red run per path (D9, R-W16).

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S342-01 | Wrap every inline use of an account name in `<bdi>`: the visually hidden part of "Rename {name}", the "New name for {name}" label and any later sentence. This keeps a bidi control in the name from reordering the surrounding text. The `<h3>` gets `dir="auto"`. This is the render half of S341-01. The refusal of bidi controls in `AccountName` stays in the backlog (Marco's A1) (T342-08) | **fix-now** (a few lines in components this PR adds) |
| S342-02 | `autoComplete="off"` on the name field and the rename field too, so that no browser keeps names in its form history. Add a Vitest source check that every `<input` under `src/accounts/**` carries it (T342-10) | **fix-now** (a few lines in files this PR adds) |
| S342-03 | R-W10 also asserts the following. No non-test module imports `ledger-contract.lock.json`, `e2e/**` or any file outside `src/Decisya.Web`. `currency-exponents.json` is imported by `currencies.ts` only. G6 checks that the built assets hold no `Modules/Ledger` path text (T342-16) | **fix-now** (lines in a test this PR adds) |
| S342-04 | When the BFF's idle or absolute session timeout passes, an open page keeps showing data until the next call answers 401. When a later issue adds a session-expiry signal or a periodic `/bff/me` check, the shell clears gated state on it (T342-12). Also add a BFF-side complement to M342-03: `Clear-Site-Data` on the logout response, or `no-store` on the shell, checked in both browsers. At the Phase 1 exit, the baseline's V14.3.1 rationale cites M342-03 instead of "the SPA stores nothing client-side" | **backlog**: one #243 item at G7, "client-side data after session end: idle-timeout clearing, BFF Clear-Site-Data/no-store on the shell, V14.3.1 rationale" |

## Decision for Marco

**M342-03, the back-forward cache after sign-out: fix in this PR, or record it in the backlog.**
- **Recommendation: fix now (M342-03 as written).** It adds a few lines in `App.tsx`, which this PR already changes, and one E2E case. No BFF, CSP or package change, so G2's "no change in any other lane" stays true.
  - Risks of fixing now: a little more G4 and G5 work. Every return through Back reloads the session, which it effectively does today when the cache is not used.
  - Residual: the fix relies on `pagehide` firing. A crash or a killed tab leaves nothing to restore, so that case does not matter. Detection: none. The BFF-side complement in S342-04 would be a second layer.
- **Alternative: backlog.**
  - Risk: from the merge on, a person who uses the same browser after the owner signs out can press Back and read the names and balances of the space. This needs physical access within the browser's cache lifetime. Nothing prevents it or detects it.
  - The baseline's V14.3.1 "Pass" is then wrong for Phase 1 and must be marked as such at the phase exit.

No other decision is open. The G2 notes for G3 are answered in the table: the wrong role is T342-04, the markup name T342-07 and M342-04 (b), amounts T342-01 and T342-02, device and address T342-09, error bodies T342-06, test data T342-15, and the adaptive journey T342-14 and T342-15.

## Notes for G4, G5 and G6

- If G4 finds it needs a BFF, CSP, cookie, Api or contract change, the design no longer holds: stop and return to G2 and G3. That includes making `GITHUB_ACTIONS` reach Playwright (G2's stop point).
- G6 checks: the CSP constant in `SecurityHeaders.cs` is unchanged; no `style=` attribute under `src/accounts/**`; `npm audit` and the package lock are unchanged (no new package); and S342-03's bundle check.
- Documents checked for G3: the manifest, the G1 and G2 notes and the new NFR rows hold no IP address literal, no secret and no personal data. `dev-alice` and `dev-bob` are seeded development users; canary names are synthetic. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own. The header e-mail exposure after sign-out is Low on its own and is covered by M342-03 at the shell level.
