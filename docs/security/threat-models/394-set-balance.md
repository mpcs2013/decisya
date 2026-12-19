<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #394 -->
# Threat delta: set a new balance from the transactions page (issue #394, EP-04)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/394.md` (Full tier, host run; Marco's G0, the working-tree arrangement, G1 Q1 to Q10 with Q2 C word for word, and A16 to A18 confirmed word for word, all 2026-12-13; binding);
  - G1 `docs/requirements/394-set-balance.md` (Stories 1 to 7, A1 to A19, NFR-394-a to -e);
  - G2 `docs/architecture/394-set-balance.md` (D1 to D11, R-394-1 to R-394-10, R-W24 and R-W34 to R-W40, N-1 to N-6, O-1, "Notes for G3");
  - parent models `413-ledger-transactions.md` (M413-01 to M413-05, R-413-RET, R-413-MEMBER, S413-03 to S413-08), `393-opening-date-correct-delete.md` (M393-01, the owner-only correction), `417-transactions-page.md` (M417-01 to M417-05, `isolatedText`, T417-05). Their MUSTs still bind. This file adds only what #394 changes. The #413 API and the #417 page are not re-audited.
  - Checked for facts only, in this tree: `CreateTransactionHandler`, `EditTransactionHandler` (the stored payee is read with `SingleAsync` after the version check, line 132), `UndoTransactionDeleteHandler` (payee `SingleAsync` after `SaveChanges`, line 123), `CorrectOpeningBalanceHandler` (takes `AccountLock` first, so the correction and every transaction write share one lock), `AccountLock`, `TransactionActivity` (the net counts live rows on or after the opening date, which is the register's rule in `TransactionQueries`), `BalanceGuard`, `TransactionLimits` (`DateAllowed` = 1990-01-01 to today + 365), `LedgerDbContext` checks (`ck_transactions_date` has no upper bound), `LedgerWriteReport` (its `ReasonFor` switch throws on an unmapped outcome), `LedgerEndpoints` (`Ledger.Owner` is set per route, not per group; `MaxBodyBytes = 4096`), `LedgerJson` (strict numbers, unknown and duplicate members refused, `RespectNullableAnnotations`), `MoneyDto` (±(2^53 − 1)), `AuditWriter.IsLedgerAction`, `AuditActionConverter`, `AuditDbContext`; in the SPA `api/tenancy.ts` (`fetchOwnRole` fails to `not-owner`), `shared/isolated-text.ts`, `api/ledger.ts` (`correctOpeningBalance`).
- Mode: threat delta before code. Per the caller, no git command was run: the shared tree is on #417's branch, and #394's three documents are untracked files that I read directly.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: there is no authentication, cookie or session change. Ids are given at section level. Check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T394-xx (threats), M394-xx (MUSTs), S394-xx (SHOULDs), R-394-xx (residuals for Marco).
- Reviewer: security-reviewer agent, 2026-12-13, G3. Reads only; no network fetch. No package is added (G0, G2), so the dependency audit is left to G6. I did not edit the manifest (caller's instruction); the orchestrator records this path under G3.

## Verdict

**PASS-WITH-NOTES.** No High or Medium threat is left open, and nothing blocks G4.

- The new write uses the authorization chain that #341, #393 and #413 already proved: the group's entitlement policy, the membership gate, the tenant-filtered `AccountLock` (0 rows gives the generic 404) and the composite foreign keys. It adds no `IgnoreQueryFilters`, no raw SQL and no `[AllowCrossTenant]`.
- The integrity design holds. The current balance is computed under the account lock by the register's own counting rule. `CorrectOpeningBalanceHandler` also takes that lock first, so method 2 and method 1 cannot interleave on one account. The client sends only the two balances; the server picks the direction, amount, date and kind. A stale view gets `balance_changed` and nothing is written. Because of that, a retry after a lost answer cannot add a second adjustment: the retry gets `balance_changed` or `balance_unchanged`.
- The kind is protected in four layers: no setter, no request member, one edit route per kind, and two database checks. The ordinary request schemas are not loosened (A16).
- Three existing code paths read a transaction's payee as if it were always present: the edit pre-check, the undo answer and the register's `.First()` subquery. On an adjustment, each of them would return a 500 and, for undo, leave a deleted adjustment impossible to restore. G2 already changes all three. M394-03 binds the order and the G5 cases, so G4 cannot skip one.
- O-1 (an ordinary payee typed as "Balance adjustment") affects only what the screen shows. My view is **A, accept** (below).

Five MUSTs bind G4 and G5. One SHOULD goes to the backlog (S394-01). There is no fix-now SHOULD outside the MUSTs.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    dlg["SetBalanceDialog: new balance (typed), method,<br/>date (method 2, no opening date only)"]
    reg["Register balance (last list answer)<br/>= expectedBalance"]
    view["List, edit form, delete dialog, undo panel:<br/>'Balance adjustment' text or payee in bdi"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    proxy["session, antiforgery on every non-safe verb,<br/>rate limit, /api forwarding"]
  end
  subgraph TB3["Decisya.Api process"]
    ep["POST /accounts/{id}/balance-adjustments (4 KiB, 2 Money)<br/>PUT /transactions/{id}/balance-adjustment (8 KiB)<br/>PUT /accounts/{id}/opening-balance (#393, Ledger.Owner)"]
    h["CreateBalanceAdjustmentHandler: lock, purge, load,<br/>current = opening + net, compare, delta, date, guard<br/>EditTransactionHandler: expected kind"]
    clk["IClock (server date)"]
    aud["Audit: action 14 (create), 10 to 13 later;<br/>subject = transaction id"]
  end
  subgraph TB4["Postgres"]
    tx[("ledger.transactions<br/>+kind, payee_id null for adjustments,<br/>ck_transactions_kind, ck_transactions_kind_fields")]
    acc[("ledger.accounts<br/>row lock (lock_version)")]
    ar[("audit.audit_records<br/>14 action codes, 11 subject codes")]
  end
  mig(["Migrator (owner connection):<br/>AddTransactionKind, AddLedgerBalanceAdjustmentAction"])
  dlg -- "newBalance, expectedBalance only" --> proxy
  reg -.-> dlg
  proxy -- "Bearer" --> ep --> h
  clk --> h
  h -- "one transaction, READ COMMITTED" --> acc
  h --> tx
  h -- "same transaction" --> aud --> ar
  mig --> tx
  mig --> ar
  tx -- "kind, payee null, balance" --> view
```

- **TB1 to TB3:** the mechanism is unchanged. New: one member-writable route under `/accounts/{id}/` (every other non-GET under that prefix is owner-only). The client now sends a value the server only compares (`expectedBalance`) and never uses in arithmetic. And a response field (`kind`) now decides how a line is labelled.
- **TB3 to TB4:** no new grant (`INSERT` and `UPDATE` as before). The schema change runs as the owner, through the migrator only.
- **Method 2** crosses the same boundaries through #393's route, unchanged.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T394-01 | New POST `{accountId}`, new PUT `{transactionId}` (a move's `accountId` included) | I, T, E | A caller in space B sets the balance of space A's account, or edits or moves A's adjustment (BOLA). Or a business refusal (`currency_mismatch` against the account, `balance_changed`, `balance_unchanged`, `adjustment_out_of_range`, `balance_out_of_range`, `transaction_kind_mismatch`) answered for a foreign id tells "exists elsewhere" apart from "missing". | High (inherent) | `TryReadId`; tenant-filtered `AccountLock` (0 gives 404) and filtered loads; a pending id is 404 on the edit pre-read; every business refusal only after the filtered load; composite foreign keys. The endpoint's own `currency_mismatch` (newBalance against expectedBalance) depends on the body only and answers the same for any id, so it is no oracle. Bound by M394-01 | V8.2, V8.4 | Mitigated by design; M394-01 |
| T394-02 | Route policies (Q4 A) | E | The new member-writable route sits under `/accounts/{id}/`. A metadata-test fix-up that loosens "account writes carry `Ledger.Owner`" by prefix or count lets a later account write drop the owner policy unnoticed. Or the new routes lose the entitlement or membership gate. Or method 2 is reached by a member. | Medium | R-394-6 as a positive list (M394-01 (b)); #393's route keeps `Ledger.Owner` (403 before any query); the SPA role is a hint only | V8.2, V8.3 | Mitigated by design; M394-01 |
| T394-03 | Cross-site write | S, T | A cross-site POST or PUT to the new routes. | Low | BFF antiforgery on every non-safe verb, `SameSite=Strict`; G5 proves both new routes (M394-01 (e)) | V3.5, V4.1 | Mitigated (existing); M394-01 |
| T394-04 | The difference (Q3 B) | T | A lost update: the balance changes between the read and the insert, so the stored amount no longer lands on the typed value. Or a correction (method 2) and an adjustment interleave on an account without transactions. Or the client's preview or forged values feed the amount. Or the "current" rule differs from the register's, so every request is refused, or a wrong amount passes. | Medium | One explicit transaction; `AccountLock` first; `CorrectOpeningBalanceHandler` takes the same lock; the current balance from `SummarizeAsync` after the lock (the register's rule); `expectedBalance` compared only; direction, amount and date from the server; `BalanceGuard`; the response balance equals `newBalance`. Bound by M394-02 | V2.3, V15.4 | Mitigated by design; M394-02 |
| T394-05 | Amount bounds and overflow | T, D | `newBalance − current` overflows, or `opening + net` overflows on stored data, and the answer is a 500. Or a difference at 2^53 passes into a row that `ck_transactions_amount` refuses (500). | Low | Both balances are within ±(2^53 − 1) at the endpoint, so \|delta\| ≤ 2^54 − 2 fits a `long`; `checked` current; `adjustment_out_of_range` above 2^53 − 1; the database check as a second layer. Bound by M394-02 (b) | V15.3, V2.2 | Mitigated by design; M394-02 |
| T394-06 | The server-chosen date (Q6 A) | T | A request field, header or client clock sets the date. Or the adjustment is dated before the opening date, so it is history and does not move the balance. Or an opening date at the 366-day maximum yields a date beyond `today + 365`. | Low | `max(today, openingDate)` from `IClock` through `LedgerToday`; no date member (strict JSON); `ck_transactions_date` has no upper bound, so the insert succeeds. Edge: a later edit with the same date gets `transaction_date_invalid` until a day passes (G2 N-4; accepted, not a security effect) | V2.3 | Mitigated by design; M394-02 (d) |
| T394-07 | The kind (A17) | T, E | A request sets or flips the kind: a `kind` member, the ordinary edit dropping a payee, the adjustment edit on an ordinary row, or a raw write. Reports (EP-07) then count an adjustment as cash flow, or hide cash flow as an adjustment. | Medium | No setter; `RecordAdjustment` only from the create handler; no `kind` in any request; one edit route per kind with 409 `transaction_kind_mismatch`; `ck_transactions_kind` and `ck_transactions_kind_fields`; raw SQL banned. Bound by M394-03 | V2.3, V8.2, V15.3 | Mitigated by design; M394-03 |
| T394-08 | Null payee in paths built for a required payee | D, T | The edit's stored-payee `SingleAsync`, the undo's payee `SingleAsync` and the register's `.First()` subquery throw on an adjustment. Edit and list then answer 500, and an undo of a deleted adjustment always fails, so it is lost after its window. | Low (G2 changes all three; caught by G5 if missed) | G2 D4 and D9: the kind check before the payee read; the payee read only for ordinary rows; `FirstOrDefault` in one statement. Bound by M394-03 (b), (d) | V15.3, V2.3 | Mitigated by plan; M394-03 |
| T394-09 | Migrations | T | `Up` keeps `DEFAULT 'ordinary'` or gets EF's `""` default; the checks are added `NOT VALID`; the steps run outside one transaction; the rollback header invites deleting adjustments or audit records so that `Down` passes. | Low (fails closed in most variants: `""` breaks the check, and a forgotten kind on an adjustment breaks `ck_transactions_kind_fields`) | G2 D1's hand-checked four steps; catalog assertions; the F341-03 rollback wording. Bound by M394-03 (e), M394-04 (c) | V13.2, V16.4 | Mitigated by plan; M394-03, M394-04 |
| T394-10 | Audit action 14 (A18) | R, T | A create commits without its record or with two (14 and 9); `IsLedgerAction` misses 14, so a `None` ambient or an empty subject passes; the record carries the kind, amount, balance or account id; the closed-set checks are not widened, so every adjustment fails (5xx) or the widening accepts more than one code. | Medium | One transaction with `AppendAsync(entry, tx)`; `IsLedgerAction` lists 14; 14 and 11 codes in the catalog; source scan (R-394-7); subject = transaction id only. Bound by M394-04 | V16.3, V16.4 | Mitigated by design; M394-04 |
| T394-11 | Logs, spans, metrics, problem bodies (NFR-99) | I | A balance, expected balance, new balance or difference reaches a log line, a span tag, a metric attribute or a problem body: through the result log, an unmapped outcome, an exception message, or the EF error log of a check violation. | Low | `LedgerWriteReport` takes only bounded values; problem bodies carry only `code`; `IncludeErrorDetail` forced off (M413-04 (d)); no sensitive-data logging. Bound by M394-04 (d), (e) | V16.2, V16.5 | Mitigated by design; M394-04 |
| T394-12 | SPA computation and answers | T | The dialog sends a client-computed amount or direction; `expectedBalance` comes from the preview or from formatted text; a success is shown for an answer about another account or another balance; a line with a bad kind or payee is shown. | Low (the server decides) | Two members only; parsers fail closed (R-W37); `parseBalanceAdjustment` ties the answer to the request; the preview is display only. Bound by M394-05 | V2.3, V15.3 | Mitigated by design; M394-05 |
| T394-13 | Role and method 2 on the screen | E | A member is offered method 2 and the screen treats its own role read as the control; a 403 loops role reads. | Low | Server `Ledger.Owner` on #393's route; `fetchOwnRole` fails to `not-owner`; one re-read after a 403. Bound by M394-05 (c) | V8.2 | Mitigated by design; M394-05 |
| T394-14 | "Balance adjustment" on screen (O-1) | S | A member types an ordinary payee "Balance adjustment" (or a homoglyph or zero-width variant), and the line, the delete dialog and the undo panel read like a real adjustment. | Low (display only, same household; kind, reports and audit unaffected; attributable by creator, last editor and audit actor) | The kind decides every branch (R-W35); the edit form tells the truth from `kind` ("Edit balance adjustment", no payee field); undo labels collide safely (both get date and amount). Decision for Marco (O-1) | V1.2, V2.3 | Decision for Marco; recommendation A |
| T394-15 | Method 2 without an expected balance | T | Two sessions of the owner correct the opening balance at once; the last writer wins. | Low | Owner-only; one owner per space; both writes audited; the screen reloads. D8 | V2.3 | Accepted (R-394-OWNER2) |
| T394-16 | Members set balances (Q4 A) | T, R | A member, or a stolen member session, sets any account of the space to any value. | Low (equal to adding a transaction by hand, already allowed by #413 Q3 A) | Membership, antiforgery, rate limit, audit with actor, undo. Under R-413-MEMBER | V8.3, V16.3 | Accepted (R-413-MEMBER, unchanged scope) |
| T394-17 | Kind as a report filter (forward) | R | Later reports exclude adjustments silently. An adjustment can be edited to any amount and date and stays an adjustment (A17), so a member can move real cash flow out of a report. | Low (no report exists yet) | Forward note for EP-07 (S394-01) | V2.3 | Backlog S394-01 |
| T394-18 | Cost under the lock | D | `BalanceGuard`'s exact path and parallel adjustments hold the account lock longer. | Low | Unchanged from #413: S413-06 (lock timeout) and S413-07 (cap) on #243 | V15.4, V2.4 | Backlog (existing S413-06, S413-07) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M394-01 (T394-01 to T394-03; fix-now): both new routes keep the authorization chain, the owner list stays exact, and a foreign id learns nothing.**
G4 backend-dev (`LedgerEndpoints`, the handlers); G5 (`Decisya.Api.Tests`, `Decisya.Bff.Tests`, `EntitlementMarkerTests`, Ledger tests).
- (a) Both route ids go through `TryReadId`. For a foreign, missing, malformed or purged id, and for a pending id on the adjustment edit, the answer is the one generic 404, byte-identical apart from `traceId`. This holds even with a body that would otherwise give the handler's `currency_mismatch`, `balance_changed`, `balance_unchanged`, `adjustment_out_of_range`, `balance_out_of_range` or `transaction_kind_mismatch`. G5 sends a foreign id with each such body on the real host.
- (b) R-394-6 is a positive list. The five existing account writes (`POST /accounts`, `PUT …/name`, `…/currency`, `…/opening-balance`, `DELETE /accounts/{id}`) still carry `Ledger.Owner`. Exactly the two named new routes (method and pattern) carry `LedgerOperationMetadata` and no owner policy. The test does not exempt a path prefix or lower a count. No ledger route carries `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`.
- (c) Two-tenant matrix on the real host: B sets the balance of A's account (both methods), edits A's adjustment, moves B's adjustment into A's account, and sends the ordinary edit on A's adjustment. Each gets the identical 404. A's balance, opening balance, transactions, `lock_version` and audit count are unchanged.
- (d) A non-member and a `None` or `Invalid` tenant are refused before any ledger query (the unreachable-database host case of M413-01 (c)), on both new routes.
- (e) `Decisya.Bff.Tests` refuses `POST /api/ledger/accounts/{id}/balance-adjustments` and `PUT /api/ledger/transactions/{id}/balance-adjustment` without `X-XSRF-TOKEN`: 403, nothing forwarded.

**M394-02 (T394-04 to T394-06; fix-now): the server alone computes the adjustment, under the lock, exactly.**
G4 backend-dev (`BalanceAdjustmentInput`, `CreateBalanceAdjustmentHandler`); G5 (Ledger and Api host tests, NFR-394-a).
- (a) G2 D6's order holds. Endpoint shape checks (id, body, currencies, ranges) come first, then `AccountLock` (tenant filter), the purge, and the filtered account load. Then the currency against the account, the current balance from `SummarizeAsync` after the lock, `balance_changed`, `balance_unchanged`, `adjustment_out_of_range`, the date, `BalanceGuard`, the insert, the audit append and the commit. The current balance uses the register's counting rule (a G5 case compares it with the register's `balance` for an account with history rows, a pending deletion and a future-dated row).
- (b) Arithmetic is exact and never a 500. `current` is `checked`, and `delta` is computed in `long` from two bounded values. G5 cases: \|delta\| = 2^53 − 1 accepted (balance stays in range); \|delta\| = 2^53 and the −(2^53 − 1) to +(2^53 − 1) case → 409 `adjustment_out_of_range`; a new balance that pushes a later-dated `balanceAfter` out of range → 409 `balance_out_of_range`. None gives a 5xx.
- (c) Only `newBalance` and `expectedBalance` come from the request. `expectedBalance` is compared and never used in arithmetic. The direction, amount, date, kind, creator and editor come from the server. The response `balance` equals `newBalance`.
- (d) The date is `max(today, openingDate)`, from `IClock` through `LedgerToday`, never from a header or a field (the G5 `Date`-header case of M393-05 (d) is repeated on the new route). G5 cases: the opening date later than today, earlier, none, and exactly `Ledger:OpeningDateMaxDaysAhead` = 366 days ahead. The insert succeeds and the adjustment counts toward the current balance.
- (e) Every refusal leaves nothing behind: no transaction, no payee row, no audit record, no `lock_version` change, no purge. The fault matrix (audit append failure, `SaveChanges` failure) also leaves nothing.
- (f) Concurrency: the NFR-394-a matrix (0 5xx, 0 `40P01`, the refusal set, balance identities), plus **one race of method 2 against method 1 on an account without transactions**. Exactly one wins: either the correction commits and the adjustment gets `balance_changed`, or the adjustment commits and the correction gets `account_has_transactions`. The account never ends with a transaction and a changed opening balance from the same race.

**M394-03 (T394-07 to T394-09; fix-now): the kind is fixed, and no path assumes a payee.**
G4 backend-dev (`LedgerTransaction`, `EditTransactionHandler`, `UndoTransactionDeleteHandler`, `TransactionQueries`, `LedgerDbContext`); main session (the migration and its script); G5 (R-394-1, -2, -4, the migrated-schema tests).
- (a) R-394-1 and R-394-2 as written. `Kind` has no setter. `RecordAdjustment` is called only by `CreateBalanceAdjustmentHandler`. No `*Request` has a `kind`-like member. `CreateTransactionRequest.Payee` and `EditTransactionRequest.Payee` stay non-nullable. A `kind` member on add or edit, and a `payee` or `note` on the adjustment edit, give 400 `body_invalid`.
- (b) In `EditTransactionHandler`, the kind check comes **directly after the version check and before** the stored-payee read, `PayeeBook.ResolveAsync`, `SameAs`, `BalanceGuard` and `Edit`/`EditAdjustment`. G5 cases: the ordinary route on an adjustment gives 409 `transaction_kind_mismatch` (not 500), with the payee count and the row unchanged. The adjustment route on an ordinary row gives 409 with the payee and kind unchanged. A move of an adjustment keeps `balanceAdjustment`.
- (c) The database is the second layer. Read from `pg_constraint` (not only the EF model): both checks exist with G2 D1's text and are validated (`convalidated = true`, never `NOT VALID`). Raw inserts on the owner connection are refused for an adjustment with a payee, an adjustment with a note, an ordinary row without a payee, and an unknown kind.
- (d) No null-payee 500. The register and the by-id read project the payee with `FirstOrDefault` in one statement (G2 stop point otherwise). The undo reads the payee only when `PayeeId` is set. G5: delete, undo, ten extensions and a second delete of an adjustment, then a list and a get, each 2xx with `kind = balanceAdjustment`, `payee = null`, `note = null`.
- (e) `AddTransactionKind`'s `Up` is exactly D1's four steps, in one migration transaction, the same in the idempotent `deploy/sql/ledger` script. The catalog shows `column_default` of `kind` as null after the migration. The rollback header uses G2's wording ("Roll forward. Never delete or rewrite transactions to make a rollback pass").

**M394-04 (T394-10, T394-11; fix-now): one audit record per success with the id only, and no balance leaves the module.**
G4 backend-dev (`AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext`, `LedgerWriteReport`, `LedgerTelemetry`, the endpoint refusal map); main session (the Audit migration and script); G5 (R-394-7, R-394-10, the fault matrix, canaries).
- (a) `IsLedgerAction` lists action 14. The converter maps it both ways. The catalog holds `ck_audit_records_action` with exactly 14 codes and `ck_audit_records_subject` with exactly 11. The writer matrix over `Enum.GetValues<AuditAction>()` covers 14 (subject required, no feature key, ambient `Tenant` equal to the entry's tenant).
- (b) Exactly one record per successful write. A set-balance write appends only action 14, never also action 9. An edit (a move included), delete, undo or extension of an adjustment appends actions 10 to 13. The subject is the transaction id. No kind, amount, balance, expected balance, date, direction or account id is recorded. A refusal writes none.
- (c) The Audit migration and its `deploy/sql/audit` script carry the F341-03 wording ("Roll forward. Never delete or update audit records to make a rollback pass"), and the drop and re-add of both checks sit in one migration transaction.
- (d) Every new outcome (`BalanceChanged`, `BalanceUnchanged`, `AdjustmentOutOfRange`, `TransactionKindMismatch`) is mapped in `LedgerWriteReport.ReasonFor` and in the endpoint's refusal map. Today both default arms throw, so a missing mapping turns a refusal into a 500. The result for `BalanceAdjustmentCommandResult` logs only the transaction id through `LedgerLog`. Span tags and metric attributes take only the bounded operation, result and reason strings of D11.
- (e) NFR-99 canaries with distinctive values (a new balance, an expected balance and the resulting difference whose decimal strings occur nowhere else in the run) appear in no captured log record, exception text, span or event, metric attribute, audit column or problem body. This covers the 409 bodies (only `status`, `title`, `traceId`, `code`) and the EF Core error records of one forced `ck_transactions_kind_fields` violation. `IncludeErrorDetail` stays forced off (M413-04 (d)).

**M394-05 (T394-12 to T394-14; fix-now): the screen trusts the server, fails closed, and shows the kind as text.**
G4 frontend-dev (`src/api/ledger.ts`, `src/transactions/**`, `src/shared/**`, `e2e/**`); G5 (R-W34 to R-W40 mapped, E2E).
- (a) `createBalanceAdjustment` sends exactly `newBalance` and `expectedBalance`. `expectedBalance` is the register's parsed `balance` (exact minor units and currency), never re-derived from formatted text or from the preview. The preview is display only. Success texts use the parsed answer's `balance`.
- (b) The parsers fail closed as R-W37 says: an unknown `kind`, an ordinary line with a null payee, an adjustment with a payee or a note. `parseBalanceAdjustment` also refuses another kind, another account, a `balance` different from the requested one, and mixed currencies. An unknown 409 code maps to `failed`. A non-UUID id sends nothing.
- (c) The role is a display hint. Method 2 is offered only for `owner` with `currencyLocked` false. An unknown or failed role read gives `owner-only`. A server 403 on method 2 triggers one role re-read, never a loop. The server's `Ledger.Owner` stays the control.
- (d) Text stays text. "Balance adjustment" is one fixed text node (`BALANCE_ADJUSTMENT_LABEL`). A payee is rendered only in `TransactionSubject` inside `<bdi>`. Every branch on the kind reads `kind`, never the payee text (R-W35). The account name in the dialog heading and in the control's hidden text sits in `<bdi>`, with no `title=` or `aria-label=` expression (R-W36). Plain-text sinks go through `isolatedText` (M417-01 (b)). Nothing of the dialog enters the address, the title, storage or a cookie (A13, M417-02 (c)).
- (e) Every write goes through `apiFetch`. The submit has the in-flight guard. The real journey observes `X-XSRF-TOKEN` on the new POST. It runs `set-balance-opening` and `set-balance-adjustment` only on the canary account it created itself (S393-01, M417-05 (b)), with synthetic values, and deletes its adjustment.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S394-01 | **Forward note for EP-07 and its threat model (T394-17).** Reports show adjustments as their own line or total and never drop them silently. They do not treat the kind as proof that an amount is not cash flow (an adjustment can be edited to any amount and date, A17). The audit's action 14 per actor can feed S413-05's detection (many adjustments by one actor in a short time). | **backlog**: one #243 line at G7 ("EP-07: show balance adjustments as their own line, never silently excluded; edited adjustments; S413-05 can count action 14") |

## Decision for Marco: O-1 (an ordinary payee typed "Balance adjustment")

My view, from the security side: **A, accept.** I agree with G2.
- **Why:** the threat is display spoofing between members of one household. Nothing that counts reads the label. The kind decides the API, the database checks, the audit action, later reports and every SPA branch (R-W35). The person can check: the edit form of a real adjustment reads "Edit balance adjustment" and has no payee field, while the spoof opens an ordinary form showing the payee. Undo labels give both entries their date and amount (D10), so they cannot be confused there. The creator, last editor and audit actor make the spoof attributable.
- **Risks of A:** a member can make an ordinary income or spending look like an adjustment on screen, and the owner may not notice without opening the line. Nothing detects it.
- **B (refuse the payee text in the API).** Risks: it gives false assurance. A normalised comparison (S417-01's key) stops case and zero-width variants, but not homoglyphs (a Cyrillic "а") or added punctuation, so a determined member still gets the look. It is a new rule in #413's payee validation with its own tests, and an odd refusal for an honest person who labels a manual correction that way. It also does not cover payees already stored.
- **C (a second marker).** Risks: any text marker can be typed into an 80-character payee too. Only a non-text cue (a styled tag outside the payee cell) differs, which helps sighted users only, while NFR-394-e requires text, never style alone. It adds two axe states and changes G1's wording.
- If Marco wants more than A, the most useful step is not B or C but S417-02 (refuse bidi and zero-width characters in payee names), already on #243. It narrows the variants without reserving a word.

## Residuals for Marco (accepted by name at G7)

**R-394-OWNER2 (T394-15): two sessions of the owner correcting one opening balance at once; the last writer wins.**
- Prevented by: owner-only policy, one owner per space, and the correction being possible only while the account holds no transaction.
- Detected by: two `ledger.account.opening_balance_correct` records with the actor and time; the screen reloads after each.
- Contained by: the owner can correct again; nothing else depends on the lost value.
- **My recommendation: accept (G2 D8, Q1 A forbids an API change).** Risk: the owner, in two tabs, ends with the value of the later tab without a warning.

R-413-MEMBER is unchanged in scope: setting a balance by adjustment gives a member no power beyond adding a transaction by hand (T394-16).

## Answers to the G2 "Notes for G3" and the brief

- **New attack surface:** two Money members at 4 KiB with strict JSON, and the #413 edit without payee and note. Adequate (M394-01, M394-02).
- **BOLA and tenancy:** agreed. The lock goes through the tenant filter, and every business refusal comes after the filtered load (M394-01 (a), (c)).
- **Membership without owner policy (Q4 A):** acceptable. The risk is in the test fix-up, not the route: M394-01 (b) keeps the owner list positive.
- **Antiforgery:** existing control, proven per route (M394-01 (e)).
- **Expected balance, ordering of the 409s:** stale or forged values can only cause a refusal, never a different amount, because `expectedBalance` is compared and never added. `balance_changed` first is right: a stale view is reported even when the typed value equals today's balance. `balance_changed` reveals only what a member can already read in the register.
- **Server date and the 366-day edge:** accepted (T394-06). No database bound is hit; the edit edge is a usability matter.
- **Amount bounds and overflow:** M394-02 (b).
- **Lock and purge order:** the #413 shape (lock, then purge, then load), with class 2 only; the correction shares the lock, so M394-02 (f) adds the method 2 against method 1 race.
- **Kind (A17), payee (A16), checks, migration:** M394-03. The request schemas stay unchanged, and nullability appears in response schemas only.
- **Audit:** M394-04 (a) to (c).
- **Method 2 via #393:** unchanged route, owner-only, `account_has_transactions` under the shared lock; R-394-OWNER2.
- **SPA:** M394-05; the preview is display only and the server's answer is final.
- **Leakage (NFR-99):** M394-04 (d), (e).
- **O-1:** A, above.

## Notes for G4, G5 and G6

- If G4 needs `IgnoreQueryFilters`, raw SQL, a new `ExecuteUpdate` or `ExecuteDelete` site, a new grant, a combined method-1-and-2 write, a `kind` member on any request, or a nullable payee on the ordinary requests, the design no longer holds: stop and return to G2 and G3. G2's five stop points stand.
- G6 checks: M394-01 (b) and (e); the kind check's position in `EditTransactionHandler` (M394-03 (b)); the two catalog assertions and the migration script's single transaction and header (M394-03 (c), (e), M394-04 (a), (c)); the `ReasonFor` and refusal-map entries (M394-04 (d)); the canary run (M394-04 (e)); R-394-1 to R-394-10 and R-W34 to R-W40 green; `Directory.Packages.props`, the .NET lock files, `package.json` and `package-lock.json` unchanged; `dotnet list package --vulnerable --include-transitive` and `npm audit` clean.
- Documents checked for G3: the manifest and the G1 and G2 notes hold no IP address literal, e-mail address, secret, token prefix or private-key marker. The only personal name is the owner's first name, used as the decider throughout the repository. The example payee in G2 D3 is a shop name. This file holds none of these.
- No High or Medium flaw in unchanged code needs reporting. The three required-payee reads (T394-08) are correct today and become faults only with #394's nullable payee, which G2 already changes.
