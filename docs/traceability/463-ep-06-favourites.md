# Traceability: issue #463, favourites, per person, listed first (EP-06, slice S4)

Requirements: [docs/requirements/463-ep-06-favourites.md](../requirements/463-ep-06-favourites.md)

Gate G5, 2026-12-30. **PASS-WITH-NOTES:** every scenario and required test maps to a test or is `manual` with a reason.
The tests G5 added have **not been run yet**; the verdict holds only when they are green.

Notes (gaps in the SPA tests; `src/**` is outside the test-engineer lane, so none was changed):

1. "Mark from a transaction form": no single test marks in a form and then opens the Categories page. The claim rests on
   three tests (the form sends the write, the server stores it, the page shows the list's flag).
2. G2 Q8, "`forbidden` also calls `rereadRole()`": the page's 403 cases assert the message and the toggle, not the second
   role read.
3. The forms' separate toggle alert, cleared when a new activation starts (`onFavouriteFailure(null)`): showing it is
   tested, clearing it is not.
4. R-W45 as narrowed: `transactions-boundary.test.ts` allows `<bdi>{category.name}</bdi>` anywhere in
   `CategoryFields.tsx`, not only inside `FavouriteToggle`. R-W50 checks the toggles but does not forbid another use.
5. The "no longer exists" text exists twice (`categories/messages.ts`, `transactions/messages.ts`). Both were read equal
   to G1's text; the E2E tests compare through the constants, so no test pins the literal or the two to each other.
6. The outcome matrix (204, 404, 500, 429, 401, 403) runs on the page and the add form. The edit form shares
   `CategoryFields` and is tested for success, cancel and save only. "No response" is proven in the client
   (`maps a thrown fetch to a failure`), not on screen.
7. NFR-106 "screens": no E2E signs in two people. It is proven on the server (the list answer per caller); the SPA holds
   only what that answer holds.
8. The two-tenant, two-person and canary evidence is server side. The storage E2E's "no UUID" check cannot fail on a
   person id the SPA is never sent; the API canary is what proves the ids stay off the wire.

## Tests added by G5 (not yet run)

| Criterion or rule | Test | Lane |
| --- | --- | --- |
| G3 M463-01 a (module-level two-tenant case) | `LedgerIsolationTests.A_favourite_of_another_spaces_entry_is_not_found_and_changes_nothing` | Integration |
| G2 Q1, keys and checks refuse raw SQL; G3 T463-01 | `LedgerFavouriteConstraintTests` (2 tests, 7 cases) | Integration |
| G2 Q1, the factories refuse no person or no entry | `CategoryFavouriteDomainTests` (2 tests) | Unit |
| R-463-10, no log or telemetry member takes a `PersonId` | `LedgerPersonalDataTests.No_LedgerLog_or_LedgerTelemetry_member_takes_a_person_id` | Architecture |
| "A mark does not make the edit stale"; no transaction changed or audited | API `A_mark_changes_no_transaction_and_does_not_make_an_edit_stale` | Integration |
| G2 Q3, creates answer `false`; M463-01 b, read by id per person | API `A_new_entry_is_no_favourite_and_a_read_by_id_shows_only_the_callers_own_mark` | Integration |

## Run results

Measured by the orchestrator on `8f0c7f5`, nothing run for G5: build 0 warnings, 0 errors; fast lane 3657/3657;
integration 1359/1359 (Identity 154, Bff 148, Api 396, Persistence 14, Tenancy 22, Entitlements 95, Migrator 56,
Audit 37, Ledger 420, IdentityOps 17); AppHost 41 passed, 1 skipped (#70); SPA typecheck 0, lint 0, Vitest 1847/1847
(36 files); E2E run 2 on the real AppHost 1146/1146 (firefox 572, chromium 572, firefox-ledger 1, chromium-ledger 1),
zero axe violations, no Firefox crash. The test names below were read from the files, not listed by a runner.

## Files

| Short | File | Lane |
| --- | --- | --- |
| API | `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.Favourites.cs` | Integration |
| APIC | `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.Categories.cs` | Integration |
| LF | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerFavouriteTests.cs` | Integration |
| LP | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerFavouriteParallelTests.cs` | Integration |
| LR | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerCategoryRemovalTests.cs` | Integration |
| LA | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerAuditTests.cs` | Integration |
| LM | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerModelTests.cs` | Unit |
| BFF | `tests/Decisya.Bff.Tests/LedgerApiAntiforgeryTests.cs` | Integration |
| EM | `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.cs` | Unit/host |
| ROLE | `tests/Decisya.Infrastructure.Migrator.Tests/LedgerRoleIntegrationTests.cs` | Integration |
| FAV | `src/Decisya.Web/e2e/favourites.spec.ts` | E2E (stubbed) |
| STO | `src/Decisya.Web/e2e/storage.spec.ts` | E2E (stubbed) |
| AXE | `src/Decisya.Web/e2e/axe.spec.ts`, one test per row of `e2e/audited-pages.ts` | E2E (axe) |
| JRN | `src/Decisya.Web/e2e/transactions-journey.spec.ts` | E2E (real stack) |
| TCM | `src/Decisya.Web/src/transactions/category-model.test.ts` | Unit |
| CCM | `src/Decisya.Web/src/categories/category-model.test.ts` | Unit |
| CB | `src/Decisya.Web/src/categories/categories-boundary.test.ts` | Unit (source rule) |
| WL | `src/Decisya.Web/src/api/ledger.test.ts` | Unit |
| CON | `src/Decisya.Web/src/api/ledger-contract.test.ts` | Contract (Vitest) |
| AP | `src/Decisya.Web/src/audited-pages.test.ts` | Unit |

## Traceability

### Story 1: mark and unmark on the Categories page

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | Mark and unmark on the categories page (owner, member) | API `Mark_and_unmark_on_the_categories_page` (stored, one record per change, ids only); FAV `<role>: mark and unmark send one bodiless request each, ...` (pressed, after a reload). "A new sign-in": every API request carries a new token | Integration, E2E |
| 1 | Both levels are marked separately | API `Both_levels_are_marked_separately_and_the_page_order_does_not_change` | Integration |
| 1 | The page order does not change | the same API test; FAV `<role>: mark and unmark ...` (heading order, focus stays) | Integration, E2E |
| 1 | Favourites are per person | API `Favourites_are_per_person`, `A_new_entry_is_no_favourite_and_a_read_by_id_...` | Integration |
| 1 | Another space stays apart | API `Another_space_stays_apart`; `LedgerIsolationTests.A_favourite_of_another_spaces_entry_...` | Integration |
| 1 | Favourites count towards no limit | API `Favourites_count_towards_no_limit` | Integration |
| 1 | A space above the limits can still mark | API `A_space_above_the_limits_can_still_mark` | Integration |
| 1 | A rename or move keeps every person's mark (3) | API `A_rename_or_move_keeps_every_persons_mark`; LP `A_rename_and_a_move_at_the_same_time_as_marks_keep_every_mark` | Integration |
| 1 | A category delete drops the marks of both levels | API `A_category_delete_drops_the_marks_of_both_levels_a_sub_category_moved_in_earlier_included` | Integration |
| 1 | A sub-category delete drops only its own marks | API `A_sub_category_delete_drops_only_its_own_marks` | Integration |
| 1 | Repeating a request changes nothing (2) | LF `Each_effective_change_writes_one_record_of_ids_and_the_actor_and_a_repeat_writes_nothing`; API `Mark_and_unmark_...` | Integration |
| 1 | Parallel requests of one person (2) | LP `Parallel_marks_make_one_mark_and_one_record_and_parallel_unmarks_remove_it_once` (20 rounds, both levels) | Integration |
| 1 | Mixed parallel marks and unmarks | LP `Mixed_parallel_marks_and_unmarks_keep_the_records_equal_to_the_state` | Integration |
| 1 | Two people mark at the same time | LP `Two_people_mark_at_the_same_time` | Integration |
| 1 | A mark at the same time as a delete | LP `A_category_delete_at_the_same_time_as_marks_leaves_no_mark`, `A_sub_category_delete_at_the_same_time_as_marks_keeps_only_the_other_entries_marks` | Integration |
| 1 | A failure leaves the mark as it was | LF `A_failure_leaves_the_mark_as_it_was` (audit and commit, mark and unmark, both levels) | Integration |
| 1 | The entry was deleted elsewhere | FAV `<operation> answered 404: ...` (one read, message, focus on the heading); AXE `categories-favourite-gone` | E2E |
| 1 | The toggle shows what the server holds | FAV `<operation> answered <status>: the toggle shows the list, one read, nothing resent`; no response: WL `maps a thrown fetch to a failure` | E2E, Unit |
| 1 | A second activation while sending | FAV `a second activation while sending sends nothing` | E2E |
| 1 | Antiforgery is required | BFF `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (four favourite rows; nothing reaches the API, so nothing changes and nothing is audited) | Integration |
| 1 | A caller without access is refused (2) | APIC `No_tenant_means_no_category_rows` (the four routes, a non-member and a caller with no space, refused before any ledger query), `A_space_without_the_key_is_refused`; LF `No_tenant_or_an_invalid_one_is_forbidden_before_any_command` | Integration |
| 1 | The person comes from the session only | API `The_person_comes_from_the_session_only` (body, query, header, malformed and large body) | Integration |

### Story 2: favourites first and mark from the transaction form

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 2 | Favourites come first in the controls | TCM `offers G1's order and labels, each group in the server order`; FAV `favourites come first with "(favourite)", and the preselected values stay` | Unit, E2E |
| 2 | The edit form keeps the stored choice | FAV `the edit form keeps the stored choice` | E2E |
| 2 | Mark from a transaction form (4) | FAV `mark and unmark from the <add or edit> form: the values, the typed text and focus stay` (both toggles, no transaction write); API `A_mark_changes_no_transaction_...`; JRN `favourite-marked`, `favourite-first-in-form`. "The Categories page shows the same entry pressed": composed, note 1 | E2E, Integration |
| 2 | Unmark from a transaction form | FAV `mark and unmark from the <form> form ...`; JRN `favourite-unmarked` | E2E |
| 2 | The toggle follows the choice | FAV `the toggle follows the choice, and changing the choice sends nothing` | E2E |
| 2 | Cancelling the form keeps the mark | FAV `cancelling keeps the mark, and a mark does not make the edit stale` | E2E |
| 2 | A mark does not make the edit stale | API `A_mark_changes_no_transaction_and_does_not_make_an_edit_stale` (real version check); FAV `cancelling keeps the mark, ...` (stubbed) | Integration, E2E |
| 2 | The entry was deleted while the form was open | FAV `an entry deleted elsewhere: the message, focus on "Category", the typed values stay`, `<operation> in the add form answered 404 ...`; re-read failure: `a re-read that fails takes the controls away ...`; AXE `transactions-favourite-gone` | E2E |
| 2 | No toggle where there is no choice to mark | FAV `no toggle without a list, and none on a balance adjustment` | E2E |
| 2 | Keyboard | FAV `keyboard, shape and target size` (page: Tab, Space, Enter), `Space and Enter on a toggle do not submit, and a second activation sends nothing` (form) | E2E |
| 2 | Accessibility: name, pressed state, shape, star not read | FAV `keyboard, shape and target size`; CB `is the only element with aria-pressed, a plain button with a hidden star and children for its name` | E2E, Unit |
| 2 | Accessibility: zero axe violations | AXE `categories-favourites-owner`, `-member`, `categories-favourite-gone`, `transactions-favourites-add`, `-edit`, `transactions-favourite-gone` (Firefox and Chromium; no exception added) | E2E |
| 2 | Nothing private leaves the ledger | API `Nothing_private_leaves_the_ledger_when_favourites_are_marked` (logs, spans, metrics, audit, bodies, headers); STO `a mark and an unmark on the categories page leave no name or id behind`, `... in both transaction forms ...` (title, URL, history state, storage) | Integration, E2E |

### Quality targets and NFRs

| Item | Test(s) or reason | Lane |
| --- | --- | --- |
| NFR-04, target at least 24 by 24; state not by colour alone | FAV `keyboard, shape and target size` (size, fill against outline, reflow at 320) | E2E |
| NFR-04, non-text contrast of the star at least 3:1, both states | `manual`: axe does not measure non-text contrast; a person checks the star against its background in both states | Manual |
| NFR-40 | the AXE row of "Accessibility" | E2E |
| NFR-103 | LP delete races; API delete scenarios | Integration |
| NFR-104 | API `Nothing_private_leaves_...`; STO | Integration, E2E |
| NFR-105 | LP (all tests); LF repeats | Integration |
| NFR-106 | API per-person, another-space and canary tests; `LedgerIsolationTests`; `LedgerActorViewTests.No_contract_type_has_a_person_id_member_and_the_actors_are_strings` (screens: note 7) | Integration, Unit |

### Required tests (G3)

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 M463-01 a | Two tenants, one 404 for every verb and id shape | API `Another_space_stays_apart` (20 identical bodies); `LedgerIsolationTests.A_favourite_of_another_spaces_entry_...` | Integration |
| G3 M463-01 b | Two people; by-id, rename and move answers carry the caller's flag | API `Favourites_are_per_person`, `A_new_entry_is_no_favourite_and_a_read_by_id_...` | Integration |
| G3 M463-01 c | Person from the session only; R-463-3, R-463-5 | API `The_person_comes_from_the_session_only`; rows R-463-3 and R-463-5 below | Integration |
| G3 M463-01 d | Gates refuse before a query; member gets 204 | EM; APIC (both refusal tests); LF `No_tenant_or_an_invalid_one_...`; API `Mark_and_unmark_...` (member) | Integration, Unit/host |
| G3 M463-01 e | Antiforgery; header, empty body, no confirm | BFF; FAV `<role>: mark and unmark ...` (`xsrf`, `body: null`, `confirm: null`) | Integration, E2E |
| G3 M463-02 a | Call order, no ensure, no account lock | `LedgerCategoryRuleTests.The_favourite_handler_locks_checks_the_entry_looks_up_the_own_mark_writes_and_then_appends` | Architecture |
| G3 M463-02 b | Four matrices and four races, 20 rounds | LP (all tests) | Integration |
| G3 M463-02 c | Forced 23505 per level; others and 23503 propagate | LF `A_race_on_the_levels_unique_index_reads_as_already_marked_and_writes_no_audit_record`, `A_violation_of_any_other_unique_constraint_propagates`, `A_foreign_key_violation_is_not_mapped_and_propagates`. No broad `catch`: `manual`, a G6 source check | Integration |
| G3 M463-02 d | Repeats write nothing; unmark of a deleted entry is 404 | LF `Each_effective_change_...` | Integration |
| G3 M463-03 a | Captured SQL, subquery included; `None` and `Invalid` | LR `Every_bulk_statement_of_a_category_delete_holds_the_tenant_in_every_where`, `Under_no_tenant_the_bulk_statements_affect_nothing_and_under_an_invalid_one_they_throw_before_any_sql` | Integration |
| G3 M463-03 b | Sites and order | rows R-463-1 and R-463-2 below | Architecture |
| G3 M463-03 c | Behaviour of both deletes | API delete tests (both people, moved-in sub-category, other space, one record, new name) | Integration |
| G3 M463-03 d | `DELETE` on exactly five tables | ROLE `Decisya_ledger_can_delete_from_the_five_listed_tables_and_from_no_other_ledger_or_audit_table`, `..._on_eight_tables_and_DELETE_on_five_of_them_only_and_the_same_after_a_second_RunAsync` | Integration |
| G3 M463-04 a | Codes 1 to 25, from the database catalog | LA `The_audit_migration_adds_the_subject_column_and_the_three_checks`, `The_database_accepts_the_well_formed_audit_rows_of_every_action`, `The_database_refuses_a_malformed_audit_row_...`. Script and rollback wording: `manual`, a G6 check | Integration |
| G3 M463-04 b | One record of ids per effective change, none otherwise | LF `Each_effective_change_...`; API `Another_space_stays_apart`; APIC refusals | Integration |
| G3 M463-04 c | Fault matrix | LF `A_failure_leaves_the_mark_as_it_was` (8 cases) | Integration |
| G3 M463-05 a | Canary run | API `Nothing_private_leaves_the_ledger_when_favourites_are_marked` | Integration |
| G3 M463-05 b | R-463-10, R-463-5; exposure sweep | rows below; `PersonIdExposureTests.No_route_response_holds_a_canary_person_id_or_sub_and_every_route_has_a_scenario` | Architecture, Integration |
| G3 M463-05 c | No error detail, no sensitive data logging | `LedgerDbContextOptionsTests`; `NoSensitiveEfSwitchesTests`; `ApiBoundaryTests.No_file_under_src_enables_Npgsql_error_detail` | Unit, Architecture |
| G3 S463-01 a | Nothing in title, URL, history state, storage | STO, the two #463 tests | E2E |
| G3 S463-01 b | Pressed state equals the list after each outcome; one write on a double activation | FAV outcome matrices (page and add form, note 6) and the two double-activation tests | E2E |
| G3 S463-02 | Postgres server log `DETAIL` | `manual`: backlog item (#243) by the threat model's disposition; nothing to test before the deploy logging work | Manual |
| G3 S463-03 | Erasure, export, audit reader | `manual`: backlog item for EP-10, EP-11, EP-12; no such operation exists yet | Manual |

### Required tests (G2 rules)

| Required by | Test(s) | Lane |
| --- | --- | --- |
| R-463-1 | `LedgerLockRuleTests.CategoryBookLock_TakeAsync_is_referenced_by_exactly_the_seven_category_write_two_starter_set_and_the_favourite_handler`; `LedgerCategoryRuleTests` (`SetFavouriteHandler` in `WriteHandlers`); `ModuleBoundaryTests.ExplicitTransactionRule_passes_over_the_current_architecture_scope` | Architecture |
| R-463-2 | `BulkStatementCallSiteRuleTests.The_Ledger_module_has_exactly_the_listed_ExecuteUpdate_and_ExecuteDelete_sites`; `LedgerLockRuleTests.Each_favourite_delete_is_referenced_by_its_own_delete_handler_only`; `LedgerCategoryRuleTests.A_delete_removes_the_marks_after_every_account_lock_and_before_the_rows` | Architecture |
| R-463-3 | `LedgerActorReaderRuleTests.ICurrentCaller_PersonId_is_read_in_the_Ledger_by_exactly_the_seven_pinned_types`, the red theory, `A_favourite_is_created_by_the_favourite_handler_only` | Architecture |
| R-463-4 | LM `The_favourite_has_its_checks_partial_unique_keys_indexes_and_composite_no_action_keys`, `The_last_Ledger_migration_is_AddCategoryFavourites`, `The_migration_snapshot_matches_the_model_with_no_pending_changes`; `LedgerSchemaIntegrationTests`; `LedgerFavouriteConstraintTests`; `AccountCascadeRuleTests`, `IdentityColumnRuleTests` | Unit, Integration |
| R-463-5 | `LedgerOpeningDateRulesTests` (`The_contracts_export_the_341_types_plus_..._and_thirty_seven_codes`, `The_exported_types_of_the_module_are_still_exactly_three`, `No_request_type_has_a_member_named_for_today_a_clock_a_zone_or_the_limit`); `LedgerActorViewTests` | Unit |
| R-463-6 | EM (31 operations, the favourite branch, the positive route list) | Unit/host |
| R-463-7 | `AuditModuleBoundaryTests.AuditAction_has_exactly_the_twenty_five_values_1_to_25`; `AuditModelAndRegistrationTests.The_action_and_outcome_check_constraints_allow_only_the_closed_sets`; `AuditWriterTests` (`LedgerActions` theories); `AuditActionFamilyScanTests`; LA | Unit, Integration |
| R-463-8 | ROLE; `MigrationRunnerTableGrantTests` (both tests) | Integration, Unit |
| R-463-9 | `LedgerOpenApiContractTests.The_generated_ledger_document_deep_equals_the_committed_openapi_ledger_json`; `SpaLedgerClientLockTests.The_lock_file_holds_the_sha256_of_the_committed_ledger_document` | Contract |
| R-463-10 | `LedgerPersonalDataTests` (`LedgerLog` parameter rules, `No_LedgerLog_or_LedgerTelemetry_member_takes_a_person_id`); `PersonalDataLogRuleTests.R7_today_src_has_zero_findings_...`; the two operation values: API `Nothing_private_leaves_...` | Architecture, Integration |
| R-463-11 | `HealthEndpointTests` (both endpoint sets); `PersonIdExposureTests`; BFF | Integration |
| G2 Q4, routes and answers (204, 404, 403, idempotent) | API, APIC; CON `%s has exactly a bodiless put and delete with their statuses and no confirm header` | Integration, Contract |
| G2 Q5, no limit, no transaction | API `Favourites_count_towards_no_limit`, `A_mark_changes_no_transaction_...` | Integration |
| R-W47 (ext.) | AP `names twenty-eight distinct states ...`, `names twenty-one distinct states ...`; journey facts in `src/transactions-journey.test.ts` | Unit |
| R-W50 | CB `R-W50: the star toggle (#463)` (4 tests) | Unit |
| R-W51 | WL `setFavourite (#463, R-W51)` and the parser cases; CON `favourite is a required boolean` | Unit, Contract |
| R-W52 | TCM `favourites come first in the two controls`; CCM `keeps the server order when a target is a favourite` | Unit |
| G2 Q8, re-read rule 6 and focus | FAV add-form matrix (one read or none per outcome, focus) | E2E |
| G2 Q8, page role re-read on 403 | `manual` for this gate: not asserted (note 2); G6 reads `handleFavourite` | Manual |

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #463 -->
