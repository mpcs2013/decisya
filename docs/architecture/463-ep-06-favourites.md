# Architecture note – favourites, per person, listed first (issue #463, EP-06 S4)

## Context

#463 is slice S4 of #460's split (#460 G2 DP-1). A person (owner or member) marks and unmarks categories and
sub-categories as **their own** favourites, on the Categories page and beside the controls of the add and edit
transaction forms. The forms then list favourites first. This note narrows the "Per-person favourites (S4)" parts of
`docs/architecture/460-ep-06-categories.md` and, where it says so, replaces them. Everything stays in the Ledger
module: no new module, project, package, Wolverine message, background job, BFF, realm, AppHost or CI change.

- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/463.md` (G0: full tier, host run, lanes);
  - `docs/requirements/463-ep-06-favourites.md` (G1 PASS: Stories 1 and 2, "Narrowed for this slice") and NFR-103 to
    NFR-106 in `docs/requirements/nfr.md`;
  - `docs/architecture/460-ep-06-categories.md` (S4 table, lock classes, delete semantics, audit table, R-460-*),
    `461-ep-06-categories-screens.md` (D2 re-read rules, D3 options, D5 messages, D6 focus, D8 E2E and axe, R-W41 to
    R-W47) and `462-ep-06-starter-set.md` (the 204 answer shape, R-462-*);
  - `docs/adr/README.md`, ADR-0005, ADR-0013 (amendment 1), ADR-0028.
- **Code read:**
  - Ledger: `CategoryEndpoints`, `CategoryQueries`, `CategoryMapper`, `CategoryCommands`, `CategoryRemoval`,
    `DeleteCategoryHandler`, `CreateSubcategoryHandler`, `RenameSubcategoryHandler`, `LedgerWriteReport`,
    `LedgerTelemetry` (constants), `ActorView`, `LedgerDbContext`, `LedgerModule` (constants), the
    `CategoryDto`/`SubcategoryDto` records, the category schemas of `openapi/ledger.json`.
  - Audit: `AuditAction` (codes 1 to 23). Migrator: `MigrationRunner.LedgerTableGrants`. `deploy/sql/**` file list.
  - Tests (pinned lists): `LedgerActorReaderRuleTests`, `LedgerLockRuleTests`, `LedgerCategoryRuleTests`,
    `BulkStatementCallSiteRuleTests`, `IdentityColumnRuleTests`, `EntitlementMarkerTests`, `HealthEndpointTests`,
    `PersonIdExposureTests`; the file list of `tests/Modules/Decisya.Modules.Ledger.Tests`.
  - SPA: `api/ledger.ts` (category part, `bodylessRequest`, `failureOf`), `transactions/CategoryFields.tsx`,
    `transactions/category-model.ts`, `transactions/transactions-boundary.test.ts` (scan set),
    `categories/CategoriesPage.tsx` and `CategoryList.tsx` (structure), `categories/messages.ts`,
    `audited-pages.test.ts` (state counts), the `src/shared/` file list.
  - `.claude/boundaries.json` (lanes), `docs/security/personal-data-catalogue.json` (member names).
- **Not run:** `gh issue view 463` (no shell). The scope comes from the brief, the manifest and G1.

**Result in one line:** one new table `ledger.category_favourites` (person id, tenant-scoped, two partial unique keys),
four bodiless `PUT`/`DELETE` operations answering 204, an appended `favourite` member on both entry DTOs (the caller's
own mark), two audit actions (codes 24 and 25), `DELETE` for the ledger role on the new table, one Ledger and one Audit
migration, a star toggle on the Categories page and beside both form controls, and favourites first in the two form
controls only. Verdict: **PASS-WITH-NOTES**. No decision point for Marco and no ADR.

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web<br/>shared/FavouriteToggle (new)<br/>categories/: CategoriesPage, CategoryList (+ toggles)<br/>transactions/: CategoryFields (+ toggles), category-model (favourites first)<br/>api/ledger.ts: + setFavourite, favourite in parsers"] -->|"PUT | DELETE /api/ledger/categories/{id}/favourite<br/>PUT | DELETE /api/ledger/subcategories/{id}/favourite<br/>(cookie, X-XSRF-TOKEN; no body; no Decisya-Confirm)"| bff
  bff["Decisya.Bff (no change)<br/>antiforgery on every non-safe verb"] -->|Bearer| api
  subgraph api["Decisya.Api"]
    oa["OpenApi/LedgerOpenApi (+4 operations; favourite on 2 schemas)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints/CategoryEndpoints (+4 routes, owner and member)"]
    h["Application: SetFavouriteHandler (new); CategoryQueries + caller's flag;<br/>CategoryRemoval + 2 favourite deletes; both delete handlers;<br/>rename and move handlers pass the caller"]
    dom["Domain: CategoryFavourite, FavouriteLevel (new)"]
  end
  lc["Ledger.Contracts: CategoryDto.Favourite, SubcategoryDto.Favourite; openapi/ledger.json"]
  sk["SharedKernel: ICurrentCaller.PersonId (read only), PersonId + PersonIdValueConverter"]
  ac["Audit.Contracts: AuditAction 24, 25"]
  mig["Migrator: DELETE on category_favourites"]
  pg[("postgres ledger: category_favourites (new)<br/>audit: audit_records (2 checks widened)")]
  ep --> h --> dom
  ep -. DTOs .-> lc
  h -- "caller.PersonId (2 types)" --> sk
  h -- "AppendAsync(entry, tx)" --> ac
  h --> pg
  mig -- owner --> pg
```

The container view is unchanged. `docs/architecture/` gains no container.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (`CategoryDto`, `SubcategoryDto`, `openapi/ledger.json`) | changed | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/CategoryFavourite.cs`, `Domain/FavouriteLevel.cs`; `Application/SetFavouriteHandler.cs`, `CategoryCommands.cs`, `CategoryQueries.cs`, `CategoryMapper.cs`, `CategoryRemoval.cs`, `DeleteCategoryHandler.cs`, `DeleteSubcategoryHandler.cs`, `RenameCategoryHandler.cs`, `RenameSubcategoryHandler.cs`, `MoveSubcategoryHandler.cs`, `CreateCategoryHandler.cs`, `CreateSubcategoryHandler.cs`, `LedgerTelemetry.cs`; `Infrastructure/LedgerDbContext.cs`; `Endpoints/CategoryEndpoints.cs`; `LedgerModule.cs`) | changed / new | backend-dev |
| `src/Modules/Audit/**` (enum, converter, `IsLedgerAction`, the two checks in `AuditDbContext`) | changed | backend-dev |
| `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (`LedgerTableGrants`) | changed | backend-dev |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` (fix-ups only if the generator needs them) | changed | backend-dev |
| Ledger migration `<ts>_AddCategoryFavourites`, Audit migration `<ts>_AddFavouriteActions`, and `deploy/sql/ledger/<ts>_AddCategoryFavourites.sql`, `deploy/sql/audit/<ts>_AddFavouriteActions.sql` | new, generated | **main session** (`dotnet ef`, the #460 and #462 commands with these names, CLI and VS 2026 PMC). backend-dev writes the model; lane agents run no `dotnet` command, so G0's "backend-dev: favourites table and migration" means the model, and the generated files are the main session's |
| `src/Decisya.Web/**` (`src/api/ledger.ts`, `src/shared/FavouriteToggle.tsx`, `src/shared/messages.ts`, `src/categories/**`, `src/transactions/**`, the stylesheet that holds the category rules, `e2e/**`, Vitest rules) | changed / new | frontend-dev |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | re-lock | **main session** |
| `tests/**` (Ledger and Audit module tests under `tests/Modules/`, `Decisya.ArchitectureTests`, `Decisya.Api.Tests`, `Decisya.Bff.Tests`, `Decisya.ContractTests`, `Decisya.Infrastructure.Migrator.Tests`) | changed / new | test-engineer (G4 fix-up, then G5). `tests/Modules/**` is outside backend-dev's lane (`tests/Decisya.Modules.*/**`, the #243 mismatch), so every test change goes to test-engineer |
| csproj files, `Directory.Packages.props`, `src/Decisya.Bff/**`, AppHost, `deploy/compose/**`, `.github/**`, `appsettings*.json` | **unchanged** | nobody |

**Packages: none.**

## Q1 – Storage of a mark (schema `ledger`)

**`category_favourites`** (`Domain/CategoryFavourite`, `internal sealed`, `ITenantScoped`), as #460 Q3 designed it:

| Member | Column | Notes |
| --- | --- | --- |
| `Guid Id` | `id uuid` PK | `Guid.CreateVersion7()`, `ValueGeneratedNever`; never on the wire |
| `TenantId TenantId` | `tenant_id uuid not null` | factory only (`TenantIdImmutabilityRule`) |
| `PersonId PersonId` | `person_id uuid not null` | `PersonIdValueConverter` (already in `ConfigureConventions`). The member name `PersonId` is in the personal-data catalogue (I-1a), so no catalogue change. `IdentityColumnRule` allows `person_id` |
| `Guid? CategoryId` | `category_id uuid null` | set for a category mark only |
| `Guid? SubcategoryId` | `subcategory_id uuid null` | set for a sub-category mark only |
| `Instant CreatedAt` | `created_at timestamptz not null` | never on the wire |

- **Checks:** `ck_category_favourites_target`: `num_nonnulls(category_id, subcategory_id) = 1` (two levels marked
  separately, D11; no mark of a category marks a sub-category). `ck_category_favourites_person`:
  `person_id <> '00000000-0000-0000-0000-000000000000'::uuid` (the `ck_transactions_actors` pattern).
- **Unique keys (the idempotency authority):**
  - `ux_category_favourites_category (tenant_id, person_id, category_id) WHERE category_id IS NOT NULL`;
  - `ux_category_favourites_subcategory (tenant_id, person_id, subcategory_id) WHERE subcategory_id IS NOT NULL`.

  At most one mark per person and entry, whatever the interleaving (NFR-105). They also serve the list's "is it the
  caller's" lookup.
- **Child-lookup indexes:** `ix_category_favourites_tenant_category (tenant_id, category_id)` and
  `ix_category_favourites_tenant_subcategory (tenant_id, subcategory_id)`. They serve the delete's bulk statements and
  the `NO ACTION` foreign-key checks when a category or sub-category row is deleted. Every index starts with
  `tenant_id` (CLAUDE.md schema convention).
- **Foreign keys:** `fk_category_favourites_category (tenant_id, category_id) → categories (tenant_id, id)` and
  `fk_category_favourites_subcategory (tenant_id, subcategory_id) → subcategories (tenant_id, id)`, both
  **`NO ACTION`**. Composite on `tenant_id`, so a mark can never reference another space's entry, even through raw
  SQL. Under `MATCH SIMPLE` the null column skips its check.
- **Domain:** `static CategoryFavourite ForCategory(TenantId, PersonId, Guid categoryId, Instant)` and
  `static CategoryFavourite ForSubcategory(TenantId, PersonId, Guid subcategoryId, Instant)`. Both throw
  `ArgumentException` on `default(PersonId)` (equality test only, never `Value`) and on `Guid.Empty`. No setter.
- `internal enum FavouriteLevel { Category = 1, Subcategory = 2 }` in `Domain/`.

**How a delete removes marks: in the handler, not by cascade (decision D2).** #460 D2 keeps every Ledger foreign key
`NO ACTION` (the #393 "never cascading" rule, `AccountCascadeRule`). `CategoryRemoval` gains two `ExecuteDelete`
methods, run under the locks the deletes already hold (class 0, 1, every account):
- `DeleteFavouritesOfCategoryAsync(db, categoryId, ct)`: deletes `WHERE category_id = @c`, then
  `WHERE subcategory_id IN (SELECT id FROM subcategories WHERE category_id = @c)`, both through the tenant filter. The
  subquery reads the sub-categories the category holds **at delete time**, so a sub-category moved in earlier loses its
  marks with its new parent.
- `DeleteFavouritesOfSubcategoryAsync(db, subcategoryId, ct)`: deletes `WHERE subcategory_id = @s`.

Order inside `DeleteCategoryHandler`: `ClearCategoryAsync` → `DeleteFavouritesOfCategoryAsync` →
`DeleteSubcategoriesOfAsync` → `DeleteCategoryAsync`. Inside `DeleteSubcategoryHandler`: `ClearSubcategoryAsync` →
`DeleteFavouritesOfSubcategoryAsync` → `DeleteSubcategoryAsync`. The marks go before the rows they reference, as the
`NO ACTION` keys require. Still one audit record per delete (G1 "exactly one audit record ... for the delete"); no
record per removed mark. A cascade would also have worked under class 0, but it would be the first cascading key in the
module and would hide the removal from the bulk-site and lock rules.

**How a rename or move keeps marks:** a mark references the entry's id. A rename changes `name`/`name_key`; a move
changes `subcategories.category_id`. Neither touches `category_favourites`, so every person's mark stays (D11).

## Q2 – Concurrency (NFR-105, NFR-103)

Mark and unmark take **class 0** (the space's `category_books` row, `CategoryBookLock.TakeAsync`) first, as #460
designed. Class 0 is needed, not just the unique keys:
- Without it, a mark could insert after a delete's `DeleteFavouritesOf…` statement and before its `DeleteCategoryAsync`.
  The mark's foreign-key check holds `KEY SHARE` on the category row, the delete's `DELETE` then waits for it, and on
  the mark's commit the delete fails with `23503`: a 5xx and a broken delete.
- Under class 0, a mark and a delete serialize: the mark first, then the delete removes it; or the delete first, then
  the mark finds no entry and answers 404 (G1 "A mark at the same time as a delete").
- Repeated and parallel marks of one person serialize too, so the pre-check under the lock decides "already marked" at
  READ COMMITTED after every earlier holder's commit. The unique keys are the second guard.

**No deadlock (the #460 wait graph gains no edge):**
- A mark holds class 0, then inserts its own row (class 2c), whose foreign-key check takes `KEY SHARE` on the entry
  row. The only `FOR UPDATE` holders of entry rows (rename, move, delete) need class 0, which the mark already holds;
  transaction writes take `KEY SHARE`, which is compatible. The mark never waits on an account lock.
- An unmark holds class 0 and deletes its own row; a child-row delete takes no lock on the parent.
- A delete holds class 0, 1 and 2 before it touches favourite rows; no other writer can hold one (marks need class 0).

**Cost:** marks serialize with every category-side write of the space, for a few indexed statements each. A member
toggling quickly delays an owner's rename by milliseconds. G3 rates the volume under the BFF rate limit.

## Q3 – The person id

- **Source:** `ICurrentCaller.PersonId` only, read in the handler after the tenant precondition (never in a
  constructor, `ConstructionTimeTenantReadRule`). The routes bind no body, query or header (Q4), and `PersonId` is not
  bindable (ADR-0028 decision 1), so no request can name a person.
- **Exactly two new readers** of `ICurrentCaller.get_PersonId` in the Ledger: `SetFavouriteHandler` (to insert, find
  and remove the caller's own mark) and `CategoryQueries` (the caller's flag). The pinned list in
  `LedgerActorReaderRuleTests` grows from 5 to 7.
  - The write handlers whose answer carries the flag (`RenameCategoryHandler`, `RenameSubcategoryHandler`,
    `MoveSubcategoryHandler`) inject `ICurrentCaller` and **pass it** to `CategoryQueries.ReadAsync` /
    `ReadSubcategoryAsync`, which read `PersonId` once into a local. They never read it themselves. This replaces #460
    R-460-15's wording only in naming where the read happens.
  - `CreateCategoryHandler` and `CreateSubcategoryHandler` build their rows with `Favourite: false`: a new id has no
    mark by construction. They do not inject `ICurrentCaller`.
- **Equality only:** the queries compare `f.PersonId == person` in the LINQ expression; EF parameterizes it through the
  value converter. Ledger never reads `PersonId.Value` or `ToCanonicalString()` (R-P24 unchanged).
- **Never out:** no DTO member, problem body, URL, log argument, span tag or metric tag holds the person id.
  - The wire carries only `favourite: bool`, which is about the caller. It says nothing about any other person's
    marks, so "no response says another person marked anything" (NFR-106) holds by construction.
  - The log line of a success is the existing `LedgerLog.CategorySucceeded(…, entryId)`; the scope's `user_id` is the
    keyed hash of ADR-0028 decision 7, which is allowed. No `LedgerLog` or `LedgerTelemetry` member takes a
    `PersonId`.
  - Metric tags stay operation, result and reason; no entry id (NFR-106).

## Q4 – Public surface

### Routes (in the `/api/ledger` group: entitlement `ledger.transactions` on every plan, membership gate, `no-store`, the #341 404 and problem rules)

| Operation | Route | Who | Request | Success | Refusals |
| --- | --- | --- | --- | --- | --- |
| `Ledger_MarkCategoryFavourite` | `PUT /categories/{categoryId}/favourite` | owner, member | none (not read) | **204** | 403; 404 |
| `Ledger_UnmarkCategoryFavourite` | `DELETE /categories/{categoryId}/favourite` | owner, member | none | **204** | 403; 404 |
| `Ledger_MarkSubcategoryFavourite` | `PUT /subcategories/{subcategoryId}/favourite` | owner, member | none | **204** | 403; 404 |
| `Ledger_UnmarkSubcategoryFavourite` | `DELETE /subcategories/{subcategoryId}/favourite` | owner, member | none | **204** | 403; 404 |

- **Idempotent by method:** a `PUT` of a held mark and a `DELETE` of a missing mark answer the same 204, with no
  write and no audit record (G1 "Repeating a request changes nothing"). The client cannot tell a change from a no-op,
  and needs not.
- **404:** an id that is not canonical `"D"` (`LedgerEndpoints.TryReadId`), unknown, deleted or another space's. One
  generic body for all (G1 "Another space stays apart"). A space with no category book locks 0 rows: 404.
- **403:** no resolved space, no membership, or a plan without `ledger.transactions` (the group's gates; G1 "A caller
  without access is refused").
- **No `Ledger.Owner`:** D11, each person marks for themselves. **No `Decisya-Confirm`:** a mark is the caller's own,
  not shared data (#460 G3 note).
- **Antiforgery:** the BFF enforces it on every non-GET by construction; `LedgerOpenApi` adds the required
  `X-XSRF-TOKEN` parameter to the four operations. G5 proves `PUT` and `DELETE` through `Decisya.Bff.Tests`.
- **Endpoint shape:** each delegate takes `(string <id>, HttpContext http, SetFavouriteHandler handler,
  CancellationToken)`; no body, query or header parameter, so no `IAcceptsMetadata`. Each carries
  `LedgerOperationMetadata(LedgerTelemetry.OperationFavouriteMark)` on `PUT` and `OperationFavouriteUnmark` on
  `DELETE`. Mapped in `CategoryEndpoints.Map`. The ledger endpoint count goes from 27 to **31**.

### Contracts (`Decisya.Modules.Ledger.Contracts`; every C# caller is in this solution)

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// <param name="Favourite">True when the caller has marked this sub-category as their own favourite. It never
/// reflects another person's marks.</param>
public sealed record SubcategoryDto(
    Guid Id, Guid CategoryId, [property: Sensitive] string Name, int TransactionCount, bool Favourite);

/// <param name="Favourite">True when the caller has marked this category as their own favourite. It never reflects
/// another person's marks, and a marked sub-category does not set it (D11).</param>
public sealed record CategoryDto(
    Guid Id,
    [property: Sensitive] string Name,
    int TransactionCount,
    IReadOnlyList<SubcategoryDto> Subcategories,
    CategoryUsageDto SubcategoryUsage,
    bool Favourite);
```

- **Compatibility:** additive on the wire, but `favourite` is **required** on both schemas, so the one client adopts it
  in this PR (behaviour change 3 of G1: the list now differs from person to person). Source-breaking for positional
  constructions of both records (G4 fix-up). `ledger.json` stays the single contract; the SPA lock follows it.
- **No new Contracts type, no new error code** (`LedgerErrorCodes` stays at 37), no Wolverine message.
  `Tenancy.Contracts` and `Entitlements.Contracts` unchanged.
- **Answers that carry the flag:** `GET /categories` and `GET /categories/{id}` (the caller's flag on every entry),
  `PUT /categories/{id}/name` (the category and its sub-categories), `PUT /subcategories/{id}/name` and
  `PUT /subcategories/{id}/category`: the caller's real flag, read in the same transaction after the write. The two
  creates answer `false`. The SPA re-reads the list after every write (#461 D2), so these answers stay consistent but
  unused.

### OpenAPI (`ledger.json`, written by backend-dev from this note)

- Paths `/api/ledger/categories/{categoryId}/favourite` and `/api/ledger/subcategories/{subcategoryId}/favourite`, each
  with `put` and `delete`, the four `operationId`s above, the path parameter (`string`, `format: uuid`),
  `X-XSRF-TOKEN` required, **no `requestBody`**, responses `204`, `403`, `404`; `x-decisya-feature: ledger.transactions`
  and `bffSession` as every ledger operation; **no** `Decisya-Confirm` parameter on the two `delete`s.
- `SubcategoryDto` and `CategoryDto` gain `favourite: { "type": "boolean" }`, appended to `properties` and `required`.
- The generated document must deep-equal the file (R-L20).

### `LedgerModule`

- `public const string CategoryFavouritesTable = "category_favourites";`
- The `DatabaseRole` doc reads "DELETE on accounts, transactions, categories, subcategories and category_favourites
  only". `MapLedgerEndpoints`' doc says 31 operations.
- Registers `SetFavouriteHandler` (scoped). Exported types stay three (R-L9); no configuration read (R-L6).

### Public surface and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| 4 operations | additive | the SPA (this PR); EP-07 and EP-11 later |
| `CategoryDto`, `SubcategoryDto` | wire: required member appended; source-breaking positionally | the SPA parsers and every stub (this PR); mappers and tests (G4 fix-up) |
| `category_favourites` | new per-person table | EP-10 (leave a space), EP-12 (account closure, space wipe), EP-11 (export): G1 behaviour change 4 |
| `decisya_ledger` | `DELETE` on one more table | G3; NFR-84 and NFR-91 wording (product owner) |
| `AuditAction` 24, 25 | additive; checks widened | the audit reader (later) |

## Q5 – The handler

`internal sealed record SetFavourite(FavouriteLevel Level, Guid EntryId, bool Marked);` in `CategoryCommands.cs`.
`CategoryOutcome` gains no value.

`SetFavouriteHandler(LedgerDbContext db, ICurrentTenant tenant, ICurrentCaller caller, IAuditWriter audit, IClock clock,
ILogger<SetFavouriteHandler> logger)`, `Task<CategoryCommandResult> HandleAsync(SetFavourite command,
CancellationToken)`. Operation `favourite_mark` or `favourite_unmark` by `Marked`; spans `Ledger.MarkFavourite` /
`Ledger.UnmarkFavourite`; the `RenameSubcategoryHandler` shape (precondition, span, `LedgerWriteReport`):

1. `tenant.Resolution.Kind != Tenant`: `Forbidden`. Then `var person = caller.PersonId;` and
   `BeginTransactionAsync` (READ COMMITTED, no retry).
2. `CategoryBookLock.TakeAsync` locks 0 rows: `NotFound`. (No `CategoryBooks.EnsureAsync`: a space with no book has no
   entry.)
3. The entry exists through the tenant filter (`Categories.AnyAsync` or `Subcategories.AnyAsync` by level), else
   `NotFound`.
4. Read the caller's mark for the entry, tracked (`SingleOrDefaultAsync` on `PersonId == person` and the level's
   column).
5. **Mark:** if a mark exists, return `Succeeded` with no write and no audit record (the transaction is disposed
   uncommitted). Otherwise add `CategoryFavourite.ForCategory/ForSubcategory(tenantId, person, entryId, now)` and
   `SaveChangesAsync`. A `23505` on the level's `ux_category_favourites_*` index (`UniqueViolation.Is`, by name) means
   "already marked": clear the tracker and return `Succeeded` with no audit record. It is unreachable under class 0 and
   kept as the second guard (#460). A `23503` is **not** mapped: under class 0 it is a defect and propagates (G5's
   "0 5xx" rows expose it).
6. **Unmark:** if no mark exists, return `Succeeded` with no write and no audit record. Otherwise `Remove` it and
   `SaveChangesAsync` (a tracked delete, so no new bulk-statement site; this replaces #460's bulk wording for unmark).
7. Append one audit entry: `new AuditEntry(tenantId, AuditAction.LedgerFavouriteMark | LedgerFavouriteUnmark, null,
   entryId)` on `tx.GetDbTransaction()`. Commit. Return `Succeeded` with `EntryId = entryId`.

- **All or nothing:** an audit or commit failure rolls the mark back; no success is reported (G1 "A failure leaves the
  mark as it was").
- **No limit, no transaction:** the handler references no `CategoryLimitCheck` member and no transaction row; a
  mark never changes a transaction's version, so an open edit never goes stale (G1 Story 2).
- `LedgerTelemetry` gains `OperationFavouriteMark = "favourite_mark"` and `OperationFavouriteUnmark =
  "favourite_unmark"`. No new reason: a no-op is a success (`ok`, `none`).

**Reads (`CategoryQueries`, still one statement and no explicit transaction, R-460-3):**
- `ReadAsync(LedgerDbContext db, Guid? categoryId, ICurrentCaller viewer, CancellationToken)` and
  `ReadSubcategoryAsync(LedgerDbContext db, Guid subcategoryId, ICurrentCaller viewer, CancellationToken)` read
  `viewer.PersonId` once and project `Favourite = db.CategoryFavourites.Any(f => f.CategoryId == c.Id && f.PersonId ==
  person)` and the sub-category form. Correlated `EXISTS`, through the tenant filter, served by the partial unique keys.
- `CategoryQueries` gains `ICurrentCaller` in its constructor; `ListAsync` and `GetAsync` pass it.
- `CategoryRow` and `SubcategoryRow` gain an appended `bool Favourite`; `CategoryMapper.ToDto` copies it. The sort is
  unchanged: the server never reorders by favourite (the page and the "Move" list keep name order).

## Q6 – Audit (ADR-0013 amendment 1 point 2: a reviewed change to the closed set)

**Audited, as G1 Story 1 requires.** Reason under ADR-0013: a mark is a tenant user's write in a module that appends
every write in the same transaction (amendment 1 points 4 and 5); the record proves who changed what and when, with
ids only. Repeated requests that change nothing write no record (NFR-105).

| Code | Name | Stored | Subject |
| --- | --- | --- | --- |
| 24 | `LedgerFavouriteMark` | `ledger.favourite.mark` | category or sub-category id |
| 25 | `LedgerFavouriteUnmark` | `ledger.favourite.unmark` | category or sub-category id |

- Both in `AuditWriter.IsLedgerAction` (subject required, no feature key, ambient `Tenant` equal to the entry's).
- The actor column holds the caller's person id, written by the writer itself (ADR-0013 point 1); the handler passes
  none. The record holds no name, level or person other than the actor.
- `AuditActionConverter` gets the constants; `AuditDbContext` widens `ck_audit_records_action` and
  `ck_audit_records_subject`. **Migration:** Audit `<ts>_AddFavouriteActions` (the `AddStarterSetActions` shape) and its
  idempotent script.

## Q7 – Migrations and grants

- **Ledger `<ts>_AddCategoryFavourites`:** create `ledger.category_favourites` with the columns, checks, two partial
  unique indexes, two child-lookup indexes and two composite `NO ACTION` keys of Q1. No change to existing tables, no
  data. Idempotent script `deploy/sql/ledger/<ts>_AddCategoryFavourites.sql` (`dotnet ef migrations script
  --idempotent`, the #413 form).
- **Audit `<ts>_AddFavouriteActions`:** drop and re-add the two checks with codes 24 and 25; script under
  `deploy/sql/audit/`. Existing rows satisfy the new checks.
- **Grants:** `MigrationRunner.LedgerTableGrants` gains `new TableGrant(LedgerModule.CategoryFavouritesTable,
  "DELETE")`. `SELECT`, `INSERT`, `UPDATE` come from the schema-wide list. Grants are the migrator's role step; the
  `deploy/sql` scripts hold none (checked: no `GRANT` there). `category_books`, `payees` and `account_books` still get
  no `DELETE`.
- Both generated by the main session after backend-dev's model and enum. `HasPendingModelChanges()` is false after.

## Q8 – SPA (`src/Decisya.Web`, frontend-dev)

**Client (`src/api/ledger.ts`):**
- `WIRE_SUBCATEGORY_KEYS = ['id', 'categoryId', 'name', 'transactionCount', 'favourite']` and
  `WIRE_CATEGORY_KEYS = ['id', 'name', 'transactionCount', 'subcategories', 'subcategoryUsage', 'favourite']`;
  `Category` and `Subcategory` gain `readonly favourite: boolean`. `parseCategory` and `parseSubcategory` fail closed
  unless `typeof favourite === 'boolean'`.
- `export type FavouriteLevel = 'category' | 'subcategory';`
  `export type SetFavouriteResult = { readonly kind: 'saved' } | { readonly kind: 'not-found' } | LedgerFailure;`
  `export async function setFavourite(level: FavouriteLevel, id: string, marked: boolean, deps: LedgerDeps =
  defaultDeps): Promise<SetFavouriteResult>`:
  - `id` must pass `CANONICAL_UUID` before it reaches a path, else `FAILED`;
  - fixed paths `${CATEGORIES_API_PATH}/${id}/favourite` or `${SUBCATEGORIES_API_PATH}/${id}/favourite`;
  - `PUT` when `marked`, `DELETE` otherwise, with no body and **no** `Decisya-Confirm` (`bodylessRequest` gains `'PUT'`);
  - 204: `saved`; 404: `not-found`; any 400 or 409: `FAILED`; anything else: `failureOf`.
- No module state; the pressed state always comes from the last list read (G1 "The toggle shows what the server
  holds"): no optimistic update.

**`src/shared/FavouriteToggle.tsx` (new, presentational, shared by both folders):**
- `<button type="button" aria-pressed={pressed}>` (never `type="submit"`, so Enter and Space never submit a form).
- While a write or its re-read is in flight, it ignores activation and shows `aria-disabled="true"`, never native
  `disabled` (R-W42).
- Content: an inline SVG star with `aria-hidden="true"` and `focusable="false"`, filled when pressed and outline when
  not (state by shape, not only colour), plus a visually hidden accessible name given as children: "Favourite
  <bdi>{name}</bdi>" or "Favourite <bdi>{sub}</bdi>, in <bdi>{category}</bdi>" (the `HIDDEN_IN` pattern of #461 D6).
  No `aria-label={…}` or `title={…}`.
- Styling by class only: a target of at least 24 × 24 CSS px and a star with at least 3:1 non-text contrast in both
  states (NFR-04).
- `FAVOURITE_LABEL = 'Favourite'` goes in `src/shared/messages.ts`.

**Categories page (`src/categories/`):**
- `CategoryList.tsx` renders one toggle per category and per sub-category, right after the entry's name in DOM
  order, for every role (owner, member, unknown): the server allows members.
- `CategoriesPage.tsx` is the only caller of `setFavourite` on this side. Each activation follows #461 D2: one
  `reload()` after every outcome. Focus stays on the activated toggle (re-focused by entry id after the re-read if the
  node re-mounts). There is no status message on success: the pressed state is the announcement.
- `not-found`: the page `ProblemAlert` "That category or sub-category no longer exists." (the existing D5 text), focus
  on the list heading. `failed`, `rate-limited`, `session-ended`, `forbidden`: the page `ProblemAlert` with the
  `commonFailure` texts; `forbidden` also calls `rereadRole()`; focus stays on the toggle while it exists, else the list
  heading.
- The page order, the "Move" targets and the delete dialog are unchanged.

**Transaction forms (`src/transactions/`):**
- `category-model.ts`: `categoryOptions(list)` and `subcategoryOptions(list, categoryId)` put favourites first by a
  **stable partition** of the server's order, then the rest in the server's order. "Uncategorised" and "None" stay
  first. A favourite's label is `isolatedText(name) + FAVOURITE_OPTION_SUFFIX`, with
  `FAVOURITE_OPTION_SUFFIX = ' (favourite)'` in `transactions/messages.ts`, outside the isolate. The preselected
  value never changes.
- `CategoryFields.tsx` renders the category toggle directly after "Category" when a category is chosen, and the
  sub-category toggle directly after "Sub-category" when one is chosen; none for "Uncategorised"/"None", none when the
  list is `unavailable`, and none for a balance adjustment (`CategoryFields` is already ordinary-only). It is the only
  caller of `setFavourite` on this side; it receives `deps`, `refreshCategories` and two callbacks from the form
  (`onFavouriteGone`, `onFavouriteFailure`). Changing a choice sends nothing.
- **Re-read rule 6 (extends #461 D2):** exactly one `refreshCategories()` per toggle activation whose outcome is
  `saved`, `not-found` or `failed`; none for `rate-limited`, `session-ended` or `forbidden`. The toggle ignores
  activation while its write or that re-read is in flight. The bound grows by at most one list `GET` per activation; a
  re-read's answer never triggers another.
- After the re-read, the form invariant (#461 D3) applies: the choice goes through `correctChoice`, so the chosen and
  typed values stay. Focus stays on the toggle. `not-found`: `onFavouriteGone` sets the text as the "Category" field
  error and focuses "Category" (the stale-choice pattern of #461 D6). Failures: the form's `ProblemAlert` with the
  existing texts. If the re-read fails, the existing `unavailable` rule replaces the controls, and focus goes to that
  paragraph (`tabIndex={-1}`).
- A mark never saves, changes or closes the form; cancelling keeps it (G1).

## Decisions

- **D1 One table, two nullable typed references, two partial unique keys including `person_id`; tenant-scoped,
  composite `NO ACTION` keys.** As #460 Q3. No ADR.
- **D2 Marks go with a delete through two `CategoryRemoval` deletes under the existing locks, not by cascade.** Keeps
  #460 D2. No ADR.
- **D3 Mark and unmark take class 0, pre-check under it, the unique key second; a no-op answers 204 with no record.**
  Extends #460 D4 with one handler. No ADR.
- **D4 The person comes from `ICurrentCaller.PersonId` only, read in two types; the wire carries the caller's own
  `favourite` flag only.** Applies ADR-0028 decisions 1 and 6. No ADR.
- **D5 Four bodiless routes (`PUT` mark, `DELETE` unmark) answering 204, for owners and members, without confirmation.**
  As #460, with #462's 204 shape. No ADR.
- **D6 Two audit actions, codes 24 and 25, ids only; one Audit migration.** ADR-0013 amendment 1 point 2. No ADR.
- **D7 Favourites first in the two form controls only, by a stable partition on the client; the server order is
  unchanged.** No ADR.

**No ADR is needed:** no earlier ADR or platform invariant changes. Invariant 1 holds (`ITenantScoped`, a
`tenant_id`-leading index, every read and write through the filter, no `[AllowCrossTenant]`). ADR-0005 holds (no new
cross-module reference or message). ADR-0013 holds (same-transaction audit). ADR-0028 holds: a new place that stores
the person id is allowed. Its decision 9 table does not list this table yet; EP-10's and EP-12's G2 add it (Notes).

## Decision points for Marco

None. G1 settled every behaviour (D11), and every choice above is within #460's approved S4 design.

## Architecture-test rules to add

Owner: test-engineer (G4 fix-up for the lists, then G5). Every new custom rule gets a red fixture and a green one, and
is proven red first.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-463-1 | **Lock and transaction lists** (R-460-2, R-460-3, R-462-1 extended). `CategoryBookLock.TakeAsync` is referenced by exactly the 9 current handlers plus `SetFavouriteHandler` (10). `CategoryBooks.EnsureAsync`'s referencing set is unchanged. `SetFavouriteHandler` joins `LedgerCategoryRuleTests.WriteHandlers`: class 0 before any `AnyAsync`, `SingleOrDefaultAsync`, `SaveChangesAsync` or `AppendAsync`. `ExplicitTransactionRule.AllowedTypes` gains it. `CategoryQueries` still opens no transaction. | Ledger | `LedgerLockRuleTests`, `LedgerCategoryRuleTests`, `ExplicitTransactionRule` |
| R-463-2 | **Bulk sites and delete order** (R-460-1 extended). `ExecuteDelete(Async)` sites are exactly the 4 current plus `CategoryRemoval.DeleteFavouritesOfCategoryAsync` and `DeleteFavouritesOfSubcategoryAsync` (6); `ExecuteUpdate` sites stay 5. Both new members are referenced by exactly `DeleteCategoryHandler` and `DeleteSubcategoryHandler` respectively, after `TakeAllInOrderAsync` and before `DeleteSubcategoriesOfAsync`/`DeleteSubcategoryAsync`/`DeleteCategoryAsync`. | Ledger | `BulkStatementCallSiteRuleTests` (+ `BulkStatementCallSiteRule.LedgerDeleteSites`), `LedgerLockRuleTests`, `LedgerCategoryRuleTests` |
| R-463-3 | **Person id readers** (R-460-15 restated, R-P22). `ICurrentCaller.get_PersonId` is referenced in the Ledger by exactly the 5 current types plus `SetFavouriteHandler` and `CategoryQueries` (7). Red fixtures: `RenameCategoryHandler`, `MoveSubcategoryHandler`, `CategoryMapper`, `CategoryRemoval` reading it. `CategoryFavourite.ForCategory`/`ForSubcategory` are referenced by `SetFavouriteHandler` only. | Ledger | `LedgerActorReaderRuleTests` |
| R-463-4 | **Model** (R-460-4 extended). Entities: the current 7 plus `CategoryFavourite`, `ITenantScoped`, schema `ledger`. The named checks, the two partial unique indexes with their filters, the two child-lookup indexes, both composite `NO ACTION` keys (`AccountCascadeRule` covers them). `person_id` uses `PersonIdValueConverter`. The last Ledger migration is `AddCategoryFavourites`; `HasPendingModelChanges()` is false. `IdentityColumnRule` still passes. | Ledger | `LedgerModelTests`, `AccountCascadeRuleTests`, `IdentityColumnRuleTests` |
| R-463-5 | **Public surface** (R-460-5, R-462-4). Ledger.Contracts exports exactly the current types. `SubcategoryDto` members are exactly `Id, CategoryId, Name, TransactionCount, Favourite` and `CategoryDto`'s `Id, Name, TransactionCount, Subcategories, SubcategoryUsage, Favourite`, with `Favourite` a `bool`. No contract type has a `PersonId` member (the `LedgerActorViewTests` half). `LedgerErrorCodes` holds 37. `LedgerModule` gains exactly `CategoryFavouritesTable`; exported module types stay three. No request type has a member named `favourite` or `personId` (R-460-14 holds). | Ledger | `LedgerModuleBoundaryTests`, `LedgerOpeningDateRulesTests`, `LedgerActorViewTests` |
| R-463-6 | **Endpoint metadata** (R-460-6, R-462-5). 31 ledger endpoints. The four favourite operations carry no `Ledger.Owner`, carry `LedgerOperationMetadata` (`favourite_mark` on `PUT`, `favourite_unmark` on `DELETE`), have no `IAcceptsMetadata` and exactly one route parameter, and carry no `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`. | Api | `EntitlementMarkerTests` |
| R-463-7 | **Audit** (R-460-9, R-462-7). Codes 24 and 25 with their stored values, in `IsLedgerAction`, both checks, the writer's shape and ambient matrix, and R-L21's family scan. | Audit | `AuditModelAndRegistrationTests`, `AuditWriterTests`, `AuditActionFamilyScanTests`, `LedgerAuditTests` |
| R-463-8 | **Role privileges** (R-460-8). `DELETE` succeeds on `category_favourites` as `decisya_ledger`; `role_table_grants` match exactly before and after a re-run; `category_books`, `payees`, `account_books` still refuse `DELETE` with 42501. | migrator | `MigrationRunnerIntegrationTests`, `LedgerRoleIntegrationTests` |
| R-463-9 | **Contract** (R-460-10). The generated document deep-equals `ledger.json`; the SPA lock equals its hash. | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-463-10 | **Telemetry and personal data** (R-460-13). The two operations are in the bounded set; no `LedgerLog` or `LedgerTelemetry` member takes a `PersonId`; `PersonalDataLogRule` covers `CategoryFavourite`. | Ledger | `LedgerTelemetryTests`, `PersonalDataLogRuleTests` |
| R-463-11 | **Route lists and sweeps.** The two new route patterns are in both lists of `HealthEndpointTests`; the four operations are in the person-id canary sweep (R-P20) and the BFF antiforgery list. | Api, Bff | `HealthEndpointTests`, `PersonIdExposureTests`, `LedgerApiAntiforgeryTests` |

**SPA rules** (Vitest; frontend-dev writes them, G5 maps them):

| # | Rule | File |
| --- | --- | --- |
| R-W50 | **The toggle.** `setFavourite(` is called only from `CategoriesPage.tsx` and `CategoryFields.tsx`. `FavouriteToggle` is the only element with `aria-pressed`, uses `type="button"`, an `aria-hidden` SVG and children for its name, and no `disabled`, `aria-label=` or `title=` expression. Names reach it only inside `<bdi>`. No `Decisya-Confirm` on the favourite paths. R-W41, R-W42 and R-W23's lint block cover the new code. | `categories-boundary.test.ts`, `transactions-boundary.test.ts` |
| R-W51 | **Client and parser.** `setFavourite`: the id check before the path, the fixed paths and methods, no body, 204/404 mapping, 400/409 to `FAILED`, the rest to `failureOf`. The parsers fail on a missing or non-boolean `favourite`. The key lists equal the schemas' properties and required; both paths exist with exactly `put` and `delete` and their statuses. | `api/ledger.test.ts`, `api/ledger-contract.test.ts` |
| R-W52 | **Order.** `categoryOptions` and `subcategoryOptions` over G1's example ("Uncategorised", "Food (favourite)", "Travel (favourite)", "Bills", "Home"; "None", "Water (favourite)", "Gas", "Internet"); no mark gives the #461 order; a favourite sub-category does not lift its category; `moveTargets` and the page order are unchanged. | `transactions/category-model.test.ts`, `categories/category-model.test.ts` |
| R-W47 (ext.) | `CATEGORIES_STATES` grows from 18 to **21**: `categories-favourites-owner` (marks on both levels), `categories-favourites-member`, `categories-favourite-gone`. `TRANSACTIONS_STATES` grows from 25 to **28**: `transactions-favourites-add` (favourites first, marked category, unmarked sub-category), `transactions-favourites-edit` (edit dialog, unmarked category, marked sub-category), `transactions-favourite-gone`. Each audited once, Firefox and Chromium. | `audited-pages.test.ts` |

## Existing tests and lists that change

- **G4 fix-up (test-engineer):** every positional `new CategoryDto(…)`, `new SubcategoryDto(…)`, `CategoryRow`,
  `SubcategoryRow` in Ledger, Api and Contract tests; `CategoryHarness` and `LedgerHarness` (register
  `SetFavouriteHandler`; an `ICurrentCaller` for two persons in one space); the lists of R-463-1 to R-463-3, R-463-6
  and R-463-11; `LedgerModelTests` (R-462-10's "AddCategories is last" now names `AddCategoryFavourites`, and its
  "grants unchanged" half changes).
- **SPA (frontend-dev):** every `WireCategory`/`WireSubcategory` stub in `e2e/category-stubs.ts` and
  `e2e/transaction-stubs.ts` gains `favourite`; the `wireCategories(...)` helper and parser cases in `api/ledger.test.ts`;
  `Category`/`Subcategory` model literals in `src/categories/*.test.ts` and `src/transactions/*.test.ts`;
  `ledger-contract.test.ts` rows; `audited-pages.test.ts` counts. The existing categories, transactions and journey E2E
  must stay green unchanged in behaviour when nobody has a mark.

## E2E

- **Layer 1 (stubbed, Firefox and Chromium):** list stubs with marks on both levels and none; write stubs 204, 404,
  500, 429, 401, 403 for each of the four operations. Assert method, exact path, no body, `X-XSRF-TOKEN` present, no
  `Decisya-Confirm`; exactly one list `GET` after each outcome where rule 6 or #461 D2 asks for it; no request on a
  choice change; no second write on a double activation; Enter and Space on a toggle send the toggle request and never
  the transaction form; the option order and labels of G1 Story 2; focus after each outcome.
- **Layer 2 (real stack, the R-W33 journey):** three facts in the existing category leg, on the category the leg
  creates: `favourite-marked` (the list answer holds `favourite: true` and the toggle is pressed),
  `favourite-first-in-form` (the add form's "Category" offers it first with "(favourite)"), `favourite-unmarked`. The
  leg deletes the category as today, which also removes any mark. CI cost: a few seconds on the existing `e2e` job.
- A Firefox axe crash on the new controls is stopped and brought to Marco; the exception is not widened (G0).

## G4 order by lane

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | Contracts (two members, `ledger.json`); Domain (`CategoryFavourite`, `FavouriteLevel`); Application (`SetFavouriteHandler`, `SetFavourite`, `CategoryQueries`, `CategoryMapper` and rows, the rename/move/create handlers, `CategoryRemoval` + 2, both delete handlers, `LedgerTelemetry`); `LedgerDbContext`; `CategoryEndpoints` (4 routes); `LedgerModule`; Audit enum, converter, `IsLedgerAction`, checks; `MigrationRunner` grant; `LedgerOpenApi` fix-ups |
| 2 | main session | `dotnet ef migrations add AddCategoryFavourites` (Ledger) and `AddFavouriteActions` (Audit), both idempotent scripts under `deploy/sql/`; `dotnet build -warnaserror`; the contract test |
| 3 | frontend-dev | `ledger.ts`, `shared/FavouriteToggle.tsx`, `src/categories/`, `src/transactions/`, stubs, Vitest rules, E2E specs, axe states, journey facts |
| 4 | main session | re-lock `ledger-contract.lock.json` to step 1's `ledger.json` |
| 5 | test-engineer (G4 fix-up), then G5 | the constructors and lists above, then R-463-1 to R-463-11 and the behaviour tests |

**Stop-and-report points for G4:**
- EF does not translate `f.PersonId == person` inside the list's single statement, splits it, or evaluates on the
  client. Never fall back to raw SQL, `IgnoreQueryFilters` or `PersonId.Value`.
- The generated migration cannot express the partial unique indexes or the composite keys as named, or
  `UniqueViolation.Is` does not see the partial index name.
- The generator cannot express a bodiless `PUT`/`DELETE` pair on one path with the existing fix-ups.
- Any need for a new error code, a new Contracts type, a Wolverine message or `[AllowCrossTenant]`.
- SPA: a rule pins the contents of `src/shared/`, or focus cannot stay on the toggle across the re-read without an
  effect-driven re-read.

## Notes for later gates

- **G3 threat delta** (to rate):
  1. **Per-person data in a household space:** `person_id` stored, never on the wire; no endpoint shows or changes
     another person's mark; the only flag is the caller's own (NFR-106).
  2. **BOLA on four by-id routes:** one generic 404 for unknown, deleted and another space's ids; the composite keys make
     a cross-space mark impossible in the database.
  3. **Person from the session only:** no body, query or header is read; `PersonId` is not bindable.
  4. **The `DELETE` grant** on `category_favourites` and the bulk deletes under the delete's locks.
  5. **Class-0 serialization:** a member's rapid toggling delays the space's category writes; bounded by the BFF rate
     limit. No new deadlock edge (Q2).
  6. **Audit volume and content:** one record per effective change, ids only; the actor plus the entry id records a
     person's preference for the future audit reader.
  7. **Antiforgery** on `PUT` and `DELETE`; the unmark `DELETE` deliberately has no `Decisya-Confirm`.
- **G5:**
  - Map G1's table: the parallel matrices of NFR-105 (16 marks, 16 unmarks, 16 + 16 mixed, two people × 16; 20 rounds
    each, fresh entries, category and sub-category; 0 5xx, 0 `40P01`, the exact mark and record counts); marks racing a
    category delete (each mark 404 or removed; no mark refers to a deleted entry, NFR-103); the two-person and
    two-tenant matrices with identical 404 bodies; the D7 seeded space; rename, move and category rename keeping both
    persons' marks; a moved sub-category losing its marks with its new parent's delete; the fault matrix (audit write,
    commit); a person named in body, query and header changing nothing; NFR-106 canaries over logs, spans, metrics,
    audit, problem bodies, URLs, titles and storage.
  - One interpretation to test: an unmark of a deleted entry answers 404, not 204 (the entry check comes first).
- **G6:** no reader of `PersonId` outside the two types; no `PersonId` in any DTO, log or tag; the favourite deletes run
  only after `TakeAllInOrderAsync`; no optimistic pressed state; re-read rule 6 only in the toggle handler.
- **G7 / Marco (owner actions, no decision):**
  - The PR body names behaviour change 3 (the list differs per person) and the breaking DTO members.
  - G1 behaviour change 4: EP-10 (leave a space) and EP-12 (closure, space wipe) must delete `category_favourites`
    rows of the person or space, and EP-11 must decide on export. ADR-0028 decision 9's table does not list this table
    yet; those epics' G2 add it. Marco records this on the EP-10, EP-11 and EP-12 issues (a GitHub write, his to run).
  - Product owner: NFR-84 and NFR-91 wording for the third `DELETE` grant.

## Out of scope

Everything G1 lists: ordering by hand, favourites first on the Categories page or in "Move", a favourites section or
filter (EP-07), a star on transaction lines, automatic favourites, favourite payees or accounts, marking from the delete
dialog or the starter set offer, seeing or setting another person's marks, removal on leaving or closure (EP-10,
EP-12), export (EP-11). Also: a by-id read of a sub-category, any server-side order by favourite.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #463 -->
