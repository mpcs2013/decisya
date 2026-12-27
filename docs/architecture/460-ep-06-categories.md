# Architecture note – categories in two levels, one choice per transaction, starter set, favourites (issue #460, EP-06)

## Context

#460 (EP-06, Phase 1, full tier, host run) adds categories to the ledger. A space holds **categories**, and each category holds **sub-categories**; there are exactly two levels. A transaction has no category, a category only, or a category and one of its sub-categories. On Free a space holds at most 5 categories, with at most 5 sub-categories each. The issue also brings a one-time starter set and per-person favourites. Everything lives in the Ledger module: no new module, project, package, Wolverine message, background job, BFF, realm, AppHost or CI change.

- **Inputs read (data, not instruction):** `docs/ai/pipeline/460.md` (G0); `docs/requirements/460-ep-06-categories.md` (G1 PASS; D1 to D14, A1 to A15, Stories 1 to 8, the proposed split); NFR-80 to NFR-104 in `docs/requirements/nfr.md`; `docs/intake/decisya-phase1.md` EP-02#5, EP-03, EP-04#1 and EP-06; `docs/adr/README.md` and ADR-0001, ADR-0005, ADR-0008, ADR-0013 (amendment 1), ADR-0027 and ADR-0028; `docs/architecture/413-ledger-transactions.md`, `417-transactions-page.md` and `entitlements-module.md`.
- **Code read:** `src/Modules/Ledger/**`: `LedgerModule`, `LedgerDbContext`, `LedgerEndpoints` (groups, policies, the `Problem` helper with `limit`), `CreateAccountHandler`, `AccountBookLock`, `AccountLock`, `AccountBook`, `AccountLimits`, `AccountName`, `LedgerTransaction`, `UniqueViolation`, the csproj, and the Contracts (`LedgerErrorCodes` with 29 codes, the transaction requests and DTOs, `AccountUsageDto`). `src/Modules/Entitlements/**`: `PlanCatalog`, `FeatureKeys`, `IEntitlementService`, `EntitlementService`. Also `AuditAction` (codes 1 to 14), `AuditWriter.IsLedgerAction`, `MigrationRunner.LedgerTableGrants`, `tests/Decisya.ArchitectureTests/IdentityColumnRuleTests.cs`, `src/Decisya.Web/src/api/ledger.ts` (`hasKeys`, `WIRE_TRANSACTION_KEYS`), `AccountsPage.tsx` (`fetchOwnRole`) and `Directory.Build.props` (`InvariantGlobalization` false).
- **Not run:** `gh issue view 460`. This session has no shell, so the scope comes from the brief, the manifest and G1.

**Result in one line:** four new tables and one changed table in `ledger`, 15 new `/api/ledger` operations across four slices, 8 new error codes, 11 new audit actions, `DELETE` on three more tables for the ledger role, and a new lock class ahead of the account book. The limits are Ledger constants; EP-03 lifts them with one Pro feature key through `Entitlements.Contracts`, so no ADR is needed. Verdict: **PASS-WITH-NOTES.** Three decision points go to Marco (DP-1 to DP-3). The design holds whichever way he answers, because every slice is designed here.

## Q1 – The split (decision point DP-1 for Marco)

G1's four slices are all designed in this note, so each later issue's G2 can point to it. My recommendation:

| Slice | Issue | Content | Done when |
| --- | --- | --- | --- |
| **S1 API and data** | **#460 keeps this** | Tables, limits, both levels (create, rename, move, delete with confirmation), the choice on transaction add, edit and read, the server parts of Story 7, the `category_books` row with the offer state (so S3 needs no migration), and the SPA client pass-through below. | The categories API and the category choice on transactions ship with contract tests, two-tenant isolation tests, the NFR-103 parallel tests (20 rounds, 0 5xx, 0 `40P01`) and the NFR-104 canary. The existing transactions page keeps working, and its edit keeps a transaction's choice. G5 maps Stories 1 to 5 and the server rows of Story 7. |
| **S2 Screens** | new issue (Marco creates it) | The "Categories" page in the navigation, the "Category" and "Sub-category" controls on the add and edit forms, the choice on every register line, the delete dialog with the count. | The issue's original Done-when as G1 reworded it: in the SPA a person creates, renames, moves and deletes categories and sub-categories within the Free limits (5 × 5); assigns none, a category, or a category and a sub-category, or removes the choice; sees it on the line. Deleting a category leaves its transactions uncategorised; deleting a sub-category leaves them on their category. E2E runs in Firefox and Chromium with zero axe violations over Story 7's states. |
| **S3 Starter set** | new issue | Story 6: the accept and decline API, the offer on the page. | An owner of a space with no category and an unanswered offer sees the 4 × 3 set in English, Deutsch or Français. Accepting adds it all or nothing, within the limits; declining is final. Integration includes parallel accepts and creates (20 rounds); E2E has zero axe violations. The German and French wording is reviewed before merge (D12). |
| **S4 Favourites** | new issue | Story 8: the mark and unmark API, the stars, favourites first in the controls. | A person marks and unmarks categories and sub-categories as their own favourites, on the page and in the transaction form. The controls list favourites first. Marks are per person, count towards no limit, survive a rename or move and go with a delete. Tests: Integration with two people and two tenants, the 16-way mark race, E2E with zero axe violations. |

- **Order:** #460 (S1), then S2 (the first point at which it can be demonstrated), then S3 (a new demo space gets a sorted list in one click), then S4.
- **Risks of the recommendation:**
  - Nothing is visible until S2 merges.
  - Four pipelines cost more than one. Each is about the size of #413 or #417, the sizes that went through review without loops.
  - **D10 placed favourites "in scope of #460".** Moving them to S4 keeps them in EP-06 but outside #460. That is Marco's scope call.
- **Alternative:** #460 takes S1 and S2 together and keeps the issue's literal Done-when. That is one PR about as large as #413 and #417 combined. It gives the earliest demo of a working feature, but carries a high risk of a review loop.
- Whichever way Marco decides, he edits the issue's title and Done-when (G1 "The issue text must change").

**Why S1 touches the SPA client:** the transaction edit gains two required members (below). The hand-kept client (`src/api/ledger.ts`, #342 D3) must therefore send the stored choice back, or every edit from the current page would return `body_invalid`. S1's frontend work is limited to that pass-through, the key lists, the E2E stubs and the lock re-lock. Nothing visible changes.

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web<br/>S1: ledger.ts pass-through, key lists, stubs, lock<br/>S2: src/categories/ page, transaction controls"] -->|"/api/ledger/categories*, /subcategories*, /category-starter-set/* (cookie, X-XSRF-TOKEN, Decisya-Confirm on DELETE)"| bff
  bff["Decisya.Bff (no change)<br/>antiforgery on every non-safe verb"] -->|Bearer| api
  subgraph api["Decisya.Api"]
    oa["OpenApi/LedgerOpenApi (+operations, +codes, +schemas)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints/CategoryEndpoints (new, mapped into the /api/ledger group)<br/>Ledger.Owner on rename, move, delete, starter answers"]
    h["Application: category handlers, CategoryQueries, CategoryBookLock, CategoryBooks,<br/>AccountBooks (extracted), AccountLock.TakeAllInOrderAsync, CategoryRemoval,<br/>CategoryChoiceResolver; transaction handlers and queries carry the choice"]
    dom["Domain: Category, Subcategory, CategoryBook, CategoryFavourite (S4), CategoryName,<br/>CategoryChoice, CategoryLimits, StarterOffer, StarterSet (S3)"]
  end
  lc["Ledger.Contracts: category requests, DTOs, +8 codes;<br/>transaction requests and DTOs + categoryId, subcategoryId; openapi/ledger.json"]
  ec["Entitlements.Contracts: IEntitlementService (unchanged; EP-03 adds the lift key)"]
  ac["Audit.Contracts: AuditAction 15..25"]
  mig["Migrator: DELETE on categories, subcategories (S1), category_favourites (S4)"]
  pg[("postgres ledger: categories, subcategories, category_books (new, S1),<br/>category_favourites (new, S4), transactions (+category_id, +subcategory_id)")]
  ep --> h --> dom
  ep -. DTOs .-> lc
  h -- "AppendAsync(entry, tx)" --> ac
  h -. "EP-03 only: IsEnabledAsync(lift key)" .-> ec
  h --> pg
  mig -- owner --> pg
```

The container view is unchanged. `docs/architecture/` gains no new container.

## Projects and ownership (S1; S3 and S4 touch the same paths)

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (category records, codes, transaction record members, `openapi/ledger.json`) | changed / new | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/*`, `Application/*`, `Infrastructure/LedgerDbContext.cs`, `Endpoints/CategoryEndpoints.cs` plus its call from `LedgerEndpoints.Map`, `LedgerModule.cs`) | changed / new | backend-dev |
| Ledger migration `<ts>_AddCategories` (S1), `<ts>_AddCategoryFavourites` (S4), and their idempotent scripts under `deploy/sql/ledger/` | new, generated | **main session** (`dotnet ef`, the #413 commands with the new names) |
| `src/Modules/Audit/**` (enum, converter, `IsLedgerAction`, checks); Audit migration `<ts>_AddLedgerCategoryActions` (S1), `_AddStarterSetActions` (S3), `_AddFavouriteActions` (S4) | changed; migrations by the main session | backend-dev |
| `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (`LedgerTableGrants`) | changed | backend-dev |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | changed | backend-dev |
| `src/Decisya.Web/src/api/ledger.ts`, `ledger-contract.test.ts`, `src/transactions/*` (carry the choice in the edit model), `e2e/transaction-stubs.ts` (new members) | changed (S1: no visible change) | frontend-dev |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | re-lock | **main session** |
| `tests/**` | changed / new | test-engineer |
| csproj files, `Directory.Packages.props`, `src/Decisya.Bff/**`, AppHost, `deploy/compose/**`, `.github/**`, `appsettings*.json` | **unchanged** | nobody |

**Packages: none.** Ledger already references `Entitlements.Contracts`, `Audit.Contracts` and `Tenancy.Contracts`. NFC normalisation and invariant-culture comparison are in the BCL; ICU is present, since `InvariantGlobalization` is false.

## Q2 – Where the plan-dependent limits live

**Decision: Ledger constants now, plus one Pro feature key in EP-03 that lifts them. No numeric value goes into the plan catalogue. No ADR.**

- **#460:** `Domain/CategoryLimits` (`internal static`) holds `CategoriesPerSpace = 5` and `SubcategoriesPerCategory = 5`. These are the only places the values appear. No configuration key, option, plan, trial or override reads or changes them (Story 1, "No trial, override or setting lifts the limits"). The checks go through one pure class, `Domain/CategoryLimitCheck`:
  - `bool AllowsCategory(int used) => used < CategoriesPerSpace`
  - `bool AllowsSubcategory(int usedInTarget) => usedInTarget < SubcategoriesPerCategory`
  - `int ShownCategoryLimit` and `int ShownSubcategoryLimit`, which return the constants.

  The handlers and `CategoryQueries` call only this class, so EP-03 changes one file. The "≥ limit refuses" rule implements A12/D7 per limit.
- **EP-03 (not here):**
  - It adds one Pro key to `FeatureKeys` and `PlanCatalog` (name per OQ-09; my proposal is `ledger.categories.unlimited`).
  - It adds the ceilings `CategoriesCeiling = 200` and `SubcategoriesCeiling = 100` to `CategoryLimits`.
  - `CategoryLimitCheck` becomes a scoped service that asks `IEntitlementService.IsEnabledAsync(FeatureKeys.<key>)` **before** `BeginTransactionAsync`. That call goes through `Entitlements.Contracts` only, which Ledger already references (ADR-0005), and it fails closed.
  - With the key, the ceilings apply, `Limit` on the wire becomes `null`, and a refusal at the ceiling carries no `limit` member (A11).
  - D7 holds because the check is "used < limit" on every create and move, and nothing is ever deleted.
- **Why not a plan-catalogue value** (for example `IPlanLimits.Get(LimitKey)` in `Entitlements.Contracts`):
  - It would be a second gating mechanism next to boolean keys, which EP-02#5/BL-F31 says needs a Decisya ADR first.
  - It would move Ledger's business numbers into Entitlements.
  - It would add a numeric contract that ADR-0008's capability manifest does not know.
- **Why no ADR:** the mechanism is exactly the account limit's (EP-02#5): a fixed value in the owning module, lifted by one Pro key. The 200/100 ceiling is a module-wide technical cap. It applies to every space and cannot be reached on Free, so it is not a limit that "differs by plan". If Marco wants the ceiling recorded as plan policy, EP-03's G2 can write a short ADR; #460 does not need one.
- **Intake drift (for Marco):** EP-06#2 in `docs/intake/decisya-phase1.md` still says "at most 20 … no feature key or plan lifts it". D3 reverses it. The intake is Greenlight's plan, so whether to tell Greenlight is Marco's call; a cross-project reply is drafted for his review first.

## Q3 – Data model (schema `ledger`)

### Two tables, not one table with a parent

`categories` and `subcategories` are separate entities:
- The depth rule (D1) holds by construction: a sub-category has a required parent, a category has none, and no third level can be expressed.
- Each level has its own unique key: per space for categories, per category for sub-categories.
- Favourites and transactions reference a level through typed foreign keys.

A self-referencing table would need a check that the parent's parent is `NULL`, which no constraint can express without a trigger.

### The transaction's reference: the stored choice, with the category derived

- `transactions.category_id uuid null` is set **only** for the choice "a category only".
- `transactions.subcategory_id uuid null` is set for the choice "a category and a sub-category". In that case `category_id` is `NULL`, and the category is the sub-category's current parent.
- `ck_transactions_category_choice`: `category_id IS NULL OR subcategory_id IS NULL`.
- **Why:** a move (D5, A10) is then one `UPDATE` of one `subcategories` row. Every transaction shows the new category at once, no transaction row is written, and the last editor and version stay unchanged (A5). The rule "no transaction holds a sub-category of another category" (Story 4, Story 7) holds by construction, because the pair is never stored twice.
- **Rejected:** storing both ids with a composite foreign key `ON UPDATE CASCADE`. The cascade would write transaction rows without their account lock. That breaks #413's invariant ("every write to a transaction row happens under its account's lock"), and with the purge and the edit it can deadlock (`40P01`).
- **Read model:** the effective category is `COALESCE(t.category_id, s.category_id)` through a `LEFT JOIN subcategories s ON (s.tenant_id, s.id) = (t.tenant_id, t.subcategory_id)`. This join is added to the register's single statement (still one statement, no split query; R-413-11 and the #413 register rule) and to the get-by-id and write answers. EP-07's filter uses the same expression.

### Tables

**`categories`** (`Category`, `internal sealed`, `ITenantScoped`)

| Member | Column | Notes |
| --- | --- | --- |
| `Guid Id` | `id uuid` PK | v7, `ValueGeneratedNever` |
| `TenantId TenantId` | `tenant_id uuid not null` | factory only |
| `[Sensitive] string Name` (private set) | `name varchar(80) not null` | as typed after trimming (A1) |
| `[Sensitive] string NameKey` (read-only, generated; the same personal data as `Name`, G3 M460-05 (a)) | `name_key text not null` | `GENERATED ALWAYS AS (lower(normalize(name, NFC) COLLATE "pg_c_utf8")) STORED`; EF `HasComputedColumnSql(..., stored: true)` |
| `Instant CreatedAt` | `created_at timestamptz not null` | |

- `ux_categories_tenant_name_key (tenant_id, name_key)` unique, plus `ak_categories_tenant_id (tenant_id, id)`.
- `ck_categories_name`: `char_length(name) BETWEEN 1 AND 80`.
- Methods: `static Create(TenantId, CategoryName, Instant)` and `void Rename(CategoryName)`.

**`subcategories`** (`Subcategory`, same shape, `[Sensitive]` on both `Name` and `NameKey`, plus `Guid CategoryId { get; private set; }` → `category_id uuid not null`)

- `fk_subcategories_category`: `(tenant_id, category_id)` → `categories (tenant_id, id)`, `NO ACTION`.
- `ux_subcategories_tenant_category_name_key (tenant_id, category_id, name_key)` unique. It also serves the per-category count and the foreign key's child lookup.
- `ak_subcategories_tenant_id (tenant_id, id)`.
- `ck_subcategories_name`, as above.
- Methods: `static Create(TenantId, Guid categoryId, CategoryName, Instant)`, `void Rename(CategoryName)`, `void MoveTo(Guid categoryId)`.

**`category_books`** (`CategoryBook`, the `AccountBook` shape): one row per space, holding the space's category lock and the offer state (A13).

| Member | Column | Notes |
| --- | --- | --- |
| `Guid Id` | `id uuid` PK | the starter-set audit subject |
| `TenantId TenantId` | `tenant_id uuid not null` | `ux_category_books_tenant` unique |
| `long LockVersion` | `lock_version bigint not null` | written only by `CategoryBookLock` |
| `StarterOffer StarterOffer` (private set) | `starter_offer varchar(16) not null` | `pending`, `accepted`, `declined`, `withdrawn` (`ck_category_books_starter_offer`) |
| `Instant CreatedAt` | `created_at timestamptz not null` | |

- **Offer rule (A13):**
  - A missing row means `pending`. Every category or sub-category create ensures the row exists first, so a space with no row has never held a category.
  - The first successful create of a category moves `pending` to `withdrawn`. S1 ships this transition, so S3 needs no back-fill.
  - Accept moves the state to `accepted` and decline moves it to `declined`; both arrive in S3.
  - The offer is shown when the state is `pending` and the space holds no category.
- Methods: `Open(TenantId, Instant)`, `void Withdraw()` (only from `pending`), and, in S3, `void Accept()` and `void Decline()`.

**`category_favourites`** (S4; `CategoryFavourite`, `ITenantScoped`)

| Column | Notes |
| --- | --- |
| `id uuid` PK, `tenant_id uuid not null` | |
| `person_id uuid not null` | `PersonId` with `PersonIdValueConverter` (ADR-0028); `ck_category_favourites_person` not the empty uuid. `IdentityColumnRule` allows the column name. |
| `category_id uuid null`, `subcategory_id uuid null` | `ck_category_favourites_target`: `num_nonnulls(category_id, subcategory_id) = 1` |
| `created_at timestamptz not null` | |

- Foreign keys: `fk_category_favourites_category` `(tenant_id, category_id)` → `categories` and `fk_category_favourites_subcategory` `(tenant_id, subcategory_id)` → `subcategories`, both `NO ACTION`.
- Unique keys: `ux_category_favourites_category (tenant_id, person_id, category_id) WHERE category_id IS NOT NULL` and `ux_category_favourites_subcategory (tenant_id, person_id, subcategory_id) WHERE subcategory_id IS NOT NULL`.
- Child-lookup indexes: `ix_category_favourites_tenant_category (tenant_id, category_id)` and `ix_category_favourites_tenant_subcategory (tenant_id, subcategory_id)`.
- No account or transaction link. A favourite is per person within one space, so another space's marks are never in reach (Story 8).

**`transactions` (changed)**

- New columns: `Guid? CategoryId { get; private set; }` and `Guid? SubcategoryId { get; private set; }`.
- Foreign keys: `fk_transactions_category` `(tenant_id, category_id)` → `categories (tenant_id, id)` and `fk_transactions_subcategory` `(tenant_id, subcategory_id)` → `subcategories (tenant_id, id)`, both `NO ACTION`. Under `MATCH SIMPLE` a `NULL` id skips the check.
- Checks:
  - `ck_transactions_category_choice` (above).
  - `ck_transactions_adjustment_category`: `kind = '<Ordinary>' OR (category_id IS NULL AND subcategory_id IS NULL)`, built from the `TransactionKindConverter` constants (DP-2).
- Indexes: `ix_transactions_tenant_category (tenant_id, category_id) INCLUDE (deleted_at)` and `ix_transactions_tenant_subcategory (tenant_id, subcategory_id) INCLUDE (deleted_at)`. They serve the counts as index-only scans, the bulk clears, and the child lookups.
- Domain changes:
  - `Record` and `Edit` gain a `CategoryChoice choice` parameter; `RecordAdjustment` and `EditAdjustment` do not.
  - `SameAs` gains the requested stored pair (`Guid? categoryId, Guid? subcategoryId`) and compares it with the row's two columns. A change of choice alone is therefore a real edit (behaviour change 2).
  - Existing rows read as uncategorised (behaviour change 6).
- Value type `CategoryChoice` (`readonly record struct`, pure): `None`, `CategoryOnly(Guid category)` and `WithSubcategory(Guid category, Guid subcategory)`, with `StoredCategoryId` and `StoredSubcategoryId` returning the column values above.

### Names, uniqueness and folding (A1, D8)

`Domain/CategoryName` (`readonly record struct`) follows the `AccountName` rules and order: `Trim()`, the UTF-16 length bound, then one scan over the input, 1 to 80 Unicode scalar values, no lone surrogate, no `UnicodeCategory.Control`. The scan takes the Unicode category of each **scalar** (`Rune.GetUnicodeCategory`, or `CharUnicodeInfo.GetUnicodeCategory(string, int)`), never of each UTF-16 unit (G3 M460-04 (a)). `Key` is computed only after every check has passed, so `Normalize` never sees invalid UTF-16 (M460-04 (c)). It adds four refusals, each `category_name_invalid`:
- **line and paragraph separators**: `UnicodeCategory.LineSeparator` (U+2028) and `UnicodeCategory.ParagraphSeparator` (U+2029). They are not `Control`, so without this refusal A1's "line breaks refused" would not hold for them (M460-04 (b)).
- **any `UnicodeCategory.Format` scalar, in or outside the BMP.** Format characters include every bidirectional control (U+061C, U+200E/F, U+202A–E, U+2066–9), every zero-width character (U+200B–D, U+2060, U+FEFF), the soft hyphen, the tag characters (U+E0001, U+E0020–E007F) and the other supplementary ones (U+1D173–1D17A, U+13430–1343F, U+1BCA0–1BCA3), which a per-unit check would miss. The emoji joiner U+200D is refused too, as D8 asks.
- **a name with no visible character** (G3 S460-01): after trimming, a name made only of combining marks (`NonSpacingMark`, `EnclosingMark`), variation selectors (U+FE00–FE0F, U+E0100–E01EF) and the fillers U+115F, U+1160, U+3164, U+FFA0 and U+2800. Look-alikes across scripts stay allowed (G3 R-460-HOUSEHOLD).
- **the reserved keys**: `Key` is `"uncategorised"` or `"uncategorized"` (DP-3, approved), compared on the key.

The stored name is exactly the trimmed input.

- **Server key:** `Key = Value.Normalize(NormalizationForm.FormC).ToLowerInvariant()`. NFC makes canonically equivalent forms (precomposed and decomposed "É") equal. The simple invariant lowercase mapping is one to one. NFC grows a string at most threefold, so a key stays under 1 KB in UTF-8, well below the btree entry limit.
- **Database key:** the generated `name_key` column computes the same function in Postgres: `normalize(…, NFC)` plus `lower` under the builtin `pg_c_utf8` collation, which uses simple Unicode case mapping independent of the OS locale.
- **Enforcement in both places:**
  - The handler pre-checks the key under the category-book lock and refuses with `category_name_in_use`.
  - The unique index is the authority. A `23505` on `ux_categories_tenant_name_key` or `ux_subcategories_tenant_category_name_key` maps to the same refusal (the `UniqueViolation.Is` pattern; the transaction then rolls back).
  - If the .NET and Postgres mappings ever disagree on a character, both outcomes are refusals; neither can store a duplicate.
- **Rename:** an exact ordinal match with the stored name is `category_unchanged`. A change of case only is allowed (the row's own key does not conflict with itself).
- **Sorting (D9):** the server sorts each level with `StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase)`, then by ordinal `Name`, then by `Id`. The order is stable and locale-neutral: "Électricité" sorts next to "Electricity", not after "z". The client keeps the server's order (S4 only lifts favourites to the front in the controls).

### Concurrency (NFR-103): one more lock class, ahead of the account book

| Class | What | Taken by |
| --- | --- | --- |
| **0 (new)** | the space's `category_books` row (`CategoryBookLock.TakeAsync`: an `UPDATE lock_version` through the tenant filter) | every category-side write: create, rename, move, delete at both levels, starter accept and decline, favourite mark and unmark |
| 1 | the account book | account create and delete; **category and sub-category deletes** |
| 2 | account rows, ascending id | transaction writes; account commands; **category and sub-category deletes take every account of the space** (`AccountLock.TakeAllInOrderAsync`: read the ids, sort them by ordinal `ToString("D")`, call `TakeAsync` on each one by one, never in one multi-row statement) |
| 2c (new) | category, sub-category and favourite rows | written (renamed, moved, inserted, deleted) only under class 0; `KEY SHARE` taken by the foreign-key checks of transaction writes |
| 3 to 5 | transaction rows, payee key, audit | as in #413 |

**Why nothing deadlocks and no limit is passed:**
1. **Limits.** Every create, move and starter accept counts after taking class 0, at READ COMMITTED. The count starts after the lock is granted, so it sees every write committed by earlier holders (#341's argument). Parallel creates of one name serialize the same way, so the second one is refused by the pre-check.
2. **Non-delete category writes** take class 0 and then class-2c rows only. They never wait for an account lock, and the only thing that holds class 0 is another category writer.
   - **Corrected after G3 (T460-07):** a move changes `subcategories.category_id`, a column of the non-partial unique index `ux_subcategories_tenant_category_name_key`. Postgres therefore takes `FOR UPDATE` on the row, not `FOR NO KEY UPDATE`. A rename very likely does the same through `name_key`, a column of `ux_categories_tenant_name_key` or `ux_subcategories_tenant_category_name_key`, and certainly does under the generated-column fallback. `FOR UPDATE` conflicts with the `KEY SHARE` that a transaction write's foreign-key check takes, so assignments and moves (or renames) of the same entry wait briefly on each other.
   - **Still no deadlock** (G3 re-walked the locks). A waiting move or rename holds only class 0 and its own class-2c row, and no transaction writer needs class 0. A waiting transaction writer holds its account and transaction rows, which no rename or move needs. `KEY SHARE` requesters are compatible with each other. The wait graph has no cycle.
   - So assign-versus-move (Story 4) may wait but never deadlocks. An assignment validated against the old parent either commits before the move (then it shows the new category) or reads after it (then it is refused).
3. **Deletes** take class 0, then 1 (first ensuring the account book exists, through `AccountBooks.EnsureAsync`, extracted from `CreateAccountHandler`), then every account in ascending order. Only then do they write transaction rows, favourites and category rows. While a delete holds every account and the account book:
   - no transaction write, purge or account command runs in the space;
   - no account can be created.

   So its bulk updates write only transaction rows whose accounts it holds, which keeps #413's invariant. No other writer holds a class-2c row it needs: every such writer needs class 0 or an account.
4. **Transaction writes** take class 2, then `KEY SHARE` on category rows. They never wait on class 0; their `KEY SHARE` can wait on a row that a rename or move holds `FOR UPDATE`, and that wait ends at the rename's or move's commit (rule 2). A delete waits for them, and they never wait for a delete partway through, so there is no cycle.
5. **Second guard:** the `NO ACTION` foreign keys. Under rule 3 a delete cannot meet a fresh reference. A `23503` there would be a defect: it propagates, and G5's "0 5xx" parallel rows would expose it. For transaction create and edit, a `23503` on `fk_transactions_category` or `fk_transactions_subcategory` maps to `category_unavailable`, as #413 maps the account key.

**Cost:** a delete blocks the space's transaction writes for the length of a few indexed statements. On Free a space has at most 2 accounts. G3 rates the Pro case.

### Delete semantics (D4, D13; A5)

- **Category delete** (`DeleteCategoryHandler`):
  1. Check the precondition and begin the transaction.
  2. `CategoryBookLock.TakeAsync`. If it locks 0 rows, the answer is `NotFound`.
  3. Pre-read that the category exists; if not, `NotFound`. This runs before any account lock.
  4. `AccountBooks.EnsureAsync`, then `AccountBookLock.TakeAsync` (it must lock 1 row), then `AccountLock.TakeAllInOrderAsync`.
  5. `CategoryRemoval.ClearCategoryAsync(c)` runs two `ExecuteUpdate`s:
     - `SET category_id = NULL WHERE category_id = @c`;
     - `SET subcategory_id = NULL WHERE subcategory_id IN (SELECT id FROM subcategories WHERE category_id = @c)`.

     These cover live, pending and expired rows, so an undo brings a transaction back uncategorised (Story 5). They do not touch `version` or `last_edited_by`, and write no audit record per transaction.
  6. In S4, `CategoryRemoval.DeleteFavouritesOfCategoryAsync(c)` deletes the category's marks and those of its sub-categories.
  7. `CategoryRemoval.DeleteSubcategoriesOfAsync(c)`, then `CategoryRemoval.DeleteCategoryAsync(c)` (it must delete 1 row).
  8. One audit record, `LedgerCategoryDelete`, with the category id as subject. Commit; the answer is 204.
- **Sub-category delete:** the same locks. `ClearSubcategoryAsync(s, parent)` runs `SET category_id = @parent, subcategory_id = NULL WHERE subcategory_id = @s`, so the transactions keep their category (D13). Then the sub-category's favourites (S4), then the sub-category row, then one `LedgerSubcategoryDelete` record.
- **Confirmation (A6):** the existing header `Decisya-Confirm: delete` (`LedgerHeaders`). It is checked after the id parse and before any query; a missing header is `ledger.confirmation_required`. The screen's dialog takes its count from the list's `transactionCount`.
- **Second delete:** the generic 404, with no audit record (Story 5).

### Per-person favourites (S4)

- **Mark:**
  1. Check the precondition and begin the transaction.
  2. Take class 0. If it locks 0 rows, `NotFound`.
  3. The entry must exist; if not, `NotFound`.
  4. If a mark already exists for `(caller.PersonId, entry)`, answer 204 with no write and no audit record (Story 8, "marking twice").
  5. Otherwise insert the mark. A `23505` on the partial unique index means no change.
  6. One `LedgerFavouriteMark` record with the entry id as subject; the actor column holds the caller. Commit.
- **Unmark** is the mirror: a missing mark answers 204 with no audit record.
- The person always comes from `ICurrentCaller.PersonId`, never from the request.
- Rename and move keep the mark, because it references the id (D11). A delete removes it (above).

## Q4 – Public surface

### Contracts (`Decisya.Modules.Ledger.Contracts`; the wire changes are additive, except the transaction edit; every C# caller is in this solution)

**S1:**

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// Create or rename a category or a sub-category. Name: 1 to 80 characters after trimming (A1, D8).
public sealed record CategoryNameRequest([property: Sensitive] string Name);

/// Move a sub-category. CategoryId: the target category, canonical "D" uuid text.
public sealed record MoveSubcategoryRequest(string CategoryId);

/// Used and limit at one level. Limit: never null before EP-03 (null = no shown limit).
public sealed record CategoryUsageDto(int Used, int? Limit);

/// TransactionCount: live transactions holding this sub-category.
public sealed record SubcategoryDto(Guid Id, Guid CategoryId, [property: Sensitive] string Name, int TransactionCount);

/// TransactionCount: live transactions whose effective category is this one (category only or through a
/// sub-category). Subcategories sorted as the note's "Sorting" rule.
public sealed record CategoryDto(
    Guid Id, [property: Sensitive] string Name, int TransactionCount,
    IReadOnlyList<SubcategoryDto> Subcategories, CategoryUsageDto SubcategoryUsage);

/// GET /api/ledger/categories: both levels sorted, and the space's usage.
public sealed record CategoryListResponse(IReadOnlyList<CategoryDto> Categories, CategoryUsageDto Usage);
```

- **Transaction records (S1):**
  - `CreateTransactionRequest` gains `string? CategoryId = null, string? SubcategoryId = null` after `Note`. Optional, so an old client still creates an uncategorised transaction.
  - `EditTransactionRequest` gains `string? CategoryId, string? SubcategoryId` after `Note`, **required and nullable**, as `Note` is. A missing member is `body_invalid`, so an old client can never silently remove a choice. This is the one wire-breaking change; S1 updates the only client.
  - `TransactionDto` gains `Guid? CategoryId, Guid? SubcategoryId`, **appended** after `Version`. `CategoryId` is the effective category.
  - `TransactionListItemDto` gains the same two members, appended after `BalanceAfter`.
- **Request validation at the endpoint (400, no query):**
  - each id is `null` or canonical `"D"`, non-empty, else `body_invalid`;
  - a `subcategoryId` without a `categoryId` is `body_invalid`;
  - an array or any other JSON type is `body_invalid` through the converter.
- **`LedgerErrorCodes`** grows from 29 to 37 constants:

```csharp
public const string CategoryNameInvalid = "ledger.category_name_invalid";       // 400
public const string CategoryNameInUse = "ledger.category_name_in_use";         // 409
public const string CategoryLimitReached = "ledger.category_limit_reached";     // 409, body "limit"
public const string SubcategoryLimitReached = "ledger.subcategory_limit_reached"; // 409, body "limit"
public const string CategoryUnchanged = "ledger.category_unchanged";           // 409: same name, or move to its own category
public const string CategoryUnavailable = "ledger.category_unavailable";       // 409: a transaction's choice is unknown,
    // deleted, another space's, or a sub-category of another category - one code and one body for all (Story 3)
// S3:
public const string StarterSetUnavailable = "ledger.starter_set_unavailable";  // 409: the offer is not pending
public const string LanguageInvalid = "ledger.language_invalid";               // 400
```

- **S3:**
  - `public sealed record AcceptStarterSetRequest(string Language);`
  - `public static class StarterSetLanguages { public const string English = "en", German = "de", French = "fr"; }`
  - `CategoryListResponse` gains an appended `bool StarterSetOffered`.
- **S4:** `CategoryDto` and `SubcategoryDto` gain an appended `bool Favourite`, which is the caller's own mark.
- **Wolverine messages: none.** No cross-module reaction is needed: the offer state is derived inside Ledger, so Tenancy sends no event at space creation. The handlers stay plain internal classes (ADR-0024's first-handler prerequisites stay untriggered).
- **`Entitlements.Contracts` and `Tenancy.Contracts`:** unchanged.

### `Audit.Contracts` (ADR-0013 amendment 1 point 2: a reviewed change to the closed set)

- Each of these actions is in `IsLedgerAction` (a subject is required, no feature key, ambient tenant).
- The stored values follow the `ledger.<entity>.<verb>` form.
- The record holds ids only: no name, no language, no count (A8, NFR-104).

| Code | Name | Stored | Subject | Slice |
| --- | --- | --- | --- | --- |
| 15 | `LedgerCategoryCreate` | `ledger.category.create` | category id | S1 |
| 16 | `LedgerCategoryRename` | `ledger.category.rename` | category id | S1 |
| 17 | `LedgerCategoryDelete` | `ledger.category.delete` | category id | S1 |
| 18 | `LedgerSubcategoryCreate` | `ledger.subcategory.create` | sub-category id | S1 |
| 19 | `LedgerSubcategoryRename` | `ledger.subcategory.rename` | sub-category id | S1 |
| 20 | `LedgerSubcategoryMove` | `ledger.subcategory.move` | sub-category id (no category id) | S1 |
| 21 | `LedgerSubcategoryDelete` | `ledger.subcategory.delete` | sub-category id | S1 |
| next | `LedgerStarterSetAccept` | `ledger.starter_set.accept` | category book id | S3 |
| next | `LedgerStarterSetDecline` | `ledger.starter_set.decline` | category book id | S3 |
| next | `LedgerFavouriteMark` | `ledger.favourite.mark` | category or sub-category id | S4 |
| next | `LedgerFavouriteUnmark` | `ledger.favourite.unmark` | category or sub-category id | S4 |

S3 and S4 take the next free codes in merge order. Their names and stored values are fixed here. Assigning or removing a choice on a transaction writes the existing `ledger.transaction.create` or `ledger.transaction.update` record (A4). Bulk clears and moves write no record per transaction (A5).

### API (`/api/ledger`, in the existing group: entitlement `ledger.transactions`, `no-store`, the #341 404 and problem rules, ids parsed with `Guid.TryParseExact("D")`, body limit 4 KiB, `LedgerJson.Options`)

| Operation | Route | Who | Body / header | Success | Refusals |
| --- | --- | --- | --- | --- | --- |
| `Ledger_ListCategories` | `GET /categories` | owner, member | none | 200 `CategoryListResponse` | 403 |
| `Ledger_GetCategory` | `GET /categories/{categoryId}` | owner, member | none | 200 `CategoryDto` | 403; 404 |
| `Ledger_CreateCategory` | `POST /categories` | owner, member | `CategoryNameRequest` | 201 `CategoryDto`, `Location: /api/ledger/categories/{id}` | 400 `body_invalid`, `category_name_invalid`; 403; 409 `category_name_in_use`, `category_limit_reached` |
| `Ledger_RenameCategory` | `PUT /categories/{categoryId}/name` | **owner** | `CategoryNameRequest` | 200 `CategoryDto` | 400; 403; 404; 409 `category_name_in_use`, `category_unchanged` |
| `Ledger_DeleteCategory` | `DELETE /categories/{categoryId}` | **owner** | `Decisya-Confirm: delete` | 204 | 400 `confirmation_required`; 403; 404 |
| `Ledger_CreateSubcategory` | `POST /categories/{categoryId}/subcategories` | owner, member | `CategoryNameRequest` | 201 `SubcategoryDto`, `Location` of the parent | 400; 403; 404 (parent); 409 `category_name_in_use`, `subcategory_limit_reached` |
| `Ledger_RenameSubcategory` | `PUT /subcategories/{subcategoryId}/name` | **owner** | `CategoryNameRequest` | 200 `SubcategoryDto` | 400; 403; 404; 409 as rename |
| `Ledger_MoveSubcategory` | `PUT /subcategories/{subcategoryId}/category` | **owner** | `MoveSubcategoryRequest` | 200 `SubcategoryDto` | 400; 403; 404 (sub-category or target: missing, deleted, another space's); 409 `category_unchanged`, `category_name_in_use`, `subcategory_limit_reached` |
| `Ledger_DeleteSubcategory` | `DELETE /subcategories/{subcategoryId}` | **owner** | `Decisya-Confirm: delete` | 204 | 400; 403; 404 |
| S3 `Ledger_AcceptStarterSet` | `POST /category-starter-set/accept` | **owner** | `AcceptStarterSetRequest` | 200 `CategoryListResponse` | 400 `language_invalid`; 403; 409 `starter_set_unavailable`, `category_limit_reached` |
| S3 `Ledger_DeclineStarterSet` | `POST /category-starter-set/decline` | **owner** | none | 204 | 403; 409 `starter_set_unavailable` |
| S4 `Ledger_MarkCategoryFavourite` / `Ledger_UnmarkCategoryFavourite` | `PUT` / `DELETE /categories/{categoryId}/favourite` | owner, member | none (no confirmation: a mark is the caller's own, not shared data) | 204 | 403; 404 |
| S4 `Ledger_MarkSubcategoryFavourite` / `Ledger_UnmarkSubcategoryFavourite` | `PUT` / `DELETE /subcategories/{subcategoryId}/favourite` | owner, member | none | 204 | 403; 404 |

- **Policies and metadata:**
  - Owner-only routes carry `Ledger.Owner` (A9, D6: owner answers the offer).
  - Create, list, get and favourite routes do not; the membership gate and the `Tenant` precondition stay.
  - Every write carries a `LedgerOperationMetadata`.
  - The routes are mapped by a new `Endpoints/CategoryEndpoints.Map(RouteGroupBuilder)`, called from `LedgerEndpoints.Map`.
  - The endpoint count goes from 16 to 25 in S1, 27 in S3 and 31 in S4.
- **Transaction routes:** unchanged paths. Create and edit can now answer 409 `category_unavailable`.
  - **Create and edit handler order (S1):** after the account lock, the purge, the load and the currency check, and before the range check, `CategoryChoiceResolver.ResolveAsync(db, categoryId, subcategoryId, ct)` resolves the choice through the tenant filter:
    - no ids: `None`;
    - a category only: the category must exist, else `CategoryUnavailable`;
    - a category and a sub-category: the sub-category must exist and its `CategoryId` must equal the given category, else `CategoryUnavailable`.
  - Then `SameAs` with the stored pair, the payee, `Record`/`Edit`, save, and a `23503` on the two new keys mapping to `CategoryUnavailable`.
  - Undo, delete, extension and balance adjustments: no change (an undo restores the stored columns).
- **Problem bodies:** a 400 or 409 carries `code`, and the two limit refusals also carry `limit` (5; on Free the message names it, NFR-89's exception). A 403 or 404 carries neither. No body holds a name, id or count.
- **Antiforgery:** every non-GET is covered by the BFF by construction. G5 proves one `POST`, one `PUT`, one `DELETE` and (S3) the accept, through `Decisya.Bff.Tests`.
- **OpenAPI:** `ledger.json` gains the operations, the schemas (`additionalProperties: false`), the new codes in `ProblemDetails.code.enum`, the confirmation header on both deletes, the nullable uuid members on the transaction schemas (`categoryId`/`subcategoryId` required-nullable on the edit, optional on the create) and, in S3, the `language` enum `["en","de","fr"]`. `LedgerOpenApi` adds the fix-ups. The generated document must deep-equal the file (R-L20).

### `LedgerModule` (public)

- New constants: `CategoriesTable = "categories"`, `SubcategoriesTable = "subcategories"`, `CategoryBooksTable = "category_books"` and, in S4, `CategoryFavouritesTable = "category_favourites"`.
- The `DatabaseRole` doc reads "DELETE on accounts, transactions, categories, subcategories (and category_favourites from S4) only".
- `AddLedgerModule` keeps its signature and adds scoped registrations of the new handlers and `CategoryQueries`.
- The exported types stay exactly three (R-L9).
- No configuration is read (R-L6).

### Grants (`MigrationRunner.LedgerTableGrants`)

- S1 adds `new TableGrant(LedgerModule.CategoriesTable, "DELETE")` and `new TableGrant(LedgerModule.SubcategoriesTable, "DELETE")`.
- S4 adds the favourites table.
- `category_books` and `payees` get no `DELETE`.
- The product owner updates the wording of NFR-84 and NFR-91 (behaviour change 5).

### Telemetry (NFR-87, NFR-104)

- Operations: `category_list`, `category_get`, `category_create`, `category_rename`, `category_delete`, `subcategory_create`, `subcategory_rename`, `subcategory_move`, `subcategory_delete`; in S3 `starter_set_accept` and `starter_set_decline`; in S4 `favourite_mark` and `favourite_unmark`.
- New reasons: `name_in_use`, `limit_reached`, `category_unchanged`, `category_unavailable`, `starter_set_unavailable`.
- A span per operation, tagged with tenant and result only.
- A success logs the subject id only.
- No metric attribute holds an id, a name, a language or a count.

### Public surface and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| 9 (S1), 2 (S3), 4 (S4) new operations, their records and 8 codes | additive | S2 to S4 screens; EP-07, EP-11 and EP-05 later |
| `PUT /transactions/{id}` | **wire-breaking:** `categoryId` and `subcategoryId` are required (nullable) | the SPA's `editTransaction` (S1 updates it); no other client exists |
| `POST /transactions`, `TransactionDto`, `TransactionListItemDto` | additive members; an edit that changes only the choice is no longer `transaction_unchanged` | `ledger.json` readers (behaviour change 2); #417 screen (S1 pass-through) |
| `transactions` table | two new nullable columns, two keys, two checks, two indexes | nothing outside the module |
| `AuditAction` 15 to 25 | additive; checks widened | the audit reader (later) |
| `decisya_ledger` | `DELETE` on 2 (S1) and then 3 (S4) more tables | G3; NFR-84 and NFR-91 |
| `CreateAccountHandler` | internal refactor: `EnsureBookAsync` moves to `AccountBooks.EnsureAsync` | nothing outside the module |
| Positional records (`TransactionDto`, `TransactionListItemDto`, `CategoryListResponse`, `CategoryDto`, `SubcategoryDto`) | source-breaking where members are appended | mappers and tests in this solution (G4 fix-up) |

Everything else stays internal: handlers, locks, `CategoryRemoval`, `CategoryChoiceResolver`, the domain types and `StarterSet`.

## Starter set (S3, A13, A14)

- `Domain/StarterSet` (`internal static`) holds the 4 × 3 names of Story 6's table for `en`, `de` and `fr` as constants. Unit tests check each name against `CategoryName` and check that the keys are unique within each level.
- **`AcceptStarterSetHandler`:**
  1. Check the precondition; validate the language (400 before any query); begin the transaction.
  2. `CategoryBooks.EnsureAsync`, then `CategoryBookLock.TakeAsync`, then load the book tracked.
  3. If the state is not `pending`, or the space holds any category, refuse with `starter_set_unavailable`.
  4. If the categories used plus 4 would pass the limit, refuse with `category_limit_reached`. This cannot happen on Free, since the space is empty.
  5. Insert the 4 categories and 12 sub-categories. `book.Accept()`.
  6. One audit record; commit. The answer is the list.
- **`DeclineStarterSetHandler`:** the same locks; `book.Decline()`; one audit record.
- **All or nothing:** one database transaction. Parallel accepts and creates serialize on class 0, so the result is either the whole set or none of it (Story 6).
- No favourite is set, and no transaction changes.

## Decisions

- **D1 Two tables (`categories`, `subcategories`); the transaction stores `category_id` only for a category-only choice and `subcategory_id` only for a choice with a sub-category; the category is derived from the sub-category's parent.** A move writes one row. No ADR.
- **D2 Composite `(tenant_id, …)` foreign keys, all `NO ACTION`.** The #393 "never cascading" rule is kept; deletes clear references explicitly under the locks. No ADR.
- **D3 Uniqueness on a key that is NFC plus simple lowercase:** a server pre-check plus a Postgres generated column and unique index, under the `pg_c_utf8` collation; format characters (checked per scalar), U+2028/U+2029, names with no visible character and the two reserved names are refused. No ADR (Postgres only, ADR-0007).
- **D4 A new lock class 0 (`category_books`) ahead of the account book; deletes also take the account book and every account in ascending order.** This extends #413 D3. No ADR.
- **D5 Limits are Ledger constants through one check class; EP-03 lifts them with one Pro feature key through `Entitlements.Contracts`; no numeric plan value.** No ADR (the EP-02#5 mechanism unchanged; see Q2).
- **D6 The offer state lives on the category book; a missing row means pending; the first create withdraws the offer (S1).** No Wolverine message. No ADR.
- **D7 Favourites are per person, through `person_id` (ADR-0028), tenant-scoped, under class 0, idempotent.** No ADR.
- **D8 Eleven audit actions under amendment 1's ledger rules, ids only.** No ADR (amendment 1 point 2).
- **D9 The transaction edit requires the two choice members (nullable); create leaves them optional.** No ADR.
- **D10 Sorting with invariant culture, ignoring case, in the server.** No ADR.

**No ADR is needed:** no earlier ADR or invariant changes. Invariant 1 holds (every new entity is `ITenantScoped` with a `tenant_id`-leading index), and so do ADR-0005 (Contracts only), ADR-0013 and ADR-0028.

## Decision points for Marco

| DP | Question | Recommendation | Risks |
| --- | --- | --- | --- |
| DP-1 | The split (Q1) | #460 keeps S1. New issues for S2 (screens), S3 (starter set) and S4 (favourites), in that order. Marco edits #460's title and Done-when. | A demo only after S2. Four pipelines. Favourites leave #460 although D10 put them "in scope of #460". The alternative (S1 and S2 in one PR) gives an earlier demo but risks a review loop. |
| DP-2 | Can a balance adjustment (#394) carry a category? G1 is silent. | **No.** The check `ck_transactions_adjustment_category` and the unchanged adjustment routes enforce it. It mirrors A16 (an adjustment has no payee or note). | Someone who wants to sort an adjustment cannot. Lifting the rule later is additive (drop the check, add members to the adjustment request). |
| DP-3 | D8 refuses the name "Uncategorised". Should "Uncategorized" (US spelling) be refused too? | **Yes,** same meaning, one more reserved key. | Almost none. A person who wants that literal label cannot have it. |

**Marco's answers (2026-12-27, verbatim: "approve DP-1, DP-2 and DP-3 as recommended"):**
- **DP-1:** #460 keeps S1. S2 (screens), S3 (starter set) and S4 (favourites) become new issues, in that order.
- **DP-2:** a balance adjustment carries no category (`ck_transactions_adjustment_category`; the adjustment routes are unchanged).
- **DP-3:** "Uncategorized" is refused too; the reserved keys are `uncategorised` and `uncategorized`.

## Architecture-test rules to add

Owner: G5 test-engineer, unless marked "G4 fix-up". Every new custom rule gets a red fixture and a green one, and is proven red first.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-460-1 | **Bulk sites** (R-413-1 extended, G4 fix-up). Ledger `ExecuteUpdate(Async)` sites are exactly `AccountBookLock.TakeAsync`, `AccountLock.TakeAsync`, `CategoryBookLock.TakeAsync`, `CategoryRemoval.ClearCategoryAsync` and `CategoryRemoval.ClearSubcategoryAsync`. `ExecuteDelete(Async)` sites are exactly `ExpiredTransactionPurge.RunAsync` and the `CategoryRemoval.Delete*Async` methods. | Ledger | `BulkStatementCallSiteRuleTests` |
| R-460-2 | **Lock discipline.** `CategoryBookLock.TakeAsync` is referenced by exactly the category-side write handlers (7 in S1, plus 2 in S3, plus 1 in S4). `AccountLock.TakeAllInOrderAsync` and every `CategoryRemoval` member are referenced by exactly `DeleteCategoryHandler` and `DeleteSubcategoryHandler`. `ExpiredTransactionPurge.RunAsync` keeps its nine referencing handlers (R-413-2 unchanged). A unit test checks that `TakeAllInOrderAsync`'s order equals ordinal `ToString("D")` order. | Ledger | `LedgerLockRuleTests` |
| R-460-3 | `ExplicitTransactionRule.AllowedTypes` gains the category-side write handlers. `CategoryQueries` opens no transaction (G4 fix-up). | Ledger | existing |
| R-460-4 | **Model** (R-413-4 extended). The entities are exactly the existing four plus `Category`, `Subcategory`, `CategoryBook` (and `CategoryFavourite` from S4), all `ITenantScoped`, schema `ledger`. Every index starts with `tenant_id`. The named keys, indexes and checks exist. Every new foreign key is composite on `tenant_id` and `NO ACTION` (`AccountCascadeRule` extended). `name_key` is a stored generated column. `HasPendingModelChanges()` is false. | Ledger | `LedgerModelTests`, `AccountCascadeRuleTests` |
| R-460-5 | **Public surface** (R-413-5, G4 fix-up). Ledger.Contracts exports exactly the existing types plus the records of this note for the slice. `LedgerErrorCodes` holds exactly 35 constants (S1), then 37 (S3). `LedgerModule` gains exactly the table constants. The exported module types are still three. | Ledger | `LedgerOpeningDateRulesTests`, `LedgerModuleBoundaryTests` |
| R-460-6 | **Endpoint metadata** (R-413-7, G4 fix-up). 25, 27 and 31 ledger endpoints by slice. The owner-only routes carry `Ledger.Owner`; create, get, list and favourites do not. Every write carries a `LedgerOperationMetadata`. None carries `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`. | Api | `EntitlementMarkerTests` |
| R-460-7 | **Cross-tenant and boundaries** (R-413-8, NFR-86). No new Ledger type carries `[AllowCrossTenant]`, uses a `CrossTenantQueryRule` bypass, or is a hosted service. Ledger references no implementation project of Entitlements, Tenancy or Audit. No Wolverine handler or message type is added. | Ledger | `LedgerModuleBoundaryTests`, existing NetArchTest module rules |
| R-460-8 | **Role privileges** (R-413-9). `DELETE` succeeds on the listed tables, and on `category_books`, `payees` and `account_books` it fails with 42501. `role_table_grants` match exactly. | migrator | `MigrationRunnerIntegrationTests` |
| R-460-9 | **Audit** (R-413-10). The action and subject code checks list the new codes. The writer's shape and ambient matrix cover them. R-L21's family scan covers them. | Audit | `AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` |
| R-460-10 | **Contract** (R-413-11). The generated document deep-equals `ledger.json`, and the SPA lock equals its hash. | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-460-11 | **Limits.** By reflection, `CategoryLimits` holds exactly `CategoriesPerSpace = 5` and `SubcategoriesPerCategory = 5`. Only `CategoryLimitCheck` references them. R-L6 holds (no configuration, options or environment in Ledger). No `FeatureKeys` member is referenced by any category type before EP-03. | Ledger | `LedgerModuleBoundaryTests` |
| R-460-12 | **Name key parity** (Integration). Over a fixed corpus (ASCII and Latin-1 case pairs, NFD and NFC pairs, Greek, Cyrillic, Turkish dotted and dotless i, German ß), `CategoryName.Key` equals the stored `name_key` read back as the owner role. Every format character in the Story 1 list, one of each supplementary `Cf` range above, U+2028, U+2029 and each kind of name with no visible character (S460-01) are refused by `CategoryName`. | Ledger | `CategoryNameKeyParityTests` (new) |
| R-460-13 | **Personal data** (R-413-16). `[Sensitive]` is on every category and sub-category `Name` (entity, request, DTO) and on both entities' `NameKey`. `PersonalDataLogRule` covers the new types. `LedgerLog` takes no name. | Ledger | `PersonalDataLogRuleTests`, `LedgerTelemetryTests` |
| R-460-14 | **Requests** (R-413-13 extended). No new `*Request` has a member named `id`, `tenantId`, `personId`, `userId`, `favourite`, `limit` or `transactionCount`. Only `CreateTransactionRequest` and `EditTransactionRequest` carry `CategoryId` and `SubcategoryId`. The existing ban on a member named `category` stays (the new members are `categoryId` and `subcategoryId`). | Ledger | `LedgerModuleBoundaryTests` |
| R-460-15 | **Person id readers, S4** (R-413-12 extended). `ICurrentCaller.get_PersonId` is referenced in Ledger by exactly the four #413 types, plus `SetFavouriteHandler` and `CategoryQueries` (for the caller's own `Favourite` flag; never returned, logged or stored except as `category_favourites.person_id`). | Ledger | `LedgerActorViewTests` |

**G5 behaviour tests, beyond the rules:**
- every G1 scenario at the level G1's mapping table names;
- NFR-103's parallel matrices (20 rounds, fresh spaces, 0 5xx, 0 `40P01`): creates at both levels from 0, 4 and 5; moves with creates; deletes with assignments, creates, moves and marks; starter accepts with creates; marks;
  - **rename against assignments** (G3 M460-03 (b)): a category rename racing 16 transaction creates or edits that assign that category;
  - **move against assignments** (G3 M460-03 (b)): a sub-category move racing 16 transaction creates or edits that assign that sub-category; no transaction ends with a pair that disagrees with the sub-category's parent;
- the D7 seeded space;
- the "a choice deleted while the form is open" API case (409 `category_unavailable`, nothing stored);
- an undo after a category delete, which returns the transaction uncategorised;
- an expired, unpurged row cleared by a delete;
- the two-tenant matrix of Story 7, with identical 404 bodies;
- NFR-104 canaries over audit, logs, spans, metrics, problem bodies and URLs, for successes and refusals;
- the fault matrix (an audit append that fails, a failing bulk statement): nothing half done.

## Existing tests that change

- G4 fix-up:
  - every positional construction of `TransactionDto`, `TransactionListItemDto`, `CreateTransactionRequest` and `EditTransactionRequest` in Ledger, Api and Contract tests;
  - `LedgerHarness` (new registrations);
  - the R-413-1, -3, -5 and -7 lists;
  - `CreateAccountHandler` tests that reach `EnsureBookAsync` (now `AccountBooks.EnsureAsync`; same behaviour).
- `EditTransaction` tests: every edit body carries `categoryId` and `subcategoryId`. "Unchanged" cases gain a variant where only the choice changes.
- `LedgerSchemaIntegrationTests`, the model tests, the migrator grant tests, the Audit model and writer tests, and `LedgerOpenApiContractTests`.
- SPA (frontend-dev): `ledger-contract.test.ts` key lists, `ledger.test.ts` parsers, `e2e/transaction-stubs.ts`. The existing transactions E2E must stay green unchanged in behaviour.

## G4 order by lane (S1)

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | Contracts; Domain (`Category`, `Subcategory`, `CategoryBook`, `CategoryName`, `CategoryChoice`, `CategoryLimits`, `CategoryLimitCheck`, `StarterOffer`; `LedgerTransaction` changes); Application (the 7 handlers, `CategoryQueries`, `CategoryMapper`, `CategoryOrder`, `CategoryBookLock`, `CategoryBooks`, `AccountBooks`, `AccountLock.TakeAllInOrderAsync`, `CategoryRemoval`, `CategoryChoiceResolver`, and the changes to the transaction handlers, queries and mapper); `LedgerDbContext`; `CategoryEndpoints`; `LedgerModule`; Audit enum, converter, writer and checks; migrator grants; `LedgerOpenApi`; `ledger.json` written from this note |
| 2 | main session | `dotnet ef migrations add AddCategories` (Ledger) and `AddLedgerCategoryActions` (Audit), with their idempotent scripts (the #413 commands, both CLI and VS 2026 PMC, with the new names); `dotnet build -warnaserror`; the contract test |
| 3 | frontend-dev | `src/api/ledger.ts` (types, key lists, parsers for nullable uuid members; `editTransaction` sends the read choice back unchanged); the transactions edit model carries the two ids; the E2E stubs; `ledger-contract.test.ts` |
| 4 | main session | re-lock `ledger-contract.lock.json` |
| 5 | test-engineer (G4 fix-up), then G5 | the lists and constructors above, then R-460-1 to R-460-14 and the behaviour tests |

**Stop-and-report points for G4:**
- **The generated column.** The migration refuses `lower(normalize(name, NFC) COLLATE "pg_c_utf8")` because the collation is unknown, the expression is not immutable, or the database encoding is not UTF8. Pre-approved fallback, only if the reason is immutability: the server writes `name_key` from `CategoryName.Key`, and `ck_categories_name_key` / `ck_subcategories_name_key` assert `name_key = lower(normalize(name, NFC) COLLATE "pg_c_utf8")`. Any other cause: stop.
- **EF translation.** EF does not translate the `IN (subquery)` of `ClearCategoryAsync`, the register's `LEFT JOIN` in single-query mode, or the `COALESCE` projection without client evaluation. Never fall back to raw SQL or `IgnoreQueryFilters`.
- **A bulk statement without the `tenant_id` predicate,** or `TakeAllInOrderAsync` written as one multi-row statement.
- **The generator unable to express required-nullable members** on the edit schema.

## Notes for later gates

- **G1 / product owner:**
  - Record DP-2 and DP-3 once Marco answers.
  - Update NFR-84 and NFR-91 (the `DELETE` grants) and NFR-85 (members create categories; owner-only rename, move and delete).
  - Note the intake EP-06#2 drift (Q2).
  - Story 7 "reads either by its id" is served by `GET /categories/{id}` for a category. A sub-category has no by-id read; its by-id actions are rename, move, delete, assign and mark.
- **G3 threat model** (`docs/security/threat-models/460-ep-06-categories.md`), to rate:
  - **New free-text names (NFR-104):** bidirectional, zero-width and markup content (refused, or shown as text; S2 uses `isolatedText` and `<bdi>` per #417's rules). Names are `[Sensitive]` on every path.
  - **BOLA on 9 to 15 by-id routes:** the target of a move and the choice on a transaction must give the identical 404 or `category_unavailable` for another space's, a deleted or an unknown id. Composite keys make a cross-space reference impossible in the database.
  - **Owner versus member:** members create entries and choose them on transactions; owners rename, move, delete and answer the offer.
  - **Bulk writes to transaction rows outside the account handlers,** under the new lock path: the deadlock argument above, and the ability of an owner's delete to block the space's writes. Weigh the Pro case with many accounts and the list size at the 200 × 100 ceiling (EP-03).
  - **The `DELETE` grants** on `categories` and `subcategories` (and favourites in S4).
  - **Favourites as per-person data:** `person_id` is stored, never on the wire, and no endpoint returns another person's marks. Removing them when a person leaves or closes the account is EP-10's and EP-12's; tell them of the new table.
  - **The starter set:** owner only; all-or-nothing transaction.
  - **Audit records with ids only.**
  - **The limit refusal's `limit` number** (the NFR-89 exception).
  - **The `DELETE` routes for unmarking a favourite** carry no confirmation header, deliberately.
- **G5:** one interpretation to test, Story 4's "a category of space B, or one that was deleted": the move answers the generic 404, the same as for an unknown id.
- **G6:** check that no handler writes a transaction row outside `AccountLock` or `CategoryRemoval`, and that `CategoryRemoval` runs only after `TakeAllInOrderAsync`.
- **S2 (screens):** the register lines carry ids only. Names come from `GET /categories`, read in parallel with the register. A line whose id is missing from the list (deleted between the two reads) triggers one re-read of the list and is then shown as "Uncategorised". The page holds no limit constant: it shows `usage.limit`. Favourite ordering in the controls (S4) is a stable partition of the server's order.
- **S3:** D12. The German and French names get a native speaker's review before S3 merges.

## Out of scope

- Everything G1 lists.
- The EP-03 lift key, the ceilings and the "no limit shown" state.
- An index for EP-07's category filter beyond the two child-lookup indexes.
- A `GET` by id for a sub-category.
- Merging categories.
- Turning a sub-category into a category.
- Durable messaging.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #460 -->
