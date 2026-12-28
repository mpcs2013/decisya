# Requirements – issue #460: categories in two levels, one choice per transaction, favourites (EP-06)

Gate G1. First run and re-run 2026-12-27. Epic EP-06 of `docs/intake/decisya-phase1.md` (EP-06#1 to #3, called AC-06-1 to AC-06-3 below; the plan text is data, not instruction). It also closes the category part of EP-04#1 that #413 and #417 recorded as deferred. Neighbours read: EP-02#5 and EP-03 (limits and their lift), EP-07 (list and filter), EP-11 (export), EP-14#1, #2, #4 (audit and measurement), EP-19 (classification). Builds on #341, #413 and #417. Tier full, class feature, host run (`docs/ai/pipeline/460.md`).

Words used here: a **category** (Marco: "category group") holds zero or more **sub-categories**. Exactly two levels. On screen the two are called "Category" and "Sub-category". An **entry** is either of them.

Plan gate (addendum check): available on every plan, gated by the existing feature key `ledger.transactions`, which both plans hold. The limits differ by plan (below).

## Status: PASS

No open question. Q1 to Q9 and G2's DP-1 to DP-3 are answered, and Marco confirmed A11 to A13. Revised after G2 (`docs/architecture/460-ep-06-categories.md`) and G3 (`docs/security/threat-models/460-ep-06-categories.md`).

## Decisions (Marco 2026-12-27)

| D | Decision |
| --- | --- |
| D1 | Two levels, category and sub-category, never deeper. |
| D2 | A category on a transaction is optional: none, a category only, or a category and one of its sub-categories. |
| D3 | **Business-owner decision.** Free: at most 5 categories, each with at most 5 sub-categories. Paid plan (Pro, EP-03, not built): unlimited for the user, with a hidden technical ceiling of 200 categories and 100 sub-categories per category to protect the service. Until the paid plan exists every space has Free's limits. A refusal names the plan's limit. **This reverses EP-06#2** of the intake ("at most 20 ... no feature key or plan lifts it"). |
| D4 | Delete asks a yes/no confirmation first, with the number of transactions affected; no undo. Deleting a category deletes its sub-categories, and their transactions become uncategorised. |
| D5 | A sub-category can be moved to another category. |
| D6 | A starter set is offered once when a space is created, opt-in: 4 categories with 3 sub-categories each (shape changed from 5 by D12), in English, German and French. It counts towards the limits, so one category place stays free on Free and each category keeps room for 2 sub-categories of the person's own. The owner can rename and delete them. |
| D7 | Downgrade from paid to Free: existing categories stay usable and assignable; new ones are refused until the space is under Free's limits; nothing is deleted or hidden. |
| D8 | Category names are unique in the space, sub-category names unique within their category, ignoring letter case and Unicode form. Bidirectional controls, zero-width characters and the names "Uncategorised" and "Uncategorized" (D16) are refused. From the security review (S460-01), so is a name with no visible character (D18). |
| D9 | Sorted by name, ignoring case, at both levels. A "Categories" page in the navigation only; no creating from the transaction form. One list for income and spending. |
| D10 | Favourites (the star marks in Marco's example) are **in scope** of #460. |
| D11 | (Q7, "approve Q7 favourites as recommended") Favourites are per person. A person marks or unmarks a category or a sub-category on the categories page and in the transaction form's controls. The controls list favourites first, by name, then the rest. Favourites count towards no plan limit and work the same on every plan. Delete drops the mark; move (and rename) keeps it. |
| D12 | (Q8, "approve Q8 with 4 groups, Q9 and A11–A13 as recommended") The starter set is Home, Bills & Utilities, Food and Transport, with the sub-categories in Story 6's table. **The German and French wording has not been reviewed by a native speaker.** |
| D13 | (Q9) Deleting one sub-category leaves its transactions on their category; they lose only the sub-category. The Done-when's "uncategorised" applies to category (group) deletes. |
| D14 | A11 (the limit lift and the ceiling), A12 (the downgrade rule applies per limit) and A13 (one offer for new and existing spaces) are confirmed as written below. |
| D15 | (DP-1, "approve DP-1, DP-2 and DP-3 as recommended") #460 is slice S1, API and data. The screens (S2), the starter set (S3) and favourites (S4) become their own issues, in that order. See "Size and split". |
| D16 | (DP-3) "Uncategorized" (US spelling) is refused as well as "Uncategorised". |
| D17 | (DP-2) A balance adjustment (#394) carries no category. |
| D18 | (Consequence of the security review, G3 S460-01; not a decision of Marco's) A name with no visible character, made only of combining marks, variation selectors, or Hangul or Braille fillers, is refused. U+2028 and U+2029 count as line breaks. |

**Intake drift:** EP-06#2 in `docs/intake/decisya-phase1.md` still says "at most 20 custom categories ... no feature key or plan lifts it". D3 reverses it. The intake is not edited here; whether Greenlight is told is Marco's call.

## The issue text must change

The issue's title ("limit 20") and Done-when ("within the limit of 20") no longer hold; **Marco edits them**. The manifest repeats both and is not edited by this gate. Under D15 #460's Done-when covers S1 only (the architecture note's Q1 table has the wording), and the original screen parts move to S2. The original Done-when, read against the stories (across S1 to S4):

| Done-when part | New reading | Stories |
| --- | --- | --- |
| creates, renames and deletes categories within the limit of 20 | ... categories and sub-categories, moves a sub-category, within the Free limits of 5 categories with 5 sub-categories each | 1, 2, 4, 5 |
| assigns one to a transaction or removes it, sees it in the list | ... a category, or a category and a sub-category | 3 |
| deleting a category leaves its transactions uncategorised | applies to a category delete; after a sub-category delete the transactions keep the category (D13) | 5 |
| (not named) | a person marks favourites and finds them first | 8 |
| Integration and E2E tests, zero axe violations | unchanged, plus the starter set offer | 6, 7 |

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner) creates, renames, moves, deletes, assigns, marks favourites and answers the starter set offer. ACT-02 (member) creates, assigns and marks their own favourites (AC-06-1 and the plan's actor permissions; favourites are new and not in the plan). EP-07, EP-11 and EP-05 build on this later.
- **Behaviour changes (announcement needed):**
  1. The transactions page (#417) gains "Category" and "Sub-category" controls on the add and edit forms and the category on every line. Announce to frontend-dev and G5 (E2E and axe states).
  2. The transaction API and its OpenAPI document gain both members. An edit that changes only them is a real edit, no longer "unchanged". Announce to the readers of `ledger.json`.
  3. The navigation gains a "Categories" page.
  4. Tests that pin the absence of a category must be changed deliberately, not deleted. Announce to test-engineer.
  5. The closed audit action set grows, and the ledger database role gains new rights, including delete on categories and sub-categories (and on favourites in S4). NFR-84 and NFR-91 are narrowed again; G2 and G3 own the grant.
  6. No external user exists yet (Phase 1, synthetic data only). Existing transactions read as uncategorised.

## Assumptions (follow earlier decisions; each can be reversed by Marco in one line)

- A1. Name (both levels): required, trimmed, 1 to 80 characters counted as Unicode scalar values (as account and payee names), control characters and line breaks refused (U+2028 and U+2029 count as line breaks, D18), a name with no visible character refused (D18), stored and shown exactly as typed after trimming, never run as markup.
- A2. Categories belong to a space, not to an account or a currency. A move of a transaction keeps its category and sub-category.
- A3. "Uncategorised" is the absence of a category, not a category: it counts towards no limit and cannot be a favourite.
- A4. Assigning, changing or removing is an edit of the transaction: the #413 rules apply (owner or member, version check, last editor, one audit record).
- A5. Deleting or moving does not change the last editor of any transaction and writes no audit record per transaction.
- A6. A delete needs confirmation of intent at the API as well as on screen, as a transaction delete does (#413 Story 4). Its form is G2's.
- A7. A rename has no version check: the last writer wins, as for account names (#341).
- A8. Every successful write (create, rename, move, delete, favourite mark or unmark, starter set accepted or declined) writes one audit record with ids only, never a name (ADR-0013, #341, #413).
- A9. Rename, move and delete are owner only, at both levels.
- A10. A moved sub-category takes its transactions with it: they show the new category.
- A11. **The limit lift follows EP-02#5 and EP-03:** the Free limits are fixed values in the module that owns categories, not configuration; the server enforces them in the same transaction as the write; only the paid plan may lift them, and the lift and its check ship with EP-03, not here. Catalogue value or feature key is G2's choice; if limits that differ by plan need an ADR (EP-02#5, BL-F31), G2 says so. The 200/100 ceiling ships with the lift, since Free's limits are far below it, and a refusal at the ceiling states no number.
- A12. D7 applies per limit, as EP-03#3 does for accounts: a new category is refused while the space holds 5 or more; a new sub-category, or a move into a category, is refused while that category holds 5 or more. So a space with 7 categories may still add a sub-category to one that holds 2.
- A13. **One offer for new and existing spaces.** No onboarding screen exists (EP-01), and a space is created at first sign-in. The offer is therefore pending from creation and shown to the owner on the "Categories" page while the space holds no category and the offer has not been answered. An existing space with no category is offered it the same way. Once answered, or once the space has held a category, it is never offered again. EP-01 may later show the same offer during onboarding.
- A14. The interface is English. The offer lets the owner pick the language of the starter names (English preselected, "Deutsch", "Français"). After acceptance they are ordinary names and are never translated.
- A15. No measurement event is added (EP-14#4 names none). Error codes, routes and field names are G2's.

## Stories

### Story 1: create categories and sub-categories within the plan's limits (AC-06-1, AC-06-2 as changed by D3)

As an owner or member of a space, I want to create my own categories and sub-categories, so that I can sort spending my own way.

Plan gate: `ledger.transactions`; Free limits. Not a behaviour change.

```gherkin
Scenario Outline: An owner or a member creates both levels
  Given a space with no category and a signed-in <role>
  When the <role> creates the category "Bills" and in it the sub-category "Electricity"
  Then both are created
  And the list holds "Bills" with "Electricity", 1 of 5 categories and 1 of 5 sub-categories used
  Examples:
    | role   |
    | owner  |
    | member |

Scenario Outline: The name is checked on the server, at both levels
  When a person creates a category or a sub-category with <input>
  Then the request is refused as invalid, with no entity, column or value detail
  And nothing is stored and no audit record is written
  Examples:
    | input                                                  |
    | an empty name or a name of only spaces                 |
    | a name of 81 characters                                |
    | a name with a control character or a line break        |
    | a name with U+2028 or U+2029 inside it                 |
    | a name with a bidirectional control or zero-width one  |
    | a name made only of combining marks                    |
    | a name made only of variation selectors                |
    | a name made only of U+115F, U+1160, U+3164 or U+FFA0   |
    | a name made only of U+2800 (blank Braille pattern)     |
    | the name "Uncategorised" in any letter case            |
    | the name "Uncategorized" in any letter case            |
    | a field not in the schema (tenant, id, colour)         |

Scenario: The name is kept as typed
  When a person creates a category named "  <b>Food</b> & drink  "
  Then it is stored and shown as "<b>Food</b> & drink", as text

Scenario Outline: A name already in use at the same place is refused
  Given a category "Bills" with the sub-category "Électricité"
  When a person creates <duplicate>
  Then it is refused with a stable error code for "name in use" and nothing is added
  Examples:
    | duplicate                                             |
    | a category "bills "                                   |
    | a sub-category "ÉLECTRICITÉ" in "Bills"               |
    | a sub-category "Électricité" in another Unicode form  |

Scenario: The same name is allowed in different places
  Given space A has the category "Home" with the sub-category "Insurance"
  When a person creates the sub-category "Insurance" in the category "Car" of space A
  And a person of space B creates the category "Home"
  Then both are created

Scenario: A sub-category has no children
  When a request creates a category under a sub-category
  Then it is refused and nothing is stored

Scenario: The sixth category is refused with a message that names the limit
  Given a space with 5 categories
  When a person creates another with a valid, unused name
  Then it is refused with a stable error code for "category limit reached"
  And the message names the limit 5
  And the space still holds exactly 5 and no audit record is written

Scenario: The sixth sub-category of one category is refused, and only there
  Given a category with 5 sub-categories and a second category with 4
  When a person creates a sub-category in each
  Then the first is refused with a stable error code for "sub-category limit reached", naming the limit 5
  And the second is created

Scenario: Deleting frees a place
  Given a space at a limit
  When the owner deletes one at that level and a person creates a new one
  Then it is created

Scenario Outline: Parallel creates never pass a limit
  Given <level> already holding <start>
  When 40 valid create requests with different names arrive in parallel from an owner and a member
  Then exactly <succeed> succeed, the rest are refused as "limit reached"
  And it holds exactly 5 and no request ends in a 5xx
  # each row runs for 20 rounds on fresh spaces
  Examples:
    | level                   | start | succeed |
    | a space, categories     | 0     | 5       |
    | a space, categories     | 4     | 1       |
    | a space, categories     | 5     | 0       |
    | one category, its subs  | 0     | 5       |
    | one category, its subs  | 4     | 1       |
    | one category, its subs  | 5     | 0       |

Scenario: Parallel creates of one name make one entry
  When 16 create requests for the category "Food" arrive in parallel
  Then exactly 1 succeeds, 15 are refused as "name in use" and no request ends in a 5xx

Scenario: No trial, override or setting lifts the limits before the paid plan ships
  Given a space with 5 categories and an active Pro trial or admin override
  When a person creates another
  Then it is refused as "category limit reached"
  And no configuration value changes either limit

Scenario: A space above the limits keeps everything  [D7]
  Given a space seeded with 7 categories, one of them holding 8 sub-categories
  Then all are listed and assignable
  And creating a category, or a sub-category in the one with 8, is refused as "limit reached"
  And a sub-category is created in a category that holds 2
  And nothing is deleted

Scenario: A space without the key is refused
  Given a space whose plan holds no "ledger.transactions" key (a test plan)
  When a person lists or creates categories
  Then it is refused as not entitled and nothing is stored
```

### Story 2: rename a category or a sub-category (AC-06-1)

As an owner of a space, I want to rename a category or a sub-category, so that its name stays meaningful on all my transactions.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: A rename shows on every transaction that uses it
  Given a <level> assigned to 3 transactions
  When the owner renames it to "Groceries"
  Then all 3 transactions show "Groceries"
  And their last editor and the balances are unchanged
  And exactly one audit record is written
  Examples:
    | level        |
    | category     |
    | sub-category |

Scenario: A change of letter case only is a rename
  Given a category "food"
  When the owner renames it to "Food"
  Then it is renamed

Scenario Outline: A refused rename changes nothing
  When the owner renames a category or sub-category to <name>
  Then it is refused as <refusal>, the name is unchanged and no audit record is written
  Examples:
    | name                             | refusal     |
    | an invalid name of Story 1       | invalid     |
    | another name at the same place   | name in use |
    | its own stored name              | unchanged   |

Scenario: A member cannot rename
  Given a member is signed in
  When the member renames a category or a sub-category
  Then the request is refused as forbidden and the name is unchanged
```

### Story 3: assign to a transaction or remove, and see it in the list (AC-06-1, category part of EP-04#1)

As an owner or member, I want to give a transaction a category, with or without a sub-category, or none, and see it on its line, so that I can see what each amount was for.

Plan gate: Free. Behaviour changes 1 and 2.

```gherkin
Scenario Outline: Add a transaction with each of the three choices
  Given a space with the category "Bills" and its sub-category "Electricity"
  When a person adds a spending of 4550 "EUR" minor units with <choice>
  Then the line shows <shown>
  Examples:
    | choice                     | shown                     |
    | nothing chosen             | "Uncategorised"           |
    | "Bills"                    | "Bills" only              |
    | "Bills" and "Electricity"  | "Bills" and "Electricity" |

Scenario Outline: An edit changes only the category choice
  Given a transaction with <before>
  When a person changes it to <after> and saves
  Then its line shows <after>
  And the balance is unchanged, the last editor reads "you" and one audit record is written
  Examples:
    | before              | after               |
    | Uncategorised       | Bills               |
    | Bills               | Bills + Electricity |
    | Bills + Electricity | Bills               |
    | Bills + Electricity | Food                |
    | Bills               | Uncategorised       |

Scenario: A member assigns to the owner's transaction
  Given the owner added a transaction
  When a member assigns a category to it
  Then it is saved and the last editor reads "you" for the member

Scenario: A balance adjustment carries no category  [D17]
  Given a balance adjustment of an account
  When a request to add or edit it carries a category or a sub-category
  Then it is refused as invalid and nothing is stored
  And the adjustment is listed with no category

Scenario: An income takes the same list
  When a person assigns "Bills" to an income
  Then it is saved

Scenario: The choice survives other changes
  Given a transaction with "Bills" and "Electricity"
  When a person changes its amount, or moves it to a "JPY" account of the same space
  Then it still shows "Bills" and "Electricity"

Scenario: Undo of a transaction delete restores the choice
  Given a deleted transaction with "Bills" and "Electricity" in its undo window
  When a person undoes
  Then it returns with both

Scenario Outline: A choice that is not valid for the space is refused
  When a person adds or edits a transaction with <input>
  Then it is refused with one and the same stable code and body in all cases
  And nothing is stored or changed and no audit record is written
  Examples:
    | input                                              |
    | a category of space B                              |
    | a sub-category of space B                          |
    | a deleted or unknown category or sub-category      |
    | a sub-category that belongs to another category    |

Scenario Outline: A malformed choice is refused as invalid
  When a request carries <input>
  Then it is refused as invalid
  Examples:
    | input                                  |
    | a sub-category and no category         |
    | a list of categories or sub-categories |

Scenario: The controls list the space's choices
  Given the categories "Travel", "food" and "Bills", and in "Bills" the sub-categories "Water" and "gas"
  And the person has no favourite
  When the person opens the add form
  Then "Category" offers "Uncategorised", "Bills", "food", "Travel" and preselects "Uncategorised"
  And "Sub-category" offers only "None" until a category is chosen
  When the person chooses "Bills"
  Then "Sub-category" offers "None", "gas", "Water" and preselects "None"
  When the person then chooses "Travel"
  Then "Sub-category" is reset to "None"

Scenario: With no category yet, the form says where to make one
  Given a space with no category
  When a person opens the add form
  Then "Category" offers only "Uncategorised" and a link leads to the categories page

Scenario: A choice deleted while the form is open
  Given the edit form is open with a choice that the owner then deletes
  When the person saves
  Then a fixed message says that the category no longer exists and nothing is saved
  And the controls reload their choices and the other typed values stay
```

### Story 4: move a sub-category to another category (D5)

As an owner of a space, I want to move a sub-category to another category, so that I can reorganise without sorting my transactions again.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario: A move takes the transactions with it
  Given the sub-category "Travel Pass" of "Bills", used by 3 transactions, and a category "Transport"
  When the owner moves "Travel Pass" to "Transport"
  Then all 3 transactions show "Transport" and "Travel Pass"
  And every amount, date, balance and last editor is unchanged
  And exactly one audit record is written

Scenario Outline: A refused move changes nothing
  When the owner moves a sub-category to <target>
  Then it is refused as <refusal> and no sub-category or transaction changes
  Examples:
    | target                                        | refusal                        |
    | a category with 5 sub-categories              | limit reached, naming 5        |
    | a category that has that name already         | name in use                    |
    | the category it is already in                 | unchanged                      |
    | a category of space B, or one that was deleted | the same as for an unknown id |

Scenario: A member cannot move
  When a member moves a sub-category
  Then the request is refused as forbidden

Scenario: Parallel moves and creates never pass the limit
  Given a category with 4 sub-categories
  When 16 moves and 16 creates into it arrive in parallel
  Then exactly 1 succeeds, it holds exactly 5 and no request ends in a 5xx
  # 20 rounds

Scenario: A move and an assignment at the same time
  When a sub-category is moved while requests assign it under its old category
  Then each assignment is either refused, or succeeds and shows the new category
  And no transaction holds a sub-category of another category
  # 20 rounds
```

### Story 5: delete and keep the transactions (AC-06-3, D4)

As an owner of a space, I want to delete a category or a sub-category after being told how many transactions it affects, so that I do not lose a sorting by surprise and never lose a transaction.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: The confirmation states what it affects
  Given a category "Travel" with 2 sub-categories, used by <count> live transactions in all
  When the owner chooses "Delete" on it
  Then a modal dialog asks whether to delete "Travel" and its 2 sub-categories
  And it states <statement>
  And it says that no transaction is deleted and that this cannot be undone
  And it offers "Yes, delete" and "No, keep it", with focus on "No, keep it"
  And "No, keep it" or Escape closes it without a request and returns focus
  Examples:
    | count | statement                  |
    | 0     | "No transaction uses it."  |
    | 1     | "1 transaction uses it."   |
    | 12    | "12 transactions use it."  |

Scenario: Deleting a category uncategorises and deletes no transaction
  Given "Travel" with sub-categories, used by 12 transactions, some with a sub-category
  When the owner confirms
  Then "Travel" and its sub-categories are gone from the page and the controls
  And all 12 transactions still exist and show "Uncategorised"
  And every amount, date, payee, note, balance and last editor is unchanged
  And exactly one audit record is written

Scenario: Deleting a sub-category keeps the category on its transactions  [D13]
  Given "Electricity" of "Bills", used by 4 transactions
  When the owner deletes "Electricity" and confirms a dialog that states "4 transactions use it." and that they stay in "Bills"
  Then the 4 transactions show "Bills" only
  And "Bills" and its other sub-categories are unchanged

Scenario: A delete without confirmation of intent is refused
  When a delete request arrives without the confirmation the API requires
  Then it is refused and nothing changes

Scenario: A transaction in its undo window follows the delete
  Given a deleted transaction with "Travel" in its undo window
  When the owner deletes "Travel" and a person undoes the transaction
  Then the transaction returns uncategorised
  And the count in the dialog did not include it

Scenario: A failure leaves everything as it was
  Given the audit write or the write of one transaction fails
  Then the category, its sub-categories, the favourites and every transaction are unchanged
  And no success is reported

Scenario: Delete at the same time as assign, create, move or mark
  When the owner deletes a category while parallel requests assign it, mark it as a favourite,
    create a sub-category in it and move one into it
  Then each request is either refused, or succeeds before the delete and is then covered by it
  And no transaction, sub-category or favourite refers to a deleted entry and no request ends in a 5xx
  # 20 rounds

Scenario: A second delete
  When a person deletes something that was already deleted
  Then the response is the generic not-found response and no audit record is written
```

### Story 6: the starter set, offered once (D6, D12)

As the owner of a space, I want to be offered a ready set of categories, so that I can start sorting without typing them all.

Plan gate: Free. Not a behaviour change.

The set (D12; the German and French wording has not been reviewed by a native speaker):

| English | Deutsch | Français |
| --- | --- | --- |
| **Home** | **Wohnen** | **Logement** |
| Rent or mortgage | Miete oder Hypothek | Loyer ou hypothèque |
| Furnishings | Einrichtung | Ameublement |
| Maintenance | Unterhalt | Entretien |
| **Bills & Utilities** | **Rechnungen & Nebenkosten** | **Factures & charges** |
| Electricity | Strom | Électricité |
| Water & Sewer | Wasser & Abwasser | Eau & assainissement |
| Internet & Mobile | Internet & Mobilfunk | Internet & mobile |
| **Food** | **Essen** | **Alimentation** |
| Groceries | Lebensmittel | Courses |
| Restaurants | Restaurant | Restaurants |
| Takeaway | Take-away | Plats à emporter |
| **Transport** | **Verkehr** | **Transports** |
| Public transport | Öffentlicher Verkehr | Transports publics |
| Fuel | Treibstoff | Carburant |
| Car costs | Fahrzeugkosten | Frais de véhicule |

```gherkin
Scenario: An owner of a space with no category is offered the set
  Given a space with no category and an unanswered offer
  When the owner opens the categories page
  Then the offer shows the 4 categories and 12 sub-categories, "English" preselected
  And it offers "Add these categories" and "No, thanks", and the create control stays available

Scenario Outline: Accepting adds the set in the chosen language
  Given the offer is shown
  When the owner chooses "<language>" and "Add these categories"
  Then the space holds exactly the 4 categories and 12 sub-categories of the "<language>" column
  And the page states 4 of 5 categories and, on each, 3 of 5 sub-categories used
  And no entry is a favourite, no transaction changes, one audit record is written and the offer is gone
  Examples:
    | language |
    | English  |
    | Deutsch  |
    | Français |

Scenario: The preview declares its language
  When the owner chooses "Deutsch" or "Français" in the offer
  Then the previewed names carry the language "de" or "fr" and the page stays "en"

Scenario: Declining is final
  When the owner chooses "No, thanks"
  Then no category is created and the offer is never shown again in that space

Scenario: The offer does not return
  Given the space has held a category, then deleted all of them
  When the owner opens the categories page
  Then no offer is shown and an accept request is refused with no change

Scenario: A member is not offered the set
  Given a member of a space with an unanswered offer
  Then no offer is shown, and an accept or decline request is refused as forbidden

Scenario: All or nothing
  Given one write of the set, or the audit write, fails
  Then no category of the set exists and the offer is still pending

Scenario: Parallel accepts and creates
  When 8 accept requests and category creates arrive in parallel for a space with no category
  Then the space holds either the whole set exactly once or none of it, never more than 5 categories
  And no request ends in a 5xx
  # 20 rounds

Scenario: Starter names are ordinary names
  Given the set was added
  When the owner renames or deletes one of them
  Then it behaves as any other (Stories 2 and 5)
```

### Story 7: manage categories on their own page, private to the space (D9, invariant 1, EP-14#2, EP-19)

As a person in a space, I want one page that lists my categories with their limits, which no other space can see or change and whose names no log or record holds, so that I can manage them and my finances stay private.

Plan gate: Free. Behaviour change 3.

```gherkin
Scenario: The page lists both levels and the limit use
  Given a space with the categories "Travel" and "Bills", the latter with "Water" and "gas"
  When a person opens the categories page from the navigation
  Then there is one h1, focus is on it and the document title is "Categories – Decisya"
  And "Bills" is listed before "Travel", and under it "gas" before "Water"
  And each shows how many transactions use it
  And the page states "2 of 5 categories used" and, for "Bills", "2 of 5 sub-categories used"

Scenario: Controls by role
  Then an owner has "Rename" and "Delete" on every entry and "Move" on every sub-category
  And a member has the create controls and the favourite controls only
  And each control's accessible name includes the name of its entry

Scenario: The result of an action is announced
  When a create, rename, move or delete succeeds
  Then the list and counts are up to date and a polite status says what happened
  And focus goes to the changed entry, or after a delete to the heading

Scenario: At a limit
  When a person tries to create past a limit of 5
  Then a fixed message next to the name field names that limit and the typed name stays

Scenario: An empty space
  Given a space with no category and an answered offer
  Then the page says there is no category yet, states "0 of 5 categories used" and offers the create control

Scenario Outline: Another space's entry is never reachable
  Given space A holds a category with a sub-category and a person of space B is signed in
  When that person <action> either by its id
  Then the response is the same as for an id that does not exist
  And space A is unchanged and no audit record is written
  Examples:
    | action                        |
    | reads (categories only; a sub-category has no read of its own) |
    | renames                       |
    | moves                         |
    | deletes                       |
    | assigns                       |
    | creates or moves into         |
    | marks or unmarks as favourite |

Scenario: Lists and limits are per space
  Given space A is at 5 categories and space B holds none
  Then space B lists none and can create one

Scenario: No tenant means no rows
  Given a caller with no resolved space or no membership in it
  When the caller uses any category endpoint
  Then the request is refused before any ledger query

Scenario: The tables follow the rules
  Then categories, sub-categories and favourites implement ITenantScoped and carry tenant_id with an index that starts with it
  And the database refuses a reference to another space's row and a transaction whose sub-category is not in its category

Scenario: A name never leaves the ledger content
  Given a category and a sub-category with canary names
  When they are created, assigned, marked, renamed, moved and deleted, with a success and a refusal of each
  Then no canary is in an audit row, log line, span, metric attribute, problem body, URL or page title
  And the browser holds none in web storage

Scenario: Antiforgery is required
  When a create, rename, move, delete, favourite change or offer answer arrives without the antiforgery token
  Then it is refused and nothing changes

Scenario: Names are text on screen
  Given a name "<img src=x onerror=alert(1)>" or with right-to-left letters
  When it is shown in the list, a line, a control, a dialog or a status message
  Then it appears as typed, nothing runs, and it cannot reorder the text around it

Scenario: Keyboard and axe
  Then create, rename, move, delete, assign, remove, mark, unmark and answering the offer work by keyboard alone
  And the categories page (offer, empty, listed with favourites, form error, limit reached, rename, move,
    delete dialog, member view) and the transactions page (controls, a line with both levels) have zero
    axe violations in Firefox and Chromium
```

### Story 8: mark favourites and find them first (D10, D11)

As an owner or member of a space, I want to mark the categories and sub-categories I use most as my favourites, so that they come first when I record a transaction.

Plan gate: Free, the same on every plan. Not a behaviour change.

```gherkin
Scenario Outline: Mark and unmark on the categories page
  Given a signed-in <role> and the sub-category "Electricity" of "Bills"
  When the person activates the star control of "Electricity"
  Then it is shown as a favourite, and still is after a reload
  And the control is a toggle with the accessible name "Favourite Electricity" and state "pressed"
  And exactly one audit record is written
  When the person activates it again
  Then it is no longer a favourite
  Examples:
    | role   |
    | owner  |
    | member |

Scenario: Mark from the transaction form
  Given the add form with "Bills" chosen in "Category" and typed amount and payee
  When the person activates the "Favourite Bills" toggle beside the control
  Then "Bills" is a favourite, the choice and the typed values stay
  And no transaction is saved by it

Scenario: Favourites come first in the controls
  Given the categories "Bills", "Food", "Home" and "Travel", with favourites "Travel" and "Food"
  And in "Bills" the sub-categories "Gas", "Internet" and "Water", with favourite "Water"
  When the person opens the add form
  Then "Category" offers "Uncategorised", "Food", "Travel", "Bills", "Home"
  And each favourite is told apart by text a screen reader reads, not by the star alone
  When the person chooses "Bills"
  Then "Sub-category" offers "None", "Water", "Gas", "Internet"

Scenario: The page order does not change
  Given favourites are set
  Then the categories page lists every entry by name, ignoring case, with its star state

Scenario: Favourites are per person
  Given the owner marked "Food"
  Then a member of the same space sees "Food" unmarked and in its name order
  And the member's marks change nothing for the owner
  And no request or screen shows another person's favourites

Scenario: Favourites count towards no limit
  Given a space at 5 categories with 5 sub-categories each
  Then a person can mark all 30 entries, and no used count changes

Scenario: A rename or move keeps the mark
  Given a favourite sub-category "Travel Pass" of "Bills"
  When the owner renames it, or moves it to "Transport"
  Then it is still a favourite of everyone who had marked it

Scenario: A delete drops the mark
  Given two people marked "Travel" and one of its sub-categories
  When the owner deletes "Travel"
  Then no favourite refers to "Travel" or its sub-categories
  And a new category named "Travel" is not a favourite

Scenario: Marking twice changes nothing
  When 16 requests mark the same entry for the same person in parallel
  Then there is one mark, one audit record and no request ends in a 5xx
  # 20 rounds

Scenario: Another space's favourites stay apart
  Given a person who has marks in space A
  When they, or anyone, work in space B
  Then no mark of space A is listed, counted or changed
```

## Test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| AC-06-1 (roles; optional choice) | 1, 2, 3, 7 | Contract, Integration, E2E |
| AC-06-2 as changed by D3 (limits per space and per category, message, parallel) | 1, 4 | Integration (parallel, 20 rounds), Unit, E2E |
| AC-06-3 (confirmation with count, uncategorise, delete none) | 5 | Integration, E2E |
| D5 move | 4 | Contract, Integration, E2E |
| D6 starter set | 6 | Integration, E2E |
| D7 above the limits | 1 | Integration (rows seeded directly) |
| D10, D11 favourites (per person, order, no limit, rename, move, delete) | 8, 5, 7 | Contract, Integration (two people and two tenants), E2E with axe |
| Category part of EP-04#1 | 3 | Integration, E2E |
| Isolation, content hygiene, accessibility | 7 | Two-tenant Integration, canary test, E2E with axe |

Rows NFR-103 (limits and consistency under concurrency) and NFR-104 (confidentiality of names) are in `docs/requirements/nfr.md`. NFR-04 and NFR-40 apply to the screens unchanged.

## Out of scope

A third level; turning a sub-category into a category or the reverse; the paid-plan lift and the 200/100 ceiling (EP-03); filtering, searching or grouping by category or favourite (EP-07); totals, budgets and reports; suggested or automatic categories or favourites and any AI feature; colours and icons; ordering favourites by hand; favourite payees or accounts; several choices or splits per transaction; assigning many transactions at once; creating from inside the transaction form; merging; export (EP-11, which must decide whether favourites are exported); space wipe (EP-12); admin commands (EP-15). Removing a person's marks when their account is deleted or they leave the space belongs to EP-12 and EP-10, which must be told of the new record.

## Size and proposed split (for G2)

Two levels, move, plan limits, the starter set and favourites are too large for one reviewable PR. Marco approved the split (D15, G2's DP-1), one issue per PR. **This file stays the shared requirements that the later issues point to.**

| Slice | Issue | Scope from this file |
| --- | --- | --- |
| S1 API and data | #460 | The server side of Stories 1 to 5 and of Story 7. |
| S2 Screens | new, Marco creates it | The screen parts of Stories 1 to 5 (controls, lines, dialog, messages) and of Story 7 (the page, its states, keyboard and axe). |
| S3 Starter set | new, after S2 | Story 6, API and screen. |
| S4 Favourites | new, after S3 | Story 8, API and screen, and the favourite parts of Stories 3, 5 and 7. |

A scenario, or a step of one, that needs a later slice (a screen, the starter set, a favourite) is tested in that slice's issue. Until S2, the existing transactions page only keeps a transaction's choice unchanged when it saves an edit. D6 and D10 to D12 are met with S3 and S4, outside #460.

<!-- gate: G1 | verdict: PASS | issue: #460 -->
