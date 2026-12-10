# Architecture note – person id type, identity link and caller resolution (issue #401, ADR-0028 part 1 of 2)

## Context

Issue #401 is the "I-1a" outline of [`334-person-id.md`](334-person-id.md). The design is decided in **[ADR-0028](../adr/0028-pseudonymous-internal-person-id.md)** (Accepted, Marco 2026-12-08). This note turns the outline into the concrete G4 plan: files and projects per lane, exact signatures, the migration and grant step, composition, telemetry, failure behaviour and the rule tests. It is the full form, never N/A: the issue adds a module, changes the caller every request carries and adds a write on the authentication path (architect addendum: a tenancy or data-flow change always gets the full note).

- Requirements: [`docs/requirements/401-person-id-link.md`](../requirements/401-person-id-link.md) (G1 PASS, Stories 1 to 8, NFR-97); NFR-94 to NFR-97 in [`nfr.md`](../requirements/nfr.md).
- Threat model of the decision: [`docs/security/threat-models/334-person-id.md`](../security/threat-models/334-person-id.md). Its SHOULDs S334-01 and S334-03 are acceptance inputs here; both are **adopted** (see "Decisions").
- Builds on: ADR-0028 decisions 1 to 4 and 6; ADR-0026 (IdentityOps owns the link); ADR-0012 point 6 (a scope passed into a Contracts call; extended to one write by ADR-0028 decision 4); ADR-0013 (audit grants unchanged); ADR-0005 (modules and Contracts); ADR-0001 (tenancy).
- Current state, read on 2026-12-09:
  - `CallerContextMiddleware` resolves the tenant and calls `RequestCaller.Set(resolution, userId, isPlatformAdmin, hasMfaLevel)` before routing; `UseExceptionHandler` runs before it, so an exception there becomes the generic 500.
  - `ICurrentCaller` has `UserId` and the default member `IsPlatformAdmin`. Test doubles and architecture fixtures implement it in six test files.
  - The Api has no `ConfigureHttpJsonOptions` call. Two endpoint groups own serializer options: `AdminJson.Options` (Admin) and **`LedgerJson.Options`** (Ledger, added by #341 after the #334 note was written). Both are read through `HttpRequest.ReadFromJsonAsync(…, options)`.
  - `MigrationRunner` provisions one role per module through `ProvisionModuleRoleAsync` (privilege list plus `TableGrant`s), then the audit append-only step, which revokes from every module role listed in `moduleRoles`.
  - `ApiTestFactory` and five other test hosts run the Api with a placeholder database host (`db.invalid`). Today an authenticated request that touches no module database (for example `GET /api/whoami`) succeeds on them. After #401 every authenticated tenant or admin request reads `identity_ops`, so those hosts need a resolver double (see "Test hosts").

## C4 excerpt (after #401; the interim state until #402)

```mermaid
flowchart LR
  U(["Browser<br/>(cookie only)"])
  subgraph stack["Decisya stack"]
    BFF["Decisya.Bff<br/>(unchanged)"]
    subgraph API["Decisya.Api"]
      CC["Authentication: CallerContextMiddleware<br/>1 identity and tenant claim (as today)<br/>2 claim equal to the platform scope: generic 403<br/>3 scope: claim tenant, or platform scope for an admin<br/>4 IPersonResolver.ResolveOrProvisionAsync<br/>5 RequestCaller.Set(resolution, userId, person, ...)<br/>6 log enrichment (unchanged: hash of the identity id)"]
      RS["Authentication: ReservedScopes<br/>(the reserved tenant ids handed to Tenancy)"]
      JSON["HTTP JSON options<br/>NEW PersonIdRefusingJsonConverter"]
      IDO["NEW Modules.IdentityOps<br/>PersonResolver (own context, passed scope)<br/>identity_links"]
      TEN["Modules.Tenancy<br/>membership gate refuses a reserved tenant id (S334-01)"]
      ADM["Modules.Admin: AdminJson.Options + refusing converter"]
      LED["Modules.Ledger: LedgerJson.Options + refusing converter"]
    end
    MIG["Decisya.Infrastructure.Migrator<br/>+ IdentityOps migration and role"]
    PG[("Postgres<br/>NEW schema identity_ops, table identity_links<br/>role decisya_identity_ops: SELECT, INSERT")]
  end
  U -- cookie --> BFF -- "Bearer (sub, tenant_id)" --> CC
  CC -- "IdentityOps.Contracts: IPersonResolver(scope, IdentitySubject)" --> IDO
  RS -. "IdentityOpsScopes.Platform" .-> TEN
  CC --> TEN
  IDO -- "ConnectionStrings:identity_ops (pool 20, command 5 s, connect 5 s)" --> PG
  MIG -- "ConnectionStrings:decisya (owner)" --> PG
```

The C4 container view is unchanged: one Api process, one database. The component view gains IdentityOps and one Contracts edge from `Decisya.Api.Authentication`.

Request flow (the parts #401 adds are steps 2, 4 and the two failure exits):

```mermaid
sequenceDiagram
  participant C as CallerContextMiddleware
  participant R as PersonResolver (IdentityOps)
  participant L as identity_ops.identity_links
  participant H as UseExceptionHandler
  C->>C: identity and tenant claim valid (as today)
  alt claim tenant equals IdentityOpsScopes.Platform
    C-->>C: log 2003 (fixed text), generic 403, no resolver call
  else tenant caller, or platform admin (scope = platform)
    C->>R: ResolveOrProvisionAsync(scope, subject)
    R->>L: select person_id where identity_id = subject (tenant filter = scope)
    alt found
      L-->>R: P (Resolved)
    else none
      R->>L: insert (scope tenant, PersonId.New(), subject, now, now)
      alt 23505 on ux_identity_links_identity
        R->>L: re-read once under the same scope
        Note over R,L: found: Resolved (winner's P). None: Refused, counter + fixed warning
      end
    end
    alt database failure
      R--xH: exception propagates (counted tagless): generic 500, no handler ran
    end
    R-->>C: Resolved, Provisioned or Refused
    C->>C: Refused: generic 403. Otherwise RequestCaller.Set(..., P, ...) once
  else tenant-less caller that is not an admin
    C->>C: no lookup; Set(..., person: null, ...); PersonId throws
  end
```

## Projects, files and lanes

| Path | Kind | G4/G5 owner |
| --- | --- | --- |
| `src/Modules/IdentityOps/Decisya.Modules.IdentityOps.Contracts/` (5 public types below) | new (module-scaffold phase 1) | backend-dev (after the scaffold) |
| `src/Modules/IdentityOps/Decisya.Modules.IdentityOps/` (`IdentityOpsModule.cs`, `Domain/IdentityLink.cs`, `Application/PersonResolver.cs`, `Application/IdentityOpsTelemetry.cs`, `Application/IdentityOpsLog.cs`, `Application/UniqueViolation.cs`, `Infrastructure/IdentityOpsDbContext.cs`, `Infrastructure/IdentityOpsDbContextOptions.cs`, `Infrastructure/IdentityOpsConnection.cs`, `Infrastructure/ResolverScope.cs`, `Infrastructure/IdentityOpsDesignTimeDbContextFactory.cs`, `Infrastructure/Migrations/*_AddIdentityLinks.*`) | new (module-scaffold phases 1 and 2) | backend-dev; the `dotnet ef` CLI steps by the main session (ef-migration skill: agents have no `dotnet ef`) |
| `src/Decisya.SharedKernel/Identity/` (`PersonId.cs`, `PersonIdFormatException.cs`, `PersonIdJsonConverter.cs`, `PersonIdRefusingJsonConverter.cs`) and `src/Decisya.SharedKernel/Tenancy/ICurrentCaller.cs` | new / changed | backend-dev |
| `src/Decisya.Infrastructure.Persistence/PersonIdValueConverter.cs` | new | backend-dev |
| `src/Modules/Admin/Decisya.Modules.Admin/Endpoints/AdminJson.cs`, `src/Modules/Ledger/Decisya.Modules.Ledger/Endpoints/LedgerJson.cs` | changed (one converter each) | backend-dev |
| `src/Modules/Tenancy/Decisya.Modules.Tenancy/` (`TenancyModule.cs`, `Application/TenantMembershipGate.cs`, `Application/TenantMembershipGateLog.cs`, new `Application/ReservedTenantIds.cs`) | changed (S334-01) | backend-dev |
| `src/Decisya.Infrastructure.Migrator/MigrationRunner.cs`, `Program.cs` | changed | backend-dev |
| `src/Decisya.Api/Messaging/EnvelopeTenantMiddleware.cs` (one call: `person: null`) | changed | backend-dev |
| `src/Decisya.Api/Authentication/` (`CallerContextMiddleware.cs`, `CallerContextMiddlewareLog.cs`, `RequestCaller.cs`, new `ReservedScopes.cs`) and `src/Decisya.Api/Program.cs` | changed / new | identity-dev |
| `src/Decisya.AppHost/AppHost.cs` | changed | platform-dev |
| `deploy/compose/docker-compose.stack.yaml`, `deploy/compose/stackctl.py`, `deploy/compose/stackguards.py` (both `.py` review-required), `deploy/tests/**`, `deploy/sql/identity_ops/<timestamp>.sql`, `.github/workflows/ci.yml` (integration loop), `docs/runbooks/deployable-stack.md` (rotation row) | changed / new | devops (the SQL script is generated by the main session's `dotnet ef migrations script`) |
| Three new `*.csproj` (Contracts, module, `tests/Modules/Decisya.Modules.IdentityOps.Tests`, all from `scaffold.py`), `decisya.slnx`, ProjectReferences (Api and Migrator to the module; `Decisya.ArchitectureTests` to the module and its Contracts; `Decisya.TestInfrastructure` to the Contracts if the double lives there), `packages.lock.json` | new / changed | **main session** (agents are denied these paths) |
| `docs/security/personal-data-catalogue.json` (R-P21, I-1a step) | changed, **after** backend-dev's types exist | architect (a short step in G4; see "Catalogue step") |
| `tests/**` (every rule below; the `tests/Modules/**` lane gap of backend-dev still stands) | new / changed | test-engineer |

**Project files.** The scaffold makes three projects, not two: the test project as well. The module's csproj follows **Audit's**, not Ledger's: no `FrameworkReference` to `Microsoft.AspNetCore.App`, `Npgsql.EntityFrameworkCore.PostgreSQL` and `NodaTime` (both already pinned), the scaffold's direct `Microsoft.Extensions.DependencyInjection.Abstractions` dropped (NU1510 pruning, as in Audit), ProjectReferences to its Contracts, SharedKernel and Infrastructure.Persistence only, and `InternalsVisibleTo Decisya.Modules.IdentityOps.Tests`. The Contracts csproj references SharedKernel only. **No new package.**

## Boundaries and contracts

### Contracts types / messages

**Wolverine messages: none.** No handler is added, so ADR-0024 amendment 1 item 5 and #243 items 231-1 and 231-5 are not triggered.

**`Decisya.SharedKernel` (namespace `Decisya.SharedKernel.Identity`).** As in the #334 note, with two refinements marked (R):

```csharp
namespace Decisya.SharedKernel.Identity;

[Sensitive]
[JsonConverter(typeof(PersonIdJsonConverter))]
public readonly struct PersonId : IEquatable<PersonId>
{
    public Guid Value { get; }                       // throws InvalidOperationException when !IsInitialized
    public bool IsInitialized { get; }               // false only for default(PersonId)
    public static PersonId New();                    // Guid.NewGuid(); only IdentityOps calls it (R-P01)
    public static PersonId From(Guid value);         // PersonIdFormatException for Guid.Empty
    public static bool TryParse(ReadOnlySpan<char> value, out PersonId personId); // exactly 36 chars, lower-case "D", not Empty, ordinal round trip, no trimming
    public string ToCanonicalString();               // throws when !IsInitialized
    public override string ToString();               // always "***"
    public bool Equals(PersonId other);
    public override bool Equals(object? obj);
    public override int GetHashCode();
    public static bool operator ==(PersonId left, PersonId right);
    public static bool operator !=(PersonId left, PersonId right);
}

public sealed class PersonIdFormatException : FormatException;   // fixed message, never the input

// (R) internal, not public: only the type's own attribute may name it, so no other assembly can write
// [JsonConverter(typeof(PersonIdJsonConverter))] on a property (compile-time support for R-P12 part 2).
// Raw token over 128 UTF-8 bytes, a non-string token or a TryParse failure: JsonException, fixed message.
// Writing an uninitialized value: JsonException, fixed message.
internal sealed class PersonIdJsonConverter : JsonConverter<PersonId>;

// Overrides Read, Write, ReadAsPropertyName and WriteAsPropertyName; each throws
// InvalidOperationException with one fixed message that names no value.
public sealed class PersonIdRefusingJsonConverter : JsonConverter<PersonId>;
```

`ICurrentCaller` (interim shape; (R) the new member is a default interface member, so the existing test doubles and fixtures compile unchanged and I-1a stays additive):

```csharp
public interface ICurrentCaller
{
    string UserId { get; }                       // unchanged; frozen by R-P23; removed in #402

    /// The resolved person (ADR-0028 decision 4). I-1a interim: a default member that throws;
    /// RequestCaller implements it. #402 makes it abstract when UserId is removed.
    PersonId PersonId => throw new InvalidOperationException("No person is resolved for this caller.");

    bool IsPlatformAdmin => false;               // unchanged
}
```

**`Decisya.Infrastructure.Persistence`** (root namespace, beside `TenantIdValueConverter`): `public sealed class PersonIdValueConverter : ValueConverter<PersonId, Guid>`. Writing an uninitialized value throws (`Value` already does); reading `Guid.Empty` throws `PersonIdFormatException`.

**`Decisya.Modules.IdentityOps.Contracts`** (new; exactly these five public types, R-P10):

```csharp
namespace Decisya.Modules.IdentityOps.Contracts;

public interface IPersonResolver
{
    /// scope.Kind != Tenant: InvalidOperationException (fixed text) before any query.
    /// Reads the link under the scope's tenant, or inserts one with PersonId.New(). One 23505 on
    /// ux_identity_links_identity is caught by name and re-read once. Any other failure propagates.
    Task<PersonResolution> ResolveOrProvisionAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken);
}

public enum PersonResolutionStatus { Resolved = 1, Provisioned = 2, Refused = 3 }

/// Person is uninitialized when Status is Refused.
public readonly record struct PersonResolution(PersonResolutionStatus Status, PersonId Person);

[Sensitive]
public readonly struct IdentitySubject : IEquatable<IdentitySubject>
{
    /// 1 to 255 characters, no control character, no leading or trailing whitespace.
    public static bool TryCreate(string? validatedSub, out IdentitySubject subject);
    public string Value { get; }                 // throws for default(IdentitySubject); read only inside IdentityOps (R-P02)
    public override string ToString();           // always "***"
    public bool Equals(IdentitySubject other);   // ordinal
    public override bool Equals(object? obj);
    public override int GetHashCode();
}
// No TryParse and no IParsable<IdentitySubject>.

public static class IdentityOpsScopes
{
    /// (R) a get-only property, not a field, so the existing IL method-reference scan sees every reader (R-P11).
    public static TenantId Platform { get; }
}
```

**The value of `IdentityOpsScopes.Platform`** (G1 left it to G2). A **random version-4 UUID**, generated once by backend-dev at G4 (VS 2026: *View → Other Windows → C# Interactive*, `Guid.NewGuid()`; CLI: PowerShell `[guid]::NewGuid()`) and written as the only literal in `IdentityOpsScopes.cs`. Its pin test holds the second copy. It is never quoted in docs. Why random and not a recognisable value: thirteen test files already use small zero-prefixed GUIDs as tenant ids, so a structured value could collide with a fixture tenant; a random value cannot. **Compatibility rule: the value never changes once any link row exists** (a change orphans every platform admin's link).

**Version and compatibility.** #401 breaks no public surface. After merge `IdentityOps.Contracts` is additive only; an enum value is never renumbered; `PersonId`'s canonical text never changes (envelopes and audit rows depend on it from #402 on).

### Internal module surface (`Decisya.Modules.IdentityOps`)

```csharp
public static class IdentityOpsModule
{
    public const string TelemetryName = "Decisya.IdentityOps";
    public const string Schema = "identity_ops";
    public const string DatabaseRole = "decisya_identity_ops";
    public const string LinksTable = "identity_links";
    internal static readonly ActivitySource ActivitySource = new(TelemetryName);
    internal static readonly Meter Meter = new(TelemetryName);

    /// Blank connectionString: InvalidOperationException "Missing required configuration key:
    /// ConnectionStrings:identity_ops." (never the value). Registers a singleton
    /// DbContextOptions<IdentityOpsDbContext> built from IdentityOpsConnection.Limit(connectionString)
    /// with the host's ILoggerFactory, and IPersonResolver -> PersonResolver (scoped).
    /// IdentityOpsDbContext itself is NOT registered: only PersonResolver constructs it.
    public static IServiceCollection AddIdentityOpsModule(this IServiceCollection services, string connectionString);
}
```

- `Domain/IdentityLink` (`internal sealed`, `ITenantScoped`): `TenantId TenantId { get; }`, `PersonId PersonId { get; }`, `[Sensitive] string IdentityId { get; }`, `Instant CreatedAt { get; }`, `Instant LinkedAt { get; }`; constructor `(TenantId tenantId, PersonId personId, IdentitySubject identity, Instant now)` sets both instants to `now`. No setters; no EF reference.
- `Infrastructure/IdentityOpsDbContext` (`public sealed`, because the Migrator builds it; `DbSet` internal): `TenantDbContext`, constructor `(DbContextOptions<IdentityOpsDbContext>, ICurrentTenant)`. Model: default schema `identity_ops`; table `identity_links`; key `person_id` named `pk_identity_links` (`ValueGeneratedNever`); `tenant_id`; `identity_id` of column type `text` with check `ck_identity_links_identity_id` = `char_length(identity_id) BETWEEN 1 AND 255`; `created_at`, `linked_at` (`timestamptz` via `InstantConverter`); unique index `ux_identity_links_identity` on (`identity_id`); index `ix_identity_links_tenant_person` on (`tenant_id`, `person_id`). Conventions: `Instant` → `InstantConverter`, `PersonId` → `PersonIdValueConverter`.
- `Infrastructure/IdentityOpsDbContextOptions.Configure(DbContextOptionsBuilder, string)`: `UseNpgsql` with `MigrationsHistoryTable("__EFMigrationsHistory", "identity_ops")`, no retrying strategy. Shared by the module, the Migrator and the design-time factory (Ledger pattern).
- `Infrastructure/IdentityOpsConnection.Limit(string)` (internal; S334-03): returns the string through `NpgsqlConnectionStringBuilder` with **Maximum Pool Size 20, Minimum Pool Size 0, Command Timeout 5 s, Timeout (connect and pool wait) 5 s, `Pooling = true` and `IncludeErrorDetail = false`**, overriding any value given (G3 S401-01: the redaction of the 23505 detail then holds by code for this connection). Used only by `AddIdentityOpsModule`; the Migrator migrates on the owner connection with Npgsql's defaults.
- `Infrastructure/ResolverScope(TenantResolution)` (internal, `ICurrentTenant`): stores the passed scope only (the `TargetTenant` pattern of `TenantExistence`).
- `Application/PersonResolver` (internal sealed; `DbContextOptions<IdentityOpsDbContext>`, `IClock`, `ILogger<PersonResolver>`):
  1. `scope.Kind != Tenant`: throw before anything else.
  2. Start span `IdentityOps.ResolvePerson`.
  3. `new IdentityOpsDbContext(options, new ResolverScope(scope))`; no explicit transaction, never `IgnoreQueryFilters`, no raw ADO.NET.
  4. Read `PersonId` where `IdentityId == subject.Value`, no tracking. Found: `Resolved`.
  5. Otherwise add `new IdentityLink(scope.TenantId, PersonId.New(), subject, clock.GetCurrentInstant())` and save. Success: `Provisioned`, counter `persons.provisioned`, log 8000.
  6. `DbUpdateException` that `UniqueViolation.Is(ex, "ux_identity_links_identity")`: clear the tracker, re-read once under the same scope. Found: `Resolved`. None: `Refused`, counter `persons.refused`, log 8001 (warning, fixed text, no identity, tenant or person value).
  7. Any other exception propagates. An exception filter that never catches adds one to `resolutions.failed`, except an `OperationCanceledException` while the token is cancelled.

### `Decisya.Api` (identity-dev lane, except where marked)

- `Authentication/ReservedScopes` (internal static): `IReadOnlyCollection<TenantId> TenantIds { get; } = [IdentityOpsScopes.Platform]`. It keeps the Api's references to `IdentityOps.Contracts` inside `Decisya.Api.Authentication`, as the #334 reference rules require.
- `RequestCaller.Set(TenantResolution resolution, string userId, PersonId? person, bool isPlatformAdmin, bool hasMfaLevel = false)`. `person` is a required parameter, so every caller decides it explicitly. It throws `ArgumentException` when `person` is non-null and uninitialized, or non-null for a `None` caller that is not a platform admin. `public PersonId PersonId => _person ?? throw new InvalidOperationException(<fixed text>)`. Still exactly once per request or job.
- `CallerContextMiddleware`, in this order:
  1. Unauthenticated, invalid identity and malformed claim: unchanged.
  2. **New:** a `Tenant` resolution whose `TenantId` equals `IdentityOpsScopes.Platform` (compared as parsed `TenantId`, so case and padding variants match): log `PlatformScopeClaimRefused` (event 2003, fixed text), generic 403, no resolver call. This runs before the admin-role check, so the role does not change it.
  3. `isPlatformAdmin`: unchanged.
  4. **New:** scope = the claim resolution for a tenant caller; `TenantResolution.For(IdentityOpsScopes.Platform)` for a platform admin; none for any other tenant-less caller.
  5. **New**, only when a scope exists: `IdentitySubject.TryCreate(identity.UserId, …)`; on failure log `IdentitySubjectRefused` (event 2005, fixed text) and generic 403. Then `IPersonResolver.ResolveOrProvisionAsync(scope, subject, context.RequestAborted)`. `Refused`: generic 403 (the resolver has already counted and logged). An exception propagates to `UseExceptionHandler` (generic 500).
  6. `requestCaller.Set(resolution, identity.UserId, person, isPlatformAdmin, identity.HasMfaLevel)`. `person` is null for a tenant-less caller that is not an admin.
  7. Log enrichment: unchanged in #401 (`user_id` still hashes the identity id).

  The platform scope is never the ambient tenant: an admin's `RequestCaller.Resolution` stays `None`. The middleware stays one of the two types in `Decisya.Api` that mint a `TenantResolution` (`ApiBoundaryTests`).
- `Program.cs`:
  - `builder.Services.AddIdentityOpsModule(builder.Configuration.GetConnectionString("identity_ops")!)`;
  - `AddTenancyModule(…, ReservedScopes.TenantIds)`;
  - `builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new PersonIdRefusingJsonConverter()))`.
- `Messaging/EnvelopeTenantMiddleware` (backend-dev): passes `person: null`. Message scopes have no person until #402 (interim state).

### `Decisya.Modules.Tenancy` (S334-01)

- `AddTenancyModule(this IServiceCollection services, string connectionString, IReadOnlyCollection<TenantId> reservedTenantIds)`. The parameter is required, with no default: the application owns the value. Null throws `ArgumentNullException`. An uninitialized id throws `ArgumentException` (fixed text). Registers `internal sealed class ReservedTenantIds` (a frozen set) as a singleton.
- `TenantMembershipGate.EnsureAsync`, first step: if the ambient tenant is reserved, log `ReservedTenantRefused` (event 2103, fixed text), add to `decisya.tenancy.memberships.refused`, return `Refused` (generic 403) **before any query**. No tenant or membership row can ever be created for the platform scope, whatever the source.
- Tenancy references nothing new: the value arrives as a parameter, never through `IdentityOps.Contracts`.
- The report half of S334-01 (EP-15 and EP-17 group by `tenant_id` and must exclude the platform scope) has nothing to build today. It is a constraint on their G2 (see "Notes").

### HTTP JSON options (R-P12)

The refusing converter goes on all three HTTP options instances that exist at merge: the Api's configured HTTP options (`Program.cs`), `AdminJson.Options` and `LedgerJson.Options` (backend-dev; Ledger is new against the #334 note). The R-P12 source scan also treats `HttpRequest.ReadFromJsonAsync`, `HttpResponse.WriteAsJsonAsync` and `HttpContent.ReadFromJsonAsync` with explicit options like a `JsonSerializer` call with explicit options: the options must hold the refusing converter. Without options they use the configured HTTP options and pass. This is how Admin and Ledger read bodies today.

### Reference rules

| Assembly | May reference (Decisya) | Must not reference |
| --- | --- | --- |
| `Decisya.Modules.IdentityOps` | its Contracts, `Decisya.SharedKernel`, `Decisya.Infrastructure.Persistence` | any other module or Contracts, `Microsoft.AspNetCore*`, `NodaTime.SystemClock`, `ICurrentCaller`; `ICurrentTenant` only in `IdentityOpsDbContext`'s constructor, `ResolverScope` and the design-time factory |
| `Decisya.Modules.IdentityOps.Contracts` | `Decisya.SharedKernel` | everything else |
| `Decisya.Api` | `IdentityOps.Contracts` from `Decisya.Api.Authentication` types only; `Decisya.Modules.IdentityOps` from `Program` only (registration) | — |
| `Decisya.Infrastructure.Migrator` | `Decisya.Modules.IdentityOps` (the context and the role constants) | — |
| every other module, `Decisya.Bff`, ServiceDefaults | — | `Decisya.Modules.IdentityOps*` |

### Schema, migration, role and grant step

- **Migration** `AddIdentityLinks`, ef-migration skill and addendum: `dotnet ef migrations add AddIdentityLinks --project src/Modules/IdentityOps/Decisya.Modules.IdentityOps --startup-project src/Decisya.Infrastructure.Migrator --context IdentityOpsDbContext --output-dir Infrastructure/Migrations`. Then the idempotent script to `deploy/sql/identity_ops/<timestamp>.sql`. VS 2026 Package Manager Console equivalent as in the addendum. The table follows the schema conventions: `tenant_id uuid not null`, an index starting with `tenant_id`, instants `timestamptz`.
  - Rollback note in the header: `Down` drops the table, losing every link. Each person then gets a new person id at the next request. In #401 nothing reads it, but after #402 that would orphan memberships and audit actors, so never run `Down` on a database with real rows.
- **Migrator** (`MigrationRunner.RunAsync`) gains `string? identityOpsRolePassword` after `ledgerRolePassword`, with key `Migrator:IdentityOpsRolePassword` and the same 32-character alphanumeric validation. After Ledger and before Audit:
  - migrate `IdentityOpsDbContext` on the owner connection;
  - then `ProvisionModuleRoleAsync(owner, IdentityOpsModule.DatabaseRole, IdentityOpsModule.Schema, pw, ["SELECT", "INSERT"], [], ct)`. The existing step revokes PUBLIC, grants `USAGE` and the two privileges on every table in the schema, and revokes the history table. No `UPDATE`, `DELETE` or `TRUNCATE`.
  - **S401-04:** right after that, in the same way the audit step narrows `audit`, `MigrationRunner` revokes all privileges on schema `identity_ops`, on all its tables and on all its sequences from the other module roles (`decisya_tenancy`, `decisya_entitlements`, `decisya_ledger`). A re-run therefore converges for every module role, not only for `decisya_identity_ops`.
  - The audit step's `moduleRoles` gains `decisya_identity_ops` (revoke only; **not** a writer). The audit ACL is unchanged.
- **No other role** gains anything in `identity_ops`.

### Composition

- **AppHost** (platform-dev), the #341 pattern:
  - parameter `identity-ops-db-password` (`GenerateParameterDefault { MinLength = 32, Special = false }`, secret, persisted);
  - migrator environment `Migrator__IdentityOpsRolePassword`;
  - Api environment `ConnectionStrings__identity_ops` = `Host=…;Port=…;Database=decisya;Username=decisya_identity_ops;Password={identityOpsDbPassword}`;
  - nothing else on that string: the limits are applied in code, and Npgsql error detail stays off (`ApiBoundaryTests` already bans it under `src`).
  - Marco has no manual step: the parameter is generated and the migrator creates the schema and role on the next run of the AppHost.
- **Deployable stack** (devops), following the `ledger_db` entries:
  - logical secret `identity_ops_db`, deriving `Migrator__IdentityOpsRolePassword` and `ConnectionStrings__identity_ops` (generated by `connection_string("decisya_identity_ops", …)`, which already omits error detail);
  - the two file secrets in `docker-compose.stack.yaml`, mounted on `migrator` and `api` respectively;
  - `DB_ROLES`, the rotation hint and the derived pairs in `stackctl.py`, the list in `stackguards.py`, the counts in `deploy/tests`;
  - the `identity_ops_db` row in the rotation table of `docs/runbooks/deployable-stack.md`.
- **CI** (devops): `tests/Modules/Decisya.Modules.IdentityOps.Tests/…csproj` joins the integration loop in `ci.yml` (`.claude/tests/test_ci_integration.py` requires it). It is no new job: one more Postgres container start inside the existing step. The repository is public, so it adds no Actions cost.

### Telemetry and logs

- `ActivitySource` and `Meter` `Decisya.IdentityOps` (picked up by the existing `Decisya.*` wildcard; no ServiceDefaults change).
- Three counters, created once as static fields, **all tagless**:
  - `decisya.identity_ops.persons.provisioned` (`{person}`);
  - `decisya.identity_ops.persons.refused` (`{resolution}`);
  - `decisya.identity_ops.resolutions.failed` (`{resolution}`; S334-03).

  The otel addendum's `result` tag is replaced by one counter per outcome, as G3 asked.
- Span `IdentityOps.ResolvePerson` with one attribute, `decisya.identity_ops.result` (`resolved`, `provisioned`, `refused` or `error`). This departs on purpose from the addendum's `decisya.tenant_id` span attribute: Story 8 requires no tenant id in any IdentityOps attribute, and the platform scope would otherwise appear as a tenant.
- Log events, all fixed text, with no identity, tenant or person value:
  - IdentityOps 8000 `PersonProvisioned` (Information) and 8001 `PersonRefused` (Warning). 8000 to 8099 is free.
  - Api 2003 `PlatformScopeClaimRefused` and 2005 `IdentitySubjectRefused` (Warning). 2004 is taken by `AuthEventsLog`.
  - Tenancy 2103 `ReservedTenantRefused` (Warning).
- The resolver failure is logged once, by the exception handler, with the trace id. The 23505 detail and every other `PostgresException.Detail` stay redacted (Npgsql's default; error detail banned in `src` and in the stack). EF parameter values stay hidden (`NoSensitiveEfSwitchesTests`).

### Failure behaviour (NFR-97): generic **500**

When `identity_ops` fails, the exception leaves `PersonResolver`, is counted, and reaches `UseExceptionHandler`, which writes the generic 500 `ProblemDetails`: status, title and `traceId` only, `Cache-Control: no-store`. `RequestCaller.Set` never ran, routing never ran, no handler ran, and no row was written. Recovery needs nothing: Npgsql drops broken connectors and the next request opens a new one. The connect and pool-wait timeout of 5 s bounds how long a request waits during an outage or a burst.

**Scope of NFR-97.** It applies to callers for which a lookup runs (tenant callers and platform admins). A tenant-less caller that is not an admin never has a person (ADR-0028 decision 4) and is not affected by an outage. `GET /api/whoami` for such a caller keeps working. G5's outage test uses a tenant caller.

### Test hosts (G5 input)

Every Api test host reads `ConnectionStrings:identity_ops` eagerly, as for `ledger`, so each needs a placeholder through `UseSetting`:
- `ApiTestFactory`;
- `KeycloakBackedApiFactory`;
- `HealthEndpointTests`;
- `LoggingProvidersTests`;
- `TracingTests`;
- `CallerContextTests`' own host;
- `tests/Decisya.ContractTests`.

A host whose `identity_ops` is the placeholder replaces `IPersonResolver` with a shared **in-memory double**. Recommended place: `tests/Decisya.TestInfrastructure`. The double keys on `IdentitySubject` equality (it never reads `Value`), returns `Provisioned` then `Resolved` with `PersonId.From(Guid.NewGuid())`, and makes no query. It honours the contract it replaces (G3 S401-02):
- it throws `InvalidOperationException` for a non-`Tenant` scope, as the real resolver does;
- it remembers the scope of each subject's first call and returns `Refused` when the same subject arrives under another scope.

Existing tests keep their meaning, including "a 403 on the placeholder host proves no query ran". If an existing test fails because of the second point, that test relies on the behaviour N-1 removes: G5 reports it in the G5 record and the PR body, and nobody loosens the double to keep it green. A host that passes a real `identity_ops` connection string gets the real resolver. A host that forgets the double gets a 500 on every authenticated request, so the gap is loud, not silent. The real resolver is proven by the new Integration tests below, which run in CI on every PR.

### Public surfaces and behaviour that change, and who is told

| Surface | Before | After | Affects | Told by |
| --- | --- | --- | --- | --- |
| `ICurrentCaller` | `UserId`, `IsPlatformAdmin` | + `PersonId` (default member that throws) | nobody yet (R-P23, nothing reads it) | this note, PR body |
| `AddTenancyModule` | `(connectionString)` | `(connectionString, reservedTenantIds)` | `Program.cs`, two tests | PR body |
| `MigrationRunner.RunAsync` | four secrets | + `identityOpsRolePassword` | about 16 test call sites (meaning unchanged) | PR body |
| Every authenticated tenant or admin request | no `identity_ops` dependency | one indexed read, a first-request insert; an outage gives the generic 500 | Marco (operations) | PR body (S334-03, NFR-97) |
| Token with `tenant_id` equal to the platform scope | treated as a tenant | generic 403 before routing | none in practice | PR body |
| An identity whose `tenant_id` claim differs from the scope of its first link (a realm attribute change, or the admin role added to or removed from a linked identity) | the gate provisioned a second tenant, or the admin passed | generic 403 and `persons.refused` (ADR-0028 decision 4; the relink is EP-18 or EP-25) | Marco (realm edits on the dev realm) | PR body (see N-1) |
| `sub` longer than 255 characters, with a control character, or with leading or trailing whitespace, on a tenant or admin request | accepted | generic 403 (event 2005) | none in practice (identity-service subs are UUIDs) | PR body |

No HTTP request or response shape, no Contracts type of another module, and no message changes.

## Decisions

- **No new ADR or amendment.** ADR-0028 is accepted and decides the design. The refinements below change no ADR decision: decision 1 says "every HTTP serializer options instance", and that now includes Ledger's.
- **Refinements of the #334 outline**, each tightening, none loosening:
  - `IdentityOpsScopes.Platform` is a property, so the IL scan sees its readers;
  - `PersonIdJsonConverter` is internal;
  - `ICurrentCaller.PersonId` is a default member in the interim, which keeps I-1a additive for test doubles;
  - `LedgerJson.Options` and the `ReadFromJsonAsync` and `WriteAsJsonAsync` forms are added to R-P12;
  - `ReservedScopes` keeps the Api's Contracts references inside `Decisya.Api.Authentication`;
  - `IdentityOpsDbContext` is not registered in DI, so no IdentityOps code can open it under the ambient tenant (F334-04).
- **S334-01 adopted:** the gate refuses a reserved tenant id, the value is handed in by the Api, and R-P11 gains the red case. The report half is carried to EP-15 and EP-17. It lands in #401 although the outline left Tenancy to #402, because it is about four lines that depend on the value #401 creates.
- **S334-03 adopted:** pool size 20, command timeout 5 s and connect timeout 5 s, set in code by `IdentityOpsConnection.Limit`. They live in code and not in the connection-string secrets because then one place covers dev, tests and stack, a unit test pins them, and `stackctl`'s generated strings stay uniform. Also adopted: the tagless `resolutions.failed` counter, the generic 500, and the PR-body line.
- **NFR-97 status: 500**, not 503: ADR-0028 decision 4 and S334-03 both name the generic 500. It needs no new exception handler, it does not reveal which dependency failed, and the SPA has no retry logic that a 503 would serve.
- **Platform scope value:** random version 4, kept in code and its test only (above).

## Architecture-test rules to add

Scope "LogScope" means every `src/**/*.csproj` assembly read with Mono.Cecil (`tests/Decisya.ArchitectureTests/LogScope.cs`; AppHost and Migrator from disk). Test assemblies and fixtures are out of scope; a test double may call `PersonId.From`. Every IL rule counts compiler-generated closures and expression trees (`MethodReferenceScan`) and has a red fixture in `Fixtures/TenancyViolations`.

| Id | Rule | Scope | Test class (project, Category) |
| --- | --- | --- | --- |
| R-P01 | `PersonId.New()` is referenced only by types in `Decisya.Modules.IdentityOps`. Red: a module type calling it | LogScope | `PersonIdMintRuleTests` (ArchitectureTests, Architecture) |
| R-P02 | `IPersonResolver.ResolveOrProvisionAsync` and `IdentitySubject.TryCreate` are referenced only by `Decisya.Api.Authentication.CallerContextMiddleware`; `IdentitySubject.Value` only by `IdentitySubject` and types in `Decisya.Modules.IdentityOps`. Red: one each | LogScope | `PersonResolverReachabilityTests` (ArchitectureTests, Architecture) |
| R-P04 | `PersonId` shape and parsing as in the #334 table, plus: the refusing converter throws `InvalidOperationException` with a fixed message on write, read and both property-name paths, and for `PersonId?`, arrays and dictionary keys; `IdentitySubject.TryCreate` accepts 1 and 255 characters, refuses 0, 256, a control character and leading or trailing whitespace; its `ToString()` is `***`; it is `[Sensitive]`; it has no `TryParse` and no `IParsable` | SharedKernel, IdentityOps.Contracts | `PersonIdTests` (SharedKernel.Tests, Unit); `IdentitySubjectTests` (IdentityOps.Tests, Unit) |
| R-P08 | (a) Only `Decisya.Api` (`Program`) and `Decisya.Infrastructure.Migrator` reference `Decisya.Modules.IdentityOps`. (b) In `Decisya.Api`, only `Decisya.Api.Authentication` types reference `IdentityOps.Contracts`. (c) IdentityOps's Decisya references are exactly its Contracts, SharedKernel and Persistence; no `Microsoft.AspNetCore*` and no `NodaTime.SystemClock`. (d) No IdentityOps type references `ICurrentCaller`; `ICurrentTenant` appears only where the reference rules allow. (e) The built Api service provider cannot resolve `IdentityOpsDbContext`. Also the scaffold's two module boundary tests | LogScope; Api host | `IdentityOpsBoundaryTests` (ArchitectureTests, Architecture); (e) in `IdentityOpsCompositionTests` (Api.Tests, Unit); `IdentityOpsModuleBoundaryTests` (IdentityOps.Tests, Architecture) |
| R-P09 | `IdentityLink` is `ITenantScoped` with an immutable `TenantId`; every scope rule covers the module | `ArchitectureScope` gains `IdentityOpsModule`, `ContractsScope` gains the Contracts (module-scaffold step 7, backend-dev) | `ModuleBoundaryTests` (existing; plus a "scope includes IdentityOps" check) |
| R-P10 | IdentityOps.Contracts exports exactly the five types; the enum has no zero value; `IdentityOpsScopes.Platform` is initialized, version 4 with the RFC 4122 variant, equals its pinned copy, and equals no `tenant_id` value in `deploy/keycloak/decisya-realm.json` or `deploy/keycloak/production/realm-decisya.json`. **S401-03:** a scan of the text files under `src/**` and `deploy/**` for the value, in any case and with or without hyphens, fails unless the only hit is `IdentityOpsScopes.cs` (the test's pinned copy is the second and last copy); this covers a literal copy the IL reader rule of R-P11 cannot see | IdentityOps.Contracts; `src/**`, `deploy/**` text | `IdentityOpsContractsTests` (IdentityOps.Tests, Unit) |
| R-P11 | A claim equal to the platform scope (lower case, upper case, padded) gets the generic 403 before routing, with no resolver call, log 2003 and no claim value. A platform admin is resolved with `For(Platform)`; an end user never is; a tenant-less non-admin gets no resolver call and `PersonId` throws. `IdentityOpsScopes.get_Platform` is referenced only by `CallerContextMiddleware`, `ReservedScopes` and `IdentityOpsScopes`. **S334-01 red case:** the gate given a reserved tenant returns `Refused`, logs 2103 and writes no row (real Postgres) | Api; LogScope; Tenancy | `CallerContextTests` (existing, amended; Unit); `PersonResolverReachabilityTests`; `ApiBoundaryTests` (existing, still two minting types); `TenantMembershipGateReservedTenantTests` (Tenancy.Tests, Integration) |
| R-P12 | Parts 1 to 3 of the #334 table, with part 1 covering the Api's configured HTTP options, `AdminJson.Options` **and `LedgerJson.Options`**, and part 3 also covering `ReadFromJsonAsync` and `WriteAsJsonAsync` with explicit options. Part 2 runs over LogScope with Cecil (it reads AppHost and Migrator from disk). A red fixture for every bullet | Api host; LogScope; `src/Modules/**/Endpoints`, `src/Decisya.Api/**` | `PersonIdHttpBoundaryTests` (Api.Tests, Unit) |
| R-P16 (link half) | 20 parallel first requests for one new identity, repeated over at least 20 runs, each with a new identity, on real Postgres for `tenancy` and `identity_ops`: 1 link, 1 person id (captured in-process, see N-3), 0 responses with a 5xx, `persons.provisioned` +1 per run. Also: a forced non-23505 failure on insert propagates, with no second insert | Api host, Postgres | `FirstSignInRaceTests` (Api.Tests, Integration); `PersonResolverTests` (IdentityOps.Tests, Integration) |
| R-P17 (link half) | Identity linked under A, token for B: generic 403, no second person or link, A's row unchanged, `persons.refused` +1, one warning 8001 with no canary. Resolving I2 under B never returns I1's person. A non-`Tenant` scope throws `InvalidOperationException` before any query (placeholder options prove no connection was tried) | IdentityOps; Api host, Postgres | `IdentityLinkIsolationTests` (IdentityOps.Tests and Api.Tests, Integration, two tenants) |
| R-P18 | `decisya_identity_ops` holds exactly `USAGE` on `identity_ops` and `SELECT` and `INSERT` on `identity_links` (exact ACL); its `UPDATE`, `DELETE` and `TRUNCATE` fail with 42501; it can read no other schema and not the history table; no other application role holds anything in `identity_ops`; all the same after a second run and after a run that finds the ACL widened, including a case where **another module role** holds `SELECT` on `identity_links` before the run (S401-04); the audit ACL unchanged | Migrator, Postgres | `IdentityOpsRoleIntegrationTests` (Migrator.Tests, Integration); `AuditGrantsIntegrationTests` (existing, re-run) |
| R-P21 (I-1a step) | The catalogue entries under "Catalogue step"; red fixtures: logging `p.ToCanonicalString()`, `p.Value` and `subject.Value` each fails; logging `p` whole passes (masked) | catalogue, `PersonalDataLogRule` | `PersonalDataLogRuleTests`, `PersonalDataCatalogueTests` (existing; ArchitectureTests) |
| R-P23 | Readers of `ICurrentCaller.get_UserId` and `RequestCaller.get_UserId` are exactly: `TenantMembershipGate`, `CallerTenantRole`, `TenancyEndpoints`, `TenantOwnerAuthorizationHandler` (Tenancy); `AuditWriter` (Audit); `CallerActor` (Entitlements); `EnvelopeTenantStamp`, `EnvelopeTenantMiddleware` (Api); and `RequestCaller` itself. A new reader fails; a listed type that no longer reads fails as stale. #402 deletes the rule | LogScope | `UserIdReaderFreezeTests` (ArchitectureTests, Architecture) |
| R-P24 (I-1a step) | `PersonId.get_Value` and `PersonId.ToCanonicalString` are referenced only by `PersonId`, `PersonIdJsonConverter` and `PersonIdValueConverter`. Red: a DTO member set from each | LogScope | `PersonIdValueReaderRuleTests` (ArchitectureTests, Architecture) |
| (shape) | `ICurrentCaller` declares exactly `IsPlatformAdmin`, `PersonId` and `UserId`; `PersonId` is a default member that throws for a double; `UserId` stays abstract | SharedKernel | `ICurrentCallerShapeTests` (existing, amended to the interim shape) |
| (Story 1) | First request: exactly one row with exactly the five columns, `identity_id` = the sub, nothing else; three further requests: no new row, the same person (in-process), no increase of the counter | Api host, Postgres | `FirstSignInTests` (Api.Tests, Integration) |
| (Story 3) | A platform admin's first request: one row with `tenant_id` = the platform scope, and `ICurrentCaller.PersonId` equals its person | Api host, Postgres | `PlatformScopeLinkTests` (Api.Tests, Integration) |
| (Story 5, schema) | Column types, `ck_identity_links_identity_id`, both unique directions (a second row for P or for I is refused), index names | IdentityOps, Postgres | `IdentityLinksSchemaTests` (IdentityOps.Tests, Integration) |
| (NFR-97) | Tenant caller with `identity_ops` broken, in two forms: role `NOLOGIN` with its backends terminated, and `SELECT` revoked. Expect the generic 500 body (status, title, traceId), a test-only endpoint not hit, no row written, `resolutions.failed` +1, and a trace-id log line without the canary sub. Restore by re-running the Migrator, with no Api restart: the next request gives 200. The test alters a cluster-wide role and terminates its backends, so it runs in its own non-parallel collection or on its own container; otherwise the race test and the other `identity_ops` tests on a shared container fail at random (G3 note) | Api host, Postgres | `IdentityOpsOutageTests` (Api.Tests, Integration) |
| (S334-03, S401-01) | `IdentityOpsConnection.Limit` yields pool 20, minimum 0, command 5 s, connect 5 s, `Pooling = true` and `IncludeErrorDetail = false` whatever the input (an input setting each the other way is overridden); `AddIdentityOpsModule` with a blank string throws naming the key and never the value | IdentityOps | `IdentityOpsModuleTests` (IdentityOps.Tests, Unit) |
| (Story 8) | `MeterListener`: all three counters carry no tags. `ActivityListener` and log capture over a provision and a refusal with a canary sub and tenant: no value contains either | IdentityOps, Postgres | `IdentityOpsTelemetryTests` (IdentityOps.Tests, Integration) |
| (composition) | AppHost: the parameter, the migrator variable, the Api connection string, and no migrator secret on the Api. Stack: the derived secrets, the rotation hint, the shape check flags error detail | AppHost, deploy | `TenancyMigratorResourceTests` / `AppHostConfigurationTests` (existing, extended); `deploy/tests/test_stackctl.py`, `test_keyring.py` (devops) |
| (pins) | `ApiBoundaryTests`' ProjectReference pin goes from 6 to 7 (adds IdentityOps); `MigrationRunnerValidationTests` covers the new key | Api, Migrator | existing, amended |

New NetArchTest or IL boundaries: the module pair (R-P08 to R-P10), mint and resolver reachability (R-P01, R-P02), the platform-scope readers (R-P11), the HTTP refusal (R-P12), pinned value readers (R-P24) and the `UserId` freeze (R-P23).

## Catalogue step (R-P21, I-1a step)

`docs/security/personal-data-catalogue.json` fails on a `Decisya.*` entry that names no existing member. So this edit is made **after** backend-dev's types exist and before G5's red fixtures, by the architect (the file's own rule: only the architect and the security-reviewer edit it). It goes in the `user-identifier` category:
- `members` +: `Decisya.SharedKernel.Identity.PersonId::Value`, `Decisya.SharedKernel.Identity.PersonId::ToCanonicalString`, `Decisya.Modules.IdentityOps.Contracts.IdentitySubject::Value`, `Decisya.Modules.IdentityOps.Domain.IdentityLink::IdentityId`;
- `memberNames` +: `PersonId`;
- `types` +: `Decisya.SharedKernel.Identity.PersonId`, `Decisya.Modules.IdentityOps.Contracts.IdentitySubject`.

## Order of work for G4

1. Main session:
   - `scaffold.py IdentityOps identity_ops` and adjust the module csproj to the Audit shape (above);
   - `dotnet sln add` the three projects;
   - the ProjectReferences in the table above.
2. backend-dev:
   - SharedKernel, Persistence, the IdentityOps pair (with the Platform value), the Admin and Ledger options;
   - Tenancy (S334-01), the Migrator, `EnvelopeTenantMiddleware`;
   - `ArchitectureScope` and `ContractsScope`.
3. Main session: the two `dotnet ef` steps (migration, then the script into `deploy/sql/identity_ops/`).
4. identity-dev: `Decisya.Api.Authentication/**` and `Program.cs`.
5. platform-dev: the AppHost. devops: Compose, `stackctl`, `stackguards`, `deploy/tests`, `ci.yml`, the runbook row.
6. Architect: the catalogue step.
7. G5 (test-engineer): the double and the placeholders first (so the existing suite is green again), then the rules above.

Build with `dotnet build -warnaserror` after step 4. The existing suite is expected to fail on authenticated Api tests until step 7 installs the double. That is the "loud gap" by design; it is not a regression to fix in production code.

## Questions for Marco

None. G1 left the status code and the platform value to G2; both are decided above. S334-01 and S334-03 are adopted. Nothing here changes an ADR or an invariant.

## Notes (not blocking)

- **N-1 (G1, G7).** G1 says "no behaviour is removed". One behaviour is: an identity whose `tenant_id` claim changes after its first request, or that gains or loses the admin role, now gets the generic 403 instead of a second tenant. This is ADR-0028 decision 4, and the relink is EP-18 or EP-25. No real user exists, so nothing breaks, but the PR body should name it beside "additive; no breaking change" and "every authenticated request now depends on `identity_ops`". On the dev realm, a user whose attribute Marco changes stays refused until the development database is recreated (the #402 runbook step does that anyway).
- **N-2 (#402's G2).** `EnvelopeTenantMiddleware` still accepts any tenant from the envelope. In-process stamping cannot produce the platform scope (an admin's ambient tenant is `None`), but #402, which rewrites the envelope, should refuse a reserved tenant there too and add it to R-P11.
- **N-2a (#402's G2; G3 B401-02).** The link is created before the membership gate decides. A caller whose claim names a tenant where the gate refuses them (an existing tenant, no membership of their own) keeps a link under that tenant's id. #402's G2 states what happens to such a link when the gate refuses, and whether the refusal logs the case. EP-12 (closure) and EP-18 or EP-25 (relink) must not select links by `tenant_id` alone as "the tenant's persons".
- **N-3 (G5).** The HTTP boundary refuses a `PersonId`, so no test can read a person id from a response. The Story 1 and race tests capture `ICurrentCaller.PersonId` in-process, through a test-only endpoint (`TestOnlyEndpointsStartupFilter`) that records it into a test sink, never into the body.
- **N-4 (EP-15, EP-17 G2).** S334-01's report half: any report that groups by `tenant_id` excludes `IdentityOpsScopes.Platform`. The same holds for any later list of tenants that reads `identity_ops` (ADR-0028 Consequences).
- **N-5 (G3).** New write on the authentication path; the resolver extends ADR-0012 point 6 to one insert (reviewed in ADR-0028 decision 4). Other residuals:
  - the double in test hosts (production code unchanged; the real resolver runs in CI on every PR);
  - the 5 s bounds;
  - the 403 for a moved identity (N-1).
- **N-6 (observation for #243).** Event id 2101 is used twice today, by `TenantMembershipGateLog` and `EntitlementAuthorization`. It is not touched here.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #401 -->
