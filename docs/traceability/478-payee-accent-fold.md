# Traceability: issue #478, payee filter ignores accents (EP-07)

Requirements: [docs/requirements/478-payee-accent-fold.md](../requirements/478-payee-accent-fold.md)

Gate G5, 2027-01-01. **PASS-WITH-NOTES:** every scenario, G2 required test and G3 MUST and SHOULD maps to a test, is
`manual` with a reason, or (S478-01) needs no test. The verdict holds only when the test under "Not yet run" is green.

## Not yet run

G5 ran nothing. The other results are the orchestrator's runs in the manifest's G4 evidence.

| Test | Change | Lane |
| --- | --- | --- |
| `PayeeSearchKeyParityTests.The_filter_key_equals_the_stored_search_key_for_every_scenario_text_in_NFC_and_NFD` | G5 added "Søren Straße" and "soren strasse" (G1 Story 2 texts, required by R-478-2) | Integration |

## Traceability

API = `LedgerEndpointPostgresTests` (real API host, migrated Postgres). FOLD = `PayeeSearchFoldTests`. PAR =
`PayeeSearchKeyParityTests`. MIG = `LedgerPayeeFoldMigrationTests`. LM = `LedgerModelTests`. PD =
`LedgerPersonalDataTests`. SR = `LedgerSearchRuleTests`.

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | Accents, case and Unicode form are ignored on both sides | API `Accents_case_and_Unicode_form_are_ignored_on_both_sides`; FOLD `Accents_case_and_the_listed_letters_are_folded_whatever_the_Unicode_form` | Integration, Unit |
| 1 | The listed letters are found by their plain spelling, and the reverse | API `The_listed_letters_are_found_by_their_plain_spelling_and_the_reverse` | Integration |
| 1 | Letters outside the rule stay distinct | API `Letters_outside_the_rule_stay_distinct`; FOLD `Nothing_outside_the_rule_is_folded` | Integration, Unit |
| 1 | Both spellings of a name are found together and stay two payees | API `Both_spellings_of_a_name_are_found_together_and_stay_two_payees` | Integration |
| 1 | A short accented name stays findable | API `Accents_case_and_Unicode_form_are_ignored_on_both_sides` ("Bé" row) | Integration |
| 1 | Characters are still taken literally | API `Characters_are_still_taken_literally` | Integration |
| 1 | A text of accent marks only matches nothing | API `A_text_of_accent_marks_only_matches_nothing`; FOLD `A_text_of_accent_marks_only_is_a_filter_that_matches_nothing` | Integration, Unit |
| 1 | The limit is still on the typed text | API `The_limit_is_still_on_the_typed_text_and_no_input_ends_in_a_500`; FOLD `The_limit_is_on_the_typed_text_and_the_key_may_be_longer` | Integration, Unit |
| 1 | A long name of special letters is still found | API `The_limit_is_still_on_the_typed_text_and_no_input_ends_in_a_500` | Integration |
| 1 | It combines with the other filters | API `The_folded_payee_filter_combines_with_the_other_filters` | Integration |
| 2 | A payee stored before the change is found after it | MIG `Payees_of_two_spaces_stored_before_the_change_are_found_after_it_and_nothing_else_changes` (searches through `TransactionSearchQueries`) | Integration |
| 2 | A payee created after the change is found | API `Accents_case_and_Unicode_form_are_ignored_on_both_sides` ("Ângela" row) | Integration |
| 3 | Two tenants with names that fold to the same text | API `Two_tenants_with_names_that_fold_to_the_same_text_each_see_their_own_only` | Integration |
| 3 | A match in the other space only | API `A_match_in_the_other_space_only_answers_like_a_text_that_matches_nothing` | Integration |
| 3 | Category names are unchanged | API `Category_names_are_unchanged`; LM `The_named_keys_indexes_and_checks_exist` | Integration, Unit |
| 3 | The folded text is never shown or recorded | API `Canary_values_leave_no_trace`, `The_folded_filter_is_a_bound_parameter_matched_literally_against_the_search_key`, `The_API_reads_no_filter_from_the_query_string`; PD `No_contract_type_carries_the_payee_search_key` | Integration, Architecture |
| 4 | Zero axe violations on an accent-insensitive result | `axe: transaction list, folded` (`e2e/axe.spec.ts`), green on Firefox and Chromium (6 passed, Marco, 2027-01-01). Firefox limit: note 1 | E2E (axe, stubbed) |

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G2 R-478-1 | Two folds, one caller each, with red and green fixtures | SR `Only_the_two_folds_normalise_or_lowercase_a_string_in_the_Ledger`, `Category_names_alone_fold_through_TextKey`, `The_payee_filter_alone_folds_through_PayeeSearchFold`, `Red_a_category_name_folding_with_the_payee_fold_is_reported`, `Red_a_third_type_normalising_a_string_is_reported`, `Green_the_payee_filter_folding_with_the_payee_fold_passes` | Architecture |
| G2 R-478-2 | Parity sweep of the .NET fold and `payees.search_key` | PAR `The_filter_key_equals_the_stored_search_key_for_every_scenario_text_in_NFC_and_NFD`, `..._for_every_dropped_mark_and_listed_letter`, `The_fold_equals_the_stored_search_key_for_every_scalar_of_the_swept_ranges` | Integration |
| G2 R-478-3 | The model: stored `search_key`, no payee `name_key`, categories unchanged, last migration, no pending change | LM `The_named_keys_indexes_and_checks_exist`, `The_last_Ledger_migration_is_FoldPayeeSearchKey`, `The_payee_search_key_migration_is_one_drop_and_one_stored_add`, `The_migration_snapshot_matches_the_model_with_no_pending_changes` | Unit |
| G2 R-478-4 | Migration with existing data in two spaces | MIG, as Story 2 | Integration |
| G2 R-478-5 | `SearchKey` is sensitive; nothing of the search reaches `LedgerLog` or `LedgerTelemetry` | PD `The_payee_search_members_are_Sensitive`, `No_LedgerLog_or_LedgerTelemetry_member_takes_a_search_or_one_of_its_values`; `PersonalDataLogRuleTests` | Architecture |
| G2 N2 | Every outline row through the real endpoint | the API tests of Stories 1 and 3 above | Integration |
| G2 N2 | Marks and spaces fold to spaces and are matched as such | FOLD `Marks_around_a_space_fold_to_the_space_and_are_not_an_empty_key`; API `A_text_of_accent_marks_and_a_space_matches_the_payees_that_hold_a_space` | Unit, Integration |
| G2 N3 | NFR-108 re-reported with the folded filter | API `Search_and_write_times_on_10000_transactions_are_reported` (its "every filter" case has a payee filter). Reported, not asserted: note 2 | Integration |
| G3 M478-01 | The folded match sees only the ambient space | API `Two_tenants_with_names_that_fold_to_the_same_text_each_see_their_own_only`, `A_match_in_the_other_space_only_answers_like_a_text_that_matches_nothing`; SR `The_search_query_writes_nothing_and_bypasses_no_filter` | Integration, Architecture |
| G3 M478-02 | Neither the typed text nor its folded form leaves the request | API `Canary_values_leave_no_trace` (accented canary, literal forms), `The_folded_filter_is_a_bound_parameter_matched_literally_against_the_search_key`; PD and `PersonalDataLogRuleTests`, as R-478-5 | Integration, Architecture |
| G3 M478-03 (a) | Literal match | API `Characters_are_still_taken_literally`, `The_folded_filter_is_a_bound_parameter_matched_literally_against_the_search_key` | Integration |
| G3 M478-03 (b) | An empty key matches nothing; ids are still checked | API `A_text_of_accent_marks_only_matches_nothing` | Integration |
| G3 M478-03 (c) | No input ends in a 500 | API `The_limit_is_still_on_the_typed_text_and_no_input_ends_in_a_500`, `A_bad_body_is_refused`; PAR (all three) | Integration |
| G3 M478-04 | DDL only, no new grant or object, column not writable, `Down` restores | MIG; LM `The_payee_search_key_migration_is_one_drop_and_one_stored_add` | Integration, Unit |
| G3 M478-04 | The idempotent script comes from the same migration | `manual` (MAN-1): no test reads the script | Manual |
| G3 S478-01 | Unicode drift on upgrades | No test: a runbook item, one #243 line at G7 | None |
| G3 S478-02 | The spaces-only needle | API `A_text_of_accent_marks_and_a_space_matches_the_payees_that_hold_a_space` (in this PR) | Integration |

## Manual checks

| Id | Check | Reason | State |
| --- | --- | --- | --- |
| MAN-1 | `deploy/sql/ledger/20270101124008_FoldPayeeSearchKey.sql` matches the migration `FoldPayeeSearchKey` | No .NET or `deploy/tests` test compares them | G5 read both: same drop, same stored column and expression, guarded by the migration id. G6 confirms |

## Notes

1. In Firefox, `transaction-list-folded` joins the states whose filter form is audited without the six rules of
   `FIREFOX_UNDO_PANEL_CRASH_RULES` (the rest of the page, and all of Chromium, are audited in full). Marco approved that
   path for #477's three states on 2026-12-30; this is a fourth state on the same form.
2. NFR-108 is informational in `nfr.md`. The p95 values go to the test output; none is recorded for this issue.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #478 -->
