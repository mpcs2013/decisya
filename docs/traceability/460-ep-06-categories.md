# Traceability: issue #460, categories in two levels, one choice per transaction (EP-06, slice S1)

Requirements: [docs/requirements/460-ep-06-categories.md](../requirements/460-ep-06-categories.md)

Also traced: the G3 MUSTs (`docs/security/threat-models/460-ep-06-categories.md`) and the G2 rules R-460-1 to R-460-15 (`docs/architecture/460-ep-06-categories.md`).

## State of this gate

- **PASS-WITH-NOTES.** Every scenario of S1 and every required test has a row, and the runs below are green.
- **F-1 is fixed.** F-2, N-1 and N-2 are notes for the #243 backlog at G7.
- The runs are the orchestrator's, on this branch with the G5 tests (committed at `425a85c`) and then the F-1 fix. The test-engineer ran no `dotnet` command.

## Runs

| Scope | Command or filter | Result |
| --- | --- | --- |
| Build | `dotnet build -warnaserror` | 0 errors, 0 warnings (again after the F-1 fix) |
| Fast lane (Unit, Architecture, Contract) | `dotnet test --filter-not-trait "Category=Integration" --filter-not-trait "Category=AppHost"` | 3569/3569 (again after the F-1 fix) |
| `Decisya.Api.Tests` | Integration | 372/372 |
| `Decisya.Bff.Tests` | Integration | 136/136 |
| `Decisya.Modules.Ledger.Tests` | Integration | first run 361/364 (the three `Key` cases of F-1); after the fix 364/364 |
| `Decisya.Infrastructure.Migrator.Tests` | Integration | 56/56 (earlier on this branch) |
| `Decisya.Modules.Audit.Tests` | Integration | 33/33 (earlier on this branch) |

Integration is `dotnet test --project <test project> --filter-trait "Category=Integration"`.

## Short names

| Short | Class | Lane |
| --- | --- | --- |
| Api | `Decisya.Api.Tests` `LedgerEndpointPostgresTests` (the new part `.Categories.cs`) | Integration |
| Par | `Decisya.Modules.Ledger.Tests` `LedgerCategoryParallelTests` | Integration |
| Rem | `Decisya.Modules.Ledger.Tests` `LedgerCategoryRemovalTests` | Integration |
| Key | `Decisya.Modules.Ledger.Tests` `CategoryNameKeyParityTests` | Integration |
| Dom | `Decisya.Modules.Ledger.Tests` `CategoryDomainTests` | Unit |
| Arch | `Decisya.ArchitectureTests` `LedgerCategoryRuleTests` | Architecture |
| Bff | `Decisya.Bff.Tests` `LedgerApiAntiforgeryTests` | Integration |

## Traceability

A step of a scenario that needs a screen, the starter set or a favourite is out of S1.

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | An owner or a member creates both levels | `Api.An_owner_or_a_member_creates_both_levels` | Integration |
| 1 | The name is checked on the server, at both levels | `Api.The_name_is_checked_on_the_server_at_both_levels`; `Dom` (every refused scalar) | Integration, Unit |
| 1 | The name is kept as typed | `Api.The_name_is_kept_as_typed` | Integration |
| 1 | A name already in use at the same place is refused | `Api.A_name_already_in_use_at_the_same_place_is_refused` | Integration |
| 1 | The same name is allowed in different places | `Api.The_same_name_is_allowed_in_different_places` | Integration |
| 1 | A sub-category has no children | `Api.A_sub_category_has_no_children` | Integration |
| 1 | The sixth category is refused with a message that names the limit | `Api.The_sixth_category_is_refused_with_a_message_that_names_the_limit` | Integration |
| 1 | The sixth sub-category of one category is refused, and only there | `Api.The_sixth_sub_category_of_one_category_is_refused_and_only_there` | Integration |
| 1 | Deleting frees a place | `Api.Deleting_frees_a_place` | Integration |
| 1 | Parallel creates never pass a limit | `Par.Parallel_creates_of_categories_never_pass_the_limit`, `Par.Parallel_creates_of_sub_categories_never_pass_the_limit` | Integration |
| 1 | Parallel creates of one name make one entry | `Par.Parallel_creates_of_one_name_make_one_entry` | Integration |
| 1 | No trial, override or setting lifts the limits | `Api.No_trial_override_or_setting_lifts_the_category_limits_before_the_paid_plan_ships`; `Arch` (R-460-11) | Integration, Architecture |
| 1 | A space above the limits keeps everything | `Api.A_space_above_the_limits_keeps_everything` | Integration |
| 1 | A space without the key is refused | `Api.A_space_without_the_key_is_refused` | Integration |
| 2 | A rename shows on every transaction that uses it | `Api.A_rename_shows_on_every_transaction_that_uses_it` | Integration |
| 2 | A change of letter case only is a rename | `Api.A_change_of_letter_case_only_is_a_rename` | Integration |
| 2 | A refused rename changes nothing | `Api.A_refused_rename_changes_nothing` | Integration |
| 2 | A member cannot rename | `Api.A_member_cannot_rename_move_or_delete_a_category_or_a_sub_category` | Integration |
| 3 | Add a transaction with each of the three choices | `Api.Add_a_transaction_with_each_of_the_three_choices` (the ids on read and list; the shown words are #461) | Integration |
| 3 | An edit changes only the category choice | `Api.An_edit_changes_only_the_category_choice` | Integration |
| 3 | A member assigns to the owner's transaction | `Api.A_member_assigns_to_the_owners_transaction` | Integration |
| 3 | A balance adjustment carries no category | `Api.A_balance_adjustment_carries_no_category`; `Rem.The_database_refuses_a_cross_space_or_impossible_choice` | Integration |
| 3 | An income takes the same list | `Api.An_income_takes_the_same_list` | Integration |
| 3 | The choice survives other changes | `Api.The_choice_survives_other_changes` | Integration |
| 3 | Undo of a transaction delete restores the choice | `Api.Undo_of_a_transaction_delete_restores_the_choice` | Integration |
| 3 | A choice that is not valid for the space is refused | `Api.A_choice_that_is_not_valid_for_the_space_is_refused` | Integration |
| 3 | A malformed choice is refused as invalid | `Api.A_malformed_choice_is_refused_as_invalid` | Integration |
| 3 | The controls list the space's choices | out of S1, issue #461 | |
| 3 | With no category yet, the form says where to make one | out of S1, issue #461 | |
| 3 | A choice deleted while the form is open | `Api.A_choice_deleted_while_the_form_is_open`, `Api.A_stale_version_is_reported_before_a_deleted_choice` (the message and controls are #461) | Integration |
| 4 | A move takes the transactions with it | `Api.A_move_takes_the_transactions_with_it` | Integration |
| 4 | A refused move changes nothing | `Api.A_refused_move_changes_nothing` | Integration |
| 4 | A member cannot move | `Api.A_member_cannot_rename_move_or_delete_a_category_or_a_sub_category` | Integration |
| 4 | Parallel moves and creates never pass the limit | `Par.Parallel_moves_and_creates_never_pass_the_limit` | Integration |
| 4 | A move and an assignment at the same time | `Par.A_move_and_an_assignment_at_the_same_time` (stored state and register; see F-2) | Integration |
| 5 | The confirmation states what it affects | `Api.The_list_states_how_many_live_transactions_use_each_entry` (the count; the dialog is #461) | Integration |
| 5 | Deleting a category uncategorises and deletes no transaction | `Api.Deleting_a_category_uncategorises_and_deletes_no_transaction` | Integration |
| 5 | Deleting a sub-category keeps the category on its transactions | `Api.Deleting_a_sub_category_keeps_the_category_on_its_transactions` | Integration |
| 5 | A delete without confirmation of intent is refused | `Api.A_category_or_sub_category_delete_without_confirmation_of_intent_is_refused` | Integration |
| 5 | A transaction in its undo window follows the delete | `Api.A_transaction_in_its_undo_window_follows_the_category_delete`; `Rem.The_clears_cover_live_pending_and_expired_rows_and_change_no_version_or_last_editor` | Integration |
| 5 | A failure leaves everything as it was | `Rem.A_failed_delete_leaves_everything_as_it_was` (favourites: #463) | Integration |
| 5 | Delete at the same time as assign, create, move or mark | `Par.Delete_at_the_same_time_as_assign_create_and_move`, `Par.A_sub_category_delete_and_assignments_at_the_same_time` (mark: #463) | Integration |
| 5 | A second delete | `Api.A_second_delete_of_a_category_or_sub_category_is_the_generic_not_found` | Integration |
| 6 | An owner of a space with no category is offered the set | out of S1, issue #462 | |
| 6 | Accepting adds the set in the chosen language | out of S1, issue #462 | |
| 6 | The preview declares its language | out of S1, issue #462 | |
| 6 | Declining is final | out of S1, issue #462 | |
| 6 | The offer does not return | out of S1, issue #462 | |
| 6 | A member is not offered the set | out of S1, issue #462 | |
| 6 | All or nothing | out of S1, issue #462 | |
| 6 | Parallel accepts and creates | out of S1, issue #462 | |
| 6 | Starter names are ordinary names | out of S1, issue #462 | |
| 7 | The page lists both levels and the limit use | `Api.The_list_shows_both_levels_sorted_and_the_limit_use` (the page is #461) | Integration |
| 7 | Controls by role | `Api.A_member_cannot_rename_move_or_delete_a_category_or_a_sub_category`, `Api.An_owner_or_a_member_creates_both_levels` (the controls are #461) | Integration |
| 7 | The result of an action is announced | out of S1, issue #461 | |
| 7 | At a limit | out of S1, issue #461 | |
| 7 | An empty space | out of S1, issue #461 | |
| 7 | Another space's entry is never reachable | `Api.Another_spaces_category_or_sub_category_is_never_reachable`; `Rem.Another_spaces_entry_answers_as_an_unknown_one_in_every_handler` (mark: #463) | Integration |
| 7 | Lists and limits are per space | `Api.Category_lists_and_limits_are_per_space` | Integration |
| 7 | No tenant means no rows | `Api.No_tenant_means_no_category_rows` | Integration |
| 7 | The tables follow the rules | `LedgerModelTests`, `LedgerSchemaIntegrationTests`, `Rem.The_database_refuses_a_cross_space_or_impossible_choice` (favourites: #463) | Unit, Integration |
| 7 | A name never leaves the ledger content | `Api.A_category_name_never_leaves_the_ledger_content` (browser storage and titles: #461) | Integration |
| 7 | Antiforgery is required | `Bff.A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (favourite: #463; offer answer: #462) | Integration |
| 7 | Names are text on screen | out of S1, issue #461 | |
| 7 | Keyboard and axe | out of S1, issue #461 | |
| 8 | Mark and unmark on the categories page | out of S1, issue #463 | |
| 8 | Mark from the transaction form | out of S1, issue #463 | |
| 8 | Favourites come first in the controls | out of S1, issue #463 | |
| 8 | The page order does not change | out of S1, issue #463 | |
| 8 | Favourites are per person | out of S1, issue #463 | |
| 8 | Favourites count towards no limit | out of S1, issue #463 | |
| 8 | A rename or move keeps the mark | out of S1, issue #463 | |
| 8 | A delete drops the mark | out of S1, issue #463 | |
| 8 | Marking twice changes nothing | out of S1, issue #463 | |
| 8 | Another space's favourites stay apart | out of S1, issue #463 | |

## Required by G3, G2 and the cited ADRs

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 M460-01 (a) | One generic 404 for foreign, deleted, unknown and malformed ids | `Api.Another_spaces_category_or_sub_category_is_never_reachable`, `Api.A_refused_move_changes_nothing` (see note N-1) | Integration |
| G3 M460-01 (b) | One `category_unavailable` for every bad choice; two-tenant matrix | `Api.A_choice_that_is_not_valid_for_the_space_is_refused`, `Api.Another_spaces_category_or_sub_category_is_never_reachable`, `Rem.Another_spaces_entry_answers_as_an_unknown_one_in_every_handler` | Integration |
| G3 M460-01 (c) | Owner policy on exactly rename, move, delete; member 403 with no write; no tenant before any query | `EntitlementMarkerTests.The_ledger_operations_are_exactly_these_twenty_five_with_the_owner_policy_on_exactly_the_account_and_category_owner_writes`, `Api.A_member_cannot_rename_move_or_delete_a_category_or_a_sub_category`, `Api.No_tenant_means_no_category_rows`, `LedgerModuleBoundaryTests.No_Ledger_type_is_a_hosted_service_a_background_service_or_carries_AllowCrossTenant` | Unit, Integration, Architecture |
| G3 M460-01 (d) | Composite `NO ACTION` keys in the catalog; the database refuses another space's row | `LedgerSchemaIntegrationTests.The_named_transaction_and_payee_checks_keys_and_indexes_exist`, `Rem.The_database_refuses_a_cross_space_or_impossible_choice` | Integration |
| G3 M460-01 (e) | BFF refuses POST, PUT, DELETE without the token; the confirm header rule | `Bff` (five new rows), `Bff.The_Decisya_Confirm_header_of_a_transaction_delete_reaches_the_api_through_the_BFF` (the BFF's generic pass-through), `Api.A_category_or_sub_category_delete_without_confirmation_of_intent_is_refused` | Integration |
| G3 M460-02 (a) | Captured bulk SQL, `tenant_id` in every `WHERE`, subquery included; `None` and `Invalid` | `Rem.Every_bulk_statement_of_a_category_delete_holds_the_tenant_in_every_where`, `Rem.Under_no_tenant_the_bulk_statements_affect_nothing_and_under_an_invalid_one_they_throw_before_any_sql` | Integration |
| G3 M460-02 (b) | Exact sites, callers, call order; clears change no version or editor; undo uncategorised | `BulkStatementCallSiteRuleTests`, `LedgerLockRuleTests`, `Arch.A_delete_takes_class_0_the_account_book_and_every_account_before_it_removes`, `Rem.The_clears_cover_live_pending_and_expired_rows_and_change_no_version_or_last_editor` | Architecture, Integration |
| G3 M460-02 (c) | `DELETE` on four tables only, 42501 elsewhere, exact grants | `LedgerRoleIntegrationTests` | Integration |
| G3 M460-03 (a) | Limit matrices, 20 rounds, 0 5xx, 0 `40P01` | `Par` (creates, moves with creates, delete races), `Arch.Every_category_write_takes_the_category_book_before_it_reads_counts_saves_or_appends` | Integration, Architecture |
| G3 M460-03 (b) | Rename and move each against 16 assignments | `Par.A_rename_and_assignments_at_the_same_time`, `Par.A_move_and_an_assignment_at_the_same_time` | Integration |
| G3 M460-03 (c) | 23505 to `category_name_in_use`; 23503 to `category_unavailable` | `Api.A_category_name_never_leaves_the_ledger_content`, `Rem.A_foreign_key_violation_on_the_choice_reads_as_category_unavailable` | Integration |
| G3 M460-04 | Per-scalar checks, separators, reserved keys, 400 before any query | `Dom`, `Api.The_name_is_checked_on_the_server_at_both_levels`, `Api.A_malformed_choice_is_refused_as_invalid`, `Api.A_balance_adjustment_carries_no_category`, `Key.No_accepted_name_is_stored_under_a_reserved_key` (F-1, fixed) | Unit, Integration |
| G3 M460-05 (a) | `[Sensitive]` on names and keys | `LedgerPersonalDataTests.Every_category_and_subcategory_name_member_is_Sensitive` | Architecture |
| G3 M460-05 (b) | NFR-104 canary with the 16-way race and a forced check violation | `Api.A_category_name_never_leaves_the_ledger_content` | Integration |
| G3 M460-05 (c) | Seven actions, codes 1 to 21, one record per success, none per refusal | `AuditWriterTests`, `AuditModelAndRegistrationTests`, `AuditModuleBoundaryTests`, `Rem.Each_successful_category_write_leaves_one_audit_record_with_the_entry_id_and_a_refusal_leaves_none` | Unit, Integration |
| G2 R-460-1 | Bulk sites | `BulkStatementCallSiteRuleTests.The_Ledger_module_has_exactly_the_listed_ExecuteUpdate_and_ExecuteDelete_sites` | Architecture |
| G2 R-460-2 | Lock discipline and uuid order | `LedgerLockRuleTests`, `Arch` | Architecture |
| G2 R-460-3 | Explicit transaction list | `ExplicitTransactionRule` tests (existing list, G4 fix-up) | Architecture |
| G2 R-460-4 | Model, keys, indexes, computed column | `LedgerModelTests`, `AccountCascadeRuleTests` | Unit, Architecture |
| G2 R-460-5 | Public surface, 35 codes | `LedgerOpeningDateRulesTests`, `LedgerModuleBoundaryTests` | Architecture |
| G2 R-460-6 | 25 endpoints and their metadata | `EntitlementMarkerTests` | Unit |
| G2 R-460-7 | No cross-tenant, no hosted service, no implementation reference | `LedgerModuleBoundaryTests` | Architecture |
| G2 R-460-8 | Role privileges | `LedgerRoleIntegrationTests` | Integration |
| G2 R-460-9 | Audit checks and family scan | `AuditModelAndRegistrationTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` | Unit, Architecture |
| G2 R-460-10 | Contract and SPA lock | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` | Contract |
| G2 R-460-11 | The limits are two constants read in one place | `Arch.CategoryLimits_holds_exactly_five_categories_and_five_sub_categories`, `Arch.Only_CategoryLimitCheck_reads_the_limits_and_no_category_code_reads_a_feature_key` | Architecture |
| G2 R-460-12 | Name key parity and refusals | `Key.The_server_key_equals_the_stored_name_key_over_the_corpus` (green after the F-1 fix), `Dom` | Integration, Unit |
| G2 R-460-13 | Personal data and log parameters | `LedgerPersonalDataTests`, `PersonalDataLogRuleTests` | Architecture |
| G2 R-460-14 | Request members | `LedgerModuleBoundaryTests.No_request_carries_an_identity_a_limit_or_a_count_and_only_the_transaction_writes_carry_the_choice` (see note N-2) | Architecture |
| G2 R-460-15 | Person id readers | out of S1, issue #463 | |
| G2 "beyond the rules" | An undo, an expired row, a deleted choice on save, the fault matrix | covered by the rows of Stories 3 and 5 above | Integration |
| ADR 0001, 0005 | Tenant-scoped entities and filter; module boundaries; isolation | `Decisya.ArchitectureTests` tenancy and boundary rules, `LedgerModuleBoundaryTests`, `LedgerModelTests`, the two-space rows above | Architecture, Unit, Integration |
| ADR 0008 | Every endpoint gated; 403 without the capability | `EntitlementMarkerTests`, `Api.A_space_without_the_key_is_refused` | Unit, Integration |
| ADR 0013 (amendment 1) | Same-transaction audit, family rule, grants | `AuditActionFamilyScanTests`, `AuditGrantsIntegrationTests`, `Rem.A_failed_delete_leaves_everything_as_it_was` | Architecture, Integration |
| ADR 0027, 0028 | Money on the wire; person id rules (no change in S1) | `LedgerOpenApiContractTests`, the existing person id rules | Contract, Architecture |

## The stale edit after a category delete

A transaction is being edited, and its category or sub-category is deleted before the save. The save gets **409 `ledger.category_unavailable`**, not `transaction_changed`: a delete bumps no version (A5), so the version check passes and the choice check refuses. This matches G1 Story 3 "A choice deleted while the form is open". If someone also edited the transaction in between, `transaction_changed` wins, because the version is checked first.

## Findings

- **F-1 (Low, Fixed): `CategoryName.Key` differed from `name_key` for U+0130 (capital I with dot).** .NET invariant lowercasing keeps U+0130; Postgres `lower` under `pg_c_utf8` maps it to `i`. The first Ledger run confirmed it with exactly three failures: in the corpus only U+0130 differed, and `"UNCATEGOR\u0130ZED"` and `"Uncategor\u0130sed"` were stored as `uncategorized` and `uncategorised`. backend-dev fixed `Domain/CategoryName`: the key is `Normalize(FormC).ToLowerInvariant().Replace('\u0130', 'i')`, and the reserved check compares that key. Re-run: build 0/0, fast lane 3569/3569, Ledger Integration 364/364.
- **F-2 (Low, note): a create or edit that races a move can answer with the old category.** The handlers return the requested `categoryId`; a move can commit between the choice check and the row write, so the response pairs the old category with the moved sub-category. The stored row and every later read are right. G2's "either commits before the move or reads after it" misses this third order. No test asserts the response in the race.
- **N-1:** M460-01 (a) lists `category_name_invalid` among the cases that give 404 for a foreign id. The code refuses an invalid name before any query (M460-04 (d)), so foreign and unknown ids both get the same 400. No information leaks; the test asserts the two answers are identical.
- **N-2:** R-460-14 says only the two transaction requests carry `CategoryId`; G2's own contract gives `MoveSubcategoryRequest` a `CategoryId` (the target). The test allows it.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #460 -->
