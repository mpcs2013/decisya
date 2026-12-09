# Requirements – #401: person id type, identity link and caller resolution (ADR-0028, part 1 of 2)

- Issue: #401 (feature, full tier, host run; manifest `docs/ai/pipeline/401.md`). Branch `issue/401-person-id-link`. Part 2 is #402 (breaking; starts after this merges).
- This file does not restate [`334-person-id.md`](334-person-id.md) (P-1 to P-11, Stories 1 to 7, D-1 to D-3, NFR-94 to NFR-96). It references them and writes only the stories and criteria this part delivers. The design is ADR-0028 and `docs/architecture/334-person-id.md` ("I-1a" outline, rules R-P01 to R-P24); the rule ids below are that note's.
- Plan gate (addendum): the person id gates nothing. It has no entitlement feature key and applies to every plan. No story is financial advice, so no disclaimer criterion applies.

## 1. Who needs it, and what changes for whom

| Who | Need |
| --- | --- |
| A person using Decisya (any role) | Their first sign-in names them by an internal id, with no email or name stored beside it. They notice nothing. |
| Marco as admin (platform admin) | Admin actions get a person id too, under a scope that is no tenant. |
| The #402 and EP-04 developers | A caller that already carries `PersonId`, a link to read, and an HTTP boundary that refuses the id. |
| The data-protection side | One place, `identity_ops.identity_links`, holds the identity id (NFR-94, link half). |

**Does it change behaviour someone already relies on?** No behaviour is removed: this part is additive and the PR body says "additive; no breaking change". Two things are announced because someone may notice them:
1. Every authenticated request now depends on `identity_ops` (one indexed read per request, and a first-request insert). The PR body says so (G3 S334-03). NFR-97 sets the failure behaviour.
2. A token whose `tenant_id` claim equals the reserved platform scope gets the generic 403. No real token can carry it today. The announcement goes to Marco (realm configuration) and the test-engineer.

Interim state until #402: `ICurrentCaller` carries `UserId` and `PersonId` side by side. HTTP scopes set both; message scopes set only `UserId` (`PersonId` throws there). Nothing outside tests reads `PersonId` yet (R-P23 freezes the readers of `UserId`).

## 2. What #334 criteria this part delivers

| #334 criterion | Delivered by | Here |
| --- | --- | --- |
| Story 1, scenario 1, link half (one person id, link holds no email or name; the membership half is #402) | #401 (S1 below) | partial |
| Story 1, scenario 2 / NFR-96 race, link half (1 person id, 1 link, no 5xx) | #401 (S2); membership half in #402 | partial |
| Story 1, scenario 3 (one person, two memberships) | #402 | no |
| Story 2 (audit actor), Story 7 logs and metrics (R-P14, R-P15), NFR-95 over endpoints (R-P20), the members list change | #402 | no |
| Story 3 (entry creator and editor) | EP-04#5 | no |
| Stories 4, 5, 6, NFR-96's replacement half | ADR-0026 D-4 / D-9 / EP-12; EP-18 or EP-25; EP-14#3 / EP-28 | no |
| NFR-94, model side for link and platform scope; the identity id only in `identity_links` | #401 for what exists at merge (S1); R-P05 and R-P06 are #402 | partial |
| NFR-95, HTTP refusal of the id (R-P12) | #401 (S4); the full sweep of routes is #402 | partial |
| P-3 (never derived, version 4), P-4 (never shown, type level), P-11 (link unique in both directions) | #401 (S1, S4, S5) | yes |

## 3. Stories and acceptance criteria

### Story 1: A first sign-in mints one person id and one link

*As a person signing in for the first time, I want Decisya to give me an internal person id and keep my sign-in identity only in a separate link, so that nothing else Decisya stores about me needs my identity id, email or name.* (#334 Story 1 scenario 1, link part; P-3, P-11, NFR-94 link half)

```gherkin
Scenario: The first authenticated request mints one person id and one link
  Given a synthetic person with identity id I and tenant claim T has no row in identity_ops.identity_links
  When the person makes the first authenticated request to the Api
  Then identity_ops.identity_links holds exactly 1 row for I
  And that row holds tenant_id T, one person id P, identity_id I and two timestamps
  And the row holds no email, no name and no other personal value
  And the counter decisya.identity_ops.persons.provisioned increases by 1
  And the request completes as it did before this change

Scenario: A later request finds the same person
  Given the person above already has a link with person id P
  When the person makes 3 further authenticated requests
  Then no row is added to identity_ops.identity_links
  And ICurrentCaller.PersonId equals P in each request
  And persons.provisioned does not increase

Scenario: The person id is random and not derived
  Given 1000 person ids minted by PersonId.New()
  Then each is a version-4 UUID, none is Guid.Empty, and no two are equal
  And PersonId.New() is referenced only in Decisya.Modules.IdentityOps (R-P01)

Scenario: The type cannot be misread or bound
  Given the PersonId type
  Then ToString() returns "***" for an initialized and a default value
  And TryParse refuses upper case, braces, whitespace, Guid.Empty, 35 characters, 37 characters and "0x" forms
  And PersonId has no string TryParse overload and is not IParsable, so it is never bound from a route, query or header
  And PersonId is marked [Sensitive] (R-P04)
```

### Story 2: Parallel first requests give one link

*As Marco as owner of integrity, I want a burst of first requests from one new person to end with one person id and one link, so that a person is never split in two.* (NFR-96, link half; R-P16)

```gherkin
Scenario: Parallel first requests yield one link and no server error
  Given a synthetic person with no link
  When 20 authenticated requests for that person arrive in parallel on real Postgres
  Then exactly 1 row exists in identity_ops.identity_links for the identity
  And all 20 requests see the same person id
  And no request ends in a 5xx
  And persons.provisioned increases by exactly 1

Scenario: The race is repeated
  Given the scenario above
  When it runs 20 times, each time with a new synthetic person
  Then every run gives 1 link, 1 person id and 0 responses with a 5xx

Scenario: Only the named unique violation is caught
  Given an insert into identity_links fails with a database error other than a violation of ux_identity_links_identity
  When the resolver handles it
  Then the error propagates and no second insert or retry is made
```

### Story 3: Platform admins are linked under the platform scope

*As Marco as platform admin, I want my person id kept under a reserved scope that is no tenant, so that my actions have a person id without giving me a home tenant, and so that no token can claim that scope.* (ADR-0028 decision 4, Marco's Q-1 (a) 2026-12-08; R-P11)

```gherkin
Scenario: A platform admin's link sits under the platform scope
  Given a synthetic platform admin with no tenant_id claim and no link
  When the admin makes the first authenticated request
  Then 1 link row exists with tenant_id equal to IdentityOpsScopes.Platform
  And ICurrentCaller.PersonId equals that row's person id
  And an end user's link never has the platform scope as its tenant_id

Scenario: A token claiming the platform scope gets the generic 403
  Given a validly signed token whose tenant_id claim equals IdentityOpsScopes.Platform
  When it is sent to any route
  Then the response is the generic 403 with no detail naming the scope
  And no link and no person id is created
  And the refusal is logged with the trace id and without the identity id

Scenario: Only the caller-context middleware mints the platform scope
  Given all Decisya assemblies
  Then TenantResolution.For(IdentityOpsScopes.Platform) is minted only by CallerContextMiddleware, only for a platform admin (R-P11)

Scenario: A non-admin without a tenant claim gets no person
  Given a token with no tenant_id claim whose holder is not a platform admin
  When it is sent to a tenant route
  Then the request is refused as it is today
  And no link is created
```

### Story 4: The HTTP boundary refuses the person id

*As Marco as owner of the confidentiality rule, I want any attempt to write or read a person id through an HTTP serializer to fail closed, so that a later DTO cannot leak it by mistake.* (NFR-95, boundary part; ADR-0028 decisions 1 and 6; R-P12, R-P24)

```gherkin
Scenario: The Api's HTTP options refuse a person id
  Given the Api's configured HTTP JSON options
  When an object holding a PersonId is serialized or read through them
  Then the call throws and the thrown message contains no person id

Scenario: The admin endpoint group refuses it too
  Given AdminJson.Options
  When an object holding a PersonId is serialized or read through it
  Then the call throws

Scenario: Any other converter route is closed
  Given all Decisya assemblies and endpoint sources
  Then no PersonId property or field carries a [JsonConverter] attribute
  And no endpoint code builds JsonSerializerOptions without PersonIdRefusingJsonConverter, uses JsonSerializerOptions.Default or Web, or calls JsonSerializer without options
  And each of these checks has a red fixture that fails it

Scenario: The value has pinned readers
  Given all Decisya assemblies
  Then PersonId.Value and PersonId.ToCanonicalString() are referenced only by PersonId, PersonIdJsonConverter and PersonIdValueConverter (R-P24, first three entries)

Scenario: The canonical form is the only in-process form
  Given PersonIdJsonConverter
  When it reads a non-canonical or empty text
  Then it throws JsonException with a fixed message that does not repeat the input
```

### Story 5: Link isolation between tenants, and a restricted role

*As a person in a tenant, I want my link unreachable from any other tenant, so that a person id never lets one tenant reach another's data.* (invariant 1, P-5, R-P17, R-P18)

```gherkin
Scenario: An identity linked under tenant A cannot be resolved under tenant B
  Given identity I is linked under tenant A with person id P
  When a token for identity I with tenant claim B is sent to the Api
  Then the response is the generic 403
  And no second person id and no second link exists
  And tenant A's link row is unchanged
  And persons.refused increases by 1 and one fixed-text warning is logged with no identity, tenant or person value

Scenario: A tenant B caller's lookup never returns tenant A's person
  Given identity I1 linked under tenant A and identity I2 linked under tenant B
  When I2 is resolved under tenant B
  Then the result is I2's person id and never I1's
  And the resolver's context carries no IgnoreQueryFilters

Scenario: A resolver given a non-tenant scope refuses before any query
  Given a TenantResolution whose kind is not Tenant
  When IPersonResolver.ResolveOrProvisionAsync is called with it
  Then InvalidOperationException is thrown before any database query

Scenario: The identity_ops role is least privilege
  Given the migrated database
  Then decisya_identity_ops holds USAGE on schema identity_ops and SELECT and INSERT on identity_links
  And its UPDATE, DELETE and TRUNCATE fail with 42501
  And no other application role holds anything in identity_ops
  And the same holds after the Migrator runs a second time
  And the audit grants are unchanged

Scenario: The link is unique in both directions
  Given a link for person P and identity I
  When a second row for P or for I is inserted
  Then the database refuses it
```

### Story 6: The caller carries the person beside the user id

*As a #402 or EP-04 developer, I want `ICurrentCaller.PersonId` set once per HTTP request beside `UserId`, so that the switch in part 2 is a change of readers and not of plumbing.* (ADR-0028 decision 4; interim state; R-P08 to R-P10, R-P23)

```gherkin
Scenario: PersonId is set once per HTTP request
  Given an authenticated request
  When RequestCaller.Set runs
  Then it runs exactly once and sets UserId and PersonId together

Scenario: PersonId throws where none is resolved
  Given a message scope (until #402) or a caller before the middleware ran
  When ICurrentCaller.PersonId is read
  Then InvalidOperationException is thrown

Scenario: Existing behaviour is unchanged
  Given the test suite before this change
  Then every existing test passes unchanged in meaning
  And the members list, audit actor, envelope caller and log user_id field carry the same values as before

Scenario: New readers of UserId are refused
  Given all Decisya assemblies
  Then UserId is read only by the members pinned at merge (R-P23)

Scenario: The module boundary holds
  Given the new IdentityOps and IdentityOps.Contracts projects
  Then no other assembly except the composition root references IdentityOps
  And Decisya.Api references only IdentityOps.Contracts, and only from Decisya.Api.Authentication
  And IdentityOps references no Microsoft.AspNetCore assembly and no NodaTime.SystemClock
  And IdentityOps.Contracts exports exactly IPersonResolver, PersonResolution, PersonResolutionStatus, IdentitySubject and IdentityOpsScopes, with no zero-valued enum member (R-P10)
```

### Story 7: A failing identity_ops fails closed

*As Marco as owner of availability and integrity, I want a request to be refused, never let through without a person, when the link store fails, so that no handler runs under an unresolved caller.* (NFR-97; G3 S334-03)

```gherkin
Scenario: identity_ops is down
  Given the identity_ops connection is broken
  When an authenticated request arrives
  Then the response is the generic error with no detail in the body
  And the log holds the full detail with the trace id and no identity id
  And no handler ran and no link or person id was created

Scenario: Recovery needs no manual step
  Given the scenario above
  When the connection is restored
  Then the next authenticated request succeeds
```

### Story 8: Telemetry names no person

*As Marco as owner of the observability rules, I want the new module's telemetry to hold no identifier, so that metrics and traces never track a person.* (NFR-95; CLAUDE.md observability principles)

```gherkin
Scenario: Counters are tagless and the source is registered
  Given the module Decisya.IdentityOps
  Then it registers an ActivitySource and a Meter named "Decisya.IdentityOps"
  And decisya.identity_ops.persons.provisioned and decisya.identity_ops.persons.refused have no tags

Scenario: No personal value reaches a log line, tag or trace
  Given a first request with a canary identity id and a canary tenant id
  When the resolver provisions or refuses
  Then no captured log line, metric tag or span attribute from IdentityOps contains either canary
  And the personal-data catalogue lists PersonId, IdentitySubject, their value members and the link's identity-id property under user-identifier (R-P21, I-1a step), with a red fixture that logs ToCanonicalString() and fails
```

## 4. Quality targets

| Id | Target | Where |
| --- | --- | --- |
| NFR-94 (existing) | Link half: the identity id is stored only in `identity_ops.identity_links`, with no email or name | Story 1 |
| NFR-95 (existing) | Boundary half: the HTTP serializers refuse the person id | Story 4 |
| NFR-96 (existing) | Race, link half: 1 link and 1 person id over at least 20 runs, 0 responses with a 5xx | Story 2 |
| NFR-97 (new, added to `nfr.md`) | When `identity_ops` fails, 0 authenticated requests reach a handler without a person id; recovery with no manual step | Story 7 |
| Persons metrics | 2 tagless counters: `persons.provisioned` and `persons.refused` | Stories 1, 5, 8 |

No latency target is set for the added read: the plan has no budget it must meet and Marco has set none. See note N-1.

## 5. Out of scope

Everything the I-1a outline leaves out: Tenancy, Audit, Entitlements, the envelope, the log field, the members endpoint (#402); the Ledger creator and editor (EP-04#5); the relink, link removal, identity operations and operator commands; admin console display; audit retention (D-2).

## 6. Open questions for Marco

None. Marco answered Q-1 to Q-3, Q334-1 and Q334-2 on 2026-12-08, and the I-1a outline settles the scope. G2 chooses the fixed value of `IdentityOpsScopes.Platform` and the status code of the fail-closed error (Story 7).

## 7. Notes (not blocking)

- **N-1.** The per-request resolver read has no latency target. If G5 or the measurement week (EP-14) shows a cost, a target is added then. Recommendation: do not invent one now; risk: a slow lookup is found late.
- **N-2.** Story 7's failure has no defined behaviour in the architecture note, so this file sets it (fail closed, generic error, NFR-97). G2 may choose the status code; it may not let a request through.
- **N-3.** Real-user gate (Q334-2 (a)): no real user signs up before #401 and #402 have both merged (EP-13#8's release-blocker list). This part alone does not open the beta.
- **N-4.** Each criterion that says "all Decisya assemblies" is an architecture test with a red fixture (R-P01, R-P02, R-P04, R-P08 to R-P12, R-P16 to R-P18, R-P21, R-P23, R-P24).

<!-- gate: G1 | verdict: PASS | issue: #401 -->
