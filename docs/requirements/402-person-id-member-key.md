# Requirements – #402: person id as member key, audit actor and envelope caller (ADR-0028, part 2 of 2)

- Issue: #402 (feature, full tier, host run; manifest `docs/ai/pipeline/402.md`). Branch `issue/402-person-id-member-key`. Part 1 is #401 (merged 2026-12-10; `401-person-id-link.md`). This part is breaking.
- This file does not restate [`334-person-id.md`](334-person-id.md) (P-1 to P-11, Stories 1 to 7, D-1 to D-3, NFR-94 to NFR-96) or [`401-person-id-link.md`](401-person-id-link.md). It references them and writes only what this part delivers. The design is ADR-0028 and `docs/architecture/334-person-id.md` ("I-1b" outline, rules R-P01 to R-P24); the rule ids below are that note's.
- Plan gate (addendum): the person id gates nothing. It has no entitlement feature key and applies to every plan. No story is financial advice, so no disclaimer criterion applies.
- Scope list (issue #402, as data): Tenancy, Audit, Entitlements, envelope and logs, removal of `ICurrentCaller.UserId`, migration guards, rules. Out of scope: the Ledger creator and editor (EP-04#5, R-P22); relink, link removal, identity operations, operator commands, admin console display; measurement events; audit retention (D-2).

## 1. Who needs it, and what changes for whom

| Who | Need |
| --- | --- |
| A person in a space | Their membership and their audited actions are tied to the internal id. They notice nothing; the SPA does not call the members endpoint. |
| Marco as admin and the security reviewer | Audit rows carry the person id, no identity service id. |
| The test-engineer and every developer with a test double of `ICurrentCaller` | `UserId` is gone; `PersonId` is the only identity of the caller. |
| EP-04 developers | `ITenantMemberSet` and an `ICurrentCaller` that carries only a person. |
| The data-protection side | NFR-94 holds for Tenancy and Audit (the Ledger stores no person yet). |

**Behaviour change someone relies on: yes, seven breaking changes. Each is named in the PR body (the "Told by" column of the architecture note) and announced to the people in the table.**

| # | Breaking change | Before | After | Told to |
| --- | --- | --- | --- | --- |
| BC-1 | `ICurrentCaller` and `RequestCaller.Set` | `string UserId`; `Set(resolution, userId, person, ...)` | no `UserId`; `Set(resolution, person, isPlatformAdmin, hasMfaLevel)`; rule R-P23 deleted | test-engineer, every module and test double |
| BC-2 | `MemberDto` and `GET /api/tenancy/members` | `{ userId, role }` | `{ role, isCaller }`, ordered by `created_at` then `person_id` | test-engineer; not the SPA (it calls `/api/tenancy/me` only) |
| BC-3 | Audit actor | `actor_user_id text` (identity id) | `actor_person_id uuid` | Marco, the security reviewer, the future admin audit read (EP-14#3) |
| BC-4 | Membership key | unique (`tenant_id`, `user_id`) | unique (`tenant_id`, `person_id`), `ux_memberships_tenant_person` | Tenancy race tests (NFR-32 kept) |
| BC-5 | Envelope caller id | identity id, 1 to 128 characters | canonical person id only; anything else is refused as `no-caller` | messaging tests |
| BC-6 | Log field `user_id` | keyed hash of the identity id | keyed hash of the person id under the label `decisya.person_id.v1`; the BFF keeps its own hashed `user_id` | log readers; correlation between BFF and Api moves to `trace_id` (R-LOGPAIR) |
| BC-7 | Development database | synthetic rows | the two migrations refuse non-empty tables; Marco recreates the database empty | Marco |

## 2. What #334 criteria this part delivers

| #334 criterion | Delivered by | Here |
| --- | --- | --- |
| Story 1 scenario 1 (membership half: person id and role "owner", no identity id, email or name) | #402 (S1); link half was #401 | yes |
| Story 1 scenario 2 / NFR-96 race, membership half (1 person id, 1 membership, no 5xx) | #402 (S1) | yes |
| Story 1 scenario 3 (one person, two memberships) | #402 at model level (S1); the admin read comes with EP-14#3 | partial, as the issue states |
| Story 2 (all three scenarios) | #402 (S3) | yes |
| Story 7 (logs mask the id; metrics carry none) | #402 (S5) | yes |
| Story 6, last three scenarios, and NFR-95 over tenant-facing routes | #402 for routes that exist at merge (S6); admin console display is EP-14#3 and EP-28 | partial |
| NFR-94 Tenancy and Audit; model and schema rules R-P05, R-P06 | #402 (S7) | yes |
| Story 3 (entry creator and editor) | EP-04#5 | no |
| Stories 4, 5; Story 6 first three scenarios; NFR-96 replacement half | ADR-0026 D-4 / D-9 / EP-12; EP-18 or EP-25; EP-28 / EP-14#3 | no |

## 3. Stories and acceptance criteria

### Story 1: Members are keyed by the person id, and the first-sign-in race holds

*As a person signing in for the first time, I want my space's membership tied to my internal person id, so that my membership stays valid when my sign-in identity changes.* (#334 Story 1; P-5; NFR-32, NFR-94, NFR-96; R-P16, R-P17 membership half)

```gherkin
Scenario: The first sign-in provisions a membership that holds the person id
  Given a synthetic person with no link and no membership signs in for the first time
  When Decisya provisions the person's space
  Then one link and one person id P exist
  And tenancy.memberships holds one row for the person with person_id P and role "Owner"
  And the membership row has no column for an identity id, an email or a name

Scenario: The first-sign-in race still yields one membership
  Given a synthetic person with no link and no membership
  When 20 authenticated requests for that person arrive in parallel on real Postgres
  Then exactly 1 person id, 1 link and 1 membership exist
  And no request ends in a 5xx
  And the same holds over 20 runs, each with a new synthetic person

Scenario: Only the named membership violation is caught
  Given an insert into tenancy.memberships fails with a database error other than a violation of ux_memberships_tenant_person
  When the gate handles it
  Then the error propagates and no retry or second insert is made

Scenario: One person in two spaces holds two memberships with the same person id
  Given a person who owns space A and is a member of space B (rows written at the model level)
  When the membership rows are read through the module's own context
  Then there are 2 rows with the same person_id and 2 different tenant_id values

Scenario: The membership key is unique per tenant and person
  Given a membership for person P in tenant T
  When a second membership for P in T is inserted
  Then the database refuses it
  And the same person in another tenant is accepted

Scenario: The caller's role and the owner policy use the person id
  Given an owner and a plain member in one space
  When each calls an endpoint that needs the owner role
  Then the owner is allowed and the member gets the generic 403
  And no identity id is read to decide it
```

### Story 2: The members list shows role and "is me", never an id; ITenantMemberSet is a fact

*As a person in a space, I want the members list to show roles and which row is me, so that I see who is in the space without any internal id reaching my browser.* (ADR-0028 decision 6; NFR-95; R-P20 for this route)

```gherkin
Scenario: The members list carries only role and isCaller
  Given a space with an owner Alice and a member Bob
  When Alice calls GET /api/tenancy/members
  Then the response has 2 items
  And each item has exactly the properties "role" and "isCaller"
  And Alice's item has isCaller true and Bob's has isCaller false
  And no response body or header holds a person id or an identity id

Scenario: The list is ordered server side
  Given 3 members with different creation times
  When the owner reads the list
  Then the items are ordered by created_at, then by person_id

Scenario: A member who is not the owner is refused
  Given a plain member
  When the member calls GET /api/tenancy/members
  Then the response is the generic 403

Scenario: ITenantMemberSet returns the current tenant's members
  Given tenant A holds persons P1 and P2 and tenant B holds P3
  When ITenantMemberSet.GetCurrentAsync runs under tenant A
  Then the result is { P1, P2 }

Scenario: ITenantMemberSet outside a tenant scope returns nothing
  Given an ambient resolution that is not Tenant
  When ITenantMemberSet.GetCurrentAsync runs
  Then the result is empty and no query is run

Scenario: ITenantMemberSet cannot leave the tenant
  Given persons in tenants A and B
  When it runs under tenant B
  Then no person of tenant A is returned
  And the code path uses no IgnoreQueryFilters
```

### Story 3: Audit actors are the person id (#334 Story 2)

*As Marco as admin, I want each audit record's actor to be the person id, so that the append-only audit holds nothing that identifies a person without the link.* (P-7; ADR-0013; NFR-94; R-P07)

```gherkin
Scenario: An audited command records the person id as the actor
  Given a signed-in caller with person id P and identity id I
  When the caller runs a command that writes an audit record
  Then audit.audit_records holds a new row with actor_person_id P
  And no column of the row holds I, the email or the name

Scenario: A caller cannot choose the actor
  Given the Audit contract
  Then AuditEntry has no member of type PersonId and none named Actor*
  And IAuditWriter.AppendAsync has no such parameter
  And the writer reads ICurrentCaller.PersonId itself

Scenario: A writer with no resolved person refuses to write
  Given a caller whose PersonId is not resolved
  When a module calls the audit writer
  Then InvalidOperationException is thrown and no row is written

Scenario: Audit rows stay append-only
  Given the migrated audit table
  When the application's database role tries to UPDATE, DELETE or TRUNCATE a row
  Then the database refuses it with 42501
  And the audit grants are the same as before this change
```

### Story 4: Entitlements and the envelope use the person id

*As Marco as owner of integrity, I want the entitlement actor check and every message's caller id to use the canonical person id and refuse anything else, so that no job runs under an unresolved or forged caller.* (ADR-0028 decision 8; ADR-0024; R-P13)

```gherkin
Scenario: CallerActor requires an initialized person
  Given a caller whose PersonId is initialized
  When an entitlement action asks for the actor
  Then the actor is accepted
  And a caller whose PersonId is not initialized is refused

Scenario: The stamp writes the canonical person id
  Given a request by a caller with person id P in tenant T
  When the application sends a Wolverine message
  Then the header decisya-caller-id holds P in the lower-case 36-character "D" form
  And no other caller id form is written

Scenario: The receive side sets the scope's person from a canonical caller id
  Given a message with a valid tenant and caller id P
  When the receive middleware handles it
  Then ICurrentCaller.PersonId equals P inside the handler
  And the audit writer inside the handler writes actor_person_id P

Scenario Outline: The receive side refuses a non-canonical caller id
  Given a message with a valid tenant and the caller id "<value>"
  When the receive middleware handles it
  Then the message is refused as no-caller
  And no handler runs and no audit row is written
  Examples:
    | value                                    |
    | an upper-case person id                  |
    | a person id with braces or spaces        |
    | Guid.Empty                               |
    | an empty text                            |
    | an identity service id (a sub claim)     |
    | a text of 35 or 37 characters            |

Scenario: A reserved tenant in an envelope is refused
  Given a message whose tenant equals IdentityOpsScopes.Platform
  When the receive middleware handles it
  Then the message is refused and no handler runs
```

### Story 5: Logs and metrics hold no person id (#334 Story 7)

*As Marco as owner of the observability rules, I want the log field `user_id` to be a keyed hash of the person id under its own label, and no person id anywhere else, so that logs and metrics do not track a person.* (G3 F334-02; R-P14, R-P15, R-P24)

```gherkin
Scenario: user_id is the keyed hash of the person id
  Given a request by a caller with canary person id P and canary identity id I
  When the application writes its structured log lines for the request
  Then user_id equals the keyed hash of P under the label "decisya.person_id.v1"
  And no log line holds P or I unmasked

Scenario: The same holds for a message
  Given a message handled with caller id P
  When the handler writes log lines
  Then user_id is the same hash as for the request of P
  And no line holds P or I

Scenario: The label separates the hash from the BFF's hash
  Given the BFF's hash of identity id I and the Api's hash of person id P
  Then the two values are computed under different labels
  And the Api's hash is not equal to the hash of P's text under any other label

Scenario: Metrics and traces carry no person id
  Given a MeterListener and an ActivityListener over all Decisya.* sources
  When a canary request and a canary message are handled
  Then no tag or attribute value contains P, I or an amount

Scenario: The hash input is a pinned reader
  Given all Decisya assemblies
  Then PersonId.Value and ToCanonicalString() are referenced only by the pinned types of #401 plus the envelope stamp and the log hash input (R-P24, I-1b step)
  And a red fixture that reads either from another type fails the rule

Scenario: The catalogue lists the new names
  Given the personal-data catalogue
  Then ActorPersonId is listed under user-identifier (R-P21, I-1b step)
  And a red fixture that logs it fails the rule
```

### Story 6: No tenant-facing route exposes a person id (NFR-95)

*As Marco as owner of confidentiality, I want every tenant-facing route proven free of person ids with two tenants, so that a new endpoint cannot leak one by default.* (R-P20)

```gherkin
Scenario: Every tenant-facing route has a canary scenario
  Given the routes read from the Api's EndpointDataSource
  When the test lists every route outside /api/admin, /health and /alive
  Then each has a canary scenario
  And a route with none fails the test

Scenario: Two tenants, canary person ids, no leak
  Given two synthetic tenants with canary person ids and canary identity ids
  When each tenant's caller calls every tenant-facing route with valid and invalid input
  Then no response body, header or URL holds any canary person id or identity id
  And a response to tenant A never holds a value that belongs to tenant B

Scenario: A route added later fails until covered
  Given a synthetic route added to the data source in a red fixture
  When the test runs
  Then it fails and names the route
```

### Story 7: A migration guard refuses a non-empty table (NFR-94, P-9; Marco Q-3 (a))

*As Marco as admin, I want the two migrations to refuse a table that holds rows, so that no code ever deletes or rewrites a row, and a database that holds real records cannot be migrated by mistake.* (R-P19; ADR-0013 unchanged)

```gherkin
Scenario: The Tenancy migration refuses a non-empty memberships table
  Given tenancy.memberships holds one synthetic row
  When the Migrator runs the person-id migration
  Then it throws a fixed message that names the table and the fresh-database step
  And the table, its columns and its row are unchanged
  And the message holds no row value

Scenario: The Audit migration refuses a non-empty audit table
  Given audit.audit_records holds one synthetic row
  When the Migrator runs the person-id migration
  Then it throws a fixed message that names the table and the fresh-database step
  And the table, its columns and its row are unchanged

Scenario: Empty tables migrate
  Given both tables are empty
  When the Migrator runs
  Then memberships have person_id and ux_memberships_tenant_person and no user_id
  And audit_records has actor_person_id and no actor_user_id
  And the grants of the application roles are the same as before

Scenario: The guard deletes nothing
  Given the two migration sources
  Then they contain no DELETE, UPDATE or TRUNCATE statement

Scenario: The runbook recreates the development database empty
  Given the runbook
  Then it holds the step in two forms side by side, VS 2026 UI path and CLI path
  And it says to export any synthetic data that is evidence first

Scenario: No identity column remains in Tenancy and Audit (NFR-94)
  Given the model snapshots and the EF models of all modules
  Then no column or mapped property is named user_id, actor_user_id, sub, subject, email, user_name, username or display_name, nor of type IdentitySubject
  And the one exception is identity_ops.identity_links.identity_id (R-P05, R-P06)
  And each rule has a red fixture
```

### Story 8: ICurrentCaller has no identity id (R-P03)

*As Marco as owner of the boundary, I want `ICurrentCaller` to carry only the person, so that no module can read the identity service's id.* (ADR-0028 decision 4)

```gherkin
Scenario: The caller shape is exactly PersonId and IsPlatformAdmin
  Given ICurrentCaller
  Then it declares exactly PersonId PersonId and bool IsPlatformAdmin
  And no member returns string

Scenario: RequestCaller.Set takes no user id
  Given the middleware and the envelope middleware
  When each sets the caller
  Then RequestCaller.Set has no userId parameter and runs exactly once per request or job
  And a None caller that is not a platform admin has PersonId unresolved, and reading it throws InvalidOperationException

Scenario: A message scope carries a person
  Given a message with a canonical caller id
  When the handler reads ICurrentCaller.PersonId
  Then it does not throw

Scenario: The freeze rule is gone with the member
  Given all Decisya assemblies
  Then UserIdReaderFreezeTests does not exist and no assembly refers to ICurrentCaller.UserId
```

### Story 9: Two-tenant isolation and a refused caller (R-P17 membership half)

*As a person in a tenant, I want my membership unreachable from any other tenant, and a refused caller to leave nothing behind that another tenant can reach.* (invariant 1; B401-02)

```gherkin
Scenario: An identity linked under tenant A gets no membership under tenant B
  Given identity I is linked under tenant A with person P and a membership in A
  When a token for I with tenant claim B is sent to the Api
  Then the response is the generic 403
  And tenancy.memberships holds no row for P in B and A's membership is unchanged

Scenario: Tenant B's owner never sees tenant A's members
  Given owners Alice in tenant A and Bob in tenant B
  When Bob calls GET /api/tenancy/members
  Then the list holds only Bob's tenant's members
  And ITenantMemberSet under B never returns Alice's person

Scenario: Tenant B's audit rows are not read through tenant A
  Given audit rows written by callers in tenants A and B
  When the Audit read model of tenant A runs
  Then no row of tenant B is returned

Scenario: The gate refuses a caller who is not a member and an existing tenant
  Given a caller with a valid link whose claim names an existing tenant where the caller has no membership
  When the gate refuses the caller
  Then no membership row is created and the response is the generic 403
  And one fixed-text warning is logged with no identity, tenant or person value
  And a second request by the same identity under the same tenant creates no second link
```

## 4. Quality targets

No new row is added to `docs/requirements/nfr.md`: this part adds no new measurable target. NFR-94 to NFR-97 exist and are measured as below.

| Id | Target | Measured here by |
| --- | --- | --- |
| NFR-94 | 0 stored records in Tenancy and Audit hold an identity service id, email or name (Ledger stores no person yet) | R-P05, R-P06 (Story 7), Story 1 first scenario, Story 3 first scenario |
| NFR-95 | 0 person ids in tenant-facing response bodies, headers, URLs, unmasked logs, metric attributes, two synthetic tenants | R-P20 (Story 6), R-P14, R-P15 (Story 5), Story 2 |
| NFR-96 | Race half: 1 person id and 1 membership over repeated runs (20 runs, 20 parallel requests) | Story 1, second scenario, real Postgres. The replacement half stays with EP-18 or EP-25 |
| NFR-97 (existing, #401) | identity_ops failing still fails closed | unchanged and re-run; no change of behaviour |
| NFR-32 (existing) | First-provisioning race safe | Story 1 |

## 5. Notes and open questions

**Open questions for Marco: none.** Marco answered Q-1 to Q-3, Q334-1 and Q334-2 on 2026-12-08 and the I-1b outline settles the scope.

**Points left to G2 (architect), not Marco:**
- **N-1 (B401-02).** What happens to a link minted under a tenant where the gate then refuses the caller: keep it, or not. Story 9's last scenario fixes what must be observable (no membership, generic 403, fixed-text warning, no second link) and leaves the choice open. Options: (a) keep the link and log the refusal (the link is harmless and unique per identity; recommended, since IdentityOps has no delete before the removal issue; risk: an orphan link under a foreign tenant stays, so EP-12 and EP-18 must not select by `tenant_id` alone); (b) refuse before the link is minted (needs the gate to run first, which reorders the middleware; risk: larger change, breaks the I-1a sequence).
- **N-2.** The receive middleware refuses the reserved platform scope in an envelope (Story 4, last scenario; from #401 architecture N-2) and R-P11 gains it.
- **N-3.** R-P08 (d) watch item from #401 G6: no `IdentityOps` type may inject the ambient `ICurrentTenant`. G5 keeps it asserted if G2 adds a signature scan.
- **N-4.** The audit table and membership guard messages are fixed text; G2 names them.
- **N-5.** Real-user gate (Q334-2 (a)): this part merged with #401 opens the gate EP-13#8 names. The guard only detects a mistake (R-INTERIM).
- **N-6.** Story 8, third scenario ("a message scope carries a person") changes what #401 recorded as "PersonId throws in a message scope"; its test is amended, not deleted.

## 6. Traceability

To be filled by the test-engineer at G5.

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | First sign-in provisions a membership holding the person id | | |
| 1 | The first-sign-in race still yields one membership | | |
| 1 | Only the named membership violation is caught | | |
| 1 | One person in two spaces holds two memberships | | |
| 1 | The membership key is unique per tenant and person | | |
| 1 | The caller's role and the owner policy use the person id | | |
| 2 | The members list carries only role and isCaller | | |
| 2 | The list is ordered server side | | |
| 2 | A member who is not the owner is refused | | |
| 2 | ITenantMemberSet returns the current tenant's members | | |
| 2 | ITenantMemberSet outside a tenant scope returns nothing | | |
| 2 | ITenantMemberSet cannot leave the tenant | | |
| 3 | An audited command records the person id as the actor | | |
| 3 | A caller cannot choose the actor | | |
| 3 | A writer with no resolved person refuses to write | | |
| 3 | Audit rows stay append-only | | |
| 4 | CallerActor requires an initialized person | | |
| 4 | The stamp writes the canonical person id | | |
| 4 | The receive side sets the scope's person | | |
| 4 | The receive side refuses a non-canonical caller id (6 examples) | | |
| 4 | A reserved tenant in an envelope is refused | | |
| 5 | user_id is the keyed hash of the person id | | |
| 5 | The same holds for a message | | |
| 5 | The label separates the hash from the BFF's hash | | |
| 5 | Metrics and traces carry no person id | | |
| 5 | The hash input is a pinned reader | | |
| 5 | The catalogue lists the new names | | |
| 6 | Every tenant-facing route has a canary scenario | | |
| 6 | Two tenants, canary person ids, no leak | | |
| 6 | A route added later fails until covered | | |
| 7 | The Tenancy migration refuses a non-empty table | | |
| 7 | The Audit migration refuses a non-empty table | | |
| 7 | Empty tables migrate | | |
| 7 | The guard deletes nothing | | |
| 7 | The runbook recreates the development database empty | | |
| 7 | No identity column remains in Tenancy and Audit | | |
| 8 | The caller shape is exactly PersonId and IsPlatformAdmin | | |
| 8 | RequestCaller.Set takes no user id | | |
| 8 | A message scope carries a person | | |
| 8 | The freeze rule is gone with the member | | |
| 9 | An identity linked under tenant A gets no membership under B | | |
| 9 | Tenant B's owner never sees tenant A's members | | |
| 9 | Tenant B's audit rows are not read through tenant A | | |
| 9 | The gate refuses a non-member of an existing tenant | | |

| Rule | Test(s) |
| --- | --- |
| R-P03, R-P05, R-P06, R-P07 | |
| R-P13, R-P14, R-P15 | |
| R-P16, R-P17 (membership half) | |
| R-P19, R-P20 | |
| R-P21 (I-1b step), R-P24 (I-1b step) | |

<!-- gate: G1 | verdict: PASS | issue: #402 -->
