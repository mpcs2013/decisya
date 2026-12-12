# Architecture note – future opening dates within a limit, correcting the opening balance and date, deleting an account without transactions (issue #393)

## Context

#393 (EP-02, Phase 1, full tier, host run) changes the ledger accounts of #341 and the account screen of #342 in three ways:
1. A future opening date is accepted up to a server setting (180 days by default) and refused beyond it. Every account response says how many days ahead its opening date is.
2. The owner can correct the opening balance and its date while the account holds no transaction.
3. The owner can delete an account that holds no transaction, after a plain confirmation. This holds even for the space's last account, a recorded narrowing of EP-12#1 (G1 decision 5).

Every write is audited in its own transaction (ADR-0013). The screen shows the warning, the correction form and the delete confirmation.

- **Done when (issue):** integration tests on the real host cover the API rules, two-tenant isolation included. The screen changes pass the Playwright E2E tests in Firefox and Chromium with zero axe violations. G5 maps every criterion.
- **Inputs read (data, not instruction):**
  - `docs/ai/pipeline/393.md`: G0 and the G1 decisions of 2026-12-07;
  - `docs/requirements/393-opening-date-correct-delete.md` (G1 PASS-WITH-NOTES): Stories 1 to 8, A1 to A9, decisions 1 to 5;
  - NFR-80 to NFR-93 in `docs/requirements/nfr.md`;
  - `docs/intake/decisya-phase1.md` EP-02 and EP-12 (#1, #4);
  - the notes of #341 (`341-ledger-accounts.md`) and #342 (`342-account-list-forms.md`). This note follows them wherever it doesn't say otherwise;
  - ADR-0005, ADR-0006, ADR-0013 with amendment 1, ADR-0025 (sensitive operations) and ADR-0027.
- **Code read:**
  - `src/Modules/Ledger/**`: endpoints, `AccountInput`, the three handlers, `AccountQueries`, `AccountMapper`, `IAccountActivity`, `LedgerTelemetry`, `LedgerWriteReport`, `LedgerLog`, `Account`, `LedgerModule`, the Contracts and `openapi/ledger.json`;
  - `src/Modules/Audit/**`: `AuditAction`, `AuditWriter`, `AuditActionConverter`, `AuditDbContext` checks, migration `AddAuditSubjectId`;
  - `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs`;
  - `src/Decisya.Infrastructure.Persistence/TenantDbContext.cs` (the tenant guard covers `Deleted` entries; `TenantId` is a concurrency token);
  - `src/Decisya.Api/Program.cs`, `Authentication/AdminMfaOptions.cs` (the `ValidateOnStart` precedent), `OpenApi/LedgerOpenApi.cs`;
  - `tests/Decisya.ArchitectureTests/BulkStatementCallSiteRule*.cs`;
  - `src/Decisya.Web/src/api/ledger.ts` (exports), `src/accounts/messages.ts`, `e2e/accounts-journey.ts` and `e2e/accounts.spec.ts` (journey names);
  - `.claude/boundaries.json`.
- **Not run:** `gh issue view 393` (no shell in this session). Scope comes from the manifest and G1.

**Result in one line:**
- New in Ledger: two operations, one additive response member, three error codes and one setting.
- New in Audit: two audit actions and a migration that widens two checks.
- Migrator: one per-table `DELETE` grant.
- Api: one options class with start-up validation.
- SPA: the screen changes and a re-locked contract.
- The E2E journey can now clean up after itself: it deletes only what it created in the same run (Q1, decided A).
- The date limit applies on every write that restates the opening date (correction and currency change) when the restated date differs from the stored one (Q2, decided A).
- No new project, package, Wolverine message, BFF, realm, AppHost, deploy-stack or CI change. **No ADR needed** (see "Decisions").
- No question is open. Marco answered Q1 and Q2 on 2026-12-07 ("Q1 A, Q2 A"); see "Decisions by Marco".

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web /accounts<br/>+ future-date warning, correction form,<br/>delete confirmation (native dialog), status region"] -->|"/api/ledger/* (cookie, X-XSRF-TOKEN on PUT and DELETE)"| bff
  bff["Decisya.Bff (no change)<br/>YARP /api/** already forwards DELETE;<br/>antiforgery on every non-safe verb"] -->|"Bearer"| api
  subgraph api["Decisya.Api"]
    prog["Program.cs: AddLedgerOpeningDateOptions(),<br/>AddLedgerModule(cs, maxDaysAhead from options)"]
    opt["Configuration/LedgerOpeningDateOptions<br/>key Ledger:OpeningDateMaxDaysAhead, default 180, 1..366,<br/>ValidateOnStart (fails closed, names the key only)"]
    oa["OpenApi/LedgerOpenApi (+2 operations, +3 codes, +maxDaysAhead)"]
  end
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints: + PUT /accounts/{id}/opening-balance,<br/>+ DELETE /accounts/{id} (Ledger.Owner)"]
    h["Application: + CorrectOpeningBalanceHandler, + DeleteAccountHandler,<br/>AccountBookLock (the one ExecuteUpdate site), LedgerToday (UTC date of IClock)"]
    dom["Domain: + OpeningDateLimit, Account.TryCorrectOpening / OpeningEquals"]
    act["IAccountActivity (EP-04 seam, unchanged)"]
  end
  lc["Ledger.Contracts: AccountDto + OpeningDateDaysAhead,<br/>+ CorrectOpeningBalanceRequest, + 3 error codes, openapi/ledger.json"]
  ac["Audit.Contracts: AuditAction + LedgerAccountOpeningBalanceCorrect = 7,<br/>+ LedgerAccountDelete = 8"]
  mig["Migrator: decisya_ledger + DELETE on ledger.accounts only;<br/>Audit migration widens two checks"]
  pg[("postgres: ledger.accounts (rows deleted), ledger.account_books (lock row);<br/>audit.audit_records")]
  prog --> opt
  prog --> led
  ep --> h --> dom
  h --> act
  h -- "AppendAsync(entry, tx)" --> ac
  ep -. DTOs .-> lc
  h -- "decisya_ledger: SELECT, INSERT, UPDATE on ledger; DELETE on ledger.accounts; INSERT on audit.audit_records" --> pg
  mig -- "owner" --> pg
  spa -. "lock file re-locked" .-> lc
```

The C4 container view is unchanged: the same browser, BFF, Api, migrator and database. This excerpt shows only what #393 adds or changes.

## Projects and ownership

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/` (`AccountDto.cs`, `CorrectOpeningBalanceRequest.cs` new, `LedgerErrorCodes.cs`, `openapi/ledger.json`) | changed | backend-dev |
| `src/Modules/Ledger/Decisya.Modules.Ledger/` (`Domain/OpeningDateLimit.cs` new, `Domain/Account.cs`, `Application/*` incl. `AccountBookLock.cs`, `LedgerToday.cs`, `CorrectOpeningBalanceHandler.cs`, `DeleteAccountHandler.cs` new, `Endpoints/*`, `Infrastructure/LedgerDbContext.cs` (table-name constant only), `LedgerModule.cs`) | changed | backend-dev |
| `src/Modules/Audit/**` (`AuditAction`, `AuditActionConverter`, `AuditWriter`, `AuditDbContext` checks) | changed | backend-dev |
| `src/Modules/Audit/Decisya.Modules.Audit/Infrastructure/Migrations/<ts>_AddLedgerAccountCorrectDeleteActions.*` and `deploy/sql/audit/<ts>_AddLedgerAccountCorrectDeleteActions.sql` | new, generated | **main session** (runs `dotnet ef`; lane agents have no shell) |
| `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs` (the per-table grant) | changed | backend-dev (**owns the database role grant**) |
| `src/Decisya.Api/Configuration/LedgerOpeningDateOptions.cs` (new), `src/Decisya.Api/OpenApi/LedgerOpenApi.cs` | new / changed | backend-dev |
| `src/Decisya.Api/Program.cs` (two lines) | changed | identity-dev (routing table). backend-dev's lane covers it too, so the orchestrator may fold it into the backend-dev run |
| `src/Decisya.Web/src/api/ledger-contract.lock.json` (re-lock) | changed | **main session** (computes the hash once `ledger.json` is final; see "Contract and re-lock") |
| `src/Decisya.Web/**` (everything else in the "Screen" section) | changed / new | frontend-dev |
| `tests/Modules/Decisya.Modules.Ledger.Tests/**`, `tests/Modules/Decisya.Modules.Audit.Tests/**`, `tests/Decisya.Api.Tests/**`, `tests/Decisya.Bff.Tests/**`, `tests/Decisya.ContractTests/**`, `tests/Decisya.Infrastructure.Migrator.Tests/**`, `tests/Decisya.ArchitectureTests/**` | changed | test-engineer (G4 fix-up for existing rule lists and call sites, then G5) |
| Every `*.csproj`, `Directory.Packages.props`, lock files, `decisya.slnx` | **unchanged** | main session: nothing expected. If a test project needs a reference, the test-engineer asks the main session |
| `src/Decisya.Bff/**`, `src/Decisya.AppHost/**`, `deploy/compose/**`, `deploy/keycloak/**`, `.github/**`, `package.json`, `playwright.config.ts` | **unchanged** | platform-dev, devops: nothing to do |

**Packages: none.** `Microsoft.Extensions.Options` is part of the ASP.NET Core shared framework the Api already uses. NodaTime's `Period` is already pinned. The native `<dialog>` element needs no npm package. If an implementer finds a package is needed, it goes back to Marco before any code (G0).

## Boundaries and contracts

### Contracts types and messages

**Wolverine messages: none.** No cross-module reaction. The new handlers are plain internal classes, the #341 shape, so ADR-0024's first-handler prerequisites stay untriggered.

**`Decisya.Modules.Ledger.Contracts`.** Version rule as in #341: additive on the wire. The C# record change below breaks source for constructor callers, and every caller is in this solution.

```csharp
namespace Decisya.Modules.Ledger.Contracts;

/// ... existing members unchanged ...
/// <param name="OpeningDateDaysAhead">Whole days from the server's UTC date to the opening date, when that date is
/// in the future (1 or more); null when there is no opening date or it is today or earlier. Computed on every
/// response from the server's IClock; never stored, never read from the request.</param>
public sealed record AccountDto(
    Guid Id, [property: Sensitive] string Name, string Currency, MoneyDto OpeningBalance, string? OpeningDate,
    MoneyDto Balance, bool CurrencyLocked, int? OpeningDateDaysAhead);

// No defaults: both members must be present (null allowed), so a correction always restates the pair (G1 A5).
// { "openingBalance": null, "openingDate": null } clears the opening balance to zero with no date.
public sealed record CorrectOpeningBalanceRequest(MoneyDto? OpeningBalance, string? OpeningDate);

public static class LedgerErrorCodes
{
    // ... the ten existing codes unchanged ...
    public const string OpeningDateTooFarAhead = "ledger.opening_date_too_far_ahead";
    public const string OpeningBalanceUnchanged = "ledger.opening_balance_unchanged";
    public const string AccountHasTransactions = "ledger.account_has_transactions";
}
```

- `CurrencyLocked` keeps its name and meaning: true when the account holds a transaction (G1 A6, #341 A3). The SPA reads it as "holds a transaction". A second member with the same fact would be redundant, and renaming the existing one would break #342.
- `AccountDto.OpeningDateDaysAhead` is always present on the wire (`null` or a number), so the schema lists it as required.

**`Decisya.Modules.Audit.Contracts`** (ADR-0013 amendment 1 point 2: a new action is a reviewed change to the closed set; this note and G3/G6 are that review):

```csharp
/// <summary>A tenant owner corrected a ledger account's opening balance and date. Subject = account id. Appended only by Modules.Ledger.</summary>
LedgerAccountOpeningBalanceCorrect = 7,   // stored "ledger.account.opening_balance_correct"
/// <summary>A tenant owner deleted a ledger account that held no transaction (self-service). Subject = account id. Appended only by Modules.Ledger.</summary>
LedgerAccountDelete = 8,                  // stored "ledger.account.delete"
```

- `AuditEntry` and `IAuditWriter` are unchanged.
- `AuditActionConverter` gains the two constants and both map directions.
- `AuditWriter.IsLedgerAction` lists all five ledger actions. The shape rule (subject required, no feature key) and the ambient rule (ambient `Tenant` equal to the entry's tenant) of amendment 1 points 3 and 4 apply to the whole `ledger.*` family, so they cover these two as well.
- **No count column.** The deletion record holds the kind (`ledger.account.delete`), the path (self-service: a tenant user under the ambient tenant, the only path this action can take), the subject (the account id, which points at nothing afterwards), the actor, the tenant, the time and the trace id. EP-12#4's "how many records went" is always 0 here, and the action states it. EP-12 adds a count, and a support path, with its own deletions of transactions under its own review. Adding a column now would need a value rule for every other action, for no gain.

### Public module surface (`LedgerModule`)

- The method change is the only source-breaking change in this section. `AddLedgerModule(this IServiceCollection services, string connectionString, Func<IServiceProvider, int> openingDateMaxDaysAhead)` gains a required third parameter. There is no overload without it, so a host can never forget the limit.
  - It registers `OpeningDateLimit` as a **singleton**: `sp => OpeningDateLimit.Create(openingDateMaxDaysAhead(sp))`. It holds no scoped dependency (`ValidateScopes` stays satisfied), and is built at the first resolution, which comes after `ValidateOnStart` has passed.
  - It also registers `CorrectOpeningBalanceHandler` and `DeleteAccountHandler`, both scoped.
- New public constants, all re-exports of internal domain constants (one source):
  - `public const int OpeningDateMaxDaysAheadDefault = OpeningDateLimit.DefaultDays;` (180)
  - `public const int OpeningDateMaxDaysAheadMin = OpeningDateLimit.MinDays;` (1)
  - `public const int OpeningDateMaxDaysAheadMax = OpeningDateLimit.MaxDays;` (366)
  - `public const string AccountsTable = "accounts";`, used by `LedgerDbContext`'s `ToTable` and by the migrator's grant. Using it changes no model.
- The `DatabaseRole` doc comment changes to "SELECT, INSERT and UPDATE on the schema; DELETE on `accounts` only".
- The module still reads **no configuration**: no `IConfiguration`, no `IOptions*`, no environment variable (R-L6 unchanged). The Api owns the configuration key and its validation. This follows the rule that values an application owns are set by that application.
- `MapLedgerEndpoints` maps seven operations.
- The exported types are still exactly `LedgerModule`, `LedgerDbContext` and `LedgerDbContextOptions` (R-L9).

## The opening-date rule (Stories 1, 2, 4; NFR-90)

### The setting

| Item | Value |
| --- | --- |
| Configuration key | `Ledger:OpeningDateMaxDaysAhead` (environment variable `Ledger__OpeningDateMaxDaysAhead`) |
| Meaning | The largest number of whole days the opening date may lie after the server's UTC date. A date equal to today plus the value is accepted; one day more is refused |
| Source | The Api host's `IConfiguration`, which the operator sets through the environment (or an `appsettings` file). **Not a secret**: never user-secrets, never a file secret. No plan, trial, override, request field, header or cookie reaches it. The stack, the AppHost and `appsettings*.json` **do not set it**, so every environment runs on the default until the operator sets it |
| Default | 180, when the key is **absent** (`configuration[key]` is `null`) |
| Bounds | **1 to 366** inclusive. The lower bound 1: 0 would forbid every future date, which G1 refuses. The upper bound 366: one calendar year, leap year included. A start date more than a year ahead is not a plausible account start, and an absurd value (100000) is refused |
| Accepted form | ASCII digits only: `int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var days)`, then the bounds. Refused: empty, whitespace (leading or trailing too), a sign (`+30`, `-5`), a fraction (`12.5`), letters, grouping, overflow. Leading zeros (`0180`) parse as 180 and are accepted |
| Read | Once at start-up through `IOptions<T>` (not `IOptionsMonitor`). A change needs a restart and applies to new writes only (G1 decision 1) |
| Failure | Start-up fails through `ValidateOnStart`. The host's own start-up failure log line (JSON through the configured logger) carries the message `Ledger:OpeningDateMaxDaysAhead must be a whole number of days from 1 to 366.`, which names the key and never the value. No request is served, because the validator runs in `Host.StartAsync` before the server starts. There is no fallback to the default or to "no limit" |

**Api: `src/Decisya.Api/Configuration/LedgerOpeningDateOptions.cs`**, the `AdminMfaOptions` pattern:

```csharp
internal sealed class LedgerOpeningDateOptions
{
    internal const string MaxDaysAheadKey = "Ledger:OpeningDateMaxDaysAhead";
    public int MaxDaysAhead { get; set; } = LedgerModule.OpeningDateMaxDaysAheadDefault;
    /// True when the key is present but not a whole number within the bounds. MaxDaysAhead is then 0,
    /// so a path that skipped validation would throw in OpeningDateLimit.Create rather than run on a default.
    public bool ValueIsInvalid { get; set; }
}

internal sealed class LedgerOpeningDateOptionsSetup(IConfiguration configuration) : IConfigureOptions<LedgerOpeningDateOptions>;
    // raw == null -> default; parses as in the table; invalid -> MaxDaysAhead = 0, ValueIsInvalid = true.
    // Never a binder (a binder exception would quote the value).

internal sealed class LedgerOpeningDateOptionsValidator : IValidateOptions<LedgerOpeningDateOptions>;
    // ValueIsInvalid, or MaxDaysAhead outside [Min, Max] -> Fail("Ledger:OpeningDateMaxDaysAhead must be a whole number of days from 1 to 366.")
    // (the message built from the constants; never the raw value).

public static class LedgerOpeningDateOptionsExtensions
{
    /// Registers the options, their setup and validator, and ValidateOnStart.
    public static IServiceCollection AddLedgerOpeningDateOptions(this IServiceCollection services);
    /// The value AddLedgerModule receives.
    internal static int MaxDaysAheadFrom(IServiceProvider services);
        // => services.GetRequiredService<IOptions<LedgerOpeningDateOptions>>().Value.MaxDaysAhead
}
```

**`Program.cs`** (replaces the one `AddLedgerModule` line):

```csharp
builder.Services.AddLedgerOpeningDateOptions();
builder.Services.AddLedgerModule(
    builder.Configuration.GetConnectionString("ledger")!,
    LedgerOpeningDateOptionsExtensions.MaxDaysAheadFrom);
```

### Today and where the rule lives

- **Today** is `clock.GetCurrentInstant().InUtc().Date`, where `clock` is the injected NodaTime `IClock` (G1 decision 2, invariant 4). It is computed in exactly one place, `Application/LedgerToday.cs`: `internal static class LedgerToday { public static LocalDate From(Instant now) => now.InUtc().Date; }`.
- Each handler and query reads `GetCurrentInstant()` **once** per call and derives today from that instant.
- Endpoints never see a clock. No request member, header (`Date` included) or cookie is read for the rule.
- **The rule is domain logic, and the decision is an application step.**

  ```csharp
  // Domain/OpeningDateLimit.cs — pure, no clock, no configuration
  internal sealed class OpeningDateLimit
  {
      internal const int DefaultDays = 180;
      internal const int MinDays = 1;
      internal const int MaxDays = 366;
      public int MaxDaysAhead { get; }
      /// <exception cref="ArgumentOutOfRangeException">Outside [MinDays, MaxDays]; fixed message, no value.</exception>
      public static OpeningDateLimit Create(int maxDaysAhead);
      /// Null when the date is null, today or earlier; else Period.Between(today, date, PeriodUnits.Days).Days (>= 1).
      public static int? DaysAhead(LocalDate? openingDate, LocalDate today);
      /// True when DaysAhead(openingDate, today) is null or at most MaxDaysAhead.
      public bool Allows(LocalDate openingDate, LocalDate today);
      /// Q2 A: true when restated is null, equals stored, or Allows(restated, today). Correction and currency change only.
      public bool AllowsRestated(LocalDate? restated, LocalDate? stored, LocalDate today);
  }
  ```

- **Where it is checked:**
  - **Create:** in `CreateAccountHandler`, right after `now` is read and **before** `BeginTransactionAsync`. Every date set on a create is new, so the rule always applies. A refusal runs no query, so the #341 contract cases with an unreachable placeholder database can prove it.
  - **Correction and currency change** (Q2, decided A): in `CorrectOpeningBalanceHandler` and `ChangeAccountCurrencyHandler`, after the account is loaded, in the orders below. The rule applies **only when the restated date differs from the stored `OpeningDate`**. A restated date equal to the stored one is never re-checked, so an account stored before this issue with a date beyond the limit keeps working (G1 Story 1, last scenario). A restated `null` date is never refused.
  - **Never** on rename or on a read (G1 Story 1, last scenario).
  - One helper states the rule for both handlers: `OpeningDateLimit.AllowsRestated(LocalDate? restated, LocalDate? stored, LocalDate today)`. It is true when `restated` is null, when `restated == stored`, or when `Allows(restated, today)` holds.
- **The warning** is `AccountDto.OpeningDateDaysAhead`. `AccountMapper.ToDto(Account account, AccountActivitySummary activity, LocalDate today)` computes it as `OpeningDateLimit.DaysAhead(account.OpeningDate, today)`. Every response that carries an account does this: list, read, create, rename, currency change and correction. `AccountQueries`, `RenameAccountHandler` and `ChangeAccountCurrencyHandler` therefore gain an `IClock` parameter. An account stored before this issue with a date beyond the limit shows its real day count; nothing caps it.
- **The refusal** is 400 `application/problem+json`:

  ```json
  { "status": 400, "title": "Bad Request", "traceId": "…", "code": "ledger.opening_date_too_far_ahead",
    "maxDaysAhead": 180, "detail": "The opening date can be at most 180 days in the future." }
  ```

  The endpoint gets the value from the `OpeningDateLimit` singleton (a DI parameter of the endpoint delegate), so the body always carries the configured value. `maxDaysAhead` is a new member next to `limit`. It is not `limit` reused, because the SPA reads `limit` only from a 409.

## API surface (additions to `/api/ledger`)

| Operation | Route | Policies | Body | Success | Refusals |
| --- | --- | --- | --- | --- | --- |
| `Ledger_CorrectOpeningBalance` | `PUT /api/ledger/accounts/{accountId}/opening-balance` | entitlement + `Ledger.Owner`; `LedgerOperationMetadata("opening_balance_correct")` | `CorrectOpeningBalanceRequest` | 200 `AccountDto` | 400 (`body_invalid`, `currency_invalid`, `amount_invalid`, `opening_date_invalid`, `opening_pair_invalid`, `currency_mismatch`, `opening_date_too_far_ahead` + `maxDaysAhead`, `opening_balance_unchanged`); 403; 404; 409 `account_has_transactions` |
| `Ledger_DeleteAccount` | `DELETE /api/ledger/accounts/{accountId}` | entitlement + `Ledger.Owner`; `LedgerOperationMetadata("delete")` | none (none is read) | **204**, no body | 403; 404 (missing, another space's, malformed, already deleted: identical body); 409 `account_has_transactions` |
| `Ledger_CreateAccount` (changed) | unchanged | unchanged | unchanged | 201, body gains `openingDateDaysAhead` | adds 400 `opening_date_too_far_ahead` + `maxDaysAhead` |
| `Ledger_ChangeAccountCurrency` (changed, Q2 A) | unchanged | unchanged | unchanged | 200, body gains `openingDateDaysAhead` | adds 400 `opening_date_too_far_ahead` + `maxDaysAhead`, only when the restated date differs from the stored one |
| `Ledger_ListAccounts`, `Ledger_GetAccount`, `Ledger_RenameAccount` | unchanged | unchanged | unchanged | body gains `openingDateDaysAhead` | unchanged |

- **Body reading and validation** follow #341 exactly: JSON content type with an absent or `utf-8` charset, 4 KiB, `LedgerJson.Options`, unknown members refused, `RespectRequiredConstructorParameters`. `AccountInput` gains:

  ```csharp
  /// The correction's shape checks, before any database access, in this order: the balance's own currency
  /// (currency_invalid), the amount range (amount_invalid), the date (opening_date_invalid), the pairing
  /// (opening_pair_invalid). The match with the account's currency needs the account and is the handler's.
  public static string? ReadCorrection(MoneyDto? openingBalance, string? openingDate, out Money? balance, out LocalDate? date);
  ```

- **Order in `CorrectOpeningBalanceHandler`** (one explicit transaction, the #341 write shape):
  1. The tenant precondition (`Forbidden`, no database access).
  2. `now`, then `today` (`LedgerToday`).
  3. `BeginTransactionAsync`.
  4. Load the account tracked by id through the tenant filter. `null` gives `NotFound`.
  5. Balance currency ≠ the account's currency gives `CurrencyMismatch` (400 `ledger.currency_mismatch`).
  6. `limit.AllowsRestated(date, account.OpeningDate, today)` false gives `OpeningDateTooFarAhead` (Q2 A: only a restated date that differs from the stored one is checked).
  7. `IAccountActivity.SummarizeAsync([id])`. `HoldsTransaction` gives `AccountHasTransactions` (409).
  8. `account.OpeningEquals(balance, date)` gives `OpeningBalanceUnchanged` (400), so every 2xx has exactly one audit record (G1 A5).
  9. `account.TryCorrectOpening(balance, date, holdsTransaction: false)`, then `SaveChangesAsync`.
  10. `AppendAsync(new AuditEntry(tenantId, AuditAction.LedgerAccountOpeningBalanceCorrect, null, account.Id), tx.GetDbTransaction(), ct)`.
  11. Commit, then 200 with `AccountMapper.ToDto(account, default, today)`.

  The race between a correction and a first transaction is EP-04's to serialize, exactly as #341 left it for the currency change (see "Carried to EP-04").
- **`ChangeAccountCurrencyHandler` gains the date rule** (Q2 A). It takes `IClock` (needed for the warning anyway) and the `OpeningDateLimit` singleton. Its #341 order becomes:
  1. precondition;
  2. `now` and `today`;
  3. transaction;
  4. load (`NotFound`);
  5. `currency_unchanged`;
  6. **new:** `limit.AllowsRestated(command.OpeningDate, account.OpeningDate, today)` false gives `OpeningDateTooFarAhead`;
  7. `IAccountActivity` (`currency_locked`);
  8. change, save, audit, commit.

  The endpoint maps the outcome to the same 400 body as create and correction (`code`, `maxDaysAhead`, `detail`). The `opening_date_too_far_ahead` code is already in the document's code enum, so the OpenAPI change for this operation is only the existing 400 response, which is already listed.
- **`Account` gains** (domain, pure):

  ```csharp
  /// True when the restated pair equals the stored one: (balance ?? zero in the account's currency, date) vs (OpeningBalanceMinor, OpeningDate).
  public bool OpeningEquals(Money? openingBalance, LocalDate? openingDate);
  /// False (and no change) when holdsTransaction; otherwise sets OpeningBalanceMinor and OpeningDate through the existing
  /// OpeningMinor(Currency, ...) check, which throws ArgumentException for a currency mismatch or a broken pair (programming errors).
  public bool TryCorrectOpening(Money? openingBalance, LocalDate? openingDate, bool holdsTransaction);
  ```

- **Commands and outcomes** (`Application/AccountCommands.cs`):
  - `internal sealed record CorrectOpeningBalance(Guid AccountId, Money? OpeningBalance, LocalDate? OpeningDate);`
  - `internal sealed record DeleteAccount(Guid AccountId);`
  - `LedgerOutcome` gains `OpeningDateTooFarAhead = 7`, `OpeningBalanceUnchanged = 8`, `AccountHasTransactions = 9` and `CurrencyMismatch = 10`.
  - The endpoint's `Refusal` maps them to 400 with `code` and `maxDaysAhead` and `detail`; 400 `code`; 409 `code`; and 400 `code`.
  - A delete success returns `AccountCommandResult(Succeeded, null, accountId)`, and the endpoint answers `TypedResults.NoContent()`.
- **Telemetry** (NFR-87 unchanged):
  - operations `opening_balance_correct` and `delete`;
  - reasons `opening_date_too_far`, `opening_balance_unchanged` and `has_transactions`. `CurrencyMismatch` reports `invalid`;
  - spans `Ledger.CorrectOpeningBalance` and `Ledger.DeleteAccount`;
  - `LedgerLog` is unchanged: a success logs `account_id`, and a refusal logs the bounded reason. No amount, date, day count or name goes into a log line, span or metric. The day count and the limit are not personal data, but they stay out of the metric set to keep it bounded.
- **Antiforgery:** the BFF's `ApiAntiforgeryMiddleware` treats every verb other than GET, HEAD, OPTIONS and TRACE as mutating, and YARP's `/api/**` route already forwards `DELETE` (#342 D1). Both new operations are therefore covered by construction. The OpenAPI transformer adds the `X-XSRF-TOKEN` parameter to every non-GET operation.

## The delete path (Story 3, Story 7; NFR-91, NFR-92)

**`DeleteAccountHandler.HandleAsync`**, with no isolation-level argument (READ COMMITTED):
1. The tenant precondition (`Forbidden`, no database access).
2. `await using var tx = await db.Database.BeginTransactionAsync(ct);`
3. **The space's book lock:** `var locked = await AccountBookLock.TakeAsync(db, ct);`
   - `0` gives `NotFound`: there is no book, so the space never held an account.
   - `> 1` throws `InvalidOperationException` with a fixed message (the unique index makes it impossible).
   - Deletes and creates in one space are serialized on the same row as #341's creates, and another space's row is never touched (tenant filter).
4. **Load** the account tracked by id through the tenant filter. `null` gives `NotFound`. A second delete of the same id waits at step 3, then lands here, so there is no second audit record.
5. **Delete first, under the row lock:** `db.Accounts.Remove(account); await db.SaveChangesAsync(ct);`
   - EF issues `DELETE … WHERE id = @id AND tenant_id = @tenant`, because `TenantId` is a concurrency token.
   - `TenantDbContext`'s `SaveChanges` guard checks the `Deleted` entry's tenant against the ambient one.
   - 0 rows gives `DbUpdateConcurrencyException`, which becomes the existing generic 404.
   - The `DELETE` holds the account row's lock until commit or rollback.
6. **Then the "no transactions" check, under that lock:** `activity.SummarizeAsync([account.Id], ct)`. `HoldsTransaction` returns `AccountHasTransactions` (409). Disposing `tx` rolls the delete back, so the account exists and no audit record is written.
7. `AppendAsync(new AuditEntry(tenantId, AuditAction.LedgerAccountDelete, null, account.Id), tx.GetDbTransaction(), ct);`
8. `CommitAsync`, then 204, the success log line and the metric.

**Why this shape:**
- **No `ExecuteDelete`.** The tracked `Remove` keeps every `SaveChanges` guard (`BulkStatementCallSiteRule` bans `ExecuteDelete` in Ledger; this stays).
- **One bulk-statement site.** The book lock moves out of `CreateAccountHandler.LockBookAsync` into `Application/AccountBookLock.cs`, `internal static class AccountBookLock { public static Task<int> TakeAsync(LedgerDbContext db, CancellationToken ct); }`. Its whole body is the existing `ExecuteUpdateAsync(s => s.SetProperty(b => b.LockVersion, b => b.LockVersion + 1), ct)`, with no `TenantId` expression (R-L8). `CreateAccountHandler` and `DeleteAccountHandler` both call it, so `BulkStatementCallSiteRule` keeps "exactly one `ExecuteUpdate` site" and only the expected site's name changes.
- **The check runs under the account's lock.** Step 5's `DELETE` takes the row lock before step 6 asks `IAccountActivity`. Once EP-04 adds its foreign key, a transaction insert cannot slip in between: its key-share lock on the account row conflicts with the delete's lock (see "Carried to EP-04").
- **Lock order:** the book row first, then an account row. No path takes them in the other order:
  - create: book, then insert;
  - delete: book, then account;
  - rename, currency change and correction: the account row only.

  So there is no deadlock cycle. EP-04 inherits the order.
- **The race with a concurrent create (the limit, NFR-92).** A create counts only while it holds the book lock (#341 D2), and a delete commits only while holding the same lock, so every count sees the space either before or after a whole delete. The space can never hold more than 2 accounts.
  - The number of creates that succeed depends on which transaction wins the lock. If every create runs before the delete, none succeeds. G1's "exactly 1 create succeeds" is therefore proven with a **delete that holds the lock first**: a test interceptor signals when the delete has taken the lock and holds its commit, and only then are the 16 creates released. After the commit exactly one create fits.
  - An **unordered** variant, 20 rounds, asserts the invariant: at most 2 accounts, successful creates in {0, 1}, refusals = 16 − successes, audit records = 1 + successes, no 5xx.
  - G5 maps NFR-92 to both. This is a test-design precision, not a scope change.
- **Hard delete** (G1 A7): the row leaves `ledger.accounts`. The `account_books` row stays, also at 0 accounts. There is no soft-delete column, archive or restore here (EP-12, EP-28). A deleted account lives on only in database backups, which the privacy notice (EP-13) covers.

**The ledger role's `DELETE` grant (Story 3 last scenario, NFR-91; owner: backend-dev in the migrator):**
- `ProvisionModuleRoleAsync` gains a parameter `IReadOnlyList<TableGrant> tableGrants`, with `private sealed record TableGrant(string Table, string Privilege)`.
  - Tenancy and Entitlements pass `[]`. Ledger keeps `LedgerTablePrivileges = ["SELECT", "INSERT", "UPDATE"]` on all tables and passes `LedgerTableGrants = [new TableGrant(LedgerModule.AccountsTable, "DELETE")]`.
  - Each grant is validated before any connection opens. The privilege must be a member of the existing allow-list. The table must match `\A[a-z][a-z0-9_]{0,62}\z` and must not be `__EFMigrationsHistory`. A failure throws `ArgumentException` naming the parameter, never the value.
  - Each table is quoted with `QuoteIdentifier`.
  - Each grant runs as `GRANT <privilege> ON <schema>.<table> TO <role>`, inside the **same transaction** as the schema-wide `REVOKE ALL` and `GRANT`, after them and before the history-table `REVOKE`. A re-run therefore converges to exactly "SELECT, INSERT, UPDATE everywhere plus DELETE on `accounts`". A table EP-04 adds later gets no `DELETE` unless it is listed.
- No EF migration of the ledger schema is needed. The grant is the migrator's role step, as in #341 (the `deploy/sql` scripts carry migrations only), and the stack's migrator image applies it at the next deploy.
- `decisya_ledger` still holds no `CREATE`, owns nothing and cannot `TRUNCATE`, so `DROP` and `ALTER` fail with 42501. It still holds exactly `INSERT` on `audit.audit_records`.
- **Changed role rule:** NFR-84's "select, insert and update" becomes NFR-91's "DELETE on the accounts table only". #341 foresaw `DELETE` with the first delete story (it named EP-04; EP-12#1's no-transaction case came first). No ADR changes: ADR-0005's one role per module schema and the "no DROP or ALTER" rule hold.

**Audit migration** `AddLedgerAccountCorrectDeleteActions` (Audit module; the ef-migration skill):
- It drops and re-adds `ck_audit_records_action` with **eight** codes, and `ck_audit_records_subject` with the **five** ledger codes. `ck_audit_records_feature_key` is unchanged. Existing rows satisfy both new checks.
- `AuditDbContext` builds both checks from the converter constants, as today.
- **Rollback header:** `Down` restores the six-code and three-code checks. It fails once any record of the two new actions exists. Roll forward; never delete or update audit records to make a rollback pass (ADR-0013). The migrator never runs `Down`.
- The main session runs both commands after backend-dev's model change:
  - CLI: `dotnet ef migrations add AddLedgerAccountCorrectDeleteActions --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output-dir Infrastructure/Migrations`, then `dotnet ef migrations script 20261121100000_AddAuditSubjectId AddLedgerAccountCorrectDeleteActions --idempotent --project src/Modules/Audit/Decisya.Modules.Audit --startup-project src/Decisya.Infrastructure.Migrator --context AuditDbContext --output deploy/sql/audit/<ts>_AddLedgerAccountCorrectDeleteActions.sql`.
  - VS 2026 (Package Manager Console, default project `Decisya.Modules.Audit`): `Add-Migration AddLedgerAccountCorrectDeleteActions -Context AuditDbContext -OutputDir Infrastructure/Migrations -StartupProject Decisya.Infrastructure.Migrator`, then `Script-Migration 20261121100000_AddAuditSubjectId AddLedgerAccountCorrectDeleteActions -Idempotent -Context AuditDbContext -StartupProject Decisya.Infrastructure.Migrator -Output deploy/sql/audit/<ts>_AddLedgerAccountCorrectDeleteActions.sql`.
  - The migrator order is unchanged: Ledger (migrate, role with the new grant), then Audit (migrate, append-only grants).

### Carried to EP-04 (hard requirements, for EP-04's G1 and G2)

1. The transactions table references `ledger.accounts` with a foreign key whose delete action is **`NO ACTION` or `RESTRICT`, never `CASCADE`**. With it, a transaction insert takes a key-share lock on the account row, which conflicts with the delete's lock. Either the delete wins and the insert fails on the key, or the insert wins and the delete's `DELETE` fails on the key. No transaction is ever left without its account (G1 Story 3, NFR-92).
2. `DeleteAccountHandler` maps a foreign-key violation (`SqlState 23503`) on that key to `AccountHasTransactions`. EP-04's transaction handler maps it on insert to `NotFound`.
3. Adding a transaction serializes with the correction and the currency change on the account row (#341 already carried this for the currency change). An `UPDATE` of non-key columns does not conflict with a key-share lock, so EP-04 must take a stronger lock on the account row when it inserts.
4. The lock order is the book row first, then an account row; never the reverse.
5. The real `IAccountActivity` reads committed transactions under READ COMMITTED inside the caller's transaction (the same context).

## Screen (`src/Decisya.Web`; Stories 4 to 6, 8; NFR-88, NFR-89, NFR-93)

### `src/api/ledger.ts` (fixed interface; frontend-dev may add private helpers)

```ts
export interface WireAccount { /* existing members */ readonly currencyLocked: boolean; readonly openingDateDaysAhead: number | null }
export interface WireCorrectOpeningBalanceRequest { readonly openingBalance: WireMoney | null; readonly openingDate: string | null }
export const WIRE_CORRECT_KEYS = ['openingBalance', 'openingDate'] as const;   // both required
export const OPENING_DATE_TOO_FAR_CODE = 'ledger.opening_date_too_far_ahead';
export const OPENING_BALANCE_UNCHANGED_CODE = 'ledger.opening_balance_unchanged';
export const HAS_TRANSACTIONS_CODE = 'ledger.account_has_transactions';

export interface Account { /* existing */ readonly holdsTransaction: boolean; readonly openingDateDaysAhead: number | null }

export type CreateResult = /* existing */ | { readonly kind: 'date-too-far'; readonly maxDaysAhead: number | null };
export type CorrectResult =
  | { readonly kind: 'corrected'; readonly account: Account }
  | { readonly kind: 'invalid' }                                          // 400, any other code
  | { readonly kind: 'date-too-far'; readonly maxDaysAhead: number | null } // 400 opening_date_too_far_ahead
  | { readonly kind: 'unchanged' }                                        // 400 opening_balance_unchanged
  | { readonly kind: 'has-transactions' }                                 // 409 account_has_transactions
  | { readonly kind: 'not-found' }                                        // 404
  | LedgerFailure;
export type DeleteResult =
  | { readonly kind: 'deleted' }                                          // 204
  | { readonly kind: 'has-transactions' }                                 // 409 account_has_transactions
  | { readonly kind: 'not-found' }                                        // 404
  | LedgerFailure;

export function correctOpeningBalance(
  accountId: string, opening: { readonly minor: bigint; readonly currency: string; readonly date: string } | null,
  deps?: LedgerDeps): Promise<CorrectResult>;
export function deleteAccount(accountId: string, deps?: LedgerDeps): Promise<DeleteResult>;
/** A 400 body: maxDaysAhead when the code is opening_date_too_far_ahead (null when unusable); 'other' otherwise. */
export function parseOpeningDateRefusal(body: unknown): { readonly maxDaysAhead: number | null } | 'other';
```

Rules, on top of #342 D3:
- `holdsTransaction` comes from the wire's `currencyLocked`, which must be a boolean.
- `openingDateDaysAhead` must be present and be `null` or a safe integer ≥ 1. Anything else fails the whole parse (fail closed).
- `correctOpeningBalance` always sends **both** members: `null` and `null` to clear, unlike create, which omits them. The request is `PUT` with `Content-Type: application/json`.
- `deleteAccount` sends `DELETE` with no body and no content type.
- Both refuse a non-canonical UUID without a request, and use fixed literal paths: `` `/api/ledger/accounts/${encodeURIComponent(id)}/opening-balance` `` and `` `/api/ledger/accounts/${encodeURIComponent(id)}` ``.
- Both use the 15 s timeout.
- Problem bodies: only `code`, plus `maxDaysAhead` on that one 400 and `limit` on the 409 limit, are ever read.

### Components and texts

- **`AccountList` item.** In reading order:
  - the h3 name;
  - currency and balance;
  - **the warning** when `openingDateDaysAhead` is a number, a `<p>` with `futureDateWarning(n)`, shown to owners and members. It is text, never colour alone;
  - then, for a known owner, "Rename" (unchanged);
  - then, for a known owner **and** `!holdsTransaction`:
    - "Correct opening balance", whose accessible name is `Correct opening balance of {name}`;
    - "Delete", whose accessible name is `Delete {name}`.
  - When `holdsTransaction`, there are no correct or delete controls, and the sentence `HAS_TRANSACTIONS_SENTENCE` shows for everyone.
  - With an unknown or failed role, there is no write control at all (#342 D6 rule, extended).
- **`CorrectOpeningBalanceForm`**, inline in the account item like `RenameAccountForm`. **One inline form is open at a time** across the list: opening a correction closes an open rename, and the other way round.
  - Fields: `New opening balance for {name}` (text, `inputMode="decimal"`) and `New opening date for {name}` (text, `inputMode="numeric"`), with the #342 hints. The currency is shown as plain text.
  - The fields are prefilled with `minorToMajorText(openingBalance.minor, exponent)` and `openingDate`; with no opening date, both are empty.
  - "Save opening balance" and "Cancel".
  - Focus goes to the balance field on open. Escape or Cancel closes the form with focus back on the correction button.
  - `validateCorrection` (in `form-model.ts`) reuses the amount and pairing rules of `validateCreate`. Both empty means "clear".
  - A double submit is blocked by the #342 in-flight guard with `aria-disabled`.
- **Delete confirmation:** a native `<dialog>` opened with `showModal()`. The rest of the page is inert while it is open, so focus stays inside it, with no package and no hand-written focus trap.
  - `aria-labelledby` points to an h2 `Delete {name}?`. `aria-describedby` points to the body text `DELETE_CONFIRM_BODY`.
  - Buttons "Delete account" (confirm) and "Cancel". **Initial focus is on "Cancel"**, the non-destructive choice.
  - Escape (the `cancel` event) or Cancel closes it with no request sent, and focus goes back to that account's "Delete" button, set explicitly.
  - Confirm sends exactly one request (in-flight guard, `aria-disabled`).
  - After any answer the dialog closes and focus is set explicitly. It never falls to the body: the button may be gone after the list reloads.
- **One polite status region** (`role="status"`, always in the DOM, emptied when a write starts) is new on the page. It announces two things:
  - the warning, once, after a successful create or correction whose response carries `openingDateDaysAhead`. Focus still goes where #342 sends it: the new account's h3 after a create, the correction button after a correction;
  - the deletion outcome `deletedText(name)`, while focus moves to the h2 "Your accounts" (`tabIndex={-1}`), which is the "named place" of G1 Story 6.

  The list item's warning is static text, not live, so nothing is announced twice. Refusals keep #342's `role="alert"` per region and never move focus. The one exception is the date-too-far refusal, which is a field error: it focuses the date field, sets `aria-invalid` and is tied by `aria-describedby`, the #342 field-error mechanism.

| Call | Answer | Behaviour | Text (constants in `messages.ts`) |
| --- | --- | --- | --- |
| create, correct | 400 `opening_date_too_far_ahead` | field error on the date field, focus to it, values kept | `openingDateTooFarText(maxDaysAhead)`: "The opening date can be at most {n} days in the future."; with `null`: "The opening date is too far in the future." |
| create | 400, any other code | unchanged from #342 | `CREATE_INVALID` |
| correct | 200 | form closed, list reloaded, focus to `Correct opening balance of {name}`, warning to the status region if any | – |
| correct | 400 other / unchanged | alert in the form, form stays open | "The opening balance could not be saved. Check the amount and the date, then try again." / "Nothing was changed: the opening balance and date are the same as before." |
| correct | 409 has transactions | form closed, list reloaded (the control is gone), page alert | "The opening balance cannot be changed because the account has transactions." |
| correct, delete | 404 | form or dialog closed, list reloaded, page alert, focus to the h2 "Your accounts" | `RENAME_NOT_FOUND` text: "That account was not found. The list has been reloaded." |
| correct, delete | 403 | alert, `onForbidden()`, role read again once | `WRITE_FORBIDDEN` (updated, below) |
| correct / delete | 5xx, other status, network, timeout | alert, list reloaded once | "The opening balance could not be saved. Please try again." / "The account could not be deleted. Please try again." |
| delete | 204 | dialog closed, list reloaded, focus to the h2 "Your accounts", status: `deletedText(name)` | "The account {name} was deleted." |
| delete | 409 has transactions | dialog closed, list reloaded, page alert, focus to that account's "Rename" button (it still exists) | "This account has transactions, so it cannot be deleted here." |
| correct, delete | 401 / 429 | as #342 | as #342 |

**Other new texts:**
- `futureDateWarning(n)`: "The opening date is 1 day in the future." for 1, otherwise "The opening date is {n} days in the future." (G1 decision 3).
- `HAS_TRANSACTIONS_SENTENCE`: "This account has transactions, so its opening balance cannot be corrected and it cannot be deleted here."
- `DELETE_CONFIRM_BODY`: "No transactions go with this account. Its opening balance and opening date are deleted with it. This cannot be undone." (G1 decision 4).

**Changed #342 texts:** `MEMBER_STATEMENT` becomes "Only the owner of this space can add, change or delete accounts.", and `WRITE_FORBIDDEN` becomes "Only the owner of this space can add, change or delete accounts. If you are the owner, reload the page and try again." The old texts named only adding and renaming. Note 1 for Marco.

**Import boundaries** (#342 D6, extended):
- The new components live in `src/accounts/`: `CorrectOpeningBalanceForm.tsx` and `DeleteAccountDialog.tsx`.
- They import nothing new beyond `../api/ledger`, `../money/*` and their own files.
- `src/accounts/**`, `src/api/ledger.ts` and `src/money/**` use **no browser clock**: no `Date`, no `Temporal`.
- They hold no date limit or day count as a number. The page shows only what the server returned.

### E2E

**Stubbed states** (`e2e/ledger-stubs.ts`, both browsers):
- the warning, with 1 day (singular) and 12 days, for owner and member;
- an account with `currencyLocked: true` (no correct or delete control, the sentence shown);
- the correction form: prefill, clear, field errors, a stubbed date refusal with `maxDaysAhead: 45` showing 45, unchanged, 404, 403, 409, 5xx and the double submit;
- the delete dialog: open, Escape, Cancel, confirm, the double confirm, 404, 409, 5xx and an aborted request;
- the member view (no new controls in the page or the tab order);
- a role failure (no controls);
- a browser clock moved with Playwright's `page.clock` (the page still shows the server's count);
- a 400 with another code on create (still the #342 fixed message).

The stub bodies stay typed with `satisfies WireAccount`, so the new member breaks the e2e typecheck until the stubs carry it.

**Axe:** `AuditedState` gains six `/accounts` states, each reached through stubs:
- `accounts-future-warning-owner`;
- `accounts-correct-open`;
- `accounts-correct-errors` (field errors and the date refusal);
- `accounts-delete-confirm-open`;
- `accounts-has-transactions-owner`;
- `accounts-two-member-warning`.

That makes thirteen states for the route. `audited-pages.test.ts` pins all of them, and no axe rule is disabled.

**The adaptive real-stack journey (#342 D9; Q1 decided A by Marco, 2026-12-07).** The journey deletes **only the accounts it created in the same run**. The names come from its own `createdNames` list, carry the run token and are checked by a pure `deletableNames(createdThisRun, listedNames)` that returns only their intersection.

| Path | #342 steps | Added by #393 | Effect on the space |
| --- | --- | --- | --- |
| `full` (used 0) | creates to the limit, real 409, rename, cancel | correct the journey JPY account to a date about 30 days ahead (computed by the test's own clock, test code only), observe the PUT body and 200, and assert the shown day count equals the response's `openingDateDaysAhead` and lies in 29..31 (exact boundaries are proved in stubs and in server tests with a fake clock); a cancelled correction; a cancelled delete; delete one journey account at "2 of 2", observe the DELETE with `X-XSRF-TOKEN` and 204, see "1 of 2" and the limit sentence gone; create again into the freed place (201); delete every journey account; assert the empty state again | **left empty**, so every later run takes `full` again |
| `topped-up` (used 1, Marco's account) | one create, real 409, rename, cancel | the rename now targets the **journey's own** account, so there is no restore of Marco's name; then the same correct, delete, freed-place and removal steps on journey accounts only | **left as found**: Marco's one account untouched, no journey account left |
| `at-limit` (used ≥ limit) | real 409, rename and restore of the first account, cancel | a cancelled correction and a cancelled delete on the first account (no write) | left as found |

- **Proof sets** (R-W16, extended). New facts: `correct-put-200`, `correct-listed`, `future-warning`, `correct-cancelled`, `delete-cancelled`, `delete-204`, `freed-place-used` and `journey-accounts-removed`.
  - `full` needs every fact except `rename-restored`.
  - `topped-up` needs every fact except `empty-state` and `rename-restored`.
  - `at-limit` needs every fact except `empty-state`, `create-request-exact`, `create-listed`, `correct-put-200`, `correct-listed`, `future-warning`, `delete-204`, `freed-place-used` and `journey-accounts-removed`.
- `expectedCreates` gains the freed-place create: `full` observes limit + 1 creates, and `topped-up` observes limit − used + 1.
- The storage, no-client-cache and isolation steps run **before** any deletion, while the canary names exist.
- CI still requires `full` (`GITHUB_ACTIONS=true`), and the path line is still reported.
- **What this does to #342's paths:**
  - `topped-up` no longer leaves a journey account behind, and no longer renames Marco's account.
  - `full` leaves the space empty, so a local stack that is empty now **stays** on `full`.
  - `at-limit` is unchanged apart from the two cancellations.
  - Marco's current local spaces probably hold journey accounts left by #342's `topped-up` runs (`Journey EUR <token>`, `Journey JPY <token>`). After this issue he can delete them by hand on the screen once. From then on local runs take `full` and leave the spaces empty. The journey never sweeps leftovers by name pattern (Q1 option C, not chosen).

## Contract and re-lock (api-contract; #342 D7)

- **`openapi/ledger.json`** (backend-dev; the file must deep-equal the generated document, R-L20):
  - The two new paths and operations:
    - `Ledger_CorrectOpeningBalance`: `200`, `400`, `403`, `404`, `409`, request body `CorrectOpeningBalanceRequest`;
    - `Ledger_DeleteAccount`: `204`, `403`, `404`, `409`, no request body.
    - Both carry `X-XSRF-TOKEN`, `bffSession` and `x-decisya-feature: ledger.transactions` from the existing transformers.
  - The schema `CorrectOpeningBalanceRequest`: `required` both, `additionalProperties: false`, and `openingBalance` as `oneOf` null or the `MoneyDto` reference.
  - `AccountDto` gains `openingDateDaysAhead` (`type: ["null", "integer"]`, `format: int32`, required).
  - `ProblemDetails.code.enum` gains the three codes, and `ProblemDetails` gains `maxDaysAhead` (`integer`, `int32`).
- **`LedgerOpenApi`** (backend-dev):
  - `ErrorCodes` gains the three codes.
  - `RequestBodies` gains `Ledger_CorrectOpeningBalance` → `CorrectOpeningBalanceRequest`.
  - `RequestsWithOpeningBalance`, `RequestSchemas` and `DateMembers` gain the new request.
  - An `AccountDto.openingDateDaysAhead` fix-up sets `Null | Integer` and drops the generator's string pattern, the `AccountUsageDto.limit` precedent.
  - `ProblemDetails` gains `maxDaysAhead`.
- **Re-lock (deliberate, recorded in the G4 evidence).**
  - Once `LedgerOpenApiContractTests` passes against the final `ledger.json`, the main session writes the new SHA-256 into `src/Decisya.Web/src/api/ledger-contract.lock.json` (computed over the file's UTF-8 bytes with LF line endings, D7), so `SpaLedgerClientLockTests` (dotnet lane) passes.
  - frontend-dev updates `src/api/ledger-contract.test.ts` (spa lane):
    - the key lists of `AccountDto` and of the new request;
    - the three codes in the enum;
    - the two operations with the statuses `ledger.ts` handles;
    - the hash equality.
- **#394 depends on this contract:** `PUT /api/ledger/accounts/{accountId}/opening-balance` with `CorrectOpeningBalanceRequest`, its codes and its 409. The orchestrator announces it to #394 at G7.

## Public surface (deliberate) and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| `POST /api/ledger/accounts` | **Behaviour change:** a date beyond the limit is now 400 `opening_date_too_far_ahead` | the #342 screen (handled here); Marco's test spaces (existing far dates stay, G1); no external caller exists |
| `PUT /api/ledger/accounts/{id}/currency` | **Behaviour change (Q2 A):** a restated date that differs from the stored one and lies beyond the limit is now 400 `opening_date_too_far_ahead` | no screen uses the route; no external caller exists |
| `AccountDto` on the wire | additive member `openingDateDaysAhead` | SPA client (re-locked here); EP-01#2 and EP-04 consumers later |
| `AccountDto` C# record, `AddLedgerModule` signature | **source-breaking** (new positional parameter; new required parameter) | callers in this solution only: `AccountMapper`, `Program.cs`, `LedgerHarness` and the test hosts (the test-engineer's G4 fix-up) |
| Two new operations, three codes, `maxDaysAhead` | additive | SPA, #394 |
| `AuditAction` 7 and 8, audit checks | additive; the migration widens two checks | the audit reader (later) |
| `decisya_ledger` | gains `DELETE` on `ledger.accounts` | G3 weighs it; NFR-91 |
| Configuration key `Ledger:OpeningDateMaxDaysAhead` | new, optional | the operator; a bad value stops the Api from starting |
| SPA texts `MEMBER_STATEMENT`, `WRITE_FORBIDDEN` | changed wording | #342 E2E assertions (updated here) |

Everything else stays internal: the handlers, `OpeningDateLimit`, `AccountBookLock`, `LedgerToday` and the options classes.

## Decisions

- **D1 The limit is an Api-owned setting, validated at start-up with `ValidateOnStart`, passed to Ledger as a value.**
  - Key `Ledger:OpeningDateMaxDaysAhead`, default 180, bounds 1 to 366, digits only.
  - Ledger reads no configuration, so R-L6 keeps proving that no configuration touches the account limit.
  - No ADR needed: no ADR governs configuration. Invariant 5 is followed (environment, not a secret), and the pattern is the existing `AdminMfaOptions` one.
- **D2 Today is the UTC date of the injected `IClock`, computed once in `LedgerToday`.** The limit rule is a pure domain type (`OpeningDateLimit`). The check is an application step. The day count is computed on every response, never stored. No ADR: it applies ADR-0006 and invariant 4.
- **D3 Correction as `PUT …/opening-balance` with a both-members request; deletion as `DELETE …/{id}` with 204.** Three new codes, and one stable code for "has transactions" on both. The 409 is used as for `currency_locked`. No ADR.
- **D4 Delete under the book lock, then the row deleted, then the transaction check under the row lock, with rollback on a positive check.** The book lock moves to one shared `ExecuteUpdate` site. There is no `ExecuteDelete`. EP-04 inherits five hard rules. No ADR: it extends #341 D2.
- **D5 `DELETE` on `ledger.accounts` only, through a per-table grant in the migrator's converging transaction.** No ADR: ADR-0005's least-privilege rule holds, and the change is the one #341 deferred.
- **D6 Two audit actions in the closed set. The `ledger.*` family rules of ADR-0013 amendment 1 cover them, and there is no count column.** No ADR or amendment: amendment 1 point 2 already makes a new action a reviewed change to the closed set, and points 3, 4 and 7 apply to the ledger family as a whole.
- **D7 Screen:**
  - the warning as list text plus one polite status announcement;
  - the correction as an inline form (one open at a time);
  - the deletion through a native modal `<dialog>` with focus on Cancel;
  - the deletion outcome as focus on "Your accounts" plus a status message;
  - no browser clock and no limit in the SPA.

  No ADR.
- **D8 The E2E journey deletes only what it created in the same run.** Marco's decision Q1 A (2026-12-07). It amends his #342 decision (D) only where (D) said the journey never deletes. No ADR.
- **D9 The date limit applies to every write that restates the opening date (correction and currency change) when the restated date differs from the stored one. A create always applies it.** Marco's decision Q2 A (2026-12-07). It closes the API-only path past the limit through `PUT …/currency` and keeps G1 Story 1's last scenario. It refines G1's line "never on rename, currency change or read": the currency change is now checked for a new date only. No ADR.
- **Hard delete and the EP-12#1 narrowing: no ADR.**
  - The hard delete is G1 A7 and EP-12#1's own wording ("removed from the live database"). The grace-period restore and the soft-delete design belong to EP-12 and EP-28, which need their own design and, very likely, an ADR when they arrive.
  - The narrowing (deleting the last account when it has no transaction) is a product-scope decision by Marco (G1 decision 5), to be told to Greenlight in D-024. It changes no ADR and no `CLAUDE.md` invariant.
  - ADR-0025's sensitive operation "account deletion" is the closing of one's Decisya account (BL-C30, EP-12#3), not a ledger account. EP-12#1 says so itself.

## Architecture-test rules to add

Owner: G5 test-engineer unless noted. Every new custom rule has a red fixture and a green one, proven red first (#341 practice). "G4 fix-up" means the test-engineer adjusts an existing list in the G4 order, before the build check.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-393-1 | `BulkStatementCallSiteRule.LedgerLockSite` becomes `Decisya.Modules.Ledger.Application.AccountBookLock.TakeAsync`: exactly one `ExecuteUpdate(Async)` site, still **no** `ExecuteDelete(Async)`. The existing red fixtures stay red (G4 fix-up) | Ledger | `BulkStatementCallSiteRuleTests` |
| R-393-2 | `ExplicitTransactionRule.AllowedTypes` gains `CorrectOpeningBalanceHandler` and `DeleteAccountHandler`; the isolation-level ban of R-L3 covers them (G4 fix-up) | Ledger | `AuditRuleTests` / `ModuleBoundaryTests` |
| R-393-3 | **Server decides today.** In Ledger: `IClock` is referenced only by `Application` types (handlers, `AccountQueries`) and never by `Domain` or `Endpoints`; no type references `DateTimeZone`, `DateTimeZoneProviders`, `IDateTimeZoneProvider`, `ZonedDateTime`, `SystemClock` or `TimeZoneInfo`. Source scan of `src/Modules/Ledger/**/*.cs`: `InUtc(` appears exactly once, in `Application/LedgerToday.cs`; `GetCurrentInstant(` appears only under `Application/`. Red fixtures: an endpoint that takes `IClock`; a second `InUtc` | Ledger | `LedgerModuleBoundaryTests` |
| R-393-4 | **The setting is the Api's.** R-L6 and R-L7 stay as they are (Ledger: no configuration, options, environment or `IEntitlementService`). By reflection, `OpeningDateLimit.DefaultDays == 180`, `MinDays == 1`, `MaxDays == 366`, and the three `LedgerModule` constants equal them. Source scan: the key string `Ledger:OpeningDateMaxDaysAhead` appears under `src/` only in `src/Decisya.Api/Configuration/LedgerOpeningDateOptions.cs`. No `*Request` type in Ledger.Contracts has a member whose name contains `today`, `clock`, `zone` or `maxDays` | Ledger, Api | `LedgerModuleBoundaryTests`, `ApiBoundaryTests` |
| R-393-5 | Endpoint metadata (R-L13 extended): `Ledger_CorrectOpeningBalance` (PUT) and `Ledger_DeleteAccount` (DELETE) carry `Entitlement:ledger.transactions` and `Ledger.Owner` and a `LedgerOperationMetadata`; "every non-GET" now includes DELETE | Api | `LedgerEndpointMetadataTests` |
| R-393-6 | Public surface (R-L9 extended): Ledger.Contracts exports exactly the #341 DTOs plus `CorrectOpeningBalanceRequest` and `LedgerErrorCodes` (13 constants); `AccountDto`'s members in order end with `OpeningDateDaysAhead`; `LedgerModule`'s public members are exactly `TelemetryName`, `Schema`, `DatabaseRole`, `OwnerPolicy`, `AccountsTable`, the three `OpeningDateMaxDaysAhead*` constants, `AddLedgerModule(IServiceCollection, string, Func<IServiceProvider, int>)` and `MapLedgerEndpoints` (G4 fix-up for the existing list) | Ledger | `LedgerModuleBoundaryTests` |
| R-393-7 | DI (R-L12 extended): the two new handlers are Scoped; `OpeningDateLimit` is a Singleton built by a factory and depends on nothing scoped; `ValidateScopes` and `ValidateOnBuild` pass with the real Api host | Ledger, Api | `LedgerRegistrationTests` |
| R-393-8 | Domain types (R-L10 extended to `OpeningDateLimit` and the new `Account` members): no `DateTime`, `DateTimeOffset`, `TimeZoneInfo`, `double` or `float` | Ledger | `LedgerModuleBoundaryTests` |
| R-393-9 | Role privileges (R-L17 changed, Testcontainers, as `decisya_ledger`): `DELETE` on `ledger.accounts` **succeeds**; `DELETE` on `ledger.account_books` and `TRUNCATE` on `ledger.accounts` fail with 42501; `DELETE`, `UPDATE` and `TRUNCATE` on `audit.audit_records` fail; `CREATE`, `ALTER` and `DROP` fail; nothing on `__EFMigrationsHistory`; the privileges read from `information_schema.role_table_grants` are exactly `SELECT, INSERT, UPDATE` on each ledger table plus `DELETE` on `accounts`, before and after a second `RunAsync`. `TableGrant` validation: a privilege outside the allow-list, a table name with a quote or upper case, and `__EFMigrationsHistory` each throw before any connection | migrator | `MigrationRunnerIntegrationTests`, `MigrationRunnerTests` |
| R-393-10 | Audit (R-L18 extended): the model's `ck_audit_records_action` lists 8 codes and `ck_audit_records_subject` the 5 ledger codes; the writer's shape and ambient matrix covers all 8 actions; `HasPendingModelChanges()` is false for `AuditDbContext`; R-L21's family scan covers the two new values unchanged | Audit | `AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` |
| R-393-11 | Contract (R-L20, R-W8): the generated `ledger` document deep-equals `openapi/ledger.json`; the SPA lock equals its hash | ContractTests | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| R-W17 | **No browser clock** (frontend-dev): an ESLint `no-restricted-globals` entry for `Date` and `Temporal` in `src/accounts/**`, `src/api/ledger.ts` and `src/money/**` (non-test); a Vitest belt finds no `Date`, `Temporal`, `getTime`, `toISOString` or `Date.now` in those files and confirms `eslint.config.js` still names the rule | `eslint.config.js`, `src/accounts/accounts-boundary.test.ts` | frontend-dev |
| R-W18 | **No limit or day count in the source** (R-W11 extended): in non-test `src/accounts/**` and `src/api/ledger.ts`, no numeric literal other than `0` and `1` on a line that mentions `day` (case-insensitive); `messages.ts` builds `futureDateWarning` and `openingDateTooFarText` only from their argument | `src/accounts/accounts-boundary.test.ts` | frontend-dev |
| R-W19 | Parsers and calls (R-W9 extended): `openingDateDaysAhead` must be `null` or a safe integer ≥ 1 (0, -1, 1.5, `"3"` and a missing member fail the list); `currencyLocked` must be a boolean; `parseOpeningDateRefusal` reads only `code` and `maxDaysAhead`; `correctOpeningBalance` sends both members (nulls to clear) with the JSON content type; `deleteAccount` sends `DELETE` with no body; every status of the table above maps; a non-UUID id sends nothing | `src/api/ledger.test.ts` | frontend-dev |
| R-W20 | Form model: `validateCorrection` covers every field error, the pairing, both empty (clear) and the exponent rule; no date-limit check in the client | `src/accounts/form-model.test.ts` | frontend-dev |
| R-W21 | Audited pages: the six new `/accounts` states (R-W14 extended) | `src/audited-pages.test.ts` | frontend-dev |
| R-W22 | Journey (R-W16 extended): the new facts and the three sets above; `expectedCreates` with the freed-place create; `deletableNames` returns only names created in this run (a listed name of another run or of Marco is never returned) | `src/accounts-journey.test.ts` | frontend-dev |
| R-W10/R-W7 | The import boundaries cover the two new components; the contract drift lists and the lock hash are updated (above) | `src/accounts/accounts-boundary.test.ts`, `src/api/ledger-contract.test.ts` | frontend-dev |

**G5 behaviour tests** (Stories 1 to 8, NFR-90 to NFR-93), besides the rules:
- **Date rule** (`Decisya.Modules.Ledger.Tests`, `FakeClock`): days 0, 1, the limit and limit + 1; midnight UTC on both sides; the G1 tables; past dates. A client `Date` header and a far-off browser clock change nothing (Api host). With the limit set to 30 through configuration on the real Api host, day 30 is accepted and day 31 refused, and the problem body carries 30. The default is 180. Bad settings (empty, whitespace, `abc`, `12.5`, `0`, `-5`, `367`, `100000`) each make the Api host fail to start, with no request served and a captured log line that names the key and not the value. 1 and 366 both start.
- **Restated dates (D9, Q2 A)**, `AllowsRestated` unit cases and real-host cases:
  - a currency change or a correction that keeps a stored date beyond the limit succeeds, and the date is unchanged;
  - a currency change that restates a new date beyond the limit is refused with the 400 body, the account is unchanged and no audit record is written;
  - a restated `null` date is never refused;
  - a create always applies the rule.
- **Correction:** every row of G1 Story 2, including the "has transactions" refusal through a fake `IAccountActivity` (A6). Unchanged and clear. Member 403 and 404 for another space's id on the real host.
- **Delete:**
  - Story 3: the freed place; the race (ordered and unordered variants, 20 rounds, real host for one round, no 5xx);
  - the "has transactions" path, proven with a fake `IAccountActivity` that answers true **after** the row is deleted: the account still exists and there is no audit record;
  - a repeated delete gives 404 with one audit record;
  - the book lock: `lock_version` of the other space is unchanged.
- **Isolation (NFR-91):** both tenants × correct and delete on the real host. At model level, a stub entity with tenant B's id under tenant A affects no row. A stub with B's tenant throws the tenant guard.
- **Fault matrix (NFR-91, NFR-83):** an audit append that fails leaves the correction undone and the account present. A `SaveChanges` failure leaves no record. Every refusal leaves no record. The canaries (name, amount, date) appear in no audit column, log, span or metric.
- **Antiforgery** through `Decisya.Bff.Tests`: one `PUT …/opening-balance` and one `DELETE …/{id}` without the header are refused with 403.
- **E2E:** the stubbed states, the six axe states and the keyboard-only path (G1 Story 8) in both browsers. The journey path line of the binding run reads `full` in both browsers.

## G4 split and interfaces

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | <ul><li>Ledger Contracts.</li><li>Domain: `OpeningDateLimit`, the `Account` members.</li><li>Application: `LedgerToday`, `AccountBookLock`, the two handlers, the changed handlers, queries and mapper, commands, outcomes, telemetry.</li><li>Endpoints and `AccountInput`; `LedgerModule`; `LedgerDbContext` (constant only).</li><li>Audit contract, converter, writer and `AuditDbContext` checks.</li><li>Migrator `TableGrant`.</li><li>`src/Decisya.Api/Configuration/LedgerOpeningDateOptions.cs` and `OpenApi/LedgerOpenApi.cs`.</li><li>`openapi/ledger.json` written from this note.</li></ul> |
| 2 | identity-dev (or backend-dev, see Ownership) | `Program.cs`: the two lines of "The setting" |
| 3 | main session | <ul><li>`dotnet ef migrations add` and the idempotent script for the Audit migration (commands above).</li><li>Build, then the contract test; then the re-lock of `ledger-contract.lock.json`.</li><li>No csproj change expected.</li></ul> |
| 4 | test-engineer (G4 fix-up) | <ul><li>`AddLedgerModule` call sites (`LedgerHarness`, Api test factories).</li><li>The `AccountDto` constructor call sites.</li><li>The R-393-1, R-393-2 and R-393-6 lists, so the build check and the fast suite are green.</li></ul> |
| 5 | frontend-dev | <ul><li>`src/api/ledger.ts`, `src/accounts/**` (the two new components, list, page, form model, messages), `eslint.config.js` (R-W17), the Vitest rules R-W17 to R-W22, `ledger-contract.test.ts`.</li><li>The e2e stubs, specs, journey module and `audited-pages` changes.</li><li>The main session runs `npm run typecheck`, `lint`, `test` and `build` in `src/Decisya.Web`.</li></ul> |
| 6 | Marco | The E2E run. The binding run is CI's `e2e` job, whose journey path is `full` in both browsers. Locally, delete the leftover journey accounts once by hand (D8) |
| G5 | test-engineer | R-393-1 to R-393-11 and the behaviour tests |
| — | platform-dev, devops | **Nothing** (no AppHost, stack, CI or deploy-test change; the idempotent script is generated by the main session) |

**Fixed interface:**
- routes, operationIds, the request record, the `AccountDto` member and the three codes and `maxDaysAhead` above;
- the configuration key, its default and its bounds;
- the audit codes `ledger.account.opening_balance_correct` and `ledger.account.delete` with enum values 7 and 8;
- the migration name;
- `TableGrant` and `LedgerModule.AccountsTable`;
- `AccountBookLock.TakeAsync` as the one bulk site;
- the SPA types and functions, the texts, the six axe state names and the journey facts.

**Stop-and-report points for G4:**
- If a `ValidateOnStart` failure does not produce a log line through the configured JSON logger on the pinned host, stop and report. Do not add a `try`/`catch` around `app.Run()` or a bootstrap logger without G2.
- If the generator cannot be brought to `["null", "integer"]` for `openingDateDaysAhead`, or emits the DELETE 204 differently from this note, stop and report. Never hand-edit `ledger.json` away from the generated document.
- If EF's tracked delete under `TenantDbContext` does not issue `tenant_id` in the `WHERE` clause, or the guard rejects a legitimate `Deleted` entry, stop and report.
- If the native `<dialog>` with `showModal()` cannot reach zero axe violations, or does not keep focus inside it in either browser, stop and report. Add no dialog or focus-trap package.

## Decisions by Marco

**Marco, 2026-12-07: "Q1 A, Q2 A".** No question is open.

### Q1. The real-stack E2E journey may delete the accounts it created in the same run – decided: A

Applied as D8 and in the "E2E" section. Marco's #342 decision (D) said the journey "never deletes, resets or works around data". This decision changes (D) only in that point.
- **A (chosen):** the journey deletes only accounts it created in the same run (its own `createdNames`, with the run token) and proves the real correction, deletion and freed place in the browser. `full` leaves the space empty, and `topped-up` leaves it as found (it renames its own account, not Marco's). Risks accepted with it:
  - a run that fails between a create and its delete leaves a journey account, as today;
  - Marco's own accounts are never deleted, but the journey writes more in his spaces during a local run (creates, corrections and deletes of its own accounts);
  - the leftovers of earlier #342 runs stay until Marco deletes them once by hand.

Alternatives considered:
- **B:** keep #342's rule: no deletion in the journey. Correction and deletion would be proven in the browser on stubs only, and on the real stack only through Api tests. Risks: no browser run would prove the real `DELETE` with antiforgery, the 204 or the freed place; the local spaces would stay used, so local runs would stay on `at-limit`.
- **C:** A, plus a sweep that deletes any listed account whose name matches the journey pattern (`Journey EUR|JPY <8 hex>`). Risk: the journey would delete data it did not create in that run, including an account of Marco's that happens to match the pattern.

### Q2. The date limit on a currency change, and on a correction that keeps a stored date – decided: A

Applied as D9, in "Where it is checked", and in the orders of `CorrectOpeningBalanceHandler` and `ChangeAccountCurrencyHandler`. G1 checked the limit on create and correction only, "never on rename, currency change or read". But `PUT …/currency` restates the opening date too, so as written an owner could set a date beyond the limit through the API (no screen uses that route).
- **A (chosen):** one rule for every write that restates the date (correction and currency change): the limit applies when the restated date **differs from the stored one**. Every G1 scenario still holds:
  - a legacy far date that is kept passes on a currency change;
  - a new far date is refused on both writes.

  A correction that changes only the balance of a legacy far-dated account also passes. Risk: none known, beyond one more refusal on the currency change (the 400 code already exists).

Alternatives considered:
- **B:** G1 as written: the correction always checks, and the currency change never does. Risk: an API-only path past the limit for the owner's own data. Low impact, because the limit is a typo guard, not a security control.
- **C:** the currency change always checks too. Risk: a currency change on an account with a legacy far date would be refused until the owner also moves the date, which contradicts G1 Story 1's last scenario.

## Notes for Marco (no answer needed to proceed)

1. **Texts added or changed by G2** (fixed English constants; say if you want other wording):
   - the refusal fallback "The opening date is too far in the future." (used only when the server's number is unusable, as #342's limit fallback);
   - the has-transactions sentence and refusals;
   - the delete confirmation body;
   - "The account {name} was deleted.";
   - the correction messages;
   - the member statement and the write-403 text now say "add, change or delete accounts".
2. **Upper bound 366.** If you later want a wider window, raising `MaxDays` is a one-line code change plus its test. It is not a configuration matter, so an operator mistake can never set an absurd value.
3. **The setting is not set anywhere** (AppHost, stack, `appsettings`), so every environment runs on 180 until the operator sets `Ledger__OpeningDateMaxDaysAhead`.
4. **D9 refines a G1 line.** G1's sentence "never on rename, currency change or read" (its "Who needs this" section) reads after your Q2 A decision as "never on rename or read; on a currency change or correction only for a restated date that differs from the stored one". G5 maps Story 1 and Story 2 to D9. The orchestrator may want the product owner to record it in the G1 file; this note does not edit it.
5. **NFR-92's "exactly 1 create succeeds"** is proven with the delete holding the lock first. The unordered race proves the "never more than 2" invariant (see "The delete path").

## Notes for G3

- **New attack surface:**
  - two owner-only writes, one of them the first `DELETE` verb on `/api`, behind the existing antiforgery, policy and tenant filter;
  - one new configuration key, read only from the host environment at start-up, never from a request; a bad value stops the host and the error names the key only;
  - rate whether the operator-only setting needs a stack guard; this note says no, because any value in bounds is acceptable.
- **BOLA:**
  - another space's id gives the generic 404 on both routes;
  - the delete goes through the tenant filter, the `SaveChanges` tenant guard on `Deleted` entries and the `tenant_id` concurrency token in the `WHERE` clause;
  - a member gets 403 before any query.
- **Least privilege:** `decisya_ledger` gains `DELETE` on `ledger.accounts` only (per-table, converging). A SQL injection or a bug in Ledger can now delete accounts of any tenant through raw SQL. Raw SQL stays banned by `CrossTenantQueryRule` and `RawAdoNetRule`, which are the containing controls. Nothing detects such a deletion except the absence of a matching audit record; the audit-forgery detection job in #243 (R-L-FORGE) could cover it.
- **The EP-12#1 narrowing (G1 decision 5):** deleting the last account with no transaction is a normal owner write, with no step-up. Under R-CLOUD (a compromised synced passkey, ADR-0025), an attacker can delete accounts that hold only a name, a currency and an opening balance. That is irreversible here, with no grace period. Weigh it against EP-12's strict default, which still applies to accounts with transactions.
- **R-L-LOCK widened:** deletes now take the space's book lock too. A stuck delete blocks creates and deletes for that one space until Npgsql's command timeout. The `lock_timeout` follow-up in #243 covers both.
- **Audit:** two new actions under the ledger family's ambient rule (`None` refused). The deletion record keeps no name, amount or date, and its subject id points at nothing afterwards.
- **Device and screen:** no new storage or cookie; the dialog renders the name as text; the day count and the limit are the only server values shown (NFR-89 widened).
- **EP-04 inheritance:** the foreign key with `NO ACTION`, the 23503 mapping, the row-lock serialization of a transaction insert with the correction and the currency change, and the lock order. G3 may want these on EP-04's threat model as carried items.

## Out of scope

- Everything G1 lists:
  - a currency-change screen;
  - deleting an account with transactions and the fate of its transactions;
  - the wipe and the closing of one's Decisya account;
  - #394's new-balance flow;
  - restore, undo, grace period, archive or soft delete;
  - a lower bound for past dates;
  - a time zone on the profile or the space (to #243 at G7);
  - any way for a plan or a request to change the limit;
  - the account limit, onboarding, Pro and household roles;
  - AI.
- A count column on audit records (EP-12), an audit reader, and an index on `(tenant_id, subject_id)` (the reader's issue).
- The EP-04 foreign key and the transaction-insert lock (carried, above).
- A sweep of earlier journey leftovers (Q1 option C, not chosen), a dev-only reset path, and any CI, workflow, AppHost or stack change.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #393 -->
