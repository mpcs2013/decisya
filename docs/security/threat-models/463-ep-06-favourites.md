<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #463 -->
# Threat delta: favourites, per person, listed first (issue #463, EP-06, slice S4)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/463.md` (Full tier, every gate, host run; Marco's G0);
  - G1 `docs/requirements/463-ep-06-favourites.md` (PASS: Stories 1 and 2, "Narrowed for this slice") and NFR-105, NFR-106 in `docs/requirements/nfr.md`;
  - G2 `docs/architecture/463-ep-06-favourites.md` (PASS-WITH-NOTES: Q1 to Q8, D1 to D7, R-463-1 to R-463-11, R-W50 to R-W52, the seven points under "G3 threat delta");
  - parent models `460-ep-06-categories.md` (M460-01 to M460-05, R-460-HOUSEHOLD, the S4 note), `461-ep-06-categories-screens.md` (M461-01 to M461-05) and `462-ep-06-starter-set.md` (M462-01 to M462-05). They still bind. This file adds only what #463 changes. The #460 API, the #461 screens, the #462 offer and the BFF are not re-audited.
  - Code checked for facts only:
    - `SharedKernel/Tenancy/ICurrentCaller.cs`: `PersonId` throws when no person is resolved;
    - `SharedKernel/Identity/PersonId.cs`: `ToString()` is `***`, `Value` throws on `default`, `PersonIdRefusingJsonConverter` exists;
    - `Ledger/Application/UniqueViolation.cs`: `23505`/`23503` matched by exact constraint name, ordinal;
    - `Ledger/Application/CategoryRemoval.cs` and `DeleteCategoryHandler.cs`: class 0, the category check, the account book, every account, then the bulk statements, then the audit append;
    - `Ledger/Infrastructure/LedgerDbContextOptions.cs`: `IncludeErrorDetail = false`; no `EnableSensitiveDataLogging` in the module;
    - `Audit/Application/AuditWriter.cs`: the writer reads the actor from `ICurrentCaller` itself; `IsLedgerAction` requires a subject and the ambient tenant;
    - `Decisya.Bff/RateLimiting/BffRateLimitOptions.cs`: the API class allows 300 requests per 60 s per partition;
    - `src/Modules/**`: no membership removal or "leave a space" operation exists yet, and the Audit module maps no read endpoint.
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md`. `git status --porcelain` is clean. No code exists yet.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level, as in the parent models; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T463-xx (threats), M463-xx (MUSTs), S463-xx (SHOULDs), R-463-STORE (the residual for Marco). R-463-1 to R-463-11 without a letter are G2's architecture rules.
- Dependency audit: no output was given in my brief, so it is reported missing. #463 adds no package (G2, "Packages: none"), so this does not change G3. G6 needs the orchestrator's `dotnet list package --vulnerable --include-transitive` and `npm audit` (from `src/Decisya.Web`) output.
- Key change: none (no trust file, `lock.*` or `usage.project_id` in the diff).
- Reviewer: security-reviewer agent, 2026-12-29, G3. Reads only; no network fetch; the manifest is not edited.

## Verdict

**PASS-WITH-NOTES.** No High exists, and nothing blocks G4.

- **The one new kind of data is per-person, inside a shared space.** For the first time a Ledger row belongs to one person rather than to the space. G2 keeps that person server-side end to end:
  - the person comes only from `ICurrentCaller.PersonId`, which throws when no person is resolved;
  - `PersonId` cannot be bound or serialized at the HTTP boundary;
  - the routes read no body, query or header;
  - the wire carries one `bool` about the caller.

  NFR-106 therefore holds by construction. The MUSTs turn it into evidence.
- **BOLA:** the four by-id routes reuse #460's chain: the entitlement, the membership gate, the tenant filter on the class-0 lock and on the entry check, and one generic 404. The composite `(tenant_id, …)` foreign keys make a cross-space mark impossible, even through a bug.
- **Concurrency:** I walked G2's Q2 again and agree. Class 0 serializes marks with every category write. Without it, a mark racing a delete ends in a `23503` 5xx, so class 0 is required, not optional. No wait edge is added. The unique keys are a second guard, and their `23505` branch cannot be reached under class 0, so G5 must force it once (M463-02 (c)). Otherwise a wrong constraint name only shows up in production, as a 500.
- **The widening** is a third `DELETE` grant and two more bulk `ExecuteDelete` sites, one with a subquery. This is the M460-02 pattern again, and M463-03 asks for the same captured-SQL evidence.
- **I found no gap in G2's design** that needs a fix in this PR. There are three SHOULDs:
  - one is fix-now in test files this PR changes (S463-01);
  - two go to the backlog: the Postgres server log's `DETAIL` (S463-02), and the future audit reader, which NFR-106 must bind (S463-03).
- **One residual for Marco, Low** (R-463-STORE): the per-person rows and their audit records have no removal path until EP-10 and EP-12.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    ui["CategoriesPage / CategoryFields<br/>FavouriteToggle: button aria-pressed, no optimistic state<br/>favourites-first partition in category-model.ts"]
    cl["api/ledger.ts setFavourite(level, id, marked)<br/>CANONICAL_UUID before path; PUT or DELETE, no body;<br/>parsers fail closed on favourite"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    bff["antiforgery on every non-safe verb,<br/>rate limit 300/60 s per partition"]
  end
  subgraph TB3["Decisya.Api process"]
    ep["4 routes /categories|subcategories/{id}/favourite<br/>entitlement + membership gate; no Ledger.Owner;<br/>no body, query or header bound"]
    h["SetFavouriteHandler: tenant precondition, person = ICurrentCaller.PersonId,<br/>class 0, entry AnyAsync, own-mark lookup, add/remove, audit, commit"]
    q["CategoryQueries: favourite = EXISTS(own mark), one statement"]
    del["Delete handlers: + DeleteFavouritesOf* after every lock,<br/>before the row deletes"]
  end
  subgraph TB4["Postgres, role decisya_ledger / audit writer"]
    fav[("ledger.category_favourites (new)<br/>tenant_id, person_id, category_id | subcategory_id<br/>S, I, U + DELETE; 2 partial unique keys incl. person_id;<br/>composite NO ACTION FKs")]
    cb[("category_books (class 0)")]
    ar[("audit.audit_records: INSERT only<br/>+ codes 24, 25; actor = caller, subject = entry id")]
  end
  ui --> cl -- "cookie + X-XSRF-TOKEN; id in path only" --> bff -- Bearer --> ep --> h
  h -- "class 0 first" --> cb
  h -- "own row only" --> fav
  h -- "same transaction" --> ar
  q -- "own rows only" --> fav
  del -- "every person's rows of the entry" --> fav
```

- **TB1 to TB3:** mechanisms unchanged. New are four by-id writes open to members, with no body, and a list answer whose content differs per caller.
- **TB3 to TB4:** a new table holding `person_id` (personal data under ADR-0028), `DELETE` for the ledger role on it, and two audit codes. The migrator runs both migrations, never the API role.
- **The person id crosses no boundary outwards.** It enters only as the server's resolved caller. It leaves the process only into the two tables (`person_id`, the audit actor).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T463-01 | The four by-id routes (G2 point 2) | I, T, E | A caller in space B marks or unmarks an entry of space A by id. Or the answer tells "exists elsewhere" from "missing": a 204 for a foreign unmark ("not marked") against a 404 for an unknown id. Or a mark row points at another space's entry. | High (inherent) | Class-0 lock and the entry's `AnyAsync` through the tenant filter **before** the mark lookup, so a foreign id is a 404 for both verbs; one generic 404 body for unknown, deleted, foreign and non-canonical ids; `TenantId` from the ambient tenant in the factory; composite `NO ACTION` foreign keys on `tenant_id`. Bound by M463-01 | V8.2, V8.4 | Mitigated by design; M463-01 |
| T463-02 | Person isolation in one space (G2 points 1, 3; NFR-106) | I, T, E, S | A member removes or reads the owner's mark, or the reverse. A request names another person through a body, query, header or form member (`personId`) and the handler or binder honours it. The list flag reflects any person's mark. A response, problem body or URL carries a person id. | High (inherent: a household's shared space) | Person only from `ICurrentCaller.PersonId` (throws when unresolved), read after the tenant precondition; exactly two readers (R-463-3); the lookup and the `EXISTS` compare `PersonId == person`; no request binding (no `IAcceptsMetadata`, one route parameter, R-463-6); `PersonIdRefusingJsonConverter`; no DTO member of type `PersonId` (R-463-5). Bound by M463-01 | V8.2, V8.3, V14.2 | Mitigated by design; M463-01 |
| T463-03 | Who may mark, and the group's gates | E | A favourite route loses the entitlement or membership gate, gains skip metadata, or a `None`, `Invalid` or tenant-less platform-admin caller reaches the handler. `Ledger.Owner` is added by mistake and locks members out (an availability bug). | Medium | R-463-6: no `Ledger.Owner`, no `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`; the handler's tenant precondition; `PersonId` throws for a tenant-less caller. Bound by M463-01 (d) | V8.2, V8.3 | Mitigated by design; M463-01 |
| T463-04 | Cross-site mark and unmark (G2 point 7) | S, T | A page on another site makes the person's browser `PUT` or `DELETE` a mark. The unmark carries no `Decisya-Confirm` by design. | Low (own preference only; BFF antiforgery; `SameSite=Strict`; CORS locked to the BFF origin) | BFF antiforgery on every non-safe verb; `X-XSRF-TOKEN` from `apiFetch`; `LedgerOpenApi` marks it required; R-463-11 adds the four operations to `LedgerApiAntiforgeryTests`. Bound by M463-01 (e) | V3.5, V4.1 | Mitigated (existing); M463-01 |
| T463-05 | Parallel and repeated marks; a mark racing a rename, move or delete (G2 point 5; NFR-105, NFR-103) | T, D | Two marks per person and entry; a repeated request writes a record; a mark commits between a delete's `DeleteFavouritesOf…` and its row delete, so the delete fails with `23503` (a 5xx, a broken delete); a deadlock (`40P01`). The `23505` second guard matches the wrong name, or a broad `catch` turns any `DbUpdateException` into a 204 and hides a defect. A `23505` absorbed after the audit append commits a record for no change. | Medium (inherent) | Class 0 first in mark and unmark (R-463-1); pre-check under the lock at READ COMMITTED; partial unique keys including `person_id`; `UniqueViolation.Is` by exact index name, only on mark, before any audit append, then the transaction is disposed uncommitted; `23503` not mapped; no new wait edge (G2 Q2). Bound by M463-02 | V15.4, V2.3 | Mitigated by design; M463-02 |
| T463-06 | Marks removed by a delete; the `DELETE` grant (G2 point 4) | E, T | A favourite bulk delete loses the tenant predicate (outer, or in the `IN (SELECT id FROM subcategories …)` subquery) and removes another space's marks, or runs under `None`/`Invalid`. It runs before the locks or after the row delete. A moved-in sub-category keeps marks after its new parent's delete, which leaves a mark on a deleted entry. The grant reaches `category_books`, `payees`, `account_books` or `audit`. | Medium (inherent) | Tenant filter on `ExecuteDelete`; exact site list and call order (R-463-2); `NO ACTION` keys refuse a delete of a referenced row; per-table `TableGrant` (R-463-8); raw SQL banned. Bound by M463-03 | V8.2, V8.4, V13.2, V15.3 | Mitigated by design; M463-03 |
| T463-07 | Audit actions 24 and 25 and their migration (G2 point 6) | R, T, I | A mark commits without its record, or a no-op, a refusal or a failed write writes one. A record holds a name, the level or a person other than the actor. A code misses `IsLedgerAction`. The migration opens the closed set. | Medium | `AppendAsync(entry, tx)` before commit; subject = entry id; actor written by the writer; `IsLedgerAction` widened; both checks list exactly codes 1 to 25; the fault matrix of G1 ("A failure leaves the mark as it was"). Bound by M463-04 | V16.3, V16.4, V13.2 | Mitigated by design; M463-04 |
| T463-08 | Person id, names and entry ids in telemetry, logs, errors (NFR-104, NFR-106) | I | The raw person id reaches a log argument, span tag, metric tag, exception text or problem body. The likely paths are a `PersonId` passed to `LedgerLog`, a `Guid` copy logged, or an EF error log. A category name reaches the toggle's request or log. An entry id becomes a metric attribute. | Low (`PersonId.ToString()` is `***`; `IncludeErrorDetail = false`; R-463-10) | No `LedgerLog`/`LedgerTelemetry` member takes a `PersonId`; Ledger never reads `PersonId.Value`; metric tags stay operation, result, reason; names never in the path or body; the log scope's `user_id` is the keyed hash (ADR-0028 decision 7). Bound by M463-05 | V16.2, V16.5, V14.2 | Mitigated by design; M463-05 |
| T463-09 | The Postgres server's own log | I | A `23505` on `ux_category_favourites_*` or a `23514` on `ck_category_favourites_person` makes the server write a `DETAIL` line with the key or the failing row, which holds the raw `person_id`. `IncludeErrorDetail = false` keeps it out of the application, not out of the server log. | Low (both paths are unreachable under class 0 and the factory's `default(PersonId)` refusal; the server log is not shipped to the OTLP pipeline in Phase 1) | Class 0; the factory guard; the forced-`23505` test (M463-02 (c)) shows the application side stays clean. S463-02 (backlog) | V16.2, V14.2 | Accepted for S4; S463-02 |
| T463-10 | Class-0 contention and audit volume (G2 point 5, 6) | D | A member, or a stolen member session, toggles a star continuously, so every toggle holds the space's class-0 row and writes one audit row. The owner's renames and deletes wait, and `audit_records` grows. | Low (same household; a few indexed statements per toggle; at most 300 requests per 60 s per partition; the SPA ignores activation while in flight) | BFF rate limit; in-flight guard (R-W50); one record per effective change only. R-460-HOUSEHOLD covers the member as an adversary | V2.4, V4.1 | Accepted (R-460-HOUSEHOLD) |
| T463-11 | The SPA toggle and the favourites-first order (Story 2) | T, I | An optimistic pressed state shows a mark the server does not hold, or a stale one after another tab's change. A name reaches `title`, the URL, web storage or a client log through the toggle. A toggle is a `submit` button and saves the transaction. A double activation sends two writes. | Low (display only; the server is the authority) | No optimistic update; re-read rule 6; `type="button"`; names only as React text in `<bdi>`; `aria-disabled` in flight (R-W50, R-W51). Bound by S463-01 | V3.2, V14.3 | Mitigated by design; S463-01 |
| T463-12 | Retention of per-person rows and of the preference trail (G1 behaviour change 4) | I | `category_favourites.person_id` and the `ledger.favourite.*` audit records (actor plus entry id, a person's preference history) stay with no removal path. A later audit reader shown to an owner reveals a member's marks, against NFR-106. | Low (Phase 1 holds synthetic data only; no leave or closure operation exists yet; no audit read endpoint exists) | Never on the wire; tenant filter; two readers only; EP-10, EP-11 and EP-12 carry the removal and export (G2 G7 note); S463-03. R-463-STORE | V14.2, V8.2 | Accepted (R-463-STORE); S463-03 |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M463-01 (T463-01 to T463-04; fix-now): each favourite route keeps the full authorization chain, touches only the caller's own mark in the ambient space, and a foreign id learns nothing.**
G4 backend-dev (`CategoryEndpoints`, `SetFavouriteHandler`, `CategoryQueries`); G5.
- (a) **Two tenants, on the real host** (`Decisya.Api.Tests`, `LedgerEndpointPostgresTests.Categories.cs`, and a two-tenant case in `LedgerIsolationTests`):
  - Space B's person sends all four operations to space A's marked category and marked sub-category, and to an unknown, a deleted and a non-canonical id.
  - Each answer is a 404, byte-identical apart from `traceId`. This includes the unmark of a foreign id, which must not answer 204.
  - Space A's mark rows and audit count do not change, and space B's list holds no entry of space A.
- (b) **Two people, one space** (`LedgerIsolationTests` or a new `LedgerFavouriteIsolationTests`):
  - The owner and a member each mark the same entry. The member's unmark leaves the owner's mark, and the reverse.
  - Each person's `GET /categories` and `GET /categories/{id}` shows only their own flag.
  - The rename and move answers carry the caller's own flag.
- (c) **The person comes from the session only** (G1 "The person comes from the session only"):
  - One request of each verb carries another person's canonical id in a JSON body, in a `personId` query value and in an `X-Person-Id` header.
  - No mark of that person is created, removed or returned.
  - The body is not read: a small malformed JSON body gives the same 204 or 404 as no body. A body over the group's existing size limit keeps that limit's answer, whatever it is today.
  - R-463-3 (`LedgerActorReaderRuleTests`: exactly 7 readers, with the four red fixtures) and R-463-5 (`LedgerActorViewTests`: no `PersonId` member on any contract type) are green.
- (d) **Gates:**
  - R-463-6 (`EntitlementMarkerTests`) as written.
  - A non-member, a `None` tenant, an `Invalid` tenant and a plan without `ledger.transactions` are each refused with 403 before any ledger query (the unreachable-database host), with 0 rows and 0 audit records.
  - A member gets 204 on all four operations.
- (e) **Antiforgery:** `LedgerApiAntiforgeryTests` refuses one `PUT` and one `DELETE` on each path without `X-XSRF-TOKEN`, with 403 and nothing forwarded (R-463-11). The layer-1 E2E asserts the header, an empty body and no `Decisya-Confirm` on all four operations.

**M463-02 (T463-05; fix-now): mark and unmark serialize on class 0, one mark per person and entry, a repeat changes nothing, and only the exact index race is absorbed.**
G4 backend-dev (`SetFavouriteHandler`); G5 (`LedgerLockRuleTests`, `LedgerCategoryRuleTests`, `LedgerCategoryParallelTests` or a new `LedgerFavouriteParallelTests`).
- (a) R-463-1 as written. In `SetFavouriteHandler` the order is:
  1. tenant precondition;
  2. `PersonId`;
  3. `BeginTransactionAsync`;
  4. `CategoryBookLock.TakeAsync` equal to 1;
  5. the entry's `AnyAsync`;
  6. the own-mark lookup;
  7. the write, `AppendAsync`, commit.

  No `CategoryBooks.EnsureAsync` and no account lock.
- (b) NFR-105's matrices on real Postgres, 20 rounds each, fresh entries, for a category and for a sub-category:
  - 16 marks;
  - 16 unmarks;
  - 16 marks and 16 unmarks mixed;
  - 16 marks each from two people.

  Each round ends with at most one mark per person and entry, the exact audit counts of G1 (mixed: marks minus unmarks equals the mark count), 0 5xx and 0 `40P01`. Also: a category delete and a sub-category delete, each racing marks of the entry and of its sub-categories, and a rename and a move racing marks. In each, every mark is either a 404 or removed by the delete, no mark refers to a deleted entry (NFR-103), and there are 0 5xx and 0 `40P01`.
- (c) **Forced `23505` (the branch class 0 makes unreachable):**
  - An interceptor on the handler's `SaveChangesAsync` inserts the same person's mark through a second connection and commits it, before the handler's `INSERT`.
  - The mark answers 204, with exactly one row and **no** audit record for the handler's request. The handler's transaction is not committed.
  - Done once per level. A `23505` on any other constraint, and every `23503`, propagate as a 500 (G6 checks that the handler has no broad `catch`).
- (d) Repeats: `PUT` on a held mark and `DELETE` on a missing mark answer 204 with 0 writes and 0 audit records. An unmark of a deleted entry is a 404 (G2's G5 interpretation).

**M463-03 (T463-06; fix-now): the favourite deletes touch only the ambient space, run only under every lock and before the rows they reference, and `DELETE` reaches only the listed tables.**
G4 backend-dev (`CategoryRemoval`, both delete handlers, `MigrationRunner`); G5 (`LedgerCategoryRemovalTests`, `BulkStatementCallSiteRuleTests`, `LedgerCategoryRuleTests`, `MigrationRunnerIntegrationTests`, `LedgerRoleIntegrationTests`).
- (a) **Captured SQL** (the M460-02 (a) pattern, `LedgerCategoryRemovalTests`) of `DeleteFavouritesOfCategoryAsync` (both statements) and `DeleteFavouritesOfSubcategoryAsync`:
  - every `WHERE` holds `tenant_id`, **including the subquery** over `subcategories`;
  - under `None` each affects 0 rows of a seeded tenant, and under `Invalid` each throws before SQL.

  If EF drops the filter from the subquery, that is a stop point, never `IgnoreQueryFilters` or raw SQL.
- (b) R-463-2 as written: 6 `ExecuteDelete` sites, 5 `ExecuteUpdate` sites; each new member is referenced only by its delete handler, after `TakeAllInOrderAsync` and before `DeleteSubcategoriesOfAsync`, `DeleteSubcategoryAsync` and `DeleteCategoryAsync`.
- (c) Behaviour on the real host:
  - A category delete removes both people's marks of the category and of every sub-category it holds at delete time, including one moved in earlier.
  - A sub-category delete removes only its own marks.
  - Space B's marks of the same shape stay, and each delete writes exactly one audit record.
  - A new entry with the deleted entry's name is nobody's favourite.
- (d) R-463-8 as written: `DELETE` succeeds on exactly `accounts`, `transactions`, `categories`, `subcategories` and `category_favourites`. `category_books`, `payees`, `account_books` and `audit.audit_records` refuse it with 42501. `role_table_grants` match exactly after a re-run.

**M463-04 (T463-07; fix-now): one record of ids only per effective change, none otherwise, the catalog stays closed, and a failure leaves the mark as it was.**
G4 backend-dev (`AuditAction`, converter, `AuditWriter.IsLedgerAction`, `AuditDbContext`, `SetFavouriteHandler`); main session (the Audit migration and its script); G5 (`AuditModelAndRegistrationTests`, `AuditWriterTests`, `AuditActionFamilyScanTests`, `LedgerAuditTests`, the `LedgerFaults` fault matrix).
- (a) R-463-7 as written. Both catalog checks list exactly codes 1 to 25, read from the database catalog after the migration, not only from the EF model. The migration and its `deploy/sql/audit` script drop and re-add both checks in one migration transaction, with F341-03's rollback wording.
- (b) One record per effective mark or unmark. The subject is the entry id, the actor is the caller (written by the writer), and the record holds no name, level, feature key or other person. No record is written for a no-op, a 403, a 404, the forced-`23505` path or a failed write.
- (c) The fault matrix, for each verb at each level: the audit append throws (`ThrowAfterAppendWriter`), or the commit throws (`ThrowOnCommitInterceptor`). In each case the mark state is unchanged, there is 0 audit records and no 204.

**M463-05 (T463-08; fix-now): no person id, name or entry id leaves the Ledger through any outward channel.**
G4 backend-dev (`LedgerLog`, `LedgerTelemetry`, the DTOs); frontend-dev (the toggle and client); G5 (`LedgerTelemetryTests`, `PersonalDataLogRuleTests`, `PersonIdExposureTests`, `LedgerPersonalDataTests`, the NFR-104/NFR-106 canaries).
- (a) **The canary run** (G1 "Nothing private leaves the ledger"):
  - Two people and a category and sub-category with canary names.
  - Each verb at each level, a success, a no-op and a refusal (403, 404), plus the forced `23505` and both faults of M463-04 (c).
  - Across that run, no captured log record, exception text, span, span event, metric tag, problem body or URL holds:
    - either person's raw id, in its `D` form or its `N` form;
    - a canary name;
    - an entry id as a metric attribute.
  - The audit rows hold no canary name.
- (b) R-463-10 and R-463-5 as written. `PersonIdExposureTests` sweeps the four operations and the list answer of each person (R-463-11), and no tenant-facing response holds either person id.
- (c) `LedgerDbContextOptions` keeps `IncludeErrorDetail = false`. No `EnableSensitiveDataLogging` appears in the Ledger, the Api or the migrator (G6 checks the source).

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S463-01 | **Screen evidence for the toggle (T463-11).** Extend #461's E2E: (a) `e2e/storage.spec.ts`: after a mark and an unmark on the page and in both forms, no canary name and no person id is in `document.title`, `location.href`, `history.state`, `localStorage` or `sessionStorage` (M461-01 (c)); (b) for each of 204, 404, 500, 429, 401 and 403, the pressed state after the outcome equals the stubbed list answer, never the requested state, and a double activation sends one write (G2 E2E layer 1). | **fix-now** (Low; a few cases in test files this PR changes) |
| S463-02 | **Postgres server log (T463-09).** The `DETAIL` of a unique or check violation on any table that holds `person_id` or a name writes the raw value to the server log. Before the first deploy, set the deploy's Postgres logging so `DETAIL` lines of client errors are not kept beyond the container's log retention, or are not shipped. This applies to the #460 name keys too. | **backlog**: one #243 line at G7 (an input to the deploy logging work) |
| S463-03 | **Erasure, export and the audit reader (T463-12).** EP-10 and EP-12 delete the person's or space's `category_favourites` rows. EP-11 decides on export. ADR-0028 decision 9's table gains the table. The future audit reader shows `ledger.favourite.mark`/`unmark` records only to their own actor, or not at all, so it cannot break NFR-106. | **backlog**: extend the S460-05 #243 item at G7; Marco records it on EP-10, EP-11, EP-12 (G2's G7 note) |

## Residual for Marco (accepted by name at G7)

**R-463-STORE (T463-12): who marked what stays stored, with no removal path, until EP-10 and EP-12.** The full scope:
- each `category_favourites` row holds a person id, an entry id and the time;
- each effective mark or unmark leaves an audit record with the actor, the entry id and the time;
- together they give a person's preference history in a space.

The data is never shown to anyone, the person included (they see only their current flags). It is removed with the entry when the entry is deleted; the audit records stay. In Phase 1 no person can leave a space and no account can be closed, so no row can outlive its person's membership yet. All data is synthetic.
- **Prevented by:** no wire member, problem body or URL carries a person id (M463-05); the tenant filter and the two pinned readers (M463-01); no audit read endpoint exists.
- **Detected by:** nothing at runtime. The personal-data catalogue (`PersonId`) and S463-03's backlog item are the record that the obligation exists.
- **Contained by:** EP-10, EP-11 and EP-12, before any non-synthetic tenant.
- **My recommendation: accept.** Risk: if EP-10 or EP-12 ships without the table, a person who leaves keeps rows in the space, and anyone with database access can read their preferences. A future audit reader built without S463-03 would show one member's marks to another. Both are caught only if S463-03 reaches those epics' G2 and G3.

R-460-HOUSEHOLD still covers T463-10 (a member's toggling as contention); it needs no new acceptance.

## G2's seven points, rated

| # | Point | Rating | Needs |
| --- | --- | --- | --- |
| 1 | Per-person data in a household space; only the caller's flag on the wire | High inherent (T463-02) | **MUST** M463-01 (b), (c); M463-05 |
| 2 | BOLA on four by-id routes; one 404; composite keys | High inherent (T463-01) | **MUST** M463-01 (a) |
| 3 | Person from the session only | High inherent (T463-02) | **MUST** M463-01 (c) |
| 4 | The `DELETE` grant and the bulk deletes under the delete's locks | Medium inherent (T463-06) | **MUST** M463-03 |
| 5 | Class-0 serialization, no new deadlock edge | Medium inherent (T463-05); the contention itself Low (T463-10) | **MUST** M463-02; R-460-HOUSEHOLD |
| 6 | Audit volume and content | Medium (T463-07); the preference trail Low (T463-12) | **MUST** M463-04; R-463-STORE |
| 7 | Antiforgery on `PUT` and `DELETE`; no `Decisya-Confirm` on unmark | Low (T463-04) | **MUST** M463-01 (e) |

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs any of these:
  - `IgnoreQueryFilters`, raw SQL, `PersonId.Value` or `ToCanonicalString()` in the Ledger;
  - a third reader of `ICurrentCaller.PersonId`;
  - a request body, query or header on a favourite route;
  - a cascade, another bulk site, or a mapped `23503`;
  - a broad `catch` in `SetFavouriteHandler`;
  - a package, or a BFF, AppHost or configuration change.

  G2's five stop points stand.
- G6 checks:
  - G2's G6 items;
  - the call order in `SetFavouriteHandler` and in both delete handlers (M463-02 (a), M463-03 (b));
  - `UniqueViolation.Is` with each level's exact index name, only on the mark path, before the audit append (M463-02 (c));
  - the captured SQL of the subquery (M463-03 (a));
  - the catalog checks read from the database and the rollback wording (M463-04 (a));
  - no `EnableSensitiveDataLogging` (M463-05 (c));
  - no optimistic pressed state in the SPA;
  - R-463-1 to R-463-11, R-W50 to R-W52 and the M463 tests above, mapped by name;
  - `Directory.Packages.props`, the lock files, `package.json` and `package-lock.json` unchanged;
  - the dependency audit output from the orchestrator, clean.
- Documents checked for G3: the manifest, the G1 and G2 notes and the NFR rows hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own.
