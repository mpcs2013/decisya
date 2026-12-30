<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #477 -->
# Threat delta: the space's transaction list with filters (issue #477, EP-07)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/477.md` (Full tier, every gate, host run; Marco's G0);
  - G1 `docs/requirements/477-ep-07-transaction-list.md` (PASS: A1 to A14, Stories 1 to 6, Marco's Q1 A and Q2 A) and NFR-107, NFR-108 in `docs/requirements/nfr.md`;
  - G2 `docs/architecture/477-ep-07-transaction-list.md` (PASS-WITH-NOTES: Q1 to Q9, D1 to D7, R-477-1 to R-477-10, R-W53 to R-W56, the eight points of "N1 G3 threat delta");
  - parent models `413-ledger-transactions.md` (M413-01 to M413-05, T413-12 the unsealed cursor, S413-03), `417-transactions-page.md`, `460-ep-06-categories.md` (R-460-HOUSEHOLD), `463-ep-06-favourites.md` (S463-02). They still bind. This file adds only what #477 changes. The per-account register, the category routes, the BFF and the session are not re-audited.
  - Code checked for facts only:
    - `Ledger/Endpoints/LedgerEndpoints.cs`: the group sets `Cache-Control: no-store` on every answer; `ReadBodyAsync` checks the JSON content type and charset, enforces the limit through `IHttpMaxRequestBodySizeFeature` or refuses without a `Content-Length` within it, and never logs the parser's exception; `Reject` writes a bounded refusal and a code-only problem; `NotFound` is the one body with no code;
    - `Ledger/Endpoints/LedgerJson.cs`: `JsonNumberHandling.Strict`, unmapped members disallowed, duplicate properties refused, `MaxDepth = 4`, nullable annotations respected;
    - `Ledger/Application/TransactionCursor.cs`: at most 96 characters, strict parse, no amount, payee, note or person id;
    - `Ledger/Domain/Payee.cs`: `Name` is `[Sensitive]`; payees are never updated or deleted;
    - `Infrastructure.Persistence/TenantDbContext.cs`: the named tenant query filter on every `ITenantScoped` entity; `LedgerDbContext.NameKeySql` is the #460 expression;
    - `Ledger/Infrastructure/LedgerDbContextOptions.cs`: `IncludeErrorDetail = false`; no `EnableSensitiveDataLogging` and no HTTP request logging (`UseHttpLogging`, W3C) anywhere in `src/`;
    - `ServiceDefaults/Extensions.cs`: tracing has the Decisya and Ostium sources plus ASP.NET Core and `HttpClient` instrumentation only (no EF Core or Npgsql instrumentation, so no `db.statement` span tag); `OpenTelemetry.Instrumentation.AspNetCore` 1.20.1 redacts `url.query` values by default;
    - `Bff/Security/AntiforgeryCheck.cs`: every verb other than GET, HEAD, OPTIONS and TRACE is checked; `Bff/RateLimiting/BffRateLimitOptions.cs`: the API class allows 300 requests per 60 s per partition;
    - `src/Decisya.Web/src/**`: every existing form input carries `autoComplete="off"`, and three boundary tests (`accounts-`, `categories-`, `transactions-boundary.test.ts`) enforce it per folder; the new `transaction-list/` folder has no such rule in G2 (S477-01).
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md`. `git status --porcelain` shows only the manifest modified. No code exists yet.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level, as in the parent models; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T477-xx (threats), M477-xx (MUSTs), S477-xx (SHOULDs). R-477-1 to R-477-10 and R-W53 to R-W56 are G2's rules.
- Dependency audit: no output was given in my brief, so it is reported missing. #477 adds no package (G2, "Packages: none"; no Postgres extension), so this does not change G3. G6 needs the orchestrator's `dotnet list package --vulnerable --include-transitive` and `npm audit` (from `src/Decisya.Web`) output.
- Key change: none (no trust file, `lock.*` or `usage.project_id` in the diff).
- Reviewer: security-reviewer agent, 2026-12-30, G3. Reads only; no network fetch; the manifest is not edited.
- Correction 2026-12-30 (Marco: "approve dropping upper-case from G2 and G3 as recommended"): M477-03 (a) no longer lists an upper-case id as a 400. The search reuses `TransactionInput.TryReadOptionalId` (`Guid.TryParseExact(text, "D")`), which accepts either case, so an upper-case id is the same uuid and answers through the tenant filter like any other (M477-01 (b)). No rating changes.
- Correction 2026-12-30 (Marco: "approve renaming total to count and pinning the five exceptions as recommended"): the search answer's result-count member `total` is now `count` (an SPA guard bans the word `total` in shipped code; it counts matching transactions, not money). M477-01 (a), (b), (d), M477-02 (c) and T477-12 now name `count`. No rating changes.

## Verdict

**PASS-WITH-NOTES.** No High is left without a mitigation, and nothing blocks G4.

- **The new surface is one read with a body.** `POST /api/ledger/transactions/search` sits in the existing group, so it inherits the entitlement, the membership gate, `no-store` and the problem rules. As a non-safe verb it gets the BFF's antiforgery check with no BFF change. Moving filters into the body is the right answer to NFR-107. It also takes the cursor out of the edge's access log for this route (S413-03 stays for the register).
- **BOLA:** three body ids and a cursor, all read through the tenant filter, with one generic 404 for unknown, deleted, foreign and re-parented ids. I checked G2's D3 (existence proven by a non-empty page, otherwise by `AnyAsync` checks). A foreign id can never produce a matching row, because the tenant filter covers every `DbSet` and the composite keys tie each row to its space. So a foreign id always takes the empty-page path, and that path answers exactly as for an unknown id. The count is read from the same filtered `matching` query, so it cannot leak another space.
- **The one design gap** is in the browser: a submitted `<form>` with a free-text payee field may be kept in the browser's form history. This repository already closes that for every other form with `autoComplete="off"` and a boundary test per folder. G2's R-W53 does not carry that rule to the new folder. It is a few lines and fix-now (S477-01).
- **One more evidence point than G2 names:** the canary must also show that every filter value reaches Postgres as a parameter, never inlined in the command text (M477-02 (b)). EF's command log prints the SQL text even without sensitive-data logging, so an inlined constant would put the payee text in a log line.
- **Two backlog SHOULDs:** the Postgres server's own statement and parameter logging (S477-02, extends S463-02), and a cost bound on the per-request count before any space can grow well beyond NFR-108's 10,000 rows (S477-03).
- **No residual for Marco.** R-460-HOUSEHOLD already covers a member's search load (T477-10). The unsealed cursor stays acceptable under T413-12's ruling: it now travels in a body and still positions only within the caller's own space.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    ui["TransactionListPage / TransactionFilterForm / TransactionTable<br/>draft and applied snapshot in React state only;<br/>no URL, history state, web storage, cookie or title write"]
    cl["api/ledger.ts searchTransactions(filters, pageSize, cursor)<br/>CANONICAL_UUID, CALENDAR_DATE, CURSOR_PATTERN before any request;<br/>POST, fixed path, JSON body; parser fails closed"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    bff["antiforgery on every non-safe verb,<br/>rate limit 300/60 s per partition, one /api route"]
  end
  subgraph TB3["Decisya.Api process"]
    ep["POST /api/ledger/transactions/search<br/>entitlement + membership gate; no Ledger.Owner; no-store;<br/>ReadBodyAsync 4 KiB strict JSON; no query, route or header read"]
    in["TransactionSearchInput: ids, dates, payee (PayeeSearchText,<br/>refused before Normalize), page size, cursor; each a code-only 400"]
    q["TransactionSearchQueries (read only):<br/>one SELECT, page + uncorrelated count, tenant filter on every DbSet;<br/>empty page: AnyAsync existence checks, else one 404"]
  end
  subgraph TB4["Postgres, role decisya_ledger (SELECT only used)"]
    tx[("ledger.transactions<br/>+ ix_transactions_tenant_live_order (partial)")]
    py[("ledger.payees<br/>+ name_key (stored, generated, never written by the app)")]
    cat[("ledger.accounts, categories, subcategories")]
  end
  ui --> cl -- "cookie + X-XSRF-TOKEN; filters and cursor in body only" --> bff -- Bearer --> ep --> in --> q
  q -- "parameters only" --> tx
  q -- "strpos or escaped LIKE on name_key" --> py
  q -- "existence checks" --> cat
```

- **TB1 to TB3:** mechanisms unchanged. New is a read that carries personal data (payee text, ids, dates) in a request body. It must not leave the request: no path, query, log, tag or problem body may carry it.
- **TB3 to TB4:** reads only. New are a generated column and a partial index; there is no grant change and no write path.
- **Outwards:** the answer carries the space's own lines, with no note, actor, version, balance or person id.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T477-01 | Three body ids: account, category, sub-category (G2 point 2) | I, E | A caller in space B filters by space A's id and either gets A's rows or tells "exists elsewhere" from "missing": a different status, body or code, or a 200 empty page against a 404. A re-parented sub-category gives a different answer from a missing one. | High (inherent) | Tenant filter on every `DbSet` in the statement and in the existence checks; no `IgnoreQueryFilters` or raw SQL (`CrossTenantQueryRule`, R-477-1); composite `(tenant_id, …)` keys; existence decided by the page or by filtered `AnyAsync` (D3); one `NotFound` body. Bound by M477-01 (a), (b) | V8.2, V8.4 | Mitigated by design; M477-01 |
| T477-02 | Rows, count and cursor across spaces (G2 points 2, 7) | I | A line or a count of space A reaches a person of space B: a subquery (payees, sub-categories) without the filter, or a count built from a query other than `matching`. A foreign cursor positions in another space's rows. | High (inherent) | `matching` built once and used for page and count; the cursor only positions inside filtered rows (T413-12); two-tenant data of identical shape. Bound by M477-01 (a), (c) | V8.2, V14.2 | Mitigated by design; M477-01 |
| T477-03 | Who may search, and the group's gates (G2 point 1) | E | The route is mapped outside the group, loses the entitlement or membership gate, or gains skip metadata. A `None`, `Invalid` or tenant-less caller reaches the query. `Ledger.Owner` is added by mistake and locks members out (an availability bug). | Medium | In the `/api/ledger` group; `TransactionSearchOutcome.Forbidden` before any query; R-477-3 (the one "read by POST", no owner policy, no skip marker). Bound by M477-01 (d) | V8.2, V8.3 | Mitigated by design; M477-01 |
| T477-04 | Cross-site search (G2 point 1) | S, I | A page on another site makes the browser POST a search. | Low (the answer is not readable cross-origin; `SameSite=Strict`; CORS locked to the BFF origin; the read changes nothing) | BFF antiforgery on every non-safe verb; `X-XSRF-TOKEN` from `deps.fetch`; `LedgerOpenApi` marks it required; R-477-10 adds the route to `LedgerApiAntiforgeryTests`. Bound by M477-04 (b) | V3.5, V4.1 | Mitigated (existing); M477-04 |
| T477-05 | A read that writes (G2 point 1; A13) | T, R | The search purges expired deletions (a lock-free delete racing the writes), appends an audit record, opens a transaction or changes a row. Or a shared helper with a write member is reused. | Medium | R-477-1 (no write, purge, audit, transaction, `IgnoreQueryFilters` or raw SQL member); `ExplicitTransactionRule` stays at 25 types. Bound by M477-04 (a) | V8.3, V15.3 | Mitigated by design; M477-04 |
| T477-06 | Filter values on the server side (G2 point 3; NFR-107) | I | Payee text, ids, dates or the cursor reach a URL, a log argument, a log scope, a span tag, a metric attribute, an exception text or a problem body. Likely paths: a refusal that echoes input; a `LedgerLog` member that takes the search; a JSON parser message; EF's command log printing SQL with an **inlined constant** (it prints the text without sensitive-data logging, only the parameter values are hidden). | Medium (inherent: spending patterns are personal data) | Body only (R-477-2); fixed path; `[Sensitive]` on every filter member, `PayeeSearchText.Key`, `Payee.NameKey`; `Reject` with code only; the parser's exception never logged; R-477-6; no EF or Npgsql tracing; `IncludeErrorDetail = false`; `url.query` redacted by default. Bound by M477-02 (a) to (c) | V16.2, V16.5, V14.2 | Mitigated by design; M477-02 |
| T477-07 | Filter values in the browser (NFR-107, A11) | I | Filters reach `location`, `history.state`, web storage, a cookie or the title. **Or the browser's own form history keeps the typed payee text**, because "Apply filters" is a real `<form>` submit and the payee input lacks `autoComplete="off"` (every other form here has it, enforced per folder; R-W53 does not say so for `transaction-list/`). | Low (own device; no cross-user path) | R-W53; the layer-1 E2E request and storage inspection; **S477-01** (the `autoComplete` rule for the new folder). Bound by M477-02 (e) | V14.3 | Mitigated by design; S477-01 fix-now |
| T477-08 | The payee match as a pattern (G2 point 4; Q1 A) | T | `%`, `_` or `\` in the needle act as wildcards (`ILIKE`, an unescaped `LIKE`). A provider `lower()` or client evaluation breaks the shared fold and loads the space's payees into memory. | Low (own space only; result integrity, not disclosure) | `p.NameKey.Contains(key)` as `strpos` or escaped `LIKE`; G2 stop point; `TextKey.Fold` the only fold (R-477-7); G1 "100%" scenario. Bound by M477-03 (c) | V1.2, V2.2 | Mitigated by design; M477-03 |
| T477-09 | Malformed or hostile input reaching a 500 (G2 point 5) | D, I | A lone surrogate (JSON `\uD800`), a noncharacter or a control character reaches `Normalize` and throws. A cursor with an out-of-range tick or year overflows. An oversized or chunked body, a wrong charset, `null` for `uncategorised`, a string for `pageSize`. Each 500 writes an exception log on a route that carries personal data. | Medium (a new public body; the addendum's "unbounded inputs") | `ReadBodyAsync` (4 KiB through the feature, or refused); `LedgerJson` strict; the validation order of Q2; the rune walk before `Normalize`; `TransactionCursor.TryParse` with the M413-05 (c) overflow mapping. Bound by M477-03 (a), (b), (d) | V2.2, V15.3, V16.5 | Mitigated by design; M477-03 |
| T477-10 | Search cost (G2 point 4; NFR-108) | D | Each request, every "Show more" included, counts every matching live row of the space and scans the space's payees for a substring. No per-space transaction cap exists and no statement timeout is set on the Ledger connection, so a large space makes each request cost grow linearly in a shared database. | Low (at most 300 requests per 60 s per partition; an 80-scalar needle; tenant-leading indexes; one statement; household members only, R-460-HOUSEHOLD; NFR-108 timed at 10,000 rows) | BFF rate limit; 4 KiB body; the partial index; NFR-108's timing report; **S477-03** (backlog) | V2.4, V4.1, V15.2 | Accepted (R-460-HOUSEHOLD); S477-03 |
| T477-11 | The answer's content (G2 point 6; D6) | I | The item carries a note, an actor, a version, a balance after or a person id, which widens NFR-99's surface and EP-21's "who". | Low | `TransactionSearchItemDto` with exactly Q2's members (R-477-4); no Tenancy read (R-477-5); `PersonIdExposureTests` sweep (R-477-10). Bound by M477-02 (d) | V14.2, V8.2 | Mitigated by design; M477-02 |
| T477-12 | The count as an oracle (G2 point 7) | I | The count reveals rows the page would not show: another space's, or deleted ones. | Low | The count is `matching.Count()` in the same statement, through the tenant filter and `deleted_at IS NULL`. Bound by M477-01 (a) | V8.2 | Mitigated by design; M477-01 |
| T477-13 | Migration `AddTransactionSearch` (G2 point 8) | T, E, D | The migration grants the API role more (a write on `payees`, `ALTER`). The generated column is made writable or diverges from `NameKeySql`. The new index does not start with `tenant_id`. The rewrite of `payees` and the index build lock tables during a deploy. | Low (no grant change by design; migrator role only; pre-deploy, synthetic data, locks are short) | R-477-8; idempotent script under `deploy/sql/ledger/`; `HasPendingModelChanges()` false. Bound by M477-04 (d) | V13.2, V15.2 | Mitigated by design; M477-04 |
| T477-14 | The Postgres server's own log | I | Slow-statement logging (`log_min_duration_statement`) prints bound parameters by default (`log_parameter_max_length = -1`), so the payee text, ids and dates would reach the server log. Error logging prints the statement text. `IncludeErrorDetail = false` protects only the application side. | Low (not enabled by the repository today; the server log is not shipped to OTLP in Phase 1; values are parameters, M477-02 (b)) | M477-02 (b) keeps values out of the statement text; **S477-02** (backlog, with S463-02) | V16.2, V14.2 | Accepted for Phase 1; S477-02 |
| T477-15 | Rendering payee and names in the table (Story 1 "Text is shown as text") | T | A payee such as `<script>alert(1)</script> & Co` runs, or a bidi override changes the visible order of cells. | Low (React text nodes; CSP) | R-W56 (text only, inside `<bdi>`, no `dangerouslySetInnerHTML`); the existing CSP | V1.2, V3.2 | Mitigated (existing pattern) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M477-01 (T477-01 to T477-03, T477-12; fix-now): the search sees only the ambient space, every given id of another space answers exactly like a missing one, and the gates hold.**
G4 backend-dev (`TransactionSearchQueries`, `LedgerEndpoints.SearchTransactionsAsync`); G5 (`Decisya.Api.Tests` real host, `LedgerIsolationTests` or a new `LedgerSearchIsolationTests`, `EntitlementMarkerTests`, `LedgerActorReaderRuleTests`).
- (a) **Two tenants, every filter** (G1 Story 5 outline), on the real host:
  - Spaces A and B have data of identical shape: the same account, category and sub-category names, the same payee name and the same dates.
  - Each filter alone, then all combined, plus "Uncategorised" and the payee filter: every item and the `count` belong to the caller's space only.
  - `count` equals the sum of items over all pages when nothing changes.
- (b) **One 404:**
  - For each of `accountId`, `categoryId` and `subcategoryId`, send an unknown id, a deleted id, space B's id and (for the sub-category) a sub-category moved under another category.
  - Each answer is a 404 that is byte-identical apart from `traceId`, with no `code`.
  - Do it once without a cursor and once with a valid own cursor, so both empty-page paths are covered.
  - One own valid id combined with one foreign id is also a 404.
  - An own valid id that matches no row is a 200 with `items: []` and `count: 0`, never a 404.
- (c) **Foreign cursor:** a person of space B sends a cursor taken from space A's list. The answer holds only space B's rows and space B's count.
- (d) **Gates:**
  - R-477-3 and R-477-5 as written.
  - A non-member, a `None` tenant, an `Invalid` tenant and a plan without `ledger.transactions` are each refused with 403 before any ledger query (the unreachable-database host).
  - The owner and a member of one space get the same items and the same `count`.

**M477-02 (T477-06, T477-07, T477-11; fix-now): no filter value leaves the request body, on the server or in the browser, and the answer carries only Q2's members.**
G4 backend-dev (`TransactionSearchInput`, `LedgerTelemetry`, `LedgerLog`, the Contracts); frontend-dev (`api/ledger.ts`, `transaction-list/**`); G5 (`LedgerTelemetryTests`, `PersonalDataLogRuleTests`, `PersonIdExposureTests`, the NFR-107 canary class, `LedgerSearchRuleTests`, the layer-1 E2E).
- (a) **The canary run** (G1 Story 4, NFR-107):
  - Canary values: a canary payee text, space A's account, category and sub-category ids, a `from` and a `to` date, and a real cursor.
  - Run a success, each 400 code of Q2, a 404 and a 403.
  - Across the run, none of the following holds any canary value:
    - any captured log record, with every category at every level, including `Microsoft.EntityFrameworkCore.*` and the hosting log;
    - a log scope, an exception text, a span, a span event, a span tag or a metric attribute;
    - a problem body or a response header.
  - Search each value in every form it can take: the payee raw and folded, each id in its `D` and `N` forms, each date in ISO form.
- (b) **Parameters only:** capture the `DbCommand.CommandText` of the page statement and of each existence check. None of the canary values appears in it. Every filter value is a bound parameter: no `EF.Constant`, no expression constant, no string-built predicate. An inlined value is a stop point, never something to "fix" with `EnableSensitiveDataLogging` or a log filter.
- (c) **Query, route and header ignored:** R-477-2 as written. A request with `{}` as body and every filter in query parameters gets the same items and `count` as `{}` alone.
- (d) **Answer content:** R-477-4 and R-477-6 as written. `PersonIdExposureTests` sweeps the route (R-477-10), and no item holds a note, actor, version or balance.
- (e) **Browser:**
  - R-W53 as written.
  - The layer-1 E2E inspects every search request: method `POST`, the exact path with no query string, the body holding only the set members, `X-XSRF-TOKEN` present.
  - After apply and after "Show more", no filter value is in `page.url()`, `history.state`, `localStorage`, `sessionStorage`, `document.cookie` or `document.title`.
  - A reload shows the unfiltered list.
  - S477-01 is part of this evidence.

**M477-03 (T477-08, T477-09; fix-now): every input is bounded and refused before a query, nothing reaches a 500, and the payee text is matched literally.**
G4 backend-dev (`TransactionSearchInput`, `PayeeSearchText`, `TextKey`, `TransactionSearchQueries`); G5 (Api host cases, `CategoryNameKeyParityTests`, `LedgerSearchRuleTests`, captured SQL).
- (a) **Body refusals:** each case in G2's G5 list answers 400 with its code, echoes no input, writes nothing and never answers 500:
  - not JSON; a wrong content type or charset;
  - over 4 KiB, with a `Content-Length` and again chunked without one;
  - an unknown or duplicate member; `"50"` as a string; `25`; `null` for `uncategorised`; nesting deeper than `MaxDepth`;
  - a bad id; a bad date; From after To; `subcategoryId` without `categoryId`; `uncategorised` with a category member.
- (b) **Unicode in the payee text:** each case below answers 400 `ledger.payee_filter_invalid` or `ledger.body_invalid`, never a 500 and never an exception log:
  - a lone high and a lone low surrogate, sent as JSON `\u` escapes;
  - U+FFFE and U+FDD0;
  - a C0 control character;
  - 81 scalars after trimming.

  80 astral scalars (160 UTF-16 units) are accepted.
- (c) **Literal match:**
  - The captured SQL of the payee predicate is `strpos(<name_key>, @p) > 0`, or a `LIKE` whose parameter the provider escapes, with its escape character. It is never `ILIKE`, an unescaped `LIKE`, a provider `lower()` or client evaluation (G2 stop point).
  - Behaviour on the real host: G1 Story 3 rows, plus `100%`, `_`, `%`, `\`, `İ`, and precomposed against decomposed text.
  - R-477-7 parity is green.
- (d) **Cursor and page size:**
  - `""`, 97 characters, a non-base64url character, and a tick or year out of range (the M413-05 (c) cases): each 400 `ledger.cursor_invalid`.
  - 0, 25, 101 and a negative page size: each 400 `ledger.page_size_invalid`.

**M477-04 (T477-04, T477-05, T477-13; fix-now): the search writes nothing, keeps antiforgery and `no-store`, and the migration grants nothing new.**
G4 backend-dev (`TransactionSearchQueries`, `LedgerDbContext`); main session (the migration and its script); G5 (`LedgerSearchRuleTests`, `ExplicitTransactionRule`, `LedgerApiAntiforgeryTests`, `LedgerModelTests`, `MigrationRunnerIntegrationTests`, `LedgerRoleIntegrationTests`).
- (a) **Read only:**
  - R-477-1 as written, with its three red fixtures; `ExplicitTransactionRule.AllowedTypes` stays at 25.
  - Behaviour on the real host: run a search on a space that holds an expired pending deletion. Afterwards the row is still there, the audit count is unchanged and no row's version changed.
- (b) **Antiforgery:**
  - `LedgerApiAntiforgeryTests` refuses `POST /api/ledger/transactions/search` without `X-XSRF-TOKEN` with 403, and nothing is forwarded (R-477-10).
  - The generated OpenAPI marks the header required.
- (c) **No caching:** the 200 and each problem answer of the route (400, 403, 404) carry `Cache-Control: no-store`.
- (d) **Schema and grants:**
  - R-477-8 as written.
  - `role_table_grants` for the Ledger role match exactly before and after the migration, and again after a re-run.
  - An `UPDATE` of `payees.name_key` fails with the generated-column error.
  - The idempotent script under `deploy/sql/ledger/` comes from the same migration.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S477-01 | **No form history for the filters (T477-07).** Give every `<input>` in `src/transaction-list/` `autoComplete="off"` (the payee text above all; the date inputs too, for one rule), as the accounts, categories and transactions forms do. Add the same per-folder test as `transactions-boundary.test.ts` ("gives every input autoComplete off") to `transaction-list/transaction-list-boundary.test.ts` (R-W53). | **fix-now** (Low; a few lines in files this PR adds) |
| S477-02 | **Postgres server log (T477-14).** Extend S463-02's #243 line. Before the first deploy, the deploy's Postgres settings keep `log_parameter_max_length = 0` and `log_parameter_max_length_on_error = 0` whenever `log_min_duration_statement` or statement logging is enabled. Then the search's bound values (payee text, ids, dates) never reach the server log. | **backlog**: one #243 line at G7, folded into S463-02's item (an input to the deploy logging work) |
| S477-03 | **A cost bound for the search (T477-10).** No per-space transaction cap exists, and the Ledger connection has no statement timeout. Each request counts all matching rows. Before the first deploy, or before EP-11 (export) or EP-05 (suggestions) reuse this endpoint, choose one: a per-command timeout on `TransactionSearchQueries` that maps to a generic 503 with no detail, or a cap on the count (for example "more than N"). Re-run NFR-108 at that size. | **backlog**: one #243 line at G7; EP-05 and EP-11 bring a new G3 if they reuse the route |

## Residual for Marco

None needs acceptance in this issue:
- R-460-HOUSEHOLD already covers T477-10 (a member, or a stolen member session, issuing costly reads within the BFF rate limit). It needs no new acceptance.
- T413-12's ruling on the unsealed cursor still holds and is narrower here: the cursor now travels in a body, and it still positions only within the caller's own space.

## G2's eight points, rated

| # | Point | Rating | Needs |
| --- | --- | --- | --- |
| 1 | A read by POST: antiforgery, no state change, no audit, no purge, `no-store` | Low (T477-04); the "read that writes" risk Medium (T477-05); the gates Medium (T477-03) | **MUST** M477-04 (a) to (c); M477-01 (d) |
| 2 | BOLA on three body ids; one 404; filter on every subquery; composite keys | High inherent (T477-01, T477-02) | **MUST** M477-01 (a) to (c) |
| 3 | Filter confidentiality (NFR-107) | Medium inherent (T477-06); browser Low (T477-07) | **MUST** M477-02; S477-01 fix-now |
| 4 | Search cost and abuse; literal match | Literal match Low (T477-08); cost Low (T477-10) | **MUST** M477-03 (c); S477-03 backlog |
| 5 | Unicode input refused before `Normalize` | Medium (T477-09) | **MUST** M477-03 (a), (b), (d) |
| 6 | Data minimisation in the answer | Low (T477-11) | **MUST** M477-02 (d) |
| 7 | The count as an oracle | Low (T477-12) | **MUST** M477-01 (a) |
| 8 | Migration: `payees` rewrite and new index, no grant change | Low (T477-13) | **MUST** M477-04 (d) |
| added | Browser form history | Low (T477-07) | S477-01 fix-now |
| added | Inlined constants in EF's command text | Medium, part of T477-06 | **MUST** M477-02 (b) |
| added | Postgres server statement and parameter logging | Low (T477-14) | S477-02 backlog |

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs any of these:
  - `IgnoreQueryFilters`, raw SQL, `EF.Constant` or an inlined filter value;
  - a write, purge, audit or transaction member in the search path;
  - a read of `Request.Query`, route values or headers in the search;
  - `ICurrentCaller` or `ITenantMemberSet` in the search;
  - `Ledger.Owner` or `LedgerOperationMetadata` on the route;
  - a package, a Postgres extension, or a BFF, AppHost or configuration change.

  G2's stop points stand: a split count, client evaluation, `ILIKE` or a provider `lower()`, a failed generated column or index, and the 320 px table roles.
- If G4 takes G2's allowed fallback of a separate `CountAsync`, the count must still be built from the same `matching` query. M477-01 (a) still binds, and the fallback is recorded in the manifest's G4 evidence.
- G6 checks:
  - G2's G6 items;
  - the captured SQL of the payee predicate and the absence of canary values in the command text (M477-02 (b), M477-03 (c));
  - the one 404 path in `SearchTransactionsAsync`, and that no outcome maps to a body with a code for an id;
  - `ReadBodyAsync` reused with the 4 KiB default;
  - no `EnableSensitiveDataLogging`, no new log member taking the search;
  - `autoComplete="off"` and R-W53 in `transaction-list/`;
  - R-477-1 to R-477-10, R-W53 to R-W56 and the M477 tests above, mapped by name;
  - `Directory.Packages.props`, the lock files, `package.json` and `package-lock.json` unchanged;
  - the dependency audit output from the orchestrator, clean.
- Documents checked for G3: the manifest, the G1 and G2 notes and the NFR rows hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own.
