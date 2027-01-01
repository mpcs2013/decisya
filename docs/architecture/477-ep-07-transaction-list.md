# Architecture note – the space's transaction list with filters (issue #477, EP-07)

## Context

#477 turns the `/transactions` placeholder into one read-only list of the space's transactions across its accounts,
newest first, page by page, with filters by account, payee (part of the name), category or sub-category or
"Uncategorised", and a date range, plus the number of results. Filter values travel only in a request body. Everything
stays in the Ledger module and the SPA. There is no new module, project, package, Wolverine message, background job,
table, grant, audit action, BFF route, realm, AppHost or CI job.

- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/477.md` (G0: full tier, host run, lanes backend-dev, test-engineer, frontend-dev);
  - `docs/requirements/477-ep-07-transaction-list.md` (G1 PASS, A1 to A14, Stories 1 to 6, Marco's Q1 A and Q2 A)
    and NFR-107, NFR-108 (plus NFR-85, NFR-89, NFR-99, NFR-100, NFR-104) in `docs/requirements/nfr.md`;
  - `docs/architecture/413-ledger-transactions.md` ("The register", the cursor, R-L3 and R-413-*),
    `417-transactions-page.md` (#342 D6, the `<ul>` register, M-3), `394-set-balance.md` (kinds, the payee
    conditional), `460-ep-06-categories.md` (effective category, `name_key`), `463-ep-06-favourites.md` (shape, lanes);
  - `docs/adr/README.md`, ADR-0001, ADR-0003, ADR-0005, ADR-0008, ADR-0013 (amendment 1), ADR-0027, ADR-0028.
- **Code read:**
  - Ledger: `LedgerEndpoints` (`ListAccountTransactionsAsync`, `ReadBodyAsync`, `Reject`, `NotFound`, `TryReadId`),
    `TransactionInput`, `AccountInput.TryReadDate`, `LedgerJson`, `TransactionQueries`, `TransactionCursor`,
    `TransactionMapper`, `LedgerTelemetry`, `LedgerOperationMetadata`, `LedgerDbContext` (indexes, `NameKeySql`),
    `Payee`, `PayeeName`, `CategoryName`, `Category.NameKey`, `AccountBooks`, the Contracts `TransactionPageDto`,
    `TransactionListItemDto`, `TransactionPageSizes`, `CreateTransactionRequest`, `LedgerErrorCodes` (37 codes).
  - Api: `OpenApi/LedgerOpenApi.cs`. BFF: `Proxy/ProxyConfiguration.cs` (one `/api/{**catch-all}` route, POST
    allowed), `Proxy/ApiAntiforgeryMiddleware.cs`, `Security/AntiforgeryCheck.cs` (every non-safe verb).
  - Tests: `ExplicitTransactionRule` (25 types, isolation-level ban R-L3), `EntitlementMarkerTests` (31 endpoints,
    the read/write classifier), the existence of `CategoryNameKeyParityTests`.
  - SPA: `App.tsx` (`SPACE_LIST_POINTER`), `routes.ts`, `api/ledger.ts` (`listTransactions`, `jsonRequest`,
    `failureOf`, parsers), `api/bff.ts` (`X-XSRF-TOKEN` on every non-GET), `transactions/TransactionCategory.tsx`,
    `register-model.ts` (`signedAmountText`), the `src/transactions/` and `e2e/` file lists.
  - `.claude/boundaries.json` (lanes).
- **Not run:** `gh issue view 477` (no shell). The scope comes from the brief, the manifest and G1.

**Result in one line:** one new operation `POST /api/ledger/transactions/search` (a read that writes nothing, filters,
page size and cursor in a strict JSON body, antiforgery by the BFF), three new Contracts records and two error codes,
one query class that reads the page and the count in one SQL statement through the tenant filter, a stored
`payees.name_key` column for the partial payee match, one partial order index, one Ledger migration, and the
Transactions page in the SPA. Verdict: **PASS-WITH-NOTES**. One PR, no split, no ADR, no decision point for Marco.

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web<br/>transaction-list/ (new): TransactionListPage, TransactionFilterForm, TransactionTable,<br/>filter-model, list-model, messages<br/>transactions/: category-model.lineChoice + TransactionCategory (structural input)<br/>api/ledger.ts: + searchTransactions, parser; routes.ts, App.tsx"] -->|"POST /api/ledger/transactions/search<br/>(cookie, X-XSRF-TOKEN; JSON body: filters, pageSize, cursor; no query string)"| bff
  spa -->|"GET /api/ledger/accounts, GET /api/ledger/categories (unchanged)"| bff
  bff["Decisya.Bff (no change)<br/>antiforgery on every non-safe verb; one /api route"] -->|Bearer| api
  subgraph api["Decisya.Api"]
    oa["OpenApi/LedgerOpenApi (+1 operation, 3 schemas, 2 codes)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints: LedgerEndpoints.SearchTransactionsAsync (new route), TransactionSearchInput (new)"]
    q["Application: TransactionSearchQueries (new, read only), TransactionSearch (new),<br/>TransactionMapper.ToSearchItem, LedgerTelemetry + transaction_search"]
    dom["Domain: TextKey (new, shared fold), PayeeSearchText (new), Payee.NameKey, CategoryName (uses TextKey)"]
  end
  lc["Ledger.Contracts: SearchTransactionsRequest, TransactionSearchPageDto, TransactionSearchItemDto,<br/>LedgerErrorCodes + 2; openapi/ledger.json"]
  pg[("postgres ledger: payees.name_key (generated, stored),<br/>ix_transactions_tenant_live_order (partial)")]
  ep --> q --> dom
  ep -. DTOs .-> lc
  q -- "one SELECT, tenant filter" --> pg
```

The container view is unchanged. `docs/architecture/` gains no container.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (`SearchTransactionsRequest.cs`, `TransactionSearchPageDto.cs`, `TransactionSearchItemDto.cs` new; `LedgerErrorCodes.cs`; `openapi/ledger.json`) | new / changed | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/TextKey.cs`, `Domain/PayeeSearchText.cs` new; `Domain/CategoryName.cs`, `Domain/Payee.cs`; `Application/TransactionSearch.cs`, `Application/TransactionSearchQueries.cs` new; `Application/TransactionMapper.cs`, `Application/LedgerTelemetry.cs`; `Endpoints/TransactionSearchInput.cs` new; `Endpoints/LedgerEndpoints.cs`; `Infrastructure/LedgerDbContext.cs`; `LedgerModule.cs`) | new / changed | backend-dev |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | changed | backend-dev |
| Ledger migration `<ts>_AddTransactionSearch` (+ Designer, snapshot) and `deploy/sql/ledger/<ts>_AddTransactionSearch.sql` | new, generated | **main session** (`dotnet ef migrations add AddTransactionSearch` and the idempotent script, the #463 commands with this name, CLI and VS 2026 PMC). backend-dev writes the model; `deploy/**` is outside backend-dev's lane and lane agents run no `dotnet` command |
| `src/Decisya.Web/**` (`src/api/ledger.ts`, `src/routes.ts`, `src/App.tsx`, `src/transaction-list/**` new, `src/transactions/category-model.ts` and `TransactionCategory.tsx` (input type only), the stylesheet, `e2e/**`, Vitest rules) | changed / new | frontend-dev |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | re-lock | **main session** |
| `tests/**` (Ledger module tests under `tests/Modules/`, `Decisya.ArchitectureTests`, `Decisya.Api.Tests`, `Decisya.Bff.Tests`, `Decisya.ContractTests`) | changed / new | test-engineer (G4 fix-up, then G5). `tests/Modules/**` is outside backend-dev's lane (the #243 mismatch), so every test change goes to test-engineer |
| csproj files, `Directory.Packages.props`, `src/Decisya.Bff/**`, `src/Decisya.Infrastructure.Migrator/**` (no grant change), AppHost, `deploy/compose/**`, `.github/**`, `appsettings*.json`, `src/Modules/Audit/**` | **unchanged** | nobody |

**Packages: none.** No Postgres extension (no `pg_trgm`, see Q5).

## Q1 – Route, verb and how it fits ADR-0005 and the BFF

**`POST /api/ledger/transactions/search`**, operation `Ledger_SearchTransactions`, in the existing `/api/ledger` group
(entitlement `ledger.transactions`, membership gate, `Cache-Control: no-store`, the #341 problem rules).

- **Why POST:** NFR-107 bars filter values from any path or query string, and a GET with a body is not reliably
  forwarded or cacheable. POST is the one verb that carries a body through the BFF's single YARP route (methods
  already include POST) with no BFF change.
- **Antiforgery (NFR-85, A13):** `ApiAntiforgeryMiddleware` checks every non-safe verb before a token is attached, so
  the search is refused at the BFF without `X-XSRF-TOKEN`, by construction. `LedgerOpenApi` already adds the required
  `X-XSRF-TOKEN` parameter to every non-GET operation. The SPA's `deps.fetch` sends it on every non-GET (`api/bff.ts`).
- **Writes nothing:** the query class has no write member, opens no transaction, never commits, never purges and never
  appends an audit record (ADR-0013 audits writes, not reads). R-477-1 holds this structurally.
- **Not a write for the endpoint rules:** it carries **no** `LedgerOperationMetadata` (that names a write for the
  `Ledger.Owner` handler) and **no** `Ledger.Owner` policy (owners and members read, G1 "An owner and a member see the
  same list"). `EntitlementMarkerTests` gains a third class beside reads and writes: "read by POST", exactly this one
  route.
- **No `IAcceptsMetadata`:** the body is read by `LedgerEndpoints.ReadBodyAsync` as every write does, so a wrong content
  type reaches the endpoint after authentication and answers 400 (the #341 rule), and `LedgerOpenApi` states the
  request body (the `RequestBodies` map).
- **Route shape:** a literal segment, so `GET /transactions/search` still meets `{transactionId}` and answers the
  generic 404 (`TryReadId` fails). No route parameter.
- **ADR-0005:** nothing crosses a module. Account and category names are not joined on the server; the SPA has them
  from `GET /accounts` and `GET /categories`. No Tenancy read: the answer carries no actor, so neither
  `ITenantMemberSet` nor `ICurrentCaller.PersonId` is used (ADR-0028 holds by absence).
- **ADR-0003 / ADR-0008:** the SPA still holds no token; the page is gated by the manifest key as every ledger page.
- The ledger endpoint count goes from 31 to **32**.

## Q2 – Body schema and server-side validation

### Contracts (`Decisya.Modules.Ledger.Contracts`; every C# caller is in this solution)

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>POST /api/ledger/transactions/search</c> (issue #477). Every member is optional; <c>{}</c> is the first page of the
/// whole list. Filters combine with AND. No member names a tenant, person or sort order; an unknown member is refused.
/// Filter values are personal data: never logged, traced or echoed (NFR-107).
/// </summary>
/// <param name="AccountId">One account of the space, canonical uuid text. Absent or null: every account.</param>
/// <param name="Payee">Part of a payee's name, matched ignoring case and Unicode form. Blank after trimming: no payee filter.</param>
/// <param name="CategoryId">A category, canonical uuid text: its own transactions and those of its sub-categories.</param>
/// <param name="SubcategoryId">A sub-category of <paramref name="CategoryId"/>; needs it.</param>
/// <param name="Uncategorised">True: ordinary transactions with no category. Excludes <paramref name="CategoryId"/> and <paramref name="SubcategoryId"/>.</param>
/// <param name="From">First date, ISO <c>yyyy-MM-dd</c>, inclusive.</param>
/// <param name="To">Last date, ISO <c>yyyy-MM-dd</c>, inclusive; not before <paramref name="From"/>.</param>
/// <param name="PageSize">One of <see cref="TransactionPageSizes"/>.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>; absent or null for the first page.</param>
public sealed record SearchTransactionsRequest(
    [property: Sensitive] string? AccountId = null,
    [property: Sensitive] string? Payee = null,
    [property: Sensitive] string? CategoryId = null,
    [property: Sensitive] string? SubcategoryId = null,
    bool Uncategorised = false,
    [property: Sensitive] string? From = null,
    [property: Sensitive] string? To = null,
    int PageSize = TransactionPageSizes.Default,
    [property: Sensitive] string? Cursor = null);

/// <summary>
/// One page of the space's transactions, newest first (issue #477). <see cref="Count"/> counts every live transaction of the
/// space that matches the filters, on all pages, read in the same statement as the items. <see cref="PageSize"/> echoes
/// the size used; <see cref="NextCursor"/> is opaque, null on the last page.
/// </summary>
public sealed record TransactionSearchPageDto(
    IReadOnlyList<TransactionSearchItemDto> Items,
    int Count,
    int PageSize,
    string? NextCursor);

/// <summary>
/// One line of the space's list (issue #477, A3): no note, actor, version or balance. <see cref="Payee"/> is null exactly
/// for a balance adjustment. <see cref="CategoryId"/> is the effective category (over the sub-category's current parent).
/// </summary>
public sealed record TransactionSearchItemDto(
    Guid Id,
    Guid AccountId,
    string Date,
    string Direction,
    string Kind,
    MoneyDto Amount,
    [property: Sensitive] string? Payee,
    Guid? CategoryId,
    Guid? SubcategoryId);
```

`LedgerErrorCodes` gains, appended in this order (37 → **39**):

```csharp
/// <summary>The search's "To" date lies before its "From" date (400).</summary>
public const string DateRangeInvalid = "ledger.date_range_invalid";

/// <summary>The payee filter is longer than 80 characters after trimming, or holds a control character, a lone surrogate or a noncharacter (400).</summary>
public const string PayeeFilterInvalid = "ledger.payee_filter_invalid";
```

- **Compatibility:** additive only. No existing type, member or code changes. Wire names (Web defaults): `accountId`,
  `payee`, `categoryId`, `subcategoryId`, `uncategorised`, `from`, `to`, `pageSize`, `cursor`; `items`, `count`,
  `pageSize`, `nextCursor`; `id`, `accountId`, `date`, `direction`, `kind`, `amount`, `payee`, `categoryId`,
  `subcategoryId`. Every response member is required.
- **Correction 2026-12-30** (Marco: "approve renaming total to count and pinning the five exceptions as recommended"):
  the page's result-count member is `Count` / wire `count`, not `Total` / `total`, because the SPA guard
  `accounts/no-cross-currency.test.ts` (G1 Story 1 of the accounts epic) bans that word in shipped code; it counts
  matching transactions, not money. The five lint exceptions are recorded under D7 in Q9.
- **Why a new item type, not `TransactionListItemDto`:** a balance after a line is per account and means nothing across
  accounts, and the list shows no note or actor (A3). Sending less keeps NFR-99's surface and EP-21's "who" out.

### Validation order (`Endpoints/TransactionSearchInput.Read(SearchTransactionsRequest body, out TransactionSearch search) → string?`, before any query)

1. **Body:** `ReadBodyAsync<SearchTransactionsRequest>(http, ct)` with the **4 KiB** limit (`MaxBodyBytes`): JSON
   content type with an absent or `utf-8` charset, the limit, the strict `LedgerJson` parse (unknown or duplicate
   member, a string for `pageSize`, a `null` for `uncategorised`, depth). Any failure: 400 `ledger.body_invalid`.
2. **Ids:** `accountId`, `categoryId`, `subcategoryId` each absent/null or canonical non-empty `"D"` uuid
   (`TransactionInput.TryReadOptionalId`'s rule, made `internal` for reuse); `subcategoryId` needs `categoryId`;
   `uncategorised: true` needs both category members null. Else 400 `ledger.body_invalid`. (A malformed body id is a
   400, as in the transaction writes; a well-formed unknown or foreign id is the 404 of Q3.)
3. **Dates:** `from` and `to` each absent/null or `AccountInput.TryReadDate` (strict `yyyy-MM-dd`, years 1 to 9999; any
   calendar date, A9). Else 400 `ledger.body_invalid`. Both present and `from > to`: 400 `ledger.date_range_invalid`.
4. **Payee:** `PayeeSearchText.TryCreate(body.Payee, out var payee)`; false: 400 `ledger.payee_filter_invalid`.
5. **Page size:** exactly 10, 50 or 100, else 400 `ledger.page_size_invalid`.
6. **Cursor:** absent/null is the first page; any string, the empty one included, must pass `TransactionCursor.TryParse`,
   else 400 `ledger.cursor_invalid`.

Every 400 goes through `LedgerEndpoints.Reject(http, logger, LedgerTelemetry.OperationTransactionSearch, code)`: a
problem body with status, title, traceId and the code only, a bounded log line and a count (`refused`, `invalid`).
Nothing echoes input. The endpoint never reads `http.Request.Query`, route values or headers other than through the
body reader (R-477-2), so filter values sent as query parameters change nothing (G1 Story 4).

### Domain types

```csharp
namespace Decisya.Modules.Ledger.Domain;

/// <summary>The one fold for name keys (issues #460, #477): NFC, the invariant lowercase mapping, and U+0130 to U+0069 for
/// parity with pg_c_utf8. The same function as the database's name_key columns. Input must already be validated
/// (no lone surrogate, no noncharacter), or Normalize throws.</summary>
internal static class TextKey
{
    internal static string Fold(string validated) =>
        validated.Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('\u0130', 'i');
}

/// <summary>The payee filter (issue #477, Q1 A): trimmed, 1 to 80 scalar values, its <see cref="Key"/> matched as a
/// literal substring of payees.name_key.</summary>
internal readonly record struct PayeeSearchText
{
    internal const int MaxLength = PayeeName.MaxLength; // 80

    [Sensitive]
    internal string Key { get; }

    /// <summary>True with null: no payee filter (absent, or blank after trimming). False: payee_filter_invalid
    /// (over 80 scalars or 160 UTF-16 units after trimming, a lone surrogate, a control character or a noncharacter).</summary>
    internal static bool TryCreate(string? raw, out PayeeSearchText? text);
}
```

- `CategoryName.TryCreate` computes its key with `TextKey.Fold(trimmed)`: the same expression it holds today, moved, so
  categories and payees cannot drift apart. Behaviour unchanged; its tests stay green.
- The scan reuses `CategoryName`'s rune walk (`Rune.TryGetRuneAt`, the `IsNoncharacter` test). A noncharacter is
  refused **before** `Normalize`, so no input reaches a 500 (S460-01 pattern).

## Q3 – Another space's id answers exactly like a missing id

- Every `DbSet` reference in the statement (transactions, payees, subcategories) and in the existence checks goes
  through `LedgerDbContext`'s tenant filter. No `IgnoreQueryFilters`, no raw SQL (`CrossTenantQueryRule`).
- **Existence rule:** an account, category or sub-category id that is unknown, deleted or another space's, and a
  sub-category whose **current** parent is not `categoryId` (moved elsewhere), answer the one generic 404
  (`LedgerEndpoints.NotFound(http)`: status, title, traceId; no code). Same status and body for all four (G1 Story 5).
- **How it is decided without a second snapshot (D3):**
  - A **non-empty** page proves every given id exists in the statement's snapshot: a matching row references the
    account and the category or sub-category through the composite foreign keys, and the sub-category predicate
    includes its parent check. No extra query.
  - An **empty** page runs the existence checks for the ids given, each one `AnyAsync` through the filter:
    `Accounts.AnyAsync(a => a.Id == account)`, `Categories.AnyAsync(c => c.Id == category)`,
    `Subcategories.AnyAsync(s => s.Id == sub && s.CategoryId == category)`. Any false: 404. All true: 200 with no
    items.
- A payee text never gives a 404: no match is an empty 200.
- No tenant resolved: `TransactionSearchOutcome.Forbidden` before any query (defence in depth behind the group's
  membership gate, G1 "No tenant, no rows").

## Q4 – Order, paging and stability

- **Order (A1):** `occurred_on DESC, created_at DESC, id DESC` over the space's live rows, across accounts: the #413
  stable order without the account prefix. The triple ends in the primary key, so it is total.
- **Keyset, not offset:** the existing `TransactionCursor` (date, creation instant, id; base64url, at most 96
  characters, strict parse) is reused unchanged. A next page holds the rows strictly older than the cursor:
  `occurred_on <= @d AND (occurred_on < @d OR (occurred_on = @d AND (created_at < @c OR (created_at = @c AND id < @i))))`.
  The leading `occurred_on <= @d` conjunct is redundant on purpose: it gives the index a range bound. The query reads
  `pageSize + 1` rows; `nextCursor` is set when the extra row exists.
- **Stability while entries change:**
  - an add, delete, undo or category change elsewhere never makes a row that kept its position repeat or vanish
    between pages (keyset, not offset);
  - an edit of a line's date moves it to its new position by definition: it may appear again on a later page or not
    at all until the next apply (the #413 rule). The SPA drops an id it already shows when it appends (Q9), so the
    table never holds a duplicate key;
  - a row added newer than the first page is shown on the next apply.
- **The cursor is not bound to the filters or the space:** replayed with other filters it only positions; replayed by
  another space it positions within that space's rows, through the tenant filter, so it reveals nothing (G1 "A foreign
  cursor shows nothing foreign"). It now travels in a body, not a query string, which settles #413's G3 cursor-logging
  question for this route (the per-account register keeps its query string, out of scope).

## Q5 – The result count, the payee search and their cost

### The statement (`Application/TransactionSearchQueries.SearchAsync`)

`internal sealed class TransactionSearchQueries(LedgerDbContext db, ICurrentTenant tenant,
ILogger<TransactionSearchQueries> logger)`, `Task<TransactionSearchResult> SearchAsync(TransactionSearch search,
CancellationToken)`; `internal sealed record TransactionSearchResult(TransactionSearchOutcome Outcome,
TransactionSearchPageDto? Page)`; `internal enum TransactionSearchOutcome { Succeeded = 1, NotFound = 2, Forbidden = 3 }`.

`Application/TransactionSearch.cs`:

```csharp
internal enum CategoryFilterKind { Any = 0, Uncategorised = 1, Category = 2, Subcategory = 3 }

internal sealed record TransactionSearch(
    Guid? AccountId,
    PayeeSearchText? Payee,
    CategoryFilterKind CategoryKind,
    Guid? CategoryId,        // set for Category and Subcategory
    Guid? SubcategoryId,     // set for Subcategory
    LocalDate? From,
    LocalDate? To,
    int PageSize,
    TransactionCursor? After);
```

One `IQueryable<LedgerTransaction> matching` is built once, `AsNoTracking`, and used for both the count and the page:

| Filter | Predicate on `t` |
| --- | --- |
| always | `t.DeletedAt == null` (pending and expired deletions are neither listed nor counted, A4) |
| account | `t.AccountId == account` |
| from / to | `t.OccurredOn >= from`, `t.OccurredOn <= to` |
| payee | `t.PayeeId != null && db.Payees.Where(p => p.NameKey.Contains(key)).Select(p => p.Id).Contains(t.PayeeId.Value)` |
| category C | `t.CategoryId == C \|\| db.Subcategories.Where(s => s.CategoryId == C).Select(s => (Guid?)s.Id).Contains(t.SubcategoryId)` (equals #460's `COALESCE(t.category_id, s.category_id) = C`, in an index-friendly form; A7) |
| sub-category S of C | `t.SubcategoryId == S && db.Subcategories.Any(s => s.Id == S && s.CategoryId == C)` |
| Uncategorised | `t.Kind == TransactionKind.Ordinary && t.CategoryId == null && t.SubcategoryId == null` (A6) |

The page: `matching` plus the keyset predicate, ordered as Q4, `Take(pageSize + 1)`, projected to
`TransactionSearchRow(Guid Id, Guid AccountId, LocalDate OccurredOn, long AmountMinor, Currency Currency, string? Payee,
TransactionKind Kind, Guid? CategoryId, Guid? SubcategoryId, Instant CreatedAt, int Count)` with
`Payee = db.Payees.Where(p => p.Id == t.PayeeId).Select(p => (string?)p.Name).FirstOrDefault()`, the effective
`CategoryId` as `TransactionQueries` does, and **`Count = matching.Count()`**. That count is uncorrelated, so Postgres
runs it once (an InitPlan) in the **same statement and snapshot** as the page (D2). `CreatedAt` feeds the next cursor
only and is not on the wire.

- **Empty page:** with no cursor the count is 0 by the same snapshot; with a cursor, `matching.CountAsync()` gives it.
  The existence checks of Q3 run in both cases.
- **No explicit transaction, no isolation level:** R-L3 bans isolation-level overloads in the Ledger and the #413
  register reads in one statement. This class is not added to `ExplicitTransactionRule.AllowedTypes`.
- `TransactionMapper.ToSearchItem(TransactionSearchRow row)`: `LocalDatePattern.Iso` date,
  `TransactionDirectionText.ToWire(row.AmountMinor)`, `TransactionKindText.ToWire(row.Kind)`,
  `MoneyOf(Math.Abs(row.AmountMinor), row.Currency)` (each line its own account's currency; nothing converted or summed,
  G1 Story 1), payee, category ids.

### Balance adjustments, deletions and "Uncategorised" (A4 to A6)

- A **balance adjustment** is a live row: listed and counted with no filter or with account and date filters, its
  `payee` null (the SPA writes "Balance adjustment"), no category. A payee filter leaves it out (`payee_id` is null by
  `ck_transactions_kind_fields`), and so does every category filter: it has no category
  (`ck_transactions_adjustment_category`), and "Uncategorised" requires `kind = ordinary`.
- **Pending and expired deletions** are excluded by `deleted_at IS NULL` in `matching`, so in both the page and the
  count. The read never purges: expired rows stay until a write's purge (#413 Q-3 C).

### The partial payee match (Q1 A) and NFR-108

- **Normalisation:** a new stored generated column **`payees.name_key text not null`**, computed by the database with
  the existing `NameKeySql` (`lower(normalize(name, NFC) COLLATE "pg_c_utf8")`), mapped as
  `[Sensitive] public string NameKey { get; private set; } = string.Empty;` on `Payee` with
  `HasComputedColumnSql(NameKeySql, stored: true)` (the `Category.NameKey` pattern; never written by the application).
  The needle is `PayeeSearchText.Key`, built by the same `TextKey.Fold`. Stored names and their exact, case-sensitive
  identity (`ux_payees_tenant_name`, #413 Q1 B) do not change.
- **Literal substring:** `p.NameKey.Contains(key)` (ordinal `string.Contains(string)`). Acceptable SQL: `strpos(name_key,
  @key) > 0`, or `LIKE` with the provider escaping `%`, `_` and `\` in the parameter. Not acceptable: `ILIKE`, an
  unescaped pattern, `lower()` applied by the provider, or client evaluation (stop-and-report). G1's "100%" scenario
  proves it.
- **No trigram index:** `pg_trgm` is a new database extension (a dependency decision) and is not needed at this size.
  The payee predicate scans the space's payees only (the tenant prefix of `ux_payees_tenant_name`), at most one row per
  distinct name, with a precomputed key: linear and bounded by the 80-character needle.
- **New index (D5):** `ix_transactions_tenant_live_order (tenant_id, occurred_on, created_at, id) WHERE deleted_at IS
  NULL`. It serves the unfiltered and date-filtered pages as a backward index scan that stops after `pageSize + 1` rows
  and the unfiltered count as an index-only scan. The account filter keeps `ix_transactions_tenant_account_order`, the
  category filters `ix_transactions_tenant_category`/`_subcategory`, the payee filter `ix_transactions_tenant_payee`.
- **Cost estimate at 10,000 transactions in one space:** a count over at most 10,000 index entries and a 51-row page with
  51 payee look-ups: single-digit to low tens of milliseconds per request, well inside NFR-108's 300 ms p95. Write cost:
  one more partial index entry per transaction insert, date edit, delete and undo; G5 re-reports NFR-100
  (informational).
- **Migration: yes.** Ledger `<ts>_AddTransactionSearch`: add the generated column (rewrites `payees`; trivial before the
  first deploy) and create the index. No data change, no grant change (no new table; `SELECT` is schema-wide), no
  Audit migration. Idempotent script under `deploy/sql/ledger/`. `HasPendingModelChanges()` false after.

## Q6 – Telemetry and logs (NFR-107, NFR-89, NFR-99)

- `LedgerTelemetry.OperationTransactionSearch = "transaction_search"`. No new result or reason: `ok`/`none`,
  `refused`/`invalid` (each 400), `refused`/`not_found`, `refused`/`forbidden`, `error`/`none`.
- **Span** `Ledger.SearchTransactions` via `LedgerTelemetry.StartSpan` (tenant id and result tags only). No tag for
  which filters are used, the result count, the page size or the cursor.
- **Metric** `decisya.ledger.requests` with operation, result and reason only.
- **Logs:** no line on success (as the register). A refusal is the bounded `LedgerLog.Refused` / `LedgerWriteReport.Refused`
  line (operation, result, reason). No `LedgerLog` or `LedgerTelemetry` member takes a filter value, a
  `TransactionSearch`, a `PayeeSearchText`, a date, an id or a count (R-477-6).
- **Defence in depth:** every filter member of the request carries `[Sensitive]`, as do `PayeeSearchText.Key` and
  `Payee.NameKey`, so the masking processor renders them `***` if an object is ever logged whole. EF Core runs without
  sensitive-data logging (parameters never appear in its command log); the canary proves it (G5).
- Problem bodies hold codes only. The URL is a fixed path; nothing in it varies.

## Q7 – One PR or slices

**One PR.** The issue adds one operation, one read-only query, two small domain types, three records and one migration on
the server, and one page on the SPA: about the size of #463 (one table, four routes, two screens), which shipped as one
PR (#476). There is no lock, audit or concurrency work to stage, which is what made #460 split. A split (the API first,
the page second) would leave an unused public operation for a PR cycle, run G3 and G6 twice, re-lock the SPA contract
twice and need a new issue that Marco creates; nothing in this design needs it. If G4 stops on one of the points below,
the stop goes to Marco as usual; it is not a reason to pre-split. **No decision point.**

## Q8 – Public surface and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| `POST /api/ledger/transactions/search` | additive | the SPA (this PR); EP-05 (payee suggestions), EP-11 (export) later |
| `SearchTransactionsRequest`, `TransactionSearchPageDto`, `TransactionSearchItemDto` | additive | the SPA parsers (this PR) |
| `LedgerErrorCodes` 38, 39 | additive; the problem `code` enum grows | the SPA (this PR) |
| `payees.name_key`, `ix_transactions_tenant_live_order` | additive schema | EP-05 (payee rename and merge: `name_key` follows `name` by itself), EP-12 (space wipe: nothing new to delete) |
| `CategoryName` key computation | moved into `TextKey`, same function | none |
| `/transactions` page | placeholder replaced (G1 behaviour change 1) | the login-flow and placeholder E2E tests (deliberate change) |

No breaking change.

### `LedgerModule` and `LedgerOpenApi`

- `LedgerModule` registers `TransactionSearchQueries` (scoped). Exported module types stay three (R-L9); no
  configuration read (R-L6). `MapLedgerEndpoints`' doc says 32 operations. No new table constant.
- `LedgerOpenApi`: `RequestBodies["Ledger_SearchTransactions"] = typeof(SearchTransactionsRequest)`; the request in
  `RequestSchemas` (`additionalProperties: false`); `accountId`, `categoryId`, `subcategoryId` in `UuidRequestMembers`;
  `from`, `to` and `TransactionSearchItemDto.date` in `DateMembers`; the item's `kind` and `direction` in
  `StringEnumMembers`; `count` and `pageSize` of the page as `int32` in `IntegerMembers`; the request's `pageSize` as an
  integer with `enum [10, 50, 100]` and `default 50`, and its `cursor` as a nullable string with `maxLength 96` and
  pattern `^[A-Za-z0-9_-]+$` (the register's query parameter rules, moved into the schema); the item in the
  kind conditional with `payee` only (null for `balanceAdjustment`, a string otherwise; there is no `note`); the two
  codes in `ErrorCodes`. Responses `200`, `400`, `403`, `404`. The generated document must deep-equal `ledger.json`
  (R-L20).

## Q9 – SPA (`src/Decisya.Web`, frontend-dev)

**Client (`src/api/ledger.ts`):**
- `TRANSACTION_SEARCH_PATH = '/api/ledger/transactions/search'` (a constant; nothing is appended to it).
- `export interface TransactionFilters { readonly accountId: string | null; readonly payee: string | null; readonly
  category: { kind: 'any' } | { kind: 'uncategorised' } | { kind: 'category'; categoryId: string } | { kind:
  'subcategory'; categoryId: string; subcategoryId: string }; readonly from: string | null; readonly to: string | null }`.
- `export async function searchTransactions(filters: TransactionFilters, pageSize: TransactionPageSize, cursor: string |
  null, deps: LedgerDeps = defaultDeps): Promise<SearchTransactionsResult>`: ids pass `CANONICAL_UUID`, dates
  `CALENDAR_DATE`, the cursor `CURSOR_PATTERN`, else `FAILED` with no request; `jsonRequest('POST', body)` where the body
  holds only the members that are set (`{}` for no filter); `deps.fetch` adds `X-XSRF-TOKEN`.
- Results: `{ kind: 'ok'; page }` | `{ kind: 'not-found' }` (404: a chosen filter is gone) | `{ kind: 'date-range-invalid' }` |
  `{ kind: 'payee-invalid' }` | `LedgerFailure`; any other 400 is `FAILED`.
- `parseTransactionSearchPage(body, pageSize)` fails closed: the exact key lists (`WIRE_TRANSACTION_SEARCH_PAGE_KEYS`,
  `WIRE_TRANSACTION_SEARCH_ITEM_KEYS`), `pageSize` echo, `count` a safe non-negative integer, the cursor pattern, and per
  item the #394 kind rule (string payee for ordinary, null for an adjustment), canonical ids, the sub-category rule,
  `amount.minor >= 1`. No account-currency check: lines span accounts.

**Page (`src/transaction-list/`, new folder):**
- `routes.ts`: `/transactions` gets `view: 'transaction-list'`; `App.tsx` renders `<TransactionListPage heading
  onForbidden />` and drops `SPACE_LIST_POINTER`.
- On mount, three reads at once: `listAccounts`, `listCategories`, `searchTransactions(empty, 50, null)`.
  - The accounts read is required: the table names each line's account and the account filter lists them. If it fails,
    the page shows the failed-read state of G1 Story 1 (Note N2).
  - The categories read may fail: G1's "Category names cannot be read" state.
  - A line whose account is not in the list (an account created after the read) shows "Account not available" with no
    link.
- **State:** a draft (the controls) and an applied snapshot. "Apply filters" (a `<form>` submit, so Enter applies) and
  a page-size change validate the draft (`filter-model.ts`: From not after To; payee at most 80 scalars after trimming),
  replace the snapshot and read the first page. "Show more" reads with the **applied** snapshot and the last
  `nextCursor`. "Clear filters" resets both and reads the first page. A new read supersedes any one in flight (a
  request id, the #417 pattern).
- **Nothing outside memory:** no `useSearchParams`, `navigate(..., { state })`, `history.pushState/replaceState`,
  web storage, cookie or `document.title` write in the folder. The address stays `/transactions`.
- **Appending:** `list-model.ts` appends a page and skips an id already shown (Q4). The count shown is the last
  successful answer's `count` ("1 transaction" / "N transactions"). A failed "Show more" keeps lines and count.
- **404 on apply or Show more:** "A chosen filter is no longer available.", the accounts and categories are read again,
  a choice no longer offered is reset, and the shown result stays.
- **Table (G1 Story 6):** `TransactionTable.tsx` renders a `<table>` with an accessible name and `<th scope="col">`
  "Date", "Account", "Payee", "Category", "Amount". The account cell is a link to `transactionsPathOf(accountId)` (`routes.ts`; the id comes from the parsed account list); the
  payee cell is text in `<bdi>`, or "Balance adjustment"; the category cell is `<TransactionCategory>` (the only place a
  line shows its category, #461 D6), whose input becomes the structural `Pick<Transaction, 'kind' | 'categoryId' |
  'subcategoryId'>` (`lineChoice` too). The amount cell's text is the direction word plus `signedAmountText(direction,
  amount)` ("Spending -45.50 EUR"); colour is never the only sign.
- **320 CSS px (D7):** #342 D6 chose a `<ul>` for the register because a table does not reflow. G1 requires a table here,
  so below the narrow breakpoint the rows stack and every cell shows a visible label in an `aria-hidden` span, while the
  table, row, header and cell roles are restored explicitly (`role="table"`, `"row"`, `"columnheader"`, `"cell"`), so
  screen readers keep each value's column header. No horizontal scroll; targets at least 24 × 24 CSS px.
  - **Lint exceptions (D7; Marco 2026-12-30: "approve the per-line lint exceptions as recommended"):** each of the five
    `<td role="cell">` in `TransactionTable.tsx` carries one `eslint-disable-next-line
    jsx-a11y/no-interactive-element-to-noninteractive-role -- G2 D7: …` with its reason; no file-wide or block disable,
    no config change. `money-rules.test.ts` pins them: the lint-disable holders are exactly `src/money/minor-units.ts`
    (one, `no-restricted-syntax`) and `src/transaction-list/TransactionTable.tsx` (exactly five, each this rule, each
    citing D7).
- **Filter controls:** account ("All accounts" first, then the list order), payee (text), category ("All categories",
  then the form order of #463: "Uncategorised", favourites, the rest, with no star), sub-category ("All sub-categories",
  then the chosen category's sub-categories in the form order; only "All sub-categories" for "All categories" or
  "Uncategorised"; reset when the category changes), From and To (`type="date"`), "Lines per page" (10, 50, 100).
- **Announcements and focus (G1 Story 6):** one polite live region says the count or "No transactions match these
  filters." once per apply, and focus does not move. After "Show more", focus goes to the first new row (`tabIndex={-1}`
  on its first cell) and the number added is announced once. A refused field is marked `aria-invalid`, its message is
  linked by `aria-describedby`, and focus moves to it.
- No add, edit, delete or set-balance control on this page (Q2 A).

## Decisions

- **D1 `POST /api/ledger/transactions/search`, a read with a strict JSON body; no `LedgerOperationMetadata`, no owner
  policy; antiforgery by the BFF.** Settles NFR-107 for paths and query strings with no BFF change. No ADR: no ADR
  fixes the verb of a read, and CLAUDE.md's antiforgery rule is met.
- **D2 The page and the count in one SQL statement (uncorrelated count) through the tenant filter, no explicit
  transaction.** Keeps #413's one-statement snapshot rule and R-L3. No ADR.
- **D3 404 for an unknown, deleted, foreign or re-parented filter id, decided by the page itself when it has rows and by
  existence checks when it is empty.** One generic body (NFR-80 pattern). No ADR.
- **D4 Keyset paging with the existing cursor, in the body.** No ADR.
- **D5 A stored `payees.name_key` from the shared `TextKey` fold, a literal substring match, and one partial order
  index; no extension.** Extends #460's key to payees. No ADR.
- **D6 A new item type without note, actor, version or balance.** No ADR.
- **D7 A real table that stacks at 320 px with explicit roles.** Narrows #342 D6 for this page only, because G1 Story 6
  requires a table. No ADR.

**No ADR is needed:** no earlier ADR or platform invariant changes. Invariant 1 holds (every read through the tenant
filter, `tenant_id`-leading indexes, no `[AllowCrossTenant]`, no new entity). Invariant 2 holds (no AI). Invariant 4
holds (Money on the wire per ADR-0027, NodaTime dates). ADR-0005 holds (no new cross-module reference or message).
ADR-0013 holds (a read is not audited). ADR-0028 holds (no person id read or returned).

## Decision points for Marco

None. G1 settled the behaviour, and Q7 recommends one PR without a split.

## Architecture-test rules to add

Owner: test-engineer (G4 fix-up for the lists, then G5). Every new custom rule gets a red fixture and a green one, and is
proven red first.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-477-1 | **Read only.** `TransactionSearchQueries` references no `SaveChanges(Async)`, `ExecuteUpdate(Async)`, `ExecuteDelete(Async)`, `DbSet`/`DbContext` `Add*`/`Remove*`/`Update*`/`Attach`, `BeginTransaction(Async)`, `IAuditWriter`, `ExpiredTransactionPurge`, `IgnoreQueryFilters`, `FromSql*`, `SqlQuery*`, `ExecuteSql*`, `ICurrentCaller` or `ITenantMemberSet`. `ExplicitTransactionRule.AllowedTypes` stays at 25 types. Red fixtures: the class calling `SaveChangesAsync`, `AppendAsync` and `IgnoreQueryFilters`. | Ledger | `LedgerSearchRuleTests` (new), `ExplicitTransactionRule` |
| R-477-2 | **Body only.** `LedgerEndpoints.SearchTransactionsAsync` and `TransactionSearchInput` reference no `HttpRequest.get_Query`, `get_QueryString`, `get_RouteValues`, `IQueryCollection` or `get_Headers`; the delegate binds no query, route or header parameter. Red fixture: a delegate reading `Request.Query`. | Ledger | `LedgerSearchRuleTests` |
| R-477-3 | **Endpoint metadata** (R-463-6 extended). 32 ledger endpoints; `POST /api/ledger/transactions/search` is the one "read by POST": no `Ledger.Owner`, no `LedgerOperationMetadata`, no `IAcceptsMetadata`, no route parameter, no membership skip or no-entitlement marker. The classifier gains this exact route; reads stay 6, writes unchanged. | Api | `EntitlementMarkerTests` |
| R-477-4 | **Public surface** (R-463-5 extended). Ledger.Contracts exports exactly the current types plus the three records, with exactly the members and types of Q2 in order; `TransactionSearchItemDto` has no `Note`, `CreatedBy`, `LastEditedBy`, `Version` or `BalanceAfter`; no request member names a tenant, person or order; the filter members carry `[Sensitive]`. `LedgerErrorCodes` holds 39. `LedgerModule` exports stay three. | Ledger | `LedgerModuleBoundaryTests`, `LedgerActorViewTests` |
| R-477-5 | **Person id readers** (R-463-3 unchanged). `ICurrentCaller.get_PersonId` stays referenced by exactly the 7 current Ledger types; `TransactionSearchQueries` is not one. | Ledger | `LedgerActorReaderRuleTests` |
| R-477-6 | **Telemetry and personal data** (R-463-10 extended). `transaction_search` is in the bounded operation set; no `LedgerLog` or `LedgerTelemetry` member takes a `TransactionSearch`, `PayeeSearchText`, `LocalDate`, `Guid` from the search, or the count; `PersonalDataLogRule` covers `PayeeSearchText`, `Payee.NameKey` and the request type. | Ledger | `LedgerTelemetryTests`, `PersonalDataLogRuleTests` |
| R-477-7 | **One fold.** `TextKey.Fold` is the only Ledger member that calls `string.Normalize` or `ToLowerInvariant`; `CategoryName` and `PayeeSearchText` call it. Parity on real Postgres: for the #460 corpus plus payee cases (U+00E9 vs e + U+0301, U+0130, "ALBERT HEIJN 1521"), `TextKey.Fold(x)` equals the stored `payees.name_key` and `categories.name_key`. | Ledger | `CategoryNameKeyParityTests` (extended), `LedgerSearchRuleTests` |
| R-477-8 | **Model** (R-463-4 extended). `payees.name_key` is a stored generated column with exactly `NameKeySql`, not null, value-generated on add or update; `ix_transactions_tenant_live_order` has its four columns in order and the filter `deleted_at IS NULL`; every index still starts with `tenant_id`; the last Ledger migration is `AddTransactionSearch`; `HasPendingModelChanges()` is false; grants unchanged. | Ledger, migrator | `LedgerModelTests`, `MigrationRunnerIntegrationTests` |
| R-477-9 | **Contract** (R-463-9). The generated document deep-equals `ledger.json`; the SPA lock equals its hash. | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-477-10 | **Route lists and sweeps.** The new route is in both lists of `HealthEndpointTests`, in the person-id canary sweep (R-P20), and in the BFF antiforgery list (POST without `X-XSRF-TOKEN` is 403 at the BFF). | Api, Bff | `HealthEndpointTests`, `PersonIdExposureTests`, `LedgerApiAntiforgeryTests` |

**SPA rules** (Vitest; frontend-dev writes them, G5 maps them):

| # | Rule | File |
| --- | --- | --- |
| R-W53 | **Body only, nothing kept.** `searchTransactions(` is called only from `TransactionListPage.tsx`; it uses `POST` and the constant path, no template or `?` is built on it; the folder has no `useSearchParams`, `navigate(` with `state`, `history.`, `localStorage`, `sessionStorage`, `document.cookie` or `document.title`; the body is built from the applied snapshot only. R-W23's lint block covers the folder. | `transaction-list/transaction-list-boundary.test.ts` |
| R-W54 | **Client and parser.** The id, date and cursor checks before any request; `{}` for no filter; 200/404/400-by-code mapping; the rest to `failureOf`; the parser fails on a missing or extra key, a bad `count`, a wrong `pageSize`, a bad kind/payee pair. The key lists equal the schemas' properties and required; the path exists with exactly `post` and its statuses. | `api/ledger.test.ts`, `api/ledger-contract.test.ts` |
| R-W55 | **Models.** `filter-model`: From after To, payee length in scalars after trimming, the draft/applied split, the request shape for every category kind. `list-model`: append with id skip, count text, the announcement text once. `lineChoice` over the new item shape. | `transaction-list/filter-model.test.ts`, `list-model.test.ts`, `transactions/category-model.test.ts` |
| R-W56 | **Table text.** Names and payees only as text nodes inside `<bdi>`; no `dangerouslySetInnerHTML`; every amount cell's text holds the direction word and the ISO code; the five `th scope="col"`. | `transaction-list/transaction-list-boundary.test.ts` |
| R-W47 (ext.) | A new `TRANSACTION_LIST_STATES` list of **8**: `transaction-list-empty`, `-lines`, `-filtered`, `-no-match`, `-date-range-error`, `-failed`, `-categories-unavailable`, `-denied`; each audited once, Firefox and Chromium, at the default width and at 320 CSS px for `-lines`. | `e2e/audited-pages.ts`, `audited-pages.test.ts` |

## Existing tests and lists that change

- **G4 fix-up (test-engineer):** `EntitlementMarkerTests` (count 32 and the third class), `HealthEndpointTests`,
  `PersonIdExposureTests` and `LedgerApiAntiforgeryTests` lists, `LedgerModelTests` (last migration, the new column and
  index), `LedgerModuleBoundaryTests` (types, 39 codes), `CategoryNameKeyParityTests`, the harness registration of
  `TransactionSearchQueries`, any positional `new Payee(…)` materialisation in tests.
- **SPA (frontend-dev):** the login-flow and `placeholders.spec.ts` expectations for `/transactions` (G1 behaviour
  change 1), `routes.ts` tests, `ledger-contract.test.ts` rows, `audited-pages` counts, `TransactionCategory` call
  sites, `money-rules.test.ts` (R-W2's lint-disable pin: the five D7 exceptions, Q9). The per-account register, its
  E2E and its axe states stay green unchanged.

## E2E

- **Layer 1 (stubbed, Firefox and Chromium):** every G1 scenario of Stories 1 to 6 with stubs for 200 (lines, empty,
  one, 75 of 120), 400 by code, 403, 404, 429, 500 and no answer. Request inspection on every search: method `POST`,
  exact path with no query string, JSON body with only the set members, `X-XSRF-TOKEN` present; no filter value in
  `page.url()`, `history.state`, `localStorage`, `sessionStorage`, `document.cookie` or the title; reload clears.
- **Layer 2 (real stack, the R-W33 journey):** after the legs that create transactions, open `/transactions`: the
  lines of two accounts in order, a payee filter by part of a name with the count, an "Uncategorised" filter, and the
  account link. CI cost: a few seconds on the existing `e2e` job; no new job, runner, artifact or cache.
- A Firefox axe crash on a new control is stopped and brought to Marco; the exception is not widened (G0).

## G4 order by lane

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | Contracts (three records, two codes, `ledger.json`); Domain (`TextKey`, `PayeeSearchText`, `CategoryName` on `TextKey`, `Payee.NameKey`); Application (`TransactionSearch`, `TransactionSearchQueries`, `TransactionMapper.ToSearchItem`, `LedgerTelemetry`); `TransactionSearchInput`; `LedgerEndpoints` (route and delegate); `LedgerDbContext` (column, index); `LedgerModule`; `LedgerOpenApi` |
| 2 | main session | `dotnet ef migrations add AddTransactionSearch` (Ledger) and its idempotent script under `deploy/sql/ledger/`; `dotnet build -warnaserror`; the contract test |
| 3 | frontend-dev | `ledger.ts`, `routes.ts`, `App.tsx`, `src/transaction-list/**`, `lineChoice`/`TransactionCategory` input type, styles, stubs, Vitest rules, E2E specs, axe states, journey facts |
| 4 | main session | re-lock `ledger-contract.lock.json` to step 1's `ledger.json` |
| 5 | test-engineer (G4 fix-up), then G5 | the lists above, then R-477-1 to R-477-10 and the behaviour, isolation, canary and timing tests |

Lane limits: backend-dev cannot write `deploy/sql/**`, `tests/Modules/**` or run `dotnet ef`; frontend-dev cannot
write `package.json` (no new npm package is needed); nobody changes the BFF, the migrator or a csproj.

**Stop-and-report points for G4:**
- EF splits the page and the count into separate statements, evaluates any predicate on the client, cannot inline the
  `matching` query in the projection, or emits the count as a per-row correlated subquery. The fallback of a separate
  `CountAsync` (two statements at READ COMMITTED) is allowed only if recorded in the manifest's G4 evidence with the
  reason; never an explicit transaction, an isolation level, raw SQL or `IgnoreQueryFilters`.
- `NameKey.Contains` translates to `ILIKE`, to an unescaped `LIKE`, or with a provider `lower()`.
- The migration cannot express the stored generated column with `NameKeySql` or the partial index as named.
- Any need for a new package, a Postgres extension, a Contracts type beyond the three, a third error code, a BFF change,
  a Wolverine message or `[AllowCrossTenant]`.
- SPA: the stacked 320 px table loses its header association in the Firefox or Chromium accessibility tree, or axe
  flags the restored roles; bring it to Marco (G1 Story 6 against #342 D6), do not switch to a list.

## Notes for later gates

- **N1 G3 threat delta** (to rate):
  1. **A read by POST:** antiforgery by the BFF; no state change, no audit, no purge (R-477-1); `no-store`.
  2. **BOLA on three body ids:** one generic 404 for unknown, deleted, foreign and re-parented ids; the tenant filter on
     every subquery; composite foreign keys.
  3. **Filter confidentiality (NFR-107):** body only; fixed path; `[Sensitive]` members; no filter tag, log argument or
     problem echo; EF without sensitive-data logging. The cursor leaves the query string for this route.
  4. **Search cost and abuse:** a literal substring over the space's payees, an 80-character needle, a 4 KiB body, the
     BFF rate limit; no regex, no wildcard injection, no extension. A count per request (also per "Show more").
  5. **Unicode input:** lone surrogates and noncharacters refused before `Normalize` (no 500).
  6. **Data minimisation:** no note, actor, version or balance in the answer.
  7. **The count as an oracle:** it counts the caller's space only.
  8. **Migration:** a rewrite of `payees` and a new index; no grant change.
- **N2 Interpretation for G1/G5 (product owner may reverse in one line):** a failed **accounts** read gives the page's
  failed-read state (G1 Story 1 outline), because the table cannot name a line's account; a line whose account is
  missing from a successful read says "Account not available".
- **G5:**
  - Every filter alone and combined, two tenants each (G1 Story 5 outline); identical 404 status and body for a missing,
    foreign and re-parented account, category and sub-category id; a foreign cursor.
  - Paging: 120 rows with shared dates over two accounts at each page size, no repeat and no gap; a delete, an undo, an
    add and a category change between pages do not repeat or drop a row that kept its position; the count equals the
    lines across all pages when nothing changes.
  - Body refusals: not JSON, wrong content type or charset, over 4 KiB, unknown or duplicate member, `"50"` as a string,
    25, a bad id, a bad date, From after To, `subcategoryId` without `categoryId`, `uncategorised` with a
    category, an 81-scalar payee, a lone surrogate, a noncharacter, `""` as cursor: each 400 with its code and no echo,
    none a 500. Filters given only as query parameters change nothing.
  - Correction 2026-12-30 (Marco: "approve dropping upper-case from G2 and G3 as recommended"): an upper-case id is not
    refused; it is the same uuid under `TryReadOptionalId`'s rule and answers like any other id.
  - Payee: G1 Story 3 rows, `100%`, `_`, `\`, `İ`, precomposed versus decomposed.
  - A balance adjustment listed and counted, left out by payee and every category filter; pending and expired deletions
    neither listed nor counted; after a search the expired rows are still there and no audit row was written.
  - NFR-107 canaries (a canary payee text, ids, dates) over every log line (EF command logs included), span, metric and
    problem body, for successful and refused reads. NFR-108 timing: 10,000 transactions in one space (and 10,000 in a
    second space), about 2,000 distinct payees, 200 sequential requests unfiltered and with every filter combined,
    p95 reported. NFR-100 re-reported for the extra index.
- **G6:** no write member in the query class; the endpoint reads no query string; no filter value in any log or tag; the
  parser fails closed; nothing of the filters outside React state.
- **G7 / Marco (owner actions, no decision):** the PR body names G1 behaviour changes 1 to 3 and the new migration.

## Out of scope

Everything G1 lists: totals, charts, reports, export (EP-11), payee suggestions, rename and merge (EP-05), several
values per filter, saved filters or filters in the address, searching notes or amounts, other sort orders, "who entered
it" (EP-21), add, edit and delete on this page (Q2 A). Also: moving the per-account register's cursor out of its query
string, a trigram index, a server-side join of account or category names.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #477 -->
