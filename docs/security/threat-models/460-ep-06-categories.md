<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #460 -->
# Threat delta: categories and sub-categories, the choice on a transaction (issue #460, EP-06, slice S1)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/460.md` (Full tier, host run; Marco's G0 and his G2 answer "approve DP-1, DP-2 and DP-3 as recommended": #460 is S1 only, a balance adjustment carries no category, "Uncategorized" is refused too);
  - G1 `docs/requirements/460-ep-06-categories.md` (D1 to D14, A1 to A15, Stories 1 to 5 and the server rows of Story 7), NFR-103 and NFR-104 in `docs/requirements/nfr.md`;
  - G2 `docs/architecture/460-ep-06-categories.md` (the data model, lock classes 0 to 5, delete semantics, the API table, R-460-1 to R-460-15, the stop points and "Notes for later gates");
  - parent model `413-ledger-transactions.md`. Its MUSTs M413-01 to M413-05 still bind; this file adds only what #460 changes.
  - Checked for facts only: `src/Modules/Ledger/Decisya.Modules.Ledger/Domain/AccountName.cs` (refuses only `UnicodeCategory.Control`, tested per UTF-16 unit; a surrogate pair is skipped without a category test); `Infrastructure/LedgerDbContextOptions.cs` (forces `IncludeErrorDetail = false`, M413-04 (d) landed); `Endpoints/LedgerEndpoints.cs` (the delete's id-then-confirmation order, one ordinal `delete` value, `LimitBody`).
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md`; `git status --porcelain` shows the manifest modified (the orchestrator's). No code exists yet.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T460-xx (threats), M460-xx (MUSTs), S460-xx (SHOULDs), R-460-xx (residuals for Marco). R-460-1 to R-460-15 without a letter are G2's architecture rules.
- Dependency audit: no output was given in my brief, so it is reported missing. S1 adds no package (G2, "Packages: none"), so this does not change G3; G6 needs the orchestrator's `dotnet list package --vulnerable --include-transitive` and `npm audit` output.
- Key change: none (no trust file, `lock.*` or `usage.project_id` in the diff).
- Reviewer: security-reviewer agent, 2026-12-27, G3. Reads only; no network fetch; the manifest is not edited.

## Verdict

**PASS-WITH-NOTES.** No High is open, and nothing blocks G4.

- The surface reuses the chain #341 and #413 proved: the `ledger.transactions` entitlement, the membership gate, the tenant filter, `Ledger.Owner` on destructive routes, one generic 404, antiforgery at the BFF and `Decisya-Confirm` for intent. The composite `(tenant_id, …)` foreign keys make a cross-space reference impossible in the database, also through a bug.
- The stored-choice model (sub-category id only, category derived) is the right call for security as well: a move writes one row, no cascade writes transaction rows outside a lock, and "a sub-category of another category" cannot be stored.
- The new widening is the second set of bulk writes to `transactions` (`CategoryRemoval`) and `DELETE` on `categories` and `subcategories`. Both bypass the `SaveChanges` guard, so the tenant predicate must be proven on the captured SQL (M460-02), as for the purge.
- I found three small gaps in the design. All three are fix-now in files this PR creates:
  - **Format characters outside the BMP.** If `CategoryName` copies `AccountName`'s per-unit loop, tag characters (U+E0001, U+E0020 to U+E007F) and the other supplementary `Cf` characters pass D8's refusal (M460-04 (a)).
  - **U+2028 and U+2029.** They are `Zl`/`Zp`, not `Control`, so A1's "line breaks refused" does not hold for them (M460-04 (b)).
  - **`NameKey` is not `[Sensitive]`.** The derived key is the same personal data as `Name` (M460-05 (a)).
- One G2 claim is inaccurate, with no security effect beyond waits (T460-07). A move changes `subcategories.category_id`, which sits in the non-partial unique index `ux_subcategories_tenant_category_name_key`. Postgres therefore takes `FOR UPDATE` on the row, not `FOR NO KEY UPDATE`. A rename very likely does the same through `name_key`, and certainly does under the generated-column fallback. That mode conflicts with the `KEY SHARE` of a transaction write's foreign-key check, so assign-versus-move and assign-versus-rename **wait** on each other briefly. I walked the lock graph again: no cycle arises, because the waiter only holds class 0, which no transaction writer needs. M460-03 asks G5 to put these races in the NFR-103 matrix.

Five MUSTs bind G4 and G5. Two residuals go to Marco at G7, both Low and both accepted product decisions.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted; S1 adds no screen)"]
    cli["Caller: owner or member of the space<br/>(or a stolen session)"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["antiforgery on every non-safe verb, rate limit,<br/>copies Decisya-Confirm, strips Cookie/XSRF"]
  end
  subgraph TB3["Decisya.Api process"]
    ep["CategoryEndpoints (9 routes) + transaction create/edit<br/>4 KiB body, strict JSON, ids parsed 'D', Ledger.Owner on rename/move/delete"]
    nm["CategoryName: trim, 1..80 scalars, no Cc/Cf, reserved keys,<br/>Key = NFC + ToLowerInvariant"]
    h["Handlers: CategoryBookLock (class 0), AccountBookLock (1),<br/>AccountLock.TakeAllInOrderAsync (2), CategoryRemoval (bulk),<br/>CategoryChoiceResolver"]
    aud["Audit: 7 new actions, subject = entry id only"]
  end
  subgraph TB4["Postgres, schema ledger, role decisya_ledger"]
    cat[("categories, subcategories<br/>name + generated name_key; S, I, U, + DELETE")]
    cb[("category_books<br/>lock + offer state; S, I, U; no DELETE")]
    tx[("transactions<br/>+category_id, +subcategory_id, composite FKs NO ACTION")]
    ar[("audit.audit_records<br/>INSERT only")]
  end
  cli -- "cookie + X-XSRF-TOKEN (+ Decisya-Confirm on DELETE); names only in bodies" --> proxy
  proxy -- "Bearer" --> ep --> nm --> h
  h -- "class 0 first" --> cb
  h -- "B3 one transaction, READ COMMITTED" --> cat
  h -- "bulk clear (delete only, under every account lock)" --> tx
  h -- "same transaction" --> aud --> ar
```

- **TB1 to TB3:** the mechanisms are unchanged. New are the second kind of free text shared between members (entry names, shown to every member and, from S2, on every register line), by-id routes over two new object types, and body ids that point at those objects from a transaction.
- **B3:** the role gains `DELETE` on `categories` and `subcategories`. `CategoryRemoval` adds two `ExecuteUpdate` sites on `transactions` and `ExecuteDelete` sites on the new tables, all outside the `SaveChanges` guard.
- **URLs carry ids only.** Names travel only in `POST`/`PUT` bodies and in responses, which keeps them out of the edge access log.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T460-01 | By-id routes (get, rename, delete a category; create under, rename, move, delete a sub-category), the move target, `categoryId`/`subcategoryId` on transaction create and edit | I, T, E | A caller in space B reads or changes space A's entries by id (BOLA). Or a business refusal (`category_unchanged`, `category_name_in_use`, `subcategory_limit_reached`) answered for a foreign parent or target tells "exists elsewhere" from "missing". Or a transaction points at another space's entry. | High (inherent) | Tenant filter on every pre-read, lock and load; class-0 lock affects 0 rows outside the ambient space; one generic 404 for foreign, deleted, unknown and malformed ids; one `category_unavailable` body for every bad choice; business refusals only after the filtered load of **both** the sub-category and the target; composite foreign keys `NO ACTION`. Bound by M460-01 | V8.2, V8.4 | Mitigated by design; M460-01 |
| T460-02 | Owner versus member | E | A member renames, moves or deletes (owner-only, A9), or `Ledger.Owner` slips onto create, list, get or the transaction routes and locks members out. A category route loses the entitlement or membership gate. | Medium | R-460-6: `Ledger.Owner` exactly on rename, move and delete at both levels; every route keeps the group's entitlement policy and membership gate; no skip metadata. The owner check reads the server-side membership, never a request value. Bound by M460-01 (c) | V8.2, V8.3 | Mitigated by design; M460-01 |
| T460-03 | A member, or a stolen member session, fills the space | T, D | A member creates the 5 categories and 25 sub-categories, so the owner cannot add their own. A member plants names that look like the owner's (T460-06). | Low (same household; the owner deletes; the audit names the actor) | Owner-only delete; per-space limits; audit per create with the actor; BFF rate limit. R-460-HOUSEHOLD | V2.4, V16.3 | Accepted (R-460-HOUSEHOLD) |
| T460-04 | `CategoryRemoval` bulk writes to `transactions` and the `ExecuteDelete` sites on the new tables | E, T | A bulk statement carries no `tenant_id` predicate (outer or in the `IN (SELECT … FROM subcategories …)` subquery), or runs under a `None` or `Invalid` tenant, and clears or deletes another space's rows. It writes a transaction row whose account it does not hold, breaking #413's lock invariant. A further bulk site appears. The `version` or `last_edited_by` columns change (A5). | Medium (inherent) | The filter applies to `ExecuteUpdate`/`ExecuteDelete` (null parameter under `None`, a throw under `Invalid`); exact site list (R-460-1); `CategoryRemoval` referenced only by the two delete handlers, after `TakeAllInOrderAsync` (R-460-2); raw SQL banned; NO ACTION foreign keys refuse a delete of a still-referenced row. Bound by M460-02 | V8.2, V8.4, V15.3 | Mitigated by design; M460-02 |
| T460-05 | `DELETE` grants on `categories` and `subcategories` | E, T | The grant reaches `category_books`, `payees`, `account_books` or `audit`. A bug or injection deletes another tenant's entries (the role has no row-level security). | Medium (inherent) | Per-table `TableGrant` (R-460-8); raw SQL banned (`CrossTenantQueryRule`, `RawAdoNetRule`); the foreign keys from `transactions` refuse to delete a referenced row, even across tenants. Bound by M460-02 (c) | V8.2, V13.2 | Mitigated by design; M460-02 |
| T460-06 | Entry names (free text shared with every member) | S, T, D | (a) Bidi controls, zero-width characters or tag characters disguise a name or reorder text around it. Tag characters and the other supplementary `Cf` characters pass if `CategoryName` copies `AccountName`'s per-unit loop. (b) U+2028/U+2029 pass `UnicodeCategory.Control`, against A1. (c) A lone surrogate reaches `Normalize`, which throws, or Npgsql's encoder; either gives a 500. (d) Names that look alike (Cyrillic "а" in "Bills", "Uncаtegorised") or that render empty (U+3164, U+115F, U+1160, U+FFA0, U+2800, combining marks or variation selectors only) defeat D8's uniqueness to the eye. (e) .NET and Postgres case mappings disagree for a character, and two keys the user sees as equal are stored. (f) Markup in a name runs on screen (S2). | (a), (b), (c) Low, fix-now; (d) Low; (e) Low (a uniqueness slip, no security effect); (f) Low (S2) | (a) Category taken per **scalar** (`Rune.GetUnicodeCategory` or `CharUnicodeInfo.GetUnicodeCategory(string, int)`). (b) `LineSeparator` and `ParagraphSeparator` refused. (c) Validation before `Key` is computed. (d) S460-01 refuses names with no visible character; look-alikes are accepted (R-460-HOUSEHOLD). (e) The unique index is the authority; R-460-12 parity corpus; a fallback `ck_*_name_key` violation (23514) maps to `category_name_invalid`. (f) Stored as typed, React text only, `<bdi>`/`isolatedText` in S2 (S460-04). Bound by M460-04 | V1.2, V1.3, V2.2 | Fix-now in M460-04; S460-01 fix-now; (d) look-alikes accepted |
| T460-07 | Locks under concurrency (NFR-103) | T, D | Limits passed by parallel creates or moves; a deadlock (`40P01`, a 5xx) between a delete, a move or rename, and transaction writes; an assignment validated against a sub-category's old parent stores a pair that no longer matches. G2 assumes rename and move take `FOR NO KEY UPDATE`. A move changes `category_id`, a column of the non-partial unique index `ux_subcategories_tenant_category_name_key`, so Postgres takes `FOR UPDATE`. A rename very likely does too, through `name_key`. Either then waits on the `KEY SHARE` of in-flight transaction writes. | Low | Class 0 before every count; deletes take 0, then 1, then every account in ascending ordinal order, one statement each; transaction writes never wait on class 0. With `FOR UPDATE` the wait graph still has no cycle: the waiter holds only class 0, which no transaction writer needs, and `KEY SHARE` requesters are compatible with each other. The pair is never stored twice, so a race only changes which category is shown (Story 4). `23505` maps to `name_in_use`, and `23503` on the transaction keys maps to `category_unavailable`. Bound by M460-03 | V15.4, V2.3 | Mitigated by design; M460-03 adds the rename and move races to the matrix |
| T460-08 | A category or sub-category delete holds the account book and every account | D | While the delete runs, the space's transaction writes, purges and account commands wait. On Pro (EP-03), with many accounts and a category used by many thousands of transactions, the hold grows with the bulk update. An owner, or a stolen owner session, repeats creates and deletes. | Low (Free: at most 2 accounts and a few indexed statements; owner only; the space harms only itself) | Owner-only route; the confirmation header; the BFF rate limit; indexed bulk updates (`ix_transactions_tenant_category`, `ix_transactions_tenant_subcategory`). S460-02 (lock timeout) and S460-03 (EP-03 weighs the Pro case) | V15.4, V2.4 | Accepted for S1; S460-02, S460-03 (backlog) |
| T460-09 | Delete confirmation and antiforgery | S, T | A cross-site `POST`, `PUT` or `DELETE`. A delete without intent: a missing, repeated or variant `Decisya-Confirm`. The header is mistaken for a CSRF control. | Low | The BFF antiforgery check on every non-safe verb; `SameSite=Strict`; CORS locked to the BFF origin; the header is intent only, checked after the id parse and before any query with #413's exact rule (one value, ordinal `delete`). Bound by M460-01 (e) | V3.5, V4.1, V2.3 | Mitigated (existing); M460-01 |
| T460-10 | Names in audit, logs, spans, metrics, problem bodies, URLs (NFR-104) | I | A name, or its lowercased key, reaches a record. The likely paths: a `23505` on a name key, whose Postgres `Detail` quotes `(tenant_id, name_key)=(…, bills)`, which EF logs at Error; a `23514` whose `Detail` holds the failing row; a refusal body or an exception message that echoes the name; `NameKey` logged as a scalar without `[Sensitive]` (NFR-62 counts that as a finding); a span tag or a log of the request. | Low (`IncludeErrorDetail = false` is already forced) | `[Sensitive]` on `Name` **and `NameKey`** (entity), on request and DTO names; problem bodies with `code` only, plus `limit` on the two limit refusals; `LedgerLog` takes no name; spans tagged with tenant and result only; audit holds ids only (a move without the category id). Bound by M460-05 | V16.2, V16.5, V14.2 | Fix-now part in M460-05 |
| T460-11 | Audit of the seven new actions | R, T | A write commits without its record, or a refusal writes one; a new action misses `IsLedgerAction`, so a `None` ambient or an empty subject passes. Or the record holds content: a name, the old or new name, the target category on a move, a count. A bulk clear writes one record per transaction (A5). | Medium | One transaction, `AppendAsync(entry, tx)` before commit; `IsLedgerAction` widened; catalog checks list codes 1 to 21; subject is the entry id only; no record per cleared transaction. Bound by M460-05 (c) | V16.3, V16.4 | Mitigated by design; M460-05 |
| T460-12 | Input boundary | T, D | Bodies over 4 KiB; unknown members (`tenantId`, `id`, `colour`); a non-canonical, empty or array id; `subcategoryId` without `categoryId`; the edit omitting the two required members, so an old client silently clears a choice; a category on a balance adjustment (DP-2). | Low | `LimitBody(4096)` with #341's fallback; `LedgerJson.Options`; ids by `Guid.TryParseExact("D")`; `body_invalid` before any query; required-nullable members on the edit; `ck_transactions_category_choice` and `ck_transactions_adjustment_category`. Bound by M460-04 (d) | V2.2, V4.1, V4.2 | Mitigated by design; M460-04 |
| T460-13 | Limits (Story 1 "no trial, override or setting") | E, T | A configuration value, plan, trial, override or request member lifts the 5 × 5 limits before EP-03. | Low | Constants only in `CategoryLimits`, read only through `CategoryLimitCheck` (R-460-11); R-L6 (no configuration in Ledger); no `FeatureKeys` reference before EP-03. Bound by M460-03 (a) | V2.4, V13.2 | Mitigated by design |
| T460-14 | An irreversible delete (D4) | T, R | A stolen owner session deletes every category; every transaction becomes uncategorised for good, because there is no undo. Transactions themselves survive. | Low (D4, Marco's decision; classification only, no transaction lost) | Owner only; antiforgery; the confirmation header; audit with the actor; backups. R-460-HOUSEHOLD | V8.3, V16.3 | Accepted (D4, R-460-HOUSEHOLD) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M460-01 (T460-01, T460-02, T460-09; fix-now): every category route and every choice keeps the authorization chain, and a foreign id learns nothing.**
G4 backend-dev (`CategoryEndpoints`, the handlers, `CategoryChoiceResolver`, `CategoryQueries`); G5 (`Decisya.Api.Tests`, `Decisya.Bff.Tests`, `Decisya.Modules.Ledger.Tests`).
- (a) For a foreign, deleted, unknown or malformed category or sub-category id, every by-id route gives one generic 404, byte-identical apart from `traceId`. This holds even when the body would otherwise give `category_unchanged`, `category_name_in_use`, `subcategory_limit_reached` or `category_name_invalid` after the load. The move resolves the sub-category **and** the target through the filter before any name or limit check. Creating under a foreign parent is 404 before the limit or name check. G5 sends a foreign id with each such body on the real host.
- (b) Transaction create and edit: a category or sub-category of space B, a deleted or unknown id, and a sub-category of another category of the same space all give one identical `category_unavailable` body, after the account's filtered load. Nothing is stored and no audit record is written. The two-tenant matrix of Story 7 runs on the real host (read, rename, move, delete, assign, create under, move into), and space A's rows, transactions and audit count stay unchanged.
- (c) R-460-6 as written: `Ledger.Owner` on exactly the four rename, move and delete routes at both levels, and on no create, list, get or transaction route. Every route keeps the entitlement policy and the membership gate; none carries skip metadata. A member gets 403 with 0 database writes. A non-member and a `None` or `Invalid` tenant are refused before any ledger query (unreachable-database host). No Ledger type carries `[AllowCrossTenant]` (R-460-7).
- (d) Every new foreign key is composite on `tenant_id` with `NO ACTION`, asserted in the database catalog, not only the EF model (R-460-4). The database refuses a transaction that points at another space's row.
- (e) `Decisya.Bff.Tests` refuses one `POST` (create), one `PUT` (rename or move) and one `DELETE` without `X-XSRF-TOKEN`, with 403 and nothing forwarded. One case shows `Decisya-Confirm` reaching the Api. Both deletes apply #413's exact header rule (M413-05 (b)): a missing, empty, repeated or comma-joined value is `confirmation_required`, before any query.

**M460-02 (T460-04, T460-05; fix-now): the bulk statements touch only the ambient space, and only under every account lock; `DELETE` reaches only the listed tables.**
G4 backend-dev (`CategoryRemoval`, `CategoryBookLock`, `AccountLock.TakeAllInOrderAsync`, `MigrationRunner`); G5 (`BulkStatementCallSiteRuleTests`, `LedgerLockRuleTests`, `MigrationRunnerIntegrationTests`).
- (a) G5 captures the SQL of `CategoryBookLock.TakeAsync`, both `Clear*Async` methods and each `Delete*Async` method once. Every `WHERE` holds `tenant_id`, **including the subquery** over `subcategories` in `ClearCategoryAsync`. Under `None` each affects 0 rows of a seeded tenant; under `Invalid` each throws before SQL. If EF drops the filter from the subquery, that is G2's stop point, never `IgnoreQueryFilters` or raw SQL.
- (b) R-460-1 and R-460-2: the exact bulk-site lists; `CategoryRemoval` and `TakeAllInOrderAsync` are referenced only by the two delete handlers; in each handler the call order is class 0, the account book, every account, then `CategoryRemoval`. The clears write neither `version` nor `last_edited_by` (A5). They cover live, pending and expired-unpurged rows, and a later undo returns the transaction uncategorised.
- (c) R-460-8: `DELETE` succeeds on exactly `accounts`, `transactions`, `categories` and `subcategories`. `category_books`, `payees`, `account_books` and `audit.audit_records` refuse it with 42501. `role_table_grants` match exactly.

**M460-03 (T460-07, T460-13; fix-now): the limits hold and nothing deadlocks under the races that actually wait.**
G4 backend-dev (the handlers, the error mapping); G5 (NFR-103 matrices).
- (a) Every create and move counts after class 0. G1's matrices run for 20 rounds on fresh spaces with 0 5xx and 0 `40P01`: creates from 0, 4 and 5 at both levels, moves with creates, deletes with assignments, creates and moves. R-460-11 holds.
- (b) **Added:** a rename of a category, and a move of a sub-category, each racing 16 transaction creates or edits that assign that entry (20 rounds), with 0 `40P01` and 0 5xx. In the move race no transaction ends with a pair that disagrees with the sub-category's parent. The architect corrects G2's Q3 sentence: a move changes a column of a non-partial unique index, so it takes `FOR UPDATE` and waits on in-flight assignments.
- (c) A `23505` on either name-key index maps to `category_name_in_use`. A `23503` on `fk_transactions_category` or `fk_transactions_subcategory` during a transaction write maps to `category_unavailable`. Any other `23503` propagates, and the 0-5xx rows expose it, as G2 intends.

**M460-04 (T460-06, T460-12; fix-now): a name is checked per Unicode scalar, before its key, and every refusal is a 400.**
G4 backend-dev (`Domain/CategoryName`, `CategoryEndpoints`); G5 (unit, R-460-12).
- (a) `CategoryName` takes the category of each **scalar** (`Rune` or `CharUnicodeInfo.GetUnicodeCategory(string, int)`), not of each UTF-16 unit. It refuses `Format`, so the supplementary `Cf` characters fail too: U+E0001, U+E0020 to U+E007F, U+1D173 to U+1D17A, U+13430 to U+1343F, U+1BCA0 to U+1BCA3. G5's corpus includes one of each, with every BMP character of Story 1's list.
- (b) `LineSeparator` (U+2028) and `ParagraphSeparator` (U+2029) are refused, besides `Control` (A1: line breaks).
- (c) The checks run in `AccountName`'s order (length in UTF-16 units first, then the scalar scan with the lone-surrogate refusal), and only then is `Key` computed, so `Normalize` never sees invalid UTF-16. The reserved keys are exactly `uncategorised` and `uncategorized` (DP-3), compared on the key. If G4 takes the generated-column fallback, a `23514` on `ck_categories_name_key` or `ck_subcategories_name_key` maps to `category_name_invalid`, never a 500.
- (d) Each refusal in Story 1's outline and T460-12 is a 400 with `code` only, before any query: an over-length or unknown-member body, a non-canonical id, `subcategoryId` without `categoryId`, an edit without the two members, a choice on a balance adjustment's route (the members are unknown there). `ck_transactions_adjustment_category` refuses it in the database as the second layer.

**M460-05 (T460-10, T460-11; fix-now): no name or key leaves the Ledger tables, and audit records hold ids only.**
G4 backend-dev (entities, `LedgerLog`, `LedgerTelemetry`, `AuditAction`, converter, `AuditWriter`); main session (the Audit migration and script); G5 (canaries, `AuditModelTests`, `AuditWriterTests`, `PersonalDataLogRuleTests`).
- (a) `[Sensitive]` on `Category.Name`, `Subcategory.Name` **and both `NameKey` members**, on `CategoryNameRequest.Name` and the two DTO names (R-460-13 extended). Both columns go into the personal-data catalogue's free-text category (NFR-62).
- (b) The NFR-104 canary (a distinctive name at both levels, and its lowercase key) appears in no audit column, captured log record or exception text, span, span event, metric tag, problem body or URL. The run covers each write, a success and a refusal of each, **the 16-way same-name race (the `23505` path and EF's `SaveChangesFailed` record)** and one forced check violation. `LedgerDbContextOptions` keeps `IncludeErrorDetail = false` (the #413 test stays green).
- (c) `IsLedgerAction` lists the seven new actions. The writer matrix over `Enum.GetValues<AuditAction>()` proves subject required, no feature key, and ambient `Tenant` equal to the entry's tenant. The catalog checks list exactly codes 1 to 21. One record per successful write, with the entry id as subject (a move holds no category id); none for a refusal, a read, a second delete or a cleared transaction. The Audit migration and its `deploy/sql/audit` script carry F341-03's rollback wording.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S460-01 | **Refuse a name with no visible character (T460-06 (d)).** After trimming, a name made only of combining marks (`NonSpacingMark`, `EnclosingMark`), variation selectors (U+FE00 to U+FE0F, U+E0100 to U+E01EF) and the fillers U+115F, U+1160, U+3164, U+FFA0 and U+2800 is `category_name_invalid`. This stays within D8's intent (a name that cannot be told apart). Look-alikes across scripts stay allowed (R-460-HOUSEHOLD). | **fix-now** (Low; a few lines in the new `CategoryName`). If Marco reads it as a product change, it goes to #243 instead |
| S460-02 | **Lock timeout (T460-08).** Extend S341-02/S413-06's #243 item: a category delete now holds the account book and every account of the space, so the `lock_timeout` with a generic 503 covers it. | **backlog**: edit the existing #243 item at G7 |
| S460-03 | **The Pro case (T460-08).** EP-03's G3 weighs a delete across many accounts and a heavily used category, and the `GET /categories` answer at the 200 × 100 ceiling: up to 20,000 entries with counts, several MB in one response. Paging the list, or a lower sub-category ceiling, is EP-03's call. | **backlog**: one #243 line at G7, input to EP-03's G3 |
| S460-04 | **S2 screens (T460-06 (f)).** S2's threat model carries these: names in `<bdi>`/`isolatedText`, React text only, no `dangerouslySetInnerHTML`, no name in the title, URL, storage or a client log (NFR-104's screen rows), and a delete dialog count taken from the list. | **backlog**: S2's G3 input |
| S460-05 | **Erasure and export (T460-10).** EP-11 (export) and EP-12 (wipe, closure) must cover `categories` and `subcategories` (`name` and `name_key`). A category delete is a hard delete: dead tuples, WAL and backups keep the name until vacuum and their own retention, as R-413-RET states for transactions. | **backlog**: extend the S413-04 #243 item at G7 |

## Residuals for Marco (accepted by name at G7)

**R-460-HOUSEHOLD (T460-03, T460-06 (d), T460-14): within one space, a member can take every category place and plant look-alike names, and an owner (or a stolen owner session) can remove every category for good.**
- **Prevented by:** membership, the owner policy on delete, antiforgery, `SameSite=Strict`, the BFF rate limit, the per-space limits.
- **Detected by:** the audit records (actor, entry id, time, trace id), with no alert.
- **Contained by:** the owner's delete for planted entries; backups for a mass delete. No transaction is ever lost (D4); only its classification is.
- **My recommendation: accept.** Members creating is AC-06-1, delete without undo is D4, and confusable detection would need a UTS #39 skeleton table, which means a new package or a hand-kept table. Risk: in a household with an untrusted member, a look-alike category can lead the owner to assign the wrong one. The audit shows who created it, but not what it was called.

No other decision is open.

## For S3 and S4 (not rated here)

- **S4 favourites:** `category_favourites.person_id` is personal data under ADR-0028. It must never be on the wire, and no route may return or count another person's marks; `PersonId` is read only from `ICurrentCaller` (R-460-15). The table needs `DELETE` (a third grant) and an entry in the personal-data catalogue. EP-10 (leaving a space) and EP-12 (closure) must remove a person's marks. The unmark `DELETE` routes carry no confirmation header by design, but antiforgery still applies. The 16-way mark race needs the partial unique index's `23505` mapped to a no-op.
- **S3 starter set:** the accept and decline routes are owner-only. The accept is one transaction under class 0, and the language is an allow-list checked before any query. The 16 names are constants, so no free text arrives. A member's first create withdraws the offer under S1's rule (A13); S3's G1 confirms that a member may do this. Audit subject: the category book id only, never the language.

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs `IgnoreQueryFilters`, raw SQL, another bulk site, a cascade, a background job, a Wolverine message, a package, or a BFF, AppHost or configuration change. G2's four stop points stand. M460-02 (a) restates the subquery-filter point as evidence G5 must produce.
- G6 checks:
  - the captured bulk SQL (M460-02 (a));
  - the call order in both delete handlers (M460-02 (b));
  - the scalar-based category scan and the U+2028/U+2029 refusal in `CategoryName` (M460-04 (a), (b));
  - `[Sensitive]` on both `NameKey` members (M460-05 (a));
  - the rename and move races (M460-03 (b));
  - the audit catalog checks and the rollback header (M460-05 (c));
  - R-460-1, -2, -6, -8, -11, -12 and -13 green;
  - `Directory.Packages.props`, the lock files and `package-lock.json` unchanged;
  - the dependency audit output from the orchestrator, clean.
- Documents checked for G3: the manifest, the G1 and G2 notes and the NFR rows hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own. `AccountName` has the same two gaps as T460-06 (a) and (b) (supplementary `Cf`, U+2028/U+2029), but A1 of #341 did not ask it to refuse format characters, and an account name is Low. It is not part of this change and goes to #243 at G7 as one line, only if Marco wants account names to follow D8.
