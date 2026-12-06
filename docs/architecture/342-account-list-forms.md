# Architecture note – account list and forms with the limit shown (issue #342)

## Context

#342 (EP-02, Phase 1) adds the first product screen to the SPA. It lists the space's accounts with each balance in its own currency, shows how much of the account limit is used, and lets the owner create and rename accounts. A member sees the same list without write controls. It consumes the accounts API of #341 and the caller's own role from `GET /api/tenancy/me`, inside the shell, footer and accessible baseline of #26 and #338.

- **Done when:** the Playwright E2E tests pass in Firefox and Chromium with zero axe violations, and G5 maps AC-02-1 to AC-02-4, NFR-88 and NFR-89.
- Inputs:
  - `docs/ai/pipeline/342.md`: G0 (full tier, host run, no new package expected), Marco's design decision (CSS custom properties), the G1 decisions Q1 (d) and Q2.
  - `docs/requirements/342-account-list-forms.md` (G1 PASS-WITH-NOTES): Stories 1 to 8, R-A2, A1 to A6.
  - `docs/architecture/341-ledger-accounts.md` and the committed `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json`; `docs/architecture/338-public-legal-pages.md`; `docs/architecture/spa-shell.md` (#26).
  - ADR-0003 (BFF), ADR-0008 and its amendment 1 (capability manifest), ADR-0027 (money on the wire).
- Code read on `issue/342-account-list-forms`:
  - `src/Decisya.Web`: `src/App.tsx`, `src/routes.ts`, `src/PageHeading.tsx`, `src/session.ts`, `src/api/bff.ts`, `src/api/capabilities.ts`, `src/styles.css`, `src/static-rules.test.ts`, `src/audited-pages.test.ts`, `e2e/audited-pages.ts`, `e2e/axe.spec.ts`, `e2e/fixtures.ts`, `e2e/support.ts`, `e2e/global-setup.ts`, `playwright.config.ts`, `tsconfig.json`, `eslint.config.js`, `package.json`.
  - `src/Decisya.Bff`: `Program.cs` (proxy pipeline), `Proxy/ProxyConfiguration.cs`, `Proxy/ApiAntiforgeryMiddleware.cs`, `Proxy/ReplaceUpstreamErrorBodyResponseTransform.cs`, `Security/AntiforgeryCheck.cs`, `Spa/SpaHosting.cs`, `RateLimiting/RouteClassifier.cs`, `RateLimiting/BffRateLimitOptions.cs`.
  - `src/Modules/Ledger/Decisya.Modules.Ledger/Endpoints/LedgerEndpoints.cs`, the Ledger Contracts, `src/Modules/Tenancy/Decisya.Modules.Tenancy/Endpoints/TenancyEndpoints.cs`, `TenancyMeResponse.cs`, `Application/TenantMembershipGate.cs`, `src/Decisya.SharedKernel/Money/Currency.cs` and `IsoCurrencies.cs`.
  - `src/Decisya.AppHost/AppHost.cs`, `deploy/keycloak/decisya-realm.json` (users), `.github/workflows/ci.yml` (lanes, `e2e` job), `.github/scripts/fullstack.py` (e2e mode), `.claude/boundaries.json`.
  - Tests: `tests/Decisya.ContractTests/LedgerOpenApiContractTests.cs`, `tests/Decisya.Bff.Tests/DeviceStorageAllowlistTests.cs`, `tests/Decisya.Identity.Tests/RealmConfigurationTests.cs`, `tests/Decisya.Api.Tests/Authentication/TenancyPipelineIntegrationTests.cs`.
- Not run: `gh issue view 342` (no shell in this session). Scope comes from the manifest and G1.

**Result in one line:** a client-side change plus two .NET contract tests and one Api integration test. No BFF, Api, Contracts, OpenAPI, realm, AppHost, CI or package change. One new web address (`/accounts`), two new SPA folders (`src/money/`, `src/accounts/`), two new modules in `src/api/` (`ledger.ts`, `tenancy.ts`), and two small data files that .NET tests read. No ADR is needed (see Decisions). Marco decided the one open question on 2026-12-06 (Q1 (D), the adaptive E2E journey, see "Decisions by Marco") and accepted the three notes of the first version as written. No question is open.

## C4 excerpt

```mermaid
flowchart LR
  browser(["Browser (Firefox, Chromium)<br/>no token, no device storage"])
  subgraph bff["Decisya.Bff (no change)"]
    fb["MapSpaFallback: GET /accounts -> constant index.html"]
    proxy["YARP /api/{**catch-all}<br/>authenticated policy, ApiAntiforgeryMiddleware on non-safe verbs,<br/>Bearer attached, Cookie and X-XSRF-TOKEN removed, 5xx body replaced"]
  end
  subgraph api["Decisya.Api (no change)"]
    led["/api/ledger/accounts (GET, POST), /accounts/{id}/name (PUT)<br/>Entitlement:ledger.transactions, Ledger.Owner on writes"]
    ten["/api/tenancy/me (GET)<br/>NoEntitlementRequired, own membership.role"]
    cap["/api/capabilities (GET)"]
  end
  subgraph spa["src/Decisya.Web bundle"]
    app["App.tsx: route /accounts (view 'accounts'), GatedPage,<br/>manifest refresher (ADR-0008 am. 1 point 4)"]
    acc["src/accounts/<br/>AccountsPage, AccountList, LimitUse,<br/>CreateAccountForm, RenameAccountForm,<br/>form-model.ts, messages.ts"]
    lapi["src/api/ledger.ts<br/>wire types, parsers, list/create/rename"]
    tapi["src/api/tenancy.ts<br/>fetchOwnRole -> 'owner' | 'not-owner'"]
    bffts["src/api/bff.ts apiFetch<br/>(X-XSRF-TOKEN on non-GET)"]
    money["src/money/<br/>minor-units.ts, currencies.ts,<br/>currency-exponents.json"]
    lock[/"src/api/ledger-contract.lock.json<br/>sha256 of ledger.json"/]
  end
  ledjson[/"Ledger.Contracts openapi/ledger.json"/]
  iso[/"SharedKernel IsoCurrencies"/]

  browser -- "GET /accounts" --> fb
  app --> acc
  acc --> lapi
  acc --> tapi
  acc --> money
  lapi --> money
  lapi --> bffts
  tapi --> bffts
  bffts -- "same origin, cookie" --> proxy
  proxy -- "Bearer" --> led
  proxy -- "Bearer" --> ten
  app -. "re-fetch once on 403" .-> cap
  lock -. "Vitest + ContractTests compare" .-> ledjson
  money -. "Vitest + ContractTests compare" .-> iso
```

The C4 container view is unchanged: the same browser, BFF, Api and database. This excerpt adds the SPA's account components, their two API modules and the money module, and the two drift checks.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Decisya.Web/src/money/**` (`minor-units.ts`, `currencies.ts`, `currency-exponents.json`, Vitest files) | new | frontend-dev |
| `src/Decisya.Web/src/api/ledger.ts`, `src/api/tenancy.ts`, `src/api/ledger-contract.lock.json`, their Vitest files | new | frontend-dev |
| `src/Decisya.Web/src/accounts/**` (components, `form-model.ts`, `messages.ts`, Vitest files) | new | frontend-dev |
| `src/Decisya.Web/src/routes.ts`, `src/App.tsx`, `src/api/bff.ts` (one exported type, `ApiFetchLike`; `apiFetch` unchanged), `src/styles.css`, `src/static-rules.test.ts`, `src/audited-pages.test.ts`, `eslint.config.js`, `tsconfig.json` (`resolveJsonModule`) | changed | frontend-dev |
| `src/Decisya.Web/e2e/accounts.spec.ts`, `e2e/ledger-stubs.ts`, `e2e/accounts-journey.ts`, `src/accounts-journey.test.ts` (new); `e2e/support.ts`, `e2e/audited-pages.ts`, `e2e/axe.spec.ts`, `e2e/capabilities.spec.ts`, `e2e/login-flow.spec.ts` (changed) | new / changed | frontend-dev (test-engineer has no lane in `src/Decisya.Web/**`, the #26 D7 gap; at G5 it maps and routes changes) |
| `tests/Decisya.ContractTests/SpaLedgerClientLockTests.cs`, `SpaCurrencyTableTests.cs` | new | test-engineer |
| `tests/Decisya.Api.Tests/Authentication/TenancyPipelineIntegrationTests.cs` (two cases) | changed | test-engineer |
| `src/Decisya.Bff/**`, `src/Decisya.Api/**`, `src/Modules/**` (Ledger.Contracts and `openapi/ledger.json` included), `deploy/keycloak/**`, AppHost, `deploy/**`, `.github/**`, `package.json`, lockfile, `vite.config.ts`, `playwright.config.ts` | **unchanged** | backend-dev, identity-dev, platform-dev, devops: nothing to do |

**Packages: none.** No npm and no NuGet package. `SpaPackageTests` stays unchanged. Vitest stays in the `node` environment (the #338 rule): no jsdom, no Testing Library. Component behaviour is proven in Playwright; every rule that can be a pure function (amount parsing, formatting, form validation, response parsing, message building) lives in a module without React so Vitest can test it. If an implementer finds a package is needed, it goes back to Marco before any code (G0).

## D1 – BFF forwarding: already in place, no change

Checked against the code:
- `ProxyConfiguration.BuildRoute` maps **`/api/{**catch-all}`** for `GET, HEAD, POST, PUT, PATCH, DELETE` to the one `decisya-api` cluster, behind the authenticated policy. `/api/tenancy/me`, `/api/ledger/accounts`, `/api/ledger/accounts/{id}` and `/api/ledger/accounts/{id}/name` are all covered. An anonymous caller gets 401, never a redirect.
- `ApiAntiforgeryMiddleware` runs in the proxy pipeline for every `/api` request. `AntiforgeryCheck` treats every verb other than GET, HEAD, OPTIONS and TRACE as mutating and refuses it with 403 (`application/problem+json`, title "The request could not be verified.") unless `X-XSRF-TOKEN` matches. POST and PUT on the ledger are covered by construction; #341 G5 proved it on one ledger POST and one PUT.
- The route removes `Cookie` and `X-XSRF-TOKEN` before forwarding, attaches the Bearer token, and `ReplaceUpstreamErrorBodyResponseTransform` replaces every 5xx body with a generic problem. 4xx problem bodies (the ledger's `code` and `limit`) pass through unchanged.
- `/api/**` is the `api` rate-limit class (300 per minute per session partition by default); a 429 reaches the SPA.
- `/accounts` is not a reserved prefix of `SpaHosting.ReservedPrefixes`, so the fallback serves the constant shell for it, with no cookie and no authorization metadata, like every other SPA path.

**Change: none, in any lane.** The SPA side already exists: `apiFetch` (`src/api/bff.ts`) sends same-origin with the cookie and sets `X-XSRF-TOKEN` from `__Host-decisya-xsrf` on every non-GET call.

## D2 – Route, navigation and gating

- **Path `/accounts`**, label "Accounts", heading "Accounts", feature key `FEATURE_KEYS.transactions` (`ledger.transactions`, the key the ledger group already requires; no new key). Document title "Accounts – Decisya" from the existing `documentTitle`. It never carries an account name, an amount or a role.
- **Order in `routes`:** Home, Accounts, Transactions, Scenarios. The primary navigation follows `routes`.
- **`RouteDef` gains `readonly view: RouteView`** with `type RouteView = 'home' | 'not-built' | 'accounts'`. Home is `'home'`, `/transactions` and `/scenarios` stay `'not-built'`, `/accounts` is `'accounts'`. `routes.ts` stays plain data with no component import, so Vitest can keep importing it. `App.tsx` maps the view to its element: `'not-built'` keeps today's "This feature is not built yet." text, `'accounts'` renders `<AccountsPage …/>` inside `GatedPage`.
- **Gating is unchanged:** `GatedPage` shows the sign-in prompt to a signed-out visitor and the denial page when the manifest lacks the key. `AccountsPage` mounts only when the caller is signed in and allowed, so a signed-out visitor makes no `/api/ledger` or `/api/tenancy` call (G1 Story 1, signed-out scenario).
- **The page address carries no state.** There is no `/accounts/{id}`, no rename path and no query parameter. The rename and create forms live in React state only (NFR-89).
- **Manifest re-fetch on 403 (ADR-0008 amendment 1 point 4).** `/accounts` is the first gated screen that calls `/api`, so the existing `createManifestRefresher` gets its first consumer:
  - `App` creates one refresher per page load (a ref, `createManifestRefresher(() => loadManifest())`) and passes `onForbidden` to `AccountsPage`.
  - When a result comes back with status `ready`, `App` replaces `session.manifest` (and `manifestStatus`). If the key is now denied, the route turns into the denial page on the next render.
  - The refresher already limits itself to one re-fetch per page load, so a 403 can never loop. `/api/tenancy/me` never calls `onForbidden` (it has no entitlement).

## D3 – How the SPA talks to the accounts API

**A hand-kept typed client with runtime parsers, no generator.** This follows what the repository already does (`bff.ts` `parseMe`, `capabilities.ts` `parseManifest`: hand-written types, every response read as `unknown` and parsed), and G0 expects no new package. #341 deferred the client generator to #342 (#341 Q2); this note resolves it as "hand-kept, guarded by drift checks" (D7). A generator would be a new npm package with its own approval; nothing here needs one.

**`src/Decisya.Web/src/api/ledger.ts`** (fixed interface; frontend-dev may add private helpers):

```ts
/** Wire shapes, exactly ledger.json's schemas. Exported as types only (e2e stubs use them). */
export interface WireMoney { readonly amountMinor: number; readonly currency: string }
export interface WireAccount {
  readonly id: string; readonly name: string; readonly currency: string;
  readonly openingBalance: WireMoney; readonly openingDate: string | null;
  readonly balance: WireMoney; readonly currencyLocked: boolean;
}
export interface WireAccountList { readonly accounts: readonly WireAccount[]; readonly usage: { readonly used: number; readonly limit: number | null } }
export interface WireCreateAccountRequest { readonly name: string; readonly currency: string; readonly openingBalance?: WireMoney; readonly openingDate?: string }
export interface WireRenameAccountRequest { readonly name: string }

/** Client model: amounts are bigint minor units (D4). */
export interface Money { readonly minor: bigint; readonly currency: string }
export interface Account {
  readonly id: string; readonly name: string; readonly currency: string;
  readonly openingBalance: Money; readonly openingDate: string | null; readonly balance: Money;
}
export interface AccountList { readonly accounts: readonly Account[]; readonly used: number; readonly limit: number | null }

export type LedgerFailure =
  | { readonly kind: 'session-ended' }   // 401
  | { readonly kind: 'forbidden' }       // 403
  | { readonly kind: 'rate-limited' }    // 429
  | { readonly kind: 'failed' };         // 5xx, any other status, network error, timeout, unusable body

export type ListResult = { readonly kind: 'ok'; readonly list: AccountList } | LedgerFailure;
export type CreateResult =
  | { readonly kind: 'created'; readonly account: Account }
  | { readonly kind: 'invalid' }                                   // 400, any code
  | { readonly kind: 'limit-reached'; readonly limit: number | null } // 409 ledger.account_limit_reached
  | LedgerFailure;
export type RenameResult =
  | { readonly kind: 'renamed'; readonly account: Account }
  | { readonly kind: 'invalid' }                                   // 400
  | { readonly kind: 'not-found' }                                 // 404
  | LedgerFailure;

export interface CreateAccountInput {
  readonly name: string;            // sent exactly as typed; the server trims and decides (A4)
  readonly currency: string;        // a code from CURRENCY_CODES
  readonly opening: { readonly minor: bigint; readonly date: string } | null;
}

/** Declared and exported in bff.ts beside apiFetch (tenancy.ts uses it too); the default is apiFetch, tests pass a fake. */
type ApiFetchLike = (path: string, init?: RequestInit, onForbidden?: () => void, onRateLimited?: () => void) => Promise<Response>;
export interface LedgerDeps { readonly fetch: ApiFetchLike; readonly onForbidden?: () => void }
export function listAccounts(deps?: LedgerDeps): Promise<ListResult>;
export function createAccount(input: CreateAccountInput, deps?: LedgerDeps): Promise<CreateResult>;
export function renameAccount(accountId: string, name: string, deps?: LedgerDeps): Promise<RenameResult>;
export function parseAccountList(body: unknown): AccountList | null;
export function parseAccount(body: unknown): Account | null;
/** A 409 body: the limit when the code is ledger.account_limit_reached (null when `limit` is unusable); 'other' for any other 409. */
export function parseLimitRefusal(body: unknown): { readonly limit: number | null } | 'other';
```

Rules:
- **Paths** are fixed literals: `/api/ledger/accounts` and `` `/api/ledger/accounts/${encodeURIComponent(id)}/name` ``. `renameAccount` refuses (returns `failed` without a request) an id that is not a lower-case canonical UUID; ids only ever come from a parsed list.
- **Requests** go through `apiFetch`, with `Content-Type: application/json` set explicitly on POST and PUT (a string body would otherwise go as `text/plain`, which the ledger refuses with 400). Bodies are built from the `Wire*Request` types with `JSON.stringify`. With no opening balance, both `openingBalance` and `openingDate` are **omitted** (the server refuses unknown members, so nothing else is ever added).
- **Timeouts:** every call passes `AbortSignal.timeout(15_000)`. A timeout or a thrown `fetch` is `failed`.
- **Responses are parsed, never trusted.** A tolerant reader: the parsers require each member they use, with its type, and ignore members they do not know (#341's version rule allows additive members; the drift check in D7 makes any change visible). `amountMinor` must pass `fromWireAmount` (D4), `currency` must be a code in the client table, `balance.currency` and `openingBalance.currency` must equal the account's `currency`, `id` must be a canonical UUID, `used` must be a non-negative safe integer, `limit` a non-negative safe integer or `null`. Any failure makes the whole list `failed` (fail closed): the page never shows a partial or guessed list.
- **Problem bodies:** only `code` (400 and 409) and `limit` (409 limit) are read. `title`, `detail`, `traceId` and every other member are never read, shown or logged. A 5xx body is never read.
- **No cache.** `listAccounts` is called on every mount of `AccountsPage` and after every write outcome listed in D5. There is no module-level state in `ledger.ts`.

**`src/Decisya.Web/src/api/tenancy.ts`:**

```ts
export type OwnRole = 'owner' | 'not-owner';
/** 'owner' only for an object whose membership.role is exactly the string "Owner". */
export function parseOwnRole(body: unknown): OwnRole;
export function fetchOwnRole(fetcher?: ApiFetchLike): Promise<OwnRole>;
```

- `GET /api/tenancy/me` through `apiFetch`, with no `onForbidden` (the endpoint carries `NoEntitlementRequired`, so a 403 there says nothing about the plan) and the same 15 s timeout.
- **Any** other answer is `'not-owner'`: a non-200 status, a network error, a timeout, `{}` (a platform admin), a missing `membership`, `"Member"`, any other role string, a different case (`"owner"`). It never throws.
- The parser reads `membership.role` only. It never reads, returns or keeps `tenant.id`. The role lives in `AccountsPage` state only: never in the address, the title, a cookie or web storage (G1 Story 5).
- **The role is a display hint, never a control.** The server's `Ledger.Owner` policy stays the control (403 for a member's write).

## D4 – Money in the browser (R-A2, ADR-0027)

**Where:** `src/Decisya.Web/src/money/`, a pure module (no React, no `api`, no `session`). It is the one place that converts amounts. EP-04 (transactions) and EP-01#2 (first account at onboarding) reuse it; they do not copy it.

```ts
// minor-units.ts
export type MinorUnitExponent = 0 | 2 | 3 | 4;
export const MAX_WIRE_MINOR = 9_007_199_254_740_991n;   // ADR-0027 point 2, = MoneyDto.MaxAmountMinor
export const MIN_WIRE_MINOR = -9_007_199_254_740_991n;
export type AmountParse =
  | { readonly ok: true; readonly minor: bigint }
  | { readonly ok: false; readonly reason: 'empty' | 'not-a-number' | 'too-many-decimals' | 'out-of-range' };
export function parseMajorToMinor(text: string, exponent: MinorUnitExponent): AmountParse;
export function minorToMajorText(minor: bigint, exponent: MinorUnitExponent): string; // "1250.00", "-45.50", "5000"
export function formatMoney(minor: bigint, exponent: MinorUnitExponent, code: string): string; // "1,250.00 EUR"
/** The only bigint -> number conversion in the SPA; throws RangeError outside the wire range. */
export function toWireAmount(minor: bigint): number;
/** A wire amountMinor: a number that passes Number.isSafeInteger, else null. */
export function fromWireAmount(value: unknown): bigint | null;

// currencies.ts
export const CURRENCY_CODES: readonly string[];               // sorted, from currency-exponents.json
export function exponentOf(code: string): MinorUnitExponent | null;
export function currencyLabel(code: string): string;          // "EUR – Euro"; the code alone when no name is known
```

**Parsing typed text (exact, no floating point):**
1. Trim ASCII whitespace. Empty gives `empty` (the field is optional; the form decides what empty means).
2. The text must match `^-?[0-9]+(\.[0-9]+)?$` exactly, else `not-a-number`. No `+`, no grouping separator, no comma as decimal mark, no exponent form, no leading or trailing dot, no Unicode digits. The field hint states the format (D6).
3. The fraction length must be at most the exponent, else `too-many-decimals`. Trailing zeros count: `"12.500"` in EUR is refused, never trimmed (G1 Story 2a). For exponent 0 any fraction is refused (`"5000.5"` in JPY).
4. Right-pad the fraction with zeros to the exponent, join integer and fraction digits, and build the value with `BigInt(digits)`, negated for a leading `-`. `"-0"` and `"-0.00"` give `0n`.
5. Outside `[MIN_WIRE_MINOR, MAX_WIRE_MINOR]` gives `out-of-range` (G1: `"90071992547409.91"` EUR is exactly `9007199254740991n` and is accepted; one more minor unit is refused).

No step uses `Number`, `parseFloat`, `parseInt`, `Math`, `toFixed` or a multiplication by a power of ten. The value stays a `bigint` until `toWireAmount` turns it into the JSON number, which is exact because the range check has already run. `JSON.stringify` writes it as an integer, which ADR-0027 point 3 requires.

**Formatting (exact, deterministic in both browsers):** `formatMoney` works on the decimal string of the `bigint` (`String(minor)`): split off the sign, left-pad with zeros to at least `exponent + 1` digits, insert `.` before the last `exponent` digits (none for exponent 0), group the integer part in threes with `,`, then append a space and the code. Negative values get a leading ASCII `-` (`"-45.50 EUR"`). It is English only (A5), so `Intl.NumberFormat` and `toLocaleString` are not used: their output differs between browser versions and they would bring a `number` back in.

**Reading the wire:** `fromWireAmount` accepts only a `number` for which `Number.isSafeInteger` is true and returns `BigInt(value)`. Anything else (a fraction, a string, `null`, a value outside the safe range that `JSON.parse` has already rounded) is `null`, which fails the response parse (D3). ADR-0027 point 2 makes the server fail rather than emit such a value, so this is defence in depth.

**The currency exponent source: a client table kept in step with `Decisya.SharedKernel.IsoCurrencies`.**
- The API has no currency list, and G1 keeps the ledger contract unchanged, so the SPA cannot ask the server. A client table is the only option without a contract change.
- **File:** `src/money/currency-exponents.json`, schema `{ "version": 1, "exponents": { "<CODE>": 0 | 2 | 3 | 4, … } }`, one entry per code of `IsoCurrencies` (the 2024-08 table: 17 codes with exponent 0, the 2-decimal list, 7 with exponent 3, CLF and UYW with exponent 4). JSON, not TypeScript, so a .NET test can read it without parsing TypeScript. `tsconfig.json` gains `"resolveJsonModule": true` (a frontend-dev config line, not a package; #338 D7 foresaw it). `currencies.ts` imports the file; nothing else does.
- **Kept in step by two checks**, one per CI lane, so a change on either side fails a test in the lane that the change triggers (D7).
- **Names:** `currencyLabel` uses the browser's built-in `Intl.DisplayNames(['en'], { type: 'currency' })` and falls back to the code. The name is a label only: the option value, every request and every test selector use the code, so browser differences in a name cannot change behaviour.
- A server code missing from the table fails the list parse (fail closed) rather than show an amount with a guessed exponent. The checks in D7 keep that from happening silently.

## D5 – Error handling: fixed messages

Every text below is a constant in `src/accounts/messages.ts` (English, the interface language, A5). The only server value ever shown is the limit number of a limit refusal. No message carries a status code, a title, a detail, a trace id or a code.

| Call | Answer | Page behaviour | Text |
| --- | --- | --- | --- |
| list | 200, parse ok | list, limit use | – |
| list | parse fails, 5xx, other status, network, timeout | alert in place of the list; no blank view | "Your accounts could not be loaded. Reload the page to try again." |
| list | 401 | alert with a "Sign in" link (`loginUrl(pathname, search)`) | "Your session has ended. Sign in again to continue." |
| list | 403 | alert; `onForbidden()` (manifest re-fetch once, D2) | "Accounts are not available to you." |
| list | 429 | alert; no automatic retry | `TOO_MANY_REQUESTS_MESSAGE` (existing, `bff.ts`) |
| role | anything but 200 with role "Owner" | no create or rename control; member statement once the lookup has settled | "Only the owner of this space can add or rename accounts." |
| create | 201, parse ok | form cleared, list reloaded, focus to the new account's heading | – |
| create | 400 (any code) | alert next to the form; form keeps its values | "The account could not be created. Check the name, the currency and the opening balance, then try again." |
| create | 403 | alert; `onForbidden()`; role read again once | "Only the owner of this space can add or rename accounts. If you are the owner, reload the page and try again." |
| create | 409 `ledger.account_limit_reached` | alert next to the form, focus stays; list reloaded; form keeps its values | "You can have at most {limit} accounts on your plan, so this account was not created." (`limit` from the problem body; G1 Story 3 text) — when `limit` is missing or unusable: "You have reached the account limit of your plan, so this account was not created." |
| create | other 409, 5xx, other status, network, timeout, 201 with an unusable body | alert; list reloaded once (the account may exist) | "The account could not be created. Please try again." |
| rename | 200, parse ok | rename form closed, list reloaded, focus back to the account's rename button | – |
| rename | 400 | alert in the rename form; it stays open with the value | "The name could not be saved. Check the name and try again." |
| rename | 403 | as create 403 | (create 403 text) |
| rename | 404 | rename form closed, list reloaded, alert | "That account was not found. The list has been reloaded." |
| rename | 5xx, other status, network, timeout | alert; list reloaded once | "The name could not be saved. Please try again." |
| create, rename | 401 / 429 | as list 401 / 429 | as list |

- **Why the write 403 text names both cases:** the Ledger owner policy and the BFF's antiforgery check both answer 403, and the client cannot tell them apart from a contract (only from a `title`, which is not one). The text is right for a member and gives an owner the one useful action. This satisfies G1 Story 5's last scenario.
- **Limit text and source:** the screen holds no limit number. `used` and `limit` come from `usage`, and the refusal's number comes from the 409 body.
- **Limit use text** (`LimitUse`): "{used} of {limit} accounts used" when `limit` is a number; "{used} account used" / "{used} accounts used" when `limit` is `null` (EP-03 Pro, G1 Story 1). When `used >= limit`, the next sentence is "You have reached the account limit of your plan." The create form stays reachable (G1 Story 3). Empty list: "There is no account yet."

## D6 – Components, boundaries and accessibility rules

```text
src/Decisya.Web/src/
  money/                 pure; imports nothing outside money/ (D4)
  api/ledger.ts          imports ./bff and ../money only (D3)
  api/tenancy.ts         imports ./bff only (D3)
  api/ledger-contract.lock.json   D7
  accounts/
    AccountsPage.tsx     route element: loads list and role in parallel, holds all state, the alert region
    LimitUse.tsx         the use text and the limit-reached sentence
    AccountList.tsx      the list; per account: name heading, currency, balance, rename control (owner only)
    RenameAccountForm.tsx  inline form inside one account item
    CreateAccountForm.tsx  name, currency, opening balance, opening date, submit
    form-model.ts        pure: validateCreate, validateRename, field error codes (amounts through ../money only)
    calendar-date.ts     pure: validateDate (integer arithmetic on a calendar date; handles no amount)
    messages.ts          every fixed text of D5 and D6
    *.test.ts            Vitest (pure modules only)
```

**Import boundaries (Vitest rule, the #338 `legal-boundary.test.ts` shape):**
- `src/accounts/**` imports only `react`, `react-router`, `../api/ledger`, `../api/tenancy`, `../api/bff` (constants and `loginUrl`), `../money/*`, `../PageHeading` and its own files. Never `../session`, `../legal/**` or `../api/capabilities`. It receives `onForbidden` as a prop.
- Only `App.tsx` imports from `src/accounts/`.
- `fetch(` appears in non-test sources only under `src/api/**` (today `bff.ts` and `capabilities.ts`). `src/accounts/**` and `src/money/**` never call it.
- `src/legal/**` keeps its #338 rule.

**Page structure (fixed order):** h1 "Accounts" → limit use → h2 "Your accounts" with the list (or the empty statement) → member statement (not-owner only) → h2 "Add an account" with the create form (owner only). Keyboard order on an owner's page: skip link → header → primary navigation → each rename control (in list order) → create fields → submit → footer. This refines G1 Story 6's enumeration (the list, with its rename controls, comes before the form); G5 asserts this order.

**The list** is a `<ul>`. Each `<li>` holds an `<h3>` with the account name, then the currency and the balance (`formatMoney`) as text in the same item, then the owner's "Rename" button. A list rather than a table, because four columns do not reflow at 320 CSS pixels without horizontal scrolling (G1 Story 6). The balance is tied to its name by the item and the heading.

**Names are text only.** React renders every name as a text node. The existing S-c rule (no `innerHTML`, no `dangerouslySetInnerHTML`) already covers `src/accounts/**`. `"<b>Trip</b> & co"` renders literally (G1 Story 2).

**Create form (exactly four fields, G1 Story 2):**
- Name: `<input type="text">`, no `maxLength` of 80 (the user must be able to type 81 characters to get the message). `validateCreate` trims Unicode whitespace and counts code points (`[...trimmed].length`), 1 to 80. The value is sent as typed.
- Currency: a native `<select>` with a first option "Choose a currency" (value `""`) and one option per `CURRENCY_CODES` entry, value = code, label = `currencyLabel(code)`.
- Opening balance: `<input type="text" inputMode="decimal" autoComplete="off">`, **never `type="number"`** (a number input hands back a float and parses by locale). Hint: "Optional. Use digits and a full stop for decimals, for example 1250.00 or -45.50."
- Opening date: `<input type="text" inputMode="numeric" autoComplete="off">` with the hint "Required with an opening balance. Format YYYY-MM-DD, for example 2026-12-01." Not `type="date"`: its displayed format follows the browser's locale and would contradict the stated format. `validateDate` checks `^[0-9]{4}-[0-9]{2}-[0-9]{2}$`, year 1 to 9999, month 1 to 12, and the day against the month with the Gregorian leap rule, in integer arithmetic only (no `Date`). The server's strict ISO parse stays final.
- Field errors (constants in `messages.ts`): "Enter a name for the account." / "The name can have at most 80 characters." / "Choose a currency." / "Enter the opening balance as a number, for example 1250.00." / "{CODE} allows at most {n} decimal places." / "The opening balance is too large." / "Enter the opening date for the opening balance." (balance without date, on the date field) / "Enter the opening balance for the opening date." (date without balance, on the balance field) / "Enter the date as YYYY-MM-DD, for example 2026-12-01."
- On submit with errors: nothing is sent, each error is text next to its field tied by `aria-describedby`, the field has `aria-invalid="true"`, focus goes to the first invalid field. Changing the currency re-validates a non-empty balance at once (G1 Story 2a).
- **Double submit:** an in-flight ref guard (the `signingOut` pattern in `App.tsx`) ignores a second activation; the submit button gets `aria-disabled="true"` while a request is open. Not the `disabled` attribute: it would drop focus to the document body in Firefox.

**Rename:** "Rename" buttons have the accessible name "Rename {name}". Activating one replaces it with an inline form: one text field labelled "New name for {name}", "Save" and "Cancel". Focus goes to the field. Escape or Cancel closes it and returns focus to the rename button. One rename form is open at a time. The currency is shown as plain text, not as a field (G1 Story 4).

**Announcements, one mechanism per outcome (G1 Story 6, "no outcome is announced twice"):**
- Successes move focus: after a create, to the new account's `<h3>` (`tabIndex={-1}`); after a rename, back to that account's rename button, whose name now carries the new name.
- Refusals and failures use one `role="alert"` element per region (the page, the create form, the open rename form) and never move focus (G1 Story 3).
- Field errors are announced through focus on the first invalid field and its `aria-describedby`.

**Write controls appear only when both the list has loaded and the role is `'owner'`.** While the role is unknown, or after any role failure, the list is shown with no create form, no create control and no rename control in the DOM (G1 Story 5).

## D7 – Drift checks (contract and currency table)

The CI lanes split the repository: the `spa` lane runs only when `src/Decisya.Web/**` changes, the `dotnet` lane only when something else changes. A check that lives in one lane is blind to a change that only triggers the other. Each pair below therefore has one check in each lane.

| Pair | Web-side change caught by (spa lane) | Backend-side change caught by (dotnet lane) |
| --- | --- | --- |
| `ledger.json` ↔ `src/api/ledger.ts` | `src/api/ledger-contract.test.ts` (Vitest): reads `../Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json` from the web root; asserts the property names and `required` lists of `AccountDto`, `AccountListResponse`, `AccountUsageDto`, `MoneyDto`, `CreateAccountRequest`, `RenameAccountRequest` equal the key lists the parsers and the `Wire*` types use (exported `as const` arrays in `ledger.ts`); `MoneyDto.amountMinor` `minimum`/`maximum` equal `MIN_WIRE_MINOR`/`MAX_WIRE_MINOR`; the `code` enum contains `ledger.account_limit_reached`; the three operations the client calls exist with the statuses `ledger.ts` handles; and the lock file's hash equals the document's hash | `tests/Decisya.ContractTests/SpaLedgerClientLockTests` (Category=Contract): the SHA-256 in `src/Decisya.Web/src/api/ledger-contract.lock.json` equals the hash of `openapi/ledger.json`. A backend change to the document fails this test until the lock is updated, which touches `src/Decisya.Web` and so runs the Vitest check |
| `IsoCurrencies` ↔ `src/money/currency-exponents.json` | `src/money/currency-table.test.ts` (Vitest): reads `../Decisya.SharedKernel/Money/IsoCurrencies.cs`, extracts the four arrays `ZeroDecimalCodes`, `TwoDecimalCodes`, `ThreeDecimalCodes`, `FourDecimalCodes` by name, and asserts the JSON equals them (codes and exponents, both directions). Non-vacuous: each array found and non-empty, more than 150 codes, EUR 2, JPY 0, KWD 3, CLF 4 present | `tests/Decisya.ContractTests/SpaCurrencyTableTests` (Category=Contract): sweeps every three-letter code `AAA` to `ZZZ` through `Currency.TryFromCode` (17 576 calls, no access to internals) and asserts the set of accepted codes and their `MinorUnitExponent` equal the JSON, both directions |

- **Lock file:** `src/Decisya.Web/src/api/ledger-contract.lock.json`, `{ "version": 1, "source": "src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json", "sha256": "<lower-case hex>" }`. The hash is SHA-256 over the file's UTF-8 bytes with CRLF normalised to LF (`.gitattributes` already sets `eol=lf`; the normalisation keeps the check stable on any checkout). Both sides compute it the same way.
- The .NET tests locate repository files by walking up to the folder that holds `decisya.slnx` (the `RepoPaths` pattern of `Decisya.Bff.Tests`). A missing or empty file fails (never passes vacuously, the #338 M3 rule).
- No CI change: the two lanes already run these tests (`npm run test` in the spa job, the Contract category in the fast .NET lane and in the pre-push filter).

## D8 – Styling: CSS custom properties (Marco's design decision)

- `styles.css` `:root` gains spacing and type tokens beside the existing colour tokens: `--space-1` (0.25rem), `--space-2` (0.5rem), `--space-3` (0.75rem), `--space-4` (1rem), `--space-6` (2rem), `--font-size-small` (0.875rem), `--font-size-large` (1.25rem), plus `--field-border` and `--error-text` (colours, chosen to meet WCAG 2.2 AA contrast on `--bg`; `--alert-text` may serve as `--error-text`).
- Every new rule for the account screen uses only `var(--…)` for colour, background, border colour, margin, padding, gap and font size.
- **The existing rules move to the same tokens in this PR**, value for value (a mechanical change with no visual difference). Without it, "every colour, spacing and font size through custom properties" would hold only for the new screen, and a later design pass would still have to edit components' rules one by one.
- Static rule (Vitest, `static-rules.test.ts`): outside the `:root` block, no colour literal (hex, `rgb(`, `hsl(`, or a named colour other than `transparent`, `currentColor`, `inherit`) and no length literal in `margin*`, `padding*`, `gap*` or `font-size` (allowed: `var(--…)`, `0`, `auto`, `inherit`). `min-height` (target size), `outline` widths and positioning offsets are not covered: they are accessibility and layout constants, not design values.
- Layout: no fixed widths; the list and the form reflow at 320 CSS pixels (G1 Story 6).

## D9 – E2E: test data, seeding and two-tenant isolation (G1 Story 8)

**What exists:** the dev realm (`deploy/keycloak/decisya-realm.json`) seeds `dev-alice` and `dev-bob`, each a `tenant-user` with its own fixed `tenant_id`, and `dev-admin`. A space is created by JIT provisioning on the user's first `/api` call, with that user as Owner (`TenantMembershipGate`). A second user with the same `tenant_id` and no membership row is refused, never joined. No endpoint creates a membership or deletes an account (EP-10, EP-12). CI's `e2e` job (`fullstack.py e2e`) starts the AppHost with ephemeral containers and a throwaway data volume, so each CI run starts with an empty database and a freshly imported realm. The harness refuses to run outside GitHub Actions (`require_ci`). Marco's local stack is persistent.

**Design: two layers in `e2e/accounts.spec.ts`.**

1. **Journey on the real stack (no stub), one owner per browser project.**
   - `support.ts` gains `dev-bob` (`DevUser`, `EMAILS`: `bob@decisya.test`) and `accountsOwnerFor(projectName)`: `firefox` → `dev-alice`, `chromium` → `dev-bob`; any other project name throws. The two browser projects of one run therefore never share a space, and both start empty on a fresh stack. **No realm change and no new user.**
   - **The journey adapts to the space it finds (Q1, Marco's choice (D)).** It first reads `GET /api/ledger/accounts` through the page (same origin, the session cookie) and picks its path from `usage`. It never deletes, resets or works around data.

     | Space at the start | Path (`accounts-journey-path`) | Real-stack steps |
     | --- | --- | --- |
     | `used == 0` | `full` | the empty state ("0 of 2 accounts used", "There is no account yet.", the create form); create EUR `1250.00` on `2026-12-01`; create JPY `5000`; the third create refused with the real 409; rename; cancel a rename |
     | `0 < used < limit` (one account on Free) | `topped-up` | create EUR `1250.00` on `2026-12-01` until `used == limit` (one create on Free); the third create refused with the real 409; rename; cancel a rename |
     | `used >= limit` | `at-limit` | the third create refused with the real 409; rename; cancel a rename |
     | `limit == null`, or the list does not answer 200 | none: the journey fails | it needs a limited plan and a readable list; it never guesses |

     - **CI requires the full path.** When the run requires it (the flag below) and the path is not `full`, the journey fails before any write with the fixed message "The accounts journey needs a fresh stack: this user's space already holds accounts." So a CI run always proves the real create, the real refusal and the antiforgery round trip.
     - **The step contents, wherever a path includes them:**
       - a create: the observed request (`page.waitForRequest`, observed, never fulfilled) carries the expected `amountMinor` (`125000` for EUR `1250.00`, `5000` for JPY `5000`), the `currency` and an `X-XSRF-TOKEN` header; the answer is 201; the list shows the formatted balance ("1,250.00 EUR", "5,000 JPY") and the new use text; focus is on the new account's heading; at `used == limit` the limit-reached sentence shows;
       - the third create (a canary name, a valid form): the observed request carries `X-XSRF-TOKEN`; the answer is a real 409 (not 403, which proves the antiforgery check passed and the owner policy allowed it); the page shows "You can have at most {limit} accounts on your plan, so this account was not created." with the server's `limit`, the list still shows `limit` accounts, the form keeps its values, focus stays;
       - rename: the first listed account is renamed to a canary name; the observed PUT carries `X-XSRF-TOKEN` and answers 200; the list shows the canary name; focus returns to "Rename {canary}". On the `topped-up` and `at-limit` paths the journey then renames it back to its original name and asserts the list shows it again, so a used space keeps the names it had (the restore is a second real PUT, asserted the same way);
       - cancel: a rename form opened and closed with Escape leaves the name unchanged and focus on the rename button.
     - **Effects on a persistent stack (Marco's own spaces):** the `at-limit` path leaves the space exactly as it found it. The `topped-up` path leaves one journey-created account in the space for good (no endpoint deletes it); from then on that space takes the `at-limit` path.
   - **The flag: the existing `GITHUB_ACTIONS` variable, so no workflow change is needed.** What I found:
     - GitHub-hosted runners set `GITHUB_ACTIONS=true` in every step.
     - `.github/scripts/fullstack.py` `cmd_e2e` starts Playwright with `base_env()`, which drops every `GITHUB_*` variable **except** `GITHUB_ACTIONS` (an explicit exception in the code), every `ACTIONS_*` and `E2E_*` variable and anything named like a token, secret or password, then adds `E2E_DEV_PASSWORD`. So `GITHUB_ACTIONS=true` reaches Playwright in the `e2e` job today.
     - `fullstack.py` refuses to run unless `GITHUB_ACTIONS == "true"` (`require_ci`), and the `e2e` job is the only place CI runs Playwright. The harness therefore cannot run on the host, and a local run has no `GITHUB_ACTIONS` unless someone sets it by hand.
     - Rule (fixed): `e2e/support.ts` exports `accountsJourneyRequiresFullPath(): boolean`, true exactly when `process.env.GITHUB_ACTIONS === 'true'`. It is the only place the spec reads the variable. A local shell that sets it by hand only makes the journey stricter (fail closed).
     - What the flag can and cannot do: on CI's fresh stack the space is empty, so the journey takes `full` with or without the flag. The flag only turns an unexpectedly used CI space into a failure instead of a shorter path. If a later harness change dropped the variable, a fresh CI run would still take `full`; the path report below shows it either way.
     - No workflow or script change, so neither the CI-tooling rules nor a review-required path is touched. If G4 finds the variable does not reach Playwright, it **stops and reports**: a change to `.github/scripts/fullstack.py` or `.github/workflows/ci.yml` would be devops's (`.github/**`), a CI-tooling change under the issue skill's rules, and a separate decision for Marco, not a change made inside the web lane.
   - **Neither path can pass vacuously (G5 checks this):**
     - The journey keeps a set of proved facts, added only right after the assertion that proves each one: `empty-state`, `create-request-exact` (amount, currency, XSRF header), `create-listed`, `limit-refused-409`, `limit-message`, `rename-put-200`, `rename-listed`, `rename-restored`, `rename-cancelled`, `storage-clean`, `no-client-cache`, `isolation`.
     - The last step asserts the set equals the path's required set exactly: `full` needs every fact except `rename-restored`; `topped-up` needs every fact except `empty-state`; `at-limit` needs every fact except `empty-state`, `create-request-exact` and `create-listed`. A step skipped by mistake, or an assertion removed, fails the run.
     - The `full` path must create exactly `limit` accounts and the `topped-up` path exactly `limit - used`; the journey counts the 201 answers it observed and asserts the count.
     - **The path taken is reported:** a test annotation `{ type: 'accounts-journey-path', description: '<path> (<browser>, used <n> of <limit> at start, full path required: <true|false>)' }` and one `console.log` line with the same text, which the `list` reporter prints in the run's output (CI log included). G5 quotes the line from the binding run; the binding run's path must be `full` in both browsers.
   - The remaining steps run on every path. On `topped-up` and `at-limit` they run while the account still carries the rename canary, that is between the rename and the restore, so the storage and isolation checks always look for a name that exists:
     - Story 7 and Story 5: neither canary name, the amount nor the role value (`Owner`) appears in `page.url()`, `document.title`, `context.cookies()`, `localStorage`, `sessionStorage` or `indexedDB.databases()`; no cookie or key outside the #338 allowlist;
     - leave to Home and return: a new `GET /api/ledger/accounts` is sent (no client cache);
     - **two-tenant isolation:** a new browser context signs in as the other dev user (`dev-bob` in firefox, `dev-alice` in chromium) and opens `/accounts`; none of this run's canary names appears. This is read-only, so it is valid in any order and on any data. The server-side isolation tests of #341 stay the control.
   - Canary names carry a per-run token (for example `Canary-<8 hex>`), so a run never matches an earlier run's names. They are not personal data.
   - The journey is one `test.describe.serial` per browser project (each step a `test`); the path is chosen in its first step and held in the describe's scope.
2. **States with stubbed API answers (`page.route`), data-independent, in both browsers.** Signed in as `dev-alice`; `**/api/ledger/accounts`, `**/api/ledger/accounts/*/name` and `**/api/tenancy/me` are fulfilled from `e2e/ledger-stubs.ts`, whose bodies are typed with `satisfies WireAccountList` / `WireAccount` (from `src/api/ledger.ts`), so a contract drift breaks the e2e typecheck. Covered here:
   - the exponent table of Story 2 and 2a beyond the limit of two (KWD `1500.000` → 1500000, CLF `1.2345` → 12345, EUR `0.07`, EUR `1250`, EUR `-45.50`, `90071992547409.91`): the test asserts the intercepted request body, then fulfils 201 with the matching account;
   - every field error, with a counter on the POST route proving no request is sent; the currency change re-check;
   - double submit (the POST answer is held until the test releases it; exactly one request);
   - a markup name rendered literally; a 400; a write 403; a rename 404; a 409 with `limit: 5` (the message names 5); the other-tab case (list "1 of 2", POST 409, then the reloaded list "2 of 2");
   - `limit: null` ("2 accounts used", no "of");
   - **the member view:** `/api/tenancy/me` answers `{"tenant":{"id":"…"},"membership":{"role":"Member"}}`; no create form, create control or rename control exists in the page or the tab order, and the member statement is shown; then `{}`, `"owner"` (wrong case), a 500, an aborted request and a never-answered request each leave the page without write controls and with the list shown;
   - list 401, 403, 429, 5xx and an aborted request: the fixed messages, no blank view; these tests set `monitor.allowConsoleErrors` (the existing pattern);
   - 320 CSS pixel width: `document.documentElement.scrollWidth <= 320` with the list and the form shown.

**The member as a real row.** A Member row cannot exist in the E2E stack without a new seeding path: JIT only ever makes an Owner, the realm test `At_least_two_enabled_tenant_users_have_distinct_tenant_ids_…` pins one tenant per user, and a SQL seed into `tenancy.memberships` would need a dev-only write path into the stack (the migrator, an init script after migration, or an admin endpoint). Each of those is a new surface with its own threat model, for a fact that a stub and an integration test prove more precisely. So:
- the E2E member view uses the stubbed role answer above;
- **test-engineer adds two cases to `TenancyPipelineIntegrationTests`** (Integration, real Api host and Postgres, the existing `SeedMemberAsync`): `GET /api/tenancy/me` returns `membership.role` exactly `"Member"` for a seeded member and exactly `"Owner"` for the JIT owner. This pins the two strings the SPA compares against;
- the member's write refusal (403) is already proven at the Api by #341's contract cases (`Decisya.Api.Tests`, member write 403).

G1 Story 8 ("a member of a space with accounts") is met as: the member view in the E2E stack through the stubbed role answer, and the member row through the Api integration test. G5 maps it so.

**Existing E2E files that change:** `capabilities.spec.ts` (navigation `['Home', 'Accounts', 'Transactions', 'Scenarios']` for the stubbed Pro manifest) and `login-flow.spec.ts` (expected navigation and the tab-order list gain "Accounts" after "Home"). No other spec reads ledger data.

**Axe (G1 Story 6):** `AuditedState` gains seven states for `/accounts`, each reached through the stubs of `ledger-stubs.ts` plus the interaction named: `accounts-empty-owner`, `accounts-two-owner`, `accounts-two-member`, `accounts-form-errors` (submit an empty form), `accounts-rename-open`, `accounts-limit-refused` (stubbed 409), `accounts-list-failed` (stubbed 500, console errors allowed). `audited-pages.test.ts` gains the rule "the `/accounts` route is audited in each of these seven states" and keeps its existing route rule. `axe.spec.ts`'s `reachState` handles them; the five WCAG tags stay and no rule is disabled. The stub module is test-only and never imported by `src/`.

**Cost:** the repository is public, so GitHub-hosted runner minutes are free. The new specs run in the existing `e2e` job: no new job, runner, artifact or cache. G5 records the job's run time against its timeout.

## Public surface (deliberate) and breaking changes

| Surface | Consumers | Stability rule |
| --- | --- | --- |
| Web address `/accounts` | users, EP-01#2 onboarding link, EP-03 | Public and stable from this release; the BFF must never reserve it |
| `src/money/` (`parseMajorToMinor`, `minorToMajorText`, `formatMoney`, `toWireAmount`, `fromWireAmount`, `exponentOf`, `CURRENCY_CODES`, `currencyLabel`) | EP-04 transactions, budgets, EP-01#2 | The one place for amount conversion in the SPA; additive changes only; no copy elsewhere |
| `src/api/ledger.ts` (functions, result unions, `Wire*` types) | EP-01#2, EP-04 | Changes with `ledger.json` only, through the lock (D7) |
| `CreateAccountForm` (props: `onCreated`, the deps of `createAccount`) | EP-01#2 (first account at onboarding) | Additive props only |
| `src/money/currency-exponents.json` v1, `src/api/ledger-contract.lock.json` v1 | the two .NET contract tests | A field change bumps `version` and changes both tests in the same PR |

Everything else in `src/accounts/` is internal to the screen.

**Breaking changes: none for any user or caller.** The primary navigation gains "Accounts"; two E2E specs that pin the navigation change with it (internal). No API, contract, cookie or storage entry changes.

## Decisions

- **D1** BFF forwarding of `/api/**` with antiforgery on writes is already complete; no change in any lane. **No ADR.**
- **D2** Route `/accounts`, gated by the existing `ledger.transactions` key, `RouteDef.view`; first consumer of the manifest re-fetch on 403. **No ADR:** implements ADR-0008 amendment 1 point 4 as written.
- **D3** Hand-kept typed client with runtime parsers, no generator; tolerant reader, fail closed on any unusable member; fixed paths; explicit JSON content type; 15 s timeouts. **No ADR:** the repository's existing client pattern; resolves #341's deferred Q2 without a package.
- **D4** Amounts as `bigint` minor units in the SPA, decimal text parsed and formatted by string operations, one `bigint` → `number` conversion at the wire after the range check; exponents from a client table kept in step with `IsoCurrencies`. **No ADR:** applies ADR-0027 points 1 to 3 in the browser and changes no invariant; this note's public-surface row makes `src/money/` the one place for later screens.
- **D5** Fixed messages per call and status; the limit number is the only server value shown. **No ADR.**
- **D6** Component layout, import boundaries, list not table, text inputs for amount and date, focus and alert rules, write controls only for a known owner. **No ADR.**
- **D7** Two drift pairs, each checked in both CI lanes (Vitest and `Decisya.ContractTests`), with a hash lock for `ledger.json`. **No ADR:** test design, no CI change.
- **D8** Design tokens for spacing and type, existing rules migrated value for value, a static rule on colours and spacing. **No ADR:** Marco's design decision of 2026-12-06.
- **D9** E2E in two layers: a real-stack journey with one dev owner per browser project that adapts to the space it finds (`full`, `topped-up`, `at-limit`), requires `full` when `GITHUB_ACTIONS=true`, asserts the exact set of facts each path proved and reports its path (Marco's Q1 (D), 2026-12-06); stubbed states for everything else, the member view included; the member row proven by an Api integration test. **No ADR**, and no workflow or script change.

## Architecture-test rules to add

No new .NET type, so no NetArchTest rule. The boundaries this issue introduces are in the SPA and are enforced by ESLint, Vitest static rules and two .NET contract tests.

| # | Rule | Scope | Test (owner) |
| --- | --- | --- | --- |
| R-W1 | **No floating point on amounts (G1 Story 2a, NFR-89):** an ESLint block for `src/money/**/*.ts`, `src/api/ledger.ts` and `src/accounts/**/*.{ts,tsx}` (non-test; `src/accounts/calendar-date.ts` is the one named exception, because the leap-year rule needs `%` and it touches no amount) bans, through `no-restricted-globals`, `no-restricted-properties` and `no-restricted-syntax`: `parseFloat`, `parseInt`, `Number(…)` calls and `Number.parseFloat`/`Number.parseInt`, every `Math.*` member, `.toFixed`, `.toPrecision`, `.toLocaleString`, `Intl.NumberFormat`, unary `+`, and the binary operators `*`, `/`, `%`, `**`. `Number.isSafeInteger` stays allowed. The single `Number(minor)` in `toWireAmount` carries one `eslint-disable-next-line` with its reason | `eslint.config.js`, run by `npm run lint` in CI | frontend-dev |
| R-W2 | Belt for R-W1 (the lint config could be weakened): a Vitest scan of the same files finds none of `parseFloat`, `parseInt`, `Math.`, `toFixed`, `toPrecision`, `toLocaleString`, `NumberFormat`; finds `Number(` exactly once, in `src/money/minor-units.ts` inside `toWireAmount`; finds exactly one `eslint-disable` comment in those files; finds no `type="number"` or `type: 'number'` in `src/accounts/**`; and confirms `eslint.config.js` still names the R-W1 file globs | `src/money/money-rules.test.ts` | frontend-dev |
| R-W3 | Round trip: for each exponent 0, 2, 3 and 4, at least 1000 seeded cases (a seeded integer generator in the test, no `Math.random`) across the whole wire range, both signs and the two bounds: `parseMajorToMinor(minorToMajorText(m, e), e)` gives `m`; the G1 tables of Stories 2 and 2a; every refusal reason (`12.505`, `0.001`, `12.500` EUR, `5000.5` JPY, `1.0005` KWD, `1,250.00`, `1e3`, `+5`, `.5`, `5.`, Unicode digits, `9007199254740992` JPY) | `src/money/minor-units.test.ts` | frontend-dev |
| R-W4 | `formatMoney` gives exactly `1,250.00 EUR`, `5,000 JPY`, `1,500.000 KWD`, `1.2345 CLF`, `-45.50 EUR`, `0.07 EUR`, `0.00 CHF`; `fromWireAmount` refuses `12.5`, `"125000"`, `null`, `2**53` | same | frontend-dev |
| R-W5 | Currency table drift, spa lane (D7) | `src/money/currency-table.test.ts` | frontend-dev |
| R-W6 | Currency table drift, dotnet lane (D7) | `tests/Decisya.ContractTests/SpaCurrencyTableTests.cs`, `[Trait("Category", "Contract")]` | test-engineer |
| R-W7 | Ledger contract drift, spa lane, and lock hash equality (D7) | `src/api/ledger-contract.test.ts` | frontend-dev |
| R-W8 | Ledger contract lock, dotnet lane (D7) | `tests/Decisya.ContractTests/SpaLedgerClientLockTests.cs`, `[Trait("Category", "Contract")]` | test-engineer |
| R-W9 | Parsers: `parseAccountList` and `parseAccount` refuse each malformed member (wrong type, fraction or string amount, currency mismatch, unknown code, non-UUID id, negative `used`) and ignore unknown members; `parseLimitRefusal` reads only `code` and `limit`; `parseOwnRole` returns `'owner'` only for role exactly `"Owner"` and never exposes `tenant`; every call maps each status of the D5 table, a thrown fetch and a timeout (a fake `ApiFetchLike`, the `capabilities.ts` `FetchLike` pattern); POST and PUT carry `Content-Type: application/json`; a create without opening balance sends neither opening member | `src/api/ledger.test.ts`, `src/api/tenancy.test.ts` | frontend-dev |
| R-W10 | Import boundaries of D6; `fetch(` only under `src/api/**`; only `App.tsx` imports `src/accounts/` | `src/accounts/accounts-boundary.test.ts` | frontend-dev |
| R-W11 | No limit in the screen's source (G1 Story 3): no numeric literal on a line that mentions `limit` (case-insensitive) in non-test `src/accounts/**` and `src/api/ledger.ts`; `messages.ts` builds the limit text only from its argument | `src/accounts/accounts-boundary.test.ts` | frontend-dev |
| R-W12 | Form model: every field-error row of G1 Story 2 and Story 4; 80 and 81 code points including astral characters; the pairing rules; the currency re-check. Date validator: leap years (2024-02-29 yes, 2100-02-29 no, 2000-02-29 yes), `0000`, month 13, day 31 in April; `calendar-date.ts` imports nothing and is imported only by `form-model.ts` (so the R-W1 exception cannot spread) | `src/accounts/form-model.test.ts`, `src/accounts/calendar-date.test.ts` | frontend-dev |
| R-W13 | CSS tokens (D8) | `src/static-rules.test.ts` (extended) | frontend-dev |
| R-W14 | Audited-page completeness for the seven `/accounts` states (D9) | `src/audited-pages.test.ts` (extended) | frontend-dev |
| R-W15 | `/api/tenancy/me` role strings `"Member"` and `"Owner"` (D9) | `tests/Decisya.Api.Tests/Authentication/TenancyPipelineIntegrationTests.cs`, Integration | test-engineer |
| R-W16 | Journey non-vacuity (Q1 (D)): the path choice and the required proof sets live in one pure module, `e2e/accounts-journey.ts` (no Playwright import, so Vitest can load it): `choosePath(used, limit, requiresFull)` gives `full` for 0, `topped-up` for `0 < used < limit`, `at-limit` for `used >= limit`, and a failure for `limit == null` or for any non-`full` path when `requiresFull`; `REQUIRED_FACTS[path]` are the exact sets of D9. A Vitest test pins every branch, pins the three sets, and checks that `accountsJourneyRequiresFullPath` in `e2e/support.ts` reads exactly `process.env.GITHUB_ACTIONS === 'true'` and that `GITHUB_ACTIONS` is read nowhere else under `src/Decisya.Web` | `src/accounts-journey.test.ts` (beside `audited-pages.test.ts`, which already imports from `e2e/`) | frontend-dev |

The existing S-c rule (no `innerHTML`, `dangerouslySetInnerHTML`, `localStorage`, `sessionStorage`), the third-party URL rule and `SpaPackageTests` stay unchanged and now cover the new folders.

## G5 behaviour tests (map to the Done-when)

- **AC-02-1** (create, four fields, member read-only): journey create steps; stubbed exponent and field-error tests; the member stub tests; R-W15; #341's member 403.
- **AC-02-2** (limit use, third refused with the limit named): journey "2 of 2" and the real 409; stubbed `limit: 5`, other-tab and `limit: null`.
- **AC-02-3** (rename): journey rename and cancel; stubbed 400, 404 and 403.
- **AC-02-4** (balance in its own currency): journey EUR and JPY; stubbed KWD, CLF and negative; R-W3, R-W4.
- **NFR-88** (keyboard, screen reader, axe): the seven axe states in both browsers; a keyboard-only journey asserting the D6 order, no trap and visible focus; the manual screen-reader check and visible-focus spot check recorded at G5 with their date (G1, as #338 M-1 and M-2).
- **NFR-89** (nothing sensitive leaves the page, antiforgery, fixed messages): journey Story 7 checks; the `X-XSRF-TOKEN` header on the observed POST and PUT; R-W1 to R-W2; R-W9's message mapping; the existing storage spec.
- **Two-tenant isolation:** the journey's cross-user read; #341's isolation tests remain the server-side control.
- **Journey path (Q1 (D)):** G5 quotes the path line of the binding run for each browser, and it must read `full`. G5 also shows that no path can pass vacuously: R-W16's proof-set assertion, the count of observed 201 answers, and one deliberate red run per path (for example the `at-limit` proof set with `rename-put-200` removed from the steps) recorded with its failure.

## G4 split and interfaces

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | frontend-dev | `src/money/**`, `src/api/ledger.ts`, `src/api/tenancy.ts`, the lock file, `src/accounts/**`, `routes.ts`, `App.tsx` (view mapping, manifest refresher), `styles.css` (D8), `eslint.config.js` (R-W1), `tsconfig.json` (`resolveJsonModule`), the Vitest rules R-W2 to R-W5, R-W7, R-W9 to R-W14 and R-W16, the E2E specs, stubs, the journey module, support and audited-page changes. No npm install or package change. `npm run typecheck`, `lint`, `test` and `build` green |
| 2 | test-engineer (G4 support, then G5) | R-W6, R-W8, R-W15. If `Decisya.ContractTests` cannot reach `Currency` or needs a project reference, ask the main session (csproj files are denied to agents); do not work around it |
| 3 | Marco | The E2E run (both browsers). The binding run is the one whose reported journey path is `full` in both browsers: CI's `e2e` job, or a local run while both spaces are still empty (Q1 (D)). A local run on a used stack is a useful check, not the binding run. The manifest's shared-Docker rule applies |
| — | backend-dev, identity-dev, platform-dev, devops | **Nothing** |

**Fixed interface:** D2's path, label and `RouteView`; D3's exported types and functions; D4's exported functions, constants and the JSON schema; D5's texts (the limit text verbatim from G1); D7's lock file path and schema; D8's token names.

**Stop-and-report points for G4:**
- If `AbortSignal.timeout` or `Intl.DisplayNames` with `type: 'currency'` is missing in either Playwright browser, stop and report; do not add a polyfill package.
- If a stubbed state cannot reach zero axe violations without a design change, stop and report; no axe rule is disabled.
- If the D8 migration of existing rules changes any rendered value, stop and report.
- If `GITHUB_ACTIONS=true` does not reach Playwright in the `e2e` job (the journey's path line in the CI log shows the flag's value), stop and report. Making it reach Playwright would change `.github/scripts/fullstack.py` or `.github/workflows/ci.yml`: devops's lane (`.github/**`), a CI-tooling change under the issue skill's rules, and Marco's decision; never a change inside the web lane.

## Out of scope

- Changing an account's currency (`PUT …/currency`), deleting, closing or archiving an account (EP-12), transactions (EP-04), onboarding's first-account step (EP-01#2), the Pro key (EP-03), household invitations and the Member role assignment (EP-10), a total across accounts or any currency conversion, other interface languages, a visual design pass.
- Any change to the ledger or tenancy API contract, the BFF, the realm, the AppHost or CI.
- A dev-only path that seeds Member rows or resets spaces in a running stack (D9). If Marco later wants a real member in the E2E stack, that is its own issue with a threat model.
- Migrating `bff.ts` or `capabilities.ts` to the timeout or result-union style of D3.

## Decisions by Marco

### Q1. The E2E journey on a stack that already holds accounts – decided: (D), the adaptive journey

**Marco, 2026-12-06: "Q1 (D)".** Option (D) was proposed by the main session after the first version of this note, which recommended (A). D9 applies it.

The problem: the journey needs room in the spaces of `dev-alice` and `dev-bob`. No endpoint deletes an account, so after one run on Marco's persistent local stack both spaces hold two accounts for good. CI starts fresh every run. `fullstack.py` runs only inside GitHub Actions (`require_ci`), so a fresh stack is not available on the host through the harness.

- **D (chosen): the adaptive journey.** On an empty space the journey runs the full path (two real creates, the real 409 refusal, rename). On a used space it tops up to the limit if there is room, then runs the real refusal and the real rename (renamed back afterwards), and reports the path it took. In CI, `GITHUB_ACTIONS=true` (already provided to Playwright by the `e2e` job's harness, no workflow change) requires the full path, so a non-empty CI space fails with the fresh-stack message. Each path asserts the exact set of facts it proved.
  - Risks: a local run on a used stack proves less than a CI run (no create on the `at-limit` path); the path report makes that visible, and the binding run is the one whose path is `full`. The `topped-up` path leaves one journey account in a space that had one, for good. If the harness ever stopped passing `GITHUB_ACTIONS`, a used CI space would take a shorter path instead of failing; CI's stack is fresh, so in practice it takes `full` anyway, and the reported path shows it. Two real PUTs on a used space (rename and restore) touch Marco's own account names; the restore is asserted, and a failure between the two leaves a canary name that the next run's restore does not undo (the original name is then lost to the journey and must be renamed by hand).

Alternatives considered:
- **A: fail closed (the first recommendation).** The journey requires `usage.used == 0` and fails otherwise. Risks: every local full E2E run on the persistent stack fails in the journey after the first, and the harness cannot provide a fresh stack on the host, so only CI could pass it.
- **B: skip locally, fail in CI.** The journey skips with an annotation when the space is not empty and no CI marker is set. Risks: a skipped test can be read as a pass in the list reporter; the persistent stack's spaces still fill up on the first local run.
- **C: stubs only.** Drop the journey; every state is stubbed. Risks: no E2E run proves the real create, the real 409 or the real antiforgery round trip in a browser; G5 maps those to Api tests only, which weakens the "Done when".

### The notes of the first version – accepted as written (Marco, 2026-12-06)

The three notes for Marco of the first version of this note are accepted as written:
1. The list, with its rename controls, comes before the create form (D6); G5 tests that order.
2. One fixed write-403 text covers a member's refusal and an owner's failed antiforgery check (D5).
3. D8 applies to the whole stylesheet, the existing rules migrated value for value with no visual change; R-W13 covers the whole file.

## Notes for G3

- **New client surface, no new server surface.** The screen calls three existing ledger operations and `GET /api/tenancy/me` through the existing `/api` forwarding. Antiforgery, authorization, BOLA and the limit stay server-side (#341).
- **Role read:** `parseOwnRole` reads only `membership.role`; the tenant id in the same body is never read, kept or shown. The role is a display hint; rate the case where it is wrong (a member sees controls by mistake: the server answers 403 and the fixed text of D5 shows).
- **Rendering:** names as text only; the S-c rule and React escaping. Rate the markup-name test.
- **Amounts:** exact parsing and formatting, no float, the wire range checked before sending; the server's strict parse stays final.
- **Device and address:** no account data or role in the address, title, cookies or web storage; no new allowlist entry. The list is never cached on the client; the server sends `no-store`.
- **Error bodies:** only `code` and `limit` are read; no server text is shown; 5xx bodies are already replaced by the BFF.
- **Test data:** no secret and no personal data in the repository; the dev password stays in `E2E_DEV_PASSWORD`; canary names are synthetic. Stubs exist only under `e2e/`.
- **Adaptive journey (Q1 (D)):** the spec reads one environment variable, `GITHUB_ACTIONS`, which only makes it stricter. On a used local stack it renames one of the user's existing accounts and back (asserted) and may add one account; it never deletes or resets anything and reaches no other tenant.

## Notes for Marco (no answer needed to proceed)

1. **Local E2E runs.** On the persistent stack, the journey now passes on a used space and prints its path (`topped-up` or `at-limit`). The binding run for G5 remains the one whose path is `full` in both browsers, which is CI's `e2e` job (or a local run on spaces that are still empty).
2. **One account added to a space that holds one.** On the persistent stack, the `topped-up` path adds one journey account to `dev-alice`'s or `dev-bob`'s space the first time, and it stays (no delete until EP-12).

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #342 -->
