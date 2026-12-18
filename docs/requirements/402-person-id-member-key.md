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

Filled by the test-engineer at G5 (2026-12-12). Method: every test below was read, not taken by name. Results come from the G4 evidence in `docs/ai/pipeline/402.md` (units and architecture 2784/2784 at `483bbae`; the Integration table per project; Api run 2 237/239, the two failures being connect and container-readiness timeouts that passed alone). Paths are under `tests/`; short names: Api = `Decisya.Api.Tests/`, Tenancy = `Modules/Decisya.Modules.Tenancy.Tests/`, Audit = `Modules/Decisya.Modules.Audit.Tests/`, Arch = `Decisya.ArchitectureTests/`, Migrator = `Decisya.Infrastructure.Migrator.Tests/`. **NEW (G5)** marks a test written at this gate: it has not been built or run yet (the test-engineer has no test command); the orchestrator builds and runs it before G6.

Totals: 44 scenario rows (Story 4's outline counts once). 43 mapped to automated tests, 1 manual with a reason (Story 7, runbook). 4 rows had a gap or a weaker proof at the start of G5 and are closed by 4 new tests (marked NEW). 0 open gaps against a Done-when item or a G3 MUST. Notes at the end.

| Story | Scenario | Test(s) (project, class, method) | Lane and result |
| --- | --- | --- | --- |
| 1 | First sign-in provisions a membership holding the person id | Api `Authentication/TenancyEndpointScenarioTests.A_tenant_users_very_first_authenticated_request_creates_her_tenant_and_her_Owner_membership` (membership `PersonId` equals the resolved person, role Owner); no identity, email or name column: `IdentityColumnRuleTests` (R-P05, R-P06) and `PersonIdMigrationGuardTests.On_empty_tables_both_migrations_apply_and_the_person_columns_replace_the_identity_columns` | Integration, Api 237/239 (the two failures are other tests); Migrator 56/56; Architecture green |
| 1 | The first-sign-in race still yields one membership | Api `Authentication/FirstSignInRaceTests.Twenty_parallel_first_requests_through_the_membership_gate_give_one_person_one_link_and_one_membership_over_twenty_runs` (20 parallel, 20 runs, real Postgres, every response 200, 1 link, 1 membership naming the link's person); `...Twenty_parallel_first_requests_give_one_link_one_person_id_and_no_5xx_over_twenty_runs`; Tenancy `Application/TenantMembershipGateRaceTests` (both methods) | Integration, Api (as above); Tenancy 20/20 |
| 1 | Only the named membership violation is caught | Tenancy `Application/TenantMembershipGateConstraintMatchingTests` (`SqlState_23505_is_handled_only_on_the_two_named_constraints`, `A_non_23505_SqlState_is_never_treated_as_a_provisioning_race_loss_even_on_a_named_constraint`, `A_check_violation_on_the_person_id_check_...`, `A_DbUpdateException_with_no_PostgresException_inner_...`). Predicate level, which is the proof the G3 text M402-01 names; no gate-level test injects a 23514 and counts inserts (note N-2) | Unit, 2784/2784 |
| 1 | One person in two spaces holds two memberships | **NEW** Tenancy `MembershipPersonKeyTests.One_person_in_two_spaces_holds_two_memberships_with_the_same_person_id` (real Postgres; two tenants, one person, two rows read through each space's own context) | Integration; written at G5, not yet run |
| 1 | The membership key is unique per tenant and person | **NEW** Tenancy `MembershipPersonKeyTests.The_membership_key_is_unique_per_tenant_and_person` (second row for P in T: `DbUpdateException` with `PostgresException` 23505 on `ux_memberships_tenant_person`; same person in another tenant accepted). Index present and `ux_memberships_tenant_user` gone after migration: `PersonIdMigrationGuardTests.On_empty_tables_...` | Integration; NEW test not yet run; Migrator 56/56 |
| 1 | The caller's role and the owner policy use the person id | Api `Authentication/TenancyPipelineIntegrationTests.A_member_with_no_owner_role_cannot_list_the_tenants_members` (member: generic 403 body with exactly type, title, status, traceId) and `TenancyEndpointScenarioTests.The_Owner_lists_her_tenants_members_and_never_sees_another_tenants_members` (owner allowed); `EndpointAuthorizationTests.Api_tenancy_members_carries_the_Tenancy_Owner_policy`; "no identity id is read": `ICurrentCaller_has_no_UserId_member` (SharedKernel.Tests) and the build itself | Integration, Api; Unit |
| 2 | The members list carries only role and isCaller | **NEW** Api `Authentication/TenancyMembersListTests.The_members_list_carries_only_role_and_isCaller_and_is_ordered_by_created_at_then_person_id` (4 rows, each exactly `role` and `isCaller`, only the caller's row true); `TenancyEndpointScenarioTests.The_Owner_lists_...` (one row, same shape, no sub in the body); `PersonIdExposureTests.No_route_response_holds_a_canary_person_id_or_sub_and_every_route_has_a_scenario` (shape and no id in body or headers); Tenancy `TenancyUserIdMaskingTests.The_MemberDto_JSON_is_exactly_role_and_isCaller` | Integration; NEW not yet run; others as above. (Before G5 no test had a list with a second member, so `isCaller` false was never asserted.) |
| 2 | The list is ordered server side | **NEW** Api `Authentication/TenancyMembersListTests.The_members_list_carries_only_role_and_isCaller_and_is_ordered_by_created_at_then_person_id` (rows seeded so that created_at order and the person_id tie-break each give a different role sequence than their reverse) | Integration; written at G5, not yet run. Before G5: no test (gap, closed) |
| 2 | A member who is not the owner is refused | Api `Authentication/TenancyPipelineIntegrationTests.A_member_with_no_owner_role_cannot_list_the_tenants_members`; `A_caller_with_no_tenant_cannot_list_any_tenants_members`; `A_different_caller_for_an_existing_tenant_is_refused_on_both_routes_and_creates_no_membership` | Integration, Api |
| 2 | ITenantMemberSet returns the current tenant's members | Tenancy `TenantMemberSetTests.Under_tenant_A_the_set_is_exactly_A_s_persons_and_never_tenant_B_s_and_vice_versa`; `A_tenant_with_no_members_gives_an_empty_set`; `The_contract_exports_one_method_and_the_implementation_is_internal_and_unattributed` | Integration (2) and Unit (1); Tenancy 20/20, units 2784/2784 |
| 2 | ITenantMemberSet outside a tenant scope returns nothing | Tenancy `TenantMemberSetTests.Outside_a_Tenant_resolution_the_set_is_empty_and_no_query_runs` (None and Invalid; a placeholder host that would throw on any connection) | Unit |
| 2 | ITenantMemberSet cannot leave the tenant | Tenancy `TenantMemberSetTests.Under_tenant_A_the_set_is_exactly_...` (B's set never holds A's person); `IgnoreQueryFilters` stays banned by the existing cross-tenant rule (`CrossTenantQueryRule`, Architecture; not re-read at G5) and `TenancyIsolationTests` (three methods) | Integration; Architecture |
| 3 | An audited command records the person id as the actor | Audit `AuditWriterTests.A_valid_ledger_record_under_its_own_tenant_is_stored_with_the_subject_id_and_the_actor` and `Append_writes_one_succeeded_record_with_the_actor_...` (row's `ActorPersonId` equals the caller's person, real Postgres); no identity, email or name column: R-P05, R-P06, `AuditActorUserIdMaskingTests.ActorPersonId_is_of_the_Sensitive_PersonId_type_and_no_identity_id_member_remains` | Integration, Audit 20/20 |
| 3 | A caller cannot choose the actor | Arch `AuditActorRuleTests` (`AuditEntry_has_no_PersonId_member_and_no_Actor_member`, `IAuditWriter_AppendAsync_takes_no_person_and_no_actor_parameter`, `AuditWriter_reads_ICurrentCaller_PersonId_itself_and_no_other_Audit_type_does`, red `Red_another_Audit_type_...`); Audit `AuditModuleBoundaryTests.AuditEntry_is_exactly_TenantId_Action_FeatureKey_and_SubjectId_with_no_actor_time_trace_or_outcome_member`, `IAuditWriter_has_exactly_one_method_AppendAsync_...` | Architecture and Unit |
| 3 | A writer with no resolved person refuses to write | Audit `AuditWriterTests.The_writer_called_directly_with_no_resolved_person_throws_before_any_SQL_and_never_writes_a_placeholder_actor` (fixed message, no SQL); `AuditModuleBoundaryTests.The_module_source_holds_no_placeholder_actor_literal` | Unit |
| 3 | Audit rows stay append-only | Migrator `AuditGrantsIntegrationTests.Decisya_entitlements_can_INSERT_but_UPDATE_DELETE_TRUNCATE_and_SELECT_fail_with_42501_and_the_seeded_row_is_unchanged`, `The_audit_table_ACL_is_exactly_the_owner_plus_INSERT_for_decisya_entitlements_and_the_same_after_a_second_RunAsync`, `Decisya_tenancy_has_no_privilege_on_the_audit_schema_...`, `PUBLIC_holds_nothing_...` | Integration, Migrator 56/56 |
| 4 | CallerActor requires an initialized person | Entitlements.Tests `CallerActorTests` (`A_caller_with_an_initialized_person_is_known`, `A_caller_with_no_resolved_person_is_not_known`, `An_uninitialized_person_is_not_known`, `Any_other_exception_is_not_swallowed`) | Unit |
| 4 | The stamp writes the canonical person id | Api `Messaging/EnvelopeStampTests.InvokeAsync_arrives_as_the_senders_tenant_with_the_senders_caller_id` (and the other invoke overloads) via `AssertArrivedAs` (header equals `ToCanonicalString()`); `A_foreign_tenant_and_a_forged_caller_in_DeliveryOptions_are_overwritten`; `EnvelopeStampInnerBusTests.A_foreign_tenant_and_caller_in_the_options_are_already_overwritten_when_the_inner_bus_sees_them` | Unit |
| 4 | The receive side sets the scope's person | Api `Messaging/EnvelopeTenantMiddlewareTests.A_valid_tenant_and_caller_populate_the_scope_with_the_admin_and_mfa_facts_false` (`PersonId` equals the header's person); `EnvelopeChainTests.On_the_valid_path_...` and the handler observation in `EnvelopeStampTests.AssertArrivedAs` (person inside a real generated chain). "The audit writer inside the handler writes P" is proven in two halves, not end to end (note N-1) | Unit |
| 4 | The receive side refuses a non-canonical caller id (6 examples) | Api `Messaging/EnvelopeTenantMiddlewareTests.A_valid_tenant_with_no_canonical_person_id_is_refused_as_no_caller` (16 values: upper case, braces, spaces and newline padding, no hyphens, `Guid.Empty`, empty, whitespace, 35 and 37 characters, `user-a`, an NUL value, `F:` + uuid) and `An_envelope_with_no_caller_header_at_all_...`; `EnvelopeChainTests.A_refused_message_runs_no_handler_and_its_early_built_dependency_is_never_used`; `EnvelopeRefusalLogScanTests` (the value is never logged). A canonical-UUID `sub` is syntactically valid (G2 N-A, accepted residual R-ENVELOPE-PROVENANCE) | Unit |
| 4 | A reserved tenant in an envelope is refused | Api `Messaging/EnvelopeTenantMiddlewareTests.An_envelope_without_a_valid_canonical_tenant_is_refused_before_anything_resolves` (row `IdentityOpsScopes.Platform` refused as `malformed`, nothing set, one event 6000, counter tag `malformed`) | Unit |
| 5 | user_id is the keyed hash of the person id | Api `Authentication/PersonIdLoggingTests.The_user_id_of_a_request_is_the_person_hash_and_no_line_holds_the_identity_id_or_the_person_id` (expected hash computed independently from the configured key; canary sub and person in D, N and upper-case forms absent from every line); ServiceDefaults.Tests `UserIdHasherTests.HashPerson_is_the_HMAC_of_the_person_label_and_the_canonical_text_under_the_key` and 3 more `HashPerson_*` | Integration, Api; Unit |
| 5 | The same holds for a message | **NEW** Api `Messaging/PersonIdMessageObservabilityTests.The_same_holds_for_a_message_user_id_is_the_person_hash_under_the_person_label` (a real message through the stamping bus and a generated chain: the handler's `user_id` equals the independently computed person-label hash, differs from the identity-label hash). No line holds the caller id: `EnvelopeRefusalLogScanTests.No_log_record_across_refused_and_valid_messages_...` (valid message included). Before G5 `EnvelopeChainTests` only asserted a non-empty hash (weaker than written, closed) | Unit; NEW not yet run |
| 5 | The label separates the hash from the BFF's hash | Arch `PersonIdLogInputRuleTests.The_three_hash_labels_are_the_pinned_texts_pairwise_distinct_and_none_is_a_prefix_of_another` (+ red `Red_a_duplicate_or_a_prefix_label_is_reported`); `Begin_with_two_strings_is_referenced_only_by_the_Bff_and_ServiceDefaults`; ServiceDefaults.Tests `UserIdHasherTests.HashPerson_uses_the_person_label_so_it_differs_from_Hash_of_the_same_text` | Architecture; Unit |
| 5 | Metrics and traces carry no person id | Request half: Api `Authentication/PersonIdTelemetryTests.No_metric_tag_span_tag_or_baggage_value_of_any_source_holds_the_identity_id_or_the_person_id` (listeners over every meter and source; five routes, each below 500). **NEW** message half: `Messaging/PersonIdMessageObservabilityTests.No_metric_tag_span_tag_or_baggage_value_holds_the_person_id_while_a_canary_message_is_handled`. No amount is in the canary request or message; amount-in-telemetry is not asserted here (the Ledger log and telemetry rules own it) | Integration, Api; NEW Unit not yet run. Before G5 the message half was not written (the test's own comment pointed to a log scan) |
| 5 | The hash input is a pinned reader | Arch `PersonIdValueReaderRuleTests.PersonId_Value_and_ToCanonicalString_are_referenced_only_by_the_five_pinned_types` (stale-entry check), reds `Red_a_DTO_member_set_from_a_pinned_reader_is_reported`, `Green_the_same_reference_...` | Architecture |
| 5 | The catalogue lists the new names | Arch `PersonIdLogRuleTests.The_catalogue_follows_the_person_id_move_of_the_actor_and_the_member_key` (`ActorPersonId` under user-identifier); red `Logging_the_value_of_a_person_id_or_an_identity_subject_is_reported_as_a_user_identifier` (fixture `ActorPersonIdGuidLogged`), `Logging_a_person_id_whole_is_not_reported_because_it_is_masked`; `PersonalDataCatalogueTests` | Architecture |
| 6 | Every tenant-facing route has a canary scenario | Api `Authentication/PersonIdExposureTests.No_route_response_holds_a_canary_person_id_or_sub_and_every_route_has_a_scenario` (routes from `EndpointDataSource`, `Uncovered(...)` must be empty; 11 method and route entries) | Integration, Api |
| 6 | Two tenants, canary person ids, no leak | same test: two tenants, real resolved persons, each route valid and invalid input as each caller; body, headers and `Location` scanned for all spellings of both persons and both subs (whoami keeps only the caller's own sub, ADR-0028 decision 6); no value of the other tenant; every call below 500 so the scan proves something (the route-sweep host fix in the manifest); `Whoami_returns_the_callers_own_sub_and_no_person_id`; `PersonIdHttpBoundaryTests` (three methods) | Integration, Api |
| 6 | A route added later fails until covered | Api `Authentication/PersonIdExposureTests.Red_a_synthetic_route_added_to_the_data_source_fails_and_is_named` | Unit |
| 7 | The Tenancy migration refuses a non-empty table | Migrator `PersonIdMigrationGuardTests.A_membership_row_makes_the_runner_throw_with_the_fixed_message_and_changes_nothing` (through `MigrationRunner`; SQLSTATE P0001, message equals the constant and a pinned copy; columns, indexes, row hash and history unchanged); `Each_message_has_no_single_quote_names_its_table_and_points_at_a_runbook_with_the_heading` | Integration, Migrator 56/56 |
| 7 | The Audit migration refuses a non-empty audit table | Migrator `PersonIdMigrationGuardTests.An_audit_record_makes_the_runner_throw_with_the_fixed_message_and_changes_nothing` | Integration, Migrator 56/56 |
| 7 | Empty tables migrate | Migrator `PersonIdMigrationGuardTests.On_empty_tables_both_migrations_apply_and_the_person_columns_replace_the_identity_columns`, `The_new_checks_refuse_the_nil_uuid_on_both_tables`; grants as before: `AuditGrantsIntegrationTests` (ACL exact after a second `RunAsync`) and the Tenancy grants tests of the same project | Integration, Migrator 56/56 |
| 7 | The guard deletes nothing | Migrator `PersonIdMigrationGuardTests.Neither_migration_nor_either_generated_script_deletes_updates_truncates_or_runs_outside_the_transaction`, `Red_each_forbidden_shape_is_reported`, `Each_generated_script_shows_the_guard_block_inside_the_EF_wrapper` (a text check of the script, see note N-3) | Unit/Integration lane as tagged; Migrator 56/56 |
| 7 | The runbook recreates the development database empty | **manual**: the content of `docs/runbooks/development-database.md`, section "Recreate the development database empty" (VS 2026 and CLI columns side by side, optional export of evidence first at step 3, never-use box) was read at G5; no test can judge that a runbook is usable, and every command is marked unverified until Marco's first run (manifest, step 9). Automated part: the section heading the refusal messages name exists (`Each_message_has_no_single_quote_names_its_table_and_points_at_a_runbook_with_the_heading`) | manual + Integration |
| 7 | No identity column remains in Tenancy and Audit | Arch `IdentityColumnRuleTests` (`No_module_model_maps_an_identity_id_column_except_IdentityLink_IdentityId`, `No_model_snapshot_names_an_identity_id_column_except_identity_ops_identity_links_identity_id`, reds `Red_a_model_with_a_UserId_property_...`, `Red_a_property_of_type_IdentitySubject_...`, `Red_a_snapshot_text_with_a_user_id_column_...`) | Architecture |
| 8 | The caller shape is exactly PersonId and IsPlatformAdmin | SharedKernel.Tests `Tenancy/ICurrentCallerShapeTests` (5 methods: exactly two members, no `UserId`, double with only `PersonId` is not admin, `IsPlatformAdmin` default member, `PersonId` abstract) | Unit |
| 8 | RequestCaller.Set takes no user id | Api `Authentication/RequestCallerPersonTests` (9 methods: preconditions 1 to 4, second `Set` throws, person before `Set` and for a tenant-less non-admin throws) and `CallerContextTests.Set_called_twice_throws_even_with_identical_values`, `Before_Set_the_resolution_is_Invalid_and_PersonId_throws`; "no `userId` parameter" is enforced by the build | Unit |
| 8 | A message scope carries a person | Api `RequestCallerPersonTests.Set_refuses_a_tenant_caller_with_no_person_so_a_message_scope_always_has_one`, `The_envelope_path_person_equals_the_person_set_for_the_scope`; `EnvelopeTenantMiddlewareTests.A_valid_tenant_and_caller_populate_the_scope_...` | Unit |
| 8 | The freeze rule is gone with the member | `UserIdReaderFreezeTests` file absent (Glob over `tests/`, no match); `ICurrentCallerShapeTests.ICurrentCaller_has_no_UserId_member`; the solution builds with `-warnaserror` (no reference to a removed member can exist) | Unit; build |
| 9 | An identity linked under tenant A gets no membership under B | Api `Authentication/IdentityLinkIsolationTests.An_identity_linked_under_tenant_A_gets_the_generic_403_under_tenant_B_and_creates_nothing` (403, links unchanged, no handler, one refusal counter, one warning with no identity, tenant or person value) | Integration, Api |
| 9 | Tenant B's owner never sees tenant A's members | Api `TenancyEndpointScenarioTests.The_Owner_lists_her_tenants_members_and_never_sees_another_tenants_members`; `IdentityLinkIsolationTests.A_refused_caller_of_an_existing_tenant_...` (last step, owner's list holds no stranger); Tenancy `TenantMemberSetTests.Under_tenant_A_the_set_is_exactly_...` (B never returns A's person); `TenancyIsolationTests` | Integration |
| 9 | Tenant B's audit rows are not read through tenant A | Audit `AuditIsolationTests.Tenant_A_cannot_read_tenant_Bs_audit_records`, `Tenant_A_cannot_update_or_delete_tenant_Bs_audit_records_by_id`, `Tenant_A_cannot_write_a_record_that_belongs_to_tenant_B`, `A_no_tenant_context_reads_zero_audit_records` (the G2 note's `AuditTenantIsolationTests` was not created; this class is the module's own `AuditDbContext` under a target tenant, which the note says the scenario means) | Integration, Audit 20/20 |
| 9 | The gate refuses a non-member of an existing tenant | Api `Authentication/IdentityLinkIsolationTests.A_refused_caller_of_an_existing_tenant_gets_the_generic_403_no_membership_one_warning_per_request_and_no_second_link` (two requests: 403 each, one link, 0 memberships for that person, tenant members unchanged, event 2101 once per request with no identity, tenant or person value); Tenancy `Application/TenantMembershipGateTests.A_caller_whose_tenant_already_exists_but_who_has_no_membership_of_her_own_is_refused_and_writes_no_row` | Integration, Api and Tenancy |

| Rule | Test(s) |
| --- | --- |
| R-P03, R-P05, R-P06, R-P07 | R-P03: SharedKernel.Tests `ICurrentCallerShapeTests`. R-P05, R-P06: Arch `IdentityColumnRuleTests` (green rule and red fixture each). R-P07: Arch `AuditActorRuleTests` (4 methods, red fixture), Audit `AuditModuleBoundaryTests` (entry and writer shape) |
| R-P13, R-P14, R-P15 | R-P13 (and R-P11 envelope): Api `EnvelopeStampTests`, `EnvelopeStampInnerBusTests`, `EnvelopeTenantMiddlewareTests`, `EnvelopeChainTests`. R-P14 runtime: `PersonIdLoggingTests` (request), **NEW** `PersonIdMessageObservabilityTests` (message); static: Arch `PersonIdLogInputRuleTests` (Begin(string,string) pin, `CallerIdentity.get_UserId` readers, label case, reds), ServiceDefaults.Tests `UserIdHasherTests`, `LogEnrichmentContextTests.BeginForPerson_*`. R-P15: `PersonIdTelemetryTests` (request), **NEW** `PersonIdMessageObservabilityTests` (message) |
| R-P16, R-P17 (membership half) | R-P16: Api `FirstSignInRaceTests` (both), Tenancy `TenantMembershipGateRaceTests`, `TenantMembershipGateConstraintMatchingTests`, plus **NEW** Tenancy `MembershipPersonKeyTests` (the key itself). R-P17: Api `IdentityLinkIsolationTests` (3 relevant methods), Tenancy `TenantMemberSetTests`, `TenancyIsolationTests`, Audit `AuditIsolationTests` |
| R-P19, R-P20 | R-P19: Migrator `PersonIdMigrationGuardTests` (11 methods listed above). R-P20: Api `PersonIdExposureTests` (3 methods) |
| R-P21 (I-1b step), R-P24 (I-1b step) | R-P21: Arch `PersonIdLogRuleTests` (catalogue and 2 fixtures), `PersonalDataCatalogueTests`. R-P24: Arch `PersonIdValueReaderRuleTests` (five pinned readers, stale-entry check, reds) |
| Also in the G2 table | R-P08 (d): Arch `IdentityOpsBoundaryTests.No_IdentityOps_type_takes_holds_or_implements_the_ambient_ICurrentTenant_outside_the_two_pinned_places` and `Red_a_type_that_takes_holds_or_implements_ICurrentTenant_is_reported`. R16: Arch `ConstructionTimeAndChainlessRuleTests` (`get_PersonId` banned at construction, `CtorReadsPersonId` fixture). N-6 amended test: `RequestCallerPersonTests` |

### G5 findings and decisions

Gaps found by reading the tests, and what was done (none was left against a Done-when item or a G3 MUST):

- **Story 1 scenarios 4 and 5 (Done-when: Story 1 scenario 3 at the model level).** No test inserted a duplicate (tenant, person) row or two rows for one person in two tenants; only the index name and the race test touched the key. Written: `Modules/Decisya.Modules.Tenancy.Tests/MembershipPersonKeyTests.cs` (2 Integration tests).
- **Story 2 scenarios 1 and 2 (Done-when: Story 2 passes as written).** No test had more than one member in a list, so `isCaller` false and the order were unasserted. Written: `Decisya.Api.Tests/Authentication/TenancyMembersListTests.cs` (1 Integration test).
- **Story 5 scenarios 2 and 4, message halves (R-P14 runtime message half, R-P15 message half; G3 M402-04).** The request halves existed; for a message only a non-empty hash and a log scan existed, and `PersonIdTelemetryTests` documented the message half as not covered. Written: `Decisya.Api.Tests/Messaging/PersonIdMessageObservabilityTests.cs` (2 tests, Unit lane like the other chain-host classes, collection `ChainHost`).

Notes (SHOULD level, none blocks G5):

- **N-1.** Story 4 scenario 3's last line ("the audit writer inside the handler writes actor_person_id P") is proven in two halves: the receive side sets `ICurrentCaller.PersonId` to P inside a real generated chain, and `AuditWriter` reads `ICurrentCaller.PersonId` itself (R-P07, `AuditWriterTests` row has the caller's person). No test sends a message whose handler writes an audit row. No handler in the Api writes audit rows at merge, so the end-to-end test would need a probe handler. G6 may ask for it.
- **N-2.** Story 1 scenario 3 (only the named violation is caught) is tested at the predicate (`TenantMembershipGateConstraintMatchingTests`) and not at the gate (an injected 23514 on the real table that must propagate with a single insert attempt). The G3 text M402-01 names the predicate test as the proof, so it is met.
- **N-3.** The generated SQL scripts in `deploy/sql/tenancy` and `deploy/sql/audit` are checked as text (guard block inside the EF wrapper, no forbidden statement) and by the orchestrator's one-off throwaway-Postgres run recorded in the manifest (step 4: empty database applies all six scripts, a seeded database refuses with exit 3 and nothing applied). No automated test runs each script on a real database (the SHOULD in the R-P19 row). It is not a Done-when item and no G3 MUST requires it; a later issue that owns the deploy scripts can add it.
- **N-4.** There is no IL rule that `BeginForPerson` is called (a positive reader pin); the negative pin (no `Begin(String,String)` outside the BFF and ServiceDefaults) plus the two runtime tests (request and, new, message) prove the Api's `user_id` is the person hash on both paths. Accepted as weaker than an IL pin.
- **N-5.** The Api Integration project ended at 237/239 in G4 (a connect timeout in a Ledger log test and the production Keycloak stack's readiness timeout). Both are environment timeouts under load, each passed alone (manifest); CI is the binding run (Marco, 2026-12-12). No new flaky issue is raised here; the existing #243 item covers the connect-timeout pattern. The 4 new test files have not been built or run: the orchestrator must run Tenancy.Tests (`MembershipPersonKeyTests`, Integration), Api.Tests (`TenancyMembersListTests`, Integration, and `PersonIdMessageObservabilityTests`, Unit) and read the result before G6. A red result there sends the issue back to the test-engineer; this verdict stands only on a green run of those files.
- **N-6.** Story 6 and NFR-95 cover the 11 method and route pairs that exist at merge (whoami, capabilities, tenancy me and members, six ledger account routes). Anything added to the data source before merge fails `PersonIdExposureTests` by name.

<!-- gate: G1 | verdict: PASS | issue: #402 -->

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #402 -->
