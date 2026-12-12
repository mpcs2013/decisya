# Architecture note – transactions by hand: add, edit (and move), delete with undo (issue #413, EP-04, API and data)

## Context

#413 (EP-04, Phase 1, full tier, host run) adds the first ledger entries: an owner or a member of a space adds, reads, edits, moves, deletes and undoes a transaction on one of the space's accounts. The balance becomes the opening anchor plus the live transactions dated on or after the opening date. Every write is audited in its own transaction (ADR-0013), with no payee, note, amount or date in the record. Creator and last editor are stored as the person id (ADR-0028, R-P22). The screen is a follow-up issue.

- **Done when (manifest):** contract tests, two-tenant isolation tests and a parallel-write balance test pass; G5 maps AC-04-1 to AC-04-5 (the category part deferred to EP-06); the R-P22 rule passes.
- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/413.md`, including Marco's G1 decisions of 2026-12-12 (binding: Q1 to Q5, the limits, NFR-100, the opening anchor) and his G2 decisions of 2026-12-12 (binding: Q-1 A, Q-2 B, Q-3 C, Q-4 A with a default of 10 extensions, Q-5 A);
  - `docs/requirements/413-ledger-transactions.md` (G1 PASS): Stories 1 to 8 and 3b, A1 to A11 with A1b and A8b;
  - NFR-80 to NFR-101 in `docs/requirements/nfr.md`;
  - `docs/intake/decisya-phase1.md` EP-04, EP-05, EP-06, EP-07, EP-21, and NFR-04 (BL-C1b);
  - the notes of #341, #342, #393, #334 and #402, with #393's "Carried to EP-04" items 1 to 5. This note follows them wherever it doesn't say otherwise;
  - ADR-0001, ADR-0005, ADR-0006, ADR-0012, ADR-0013 (with amendment 1), ADR-0024 (with amendments 1 to 3), ADR-0027, ADR-0028.
- **Code read:** `src/Decisya.Api/Program.cs` and `Configuration/LedgerOpeningDateOptions.cs` (the #393 setting precedent); `tests/Decisya.ArchitectureTests/LedgerOpeningDateSourceRule.cs`; `src/Modules/Ledger/**` (every handler, `AccountBookLock`, `IAccountActivity`, `NoAccountActivity`, `AccountQueries`, `AccountMapper`, `Account`, `AccountBook`, `LedgerDbContext`, `LedgerEndpoints`, `LedgerJson`, `LedgerTelemetry`, `LedgerModule`, the Contracts); `src/Modules/Audit/**` (`AuditAction`, `AuditActionConverter`, `AuditWriter.IsLedgerAction`, `AuditDbContext` checks, the migration list); `src/Decisya.Infrastructure.Persistence/TenantDbContext.cs`; `src/Decisya.SharedKernel/Tenancy/*`; `src/Decisya.Api/Authentication/RequestCaller.cs`, `Messaging/DecisyaMessagingExtensions.cs`, `Messaging/EnvelopeTenantMiddleware.cs`; `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (grants); `tests/Decisya.ArchitectureTests/{CrossTenantQueryRule,BulkStatementCallSiteRule,ExplicitTransactionRule,AccountCascadeRuleTests,PersonIdValueReaderRuleTests,IdentityColumnRuleTests}.cs`; `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.cs`; `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerOpeningDateRulesTests.cs`; `src/Decisya.Web/src/api/ledger-contract.test.ts`.
- **Not run:** `gh issue view 413` (no shell in this session). Scope comes from the manifest and G1.

**Result in one line:** two new tables and one changed table in `ledger`; seven new `/api/ledger` operations (a per-account register with keyset pagination among them); twelve new error codes; five new audit actions; one new Api setting `Ledger:UndoMaxExtensions`; a per-account row lock with a fixed lock order; the balance stays computed; soft delete with a stored deadline, expired rows invisible at the deadline and purged at the next write to their account; `DELETE` on `ledger.transactions` for the ledger role. No new project, package, Wolverine message, background job, ADR, BFF, realm, AppHost, stack or CI change.

**The two conflicts found in the first run are settled by Marco's decisions (see "Decisions (Marco 2026-12-12)"):**
1. **The clean-up (Q-3 C).** No background job: an expired deletion is removed only by a write to its own account, inside the ambient tenant, under the account lock. No cross-tenant read, no minted tenant scope, no `[AllowCrossTenant]` type: CLAUDE.md invariant 1, ADR-0012, R-L4 and the intake's NFR-04 (BL-C1b) stay unchanged, and no ADR-0029 is written.
2. **The amount on the request (Q-2 B).** Every request amount is ADR-0027 Money `{ amountMinor, currency }`; ADR-0027 is kept, unamended. G1's scenario "The currency cannot be sent" changes (see "Notes for G1 and G5").

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web (no screen here; lock re-locked)"] -->|"/api/ledger/transactions*, /api/ledger/accounts/{id}/transactions (cookie, X-XSRF-TOKEN, Decisya-Confirm on DELETE)"| bff
  bff["Decisya.Bff (no change)<br/>antiforgery on every non-safe verb; headers copied"] -->|"Bearer"| api
  subgraph api["Decisya.Api"]
    oa["OpenApi/LedgerOpenApi (+operations, +codes, +header, +410, +query parameters)"]
    cfg["Configuration/LedgerUndoOptions (new): Ledger:UndoMaxExtensions,<br/>default 10, 10 to 20, ValidateOnStart"]
    prog["Program.cs: AddLedgerUndoOptions(),<br/>AddLedgerModule(cs, maxDaysAhead, undoMaxExtensions)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints: + /transactions (POST, GET, PUT, DELETE, undo, undo-extension)<br/>+ GET /accounts/{id}/transactions (keyset pages)<br/>no Ledger.Owner on transaction writes (Q3 A)"]
    h["Application: Create/Edit/Delete/Undo/ExtendUndo handlers, TransactionQueries,<br/>AccountLock (row lock), ExpiredTransactionPurge (on every account write), PayeeBook,<br/>TransactionActivity (replaces NoAccountActivity), ActorView"]
    dom["Domain: LedgerTransaction, Payee, PayeeName, TransactionNote,<br/>TransactionLimits, UndoExtensionLimit, BalanceImpact, BalancePath"]
  end
  prog --> cfg
  prog -- "undo extension limit (factory)" --> h
  lc["Ledger.Contracts: transaction requests and DTOs, TransactionDirections,<br/>TransactionActors, LedgerHeaders, TransactionPageSizes, +12 codes, openapi/ledger.json"]
  tc["Tenancy.Contracts: ITenantMemberSet (existing, first consumer)"]
  ac["Audit.Contracts: AuditAction 9..13 (ledger.transaction.*)"]
  mig["Migrator: decisya_ledger + DELETE on ledger.transactions"]
  pg[("postgres: ledger.accounts (+lock_version, +ak), ledger.payees (new),<br/>ledger.transactions (new); audit.audit_records (+5 codes)")]
  ep --> h --> dom
  h -- "GetCurrentAsync()" --> tc
  h -- "AppendAsync(entry, tx)" --> ac
  ep -. DTOs .-> lc
  h -- "decisya_ledger: SELECT, INSERT, UPDATE; DELETE on accounts and transactions" --> pg
  mig -- "owner" --> pg
  spa -. "ledger-contract.lock.json" .-> lc
```

The C4 container view is unchanged: browser, BFF, Api, migrator, database. No background loop, hosted service or scheduled message is added: every removal of an expired row happens inside a user's request.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (new request and DTO records, `TransactionDirections`, `TransactionActors`, `LedgerHeaders`, `LedgerErrorCodes`, `openapi/ledger.json`) | changed / new | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/*`, `Application/*`, `Infrastructure/LedgerDbContext.cs`, `Endpoints/*`, `LedgerModule.cs`) | changed / new | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/Migrations/<ts>_AddTransactionsAndPayees.*`, `deploy/sql/ledger/<ts>_AddTransactionsAndPayees.sql` | new, generated | **main session** (`dotnet ef`) |
| `src/Modules/Audit/**` (`AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext` checks) | changed | backend-dev |
| `src/Modules/Audit/Decisya.Modules.Audit/Infrastructure/Migrations/<ts>_AddLedgerTransactionActions.*`, `deploy/sql/audit/<ts>_AddLedgerTransactionActions.sql` | new, generated | **main session** |
| `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (one more `TableGrant`) | changed | backend-dev (owns the role grant) |
| `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | changed | backend-dev |
| `src/Decisya.Api/Configuration/LedgerUndoOptions.cs` (the `Ledger:UndoMaxExtensions` setting, Q-4 A) | new | backend-dev |
| `src/Decisya.Api/Program.cs` (two lines: `AddLedgerUndoOptions()` and the fourth `AddLedgerModule` argument) | changed | backend-dev (identity-dev's routing lane covers `Program.cs` too; the #393 precedent folds it into the backend-dev run) |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` | changed (re-lock) | **main session** |
| `tests/**` (Ledger, Audit, Api, Bff, ContractTests, Migrator, ArchitectureTests) | changed / new | test-engineer (G4 fix-up, then G5) |
| `*.csproj`, `Directory.Packages.props`, lock files, `decisya.slnx`, `appsettings*.json`, `src/Decisya.Bff/**`, `src/Decisya.AppHost/**`, `deploy/compose/**`, `.github/**`, the SPA source | **unchanged** (the setting's default applies; no stack or AppHost sets it) | nothing expected |

**Packages: none.** NodaTime, the Npgsql provider (`IncludeProperties`, `HasFilter`) and `Microsoft.Extensions.Options` (already used by `LedgerOpeningDateOptions`) are all present. The Ledger csproj already references Tenancy.Contracts (for `ITenantMemberSet`) and Infrastructure.Persistence (for `PersonIdValueConverter`).

## Boundaries and contracts

### Contracts types and messages

**Wolverine messages: none.** No cross-module reaction; handlers stay plain internal classes (the #341 shape), so ADR-0024's first-handler prerequisites stay untriggered. No scheduled message either (`DurabilityMode.MediatorOnly`, ADR-0024 amendment 1; Q-3 C needs none).

**`Decisya.Modules.Ledger.Contracts`** (version rule unchanged: additive on the wire; every C# caller is in this solution). As decided: Q-1 A (the register), Q-2 B (Money on every request), Q-4 A (the extension).

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// Add a transaction. No defaults except Note: every other member must be present.
/// AccountId: canonical "D" uuid text. Date: ISO yyyy-MM-dd. Direction: TransactionDirections.
/// Amount: ADR-0027 Money, amountMinor 1 to 2^53-1, currency must equal the account's, else
/// ledger.currency_mismatch (Q-2 B; no conversion).
public sealed record CreateTransactionRequest(
    string AccountId, string Date, string Direction, MoneyDto Amount,
    [property: Sensitive] string Payee, [property: Sensitive] string? Note = null);

/// Edit (and move). Every member must be present; Note null or blank removes the note.
/// Version: the opaque Version the caller read. AccountId: the transaction's account after the edit
/// (another account of the space is a move, A8b); Amount.currency must equal that account's currency, so on a
/// move it is the destination's, and the amount may change in the same request (no FX conversion, Q-2 B).
public sealed record EditTransactionRequest(
    string Version, string AccountId, string Date, string Direction, MoneyDto Amount,
    [property: Sensitive] string Payee, [property: Sensitive] string? Note);

/// A live transaction. Amount is positive; Direction gives the sign. CreatedBy and LastEditedBy are
/// TransactionActors values only (R-P22). Version is opaque text.
public sealed record TransactionDto(
    Guid Id, Guid AccountId, string Date, string Direction, MoneyDto Amount,
    [property: Sensitive] string Payee, [property: Sensitive] string? Note,
    string CreatedBy, string LastEditedBy, string Version);

/// The answer to a delete and to an undo extension. UndoUntil: UTC instant, "uuuu-MM-ddTHH:mm:ss.fffZ"
/// (truncated to milliseconds). UndoRemainingMilliseconds: UndoUntil minus the server's now of the same
/// request, so the screen counts down without a browser clock (R-W17). ExtensionsLeft: the server setting
/// Ledger:UndoMaxExtensions minus the extensions used, never below 0 (10 after a delete at the default).
public sealed record TransactionDeletionDto(
    Guid TransactionId, string UndoUntil, long UndoRemainingMilliseconds, int ExtensionsLeft);

/// One register line: the TransactionDto members plus the balance after it in the stable order
/// (the opening-anchor rule: forward from the anchor for counting items, backward for history items).
public sealed record TransactionListItemDto(
    Guid Id, Guid AccountId, string Date, string Direction, MoneyDto Amount,
    [property: Sensitive] string Payee, [property: Sensitive] string? Note,
    string CreatedBy, string LastEditedBy, string Version, MoneyDto BalanceAfter);

/// One register page, newest first. Items, every BalanceAfter and Balance (the account's current balance)
/// come from one database snapshot. PageSize echoes the size used. NextCursor: opaque text, null on the
/// last page.
public sealed record TransactionPageDto(
    IReadOnlyList<TransactionListItemDto> Items, MoneyDto Balance, int PageSize, string? NextCursor);

/// The allowed register page sizes (Q-1 A). Any other value is ledger.page_size_invalid.
public static class TransactionPageSizes
{
    public const int Small = 10;
    public const int Default = 50;
    public const int Large = 100;
}

public static class TransactionDirections
{
    public const string Income = "income";
    public const string Spending = "spending";
}

/// The only wire values of CreatedBy and LastEditedBy (ADR-0028 decision 5 c, R-P22).
public static class TransactionActors
{
    public const string You = "you";
    public const string Member = "member";
    public const string FormerMember = "formerMember";
}

/// The delete's required confirmation of intent (G1 Story 4).
public static class LedgerHeaders
{
    public const string Confirm = "Decisya-Confirm";
    public const string ConfirmDelete = "delete";
}

public static class LedgerErrorCodes
{
    // ... the thirteen existing codes unchanged; AmountInvalid, CurrencyInvalid and CurrencyMismatch are reused ...
    public const string DirectionInvalid = "ledger.direction_invalid";
    public const string TransactionDateInvalid = "ledger.transaction_date_invalid";
    public const string PayeeInvalid = "ledger.payee_invalid";
    public const string NoteInvalid = "ledger.note_invalid";
    public const string ConfirmationRequired = "ledger.confirmation_required";
    public const string TransactionChanged = "ledger.transaction_changed";
    public const string TransactionUnchanged = "ledger.transaction_unchanged";
    public const string BalanceOutOfRange = "ledger.balance_out_of_range";
    public const string UndoExpired = "ledger.undo_expired";
    public const string UndoExtensionLimit = "ledger.undo_extension_limit";
    public const string CursorInvalid = "ledger.cursor_invalid";
    public const string PageSizeInvalid = "ledger.page_size_invalid";
}
```

`LedgerErrorCodes` then holds 25 constants (13 existing, 12 new). `CurrencyMismatch` (existing, 400) is now reachable from the transaction create and edit.

Rules: no request type has a member named (case-insensitive) `id`, `tenantId`, `createdBy`, `lastEditedBy`, `creator`, `editor`, `personId`, `userId`, `email` or `category` (R-413-13). Account names, payees and notes are `[Sensitive]` (NFR-62, NFR-99).

**`Decisya.Modules.Tenancy.Contracts`:** unchanged. Ledger is the first consumer of `ITenantMemberSet.GetCurrentAsync` (#402 N-E).

**`Decisya.Modules.Audit.Contracts`** (ADR-0013 amendment 1 point 2: a new action is a reviewed change to the closed set; this note, G3 and G6 are that review):

```csharp
/// A tenant user (owner or member) added a ledger transaction. Subject = transaction id. Appended only by Modules.Ledger.
LedgerTransactionCreate = 9,       // stored "ledger.transaction.create"
/// A tenant user edited a ledger transaction, a move to another account included. Subject = transaction id.
LedgerTransactionUpdate = 10,      // stored "ledger.transaction.update"
/// A tenant user deleted a ledger transaction (undo window opened). Subject = transaction id.
LedgerTransactionDelete = 11,      // stored "ledger.transaction.delete"
/// A tenant user undid a deletion within its window. Subject = transaction id.
LedgerTransactionUndo = 12,        // stored "ledger.transaction.undo"
/// A tenant user extended a pending deletion's undo window by 60 s (Q-4 A). Subject = transaction id.
LedgerTransactionUndoExtend = 13,  // stored "ledger.transaction.undo_extend"
```

- `AuditEntry` and `IAuditWriter` are unchanged. `AuditActionConverter` gains the constants and both directions; `AuditWriter.IsLedgerAction` lists all ten ledger actions, so amendment 1's shape rule (subject required, no feature key) and ambient rule (`Tenant` equal to the entry's tenant; `None` refused) cover them.
- The record holds tenant, action, subject (transaction id), `actor_person_id` (the caller), time, trace id. No account id, payee, note, amount, currency, date or direction. A move writes one `update` record and names neither account.
- An extension writes one `undo_extend` record holding only the transaction id as subject (with the common columns above; no deadline, no count).
- The purge of expired rows (Q-3 C) writes no record of its own: it runs inside a user's audited write, and the deletion it completes was audited when the user deleted. Refusals write none.

### Public module surface (`LedgerModule`)

- New public constants: `TransactionsTable = "transactions"` and `PayeesTable = "payees"` (used by `ToTable` and the migrator's grant).
- `DatabaseRole` doc: "SELECT, INSERT and UPDATE on the schema; DELETE on `accounts` and `transactions` only".
- New public constants for the Api-owned setting (the #393 `OpeningDateMaxDaysAhead*` pattern): `public const int UndoMaxExtensionsDefault = UndoExtensionLimit.DefaultExtensions;` (10), `public const int UndoMaxExtensionsMin = UndoExtensionLimit.MinExtensions;` (10), `public const int UndoMaxExtensionsMax = UndoExtensionLimit.MaxExtensionsBound;` (20).
- **`AddLedgerModule` signature changes (source-breaking, callers in this solution only):**

  ```csharp
  public static IServiceCollection AddLedgerModule(
      this IServiceCollection services, string connectionString,
      Func<IServiceProvider, int> openingDateMaxDaysAhead, Func<IServiceProvider, int> undoMaxExtensions);
  ```

  `ArgumentNullException.ThrowIfNull(undoMaxExtensions)`; registers `services.AddSingleton(sp => UndoExtensionLimit.Create(undoMaxExtensions(sp)))` next to the opening-date limit. It additionally registers, scoped: `CreateTransactionHandler`, `EditTransactionHandler`, `DeleteTransactionHandler`, `UndoTransactionDeleteHandler`, `ExtendTransactionUndoHandler`, `TransactionQueries`, and `IAccountActivity` → `TransactionActivity` (replaces `NoAccountActivity`, which is deleted). **No hosted service** and no background work: the module still reads no configuration (R-L6); the Api passes the value in.
- `MapLedgerEndpoints` maps 14 operations (7 account, 7 transaction).
- Exported types stay exactly `LedgerModule`, `LedgerDbContext`, `LedgerDbContextOptions` (R-L9).

### The setting `Ledger:UndoMaxExtensions` (Q-4 A; owner: backend-dev, in the Api)

The #393 `Ledger:OpeningDateMaxDaysAhead` shape, one to one:

| Aspect | Rule |
| --- | --- |
| Key | `Ledger:UndoMaxExtensions` (environment form `Ledger__UndoMaxExtensions`), read only in `src/Decisya.Api/Configuration/LedgerUndoOptions.cs` |
| Value | ASCII digits only (`NumberStyles.None`, invariant culture; leading zeros accepted), a whole number from 10 to 20 |
| Absent | 10 (`LedgerModule.UndoMaxExtensionsDefault`); nothing in `appsettings*.json`, AppHost or the stack sets it |
| Invalid (present, not digits, or outside 10 to 20) | the host refuses to start through `ValidateOnStart`; the message names the key and the bounds, never the value: `"Ledger:UndoMaxExtensions must be a whole number of extensions from 10 to 20."` (built from the constants) |
| Read | once, at start-up; not a secret; a change needs a restart |
| Second guard | `UndoExtensionLimit.Create(int)` throws `ArgumentOutOfRangeException` (fixed message, no value) outside 10 to 20, so a path that skipped validation fails instead of running on a default |

```csharp
namespace Decisya.Api.Configuration;

internal sealed class LedgerUndoOptions
{
    internal const string MaxExtensionsKey = "Ledger:UndoMaxExtensions";
    public int MaxExtensions { get; set; } = LedgerModule.UndoMaxExtensionsDefault;
    /// True when the key is present but invalid; MaxExtensions is then 0.
    public bool ValueIsInvalid { get; set; }
}

internal sealed class LedgerUndoOptionsSetup(IConfiguration configuration) : IConfigureOptions<LedgerUndoOptions>;
    // raw == null -> default; digits within [Min, Max] -> value; else MaxExtensions = 0, ValueIsInvalid = true.
    // Never a binder (a binder exception would quote the value).

internal sealed class LedgerUndoOptionsValidator : IValidateOptions<LedgerUndoOptions>;
    // ValueIsInvalid or outside [Min, Max] -> Fail(message above).

public static class LedgerUndoOptionsExtensions
{
    /// Registers the options, their setup and validator, and ValidateOnStart.
    public static IServiceCollection AddLedgerUndoOptions(this IServiceCollection services);
    /// The value AddLedgerModule receives, resolved at first use (after the start-up validation).
    internal static int MaxExtensionsFrom(IServiceProvider services);
}
```

**`Program.cs`** (replaces the `AddLedgerModule` call):

```csharp
builder.Services.AddLedgerOpeningDateOptions();
builder.Services.AddLedgerUndoOptions();
builder.Services.AddLedgerModule(
    builder.Configuration.GetConnectionString("ledger")!,
    LedgerOpeningDateOptionsExtensions.MaxDaysAheadFrom,
    LedgerUndoOptionsExtensions.MaxExtensionsFrom);
```

The value is application-owned (an operator may raise the WCAG margin up to 20), so it is an Api setting passed in, never read by the module; the bounds are product rules (Marco: 10 to 20) and live as Ledger constants.

## Domain and persistence (schema `ledger`)

### Limits (one place, code constants; the one setting passed in)

`Domain/TransactionLimits` (`internal static`): `MaxAmountMinor = 9_007_199_254_740_991` (equal to `MoneyDto.MaxAmountMinor`, asserted by a test), `MinDate = new LocalDate(1990, 1, 1)`, `MaxDaysAhead = 365`, `UndoWindow = Duration.FromSeconds(60)` (the initial window and each extension's step), `MaxRequestBodyBytes = 8192`. `PayeeName.MaxLength = 80`, `TransactionNote.MaxLength = 500`. These are product rules decided by Marco, not application-owned values (no endpoint, name or identifier), so they are constants like `AccountLimits.PerSpace`.

`Domain/UndoExtensionLimit` (`internal sealed`, the `OpeningDateLimit` shape; pure, no configuration): `internal const int DefaultExtensions = 10, MinExtensions = 10, MaxExtensionsBound = 20;` `public int MaxExtensions { get; }` (the configured value, 10 to `MaxExtensionsBound`); `public static UndoExtensionLimit Create(int maxExtensions)` (throws outside 10 to 20, fixed message); `public int Left(int used) => Math.Max(0, MaxExtensions - used)` (a lowered setting after a restart never yields a negative count). Registered as a singleton from the Api's value. Longest life of a pending deletion: 60 s × (1 + `MaxExtensions`), so 11 minutes at the default and 21 minutes at the maximum (WCAG 2.2.1 asks for at least ten extensions; the default gives exactly ten).

**G4 clarification (2026-12-12), the constant's name:** C# cannot declare a `const int MaxExtensions` and an instance property `MaxExtensions` in one type (CS0102), so the hard bound is `UndoExtensionLimit.MaxExtensionsBound` (20) and the instance property `MaxExtensions` is the configured value. Final names: `UndoExtensionLimit.DefaultExtensions` (10), `UndoExtensionLimit.MinExtensions` (10), `UndoExtensionLimit.MaxExtensionsBound` (20), instance `UndoExtensionLimit.MaxExtensions`; `LedgerModule.UndoMaxExtensionsMax = UndoExtensionLimit.MaxExtensionsBound`; `ck_transactions_undo_extensions` builds its upper bound from `MaxExtensionsBound`. Every place in this note that names the bound constant (above, `LedgerModule`'s constants, R-413-15) now reads `MaxExtensionsBound`; `limit.MaxExtensions` in `TryExtendUndo` and "60 s × (1 + `MaxExtensions`)" mean the instance property. Values, wire and setting unchanged.

### Value types (pure, `Domain/`)

- **`PayeeName`** (`readonly record struct`, the `AccountName` rules): `Trim()`, 1 to 80 Unicode scalar values, no lone surrogate, no `UnicodeCategory.Control`. Stored and returned exactly as typed after trimming; no case change or normalisation (Q1: `ACME` and `acme` are two payees).
- **`TransactionNote`** (`readonly record struct`): `Trim()`; empty after trimming means "no note" (stored `NULL`, returned `null`); otherwise 1 to 500 scalar values, no lone surrogate, no control character **except** U+000A and U+000D (G1 A6: line breaks allowed).
- **`TransactionDirection`** (`internal enum { Income = 1, Spending = 2 }`), parsed ordinal from exactly `income` or `spending`.

### `Payee` (`internal sealed`, `ITenantScoped`)

| Member | Column | Notes |
| --- | --- | --- |
| `Guid Id` | `id uuid` PK | v7, `ValueGeneratedNever` |
| `TenantId TenantId` | `tenant_id uuid not null` | factory only |
| `[Sensitive] string Name` | `name varchar(80) not null` | from `PayeeName` |
| `Instant CreatedAt` | `created_at timestamptz not null` | |

- `ux_payees_tenant_name (tenant_id, name)` unique. Postgres compares text with the database's deterministic collation, so the match is exact and case-sensitive (Q1).
- `ak_payees_tenant_id (tenant_id, id)` (principal key of the composite foreign key below).
- `ck_payees_name`: `char_length(name) BETWEEN 1 AND 80`.
- Never updated or deleted in this issue (G1 behaviour change 3). `static Payee Create(TenantId, PayeeName, Instant now)`.

### `LedgerTransaction` (`internal sealed`, `ITenantScoped`; table `transactions`)

The class is not called `Transaction`, so it is never confused with a database transaction or `System.Transactions.Transaction`.

| Member | Column | Notes |
| --- | --- | --- |
| `Guid Id` | `id uuid` PK | v7, `ValueGeneratedNever`; kept across edit, move, delete and undo |
| `TenantId TenantId` | `tenant_id uuid not null` | factory only |
| `Guid AccountId` (private set) | `account_id uuid not null` | changes only by a move |
| `Guid PayeeId` (private set) | `payee_id uuid not null` | |
| `LocalDate OccurredOn` (private set) | `occurred_on date not null` | `LocalDateConverter` |
| `long AmountMinor` (private set) | `amount_minor bigint not null` | **signed**: income positive, spending negative; the wire carries the absolute value and the direction (A2) |
| `Currency Currency` (private set) | `currency char(3) not null` | the account's currency at write time; a move sets the destination's |
| `[Sensitive] string? Note` (private set) | `note varchar(500) null` | |
| `PersonId CreatedBy` (get-only) | `created_by uuid not null` | `ICurrentCaller.PersonId` at creation (ADR-0028 5 c) |
| `PersonId LastEditedBy` (private set) | `last_edited_by uuid not null` | set at creation and by `Edit` only |
| `Instant CreatedAt` | `created_at timestamptz not null` | second key of the stable order (A1b) |
| `long Version` (private set) | `version bigint not null` | 1 at creation; +1 per edit (a move included); concurrency token; wire form: its decimal text |
| `Instant? DeletedAt` (private set) | `deleted_at timestamptz null` | null = live |
| `Instant? UndoUntil` (private set) | `undo_until timestamptz null` | the deadline, stored so an extension can move it (G1 Story 4) |
| `int UndoExtensions` (private set) | `undo_extensions integer not null` | 0 to the setting (at most 20, the hard bound) |

- **Checks:** `ck_transactions_amount` `amount_minor <> 0 AND amount_minor BETWEEN -9007199254740991 AND 9007199254740991`; `ck_transactions_currency` `currency ~ '^[A-Z]{3}$'`; `ck_transactions_date` `occurred_on >= DATE '1990-01-01'` (the upper bound needs today and stays in the application); `ck_transactions_note` `note IS NULL OR char_length(note) BETWEEN 1 AND 500`; `ck_transactions_pending` `(deleted_at IS NULL) = (undo_until IS NULL) AND (undo_until IS NULL OR undo_until > deleted_at)`; `ck_transactions_undo_extensions` `undo_extensions BETWEEN 0 AND 20 AND (deleted_at IS NOT NULL OR undo_extensions = 0)`; `ck_transactions_version` `version >= 1`; `ck_transactions_actors` both person columns `<> '00000000-0000-0000-0000-000000000000'::uuid`.
- **Foreign keys (composite, never cascading; #393 carried items 1 and 2):**
  - `fk_transactions_account`: `(tenant_id, account_id)` → `accounts (tenant_id, id)`, `ON DELETE NO ACTION`. A transaction can never point at another space's account, even through a bug. An insert takes a key-share lock on the account row, which conflicts with an account `DELETE`.
  - `fk_transactions_payee`: `(tenant_id, payee_id)` → `payees (tenant_id, id)`, `NO ACTION`.
- **Indexes (each starts with `tenant_id`):**
  - `ix_transactions_tenant_account_order (tenant_id, account_id, occurred_on, created_at, id) INCLUDE (amount_minor, deleted_at)`: the balance sum and the "holds a transaction" test as index-only scans, the stable order, and the account foreign key's child lookup (non-partial on purpose, so the key check on an account delete can use it).
  - `ix_transactions_tenant_pending (tenant_id, account_id, undo_until) WHERE deleted_at IS NOT NULL`: the pending lookups and the purge's predicate. It holds pending rows plus expired rows of accounts not written since their deadline (Q-3 C), so it stays small but is not time-bounded.
  - `ix_transactions_tenant_payee (tenant_id, payee_id)`: the payee key's child lookup, needed by EP-05's merge.
- **Behaviour (pure):**
  - `static LedgerTransaction Record(TenantId tenantId, Guid accountId, Currency currency, LocalDate occurredOn, TransactionDirection direction, long amountMinor, Guid payeeId, TransactionNote note, PersonId actor, Instant now, Guid? id = null)`: `amountMinor` must be 1 to `MaxAmountMinor`, `actor` initialized (`ArgumentException`, fixed messages, otherwise).
  - `bool IsLive`, `bool IsPendingAt(Instant now)` (`DeletedAt != null && now < UndoUntil`).
  - `bool SameAs(Guid accountId, LocalDate occurredOn, long signedAmountMinor, string payeeName, string storedPayeeName, TransactionNote note)`: the unchanged test (the payee compared by exact ordinal text, before any payee is created).
  - `void Edit(Guid accountId, Currency currency, LocalDate occurredOn, TransactionDirection direction, long amountMinor, Guid payeeId, TransactionNote note, PersonId actor)`: sets the fields, `LastEditedBy = actor`, `Version++`. Throws if not live.
  - `void MarkDeleted(Instant now)`: `DeletedAt = now`, `UndoUntil = now + UndoWindow`, `UndoExtensions = 0`. Creator, editor and version unchanged (A9).
  - `UndoOutcome TryRestore(Instant now)`: `Expired` when `now >= UndoUntil` (the deadline itself is too late: G1's T + 60 s row); else clears the three pending fields. Creator, editor and version unchanged.
  - `ExtendOutcome TryExtendUndo(Instant now, UndoExtensionLimit limit)` (Q-4 A): `Expired` when `now >= UndoUntil`; `LimitReached` when `UndoExtensions >= limit.MaxExtensions`; else `UndoUntil = UndoUntil + UndoWindow` (each extension **adds** 60 s to the current deadline, Marco's wording; extending early loses nothing), `UndoExtensions++`. Hence `undo_until <= deleted_at + 60 s × (1 + MaxExtensions)`, asserted by a unit test.

### `Account` (changed)

- New `long LockVersion { get; private set; }`, column `lock_version bigint not null default 0`, written only by `AccountLock` (the `AccountBook.LockVersion` pattern). It holds no money and is never on the wire.
- New alternate key `ak_accounts_tenant_id (tenant_id, id)` (principal key of `fk_transactions_account`). Neither column ever changes.

### `LedgerDbContext` (changed)

`internal DbSet<Payee> Payees`, `internal DbSet<LedgerTransaction> Transactions`; explicit names for every table, column, index, key and check above; `ConfigureConventions` adds `configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdValueConverter>()`. The `TenantDbContext` filter and guard cover both new entities.

### Migrations (ef-migration skill; #393 precedent: main session runs `dotnet ef`)

1. **Ledger `AddTransactionsAndPayees`:** adds `accounts.lock_version` (default 0) and `ak_accounts_tenant_id`; creates `payees` and `transactions` with every key, index and check. Existing rows satisfy everything.
   - CLI: `dotnet ef migrations add AddTransactionsAndPayees --project src/Modules/Ledger/Decisya.Modules.Ledger --startup-project src/Decisya.Infrastructure.Migrator --context LedgerDbContext --output-dir Infrastructure/Migrations`, then `dotnet ef migrations script 20261121110000_AddAccounts AddTransactionsAndPayees --idempotent --project src/Modules/Ledger/Decisya.Modules.Ledger --startup-project src/Decisya.Infrastructure.Migrator --context LedgerDbContext --output deploy/sql/ledger/<ts>_AddTransactionsAndPayees.sql`.
   - VS 2026 (Package Manager Console, default project `Decisya.Modules.Ledger`): `Add-Migration AddTransactionsAndPayees -Context LedgerDbContext -OutputDir Infrastructure/Migrations -StartupProject Decisya.Infrastructure.Migrator`, then `Script-Migration 20261121110000_AddAccounts AddTransactionsAndPayees -Idempotent -Context LedgerDbContext -StartupProject Decisya.Infrastructure.Migrator -Output deploy/sql/ledger/<ts>_AddTransactionsAndPayees.sql`.
   - **Rollback header:** `Down` drops `transactions` and `payees` with every transaction and payee in them, then the alternate key and `lock_version`. Dump schema `ledger` first (`pg_dump -n ledger`). The migrator never runs `Down`.
2. **Audit `AddLedgerTransactionActions`:** drops and re-adds `ck_audit_records_action` with 13 codes and `ck_audit_records_subject` with the 10 ledger codes; `ck_audit_records_feature_key` unchanged. Existing rows satisfy both.
   - CLI: `dotnet ef migrations add AddLedgerTransactionActions --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output-dir Infrastructure/Migrations`, then `dotnet ef migrations script 20261212115925_KeyAuditActorByPersonId AddLedgerTransactionActions --idempotent --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output deploy/sql/audit/<ts>_AddLedgerTransactionActions.sql`.
   - VS 2026 (PMC, default project `Decisya.Modules.Audit`): `Add-Migration AddLedgerTransactionActions -Context AuditDbContext -OutputDir Infrastructure/Migrations -StartupProject Decisya.Infrastructure.Migrator`, then `Script-Migration 20261212115925_KeyAuditActorByPersonId AddLedgerTransactionActions -Idempotent -Context AuditDbContext -StartupProject Decisya.Infrastructure.Migrator -Output deploy/sql/audit/<ts>_AddLedgerTransactionActions.sql`.
   - **Rollback header:** `Down` restores the 8-code and 5-code checks and fails once any record of the new actions exists. Roll forward; never delete or update audit records (ADR-0013).
3. Migrator order unchanged: Ledger (migrate, then role with the new grant), then Audit (migrate, then append-only grants). The audit code list is fixed by Q-4 A (five actions, codes 9 to 13).

### The ledger role (owner: backend-dev in the migrator)

- `LedgerTableGrants = [new TableGrant(LedgerModule.AccountsTable, "DELETE"), new TableGrant(LedgerModule.TransactionsTable, "DELETE")]`, inside the existing converging transaction (#393 D5). `DELETE` on `transactions` is needed by the purge only; marking a deletion, an undo and an extension are `UPDATE`s.
- `payees` and `account_books` get the schema-wide `SELECT, INSERT, UPDATE` and **no** `DELETE` (Q-5 A: payees are kept; no `DELETE` on payees in this issue). G1's note 3 says payees get insert and select only; this note keeps `UPDATE` on payees through the schema-wide grant, because narrowing one table needs a per-table revoke mechanism for a single release and EP-05's rename needs `UPDATE`. Nothing in this issue updates a payee. G3 may rate it; the alternative (a per-table revoke) is small if G3 asks for it.
- NFR-84 and NFR-91 read "DELETE on `accounts` and `transactions` only" from here; still no `CREATE`, `TRUNCATE`, `DROP` or `ALTER`; still exactly `INSERT` on `audit.audit_records`.

## Balance: computed, never stored (AC-02-4 with A1, A1b)

**Decision (keeps #341 D8):** the balance is computed at read time. Writes are serialized on the account row lock, and every write checks the range before it commits. A stored balance column would need the same lock and a second source of truth to keep in step on add, edit, move, delete, undo and an anchor correction; at Phase 1 sizes the indexed sum is cheap (NFR-100 is met by an index-only scan).

- **Counting rule (A1):** a transaction **counts** for account X when it is live, its `account_id` is X, and X has no opening date or `occurred_on >= X.opening_date`. A live transaction dated before the opening date is **history**: stored, shown, counted for the #393 rules, but not in the current balance.
- **Current balance** = `opening_balance_minor + Σ amount_minor of the counting transactions`.
- **Expired deletions (Q-3 C):** a row with `deleted_at` set and `undo_until <= now` is in no read, no list, no balance, no balance path and no "holds a transaction" result from its deadline on, **by query predicate**, whether or not it has been purged yet. Every read predicate is either `deleted_at IS NULL` (reads, list, balance, path) or `deleted_at IS NULL OR undo_until > @now` ("holds a transaction"); undo and extension refuse at `now >= undo_until`. No read ever depends on the purge having run.
- **`TransactionActivity : IAccountActivity`** (replaces `NoAccountActivity`). The seam gains the request's instant, so one `now` serves the whole command:

  ```csharp
  internal interface IAccountActivity
  {
      /// Net of the counting transactions (live, on or after the opening date) and whether the account holds
      /// a transaction (live, or pending with now < undo_until). A missing key means (0, false). One SQL
      /// statement per call, joined to accounts for the opening date, through the tenant filter.
      Task<IReadOnlyDictionary<Guid, AccountActivitySummary>> SummarizeAsync(
          IReadOnlyCollection<Guid> accountIds, Instant now, CancellationToken cancellationToken);
  }
  ```

  One statement: `transactions JOIN accounts ON (tenant_id, account_id)`, filtered to `deleted_at IS NULL OR undo_until > @now`, grouped by `account_id`, with `NetMinor = SUM(CASE WHEN deleted_at IS NULL AND (opening_date IS NULL OR occurred_on >= opening_date) THEN amount_minor ELSE 0 END)` and every group meaning `HoldsTransaction = true`. One statement is one snapshot, so a balance read is never torn (Story 7, NFR-98). The net fits a `long` because every write keeps `opening + net` inside ±(2^53 − 1).
- **Stable order (A1b):** `(occurred_on, created_at, id)` ascending, always in SQL `ORDER BY` (Postgres uuid order); no C# re-sort.
- **Backward reconstruction (A1):** for a history item h, `balanceAfter(h) = anchor − Σ amount of the history items after h in the stable order`; for a counting item c, `balanceAfter(c) = anchor + Σ amount of the counting items up to and including c`. The balance at the **start** of a date D before the opening date is `anchor − Σ history items dated D or later`. Historical balances reflect only the transactions entered. Pure function `Domain/BalancePath.Compute(long anchorMinor, LocalDate? openingDate, IReadOnlyList<(LocalDate OccurredOn, long AmountMinor)> ordered)` returns the per-item values with checked arithmetic. G1's worked example (100000, −4550 on 11-30, +1000 on 11-29 → 104550 and 103550) is its first unit case.
- **Range check on every write (A3, A8b):** `Domain/BalanceImpact` computes, for each affected account, the change in its counting sum (before versus after the write: an add, an edit across the anchor, a move's source and destination, a delete, an undo). The write is refused with 409 `ledger.balance_out_of_range` when `opening + net + delta` leaves ±(2^53 − 1). The register (Q-1 A) shows every `balanceAfter`, so the check also covers the account's whole balance path, so that ADR-0027's "out of range is a defect (500)" stays unreachable:
  - fast path: one statement `SUM(ABS(amount_minor))` as `decimal` over the account's live rows; when `|anchor| + Σ|amount| + |amount of the write| ≤ 2^53 − 1`, every path value is in range (triangle inequality) and nothing else runs. Real accounts always take this path;
  - exact path otherwise: load `(occurred_on, amount_minor)` of the live rows in the stable order under the lock, apply the write in memory, run `BalancePath`, refuse if any value leaves the range.

## Write serialization: the account row lock, the lock order and why nothing deadlocks

**Mechanism (#341 D2 pattern, #393 carried items 3 and 4):** `Application/AccountLock` (`internal static`):

```csharp
/// Locks one account row of the ambient space until commit or rollback: an UPDATE of lock_version through
/// the tenant filter (a non-key update, so a FOR NO KEY UPDATE row lock). Returns 1, or 0 when the account
/// is missing or another space's. Kept free of any TenantId expression (R-L8).
public static Task<int> TakeAsync(LedgerDbContext db, Guid accountId, CancellationToken ct);
    // => db.Accounts.Where(a => a.Id == accountId)
    //        .ExecuteUpdateAsync(s => s.SetProperty(a => a.LockVersion, a => a.LockVersion + 1), ct)

/// Locks one or two accounts, always in ascending order of id.ToString("D") (ordinal), which equals
/// Postgres's uuid byte order; never with one multi-row statement (its row order is not defined).
public static Task<AccountLocks> TakeInOrderAsync(LedgerDbContext db, Guid first, Guid? second, CancellationToken ct);
```

**Lock classes, always taken in this order** (a transaction may skip a class, never go back to an earlier one):

| Class | What | Taken by |
| --- | --- | --- |
| 1 | the space's book row (`AccountBookLock`) | create account, delete account |
| 2 | account rows (`AccountLock`), ascending id | every transaction write; rename; currency change; correction; delete account |
| 3 | transaction rows (tracked `UPDATE`, `ExpiredTransactionPurge`'s `DELETE`) | only for rows whose account the transaction already holds in class 2 |
| 4 | one payee key (insert into `ux_payees_tenant_name`) | add, edit; at most one payee per transaction |
| 5 | audit insert | every write; no conflicts (append-only, no unique key shared between writers) |

Rename now takes `AccountLock` first (so its purge runs under the lock, Q-3 C), then its own `UPDATE` of the same row: class 2, then class 3 for the purge. Create account keeps class 1 plus its insert (a new account holds no row to purge).

**No-deadlock argument:**
1. A wait-for cycle needs some transaction to wait for a lock held by a transaction that waits, directly or through others, for it. Within classes 1 and 2 every transaction acquires rows in one global total order (book, then accounts by ascending id). A total acquisition order admits no cycle among them.
2. Class 3: the only writers of a transaction row are holders of its account's class-2 lock (the invariant "every write to a transaction row happens under its account's lock", which the purge obeys at every site). Two transactions can therefore never contend on a transaction row: one of them would already have blocked at class 2. A concurrent move that changed the row's account before our lock is detected after the lock (below), not waited for.
3. Class 4: a transaction waiting on a payee key waits for the transaction that inserted it uncommitted. That holder has passed class 4, and its remaining steps (class 3 on rows of its own accounts, class 5, commit) wait on nothing held by anyone else. So the waiter's holder always finishes.
4. Foreign-key checks take key-share locks on the referenced account and payee rows. The account row is already locked by the same transaction (class 2); payee rows are never updated or deleted in this issue. A key-share lock conflicts only with an account `DELETE`, which takes class 2 itself first.
5. The account delete's `DELETE` and the purge run after its class-2 lock, so a transaction insert can never fall between its "holds a transaction" check and its `DELETE` (#393 Story 3, NFR-92); the foreign key remains the second guard (`23503` on `fk_transactions_account` maps to `AccountHasTransactions` in `DeleteAccountHandler`, and to `NotFound` in `CreateTransactionHandler`).

Hence the parallel tests of Stories 3b and 7 (opposite moves, adds, edits, deletes, undos) cannot deadlock by construction; G5 still asserts "0 `40P01`" over 20 rounds.

**Pre-read, lock, re-read (edit, move, delete, undo, extension).** The account to lock comes from an unlocked pre-read of the transaction through the tenant filter. After the class-2 lock, the transaction is loaded tracked. If its `account_id` is no longer the locked one (a move committed in between), the command returns 409 `ledger.transaction_changed` and writes nothing: a move is an edit and has changed the version anyway. No retry loop.

## Handlers (`Application/`, one explicit transaction each at READ COMMITTED, the #341 shape)

Common: precondition `Tenant` resolution (else `Forbidden`, no database access); `now` read once from `IClock`, `today = LedgerToday.From(now)`; for writes that answer with a `TransactionDto`, `ITenantMemberSet.GetCurrentAsync` is read **before** `BeginTransactionAsync` (a separate Tenancy connection; a failure there writes nothing); the actor is `ICurrentCaller.PersonId`, read at use time (R16). Every refusal disposes the transaction uncommitted, so it leaves no audit record, no `lock_version` change and no purge (a purge commits only with a successful write). No `ExecuteDelete` outside `ExpiredTransactionPurge`, no isolation-level argument, no retry.

**Purge on every account write (Q-3 C).** Each write to an existing account runs `ExpiredTransactionPurge.RunAsync(db, accountId, now, ct)` for every account it holds in class 2, right after the lock (and, for undo and extension, after the target row's own expiry check), **before** any balance, range or "holds a transaction" check. The sites: the five transaction handlers (a move purges source and destination) and the four account commands that write an existing account (rename, currency change, correction, delete). Reads (`GET`) never purge. After commit the handler adds the purged count to the counter `decisya.ledger.transactions.purged` (no attributes).

**`CreateTransactionHandler`** (`CreateTransaction(Guid AccountId, LocalDate Date, TransactionDirection Direction, Money Amount, PayeeName Payee, TransactionNote Note)`):
1. precondition; `now`, `today`; date in `[MinDate, today + 365]` else `TransactionDateInvalid` (400, before any query, so a contract test with an unreachable database proves it);
2. member set; begin;
3. `AccountLock.TakeAsync(accountId)`; 0 → `NotFound`; purge the account's expired rows;
4. load the account (tracked not needed: `AsNoTracking`); `Amount.Currency != account.Currency` → 400 `CurrencyMismatch` (Q-2 B; no conversion);
5. range check and path check → `BalanceOutOfRange`;
6. `PayeeBook.ResolveAsync` (below);
7. `LedgerTransaction.Record(...)`, `SaveChangesAsync`;
8. `AppendAsync(new AuditEntry(tenantId, AuditAction.LedgerTransactionCreate, null, transaction.Id), tx.GetDbTransaction(), ct)`; commit; 201.

**`EditTransactionHandler`** (`EditTransaction(Guid TransactionId, long Version, Guid AccountId, LocalDate Date, TransactionDirection Direction, Money Amount, PayeeName Payee, TransactionNote Note)`):
1. precondition; date check; member set; begin;
2. pre-read the **live** transaction (`AsNoTracking`, account id only); none → `NotFound` (a pending one is not found: G1 Story 3);
3. `AccountLock.TakeInOrderAsync(current, requested)`; requested not found → `NotFound` (another space's or missing account, A8b); current not found → `NotFound`; purge the expired rows of each locked account (one or two);
4. load tracked with its stored payee name; gone or no longer live → `NotFound`; `account_id` ≠ the locked current → `TransactionChanged`;
5. `Version != stored` → `TransactionChanged` (409; A7);
6. `Amount.Currency != destination account's currency` → 400 `CurrencyMismatch` (on a move the destination's currency applies; the amount in the same request is stored as given in the destination's minor units; no FX conversion);
7. `SameAs(...)` → `TransactionUnchanged` (409; a move to the same account with nothing else changed is this case);
8. range check and path check for each affected account (source and destination for a move, each under its own anchor) → `BalanceOutOfRange`;
9. `PayeeBook.ResolveAsync`; `Edit(...)` with the destination's currency; save;
10. audit `LedgerTransactionUpdate` (one record, a move included); commit; 200.

**`DeleteTransactionHandler`** (`DeleteTransaction(Guid TransactionId)`; the endpoint has already checked the confirmation header):
1. precondition; begin; pre-read the live transaction → `NotFound`;
2. `AccountLock.TakeAsync(account)`; purge the account's expired rows; reload tracked; gone or not live → `NotFound`; moved → `TransactionChanged`;
3. range check (removing a counting transaction moves the balance) and path check → `BalanceOutOfRange`;
4. `MarkDeleted(now)`; save; audit `LedgerTransactionDelete`; commit; 200 `TransactionDeletionDto` (60 000 ms remaining; `ExtensionsLeft = limit.Left(0)`, 10 at the default).

**`UndoTransactionDeleteHandler`** (`UndoTransactionDelete(Guid TransactionId)`):
1. precondition; member set; begin; pre-read a **pending** row (`deleted_at IS NOT NULL`) → none → `NotFound` (undone already, never deleted, purged, or another space's: A8);
2. `AccountLock.TakeAsync(account)`; reload tracked; not pending any more → `NotFound`;
3. the target's own expiry first: `now >= UndoUntil` → `UndoExpired` (410; nothing purged, the transaction rolls back), so an expired row that no write has purged yet still answers 410 as G1 states, and a purged one answers the generic 404;
4. purge the account's expired rows (the target is not among them: `undo_until > now`); `TryRestore(now)`;
5. range check (re-adding) and path check → `BalanceOutOfRange`;
6. save; audit `LedgerTransactionUndo`; commit; 200 `TransactionDto` with the same id, fields, creator, editor and version.

The account cannot have been deleted, had its currency changed or its anchor corrected while the row was pending: those commands count the pending row as "holds a transaction" (below).

**`ExtendTransactionUndoHandler`** (Q-4 A; `ExtendTransactionUndo(Guid TransactionId)`; injects the `UndoExtensionLimit` singleton): precondition → begin → pre-read pending (none → `NotFound`) → lock → reload (not pending → `NotFound`) → `now >= UndoUntil` → 410 `UndoExpired` → `UndoExtensions >= limit.MaxExtensions` → 409 `UndoExtensionLimit` → purge the account's expired rows → `TryExtendUndo(now, limit)` (deadline + 60 s) → save → audit `LedgerTransactionUndoExtend` (subject = transaction id only) → commit → 200 `TransactionDeletionDto` (`ExtensionsLeft = limit.Left(UndoExtensions)`). At the default the tenth extension succeeds with `ExtensionsLeft = 0` and the eleventh is refused; the deadline is then at most 11 minutes after the delete (21 at the setting's maximum of 20).

**`PayeeBook.ResolveAsync(LedgerDbContext db, TenantId tenantId, PayeeName name, Instant now, CancellationToken ct)`** (G1 Story 7, the payee race):
1. `db.Payees.Where(p => p.Name == name.Value).Select(p => p.Id).SingleOrDefaultAsync(ct)`; found → return it;
2. else add `Payee.Create(...)` and `SaveChangesAsync`;
3. a `DbUpdateException` whose inner `PostgresException` has `SqlState 23505` and `ConstraintName ux_payees_tenant_name` means a concurrent add of the same name won (Postgres raises it only after the winner commits). EF's automatic savepoint has rolled the insert back; **detach only that `Payee` entry** (never `ChangeTracker.Clear()`, which would drop the tracked transaction), then re-select, which now finds the winner. Any other exception propagates.

**`TransactionQueries`** (no explicit transaction):
- `GetAsync(Guid id)`: the live transaction through the filter, joined to its payee name; `null` → 404 (pending, missing and another space's look the same).
- `ListAsync(Guid accountId, int pageSize, TransactionCursor? after)` (Q-1 A, the register; see "The register" below); `null` → 404 (missing or another space's account).

### The register: keyset pagination with one-snapshot balances (Q-1 A)

- **Order and keyset.** The register lists the account's **live** rows (`deleted_at IS NULL`) newest first, the stable order reversed: `(occurred_on DESC, created_at DESC, id DESC)`. The keyset is that triple, which is unique (it ends in the primary key) and never changes while the row exists, except by an edit of the date or a move, which is a new position by definition. Page sizes are exactly 10, 50 or 100 (`TransactionPageSizes`), default 50. The first page has no cursor; a next page holds the rows strictly **older** than the cursor in the stable order: `occurred_on < @d OR (occurred_on = @d AND (created_at < @c OR (created_at = @c AND id < @i)))`, served by `ix_transactions_tenant_account_order` (scanned backward).
- **Cursor.** `TransactionCursor(LocalDate OccurredOn, Instant CreatedAt, Guid Id)` (internal record), the last item of the page served. Wire form: base64url (no padding) of `yyyy-MM-dd|<created_at as Unix ticks, digits>|<id "D">`, at most 96 characters. It is opaque to clients but not encrypted; it carries no amount, payee, note or person id. Parsing is strict (alphabet, length, three parts, `LocalDatePattern.Iso`, digits only, canonical non-empty uuid); anything else is 400 `ledger.cursor_invalid`. The cursor is not bound to the account: replayed on another account of the space, it only positions within that account's rows, and the tenant filter still applies, so it reveals nothing. `NextCursor` is set when a row older than the page's last item exists (the query reads `pageSize + 1` rows), else `null`.
- **One snapshot.** The page rows, their balances and the current balance come from **one SQL statement** (one statement is one snapshot at READ COMMITTED; no explicit transaction, no isolation-level argument, R-L3). One EF LINQ query rooted at the account (through the tenant filter) projects, in single-query mode (no `AsSplitQuery`), with correlated subqueries over live rows of that account:
  - the anchor: `opening_balance_minor`, `opening_date`, `currency`;
  - `CountingNet`: Σ `amount_minor` of the counting rows (live, on or after the opening date): the current balance is `anchor + CountingNet`;
  - `CountingNewer` and `HistoryNewer`: Σ `amount_minor` of the counting rows and of the history rows **not older** than the cursor (the rows on earlier pages; 0 on the first page);
  - the page: up to `pageSize + 1` live rows older than the cursor, newest first, each with its payee name (join on `(tenant_id, payee_id)`) and every `TransactionListItemDto` column.
  No raw SQL (`CrossTenantQueryRule` treats `SqlQuery`/`ExecuteSql*` as bypasses). The member set for `CreatedBy`/`LastEditedBy` is read before the statement from Tenancy (as the write handlers do); it carries no balance, so the snapshot rule is not affected.
- **Balances on the page.** Pure `Domain/BalancePath.ForPage(long anchorMinor, LocalDate? openingDate, long countingNet, long countingNewer, long historyNewer, IReadOnlyList<(LocalDate OccurredOn, long AmountMinor)> newestFirst)` walks the page newest to oldest: for a counting item c, `balanceAfter(c) = anchor + countingNet − countingNewer − Σ counting page items newer than c`; for a history item h, `balanceAfter(h) = anchor − historyNewer − Σ history page items newer than h`. These equal `BalancePath.Compute`'s values over the whole account (a property test over random accounts and every page size asserts it). Checked arithmetic; the write-time path check keeps every value in range.
- **Expired and pending deletions** are never listed and never enter `CountingNet`, `CountingNewer`, `HistoryNewer` or a `balanceAfter` (every subquery is `deleted_at IS NULL`). The list never purges.
- **Consistency across pages.** Each page is internally consistent with its own `Balance`. A write between two page requests may shift rows across the page edge or change balances; the keyset never repeats or skips a row that kept its position. Clients refresh from the first page after their own write.
- **Cost.** Per page: the page rows by index, plus three sums over the account's live rows as index-only scans (`INCLUDE (amount_minor, deleted_at)`); no full row load. Within NFR-100 at 10,000 rows (informational).

**Actor view (R-P22):** `Application/ActorView.Of(PersonId actor, PersonId caller, IReadOnlySet<PersonId> members)` → `You` when `actor == caller`, `Member` when `members.Contains(actor)`, else `FormerMember` (a member who left, was removed or closed their account: ADR-0028 5 c). Equality only: Ledger never reads `PersonId.Value` (R-P24 unchanged).

**G4 clarification (2026-12-12), who may read the caller's person id (R-413-12):** `TransactionQueries` (get by id and the register) may read `ICurrentCaller.PersonId`, for the `you` comparison only: the value is passed to `ActorView.Of` (through `TransactionMapper`) and is never returned, logged, traced, put in a metric, a problem body or a cursor, or stored; the wire carries only the `TransactionActors` value (`you`, `member`, `formerMember`). `UndoTransactionDeleteHandler` reads it for the same reason (its answer is a `TransactionDto`). `CreateTransactionHandler` and `EditTransactionHandler` read it to store `CreatedBy`/`LastEditedBy` and for the answer's actor view. Final allow-list of the types that may reference `ICurrentCaller.get_PersonId` in Ledger: exactly `CreateTransactionHandler`, `EditTransactionHandler`, `UndoTransactionDeleteHandler`, `TransactionQueries`. `DeleteTransactionHandler` and `ExtendTransactionUndoHandler` answer a `TransactionDeletionDto` (no actor) and stay off the list. The "never returned or logged" part is held by the R-P12 refusing converter, R-P24 (`PersonIdValueReaderRuleTests`, no `.Value` read), R-413-16 and the NFR-99 person-id canaries.

### Changes to the account handlers (#393 carried items 3 and 5; Q-3 C)

- **`ChangeAccountCurrencyHandler` and `CorrectOpeningBalanceHandler`:** begin → **`AccountLock.TakeAsync`** (0 → `NotFound`) → **`ExpiredTransactionPurge.RunAsync(db, accountId, now)`** → load → their existing checks → `SummarizeAsync([id], now)` → the existing refusal or the change. The lock now serializes them with every transaction write. The purge removes the account's expired rows (dead data, possibly in the old currency) before the check, so "has transactions" and the stored rows agree.
- **`RenameAccountHandler`:** begin → **`AccountLock.TakeAsync`** (0 → `NotFound`) → **purge** → load → rename → save → audit → `SummarizeAsync([id], now)` for the answer → commit. A rename is a write to the account, so it completes the account's expired deletions too (Q-3 C "the next write to that account"). Two simultaneous renames now serialize on the lock instead of racing; the last writer still wins and each gets one audit record.
- **`DeleteAccountHandler`, new order:** begin → book lock (class 1; 0 → `NotFound`) → **`AccountLock.TakeAsync`** (class 2; 0 → `NotFound`) → purge expired → load → `SummarizeAsync(…, now)` → holds → 409 `AccountHasTransactions` → `Remove` and `SaveChangesAsync` (the `DELETE`; `23503` on `fk_transactions_account` → `AccountHasTransactions`) → audit → commit. #393 deleted first and checked second; the explicit lock makes the check come first with the same guarantee, and the purge prevents a `23503` from an expired row.
- `CreateAccountHandler` is unchanged (a new account has no row to purge).
- **`ExpiredTransactionPurge.RunAsync(LedgerDbContext db, Guid accountId, Instant now, CancellationToken ct)`** (`internal static`): `db.Transactions.Where(t => t.AccountId == accountId && t.DeletedAt != null && t.UndoUntil <= now).ExecuteDeleteAsync(ct)`. The tenant filter applies to `ExecuteDelete`; `None` matches no row and `Invalid` throws. A bulk delete never raises `DbUpdateConcurrencyException`, so two purges of the same rows cannot turn into a 404. It is the module's **only** `ExecuteDelete` site.

### What "has transactions" means for #393 (currency lock, correction, account delete)

An account holds a transaction when it has a **live** row, or a **pending** row whose `undo_until` is still after `now`. Rows dated before the opening date count (Marco's anchor decision). An expired row does not count from its deadline on (query predicate), and every account write purges it under the account lock first. So:
- `currencyLocked` is true during an undo window and false from its deadline, also while the expired row is still stored (Story 3b: "one in the undo window cannot" change currency);
- correction and account delete are refused during the window and succeed after it; their own purge removes the expired row in the same database transaction, before the check (Story 4);
- a moved transaction locks the destination; the source stays locked only if it holds another live or pending row (Story 3b).

## Delete, undo and the clean-up

### Model

Soft delete with a stored deadline. A deleted row stays in `transactions` with `deleted_at` and `undo_until`; it is out of the balance, the reads, edits and deletes **at once**; only undo and extension see it. The deadline is stored, not computed from `deleted_at`, so an extension can move it and NFR-101 and the purge follow the final deadline (G1 Story 4, Q4 B).

### The initial window and the WCAG 2.2.1 readiness (Q-4 A)

- Initial window: 60 s from the server's `now` of the delete. The delete response states `undoUntil`, `undoRemainingMilliseconds` and `extensionsLeft`.
- **The "extend" path ships here.** `POST …/undo-extension` adds 60 s to the current deadline, at most `Ledger:UndoMaxExtensions` times (default 10, allowed 10 to 20; WCAG 2.2.1 asks for at least ten). Each extension writes one audit record holding only the transaction id. Longest life of a pending deletion: 60 s × (1 + setting) = **11 minutes at the default, 21 minutes at the maximum**. The screen follow-up supplies the warning and the extend control (at least 20 s to extend, at least ten opportunities) and calls the endpoint; the API never decides when to warn. "Turn off" is not offered: it would keep a deleted note indefinitely. One of turn off, adjust or extend satisfies 2.2.1.

### Expired deletions: invisible at the deadline, purged at the next account write (Q-3 C)

Correctness never depends on the purge: from its final deadline an expired row is out of every read, list, balance, balance path, "holds a transaction" result and undo, by query predicate (see "Balance"). The purge is the physical removal; it has no clock or job of its own.

- **When:** inside the next successful write to **that** account (a transaction add, edit or move touching it, a delete, undo or extension on it, a rename, currency change, opening-balance correction or account delete), in the same database transaction, under the account's class-2 lock, **before** that write's balance, range and "holds a transaction" checks. A refused write rolls its purge back. Reads never purge. A write to another account of the same space does not purge this account's rows.
- **How:** `ExpiredTransactionPurge.RunAsync` (`DELETE … WHERE account_id = @id AND deleted_at IS NOT NULL AND undo_until <= @now`, through the tenant filter). Only the transaction's own row is removed; its payee stays (Q-5 A).
- **Scope:** the ambient tenant only. No cross-tenant read, no minted tenant scope, no `[AllowCrossTenant]` type, no hosted service, no scheduled message. CLAUDE.md invariant 1, ADR-0012, R-L4 and intake NFR-04 (BL-C1b) are untouched, so no ADR is needed.
- **Audit and telemetry:** no audit record of its own (the user's delete was audited; the purge runs inside a user's own audited write). No log line of its own; the counter `decisya.ledger.transactions.purged` (`{transaction}`, no attributes) is added to after commit.
- **Undo racing the purge:** both run under the account lock, so they serialize. An undo before the deadline restores the row (the purge predicate then no longer matches it); an undo from the deadline answers 410 while the row is still stored and the generic 404 once a write has purged it.
- **Accepted retention residual (Marco, Q-3 C; for G3):** in a quiet account, expired rows (note, amount, date, direction, the payee id, creator and editor person ids) **may stay in the live database** until a write to that account or a later account clean-up (EP-12 wipe and closure). They are in no read and no balance, and no query surfaces them, but they are **never described as physically erased at the deadline** (not in the privacy notice, not in a screen text, not in a G7 or release note). Database backups taken meanwhile hold them for the backup's own retention, as before.
- **Deletion criteria (replaces G1 Story 4's clean-up rule and NFR-101's "5 minutes"):** (1) from the final deadline the transaction is in no response, list, balance or "holds a transaction" result and cannot be undone; (2) after the next successful write to its account, no row of that transaction remains in `ledger.transactions`; (3) the balance and the audit records are unchanged by the purge; (4) a refused write and a read leave the expired row in place; (5) a write to another account does not remove it.

**Proposed NFR-101 wording** (for the product owner to carry into `docs/requirements/nfr.md`; this note does not edit it): "An undo succeeds for 100% of attempts before the deadline and for 0% from the deadline. The deadline is 60 s after the delete, plus 60 s per extension, at most `Ledger:UndoMaxExtensions` extensions (default 10, allowed 10 to 20). From the final deadline the deleted transaction appears in 0 responses, lists, balances and 'holds a transaction' results; its row is physically removed by the next successful write to its account, inside that write's database transaction and before its checks. Rows of an account with no later write may remain in the live database (accepted residual, Marco 2026-12-12, Q-3 C); no text describes them as erased at the deadline." Measured by: integration tests with a fake `IClock` (#413 Story 4).

## API surface (`/api/ledger`)

The group, its entitlement policy (`Entitlement:ledger.transactions`), `no-store`, the 404 rules and the problem shape stay as in #341. **Transaction writes carry no `Ledger.Owner`** (Q3 A: owners and members); membership is still enforced by `TenantMembershipMiddleware` before authorization, and the handlers' `Tenant` precondition stays. Each transaction write carries a `LedgerOperationMetadata`. Ids in routes are parsed with `Guid.TryParseExact("D")`, `Guid.Empty` refused, a malformed id is the generic 404.

| Operation | Route | Body / header | Success | Refusals |
| --- | --- | --- | --- | --- |
| `Ledger_CreateTransaction` | `POST /api/ledger/transactions` | `CreateTransactionRequest` | **201** `TransactionDto`, `Location: /api/ledger/transactions/{id}` | 400 (`body_invalid`, `direction_invalid`, `currency_invalid`, `amount_invalid`, `transaction_date_invalid`, `payee_invalid`, `note_invalid`, `currency_mismatch`); 403; 404 (account); 409 `balance_out_of_range` |
| `Ledger_GetTransaction` | `GET /api/ledger/transactions/{transactionId}` | none | 200 `TransactionDto` | 403; 404 |
| `Ledger_EditTransaction` | `PUT /api/ledger/transactions/{transactionId}` | `EditTransactionRequest` | 200 `TransactionDto` | 400 (as create; `currency_mismatch` against the destination); 403; 404 (transaction or destination account); 409 `transaction_changed`, `transaction_unchanged`, `balance_out_of_range` |
| `Ledger_DeleteTransaction` | `DELETE /api/ledger/transactions/{transactionId}` | header `Decisya-Confirm: delete` (exact, ordinal); no body read | 200 `TransactionDeletionDto` | 400 `confirmation_required`; 403; 404; 409 `transaction_changed`, `balance_out_of_range` |
| `Ledger_UndoTransactionDelete` | `POST /api/ledger/transactions/{transactionId}/undo` | none | 200 `TransactionDto` | 403; 404; **410** `undo_expired`; 409 `balance_out_of_range` |
| `Ledger_ExtendTransactionUndo` | `POST /api/ledger/transactions/{transactionId}/undo-extension` | none | 200 `TransactionDeletionDto` | 403; 404; 410 `undo_expired`; 409 `undo_extension_limit` |
| `Ledger_ListAccountTransactions` | `GET /api/ledger/accounts/{accountId}/transactions?pageSize=&cursor=` | query `pageSize` (optional; exactly `10`, `50` or `100`; default 50), `cursor` (optional; the previous page's `nextCursor`) | 200 `TransactionPageDto` | 400 `page_size_invalid`, `cursor_invalid`; 403; 404 (missing or another space's account) |

- **The list's query parameters** are read and checked at the endpoint before any query: `pageSize` absent → 50; present → its text must be exactly `10`, `50` or `100` (ordinal; no sign, space, leading zero or other number), else 400 `ledger.page_size_invalid`; `cursor` absent or empty → the first page; present → strict parse (see "The register"), else 400 `ledger.cursor_invalid`. A parameter given twice is refused with its code. Other query parameters are not read. The account id is parsed as every route id (malformed → generic 404). The list carries no `LedgerOperationMetadata` and no `Ledger.Owner` (owners and members read).

- **Why a header for the confirmation:** a missing confirmation then maps cleanly to `ledger.confirmation_required` (a body would make `{}` a `body_invalid`); no body on `DELETE`; the BFF copies the header (only `Cookie`, `Authorization`, `X-XSRF-TOKEN` and `Forwarded` are removed). The check runs after the id parse and before any query. It is a confirmation of intent, not a security control (antiforgery is).
- **Body reading** follows #341 (JSON content type, absent or `utf-8` charset, `LedgerJson.Options`: strict numbers, unknown and duplicate members refused, required constructor parameters, `MaxDepth = 4`, the PersonId-refusing converter), with the limit **8192 bytes** for the two transaction requests (`LimitBody` takes the limit as a parameter; accounts keep 4 KiB).
- **Validation order at the endpoint** (each a 400, no query): body → `accountId` canonical uuid (`body_invalid`) → direction → `amount.currency` (`currency_invalid`) → `amount.amountMinor` 1 to 2^53 − 1 (`amount_invalid`) → date shape, `LocalDatePattern.Iso` strict (`transaction_date_invalid`) → payee → note → (edit) `version` matches `^[1-9][0-9]{0,15}$` (`body_invalid`). The date range needs today and is the handler's first step, still before any query. `currency_mismatch` needs the account and is the handler's check under the lock (a 400 with the transaction rolled back).
- **Problem bodies:** a 400, 409 and 410 carry `code`; 403 and 404 carry none; the 404 is identical for a missing, pending, purged, malformed or another space's id (NFR-80, Story 5). No body holds an entity, column, value, payee, note or amount.
- **Antiforgery:** every non-GET is covered at the BFF by construction (#393). G5 proves it on one `POST /transactions`, one `PUT`, one `DELETE` and one `POST …/undo` through `Decisya.Bff.Tests`.
- **Wire examples:**

  ```json
  { "accountId": "0193…", "date": "2026-12-10", "direction": "spending",
    "amount": { "amountMinor": 4550, "currency": "EUR" }, "payee": "Albert Heijn", "note": "weekly shop" }
  ```

  ```json
  { "id": "0194…", "accountId": "0193…", "date": "2026-12-10", "direction": "spending",
    "amount": { "amountMinor": 4550, "currency": "EUR" }, "payee": "Albert Heijn", "note": "weekly shop",
    "createdBy": "you", "lastEditedBy": "you", "version": "1" }
  ```

  ```json
  { "transactionId": "0194…", "undoUntil": "2026-12-12T10:01:00.000Z", "undoRemainingMilliseconds": 60000, "extensionsLeft": 10 }
  ```

  ```json
  { "items": [ { "id": "0194…", "accountId": "0193…", "date": "2026-12-10", "direction": "spending",
                 "amount": { "amountMinor": 4550, "currency": "EUR" }, "payee": "Albert Heijn", "note": null,
                 "createdBy": "you", "lastEditedBy": "member", "version": "2",
                 "balanceAfter": { "amountMinor": 95450, "currency": "EUR" } } ],
    "balance": { "amountMinor": 95450, "currency": "EUR" }, "pageSize": 50, "nextCursor": null }
  ```

## OpenAPI contract, SPA lock

- **`openapi/ledger.json`** (backend-dev; must deep-equal the generated document, R-L20): the new paths and operations above with their statuses; schemas for the new requests (`additionalProperties: false`; `required` per the C# records; `note` optional on create, required-nullable on edit), `TransactionDto`, `TransactionDeletionDto`, `TransactionListItemDto`, `TransactionPageDto`; the list's `pageSize` query parameter (optional, integer, enum `[10, 50, 100]`, default 50) and `cursor` (optional string, `maxLength` 96, pattern `^[A-Za-z0-9_-]+$`); `direction` enum `["income", "spending"]`; `createdBy` and `lastEditedBy` enum `["you", "member", "formerMember"]`; `ProblemDetails.code.enum` gains the new codes; the `Decisya-Confirm` header parameter (required, enum `["delete"]`) on the delete; the 410 response on undo and extension; `X-XSRF-TOKEN`, `bffSession` and `x-decisya-feature: ledger.transactions` from the existing transformers.
- **`LedgerOpenApi`** (backend-dev): `ErrorCodes`, `RequestBodies`, `DateMembers` (the request `date`), the two string enums, the confirm header and the two list query parameters as fix-ups (the `AccountUsageDto.limit` precedent).
- **SPA:** no client function is added here (the screen issue adds them). `AccountDto` is unchanged, so `ledger-contract.test.ts` keeps passing; only the hash changes. Once `LedgerOpenApiContractTests` passes, the main session writes the new SHA-256 into `src/Decisya.Web/src/api/ledger-contract.lock.json` (#342 D7). That touches `src/Decisya.Web`, which runs the spa lane.
- **#394** reads this contract (balances now include transactions; correction refuses with transactions); the orchestrator announces it at G7 with G1's behaviour changes.

## Telemetry (NFR-87, NFR-99)

- Operations: `transaction_create`, `transaction_get`, `transaction_update`, `transaction_delete`, `transaction_undo`, `transaction_undo_extend`, `transaction_list`. Reasons gain `transaction_changed`, `transaction_unchanged`, `balance_out_of_range`, `undo_expired`, `undo_extension_limit`, `confirmation_required`; `currency_mismatch`, `page_size_invalid` and `cursor_invalid` report `invalid`.
- Spans `Ledger.CreateTransaction`, `Ledger.GetTransaction`, `Ledger.EditTransaction`, `Ledger.DeleteTransaction`, `Ledger.UndoTransactionDelete`, `Ledger.ExtendTransactionUndo`, `Ledger.ListAccountTransactions`. Tags as #341: tenant id and result only. No span or log line for the purge of its own.
- Counter `decisya.ledger.transactions.purged` (`{transaction}`, no attributes): the rows each committed write purged.
- Logs: a success logs `transaction_id` (an opaque v7 uuid) where accounts log `account_id`; never a payee, note, amount, date, direction, account name or person id. `LedgerWriteReport` takes a subject id instead of an account id.
- No metric attribute holds a user, account, transaction or tenant id, or an amount.

## Public surface (deliberate) and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| Seven `/api/ledger` operations (the register's `pageSize` and `cursor` included), the DTOs, enums, page sizes, header and codes | additive | the screen follow-up, #394, EP-05/06/07/21/17 later |
| `GET /api/ledger/accounts[/{id}]` | **behaviour change** (G1 1, 2): `balance` includes counting transactions; `currencyLocked` true when the account holds a live or pending transaction (false from the deadline) | #342/#393 screens (already handle it), #394 |
| `PUT …/opening-balance`, `DELETE /accounts/{id}` | **behaviour change**: 409 `account_has_transactions` now reachable over HTTP; a pending deletion counts | same |
| `PUT …/name`, `PUT …/currency`, `PUT …/opening-balance`, `DELETE /accounts/{id}` | **behaviour change** (internal effect only): each takes the account row lock and purges the account's expired deletions; answers unchanged | nothing outside the module; G3 (retention) |
| `AddLedgerModule` | **source-breaking**: a fourth parameter `Func<IServiceProvider, int> undoMaxExtensions` | `Program.cs`, `LedgerHarness`, `LedgerOpeningDateRulesTests` (G4 fix-up); callers in this solution only |
| `LedgerModule` constants | additive: `TransactionsTable`, `PayeesTable`, `UndoMaxExtensionsDefault`, `UndoMaxExtensionsMin`, `UndoMaxExtensionsMax` | the Api's options |
| Setting `Ledger:UndoMaxExtensions` | **new operator surface**: default 10, allowed 10 to 20, a bad value stops the Api at start-up | the operator (Marco); nothing sets it today |
| R-L13 / `EntitlementMarkerTests` | **rule change**: "every ledger write carries `Ledger.Owner`" becomes "every account write does; transaction writes do not" | test-engineer |
| `IAccountActivity` (internal) | **source-breaking**: gains `Instant now` | fakes in Ledger and Api tests (G4 fix-up) |
| `AuditAction` 9 to 13, audit checks | additive; checks widened | the audit reader (later) |
| `decisya_ledger` | gains `DELETE` on `ledger.transactions` | G3; NFR-84/91 |
| `ledger.accounts` | new column `lock_version`, new alternate key | nothing outside the module |
| `ledger.json`, SPA lock | additive; re-locked | spa lane |

Everything else stays internal: handlers, locks, purge, `PayeeBook`, `ActorView`, `BalancePath`, `BalanceImpact`, `UndoExtensionLimit`, `TransactionCursor`, the domain types, and the Api's `LedgerUndoOptions` types (only `AddLedgerUndoOptions` is public, as `AddLedgerOpeningDateOptions` is).

## Decisions

- **D1 Entities `LedgerTransaction` and `Payee`; signed `amount_minor` plus the account's `currency`; `date` for the transaction date; `timestamptz` for instants; composite `(tenant_id, …)` foreign keys with `NO ACTION`; unique payee per space on the exact trimmed name.** No ADR.
- **D2 The balance stays computed** (#341 D8) through `IAccountActivity`, now with `now`; one statement per read; the anchor rule as the counting predicate. No ADR.
- **D3 Writes serialize on an account row lock (`UPDATE lock_version`), two accounts in ascending id order, in the global class order book < accounts < transaction rows < payee < audit.** No ADR: it extends #341 D2 and #393 D4.
- **D4 Optimistic edits with an explicit `version` (decimal text on the wire), checked under the lock; a moved-meanwhile row is `transaction_changed`.** No ADR.
- **D5 Soft delete with a stored deadline; pending rows count as "holds a transaction"; expired rows are out of every read and balance by query predicate from the deadline.** No ADR.
- **D6 The clean-up (Q-3 C): no background job; expired rows are purged by the next successful write to their account, under its lock, before its checks; accepted retention residual for quiet accounts.** No ADR: no cross-tenant read, invariant 1, ADR-0012, R-L4 and NFR-04 unchanged.
- **D7 Request amounts (Q-2 B): ADR-0027 Money on every request; the (destination) account's currency must match, else `currency_mismatch`; no conversion.** No ADR (ADR-0027 kept as is).
- **D8 Delete confirmation as the `Decisya-Confirm: delete` header; undo as `POST …/undo`; extension as `POST …/undo-extension` adding 60 s per call (Q-4 A).** No ADR.
- **D9 Five audit actions in the closed set under amendment 1's ledger family rules, each holding only the transaction id; the purge writes none.** No ADR (amendment 1 point 2 makes each a reviewed change).
- **D10 `DELETE` on `ledger.transactions`; payees keep the schema-wide grant without `DELETE`; payees are never deleted here (Q-5 A).** No ADR (ADR-0005 least privilege holds).
- **D11 Transaction writes are open to members (Q3 A) through the entitlement policy and the membership gate, without `Ledger.Owner`.** No ADR.
- **D12 R-P22 as written by #334 and #402:** person ids stored, `you / member / formerMember` on the wire, computed against `ITenantMemberSet`.
- **D13 The register (Q-1 A): `GET /accounts/{id}/transactions`, keyset on `(occurred_on, created_at, id)` newest first, page sizes 10/50/100 (default 50), every `balanceAfter` and the current balance from one SQL statement under the opening-anchor rule.** No ADR.
- **D14 The undo extension limit is the Api setting `Ledger:UndoMaxExtensions` (default 10, 10 to 20, `ValidateOnStart`), passed into the module as a factory (the #393 setting pattern; R-L6 holds).** No ADR.

## Decisions (Marco 2026-12-12)

Recorded word for word in `docs/ai/pipeline/413.md` ("G2 decisions"); binding for G3 to G7.

- **Q-1 A:** the per-account register with keyset pagination and the balance after each transaction; page sizes 10, 50 or 100, default 50; one snapshot under the opening-anchor rule; expired deletions never listed nor counted.
- **Q-2 B:** every request amount is `{ amountMinor, currency }` (ADR-0027); mismatch → `currency_mismatch`; on a move the destination's currency applies and the amount may change in the same request; no FX conversion.
- **Q-3 C:** no background job and no ADR-0029; expired deletions invisible at their deadline and purged on the next write to that account, before its checks; accepted retention residual; invariant 1 and NFR-04 unchanged.
- **Q-4 A:** server setting `Ledger:UndoMaxExtensions`, default 10, allowed 10 to 20, validated at start-up; each extension +60 s and audited with the transaction id only; up to 11 minutes at the default (21 at the maximum).
- **Q-5 A:** unused payees are kept; no `DELETE` on payees in this issue; risk carried until EP-05 or account clean-up.

## Architecture-test rules to add

Owner: G5 test-engineer unless noted. Every new custom rule has a red and a green fixture, proven red first. "G4 fix-up" means the test-engineer adjusts an existing list before the build check.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-413-1 | **Bulk sites** (R-393-1 changed, G4 fix-up): Ledger `ExecuteUpdate(Async)` sites are exactly `AccountBookLock.TakeAsync` and `AccountLock.TakeAsync`; `ExecuteDelete(Async)` sites exactly `ExpiredTransactionPurge.RunAsync`. `BulkStatementCallSiteRule` takes expected sets; the existing red fixtures stay red, plus a red second delete site | Ledger | `BulkStatementCallSiteRuleTests` |
| R-413-2 | **Lock and purge discipline (Q-3 C):** `AccountLock.TakeAsync` is referenced only by `AccountLock` itself (`TakeInOrderAsync`), the five transaction handlers and the four account commands that write an existing account (rename, currency change, correction, delete); `AccountBookLock.TakeAsync` only by `CreateAccountHandler` and `DeleteAccountHandler`; `ExpiredTransactionPurge.RunAsync` is referenced by **exactly** those nine handlers (each of them references it; no query type, endpoint or other type does); `TakeInOrderAsync`'s order equals ordinal `ToString("D")` order (unit cases where .NET `Guid.CompareTo` disagrees with it) | Ledger | `LedgerLockRuleTests` (new) |
| R-413-3 | `ExplicitTransactionRule.AllowedTypes` gains the five transaction handlers (rename and the other account commands are already listed); R-L3's isolation-level ban covers them; `TransactionQueries` opens no transaction (G4 fix-up) | Ledger | existing |
| R-413-4 | **Model** (R-L11 extended): exactly `Account`, `AccountBook`, `Payee`, `LedgerTransaction`, all `ITenantScoped`, schema `ledger`; every index starts with `tenant_id`; money columns exactly `accounts.opening_balance_minor`, `transactions.amount_minor` (`bigint`) with `currency char(3)` on both; `occurred_on` and `opening_date` are `date`; every `Instant` column `timestamptz`; the named keys, indexes and checks exist; both foreign keys composite on `tenant_id` and `NO ACTION` (`AccountCascadeRule` extended to `Payee`); `HasPendingModelChanges()` false | Ledger | `LedgerModelTests`, `AccountCascadeRuleTests` |
| R-413-5 | **Public surface** (R-393-6 changed, G4 fix-up): Ledger.Contracts exports exactly the existing types plus the new records (`CreateTransactionRequest`, `EditTransactionRequest`, `TransactionDto`, `TransactionDeletionDto`, `TransactionListItemDto`, `TransactionPageDto`), `TransactionDirections`, `TransactionActors`, `TransactionPageSizes` (exactly 10, 50, 100; `Default` 50), `LedgerHeaders`, and `LedgerErrorCodes` with exactly 25 constants; `LedgerModule`'s public members add `TransactionsTable`, `PayeesTable`, `UndoMaxExtensionsDefault` (10), `UndoMaxExtensionsMin` (10), `UndoMaxExtensionsMax` (20) and the four-parameter `AddLedgerModule`; exported module types still exactly three | Ledger | `LedgerOpeningDateRulesTests` (lists), `LedgerModuleBoundaryTests` |
| R-413-6 | **DI** (R-393-7 extended): the new handlers and `TransactionQueries` scoped; `UndoExtensionLimit` a singleton built from the factory (a factory value outside 10 to 20 throws at first resolution); `IAccountActivity` → `TransactionActivity`; no `NoAccountActivity` type exists; **no `IHostedService` registered by `AddLedgerModule`** (Q-3 C: no background job without a new decision); `ValidateScopes`/`ValidateOnBuild` pass on the real Api host | Ledger, Api | `LedgerRegistrationTests` |
| R-413-7 | **Endpoint metadata** (R-L13 changed, G4 fix-up): 14 ledger endpoints; the five account writes carry `Ledger.Owner`; the five transaction writes carry no `Ledger.Owner` and a `LedgerOperationMetadata`; the four GETs (accounts list, account, transaction, register) carry neither; none carries `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute` | Api | `EntitlementMarkerTests` |
| R-413-8 | **Cross-tenant** (R-L4, unchanged by Q-3 C, re-asserted over the new types): no Ledger type carries `[AllowCrossTenant]`; no Ledger type references a `CrossTenantQueryRule.BypassList` member (no `IgnoreQueryFilters`, no raw SQL, the register included); no Ledger type derives from `BackgroundService` or implements `IHostedService` | Ledger | `LedgerModuleBoundaryTests` |
| R-413-9 | **Role privileges** (R-393-9 changed): as `decisya_ledger`, `DELETE` on `accounts` and `transactions` succeeds; `DELETE` on `payees` and `account_books`, `TRUNCATE` anywhere, `CREATE`/`ALTER`/`DROP` fail with 42501; `information_schema.role_table_grants` equals exactly `SELECT, INSERT, UPDATE` on the four tables plus `DELETE` on two, before and after a second `RunAsync` | migrator | `MigrationRunnerIntegrationTests` |
| R-413-10 | **Audit** (R-393-10 extended): 13 action codes, 10 ledger subject codes; the writer's shape and ambient matrix over all actions; `HasPendingModelChanges()` false; R-L21's family scan covers the new values | Audit | `AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` |
| R-413-11 | **Contract** (R-L20, R-W8): generated document deep-equals `openapi/ledger.json`; SPA lock equals its hash | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-413-12 | **R-P22** (`LedgerActorViewTests`, Unit and Integration): `ActorView.Of` truth table; `LedgerTransaction.CreatedBy` has no setter and `LastEditedBy` a private one; `Record` and `Edit` are called only by `CreateTransactionHandler` and `EditTransactionHandler`, and `ICurrentCaller.get_PersonId` is referenced in Ledger only by exactly `CreateTransactionHandler`, `EditTransactionHandler`, `UndoTransactionDeleteHandler` and `TransactionQueries` (each with its compiler-generated nested types; G4 clarification 2026-12-12, see "Actor view"; a red fixture for any other Ledger type, `DeleteTransactionHandler` and `ExtendTransactionUndoHandler` included) (and the audit path is Audit's); stored values equal the caller's person id; `MarkDeleted`, `TryRestore`, `TryExtendUndo` never touch either; wire values exactly the three strings; a former member's entry reads `formerMember` | Ledger | `LedgerActorViewTests` (new) |
| R-413-13 | **Requests:** no Ledger.Contracts `*Request` type has a member named (case-insensitive) `id`, `tenantId`, `createdBy`, `lastEditedBy`, `creator`, `editor`, `personId`, `userId`, `email` or `category`; both requests carry `Amount` of type `MoneyDto` and no bare `AmountMinor` member (Q-2 B, ADR-0027). R-393-4's "no today/clock/zone/maxDays" member rule covers the new requests, and no request has a member named `extensions`, `maxExtensions` or `undoUntil` | Ledger | `LedgerModuleBoundaryTests` |
| R-413-14 | **Types** (R-L10, R-393-8 extended): `LedgerTransaction`, `Payee`, `PayeeName`, `TransactionNote`, `TransactionLimits`, `UndoExtensionLimit`, `TransactionCursor`, `BalancePath`, `BalanceImpact` hold no `DateTime`, `DateTimeOffset`, `TimeZoneInfo`, `double` or `float`; R-393-3 (clock only in Application, one `InUtc`) covers the new handlers and queries | Ledger | `LedgerOpeningDateRulesTests`, `LedgerModuleBoundaryTests` |
| R-413-15 | **Limits and the setting:** by reflection `TransactionLimits` holds exactly the values above and `MaxAmountMinor == MoneyDto.MaxAmountMinor`; `UndoExtensionLimit` holds the constants `DefaultExtensions = 10`, `MinExtensions = 10`, `MaxExtensionsBound = 20` (G4 clarification 2026-12-12; the instance property `MaxExtensions` is the configured value) and `LedgerModule.UndoMaxExtensionsDefault`, `UndoMaxExtensionsMin`, `UndoMaxExtensionsMax` equal them in that order; `ck_transactions_undo_extensions`' upper bound equals `MaxExtensionsBound`; R-L6 (no configuration, options or environment in Ledger) unchanged | Ledger | `LedgerModuleBoundaryTests` |
| R-413-16 | **Personal data:** `[Sensitive]` on `Payee.Name`, `LedgerTransaction.Note` and every request/DTO `Payee`/`Note`; `PersonalDataLogRule` covers the module; `LedgerLog` methods take no string other than the bounded operation/result/reason values and no `long` other than counts | Ledger | `PersonalDataLogRuleTests`, `LedgerTelemetryTests` |
| R-413-17 | **Setting source** (`LedgerOpeningDateSourceRule` extended with a second key/file pair, G4 fix-up): over the `*.cs` files of `src/`, the key `Ledger:UndoMaxExtensions` appears only in `src/Decisya.Api/Configuration/LedgerUndoOptions.cs`, and its environment form `Ledger__UndoMaxExtensions` in no file (the AppHost and the stack set nothing); red fixtures for the key in a Ledger file and the environment form in an AppHost file | ArchitectureTests (source scan of `src/`) | `LedgerOpeningDateSourceRuleTests` |
| R-413-18 | **Setting behaviour** (Integration, real Api host): absent → 10 (`extensionsLeft` 10 after a delete); `10` and `20` accepted (`extensionsLeft` 20 with `20`); `9`, `21`, `0`, `-10`, `+10`, `1e1`, `ten` and an empty value each stop the host at start-up with an `OptionsValidationException` whose message names `Ledger:UndoMaxExtensions` and the bounds and never contains the value; unit: `UndoExtensionLimit.Create` throws for 9 and 21 | Api, Ledger | `LedgerUndoOptionsTests` (new), `UndoExtensionLimitTests` (new) |

**G5 behaviour tests** (Stories 1 to 8 and 3b; NFR-98 to NFR-101), besides the rules:
- Every Gherkin scenario at the level G1's mapping table names, with the changed scenarios of "Notes for G1 and G5"; the anchor table (before, on, after); the worked reconstruction; the stable order over repeated reads through the register.
- **The register (Q-1 A):** page sizes 10, 50 (default, also when absent) and 100; `pageSize` `0`, `20`, `050`, `abc`, given twice → 400 `page_size_invalid`; a malformed, oversized, wrong-alphabet or non-canonical cursor → 400 `cursor_invalid`; walking every page of a 230-row account at each size returns each live row exactly once in the stable order reversed, `nextCursor` null on the last page; every `balanceAfter` equals `BalancePath.Compute` over the whole account (history rows before the anchor, counting rows on and after it, same-date rows ordered by `created_at` then `id`); `balance` equals `GET /accounts/{id}`'s balance; a pending and an expired-unpurged deletion are neither listed nor in any balance; a concurrent write during a page read never yields a page whose `balanceAfter` values disagree with its `balance` (20 rounds); another space's account → identical 404; an empty account → no items, `balance` = the anchor.
- **Amounts (Q-2 B):** create and edit with the account's currency succeed; another currency → 400 `currency_mismatch`, nothing stored, no audit; a bare `amountMinor` member or a top-level `currency` member → 400 `body_invalid`; a move to an account with another currency succeeds only with the destination's currency, with the amount edited in the same request, and stores exactly the sent minor units (no conversion); a move sending the source's currency → `currency_mismatch`.
- The parallel matrices of Stories 3b and 7 (20 rounds each, fresh spaces, one round through the real Api host), asserting 0 5xx, 0 `40P01`, the refusal set, balances, audit counts, and the payee race (1 payee for 16 same-name adds; 2 for `ACME`/`acme`).
- The account-delete versus first-transaction race (#393 NFR-92, now with real transactions).
- Undo edges with a `FakeClock` (T + 59.9 s, T + 60 s, T + 61 s).
- **Extensions (Q-4 A), `FakeClock`:** at the default, ten extensions succeed (`extensionsLeft` 9 … 0; each moves the deadline by exactly +60 s from the previous deadline; one `undo_extend` audit record each with only the transaction id as subject), the **eleventh is refused** with 409 `undo_extension_limit` and writes nothing; the deadline after ten is the delete time + 11 minutes, an undo at + 10 min 59.9 s succeeds and at + 11 min answers 410; an extension at or after the deadline answers 410; with the setting at 20, twenty succeed and the twenty-first is refused (deadline + 21 minutes).
- **Expired deletions (Q-3 C, NFR-101 as proposed), `FakeClock`:** at the deadline, without any write: `GET` by id 404, absent from the register, out of the balance, `currencyLocked` false, undo 410, and the row **still stored** (asserted with the owner connection: this pins the accepted residual); a read or a refused write (e.g. `currency_mismatch`) on the account leaves it stored; a successful write to **another** account of the space leaves it stored; then each purging write of the nine handlers (add, edit, move as source and as destination, delete, undo, extension, rename, currency change, correction, account delete) removes it in its own transaction (one case each), the balance and audit records unchanged by the purge, and the undo of the purged id answers the generic 404; correction and account delete on an account whose only row is expired succeed (purge before check, no `23503`).
- Two-tenant isolation over get, edit, delete, undo, extension, move to B's account, add to A's account, and list (Story 5), with identical 404 bodies; a cursor from A's register used on B's account id → 404; writes in space A never purge space B's expired rows (B's row stays stored); model-level filter test.
- Fault matrix: audit append failure, destination write failure on a move, `SaveChanges` failure: nothing half done, no audit record.
- Canaries (NFR-99): payee, note, amount, date, account name, person id never in an audit column, log, span, metric tag, problem body or URL, except the date inside the register's opaque `cursor` (named for G3); the extension's audit record holds no deadline or count.
- NFR-100 timing (10,000 rows, 200 sequential add/edit/delete), reported, not gated.

## Existing tests that change

- `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.Every_ledger_write_carries_the_owner_policy_and_no_ledger_GET_does` (R-413-7).
- `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerOpeningDateRulesTests` public-surface, contracts-count and DI tests (R-413-5, R-413-6), and its three `AddLedgerModule(...)` calls (fourth argument, e.g. `_ => LedgerModule.UndoMaxExtensionsDefault`).
- `tests/Modules/Decisya.Modules.Ledger.Tests/TestSupport/LedgerHarness.cs`: the `AddLedgerModule(...)` call gains the fourth argument.
- `tests/Decisya.ArchitectureTests/LedgerOpeningDateSourceRule.cs` and `LedgerOpeningDateSourceRuleTests.cs`: the second key/file pair (R-413-17).
- The rename tests (`LedgerAccountScenarioTests` and the Api rename cases): rename now takes the account lock and purges; answers unchanged; "two simultaneous renames, last writer wins, two audit records" still holds (now serialized).
- `tests/Decisya.ArchitectureTests/BulkStatementCallSiteRule(.cs, Tests.cs)` (R-413-1) and `ExplicitTransactionRule.cs` (R-413-3).
- Every fake `IAccountActivity` (signature): `TestSupport/LedgerFaults.cs`, `LedgerAccountScenarioTests`, `LedgerCorrectionScenarioTests`, `LedgerDeleteScenarioTests`, `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.OpeningDate.cs`.
- `LedgerDeleteScenarioTests`' "the fake answers true after the row is deleted" case: the check now runs before the `DELETE` (same outcome: 409, account present, no audit); a test that pins the order changes.
- `LedgerSchemaIntegrationTests` and the model tests (four entities, new columns and keys); `AccountCascadeRuleTests` (extended).
- Migrator grant tests (R-413-9); Audit model and writer tests (R-413-10).
- `LedgerOpenApiContractTests` (new document) and `SpaLedgerClientLockTests` (new hash).
- The #393 NFR-92 race and the #341/#393 "has transactions" HTTP cases move from the seam to real transactions (G1 behaviour change 1).
- Api test factories: no change for a background job (none exists); they leave `Ledger:UndoMaxExtensions` unset (default 10) except in `LedgerUndoOptionsTests`.
- **G4 clarification (2026-12-12), the Npgsql error-detail exception (G3 fix-now M413-04 (d)):** `src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContextOptions.cs` names `IncludeErrorDetail` once, in `WithoutErrorDetail`, to force it **off** as `IdentityOpsConnection.cs` does (#401). Rule detail for the test-engineer (G4 fix-up): both ban scans, `tests/Decisya.ArchitectureTests/NoSensitiveEfSwitchesTests.cs` and `tests/Decisya.Api.Tests/Architecture/ApiBoundaryTests.cs` (`No_file_under_src_enables_Npgsql_error_detail`), turn their single exempt path into an exact set of two repo-relative paths (`IdentityOpsConnection.cs` and `LedgerDbContextOptions.cs`, ordinal match), each exempting only the existing `AllowedErrorDetailAssignment` (`IncludeErrorDetail = false` followed by `,` or `;`); nothing else changes. Red fixtures added: `IncludeErrorDetail = true` (and the non-literal forms already listed) in `LedgerDbContextOptions.cs` fails; `= false` in any other Ledger file (e.g. `LedgerDbContext.cs`) fails; the keyword `Include Error Detail` is never exempt in either file. The ApiBoundaryTests fixture path `…/Infrastructure/LedgerConnection.cs` stays a non-exempt path. `RawAdoNetRule` is unchanged: `.ctor`, `set_IncludeErrorDetail` and `get_ConnectionString` of `NpgsqlConnectionStringBuilder` are already allowed (#401), and Ledger may use no other Npgsql member. A Ledger unit test shows that `WithoutErrorDetail` turns a string that holds `Include Error Detail=true` into one where the switch is false (the `IdentityOpsModuleTests` shape).
- Unchanged and still green: `IdentityColumnRuleTests` (no forbidden name; snapshot count stays 5), `PersonIdValueReaderRuleTests` (Ledger only compares person ids), `CrossTenantQueryRule` (no new bypass).

## G4 order by lane

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | <ul><li>Ledger.Contracts (records, `TransactionPageSizes`, constants, codes).</li><li>Domain: `LedgerTransaction`, `Payee`, `PayeeName`, `TransactionNote`, `TransactionDirection`, `TransactionLimits`, `UndoExtensionLimit`, `BalanceImpact`, `BalancePath` (`Compute` and `ForPage`), `Account.LockVersion`.</li><li>Application: `AccountLock`, `ExpiredTransactionPurge`, `PayeeBook`, `ActorView`, `TransactionActivity` (delete `NoAccountActivity`), the five handlers, `TransactionQueries` with the register and `TransactionCursor`, commands and outcomes, telemetry (the purge counter), the four changed account handlers (rename, currency change, correction, delete).</li><li>Infrastructure: `LedgerDbContext` model.</li><li>Endpoints (`LimitBody` limit parameter, the header check, the list's query parameters), `LedgerModule` (constants, four-parameter `AddLedgerModule`).</li><li>Audit enum, converter, writer, context checks.</li><li>Migrator `LedgerTableGrants`.</li><li>Api: `Configuration/LedgerUndoOptions.cs`, the two `Program.cs` lines, `OpenApi/LedgerOpenApi.cs`; `openapi/ledger.json` written from this note.</li></ul> |
| 2 | main session | `dotnet ef migrations add` and the idempotent script for both migrations (commands above); build with `-warnaserror`; the contract test; then the SPA lock re-lock. No csproj change expected |
| 3 | test-engineer (G4 fix-up) | The fake `IAccountActivity` signatures; the `AddLedgerModule` callers in `LedgerHarness` and `LedgerOpeningDateRulesTests`; R-413-1, -3, -5, -6, -7, -17 lists |
| 4 | identity-dev, platform-dev, devops, frontend-dev | **Nothing.** (AppHost, stack, appsettings, CI and SPA source unchanged; `Program.cs`'s two lines go with backend-dev's run; deploy scripts come from the main session) |
| G5 | test-engineer | R-413-1 to R-413-18 and the behaviour tests |

No step waits on a decision: Marco's G2 decisions of 2026-12-12 fix the contract (Q-1 A, Q-2 B), the audit code list and the setting (Q-4 A), the clean-up (Q-3 C, no ADR) and the payee grant (Q-5 A).

**Fixed interface:** routes, operationIds, records, constants, codes, the header, the instant format; tables, columns, keys, indexes, checks and the migration names; the lock classes and order; `AccountLock.TakeAsync`/`TakeInOrderAsync` and `ExpiredTransactionPurge.RunAsync` as the bulk sites; audit codes 9 to 13; the grant; the meter instruments and tags.

**Stop-and-report points for G4:**
- `ExecuteUpdateAsync`/`ExecuteDeleteAsync` SQL without the `tenant_id` predicate, or `ExecuteUpdate` not holding the row lock inside the explicit transaction (#341's fallback rule applies).
- A comparison on a converted `LocalDate` or `Instant` (counting predicate, `undo_until <= now`) that EF does not translate to SQL, or evaluates on the client.
- EF refusing the alternate key on `Account` or the composite foreign keys under `TenantDbContext`.
- The automatic savepoint not rolling back the losing payee insert inside the explicit transaction.
- The generator unable to express the confirm header, the string enums, the 410 or the list's query parameters; never hand-edit `ledger.json` away from the generated document.
- The register query emitting more than one SQL statement (split query, a second round trip for the sums or the page), evaluating any part on the client, or EF unable to translate the keyset comparison on `id` (uuid order); never fall back to raw SQL, `IgnoreQueryFilters` or an explicit transaction with an isolation level.
- `AddLedgerModule`'s new parameter forcing any Ledger type to read `IConfiguration`, options or the environment (R-L6).

## Notes for G1 and G5

- **G1 scenario that changes (Q-2 B; for the product owner to record, for G5 to test in its changed form):** Story 2's "The currency cannot be sent" ("When a request carries a currency or an account currency field / Then it is refused as invalid (a field not in the schema) and nothing is stored") becomes: "**A currency other than the account's is refused.** When a request's `amount.currency` differs from the selected account's currency (on a move: the destination's), then it is refused with 400 `ledger.currency_mismatch` and nothing is stored; a field not in the schema (such as a top-level `currency` or `accountCurrency`) is still refused as invalid (`body_invalid`)." A2's bare `amountMinor` becomes `amount: { amountMinor, currency }`.
- **G1 Story 4 and Story 8 wording that changes (Q-3 C):** "within 5 minutes after the window ends no row of that transaction … remains" becomes "after the next successful write to its account no row of that transaction remains in `ledger.transactions`"; "after the window and the clean-up the same requests succeed" becomes "after the window the same requests succeed (their own purge removes the expired row first)"; the clean-up rule's "scheduled sweep … at least once per minute" is withdrawn (no job); Story 8's "the sweep … writes no audit row and logs … only a count" becomes "the purge writes no audit record and no log line of its own; only a count on a metric without attributes". G1 Story 4's "no row of that transaction, with its payee or note" reads as "the transaction's own row" (Q-5 A).
- **NFR-101:** the proposed wording is in "Expired deletions" above; the product owner carries it into `docs/requirements/nfr.md` (with the `Ledger:UndoMaxExtensions` deadline rule from Q-4 A).
- These are G1 artifact edits for the product owner; this note does not make them. Until they land, G5 tests the forms written here, which follow Marco's binding G2 decisions.

## Notes for G3

- **New attack surface:** seven routes, two new free-text fields (payee, note with line breaks), 8 KiB bodies, a confirm header, two query parameters on the register (`pageSize` from a closed set; `cursor` strictly parsed, at most 96 characters); validation before any query; `[Sensitive]` coverage.
- **Members write (Q3 A, accepted risk):** a member can edit, move, delete, undo and extend on the owner's transactions; attributable through creator, last editor and the audit actor. No `Ledger.Owner` on transaction writes; the membership gate stays.
- **BOLA:** every by-id access through the tenant filter; another space's transaction, account (add, move destination, register) or pending row gives the identical 404; composite foreign keys make a cross-space reference impossible in the database. A replayed or forged cursor only positions within the caller's own account.
- **Cursor content:** the register's `nextCursor` is base64url, opaque but not encrypted; it carries the last item's date, creation instant and id (no amount, payee, note or person id) and travels in a query string, so it can reach access logs. Rate whether that is acceptable or whether the cursor must be sealed.
- **Accepted retention residual (Q-3 C, Marco):** an expired deletion is invisible from its deadline, but in a quiet account its row (note, amount, date, direction, payee id, creator and editor person ids) **may stay in the live database** until a write to that account or a later account clean-up (EP-12); a write to another account does not remove it; database backups keep it for their own retention. It must **never be described as physically erased at the deadline** (privacy notice, screen texts, release notes). Before the deadline a pending row lives up to 11 minutes at the default setting and 21 at the maximum. The payee name stays in `payees` (Q-5 A) until EP-05 or account clean-up.
- **No cross-tenant path:** the purge runs only in the ambient tenant, through the filter, under the account lock; no background job, no `[AllowCrossTenant]`, no `IgnoreQueryFilters`; invariant 1 and NFR-04 unchanged.
- **The setting `Ledger:UndoMaxExtensions`:** read once at start-up, digits only, 10 to 20, a bad value stops the host and the message never quotes the value; not a secret; an operator can raise the pending-row life from 11 to 21 minutes, not beyond (the database check caps `undo_extensions` at 20).
- **Least privilege:** `DELETE` on `ledger.transactions` (needed by the purge); payees keep `UPDATE` (unused here) and no `DELETE` (Q-5 A).
- **Locks:** a stuck write blocks writes to that one account (and the book for account create/delete) until Npgsql's command timeout; other accounts and spaces are unaffected. Rename now also takes the account lock. The `lock_timeout` follow-up in #243 covers it.
- **Person ids:** stored as `created_by` and `last_edited_by`; never on the wire, in a log or a metric; the member set read is the ambient tenant's only.
- **Audit:** five new actions under the ledger family's ambient rule; subject (transaction id) only, no content; the extension's record holds no deadline or count; the purge writes none.

## Out of scope

Everything G1 lists (the screen and its texts and time-limit controls; the space-wide list, filters and search of EP-07; payee suggest, rename and merge; categories; transfers; conversion; recurring entries; import; splits; attachments; a time-zone date rule; a transaction cap; wipe and closure). A background clean-up job or scheduled purge (Q-3 C; would need its own decision and ADR). Deleting unused payees (Q-5 A). Durable messaging (231-1). An audit index on `(tenant_id, subject_id)` (the reader's issue). Moving `MoneyDto`'s range constants (ADR-0027 point 6: still one module).

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #413 -->
