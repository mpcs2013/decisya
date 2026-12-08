# Architecture note – a pseudonymous internal person id (issue #334, OQ-39)

## Context

Issue #334 decides how Decisya names a person in the records it keeps. It makes no code or test change: G4 and G5 are skipped (manifest `docs/ai/pipeline/334.md`, Marco 2026-12-08). The decision changes three things, so this note is the full form, never N/A (architect addendum: a tenancy or data-flow change always gets the full note):
- the member key in Tenancy;
- the audit actor;
- the caller every module sees.

- Requirements: [`docs/requirements/334-person-id.md`](../requirements/334-person-id.md) (G1 PASS-WITH-NOTES): P-1 to P-11, Stories 1 to 7, Marco's decisions D-1 to D-3 of 2026-12-08, notes N-2 to N-5; NFR-94 to NFR-96 in `docs/requirements/nfr.md`.
- Decision: **[ADR-0028](../adr/0028-pseudonymous-internal-person-id.md)**, Accepted (Marco, 2026-12-08), with residuals R-LOGPAIR, R-CLOSURE-TAIL and R-INTERIM accepted at their full scope. The dated pointers it names under "Changes to earlier decisions" were written on 2026-12-08, into ADR-0012, ADR-0024 and ADR-0026. ADR-0028 decides:
  - a random version-4 `PersonId`, minted only by `Decisya.Modules.IdentityOps` at the first authenticated Api request;
  - one link row per person in `identity_ops.identity_links`, unique in both directions;
  - per-request resolution in the Api's caller context;
  - `ICurrentCaller.UserId` replaced by `ICurrentCaller.PersonId`;
  - the person id as the member key, the audit actor, the envelope caller and the input of the hashed `user_id` log field;
  - an HTTP boundary that refuses a person id;
  - the closure table;
  - the identity-change rule;
  - migrations that refuse non-empty tables.
- Marco's answers of 2026-12-08: "Q-1 (a), Q-2 split into two, Q-3 (a)". They are recorded in "Questions answered by Marco" below and in ADR-0028's "Decided" section:
  - admins' links live in a reserved platform scope;
  - two implementation issues, I-1a and I-1b;
  - the migrations refuse non-empty tables.
- Builds on: ADR-0026 (IdentityOps owns the link; closure sequence, decision 10, whose step 4 ADR-0028 decision 9 extends), ADR-0013 (the writer reads the actor itself; append-only), ADR-0012 point 6 (a scope passed into a Contracts query; extended to one write by ADR-0028 decision 4), ADR-0024 (envelope tenant and caller; points 3 and 4 refined), ADR-0005 (modules and Contracts), ADR-0001 (tenancy).
- Current state, read on 2026-12-08:
  - `Membership.UserId` and `ux_memberships_tenant_user` (`src/Modules/Tenancy/Decisya.Modules.Tenancy/Domain/Membership.cs`, `Application/TenantMembershipGate.cs`);
  - `MemberDto(string UserId, string Role)` (`src/Modules/Tenancy/Decisya.Modules.Tenancy.Contracts/MemberDto.cs`);
  - `AuditRecord.ActorUserId` and the writer's `caller.UserId` (`src/Modules/Audit/Decisya.Modules.Audit/Domain/AuditRecord.cs`, `Application/AuditWriter.cs`);
  - `ICurrentCaller.UserId` (`src/Decisya.SharedKernel/Tenancy/ICurrentCaller.cs`), set once by `CallerContextMiddleware` through `RequestCaller.Set`;
  - the envelope caller id in `EnvelopeTenantStamp` and `EnvelopeTenantMiddleware`;
  - the Ledger stores no person;
  - the SPA does not call `GET /api/tenancy/members` (`src/Decisya.Web/src/api/tenancy.ts` calls `/api/tenancy/me` only).

## C4 excerpt (target, after the implementation issues I-1a and I-1b)

```mermaid
flowchart LR
  U(["Person's browser<br/>(cookie only; never a person id)"])
  OP(["Operator workstation<br/>(device-bound level)"])

  subgraph stack["Decisya stack"]
    BFF["Decisya.Bff<br/>session by identity id (unchanged)<br/>logs hash the identity id"]
    subgraph API["Decisya.Api"]
      CC["Authentication: CallerContextMiddleware<br/>1. validate identity and tenant claim<br/>2. scope: claim tenant, or the platform scope for an admin<br/>3. IPersonResolver.ResolveOrProvisionAsync<br/>4. RequestCaller.Set(resolution, PersonId, ...)<br/>5. log user_id = keyed hash of the PersonId"]
      HTTPJ["HTTP JSON options<br/>NEW: refusing converter for PersonId"]
      IDO["NEW Modules.IdentityOps (link + resolver only)<br/>mints PersonId (v4) once per person<br/>identity_links: person id, identity id"]
      TEN["Modules.Tenancy<br/>membership key: (tenant_id, person_id)<br/>members list: role + IsCaller, no id"]
      LED["Modules.Ledger<br/>EP-04: created_by / last_edited_by = PersonId<br/>wire: You / Member / FormerMember"]
      AUD["Modules.Audit (IAuditWriter)<br/>actor = ICurrentCaller.PersonId"]
      ADM["Modules.Admin<br/>device-bound; the only display of a person id (D-1)"]
      WOL["Wolverine stamp and receive middleware<br/>caller id = canonical PersonId"]
    end
    PG[("Postgres<br/>NEW identity_ops.identity_links (decisya_identity_ops: SELECT, INSERT)<br/>tenancy.memberships.person_id<br/>audit.audit_records.actor_person_id")]
  end

  U -- "cookie" --> BFF -- "Bearer (sub, tenant_id)" --> CC
  OP -- "/api/admin" --> BFF
  CC -- "IdentityOps.Contracts: IPersonResolver(scope, IdentitySubject)" --> IDO
  CC --> TEN
  TEN -- "Tenancy.Contracts: ITenantMemberSet (EP-04)" --> LED
  LED -- "Audit.Contracts" --> AUD
  TEN --> PG
  IDO -- "decisya_identity_ops" --> PG
  AUD -- "INSERT only (ADR-0013)" --> PG
  LED --> WOL
  ADM -- "audited admin read (EP-14#3)" --> AUD
```

The first sign-in and the race (decision 2, NFR-96):

```mermaid
sequenceDiagram
  participant C as CallerContextMiddleware (Api)
  participant R as IdentityOps resolver
  participant L as identity_ops.identity_links
  participant G as TenantMembershipGate (Tenancy)
  participant M as tenancy.memberships
  C->>C: identity valid; resolution = claim tenant T
  C->>R: ResolveOrProvisionAsync(For(T) as passed, subject)
  R->>L: select person_id where identity_id = subject (filter: tenant T)
  alt found
    L-->>R: P
  else none
    R->>L: insert (T, P = PersonId.New(), subject, now, now)
    alt 23505 on ux_identity_links_identity (a parallel request won)
      R->>L: re-read under T
      L-->>R: P (the winner's)
      Note over R,L: none under T means the identity is linked elsewhere: Refused, generic 403
    end
  end
  R-->>C: Resolved or Provisioned (P)
  C->>C: RequestCaller.Set(resolution, P, isAdmin, mfa) exactly once
  C->>G: next: membership gate (unchanged order)
  G->>M: tenant first, then membership by (T, P); 23505 on ux_memberships_tenant_person re-reads
```

## Boundaries and contracts

### Contracts types / messages

Everything below is new or changed in the implementation issues I-1a and I-1b; each heading names its issue. The EP-04 items are EP-04#5's. Each signature is exact; G4 makes no design choice.

**`Decisya.SharedKernel` (new namespace `Decisya.SharedKernel.Identity`; I-1a)**

```csharp
namespace Decisya.SharedKernel.Identity;

/// A person's internal id (ADR-0028). Random version-4 UUID; never derived from any personal value.
[Sensitive]
[JsonConverter(typeof(PersonIdJsonConverter))]
public readonly struct PersonId : IEquatable<PersonId>
{
    /// Throws InvalidOperationException when !IsInitialized.
    public Guid Value { get; }

    /// False only for default(PersonId).
    public bool IsInitialized { get; }

    /// Guid.NewGuid() (version 4). Called only in Decisya.Modules.IdentityOps (rule R-P01).
    public static PersonId New();

    /// Throws PersonIdFormatException for Guid.Empty.
    public static PersonId From(Guid value);

    /// Exactly 36 characters, lower-case canonical "D" form, not Guid.Empty, and the parsed value's
    /// ToCanonicalString() equals the input ordinally. No trimming. No string overload and no
    /// IParsable<PersonId>, so the type is never route-, query- or header-bindable.
    public static bool TryParse(ReadOnlySpan<char> value, out PersonId personId);

    /// The canonical lower-case "D" text. Throws InvalidOperationException when !IsInitialized.
    /// For the envelope stamp and the converters only.
    public string ToCanonicalString();

    /// Always "***", initialized or not. Never the value.
    public override string ToString();

    public bool Equals(PersonId other);
    public override bool Equals(object? obj);
    public override int GetHashCode();
    public static bool operator ==(PersonId left, PersonId right);
    public static bool operator !=(PersonId left, PersonId right);
}

/// Fixed message; never carries the input.
public sealed class PersonIdFormatException : FormatException;

/// Reads and writes the canonical text (TryParse rules; a non-canonical or empty input throws
/// JsonException with a fixed message). Used for in-process and, later, durable message bodies.
/// Every HTTP serializer options instance overrides it with the refusing converter below.
public sealed class PersonIdJsonConverter : JsonConverter<PersonId>;

/// The HTTP boundary (ADR-0028 decision 6): Write and Read throw InvalidOperationException with a
/// fixed message. Added to the Converters of every HTTP JsonSerializerOptions: the Api's
/// ConfigureHttpJsonOptions and every endpoint group's own options (today Modules.Admin's
/// AdminJson.Options). Precedence in System.Text.Json: a property-level [JsonConverter] first,
/// then the options' converters, then the type's [JsonConverter]. So this converter beats the
/// type's, and R-P12 bans a property-level [JsonConverter] on any PersonId member (G3 M334-01 (a)).
public sealed class PersonIdRefusingJsonConverter : JsonConverter<PersonId>;
```

`Decisya.SharedKernel.Tenancy.ICurrentCaller` (changed in two steps):

```csharp
public interface ICurrentCaller
{
    /// The resolved person of the current request or job (ADR-0028 decision 4). Throws
    /// InvalidOperationException when none is resolved: before CallerContextMiddleware or the
    /// envelope middleware set it, or for a tenant-less caller that is not a platform admin.
    PersonId PersonId { get; }              // added in I-1a

    bool IsPlatformAdmin => false;          // unchanged
}
// I-1a keeps string UserId { get; } beside PersonId. I-1b removes it (breaking).
```

**The interim state (between the merges of I-1a and I-1b):**
- HTTP scopes set both `UserId` and `PersonId`.
- Message scopes still set only `UserId` from the envelope, so `PersonId` throws there until I-1b changes the envelope.
- Nothing reads `PersonId` in I-1a outside its own tests.
- Rule R-P23 freezes the readers of `UserId`.

**`Decisya.Infrastructure.Persistence`**

```csharp
namespace Decisya.Infrastructure.Persistence;

/// The one EF Core mapping of PersonId to a Postgres uuid. Refuses to write an uninitialized value.
public sealed class PersonIdValueConverter : ValueConverter<PersonId, Guid>;
```

**`Decisya.Modules.IdentityOps.Contracts` (new project, I-1a)**

```csharp
namespace Decisya.Modules.IdentityOps.Contracts;

/// Called only by Decisya.Api.Authentication.CallerContextMiddleware (rule R-P02).
public interface IPersonResolver
{
    /// scope: the resolution the middleware computed from the validated tenant claim, or the
    /// platform scope it mints for a platform admin. Kind != Tenant throws
    /// InvalidOperationException before any query (ADR-0012 point 6). Finds the link under the
    /// scope's tenant, or inserts one with PersonId.New(). One unique violation on
    /// ux_identity_links_identity is caught by name and re-read once. Any other failure propagates.
    Task<PersonResolution> ResolveOrProvisionAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken);
}

public enum PersonResolutionStatus { Resolved = 1, Provisioned = 2, Refused = 3 }

/// Person is uninitialized when Status is Refused (the identity is linked under another scope).
public readonly record struct PersonResolution(PersonResolutionStatus Status, PersonId Person);

/// The validated sub claim, as the resolver's only input that names an identity.
[Sensitive]
public readonly struct IdentitySubject : IEquatable<IdentitySubject>
{
    /// 1 to 255 characters, no control character, no leading or trailing whitespace.
    public static bool TryCreate(string? validatedSub, out IdentitySubject subject);

    /// Read only inside Decisya.Modules.IdentityOps (rule R-P02).
    public string Value { get; }

    /// Always "***".
    public override string ToString();

    public bool Equals(IdentitySubject other);
    public override bool Equals(object? obj);
    public override int GetHashCode();
}

/// The reserved scope of platform admins' links only (Marco, 2026-12-08, Q-1 (a)). A tenant id
/// with no tenant. End users' links use their home tenant. The middleware refuses a token whose
/// tenant_id claim equals it (rule R-P11).
public static class IdentityOpsScopes
{
    public static readonly TenantId Platform; // a fixed version-4 value, chosen once in I-1a and documented
}
```

- `PersonResolution` holds a `PersonId`, so its synthesized `ToString` prints `***` for it.
- The ADR-0026 note's later surface (`IIdentityOperations`, `IIdentityFacts`, `IEnrolmentTickets` and the messages) is **not** added in I-1a or I-1b. ADR-0026's D-4 adds it.
- The ADR-0026 note's rule "no public member carries an identity id" gains exactly one exception: `IdentitySubject`, and the parameter of `IPersonResolver.ResolveOrProvisionAsync`.

**`Decisya.Modules.Tenancy.Contracts` (I-1b)**

```csharp
// Changed (breaking): was MemberDto([property: Sensitive] string UserId, string Role).
/// One row of GET /api/tenancy/members. Role is "Owner" or "Member". IsCaller is true for the
/// caller's own membership. Carries no person id (ADR-0028 decision 6).
public sealed record MemberDto(string Role, bool IsCaller);

// New in I-1b, a building block for EP-04#5 (Marco, 2026-12-08, Q-2).
/// The ambient tenant's current members (ADR-0028 decision 6). Runs no query and returns an empty
/// set unless the ambient resolution is Tenant. Returns a fact only (ADR-0012 point 6 shape).
public interface ITenantMemberSet
{
    Task<IReadOnlySet<PersonId>> GetCurrentAsync(CancellationToken cancellationToken = default);
}
```

`GET /api/tenancy/members` orders by `created_at`, then `person_id` (server side only).

**`Decisya.Api` (identity-dev lane; not a Contracts project)**
- **I-1a:** `RequestCaller.Set(TenantResolution resolution, string userId, PersonId? person, bool isPlatformAdmin, bool hasMfaLevel = false)`.
  - It is still called exactly once per request or job.
  - `person` is null for a `None` caller that is not a platform admin, and for a message scope until I-1b.
  - `ICurrentCaller.PersonId` throws while it is null.
- **I-1b:** `RequestCaller.Set(TenantResolution resolution, PersonId? person, bool isPlatformAdmin, bool hasMfaLevel = false)`.
  - The `userId` parameter and its field are removed. The identity id is no longer stored on `RequestCaller`.
  - `person` is null only for a `None` caller that is not a platform admin.
- **I-1a:** `CallerContextMiddleware` resolves the person, as in the sequence above, including the platform scope for a platform admin and the 403 for a claim equal to it.
- **I-1a:** `ConfigureHttpJsonOptions` adds `PersonIdRefusingJsonConverter` (SharedKernel). `Modules.Admin`'s `AdminJson.Options` adds it too (backend-dev). Any later endpoint group with its own options does the same, and R-P12 checks each one.
- **I-1b:** the log enrichment hashes the person id. `EnvelopeTenantStamp` writes `PersonId.ToCanonicalString()` as the `decisya-caller-id` header.
- **I-1b:** `EnvelopeFacts.TryReadCaller` accepts only a canonical person id. Anything else is refused as `no-caller`.

**EP-04 (decision 5 c; for EP-04's G2 to adopt as written)**
- The entry entity: `PersonId CreatedBy { get; }` and `PersonId LastEditedBy { get; private set; }`. Columns are `uuid not null`. The handler sets them from `ICurrentCaller.PersonId` only.
- The wire: `"createdBy"` and `"lastEditedBy"`, each a string enum with the values `"you"`, `"member"` and `"formerMember"`. The server computes it against `ICurrentCaller.PersonId` and `ITenantMemberSet`. EP-04's G2 names the C# enum. No request DTO has a creator or editor field.

**Messages (Wolverine).** No new message in I-1a or I-1b. In I-1b the envelope's caller id changes value (ADR-0028 decision 8). Message bodies may carry `PersonId` through `PersonIdJsonConverter`, for example ADR-0026's later `IdentityOperationSettled`.

**Version and compatibility rule.**
- I-1a breaks nothing: it only adds.
- `MemberDto` and the removal of `ICurrentCaller.UserId` are breaking changes. They are named in ADR-0028's Consequences, I-1b's G1 and its PR body. Affected: the test-engineer, and anyone reading the members list. The SPA is not affected.
- After each merge, `IdentityOps.Contracts` (from I-1a) and `ITenantMemberSet` (from I-1b) are additive only, like every Contracts project. An enum value is never renumbered.
- `PersonId`'s canonical text form never changes, because stored envelopes and audit rows depend on it.

### Reference rules

| Assembly | May reference (Decisya) | Must not reference |
| --- | --- | --- |
| `Decisya.Modules.IdentityOps` | its Contracts, `Decisya.SharedKernel`, `Decisya.Infrastructure.Persistence` (`Decisya.Modules.Audit.Contracts` arrives with ADR-0026 D-4 or EP-14) | any other module's implementation, `Microsoft.AspNetCore*`, `NodaTime.SystemClock` |
| `Decisya.Api` | `Decisya.Modules.IdentityOps.Contracts` (only from `Decisya.Api.Authentication`) | `Decisya.Modules.IdentityOps` except the composition root's module registration, as for every module today |
| every other module, `Decisya.Bff` | — | `Decisya.Modules.IdentityOps*` |

### Schema, roles and composition

- **New schema `identity_ops`, table `identity_links`:**
  - columns: `tenant_id uuid not null`, `person_id uuid not null`, `identity_id text not null` with a check of length 1 to 255, `created_at timestamptz not null`, `linked_at timestamptz not null`;
  - primary key `person_id`;
  - `ux_identity_links_identity` unique on (`identity_id`);
  - `ix_identity_links_tenant_person` on (`tenant_id`, `person_id`);
  - the entity is `ITenantScoped`.
- **New role `decisya_identity_ops`:** `USAGE` on `identity_ops`, and `SELECT` and `INSERT` on `identity_links`. No `UPDATE` or `DELETE` until the relink and removal issues. Nothing in any other schema. No other role holds anything in `identity_ops`.
- **Composition:**
  - the Migrator gets the role, its password parameter and the grant step;
  - the AppHost gets an `identity-ops-db-password` parameter and `ConnectionStrings__identity_ops` for the Api only;
  - the deployable stack gets a Compose file secret for the same password.

  The pattern is #341's `decisya_ledger`.
- **Telemetry:** `ActivitySource` and `Meter` `Decisya.IdentityOps`, with two tagless counters:
  - `decisya.identity_ops.persons.provisioned`;
  - `decisya.identity_ops.persons.refused` (G3 F334-03). Each `Refused` also writes one fixed-text warning log line, with no identity or tenant value. The hashed `user_id` is absent at that point, which is correct.

  No person id, identity id or tenant id goes in any attribute.
- Everything above lands in **I-1a**. Everything below lands in **I-1b**.
- **`tenancy.memberships`:** `user_id` is dropped and `person_id uuid not null` added. `ux_memberships_tenant_user` becomes `ux_memberships_tenant_person` on (`tenant_id`, `person_id`).
- **`audit.audit_records`:** `actor_user_id` is dropped and `actor_person_id uuid not null` added. The grants are unchanged (ADR-0013 point 2 and amendment 1 point 6).
- **Migration guards (Marco, 2026-12-08, Q-3 (a)):** both migrations start with a check that the table is empty. If it is not, they throw with a fixed message naming the table and the fresh-database step. They contain no `DELETE`, `UPDATE` or `TRUNCATE`.
  - The development database is recreated empty while every user is synthetic.
  - No deployed stack exists yet (`docs/compliance/phase-0-exit.md` item 1). If one exists by then, the same rule applies.

### Public surfaces that change, and who is told

| Surface | Before | After | Affects | Told by |
| --- | --- | --- | --- | --- |
| `ICurrentCaller` (SharedKernel) | `string UserId` | `PersonId PersonId` (added in I-1a; `UserId` removed in I-1b) | every module and test double that reads the caller | ADR-0028, I-1b G1 and PR body |
| `MemberDto` and `GET /api/tenancy/members` | `{ userId, role }` | `{ role, isCaller }` | the test-engineer (`TenancyEndpointScenarioTests` and others); not the SPA | same |
| Audit actor | `actor_user_id text`, the identity id | `actor_person_id uuid`, the person id | Marco, the security reviewer, the future admin audit read (EP-14#3) | same; the G7 PR body |
| Membership key | (`tenant_id`, `user_id`) | (`tenant_id`, `person_id`) | Tenancy race tests (NFR-32 kept) | same |
| Envelope caller id | the identity id, 1 to 128 characters | the canonical person id | the messaging tests | same |
| `user_id` log field | keyed hash of the identity id | keyed hash of the person id | log readers; BFF and Api correlation moves to `trace_id` | same; the observability runbook if it names the input |
| Development database (no deployed stack exists yet) | synthetic rows | recreated empty while every user is synthetic (Q-3 (a)) | Marco | I-1b PR body and runbook step (VS 2026 and CLI) |

All rows except `ICurrentCaller`'s addition change in I-1b; I-1a breaks nothing.

## Decisions

- Option 1 of ADR-0028: Decisya mints the id, IdentityOps holds the only link, and the Api resolves per request. Rejected: an identity-service attribute or claim, a keyed hash, a link in Tenancy, a per-space id, rewriting audit rows. **ADR-0028.**
- Format (f1), a random version-4 UUID, because a version-7 id reveals the sign-up instant (P-3). **ADR-0028.**
- `ICurrentCaller.UserId` is removed, so no module can read the identity id. **ADR-0028 decision 4.**
- The HTTP boundary refuses `PersonId` through an options converter, which beats the type's converter. A property-level `[JsonConverter]` would beat both, so R-P12 bans it. R-P24 pins every reader of `Value` and `ToCanonicalString()`, and R-P20 sweeps every tenant-facing route. **ADR-0028 decisions 1 and 6 (G3 M334-01).**
- Before a link is removed, the person's BFF sessions are ended again, and the removal then waits at least the longest accepted token lifetime plus clock skew, counted from that second session end. The second session end comes after the deletion is confirmed, or, under ADR-0026 option (d), after the manual step is recorded. IdentityOps refuses an earlier removal on either path. This extends ADR-0026 decision 10 step 4 and is a constraint on the G2 of ADR-0026 D-4, of D-9 and of EP-12; I-1a and I-1b do not change. **ADR-0028 decisions 2 and 9 (G3 M334-02, G6-334-01).**
- The BFF keeps its hashed `user_id`, and the log pairing is stated at full scope (Q334-1 (a)). The real-user gate is procedural, through EP-13#8's release-blocker list (Q334-2 (a)). **ADR-0028 decisions 7 and 13, "Decided".**
- The closure table, pseudonymous and not anonymous, no audit row changed, and room for D-2's retention role. **ADR-0028 decisions 9 and 10.**
- The relink is defined, but built by the first issue that needs it. **ADR-0028 decision 11.**
- The envelope caller id becomes the person id. **ADR-0028 decision 8, refining ADR-0024.**
- The IdentityOps module pair is brought forward from ADR-0026 D-4, with the link and the resolver only. **No new ADR needed:** ADR-0026 already places the link there and left its creation to OQ-39's design.
- Marco, 2026-12-08:
  - admins' links live in a reserved platform scope; end users keep home-tenant links (Q-1 (a));
  - two implementation issues, split at the `ICurrentCaller` seam (Q-2);
  - the migrations refuse non-empty tables (Q-3 (a)).

  **ADR-0028, "Decided".**

## Architecture-test rules to add

Test classes are proposed names, except where marked existing. I-1a and I-1b are the implementation issues outlined below.

| Id | Rule | Scope (assemblies, files) | Test class | Issue |
| --- | --- | --- | --- | --- |
| R-P01 | `PersonId.New()` is referenced only in `Decisya.Modules.IdentityOps`. Red fixture: a module that calls it | all `Decisya.*` assemblies (IL method-reference scan) | `PersonIdMintRuleTests` (new, `Decisya.ArchitectureTests`) | I-1a |
| R-P02 | `IPersonResolver`, `IdentitySubject.TryCreate` and `IdentitySubject.Value` are referenced only by `Decisya.Api.Authentication.CallerContextMiddleware` (the first two) and inside `Decisya.Modules.IdentityOps` (`Value`) | all `Decisya.*` assemblies, Api included | `PersonResolverReachabilityTests` (new) | I-1a |
| R-P03 | `ICurrentCaller` declares exactly `PersonId PersonId` and `bool IsPlatformAdmin`, and no member returns `string` | `Decisya.SharedKernel` | `ICurrentCallerShapeTests` (existing, amended) | I-1b (I-1a amends the test to `UserId` plus `PersonId` plus `IsPlatformAdmin`) |
| R-P04 | `PersonId` shape: `[Sensitive]` on the type; `ToString()` is `***` for initialized and default values; no `TryParse(string, …)` overload and no `IParsable<PersonId>`; `TryParse` refuses upper case, braces, whitespace, `Guid.Empty`, 35 and 37 characters and the `0x` forms; `New()` yields version 4; the JSON converter round-trips canonical text and refuses everything else with a fixed message; the refusing converter throws on write and read | `Decisya.SharedKernel` | `PersonIdTests` (new, `Decisya.SharedKernel.Tests`, Unit) | I-1a |
| R-P05 | NFR-94, model side: no EF-mapped property outside `Decisya.Modules.IdentityOps` is named `UserId`, `ActorUserId`, `Sub`, `Subject`, `IdentityId`, `Email`, `UserName`, `Username` or `DisplayName`, or is of type `IdentitySubject`. In `IdentityOps`, only `IdentityLink.IdentityId` is | every module `DbContext` model | `IdentityColumnRuleTests` (new) | I-1b |
| R-P06 | NFR-94, schema side: in every module's current model snapshot (the schema after all migrations), no column is named `user_id`, `actor_user_id`, `sub`, `subject`, `identity_id`, `email`, `user_name`, `username` or `display_name`, except `identity_ops.identity_links.identity_id`. Historical migrations that once created `user_id` or `actor_user_id` are not scanned | `src/Modules/**/Migrations/*ModelSnapshot.cs` | `IdentityColumnRuleTests` | I-1b |
| R-P07 | `AuditEntry` has no member of type `PersonId` or named `Actor*`, and `IAuditWriter.AppendAsync` has no such parameter (Story 2: a caller cannot choose the actor) | `Decisya.Modules.Audit.Contracts` | `ContractsBoundaryTests` (existing, amended) | I-1b |
| R-P08 | Module boundary: no assembly other than the composition root depends on `Decisya.Modules.IdentityOps`. IdentityOps references among `Decisya.*` exactly its Contracts, SharedKernel and Infrastructure.Persistence; no `Microsoft.AspNetCore*`, no `NodaTime.SystemClock` | `ArchitectureScope` plus Api and BFF | `ModuleBoundaryTests` (existing, scope gains the module), `IdentityOpsBoundaryTests` (new; the ADR-0026 note's rows, narrowed to I-1a's surface) | I-1a |
| R-P09 | Every IdentityOps entity is `ITenantScoped`, and its `TenantId` is immutable | IdentityOps | `TenantModelRule`, `TenantIdImmutabilityRule` (existing, scope gains the module) | I-1a |
| R-P10 | `IdentityOps.Contracts` exports exactly `IPersonResolver`, `PersonResolution`, `PersonResolutionStatus`, `IdentitySubject` and `IdentityOpsScopes`; enums have no zero value | IdentityOps.Contracts | `IdentityOpsContractsTests` (new) | I-1a |
| R-P11 | The platform scope (Q-1 (a)): a token whose `tenant_id` claim equals `IdentityOpsScopes.Platform` gets the generic 403 before routing. Only `CallerContextMiddleware` mints `TenantResolution.For(IdentityOpsScopes.Platform)`, and only for a platform admin. A platform admin's person is linked under the platform scope; an end user's never is | Api | `CallerContextTests` (existing, amended), `ApiBoundaryTests` (existing; still one minting type) | I-1a |
| R-P12 | The HTTP boundary (G3 M334-01 (a)). (1) Serializing any object that holds a `PersonId` through the Api's configured HTTP JSON options throws, and so does reading one; the same holds for `AdminJson.Options`. (2) No property or field of type `PersonId` or `PersonId?` carries a `[JsonConverter]` attribute, in any `Decisya.*` assembly. (3) A source scan of every endpoint namespace fails on: any `new JsonSerializerOptions` whose converters lack `PersonIdRefusingJsonConverter`; any use of `JsonSerializerOptions.Default` or `JsonSerializerOptions.Web`; any `JsonSerializer`, `Results.Json` or `TypedResults.Json` call with explicit options, unless those options hold `PersonIdRefusingJsonConverter`; any `JsonSerializer` call with no options argument, which uses `JsonSerializerOptions.Default` implicitly (for example `JsonSerializer.Serialize(dto)`); and any `JsonSerializer` call that passes a source-generated `JsonTypeInfo` or a `JsonSerializerContext` whose options do not hold `PersonIdRefusingJsonConverter` (G6-334-02). `Results.Json` and `TypedResults.Json` with no options use the configured HTTP options and pass. Each of (1) to (3) has a red fixture, with one each for the no-options call and the source-generated call | Api composition, all `Decisya.*` assemblies (reflection, for (2)), `src/Modules/**/Endpoints` and `src/Decisya.Api/**` (source scan, for (3)) | `PersonIdHttpBoundaryTests` (new, `Decisya.Api.Tests`, Unit) | I-1a |
| R-P13 | Envelope: the stamp writes the caller's canonical person id. The receive middleware refuses a non-canonical, upper-case, padded or empty caller id as `no-caller`, and sets the scope's `PersonId` on the valid path | Api messaging | `EnvelopeStampTests`, `EnvelopeTenantMiddlewareTests` (existing, amended) | I-1b |
| R-P14 | Story 7, logs: under a request and a message, with a canary person id and a canary identity id, no captured log line contains either value. `user_id` equals the keyed hash of the person id | Api with the real logging pipeline | `PersonIdLoggingTests` (new, `Decisya.Api.Tests`) | I-1b |
| R-P15 | Story 7, metrics and traces: with a `MeterListener` and an `ActivityListener` over all `Decisya.*` sources during a canary request, no tag value contains the canary person id or identity id | Api | `PersonIdTelemetryTests` (new) | I-1b |
| R-P16 | NFR-96, the race: N parallel first requests for one new identity (at least 20 runs) give exactly 1 link and 1 person id, and no 5xx (I-1a). In I-1b they also give exactly 1 membership | Api host on real Postgres | `FirstSignInRaceTests` (new, Integration; I-1a, extended in I-1b); `TenantMembershipGateRaceTests` (existing, amended to the person key in I-1b) | I-1a, I-1b |
| R-P17 | Two tenants: an identity linked under tenant A that presents a token for tenant B gets the generic 403. No second person or link is created, and tenant A's link is unchanged. A tenant B caller's lookup never returns tenant A's person. In I-1b: no membership is created either | IdentityOps and Api on real Postgres | `IdentityLinkIsolationTests` (new, Integration, two tenants) | I-1a, I-1b |
| R-P18 | Roles: `decisya_identity_ops` holds exactly `USAGE` on `identity_ops` and `SELECT` and `INSERT` on `identity_links`. Its `UPDATE`, `DELETE` and `TRUNCATE` fail with `42501`. No other application role holds anything in `identity_ops`. Same before and after an idempotent re-run. The audit grants are unchanged | Migrator on real Postgres | `IdentityOpsRoleIntegrationTests` (new), `AuditGrantsIntegrationTests` (existing, re-run) | I-1a |
| R-P19 | The migration guards (Q-3 (a)): the Tenancy and Audit migrations throw their fixed message on a table with one synthetic row and change nothing. On empty tables they apply | Migrator on real Postgres | `PersonIdMigrationGuardTests` (new, Integration) | I-1b |
| R-P20 | NFR-95, enumerated (G3 M334-01 (d)). The test reads every route from the Api's `EndpointDataSource`. It fails on any tenant-facing route (every route outside `/api/admin`, `/health` and `/alive`) that has no canary scenario. With two synthetic tenants and canary person ids, no response body, header or URL of any of those routes contains any person id. `GET /api/tenancy/members` returns `{ role, isCaller }` only. A new endpoint is therefore covered by default: it fails the test until its scenario exists | Api host with real Postgres | `PersonIdExposureTests` (new, Integration) | I-1b; every later tenant-facing issue adds its scenarios (EP-04#5 first) |
| R-P21 | Personal-data catalogue under `user-identifier` (G3 M334-01 (c)). I-1a's G2 adds the types `PersonId` and `IdentitySubject`; the members `PersonId::Value`, `PersonId::ToCanonicalString`, `IdentitySubject::Value` and the link entity's identity-id property; and the member name `PersonId`. I-1b's G2 adds `ActorPersonId`. EP-04's G2 adds `CreatedBy` and `LastEditedBy`. Each step comes with red fixtures. One of them logs `p.ToCanonicalString()` and fails the rule | `docs/security/personal-data-catalogue.json`, `PersonalDataLogRule` | `PersonalDataLogRuleTests`, `PersonalDataCatalogueTests` (existing) | I-1a, I-1b, EP-04#5 |
| R-P22 | EP-04: the entry's creator and editor come only from `ICurrentCaller.PersonId`. No request DTO of the Ledger has a creator or editor member. The wire values are exactly `you`, `member` and `formerMember`. A closed member's entry shows `formerMember` | Ledger | `LedgerActorViewTests` (new; Unit and Integration) | EP-04#5 |
| R-P23 | The interim freeze: until I-1b removes it, `ICurrentCaller.UserId` is read only by the members pinned at I-1a's merge (Tenancy, Audit, Entitlements, the Api). Any new reader fails. I-1b deletes the rule together with the member | all `Decisya.*` assemblies (IL method-reference scan) | `UserIdReaderFreezeTests` (new) | I-1a (removed in I-1b) |
| R-P24 | Pinned readers of the value (G3 M334-01 (b)). `PersonId.Value` and `PersonId.ToCanonicalString()` are referenced only by: `PersonId` itself and `PersonIdJsonConverter`; `PersonIdValueConverter`; the envelope stamp (`EnvelopeTenantStamp`); the log enrichment's hash input; and the named admin handlers that display the id (EP-14#3, EP-28), each added under its own G3. Any other reader fails. Red fixtures: a DTO member set from `Value`, and one set from `ToCanonicalString()` | all `Decisya.*` assemblies (IL method-reference scan, like R-P01) | `PersonIdValueReaderRuleTests` (new, `Decisya.ArchitectureTests`) | I-1a pins the first three entries. I-1b adds the envelope stamp and the log hash input. EP-14#3 and EP-28 add their admin handlers |

New NetArchTest boundaries: the IdentityOps module pair (R-P08 to R-P10), the mint and resolver reachability (R-P01, R-P02), the HTTP refusal (R-P12), the pinned readers of the value (R-P24), the interim `UserId` freeze (R-P23) and the identity-column rule (R-P05, R-P06). The rest are unit, integration and migrator tests.

**Not in I-1a or I-1b, carried as acceptance inputs to their own issues (Marco, 2026-12-08, Q-2):**
- Story 3 and R-P22: EP-04#5;
- the relink, Story 5 and NFR-96's replacement half: EP-18 or EP-25 (decision 11);
- the link removal and Story 4: ADR-0026 D-4, D-9 (option (d), the manual-step switch) and EP-12. Their G2 takes ADR-0028 decision 9's link row as a constraint (G3 M334-02, G6-334-01):
  - (1) the identity service has confirmed the deletion, or, under ADR-0026 option (d), the manual step is recorded;
  - (2) after that confirmation or record, the person's BFF sessions are ended again;
  - (3) the removal then waits at least the longest lifetime of any token the Api accepts, plus the allowed clock skew, counted from that second session end (a Decisya option with no default in shared code, whose value EP-12 sets);
  - IdentityOps refuses an earlier removal on either path;
  - EP-12#9's test sends a request with a token issued before the deletion after completion, and checks that it creates no link. It does so for the confirmed path, and for the recorded-step path while option (d) is switched on.

  This changes nothing in I-1a or I-1b;
- the operator lookups and Story 6: EP-28 and EP-14#3;
- the measurement week: EP-14.

Each of them adds its rule rows under its own G2.

## The implementation issues (outlines for Marco to create; the architect creates no issue)

Marco chose two issues of size M, split at the `ICurrentCaller` seam (2026-12-08, Q-2).
- Together they deliver Stories 1, 2 and 7 and `ITenantMemberSet`.
- Story 3 is proven in EP-04#5. Stories 4 to 6 are carried by their epics (list above).
- Both are product, full tier, host run. They are an identity and tenancy change, and I-1a adds a new module, so each needs a threat model (CLAUDE.md). G3 of #334 covers the ADR, and each issue's G3 repeats the check on its own design (N-4).
- Neither needs an Ostium release, a new package or durable messaging.

### I-1a: the person id, the IdentityOps link and the caller's person (additive)

**Title:** `feat(identity-ops): person id type, identity link and caller resolution (adr-0028, part 1 of 2)`

- **Scope:**
  1. **SharedKernel:** `PersonId`, `PersonIdFormatException`, `PersonIdJsonConverter` and `PersonIdRefusingJsonConverter`. **Infrastructure.Persistence:** `PersonIdValueConverter`.
  2. **The module pair** `Decisya.Modules.IdentityOps` and `Decisya.Modules.IdentityOps.Contracts`, with:
     - schema `identity_ops`, table `identity_links`, role `decisya_identity_ops` (`SELECT` and `INSERT` only), migration and grant step;
     - `IPersonResolver`, `IdentitySubject`, `PersonResolution`, `PersonResolutionStatus`, and `IdentityOpsScopes.Platform` for platform admins' links only (Q-1 (a));
     - the resolver's own short-lived context, with a module-internal `ICurrentTenant` fixed to the passed resolution and no `IgnoreQueryFilters` (ADR-0028 decision 4, G3 F334-04);
     - the telemetry of "Schema, roles and composition", including the `persons.refused` counter and its fixed-text warning (G3 F334-03);
     - the Migrator role and password, the AppHost `identity-ops-db-password` parameter, the Api's `ConnectionStrings__identity_ops`, and the stack's Compose secret.
  3. **`ICurrentCaller.PersonId` added beside `UserId`.**
     - `RequestCaller.Set` gains the person, as in "the interim state" above.
     - `CallerContextMiddleware` resolves the person: the claim tenant, or the platform scope for a platform admin, with the 403 for a claim equal to that scope.
  4. **The HTTP refusing converter** in `ConfigureHttpJsonOptions` and `AdminJson.Options`.
  5. **Rules** R-P01, R-P02, R-P04, R-P08 to R-P11, R-P12 (all three parts), R-P16 and R-P17 (link half), R-P18, R-P21 (I-1a step), R-P23, and R-P24 (I-1a step: `PersonId`, `PersonIdJsonConverter`, `PersonIdValueConverter`). `ICurrentCallerShapeTests` is amended to the interim shape.
- **Out of scope:** every change to Tenancy, Audit, Entitlements, the envelope, the log field and the members endpoint (I-1b), and everything ADR-0028 leaves to EP-04, EP-12, EP-14, EP-18, EP-25, EP-28 and ADR-0026 D-4.
- **Done when:**
  - A first authenticated request mints exactly one person id and one link. The link holds the identity id and no email or name (Story 1 scenario 1, link part).
  - The parallel first-request race gives 1 link and 1 person id over at least 20 runs, with no 5xx (NFR-96 race, link half).
  - A platform admin's link sits under the platform scope. A token claiming that scope gets the generic 403.
  - Two-tenant isolation of links holds (R-P17).
  - The listed rules pass, and `dotnet test` passes in full with every existing test unchanged in meaning.
  - Nothing existing breaks: the PR body says "additive; no breaking change".
- **Order and dependencies:**
  - Can start now: ADR-0028 was accepted on 2026-12-08, and Q-1 to Q-3, Q334-1 and Q334-2 are answered.
  - First of the two.
  - Size M (3 to 5 working days).
  - **Real-user gate (Q334-2 (a)):** EP-13#8's release-blocker list for the invite-only beta names "I-1a and I-1b merged". No real user signs up before both have merged.
  - From I-1a on, every authenticated request depends on `identity_ops`. The PR body says so (G3 S334-03, an acceptance input for I-1a's G2).
- **Lanes:**
  - backend-dev: SharedKernel, Persistence, IdentityOps, the Migrator, Admin's `AdminJson`, and their tests;
  - identity-dev: `src/Decisya.Api/Authentication/**` and `Program.cs`;
  - platform-dev: the AppHost;
  - devops: the stack's Compose secret;
  - the main session: the two new `.csproj` files and the solution;
  - test-engineer: G5.

### I-1b: switch members, audit actors, envelope and logs to the person id (breaking)

**Title:** `feat(tenancy,audit): person id as member key, audit actor and envelope caller (adr-0028, part 2 of 2)`

- **Scope:**
  1. **Tenancy:**
     - `Membership.PersonId` and `ux_memberships_tenant_person`;
     - the gate's race catch, `CallerTenantRole` and the owner handler on `PersonId`;
     - `MemberDto(string Role, bool IsCaller)`, ordered by `created_at` then `person_id`;
     - `ITenantMemberSet`.
  2. **Audit:** `actor_person_id`. The writer reads `ICurrentCaller.PersonId`.
  3. **Entitlements:** `CallerActor` checks `PersonId.IsInitialized`.
  4. **The envelope:** the stamp writes the canonical person id, and the receive middleware accepts only that.
     - The log enrichment hashes the person id under its own domain label, `decisya.person_id.v1`, with the same key (G3 F334-02).
     - The BFF keeps its hashed `user_id` (Q334-1 (a)).
  5. **`ICurrentCaller.UserId` removed,** with the `userId` parameter of `RequestCaller.Set`. R-P23 is deleted with it.
  6. **The migration guards** on `tenancy.memberships` and `audit.audit_records` (Q-3 (a)). A runbook step recreates the development database empty, in both forms (VS 2026 and CLI).
  7. **Rules** R-P03, R-P05 to R-P07, R-P13 to R-P15, R-P16 and R-P17 (membership half), R-P19, R-P20 (enumerated from `EndpointDataSource`), R-P21 (I-1b step), and R-P24 (I-1b step: the envelope stamp and the log hash input).
- **Out of scope:** the Ledger creator and editor (EP-04#5, R-P22); the relink, the link removal, the identity operations, the operator commands and the admin console display; the measurement events; audit retention (D-2).
- **Done when:**
  - Stories 1, 2 and 7 of `docs/requirements/334-person-id.md` pass as written. In Story 1, scenario 3 ("a person in two spaces has one person id") is shown at the model level: one person, two membership rows. The admin read of it comes with EP-14#3.
  - NFR-94 holds for Tenancy and Audit. The Ledger stores no person yet, and R-P05 and R-P06 cover it from EP-04.
  - NFR-95 holds for every tenant-facing endpoint that exists at merge.
  - NFR-96's race half holds with the membership: 1 person id and 1 membership over repeated runs.
  - The listed rules pass, and `dotnet test` passes in full.
  - The PR body names each breaking change of "Public surfaces that change".
  - It is merged before EP-04's G4 and before any real user (P-9).
- **Order and dependencies:**
  - Starts after I-1a merges. Second of the two.
  - Size M (3 to 5 working days).
  - EP-04's G4 waits for it.
  - Before running the new migrations, Marco recreates the development database empty. No deployed stack exists yet.
  - **Real-user gate (Q334-2 (a)):** EP-13#8's release-blocker list names "I-1a and I-1b merged". The gate is procedural: if the beta opened first by mistake, this issue's migration guard would only detect it (residual R-INTERIM, ADR-0028).
- **Lanes:**
  - backend-dev: Tenancy, Audit, Entitlements, the Api messaging and ServiceDefaults logging, and their tests;
  - identity-dev: `src/Decisya.Api/Authentication/**`;
  - devops: the runbook step;
  - test-engineer: G5.

## Questions answered by Marco (2026-12-08)

All three are answered. Marco's words, as relayed by the coordinator on 2026-12-08: "Q-1 (a), Q-2 split into two, Q-3 (a)". ADR-0028 records them in "Decided (Marco, 2026-12-08)" and follows them; no "(Q-n)" pending marker remains. The options and risks below are kept as the record of what was weighed.

**Q-1. Where platform admins' links live. Answered: (a), a reserved platform scope for platform admins' links only; end users keep home-tenant links.**

Admin requests carry no `tenant_id` (a platform admin is the role with no tenant claim). Every persisted row needs a tenant (invariant 1). An admin is still an actor in audit records, so an admin needs a person id and a link.

- **(a) A reserved platform scope for admins' links only. Recommended; chosen.**
  - What it is: a fixed `TenantId` value (`IdentityOpsScopes.Platform`) with no tenant row. The caller context mints it, for a platform admin only. A token that claims it is refused.
  - End users keep home-tenant links (ADR-0026 decision 6 unchanged; two-tenant isolation of links stays testable).
  - Risks:
    - a new concept: anything that lists tenants must ignore it;
    - a realm misconfiguration that gives a user that `tenant_id` is refused, not honoured, so it fails closed;
    - OQ-13 (where beta codes live) may want the same scope. Deciding it here sets the pattern.
- **(b) The platform scope for every link (end users too).**
  - Upside: robust to EP-10. Joining a household never moves a link.
  - Risks:
    - ADR-0026 decision 6 ("resolves the identity id under the envelope's tenant") then needs an amendment;
    - Decisya's own tenant check before an identity operation becomes a check on the case or closure only;
    - a resolver bug could resolve a person of another tenant. The provider's scope check (ADR-0026) still refuses the call, but Decisya's first line of defence is lost.
- **(c) An exception to invariant 1: a non-tenant-scoped link table.**
  - Risks: it changes a CLAUDE.md invariant and `TenantDbContext`'s rejection of unscoped entities. That needs its own ADR and a CLAUDE.md update first, and it widens what "never bypasses the filter" means.

**Q-2. What the implementation issue covers, and whether it is one issue or two. Answered: the recommendation, split into two issues (I-1a and I-1b, M + M) at the `ICurrentCaller` seam.**

G1 says stories 1 to 3 are the minimum before EP-04's G4, each a PR of its own.
- **Recommended; chosen:** the implementation delivers Stories 1, 2 and 7, plus `ITenantMemberSet` as the building block. Story 3 (creator and editor on entries) is proven in EP-04#5, because entries do not exist before EP-04. Stories 4, 5 and 6 are carried by EP-12 (with ADR-0026 D-4), EP-18 or EP-25, and EP-28 or EP-14#3, using ADR-0028's rules as their inputs.
  - Risks: EP-04's G2 must adopt decision 5 c and R-P22 as written. If EP-04 slips, Story 3 slips with it, and the plan's AC-04-5 has no other carrier.
- **One issue (L), or two issues split at the `ICurrentCaller` seam (M + M)?**
  - Recommended; chosen: two. Each PR stays reviewable, and the first one breaks nothing.
  - Risks: two G1 to G7 cycles cost about a day of process. The interim state, `UserId` and `PersonId` side by side, must not last past I-1b. A rule in I-1a (R-P23) fails if any module reads `UserId` in new code.
  - Note: G1's "each story is a PR of its own in the implementation issue's plan" conflicts with "one issue per PR" (CLAUDE.md). The recommendation follows CLAUDE.md.

**Q-3. Existing synthetic rows in `tenancy.memberships` and `audit.audit_records`. Answered: (a). The migrations refuse non-empty tables, and the development database is recreated empty while every user is synthetic. No deployed stack exists yet.**

- **(a) The migrations refuse non-empty tables, and development databases and any deployed stack are recreated empty while every user is synthetic. Recommended; chosen.**
  - No row is ever deleted or rewritten by code. ADR-0013 needs no amendment. The refusal is also the real-user gate of P-9.
  - Risks:
    - Marco's development data and any synthetic Phase 0 audit rows are lost. Export them first if they are evidence anywhere;
    - a forgotten database shows as a failed migration at start. That fails safe, but it surprises.
- **(b) A one-off migration that deletes the synthetic rows before changing the columns.**
  - Risks: it needs an ADR-0013 amendment, because a migration deleting audit rows is exactly what P-7 asks to be named. It sets a precedent. On a database that held real rows, it would destroy evidence.
- **(c) Keep a legacy nullable `actor_user_id` beside the new column, and a legacy membership column.**
  - Risks: NFR-94 can no longer hold on that database. The identity-column rules (R-P05, R-P06) need a permanent exception. Identity ids stay in the audit schema until retention removes the rows (D-2, not yet set).

## Notes (not blocking)

- **N-A (for G3).** Residuals to rate:
  - D-1's operator copy-out;
  - the one indexed read per request;
  - the platform scope (chosen in Q-1 (a));
  - the HTTP converter as a fail-closed 500 rather than a compile-time block;
  - the BFF keeping identity-id hashes in its logs;
  - the interim state between I-1a and I-1b, where message scopes have no person id.

  G3 rated them in `docs/security/threat-models/334-person-id.md` (PASS-WITH-NOTES). This note and ADR-0028 carry what G3 asked to change, made before Marco accepted the ADR on 2026-12-08:
  - M334-01 (a) to (d): rules R-P12, R-P20, R-P21 and the new R-P24, and ADR decisions 1, 6 and 7;
  - M334-02: ADR decisions 2 and 9, and the constraint on ADR-0026 D-4 and EP-12 in the list above;
  - F334-01 and F334-02: ADR decision 7;
  - F334-03: "Telemetry";
  - F334-04: ADR decision 4 and I-1a's scope.

  G3's SHOULDs S334-01 to S334-06 are acceptance inputs for the G2 of I-1a, EP-13#8, EP-14#3, EP-28 or #243, as the threat model places them. They are not repeated here.
- **N-B.** EP-10's ADR inherits decision 3's constraint: the link follows the identity's scope attribute, and moving it is one audited IdentityOps transaction. EP-18's G2 inherits decision 9's constraint: no person id in the identity change log. The G2 of ADR-0026 D-4 and of EP-12 inherits decision 9's link-removal order (M334-02).
- **N-C.** ADR-0026's D-4 now starts from an existing module. Its scope shrinks by the module pair, schema, role and composition that I-1a delivers.
- **N-D (dates).** Marco accepted the ADR on 2026-12-08, a month before the 2027-01-08 deadline. I-1a and I-1b (M + M, about 6 to 10 working days, plus a second G1 to G7 cycle) can therefore start well before EP-04's planned start of 2027-01-17. If they slip anyway, EP-04's G4 waits for I-1b.
- **N-E.** No question for Marco remains open in this note. That includes G3's Q334-1 and Q334-2: Marco answered both on 2026-12-08 ("Q334-1 (a), Q334-2 (a)"), and ADR-0028's "Decided" section records them. The verdict stays PASS-WITH-NOTES because three residuals remain: R-LOGPAIR, R-CLOSURE-TAIL and R-INTERIM (ADR-0028 Consequences), plus the date risk N-D.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #334 -->
