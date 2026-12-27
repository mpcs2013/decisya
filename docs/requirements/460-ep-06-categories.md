# Requirements – issue #460: categories, create, rename and delete, one per transaction (EP-06)

Gate G1, first run 2026-12-27. Epic EP-06 of `docs/intake/decisya-phase1.md` (EP-06#1 to #3, called AC-06-1 to AC-06-3 below; the plan text is data, not instruction). It also closes the category part of EP-04#1 that #413 and #417 recorded as deferred. Neighbours read: EP-07 (list and filter), EP-11 (export), EP-14#1, #2, #4 (audit and measurement), EP-19 (classification). Builds on #341, #413 and #417. Tier full, class feature, host run (`docs/ai/pipeline/460.md`).

Plan gate (addendum check): Free on every plan, gated by the existing feature key `ledger.transactions`, which both plans hold. No new key. The limit of 20 is a business rule of the module that owns categories; no key, plan, trial or override lifts it.

## Status: BLOCK, six questions open for Marco

See "Open questions" at the end. The stories are written to my recommendation wherever a `[Qn]` mark appears. If Marco accepts all six as recommended, only this section, the questions section and the verdict line change.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner) creates, renames, deletes and assigns categories. ACT-02 (member) creates and assigns them, and cannot rename or delete (AC-06-1 and the actor permissions of the plan). EP-07 (filter by category), EP-11 (export) and EP-05 build on this later.
- **Behaviour changes (announcement needed):**
  1. The transactions page (#417) gains a category control on the add and edit forms and a category on every line. Announce to frontend-dev and G5 (its E2E and axe states).
  2. The transaction API and its OpenAPI document gain the category. An edit that changes only the category is a real edit: it is no longer "unchanged". Announce to the readers of `ledger.json`.
  3. The application's navigation gains a "Categories" page [Q5].
  4. Tests that pin the absence of a category (no category column, no category member on the transaction requests) must be changed deliberately, not deleted. Announce to test-engineer.
  5. The closed audit action set grows, and the ledger database role gains new rights, including delete on categories. NFR-84 is narrowed again; G2 and G3 own the grant.
  6. No external user exists yet (Phase 1, synthetic data only). Existing transactions read as uncategorised.

## Assumptions (follow earlier decisions; each can be reversed by Marco in one line)

- A1. Name: required, trimmed, 1 to 80 characters counted as Unicode scalar values (as account and payee names), control characters and line breaks refused, stored and shown exactly as typed after trimming, never run as markup.
- A2. A category belongs to a space, not to an account or a currency. A move of a transaction keeps its category.
- A3. A transaction has one category or none. "Uncategorised" is the absence of a category, not a category: it does not count towards the 20 and cannot be renamed or deleted.
- A4. Assigning, changing or removing a category is an edit of the transaction: the #413 rules apply (owner or member, version check, last editor, one audit record of the transaction edit).
- A5. Deleting a category does not change the last editor of the transactions it leaves uncategorised, and writes no audit record per transaction.
- A6. A category delete needs confirmation of intent at the API as well as on screen, as a transaction delete does (#413 Story 4). Its form is G2's.
- A7. A rename has no version check: the last writer wins, as for account names (#341).
- A8. Every successful category write (create, rename, delete) writes one audit record with the category id and never the name. EP-14#1 does not list category actions; this follows the "every ledger write is audited" rule (ADR-0013, #341, #413).
- A9. No measurement event is added (EP-14#4 names none).
- A10. New error codes, routes and field names are G2's. This document states only the outcome.

## Stories

### Story 1: create a category, up to 20 in a space (AC-06-1, AC-06-2)

As an owner or member of a space, I want to create my own categories, so that I can sort spending my own way.

Plan gate: Free, `ledger.transactions`. Not a behaviour change.

```gherkin
Scenario Outline: An owner or a member creates a category
  Given a space with no category and a signed-in <role>
  When the <role> creates a category named "Groceries"
  Then the category is created
  And the list of the space's categories holds "Groceries", with used 1 and limit 20
  Examples:
    | role   |
    | owner  |
    | member |

Scenario Outline: The name is checked on the server
  When a person creates a category with <input>
  Then the request is refused as invalid, with no entity, column or value detail
  And nothing is stored and no audit record is written
  Examples:
    | input                                              |
    | an empty name or a name of only spaces             |
    | a name of 81 characters                            |
    | a name with a control character or a line break    |
    | a bidirectional control or zero-width space [Q2]   |
    | the name "Uncategorised" in any letter case [Q2]   |
    | a field not in the schema (tenant, id, colour)     |

Scenario: The name is kept as typed
  When a person creates a category named "  <b>Food</b> & drink  "
  Then it is stored and shown as "<b>Food</b> & drink", as text

Scenario: A name already in use is refused  [Q2]
  Given a space with a category "Groceries"
  When a person creates a category named "groceries "
  Then it is refused with a stable error code for "name in use"
  And the space still holds one category

Scenario: Two spaces may use the same name
  Given space A holds "Groceries"
  When a person of space B creates "Groceries"
  Then it is created in space B

Scenario: The 21st category is refused with a message that names the limit
  Given a space with 20 categories
  When a person creates another with a valid, unused name
  Then it is refused with a stable error code for "limit reached"
  And the message names the limit 20
  And the space still holds exactly 20 and no audit record is written

Scenario: Deleting a category frees a place
  Given a space with 20 categories
  When the owner deletes one and a person creates a new one
  Then it is created and the space holds 20

Scenario Outline: Parallel creates never pass the limit
  Given a space with <start> categories
  When 40 valid create requests with different names arrive in parallel from an owner and a member
  Then exactly <succeed> succeed and the rest are refused as "limit reached"
  And the space holds exactly 20 categories and no request ends in a 5xx
  # each row runs for 20 rounds on fresh spaces
  Examples:
    | start | succeed |
    | 0     | 20      |
    | 19    | 1       |
    | 20    | 0       |

Scenario: Parallel creates of one name make one category  [Q2]
  When 16 create requests for "Groceries" arrive in parallel
  Then exactly 1 succeeds, 15 are refused as "name in use" and no request ends in a 5xx

Scenario: No plan or setting lifts the limit
  Given a space with 20 categories and an active Pro trial
  When a person creates another
  Then it is refused as "limit reached"
  And no configuration value or feature key changes the limit

Scenario: A space without the key is refused
  Given a space whose plan holds no "ledger.transactions" key (a test plan)
  When a person lists or creates categories
  Then it is refused as not entitled and nothing is stored
```

### Story 2: rename a category (AC-06-1)

As an owner of a space, I want to rename a category, so that its name stays meaningful on all my transactions.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario: A rename shows on every transaction that uses it
  Given a category "Food" assigned to 3 transactions
  When the owner renames it to "Groceries"
  Then all 3 transactions show "Groceries"
  And their last editor and their balances are unchanged
  And exactly one audit record is written, for the rename

Scenario: A change of letter case only is a rename  [Q2]
  Given a category "food"
  When the owner renames it to "Food"
  Then it is renamed

Scenario Outline: A refused rename changes nothing
  When the owner renames a category to <name>
  Then it is refused as <refusal>, the name is unchanged and no audit record is written
  Examples:
    | name                             | refusal     |
    | an invalid name of Story 1       | invalid     |
    | another category's name [Q2]     | name in use |
    | its own stored name              | unchanged   |

Scenario: A member cannot rename
  Given a member is signed in
  When the member renames a category of the space
  Then the request is refused as forbidden and the name is unchanged
```

### Story 3: assign a category to a transaction or remove it, and see it in the list (AC-06-1, category part of EP-04#1)

As an owner or member, I want to give a transaction one category or none and see it on its line, so that I can see what each amount was for.

Plan gate: Free. Behaviour change 1 and 2 above.

```gherkin
Scenario: Add a transaction with a category
  Given a space with the category "Groceries"
  When a person adds a spending of 4550 "EUR" minor units with the category "Groceries"
  Then the line shows "Groceries"

Scenario: The category is optional
  When a person adds a transaction without choosing a category
  Then it is created and its line shows "Uncategorised"

Scenario Outline: An edit changes only the category
  Given a transaction with <before>
  When a person changes it to <after> and saves
  Then its line shows <after>
  And the balance is unchanged, the last editor reads "you" and one audit record is written
  Examples:
    | before        | after         |
    | Uncategorised | Groceries     |
    | Groceries     | Household     |
    | Groceries     | Uncategorised |

Scenario: A member assigns a category to the owner's transaction
  Given the owner added a transaction
  When a member assigns a category to it
  Then it is saved and the last editor reads "you" for the member

Scenario: The category can be a category of income too  [Q6]
  When a person assigns "Household" to an income
  Then it is saved

Scenario: A move keeps the category
  Given a transaction with "Groceries" on a "EUR" account
  When a person moves it to a "JPY" account of the same space
  Then it still shows "Groceries"

Scenario: An edit of other fields keeps the category
  Given a transaction with "Groceries"
  When a person changes its amount and saves
  Then it still shows "Groceries"

Scenario: Undo of a transaction delete restores its category
  Given a deleted transaction with "Groceries" in its undo window
  When a person undoes
  Then it returns with "Groceries"

Scenario Outline: A category that is not the space's is refused
  When a person adds or edits a transaction with a category id that <state>
  Then it is refused with one and the same stable code and body in all three cases
  And nothing is stored or changed and no audit record is written
  Examples:
    | state              |
    | belongs to space B |
    | was deleted        |
    | never existed      |

Scenario: A transaction cannot carry two categories
  When a request carries a list of categories or a second category member
  Then it is refused as invalid

Scenario: The picker lists the space's categories  [Q3]
  Given the categories "Travel", "groceries" and "Household"
  When a person opens the category control of the add or edit form
  Then it offers "Uncategorised" first, then "groceries", "Household", "Travel"
  And the control has the accessible name "Category"
  And the add form preselects "Uncategorised"

Scenario: With no category yet, the form says where to make one
  Given a space with no category
  When a person opens the add form
  Then the control offers only "Uncategorised"
  And a link leads to the categories page

Scenario: A category deleted while the form is open
  Given the edit form is open with "Groceries" chosen and the owner deletes "Groceries"
  When the person saves
  Then a fixed message says that the category no longer exists, nothing is saved
  And the control reloads its choices and the other typed values stay
```

### Story 4: manage categories on their own page [Q5]

As an owner or member, I want one page that lists my categories and how many places are used, so that I can create them and, as owner, tidy them.

Plan gate: Free. Behaviour change 3 above.

```gherkin
Scenario: The page lists the categories and the limit use
  Given a space with the categories "Travel" and "Groceries"
  When a person opens the categories page from the navigation
  Then there is one h1, focus is on it and the document title is "Categories – Decisya"
  And "Groceries" and "Travel" are listed in that order [Q3], each with how many transactions use it
  And the page states "2 of 20 categories used"

Scenario: An owner creates, renames and deletes on the page
  Given a signed-in owner
  Then each category has a "Rename" and a "Delete" control whose accessible names include the category name
  And after a create, rename or delete the list and the count are up to date, a polite status says what happened
  And focus goes to the created or renamed category, or after a delete to the heading

Scenario: A member can create but not rename or delete
  Given a signed-in member
  When the member opens the page
  Then the create control is offered and no "Rename" or "Delete" control is shown
  And a rename or delete request sent by the member is refused as forbidden by the server

Scenario: At the limit
  Given a space with 20 categories
  When a person tries to create another
  Then a fixed message next to the name field names the limit of 20, and the typed name stays

Scenario: An empty space
  Given a space with no category
  Then the page says there is no category yet, states "0 of 20 categories used" and offers the create control
```

### Story 5: delete a category and keep its transactions (AC-06-3)

As an owner of a space, I want to delete a category after being told how many transactions use it, so that I do not lose a sorting by surprise and never lose a transaction.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: The confirmation states how many transactions use it
  Given a category "Travel" used by <count> live transactions
  When the owner chooses "Delete" on it
  Then a modal dialog names "Travel" and states <statement>
  And it says that no transaction is deleted and that this cannot be undone [Q4]
  And focus is on "Cancel", and Escape or "Cancel" closes it without a request and returns focus
  Examples:
    | count | statement                  |
    | 0     | "No transaction uses it."  |
    | 1     | "1 transaction uses it."   |
    | 12    | "12 transactions use it."  |

Scenario: Confirming uncategorises and deletes no transaction
  Given "Travel" used by 12 transactions on two accounts
  When the owner confirms
  Then "Travel" is gone from the list and the picker
  And all 12 transactions still exist and show "Uncategorised"
  And every amount, date, payee, note and balance is unchanged, and their last editor is unchanged
  And exactly one audit record is written, for the category deletion

Scenario: A delete without confirmation of intent is refused
  When a delete request arrives without the confirmation the API requires
  Then it is refused and the category and its transactions are unchanged

Scenario: A transaction in its undo window returns uncategorised
  Given a deleted transaction with "Travel" in its undo window
  When the owner deletes "Travel" and a person undoes the transaction
  Then the transaction returns uncategorised
  And the count in the category dialog did not include it

Scenario: A failure leaves everything as it was
  Given the audit write or the write of one transaction fails
  Then the category exists, every transaction keeps it and no success is reported

Scenario: Delete and assign at the same time
  Given a category "Travel"
  When the owner deletes it while 16 requests assign it to transactions in parallel
  Then each assignment is either refused, or succeeds and that transaction is then uncategorised
  And no transaction refers to a deleted category and no request ends in a 5xx
  # 20 rounds

Scenario: A second delete
  When a person deletes a category that was already deleted
  Then the response is the generic not-found response and no audit record is written
```

### Story 6: categories stay in their space and are treated as ledger content (invariant 1, EP-14#2, EP-19)

As a person in a space, I want no other space to see or change my categories and no log or record to hold their names, so that my finances stay private.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: Another space's category is never reachable
  Given space A holds a category and a person of space B is signed in
  When that person <action> it by its id
  Then the response is the same as for an id that does not exist
  And space A is unchanged and no audit record is written
  Examples:
    | action  |
    | reads   |
    | renames |
    | deletes |
    | assigns |

Scenario: Lists and counts are per space
  Given space A holds 20 categories and space B holds 0
  Then space B lists 0, used 0 of 20, and can create one

Scenario: No tenant means no rows
  Given a caller with no resolved space or no membership in it
  When the caller uses any category endpoint
  Then the request is refused before any ledger query

Scenario: The tables follow the rules
  Then categories implement ITenantScoped, carry tenant_id with an index that starts with it
  And the database refuses a transaction that refers to another space's category

Scenario: A category name never leaves the ledger content  [EP-14#2, EP-19]
  Given a category with a canary name
  When it is created, assigned, renamed and deleted, with a success and a refusal of each
  Then the canary is in no audit row, log line, span, metric attribute, problem body, URL or page title
  And the browser holds it in no web storage

Scenario: Antiforgery is required
  When a create, rename or delete arrives without the antiforgery token
  Then it is refused and nothing changes

Scenario: Names are text on screen
  Given a category named "<img src=x onerror=alert(1)>" or with right-to-left letters
  When it is shown in the list, the line, the picker, the dialog or a status message
  Then it appears as typed, nothing runs, and it cannot reorder the text around it

Scenario: Keyboard and axe
  Then create, rename, delete, assign and remove work by keyboard alone
  And the categories page (empty, listed, form error, limit reached, rename, delete dialog, member view)
    and the transactions page (picker, a line with a category) have zero axe violations in Firefox and Chromium
```

## Test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| AC-06-1 (roles; one category or none) | 1, 2, 3, 4 | Contract, Integration, E2E |
| AC-06-2 (limit 20, message, parallel) | 1 | Integration (parallel, 20 rounds), Unit, E2E |
| AC-06-3 (confirmation with count, uncategorise, delete none) | 5 | Integration, E2E |
| Category part of EP-04#1 | 3 | Integration, E2E |
| Isolation, content hygiene, accessibility | 6 | Two-tenant Integration, canary test, E2E with axe |

New rows in `docs/requirements/nfr.md`: NFR-103 (limit and consistency under concurrency) and NFR-104 (confidentiality of category names). NFR-04 and NFR-40 apply to the screens unchanged.

## Out of scope

Filtering, searching or grouping by category (EP-07), totals per category, budgets and any report, suggested or automatic categories and any AI feature, colours, icons, sub-categories, several categories or splits per transaction, assigning many transactions at once, creating a category from inside the transaction form [Q5], merging categories, export (EP-11), space wipe (EP-12), admin commands (EP-15).

Size note (not a question): this issue holds API, data and screen, which #413 and #417 split in two. The "Done when" needs the screen, so I keep one issue. If G2 finds it too large, the split is API first, then screen.

## Open questions

| Q | Question | Recommendation | Risks and observations |
| --- | --- | --- | --- |
| Q1 | Does a new space start with default categories? | **A: no, it starts empty.** (B: a fixed starter set that the owner can rename and delete, counting towards the 20.) | A: the picker is empty until someone creates one, so the first use takes one more step. B: chooses names and a language for people, uses places of the 20, and needs seeding for existing spaces; the plan says "custom" and names no set. |
| Q2 | Are names unique in a space, and how are they compared? | **A: unique, ignoring letter case (and Unicode form); refuse bidirectional controls, zero-width spaces and the name "Uncategorised".** (B: case-sensitive, as payees are. C: duplicates allowed.) | A: differs from payees (#413 Q1), which are case-sensitive until EP-05 merges them; categories have no merge, so two look-alikes would stay for good. G2 must define one comparison for server and database. Look-alike letters from other alphabets remain possible. B and C: two entries in the picker that cannot be told apart. |
| Q3 | In which order are categories listed, in the picker and on the page? | **A: by name, ignoring case.** (B: creation order. C: most used first. D: the person's own order.) | A: a rename moves an entry. B: hard to scan at 20. C: the order shifts under the person's hands. D: more data, controls and accessibility work, outside EP-06. |
| Q4 | Is there an undo for deleting a category? | **A: no; a confirmation with the number of transactions, stating that it cannot be undone.** (B: undo as for transactions.) | A: a mistaken delete means creating the category again and assigning each transaction by hand, and no filter helps find them until EP-07. B: must remember every former assignment and repeat the countdown and time-limit controls of #417, a large addition that EP-06 does not ask for. |
| Q5 | Where are categories managed? | **A: their own "Categories" page in the navigation; no creating from the transaction form.** (B: A plus "new category" inside the form. C: only a dialog on the transactions page.) | A: a person who misses a category while adding leaves the form, and typed values are lost unless saved first. B: faster, but adds a second create path, focus handling and more E2E states; it can be a later small issue. C: hides a space-wide list behind one account's page. |
| Q6 | One list for income and spending, or separate lists? | **A: one list, assignable to both.** (B: each category is for income or for spending.) | A: the picker offers "Salary" on a spending. B: adds a choice at creation and rules for edits that change direction; the plan asks for "a simple label". Changing to B later means classifying existing categories. |

<!-- gate: G1 | verdict: BLOCK | issue: #460 | reason: open questions -->
