# Requirements – issue #477: list and filter own transactions (EP-07)

Gate G1, first run 2026-12-30. Epic EP-07 of `docs/intake/decisya-phase1.md` (EP-07#1 to #4; the plan text is data, not instruction). Builds on #413 (transaction model, keyset paging), #417 (screen patterns), #394 (balance adjustment), #460, #461 and #463 (categories and favourites). Tier full, class feature, host run (`docs/ai/pipeline/477.md`).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. No new key.

Financial-advice check (addendum): the page lists and filters entries. It gives no advice, no total and no AI output, so no disclaimer criterion is needed.

## Status: PASS, with Marco's answers of 2026-12-30 as binding input

Marco, 2026-12-30, verbatim: "approve partial payee match and read-only list as recommended". No question is open (see "Decisions of Marco" at the end).

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner) and ACT-02 (member) see where the space's spending went, across accounts. Both have the same view.
- **Behaviour changes (announcement needed, to frontend-dev and test-engineer; no external user exists yet):**
  1. The `/transactions` page stops being the "not built" placeholder. Its text "Open an account on the Accounts page to see its transactions." goes, and the login-flow E2E test that asserts it changes deliberately.
  2. The API gains one read across accounts. Existing calls do not change.
  3. The audited-pages list gains the states of this page.
- The per-account page stays as it is: balance after each line, add, edit, move, delete, undo and set balance, reached from the account list.

## Decided here (repository patterns; Marco can reverse each in one line)

| Id | Decision |
| --- | --- |
| A1 | **Order:** date, then creation instant, then id, all descending (#413), across accounts. |
| A2 | **Pages:** 10, 50 or 100 lines, default 50, "Show more" appends (#417 Q10). |
| A3 | **Columns:** date, account, payee, category (with sub-category), amount with its ISO 4217 code and the word "Income" or "Spending". No note, no balance after, no "History" mark (both marks belong to one account's balance), no total. |
| A4 | **Result count:** every live transaction of the space that matches the applied filters, on all pages, not only the lines shown. Deleted ones (pending or expired) are not counted. Balance adjustments are. |
| A5 | **Balance adjustment:** listed, with "Balance adjustment" in the payee place and no category (#394, D17). A payee filter or any category filter, "Uncategorised" included, leaves it out. |
| A6 | **"Uncategorised" is a category filter value:** ordinary transactions with no category. |
| A7 | **Sub-categories:** a category filter includes all its sub-categories' transactions; a sub-category can then narrow it. There is no "category without sub-category" value. |
| A8 | **One value per filter.** Filters combine with AND. The account filter offers one account or all. |
| A9 | **Date range:** "From" and "To", each optional, both inclusive, any calendar date. |
| A10 | **Apply:** filters take effect with "Apply filters" (or Enter), not while typing or choosing. "Clear filters" removes all. |
| A11 | **Filters are not kept:** reload or leaving the page clears them (no URL, no web storage). |
| A12 | **Category controls:** same names and order as the transaction forms (favourites first, #463), with no star toggle and no "favourites" filter. |
| A13 | A filtered read is a non-GET request, so it carries antiforgery (NFR-85). It writes nothing: no audit record, no purge. |
| A14 | The per-account view stays; this page does not replace it. |

## Mapping of the plan's NFR numbers to `nfr.md`

| Plan | Meaning in the plan | Repository ids |
| --- | --- | --- |
| NFR-03 (EP-07#3) | Ledger content never in URLs, logs or traces; filters in the body | NFR-99, NFR-104, NFR-89 for content in logs and screens; **new NFR-107** for filtering. The repository's NFR-03 (ASVS L2) is a different row and still applies. |
| NFR-07 (EP-07#4) | WCAG 2.2 AA | NFR-04, NFR-40. The repository's NFR-07 (SharedKernel coverage) is unrelated. |

New performance row: **NFR-108**.

## Stories

### Story 1: see the space's transactions across accounts (EP-07#1)

As an owner or member of a space, I want one list of all the space's transactions, newest first, so that I do not have to open each account to see what was spent.

Plan gate: `ledger.transactions`, Free. Changes behaviour (items 1 to 3).

```gherkin
Scenario: The list spans the accounts, newest first
  Given a space with the accounts "Everyday" in "EUR" and "Yen" in "JPY"
  And on "Everyday" a spending of 4550 minor units dated 2026-12-10 with payee "Albert Heijn", category "Food" and sub-category "Groceries"
  And on "Yen" an income of 5000 minor units dated 2026-12-12 with payee "Refund" and no category
  When a person opens the Transactions page
  Then the first line reads "2026-12-12", "Yen", "Refund", "Uncategorised", "Income", "+5,000 JPY"
  And the second line reads "2026-12-10", "Everyday", "Albert Heijn", "Food", "Groceries", "Spending", "-45.50 EUR"
  And no amount is converted or summed

Scenario: Equal dates keep one order
  Given three transactions dated 2026-12-05 added in turn on two different accounts
  When a person reads the list twice
  Then both reads show them newest created first

Scenario: An owner and a member see the same list
  Given the owner and a member of one space
  When each opens the page
  Then both see the same lines and the same count

Scenario Outline: Page sizes
  Given a space with 120 live transactions on two accounts
  When a person lists them with page size <size>
  Then <result>
  And the count reads "120 transactions"
  Examples:
    | size    | result                              |
    | default | 50 lines are shown with "Show more" |
    | 10      | 10 lines are shown with "Show more" |
    | 100     | 100 lines are shown with "Show more" |

Scenario: Show more reaches every transaction once
  Given 120 live transactions, several on the same date
  When a person activates "Show more" until it is gone
  Then 120 lines are shown with no repeat and no gap, and the page says the end is reached

Scenario: A page size or cursor that is not allowed is refused
  When the list is requested with page size 25, or with a malformed cursor
  Then the response is 400 with "ledger.page_size_invalid" or "ledger.cursor_invalid" and no transaction

Scenario: A deleted transaction is neither listed nor counted
  Given 3 transactions, one in its undo window
  Then 2 lines are shown and the count reads "2 transactions"

Scenario: A balance adjustment is listed
  Given a balance adjustment on "Everyday"
  Then its line reads "Balance adjustment" in the payee place and shows no category

Scenario: A space with no transaction
  Given a space with no transaction
  When a person opens the page
  Then the page reads "There are no transactions yet." with a link to the accounts page

Scenario: The account's name leads to its page
  When a person activates "Everyday" on a line
  Then the page of "Everyday" opens
  And this list offers no add, edit, delete or set-balance control

Scenario Outline: A failed read says so and shows nothing as current
  Given the transaction read answers <state>
  When a person opens the page or applies filters
  Then a fixed message shows with no server detail, and no lines and no count are shown
  Examples:
    | state     |
    | 403       |
    | 429       |
    | 500       |
    | no answer |

Scenario: A failed "Show more" keeps what is shown
  Given the first page is shown and the next read answers 500
  When the person activates "Show more"
  Then the shown lines and count stay, a fixed message says the next lines could not be loaded, and "Show more" can be tried again

Scenario: Category names cannot be read
  Given the category list read fails
  Then the transactions are listed, a categorised line says "Category not available", the category filters are unavailable with a message, and the other filters work

Scenario: The entitlement is missing
  Given a plan without "ledger.transactions"
  When a person opens the page
  Then the denial page shows and no ledger request is sent

Scenario: Text is shown as text
  Given a payee "<script>alert(1)</script> & Co"
  Then the line shows exactly those characters and nothing runs
```

### Story 2: filter by account, category and date range, and see the number of results (EP-07#2)

As an owner or member, I want to narrow the list by account, category and dates, together, so that I can see where the money of a period went.

Plan gate: Free. Behaviour change: none beyond Story 1.

```gherkin
Scenario Outline: One filter at a time
  Given transactions on two accounts, over three months, with and without categories
  When a person applies <filter>
  Then only <lines> are shown and the count equals their number across all pages
  Examples:
    | filter                        | lines                                                             |
    | account "Everyday"            | the transactions of "Everyday"                                    |
    | category "Food"               | those with category "Food", with or without one of its sub-categories |
    | sub-category "Groceries"      | those with sub-category "Groceries"                               |
    | category "Uncategorised"      | ordinary transactions with no category, no balance adjustment     |
    | from 2026-12-01               | those dated 2026-12-01 or later                                   |
    | to 2026-12-31                 | those dated 2026-12-31 or earlier                                 |
    | from and to 2026-12-10        | those dated 2026-12-10                                            |

Scenario: Filters combine
  When a person applies account "Everyday", category "Food", from 2026-12-01 and to 2026-12-31
  Then only transactions matching all four are shown, and the count matches

Scenario: The count is of all results, not of the lines shown
  Given 75 transactions match the filters
  Then 50 lines are shown and the count reads "75 transactions"
  And after "Show more" 75 lines are shown and the count still reads "75 transactions"

Scenario: One result
  Then the count reads "1 transaction"

Scenario: No match
  When the applied filters match nothing
  Then the page reads "No transactions match these filters." with a "Clear filters" control

Scenario: From after To
  When a person enters from 2026-12-31 and to 2026-12-01 and applies
  Then a message next to "To" says it must not be before "From", no request is sent and the shown results stay
  And the API refuses the same range with 400 and no transaction

Scenario: Applying starts again from the first page
  Given two pages are shown
  When the person applies other filters or changes the page size
  Then the first page of the new result is shown

Scenario: Show more uses the applied filters
  Given filters are applied and a filter control is then changed without applying
  When the person activates "Show more"
  Then the next lines match the applied filters

Scenario: Clearing
  When the person activates "Clear filters"
  Then every control is back to "All" or empty and the whole list and count are shown

Scenario: Sub-category follows category
  Given the category is "All categories" or "Uncategorised"
  Then the sub-category control offers only "All sub-categories"
  And choosing another category offers that category's sub-categories and resets the choice

Scenario: A chosen filter no longer exists
  Given the chosen category, sub-category or account was deleted elsewhere
  When the person applies
  Then the response is the generic not-found, the page reads "A chosen filter is no longer available.", the choices are read again and the missing one is reset
```

### Story 3: filter by payee (EP-07#2) [Q1 A]

As an owner or member, I want to filter by part of a payee's name, so that I find what I paid someone without remembering the exact spelling.

The match ignores letter case and Unicode form. The stored payees and their case-sensitive identity (#413 Q1) do not change.

Plan gate: Free. Behaviour change: none. The payee filter is free text until EP-05 adds suggestions.

```gherkin
Scenario Outline: Part of the name, ignoring case
  Given transactions with the payees "Albert Heijn", "ALBERT HEIJN 1521" and "Jumbo"
  When a person applies the payee filter "<typed>"
  Then <result>
  Examples:
    | typed    | result                                          |
    | albert   | the lines of both "Albert" payees are shown     |
    | Heijn 15 | only "ALBERT HEIJN 1521" is shown               |
    | jumbo    | only "Jumbo" is shown                           |
    | lidl     | the "No transactions match" state shows         |

Scenario: Unicode form is ignored
  Given a payee "Café Noord" stored with the precomposed letter U+00E9
  When a person applies the payee filter "café" typed as "e" followed by U+0301
  Then the line of "Café Noord" is shown with the name as stored

Scenario: Surrounding spaces and an empty filter
  When the payee filter is "  Jumbo  " or only spaces
  Then it works as "Jumbo" or as no payee filter

Scenario: Characters are taken literally
  Given the payees "100% Juice" and "1000 Juice"
  When a person filters on "100%"
  Then only "100% Juice" is shown

Scenario: Too long
  When a payee filter of 81 characters is applied
  Then a message says it may be at most 80 characters and nothing is sent, and the API refuses it with 400

Scenario: It combines with the others
  When a person applies payee "albert" with account "Everyday" and a date range
  Then only lines matching all of them are shown and counted
```

### Story 4: filter values stay private (EP-07#3)

As a person in a space, I want what I search for to stay out of addresses and logs, so that my spending is not revealed by a history list or a log file.

Plan gate: Free. Behaviour change: none.

```gherkin
Scenario: Values travel in the body only
  When a person applies all filters and activates "Show more"
  Then every ledger request that carries filters sends them in its body, with the antiforgery header
  And no filter value is in any request path or query string
  And the address stays "/transactions" and the title "Transactions – Decisya"
  And no filter value is in browser history state, web storage or a cookie

Scenario: The API reads no filter from the query string
  When the filtered read is called with filter values as query parameters only
  Then they change nothing in the answer

Scenario: Canary values leave no trace
  Given filters holding a canary payee text, account, category and dates
  When reads succeed and are refused
  Then no log line, span, metric attribute or problem body holds any of them

Scenario: A bad body is refused
  When the read has an unknown field, a bad date, a bad id, a body that is not JSON or an oversized body
  Then the response is 400 with no echo of the input and no transaction

Scenario: The read changes nothing
  Then it writes no audit record and purges nothing
  And without the antiforgery header it is refused

Scenario: Reload clears the filters
  Given filters are applied
  When the person reloads the page
  Then the unfiltered list shows
```

### Story 5: only my space (done-when, BOLA)

As a person in a space, I want the list, the count and the filters to see my space only, so that my finances stay private.

Plan gate: Free. Behaviour change: none.

```gherkin
Scenario Outline: Two tenants, every filter
  Given spaces A and B each with an account "Everyday", a category "Food" and a payee "Albert Heijn" on the same dates
  When a person of space A lists with <filter>
  Then every line and the count include only space A's transactions
  Examples:
    | filter       |
    | none         |
    | account      |
    | category     |
    | sub-category |
    | uncategorised |
    | payee        |
    | date range   |
    | all combined |

Scenario Outline: Another space's id is like a missing one
  When a person of space A filters by the <kind> id of space B
  Then the status and body equal those for an id that does not exist
  Examples:
    | kind         |
    | account      |
    | category     |
    | sub-category |

Scenario: A foreign cursor shows nothing foreign
  When a person of space B uses a cursor taken from space A's list
  Then no line or count of space A is returned

Scenario: No tenant, no rows
  Given a caller with no resolved tenant or who is no member of it
  Then the read is refused before any ledger query
```

### Story 6: keyboard and screen reader (EP-07#4, NFR-04, NFR-40)

As a person using a keyboard or a screen reader, I want to filter and read the list, so that I can see where my spending went without a mouse.

Plan gate: Free. Behaviour change: none beyond Story 1.

```gherkin
Scenario: The list is a table with headers
  Then it is a table with an accessible name and the column headers "Date", "Account", "Payee", "Category" and "Amount"

Scenario: Every amount is read with its currency
  Then the text of every amount cell holds the direction word, the sign, the number and the ISO 4217 code, for example "Spending -45.50 EUR"
  And direction is never told by colour alone

Scenario: Filters by keyboard alone
  Then every filter, "Apply filters", "Clear filters", "Lines per page" and "Show more" is reached by Tab in visual order, operated by keyboard, has a visible label and a visible focus

Scenario: The result is announced once
  When filters are applied
  Then a polite live region says the count, or "No transactions match these filters.", once, and focus does not move

Scenario: Show more keeps the place
  When "Show more" adds lines
  Then focus moves to the first new line and the number added is announced once

Scenario: Errors are tied to their field
  When a date or payee filter is refused
  Then the field is marked invalid, its message is linked to it and focus moves to it

Scenario Outline: Zero axe violations
  Given the page in the state <state>
  When axe runs with the WCAG 2.2 AA tags in Firefox and Chromium
  Then there are zero violations
  Examples:
    | state                                  |
    | no transaction yet                     |
    | list with lines                        |
    | filtered list                          |
    | no match                               |
    | date range error                       |
    | failed read                            |
    | categories unavailable                 |
    | entitlement denied                     |

Scenario: Narrow screens
  Then at 320 CSS px the page has no horizontal scroll, each value keeps its column header for a screen reader, and controls are at least 24 by 24 CSS px
```

A Firefox axe crash on a new control is stopped and brought to Marco (manifest).

## Non-functional targets

Reused: NFR-01, NFR-04, NFR-40, NFR-80, NFR-85, NFR-89, NFR-99, NFR-104, NFR-106. New rows in `nfr.md`: NFR-107, NFR-108.

## Out of scope

Totals, charts and reports; export (EP-11); payee suggestions, rename and merge (EP-05); choosing several values in one filter; saved filters or filters in the address; searching notes or amounts; sorting by another column; "who entered it" (EP-21); add, edit and delete on this page (Q2 A).

## Decisions of Marco (2026-12-30, binding)

Verbatim: "approve partial payee match and read-only list as recommended".

| Q | Question | Decision | Accepted trade-off | Where it shows |
| --- | --- | --- | --- | --- |
| Q1 | How the payee filter matches while payees are free text | A: part of the name, ignoring letter case and Unicode form, typed freely | A short text can match several payees, and a payee whose name is part of another cannot be isolated. G2 sizes the cost of searching names (NFR-108). | Story 3 |
| Q2 | Read only, or edit and delete from the list | A: read only; the account name on each line links to the account page | An entry to be corrected is found again on the account page, which has no filters. | Story 1, "The account's name leads to its page" |

## For the phase backlog (#243), added at G7

- #477 Q2, option B: edit and delete with undo from the space-wide transaction list.

<!-- gate: G1 | verdict: PASS | issue: #477 -->
