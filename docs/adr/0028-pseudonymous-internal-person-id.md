# 0028. A pseudonymous internal person id: minted by Decisya at the first sign-in, tied to the sign-in identity only by IdentityOps' link, and the "who" in every record Decisya keeps

- Status: Accepted (Marco, 2026-12-08)
- Accepted residual risks (Marco, 2026-12-08): R-LOGPAIR, R-CLOSURE-TAIL and R-INTERIM, each at its full scope as stated in Consequences. The "Accepted" line at the end of "Decided (Marco, 2026-12-08)" quotes his words.
- Date: 2026-12-08
- Deciders: Marco
- Tags: security, data, module
- Issue: #334 (OQ-39). Requirements: [`docs/requirements/334-person-id.md`](../requirements/334-person-id.md) (G1 PASS-WITH-NOTES: P-1 to P-11, Stories 1 to 7, Marco's decisions D-1 to D-3 of 2026-12-08, notes N-2 to N-5) and NFR-94 to NFR-96 in [`docs/requirements/nfr.md`](../requirements/nfr.md). Architecture note: [`docs/architecture/334-person-id.md`](../architecture/334-person-id.md). Threat delta: [`docs/security/threat-models/334-person-id.md`](../security/threat-models/334-person-id.md) (G3, PASS-WITH-NOTES). Its MUSTs M334-01 and M334-02 and its fix-now items F334-01 to F334-04 are carried in the text below, each marked with its id.
- Applies: [ADR-0026](0026-admin-path-to-the-identity-service.md). IdentityOps owns the link from the person id to the identity id. ADR-0026's architecture note left "how the link is created at first sign-in" to OQ-39's design. This ADR decides it.
- Extends ADR-0026 decision 10 step 4: the link removal waits for a second session end and a token-lifetime wait, on both the confirmed-deletion path and the option (d) recorded-step path (decision 9).
- Applies [ADR-0005](0005-modular-monolith-wolverine.md), [ADR-0012](0012-cross-tenant-admin-commands-target-tenant-scope.md) point 6 (a scope passed into a Contracts query; extended to one write, decision 4) and [ADR-0013](0013-audit-records-in-the-audited-command-transaction.md). The writer still reads the actor itself. Only the actor's value changes.
- Refines [ADR-0024](0024-wolverine-envelope-tenant-and-outbox-storage.md) points 3 and 4: the envelope's caller id becomes the canonical person id (decision 8).
- Marco answered the architecture note's questions Q-1 to Q-3 on 2026-12-08 ("Q-1 (a), Q-2 split into two, Q-3 (a)"), and G3's questions Q334-1 and Q334-2 ("Q334-1 (a), Q334-2 (a)"). See "Decided (Marco, 2026-12-08)" below. The text follows those answers.

## Context and problem statement

Today Decisya names a person by the identity service's own user id, the token's `sub` claim:
- **Tenancy.** A membership row holds the `sub` (`Membership.UserId`, marked `[Sensitive]`). A unique index on (`tenant_id`, `user_id`) makes first-sign-in provisioning race-safe (NFR-32).
- **The members endpoint.** `GET /api/tenancy/members` returns the `sub` as `MemberDto.UserId`.
- **Audit.** The actor of every record is the `sub` (`AuditRecord.ActorUserId`). The writer reads it from `ICurrentCaller.UserId`, never from the caller (ADR-0013).
- **Messages.** The Wolverine envelope's caller id is the `sub` (ADR-0024 point 4).
- **Logs.** The `user_id` log field is a keyed hash of the `sub`.
- **Ledger.** It stores no person yet. EP-04 adds the creator and last editor of each entry (AC-04-5).

The accepted Phase 1 plan assumes a pseudonymous internal person id that is not the identity's id (OQ-39). It is the "who" in audit and measurement records, on entries and in per-person counts (EP-04#5, EP-14#2, EP-14#4, NFR-05). After a closure:
- those records stay;
- a closed member's entries show "former member" (EP-12#6, EP-21);
- no record left in Decisya links the person id to a sign-in identity or an email (EP-12#5 step 3, EP-12#9).

ADR-0026 gave the link to `Decisya.Modules.IdentityOps` and removes it last, after the identity service confirms the deletion (decision 10). Every user so far is synthetic, so nothing needs migrating (G1 P-9).

The forces:
- **Privacy and erasure (P-1, P-6).** Records that stay after a closure must not carry the identity id, an email or a name. Deleting one link must be enough to separate what stays from the sign-in identity.
- **Append-only audit (P-7, ADR-0013).** No application role may change or delete an audit row. So unlinkability must come from deleting the link, never from rewriting rows.
- **Security.**
  - "Who" in an audit record must not be something a token, a realm setting or a request can choose.
  - A person id must not let a read in one space reach another space (invariant 1, P-5).
  - It must not leak into responses, URLs, logs or metrics (P-4, NFR-95).
- **One person across spaces (D-3).** The id is per person, not per space.
- **Solo-developer time and dates.** The implementation must land before EP-04's G4 (EP-04 planned start 2027-01-17). It cannot wait for Ostium (ADR-0026 R-1 to R-4 have no date) or for durable Wolverine messaging (#243 items 231-1 and 231-5).

## Decision drivers

- P-1 to P-11 and NFR-94 to NFR-96. D-1: the operator sees the id only in the admin console at the device-bound level. D-2: audit retention is "finite, set later with the narrow legal review". D-3: one id per person across all spaces.
- No identity id, email or name in Tenancy, Audit or Ledger records. The identity id lives only in IdentityOps' link (NFR-94, P-2, P-11).
- Nothing in an audit row is rewritten, ever (P-7).
- No dependency on Ostium, on the identity service being reachable, or on durable messaging.
- No new package.

## Considered options

Where the id comes from, and where the link lives:

1. **Decisya mints a random id once per person. IdentityOps holds the only link. The Api resolves the caller's person id on each authenticated request.** **Chosen.**
2. **The identity service holds the id as a user attribute, issued as a token claim and minted by a registration extension.** **Rejected:**
   - A second link would live in the identity service, in its database backups and in its admin events. Deleting Decisya's link would no longer separate anything.
   - Whoever can edit realm attributes or mappers would choose "who" in Decisya's audit records.
   - It needs an Ostium registration extension and a realm mapper, which have no date.
   - P-3 asks that Decisya mint the id.
3. **A keyed hash (HMAC) of the identity id.** **Rejected by P-3.**
   - It stays linkable as long as the key exists, so deleting the link separates nothing.
   - Rotating the key changes every person id.
4. **Tenancy mints the id and holds the link next to the membership.** **Rejected:**
   - ADR-0026 gives the link to IdentityOps.
   - Tenancy would hold identity ids, against NFR-94.
   - A membership is per space (D-3).
5. **A different id per space.** **Rejected by D-3.** It cannot give "that person's first sign-in" or a per-person count (EP-14#4, EP-17#3).
6. **Keep the identity id in records and pseudonymise it at closure by rewriting audit rows.** **Rejected by P-7.** It needs `UPDATE` on the audit table, which ADR-0013 forbids for every application role.

The id's format (P-3, N-3):

- **(f1) A random version-4 UUID** (`Guid.NewGuid()`, which draws from the operating system's cryptographic generator). **Chosen.**
- **(f2) A version-7 UUID**, like `TenantId` and every row id today. **Rejected.** It embeds the creation instant to the millisecond. Anyone who sees the id (an audit row, the operator's console) would learn the sign-up instant. The plan keeps only the sign-up week (EP-14#4). Its one benefit, index locality, does not matter at the number of persons Decisya will hold.
- **(f3) A sequential number.** **Rejected.** It reveals the order and the count of sign-ups, and it can be enumerated.

## Decision outcome

Chosen option: **1 with format (f1)**. It is the only option in which:
- Decisya alone mints the id;
- one deletable row is the only link;
- no audit row ever needs to change;
- the work depends on nothing outside Decisya.

### 1. The type

`PersonId` lives in `Decisya.SharedKernel` (namespace `Decisya.SharedKernel.Identity`), as ADR-0026's architecture note allows when EP-24 has not defined it. Every module that names a person uses it. The architecture note gives the exact signatures. Its properties:

- **It is a value type wrapping a `Guid`.** `default(PersonId)` is uninitialized: every factory refuses it, and `Value` throws on it, as for `TenantId`.
- **`New()` mints a version-4 UUID.** Only `Decisya.Modules.IdentityOps` may call it (decision 2).
- **Parsing accepts only the canonical lower-case 36-character form**, where text and value round-trip exactly. There is no `TryParse(string, out PersonId)` and no `IParsable<PersonId>`, so ASP.NET Core can never bind a person id from a route, a query string or a header (same reason as `TenantId`, G6 N32-01).
- **`ToString()` always returns `***`.** The canonical text comes only from `ToCanonicalString()`. `Value` and `ToCanonicalString()` may be read only by a pinned list of types (decision 6, rule R-P24). String interpolation, exception text and a careless metric tag therefore never carry the value.
- **The type carries `[Sensitive]`,** so the log masking processor renders it as `***` (Story 7).
- **One JSON converter on the type writes the canonical text,** for in-process and, later, durable Wolverine message bodies. A second SharedKernel converter refuses to write or read a `PersonId`. It is added to every HTTP serializer options instance: the Api's and the Admin group's own (decision 6).
  - **Precedence in System.Text.Json (G3 M334-01 (a)):** a `[JsonConverter]` on a property comes first, then the options' converters, then a `[JsonConverter]` on the type. The options' refusing converter therefore beats the type's converter, but a property-level attribute would beat both.
  - So no property or field of type `PersonId` or `PersonId?` may carry a `[JsonConverter]` attribute anywhere (rule R-P12). With that rule, the HTTP boundary fails closed for the typed form.
  - The `Guid` and `string` forms are covered by decision 6's reader rule (R-P24).
- **One EF Core value converter** in `Decisya.Infrastructure.Persistence` maps it to a `uuid` column.

### 2. Minting: once per person, by IdentityOps, at the first sign-in

- The only mint is IdentityOps' `IPersonResolver.ResolveOrProvisionAsync` (decision 4). It runs from the Api's caller-context step. The first authenticated Api request after a person's first sign-in therefore creates the person id and the link in one insert. That is the "first sign-in" of P-3.
- EP-24 owns when a person is minted (P-3). It may move the call earlier, for example to the end of sign-up, but it calls the same operation. It never adds a second mint.
- **Race safety (NFR-96).** Two parallel first requests can both find no link and both try to insert one. A unique index on the identity id lets exactly one insert commit. The loser catches that one unique violation (`23505` on that index, by name), re-reads the link, and returns the winner's person id. It reuses the reasoning of `TenantMembershipGate`: Postgres raises `23505` only after the competing transaction has committed. The membership gate then runs with one person id, and its existing race handling applies unchanged.
- **The property this depends on (G3 M334-02 (b)).** The resolver provisions for **any** validated identity that has no link. So a link must never be missing while a token for that identity can still be used.
  - Otherwise a request with a still-valid token, sent after a closure removed the link, would mint a new person and a new link that holds the erased identity id.
  - The membership gate would then re-create a tenant and an owner membership. Since the identity no longer exists, no later closure would ever remove them.
  - Decision 9 orders the link removal so that this cannot happen.
- **The id is never derived from anything** (P-3): no email, name, identity id, credential or hash of them. `PersonId.New()` takes no input.
- The link records `created_at`, the instant of the person's first sign-in.
  - EP-14 may read the ISO week of that instant through an IdentityOps Contracts query that its own G2 adds. It returns the week, never the instant (EP-14#4).
  - EP-14's G2 decides whether the "first sign-in" measurement event is written in the mint's transaction.

### 3. The link (IdentityOps; P-2, P-11)

- **Where.** Schema `identity_ops`, table `identity_links`, role `decisya_identity_ops`. I-1a brings ADR-0026's module pair forward with the link and the resolver only. ADR-0026's D-4 adds the identity operations later.
- **Columns.** `tenant_id uuid not null`, `person_id uuid not null`, `identity_id text not null` (1 to 255 characters), `created_at timestamptz not null`, `linked_at timestamptz not null`.
- **Uniqueness, in both directions (P-11).**
  - A unique index on `person_id` and a unique index on `identity_id`, each over the whole table, not per tenant.
  - The index that starts with `tenant_id` (`tenant_id`, `person_id`) serves the tenant filter (the CLAUDE.md schema convention).
  - The entity is `ITenantScoped`.
  - The link is one to one while the account is open.
- **Tenant scope.**
  - An end user's link carries the person's home space: the tenant in the identity's own `tenant_id` attribute, which the token's `tenant_id` claim carries. ADR-0026 decision 6 resolves links under that same tenant, and the identity-operations provider checks the same attribute.
  - A platform admin's link carries a reserved platform scope, `IdentityOpsScopes.Platform`: a fixed `TenantId` value with no tenant row, used for platform admins' links only (decision 4).
  - The same person keeps one id in every space (D-3). A membership or an entry in another space holds the person id, never a link.
  - **Constraint on EP-10's ADR.** If joining a household changes the identity's scope attribute (EP-14#4: "replaced on joining a household"), the link moves with it. Because a row's tenant never changes (`TenantIdImmutabilityRule`), the move is a delete and an insert of the same person id in one transaction, by an audited IdentityOps operation. The person id never changes.
- **Rights now.** `decisya_identity_ops` holds `USAGE` on `identity_ops` and `SELECT` and `INSERT` on `identity_links`, nothing more.
  - The issues that change or remove a link add `UPDATE` or `DELETE` under their own G3: EP-25 or EP-18 for a relink (decision 11), EP-12 or ADR-0026's D-4 for the removal (decision 9).
  - No other role holds anything in `identity_ops`.
- **Lookups by identity id go through IdentityOps only** (P-11). No other module reads, stores or receives an identity id.
  - The identity id exists outside the link only in the Api's authentication types, which read the validated token, and in the BFF's session. Neither stores it in Decisya's database.
  - Ending a person's BFF sessions (ADR-0026 OP-4, D-5) is asked for by IdentityOps, which resolves the identity id itself.

### 4. Resolving the caller's person id on each request

- `ICurrentCaller` (SharedKernel) exposes `PersonId PersonId` and loses `string UserId`. No module can read the identity id any more, by construction.
  - `PersonId` throws `InvalidOperationException` when the request or job has no resolved person. That is the same fail-closed shape as before.
  - `IsPlatformAdmin` is unchanged.
- **The caller-context middleware** (`Decisya.Api.Authentication`) works in this order:
  1. It validates the identity and the tenant claim as today.
  2. It picks the scope for the lookup:
     - a tenant caller: the claim's resolution;
     - a platform admin (resolution `None` plus the role): the platform scope, which it mints for a platform admin only. A token whose `tenant_id` claim equals the platform scope gets the generic 403 before routing, so no tenant row can ever be created for it;
     - any other `None` caller: no lookup and no person id, so a read of `PersonId` throws.
  3. It calls `IPersonResolver.ResolveOrProvisionAsync(scope, subject)`.
  4. It sets the request's caller exactly once, with the person id.
  5. It begins the log enrichment.

  The middleware stays the only type in `Decisya.Api` that mints a `TenantResolution` (ADR-0012 point 4, `ApiBoundaryTests`). IdentityOps receives the scope as a parameter, following ADR-0012 point 6: it refuses any kind other than `Tenant` and returns only the person. It mints nothing, so it needs no `[AllowCrossTenant]` type.

  **The resolver extends ADR-0012 point 6 to one write (G3 F334-04; citation corrected for G6-334-03).**
  - Point 6, together with ADR-0012's Consequences, says a Contracts query that takes a `TenantResolution` "must follow point 6 exactly (refuse non-`Tenant`, return only a fact)". The same sentence adds that "G2 reviews each new one". That sentence is in ADR-0012's Consequences, not in point 6.
  - The resolver also inserts the link, so it departs from "exactly" in one place: one insert, under the passed scope only.
  - This paragraph is the G2 review that sentence asks for. It is also an extension of ADR-0012, named in "Changes to earlier decisions". A dated pointer was written into ADR-0012 on 2026-12-08.

  How the resolver keeps to that scope:
  - It builds its own short-lived context, with a module-internal `ICurrentTenant` fixed to the passed resolution, as point 6 prescribes.
  - It reads and inserts only under that scope, and it never calls `IgnoreQueryFilters`.
  - R-P17 (two-tenant isolation of links) is its proof.
- **What fails, and how.**
  - The identity id may already be linked under another scope. The filtered read then finds nothing and the insert hits the global unique index. The resolver answers `Refused`, and the middleware returns the generic 403 used today. No second person is minted.
    - Each `Refused` adds one to a tagless counter, `decisya.identity_ops.persons.refused`, and writes one fixed-text warning log line with no identity or tenant value (G3 F334-03).
    - A realm attribute change or a misconfigured mapper then shows up as a security signal, not only as users' 403s.
  - A database failure propagates as the generic 500.
  - There is no fallback to the identity id.
- **No cache.** One indexed read per authenticated Api request is the cost. A cache keyed by identity id would outlive a link change or removal (decisions 9 and 11). Adding one needs its own G2 and G3.
- **A message scope does not resolve.** It takes the person id from the envelope (decision 8).

### 5. Where the person id replaces the identity id (P-2), in order

| # | Place | Change | Issue |
| --- | --- | --- | --- |
| a | Tenancy membership | `Membership.PersonId` (`person_id uuid not null`). The unique index becomes (`tenant_id`, `person_id`), `ux_memberships_tenant_person`, and the gate's race catch names it. The owner policy and `ICallerTenantRole` match on `ICurrentCaller.PersonId`. `user_id` is dropped | I-1b |
| b | Audit actor | `AuditRecord.ActorPersonId` (`actor_person_id uuid not null`). `actor_user_id` is dropped. The writer reads `ICurrentCaller.PersonId` and refuses an uninitialized one with a fixed message. `IAuditWriter.AppendAsync` and `AuditEntry` gain no actor parameter or member (Story 2) | I-1b |
| c | Entry creator and last editor | `PersonId` properties set by the handler from `ICurrentCaller.PersonId`, never from a request body. `uuid not null` columns. The wire form is decision 6's view. Story 3 is proven here | EP-04#5 |
| d | Measurement "who" and per-person counts | The person id, plus the ISO week of the first sign-in (decision 2) | EP-14, EP-17 |
| e | Closure and operator records (ADR-0026) | ADR-0026's intent and outcome records, closures and support cases name the person id. Only `identity_links` holds the identity id | ADR-0026 D-4, EP-12, EP-28 |

Also in I-1b: the envelope caller id (decision 8), the log field (decision 7) and the members endpoint (decision 6). I-1a delivers the type, the IdentityOps module with the link and the resolver, and `ICurrentCaller.PersonId` beside `UserId` (decision 14). A job with no HTTP caller still has no actor (ADR-0024 consequence). The issue that adds such a sender defines a service actor under its own G2, G3 and an ADR-0013 amendment. It never mints a person id for something that is not a person.

### 6. Never shown (P-4, NFR-95, D-1)

- **No tenant-facing response, URL, page, notice, export, log field or error text carries a person id.** That includes the caller's own id. The SPA never receives one.
- **The HTTP boundary fails closed, for the value as well as the type (G3 M334-01).**
  - **The typed form.** Every HTTP serializer options instance holds a converter that throws on writing or reading a `PersonId`. A response that would carry one fails with the generic 500. Rule R-P12 keeps it that way:
    - no `[JsonConverter]` attribute on any property or field of type `PersonId` or `PersonId?`;
    - in an endpoint namespace, none of the following, unless the options involved hold the refusing converter:
      - a use of `JsonSerializerOptions.Default` or `JsonSerializerOptions.Web`;
      - a `JsonSerializer`, `Results.Json` or `TypedResults.Json` call with explicit options;
      - a `JsonSerializer` call with **no options argument**, which uses `JsonSerializerOptions.Default` implicitly (G6-334-02);
      - a `JsonSerializer` call that passes a source-generated `JsonTypeInfo` or a `JsonSerializerContext`, where the type's own converter applies (G6-334-02).

      `Results.Json` and `TypedResults.Json` with no options use the configured HTTP options, so they are safe.
  - **The `Guid` and `string` forms.** `PersonId.Value` and `PersonId.ToCanonicalString()` may be referenced only by a pinned list (rule R-P24, an IL method-reference scan):
    - `PersonId` itself and `PersonIdJsonConverter`;
    - `PersonIdValueConverter`;
    - the envelope stamp;
    - the log enrichment's hash input;
    - the named admin handlers that display the id (EP-14#3, EP-28), each added to the list under its own G3.

    Any new reader fails the build's tests. A DTO member set from `Value` or `ToCanonicalString()` therefore cannot appear unnoticed.
  - **The detective control.** The canary sweep (rule R-P20) reads every route from the Api's `EndpointDataSource` and fails on any tenant-facing route that has no canary scenario. A new endpoint is covered by default, not when someone remembers to add it.
  - **Inbound.** Since `PersonId` is not bindable (decision 1), no route, query or header can carry one in.
- **What the screens get instead.** A view that the server computes:
  - `You` (the caller's own id);
  - `Member` (a current member of the space, from Tenancy's member-set query);
  - `FormerMember` (anything else).

  EP-21 may add a display label later, never the id. Tenancy gains the member-set query `ITenantMemberSet` in I-1b, as a building block for EP-04. The architecture note gives its signature.
- **The members list.** `MemberDto(string UserId, string Role)` becomes `MemberDto(string Role, bool IsCaller)`. This is a breaking change to a Contracts type and to `GET /api/tenancy/members`. The SPA does not call that endpoint today. Tests do (decision 14).
- **The one display: the admin console.** The support operator may see a person id there, at the device-bound level only, and every lookup is audited (D-1). The admin DTO carries it as an explicit string field built by the admin handler, never as a `PersonId`, so the refusing converter stays intact. That handler is on R-P24's pinned list, so this exception holds by rule, not by care.
  - **Residual (D-1, for G3):** an operator can copy the id out of the console. Case records carry a case reference, not the id.
- `GET /api/whoami` keeps returning the caller's own identity id. It is an existing diagnostic, it is not stored, and it never carries the person id.

### 7. Logs, traces and metrics (Story 7)

- **The `user_id` log field becomes a keyed hash of the person id**, not of the identity id.
  - The key and the hasher are unchanged.
  - The person-id hash uses its own domain label, `decisya.person_id.v1`, not the label of today's identity-id hash (G3 F334-02). Values from before and after I-1b, and the BFF's, can then never be confused in a log query.
  - HTTP and message scopes carry the same value: today a message scope already hashes the envelope's caller id, which becomes the person id.
  - Lines written before the person is resolved carry no `user_id`.
- **The BFF keeps its hashed `user_id`** (Marco, 2026-12-08, Q334-1 (a)). It hashes the identity id, because it never sees a person id. Its own lines (sign-in, sign-out, rate-limit refusals) never reach the Api, and without `user_id` a per-person sign-in investigation would be impossible.
- **The log pairing, at full scope (G3 F334-01).**
  - Within the telemetry retention (OQ-08), the log store pairs `HMAC(K, identity id)` from the BFF with `HMAC(K, person id)` from the Api on each request's `trace_id`. Both processes use the same key K.
  - With K, that pairing is a hashed link between an identity and a person, of the same kind as the backups.
  - Nothing deletes it at closure. It ends only when the telemetry retention removes the lines, and the key's custody is its only other control.
  - **OQ-08's telemetry retention must not exceed the backup retention.** The pairing then never outlives the backups that already hold the full link.
  - The DPIA lists both the backups and this pairing (EP-13#8).
- **The person id never appears unhashed** in a log line, a span attribute or a metric attribute.
  - `[Sensitive]` and the masked `ToString()` cover logs.
  - No metric tag and no span attribute is ever built from a `PersonId` (CLAUDE.md observability rules).
- The personal-data catalogue (`docs/security/personal-data-catalogue.json`) gains, all in category `user-identifier`:
  - the types `Decisya.SharedKernel.Identity.PersonId` and `IdentitySubject`;
  - the members that turn either into a plain value (G3 M334-01 (c)): `PersonId::Value`, `PersonId::ToCanonicalString`, `IdentitySubject::Value`, and the identity-id property of the link entity. A `Guid` or `string` taken from them is then tainted for `PersonalDataLogRule`. Without these entries, a log of `p.ToCanonicalString()` would pass, because a string read from a `[Sensitive]` member is not masked;
  - the member names `PersonId`, `ActorPersonId`, `CreatedBy` and `LastEditedBy`.

  Each entry is added by the G2 of the issue that creates its type or member, because an unknown name fails the rule:
  - I-1a adds `PersonId`, `IdentitySubject`, `PersonId::Value`, `PersonId::ToCanonicalString`, `IdentitySubject::Value`, the link entity's identity-id property and the member name `PersonId`;
  - I-1b adds `ActorPersonId`;
  - EP-04#5 adds `CreatedBy` and `LastEditedBy`.

### 8. The envelope's caller id (refines ADR-0024 points 3 and 4)

- **Send side.** The stamp writes `ICurrentCaller.PersonId.ToCanonicalString()` as the caller id. A sender without a resolved person cannot send. It throws, as for a missing tenant.
- **Receive side.** The middleware accepts only a canonical person id: `PersonId.TryParse` succeeds and the text round-trips exactly. This replaces "1 to 128 characters, no control characters". Anything else is refused under the existing `no-caller` reason, so no new metric tag value is added. The middleware sets the message scope's caller with that person id.
- Stored envelopes and dead letters (from #243 item 231-1) then hold person ids, not identity ids. The retention design ADR-0024 point 2 asks of that issue still applies.

### 9. Closure and erasure (P-6)

The moment of completion is ADR-0026 decision 10 step 4 and EP-12#5. "Kept" means unchanged.

| What | At completion | Why |
| --- | --- | --- |
| The profile (EP-01, EP-24) | Deleted, after the identity service confirms the deletion (or the recorded manual step) | EP-12#5 (3). If the profile holds a sign-in email for the operator's lookup (decision 12), that copy goes with it |
| The link (`identity_links`) | Deleted last, and only once all of these hold (G3 M334-02 (a), G6-334-01): (1) the identity service has confirmed the deletion, **or**, under ADR-0026 option (d) (the beta stopgap), the manual step is recorded by its audited admin command; (2) after that confirmation or record, the person's BFF sessions have been ended **again** (OP-4), because a support closure's grace period leaves the identity enabled and the person can sign in during it, and under (d) the manual deletion can come days after the closure took effect; (3) at least the longest lifetime of any token the Api accepts, plus the allowed clock skew, has passed since that second session end. That wait is a Decisya option with no default in shared code; EP-12 sets its value. IdentityOps refuses an earlier removal on either path, as it refuses one without a confirmed deletion or a recorded manual step | ADR-0026 decision 10 step 4, which this row extends (see "Changes to earlier decisions"), and decision 2's property: no link may be missing while a token for its identity can still be used. Afterwards no record in Decisya links the person id to an identity or an email (EP-12#9). **Constraint on the G2 of ADR-0026 D-4, of EP-12 and of ADR-0026's D-9 (the manual-step switch)**, which implement it. I-1a and I-1b do not change |
| The person's membership rows | Deleted no later than completion, before the link. When the closure takes effect they may go earlier, as a leave (EP-10, EP-12#3). During a support closure's grace period they stay, with the account blocked, so a restore brings them back | A membership is live access data, not a record the privacy notice keeps (EP-13#5). "Former member" comes from the creator not being a current member |
| The person id on entries in a household space | Kept, shown as "former member" | EP-12#6, EP-21 |
| The person id in audit and measurement records | Kept until their retention ends (decision 10, EP-14#5) | EP-13#5, NFR-05 |
| The person id in Wolverine envelopes and dead letters | Kept until the envelope retention that #243 item 231-1 designs | ADR-0024 point 2 |
| Backups | Hold the link, the profile and the memberships until they age out | EP-13#5. A restore re-applies the closure before sign-in reopens (AC-18-6) |
| The identity change log (EP-18) | The closure's entry holds the identity id and the kind of change, **never the person id**, until the oldest backup it protects ages out | After a restore, the restored link maps the identity to the person, the re-applied closure deletes the link again, and the log alone links nothing (constraint on EP-18's G2) |
| The identity service's admin events (90 days, ADR-0026 decision 5) | Name the identity id, never the person id | No link |
| Logs | Kept for the telemetry retention (OQ-08). Api lines hold a keyed hash of the person id; BFF lines hold a keyed hash of the identity id. Paired on `trace_id`, with the key they re-link the two until that retention ends | Decision 7 (F334-01). OQ-08's retention must not exceed the backup retention, and the DPIA lists the pairing |

**Pseudonymous, not anonymous (N-2).** After the link is gone, a retained person id is still personal data. It can be tied back to the person:
- by the content and the times of their entries in a household space, which the other member knows;
- by a backup that still holds the link;
- within the telemetry retention, by the log store and the hash key (decision 7);
- by an operator's notes (D-1's residual);
- by the person themselves.

This ADR assumes the id stays **pseudonymous personal data** for as long as any of these exists. Nothing here relies on the anonymous reading. The DPIA and the narrow legal review (EP-13#8, EP-13#11) must confirm:
- that keeping the person id in audit and measurement records after closure is lawful for their purposes and periods;
- that deleting the link, the profile and the memberships is enough to meet the erasure request for the rest;
- how backups that still hold the link, and the log pairing of decision 7, are treated until they age out.

### 10. Retention versus erasure (P-7, D-2)

- Appending stays the only write to `audit.audit_records` for every application role (ADR-0013). No closure, erasure or migration of this ADR updates or deletes an audit row. Retained rows become harder to link by deleting the link only, outside the audit schema. The append-only grants (ADR-0013 point 2) stay exactly as they are. No audit trigger exists today (checked in `src/Modules/Audit` and the Migrator on 2026-12-08), and this ADR adds none.
- **Audit retention is finite, set later with the narrow legal review (D-2).** A separate issue sets the period and the job that removes expired rows. That job runs under its own database role, which may delete only rows past the period. It is never `decisya_api`, never a module role, and never part of a closure.
  - This ADR leaves room for that role. Nothing here grants `DELETE` to anyone, and nothing here depends on a row's lifetime.
  - Any option that changes an audit row after it is written needs an amendment to ADR-0013 first.

### 11. When the identity id changes (P-8)

- **The person id never changes.** Only the link changes:
  - by one audited IdentityOps operation;
  - in one transaction, as one `UPDATE` of `identity_id` and `linked_at` on the person's single row;
  - so the person never has two live links, or none, while the account is open.

  The global unique index on `identity_id` refuses linking an identity that already belongs to another person.
- **Who may change it, and nowhere else:**
  - the completion of a recovery case whose own proof binds the new identity to the case (EP-25's proof; not decided here);
  - the restore procedure's audited re-apply command (ADR-0026 OP-12).

  Every other caller is refused, and nothing changes (Story 5).
- **In practice no plan flow creates a new identity for an existing person.** Recovery is a re-enrolment of new credentials on the same identity (EP-25#4, ADR-0026 OP-13). The rule is kept for a restore, where an identity may have to be recreated.
- So the relink operation is not built now. The first issue that needs it builds it, with `UPDATE` on `identity_links` and the NFR-96 replacement test, under its own G2 and G3. That issue is EP-18's restore work, or EP-25's if its design does create a new identity.
- Its audit record names the person id, the case or restore reference and the outcome. It holds no identity id and no email (Story 5).

### 12. Operator lookups (P-10, D-1)

| From | To | How | What its audit record holds |
| --- | --- | --- | --- |
| A support case or a pending closure in the queue | The person | The case or closure carries the person id internally. The queue shows the case reference, never a sign-in email or name (EP-28#2) | The operator's person id, the case or closure reference, the outcome |
| An email the operator holds ("request date recorded", EP-12#8) | A pending self-service closure | The owning module (EP-28's G2) matches the email against the profile copy it keeps until completion (decision 9). It never goes through the identity service: ADR-0026's operations have no search. An address with no pending closure, with or without an account, gets the same answer, "none" | The operator's person id, the closure reference if found, the outcome. **Never the email** |
| A person id, in the admin console | That person's audit records (EP-14#3) | An audited admin command at the device-bound level, reading through the future `decisya_audit` reader role (ADR-0013 point 3). The only place a person id is displayed (D-1) | The operator's person id, the target person id, the outcome. No email or name |
| A report (EP-15, EP-17) | Nothing personal | Counts only. Per-person counts are aggregated on the server, and no report output type carries a person id | The operator's person id and the report kind |

Every lookup is an audited admin command at `/api/admin`'s device-bound level (EP-28#2, NFR-05).

### 13. Migration and the real-user gate (P-9)

- **No data migration is planned.** Every user is synthetic. Both implementation issues, I-1a and I-1b, must land **before EP-04's G4 and before any real user signs up** (the invite-only beta, EP-13#8).
- **The real-user gate is procedural** (Marco, 2026-12-08, Q334-2 (a); G3 S334-02).
  - EP-13#8's release-blocker list for the invite-only beta names "I-1a and I-1b merged", next to the DPIA.
  - No code refuses the beta before I-1b. If the beta opened first by mistake, I-1b's migration guard would only **detect** it, by refusing to run. Real identity ids already written to append-only audit rows would then stay until D-2's retention job exists.
- **Existing synthetic rows (Marco, 2026-12-08, Q-3 (a)).**
  - I-1b's Tenancy and Audit migrations **refuse to run on a table that holds rows**. They fail with a fixed message that names the table and the fresh-database step. They never delete, rewrite or map a row.
  - The development database is recreated empty. That is allowed only while every user is synthetic, like the realm rebuild of #121. No deployed stack exists yet (`docs/compliance/phase-0-exit.md` item 1). If one exists by then, it is recreated empty under the same rule. The runbook carries the step in both forms (VS 2026 and CLI).
  - Testcontainers databases start empty, so CI is unaffected.
- **If a record with a real identity id ever exists before the implementation lands,** the refusal stops the migration. A migration plan then needs its own ADR before the beta.
  - **Mapping old audit rows to person ids is refused.** It would need `UPDATE` on audit rows (P-7). The rows would keep their identity ids until their retention ends, and the plan would have to say so in the privacy notice.
  - Memberships could be mapped by minting person ids for their identity ids in IdentityOps, under that ADR.

### 14. Effort, order and dates

- **Two implementation issues, split at the `ICurrentCaller` seam (Marco, 2026-12-08, Q-2).** The architecture note outlines both; Marco creates them. Each is size **M** (3 to 5 working days), about L together (6 to 10 days, by analogy with #21 and #341).
  - **I-1a** adds the `PersonId` type and its converters, and the IdentityOps module pair with the link and the resolver. The caller context resolves the person, and `ICurrentCaller.PersonId` is added beside `UserId`. Nothing existing breaks.
  - **I-1b** switches Tenancy, Audit, Entitlements, the envelope, the log field and the members endpoint to the person id. It adds `ITenantMemberSet` and the migration guards, and removes `ICurrentCaller.UserId`.
  - Together they deliver Stories 1, 2 and 7. Story 3 is proven in EP-04#5. Stories 4 to 6 are carried by their epics (EP-12 with ADR-0026 D-4; EP-18 or EP-25; EP-28 and EP-14#3), using this ADR's rules as their inputs.
  - Lanes: backend-dev for SharedKernel, the modules, Persistence and the Migrator; identity-dev for `Decisya.Api/Authentication`; platform-dev for the AppHost parameter and role; devops for the stack's Compose secret and the runbook; the main session for the two new project files and the solution.
  - No Ostium dependency, no new package, no durable messaging.
- **Order:**
  1. Marco accepted this ADR on 2026-12-08, a month before the 2027-01-08 deadline. That gives I-1a and I-1b room.
  2. I-1a, then I-1b. The interim state, with `UserId` and `PersonId` side by side, ends when I-1b merges.
  3. Both land before EP-04's G4 (EP-04 planned start 2027-01-17).
  4. EP-04#5 adds the creator and last editor (decision 5 c).
  5. Then EP-14, EP-17, EP-12, EP-28, EP-25 or EP-18 as the plan orders them.
- **Date risk.** The ADR was accepted on 2026-12-08, so I-1a and I-1b (two M issues, about 6 to 10 working days, plus a second G1 to G7 cycle of about a day) can start well before EP-04's planned start of 2027-01-17. If they still slip, EP-04's G4 waits for I-1b. EP-04 must not store a person in any other form in the meantime.
- **Greenlight (D-024 thread):** the effort is two M issues (about L), and the carriers are I-1a and I-1b.

### Consequences

- Good:
  - Records that stay after a closure (audit, measurement, entries) never hold the identity id, an email or a name. Deleting one row separates them from the sign-in identity (NFR-94, EP-12#9).
  - No audit row is ever rewritten. ADR-0013's append-only model and grants stay as they are (P-7).
  - "Who" in every record comes from Decisya's own link, resolved from the validated token. No realm setting, claim or request chooses it.
  - No module can read the identity id any more: `ICurrentCaller` no longer carries it.
  - The HTTP boundary refuses a person id:
    - the typed form by the refusing converter, with property-level converters banned (R-P12);
    - the `Guid` and `string` forms by the pinned readers (R-P24);
    - any route that slips through is caught by the canary sweep over every route (R-P20).

    The type cannot be bound from a route, a query or a header.
  - A change of identity (restore, or recovery if it ever creates an identity) keeps a person's history whole (NFR-96).
  - Nothing waits for Ostium or durable messaging.
- Bad:
  - **Breaking, for the test-engineer and anyone who reads the members list or audit rows:**
    - `ICurrentCaller.UserId` is removed (test doubles and assertions in the Api, Tenancy, Audit, Entitlements, Ledger, Admin, SharedKernel and architecture suites use it today);
    - `MemberDto.UserId` is removed and `IsCaller` added;
    - `audit_records.actor_user_id` becomes `actor_person_id`;
    - `memberships.user_id` becomes `person_id`;
    - the envelope caller id changes format;
    - the `user_id` log field hashes a different input.

    They are told by this ADR, I-1b's G1 and its PR body. The SPA does not call the members endpoint.
  - **Breaking for Marco's development database:** it is recreated empty (decision 13). Any synthetic audit rows from Phase 0 go with it. No deployed stack exists yet.
  - One indexed read per authenticated Api request, and one more module role, connection string and AppHost parameter.
  - IdentityOps exists before its identity operations do. Its boundary rules apply from I-1a.
  - The platform scope for admin links is a new concept. Every place that lists tenants must ignore it, and a tenant claim equal to it is refused. OQ-13 (where beta codes live) may want the same scope; this ADR sets the pattern.
  - Two issues cost a second G1 to G7 cycle, about a day of process.
  - EP-10's ADR inherits a constraint: the link follows the identity's scope attribute (decision 3).
  - Correlating BFF and Api log lines by `user_id` stops working; `trace_id` remains.
  - **Residual R-LOGPAIR (Q334-1 (a); G3 F334-01).** Within the telemetry retention, the log store and the hash key re-link a person id to an identity id (decision 7).
    - Not prevented. Contained only by the retention, which must not exceed the backup retention, and by the key's custody.
    - The DPIA lists it.
  - **Residual R-CLOSURE-TAIL (G3 M334-02 (c)).** The protection of decision 9's link row rests on ADR-0026 D-4 and EP-12 implementing the second session end and the wait.
    - If they fail, an orphan link that holds an erased identity id, plus a re-created empty tenant, outlives the closure, and nothing removes it.
    - EP-12#9's acceptance test covers this case: a request with a token issued before the deletion, sent after completion, creates no link.
    - The wait's value is set with EP-12 and needs no decision now. Until then, no closure exists to trigger the case.
  - **Residual R-INTERIM (Q334-2 (a)).** Until I-1b merges, NFR-94 does not hold, and the real-user gate is procedural only (decision 13). Message scopes have no person id in the interim; `PersonId` throws there, so it fails closed.
- Changes to earlier decisions:
  - ADR-0024 points 3 and 4: the caller id's value and its check (decision 8). Dated pointer written into ADR-0024 on 2026-12-08.
  - ADR-0026's architecture note: the link is created by IdentityOps' resolver at the first authenticated request (decision 2). IdentityOps' Contracts gain the resolver, whose input names the identity (`IdentitySubject`): the one exception to "no public member carries an identity id", used only by the Api's caller context.
  - ADR-0013: its text is unchanged. The actor column's type and name change (decision 5 b).
  - ADR-0026 decision 10 step 4 (G6-334-01): the link removal also waits for the second session end and the token-lifetime wait (decision 9). This applies on both the confirmed-deletion path and the recorded-manual-step path of option (d). Dated pointer written into ADR-0026 on 2026-12-08.
  - ADR-0012 point 6 and its Consequences (G6-334-03): `IPersonResolver` is the one Contracts member that takes a `TenantResolution` and also writes (decision 4). Dated pointer written into ADR-0012 on 2026-12-08.
- Invariants: no `CLAUDE.md` invariant changes. Every link row carries a `tenant_id`, and the platform scope is a tenant id with no tenant. The "hashed `user_id`" observability rule keeps its field name; its input becomes the person id (decision 7).
- Enforced by (rules and test classes in the architecture note, "Architecture-test rules to add"):
  - `Decisya.ArchitectureTests`:
    - `PersonId.New()` is called only in IdentityOps;
    - only `Decisya.Api.Authentication` uses `IPersonResolver` and `IdentitySubject`;
    - `ICurrentCaller`'s exact shape;
    - no identity-id, email or person-name column or EF property outside `identity_ops.identity_links`;
    - the IdentityOps module boundary;
    - `AuditEntry` has no actor;
    - the catalogue entries;
    - the pinned readers of `PersonId.Value` and `ToCanonicalString()` (R-P24);
    - no property-level `[JsonConverter]` on a `PersonId` member, and no unchecked serializer options in endpoint code (R-P12).
  - `Decisya.SharedKernel.Tests`: `PersonId`'s shape, parsing, masked `ToString` and converters.
  - Api tests: the HTTP refusal, the caller-context order, the envelope round trip, and logs and metrics with canaries. The canary sweep enumerates the routes from `EndpointDataSource` (R-P20).
  - Integration on real Postgres:
    - the parallel first-sign-in race (NFR-96): 1 person, 1 link and 1 membership over repeated runs;
    - two-tenant isolation of links;
    - the role grants;
    - the migrations' refusal on non-empty tables;
    - NFR-95's canary sweep over every tenant-facing endpoint.

## Decided (Marco, 2026-12-08)

Marco answered the architecture note's open questions on 2026-12-08. His words, as relayed by the coordinator: "Q-1 (a), Q-2 split into two, Q-3 (a)". He accepted the ADR itself separately, on the same day (the "Accepted" line at the end of this section).

- **Q-1 (a). Platform admins' links live in a reserved platform scope.** End users keep home-tenant links (decisions 3 and 4).
  - Not chosen: (b), the platform scope for every link; (c), an exception to invariant 1.
  - Risks accepted with it: anything that lists tenants must ignore the scope; OQ-13 may follow the same pattern.
- **Q-2. Split into two issues, I-1a and I-1b, each of size M, at the `ICurrentCaller` seam.**
  - Together they deliver Stories 1, 2 and 7 plus `ITenantMemberSet`.
  - Story 3 is proven in EP-04#5. Stories 4 to 6 are carried by their epics (decision 14).
  - Risks accepted with it: EP-04's G2 adopts decision 5 c and rule R-P22 as written; a second G1 to G7 cycle; an interim state that ends when I-1b merges.
- **Q-3 (a). The migrations refuse non-empty tables.** The development database is recreated empty while every user is synthetic. No deployed stack exists yet (decision 13).
  - Not chosen: (b), a deleting migration that would need an ADR-0013 amendment; (c), legacy columns.
  - Risk accepted with it: synthetic development data is lost.

G3's threat delta (`docs/security/threat-models/334-person-id.md`) asked two more questions. Marco answered them on 2026-12-08, in his words as relayed by the coordinator: "Q334-1 (a), Q334-2 (a)".

- **Q334-1 (a). The BFF keeps its hashed `user_id`, and the log pairing is stated at full scope** (decision 7, decision 9's "Logs" row, residual R-LOGPAIR).
  - Not chosen: (b), dropping `user_id` from the BFF's lines and keeping only `trace_id` and the session-partition hash. It would have kept the logs free of any value derived from the identity id. It would also have cost the per-person view of sign-in failures and refusals at the BFF, and a BFF change, probably with an Ostium exchange item.
  - Risks accepted with it:
    - within the telemetry retention, the log store and the key re-link a person id to an identity id;
    - this lasts no longer than the backups only if OQ-08's retention respects the bound of decision 7;
    - the DPIA must list it.
- **Q334-2 (a). The real-user gate is procedural:** EP-13#8's release-blocker list names I-1a and I-1b merged (decision 13, residual R-INTERIM).
  - Not chosen: (b), an Api that refuses to start with the beta sign-up setting on unless the person-id migrations are applied. It would have prevented the case instead of detecting it, at the cost of code, a test and a start-up refusal for a state that ends when I-1b merges.
  - Risk accepted with it: if the beta opened before I-1b by mistake, the migration guard only detects it, and real identity ids stay in append-only audit rows until D-2's retention job exists.

**Accepted (Marco, 2026-12-08):** ADR-0028, together with residuals **R-LOGPAIR**, **R-CLOSURE-TAIL** and **R-INTERIM**, each by name and at its full scope as stated in Consequences. Marco's words, verbatim as relayed by the coordinator (his message ends "ADR-002"): "I accept ADR-0028, and accept R-LOGPAIR, R-CLOSURE-TAIL and R-INTERIM at their full scope as stated in ADR-002"

## Amendments

<!-- Dated, attributed additions only; earlier text is never rewritten. Example: "Amended YYYY-MM-DD (#n): ..." -->
