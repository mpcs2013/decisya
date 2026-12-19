# Architecture note – set a new balance from the transactions page (issue #394, EP-04)

## Context

#394 (EP-04, Phase 1, full tier, host run) adds a "Set balance" dialog to each account's transactions page (#417). The dialog offers two methods:
- **Method 1** (owner or member) adds one **balance adjustment** for the difference, through a new API write. The server computes the difference under the account lock and refuses when the balance the person saw is stale (Q3 B).
- **Method 2** (owner only) restates the opening balance through #393's existing correction, unchanged (Q1 A).

Marco chose Q2 C, so the transaction model gains a stored, closed **kind**: `ordinary` or `balance adjustment`. An adjustment has no payee and no note, creation gets a dedicated audit action, and the screen shows "Balance adjustment" as text in place of the payee.

- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/394.md`: G0 (full, host, no new package), Marco's G1 decisions Q1 to Q10 with Q2 C word for word, the working-tree arrangement, and **"G1 assumptions A16–A18 confirmed" (Marco 2026-12-13, word for word)**, binding here as decisions D3 to D5.
  - `docs/requirements/394-set-balance.md` (G1 PASS-WITH-NOTES: Stories 1 to 7, A1 to A19, NFR-394-a..e).
  - `docs/architecture/413-ledger-transactions.md`, `docs/architecture/417-transactions-page.md`.
  - ADR-0005, ADR-0006, ADR-0012, ADR-0013 (amendment 1), ADR-0027, ADR-0028.
- **Code read:**
  - `src/Modules/Ledger/**`: `LedgerTransaction`, `LedgerDbContext`, `CreateTransactionHandler`, `EditTransactionHandler`, `UndoTransactionDeleteHandler`, `CorrectOpeningBalanceHandler`, `TransactionQueries`, `TransactionMapper`, `TransactionCommands`, `BalanceGuard`, `IAccountActivity`, `OpeningDateLimit`, `LedgerEndpoints`, `TransactionInput`, `AccountInput`, `LedgerJson`, `LedgerTelemetry`, `LedgerModule`, the Contracts, the `AddTransactionsAndPayees` migration and `openapi/ledger.json`.
  - `src/Modules/Audit/**`: `AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext`.
  - `deploy/sql/ledger/` and `deploy/sql/audit/` (script and rollback-header form); `tests/Decisya.ArchitectureTests/AuditActionFamilyScanTests.cs`.
  - In this tree (#417's G4, not yet merged): `src/Decisya.Web/src/api/ledger.ts`, `api/tenancy.ts`, `accounts/form-model.ts`, `accounts/AccountsPage.tsx` (role loading), `money/minor-units.ts`, `transactions/TransactionsPage.tsx`, and the folder layout of `src/transactions/` and `src/shared/`.
- **Not run:** `gh issue view 394` (no shell in this session). Scope comes from the manifest and G1.

**Result in one line:**
- **Schema:** one new column `ledger.transactions.kind` (text code, no default after the migration); `payee_id` becomes nullable; two new checks tie kind to payee and note. No new table and no new index.
- **API:** two new operations:
  - `POST /api/ledger/accounts/{accountId}/balance-adjustments` (method 1);
  - `PUT /api/ledger/transactions/{transactionId}/balance-adjustment` (editing an adjustment, so the ordinary edit keeps its required payee).
- **Reads:** every transaction response and list line gains `kind`; `payee` is `null` on an adjustment.
- **Codes:** four new error codes.
- **Audit:** one new audit action (code 14).
- **SPA:** two new client functions, one new dialog on #417's page, and kind-aware text on every transaction surface.
- No new project, package, Wolverine message, ADR, BFF, realm, AppHost or CI change.

**Verdict PASS-WITH-NOTES.** Nothing blocks G3 or G4. One open question is Marco's (O-1: a payee typed as "Balance adjustment"), with a recommendation that needs no change. The notes for G1 and G5 are readings of G1 text against the existing code.

## C4 excerpt

```mermaid
flowchart LR
  subgraph spa["src/Decisya.Web (frontend-dev)"]
    page["transactions/TransactionsPage: + 'Set balance' control, + role read (fetchOwnRole)"]
    dlg["transactions/SetBalanceDialog (new, native modal)"]
    sbm["transactions/set-balance-model.ts (new, pure, bigint only)"]
    subj["transactions/TransactionSubject.tsx (new): payee in bdi, or 'Balance adjustment'"]
    edit["EditTransactionDialog / TransactionFields: adjustment form (no payee, no note)"]
    shared["shared/balance-entry.ts (validateBalance + amount messages, moved from accounts/)"]
    lapi["api/ledger.ts: + createBalanceAdjustment, + editBalanceAdjustment, kind-aware parsers"]
  end
  bff["Decisya.Bff (no change): antiforgery on non-GET, /api forwarding"]
  subgraph led["Decisya.Modules.Ledger (backend-dev)"]
    ep["Endpoints: + POST /accounts/{id}/balance-adjustments,<br/>+ PUT /transactions/{id}/balance-adjustment"]
    h["Application: + CreateBalanceAdjustmentHandler;<br/>EditTransactionHandler (expected kind); queries, mapper, undo (nullable payee)"]
    dom["Domain: + TransactionKind; LedgerTransaction.Kind (no setter), RecordAdjustment, EditAdjustment"]
    inf["Infrastructure: + TransactionKindConverter; model: kind, nullable payee_id, 2 checks"]
  end
  lc["Ledger.Contracts: + TransactionKinds, CreateBalanceAdjustmentRequest,<br/>EditBalanceAdjustmentRequest, BalanceAdjustmentDto; DTOs + Kind, Payee nullable; +4 codes"]
  ac["Audit.Contracts: + LedgerBalanceAdjustmentCreate = 14"]
  pg[("postgres: ledger.transactions (+kind, payee_id null, +2 checks);<br/>audit.audit_records (checks +1 code)")]
  page --> dlg --> sbm --> shared
  page --> subj
  edit --> subj
  dlg --> lapi
  edit --> lapi
  lapi -->|"cookie, X-XSRF-TOKEN"| bff -->|"Bearer"| ep
  ep --> h --> dom
  h -- "AppendAsync(entry, tx)" --> ac
  ep -. DTOs .-> lc
  h -- "decisya_ledger: SELECT, INSERT, UPDATE (no new grant)" --> pg
  lapi -. "ledger-contract.lock.json re-locked" .-> lc
```

The C4 container view does not change: browser, BFF, Api, migrator and database. Method 2 calls the existing `PUT /api/ledger/accounts/{id}/opening-balance` and is not drawn again.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (new records, `TransactionKinds`, codes, DTO members, `openapi/ledger.json`) | changed / new | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/*`, `Application/*`, `Infrastructure/LedgerDbContext.cs`, `Infrastructure/TransactionKindConverter.cs`, `Endpoints/*`, `LedgerModule.cs`) | changed / new | backend-dev |
| `src/Modules/Ledger/.../Infrastructure/Migrations/<ts>_AddTransactionKind.*`, `deploy/sql/ledger/<ts>_AddTransactionKind.sql` | new, generated and then hand-checked | **main session** (`dotnet ef`) |
| `src/Modules/Audit/**` (`AuditAction`, `AuditActionConverter`, `AuditWriter.IsLedgerAction`, `AuditDbContext` checks) | changed | backend-dev |
| `src/Modules/Audit/.../Migrations/<ts>_AddLedgerBalanceAdjustmentAction.*`, `deploy/sql/audit/<ts>_AddLedgerBalanceAdjustmentAction.sql` | new, generated | **main session** |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | changed | backend-dev |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | changed (re-lock) | **main session** |
| `src/Decisya.Web/src/**`, `src/Decisya.Web/e2e/**`, `eslint.config.js` | changed / new | frontend-dev |
| `tests/**` (Ledger, Audit, Api, Bff, ContractTests, Migrator, ArchitectureTests) | changed / new | test-engineer (G4 fix-up, then G5) |
| `src/Decisya.Infrastructure.Migrator/**` (the grants), `src/Decisya.Bff/**`, AppHost, `deploy/compose/**`, `.github/**`, `*.csproj`, `Directory.Packages.props`, `package.json`, lock files, `appsettings*.json` | **unchanged** | nothing expected |

**Packages: none.** Every piece uses what is already referenced: EF Core and Npgsql (value converter, check constraints, nullable composite foreign key), NodaTime, `BigInt` in the browser and the #342 `money/` module. If an implementer finds a package is needed, it goes back to Marco first (G0).

**Role grant: unchanged.** An adjustment is an `INSERT`, and its edit is an `UPDATE`. `DELETE` on `transactions` stays for the purge only.

## Decisions

### D1 Schema: the stored kind (Q2 C, A16, A19)

**Column `kind`** on `ledger.transactions`:

| Aspect | Decision |
| --- | --- |
| Type | `character varying(32) not null` (EF `HasMaxLength(32)`). It is stored as a **text code through an explicit map**, `Infrastructure/TransactionKindConverter : ValueConverter<TransactionKind, string>` (the `AuditActionConverter` pattern). Renaming an enum member never changes stored data, and an undefined value throws with a fixed message. |
| Values | `'ordinary'` and `'balance_adjustment'` (constants `TransactionKindConverter.Ordinary` and `.BalanceAdjustment`; the checks are built from them). |
| Domain type | `internal enum TransactionKind { Ordinary = 1, BalanceAdjustment = 2 }` in `Domain/`. |
| Existing rows | The migration adds the column with `DEFAULT 'ordinary'`. Postgres 11 and later store a constant default in the catalogue, so the table is not rewritten and every pre-existing row reads `'ordinary'`. The **same migration then drops the default**. In the final schema every insert must state its kind, so a code path that forgot it fails loudly instead of silently becoming "ordinary". EF always sends the property (it is not store-generated, and neither enum value equals the CLR default 0). |
| tenant_id | No new table and no new key. `kind` lives on the tenant-scoped `transactions` table, covered by the existing `TenantDbContext` filter and guard. The composite `(tenant_id, …)` foreign keys are unchanged. |

**Why text and not `smallint`:** a text code is self-describing for EP-05/EP-07 report SQL, `pg_dump` and the restore drill, and it follows the audit precedent. It costs about 17 bytes more per adjustment row, which is negligible at Phase 1 sizes. A `smallint` would save that space but needs a lookup convention that no table in this repo has.

**Payee (A16, confirmed):** `payee_id uuid` becomes **nullable**.
- `fk_transactions_payee (tenant_id, payee_id) → payees (tenant_id, id)` stays composite and `NO ACTION`. Postgres's default `MATCH SIMPLE` skips the check when `payee_id` is null, so an adjustment references no payee and no payee row is ever created for one.

**Checks (the database enforces A16 and the closed set):**
- `ck_transactions_kind`: `kind IN ('ordinary', 'balance_adjustment')`.
- `ck_transactions_kind_fields`: `(kind = 'ordinary' AND payee_id IS NOT NULL) OR (kind = 'balance_adjustment' AND payee_id IS NULL AND note IS NULL)`.
  - An ordinary row without a payee is refused, so #413's required-payee rule holds in the database.
  - An adjustment with a payee or a note is refused.

**Index impact: none added or changed.**
- `ix_transactions_tenant_account_order` serves the balance sums, which do not depend on kind.
- The register reads `kind` from the heap row, as it already reads payee and note.
- `ix_transactions_tenant_payee (tenant_id, payee_id)` now also holds null keys for adjustments. That is harmless, and the payee foreign key's child lookup still uses it.
- Any index a later report by kind needs (for example `INCLUDE (kind)`) belongs to the issue that adds the report (EP-07).
- Every index still starts with `tenant_id`.

**Migration `AddTransactionKind` (Ledger; main session; ef-migration addendum):**
- CLI: `dotnet ef migrations add AddTransactionKind --project src/Modules/Ledger/Decisya.Modules.Ledger --startup-project src/Decisya.Infrastructure.Migrator --context LedgerDbContext --output-dir Infrastructure/Migrations`, then `dotnet ef migrations script 20261212194235_AddTransactionsAndPayees AddTransactionKind --idempotent --project src/Modules/Ledger/Decisya.Modules.Ledger --startup-project src/Decisya.Infrastructure.Migrator --context LedgerDbContext --output deploy/sql/ledger/<ts>_AddTransactionKind.sql`.
- VS 2026 (Package Manager Console, default project `Decisya.Modules.Ledger`): `Add-Migration AddTransactionKind -Context LedgerDbContext -OutputDir Infrastructure/Migrations -StartupProject Decisya.Infrastructure.Migrator`, then `Script-Migration 20261212194235_AddTransactionsAndPayees AddTransactionKind -Idempotent -Context LedgerDbContext -StartupProject Decisya.Infrastructure.Migrator -Output deploy/sql/ledger/<ts>_AddTransactionKind.sql`.
- **Hand-check of `Up` before scripting.** EF generates `defaultValue: ""` for a new non-null string column, which would break the check. `Up` must read exactly, in this order:
  1. `AddColumn<string>("kind", schema "ledger", table "transactions", type "character varying(32)", maxLength 32, nullable false, defaultValue "ordinary")`;
  2. `AlterColumn<string>("kind", …, nullable false, oldClrType typeof(string), oldType "character varying(32)", oldMaxLength 32, oldDefaultValue "ordinary")`, which drops the default (an EF operation, no raw SQL);
  3. `AlterColumn<Guid>("payee_id", …, nullable true, oldClrType typeof(Guid), oldNullable false)`;
  4. `AddCheckConstraint` for `ck_transactions_kind` and `ck_transactions_kind_fields`.

  The model snapshot holds no default. `HasPendingModelChanges()` stays false, because the model has none either.
- **Rollback header** (the #413 G6 form, as the first lines of the script): "Rollback note: the migration's Down drops `kind` and both checks and makes `payee_id` required again. It fails once any balance adjustment exists, because its `payee_id` is null. Dump schema `ledger` first (`pg_dump -n ledger`). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down."
- **Locking:** `ALTER TABLE` takes an `ACCESS EXCLUSIVE` lock, and validating the checks scans the table once. At Phase 1 sizes (synthetic data) this is milliseconds.

### D2 The dedicated audit action (Q2 C, A18 confirmed)

```csharp
/// A tenant user (owner or member) set an account's balance by adding a balance adjustment (#394). Subject =
/// transaction id. Appended only by Modules.Ledger, by CreateBalanceAdjustmentHandler only.
LedgerBalanceAdjustmentCreate = 14,   // stored "ledger.transaction.balance_adjustment_create"
```

- `AuditActionConverter` gains `LedgerBalanceAdjustmentCreate = "ledger.transaction.balance_adjustment_create"` (45 characters; the column holds 64), in both directions.
- `AuditWriter.IsLedgerAction` lists it, so amendment 1's shape rule (subject required, no feature key) and ambient rule (`Tenant` equal to the entry's tenant; `None` refused) cover it. ADR-0013 amendment 1 point 2 makes the new action a reviewed change of the closed set: this note, G3 and G6 are that review. No ADR is needed.
- `AuditDbContext`:
  - `ck_audit_records_action` lists **14** codes;
  - `ck_audit_records_subject` lists **11** ledger codes;
  - `ck_audit_records_feature_key` is unchanged.
- **One record per successful write (NFR-83):** the set-balance write appends `LedgerBalanceAdjustmentCreate` only, never also `LedgerTransactionCreate`. Edit (a move included), delete, undo and extension of an adjustment append #413's actions 10 to 13 through the existing handlers. Every record holds the transaction id as subject and nothing else: no kind, amount, balance, expected balance, date, direction or account id. Refusals write none.
- **Migration `AddLedgerBalanceAdjustmentAction` (Audit; main session).** It drops and re-adds the two checks; existing rows satisfy both.
  - CLI: `dotnet ef migrations add AddLedgerBalanceAdjustmentAction --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output-dir Infrastructure/Migrations`, then `dotnet ef migrations script 20261212194342_AddLedgerTransactionActions AddLedgerBalanceAdjustmentAction --idempotent --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output deploy/sql/audit/<ts>_AddLedgerBalanceAdjustmentAction.sql`.
  - VS 2026 (PMC, default project `Decisya.Modules.Audit`): `Add-Migration AddLedgerBalanceAdjustmentAction -Context AuditDbContext -OutputDir Infrastructure/Migrations -StartupProject Decisya.Infrastructure.Migrator`, then `Script-Migration 20261212194342_AddLedgerTransactionActions AddLedgerBalanceAdjustmentAction -Idempotent -Context AuditDbContext -StartupProject Decisya.Infrastructure.Migrator -Output deploy/sql/audit/<ts>_AddLedgerBalanceAdjustmentAction.sql`.
  - **Rollback header (#413 G6 form):** "Rollback note: the migration's Down restores the 13-code and 10-code checks and is not supported once any record of the new action exists. Roll forward. Never delete or update audit records to make a rollback pass (ADR-0013). The migrator never runs Down."
- **Migrator order unchanged:** Ledger first, then Audit.

### D3 A16 (confirmed): no payee and no payee record on an adjustment, enforced in the database and the API

- **Database:** `ck_transactions_kind_fields` (D1).
- **Domain:** `LedgerTransaction.RecordAdjustment` takes no payee and no note and sets both to null. `CreateBalanceAdjustmentHandler` never references `PayeeBook` (rule R-394-5), so no `payees` row is created.
- **API requests: the ordinary rule is not loosened.**
  - `CreateTransactionRequest` and `EditTransactionRequest` keep `payee` as a **required, non-nullable string** (`[Sensitive] string Payee`; OpenAPI `"payee": { "type": "string" }`, in `required`). A `null` payee there is still `ledger.body_invalid`, because `LedgerJson` uses `RespectNullableAnnotations`.
  - The two adjustment requests (D6, D7) have **no `payee` and no `note` member**, and `additionalProperties: false`. Sending either is `ledger.body_invalid` (unknown member).
- **API responses: absence is explicit.** On an adjustment, `TransactionDto` and `TransactionListItemDto` carry `"kind": "balanceAdjustment", "payee": null, "note": null`. Both members are always present (required and nullable); they are never omitted. Exact JSON of an adjustment:

  ```json
  { "id": "0195…", "accountId": "0193…", "date": "2026-12-13", "direction": "income", "kind": "balanceAdjustment",
    "amount": { "amountMinor": 24550, "currency": "EUR" }, "payee": null, "note": null,
    "createdBy": "you", "lastEditedBy": "you", "version": "1" }
  ```

  An ordinary transaction reads `"kind": "ordinary", "payee": "Albert Heijn"` (never null), with `note` a string or null.
- **OpenAPI expression (response schemas only):** `kind` is `{ "type": "string", "enum": ["ordinary", "balanceAdjustment"] }` and required. `payee` is `{ "type": ["null", "string"] }` and required, and `note` stays `["null", "string"]` and required. A JSON Schema 2020-12 conditional (valid in OpenAPI 3.1) is added by a `LedgerOpenApi` fix-up on both response schemas:

  ```json
  "if":   { "properties": { "kind": { "const": "balanceAdjustment" } }, "required": ["kind"] },
  "then": { "properties": { "payee": { "type": "null" }, "note": { "type": "null" } } },
  "else": { "properties": { "payee": { "type": "string" } } }
  ```

  The conditional sits on the response schemas only, so a request schema is never loosened.
  - **Stop and report** if the OpenAPI generator's schema model cannot emit `if`/`then`/`else`.
  - Decided fallback, which needs no answer from Marco: the same rule as the `description` of `kind`, "payee and note are null exactly when kind is balanceAdjustment; payee is a string otherwise". The server (database check), the SPA parser (R-W37) and the drift test (R-W39) enforce it either way.

### D4 A17 (confirmed): the kind is fixed for life; no client request sets or changes it

- **Domain:** `public TransactionKind Kind { get; }`, with **no setter at all**, not even a private one. It is assigned only in the private constructor that `Record` (Ordinary) and `RecordAdjustment` (BalanceAdjustment) use, which is the `CreatedBy` pattern; EF materializes it through the backing field. No method can change it after construction (R-394-1).
- **No request type has a `kind` member** (R-394-2). On `POST /transactions` and `PUT /transactions/{id}`, a `kind` member is `ledger.body_invalid` (unknown member).
- **Only `POST /accounts/{id}/balance-adjustments` creates an adjustment.** The ordinary add always records `Ordinary`.
- **Edit: one route per kind, so each request schema matches its kind exactly.**
  - `PUT /api/ledger/transactions/{id}` (ordinary edit, #413, request unchanged) on an adjustment → **409 `ledger.transaction_kind_mismatch`**. A payee and a note are thereby refused on an adjustment, and nothing changes.
  - `PUT /api/ledger/transactions/{id}/balance-adjustment` (new, D7) on an ordinary transaction → **409 `ledger.transaction_kind_mismatch`**, so it cannot drop a payee and turn the transaction into an adjustment.
  - Both are checked under the account lock, after the version check, on the stored kind.
- **Move:** an adjustment moved to another account of the space stays an adjustment. #413's destination-currency rule applies, and the amount is sent in the destination's currency.
- **Delete, undo, extension, purge:** unchanged handlers. They never read or write `Kind`; the row keeps it.
- Why a second edit route and not a nullable payee on the ordinary edit: a nullable payee would loosen the ordinary request schema (Marco: "keep the required-payee rule for ordinary transactions"). It would also need a payee-versus-kind check that the schema cannot show. Two exact schemas cost one more operation.

### D5 A18 (confirmed): audit

As D2: one creation action, #413's actions for every later write, and the transaction id only.

### D6 The set-balance write (Q3 B, Q4 A, Q6 A, Q8 A, Q9 A)

**Route:** `POST /api/ledger/accounts/{accountId}/balance-adjustments`, operationId `Ledger_CreateBalanceAdjustment`.
- Success: **201** `BalanceAdjustmentDto` with `Location: /api/ledger/transactions/{id}`.
- Metadata: `LedgerOperationMetadata(LedgerTelemetry.OperationBalanceAdjustmentCreate)`. No `Ledger.Owner` (Q4 A: owners and members).
- The group's entitlement policy `Entitlement:ledger.transactions`, the membership gate (`TenantMembershipMiddleware`) and `no-store` apply.
- Antiforgery: the BFF checks it on every non-safe verb by construction.

**Request and response (Ledger.Contracts; ADR-0027 Money):**

```csharp
/// POST /api/ledger/accounts/{accountId}/balance-adjustments (#394). Both members required. NewBalance: the balance
/// the caller wants; ExpectedBalance: the account's current balance as the caller last read it (the register's
/// balance). Both within ±(2^53-1), both in the account's currency. No kind, direction, amount, date, payee, note.
public sealed record CreateBalanceAdjustmentRequest(MoneyDto NewBalance, MoneyDto ExpectedBalance);

/// The answer: the adjustment as stored (Kind = balanceAdjustment, Payee = null, Note = null) and the account's
/// current balance after it, from the same database transaction; Balance equals the request's NewBalance.
public sealed record BalanceAdjustmentDto(TransactionDto Transaction, MoneyDto Balance);
```

Wire example: request `{ "newBalance": { "amountMinor": 120000, "currency": "EUR" }, "expectedBalance": { "amountMinor": 95450, "currency": "EUR" } }`, response `{ "transaction": { …as D3… }, "balance": { "amountMinor": 120000, "currency": "EUR" } }`.

**Validation at the endpoint (each a 400 with no query, in this order):**
1. The account id in the route: canonical `"D"` and not empty, else the generic 404.
2. The body, through #341's `ReadBodyAsync` with the **4 KiB** account limit (two Money members; G1's "above 8 KB" case is refused too): content type, charset, size, strict parse. Unknown or duplicate members and nulls are `ledger.body_invalid`, which covers `direction`, `payee`, `date`, `kind`, `creator` and `tenantId`. Numbers that are strings, fractions or exponents are also `body_invalid`.
3. `newBalance.currency` (`currency_invalid`), then `newBalance.amountMinor` within `MoneyDto.MinAmountMinor..MaxAmountMinor` (`amount_invalid`).
4. The same two checks for `expectedBalance`.
5. If the two currencies differ: `currency_mismatch`.

The shape checks live in `Endpoints/BalanceAdjustmentInput.Read(...)`, the `AccountInput` style.

**`CreateBalanceAdjustmentHandler`** handles `CreateBalanceAdjustment(Guid AccountId, Money NewBalance, Money ExpectedBalance)`. One explicit transaction at READ COMMITTED, no retry, the #413 shape. It injects `LedgerDbContext`, `ICurrentTenant`, `ICurrentCaller`, `ITenantMemberSet`, `IAccountActivity`, `IAuditWriter`, `IClock` and `ILogger`.
1. If the precondition `Tenant` resolution fails: `Forbidden`, with no database access.
2. Read `now` once from `IClock`, and `today = LedgerToday.From(now)` (UTC).
3. `ITenantMemberSet.GetCurrentAsync` **before** `BeginTransactionAsync`, for the answer's actor view (as `CreateTransactionHandler` does).
4. Begin. `AccountLock.TakeAsync(accountId)`; 0 → `NotFound`, which covers another space's account and BOLA through the tenant filter. Then `ExpiredTransactionPurge.RunAsync` (Q-3 C). Lock class 2; classes 3 and 4 are skipped; class 5 is the audit insert. The global lock order is unchanged.
5. Load the account (`AsNoTracking`); null → `NotFound`. If `NewBalance.Currency` or `ExpectedBalance.Currency` differs from `account.Currency`: `CurrencyMismatch` (400).
6. **Current balance under the lock:** `current = checked(account.OpeningBalanceMinor + SummarizeAsync([id], now)[id].NetMinor)`.
   - This is the same counting rule as the register's `balance`: live rows dated on or after the opening date, pending and expired deletions excluded.
   - Every write to this account's transaction rows holds this lock, so the value cannot change before commit.
7. `current != ExpectedBalance` → **409 `ledger.balance_changed`**. This is checked first: a stale view is reported even when the new balance happens to equal today's balance.
8. `NewBalance == current` → **409 `ledger.balance_unchanged`** (Q8 A).
9. `delta = NewBalance − current`. It cannot overflow `long`: both values lie within ±(2^53−1), so |delta| ≤ 2^54−2. If `|delta| > TransactionLimits.MaxAmountMinor` → **409 `ledger.adjustment_out_of_range`** (Q9 A).
10. **Date (Q6 A, A6):** `date = max(today, account.OpeningDate ?? today)`.
    - The date is always on or after the opening date, so the adjustment always counts toward the current balance.
    - The server chooses it, so the typed-date upper bound `today + 365` (`TransactionLimits.DateAllowed`) is **not** applied to it. That bound guards against typing mistakes. The opening date itself is bounded by `OpeningDateLimit.MaxDays` (366) and `ck_transactions_date` (≥ 1990-01-01) still holds.
    - Edge: only with `Ledger:OpeningDateMaxDaysAhead = 366` and an opening date exactly 366 days ahead does a later edit of that adjustment meet `transaction_date_invalid` until a day passes. This is accepted and recorded for G5.
11. `direction = delta > 0 ? Income : Spending`, `amount = |delta|`. `BalanceGuard.AllowsAsync(db, account, null, new PathItem(date, LedgerTransaction.StoredInstant(now), id, delta))` → `BalanceOutOfRange` (409).
    - The current balance becomes `NewBalance`, which is in range. A later-dated row's `balanceAfter` can still leave the range, and this check guards the whole register path.
12. `LedgerTransaction.RecordAdjustment(tenantId, account.Id, account.Currency, date, direction, amount, caller.PersonId, now, id)`, then `SaveChangesAsync`. A `23503` on `fk_transactions_account` → `NotFound` (the `CreateTransactionHandler` second guard).
13. `AppendAsync(new AuditEntry(tenantId, AuditAction.LedgerBalanceAdjustmentCreate, null, transaction.Id), tx.GetDbTransaction(), ct)`, then commit. After commit, `RecordPurged`.
14. Answer 201 `BalanceAdjustmentDto(TransactionMapper.ToDto(transaction, null, actor, members), MoneyOf(current + delta))`, where `current + delta == NewBalance`.

Every refusal disposes the transaction uncommitted: no audit record, no `lock_version` change, no purge (#413 rule). An audit or save failure rolls everything back (Story 5).

**`TransactionOutcome` gains** `BalanceChanged = 11`, `BalanceUnchanged = 12`, `AdjustmentOutOfRange = 13`, `TransactionKindMismatch = 14`. The handler returns `BalanceAdjustmentCommandResult(TransactionOutcome Outcome, BalanceAdjustmentDto? Adjustment = null, Guid? TransactionId = null)`. The transaction id travels separately for the log line (NFR-87).

**Refusals of this route:**

| Status | Code | When |
| --- | --- | --- |
| 400 | `body_invalid`, `currency_invalid`, `amount_invalid` | endpoint shape |
| 400 | `currency_mismatch` | at the endpoint (the two differ) or in the handler (≠ the account's) |
| 403 | none | the membership gate, the entitlement policy, or the handler's precondition |
| 404 | none | missing, malformed or another space's account; the body is identical to every ledger 404 |
| 409 | `balance_changed` | step 7 |
| 409 | `balance_unchanged` | step 8 |
| 409 | `adjustment_out_of_range` | step 9 |
| 409 | `balance_out_of_range` | step 11 |

Problem bodies carry `status`, `title`, `traceId` and, except on 403 and 404, `code`. They never carry a balance, amount, date or detail (Story 5).

### D7 The adjustment edit (A17)

`PUT /api/ledger/transactions/{transactionId}/balance-adjustment`, operationId `Ledger_EditBalanceAdjustment`, 200 `TransactionDto`. It carries `LedgerOperationMetadata(OperationTransactionUpdate)` and no `Ledger.Owner`. The body limit is 8 KiB (`MaxTransactionBodyBytes`).

```csharp
/// PUT /api/ledger/transactions/{transactionId}/balance-adjustment (#394, A17). Every member required. The #413 edit
/// without payee and note: an adjustment has neither. Another account of the space is a move (A8b of #413).
public sealed record EditBalanceAdjustmentRequest(
    string Version, string AccountId, string Date, string Direction, MoneyDto Amount);
```

- **Endpoint:** the same validation order as the #413 edit, minus payee and note: `TransactionInput.ReadAdjustment(accountId, date, direction, amount, out AdjustmentFields)`, then `TryReadVersion`.
- **Handler: `EditTransactionHandler`, extended, not duplicated.** One handler keeps one lock, purge and audit path.
  - The command becomes `EditTransaction(Guid TransactionId, long Version, TransactionKind ExpectedKind, Guid AccountId, LocalDate Date, TransactionDirection Direction, Money Amount, PayeeName? Payee, TransactionNote Note)`. The ordinary endpoint sends `Ordinary` with a payee; the adjustment endpoint sends `BalanceAdjustment`, `Payee = null` and `TransactionNote` none.
  - After the version check (step 5 of #413), `transaction.Kind != command.ExpectedKind` → **409 `ledger.transaction_kind_mismatch`**.
  - For an adjustment: `SameAs(...)` compares null payees and notes; `BalanceGuard` runs as today; **no `PayeeBook` call**; `transaction.EditAdjustment(destinationId, destination.Currency, date, direction, amount, actor)`. That method throws `InvalidOperationException` if `Kind != BalanceAdjustment` or the row is not live. The ordinary `Edit(...)` throws if `Kind != Ordinary`.
  - Audit `LedgerTransactionUpdate` (A18).
- **Domain signature changes:**
  - `PayeeId` becomes `Guid?`.
  - `SameAs(Guid accountId, LocalDate occurredOn, long signedAmountMinor, string? payeeName, string? storedPayeeName, TransactionNote note)`, with ordinal comparison that treats null as equal only to null.
  - `Record` keeps its signature (ordinary only).
  - New: `static LedgerTransaction RecordAdjustment(TenantId, Guid accountId, Currency, LocalDate occurredOn, TransactionDirection, long amountMinor, PersonId actor, Instant now, Guid? id = null)` and `void EditAdjustment(Guid accountId, Currency, LocalDate occurredOn, TransactionDirection, long amountMinor, PersonId actor)`. They carry the same argument guards as `Record` and `Edit`.

### D8 Method 2 reuses #393's correction unchanged (Q1 A, Q7 A)

- The dialog calls the **existing** `PUT /api/ledger/accounts/{id}/opening-balance` through the existing client function `correctOpeningBalance(accountId, { minor, currency, date })`. **No API change and no new handler.** The new write does not handle method 2, for three reasons:
  1. #393's owner-only policy, "has transactions" refusal (live or pending), pair rule, 180-day rule, unchanged refusal and audit action `ledger.account.opening_balance_correct` (subject = account id) apply as they are;
  2. a combined write would duplicate them;
  3. a combined write would put an owner-only branch inside a member-writable route.
- **The amount:** method 2 is offered only while the account holds no transaction, so balance = opening balance and the new opening balance = the typed new balance.
- **The date:** `account.openingDate` when it exists (kept, pair rule). Otherwise the dialog's date field (Q7 A, prefilled with the page clock's `localDate()`).
- **Accepted residual (no API change, Q1 A):** method 2 sends no expected balance, so two owners correcting at the same moment end with the last writer's value. Both writes are audited and the screen reloads after each one. A space has one owner, and a member cannot reach this route, so in practice this needs two sessions of one owner.

### D9 What every read and write returns (A19)

| Operation | Change |
| --- | --- |
| `GET /transactions/{id}`, `POST /transactions` (201), `PUT /transactions/{id}`, `POST …/undo` | `TransactionDto` gains `kind`; `payee` is nullable (null only on an adjustment, so never null from `POST /transactions`) |
| `GET /accounts/{id}/transactions` | every `TransactionListItemDto` gains `kind`; `payee` is nullable |
| new `POST /accounts/{id}/balance-adjustments` | `BalanceAdjustmentDto` |
| new `PUT /transactions/{id}/balance-adjustment` | `TransactionDto` (kind `balanceAdjustment`) |
| `DELETE /transactions/{id}`, `POST …/undo-extension` | unchanged (`TransactionDeletionDto` has no kind) |
| accounts routes | unchanged (`AccountDto` unchanged) |

**Contracts (`Decisya.Modules.Ledger.Contracts`). The version rule is additive on the wire for responses; every C# caller is in this solution.**

```csharp
/// The only wire values of a transaction's Kind (#394, Q2 C). Closed set.
public static class TransactionKinds
{
    public const string Ordinary = "ordinary";
    public const string BalanceAdjustment = "balanceAdjustment";
}

public sealed record TransactionDto(
    Guid Id, Guid AccountId, string Date, string Direction, string Kind, MoneyDto Amount,
    [property: Sensitive] string? Payee, [property: Sensitive] string? Note,
    string CreatedBy, string LastEditedBy, string Version);

public sealed record TransactionListItemDto(
    Guid Id, Guid AccountId, string Date, string Direction, string Kind, MoneyDto Amount,
    [property: Sensitive] string? Payee, [property: Sensitive] string? Note,
    string CreatedBy, string LastEditedBy, string Version, MoneyDto BalanceAfter);

public static class LedgerErrorCodes   // 25 existing + 4 = 29 constants
{
    /// The expected balance differs from the account's current balance (409).
    public const string BalanceChanged = "ledger.balance_changed";
    /// The new balance equals the account's current balance (409).
    public const string BalanceUnchanged = "ledger.balance_unchanged";
    /// The difference to the new balance lies outside one transaction's amount, 1 to 2^53-1 (409).
    public const string AdjustmentOutOfRange = "ledger.adjustment_out_of_range";
    /// The transaction's kind does not match the edit route (409).
    public const string TransactionKindMismatch = "ledger.transaction_kind_mismatch";
}
```

- `Kind` sits after `Direction` in both DTOs. This is source-breaking only for C# code that constructs the DTOs, which means tests (G4 fix-up).
- `CreateTransactionRequest` and `EditTransactionRequest` are **unchanged**.
- New: `CreateBalanceAdjustmentRequest`, `EditBalanceAdjustmentRequest`, `BalanceAdjustmentDto` (D6, D7).
- **Wolverine messages: none.** No cross-module reaction (ADR-0005).
- `Audit.Contracts` adds one value (D2). `Tenancy.Contracts` is unchanged.

**Internal mapping:**
- `TransactionMapper.ToDto(LedgerTransaction, string? payeeName, PersonId caller, IReadOnlySet<PersonId> members)` and `ToListItem(TransactionRow, …)` write `Kind` through `TransactionKindText.ToWire(TransactionKind)`, which throws on an undefined value (fixed message).
- `TransactionRow` gains `TransactionKind Kind` and makes `Payee` a `string?`.
- `TransactionQueries.GetAsync` and `ListAsync` project the payee as `db.Payees.Where(p => p.Id == t.PayeeId).Select(p => (string?)p.Name).FirstOrDefault()`. A `.First()` over a null subquery would fail materialization. They also project `t.Kind`.
- `UndoTransactionDeleteHandler` reads the payee only when `PayeeId` is not null.
- `EditTransactionHandler` reads the stored payee only for ordinary rows.

**OpenAPI (`openapi/ledger.json`, written by backend-dev from this note; it must deep-equal the generated document, R-L20):**
- Two new operations with the statuses of D6 and D7. The new POST has the `Location` header (`/api/ledger/transactions/{id}`), `x-decisya-feature: ledger.transactions` and `X-XSRF-TOKEN` from the existing transformers.
- Schemas:
  - `CreateBalanceAdjustmentRequest` (`required: [newBalance, expectedBalance]`, `additionalProperties: false`, both `$ref MoneyDto`);
  - `EditBalanceAdjustmentRequest` (`required: [version, accountId, date, direction, amount]`, `additionalProperties: false`, `direction` enum, `date` format date);
  - `BalanceAdjustmentDto` (`required: [transaction, balance]`);
  - `TransactionDto` and `TransactionListItemDto` as D3 (kind enum, nullable payee, conditional);
  - `ProblemDetails.code.enum` plus the four codes.
- `LedgerOpenApi` fix-ups: `ErrorCodes`, `RequestBodies` (the two requests), `DateMembers` (the adjustment edit's `date`), the `kind` string enum and the response conditional.

**SPA lock:** once `LedgerOpenApiContractTests` passes, the main session writes the new SHA-256 into `src/Decisya.Web/src/api/ledger-contract.lock.json` (#342 D7). The client is hand-kept (#417's correction), and frontend-dev changes it to match (D10).

### D10 The SPA (frontend-dev, on #417's page as it is in this tree)

**Client (`src/api/ledger.ts`, extending #417 D3; the same rules: fixed paths, `apiFetch`, explicit JSON content type, 15 s timeout, read as `unknown`, fail closed, no module state):**

```ts
export const TRANSACTION_KINDS = ['ordinary', 'balanceAdjustment'] as const;      // = the kind enum
export type TransactionKind = (typeof TRANSACTION_KINDS)[number];
// WIRE_TRANSACTION_KEYS gains 'kind' (WIRE_TRANSACTION_ITEM_KEYS follows).
export const WIRE_CREATE_BALANCE_ADJUSTMENT_KEYS = ['newBalance', 'expectedBalance'] as const;
export const WIRE_EDIT_BALANCE_ADJUSTMENT_KEYS = ['version', 'accountId', 'date', 'direction', 'amount'] as const;
export const WIRE_BALANCE_ADJUSTMENT_KEYS = ['transaction', 'balance'] as const;
// TRANSACTION_CODES gains balanceChanged, balanceUnchanged, adjustmentOutOfRange, transactionKindMismatch.

// WireTransaction: + readonly kind: TransactionKind; payee: string | null (create/edit request types unchanged).
interface TransactionCommon { readonly id: string; readonly accountId: string; readonly date: string;
  readonly direction: Direction; readonly amount: Money; readonly version: string }
export type Transaction =
  | (TransactionCommon & { readonly kind: 'ordinary'; readonly payee: string; readonly note: string | null })
  | (TransactionCommon & { readonly kind: 'balanceAdjustment'; readonly payee: null; readonly note: null });
export type TransactionLine = Transaction & { readonly balanceAfter: Money };

export interface AdjustmentEditInput { readonly accountId: string; readonly date: string;
  readonly direction: Direction; readonly amount: Money }
export type CreateBalanceAdjustmentResult =
  | { readonly kind: 'adjusted'; readonly transaction: Transaction; readonly balance: Money }
  | { readonly kind: 'invalid' } | { readonly kind: 'currency-mismatch' } | { readonly kind: 'not-found' }
  | { readonly kind: 'balance-changed' } | { readonly kind: 'balance-unchanged' }
  | { readonly kind: 'adjustment-out-of-range' } | { readonly kind: 'balance-out-of-range' } | LedgerFailure;
// EditTransactionResult (both edits) gains { readonly kind: 'kind-mismatch' }.

export function createBalanceAdjustment(accountId: string,
  input: { readonly newBalance: Money; readonly expectedBalance: Money }, deps?: LedgerDeps): Promise<CreateBalanceAdjustmentResult>;
export function editBalanceAdjustment(transactionId: string, version: string, input: AdjustmentEditInput,
  deps?: LedgerDeps): Promise<EditTransactionResult>;
export function parseBalanceAdjustment(body: unknown, accountId: string, newBalance: Money): { transaction: Transaction; balance: Money } | null;
```

- **Parsers:**
  - `kind` must be one of `TRANSACTION_KINDS`.
  - `ordinary` requires a string `payee`; `balanceAdjustment` requires `payee === null` and `note === null`. Anything else fails the whole answer, so a list page with one bad line fails closed.
  - `parseBalanceAdjustment` fails unless:
    - `transaction.kind === 'balanceAdjustment'`;
    - `transaction.accountId === accountId`;
    - `balance` equals the requested `newBalance` (amount and currency);
    - the amount's currency equals the balance's.

    This is the T417-10 "the answer is about what was asked" rule.
- **Status mapping:**

  | Call | Status and code | Kind |
  | --- | --- | --- |
  | create adjustment | 400 `currency_mismatch` | `currency-mismatch` |
  | create adjustment | 400 with any other code | `invalid` |
  | create adjustment | 404 | `not-found` |
  | create adjustment | 409 with each of the four codes | its kind |
  | create adjustment | 409 with an unknown code | `failed` |
  | adjustment edit | as #417's edit | as #417's edit |
  | both edits | 409 `transaction_kind_mismatch` | `kind-mismatch` |
  | any | 401, 403, 429, 5xx, network, timeout | `LedgerFailure` as #342 |

  Ids must be canonical UUIDs, else `failed` with no request.

**Shared amount entry (G1 Story 2: "the account screen's messages, from the same module"):** R-W24 forbids `src/transactions/**` from importing `../accounts/**`. So `validateBalance` and the messages it uses (`decimalsText`, `FIELD_AMOUNT_NEEDED`, `FIELD_AMOUNT_NOT_A_NUMBER`, `FIELD_AMOUNT_TOO_LARGE`, and the date texts `FIELD_DATE_NEEDED` and `FIELD_DATE_FORMAT`) **move unchanged** to `src/shared/balance-entry.ts` and `src/shared/messages.ts`. `src/accounts/` then imports them from there: one source, no copy (the #417 `calendar-date.ts` precedent). The new balance uses the **signed** opening-balance entry of #342 (`parseMajorToMinor` with `exponentOf(account.currency)`; a negative value is allowed). It does not use #417's unsigned transaction amount entry.

**New files in `src/transactions/`:**
- `set-balance-model.ts` (pure, `bigint` only, no `Number(`, `parseFloat`, `/`, `%` or `Math.`):
  - `type SetBalanceMethod = 'adjustment' | 'opening'`;
  - `methodTwoAvailability(role: 'unknown' | OwnRole, currencyLocked: boolean): 'available' | 'has-transactions' | 'owner-only'`. A role that is unknown or `not-owner` gives `owner-only`; a locked currency gives `has-transactions` for the owner.
  - `differenceOf(current: bigint, next: bigint): { direction: Direction; amountMinor: bigint } | 'none'`: exact, and correct beyond 2^53.
  - `fitsOneAdjustment(diff)` (`≤ MAX_WIRE_MINOR`).
  - `validateSetBalance(values: { balance: string; method: SetBalanceMethod | null; date: string }, ctx: { currency: string; current: Money; openingDate: string | null; methodTwo: MethodTwoAvailability })` gives field errors in the order method, balance, date, or `{ method: 'adjustment', newBalance, expectedBalance: ctx.current } | { method: 'opening', opening: { minor, currency, date } }`.
  - Its rules:
    - a missing method;
    - a balance error from `validateBalance` (empty → `FIELD_AMOUNT_NEEDED`);
    - an equal balance → "The new balance is the same as the current balance. Nothing was changed." (Q8);
    - a difference too large → G1's Story 2 text (Q9);
    - an unavailable method 2 → its reason;
    - method 2 without an opening date and with an empty or invalid date → the shared date texts (Q7).
  - The currency is read at validation time (#417 D8).
- `SetBalanceDialog.tsx`: a native `<dialog>` with `showModal()`, rendered inside the page subtree (no portal), Escape through `onCancel`, wired as `EditTransactionDialog` is. It contains:
  - Accessible name: the h2 "Set the balance of `<bdi>{name}</bdi>`".
  - "Current balance: {formatMoney}" as plain text.
  - The "New balance in {CODE}" text input: `inputMode="decimal"`, `autoComplete="off"`, never `type="number"`.
  - A `<fieldset>` radio group (legend "How to set the balance") with **neither radio checked** (A4). Each radio has its effect text linked by `aria-describedby`.
  - An unavailable method 2 is a native `disabled` radio. Its reason is visible text (G1 Story 4 texts), linked from the radio and from the fieldset's `aria-describedby`, so it is announced when the group is entered.
  - The method 2 date field: only when method 2 is chosen and `openingDate === null`; text input with the hint "Format YYYY-MM-DD", prefilled with the `localDate` prop.
  - The Q5 sentence when `hasPendingUndo`: "Undoing a pending deletion on this page will change the balance again."
  - **A dialog-local polite live region**, mounted with the dialog, for the difference preview (A10: "An income of 245.50 EUR will be added. The new balance will be 1,200.00 EUR."). It is display only, and its text comes from `differenceOf`.
  - `ProblemAlert` for refusals; field errors with `aria-invalid` and `aria-describedby`, and focus to the first invalid field.
  - Submit "Set balance" with the in-flight ref and `aria-disabled` while pending (#342 D6), then "Cancel".
- `TransactionSubject.tsx`: the **one** place a transaction's subject is rendered. An ordinary transaction gives `<bdi>{payee}</bdi>`; an adjustment gives the fixed text node `BALANCE_ADJUSTMENT_LABEL` ("Balance adjustment"), defined once in `messages.ts`. Plain-text builders (announcer messages, hidden button text) use `subjectParts(transaction)` from `register-model.ts`.

**Changes to #417's files:**
- `TransactionsPage.tsx`:
  - Loads `fetchOwnRole()` in parallel with the two reads on mount (the `AccountsPage` pattern), and re-reads it once after a 403 from method 2.
  - Holds `setBalanceOpen`.
  - Renders the "Set balance" `<button>` right after the "Current balance" line, only in the loaded view. Its hidden text is " of `<bdi>{name}</bdi>`" (Story 1: a unique accessible name).
  - Passes the dialog `account`, `register.balance`, `role`, `hasPendingUndo` (any undo entry `pending` or `busy`) and `clock.localDate()`. `page-clock.ts` stays imported by the page only.
  - **After a success** (either method): the dialog closes, and the page reloads the account list and the register from the first page, keeping the size (#417 D9, A11).
    - The page status says "Balance set to {amount}.", using the write's own answer: method 1 `BalanceAdjustmentDto.balance`; method 2 the correction's `AccountDto.balance`, which equals the new opening balance because the account holds no transaction. The "Current balance" line still shows the reloaded register's balance (#417 D2 unchanged).
    - Focus: method 1 → the new line when it is on the first page, else the list's h2; method 2 → the "Set balance" control. G1 asks for both status and focus here, a named exception to #417's one-mechanism rule.
  - **`balance-changed` and `has-transactions`:** the page reloads both reads, using the sequence guard. The dialog **stays open** with the typed balance, method and date. Its current balance becomes the reloaded one and the preview is recomputed, and the dialog shows its Story 6 message. A method 2 that has become unavailable stays checked but disabled with its reason, and a new submit refuses it at the method field, sending nothing.
  - `not-found` → "This account no longer exists.", then the page reloads into its not-found view.
- `TransactionList.tsx`, `DeleteTransactionDialog.tsx`, `UndoPanel.tsx`, `register-model.ts` (`lineLabel`), `undo-model.ts` (`PendingUndo.subject` becomes `{ kind, payee: string | null, date, amountText }`), `messages.ts`, `alert-view.ts`: every subject goes through `TransactionSubject` or `subjectParts`. The words "Balance adjustment" therefore appear as text in the list line (in the payee's place, same reading order), the delete dialog description, the undo entry, the Edit and Delete buttons' hidden text, and the announcer and status messages. Never an icon or colour alone (NFR-394-e).
- `undoLabels`: the "same subject" key is built from the **displayed** text, normalised as T417-04. An adjustment and an ordinary payee typed "Balance adjustment" then count as the same subject and both get date and amount, so labels never collide (see O-1).
- `EditTransactionDialog.tsx` and `TransactionFields.tsx`: for `kind === 'balanceAdjustment'` the heading and the dialog's accessible name read "Edit balance adjustment". The fields are date, direction, amount and account (move) only, with **no payee and no note field**. Saving calls `editBalanceAdjustment`. `form-model.ts` gains `validateAdjustmentEdit` (the #417 rules minus payee and note). `kind-mismatch` shows "This transaction changed. The list has been reloaded." and reloads. The add form is unchanged and always ordinary.
- `alert-view.ts` and `messages.ts`: the Story 6 rows, with these readings:
  - 403 on method 2 → "Only the owner can change an opening balance." and the role re-read;
  - 403 on method 1 → #417's write-403 text and `onForbidden()`;
  - 400 `currency_mismatch` → G1's text and an account reload.

**E2E and audits (frontend-dev):**
- `e2e/transaction-stubs.ts`: every stubbed body gains `kind`, and the `satisfies` types then force it. Adjustment fixtures have `payee: null, note: null`.
- New `e2e/set-balance.spec.ts` covers Stories 1 to 4, 6 and 7 in both browsers, with a request counter for the "nothing is sent" cases.
- `e2e/audited-pages.ts` gains ten states:
  - `set-balance-open`;
  - `set-balance-adjustment-preview`;
  - `set-balance-opening-owner`;
  - `set-balance-opening-has-transactions`;
  - `set-balance-opening-member`;
  - `set-balance-errors`;
  - `set-balance-changed`;
  - `transactions-after-adjustment`;
  - `edit-adjustment`;
  - `delete-adjustment-undo` (the delete dialog and then the undo panel, two axe runs).
- The real-stack journey (`e2e/transactions-journey.ts`, `own-accounts` path) gains two required facts:
  - `set-balance-opening`: method 2 on the new EUR canary account before its first transaction;
  - `set-balance-adjustment`: method 1 later, observed with `X-XSRF-TOKEN`; the adjustment is then deleted, so the journey's residue rule holds.

### D11 Telemetry (NFR-87, NFR-99)

- Operation `balance_adjustment_create`; span `Ledger.CreateBalanceAdjustment`; new reasons `balance_changed`, `balance_unchanged`, `adjustment_out_of_range`, `transaction_kind_mismatch`. `currency_mismatch` reports `invalid`.
- The adjustment edit uses `transaction_update` and its span.
- A success logs `transaction_id` only. **No balance, expected balance, new balance, amount, direction, date or kind** appears in a log line, span tag, metric attribute or problem body. `LedgerLog` signatures stay as R-413-16 allows.

## Boundaries and contracts

- **Contracts types:** `TransactionKinds`, `CreateBalanceAdjustmentRequest`, `EditBalanceAdjustmentRequest` and `BalanceAdjustmentDto` (new); `TransactionDto` and `TransactionListItemDto` (`Kind`, nullable `Payee`); `LedgerErrorCodes` (+4); `AuditAction.LedgerBalanceAdjustmentCreate`.
- **Wolverine messages:** none.
- **Module surface (`LedgerModule`):**
  - `AddLedgerModule` keeps its signature and additionally registers `CreateBalanceAdjustmentHandler` (scoped).
  - `MapLedgerEndpoints` maps **16** operations: 7 account, 7 transaction, and the two adjustment operations.
  - Exported module types stay exactly `LedgerModule`, `LedgerDbContext`, `LedgerDbContextOptions` (R-L9).
  - The module still reads no configuration (R-L6) and runs no background work.
- **Dependencies:** no new project reference. Ledger → Audit.Contracts and Tenancy.Contracts as before.

## Public surface (deliberate) and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| `POST /api/ledger/accounts/{id}/balance-adjustments`, `PUT /api/ledger/transactions/{id}/balance-adjustment`, the new records, `TransactionKinds`, four codes | additive | the #394 screen; EP-05, EP-07 and EP-21 later |
| `TransactionDto`, `TransactionListItemDto`: `kind` added; `payee` may be `null` | **breaking for a strict client that requires a string payee.** The only client is the SPA, changed in the same PR. A browser tab still running the old bundle fails closed ("could not be loaded") on a register that holds an adjustment, until it is reloaded | SPA (#417 client and parsers), G5, the EP-05/EP-07 owners (forward note) |
| `PUT /api/ledger/transactions/{id}` | **behaviour change:** 409 `transaction_kind_mismatch` on an adjustment; the request is unchanged | SPA, G5 |
| `ledger.transactions` | new column `kind`; `payee_id` nullable; two checks | nothing outside the module; later report SQL |
| C# DTO constructors | source-breaking (`Kind` parameter) | tests (G4 fix-up) |
| `AuditAction` 14, audit checks | additive; checks widened | the audit reader (later) |
| `ledger.json`, SPA lock | changed; re-locked | spa lane |
| SPA: `src/shared/balance-entry.ts` (moved), `TransactionsPage` "Set balance" control, kind-aware subjects, the `Transaction` union type | visible screen change on #417's page | #417 owners, G5 (behaviour change 1) |

Everything else stays internal:
- the handlers, `TransactionKind`, `TransactionKindConverter`, `TransactionKindText`, `BalanceAdjustmentInput` and the command records;
- in the SPA, `set-balance-model.ts`, `SetBalanceDialog` and `TransactionSubject`.

## ADRs

**No ADR.** No earlier ADR or platform invariant changes:
- ADR-0013 amendment 1 point 2 treats a new action as a reviewed change;
- ADR-0027 Money is used unchanged on both new requests and the response;
- ADR-0005: no new module dependency or message;
- invariant 1: no new entity, and the tenant filter applies;
- ADR-0028: person ids stored as in #413.

## Architecture-test rules to add

Owner: G5 test-engineer for .NET; frontend-dev for SPA rows, which the test-engineer maps at G5 (no lane in `src/Decisya.Web/**`). Every new custom rule has a red and a green fixture, proven red first. "G4 fix-up" means the test-engineer adjusts an existing list before the build check.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-394-1 | **Kind fixed (A17):**<ul><li>`LedgerTransaction.Kind` has no setter (`SetMethod == null`);</li><li>`RecordAdjustment` is called only by `CreateBalanceAdjustmentHandler`;</li><li>`Record` only by `CreateTransactionHandler`;</li><li>`Edit` and `EditAdjustment` only by `EditTransactionHandler` (IL call scan, the R-413-12 shape, compiler-generated nested types included);</li><li>`MarkDeleted`, `TryRestore` and `TryExtendUndo` never write `Kind` or `PayeeId`;</li><li>unit: `Edit` on an adjustment and `EditAdjustment` on an ordinary row throw.</li></ul> | Ledger | `LedgerActorViewTests` (extended) or new `LedgerTransactionKindRuleTests` |
| R-394-2 | **Requests:**<ul><li>no Ledger.Contracts `*Request` type has a member named (case-insensitive) `kind`, `type`, `payeeId`, `balance` or `difference`;</li><li>`CreateBalanceAdjustmentRequest` has exactly `NewBalance` and `ExpectedBalance`, both `MoneyDto`;</li><li>`EditBalanceAdjustmentRequest` has exactly `Version`, `AccountId`, `Date`, `Direction`, `Amount` (no `Payee`, no `Note`);</li><li>`CreateTransactionRequest.Payee` and `EditTransactionRequest.Payee` stay **non-nullable** (`NullabilityInfoContext`);</li><li>R-413-13's forbidden names and R-393-4's clock names cover the new requests.</li></ul> | Ledger | `LedgerModuleBoundaryTests` |
| R-394-3 | **Public surface** (R-413-5 changed, G4 fix-up):<ul><li>Ledger.Contracts exports the existing types plus `TransactionKinds` (exactly `ordinary` and `balanceAdjustment`), `CreateBalanceAdjustmentRequest`, `EditBalanceAdjustmentRequest` and `BalanceAdjustmentDto`;</li><li>`LedgerErrorCodes` has exactly 29 constants;</li><li>`TransactionDto.Kind` and `TransactionListItemDto.Kind` are `string`, and their `Payee` is nullable and `[Sensitive]`;</li><li>exported module types still exactly three.</li></ul> | Ledger | `LedgerOpeningDateRulesTests` (lists), `LedgerModuleBoundaryTests` |
| R-394-4 | **Model** (R-413-4 extended):<ul><li>`transactions.kind` is `character varying(32)`, not null, converted by `TransactionKindConverter`, with no default in the model;</li><li>`payee_id` is nullable;</li><li>`ck_transactions_kind` and `ck_transactions_kind_fields` exist with the D1 SQL, built from the converter constants;</li><li>`fk_transactions_payee` is still composite on `tenant_id` and `NO ACTION`;</li><li>every index starts with `tenant_id`; no new index;</li><li>converter round trip for both values, and an undefined value throws;</li><li>`HasPendingModelChanges()` false.</li></ul> | Ledger | `LedgerModelTests` |
| R-394-5 | **Lock, purge and transaction discipline** (R-413-2, R-413-3, R-413-12 lists, G4 fix-up):<ul><li>`AccountLock.TakeAsync` and `ExpiredTransactionPurge.RunAsync` are each referenced by exactly **ten** handlers (the nine plus `CreateBalanceAdjustmentHandler`);</li><li>`ExplicitTransactionRule.AllowedTypes` gains it;</li><li>the `ICurrentCaller.get_PersonId` allow-list gains it;</li><li>it references `IAccountActivity.SummarizeAsync` and `BalanceGuard.AllowsAsync` and **does not reference `PayeeBook`** (A16);</li><li>no new `ExecuteUpdate` or `ExecuteDelete` site (R-413-1 unchanged).</li></ul> | Ledger | `LedgerLockRuleTests`, existing `ExplicitTransactionRule`, `LedgerActorViewTests` |
| R-394-6 | **Endpoint metadata** (R-413-7 changed, G4 fix-up):<ul><li>16 ledger endpoints;</li><li>the two new writes carry a `LedgerOperationMetadata` and no `Ledger.Owner`;</li><li>none carries `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`.</li></ul> | Api | `EntitlementMarkerTests` |
| R-394-7 | **Audit** (R-413-10 extended):<ul><li>14 action codes and 11 ledger subject codes;</li><li>the writer's shape and ambient matrix cover action 14;</li><li>`HasPendingModelChanges()` false;</li><li>the family scan (R-L21) puts `LedgerBalanceAdjustmentCreate` in the Ledger family;</li><li>a source scan: in Ledger, `AuditAction.LedgerBalanceAdjustmentCreate` appears only in `CreateBalanceAdjustmentHandler.cs`, and that file names no other `AuditAction` member (A18: one record).</li></ul> | Audit, ArchitectureTests | `AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` |
| R-394-8 | **Contract** (R-L20, R-W8):<ul><li>the generated document deep-equals `openapi/ledger.json`, including the response conditional of D3 (or its decided description fallback);</li><li>the SPA lock equals its hash.</li></ul> | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-394-9 | **DI** (R-413-6 extended): `CreateBalanceAdjustmentHandler` is scoped, and `ValidateScopes`/`ValidateOnBuild` pass on the real Api host | Ledger, Api | `LedgerRegistrationTests` |
| R-394-10 | **Personal data and amounts:**<ul><li>`[Sensitive]` on the nullable `Payee` and `Note` of both DTOs;</li><li>`PersonalDataLogRule` and R-413-16 still pass;</li><li>canary integration tests: an expected balance, a new balance and a difference never appear in a log, span tag, metric attribute, audit column or problem body (NFR-99, NFR-394-d).</li></ul> | Ledger | `PersonalDataLogRuleTests`, `LedgerTelemetryTests`, canary tests |
| R-W24 (changed) | **Import boundaries:**<ul><li>`src/transactions/**` may also import `../api/tenancy` (`fetchOwnRole` and `OwnRole` only);</li><li>`src/shared/balance-entry.ts` is imported only by `src/accounts/form-model.ts` and `src/transactions/set-balance-model.ts`;</li><li>`src/accounts/` no longer defines `validateBalance` or the moved messages.</li></ul> | `transactions-boundary.test.ts`, `accounts-boundary.test.ts` | Vitest |
| R-W34 | **Set-balance model:**<ul><li>`differenceOf` exact at ±(2^53−1) and for a difference above 2^53;</li><li>`fitsOneAdjustment` at 2^53−1 and 2^53;</li><li>the JPY, EUR and KWD conversion table of Story 2, negatives included;</li><li>`methodTwoAvailability` truth table (unknown, owner, not-owner × locked, unlocked);</li><li>every Story 2 field-error row, Q8 and Q9;</li><li>`set-balance-model.ts` holds no `Number(`, `parseFloat`, `/`, `%`, `Math.` or `Date`, and every amount is `bigint` (NFR-394-b).</li></ul> | `src/transactions/set-balance-model.test.ts`, `transactions-boundary.test.ts` | Vitest |
| R-W35 | **Subject text (NFR-394-e, A16):**<ul><li>`BALANCE_ADJUSTMENT_LABEL` is defined once (`messages.ts`);</li><li>in `src/transactions/**` a `payee` is rendered in JSX only in `TransactionSubject.tsx` (inside `<bdi>`), replacing R-W26's per-file `<bdi>` count for payees;</li><li>`kind` is compared only with `TRANSACTION_KINDS` values;</li><li>`undoLabels` gives date and amount to an adjustment and an ordinary "Balance adjustment" payee pending together.</li></ul> | `transactions-boundary.test.ts`, `undo-model.test.ts` | Vitest |
| R-W36 | **Dialog static rules:** `SetBalanceDialog.tsx` has no `type="number"` or `type="date"`, every input has `autoComplete="off"`, no raw HTML sink (S-c), and no `title=` or `aria-label=` with an expression; the account name is in `<bdi>` | `transactions-boundary.test.ts` | Vitest |
| R-W37 | **Client** (R-W27 extended):<ul><li>the parsers refuse an unknown `kind`, an ordinary line with a null payee, and an adjustment with a string payee or a non-null note;</li><li>`parseBalanceAdjustment` refuses another kind, another account, a `balance` different from the requested one, and mixed currencies;</li><li>every new status row maps;</li><li>`createBalanceAdjustment` sends exactly `newBalance` and `expectedBalance`, and `editBalanceAdjustment` exactly the five keys (no `payee`, `note` or `kind`);</li><li>a non-UUID id sends nothing.</li></ul> | `src/api/ledger-transactions.test.ts` | Vitest |
| R-W38 | **Messages** (R-W32 extended): each Story 6 row and the set-balance status map to their text, with no status, code, `title`, `detail` or `traceId` | `alert-view.test.ts` | Vitest |
| R-W39 | **Contract drift** (R-W28 extended):<ul><li>the key and `required` lists of the four new or changed schemas equal the client's;</li><li>`kind`'s enum equals `TRANSACTION_KINDS`;</li><li>`payee` is nullable in both response schemas and non-nullable in `CreateTransactionRequest` and `EditTransactionRequest`;</li><li>the two operations exist with their statuses;</li><li>the code enum contains the four codes.</li></ul> | `src/api/ledger-contract.test.ts` | Vitest |
| R-W40 | **Audited pages and journey** (R-W29, R-W33): `TRANSACTIONS_STATES` gains the ten D10 states; the journey's `REQUIRED_FACTS` for `own-accounts` gain `set-balance-opening` and `set-balance-adjustment` | `src/audited-pages.test.ts`, `src/transactions-journey.test.ts` | Vitest |

**G5 behaviour tests (besides the rules):**
- Every Gherkin scenario of Stories 1 to 7 at G1's levels.
- **The migrated schema** (Integration, real Postgres; new `LedgerTransactionKindMigrationTests`):
  - migrate to `AddTransactionsAndPayees`, seed transactions with the owner connection, then migrate to `AddTransactionKind`;
  - assert every row reads `ordinary`, 0 rows without a kind, and `column_default` of `kind` is null;
  - the checks refuse an adjustment with a payee or a note, an ordinary row without a payee, and an unknown kind;
  - a second `RunAsync` converges.
- **The write:** each D6 refusal with "nothing stored, no audit record" (audit count, `lock_version`, payee count unchanged); the date rule (opening date later than today, opening date earlier, no opening date) with a `FakeClock`; owner and member; entitlement missing; antiforgery missing (`Decisya.Bff.Tests`, one `POST` to the new route); 0 new `payees` rows (A16); the response balance equals the sent new balance.
- **Two-tenant isolation:** space B on space A's account by id for both methods and for the adjustment edit gets an identical 404 body; A's balance, transactions, opening balance and audit are unchanged. A caller without a resolved space is refused before any ledger query.
- **A17:**
  - a kind member on add and on edit → `body_invalid`;
  - the ordinary edit on an adjustment and the adjustment edit on an ordinary row → 409 `transaction_kind_mismatch`, nothing changed;
  - edit, move (another currency, amount re-entered), delete, undo and ten extensions of an adjustment keep `kind = balanceAdjustment`, with one #413 audit record each (A18) holding only the transaction id.
- **NFR-394-a:** the parallel matrix of Story 5 over 20 rounds, with 0 5xx and 0 `40P01`; the refusal set; balance identities.
- **NFR-394-c:** timing, reported and not gated.
- The fault matrix: audit append failure and `SaveChanges` failure leave nothing behind.

## G4 order by lane

| Order | Owner | Delivers |
| --- | --- | --- |
| 0 | — | **Starts only after #417 has merged to main** (Q10 A), on `issue/394-set-balance` from main |
| 1 | backend-dev | <ul><li>Ledger.Contracts (D6, D7, D9).</li><li>Domain: `TransactionKind`; `LedgerTransaction` (`Kind`, nullable `PayeeId`, `RecordAdjustment`, `EditAdjustment`, `SameAs`).</li><li>Infrastructure: `TransactionKindConverter`, the `LedgerDbContext` model (D1).</li><li>Application: `CreateBalanceAdjustmentHandler`, command and result records, the four outcomes, `EditTransactionHandler` (expected kind, adjustment path), `UndoTransactionDeleteHandler`, `TransactionQueries`, `TransactionMapper`, `TransactionKindText`, telemetry constants.</li><li>Endpoints: two routes, `BalanceAdjustmentInput`, `TransactionInput.ReadAdjustment`, refusal mapping.</li><li>`LedgerModule` registration.</li><li>Audit enum, converter, writer and checks.</li><li>`LedgerOpenApi` fix-ups; `openapi/ledger.json` written from this note.</li></ul> |
| 2 | main session | <ul><li>`dotnet ef migrations add` for both migrations, the D1 hand-check of `Up`, and the idempotent scripts with their rollback headers (D1, D2 commands).</li><li>Build with `-warnaserror`.</li><li>The contract test, then the SPA lock re-lock.</li></ul> |
| 3 | test-engineer (G4 fix-up) | <ul><li>DTO constructor call sites (`Kind`).</li><li>The R-413-2, -3, -5, -7, -10 and -12 lists per R-394-3, -5, -6, -7.</li><li>Any #413 test that assumed a non-null payee on a read.</li></ul> |
| 4 | frontend-dev | After step 2 (`ledger.json` final): D10 in full, the `src/shared/` move, the E2E stubs, specs and audited states, R-W24 and R-W34 to R-W40. No npm change |
| 5 | main session | `npm run typecheck`, `lint`, `test` and `build` in `src/Decisya.Web`; the .NET fast suite |
| 6 | Marco | The E2E run. The binding run is CI's `e2e` job, where the transactions journey path reads `own-accounts` in both browsers |
| G5 | test-engineer | R-394-1 to R-394-10, the SPA rows (mapped), the behaviour tests above |
| — | identity-dev, platform-dev, devops | **Nothing** |

**Fixed interface:**
- routes, operationIds, records, constants and codes (D6, D7, D9);
- the wire values `ordinary` and `balanceAdjustment`, and the stored values `ordinary` and `balance_adjustment`;
- the column, checks and migration names;
- audit code 14 and its stored code;
- the SPA function names, result kinds, `TRANSACTION_KINDS` and the ten audited state names.

**Stop-and-report points for G4:**
- EF generates anything for `AddTransactionKind` beyond D1's four steps (for example a drop and re-create of `fk_transactions_payee` or an index), or refuses a partly nullable composite foreign key under `TenantDbContext`.
- The OpenAPI generator cannot emit D3's `if`/`then`/`else`. Apply the decided description fallback, and report it in the G4 evidence.
- The payee subquery with `FirstOrDefault` does not translate to one SQL statement in the register (a split query, client evaluation or a second round trip). Never fall back to raw SQL or `IgnoreQueryFilters`.
- #417's merged page differs from this tree in a way that changes the dialog slot (the "Current balance" line, `EditTransactionDialog`, `UndoPanel`'s subject).
- Any part seems to need a new package.

## Notes for G1 and G5 (readings of G1 against the code; no answer from Marco needed)

- **N-1 (Story 4 last scenario, Story 6 table):** "409 opening balance unchanged" is **400** `ledger.opening_balance_unchanged` in #393's existing API (`LedgerEndpoints.Refusal`), and the existing client maps it to `unchanged`. Q1 A forbids an API change, so G5 tests the 400.
- **N-2 (Story 3 first scenario):** "the first list line 'Balance adjustment' … balance after '1,200.00 EUR'" holds when the account has no line dated after the adjustment. With future-dated lines, the adjustment is not the first line, and its `balanceAfter` is the new balance minus those later lines; the current balance still equals the new balance. G5 seeds the scenario without later-dated lines and adds one case with a future-dated line that asserts the current balance only.
- **N-3 (Story 3, A17 scenario):** "a kind or payee member for an adjustment is refused as not in the schema or invalid" is realised as follows:
  - `kind` on add or edit → 400 `body_invalid`;
  - `payee` or `note` on the adjustment edit → 400 `body_invalid`;
  - the ordinary edit route, which always carries a payee, on an adjustment → 409 `transaction_kind_mismatch` (D4).
- **N-4 (A6):** the adjustment's date is the server's choice and skips the typed-date bound of `today + 365` (D6 step 10, the 366-day edge).
- **N-5 (Story 5 invalid-input table):** "above 8 KB" holds; the new write's limit is 4 KiB, so G5 also tests 4 KiB + 1.
- **N-6 (NFR rows):** NFR-394-a..e are carried by the orchestrator into `nfr.md` on this issue's branch, as G1 proposed. This note does not edit `nfr.md`.

## Open question for Marco (does not block; my recommendation and its risks)

- **O-1 An ordinary payee typed "Balance adjustment".** Payees are free text (#413 Q1). A person can type an ordinary transaction's payee as "Balance adjustment", and the list then shows the same words as for a real adjustment. Reports stay correct, because they read the stored kind (your Q2 C reason). The risk is on the screen only.
  - **A (recommended): accept.** The kind decides everything that counts: the API, reports and audit. Undo labels never collide (D10 `undoLabels`). Risk: a member could make an ordinary line look like an adjustment on screen. It is attributable through creator, editor and the audit actor.
  - **B: reserve the label in the API.** A payee whose normalised text equals "Balance adjustment" is refused with `payee_invalid` on add and edit. Risks: a new rule in #413's payee validation, a G3 delta, and a refusal people may find odd. Existing synthetic rows are unaffected.
  - **C: add a second visible marker on adjustment lines** (for example the tag "Set by Set balance"). Risks: more text per line, two more axe states, and a change to G1's wording.

## Notes for G3

- **New attack surface:** two write routes.
  - The set-balance POST takes two Money members (4 KiB, strict JSON) and has no free text.
  - The adjustment PUT is the #413 edit without payee and note.
  - Validation runs before any query; antiforgery is applied at the BFF; there is no `Ledger.Owner` (Q4 A: members set balances, attributable by creator and audit actor).
- **BOLA and tenancy:** the account lock and every load go through the tenant filter. Another space's or a missing account gives the identical 404. The composite foreign keys still make a cross-space reference impossible. There is no `IgnoreQueryFilters`, raw SQL or `[AllowCrossTenant]`.
- **Integrity:** the difference is computed under the account lock from one summary statement. A stale view is refused (`balance_changed`), never written. The result equals the typed value exactly.
- **Kind integrity (A16, A17):** the database checks tie kind to payee and note. The kind has no setter. No request carries it. Each edit route refuses the other kind. Creating an adjustment creates no payee row.
- **Disclosure:** the 409 bodies carry only a code. Neither balance is echoed in a problem body, log, span or metric (R-394-10). `balance_changed` tells the caller that the account changed, which a member could already learn by reading the register.
- **Method 2:** #393's route unchanged (owner-only, has-transactions). The last-writer-wins residual between two sessions of the owner is in D8.
- **Audit:** one new action under the ledger family's rules, with the subject only; existing actions for later writes.
- **Migration:** the rollback is refused once adjustments exist; roll forward only.
- **Client:** answers are tied to what was asked (`parseBalanceAdjustment`); the role is read from `tenancy/me`, and an unknown role offers no owner-only method; there is no storage and nothing in the address or the title (A13).
- **O-1:** the payee spoofing on screen, above.

## Out of scope

As G1 lists:
- a category on the adjustment (EP-06);
- payee suggestions and merge (EP-05);
- reports and filters by kind (EP-07; the contract makes them possible);
- an index for reports by kind;
- a reconcile flow, bulk adjustments, and adjustments at an earlier date;
- splitting a large difference (Q9 B);
- choosing the adjustment's date or note (Q6 B);
- changing #393's rules (Q1 B, Q4 C);
- displaying creator and last editor (EP-21);
- a pending-deletion list (#417 Q6).

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #394 -->
