# Traceability: issue #477, list and filter own transactions (EP-07)

Requirements: [docs/requirements/477-ep-07-transaction-list.md](../requirements/477-ep-07-transaction-list.md)

Gate G5, 2026-12-30. **PASS-WITH-NOTES:** every scenario and required test maps to a test or is `manual` with a reason.
The verdict holds only when the tests under "Not yet run" are green.

## Not yet run

G5 ran nothing. These are later than the orchestrator's runs in the manifest's G4 evidence, or did not compile then:

| Tests | Lane |
| --- | --- |
| API `A_change_between_pages_repeats_and_drops_no_line_that_kept_its_position`, `Search_and_write_times_on_10000_transactions_are_reported` (and the whole Api test project, rebuilt after the CA1859 fix) | Integration |
| `LedgerSearchRuleTests` | Architecture |
| `LedgerPersonalDataTests.The_payee_search_members_are_Sensitive`, `No_LedgerLog_or_LedgerTelemetry_member_takes_a_search_or_one_of_its_values` | Architecture |
| `LedgerTransactionSearchMigrationTests` | Integration |
| E2E `applying filters or changing the page size starts again from the first page`, `a failed accounts read shows the failed page: no line, count or filter form` (frontend-dev) | E2E (stubbed) |

## Manual checks

| Id | Check | Reason | State |
| --- | --- | --- | --- |
| MAN-1 | At 320 px the stacked rows keep `table` ("Transaction list"), `row` and `cell`; the amount cell reads "Spending -35.78 EUR" (Firefox, Accessibility tab) | A real browser's accessibility tree; G2's stop point on the restored roles | Done by Marco, 2026-12-30 (G4 evidence) |
| MAN-2 | Firefox axe path for `.filter-form` in the states filtered, no match and date range error: the page without the form is audited in full, the form without the six rules of `FIREFOX_UNDO_PANEL_CRASH_RULES` | The full scan crashes the Firefox page; Chromium keeps the full audit of the three states | Approved by Marco, 2026-12-30; temporary, tracked on #243 |
| MAN-3 | Visible focus on every filter, "Apply filters", "Clear filters", "Lines per page", the account links and "Show more"; "Show more" is reached by Tab and works with Enter and Space | No automated check of visible focus; the Tab-order test stops at the first account link | **To be confirmed by Marco by hand** |
| MAN-4 | "Clear filters" puts every control back to "All" or empty (account, payee, category, sub-category, From, To) | The E2E asserts the payee control and the `{}` body only; `src/**` is outside the test-engineer lane | **To be confirmed by Marco by hand** |
| MAN-5 | `deploy/sql/ledger/20261230130046_AddTransactionSearch.sql` matches the migration `AddTransactionSearch` | No .NET or `deploy/tests` test reads the script | G5 read both: same column and expression, same index columns and filter, one history row. G6 confirms |

## Notes

1. "The account's name leads to its page": the stubbed test asserts the link's address and the journey asserts that the
   link shows; neither follows it.
2. "Errors are tied to their field": `aria-invalid` is asserted on "To" only; for the payee, focus and the linked message.
3. R-477-6, "`transaction_search` is in the bounded operation set": no test pins the set itself; the canary run asserts
   the operation value on the metric or span.
4. NFR-108 and NFR-100 are **reported, not asserted**: `nfr.md` makes both informational until a CI baseline exists, and a
   time limit on a shared Docker host would be flaky. The p95 values go to the test output (*Test Explorer* test detail in
   VS 2026, or the CI TRX). None has been measured yet.
5. S477-02 and S477-03 go to the phase backlog (#243) at G7 and need no test.

## Files

| Short | File | Lane |
| --- | --- | --- |
| API | `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.Search.cs` | Integration |
| EM | `tests/Decisya.Api.Tests/Authentication/EntitlementMarkerTests.cs` | Unit/host |
| BFF | `tests/Decisya.Bff.Tests/LedgerApiAntiforgeryTests.cs` | Integration |
| SR | `tests/Decisya.ArchitectureTests/LedgerSearchRuleTests.cs` | Architecture |
| PD | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerPersonalDataTests.cs` | Architecture |
| KEY | `tests/Modules/Decisya.Modules.Ledger.Tests/CategoryNameKeyParityTests.cs` | Integration |
| MIG | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerTransactionSearchMigrationTests.cs` | Integration |
| LM | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerModelTests.cs` | Unit |
| SL | `src/Decisya.Web/e2e/transaction-list.spec.ts` | E2E (stubbed) |
| AXE | `src/Decisya.Web/e2e/axe.spec.ts`, one test per row of `e2e/audited-pages.ts` | E2E (axe) |
| JRN | `src/Decisya.Web/e2e/transactions-journey.spec.ts`, step "the space list" | E2E (real stack) |
| WS | `src/Decisya.Web/src/api/ledger-search.test.ts` | Unit |
| CON | `src/Decisya.Web/src/api/ledger-contract.test.ts` | Contract (Vitest) |
| BND | `src/Decisya.Web/src/transaction-list/transaction-list-boundary.test.ts` | Unit (source rule) |
| FM | `src/Decisya.Web/src/transaction-list/filter-model.test.ts` | Unit |
| LSM | `src/Decisya.Web/src/transaction-list/list-model.test.ts` | Unit |
| TCM | `src/Decisya.Web/src/transactions/category-model.test.ts` | Unit |
| AP | `src/Decisya.Web/src/audited-pages.test.ts` | Unit |

## Traceability

### Story 1: see the space's transactions across accounts

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | The list spans the accounts, newest first | API `The_list_spans_the_accounts_newest_first`; SL `the table has its name, its headers and each line’s amount with direction and currency` | Integration, E2E |
| 1 | Equal dates keep one order | API `Equal_dates_keep_one_order` | Integration |
| 1 | An owner and a member see the same list | API `Two_tenants_every_filter` (every filter, items and count) | Integration |
| 1 | Page sizes (default, 10, 100) | API `Show_more_reaches_every_transaction_once` (10, 50, 100; 120 lines), `The_list_spans_the_accounts_newest_first` (default is 50); SL `show more reaches every line, ...`, `applying filters or changing the page size ...` | Integration, E2E |
| 1 | Show more reaches every transaction once | API `Show_more_reaches_every_transaction_once`, `A_change_between_pages_repeats_and_drops_no_line_that_kept_its_position`; SL `show more reaches every line, keeps the applied filters and focuses the first new one` (end message); LSM `appends in order, skips an id already shown and takes the newest count` | Integration, E2E, Unit |
| 1 | A page size or cursor that is not allowed is refused | API `A_bad_body_is_refused` (group `paging`) | Integration |
| 1 | A deleted transaction is neither listed nor counted | API `The_read_changes_nothing`, `Two_tenants_every_filter` (one deleted line per space) | Integration |
| 1 | A balance adjustment is listed | API `Two_tenants_every_filter`; SL `the table has its name, ...` ("Balance adjustment", no category) | Integration, E2E |
| 1 | A space with no transaction | SL `no transaction yet, and no match`; AXE `transaction list, empty` | E2E |
| 1 | The account's name leads to its page | SL `the account name leads to its page`, `the table has its name, ...` (no add, edit, delete or set-balance control); JRN `space-list-two-accounts` (note 1) | E2E |
| 1 | A failed read says so and shows nothing as current (403, 429, 500, no answer) | SL `a read that answers <403, 429, 500, no answer> shows a fixed message and no line or count`, `a failed accounts read shows the failed page: ...`; AXE `transaction list, failed` | E2E |
| 1 | A failed "Show more" keeps what is shown | SL `a failed show more keeps the lines and can be tried again` | E2E |
| 1 | Category names cannot be read | SL `without category names the lines say so and the other filters work`; AXE `transaction list, categories unavailable` | E2E |
| 1 | The entitlement is missing | SL `without the entitlement the denial page shows and no ledger request is sent`; API `The_entitlement_is_missing`; AXE `transaction list, denied` | E2E, Integration |
| 1 | Text is shown as text | SL `member text is shown as text, and a line of an unknown account has no link`; BND R-W56 | E2E, Unit |

### Story 2: filter by account, category and date range, with the number of results

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 2 | One filter at a time (account, category, sub-category, Uncategorised, from, to, one day) | API `Two_tenants_every_filter` | Integration |
| 2 | Filters combine | API `Two_tenants_every_filter` ("account, category and dates", "all combined") | Integration |
| 2 | The count is of all results, not of the lines shown | SL `show more reaches every line, ...` (75); API `Show_more_reaches_every_transaction_once` | E2E, Integration |
| 2 | One result | SL `no transaction yet, and no match` ("1 transaction"); LSM `counts in words` | E2E, Unit |
| 2 | No match | SL `no transaction yet, and no match` | E2E |
| 2 | From after To | SL `a refused date range or payee sends nothing, ...`, `the server’s refusal of a range is shown on "To"`; FM `refuses "To" before "From" on "To"`; API `A_bad_body_is_refused` ("From after To") | E2E, Unit, Integration |
| 2 | Applying starts again from the first page | SL `applying filters or changing the page size starts again from the first page` | E2E |
| 2 | Show more uses the applied filters | SL `show more reaches every line, keeps the applied filters ...` | E2E |
| 2 | Clearing | SL `no transaction yet, and no match`; every control: **manual** MAN-4 | E2E, Manual |
| 2 | Sub-category follows category | FM `offers only "All sub-categories" for ...`, `offers the chosen category’s sub-categories and resets the choice with the category` | Unit |
| 2 | A chosen filter no longer exists | SL `a chosen filter that is gone is said, read again and reset`; FM `resets what is gone`; API `Another_spaces_id_is_like_a_missing_one` (deleted ids answer 404) | E2E, Unit, Integration |

### Story 3: filter by payee

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 3 | Part of the name, ignoring case | API `Part_of_the_name_ignoring_case_and_Unicode_form_with_every_character_taken_literally`; JRN `space-list-filtered` | Integration, E2E |
| 3 | Unicode form is ignored | the same API test; KEY `The_payee_filter_key_equals_the_stored_payee_name_key_over_the_corpus` | Integration |
| 3 | Surrounding spaces and an empty filter | the same API test; FM `gives no filter for an empty draft and for a blank payee`, `trims the payee and keeps every other value as chosen` | Integration, Unit |
| 3 | Characters are taken literally | the same API test (`%`, `_`, `\`); API `The_search_is_one_statement_with_bound_parameters_and_a_literal_payee_match` | Integration |
| 3 | Too long | API `A_bad_body_is_refused` (group `payee`, 81 characters); SL `a refused date range or payee sends nothing, ...`; FM `counts the payee in characters after trimming: 80 pass, 81 do not` | Integration, E2E, Unit |
| 3 | It combines with the others | API `Two_tenants_every_filter` ("all combined") | Integration |

### Story 4: filter values stay private

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 4 | Values travel in the body only | SL `every search is a POST to the bare path with the set members only, and nothing is kept`; BND R-W53; WS `puts every set member in the body and nothing in the path`; JRN `space-list-filtered` (header, no query string, body) | E2E, Unit |
| 4 | The API reads no filter from the query string | API `The_API_reads_no_filter_from_the_query_string`; SR `The_search_endpoint_and_its_input_read_no_query_string_route_value_or_header` | Integration, Architecture |
| 4 | Canary values leave no trace | API `Canary_values_leave_no_trace` | Integration |
| 4 | A bad body is refused | API `A_bad_body_is_refused` (groups `body`, `payee`, `paging`), `A_search_body_over_4_KiB_with_no_Content_Length_is_refused` | Integration |
| 4 | The read changes nothing | API `The_read_changes_nothing`; antiforgery: BFF `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (search row) | Integration |
| 4 | Reload clears the filters | SL `every search is a POST ..., and nothing is kept` (reload, `{}`) | E2E |

### Story 5: only my space

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 5 | Two tenants, every filter (8 rows) | API `Two_tenants_every_filter` | Integration |
| 5 | Another space's id is like a missing one (account, category, sub-category) | API `Another_spaces_id_is_like_a_missing_one` | Integration |
| 5 | A foreign cursor shows nothing foreign | API `A_foreign_cursor_shows_nothing_foreign` | Integration |
| 5 | No tenant, no rows | API `No_tenant_no_rows` | Integration |

### Story 6: keyboard and screen reader

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 6 | The list is a table with headers | SL `the table has its name, ...`; BND `has the five column headers with their scope and the roles of a table` | E2E, Unit |
| 6 | Every amount is read with its currency | SL `the table has its name, ...`; BND `writes the direction word and the amount with its code in one text`; MAN-1 | E2E, Unit, Manual |
| 6 | Filters by keyboard alone | SL `the filters and the list are reached by Tab in the order of the page` (order, labels), `a refused date range or payee ...` (Enter applies); visible focus and "Show more": **manual** MAN-3 | E2E, Manual |
| 6 | The result is announced once | SL `no transaction yet, and no match` (no match, focus stays), `show more reaches every line, ...` (count); LSM `announces the count, or why there is none` | E2E, Unit |
| 6 | Show more keeps the place | SL `show more reaches every line, ... focuses the first new one`; LSM `announces the number added, and the end` | E2E, Unit |
| 6 | Errors are tied to their field | SL `a refused date range or payee ... focuses the field`, `the server’s refusal of a range is shown on "To"` (note 2) | E2E |
| 6 | Zero axe violations: empty, lines, failed, categories unavailable, denied | AXE `transaction list, <state>` (Firefox and Chromium, full audit) | E2E |
| 6 | Zero axe violations: filtered, no match, date range error | AXE `transaction list, <state>` (Chromium full audit; Firefox path MAN-2) | E2E, Manual |
| 6 | Narrow screens | SL `at 320 px: no sideways scroll, a header for each value, targets of 24 px and no axe violation`; MAN-1 | E2E, Manual |

### Non-functional requirements

| Item | Test(s) or reason | Lane |
| --- | --- | --- |
| NFR-107 | API `Canary_values_leave_no_trace`, `The_search_is_one_statement_...`, `The_API_reads_no_filter_from_the_query_string`; SL `every search is a POST ...`; BND R-W53 | Integration, E2E, Unit |
| NFR-108 | API `Search_and_write_times_on_10000_transactions_are_reported` (first page, unfiltered and every filter; reported, note 4) | Integration |
| NFR-100 (again, for the extra index) | the same test (add, edit, delete; reported, note 4) | Integration |

### Required tests (G3)

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 M477-01 a | Two tenants, identical data, every filter; count equals the items over all pages | API `Two_tenants_every_filter`, `Show_more_reaches_every_transaction_once` | Integration |
| G3 M477-01 b | One 404 for unknown, deleted, foreign and moved ids, with and without a cursor; mixed own and foreign; own id with no row is 200 | API `Another_spaces_id_is_like_a_missing_one` | Integration |
| G3 M477-01 c | Foreign cursor | API `A_foreign_cursor_shows_nothing_foreign` | Integration |
| G3 M477-01 d | Gates refuse before any query; owner and member equal; R-477-3, R-477-5 | API `No_tenant_no_rows`, `The_entitlement_is_missing`, `Two_tenants_every_filter`; rows R-477-3 and R-477-5 | Integration |
| G3 M477-02 a | Canary run: success, each 400 code, 404, 403 | API `Canary_values_leave_no_trace` | Integration |
| G3 M477-02 b | Parameters only, in the page statement and each existence check | API `The_search_is_one_statement_with_bound_parameters_and_a_literal_payee_match` | Integration |
| G3 M477-02 c | Query, route and header ignored (R-477-2) | API `The_API_reads_no_filter_from_the_query_string`; SR (row R-477-2) | Integration, Architecture |
| G3 M477-02 d | Answer content; R-477-4, R-477-6; exposure sweep | API (every `SrchAsync` asserts the exact member names); `PersonIdExposureTests` (both sweeps include the search); rows R-477-4, R-477-6 | Integration, Unit |
| G3 M477-02 e | Browser: R-W53, request and storage inspection, reload, S477-01 | BND (R-W53); SL `every search is a POST ..., and nothing is kept` | Unit, E2E |
| G3 M477-03 a | Every body refusal, no echo, no write, no 500 | API `A_bad_body_is_refused`, `A_search_body_over_4_KiB_with_no_Content_Length_is_refused` | Integration |
| G3 M477-03 b | Surrogates, noncharacters, control, 81 scalars refused; 80 astral accepted | API `A_bad_body_is_refused` (group `payee`), `Part_of_the_name_...` (astral) | Integration |
| G3 M477-03 c | Literal match in SQL and behaviour; fold parity | API `The_search_is_one_statement_...`, `Part_of_the_name_...`; KEY (payee case) | Integration |
| G3 M477-03 d | Cursor and page size cases | API `A_bad_body_is_refused` (group `paging`) | Integration |
| G3 M477-04 a | Read only (R-477-1, three red fixtures, 25 types); expired deletion stays | SR (rows R-477-1); API `The_read_changes_nothing` | Architecture, Integration |
| G3 M477-04 b | Antiforgery; header required in OpenAPI | BFF (search row); `LedgerOpenApiContractTests` with `ledger.json` (`"required": true`); CON `has exactly a post at the constant path, ...` | Integration, Contract |
| G3 M477-04 c | `no-store` on 200, 400, 403, 404 | API `SrchAsync` (200), `A_bad_body_is_refused`, `No_tenant_no_rows`, `Another_spaces_id_is_like_a_missing_one` | Integration |
| G3 M477-04 d | Model, grants before and after and after a re-run, generated column not writable | LM and MIG (row R-477-8); API `The_read_changes_nothing` (`428C9`); script: **manual** MAN-5 | Integration, Unit, Manual |
| G3 S477-01 (fix-now) | Every input has `autoComplete="off"` | BND `gives every input autoComplete off (S477-01)` | Unit |

### Required tests (G2)

| Required by | Test(s) | Lane |
| --- | --- | --- |
| R-477-1 | SR `The_search_query_writes_nothing_and_bypasses_no_filter`, `The_search_query_takes_the_context_the_tenant_and_a_logger_and_nothing_else`, `The_explicit_transaction_list_stays_at_25_types_without_the_search`, `Red_a_search_query_that_writes_audits_or_bypasses_the_filter_is_reported` (save, audit, ignore-filters, add) | Architecture |
| R-477-2 | SR `The_search_endpoint_and_its_input_read_no_query_string_route_value_or_header`, `The_search_delegate_binds_no_query_route_or_header_parameter`, `Red_a_delegate_reading_the_query_string_is_reported` | Architecture |
| R-477-3 | EM `The_ledger_operations_are_exactly_these_thirty_two_...`, `Every_ledger_account_write_carries_the_owner_policy_...` | Unit/host |
| R-477-4 | `LedgerOpeningDateRulesTests.The_contracts_export_..._search_types_and_thirty_nine_codes`, `..._exported_types_of_the_module_are_still_exactly_three`; `LedgerModuleBoundaryTests.No_request_carries_an_identity_a_limit_or_a_count_...`; `LedgerKindContractRuleTests` | Unit |
| R-477-5 | `LedgerActorReaderRuleTests.ICurrentCaller_PersonId_is_read_in_the_Ledger_by_exactly_the_seven_pinned_types`; SR `The_search_query_takes_...` | Architecture |
| R-477-6 | PD `The_payee_search_members_are_Sensitive`, `No_LedgerLog_or_LedgerTelemetry_member_takes_a_search_or_one_of_its_values`; `PersonalDataLogRuleTests.R7_today_src_has_zero_findings_...`; API `Canary_values_leave_no_trace` (note 3) | Architecture, Integration |
| R-477-7 | SR `Only_TextKey_normalises_or_lowercases_a_string_in_the_Ledger`, `Category_names_and_the_payee_filter_fold_through_TextKey`; KEY (both corpus tests) | Architecture, Integration |
| R-477-8 | LM `The_named_keys_indexes_and_checks_exist`, `Every_index_and_every_alternate_key_starts_with_tenant_id`, `The_last_Ledger_migration_is_AddTransactionSearch`, `The_migration_snapshot_matches_the_model_with_no_pending_changes`; `LedgerSchemaIntegrationTests`; MIG `The_migration_keys_existing_payees_and_leaves_every_grant_of_the_ledger_role_as_it_was`; `LedgerRoleIntegrationTests` | Unit, Integration |
| R-477-9 | `LedgerOpenApiContractTests.The_generated_ledger_document_deep_equals_the_committed_openapi_ledger_json`; `SpaLedgerClientLockTests.The_lock_file_holds_the_sha256_of_the_committed_ledger_document` | Contract |
| R-477-10 | `HealthEndpointTests` (both endpoint sets); `PersonIdExposureTests` (both sweeps); BFF (search row) | Integration |
| R-W53 | BND `R-W53: the filters go in a request body and are kept nowhere` | Unit |
| R-W54 | WS `searchTransactions`, `parseTransactionSearchPage`; CON `ledger.json and the transaction search (#477)` | Unit, Contract |
| R-W55 | FM; LSM; TCM `reads a line of the space list the same way (#477, R-W55)` | Unit |
| R-W56 | BND `R-W56: the table holds text` | Unit |
| R-W47 (ext.) | AP `the audited list covers the space’s transaction list in every state (#477, R-W47)`; AXE; SL 320 px test (`-lines` at 320) | Unit, E2E |
| G2 N2 (accounts read fails; unknown account) | SL `a failed accounts read shows the failed page: ...`, `member text is shown as text, and a line of an unknown account has no link` | E2E |

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #477 -->
