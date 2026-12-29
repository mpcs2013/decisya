# Traceability: issue #462, starter set, offered once (EP-06, slice S3)

Requirements: [docs/requirements/462-ep-06-starter-set.md](../requirements/462-ep-06-starter-set.md)

Gate G5, re-check 2026-12-29. **PASS-WITH-NOTES:** the three gaps of the first run (two scenarios of Story 1, one part
of R-462-9) are closed by the tests below, which ran green. Every row maps to a test or is `manual` with a reason.

Notes:

- Firefox does not audit six axe rules on the offer (approved exception, AXE row; backlog #243).
- The two real-stack journey facts (offer shown, offer withdrawn) were skipped in E2E run 2; no acceptance criterion
  rests on them.

## Tests added by G5

| Criterion or rule | Test | Lane |
| --- | --- | --- |
| Story 1 "One place stays free" | `LedgerStarterSetTests.After_an_accept_one_place_stays_free_and_a_sixth_category_is_refused` | Integration |
| Story 1 "Starter names are ordinary names" | `LedgerStarterSetTests.Starter_entries_can_be_renamed_moved_and_deleted_like_any_other_entry` | Integration |
| R-462-9, the new reason value | new assertions in `LedgerEndpointPostgresTests.Neither_the_language_nor_a_starter_name_leaves_the_ledger_tables` | Integration |

## Run results

Run by the orchestrator, nothing re-run for G5. On `9777300`: build 0 warnings, 0 errors; fast lane 3631/3631;
`deploy/tests` 581 OK; `.claude/tests` 356 OK. Integration 1300/1300 on `adb1f65`, and Api 378/378 plus Ledger 389/389
on `9777300`. AppHost 41 passed, 1 skipped, on `adb1f65`. On `c075418`: SPA typecheck 0, lint 0, Vitest 1800/1800; E2E
run 2 1006/1006 (Firefox, Chromium, both ledger journeys). The journeys' offer leg was skipped (the dev space holds
categories), so the two real-stack facts are not proven by this run. The test names below were read from the files, not
listed by a runner.

Re-check, after the three tests were committed: `dotnet build decisya.slnx -warnaserror` 0 warnings, 0 errors; Api
integration 378/378; Ledger integration 391/391.

## Files

| Short | File | Lane |
| --- | --- | --- |
| LS | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerStarterSetTests.cs` | Integration |
| API | `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.StarterSet.cs` | Integration |
| SS | `tests/Modules/Decisya.Modules.Ledger.Tests/StarterSetTests.cs` | Unit |
| SOR | `tests/Modules/Decisya.Modules.Ledger.Tests/StarterOfferRuleTests.cs` | Unit |
| LA | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerAuditTests.cs` | Integration |
| BFF | `tests/Decisya.Bff.Tests/LedgerApiAntiforgeryTests.cs` | Integration |
| EM | `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.cs` | Unit/host |
| CAT | `src/Decisya.Web/e2e/categories.spec.ts`, `the starter set offer (#462)` | E2E (stubbed) |
| STO | `src/Decisya.Web/e2e/storage.spec.ts` | E2E (stubbed) |
| AXE | `src/Decisya.Web/e2e/axe.spec.ts`, one test per row of `e2e/audited-pages.ts` | E2E (axe) |
| CB | `src/Decisya.Web/src/categories/categories-boundary.test.ts` | Unit (source rule) |
| WL | `src/Decisya.Web/src/api/ledger.test.ts` | Unit |
| CON | `src/Decisya.Web/src/api/ledger-contract.test.ts` | Contract (Vitest) |
| AP | `src/Decisya.Web/src/audited-pages.test.ts` | Unit |
| TJ | `src/Decisya.Web/src/transactions-journey.test.ts` | Unit |

## Traceability

### Acceptance criteria (G1)

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | The offer on an empty space | CAT `an empty space shows the offer, with English chosen and the page as before` (the sentences are compared through the `messages.ts` constants, read equal to G1's text) | E2E |
| 1 | The preview follows the choice and declares its language (4) | CAT `the preview follows the choice, declares its language and sends nothing` | E2E |
| 1 | Accepting adds the set in the chosen language (4) | LS `An_accept_adds_the_set_of_its_language_with_one_record_of_ids_and_closes_the_offer` (en, de, fr, pt); SS `Each_language_holds_the_names_of_the_table_letter_for_letter_in_order`; CAT `accepting in <language> sends the language alone and reads the list once` (use texts, status, focus) | Integration, Unit, E2E |
| 1 | One place stays free | LS `After_an_accept_one_place_stays_free_and_a_sixth_category_is_refused` | Integration |
| 1 | Starter names are ordinary names | LS `Starter_entries_can_be_renamed_moved_and_deleted_like_any_other_entry` | Integration |
| 1 | All or nothing | LS `A_failed_accept_leaves_nothing_the_offer_stays_open_and_a_second_accept_succeeds_once` (3 faults, with and without a book row); CAT `"Add these categories" answered 500 keeps the offer, ...` (the message) | Integration, E2E |
| 1 | A language that is not offered is refused (4) | API `A_bad_language_or_body_is_refused_with_a_code_only_while_the_ledger_database_cannot_be_reached`; "the offer is still open": API `Neither_the_language_nor_a_starter_name_leaves_the_ledger_tables` (the accept after the refusals succeeds) | Integration |
| 1 | A space that holds a category is refused | LS `A_closed_offer_is_not_shown_and_both_answers_are_refused_without_a_record` ("pending but holds a category"); API `Every_closed_state_refuses_both_answers_with_one_and_the_same_409_and_shows_no_offer` | Integration |
| 2 | Declining is final | LS `A_decline_is_stored_with_one_record_of_ids_and_adds_nothing`; CAT `declining sends no body, removes the offer and it stays away after a reload` (a new sign-in reads the same stored state) | Integration, E2E |
| 2 | The offer does not return (3) | LS `A_closed_offer_is_not_shown_...` (declined; accepted then all deleted; a member's category created and deleted); API `Every_closed_state_...` | Integration |
| 2 | One space's answer leaves another's offer alone | API `An_accept_and_a_decline_in_one_space_leave_another_spaces_offer_untouched` | Integration |
| 3 | A member is not offered the set | CAT `a member sees no offer and no control of it`; unknown role (G1 "Rules"): CB `is rendered by the page alone, for a known owner with an open offer only` | E2E, Unit |
| 3 | A member's answer is refused (2) | API `A_member_gets_one_and_the_same_403_on_both_answers_whatever_the_body_and_the_offer_stays_open` | Integration |
| 3 | An answer without antiforgery is refused | BFF `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (both starter rows) | Integration |
| 4 | Parallel accepts add the set once | LS `Parallel_accepts_in_mixed_languages_add_the_set_once` | Integration |
| 4 | Parallel accepts and creates | LS `Parallel_accepts_and_creates_by_an_owner_and_a_member_never_pass_the_limit` | Integration |
| 4 | A create with a starter name at the same time | LS `An_accept_in_English_and_a_create_of_Food_at_the_same_time_give_one_Food` | Integration |
| 4 | Accept and decline at the same time | LS `An_accept_and_a_decline_at_the_same_time_give_exactly_one_answer` | Integration |
| 4 | A stale offer gets a specific message (2) | CAT `"<action>" on an offer that ended elsewhere says so and reads the list once` | E2E |
| 4 | A second activation while sending | CAT `a second activation of "<action>" while sending sends nothing (S462-01)` | E2E |
| 4 | Other failures keep the offer usable (4) | CAT `"<action>" answered 500/429/401/403 keeps the offer, ...`, `a failure whose list read finds the offer closed ...`, `a 403 that shows the role to be a member hides the offer ...`; no response: WL `maps a thrown fetch of both to a failure` | E2E, Unit |
| Screen rules | Names as text in `bdi`, controls, focus | CB `holds no starter name of its own, and renders the names of its prop in bdi`, R-W42 tests | Unit |
| Screen rules | Keyboard | CAT `the language is chosen and the set added by keyboard alone, and the offer reflows` | E2E |
| Screen rules | Zero axe violations (NFR-40) | AXE `categories-offer-en`, `-de`, `-fr`, `-pt`, `-stale`, `-failed`, `categories-member-offer-hidden`. Exception approved by Marco 2026-12-29: in Firefox, the four language states and `-failed` scan the page without `.starter-offer`, then the offer without six rules (`FIREFOX_UNDO_PANEL_CRASH_RULES`, `axe.spec.ts`; backlog #243). Chromium runs the full audit. | E2E |

### Done-when (issue)

| Item | Test(s) or reason | Lane |
| --- | --- | --- |
| An owner sees the 4 x 3 set in four languages | Story 1 rows: offer, preview | E2E |
| Accepting adds it all or nothing within the limits | LS accept, fault and parallel tests; the limit after an accept: LS `After_an_accept_one_place_stays_free_and_a_sixth_category_is_refused` | Integration |
| Declining is final | Story 2 rows | Integration, E2E |
| Integration covers parallel accepts and creates | Story 4 rows | Integration |
| E2E has zero axe violations | AXE row above, with the Firefox exception; run 2 1006/1006 | E2E |
| German and French wording reviewed before merge | `manual`: a human language review. Recorded in the manifest: German by a native speaker Marco named (applied in `9777300`), French by Marco, 2026-12-29 | Manual |
| Portuguese wording reviewed (G1 Q1) | `manual`: reviewed by Marco, 2026-12-29 (manifest) | Manual |

### Required tests (G3)

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 M462-01 a | Owner policy and operation metadata, no skip | EM `The_ledger_operations_are_exactly_these_twenty_seven_...`, `Every_ledger_account_write_carries_the_owner_policy_...`, `Every_ledger_endpoints_combined_policy_holds_...` | Unit/host |
| G3 M462-01 b | Member: one 403, no write; stranger and bad tenant refused before a query | API `A_member_gets_one_and_the_same_403_...`, `A_non_member_and_a_caller_with_no_or_an_invalid_tenant_are_refused_before_any_ledger_query`; LS `An_answer_without_a_tenant_is_forbidden_and_writes_nothing` | Integration |
| G3 M462-01 c | Two tenants | API `An_accept_and_a_decline_in_one_space_leave_another_spaces_offer_untouched` | Integration |
| G3 M462-01 d | Antiforgery; header asserted, no confirm | BFF (both starter rows); CAT `accepting in ...`, `declining sends no body, ...` | Integration, E2E |
| G3 M462-02 a | Exact ordinal allow-list | SS `TryParse_accepts_the_four_codes`, `TryParse_refuses_everything_else` (no `Enum.Parse`: G6 source check) | Unit |
| G3 M462-02 b, c | Refusals before any query; code only | API `A_bad_language_or_body_is_refused_...` | Integration |
| G3 M462-03 a, b | One transaction; three faults | LS `A_failed_accept_leaves_nothing_...` | Integration |
| G3 M462-03 c | No mapped 23505/23503; a limit refusal leaves no book row | `manual`: the limit refusal cannot be reached (an accept needs an empty space and the limits are constants) and the mapping is a source property; G6 checks both, as M462-03 c says for the mapping. SS `The_whole_set_fits_an_empty_space_and_not_one_that_holds_two_categories` covers the predicate | Manual |
| G3 M462-04 a | Call order; `IsOpen` the only predicate | `LedgerCategoryRuleTests.A_starter_set_answer_ensures_the_book_locks_loads_counts_and_then_asks_the_offer_rule`; `LedgerLockRuleTests.StarterOfferRule_IsOpen_is_referenced_by_exactly_...`; SOR | Architecture, Unit |
| G3 M462-04 b | Four matrices, 20 rounds | the four Story 4 LS tests | Integration |
| G3 M462-04 c | History rows; one 409 body. Read order in `ListAsync`: G6 source check | LS `A_closed_offer_...`; API `Every_closed_state_...` | Integration |
| G3 M462-05 a | Codes 1 to 23 in the database catalog; script wording is a G6 check | LA `The_audit_migration_adds_the_subject_column_and_the_three_checks`, `The_database_accepts_the_well_formed_audit_rows_of_every_action`, `The_database_refuses_a_malformed_audit_row_...` | Integration |
| G3 M462-05 b | One record of ids per answer, none for a refusal or failure | LS accept, decline, closed-offer and fault tests | Integration |
| G3 M462-05 c | NFR-104 canaries | API `Neither_the_language_nor_a_starter_name_leaves_the_ledger_tables` | Integration |
| G3 S462-01 a | One list read per outcome; no second write | CAT `accepting in ...`, `... ended elsewhere ...`, `... answered <status> ...`, `a second activation of ...` | E2E |
| G3 S462-01 b | Code and names absent from title, URL, history state, storage | STO `the starter offer writes nothing to the title, address, history state or web storage` | E2E |
| G3 S462-01 c | The member state renders no offer control | CAT `a member sees no offer and no control of it`; AXE `categories-member-offer-hidden` | E2E |

### Required tests (G2 rules)

| Required by | Test(s) | Lane |
| --- | --- | --- |
| R-462-1 | `LedgerLockRuleTests.CategoryBookLock_TakeAsync_is_referenced_by_exactly_...`, `CategoryBooks_EnsureAsync_is_referenced_by_exactly_...`; `ModuleBoundaryTests.ExplicitTransactionRule_passes_over_the_current_architecture_scope`; `BulkStatementCallSiteRuleTests.The_Ledger_module_has_exactly_the_listed_ExecuteUpdate_and_ExecuteDelete_sites` | Architecture |
| R-462-2 | SS (all tests) | Unit |
| R-462-3 | SOR (all tests); `LedgerLockRuleTests.StarterOfferRule_IsOpen_...`, `Each_CategoryBook_transition_is_referenced_by_its_own_handler_only` | Unit, Architecture |
| R-462-4 | `LedgerOpeningDateRulesTests.The_contracts_export_the_341_types_plus_..._and_thirty_seven_codes`, `The_exported_types_of_the_module_are_still_exactly_three` | Unit |
| R-462-5 | EM, the three tests of M462-01 a | Unit/host |
| R-462-6 | `LedgerModuleBoundaryTests.The_starter_set_accept_request_has_exactly_one_member_the_language`, `No_request_carries_an_identity_a_limit_or_a_count_and_only_the_transaction_writes_carry_the_choice` | Unit |
| R-462-7 | `AuditModelAndRegistrationTests.The_action_and_outcome_check_constraints_allow_only_the_closed_sets`; `AuditWriterTests`, the `LedgerActions` theories; `AuditActionFamilyScanTests.Over_the_real_source_tree_...`, `A_red_fixture_...` | Unit |
| R-462-8 | `LedgerOpenApiContractTests.The_generated_ledger_document_deep_equals_the_committed_openapi_ledger_json`; `SpaLedgerClientLockTests.The_lock_file_holds_the_sha256_of_the_committed_ledger_document` | Contract |
| R-462-9 | `LedgerPersonalDataTests.Every_category_and_subcategory_name_member_is_Sensitive`, `No_LedgerLog_or_LedgerTelemetry_member_takes_a_starter_set_language`; operation values: API `Neither_the_language_...`; reason value: the same API test (refused accept and decline, reason `starter_set_unavailable`) | Unit, Integration |
| R-462-10 | `LedgerModelTests.The_last_Ledger_migration_is_still_AddCategories`, `The_migration_snapshot_matches_the_model_with_no_pending_changes`; `LedgerRoleIntegrationTests.Decisya_ledger_holds_exactly_SELECT_INSERT_UPDATE_on_seven_tables_and_DELETE_on_four_of_them_only_...`; `MigrationRunnerTableGrantTests.The_ledger_role_holds_no_DELETE_on_the_payees_account_books_or_category_books_tables` | Unit, Integration |
| R-W47 (ext.) | AP `names eighteen distinct states: ...`, `audits /categories in the state %s once`, `audits no other state of /categories`; journey facts: TJ `the starter offer facts (#462)` | Unit |
| R-W48 | CB `R-W48: the offer of the starter set (#462)` (all tests); R-W41 `reads a non-vacuous set of files` lists the new files | Unit |
| R-W49 | WL `the starter set of the list fails closed (R-W49)`, `the two answers to the offer (R-W49)`; CON member, enum, required, path and code tests | Unit, Contract |

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #462 -->
