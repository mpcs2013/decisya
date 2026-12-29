# Architecture note – starter set, offered once (issue #462, EP-06 S3)

## Context

#462 is slice S3 of #460's split (#460 G2 DP-1). The owner of a space that has never held a category gets a one-time offer: add 4 categories with 3 sub-categories each, in English, Deutsch, Français or Português, or decline. This note narrows and, where it says so, replaces the "Starter set (S3, A13, A14)" part of `docs/architecture/460-ep-06-categories.md`. Everything stays in the Ledger module. There is no new module, project, package, table, Wolverine message, background job, BFF, AppHost or CI change. There is no Ledger migration. There is one Audit migration.

- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/462.md` (G0, and G1 Q1 with Marco's answers);
  - `docs/requirements/462-ep-06-starter-set.md` (G1 PASS: four languages, the set, Stories 1 to 4);
  - `docs/requirements/460-ep-06-categories.md` (D6, D12, A13, A14);
  - `docs/architecture/460-ep-06-categories.md` (offer state, lock classes, S3 design, audit table);
  - `docs/architecture/461-ep-06-categories-screens.md` (D2 re-read rules, D6 focus and regions, D8 E2E and axe);
  - `docs/adr/README.md`.
- **Code read:**
  - Ledger domain: `CategoryBook`, `StarterOffer`, `StarterOfferConverter`, `Category`, `Subcategory`, `CategoryName`, `CategoryLimitCheck`.
  - Ledger application: `CategoryBooks`, `CategoryBookLock`, `CreateCategoryHandler`, `CategoryQueries`, `CategoryMapper`, `CategoryCommands`, `LedgerWriteReport`, `LedgerTelemetry`.
  - Ledger infrastructure and endpoints: `LedgerDbContext`, the `AddCategories` migration, `CategoryEndpoints`, `LedgerEndpoints` (`ReadBodyAsync`, `Problem`), `LedgerJson`, `LedgerOwnerAuthorizationHandler`, `LedgerModule`.
  - Ledger Contracts: `LedgerErrorCodes`, `CategoryListResponse`, `openapi/ledger.json`.
  - Audit: `AuditAction`, `AuditDbContext` (the two check constraints) and the migration list.
  - Api: `src/Decisya.Api/OpenApi/LedgerOpenApi.cs`.
  - SPA: `src/Decisya.Web/src/api/ledger.ts` (category part, `hasKeys`), `api/ledger-contract.test.ts`, `categories/CategoriesPage.tsx`, the `src/categories/` file list, `e2e/audited-pages.ts`, `e2e/transactions-journey.spec.ts`.
  - Tests: `tests/Decisya.ContractTests/SpaLedgerClientLockTests.cs` and `tests/Modules/Decisya.Modules.Ledger.Tests/TestSupport/LedgerFaults.cs`.
- **Not run:** `gh issue view 462` (no shell). The scope comes from the brief, the manifest and G1.

**Result in one line:** two owner-only operations; one appended list member that both signals the open offer and carries the four name sets; two error codes; two audit actions (codes 22 and 23); an Audit migration; the offer on the Categories page. Verdict: **PASS-WITH-NOTES.** There is no open decision point for Marco, and no ADR is needed.

## What #460 already built (and S3 reuses unchanged)

- `ledger.category_books` holds one row per space: the class-0 lock (`lock_version`) and `starter_offer` (`pending`, `accepted`, `declined`, `withdrawn`). The `ck_category_books_starter_offer` check already allows all four values, and `StarterOfferConverter` maps them.
- A missing row means `pending`. `CategoryBooks.EnsureAsync` creates the row as the first step of a transaction and absorbs a concurrent winner's `23505`.
- `CreateCategoryHandler` moves `pending` to `withdrawn` in the same transaction as the first category. **Invariant I-1:** a book is `pending` only while the space has never held a category. Once a book leaves `pending`, it never returns.
- `category_books` has no `DELETE` grant, so an answer cannot be undone through the role.

S3 therefore needs no column, no constraint, no back-fill and no grant: **no Ledger migration.** `HasPendingModelChanges()` stays false.

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web<br/>src/categories/: CategoriesPage (+ offer), StarterSetOffer (new),<br/>starter-languages (new), messages<br/>src/api/ledger.ts: + acceptStarterSet, declineStarterSet, starterSet parser"] -->|"GET /api/ledger/categories (+ starterSet)<br/>POST /api/ledger/category-starter-set/accept | /decline<br/>(cookie, X-XSRF-TOKEN; no Decisya-Confirm)"| bff
  bff["Decisya.Bff (no change)<br/>antiforgery on every non-safe verb"] -->|Bearer| api
  subgraph api["Decisya.Api"]
    oa["OpenApi/LedgerOpenApi (+2 operations, +2 codes, +3 schemas, language enum)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints/CategoryEndpoints (+2 routes, Ledger.Owner)"]
    h["Application: AcceptStarterSetHandler, DeclineStarterSetHandler (new);<br/>CategoryQueries.ListAsync + offer read; CategoryMapper + StarterSetMapper"]
    dom["Domain: StarterSet, StarterSetLanguage, StarterOfferRule (new);<br/>CategoryBook.Accept/Decline; CategoryLimitCheck + 2 methods"]
  end
  lc["Ledger.Contracts: AcceptStarterSetRequest, StarterSetLanguages,<br/>StarterSetLanguageDto, StarterCategoryDto; CategoryListResponse + StarterSet;<br/>+2 codes; openapi/ledger.json"]
  ac["Audit.Contracts: AuditAction 22, 23"]
  pg[("postgres ledger: category_books (unchanged), categories, subcategories<br/>audit: audit_records (2 checks widened)")]
  ep --> h --> dom
  ep -. DTOs .-> lc
  h -- "AppendAsync(entry, tx)" --> ac
  h --> pg
```

The container view is unchanged.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (4 new types, `CategoryListResponse` member, 2 codes, `openapi/ledger.json`) | changed / new | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/StarterSet.cs`, `Domain/StarterSetLanguage.cs`, `Domain/StarterOfferRule.cs`, `Domain/CategoryBook.cs`, `Domain/CategoryLimitCheck.cs`; `Application/AcceptStarterSetHandler.cs`, `Application/DeclineStarterSetHandler.cs`, `Application/StarterSetMapper.cs`, `CategoryCommands.cs`, `CategoryQueries.cs`, `CategoryMapper.cs`, `LedgerWriteReport.cs`, `LedgerTelemetry.cs`; `Endpoints/CategoryEndpoints.cs`; `LedgerModule.cs`) | changed / new | backend-dev |
| `src/Modules/Audit/**` (enum, converter, `IsLedgerAction`, the two checks in `AuditDbContext`) | changed | backend-dev |
| Audit migration `<ts>_AddStarterSetActions` and `deploy/sql/audit/<ts>_AddStarterSetActions.sql` | new, generated | **main session** (`dotnet ef`, the #460 commands with the new name) |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | changed | backend-dev |
| `src/Decisya.Web/src/api/ledger.ts`, `src/categories/**`, `e2e/category-stubs.ts`, `e2e/transaction-stubs.ts`, `e2e/categories.spec.ts`, `e2e/audited-pages.ts`, `e2e/transactions-journey*.ts`, Vitest rules | changed / new | frontend-dev |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | re-lock | **main session** |
| `tests/**` | changed / new | test-engineer |
| Ledger migrations, `MigrationRunner` grants, csproj files, `Directory.Packages.props`, `src/Decisya.Bff/**`, AppHost, `.github/**`, `appsettings*.json`, `src/transactions/**` source | **unchanged** | nobody |

**Packages: none.**

## Q1 – How the SPA gets the four name sets (G1's point for G2)

**Decision: the category list answer carries the four name sets while the offer is open.** `CategoryListResponse` gains one appended member, `starterSet`. It is `null` when no offer is open. Otherwise it holds the four languages, each with its 4 categories and their 3 sub-category names, all built from the server's `StarterSet` constants. The SPA keeps **no copy** of any starter name. The preview renders exactly what the server's accept inserts, by construction, and no drift test is needed.

| Option | What it costs | Why not chosen |
| --- | --- | --- |
| **A. A read operation** (`GET /category-starter-set`) | A third operation (G1 announced two), another handler, query, OpenAPI operation and client function. It is one more request on load, so it adds a "preview could not be loaded" state that G1 does not describe, and more E2E and axe states. | Same fidelity as the chosen option, more surface and a new failure state. |
| **B. In the list answer** (chosen) | About 2 KB of constant text in the list, sent only for a space that has never held a category. One parser change, which the transactions page also runs. | — |
| **C. A copy in the SPA, held equal by a test** | A JSON or TS copy in `src/categories/`, and a .NET test reading it through `SpaSourceFiles` (the `SpaLedgerClientLockTests` pattern). | Two sources: a reviewer's wording change must land in both, and fidelity rests on a test. That test runs in the dotnet lane, so a SPA-only change would only see it fail in CI. |

**Risks of B:**
- **The list grows by one nullable member,** which is required on the wire. Every SPA list stub and parser test changes (Q4). Every C# construction of `CategoryListResponse` changes too (positional record; G4 fix-up).
- **Strict parsing:** a malformed `starterSet` fails the whole list. On the transactions page that gives "categories unavailable". That can only happen through a server defect, and only for a space with no category.
- **Members receive the set too.** It is constant product text with no personal data, and the offer itself is hidden for members by the SPA (Q4). The server enforces the owner-only answers.
- **The list read gains a second statement,** run only when the space holds no category (Q4, "Offer read").

## Q2 – The language value

**Confirmed: `en`, `de`, `fr`, `pt` on the wire (G1's values).** `pt` means European Portuguese (Portugal). That is written in the `StarterSetLanguages.Portuguese` doc comment and in `ledger.json`'s enum description.

- The wire value names a name set. It is not an HTML language tag. A bare code matches `en`, `de` and `fr`, which also stand for one country's wording each (G1: German for Germany, French for France).
- The SPA maps code to tag in one table (`src/categories/starter-languages.ts`): `en`→`en`, `de`→`de`, `fr`→`fr`, `pt`→`pt-PT`. That table is the only source of the `lang` attribute values, on the preview and on each language label.
- Matching is exact and ordinal: `EN`, `de-CH`, `pt-BR`, `pt-PT`, `it`, `""` and whitespace variants are all `400 ledger.language_invalid` (G1 Story 1).
- **Risk:** if a Brazilian set is ever added, it gets `pt-BR`, and `pt` keeps meaning Portugal. That is an additive enum change; `pt` is never re-pointed.

## Q3 – Accept and decline

### Operations (`/api/ledger` group: entitlement `ledger.transactions`, `no-store`, membership gate, `LedgerOperationMetadata`)

| Operation | Route | Who | Body | Success | Refusals |
| --- | --- | --- | --- | --- | --- |
| `Ledger_AcceptStarterSet` | `POST /category-starter-set/accept` | **owner** (`Ledger.Owner`) | `AcceptStarterSetRequest` `{ "language": "en" }`, 4 KiB, strict `LedgerJson` | **204**, no body | 400 `body_invalid` (not JSON, wrong content type, missing or `null` `language`, a non-string, any other member such as `names` or `tenantId`); 400 `language_invalid` (a string not in the set); 403; 409 `starter_set_unavailable`; 409 `category_limit_reached` / `subcategory_limit_reached` with `limit` (unreachable on Free, below) |
| `Ledger_DeclineStarterSet` | `POST /category-starter-set/decline` | **owner** | none (not read; the `undo` precedent) | **204** | 403; 409 `starter_set_unavailable` |

- **204, not #460's "200 `CategoryListResponse`":** #461 D2 re-reads the whole list after every write outcome and merges nothing from a write answer, so a body would go unused. A 204 removes a mapper path and a parser. This replaces #460's S3 row.
- **Antiforgery:** the BFF enforces it on both, by construction (non-GET). `LedgerOpenApi` already adds the required `X-XSRF-TOKEN` parameter to every non-GET operation.
- **No `Decisya-Confirm`:** that header guards destructive deletes (A6). G1 says the decline asks for no second confirmation, and the offer text states that the choice is final.
- **Order at the endpoint:**
  - Accept: the authorization middleware (`Ledger.Owner`) runs before the endpoint, so a member gets 403 whatever the body (G1 Story 3). Then the body is read, then the language is parsed (`StarterSet.TryParse`, exact ordinal match), then the handler runs. Both 400s happen before any query.
  - Decline: owner policy, then the handler.

### Handlers (one transaction at READ COMMITTED, no retry; the `CreateCategoryHandler` shape)

**`AcceptStarterSetHandler.HandleAsync(AcceptStarterSet command, CancellationToken)`:**

1. The tenant precondition (`TenantResolutionKind.Tenant`), else `Forbidden`. Open the span `Ledger.AcceptStarterSet`, then `BeginTransactionAsync`.
2. `CategoryBooks.EnsureAsync`, then `CategoryBookLock.TakeAsync`, which must lock exactly 1 row (else `InvalidOperationException`). Then load the book tracked (`SingleAsync`).
3. `used = Categories.CountAsync()`. If `!StarterOfferRule.IsOpen(book.StarterOffer, used)`, return `StarterSetUnavailable`. The rule refuses a space holding any category, even if a defect left the book `pending`.
4. If `!CategoryLimitCheck.AllowsCategories(used, StarterSet.CategoryCount)`, return `CategoryLimitReached`. If `!CategoryLimitCheck.AllowsSubcategories(0, StarterSet.SubcategoryCount)`, return `SubcategoryLimitReached`. On Free, `used` is 0, 4 ≤ 5 and 3 ≤ 5, so neither refusal can occur. They exist for G1's "if the set would ever not fit a limit, the accept is refused whole and the offer stays open". Nothing has been written at this point; the disposed transaction also rolls back an `EnsureAsync` insert, so the offer stays pending.
5. For each `StarterCategory` of `StarterSet.For(command.Language)`, in table order:
   - `CategoryName.TryCreate(name, out var n)`; a `false` throws `InvalidOperationException`, because that is a defect that R-462-2 prevents;
   - `Category.Create(tenantId, n, now)`;
   - for each of its 3 names, `Subcategory.Create(tenantId, category.Id, n, now)`.

   Add all 16 entities, then `book.Accept()`.
6. One `SaveChangesAsync`. EF orders the inserts by the `fk_subcategories_category` dependency. A `23505` or `23503` here is **not mapped**: under class 0 the space is empty and the set's keys are unique, so either one is a defect. It propagates and the transaction rolls back (#460's rule 5; G5's "0 5xx" rows expose it).
7. Append one audit entry: `new AuditEntry(tenantId, AuditAction.LedgerStarterSetAccept, null, book.Id)` on `tx.GetDbTransaction()`. The record holds no name, language or count. Then commit, and return `Succeeded` with `EntryId = book.Id`.

**`DeclineStarterSetHandler.HandleAsync(CancellationToken)`:** steps 1 to 3 as above (span `Ledger.DeclineStarterSet`). Then `book.Decline()`, `SaveChangesAsync`, one `LedgerStarterSetDecline` entry with `book.Id`, commit, `Succeeded`.
- For a space with no row, `EnsureAsync` inserts it as `pending`, and the same transaction moves it to `declined`. A declined offer therefore survives a reload, a new sign-in and a later first category (G1 Story 2).

**All or nothing:** one database transaction holds the book update, the 16 inserts and the audit append. Any failure before commit (an insert, the audit write, the commit) leaves no entry and no record, and the offer stays `pending`, or missing, which also means pending.

### The race (NFR-103), under the existing class-0 lock

Every participant takes class 0 (`category_books`) first and counts after the lock is granted. This is #460's argument: at READ COMMITTED each statement after the grant sees every earlier holder's commit.

| Race | Outcome |
| --- | --- |
| N accepts (mixed languages) | `EnsureAsync`: one insert wins, and the losers wait on the unique index, take its `23505` and clear the tracker. The lock then serializes them. The first sees `pending` and empty, and inserts its language. Each later one sees `accepted`: 409. Result: one set, in one language, with one audit record. |
| Accept and decline | Serialized; the second sees a non-pending state: 409. |
| Accept and category creates (owner and member) | Create first: it withdraws the offer, and the accept gets 409. At most 5 categories, no set entry. Accept first: 4 set categories; then creates count 4, so at most 1 succeeds and the rest get `category_limit_reached`. |
| Accept "English" and create "Food" | Accept first: the create's pre-check sees the key: `category_name_in_use`. Create first: the accept gets 409. Exactly one "Food". |
| Accept and sub-category create, rename, move, delete | None is possible in an empty space (404: no parent or entry). Once the set exists they serialize on class 0 as in #460. |
| Accept and transaction writes | No shared lock: transactions take class 2 and `KEY SHARE` on rows they reference, while the accept only inserts new rows. No wait and no cycle. |

**No deadlock:** the accept and decline hold class 0, then their own new rows, then the audit insert (class 5). That is exactly the order a category create uses. They never wait for an account lock (class 1 or 2), so the #460 wait graph gains no edge.

### Audit (ADR-0013 amendment 1 point 2: a reviewed change to the closed set)

| Code | Name | Stored | Subject |
| --- | --- | --- | --- |
| 22 | `LedgerStarterSetAccept` | `ledger.starter_set.accept` | category book id |
| 23 | `LedgerStarterSetDecline` | `ledger.starter_set.decline` | category book id |

- Both are in `AuditWriter.IsLedgerAction`: subject required, no feature key, ambient tenant.
- `AuditActionConverter` gets the two constants and their mappings.
- `AuditDbContext` widens `ck_audit_records_action` and `ck_audit_records_subject` with both stored values.
- **A migration is needed:** Audit `<ts>_AddStarterSetActions` (drop and re-add the two checks, the #460 `AddLedgerCategoryActions` shape), plus its idempotent script under `deploy/sql/audit/`. The main session generates it.
- **Numbering:** 22 and 23 assume #462 merges before #463 (S4). If #463 merges first, the codes shift to the next free values and the names and stored values stay as above (#460's rule).

## Q4 – The list answer and the SPA

### Contracts (`Decisya.Modules.Ledger.Contracts`; every C# caller is in this solution)

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// POST /api/ledger/category-starter-set/accept. Language: one of StarterSetLanguages, exact.
public sealed record AcceptStarterSetRequest(string Language);

/// The starter set's languages on the wire (closed set; matching is ordinal and exact).
public static class StarterSetLanguages
{
    public const string English = "en";
    public const string German = "de";
    public const string French = "fr";
    /// European Portuguese (Portugal). A Brazilian set, if ever added, is "pt-BR".
    public const string Portuguese = "pt";
}

/// One starter category's name and its sub-category names, in the set's order.
public sealed record StarterCategoryDto(
    [property: Sensitive] string Name, [property: Sensitive] IReadOnlyList<string> Subcategories);

/// One language of the starter set: its 4 categories in the set's order.
public sealed record StarterSetLanguageDto(string Language, IReadOnlyList<StarterCategoryDto> Categories);

/// GET /api/ledger/categories. StarterSet: null unless the offer is open; then en, de, fr, pt in that order.
public sealed record CategoryListResponse(
    IReadOnlyList<CategoryDto> Categories,
    CategoryUsageDto Usage,
    IReadOnlyList<StarterSetLanguageDto>? StarterSet);
```

- **`[Sensitive]`** goes on the starter names for uniformity with R-460-13. They are constant product text, but they become category names once accepted.
- **`LedgerErrorCodes`** grows from 35 to 37:

```csharp
/// The starter set is not on offer: answered, withdrawn, or the space holds a category (409).
public const string StarterSetUnavailable = "ledger.starter_set_unavailable";

/// The starter set's language is not one of StarterSetLanguages (400).
public const string LanguageInvalid = "ledger.language_invalid";
```

- **Compatibility:** additive on the wire, except that the list response gains a **required, nullable** member, which the one client adopts in this PR. Source-breaking for positional constructions of `CategoryListResponse` (G4 fix-up). Version and compatibility rule unchanged: `ledger.json` is the single contract, and the SPA lock follows it.

### Domain and application (internal)

- **`Domain/StarterSetLanguage`:** `internal enum StarterSetLanguage { English = 1, German = 2, French = 3, Portuguese = 4 }`.
- **`Domain/StarterSet`** (`internal static`):
  - `internal const int CategoryCount = 4;` and `internal const int SubcategoryCount = 3;`
  - `internal static IReadOnlyList<StarterSetLanguage> Languages` returns English, German, French, Portuguese, in that order.
  - `internal static IReadOnlyList<StarterCategory> For(StarterSetLanguage language)`, with `internal sealed record StarterCategory(string Name, IReadOnlyList<string> Subcategories)`.
  - `internal static string CodeOf(StarterSetLanguage language)` and `internal static bool TryParse(string? code, out StarterSetLanguage language)`, both using the `StarterSetLanguages` constants and ordinal comparison.

  The names are G1's table, letter for letter: precomposed (NFC), U+0020 as the only space. Literal source text is fine; R-462-2 checks NFC. This is the one place in the solution that holds them, apart from the G1 table and the pinning test.
- **`Domain/StarterOfferRule`** (`internal static`): `internal static bool IsOpen(StarterOffer? stored, int categoriesHeld) => (stored ?? StarterOffer.Pending) == StarterOffer.Pending && categoriesHeld == 0;`. A missing row is `null`, which means pending. Never use `default(StarterOffer)`, which is 0 and undefined.
- **`CategoryBook`:** `public void Accept()` and `public void Decline()`. Each moves `Pending` to its state and throws `InvalidOperationException` from any other state (the `Withdraw` shape).
- **`CategoryLimitCheck`** gains:
  - `internal static bool AllowsCategories(int used, int adding) => used + adding <= CategoryLimits.CategoriesPerSpace;`
  - `internal static bool AllowsSubcategories(int usedInTarget, int adding) => usedInTarget + adding <= CategoryLimits.SubcategoriesPerCategory;`

  It is still the only reader of `CategoryLimits` (R-460-11), and EP-03 still changes one file.
- **`CategoryCommands`:** `internal sealed record AcceptStarterSet(StarterSetLanguage Language);`. `CategoryOutcome` gains `StarterSetUnavailable = 8`. Both handlers return `CategoryCommandResult` with `EntryId = book.Id`, so `LedgerWriteReport.Completed` and `CategoryEndpoints.Refusal` gain one case each:
  - `ReasonFor`: `StarterSetUnavailable` → `LedgerTelemetry.ReasonStarterSetUnavailable`;
  - `Refusal`: `StarterSetUnavailable` → 409 with `LedgerErrorCodes.StarterSetUnavailable`.
- **`StarterSetMapper`** (`internal static`): `IReadOnlyList<StarterSetLanguageDto> Dto { get; }`, built once from `StarterSet` as read-only collections.
- **`CategoryMapper.ToList(IReadOnlyList<CategoryRow> rows, bool offered)`** sets `StarterSet = offered ? StarterSetMapper.Dto : null`.
- **Offer read in `CategoryQueries.ListAsync`** (still no explicit transaction, R-460-3):
  1. `ReadAsync(db, null, ct)`, as now: one statement.
  2. Only if it returned no category: `db.CategoryBooks.AsNoTracking().Select(b => (StarterOffer?)b.StarterOffer).SingleOrDefaultAsync(ct)`.
  3. `offered = rows.Count == 0 && StarterOfferRule.IsOpen(stored, 0)`.

  **Why this order is exact:** the book is read after the categories. If it is `pending` at that moment, I-1 says the space has never held a category at that moment, so `offered = true` was true when it was read. Every other interleaving yields `false`. That is conservative: a just-answered offer reads as closed, and a just-declined offer is never shown as open. A space with categories costs nothing extra.
- **`LedgerTelemetry`:**
  - operations `OperationStarterSetAccept = "starter_set_accept"` and `OperationStarterSetDecline = "starter_set_decline"`;
  - reason `ReasonStarterSetUnavailable = "starter_set_unavailable"`.

  No tag, log or span holds a language, a name or a count (NFR-104).
- **`LedgerModule`:** registers both handlers (scoped). `MapLedgerEndpoints`' doc says 27 operations. The exported types stay three (R-L9).

### OpenAPI (`ledger.json`, written from this note; `LedgerOpenApi` fix-ups)

- **Paths:**
  - `/api/ledger/category-starter-set/accept` `post`: `Ledger_AcceptStarterSet`, `X-XSRF-TOKEN` required, `requestBody` `AcceptStarterSetRequest` (required), responses `204`, `400`, `403`, `409`.
  - `/api/ledger/category-starter-set/decline` `post`: `Ledger_DeclineStarterSet`, `X-XSRF-TOKEN` required, no `requestBody`, responses `204`, `403`, `409`.
  - Both carry `x-decisya-feature: ledger.transactions` and `bffSession`.
- **Schemas:**
  - `AcceptStarterSetRequest`: `language` required, `additionalProperties: false`. Add it to `RequestSchemas` and `RequestBodies`.
  - `StarterSetLanguageDto`: `language` and `categories`, both required.
  - `StarterCategoryDto`: `name` (string) and `subcategories` (array of string), both required.
  - `CategoryListResponse`: gains `starterSet` with `type: ["null","array"]` and `items: $ref StarterSetLanguageDto`, listed in `required`.
- **Language enum:** `language` is `enum: ["en","de","fr","pt"]` on `AcceptStarterSetRequest` and `StarterSetLanguageDto`. Add both to `StringEnumMembers`, with values taken from `StarterSetLanguages`.
- **Codes:** `ProblemDetails.code.enum` gains the two codes, appended in `LedgerErrorCodes` order.
- **Check:** the generated document must deep-equal the file (R-L20).

### SPA (`src/Decisya.Web`, frontend-dev)

**`src/api/ledger.ts`:**
- **Key lists and wire types:**
  - `WIRE_CATEGORY_LIST_KEYS = ['categories', 'usage', 'starterSet']`;
  - new `WIRE_ACCEPT_STARTER_SET_KEYS = ['language']`, `WIRE_STARTER_SET_LANGUAGE_KEYS = ['language', 'categories']` and `WIRE_STARTER_CATEGORY_KEYS = ['name', 'subcategories']`;
  - `WireCategoryList` gains `readonly starterSet: readonly WireStarterSetLanguage[] | null`.
- **Codes and paths:**
  - `STARTER_SET_LANGUAGES = ['en', 'de', 'fr', 'pt'] as const` and `type StarterSetLanguage = (typeof STARTER_SET_LANGUAGES)[number]`;
  - `CATEGORY_CODES.starterSetUnavailable = 'ledger.starter_set_unavailable'`;
  - fixed paths `STARTER_SET_ACCEPT_PATH` and `STARTER_SET_DECLINE_PATH`.
- **Client model:** `CategoryList` gains `readonly starterSet: StarterSetPreview | null`, where `StarterSetPreview = readonly { language: StarterSetLanguage; categories: readonly { name: string; subcategories: readonly string[] }[] }[]`.
- **Parser (`parseCategoryList`)**, failing closed. The list fails if:
  - `starterSet` is missing, or is neither `null` nor an array;
  - the array does not hold exactly 4 entries whose `language` values are `en`, `de`, `fr`, `pt` in that order;
  - any language does not hold exactly `4` categories, or any category does not hold exactly `3` sub-category strings;
  - any name is not a non-empty string;
  - `starterSet` is non-null while `categories` is non-empty.

  The fixed 4 × 3 keeps G1's sentence "Add 4 categories with 3 sub-categories each" true.
- **`acceptStarterSet(language, deps)`:**
  - `language` must be in `STARTER_SET_LANGUAGES` before any fetch, else `FAILED`;
  - `POST` with JSON `{ language }` exactly;
  - 204 gives `{ kind: 'accepted' }`;
  - 409 with `starterSetUnavailable` gives `{ kind: 'unavailable' }`;
  - any other 400 or 409 gives `FAILED` (the unreachable limit refusals included);
  - anything else goes to `failureOf`.
- **`declineStarterSet(deps)`:** `POST` with no body (`bodylessRequest('POST')`); 204 gives `{ kind: 'declined' }`; 409 with the code gives `unavailable`; anything else as above.
- Neither function sets `Decisya-Confirm`.

**`src/categories/`:**
- **`starter-languages.ts`:** `[{ code: 'en', label: 'English', tag: 'en' }, { code: 'de', label: 'Deutsch', tag: 'de' }, { code: 'fr', label: 'Français', tag: 'fr' }, { code: 'pt', label: 'Português', tag: 'pt-PT' }]`. This is UI text; no starter name lives here.
- **`StarterSetOffer.tsx` (new):**
  - **Rendering:** `CategoriesPage` renders it only when `view.kind === 'ok'`, `list.starterSet !== null` and `role === 'owner'`. An `unknown` or `not-owner` role sees none (G1). It sits after "There is no category yet." and before "Create a category". The empty text, the usage line and the create form stay (G1 Story 1).
  - **Structure:** a `<section aria-labelledby>` with an h2 "Starter categories" and G1's two sentences. Then `<fieldset><legend>Language of the names</legend>` with 4 radios, English checked; each label is `<span lang={tag}>`.
  - **Preview:** nested lists inside one container with `lang={tag}`, each name as React text in `<bdi>`, in the answer's order.
  - **Buttons:** "Add these categories" and "No, thanks".
  - **Changing the language** is component state only: no request, no storage, and the document stays `lang="en"`.
  - **Writes:** the only callers of `acceptStarterSet` and `declineStarterSet`. While either is in flight, both buttons ignore activation and show `aria-disabled`, never `disabled` (G1 Story 4, R-W42).
- **Outcomes**, handled by `CategoriesPage`. Each causes exactly **one** `reload()` (#461 D2; no automatic retry):
  - `accepted`: the status "Starter categories added.", focus on the list heading.
  - `declined`: the status "Starter categories declined.", focus on the list heading.
  - `unavailable`: a page `ProblemAlert` "The starter categories are no longer on offer, so nothing was changed.", focus on the list heading.
  - `failed`, `rate-limited`, `session-ended`, `forbidden`: the existing `commonFailure` texts in the page `ProblemAlert`, so the text survives if the re-read hides the offer. `forbidden` also triggers `rereadRole()`. Focus stays on the activated button if the offer is still shown after the re-read, else it goes to the list heading.
  - The one `role="status"` region takes plain text for these two messages (its `Status` type gains a text-only form).
- **Transactions page:** no source change. It parses and ignores `starterSet`, and its D2 re-read rules and bound are unchanged.

**Existing stubs and parser tests that change (deliberately; behaviour change 2 of G1):**
- every `WireCategoryList` stub in `e2e/category-stubs.ts` and `e2e/transaction-stubs.ts` gains `starterSet: null`. TypeScript forces this through the typed stubs;
- the `wireCategories(...)` helper and the `parseCategoryList` cases in `api/ledger.test.ts`;
- every `CategoryList` model literal in `src/categories/*.test.ts` and `src/transactions/*.test.ts` gains `starterSet: null`;
- `ledger-contract.test.ts`: the `CategoryListResponse` row and the new schema rows.

## Q5 – G4 order by lane, and the re-lock

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | Contracts (4 types, list member, 2 codes); Domain (`StarterSet`, `StarterSetLanguage`, `StarterOfferRule`, `CategoryBook.Accept`/`Decline`, `CategoryLimitCheck` + 2 methods); Application (2 handlers, `StarterSetMapper`, `CategoryQueries`/`CategoryMapper` changes, `CategoryOutcome`, `LedgerWriteReport`, `LedgerTelemetry`); `CategoryEndpoints` (2 routes, `Refusal`); `LedgerModule`; Audit enum, converter, writer and checks; `LedgerOpenApi`; `ledger.json` written from this note |
| 2 | main session | `dotnet ef migrations add AddStarterSetActions` (Audit) and its idempotent script, both CLI and VS 2026 PMC with the #460 commands. Confirm that the Ledger model has no pending change (no Ledger migration). `dotnet build -warnaserror`; the contract test |
| 3 | frontend-dev | `ledger.ts`; `src/categories/` (`StarterSetOffer`, `starter-languages`, messages, page wiring); stubs; Vitest rules; `e2e/categories.spec.ts`, axe states, journey facts |
| 4 | main session | re-lock `ledger-contract.lock.json` to the step-1 `ledger.json`. Step 3 works against that file, and the lock follows once both lanes agree (the #460 order) |
| 5 | test-engineer (G4 fix-up), then G5 | positional constructions of `CategoryListResponse`, the R-460 lists; then R-462-1 to R-462-10 and the behaviour tests |

**Stop-and-report points for G4:**
- The generator cannot express `starterSet` as a required `["null","array"]` member, or the `language` enum, with the existing fix-up mechanisms.
- EF does not order the 16 inserts by the foreign key (a `23503` in the single save). **Pre-approved fallback:** save the 4 categories, then the 12 sub-categories, in two `SaveChangesAsync` calls inside the same transaction, with the book update and the audit append unchanged. Any other cause: stop.
- Any need for a Ledger migration, a grant change, or `IgnoreQueryFilters`.
- A wording change by a reviewer that fails `CategoryName` (G1 "Before merge").

## Decisions

- **D1 The four name sets travel in the list answer while the offer is open (`starterSet`, null otherwise); the SPA holds no copy.** No ADR.
- **D2 Wire languages `en`, `de`, `fr`, `pt`, exact and ordinal; `pt` is Portugal; the SPA maps `pt` to `pt-PT` for `lang`.** No ADR.
- **D3 Two owner-only `POST`s answering 204; antiforgery; no confirm header; 409 `starter_set_unavailable` whenever `StarterOfferRule.IsOpen` is false under class 0.** This replaces #460's 200 answer. No ADR.
- **D4 One transaction per answer under the existing class-0 lock; no new lock class; no Ledger migration.** No ADR.
- **D5 Two audit actions (codes 22 and 23, subject the book id); one Audit migration.** ADR-0013 amendment 1 point 2. No ADR.

**No ADR is needed:** no earlier ADR or platform invariant changes.
- Invariant 1 holds: no new entity, and every read and write goes through the tenant filter.
- Invariant 2 holds: no AI.
- ADR-0005 holds: Contracts only, no message.
- ADR-0013 holds: same-transaction audit.

## Decision points for Marco

None. Every choice above is within the design that #460's G2 and G1 approved, and none changes scope.

## Architecture-test rules to add

Owner: G5 test-engineer, unless marked "G4 fix-up". Every new custom rule gets a red fixture and a green one, and is proven red first.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-462-1 | **Lock discipline** (R-460-2, R-460-3 extended; G4 fix-up for the lists). `CategoryBookLock.TakeAsync` is referenced by exactly the 7 #460 handlers plus `AcceptStarterSetHandler` and `DeclineStarterSetHandler`. `CategoryBooks.EnsureAsync`'s referencing set gains exactly those two. `ExplicitTransactionRule.AllowedTypes` gains both. `CategoryQueries` still opens no transaction. No new `ExecuteUpdate`/`ExecuteDelete` site (R-460-1 unchanged). | Ledger | `LedgerLockRuleTests`, `BulkStatementCallSiteRuleTests`, existing |
| R-462-2 | **The set** (unit). `StarterSet.Languages` is exactly English, German, French, Portuguese, in that order, and `CodeOf` gives `en`, `de`, `fr`, `pt`. Each language has 4 categories with 3 sub-categories each. Every name is NFC (`IsNormalized(FormC)`) and has U+0020 as its only whitespace. It passes `CategoryName.TryCreate` with `Value` equal to the literal, so trimming changes nothing and no name is reserved. Keys are unique per level within each language. The 64 strings equal G1's table, pinned. `CategoryLimitCheck.AllowsCategories(0, 4)` and `AllowsSubcategories(0, 3)` are true, and `AllowsCategories(2, 4)` is false. `TryParse` accepts the four codes only (not `EN`, `de-CH`, `pt-BR`, `pt-PT`, `it`, `""`, `null`). | Ledger | `StarterSetTests` (new) |
| R-462-3 | **Offer rule** (unit plus reference rule). `StarterOfferRule.IsOpen` is covered for `null`, each state and held counts 0 and 1. It is referenced by exactly `CategoryQueries`, `AcceptStarterSetHandler` and `DeclineStarterSetHandler`. `CategoryBook.Accept` and `Decline` are each referenced by their own handler only; `Withdraw` by `CreateCategoryHandler` only. The `Accept`/`Decline` transitions throw from every non-pending state. | Ledger | `StarterOfferRuleTests` (new), `LedgerLockRuleTests` |
| R-462-4 | **Public surface** (R-460-5, G4 fix-up). Ledger.Contracts exports exactly the existing types plus `AcceptStarterSetRequest`, `StarterSetLanguages`, `StarterSetLanguageDto` and `StarterCategoryDto`. `LedgerErrorCodes` holds exactly 37 constants. `StarterSetLanguages` holds exactly 4 constants. `CategoryListResponse`'s members are exactly `Categories`, `Usage`, `StarterSet`. `LedgerModule`'s exported types are still three. | Ledger | `LedgerOpeningDateRulesTests`, `LedgerModuleBoundaryTests` |
| R-462-5 | **Endpoint metadata** (R-460-6, G4 fix-up). 27 ledger endpoints. `Ledger_AcceptStarterSet` and `Ledger_DeclineStarterSet` carry `Ledger.Owner` and `LedgerOperationMetadata` (`starter_set_accept`, `starter_set_decline`), and neither carries `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`. | Api | `EntitlementMarkerTests` |
| R-462-6 | **Requests** (R-460-14). `AcceptStarterSetRequest` has exactly one member, `Language`. No request carries a name, `tenantId`, `personId` or `id`. | Ledger | `LedgerModuleBoundaryTests` |
| R-462-7 | **Audit** (R-460-9). Codes 22 and 23 with their stored values. Both are in `IsLedgerAction`, the action and subject checks, the writer's shape and ambient matrix, and R-L21's family scan. | Audit | `AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` |
| R-462-8 | **Contract** (R-460-10). The generated document deep-equals `ledger.json`, and the SPA lock equals its hash. | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-462-9 | **Personal data and telemetry** (R-460-13). `[Sensitive]` is on `StarterCategoryDto.Name` and `.Subcategories`. The new operation and reason values are in the bounded sets. No `LedgerLog` or `LedgerTelemetry` member takes a `StarterSetLanguage` or a string language. | Ledger | `PersonalDataLogRuleTests`, `LedgerTelemetryTests` |
| R-462-10 | **No Ledger schema change.** The Ledger migration list is unchanged (`AddCategories` is still the last one), and `HasPendingModelChanges()` is false. `role_table_grants` are unchanged (R-460-8). | Ledger, migrator | `LedgerModelTests`, `MigrationRunnerIntegrationTests` |

**SPA rules** (Vitest; frontend-dev writes them, G5 maps them; no NetArchTest rule applies):

| # | Rule | File |
| --- | --- | --- |
| R-W48 | **The offer.** `acceptStarterSet(` and `declineStarterSet(` are each called once, from `StarterSetOffer.tsx` alone. `StarterSetOffer` is rendered only from `CategoriesPage.tsx`, under `role === 'owner'` and a non-null `starterSet`. Every `lang=` value comes from `starter-languages.ts`. Names render only from props, inside `<bdi>`. No `setTimeout`, storage, `disabled` or `Decisya-Confirm`. R-W41 and R-W42 cover the new files. | `src/categories/categories-boundary.test.ts` |
| R-W49 | **Client and parser.** The `starterSet` rules above (null, 4 codes in order, 4 × 3, strings, non-null with categories fails). Both functions: the language check before the fetch, fixed path and method, exact body (none on decline), 204 success, the 409 code mapping, everything else to `FAILED` or `failureOf`. `STARTER_SET_LANGUAGES` equals both `language` enums in `ledger.json`. The new key lists equal their schemas, properties and required. `CATEGORY_CODES.starterSetUnavailable` is in `ProblemDetails.code.enum`. Both paths exist with exactly their statuses. | `api/ledger.test.ts`, `api/ledger-contract.test.ts` |
| R-W47 (ext.) | `CATEGORIES_STATES` grows from 11 to **18**: `categories-offer-en`, `categories-offer-de`, `categories-offer-fr`, `categories-offer-pt`, `categories-offer-stale`, `categories-offer-failed`, `categories-member-offer-hidden` (a member's empty page with a non-null `starterSet`). Each is audited once. | `audited-pages.test.ts` |

## E2E

- **Layer 1 (stubbed, Firefox and Chromium):**
  - **Stubs:** list stubs with a non-null `starterSet` in the four languages, using G1's names (accents and `&`), and a list that changes on the next read (stale).
  - **Answer stubs:** 204, 409 `starter_set_unavailable`, 500, 429, 401 and 403 for both answers.
  - **Request assertions:** method, exact path, exact body (`{"language":"pt"}` for Português; none on decline), `X-XSRF-TOKEN` present, no `Decisya-Confirm`.
  - **Count assertions:** no request when the language changes; exactly one list `GET` after each answer; no second write on a double activation.
  - The preview's text equals the stub's column, and its container carries `lang` from the table.
- **Layer 2 (real stack, the R-W33 journey):** two **conditional, read-only** facts at the start of the existing category leg, before its first create:
  - `starter-offer-shown`: the owner sees the offer, and its English preview equals the real list answer's `en` entry;
  - `starter-offer-withdrawn`: after the leg's create, the next list answer has `starterSet: null` and no offer is rendered.

  They run only when the start list carries a set (a fresh space, as on CI). Otherwise they are skipped with a named reason, in the `chooseCategoryLeg` pattern, because a persistent local stack has answered or withdrawn the offer. The journey never accepts or declines on the real stack: that would be permanent for the space and would take the leg's category places. Accept and decline are proven by Integration tests against a real API host. CI cost: a few seconds on the existing `e2e` job.

## Notes for later gates

- **G1 / product owner (no change needed for G3 to G6):**
  1. The accept answers 204 (it was #460 G2's 200 list); nothing visible changes.
  2. The accept's limit refusals are unreachable on Free and show the generic failure text in the SPA. G1 may word them before EP-03 if it wants.
  3. A list read failure hides the offer together with the list (the existing `categories-list-failed` state).
  4. A reviewer's wording change touches only `Domain/StarterSet.cs`, G1's table, R-462-2's pin and any layer-1 stub that mirrors the names. `ledger.json` and the lock do not change.
- **G3 threat delta,** to rate:
  1. Two owner-only `POST`s, with authorization before the body and before any query, so a member learns nothing about the offer state.
  2. The `language` validated as a closed enum before any query, and the 4 KiB strict body (no `names` or `tenantId` member can be smuggled in).
  3. Antiforgery on both (G5 proves it through `Decisya.Bff.Tests`).
  4. The list now returns 64 constant strings to owners and members. They hold no personal data and render as text in `<bdi>`.
  5. The answer state as an owner-visible oracle of their own space only.
  6. The class-0 serialization and the no-deadlock argument above.
  7. Audit records with ids only.
  8. No new grant and no `DELETE`.
- **G5:**
  - Map G1's Stories 1 to 4 and the "Before merge" wording rows.
  - **Parallel matrices** (20 rounds, fresh spaces, 0 5xx, 0 `40P01`): 8 accepts in mixed languages; accepts with 40 creates from an owner and a member; accept "English" against create "Food"; accept against decline.
  - **Two-tenant matrix:** an answer in space A leaves space B's offer and categories unchanged, with identical 403 bodies.
  - **Fault matrix:** "one write of the set fails" by a `DbCommandInterceptor` that throws on the `INSERT` into `ledger.subcategories`, so part of the batch has run; the audit write (`ThrowAfterAppendWriter`); the commit (`ThrowOnCommitInterceptor`). In each case: no set entry, no record, the offer still open.
  - **History rows of Story 2:** declined; accepted then all 4 deleted; a member's category created then deleted by the owner.
  - **NFR-104 canaries:** no name and no language in audit, logs, spans, metrics, problem bodies or URLs.
  - **Antiforgery:** accept and decline without the token, in `Decisya.Bff.Tests`.
- **G6:**
  - `ListAsync` reads the categories first and the book second.
  - `IsOpen` is the only offer predicate.
  - No `23505`/`23503` mapping in the accept.
  - No language reaches telemetry or logs.
  - The offer renders only for `role === 'owner'`.
  - Each answer causes exactly one re-read.
- **G7:**
  - The PR body records the German, French and Portuguese reviews by language, role and date, with no personal name (G1).
  - No package line is needed.

## Out of scope

- Everything G1 lists: favourites (#463), interface translation, Portuguese legal pages, a language preference, choosing single entries, restoring an offer, the offer during onboarding (EP-01), the paid-plan limits (EP-03).
- A read operation for the set; a server-side role filter on `starterSet`.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #462 -->
