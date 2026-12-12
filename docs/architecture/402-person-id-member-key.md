# Architecture note – person id as member key, audit actor and envelope caller (issue #402, ADR-0028 part 2 of 2)

## Context

Issue #402 is the "I-1b" outline of [`334-person-id.md`](334-person-id.md). The design is decided in **[ADR-0028](../adr/0028-pseudonymous-internal-person-id.md)** (Accepted, Marco 2026-12-08). Part 1, #401, is merged; its note [`401-person-id-link.md`](401-person-id-link.md) is the model for this one. This note turns the outline into the concrete G4 plan: files per lane, exact signatures, the two migrations and their guards, the log and envelope changes, the rule tests, and which existing tests change in meaning or only in shape. It is the full form, never N/A: the issue changes the tenancy key, the audit actor, the caller every module sees and a message header (architect addendum: a tenancy change always gets the full note).

- Requirements: [`docs/requirements/402-person-id-member-key.md`](../requirements/402-person-id-member-key.md) (G1 PASS, Stories 1 to 9, BC-1 to BC-7, points N-1 to N-6 left to G2). Done-when stories: Stories 1, 2 and 7 of [`334-person-id.md`](../requirements/334-person-id.md); NFR-94 to NFR-96 in [`nfr.md`](../requirements/nfr.md).
- G3 threat delta: [`docs/security/threat-models/402-person-id-member-key.md`](../security/threat-models/402-person-id-member-key.md) (PASS-WITH-NOTES). Its four fix-now findings are folded in below: F402-01 ("Development database"), F402-02 (R-P19 and the migration rules), F402-03 (R-P15), F402-04 (R-P14). B402-01 goes to #243.
- Carried in: B401-02 and T401-13 ([`401-person-id-link.md` threat model](../security/threat-models/401-person-id-link.md)); T401-09 (#402 makes `ICurrentCaller.PersonId` abstract); #401 architecture N-2 (platform scope in an envelope); #401 G6's R-P08 (d) watch item ([`reviews/401.md`](../security/reviews/401.md)).
- Builds on: ADR-0028 decisions 4 to 8 and 13; ADR-0013 (writer reads the actor itself; grants unchanged); ADR-0024 points 3 and 4 (refined by ADR-0028 decision 8); ADR-0005; ADR-0001.
- Current state, read on 2026-12-12 (branch `issue/402-person-id-member-key`, clean, after #401's merge `a71e492`):
  - `ICurrentCaller` has `string UserId` (abstract), `PersonId PersonId` (default member that throws) and `IsPlatformAdmin` (`src/Decisya.SharedKernel/Tenancy/ICurrentCaller.cs`).
  - `RequestCaller.Set(TenantResolution, string userId, PersonId? person, bool isPlatformAdmin, bool hasMfaLevel = false)`; `CallerContextMiddleware` passes the resolved person; `EnvelopeTenantMiddleware` passes `person: null` (the interim state).
  - Readers of `UserId` in `src` are exactly the nine R-P23 pins: `TenantMembershipGate`, `CallerTenantRole`, `TenancyEndpoints`, `TenantOwnerAuthorizationHandler`, `AuditWriter`, `CallerActor`, `EnvelopeTenantStamp`, `EnvelopeTenantMiddleware`, `RequestCaller`.
  - `tenancy.memberships.user_id varchar(255)` with `ux_memberships_tenant_user` on (`tenant_id`, `user_id`); `audit.audit_records.actor_user_id varchar(255)` with check `ck_audit_records_actor` = `length(btrim(actor_user_id)) > 0`.
  - The log enrichment hashes the identity id: `UserIdHasher` (label `decisya.user_id.v1\0`), called through `ILogEnrichmentContext.Begin(string? tenantId, string? userId)` by the Api's caller context, the envelope middleware and three BFF sites.
  - `EnvelopeFacts.TryReadCaller` accepts 1 to 128 characters with no control character; `EnvelopeTenantStamp` writes `caller.UserId`.
  - `ConstructionTimeTenantReadRule` (R16) bans `get_UserId` on `ICurrentCaller` and `RequestCaller` but not `get_PersonId` (a gap #401 left; closed here).
  - Tenant-facing routes at merge: `GET /api/whoami`, `GET /api/capabilities`, `GET /api/tenancy/me`, `GET /api/tenancy/members`, and the seven `/api/ledger/accounts…` routes. No OpenAPI route is mapped (`MapOpenApi` is never called).

## C4 excerpt (after #402: the target state of ADR-0028 for I-1a and I-1b)

```mermaid
flowchart LR
  U(["Browser<br/>(cookie only; never a person id)"])
  subgraph stack["Decisya stack"]
    BFF["Decisya.Bff<br/>(unchanged; hashes the identity id, label decisya.user_id.v1)"]
    subgraph API["Decisya.Api"]
      CC["Authentication: CallerContextMiddleware<br/>resolve person (as #401)<br/>CHANGED RequestCaller.Set(resolution, person, isAdmin, mfa)<br/>CHANGED enrichment.BeginForPerson(tenant, person)"]
      ENV["Messaging: stamp + receive middleware<br/>CHANGED header decisya-caller-id = canonical PersonId<br/>CHANGED receive: PersonId.TryParse only; reserved tenant refused"]
      SD["ServiceDefaults logging<br/>NEW UserIdHasher.HashPerson (label decisya.person_id.v1)"]
      TEN["Modules.Tenancy<br/>CHANGED memberships keyed by person_id<br/>CHANGED MemberDto(Role, IsCaller)<br/>NEW ITenantMemberSet"]
      AUD["Modules.Audit<br/>CHANGED actor_person_id = ICurrentCaller.PersonId"]
      ENT["Modules.Entitlements<br/>CHANGED CallerActor: PersonId.IsInitialized"]
      IDO["Modules.IdentityOps<br/>(unchanged)"]
    end
    MIG["Decisya.Infrastructure.Migrator<br/>(code unchanged; runs two guarded migrations)"]
    PG[("Postgres<br/>tenancy.memberships.person_id uuid, ux_memberships_tenant_person<br/>audit.audit_records.actor_person_id uuid<br/>grants unchanged")]
  end
  U -- cookie --> BFF -- "Bearer (sub, tenant_id)" --> CC
  CC -- "IdentityOps.Contracts: IPersonResolver" --> IDO
  CC --> TEN
  CC --> SD
  ENV --> SD
  ENT -- "Audit.Contracts: IAuditWriter" --> AUD
  MIG -- "owner connection" --> PG
```

The container view is unchanged. The component view loses every edge that carried the identity id past `Decisya.Api.Authentication`: after #402 the identity id exists in the Api only in `CallerIdentity`, `IdentitySubject` (into IdentityOps) and the `GET /api/whoami` response (ADR-0028 decision 6, last bullet).

The refused-caller path (N-1, B401-02):

```mermaid
sequenceDiagram
  participant C as CallerContextMiddleware
  participant R as PersonResolver (IdentityOps)
  participant G as TenantMembershipGate (Tenancy)
  C->>R: ResolveOrProvisionAsync(For(T), subject)
  R-->>C: Provisioned P (first request) or Resolved P (later requests)
  C->>C: RequestCaller.Set(For(T), P, false, mfa); BeginForPerson(T, P)
  C->>G: (after routing) EnsureAsync
  G->>G: tenant T exists, no membership for P
  G-->>C: Refused: log 2101 (fixed text), memberships.refused +1, generic 403
  Note over R,G: The link (T, P, I) stays. A second request resolves P again: no second link, no membership, 2101 again.
```

## Projects, files and lanes

| Path | Change | G4/G5 owner |
| --- | --- | --- |
| `src/Decisya.SharedKernel/Tenancy/ICurrentCaller.cs` | `UserId` removed; `PersonId` abstract | backend-dev |
| `src/Decisya.ServiceDefaults/Logging/ILogEnrichmentContext.cs`, `LogEnrichmentContext.cs`, `UserIdHasher.cs` | `BeginForPerson`, `HashPerson` | backend-dev |
| `src/Modules/Tenancy/Decisya.Modules.Tenancy.Contracts/` (`MemberDto.cs`, new `ITenantMemberSet.cs`, doc of `TenancyMembersResponse.cs`) | breaking + new | backend-dev |
| `src/Modules/Tenancy/Decisya.Modules.Tenancy/` (`Domain/Membership.cs`, `Infrastructure/TenancyDbContext.cs`, `Application/TenantMembershipGate.cs`, `Application/CallerTenantRole.cs`, new `Application/TenantMemberSet.cs`, `Endpoints/TenancyEndpoints.cs`, `Endpoints/TenantOwnerAuthorizationHandler.cs`, `TenancyModule.cs`, `Infrastructure/Migrations/*_KeyMembershipsByPersonId.*`, the snapshot) | changed / new | backend-dev; `dotnet ef` by the main session |
| `src/Modules/Audit/Decisya.Modules.Audit/` (`Domain/AuditRecord.cs`, `Infrastructure/AuditDbContext.cs`, `Application/AuditWriter.cs`, `Infrastructure/Migrations/*_KeyAuditActorByPersonId.*`, the snapshot) and `Decisya.Modules.Audit.Contracts/IAuditWriter.cs` (doc only) | changed | backend-dev; `dotnet ef` by the main session |
| `src/Modules/Entitlements/Decisya.Modules.Entitlements/Application/CallerActor.cs` | changed | backend-dev |
| `src/Decisya.Api/Messaging/` (`EnvelopeFacts.cs`, `EnvelopeTenantStamp.cs`, `EnvelopeTenantMiddleware.cs`, doc of `EnvelopeRefusalReason.cs`) | changed | backend-dev |
| `src/Decisya.Api/Authentication/` (`RequestCaller.cs`, `CallerContextMiddleware.cs`) | changed | identity-dev |
| `deploy/sql/tenancy/<timestamp>_KeyMembershipsByPersonId.sql`, `deploy/sql/audit/<timestamp>_KeyAuditActorByPersonId.sql` | new (generated) | main session (`dotnet ef migrations script`) |
| `docs/runbooks/development-database.md` (new; section "Recreate the development database empty") | new | devops |
| `docs/security/personal-data-catalogue.json` (R-P21, I-1b step) | changed, **after** backend-dev's types exist | architect (a short G4 step; see "Catalogue step") |
| `tests/**` (rules, amended tests, doubles) | new / changed | test-engineer |

**No build-file change and no new package.** Every reference this needs exists: Tenancy.Contracts, ServiceDefaults, Tenancy and Audit already reference SharedKernel, and Tenancy and Audit already reference Infrastructure.Persistence (`PersonIdValueConverter`). No AppHost, Compose, `stackctl`, CI or Migrator code change: no role, secret, schema or grant is added. The ProjectReference pin in `ApiBoundaryTests` stays at 7.

## Boundaries and contracts

### Contracts types / messages

**Wolverine messages: none added.** The envelope's caller-id header changes value (ADR-0028 decision 8). No handler is added, so ADR-0024 amendment 1 item 5 and #243 items 231-1 and 231-5 are not triggered.

**`Decisya.SharedKernel.Tenancy.ICurrentCaller`** (final shape, R-P03; T401-09 closed):

```csharp
public interface ICurrentCaller
{
    /// The resolved person of the current request or job (ADR-0028 decision 4). Throws
    /// InvalidOperationException when none is resolved: before the caller context or the envelope
    /// middleware set it, or for a tenant-less caller that is not a platform admin.
    PersonId PersonId { get; }      // abstract (was a default member in #401)

    bool IsPlatformAdmin => false;  // unchanged
}
// string UserId { get; } is removed (breaking, BC-1).
```

**`Decisya.Modules.Tenancy.Contracts`** (breaking once, then additive only):

```csharp
/// One row of GET /api/tenancy/members. Role is "Owner" or "Member". IsCaller is true for the
/// caller's own membership. Carries no person id and no identity id (ADR-0028 decision 6).
public sealed record MemberDto(string Role, bool IsCaller);
// The PrintMembers override and the [Sensitive] using go: no member is personal data.
// JSON (configured HTTP options, web defaults): { "role": "Owner", "isCaller": true }.

/// The ambient tenant's current members (ADR-0028 decision 6; a building block for EP-04#5).
/// Runs no query and returns an empty set unless the ambient resolution is Tenant. Reads through
/// the tenant filter only. A database failure propagates. Registered scoped.
public interface ITenantMemberSet
{
    Task<IReadOnlySet<PersonId>> GetCurrentAsync(CancellationToken cancellationToken = default);
}
```

`TenancyMembersResponse` keeps its shape; its doc says "ordered by `created_at`, then `person_id`".

**`Decisya.Modules.Audit.Contracts`:** no signature change. `IAuditWriter.AppendAsync`'s `InvalidOperationException` doc reads "the ambient caller has no resolved person" instead of "no validated user id". `AuditEntry` gains nothing (R-P07).

**`Decisya.ServiceDefaults.Logging.ILogEnrichmentContext`** (public; breaking for implementers):

```csharp
/// Unchanged; the BFF's form. No Decisya.* assembly except Decisya.Bff and Decisya.ServiceDefaults
/// calls it after #402 (rule R-P14, static part; G3 F402-04).
IDisposable Begin(string? tenantId, string? userId);

/// Sets the ambient tenant and person for the current flow. The person is hashed at once by
/// UserIdHasher.HashPerson and only the hash is stored; null means no user_id on the lines.
/// An uninitialized person throws ArgumentException (fixed text). Disposing restores the previous values.
IDisposable BeginForPerson(string? tenantId, PersonId? person);
```

A distinct name, not an overload, so `Begin(x, null)` stays unambiguous and the IL rule can name each form. `UserIdHash` keeps its name: it is the `user_id` field.

**Version and compatibility.** `MemberDto` and the removal of `ICurrentCaller.UserId` are the one-time breaking changes ADR-0028 names. After merge, Tenancy.Contracts is additive only. `PersonId`'s canonical text never changes: stored envelopes, audit rows and the person-id log hash depend on it from this merge on. The label `decisya.person_id.v1` never changes either; a new hash form would get `v2`.

### Internal surfaces, per assembly

#### `Decisya.ServiceDefaults`

- `UserIdHasher` (internal) gains `public string? HashPerson(PersonId? person)`:
  - `null` returns `null`; an uninitialized value throws `ArgumentException("The person id must be initialized.", nameof(person))`;
  - otherwise HMAC-SHA256 with the existing key over the UTF-8 bytes of `"decisya.person_id.v1\0" + person.ToCanonicalString()`, first 16 bytes as 32 lower-case hex characters (the same truncation as `Hash`).
  - `Hash(string?)` and its label `decisya.user_id.v1\0` stay for the BFF (Q334-1 (a)).
- `LogEnrichmentContext.BeginForPerson(tenantId, person)` stores `new Values(tenantId, hasher.HashPerson(person))`, same handle semantics as `Begin`.
- `UserIdHasher` becomes the R-P24 pinned reader "the log enrichment's hash input".

#### `Decisya.Modules.Tenancy`

- `Membership`:
  - constructor `Membership(TenantId tenantId, PersonId personId, TenantRole role, Instant createdAt)`; an uninitialized `personId` throws `ArgumentException("The person id must be initialized.", nameof(personId))`;
  - `public PersonId PersonId { get; private set; }` replaces `UserId` (no property attribute: the type carries `[Sensitive]`); doc says "the member's person id (ADR-0028); never the identity id".
- `TenancyDbContext`:
  - `membership.Property(m => m.PersonId).HasColumnName("person_id").IsRequired();`
  - `membership.HasIndex(m => new { m.TenantId, m.PersonId }).IsUnique().HasDatabaseName("ux_memberships_tenant_person");`
  - `membership.ToTable("memberships", t => t.HasCheckConstraint("ck_memberships_person_id", "person_id <> '00000000-0000-0000-0000-000000000000'::uuid"));`
  - `ConfigureConventions` adds `configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdValueConverter>();`
- `TenantMembershipGate`:
  - `MembershipsUniqueIndexName = "ux_memberships_tenant_person"`; `IsRaceLossOnProvisioning` otherwise unchanged (23505 on `PK_tenants` or that index only; a 23514 on the new check propagates);
  - after the reserved-tenant check (still before any query): `var person = caller.PersonId;` read once at use time (R16), then `new Membership(tenantId, person, TenantRole.Owner, now)` and `db.Memberships.AnyAsync(m => m.PersonId == person, ct)`;
  - logs unchanged: 2100, 2101, 2102, 2103 (see N-1).
- `CallerTenantRole`, `TenantOwnerAuthorizationHandler`, `TenancyEndpoints.GetMeAsync`: `var person = caller.PersonId;` then `.Where(m => m.PersonId == person)`. No identity id is read to decide a role (Story 1, last scenario).
- `TenancyEndpoints.GetMembersAsync(TenancyDbContext db, ICurrentCaller caller, CancellationToken ct)`: `var person = caller.PersonId;` then `db.Memberships.OrderBy(m => m.CreatedAt).ThenBy(m => m.PersonId).Select(m => new MemberDto(m.Role.ToString(), m.PersonId == person))`. Still under `Tenancy.Owner`; still `no-store`.
- New `Application/TenantMemberSet` (`internal sealed`, no `[AllowCrossTenant]`), constructor `(TenancyDbContext db, ICurrentTenant tenant)`:
  - if `tenant.Resolution.Kind != Tenant`: return an empty `FrozenSet<PersonId>` with no query;
  - else `db.Memberships.AsNoTracking().Select(m => m.PersonId).ToListAsync(ct)`, returned as `ToFrozenSet()`;
  - never `IgnoreQueryFilters`; reads the tenant at use time (R16); no catch.
- `AddTenancyModule` registers `services.AddScoped<ITenantMemberSet, TenantMemberSet>();`. The signature is unchanged.

#### `Decisya.Modules.Audit`

- `AuditRecord`: `public PersonId ActorPersonId { get; }` replaces `ActorUserId`; `Create(TenantId tenantId, AuditAction action, string? featureKey, PersonId actorPersonId, Instant occurredAt, string? traceId, Guid? subjectId = null)`. No setter, as before.
- `AuditDbContext`:
  - `record.Property(r => r.ActorPersonId).HasColumnName("actor_person_id").IsRequired();`
  - `ck_audit_records_actor` is redefined, not dropped: `actor_person_id <> '00000000-0000-0000-0000-000000000000'::uuid`;
  - `ConfigureConventions` adds the `PersonIdValueConverter` convention.
- `AuditWriter`, before any SQL and after the ambient check (order otherwise unchanged):

  ```csharp
  PersonId actor;
  try { actor = caller.PersonId; }
  catch (InvalidOperationException)
  {
      throw new InvalidOperationException("The audit record was refused: the caller has no resolved person.");
  }
  ```

  `MaxActorLength` goes. The `[AllowCrossTenant]` justification is unchanged. The writer still reads the actor itself (ADR-0013; R-P07; Story 3).

#### `Decisya.Modules.Entitlements`

`CallerActor.IsKnown(ICurrentCaller caller)`: `try { return caller.PersonId.IsInitialized; } catch (InvalidOperationException) { return false; }`. Doc names `ICurrentCaller.PersonId`. No other exception is swallowed.

#### `Decisya.Api.Authentication` (identity-dev)

- `RequestCaller`:
  - `UserId` and `_userId` removed;
  - `internal void Set(TenantResolution resolution, PersonId? person, bool isPlatformAdmin, bool hasMfaLevel = false)`, with these preconditions, each an `ArgumentException` with fixed text, checked before the once-only check:
    1. `resolution.Kind == Invalid`: refused (the middleware rejects an invalid claim before `Set`; nothing sets `Invalid`);
    2. `person` non-null and uninitialized: refused (as #401);
    3. a person is **required** when `Kind == Tenant`, or when `Kind == None` and `isPlatformAdmin`; `person == null` there is refused;
    4. a person is **forbidden** for a `None` caller that is not a platform admin (as #401).

    A second call still throws `InvalidOperationException`. So after #402 a tenant scope, HTTP or message, always has a person, and only the tenant-less non-admin has none (ADR-0028 decision 4; the I-1b line of the #334 note).
  - `public PersonId PersonId => _person ?? throw new InvalidOperationException("No person is resolved for this caller.");` (unchanged text);
  - new `internal PersonId? ResolvedPerson => _person;` for the envelope middleware's comparison only. It never throws. R16 bans it at construction time like every other getter.
- `CallerContextMiddleware`:
  - `requestCaller.Set(resolution, person, isPlatformAdmin, identity.HasMfaLevel);`
  - `using (enrichment.BeginForPerson(tenantIdForLogs, person))`. A tenant-less non-admin's lines therefore carry no `user_id` (before: the identity-id hash; see BC-6).
  - Everything else (claim checks, 2003, 2005, the resolver call, the 403 and 500 paths) unchanged.
- `CallerIdentity.UserId` stays: the input of `IdentitySubject.TryCreate` and of `GET /api/whoami` only (rule R-P14, static part).

#### `Decisya.Api.Messaging` (backend-dev)

- `EnvelopeFacts`:
  - `MaxCallerIdLength` and `IsAcceptableCallerId` removed;
  - `internal static bool TryReadCaller(Envelope envelope, out PersonId person)`: true only when the header `decisya-caller-id` exists, is non-null and `PersonId.TryParse(value.AsSpan(), out person)` succeeds. `TryParse` already demands exactly 36 characters, lower-case "D" form, not `Guid.Empty`, an ordinal round trip and no trimming (ADR-0028 decision 8).
- `EnvelopeTenantStamp.Stamp`: `options.Headers[EnvelopeFacts.CallerIdHeader] = caller.PersonId.ToCanonicalString();` A tenant scope without a person cannot exist after the new `Set` preconditions; if it did, `PersonId` throws at the sender (fail closed). `EnvelopeTenantStamp` becomes the R-P24 pinned reader "the envelope stamp".
- `EnvelopeTenantMiddleware.Before`, in this order:
  1. `TryReadTenant` (unchanged);
  2. **new (N-2):** `if (ReservedScopes.TenantIds.Contains(tenant)) return Refuse(envelope, EnvelopeRefusalReason.Malformed);` It uses `Decisya.Api.Authentication.ReservedScopes`, never `IdentityOpsScopes`, so R-P08 (b) and the R-P11 reader pin hold unchanged;
  3. `TryReadCaller(envelope, out var person)`, else `NoCaller`;
  4. fresh scope: `requestCaller.Set(resolution, person, isPlatformAdmin: false, hasMfaLevel: false)`; populated scope: refuse `Malformed` when `Resolution != resolution || ResolvedPerson != person || IsPlatformAdmin || HasMfaLevel`;
  5. `_enrichmentScope = enrichment.BeginForPerson(tenant.ToString(), person);`
- `EnvelopeRefusalReason` docs: `Malformed` adds "or a reserved tenant id (#402)"; `NoCaller` reads "the caller id is absent or not a canonical person id". No new value, so no new metric tag value (ADR-0028 decision 8).

### Reference rules

Unchanged from #401, with one addition: `Decisya.Api.Messaging` may reference `Decisya.Api.Authentication.ReservedScopes` (same assembly). No assembly gains a Decisya reference.

| Assembly | Change in what it may reference |
| --- | --- |
| `Decisya.Modules.Tenancy.Contracts` | `PersonId` (SharedKernel, already referenced) in `ITenantMemberSet` |
| `Decisya.ServiceDefaults` | `PersonId` (SharedKernel, already referenced) |
| `Decisya.Modules.IdentityOps` | R-P08 (d) now asserted in full: no type takes the ambient `ICurrentTenant` (N-3) |

### Schema and migrations

Both migrations follow the ef-migration skill: an EF migration per context, hand-edited for the guard, then its idempotent script. Neither touches grants: `MigrationRunner` is unchanged, and its existing table-level grant steps re-run after each migration as today (ADR-0013 point 2 unchanged).

**Tenancy, `KeyMembershipsByPersonId`.**
- Main session: `dotnet ef migrations add KeyMembershipsByPersonId --project src/Modules/Tenancy/Decisya.Modules.Tenancy --startup-project src/Decisya.Infrastructure.Migrator --context TenancyDbContext --output-dir Infrastructure/Migrations` (VS 2026 Package Manager Console: `Add-Migration KeyMembershipsByPersonId -Project Decisya.Modules.Tenancy -StartupProject Decisya.Infrastructure.Migrator -Context TenancyDbContext -OutputDir Infrastructure/Migrations`).
- backend-dev hand-edits `Up` to exactly this order:
  1. `migrationBuilder.Sql(GuardSql)` (below), first;
  2. drop index `ux_memberships_tenant_user`;
  3. drop column `user_id`;
  4. add column `person_id uuid not null` **with no default**: delete the `defaultValue: new Guid("00000000-…")` that EF scaffolds for a required column on an existing table;
  5. add check `ck_memberships_person_id`;
  6. create unique index `ux_memberships_tenant_person` on (`tenant_id`, `person_id`) (it starts with `tenant_id`, as the schema convention requires).
- `Down` starts with the same guard, then reverses (drop index, check and column; re-add `user_id varchar(255) not null` with no default; re-create `ux_memberships_tenant_user`).
- Header comment (rollback note): "`Down` is supported only on an empty table and the Migrator never runs it. Never delete or rewrite membership rows to make either direction pass (ADR-0028 decision 13)."

**Audit, `KeyAuditActorByPersonId`.**
- Main session: the same command with `--project src/Modules/Audit/Decisya.Modules.Audit --context AuditDbContext`.
- `Up`, in this order: guard; drop check `ck_audit_records_actor`; drop column `actor_user_id`; add column `actor_person_id uuid not null` with no default (delete the scaffolded default); add check `ck_audit_records_actor` = `actor_person_id <> '00000000-0000-0000-0000-000000000000'::uuid`.
- `Down`: guard, then the reverse (the old check `length(btrim(actor_user_id)) > 0`).
- Header comment: the #393 rollback wording, plus "audit rows are never rewritten or deleted to make a migration pass (ADR-0013, ADR-0028)".

**The guard (R-P19; Q-3 (a); P-9).** Each migration class holds `public const string RefusalMessage` (fixed text, below) and a private `GuardSql` built from it:

```sql
DO $guard$
BEGIN
    LOCK TABLE tenancy.memberships IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT 1 FROM tenancy.memberships) THEN
        RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = '<RefusalMessage>';
    END IF;
END
$guard$;
```

(Audit: `audit.audit_records`.)
- EF runs each migration in one transaction, so the `RAISE` rolls back everything the migration did: table, columns, rows and history stay unchanged. The lock closes the window between the check and the `ALTER`.
- The dollar tag `$guard$` differs from EF's idempotent-script wrapper `$EF$`. The main session checks that the generated script shows the guard inside the wrapper.
- The message text holds no single quote and no row value; the test pins that.
- Neither migration source, nor either script, contains a `DELETE FROM`, `UPDATE … SET`, `TRUNCATE`, `DeleteData` or `UpdateData` (Story 7).
- Neither contains `suppressTransaction: true` or `CONCURRENTLY` (G3 F402-02): either would run an operation outside EF's transaction, and a later `RAISE` would not undo it.

**The two guard messages (N-4), verbatim:**

- `KeyMembershipsByPersonId.RefusalMessage`:
  > Migration KeyMembershipsByPersonId refused: tenancy.memberships is not empty. Decisya never rewrites or deletes membership rows to change their key (ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).
- `KeyAuditActorByPersonId.RefusalMessage`:
  > Migration KeyAuditActorByPersonId refused: audit.audit_records is not empty. Audit records are append-only and are never rewritten or deleted (ADR-0013, ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).

Why the last sentence: a message that only said "recreate the database" would tell whoever hits it on a database with real records to destroy them. The guard exists exactly for that case (R-INTERIM).

**Scripts** (main session, after backend-dev's edits):
- `dotnet ef migrations script AddTenantsAndMemberships KeyMembershipsByPersonId --idempotent --project … --startup-project src/Decisya.Infrastructure.Migrator --context TenancyDbContext --output deploy/sql/tenancy/<timestamp>_KeyMembershipsByPersonId.sql`;
- `dotnet ef migrations script AddLedgerAccountCorrectDeleteActions KeyAuditActorByPersonId --idempotent … --context AuditDbContext --output deploy/sql/audit/<timestamp>_KeyAuditActorByPersonId.sql`;
- VS 2026 PMC: `Script-Migration -From … -To … -Idempotent -Project … -StartupProject Decisya.Infrastructure.Migrator -Context … -Output …`.

**Development database (BC-7; issue scope item 6).** devops writes `docs/runbooks/development-database.md` with the section `## Recreate the development database empty`, VS 2026 and CLI side by side:
- **Scope: the development database only.** No Decisya stack is deployed today (issue #402, D-008; recorded in the manifest), so only the development database is recreated now. The runbook says so in one line: **recreating a stack database is out of scope for this runbook and stops for its own issue** (G3 F402-01). The dev form below is wrong for a stack: it drops the first-init hardening of `deploy/postgres/init/20-decisya-db.sh:53-58`. So the runbook also records, for that issue only, the stack form verbatim from the init script:
  - `CREATE DATABASE decisya OWNER decisya_migrator;`
  - `REVOKE ALL ON DATABASE decisya FROM PUBLIC;`
  - then, connected to `decisya`: `REVOKE ALL ON SCHEMA public FROM PUBLIC;`

  It also states the G3 fact for Marco: if a deployed stack database exists at the next deploy that carries this merge, it is recreated empty with that stack form **before** the Migrator runs there; otherwise the guard refuses and that stack's Api does not start (safe, but an outage).
- **No password on any command line** (F402-01). Every `psql` and `pg_dump` call runs inside the container as `postgres` over the local socket (`docker exec … psql -U postgres`, no `-h`, no `PGPASSWORD`, no password argument). The runbook says never to add one.
- Step 0: export any synthetic data that is evidence anywhere.
  - `pg_dump -Fc` inside the container to a file under `/tmp`;
  - `docker cp` it to a folder **outside the repository**;
  - then **delete the dump inside the container** (`docker exec decisya-postgres rm -f /tmp/<file>`), because the container is persistent and would otherwise keep the copy (F402-01).
- Step 1: stop the AppHost. The Postgres container (`decisya-postgres`) is persistent and keeps running.
- Step 2: drop and recreate only the `decisya` database, through the container's local socket as `postgres`: `DROP DATABASE decisya WITH (FORCE);` then `CREATE DATABASE decisya;`. This is the dev form: the AppHost's own `AddDatabase` makes the same database owned by the dev superuser, which C-06 allows for dev. VS 2026: *View → Other Windows → Containers*, select `decisya-postgres`, *Terminal* tab. CLI: `docker exec -it decisya-postgres psql -U postgres -c "…"`.
  - Roles are cluster-wide and survive; the Migrator re-applies their passwords and grants.
- **Never use** (F402-01), named in the runbook as a boxed warning: `docker volume rm` on the Postgres volume; `docker compose down -v` (or `--volumes`); removing the volume, or the container with its volumes, from the VS 2026 Containers window. The data volume also holds the Keycloak database, and the realm's users would go with it (G3 R-DEVDB: only this text and the single-database `DROP` protect it).
- Step 3: start the AppHost (VS 2026: F5 on `Decisya.AppHost`; CLI: `dotnet run --project src/Decisya.AppHost`). The Migrator recreates every schema on the empty database. Expect a first-request link and membership for each dev user.
- A note that this is allowed only while every user is synthetic (ADR-0028 decision 13).

### Telemetry and logs

- No new meter, counter, span or log event. `decisya.tenancy.memberships.refused` and events 2100 to 2103, 6000 and 8000/8001 are unchanged.
- `user_id` on Api lines = `HashPerson(PersonId)` for tenant callers, platform admins and message scopes; absent for a tenant-less non-admin and before the person is resolved. BFF lines keep `Hash(sub)`. Correlation between the two moves to `trace_id` (R-LOGPAIR, accepted).
- No metric tag or span attribute is built from a `PersonId` (R-P15).

### Failure behaviour

- A tenant or admin request whose person cannot be resolved: unchanged from #401 (403 or generic 500, before `Set`).
- A module that reads `ICurrentCaller.PersonId` in a scope with no person: `InvalidOperationException` with fixed text. The audit writer turns it into its own fixed refusal and writes no row. `CallerActor` returns false, so the admin command is refused, never attributed to a placeholder.
- Envelope: a non-canonical caller id is refused as `no-caller`; a reserved tenant as `malformed`. Both: `HandlerContinuation.Stop`, no retry, no dead letter, log 6000 and the refusal counter, no handler, no audit row.
- Migration on a non-empty table: `PostgresException` (SQLSTATE `P0001`, message `RefusalMessage`). The Migrator exits non-zero, the AppHost never starts the Api (the Migrator gates it, as today), and nothing changed.

### Public surfaces and behaviour that change, and who is told

These rows are the PR body's breaking-change list (G7 copies the "Breaking change" column verbatim).

| # | Breaking change | Before | After | Affects | Told by |
| --- | --- | --- | --- | --- | --- |
| BC-1 | `ICurrentCaller` and `RequestCaller.Set` | `string UserId`; `PersonId` default member; `Set(resolution, userId, person, isAdmin, mfa)` | only `PersonId` (abstract) and `IsPlatformAdmin`; `Set(resolution, person, isAdmin, mfa)`, which refuses `Invalid`, a missing person for a tenant caller or an admin, and a person for a tenant-less non-admin; R-P23 deleted | every test double and module; test-engineer | PR body |
| BC-2 | `MemberDto` and `GET /api/tenancy/members` | `{ userId, role }`, ordered by `created_at`, `user_id` | `{ role, isCaller }`, ordered by `created_at`, `person_id` | test-engineer; not the SPA | PR body |
| BC-3 | Audit actor | `actor_user_id varchar(255)` (identity id) | `actor_person_id uuid` (person id), check `ck_audit_records_actor` redefined | Marco, security reviewer, EP-14#3 | PR body |
| BC-4 | Membership key | `user_id`, unique `ux_memberships_tenant_user` | `person_id uuid`, unique `ux_memberships_tenant_person`, check `ck_memberships_person_id` | Tenancy race tests (NFR-32 kept) | PR body |
| BC-5 | Envelope caller id | identity id, 1 to 128 characters | canonical person id only, else `no-caller`; an envelope naming a reserved tenant is refused as `malformed` | messaging tests | PR body |
| BC-6 | Log field `user_id` (Api) | keyed hash of the identity id, for every authenticated caller | keyed hash of the person id under `decisya.person_id.v1`; **no `user_id` for a tenant-less non-admin**; the BFF keeps its hash | log readers; correlation moves to `trace_id` | PR body |
| BC-6a | `ILogEnrichmentContext` (public, ServiceDefaults) | `Begin(tenantId, userId)` | + `BeginForPerson(tenantId, PersonId?)`; every implementer must add it | two test doubles (`NoEnrichment` in Audit.Tests and Tenancy.Tests) | PR body |
| BC-7 | Development database | synthetic rows migrate | both migrations refuse a non-empty table; Marco recreates the `decisya` database empty (runbook) | Marco | PR body + runbook |

Additive, not breaking: `ITenantMemberSet`. Unchanged: every HTTP route except `/api/tenancy/members`, the SPA, the BFF, the AppHost, the stack, CI and all grants.

## Decisions

- **N-1 (B401-02, T401-13): keep the link, log the refusal (option (a)).** A link minted under tenant T, where the gate then refuses the caller, stays. The gate's existing refusal is the log: event 2101 `MembershipRefused` (Warning, fixed text), or 2102 after a race, plus `decisya.tenancy.memberships.refused` +1. No new event is needed: since #401, every tenant caller that reaches the gate has a link under the claim's tenant, so each 2101 or 2102 marks exactly this case. Tenancy cannot and must not read IdentityOps to say more.
  - Why it is safe: the link grants nothing and is unique per identity, so it cannot be repeated or amplified. A second request resolves the same person and mints no second link (Story 9, last scenario). Only a realm attribute (the trusted `tenant_id` claim) can cause it, never the caller.
  - Risks:
    - (1) an orphan link sits under a tenant the person does not belong to, until a relink (EP-18 or EP-25) or the identity's closure removes it. Not prevented; bounded at one row per identity.
    - (2) the identity is sticky-refused under any other tenant (R-STICKY-SCOPE, #401).
    - (3) a later feature that treats "links under T" as "T's persons" would touch a non-member's link.
  - Containment of (3), binding on the G2 of EP-12, EP-15, EP-17, EP-18, EP-25, EP-28 and ADR-0026 D-4: "the tenant's persons" is `ITenantMemberSet` (or the memberships' `person_id`), never `identity_links` filtered by `tenant_id`; a closure removes a person's link by its person id, whatever its tenant. Today R-P10 (IdentityOps.Contracts exports exactly five types) makes any new IdentityOps read surface pass through a G2, where this constraint applies.
  - Rejected:
    - **(b) refuse before minting.** The gate keys membership by person id, so it cannot decide before the person exists. Deciding it earlier would need the Api's caller context to read Tenancy before the resolver. That reorders ADR-0028 decision 4 (an ADR change), and Tenancy would need a membership lookup by identity id, which NFR-94 forbids.
    - **(c) delete the link on refusal.** `decisya_identity_ops` has no `DELETE` (ADR-0028 decision 3), and granting it on the request path is the change decision 9 reserves for the closure, with its own G3.
- **N-2: the receive middleware refuses the reserved platform scope** as `malformed`, with no new reason or tag value; R-P11 gains the envelope case. The stamp cannot produce it (an admin's ambient tenant is `None`, and a claim equal to the scope is a 403), so this is defence in depth for the day a transport exists.
- **N-3: R-P08 (d) asserted in full** (the watch item from #401 G6): no `Decisya.Modules.IdentityOps` type takes the ambient `ICurrentTenant`. A signature scan, not a reference scan, because the context's constructor makes every reference scan report the resolver (the reason #401 left it out). See the rule table.
- **N-4: the guard messages** are fixed above.
- **N-5:** with this merge, both halves of the real-user gate exist ("I-1a and I-1b merged", EP-13#8). The guard still only detects (R-INTERIM unchanged until merge, then closed for Tenancy and Audit).
- **N-6: #401's "PersonId throws in a message scope" is amended, not deleted.** The case becomes "`Set` refuses a tenant caller with no person". A new case asserts that the envelope path's `PersonId` equals the header's person.
- **`RequestCaller.Set` is stricter than G1 asks** (preconditions 1 and 3). It turns "a tenant scope without a person" from a late `InvalidOperationException` in a module into an early `ArgumentException` at the one setter. That is the I-1b line of the #334 note ("`person` is null only for a `None` caller that is not a platform admin"), now enforced.
- **The log enrichment gets a second method, not a changed one**, because the BFF keeps hashing the identity id (Q334-1 (a)). Every `Decisya.*` assembly except the BFF and ServiceDefaults is held to the new method by rule (F402-04).
- **R-P20 and `GET /api/whoami`.** ADR-0028 decision 6 keeps whoami returning the caller's own identity id. So the canary sweep checks person ids on every tenant-facing route, and identity ids on every route except that one; on whoami only the caller's own identity id may appear, never another's, and never a person id. G1 Story 6 scenario 2 says "or identity id" without that exception; this note follows the ADR (see Notes).
- **The audit actor check is redefined, not dropped,** so the table never loses a constraint. Memberships get the same nil-UUID check for symmetry and for raw-SQL paths.
- **No new ADR or amendment is needed.** Each choice above applies ADR-0028 decisions 3, 4, 6, 7, 8 and 13 and leaves ADR-0013 and ADR-0024 as ADR-0028 already refines them. N-1 (a) keeps decision 4's order; option (b) would have needed an amendment, which is one reason it is rejected.

## Architecture-test rules to add or change

Scope "LogScope" as in #401 (every `src/**/*.csproj` assembly read with Mono.Cecil). Every IL rule counts closures and expression trees and has a red fixture.

| Id | Rule | Scope | Test class (project, Category) |
| --- | --- | --- | --- |
| R-P03 | `ICurrentCaller` declares exactly `PersonId PersonId` (abstract getter, no setter) and `bool IsPlatformAdmin` (default member returning false); no member returns `string`; a double that supplies only `PersonId` is not an admin | SharedKernel | `ICurrentCallerShapeTests` (SharedKernel.Tests, Unit; amended) |
| R-P05 | No EF-mapped property in any module `DbContext` model is named exactly `UserId`, `ActorUserId`, `Sub`, `Subject`, `IdentityId`, `Email`, `UserName`, `Username` or `DisplayName`, or is of type `IdentitySubject`, except `IdentityLink.IdentityId`. Exact names only: `SubjectId` (audit, an opaque object id under ADR-0013 amendment 1) is allowed. Models built from each context with placeholder options (no connection). Red: a fixture context with a `UserId` property, and one with an `IdentitySubject` property | Tenancy, Entitlements, Ledger, Audit, IdentityOps contexts | `IdentityColumnRuleTests` (ArchitectureTests, Architecture; new) |
| R-P06 | In every `src/Modules/**/Migrations/*ModelSnapshot.cs`, no column is named `user_id`, `actor_user_id`, `sub`, `subject`, `identity_id`, `email`, `user_name`, `username` or `display_name`, except `identity_ops.identity_links.identity_id`. Historical migrations and `*.Designer.cs` are not scanned. Red: a fixture snapshot text | snapshots | `IdentityColumnRuleTests` |
| R-P07 | `AuditEntry` has no member of type `PersonId`/`PersonId?` and none named `Actor*`; `IAuditWriter.AppendAsync` has no such parameter; `AuditWriter` references `ICurrentCaller.get_PersonId` | Audit.Contracts, Audit | `ContractsBoundaryTests` or `AuditModuleBoundaryTests` (amended) |
| R-P08 (d) | In `Decisya.Modules.IdentityOps`: (1) only `ResolverScope` and `IdentityOpsDesignTimeDbContextFactory+DesignTimeCurrentTenant` implement `ICurrentTenant`; (2) the only constructor with an `ICurrentTenant` parameter is `IdentityOpsDbContext`'s; (3) no field or property of any IdentityOps type is of type `ICurrentTenant`. Red: a fixture IdentityOps type with an `ICurrentTenant` constructor parameter, and one with such a field | IdentityOps | `IdentityOpsBoundaryTests` (new fact; its `ICurrentCaller` red fixture moves from `get_UserId` to `get_PersonId`) |
| R-P11 (envelope) | An envelope whose tenant equals `IdentityOpsScopes.Platform` is refused as `malformed` (log 6000, counter tag `malformed`), no handler runs, the scope's caller stays unset. The `get_Platform` reader pin is unchanged (Messaging reads `ReservedScopes.TenantIds`) | Api | `EnvelopeTenantMiddlewareTests` (Api.Tests, Unit; amended) |
| R-P13 | The stamp writes `PersonId.ToCanonicalString()` and nothing else as `decisya-caller-id`, overwriting a caller-supplied value. The receive side refuses as `no-caller`: an upper-case id; braces; leading, trailing or inner spaces; `Guid.Empty`; empty text; a missing header; 35 and 37 characters; an identity-service sub **in a non-canonical form** (see Notes). It sets `ICurrentCaller.PersonId` to the header's person on the valid path, and an audit write in the handler records it | Api messaging | `EnvelopeStampTests`, `EnvelopeStampInnerBusTests`, `EnvelopeTenantMiddlewareTests`, `EnvelopeChainTests` (amended) |
| R-P14 | Under a request and under a message, with a canary person P and a canary sub I: `user_id` equals `HashPerson(P)`, the same value for both; no captured line (stdout JSON and OTLP) contains P (D, N and upper-case forms) or I. `HashPerson(P)` differs from `Hash(P.ToCanonicalString())`. **Label case (F402-04 (b)):** the three labels used under the one key (`decisya.user_id.v1\0` in `UserIdHasher`, `decisya.person_id.v1\0` in `UserIdHasher.HashPerson`, `decisya.bff.ratelimit.session.v1\0` in `SessionPartitionHasher`) are pairwise distinct and none is a prefix of another, read from the three constants (a case in `UserIdHasherTests`). **Static part:** no type in any `Decisya.*` assembly in LogScope except `Decisya.Bff` and `Decisya.ServiceDefaults` references `ILogEnrichmentContext.Begin(String,String)` (F402-04 (a)); `CallerIdentity.get_UserId` is referenced only by `CallerIdentity`, `CallerContextMiddleware` and `WhoAmIEndpointRouteBuilderExtensions`. Red: one fixture each | Api with the real logging pipeline; ServiceDefaults; LogScope | `PersonIdLoggingTests` (Api.Tests, Integration for the request path, Unit where the resolver double suffices); `UserIdHasherTests` (ServiceDefaults.Tests, Unit; new cases); `PersonIdLogInputRuleTests` (ArchitectureTests, Architecture; new) |
| R-P15 | `MeterListener` and `ActivityListener` over **every source the host exports** (G3 F402-03): `Decisya.*`, `Ostium.*`, ASP.NET Core and HttpClient, as registered in `src/Decisya.ServiceDefaults/Extensions.cs:84-102` (or simply all sources), during a canary request and a canary message: no tag value contains P, I or an amount | Api | `PersonIdTelemetryTests` (Api.Tests; new) |
| R-P16 (membership half) | 20 parallel first requests for a new identity, over 20 runs, real Postgres: 1 person id, 1 link, **1 membership** with that person and role Owner, 0 5xx. The gate's race test runs on the person key. A non-23505 failure (for example the new check's 23514) propagates with no second insert | Api host, Tenancy, Postgres | `FirstSignInRaceTests` (Api.Tests, Integration; extended); `TenantMembershipGateRaceTests`, `TenantMembershipGateConstraintMatchingTests` (Tenancy.Tests; amended) |
| R-P17 (membership half) and Story 9 | Identity linked under A, token for B: 403, no membership for P in B, A's row unchanged. Bob (owner of B) lists only B's members; `ITenantMemberSet` under B never returns Alice's person. Audit read under A returns no row of B. The refused non-member (N-1): first and second request each 403, one 2101 per request with no canary in the message, 1 link, 0 memberships for that person | Api host, Tenancy, Audit, Postgres | `IdentityLinkIsolationTests` (Api.Tests, Integration; extended); `TenantMemberSetTests` (Tenancy.Tests, Integration; new); `AuditTenantIsolationTests` (Audit.Tests, Integration; new). Audit has no read surface, so "the Audit read model of tenant A" (Story 9) is the module's own `AuditDbContext` under a `TargetTenant` for A, read inside the test assembly |
| R-P19 | Each migration, on a table with one synthetic row (seeded after migrating to the previous migration with `IMigrator`), through `MigrationRunner.RunAsync`: throws; the innermost `PostgresException` has SQLSTATE `P0001` and `MessageText` equal to `RefusalMessage` and to a pinned copy in the test; columns, indexes, the row and `__EFMigrationsHistory` are unchanged. On empty tables both apply: `person_id`, `ux_memberships_tenant_person`, `actor_person_id`, no `user_id`, no `actor_user_id`; grants as before. Source scan: no `DELETE FROM`, `UPDATE … SET`, `TRUNCATE`, `DeleteData`, `UpdateData`, `suppressTransaction: true` or `CONCURRENTLY` in either migration `.cs` or either script (F402-02), with a red fixture for each of the last two. Each message contains no single quote and names its table, and the runbook file it names has the heading `## Recreate the development database empty`. SHOULD: one case runs each generated script against an empty and a seeded database | Migrator, Postgres; source files | `PersonIdMigrationGuardTests` (Migrator.Tests, Integration; new) |
| R-P20 | Routes read from the Api's `EndpointDataSource`; every route outside `/api/admin`, `/health` and `/alive` needs a canary scenario, or the test fails naming it. Two synthetic tenants with canary subs and real resolved persons (captured in-process, #401 N-3); each route with valid and invalid input; no response body, header or `Location` holds any canary person id (D, N and upper-case forms) or any canary sub, except that `GET /api/whoami` may hold the **caller's own** sub; a response to A holds no value of B. `/api/tenancy/members` items have exactly `role` and `isCaller`. Red: a synthetic route added to the data source fails, named | Api host, real Postgres | `PersonIdExposureTests` (Api.Tests, Integration; new) |
| R-P21 (I-1b step) | Catalogue entries of "Catalogue step"; red: a fixture member named `ActorPersonId` of type `Guid`, logged, is reported as user-identifier; a `PersonId` logged whole passes (masked) | catalogue, `PersonalDataLogRule` | `PersonIdLogRuleTests`, `PersonalDataCatalogueTests` (amended) |
| R-P24 (I-1b step) | Pinned readers of `PersonId.get_Value` and `ToCanonicalString` become exactly: `PersonId`, `PersonIdJsonConverter`, `PersonIdValueConverter`, **`Decisya.Api.Messaging.EnvelopeTenantStamp`**, **`Decisya.ServiceDefaults.Logging.UserIdHasher`**. Stale-entry check over all five | LogScope | `PersonIdValueReaderRuleTests` (amended) |
| R16 (kept) | `ConstructionTimeTenantReadRule.BannedMembers`: replace `get_UserId` with `get_PersonId` on `ICurrentCaller` and on `RequestCaller`, and add `RequestCaller.get_ResolvedPerson`. Without this the rule silently loses its caller half | LogScope | `ConstructionTimeAndChainlessRuleTests` (amended) |
| (Story 2) | `ITenantMemberSet` exports one method; `TenantMemberSet` is internal, unattributed, registered scoped; outside a `Tenant` resolution it returns empty with no query (placeholder connection proves none); under A it returns exactly A's persons. `IgnoreQueryFilters` stays banned by the existing cross-tenant rule | Tenancy | `TenancyModuleBoundaryTests` (amended), `TenantMemberSetTests` |
| (Story 2) | Members list: exactly `role` and `isCaller`, the caller's row true; order by `created_at` then `person_id`; a plain member gets the generic 403 | Api host, Postgres | `TenancyEndpointScenarioTests` (amended) |
| (Story 3) | Writer: the actor is the caller's person; an unresolved person gives the fixed `InvalidOperationException` and no row; the role's `UPDATE`, `DELETE` and `TRUNCATE` fail with 42501; audit ACL unchanged | Audit, Migrator, Postgres | `AuditWriterTests`, `AuditGrantsIntegrationTests` (amended, re-run) |
| (Story 4) | `CallerActor.IsKnown` true for an initialized person, false when `PersonId` throws; no other exception swallowed | Entitlements | `CallerActorTests` (Entitlements.Tests, Unit; new or amended) |
| (Story 8) | `RequestCaller.Set` preconditions 1 to 4 and the once-only rule; a message scope carries a person (N-6); `UserIdReaderFreezeTests` is deleted | Api | `RequestCallerPersonTests` (amended), `CallerContextTests` (amended) |

New NetArchTest or IL boundaries: the identity-column rule (R-P05, R-P06), the ambient-tenant signature scan in IdentityOps (R-P08 (d)), the log-input pin over every `Decisya.*` assembly except Bff and ServiceDefaults (R-P14 static part, F402-04), the two new pinned readers (R-P24). Deleted: R-P23 (`UserIdReaderFreezeTests`).

## Catalogue step (R-P21, I-1b step)

`docs/security/personal-data-catalogue.json` fails on a `Decisya.*` entry that names no existing member. So the architect edits it **after** backend-dev's code exists and before G5's red fixtures, as in #401:
- `user-identifier.members`:
  - remove `Decisya.SharedKernel.Tenancy.ICurrentCaller::UserId`, `Decisya.Modules.Tenancy.Domain.Membership::UserId`, `Decisya.Modules.Tenancy.Contracts.MemberDto::UserId`, `Decisya.Modules.Audit.Domain.AuditRecord::ActorUserId` (the members no longer exist);
  - add `Decisya.Modules.Audit.Domain.AuditRecord::ActorPersonId` and `Decisya.Modules.Tenancy.Domain.Membership::PersonId`;
  - keep `CallerIdentity::UserId`, `WhoAmIResponse::UserId` and `EnvelopeFacts::TryReadCaller` (its out value is now a `PersonId`).
- `user-identifier.memberNames` +: `ActorPersonId`. `UserId` and `ActorUserId` stay: they are names, and they still catch a reintroduced member.
- `maskers` +: `Decisya.ServiceDefaults.Logging.UserIdHasher::HashPerson`.

## Existing tests: meaning versus shape (G5 input)

**Change in meaning** (the assertion's intent changes; G5 records each in the G5 record and the PR body):
- `ICurrentCallerShapeTests`: interim shape to R-P03; "PersonId is a default member that throws" becomes "PersonId is abstract".
- `RequestCallerPersonTests`: the message-scope case (N-6); new preconditions.
- `UserIdReaderFreezeTests`: deleted with R-P23.
- `EnvelopeTenantMiddlewareTests`, `EnvelopeStampTests`, `EnvelopeStampInnerBusTests`, `EnvelopeChainTests`, `ProbeMessaging`: caller id is the canonical person id; acceptance rules; reserved tenant; handler reads `PersonId`.
- `TenancyEndpointScenarioTests`: members body (BC-2).
- `AuditWriterTests`; `EntitlementsAuditTests.The_actor_is_the_ambient_callers_user_id` (and its column list); `AdminEndpointsPostgresTests`, `AdminKeycloakTests` (`actor_user_id = AdminSub` becomes `actor_person_id` = the admin's person captured in-process, and no column equal to the sub).
- `TenancyUserIdMaskingTests`, `AuditActorUserIdMaskingTests` (#230): the masked members are now `Membership.PersonId` and `AuditRecord.ActorPersonId` (masked by the type); the `MemberDto` case becomes "`MemberDto` carries no id member".
- `PersonalDataLogRuleTests` (the case that finds `ICurrentCaller::UserId` read in `TenantMembershipGate`): move to a member that still exists, for example `CallerIdentity::UserId`.
- `CallerContextTests` log assertions: a tenant-less non-admin's lines carry no `user_id`.

**Change in shape only** (same meaning, new member names, types or columns):
- `TestCurrentCaller` (TestInfrastructure; suggested: `PersonId? Person` defaulting to a fixed `PersonId.From(…)`, `PersonId PersonId => Person ?? throw …`) and `StubCurrentCaller` (Tenancy.Tests).
- Every `RequestCaller.Set` call: `AdminMfaPolicyTests`, `CallerContextTests`, `EnvelopeStampInnerBusTests`, `EnvelopeStampTests`, `EnvelopeTenantMiddlewareTests`, `MessagingHost`, `TenantDbContextUseTimeTests`. A tenant or admin caller now needs a person.
- `TenantMembershipGateTests`, `TenantMembershipGateRaceTests`, `TenantMembershipGateConstraintMatchingTests`, `TenancyIsolationTests`: person key and index name (NFR-32 unchanged).
- Raw SQL on `audit.audit_records`: `AuditGrantsIntegrationTests`, `EntitlementsRoleIntegrationTests`, `LedgerRoleIntegrationTests`, `EntitlementsHarness`, `LedgerHarness` (`actor_person_id uuid`; the grant meaning is unchanged).
- `LedgerAuditTests`, `LedgerDeleteScenarioTests`: actor value source.
- `TenancyPipelineIntegrationTests`, `AdminMfaPolicyTests` (hashed `user_id` present): the hash input is now the person.
- `NoEnrichment` in `Audit.Tests/TestSupport/MaskedLogLine.cs` and `Tenancy.Tests/TestSupport/MaskedLogLine.cs`: add `BeginForPerson`.
- `IdentityOpsBoundaryTests` red fixture: `get_UserId` to `get_PersonId`.
- `ConstructionTimeTenantReadRule` banned list (see R16 above; shape, but it must keep its meaning).
- `PersonIdValueReaderRuleTests`, `PersonIdLogRuleTests`, `PersonalDataCatalogueTests`: new pins and entries.

**Unchanged:** ServiceDefaults hasher, formatter and enrichment tests of the string form (the BFF's path), all BFF tests, `ConcurrencyConflictHttpRoundTripTests`, `ProductionRealmImportTests` (Keycloak's own columns).

## Order of work for G4

1. **backend-dev:** SharedKernel (`ICurrentCaller`); ServiceDefaults (`HashPerson`, `BeginForPerson`); Tenancy (entity, context, gate, role reader, owner handler, endpoints, `MemberDto`, `ITenantMemberSet` and its registration); Audit (record, context, writer, contract doc); Entitlements (`CallerActor`). The module and ServiceDefaults projects build after this step; the Api does not yet.
2. **Main session:** the two `dotnet ef migrations add` commands (the Migrator startup project does not reference the Api, so it builds).
3. **backend-dev:** hand-edit both migrations (guard first, scaffolded defaults removed, `Down` guard, header notes, `RefusalMessage` constants).
4. **Main session:** the two `dotnet ef migrations script --idempotent` commands into `deploy/sql/tenancy/` and `deploy/sql/audit/`; check that each script shows the `$guard$` block inside EF's wrapper.
5. **identity-dev:** `RequestCaller` and `CallerContextMiddleware`.
6. **backend-dev:** `Decisya.Api/Messaging` (`EnvelopeFacts`, `EnvelopeTenantStamp`, `EnvelopeTenantMiddleware`, `EnvelopeRefusalReason` docs).
7. **Main session:** build the `src` projects with `-warnaserror` (Api, Bff, Migrator, AppHost, ServiceDefaults and modules; for example `dotnet build src/Decisya.Api -warnaserror` and `dotnet build src/Decisya.Infrastructure.Migrator -warnaserror`). The full solution does not compile until G5: the test projects use the removed members. That is expected and is not a production-code regression.
8. **Architect:** the catalogue step.
9. **devops:** `docs/runbooks/development-database.md`.
10. **Marco** (before running the AppHost on this branch): the runbook step. Testcontainers databases start empty, so CI and G5 need nothing.
11. **G5 (test-engineer):** the doubles and the shape changes first, so the solution compiles; then the meaning changes; then the new rules; then `dotnet build -warnaserror` and `dotnet test` in full (Integration included: Tenancy, Audit, Migrator and Api touch Postgres).

## Decisions for Marco

None. G1 left N-1 to N-6 to G2, and each is decided above within ADR-0028. The development-database recreation is Marco's already-decided Q-3 (a); only its runbook step is new. Nothing here changes an ADR or a CLAUDE.md invariant.

## Notes (not blocking)

- **N-A (G3, G5): the receive check is syntax, not provenance.** Keycloak's own user ids are random lower-case UUIDs, so a local user's `sub` is also a valid canonical `PersonId` text. The receive side cannot tell them apart. What keeps a sub out of the header is provenance: the only writer is the in-process stamp, which overwrites any caller-supplied value with `PersonId.ToCanonicalString()`, and no transport exists (MediatorOnly). So G1 Story 4's example "an identity service id (a sub claim)" holds only for a sub in a non-canonical form (upper case, or a federated `f:…` id); G5 uses such a form and says so. When #243 item 231-1 adds a durable store or transport, its G2 and G3 must treat the header as attribution from a trusted stamp, as ADR-0024 point 4 already says, and not as proof of a person.
- **N-B (G1, G5): Story 9's "warning with no identity, tenant or person value"** is read as "the message text and its state hold none". Like every Api line, the 2101 line still carries the enrichment fields `tenant_id` and the hashed `user_id` (CLAUDE.md observability rules). G5 asserts that no raw P, no raw I and no tenant value appears in the message or its state.
- **N-C (G1, G5): Story 6 and whoami.** See the R-P20 decision: the caller's own identity id on `GET /api/whoami` is the one allowed identity id (ADR-0028 decision 6).
- **N-D (G7): BC-6 has a second half.** A tenant-less non-admin's Api lines lose `user_id`. No such caller exists in the dev realm except by misconfiguration, but the PR body names it.
- **N-E (EP-04#5 G2):** `ITenantMemberSet` returns the ambient tenant's set; EP-04 computes "you / member / formerMember" against it and `ICurrentCaller.PersonId` (R-P22). It is a set, not a list: no order and no count is promised beyond the set.
- **N-F (#243, observation):** event id 2101 is still shared by `TenantMembershipGateLog` and `EntitlementAuthorization` (#401 N-6). Not touched; N-1 relies on the gate's category plus id.
- **N-G:** the per-issue notes `tenancy-module.md`, `audit-module.md` and `230-pii-log-arguments.md` describe the old columns as records of their issues. They are not rewritten; ADR-0028 and this note are the current pointers.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #402 -->
