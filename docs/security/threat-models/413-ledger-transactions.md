<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #413 -->
# Threat delta: transactions by hand, add, edit (and move), delete with undo, and the account register (issue #413, EP-04)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/413.md` (Full tier, host run; Marco's G0, G1 Q1 to Q5 with the limits and the opening anchor, and G2 Q-1 A, Q-2 B, Q-3 C, Q-4 A (default 10), Q-5 A, all 2026-12-12; binding);
  - G1 `docs/requirements/413-ledger-transactions.md` (Stories 1 to 8, 3b and 5b, A1 to A11) and NFR-98 to NFR-101 in `docs/requirements/nfr.md`;
  - G2 `docs/architecture/413-ledger-transactions.md` (D1 to D14, R-413-1 to R-413-18, the lock classes, the register, "Notes for G3");
  - parent models `341-ledger-accounts.md`, `393-opening-date-correct-delete.md`, `334-person-id.md`, `401-person-id-link.md`, `402-person-id-member-key.md`. Their MUSTs still bind; this file adds only what #413 changes.
  - Checked for facts only: `src/Decisya.Infrastructure.Persistence/TenantDbContext.cs` (the named filter reads the ambient tenant per query; `None` gives a null parameter that matches no row; `Invalid` throws; the `SaveChanges` guard does **not** run for `ExecuteUpdate`/`ExecuteDelete`, so the filter is the only tenant control on the bulk sites); `src/Modules/Ledger/**` (`LedgerModule`, `LedgerEndpoints.TryReadId`/`LimitBody`/`ReadBodyAsync`, `LedgerDbContextOptions`: no `IncludeErrorDetail` setting); `src/Modules/IdentityOps/.../IdentityOpsConnection.cs` (forces `IncludeErrorDetail = false`); `src/Decisya.Bff/Proxy/ProxyConfiguration.cs` (removes only `Cookie`, `X-XSRF-TOKEN`, `Forwarded` and the trace headers, so `Decisya-Confirm` passes); `src/Decisya.ServiceDefaults/Extensions.cs` and `Directory.Packages.props` (OpenTelemetry ASP.NET Core and HTTP instrumentation 1.20.1, which redact `url.query` by default; no override found under `deploy/`); `src/Decisya.ServiceDefaults/Logging/SensitiveDataMaskingProcessor.cs` (masks a `QueryString` key); `deploy/caddy/Caddyfile` (JSON access log to stdout, which includes the request URI with its query string); `appsettings*.json` (EF Core and `Microsoft.AspNetCore.Hosting.Diagnostics` categories at Information in places).
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and G2 notes and `nfr.md` only; nothing is uncommitted. The checked-out branch is `issue/414-adr-0025-admin-witness`, while the manifest names `issue/413-ledger-transactions`; reported to the orchestrator, no security effect.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T413-xx (threats), M413-xx (MUSTs), S413-xx (SHOULDs), R-413-xx (residuals for Marco).
- Reviewer: security-reviewer agent, 2026-12-12, G3. Reads only; no network fetch. No package is added, so the dependency audit is left to G6. The manifest is not edited (caller's instruction).

## Verdict

**PASS-WITH-NOTES.** No High is open, and nothing blocks G4.

- The new surface reuses the chain #341 and #393 proved: the entitlement policy, the membership gate, the tenant filter, the `SaveChanges` guard, and a single generic 404. The composite `(tenant_id, …)` foreign keys add a database-level guard: a transaction can never reference another space's account or payee, even through a bug.
- The concurrency design holds. I walked the lock classes against moves in both directions, a move racing an edit or delete, undo racing the purge, account delete racing the first add, and the payee race. Every write to a transaction row happens under its account's class-2 lock, so no wait-for cycle exists. The version check and the "moved meanwhile" check run after the lock, so no update is lost silently.
- The `DELETE` grant on `ledger.transactions` is the main widening. It is acceptable because it has one `ExecuteDelete` site, the tenant filter applies to it, and raw SQL stays banned. The bulk delete bypasses the `SaveChanges` guard, so its SQL must be captured and checked (M413-02).
- The cursor is acceptable unsealed (T413-12). A forged or replayed cursor only positions within the caller's own account. Its one leak is a transaction date in the edge's access log.
- I accept the retention residual for Phase 1 at full scope (R-413-RET) and lay it out below. Two conditions come with it: wording that does not overclaim erasure (S413-02), and an erasure path before real personal data arrives (S413-04).

Five MUSTs bind G4 and G5. Four small gaps come up as fix-now items, three inside the MUSTs and one as a SHOULD: the Ledger connection must force `IncludeErrorDetail=false` now that it stores free text (M413-04 (d)); a cursor whose tick or year is out of range must not become a 500 (M413-05 (c)); undo and extension must test the deadline against an instant read after the lock (S413-01); and NFR-101 must not say "physically removed" (S413-02).

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted; no screen in this issue)"]
    cli["Caller: owner or member of the space<br/>(or a stolen session)"]
  end
  subgraph TB0["Edge: Caddy"]
    edge["JSON access log: URI with query string<br/>(transaction ids, register cursor)"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["antiforgery on every non-safe verb, rate limit,<br/>copies Decisya-Confirm, strips Cookie/XSRF"]
  end
  subgraph TB3["Decisya.Api process"]
    cfg["LedgerUndoOptions<br/>Ledger:UndoMaxExtensions 10..20, ValidateOnStart"]
    ep["Ledger endpoints: POST/GET/PUT/DELETE /transactions,<br/>/undo, /undo-extension, GET /accounts/{id}/transactions<br/>body 8 KiB, strict JSON, cursor and pageSize parse"]
    h["Handlers: AccountLock (class 2), purge on write,<br/>PayeeBook, BalanceImpact/BalancePath, ActorView"]
    ten["Tenancy.Contracts ITenantMemberSet<br/>(ambient tenant, separate connection)"]
    aud["Audit: IAuditWriter, 5 new actions,<br/>subject = transaction id only"]
  end
  subgraph TB4["Postgres"]
    tx[("ledger.transactions<br/>live, pending, expired-unpurged rows<br/>decisya_ledger: S, I, U, + DELETE")]
    pay[("ledger.payees<br/>S, I, U; no DELETE; kept forever")]
    acc[("ledger.accounts<br/>+lock_version, +ak (tenant_id, id)")]
    ar[("audit.audit_records<br/>INSERT only")]
    bk[("backups, WAL, dead tuples")]
  end
  op(["Operator: host environment"])
  cli -- "cookie + X-XSRF-TOKEN (+ Decisya-Confirm on DELETE)" --> edge --> proxy
  proxy -- "Bearer" --> ep --> h
  op -- "B5 start-up only" --> cfg -- "int 10..20" --> h
  h -- "member set, before BEGIN" --> ten
  h -- "B3 one transaction, READ COMMITTED" --> tx
  h --> pay
  h --> acc
  h -- "same transaction" --> aud --> ar
  tx -. "retention" .-> bk
```

- **TB1 to TB3:** the mechanisms are unchanged. New: the first free-text financial content (payee, note), a delete with a confirmation header and an undo window, the first per-account listing with an opaque cursor in the query string, and the first members-may-write ledger routes.
- **B3:** the role gains `DELETE` on `transactions`. `ExecuteDelete` is the first bulk delete in the module, and the `SaveChanges` guard does not see it.
- **B5:** a second non-secret start-up setting with the #393 shape.
- **Edge:** the Caddy access log now sees the register's cursor (a date) in the URI. OpenTelemetry redacts `url.query` by default, and the Api's hosting log key `QueryString` is masked.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T413-01 | Every by-id route (get, edit, delete, undo, extension), the add's `accountId`, the move destination, the register's `{accountId}` | I, T, E | A caller in space B reads, changes, deletes, undoes, extends or lists space A's data by id (BOLA). Or a business refusal (`currency_mismatch`, `transaction_changed`, `balance_out_of_range`, `undo_expired`, `undo_extension_limit`) answered for a foreign id tells "exists elsewhere" apart from "missing". | High (inherent) | Tenant filter on every pre-read, lock and load; the lock `UPDATE` affects 0 rows for a foreign account, which gives 404; composite foreign keys `NO ACTION`; one 404 for missing, foreign, malformed, purged ids and for pending ids on get, edit and delete; every business refusal only after a filtered load. Bound by M413-01 | V8.2, V8.4 | Mitigated by design; M413-01 |
| T413-02 | Members write transactions (Q3 A) | E | The removal of `Ledger.Owner` from transaction writes spreads to account writes, or a transaction write loses the entitlement or membership gate. | Medium | R-413-7: account writes keep `Ledger.Owner`, the five transaction writes carry `LedgerOperationMetadata` and no owner policy, and none skips membership or entitlement. Bound by M413-01 (c) | V8.2, V8.3 | Mitigated by design; M413-01 |
| T413-03 | A member or stolen member session deletes or rewrites the space's entries | T, R | One member edits the owner's entries, or deletes every transaction. After the window and the next write to the account, the content is gone from the live database. The audit names the actor and the transaction id, never the content. | Medium (inherent; accepted Q3 A) | Antiforgery, `SameSite=Strict`, the BFF rate limit, the undo window (any member or the owner can undo), audit per write with the actor. Not contained beyond backups. R-413-MEMBER; detection S413-05 | V8.3, V2.4, V16.3 | Accepted (R-413-MEMBER) |
| T413-04 | `ExpiredTransactionPurge` (`ExecuteDelete`) and the `DELETE` grant | E, T | The bulk delete has no `tenant_id` predicate, or runs under `None` or `Invalid`. A bug or injection in Ledger's SQL path deletes any tenant's transactions (the role has no row-level security). A second `ExecuteDelete` site appears. The grant reaches `payees`, `account_books`, later tables or `audit`. | Medium (inherent) | The filter applies to `ExecuteDelete` (null parameter under `None`, a throw under `Invalid`); one bulk-delete site (R-413-1); the purge only after the class-2 lock (R-413-2); per-table `TableGrant` (R-413-9); raw SQL banned (`CrossTenantQueryRule`, `RawAdoNetRule`). Bound by M413-02; detection S413-05 | V8.2, V8.4, V13.2, V15.3 | Mitigated by design; M413-02 |
| T413-05 | Soft-delete visibility | I, T | A pending or expired-unpurged row shows up in a read, the register, a balance, `currencyLocked` or "has transactions". Or the four predicates disagree at the deadline (`deleted_at IS NULL`, `undo_until > now`, `now >= undo_until`, `undo_until <= now`), so a row is both undoable and purgeable, or neither. There is no structural soft-delete filter: each query carries its own predicate. | Medium | G2's predicates share one boundary (at `now == undo_until` the row is expired everywhere); G5 places a pending row and an expired-unpurged row in every read test. Bound by M413-02 (d), (e) | V8.2, V14.2 | Mitigated by plan; M413-02 |
| T413-06 | Edit, move, delete, undo under concurrency | T | Lost update; a row moved between the pre-read and the lock is written under the wrong account's lock; two moves in opposite directions deadlock (5xx); a balance read is torn between the page and the total. | Medium | Account row lock (class 2), ascending ordinal id order for two accounts; re-read after the lock, `transaction_changed` when moved; version check under the lock; payee unique key as class 4; one-statement register and summary. NFR-98 matrices: 0 `40P01`, 0 5xx. Bound by M413-03 | V15.4, V2.3 | Mitigated by design; M413-03 |
| T413-07 | Delete without a version | T | A delete removes a version edited a moment earlier by someone else. | Low | Within the undo window anyone in the space can restore it; the delete answer states the deadline. Accepted, no change | V2.3 | Accepted |
| T413-08 | Undo and extension timing | T | (a) Extension forever. (b) An undo or extension whose request read `now` before waiting on the account lock restores a row up to the command timeout after its deadline, after reads already hid it. That breaks NFR-101's "0% from the deadline". | Low | (a) A cap from the setting (10 to 20), a database check of at most 20, `undo_until <= deleted_at + 60 s × (1 + max)` as a unit property. (b) S413-01: read the instant after the lock in these two handlers. A stale `now` in the other writes errs safe (it purges less and gives a shorter window) | V2.3, V15.4 | (a) Mitigated by design; (b) SHOULD S413-01 (fix-now) |
| T413-09 | Audit of the five new actions | R, T | A write commits without its record; a refusal, read or purge writes one; a new action misses `IsLedgerAction`, so a `None` ambient or an empty subject passes; the record holds content (payee, note, amount, date, account id on a move, deadline, count); the rollback header tells an operator to delete records. | Medium | One transaction, `AppendAsync(entry, tx)` before commit; `IsLedgerAction` lists all ten ledger actions; catalog checks with 13 and 10 codes; subject = transaction id only; F341-03 rollback wording. Bound by M413-04 | V16.3, V16.4, V14.2 | Mitigated by design; M413-04 |
| T413-10 | Logs, exceptions, spans, metrics, problem bodies | I | A payee, note, amount, date or person id reaches a log. The most likely path is a `PostgresException` whose `Detail` carries the failing row or the duplicate key: `ux_payees_tenant_name` is hit by design in the payee race, and EF Core logs `SaveChangesFailed` at Error with the exception. This happens only if `Include Error Detail` is on in the Ledger connection string, which nothing forces off today. Also a refusal body that echoes a value, or a binder exception that quotes the setting. | Low (the Npgsql default redacts; only an operator connection string turns it on) | NFR-99 canaries; `[Sensitive]` on payee and note (R-413-16); bounded tags; problem bodies with `code` only; no binder. M413-04 (d) forces `IncludeErrorDetail=false` in `LedgerDbContextOptions` (as `IdentityOpsConnection` does) and runs the canary through the payee race and a forced check violation | V16.2, V16.5, V13.4 | Fix-now; M413-04 |
| T413-11 | Person id (R-P22) | S, I | A request sets the creator or editor; a response, URL, log or metric carries a person id; `ActorView` reads `PersonId.Value`. | Low | Creator and editor only from `ICurrentCaller.PersonId`; request members refused by name (R-413-13) and by strict JSON; wire values exactly `you`, `member`, `formerMember`; equality only (R-P24); R-413-12. Bound by M413-04 (e) | V8.2, V16.2 | Mitigated by design; M413-04 |
| T413-12 | Register cursor | T, I, D | Forged, replayed, cross-account or cross-space reuse; an oversized or malformed cursor; a tick count or year outside NodaTime's range throws in `Instant.FromUnixTimeTicks` or the date parse, which gives a 500; the date it carries reaches access logs (Caddy logs the URI with the query). | Low | Strict parse (length before decode, alphabet, three parts, ISO date, digits, canonical uuid); positioning only within the filtered account (a foreign account gives 404 first). Overflow mapped to `cursor_invalid` (M413-05 (c)). OTel redacts `url.query`; the masking processor masks `QueryString`. The Caddy log keeps the date (S413-03) | V2.2, V14.2, V15.3 | Fix-now part in M413-05; residual Low, S413-03 (backlog) |
| T413-13 | Input boundary | T, D | Floating or string amounts, zero, above 2^53 − 1; another currency; a date outside 1990-01-01 to today + 365; payee or note over length, control or lone-surrogate characters; bodies over 8 KiB or deeper than 4; unknown or duplicate members; `pageSize` outside {10, 50, 100} or given twice; a `Decisya-Confirm` header repeated or with a variant value. | Low | G2's validation order before any query; the `LimitBody(8192)` fallback rule of #341; `LedgerJson.Options`; `currency_mismatch` under the lock; database checks as the second layer. Bound by M413-05 | V2.2, V4.1, V4.2 | Mitigated by design; M413-05 |
| T413-14 | Balance range and path | T, D | A sequence of large amounts makes a historical `balanceAfter` overflow on read (500), or forces the exact path, which loads every live row of the account under the lock on each later write (self-DoS within the space). | Low | Fast path by triangle inequality; exact path with checked arithmetic at write time, so reads never overflow; the anchor cannot change while transactions exist (#393). No transaction cap (A10): S413-07 | V15.3, V2.4 | Mitigated by design; S413-07 (backlog) |
| T413-15 | Account row lock held | D | A slow write holds an account lock, and other writes on that account wait until the command timeout (R-L-LOCK widened to every transaction write and to rename). | Low | Milliseconds of work under the lock; only space members write; the BFF rate limit. S341-02's trigger ("EP-04 adds work") is now met: S413-06 | V15.4 | Accepted (R-L-LOCK widened); S413-06 (backlog) |
| T413-16 | Antiforgery and the confirmation header | S, T | A cross-site `POST`, `PUT` or `DELETE` (undo and extension have no body, so they look like simple requests). Or the header is mistaken for a CSRF control. | Low | The BFF antiforgery check on every non-safe verb; `SameSite=Strict`; the header is intent only (G2). G5 proves create, edit, delete, undo and undo-extension through `Decisya.Bff.Tests` (M413-01 (e)) | V3.5, V4.1 | Mitigated (existing); M413-01 |
| T413-17 | `Ledger:UndoMaxExtensions` | T, D | A request, plan or header changes the cap; a bad value falls back silently; the log quotes the value. | Low (not a security control; it bounds retention of a pending row at 21 minutes) | The #393 setting shape (digits only, 10 to 20, `ValidateOnStart`, no binder, `UndoExtensionLimit.Create` throws); database check of at most 20; R-413-17, R-413-18. Bound by M413-05 (e) | V13.2, V2.2 | Mitigated by design; M413-05 |
| T413-18 | Retention of deleted content (Q-3 C, Q-5 A) | I | A deleted note, amount, date and person ids stay in the live database without a time limit in a quiet account; payee names stay forever; dead tuples, WAL and backups keep purged rows; product text claims erasure. | Low for Phase 1 (synthetic data only, no tenant read path); Medium once real personal data exists without an erasure path | Query predicates (T413-05); no read path for unused payees today; wording (S413-02); pre-production condition (S413-04). R-413-RET | V14.1, V14.2 | Accepted for Phase 1 (R-413-RET); S413-02 fix-now, S413-04 backlog |
| T413-19 | `UPDATE` on `payees` (schema-wide) | T | A bug or injection renames payees across tenants. Nothing in this issue updates a payee. | Low | Same containment as the `UPDATE` on `transactions`, which writes need anyway; raw SQL banned. A per-table revoke buys no real reduction: accept G2's choice | V8.2, V15.3 | Accepted |
| T413-20 | Payee and note shown to other members | S | Bidi controls (category `Cf`, not refused as `Cc`) or zero-width characters disguise a payee or note shown to another member. `ACME` and `ACME` plus U+200B become two payees that look the same. | Low (same household; the screen is a follow-up) | Text is stored as typed and never interpreted. Carried to the screen issue: `<bdi>`, React text only (S342-01), note line breaks as text (S413-08) | V1.2, V1.3 | Carried (S413-08) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M413-01 (T413-01, T413-02, T413-16; fix-now): every new route keeps the authorization chain, and a foreign id learns nothing.**
G4 backend-dev (`LedgerEndpoints`, the five handlers, `TransactionQueries`); G5 (`Decisya.Api.Tests`, `Decisya.Bff.Tests`, `Decisya.Modules.Ledger.Tests`).
- (a) Every route id goes through `TryReadId`. For a foreign, missing, malformed or purged id, and for a pending id on get, edit and delete, the answer is one generic 404, byte-identical apart from `traceId`. This holds even when the body or state would otherwise give `currency_mismatch`, `transaction_changed`, `transaction_unchanged`, `balance_out_of_range`, `undo_expired` or `undo_extension_limit`. G5 sends a foreign id with each such body on the real host.
- (b) Two-tenant matrix on the real host: get, edit, delete, undo, extension, a move into B's account, an add to A's account, the register of A's account, and A's cursor on B's own account (returns only B's rows). Space A's rows, balances, last editor and audit count stay unchanged.
- (c) R-413-7 as written: account writes keep `Ledger.Owner`; transaction writes carry none, keep the group's entitlement policy and the membership gate, and carry no skip metadata. A non-member and a `None` or `Invalid` tenant are refused before any ledger query (unreachable-database host). No Ledger type carries `[AllowCrossTenant]` (R-413-8).
- (d) Both foreign keys are composite on `tenant_id` with `NO ACTION`, asserted in the database catalog, not only in the EF model (R-413-4, `AccountCascadeRule`).
- (e) `Decisya.Bff.Tests` refuses each of the five transaction writes (`POST`, `PUT`, `DELETE`, `POST …/undo`, `POST …/undo-extension`) without `X-XSRF-TOKEN`, with 403 and nothing forwarded. One case shows `Decisya-Confirm` reaching the Api.

**M413-02 (T413-04, T413-05; fix-now): the purge deletes only expired rows of the locked account of the ambient space, `DELETE` reaches only `accounts` and `transactions`, and no read sees a deleted row.**
G4 backend-dev (`ExpiredTransactionPurge`, `AccountLock`, `MigrationRunner`); G5 (`LedgerLockRuleTests`, `BulkStatementCallSiteRuleTests`, `MigrationRunnerIntegrationTests`, the expired-deletion cases).
- (a) G5 captures the SQL of `ExpiredTransactionPurge.RunAsync` and of `AccountLock.TakeAsync` once each. Each `WHERE` holds `tenant_id`, and the purge also holds `account_id`, `deleted_at IS NOT NULL` and `undo_until <= @now`. If the filter is missing, that is G2's stop point. Under `None` the purge deletes 0 rows of a seeded tenant; under `Invalid` it throws before SQL.
- (b) R-413-1 and R-413-2: one `ExecuteDelete` site, referenced only by the nine writing handlers, each after its class-2 lock. A refused write rolls the purge back. A write in space A never purges space B's rows, and a write on another account never purges this one.
- (c) R-413-9 plus #393's M393-02 (c): exactly `DELETE` on `accounts` and `transactions`. `payees`, `account_books` and `audit.audit_records` refuse `DELETE` with 42501, before and after a second `RunAsync`.
- (d) One boundary: at `now == undo_until` the row is excluded from "holds a transaction", undo and extension answer 410, and the purge matches it. G5 tests at exactly T + 60 s and at the extended deadline.
- (e) A pending row and an expired-unpurged row (canary note and payee) sit in the account for each read case: get by id, the register (items, every `balanceAfter`, `balance`), `GET /accounts` and `GET /accounts/{id}` (balance, `currencyLocked`). Neither appears or counts. The owner-connection assertion pins the stored expired row (G2).

**M413-03 (T413-06; fix-now): every write to a transaction row runs under its account's lock, in one global order, and is checked after the lock.**
G4 backend-dev (`AccountLock.TakeInOrderAsync`, the handlers); G5 (NFR-98 matrices).
- (a) Two accounts are locked in ascending ordinal `ToString("D")` order, one statement per row. G5's unit cases include ids where `Guid.CompareTo` disagrees.
- (b) After the lock, the row is reloaded tracked. If its `account_id` is no longer the locked one, the answer is `transaction_changed`. The version is compared after the reload. No retry loop, no isolation-level argument (R-413-3).
- (c) Stories 3b and 7: 20 rounds each with 0 `40P01`, 0 5xx, the refusal set, balances and audit counts as G1 states. The payee race gives 1 payee for 16 identical names and 2 for `ACME`/`acme`, with no 5xx and no lost transaction (the savepoint detaches only the losing `Payee`).
- (d) The register's page, `balanceAfter` values and `balance` come from one SQL statement (G2 stop point if EF splits it). 0 torn pages over 20 rounds with concurrent writes.

**M413-04 (T413-09, T413-10, T413-11; fix-now): the five audit actions keep the ledger family's rules, and no content or person id leaves the Ledger tables.**
G4 backend-dev (`AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext`, `LedgerDbContextOptions`, `LedgerLog`); main session (both migrations and scripts); G5 (`AuditModelTests`, `AuditWriterTests`, the fault matrix, canaries, `LedgerActorViewTests`).
- (a) `IsLedgerAction` lists all ten ledger actions. The writer matrix over `Enum.GetValues<AuditAction>()` proves subject required, no feature key, and ambient `Tenant` equal to the entry's tenant. The database catalog holds `ck_audit_records_action` with exactly 13 codes and `ck_audit_records_subject` with exactly 10.
- (b) Exactly one record per successful write (create, update including a move, delete, undo, undo_extend). None for a refusal, a read, the register or the purge. The subject is the transaction id; no account id, deadline or count. A failing audit append leaves the write undone, and a failing write leaves no record.
- (c) The Audit migration and `deploy/sql/audit` script carry F341-03's rollback wording ("Roll forward. Never delete or update audit records to make a rollback pass").
- (d) **New:** `LedgerDbContextOptions.Configure` builds the connection with `NpgsqlConnectionStringBuilder { IncludeErrorDetail = false }`, overriding the configured string as `IdentityOpsConnection` does, and never enables `EnableSensitiveDataLogging`. A unit test asserts the flag stays off when the input string sets `Include Error Detail=true`. NFR-99 canaries (payee, note, amount, date, account name, person id) appear in no audit column, captured log record or exception text, span or event, metric tag or problem body. That includes the EF Core `SaveChangesFailed`/`CommandError` records of the 16-way payee race and of one forced check-constraint violation.
- (e) R-P22 via R-413-12 and R-413-13: creator and editor come only from `ICurrentCaller.PersonId`; the wire shows exactly `you`, `member`, `formerMember`; a request carrying any person or creator member is 400 with nothing stored; `MarkDeleted`, `TryRestore` and `TryExtendUndo` change neither creator nor editor.

**M413-05 (T413-12, T413-13, T413-17; fix-now): every input is bounded before a query, the cursor cannot raise a 500, and the cap fails closed.**
G4 backend-dev (`LedgerEndpoints`, `TransactionCursor`, `LedgerUndoOptions`); G5 (contract and Api host cases, R-413-18).
- (a) G2's validation order and limits run before any query, each as a 400 with only `code`: an 8192-byte limit through `LimitBody` with #341's read-only-feature fallback; `LedgerJson.Options`; `MoneyDto` with `amountMinor` from 1 to 2^53 − 1 and a valid currency; the ISO date range; payee and note scalar-value rules; `version` matching `^[1-9][0-9]{0,15}$`. `currency_mismatch` is evaluated under the lock, after the filtered load.
- (b) `pageSize` is exactly `10`, `50` or `100` (ordinal) or absent. A parameter given twice is refused with its code. `Decisya-Confirm` must be exactly one header value equal (ordinal) to `delete`: a missing, empty, repeated or comma-joined value is `confirmation_required`.
- (c) The cursor parse checks the length (at most 96) before decoding, then strict base64url, strict UTF-8, three parts, the ISO date, digits only, and the canonical non-empty uuid. **A tick count that overflows `long`, or that lies outside NodaTime's `Instant` range, and a date the pattern cannot represent, map to 400 `cursor_invalid`, never 500.** G5 cases: 19 and 20 nines as ticks, year `9999`, a 97-character cursor, padding characters, a valid cursor from another account of the same space (positions only).
- (d) The cursor carries no amount, payee, note or person id (a unit test decodes one).
- (e) `Ledger:UndoMaxExtensions` per R-413-17 and R-413-18. A distinctive bad value such as `98765x` appears in no captured log record. The unit property is `undo_until <= deleted_at + 60 s × (1 + MaxExtensions)`, and `ck_transactions_undo_extensions` refuses 21 in the database.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S413-01 | **Undo and extension test the deadline against an instant read after the account lock (T413-08 (b)).** Neither handler has a date check, so one clock read per call still holds (M393-05 (d)); move that read to after `AccountLock.TakeAsync`. G5 case: a fake clock that crosses the deadline while the undo waits on the lock held by another write, then 410. Other writes keep the pre-lock `now`, which errs safe. | **fix-now** (Low; a few lines in two new handlers) |
| S413-02 | **Wording does not overclaim erasure (T413-18).** In NFR-101 (`nfr.md`) and G2's proposed wording, replace "its row is physically removed by the next successful write" with "its row is deleted from `ledger.transactions` by the next successful write". Add: "dead tuples, WAL and database backups keep the content until vacuum and their own retention". Extend "never described as erased at the deadline" to "or at the purge". | **fix-now** (Low; product owner edits `nfr.md`, a changed file; architect the G2 note) |
| S413-03 | **Keep the cursor's date out of the edge log (T413-12).** Caddy's `log` block gets a `format filter` that replaces the `cursor` query value in `request>uri`. Alternative: accept the Low as is. Not sealing the cursor is my ruling: sealing would add a key ring to the Api for a date the caller's own household can see anyway. | **backlog**: one #243 line at G7 ("Caddy access log: redact the `cursor` query value; `deploy/caddy` is review-required") |
| S413-04 | **Erasure before real personal data (T413-18, R-413-RET).** Before Decisya holds real users' data, one of these must exist: a bounded purge (a job, which needs its own ADR), or EP-12's wipe and closure covering expired rows and the space's payees. The privacy notice (#338 pages) must state the retention as it is. The EP-05 threat model must cover payee suggestions bringing back names whose transactions were deleted. | **backlog**: one #243 line at G7, with a check at the Phase 1 exit |
| S413-05 | **Detection for deletions and wipes (T413-03, T413-04).** Extend S393-05 / R-L-FORGE reconciliation: a transaction id missing from `ledger.transactions` whose last audit action is not `delete`, or whose delete is younger than its window, raises an alert. Also alert on more than N `ledger.transaction.delete` records per actor within M minutes. | **backlog**: extend the existing #243 item at G7 |
| S413-06 | **Lock timeout (T413-15).** Update S341-02's #243 item: the account row lock now covers every transaction write and rename, so set a `lock_timeout` (for example 5 s) that maps to a generic 503. | **backlog**: edit of the existing #243 item at G7 (G2 already points there) |
| S413-07 | **Transaction cap (T413-14).** A10's cap per account or space bounds storage abuse and the exact-path cost. | **backlog**: add to the A10 candidate in #243 |
| S413-08 | **Screen follow-up (T413-20).** The screen issue's threat model carries: `<bdi>` around payee and note, React text only, line breaks rendered as text, no `dangerouslySetInnerHTML`. Optionally, a later decision on refusing bidi controls in payee names (a behaviour change for Marco). | **backlog**: the screen issue's G3 input |

## Answers to the G2 notes for G3

1. **New attack surface:** covered by T413-01, T413-12, T413-13 and M413-05. The 8 KiB limit and the strict parsers are adequate.
2. **Members write (Q3 A):** the authorization part is bound by M413-01 (c). The destructive scope, a member wiping the space, is R-413-MEMBER.
3. **BOLA:** agreed, bound by M413-01. One addition: business refusals come only after the filtered load, including `currency_mismatch` on a move into a foreign account.
4. **Cursor content:** acceptable unsealed (T413-12). The fix-now part is the overflow mapping (M413-05 (c)). The edge log is S413-03, backlog. Transaction ids in URLs are v7 uuids, which already expose their creation time to the same log. That was the existing pattern for accounts, so the cursor adds only the transaction date.
5. **Retention residual:** assessed at full scope below. Accept for Phase 1 with S413-02 now and S413-04 before real data.
6. **No cross-tenant path:** agreed. The bulk delete bypasses the `SaveChanges` guard, so M413-02 (a) proves the filter on the SQL itself.
7. **The setting:** agreed; it fails closed. The database check is the second layer (M413-05 (e)).
8. **Least privilege:** `DELETE` on `transactions` is accepted (T413-04). The `UPDATE` on `payees` is accepted without a per-table revoke (T413-19).
9. **Locks:** agreed; R-L-LOCK is widened (S413-06).
10. **Person ids and audit:** agreed; bound by M413-04.

## Residuals for Marco (accepted by name at G7)

**R-413-RET (T413-18): deleted transaction content stays in the live database until the next write to its account, and payee names stay indefinitely.** Full scope:

| Where | What stays | Who can read it | Until |
| --- | --- | --- | --- |
| `ledger.transactions`, pending row | note, amount, currency, date, direction, payee id, creator and editor person ids, instants | the undo and extension handlers only (by design) | undo, or the final deadline: 60 s, at most 11 min at the default, 21 min at the maximum |
| `ledger.transactions`, expired-unpurged row (and its entries in `ix_transactions_tenant_account_order` and `ix_transactions_tenant_pending`) | the same | no tenant path. The Api role `decisya_ledger` can, if a Ledger query omits `deleted_at IS NULL` (a bug, or a later EP-07, EP-13 or EP-17 reader), as can the database owner and the operator with a database shell | the next successful write to that account. **Without a time bound in a quiet account** (an account nobody writes again). EP-12 wipe and closure are not built |
| Postgres heap dead tuples and WAL after the purge | the same | the database superuser, anyone with the data volume | autovacuum and WAL recycling (minutes to hours) |
| Database backups and volume snapshots | every row as of the backup, pending and expired included | backup holders (Marco, the NAS) | each backup's retention |
| `ledger.payees` | the payee name typed, also after its transactions and its account are gone | no tenant path today. EP-05's suggestions would show it to every member of the space | indefinitely (Q-5 A) until EP-05 or EP-12 |
| `audit.audit_records` | tenant, action, transaction id, actor person id, time, trace id; no content | the audit reader (later), the database owner | forever, append-only (S341-03) |
| Caddy access log | transaction ids in paths; the register cursor (a date, a creation instant, an id) | the operator with container logs | log retention (S413-03) |

- **Prevented by:** the tenant filter, which stops any cross-space read, and a `deleted_at` predicate in every query. That predicate is enforced per query by G5's canary rows (M413-02 (e)), not structurally. No endpoint lists deleted rows or unused payees.
- **Detected by:** nothing. Reads are not audited, and a code path that read expired rows would leave no trace.
- **Contained by:** the next write to the account, for the live table only. Nothing time-bounded contains a quiet account, dead tuples, backups or payees. EP-12 and the S413-04 condition are the planned containment.
- **My recommendation: accept for Phase 1, as Marco decided in Q-3 C and Q-5 A.** Phase 1 holds synthetic data only (G1), and no tenant can read these rows. The conditions are S413-02 now (no "physically removed" wording) and S413-04 before real users (a bounded purge or EP-12 erasure, the privacy notice, the EP-05 check).
- **Risk of the recommendation:** if real data arrives before S413-04 lands, a user's deleted note can stay without a time limit, contrary to what a user expects after "delete". The privacy notice would then have to say so (GDPR Art. 17 requests would need a manual purge).

**R-413-MEMBER (T413-03): any member, or a stolen member session, can delete or rewrite every transaction of the space.** The content becomes unrecoverable from the live database after the window and the next write; restore is a whole-database backup restore.
- **Prevented by:** membership, antiforgery, `SameSite=Strict`, the BFF rate limit.
- **Detected by:** the audit records (actor, transaction id, time, trace id), with no alert until S413-05.
- **Contained by:** the undo window, during which the owner or any member can undo, and backups.
- **My recommendation: accept for Phase 1** (Q3 A covers edit and delete by members; synthetic data), with S413-05 as backlog. Risk: after Phase 1, a household with an untrusted member has no protection against mass deletion. EP-21 and EP-28 (history and restore) would be the answer.

No other decision is open. The cursor ruling (no seal) and the payee `UPDATE` ruling (no per-table revoke) are mine, with backlog S413-03 as the only follow-up.

## Notes for G4, G5 and G6

- If G4 needs a background job, `IgnoreQueryFilters`, raw SQL, a second `ExecuteDelete` site, a BFF, AppHost, stack or package change, or a soft-delete global filter, the design no longer holds: stop and return to G2 and G3. G2's seven stop points stand. M413-02 (a) and M413-03 (d) restate two of them as evidence G5 must produce.
- G5 note, not a finding: `GET /accounts[/{id}]` reads the anchor and `SummarizeAsync` in two statements. A correction can land between them only while the account holds no transaction, so a torn balance needs a correction and a first add in that gap: a transient display effect, nothing stored. Story 7's torn-read test need not cover it.
- G6 checks: the captured purge and lock SQL (M413-02 (a)); `LedgerDbContextOptions` and its test (M413-04 (d)); the cursor overflow cases (M413-05 (c)); `IsLedgerAction`, the audit catalog checks and the rollback header (M413-04 (a), (c)); R-413-1, R-413-2, R-413-7, R-413-9 and R-413-12 green; S413-01 and S413-02 done; `Directory.Packages.props`, the lock files and `package-lock.json` unchanged; `dotnet list package --vulnerable --include-transitive` clean.
- Documents checked for G3: the manifest, the G1 and G2 notes and the new NFR rows hold no IP address literal, e-mail address, secret, token prefix or private-key marker. The only personal name is the owner's first name, used as the decider throughout the repository. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own. The Ledger connection not forcing `IncludeErrorDetail=false` exists today, but it was Low with no free text stored. It becomes relevant with #413's payees and notes and is fixed here (M413-04 (d)).
