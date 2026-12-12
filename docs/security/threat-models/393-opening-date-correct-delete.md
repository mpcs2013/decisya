<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #393 -->
# Threat delta: future opening dates within a limit, correcting the opening balance, deleting an account without transactions (issue #393)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/393.md` (Full tier, host run; Marco's G0, G1 Q1 to Q5 and G2 "Q1 A, Q2 A", all 2026-12-07);
  - G1 `docs/requirements/393-opening-date-correct-delete.md` (Stories 1 to 8, A1 to A9, decisions 1 to 6) and NFR-89 to NFR-93 (`docs/requirements/nfr.md`);
  - G2 `docs/architecture/393-opening-date-correct-delete.md` (D1 to D9, R-393-1 to R-393-11, R-W17 to R-W22, "Notes for G3").
  - Checked for facts only: `src/Modules/Ledger/**` (`LedgerEndpoints`, `CreateAccountHandler`, `ChangeAccountCurrencyHandler`, `LedgerDbContext`); `src/Decisya.Infrastructure.Persistence/TenantDbContext.cs` (the guard covers `Deleted` entries; `TenantId` is a concurrency token); `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (`ProvisionModuleRoleAsync`, the privilege allow-list, the converging transaction); `src/Modules/Audit/.../AuditWriter.cs` (`IsLedgerAction`) and `AuditDbContext.cs` (the two checks); `src/Decisya.Api/Program.cs`, `Authentication/AdminMfaOptions.cs`, `Errors/ConcurrencyConflictExceptionHandler.cs`; `src/Decisya.SharedKernel/Time/ClockServiceCollectionExtensions.cs` (`SystemClock` in production); `src/Decisya.Bff/Proxy/ProxyConfiguration.cs` (the `/api` route forwards `DELETE`), `Security/AntiforgeryCheck.cs` (only GET, HEAD, OPTIONS and TRACE are safe), `Security/SecurityHeaders.cs` (`frame-ancestors 'none'`); `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.cs` (the owner policy is asserted on every non-GET); `src/Decisya.Web/src/App.tsx` (M342-03), `src/accounts/AccountList.tsx`, `RenameAccountForm.tsx`, `accounts-boundary.test.ts`, `e2e/accounts-journey.ts`, `playwright.config.ts` (localhost only, one worker).
- Parent models, not repeated: `341-ledger-accounts.md` (authorization chain, BOLA, the book lock, the input boundary, the role, the audit contract) and `342-account-list-forms.md` (the screen, parsers, device data, the adaptive journey). Their MUSTs still bind; this file adds only what #393 changes.
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md` only; nothing is uncommitted.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T393-xx (threats), M393-xx (MUSTs), S393-xx (SHOULDs), R-393-DEL (residual for Marco).
- Reviewer: security-reviewer agent, 2026-12-07, G3. Reads only; no network fetch. No package is added (G0, G2), so the dependency audit is left to G6. The skill's step "record the path in the manifest" is left to the orchestrator: the caller told me not to edit the manifest.

## Verdict

**PASS-WITH-NOTES.** No High is open, and no finding blocks G4.

- The two new writes reuse the chain #341 proved: the entitlement policy, `Ledger.Owner` before any query, the tenant filter, the `SaveChanges` guard (which already checks `Deleted` entries) and the `TenantId` concurrency token, which puts `tenant_id` into the `DELETE ... WHERE` clause. The BFF already forwards `DELETE` and treats it as a mutating verb, so antiforgery covers it by construction.
- The delete path is sound. Deletes and creates serialize on the space's book row, the account row is deleted before the "no transactions" check, and a positive check rolls back. I walked the interleavings with a parallel create, a second delete, and a rename, correction or currency change of the same row. None of them passes the limit, writes a second audit record or leaves a 5xx. A write that loses to the delete gets `DbUpdateConcurrencyException`, which the existing handler turns into the generic 404.
- The new `DELETE` grant is the main widening. It is per table, applied in the migrator's converging transaction, and limited to `ledger.accounts`. The containing controls stay the raw-SQL bans (T393-04).
- The setting is not a security control: it is a typo guard that an operator sets. It fails closed and no request reaches it.
- Marco's narrowing of EP-12#1 is acceptable for the no-transaction case. An owner can now destroy, with one confirmation, accounts that hold only a name, a currency and an opening balance. Nothing else can be lost, and the action is audited (T393-10, R-393-DEL).

Five MUSTs bind the security-relevant parts of the design to G4 and G5. Two fix-now SHOULDs close small gaps the note leaves open: the dialog binds the account id when it opens (S393-02), and the E2E journey proves it deleted only its own accounts (S393-01).

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    spa["SPA /accounts<br/>warning text, correction form,<br/>native modal dialog, status region"]
    e2e["E2E journey (Playwright, localhost only)<br/>deletes only accounts it created this run"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["/api/{**catch-all}: GET HEAD POST PUT PATCH DELETE<br/>antiforgery on every non-safe verb, rate limit,<br/>frame-ancestors 'none'"]
  end
  subgraph TB3["Decisya.Api process"]
    cfg["LedgerOpeningDateOptions<br/>Ledger:OpeningDateMaxDaysAhead, ValidateOnStart"]
    clk["IClock (SystemClock), UTC date"]
    led["Ledger: PUT /accounts/{id}/opening-balance,<br/>DELETE /accounts/{id} (Ledger.Owner)<br/>AccountBookLock, tenant filter, SaveChanges guard"]
    aud["Audit: IAuditWriter<br/>+ opening_balance_correct, + delete"]
  end
  subgraph TB4["Postgres"]
    acc[("ledger.accounts<br/>decisya_ledger: S, I, U + DELETE")]
    book[("ledger.account_books<br/>S, I, U")]
    ar[("audit.audit_records<br/>INSERT only; checks widened")]
  end
  op(["Operator: host environment"])
  mig["Migrator (owner connection)<br/>per-table GRANT DELETE; Audit migration"]
  spa -- "cookie + X-XSRF-TOKEN on PUT, DELETE" --> proxy
  e2e -. "drives the SPA" .-> spa
  proxy -- "Bearer" --> led
  op -- "B5 environment, start-up only" --> cfg
  cfg -- "int, validated" --> led
  clk --> led
  led -- "B3 same transaction" --> aud
  led --> acc
  led --> book
  aud --> ar
  mig --> acc
  mig --> ar
```

- **TB1 to TB2 to TB3:** unchanged mechanisms. New are the first `DELETE` verb on `/api` and the first irreversible tenant-data write.
- **B3 (Api to Postgres):** the ledger role widens from "no deletion anywhere" to `DELETE` on one table.
- **B5 (operator to Api):** a new, non-secret configuration input, read once at start-up. No request, plan, trial, override, header or cookie reaches it.
- **Inside TB3:** "today" now drives a rule. Its only source is the injected `IClock`.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T393-01 | `PUT …/opening-balance`, `DELETE …/{id}` by id | I, T, E | A caller in space B corrects or deletes space A's account by its id (BOLA). Or a response tells "exists elsewhere" apart from "missing", for example a `currency_mismatch`, `opening_date_too_far_ahead` or 409 answered for a foreign id. | High (inherent) | Tenant filter on the load and the book lock; the guard on `Deleted` entries; `tenant_id` in the `DELETE` predicate; one 404 for missing, foreign, malformed and already-deleted ids; every business refusal evaluated only after the filtered load. Bound by M393-01 | V8.2, V8.4 | Mitigated by design; M393-01 |
| T393-02 | The two writes by a member | E | A member corrects or deletes, or the new `DELETE` route misses the owner policy because a check looks only at POST and PUT. | Medium | `Ledger.Owner` on both routes; the existing metadata test asserts the owner policy on every non-GET method; 403 before any query. Bound by M393-01 | V8.2, V8.3 | Mitigated by design; M393-01 |
| T393-03 | Writes without antiforgery; framing | S, T | A cross-site `DELETE` or `PUT`, or a framed page that tricks the owner into confirming. | Low | The BFF antiforgery check treats `DELETE` as mutating; `SameSite=Strict`; `frame-ancestors 'none'` and `X-Frame-Options`; no method-override middleware. G5 proves one `PUT` and one `DELETE` without the header (M393-01 (e)) | V3.5, V3.4 | Mitigated (existing) |
| T393-04 | `decisya_ledger` gains `DELETE` | E, T | A SQL injection or a bug in Ledger's data path can now delete accounts of any tenant. The role has no row-level security, and a `DELETE` with no tenant predicate would cross spaces. A wrong grant could also reach `account_books`, later ledger tables or `audit`, or widen on a re-run. | Medium (inherent) | A per-table grant (`TableGrant`) inside the converging transaction, after `REVOKE ALL`; identifiers validated and quoted; no `ExecuteDelete`; raw SQL banned (`RawAdoNetRule`, `CrossTenantQueryRule`). Detection: a deletion without its audit record (S393-05). Bound by M393-02 | V13.2, V8.2, V15.3 | Mitigated by design; M393-02 |
| T393-05 | Delete versus first transaction (EP-04) | T | An account is deleted while a transaction is being added, which leaves an orphan transaction, or a later `CASCADE` key silently deletes transactions with the account. That would turn this "no transactions" delete into the EP-12 delete without its step-up. | Medium (future, EP-04) | The delete runs before the activity check, under the row lock; a positive check rolls back. The five EP-04 carried rules (foreign key `NO ACTION` or `RESTRICT`, 23503 mapping, lock order). M393-03 (d) adds a model rule that fails EP-04 at once if it adds a cascading key to `Account` | V2.3, V15.4 | Mitigated by design; M393-03 |
| T393-06 | Delete and create under concurrency | T, D | A delete racing parallel creates lets the space pass the limit of 2. Or a lock-order inversion deadlocks, which gives a 5xx. | Medium | Both take the book row first (`AccountBookLock.TakeAsync`, the one bulk site); delete then takes the account row; no other path takes the two rows in reverse order; READ COMMITTED, no retry. NFR-92 ordered and unordered races. Bound by M393-03 | V2.3, V15.4 | Mitigated by design; M393-03 |
| T393-07 | Audit of the new writes | R, T | A delete or correction commits without its record, or a refusal (including the has-transactions rollback after the row was deleted) leaves one. The new actions miss `IsLedgerAction`, so the `None` ambient is accepted, or the widened checks are dropped without being re-added. The record keeps the deleted name. | Medium | One transaction, `AppendAsync(entry, tx)` before commit; `IsLedgerAction` lists all five ledger actions; both checks are re-added with exact code lists in one migration transaction; the subject is the account id only. An omission in `IsLedgerAction` fails closed (a subject on a non-ledger action throws), but it must not ship. Bound by M393-04 | V16.3, V16.4, V14.2 | Mitigated by design; M393-04 |
| T393-08 | Audit migration `Down` | R, T | The rollback header tells an operator to delete the new records so that `Down` can restore the old checks: audit tampering presented as a procedure (the T341-22 trap again). | Low | The F341-03 wording in the migration and in the `deploy/sql/audit` script. Bound by M393-04 (c) | V16.4 | Fix-now; M393-04 |
| T393-09 | Logs, spans, metrics, problem bodies | I | A name, amount, opening date or day count reaches a log, span or metric attribute. A refusal body echoes a value. An options binder exception quotes the bad setting. | Low | `LedgerLog` unchanged (account id on success, bounded reason on refusal); bounded tags; the 400 carries only `code`, `maxDaysAhead` and a fixed `detail`; the setup class never uses a binder, and the message names the key only. Bound by M393-04 (d), M393-05 (b) | V16.2, V16.5, V13.4 | Mitigated by design; M393-04, M393-05 |
| T393-10 | EP-12#1 narrowing (G1 decision 5) | T, R | A stolen or misused owner session (for example a compromised synced passkey, ADR-0025 R-CLOUD) deletes every account of the space, the last one included, with one confirmation and no step-up or grace period. Only accounts with no transaction can go. Each holds a name, a currency and an opening balance the owner can re-enter. | Low | Owner-only, antiforgery and session controls; the has-transactions refusal applies to the last account too (M393-03 (c)); the audit record names the actor and trace id. Not contained: no undo (G1 A7). R-393-DEL | V8.3, V2.3, V16.3 | Accepted (residual R-393-DEL) |
| T393-11 | Setting `Ledger:OpeningDateMaxDaysAhead` | T, D | A request, plan, trial, override or header changes the limit. A bad value silently falls back to a default or to "no limit". A typo stops the Api. | Low (the limit is a typo guard, not a security control) | Api-owned key, `ValidateOnStart`, digits-only parse, bounds 1 to 366, no fallback, `IOptions` (no reload); the module reads no configuration (R-L6); `OpeningDateLimit.Create` throws as a second layer. A bad value stopping the host is the intended fail-closed outcome. Bound by M393-05 | V13.2, V2.2 | Mitigated by design; M393-05 |
| T393-12 | "Today" | T | The rule follows the client's clock, a `Date` header or a request field, or a second `InUtc`/zone conversion gives two different "todays" in one request. | Low | `LedgerToday` is the one place; `GetCurrentInstant()` once per call; no clock in endpoints or domain (R-393-3); the SPA uses no browser clock (R-W17). Host clock drift is an operations matter (NTP) | V2.3 | Mitigated by design; M393-05 (d) |
| T393-13 | Day count on stored dates | D | An account saved before #393 with an extreme date (for example `9999-12-31`) makes the warning computation throw, so the list and read of that space answer 500 for owner and members. | Low | `Period.Between(..., PeriodUnits.Days)` fits an `int` across the ISO range; the SPA accepts any safe integer ≥ 1. S393-03 pins it with a test | V15.3 | SHOULD S393-03 (fix-now) |
| T393-14 | Delete dialog and correction form | T | The dialog or form keeps a list index or a "selected" reference. A list reload while it is open (another tab, a 404 reload) then makes confirm delete or correct a different account than the one named. | Low | S393-02: the id and name are bound when the control is activated, and the request path uses that id | V2.3 | SHOULD S393-02 (fix-now) |
| T393-15 | Names in the new inline uses | S | A bidi control in a name reorders the dialog heading "Delete {name}?", the status text "The account {name} was deleted." or the correction labels, so the confirmation names a different-looking account. | Low (owner writes names; same household) | `<bdi>` as in `AccountList` and `RenameAccountForm` (S342-01); React text only | V1.2 | SHOULD S393-02 (fix-now) |
| T393-16 | Back-forward cache | I | The dialog or the status region holds a name after sign-out and survives in the snapshot, because it was rendered outside the subtree that M342-03 clears (a portal to `document.body`). | Low | The native `<dialog>` lives inside the accounts page; M342-03's `flushSync` unmounts it. S393-02 (c) pins it | V14.3 | SHOULD S393-02 (fix-now) |
| T393-17 | E2E journey on Marco's persistent dev stack | T | The journey deletes an account it did not create: Marco's own account on the `topped-up` path, a leftover of an earlier run, or anything on `at-limit`. Causes: a substring name match, a "delete every listed account" cleanup, or a reordered list. | Low (localhost only, one worker, synthetic Phase 1 data) | D8 `deletableNames` (intersection with this run's names, each carrying the run token); no deletion on `at-limit`; `playwright.config.ts` refuses non-local hosts. S393-01 adds the proof | V15.1 | SHOULD S393-01 (fix-now) |
| T393-18 | Hard delete and data protection | I | The deleted account stays in backups; the audit subject id points at nothing. | Info | G1 A7 and EP-13's privacy notice; S341-03 (actor ids in append-only records) still open in the backlog | V14.2 | Accepted (existing) |
| T393-19 | Book lock widened to deletes | D | A stalled delete blocks creates and deletes of that one space until the command timeout (R-L-LOCK). | Low | Milliseconds of work under the lock; only the owner writes; the BFF rate limit. S341-02 `lock_timeout` in #243 now covers both | V15.4, V2.4 | Accepted (residual R-L-LOCK, widened) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V17.

## MUSTs (bind G4 and G5 in this issue)

**M393-01 (T393-01, T393-02, T393-03; fix-now): the two new writes keep the authorization chain, and a foreign id learns nothing.**
Lands in G4 (backend-dev: `LedgerEndpoints`, the two handlers) and G5 (`Decisya.Api.Tests`, `Decisya.Bff.Tests`, `Decisya.Modules.Ledger.Tests`).
- (a) Both routes parse the id with the existing `TryReadId` (canonical `D`, not `Guid.Empty`) and carry the entitlement policy, `Ledger.Owner` and a `LedgerOperationMetadata`. The existing metadata test's count moves from 5 to 7 with 2 GETs, and its "every non-GET carries the owner policy" loop covers `DELETE` unchanged (R-393-5).
- (b) Every business refusal of the correction (`currency_mismatch`, `opening_date_too_far_ahead`, `account_has_transactions`, `opening_balance_unchanged`) and of the delete (`account_has_transactions`) is evaluated only after the account was loaded through the tenant filter. For a foreign, missing, malformed or already-deleted id, both routes answer the one generic 404, whatever the body holds. G5 asserts this on the real host with a foreign id and a body that would otherwise give each of those codes. The 404 bodies are byte-identical apart from `traceId`.
- (c) The delete is a tracked `Remove` plus `SaveChangesAsync` only: no `ExecuteDelete`, raw SQL, `IgnoreQueryFilters` or `[AllowCrossTenant]`. G5 captures the SQL once and asserts that the `DELETE` predicate holds both `id` and `tenant_id` (G2's stop point if not). The model-level case: a stub `Account` carrying tenant B's id, attached as `Deleted` under tenant A, throws the tenant guard before any SQL.
- (d) A member's correction and delete return 403 before any ledger query (unreachable-database host), and the two-tenant matrix (both tenants, correct and delete) runs on the real host (NFR-91).
- (e) `Decisya.Bff.Tests`: a `PUT …/opening-balance` and a `DELETE …/{id}` without `X-XSRF-TOKEN` are refused with 403 and never reach the Api.

**M393-02 (T393-04; fix-now): `DELETE` is granted on `ledger.accounts` and nowhere else, and a re-run converges.**
Lands in G4 (backend-dev: `MigrationRunner`, `LedgerModule.AccountsTable`) and G5 (`MigrationRunnerTests`, `MigrationRunnerIntegrationTests`, R-393-9).
- (a) `TableGrant` is validated before any connection: the privilege is a member of the existing allow-list, the table matches `\A[a-z][a-z0-9_]{0,62}\z` and is not `__EFMigrationsHistory`. Failures throw `ArgumentException` naming the parameter, never the value. The table is quoted with `QuoteIdentifier` and schema-qualified with the module's own schema. No caller can name another schema.
- (b) The grant runs inside the same transaction as `REVOKE ALL ON ALL TABLES IN SCHEMA` and the schema-wide grant, after both and before the history-table revoke. Tenancy and Entitlements pass `[]`, and their effective privileges stay as before.
- (c) As `decisya_ledger` against the migrated schema: `DELETE` on `ledger.accounts` succeeds. `DELETE` on `ledger.account_books`, `TRUNCATE` on `ledger.accounts`, and `DELETE`, `UPDATE` or `TRUNCATE` on `audit.audit_records` fail with 42501. `information_schema.role_table_grants` for the role reads exactly `SELECT, INSERT, UPDATE` per ledger table plus `DELETE` on `accounts`, before and after a second `RunAsync`. Also, a table the owner adds to `ledger` between two runs gets no `DELETE` on the second run. That proves EP-04's tables do not inherit the grant.
- (d) NFR-84's text and `LedgerModule.DatabaseRole`'s doc comment name the new rule, so the next reviewer does not read "select, insert and update" as current.

**M393-03 (T393-05, T393-06, T393-10; fix-now): a delete never removes an account that holds a transaction, never passes the limit, and never cascades.**
Lands in G4 (backend-dev: `DeleteAccountHandler`, `AccountBookLock`, `CreateAccountHandler`) and G5 (`Decisya.Modules.Ledger.Tests`, `Decisya.ArchitectureTests`).
- (a) The order is G2's: precondition, transaction, `AccountBookLock.TakeAsync` (`0` gives 404, `> 1` throws with a fixed message), filtered load, `Remove` plus `SaveChangesAsync`, then `IAccountActivity` under the row lock, then audit, then commit. A positive activity answer returns 409 and disposes the transaction uncommitted. `AccountBookLock.TakeAsync` is the module's only `ExecuteUpdate(Async)` site; `ExecuteDelete(Async)` stays banned (R-393-1).
- (b) NFR-92: the ordered race (the delete holds the lock first) gives exactly one create; the unordered race (20 rounds) gives at most 2 accounts, creates in {0, 1}, audit records = 1 + creates, and no 5xx. Add one interleaving each for delete against rename, correction and currency change of the same row: the loser answers the generic 404 or succeeds before the delete, never a 5xx, and the audit count matches the 2xx count.
- (c) The has-transactions refusal is proven with a fake `IAccountActivity` that answers true for **the space's last account**. The account still exists and no record is written, so the narrowing of decision 5 never reaches an account with transactions.
- (d) **New rule (a few lines, `LedgerModuleBoundaryTests` or `LedgerModelTests`):** no foreign key in `LedgerDbContext`'s model whose principal is `Account` has a delete behaviour other than `Restrict` or `NoAction`. It holds vacuously today and fails EP-04 at once if it adds `Cascade`, `SetNull` or a client variant. Give it a red fixture.
- (e) The orchestrator carries G2's five "Carried to EP-04" items into EP-04's G1 and threat model as hard requirements (an #243 line or the EP-04 issue body, at G7).

**M393-04 (T393-07, T393-08, T393-09; fix-now): the two new audit actions keep the ledger family's rules, and the migration keeps the table honest.**
Lands in G4 (backend-dev: `AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext`; main session: the migration and the idempotent script) and G5 (`AuditModelTests`, `AuditWriterTests`, the fault matrix).
- (a) `IsLedgerAction` lists all five ledger actions, so both new actions need a non-empty subject, no feature key, and an ambient `Tenant` equal to the entry's tenant (`None` and `Invalid` throw before SQL). The writer's matrix test enumerates `Enum.GetValues<AuditAction>()`, so a ninth action without a rule fails it.
- (b) After the migration, the **database catalog** (`pg_constraint`, read in an integration case, not only the EF model) holds `ck_audit_records_action` with exactly the 8 codes and `ck_audit_records_subject` with exactly the 5 ledger codes. A raw insert as the owner of a new action without a subject, or with an unknown code, is refused. The drop and re-add of each check sit in the one migration transaction, also in the idempotent `deploy/sql/audit` script.
- (c) The migration's and the script's rollback header use F341-03's wording: "`Down` is not supported once any record of these actions exists. Roll forward. Never delete or update audit records to make a rollback pass (ADR-0013)."
- (d) Fault matrix (NFR-91): a failing audit append leaves the correction undone and the account present; a failing `SaveChanges` leaves no record; every refusal leaves none, including the has-transactions rollback after the row was deleted. The F341-02 canaries (name, amount, opening date) are absent from every audit column, captured log record (the `UseExceptionHandler` exception included), span event and metric attribute, also on these failure paths.

**M393-05 (T393-11, T393-12; fix-now): the date limit is the operator's alone, fails closed, and "today" is the server's.**
Lands in G4 (backend-dev: `LedgerOpeningDateOptions`, `OpeningDateLimit`, `LedgerToday`; `Program.cs`) and G5 (Api host start-up tests, R-393-3, R-393-4).
- (a) As G2 states: raw `null` gives 180; anything else is parsed with `NumberStyles.None` and the invariant culture, then the bounds 1 to 366; no binder; `ValueIsInvalid` sets `MaxDaysAhead = 0`, so a path that skipped validation throws in `OpeningDateLimit.Create`; `IOptions` (no reload); `ValidateOnStart`.
- (b) The G5 start-up cases (empty, whitespace, `abc`, `12.5`, `+30`, `0`, `-5`, `367`, `100000`) each fail the host with no request served. The captured log holds the key and not the value: a distinctive bad value such as `98765x` appears in no log record.
- (c) R-393-4 holds: the key string appears under `src/` only in the Api's options file; Ledger reads no configuration; no `*Request` member carries `today`, `clock`, `zone` or `maxDays`; the 400 body's `maxDaysAhead` comes from the singleton, never from the request.
- (d) R-393-3 holds: one `InUtc(` in `LedgerToday`, `GetCurrentInstant(` only under `Application/`, no `IClock` in `Domain` or `Endpoints`. G5's host case with a `Date` header far from the fake clock shows that the header changes nothing.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S393-01 | **The journey proves it deleted only its own accounts (T393-17).** (a) Each created account's id is taken from its own observed 201 body and kept next to its name. Every observed `DELETE` URL's id must be in that set; any other id fails the run. (b) The delete control is located by its exact accessible name (`exact: true`), never by substring. (c) The `full` cleanup ("delete every journey account") also goes through `deletableNames`, never "every listed account". On `full`, any listed name outside this run's set fails the run instead of being deleted. (d) `at-limit` sends no `DELETE` (an observed one fails the run). (e) A Vitest case for `deletableNames` with Marco-like names, a name of an earlier run and a name that is a prefix of a journey name. | **fix-now** (lines in `e2e/accounts.spec.ts`, `e2e/accounts-journey.ts` and their test, which this PR changes) |
| S393-02 | **The dialog and the form act on the account they name (T393-14, T393-15, T393-16).** (a) `DeleteAccountDialog` and `CorrectOpeningBalanceForm` receive the account id and name when their control is activated, and the request uses that id, never an index or a "current" lookup. A Vitest case reloads the list in a different order while the dialog is open, confirms, and asserts the `DELETE` path holds the original id. (b) Every inline use of a name in the new components (dialog heading, `deletedText` in the status region, correction labels) is wrapped in `<bdi>`, as in `AccountList` and `RenameAccountForm`. (c) The dialog and the status region render inside the accounts page subtree (no portal). M342-03's E2E case gains the state "dialog open": after a synthetic `pagehide` with `persisted: true`, the document holds no canary name. (d) The confirm button is never the initial focus, and Enter on the opened dialog does not confirm (G2 sets focus on Cancel; pin it). | **fix-now** (lines in components and tests this PR adds) |
| S393-03 | **Extreme stored dates do not break reads (T393-13).** Unit cases for `OpeningDateLimit.DaysAhead` with `9999-12-31` and `0001-01-01` against a fake today, and one real-host case listing, reading and renaming an account seeded with `9999-12-31`: 200 with the real day count, no 5xx. | **fix-now** (test lines) |
| S393-04 | **Correction and clear stay distinct.** The `{ "openingBalance": null, "openingDate": null }` clear is a deliberate destructive write. G5 adds the contract case that `{}` and a body with one member missing are 400 `body_invalid` (`RespectRequiredConstructorParameters`) and never clear the balance. | **fix-now** (test lines) |
| S393-05 | **Detect deletions that bypass the handler (T393-04).** Extend the R-L-FORGE detection job of #243: an account id with a `ledger.account.create` record, no `ledger.account.delete` record and no row in `ledger.accounts` is an alert. This is the only detection for a raw-SQL deletion. | **backlog**: one #243 item at G7, "audit reconciliation: accounts missing without a delete record (extends R-L-FORGE)" |
| S393-06 | **Lock timeout covers deletes (T393-19).** Update the existing S341-02 `lock_timeout` item in #243 to name the delete path too. | **backlog**: edit of the existing #243 item at G7 |
| S393-07 | **A user-profile time zone (G1 decision 2) gets its own threat delta.** A zone the user controls becomes an input to "today". The effect is bounded to ±1 day and the limit stays a typo guard, but the zone must be validated against the tzdb list and never read from a request header. | **backlog**: add to the #243 item the orchestrator files at G7 |

## Answers to the G2 notes for G3

1. **New attack surface.** Two owner-only writes and one configuration key (T393-01 to T393-03, T393-11). **No stack guard is needed for the setting.** Every value in bounds is acceptable, the limit protects against typos, not attackers, and a bad value already stops the host. A guard would add a review-required path for no security gain.
2. **BOLA.** Agreed, and bound by M393-01. The one addition is (b): business refusals only after the filtered load, so a foreign id cannot be told apart through a 400 or 409.
3. **Least privilege.** Agreed: the containing controls are the raw-SQL bans. M393-02 (c) adds the proof that later tables do not inherit `DELETE`, and S393-05 adds the detection the note says is missing.
4. **The EP-12#1 narrowing.** Acceptable for the no-transaction case (T393-10, R-393-DEL). The precondition is the safeguard: M393-03 (c) and (d) keep the narrowing from ever reaching an account with transactions, now or after EP-04.
5. **R-L-LOCK widened.** Accepted; S393-06.
6. **Audit.** Agreed, and bound by M393-04. No count column is needed for security: the action states the count (0).
7. **Device and screen.** Agreed. S393-02 adds the id binding, `<bdi>` and the back-forward cache case for the dialog.
8. **EP-04 inheritance.** Carried by M393-03 (d) as an executable rule and (e) as a recorded requirement.

## Residual for Marco (accepted by name at G7)

**R-393-DEL (T393-10): one confirmation irreversibly deletes an account with no transactions, the space's last one included.**
- What can be lost: the account's name, currency, opening balance and opening date. No transaction, budget or other record goes with it. The audit record survives with the actor and trace id.
- Prevented by: owner-only authorization, antiforgery, `SameSite=Strict`, `frame-ancestors 'none'`, and the server-side has-transactions refusal.
- Detected by: the audit record (`ledger.account.delete`, actor, time, trace id). No alert exists, and the owner sees the account gone.
- Contained by: nothing. There is no undo or grace period (G1 A7; EP-12 and EP-28 bring restore).
- **My recommendation: accept, as Marco decided in G1 decision 5.** Requiring a step-up for the last account would need EP-12's device-bound step-up, which does not exist yet. That would block this issue for a Low risk. An attacker who holds an owner session can already read, rename and correct everything in the space.
- Risk of the recommendation: if Decisya later keeps EP-12#1's strict default for every last account, a later issue adds the step-up (G1's own note). Greenlight hears of the narrowing in the D-024 entry due 2026-12-21.

No other decision is open.

## Notes for G4, G5 and G6

- If G4 finds it needs a BFF, AppHost, stack, CI or package change, or a soft delete, the design no longer holds: stop and return to G2 and G3. G2's four stop points stand: the `ValidateOnStart` log line, the generator's schema for `openingDateDaysAhead` and the 204, the `tenant_id` predicate on the tracked delete, and the native dialog's focus and axe result.
- G6 checks: the per-table grant code and its tests (M393-02); the migration and `deploy/sql/audit` script, including the header (M393-04 (b), (c)); `IsLedgerAction`; no `ExecuteDelete`, raw SQL or `IgnoreQueryFilters` in Ledger; the dialog's id binding (S393-02 (a)); the journey's delete assertions (S393-01); `Directory.Packages.props`, the lock files and `package-lock.json` unchanged; `dotnet list package --vulnerable --include-transitive` and `npm audit` clean.
- Documents checked for G3: the manifest, the G1 and G2 notes and the new NFR rows hold no IP address literal, e-mail address, secret, token prefix or private-key marker. The only personal name is the owner's first name, used as the decider throughout the repository. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own. Of the code read, `AuditWriter.IsLedgerAction`, `MigrationRunner.ProvisionModuleRoleAsync`, the `TenantDbContext` guard and the BFF antiforgery check all fail closed for the new paths as designed.
