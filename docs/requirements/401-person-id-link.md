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

## Traceability

Written by the test-engineer at G5 without a shell: nothing below was compiled or run by the author. The main session builds and runs every test (`dotnet build decisya.slnx -warnaserror -nodeReuse:false`, then per-project runs) and sends back exact errors. Lane: Unit (U), Architecture (A), Integration (I). Test classes are named without their namespace; the project is in the last column of the supporting table below.

### Scenarios (Stories 1 to 8)

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | The first authenticated request mints one person id and one link | `FirstSignInTests.The_first_authenticated_request_mints_one_person_id_and_one_link_and_a_later_request_finds_the_same_person`; `PersonResolverTests.The_first_request_mints_one_person_id_and_one_link_and_a_later_request_finds_the_same_person`; `IdentityLinksSchemaTests.The_table_holds_exactly_the_five_columns_with_no_email_name_or_other_personal_value`; `IdentityOpsTelemetryTests.The_provisioned_refused_and_failed_counters_each_rise_by_one_and_carry_no_tag` | I |
| 1 | A later request finds the same person | `FirstSignInTests.The_first_authenticated_request_mints_...` (3 further requests, same person in-process, counter unchanged); `PersonResolverTests.The_first_request_mints_...`; `PersonResolverTests.Each_person_id_is_new_for_a_new_identity_and_the_scope_is_the_given_tenant`; `FirstSignInTests.Two_identities_in_one_tenant_get_two_different_person_ids` | I |
| 1 | The person id is random and not derived | `PersonIdTests.The_person_id_is_random_and_not_derived` (1000 ids); `PersonIdMintRuleTests.PersonId_New_is_referenced_only_by_types_in_Decisya_Modules_IdentityOps` (+ `The_mint_rule_is_not_vacuous_...`, red `Red_a_type_outside_the_module_that_mints_...`, green `Green_the_same_reference_...`) | U, A |
| 1 | The type cannot be misread or bound | `PersonIdTests.ToString_returns_three_stars_for_an_initialized_and_a_default_value`; `TryParse_refuses_every_non_canonical_form` (upper case, braces, whitespace, Empty, 35, 37, `0x`); `PersonId_has_no_string_TryParse_overload_and_is_not_IParsable_so_it_is_never_model_bound`; `PersonId_is_marked_Sensitive`; `A_default_value_is_uninitialized_and_refuses_its_readers`; `From_refuses_the_empty_guid_...` | U |
| 2 | Parallel first requests yield one link and no server error | `FirstSignInRaceTests.Twenty_parallel_first_requests_give_one_link_one_person_id_and_no_5xx_over_twenty_runs` (Api, real host); `PersonResolverTests.Twenty_parallel_first_requests_for_one_identity_give_one_link_one_person_id_and_no_error_over_twenty_runs` (module) | I |
| 2 | The race is repeated | the same two tests: each runs 20 times with a new synthetic identity and checks 1 link, 1 person id, 0 5xx, `persons.provisioned` +1 per run | I |
| 2 | Only the named unique violation is caught | `PersonResolverTests.Only_the_named_unique_violation_is_caught_any_other_database_error_propagates_with_no_second_insert` (trigger raises `P0001`; one attempt counted by a sequence; `resolutions.failed` +1) | I |
| 3 | A platform admin's link sits under the platform scope | `PlatformScopeLinkTests.A_platform_admins_link_sits_under_the_platform_scope_and_the_caller_carries_its_person`; `CallerContextPersonResolutionTests.A_platform_admin_is_resolved_under_the_platform_scope_and_reaches_the_handler`; `IdentityLinkIsolationTests.A_tenant_users_link_never_has_the_platform_scope_as_its_tenant`; `RequestCallerPersonTests.A_platform_admin_carries_its_person_with_no_tenant` | I, U |
| 3 | A token claiming the platform scope gets the generic 403 | `IdentityLinkIsolationTests.A_token_claiming_the_platform_scope_gets_the_generic_403_creates_no_link_and_logs_no_claim_value` (lower and upper case, with and without the admin role, real Postgres: 0 links); `CallerContextPersonResolutionTests.A_token_claiming_the_platform_scope_gets_the_generic_403_before_routing_with_no_resolver_call` (log 2003, no resolver call) | I, U |
| 3 | Only the caller-context middleware mints the platform scope | `PersonResolverReachabilityTests.IdentityOpsScopes_Platform_is_read_only_by_CallerContextMiddleware_ReservedScopes_and_IdentityOpsScopes` (+ red); `ApiBoundaryTests.Only_CallerContextMiddleware_and_EnvelopeTenantMiddleware_mint_a_tenant_resolution_in_Decisya_Api` (existing, still two minters); `CallerContextPersonResolutionTests.A_tenant_caller_is_resolved_under_the_claim_tenant` | A, U |
| 3 | A non-admin without a tenant claim gets no person | `PlatformScopeLinkTests.A_caller_with_no_tenant_claim_who_is_not_an_admin_gets_no_link_and_no_person_and_is_refused_on_a_tenant_route`; `CallerContextPersonResolutionTests.A_tenant_less_non_admin_gets_no_resolver_call`; `RequestCallerPersonTests.PersonId_throws_before_Set_and_where_no_person_was_resolved` | I, U |
| 4 | The Api's HTTP options refuse a person id | `PersonIdHttpBoundaryTests.The_Api_s_configured_HTTP_options_refuse_a_person_id_in_both_directions`; `PersonIdTests.The_refusing_converter_throws_on_write_read_nullable_array_and_dictionary_key_and_names_no_value` | U |
| 4 | The admin endpoint group refuses it too | `PersonIdHttpBoundaryTests.AdminJson_Options_refuse_a_person_id_in_both_directions` (and `LedgerJson_Options_...`, the third options instance) | U |
| 4 | Any other converter route is closed | `PersonIdHttpSourceRuleTests`: `No_member_of_type_PersonId_carries_a_JsonConverter_attribute_and_PersonIdJsonConverter_is_not_public` (+ red `Red_a_PersonId_field_with_a_JsonConverter_attribute_is_reported`); `Endpoint_code_never_builds_options_reads_Default_or_Web_or_calls_JsonSerializer_outside_the_two_holders` (+ red theory for `new`, `Default`, `Web`, `Serialize`) | A |
| 4 | The value has pinned readers | `PersonIdValueReaderRuleTests.PersonId_Value_and_ToCanonicalString_are_referenced_only_by_the_three_pinned_types` (+ red theory, green) | A |
| 4 | The canonical form is the only in-process form | `PersonIdTests.The_converter_throws_JsonException_with_a_fixed_message_that_repeats_no_input`; `The_converter_refuses_a_raw_token_over_128_bytes`; `The_converter_refuses_to_write_an_uninitialized_value`; `Serializing_writes_the_canonical_string_and_reading_it_back_gives_the_same_person` | U |
| 5 | An identity linked under tenant A cannot be resolved under tenant B | `IdentityLinkIsolationTests.An_identity_linked_under_tenant_A_gets_the_generic_403_under_tenant_B_and_creates_nothing` (403, 1 link, A unchanged, `persons.refused` +1, one 8001 warning, no canary); `PersonResolverTests.An_identity_linked_under_tenant_A_is_refused_under_tenant_B_and_creates_no_second_link`; `CallerContextPersonResolutionTests.A_refused_resolution_is_the_generic_403_and_no_handler_runs` | I, U |
| 5 | A tenant B caller's lookup never returns tenant A's person | `PersonResolverTests.A_lookup_under_tenant_B_never_returns_tenant_A_s_person`; `IdentityLinkIsolationTests.A_lookup_for_tenant_B_never_returns_tenant_A_s_person_and_each_tenant_user_keeps_their_own`; no `IgnoreQueryFilters`: `ModuleBoundaryTests.CrossTenantQueryRule_passes_over_the_current_architecture_scope` with `The_architecture_scope_includes_the_IdentityOps_module_and_its_Contracts` | I, A |
| 5 | A resolver given a non-tenant scope refuses before any query | `PersonResolverTests.A_scope_that_is_not_a_tenant_throws_InvalidOperationException_before_any_query` (options point at an unreachable host) | I |
| 5 | The identity_ops role is least privilege | `IdentityOpsRoleIntegrationTests` (Migrator.Tests): `Decisya_identity_ops_holds_exactly_USAGE_and_SELECT_INSERT_and_the_same_after_a_second_RunAsync`; `Decisya_identity_ops_can_select_and_insert_but_UPDATE_DELETE_TRUNCATE_DDL_and_other_schemas_fail_with_42501`; `No_other_application_role_holds_anything_in_identity_ops_and_the_audit_grants_are_unchanged`; `A_run_that_finds_the_ACL_widened_or_another_module_role_granted_SELECT_narrows_it_again`; `Decisya_identity_ops_carries_no_elevated_attribute_...`; `MigrationRunnerValidationTests.RunAsync_throws_naming_only_the_identity_ops_password_key_...`; `AuditGrantsIntegrationTests` and `LedgerRoleIntegrationTests` (existing, re-run) | I, U |
| 5 | The link is unique in both directions | `IdentityLinksSchemaTests.A_second_row_for_the_same_identity_or_the_same_person_is_refused_by_the_database`; `An_identity_id_outside_one_to_255_characters_is_refused_by_the_check_constraint`; `The_key_the_unique_index_the_tenant_index_and_the_length_check_exist_under_the_pinned_names` | I |
| 6 | PersonId is set once per HTTP request | `RequestCallerPersonTests.Set_sets_the_user_id_and_the_person_together_for_a_tenant_caller`; `CallerContextTests.Set_called_twice_throws_even_with_identical_values` (existing); `Set_refuses_an_uninitialized_person_and_a_person_for_a_tenant_less_non_admin` | U |
| 6 | PersonId throws where none is resolved | `RequestCallerPersonTests.PersonId_throws_before_Set_and_where_no_person_was_resolved`; `ICurrentCallerShapeTests.PersonId_is_a_default_interface_member_that_throws_InvalidOperationException_for_a_caller_that_does_not_override_it` (existing, SharedKernel.Tests) | U |
| 6 | Existing behaviour is unchanged | no new test: the full unchanged suite is the proof (`dotnet test` in full, run by the orchestrator); the 36 adapted files and `InMemoryPersonResolver` are G4's step 5; `CallerContextPersonResolutionTests` and the real-host tests add the cases | manual (full suite) |
| 6 | New readers of UserId are refused | `UserIdReaderFreezeTests.UserId_is_read_only_by_the_types_pinned_at_merge_and_none_of_them_is_stale` (+ red theory, red stale) | A |
| 6 | The module boundary holds | `IdentityOpsBoundaryTests` (`Only_the_Api_and_the_Migrator_reference_the_IdentityOps_module`, `In_the_Api_only_Program_uses_the_module_and_only_Authentication_types_use_its_Contracts` with red theory, `The_module_references_exactly_its_Contracts_SharedKernel_and_Persistence_and_no_ASP_NET_Core`, `No_module_type_uses_ICurrentCaller_...`); `IdentityOpsModuleBoundaryTests` (existing: no other module, no `SystemClock`); `IdentityOpsContractsTests.The_Contracts_export_exactly_...` and `The_status_enum_has_no_zero_member_...`; `ApiBoundaryTests.Decisya_Api_csproj_has_exactly_...` (existing, 7 references) | A, U |
| 7 | identity_ops is down | `IdentityOpsOutageTests` (Api.Tests): `When_identity_ops_is_down_a_tenant_request_gets_the_generic_500_runs_no_handler_creates_no_link_and_recovers_with_no_restart`; `CallerContextPersonResolutionTests.A_resolver_failure_is_the_generic_500_with_no_detail_and_no_handler_runs`; `IdentityOpsOutageTests` (IdentityOps.Tests, resolver side) | I, U |
| 7 | Recovery needs no manual step | the same two Integration tests (role restored, next request succeeds, no restart) | I |
| 8 | Counters are tagless and the source is registered | `IdentityOpsTelemetryTests.The_module_registers_an_ActivitySource_and_a_Meter_named_Decisya_IdentityOps`; `The_provisioned_refused_and_failed_counters_each_rise_by_one_and_carry_no_tag`; `FirstSignInTests` (`MaximumTags` is 0) | I |
| 8 | No personal value reaches a log line, tag or trace | `IdentityOpsTelemetryTests.No_log_line_metric_tag_or_span_of_a_provision_a_refusal_or_a_failure_holds_the_canary_identity_or_tenant`; `IdentityLinkIsolationTests` (log scan with identity, tenant and person canaries); `PersonIdLogRuleTests.The_catalogue_lists_the_person_id_the_identity_subject_and_the_link_identity_id_under_user_identifier`, `Logging_the_value_of_a_person_id_is_reported_as_a_user_identifier` (red, `ToCanonicalString` and `Value`), `Logging_a_person_id_whole_is_not_reported_because_it_is_masked` (green); `PersonalDataLogRuleTests.R7_today_src_has_zero_findings_...` (existing) | I, A |

### G2 rules assigned to #401

| Rule | Test(s) |
| --- | --- |
| R-P01 | `PersonIdMintRuleTests` (ArchitectureTests; red and green in-memory fixtures) |
| R-P02 | `PersonResolverReachabilityTests` (resolver and `TryCreate`: one caller; `IdentitySubject.Value`: IdentitySubject and the module; each with a red theory) |
| R-P04 | `PersonIdTests` (SharedKernel.Tests); `IdentitySubjectTests` (IdentityOps.Tests) |
| R-P08 | (a) to (d) `IdentityOpsBoundaryTests` (ICurrentTenant half of (d) not asserted, see "Not done"); (e) `IdentityOpsCompositionTests` (Api.Tests) and `IdentityOpsModuleTests.The_module_registers_the_resolver_and_never_the_context`; scaffold boundary tests `IdentityOpsModuleBoundaryTests` (existing) |
| R-P09 | `ModuleBoundaryTests.The_architecture_scope_includes_the_IdentityOps_module_and_its_Contracts` and the existing tenancy rules over `ArchitectureScope` (G4 added the two assemblies) |
| R-P10 | `IdentityOpsContractsTests` (exports, enum, version 4 and RFC 4122 variant, both realm files, the S401-03 scan of `src` and `deploy` text files; the value is built from the property at run time, never written in a test; pinned by its SHA-256 digest in `The_platform_scope_value_is_pinned_by_its_sha256_digest`, G6-401-01) |
| R-P11 | `CallerContextPersonResolutionTests`; `IdentityLinkIsolationTests`; `PlatformScopeLinkTests`; `PersonResolverReachabilityTests` (readers of `get_Platform`); `ApiBoundaryTests` (existing, two minters); S334-01 red case `TenantMembershipGateReservedTenantTests` (Tenancy.Tests, Integration) |
| R-P12 | `PersonIdHttpBoundaryTests` (Api.Tests, part 1); `PersonIdHttpSourceRuleTests` (ArchitectureTests, parts 2 and 3) |
| R-P16 (link half) | `FirstSignInRaceTests`; `PersonResolverTests` (race and non-23505) |
| R-P17 (link half) | `IdentityLinkIsolationTests` (Api.Tests); `PersonResolverTests` (isolation, non-Tenant scope) |
| R-P18 | `IdentityOpsRoleIntegrationTests` (Migrator.Tests) |
| R-P21 | `PersonIdLogRuleTests` (red: `ToCanonicalString()`, `PersonId.Value`, `IdentitySubject.Value`; green: whole `p`; fixtures `PersonIdLogViolations.cs`, `PersonIdLogCompliant.cs`); existing `PersonalDataCatalogueTests` |
| R-P23 | `UserIdReaderFreezeTests` |
| R-P24 (first three entries) | `PersonIdValueReaderRuleTests` |
| (shape) | `ICurrentCallerShapeTests` (existing, adapted by G4) |
| (Story 1, 3, 5 schema, NFR-97, composition, pins) | `FirstSignInTests`; `PlatformScopeLinkTests`; `IdentityLinksSchemaTests`; `IdentityOpsOutageTests` (both projects); `IdentityOpsModuleTests` (`Limit`, blank string); `AppHostConfigurationTests` and `TenancyMigratorResourceTests` (existing, extended at G4); `ApiBoundaryTests` pin 7; `MigrationRunnerValidationTests` (new key) |
| S401-01 (red fixtures for the narrow `IncludeErrorDetail` exception) | `NoSensitiveEfSwitchesTests.The_exempt_file_may_assign_IncludeErrorDetail_false_and_nothing_is_reported`, `IncludeErrorDetail_with_any_value_other_than_false_still_fails_in_the_exempt_file` (7 shapes incl. `true`, and the connection-string keyword), `IncludeErrorDetail_false_and_true_both_still_fail_in_any_other_file`; `ApiBoundaryTests.The_Npgsql_error_detail_exception_covers_the_assignment_of_false_in_one_file_only` |

### Threat-model mitigations

| Mitigation | Proof |
| --- | --- |
| M401-01 fail closed (NFR-97) | `IdentityOpsOutageTests` (Api.Tests): generic 500, no handler, no row, `resolutions.failed`, log without the canary sub, recovery; `CallerContextPersonResolutionTests` (resolver failure 500, refusal 403, refused sub 403, no `catch`); `PersonResolverTests.Only_the_named_unique_violation_...`. The `SELECT`-revoked form of the outage is not written (only the `NOLOGIN` plus terminated-backends form). |
| M401-02 platform scope never a tenant | `CallerContextPersonResolutionTests` and `IdentityLinkIsolationTests` (claim refused before the admin check and the resolver); `TenantMembershipGateReservedTenantTests` (gate refuses a reserved id, log 2103, no row, real Postgres); `PersonResolverReachabilityTests`; `IdentityOpsContractsTests` (the S401-03 literal scan) |
| M401-03 least privilege | `IdentityOpsRoleIntegrationTests` (exact ACL, 42501, second run, widened run including another module role, audit unchanged) |
| M401-04 resolver cannot leave its scope | `PersonResolverTests` (two tenants, refused, non-Tenant scope); `IdentityLinkIsolationTests`; `IdentityOpsCompositionTests` and `IdentityOpsModuleTests` (context not in DI); `ModuleBoundaryTests` (cross-tenant rules over the module) |
| M401-05 the double stays in tests; the real path runs in CI | `ApiBoundaryTests` ProjectReference pin of 7 (existing); `IntegrationCategoryTraitGuardTests` (IdentityOps.Tests, new; the project now holds Integration tests, so CI's loop does not fail on "zero tests ran"); the Api Integration classes above run the real resolver; `InMemoryPersonResolver` lives under `tests/Decisya.TestInfrastructure` |

### Not done, and deviations (all reported to the caller)

- R-P21: done. The `subject.Value` red fixture (`IdentitySubjectValueLogged`) was added after the main session gave `TenancyViolations.csproj` its reference to IdentityOps.Contracts (Marco approved); with `p.ToCanonicalString()` and `p.Value` it is asserted by `PersonIdLogRuleTests.Logging_the_value_of_a_person_id_or_an_identity_subject_is_reported_as_a_user_identifier`, and the `p` whole green fixture passes. No rule that scans the fixture assemblies is affected by the new reference.
- Red fixtures for R-P01, R-P02, R-P11 (platform readers), R-P23, R-P24, R-P08 and R-P12 are in-memory Mono.Cecil assemblies built by `SyntheticAssembly` (the real member is imported, never run), not `Fixtures/TenancyViolations` projects, for the same lock-file reason. The rule logic is `MemberReaderRule`, which reuses `IlScan` and `CompilerGeneratedTypeWalk`.
- R-P08 (d): the `ICurrentTenant` half is not asserted; a signature scan would flag `PersonResolver` for passing `ResolverScope` to the context constructor. The existing tenant-scope rules and the module's own tests carry it.
- R-P12 part 3: any direct `JsonSerializer` call, `new JsonSerializerOptions`, `JsonSerializerOptions.Default` or `Web` in endpoint code outside `AdminJson` and `LedgerJson` fails. "A call without options" is not told apart from a call with options (the compiler fills the optional parameter). `ReadFromJsonAsync` and `WriteAsJsonAsync` with explicit options pass only because every options instance comes from the two holders, which the Api tests prove refuse a person id. The part-2 and part-3 scans live in ArchitectureTests (LogScope is there); the runtime half is `PersonIdHttpBoundaryTests` in Api.Tests.
- R-P10: no second copy of the platform scope is written (a literal is forbidden). Since G6-401-01 the value is pinned by its SHA-256 digest (`The_platform_scope_value_is_pinned_by_its_sha256_digest`), so a change fails a test; the `src` and `deploy` scan and the version and variant checks stay. Changing the value needs an ADR-0028 decision and a migration of existing platform links, never an edit of the digest alone.
- R-P18 and the module role: the role tests are in `Decisya.Infrastructure.Migrator.Tests` as G2 names them, not in IdentityOps.Tests (which has no reference to the Migrator).
- The IdentityOps.Tests outage test is at the resolver; the Api-side outage test is `IdentityOpsOutageTests` in Api.Tests.
- Story 6 "Existing behaviour is unchanged" is proved by the full unchanged suite, not by a new test.
- The Api Integration classes run alone (`RealIdentityOpsTestGroup`, `DisableParallelization`) because the counters are process-wide and the outage test alters a role. They add one extra database per host on the shared container and no extra container.
- No production change is believed necessary. If a test below fails on first run, the cause is likely an assumption about a test seam (for example the 500 body shape, or a `CallerIdentity` rule for an odd `sub`), not a product defect.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #401 -->

The tests were written without a shell. The orchestrator then built and ran them: green at c6c3413 (units 2738/2738; Integration IdentityOps 17/17, Migrator 42/42, Tenancy 18/18, Api 232/232). The verdict stays PASS-WITH-NOTES, not PASS, because of the deviations listed above that remain: in-memory Cecil red fixtures instead of fixture projects, the unasserted `ICurrentTenant` half of R-P08 (d), the simplified R-P12 part 3, and only the NOLOGIN form of the outage test. None leaves a scenario without a test. The R-P21 `subject.Value` fixture added after that run is built and run by the orchestrator next.
