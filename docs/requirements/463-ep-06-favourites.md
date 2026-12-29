# Requirements – issue #463: favourites, per person, listed first (EP-06, slice S4)

Gate G1, 2026-12-29. This file narrows the shared requirements to favourites and does not repeat them:

- `docs/requirements/460-ep-06-categories.md`: D4, D9, D10, D11, A3, A8, Story 8, and the favourite parts of Stories 3, 5 and 7.
- `docs/architecture/460-ep-06-categories.md`: "Per-person favourites (S4)", the four operations, the audit actions, the "S4" table and notes.
- `docs/requirements/461-ep-06-categories-screens.md`: the Categories page and the transaction forms as delivered.
- `docs/requirements/462-ep-06-starter-set.md`: the starter set (no entry of it starts as a favourite).

Where this file says nothing, those apply. Plan gate: `ledger.transactions` (every plan), with no difference between plans.

## Status: PASS

No open question. D11 (Marco 2026-12-27) settles what is marked, where, by whom and in what order. The points this file adds follow delivered behaviour and are listed under "Narrowed for this slice".

## Who needs it, and behaviour changes

ACT-01 (owner) and ACT-02 (member), each for their own marks only (D11; the favourite routes carry no owner-only policy). No external user exists yet (Phase 1, synthetic data only).

Changes to announce:

1. A person who has marks sees the "Category" and "Sub-category" options of the add and edit forms in a new order, with "(favourite)" after each marked name. With no mark nothing changes. To frontend-dev and test-engineer.
2. The Categories page and both transaction forms gain a star toggle; the axe states and the keyboard order change. To frontend-dev and test-engineer.
3. Each category and sub-category in an answer gains a member saying whether it is the caller's favourite, so the list answer now differs from person to person. Four operations and two audit actions are added, and the ledger database role gains rights on a new table, including delete. To the readers of `ledger.json`; stubs and parser tests change deliberately.
4. A new per-person record exists. EP-10 (leaving a space) and EP-12 (account closure, space wipe) must be told to remove it, and EP-11 must decide whether it is exported.

## Narrowed for this slice

- **Where the order applies:** only the "Category" and "Sub-category" controls of the add and edit transaction forms. The Categories page and the "Move" target list keep name order.
- **Order:** favourites first, then the rest, each group in the server's order (by name, ignoring case). "Uncategorised" and "None" stay at the top. The preselected value does not change.
- **Two levels are marked separately:** marking a category marks none of its sub-categories, and a favourite sub-category does not lift its category.
- **In the forms** there is one toggle beside "Category" for the chosen category and one beside "Sub-category" for the chosen sub-category. "Uncategorised" and "None" have no toggle (A3). A balance adjustment has no category control, so no toggle (D17).
- **A mark is saved at once**, on its own. It does not save, change or depend on the transaction, and closing or cancelling the form does not take it back.
- **Accessible name:** "Favourite <category>" and "Favourite <sub-category>, in <category>". The second form follows the other sub-category controls of #461, because the same sub-category name may exist in two categories.
- **Delete and undo:** a category or sub-category delete has a confirmation and no undo (D4, #461), so its marks are gone for good. The delete dialog is unchanged. Undoing a transaction delete neither restores nor changes a mark.

## Stories

The two stories are each deliverable in one PR, Story 1 first. This issue delivers both in one PR.

### Story 1: mark and unmark on the Categories page (D11)

As an owner or member of a space, I want to mark the categories and sub-categories I use most as my own favourites, so that I can find them first.

```gherkin
Scenario Outline: Mark and unmark on the categories page
  Given a signed-in <role> and the sub-category "Electricity" of "Bills", not a favourite
  When the person activates the toggle "Favourite Electricity, in Bills"
  Then the toggle is pressed, and is still pressed after a reload and a new sign-in
  And exactly one audit record is written, with the actor and the sub-category id and no name
  When the person activates it again
  Then the toggle is not pressed and exactly one further audit record is written
  Examples:
    | role   |
    | owner  |
    | member |

Scenario: Both levels are marked separately
  Given the category "Bills" with the sub-category "Electricity"
  When a person marks "Bills"
  Then "Favourite Bills" is pressed and "Favourite Electricity, in Bills" is not

Scenario: The page order does not change
  Given the categories "Bills", "Food" and "Travel"
  When a person marks "Travel"
  Then the page still lists "Bills", "Food", "Travel"
  And focus stays on the toggle "Favourite Travel"

Scenario: Favourites are per person
  Given a space with an owner and a member
  When the owner marks "Food"
  Then the member sees "Food" not pressed and in its name order in every control
  When the member marks "Food" and then unmarks it
  Then "Food" is still a favourite of the owner
  And no response or screen says that another person marked anything

Scenario: Another space stays apart
  Given space A holds the category "Food" with the sub-category "Groceries", both marked by its owner
  And a signed-in person of space B
  When that person marks or unmarks either of them by its id
  Then the response is the same as for an id that does not exist
  And space A's marks are unchanged and no audit record is written
  And space B's list holds no entry and no mark of space A

Scenario: Favourites count towards no limit
  Given a space at 5 categories with 5 sub-categories each
  When a person marks all 30 entries
  Then all 30 are marked and every used count and limit is unchanged

Scenario: A space above the limits can still mark  [D7]
  Given a space seeded with 7 categories
  When a person marks the seventh
  Then it is marked

Scenario Outline: A rename or move keeps every person's mark
  Given the sub-category "Travel Pass" of "Bills", marked by the owner and by a member
  When the owner <change>
  Then it is still a favourite of both
  Examples:
    | change                        |
    | renames it to "Season ticket" |
    | moves it to "Transport"       |
    | renames the category "Bills"  |

Scenario: A category delete drops the marks of both levels
  Given the owner and a member marked "Travel" and one of its sub-categories
  When the owner deletes "Travel" and confirms
  Then no mark refers to "Travel" or to any sub-category of it
  And exactly one audit record is written, for the delete
  And a new category named "Travel" is not a favourite of anyone

Scenario: A sub-category delete drops only its own marks
  Given a person marked "Bills" and its sub-category "Electricity"
  When the owner deletes "Electricity" and confirms
  Then "Bills" is still a favourite and no mark refers to "Electricity"

Scenario Outline: Repeating a request changes nothing
  Given the entry is <state> for the person
  When the same person sends <request> for it
  Then the request succeeds, the state is unchanged and no audit record is written
  Examples:
    | state      | request |
    | marked     | mark    |
    | not marked | unmark  |

Scenario Outline: Parallel requests of one person
  Given an entry that is <start> for the person
  When 16 <requests> requests for it arrive in parallel
  Then every request succeeds and no request ends in a 5xx
  And there is <marks> and exactly <records> audit record
  # 20 rounds on fresh entries, for a category and for a sub-category
  Examples:
    | start      | requests | marks              | records |
    | not marked | mark     | one mark           | 1       |
    | marked     | unmark   | no mark            | 1       |

Scenario: Mixed parallel marks and unmarks
  When 16 mark and 16 unmark requests of one person for one entry arrive in parallel
  Then no request ends in a 5xx and there is at most one mark
  And the count of mark records minus the count of unmark records equals the number of marks
  # 20 rounds

Scenario: Two people mark at the same time
  When an owner and a member each send 16 mark requests for one entry in parallel
  Then each has exactly one mark, there are 2 audit records and no request ends in a 5xx
  # 20 rounds

Scenario: A mark at the same time as a delete
  When the owner deletes a category while requests mark it and its sub-categories
  Then each mark is either refused as not found, or succeeds before the delete and is removed by it
  And no mark refers to a deleted entry and no request ends in a 5xx
  # 20 rounds

Scenario: A failure leaves the mark as it was
  Given the audit write fails
  When a person marks or unmarks an entry
  Then the mark is unchanged and no success is reported

Scenario: The entry was deleted elsewhere
  Given the categories page is open and an entry on it was deleted elsewhere
  When the person activates its toggle
  Then the list is read again, the message reads "That category or sub-category no longer exists."
  And focus goes to the heading

Scenario: The toggle shows what the server holds
  When a mark or unmark fails with a server error, no response, a rate limit, an ended session or a forbidden answer
  Then the pressed state is unchanged and the page's existing handling and message apply
  And nothing is sent again without a new action

Scenario: A second activation while sending
  When the person activates the toggle again before the answer
  Then no second request is sent

Scenario: Antiforgery is required
  When a mark or unmark request arrives without the antiforgery token
  Then it is refused, nothing changes and no audit record is written

Scenario Outline: A caller without access is refused
  Given <caller>
  When the caller marks or unmarks an entry
  Then the request is refused and nothing is stored
  Examples:
    | caller                                           |
    | no resolved space, or no membership in it        |
    | a space whose plan has no "ledger.transactions"  |

Scenario: The person comes from the session only
  When a mark or unmark request names another person in its body, query or a header
  Then no mark of that other person is created, removed or returned
```

### Story 2: favourites first and mark from the transaction form (D11)

As an owner or member of a space, I want my favourites listed first when I record a transaction, and to mark them there, so that I choose faster without leaving the form.

```gherkin
Scenario: Favourites come first in the controls
  Given the categories "Bills", "Food", "Home" and "Travel", with favourites "Travel" and "Food"
  And in "Bills" the sub-categories "Gas", "Internet" and "Water", with favourite "Water"
  When the person opens the add form
  Then "Category" offers "Uncategorised", "Food (favourite)", "Travel (favourite)", "Bills", "Home"
  And "Uncategorised" is preselected
  When the person chooses "Bills"
  Then "Sub-category" offers "None", "Water (favourite)", "Gas", "Internet"
  And "None" is preselected

Scenario: The edit form keeps the stored choice
  Given a transaction with "Home" and a person whose favourite is "Travel"
  When the person opens its edit form
  Then "Category" lists "Travel (favourite)" before "Home" and "Home" is selected

Scenario Outline: Mark from a transaction form
  Given the <form> form with "Bills" and "Electricity" chosen and typed amount, payee and note
  When the person activates the toggle "<toggle>"
  Then it is pressed, and the Categories page shows the same entry pressed
  And the chosen values, the typed values and focus on the toggle stay
  And the option of that entry now comes first and reads with "(favourite)"
  And no transaction is added or changed, and no transaction audit record is written
  Examples:
    | form | toggle                        |
    | add  | Favourite Bills               |
    | add  | Favourite Electricity, in Bills |
    | edit | Favourite Bills               |
    | edit | Favourite Electricity, in Bills |

Scenario: Unmark from a transaction form
  Given the chosen category is a favourite
  When the person activates its pressed toggle
  Then it is not pressed and the option returns to its place in name order

Scenario: The toggle follows the choice
  Given the add form
  Then with "Uncategorised" there is no favourite toggle
  When the person chooses "Bills"
  Then there is the toggle "Favourite Bills" and, with "None", no sub-category toggle
  When the person chooses the sub-category "Electricity"
  Then there is also the toggle "Favourite Electricity, in Bills"
  And changing the choice sends no mark request

Scenario: Cancelling the form keeps the mark
  Given the person marked "Bills" from the edit form
  When the person cancels the form
  Then "Bills" is still a favourite and the transaction is unchanged

Scenario: A mark does not make the edit stale
  Given the edit form is open
  When the person marks the chosen category and then saves a changed amount
  Then the save succeeds with no version conflict

Scenario: The entry was deleted while the form was open
  Given a form with a chosen entry that was deleted elsewhere
  When the person activates its toggle
  Then the list is read again, the controls show only what still exists and the typed values stay
  And the message reads "That category or sub-category no longer exists."
  And focus is on "Category" and nothing is saved

Scenario: No toggle where there is no choice to mark
  Then a balance adjustment form has no favourite toggle
  And when the categories cannot be read, the forms have no favourite toggle

Scenario: Keyboard
  Then the person can reach each toggle with Tab and change it with Space and with Enter
  And Enter or Space on a toggle does not submit the transaction form

Scenario: Accessibility
  Then each toggle is a button that exposes its accessible name and pressed or not pressed
  And the pressed and not pressed states differ in shape, not only in colour
  And the star itself is not read as text
  And there are zero axe violations in Firefox and Chromium for the categories page with marks on both
    levels, the member view, the add form and the edit dialog with marked and unmarked choices,
    and the entry-gone message

Scenario: Nothing private leaves the ledger
  Given two people and a category and sub-category with canary names
  When they are marked and unmarked, with a success and a refusal of each, and the forms are used
  Then no log line, span or metric attribute holds a canary name or a raw person id
  And no metric attribute holds a category or sub-category id
  And no audit row, problem body, URL, page title or web storage entry holds a canary name
  And no tenant-facing response holds a person id
```

## Quality targets

- WCAG 2.2 AA (NFR-04), including: state not by colour alone, non-text contrast of the star at least 3:1, target at least 24 by 24 CSS pixels. Zero axe violations in Firefox and Chromium (NFR-40). A Firefox axe crash on the new controls is brought to Marco (G0).
- NFR-103 (no mark refers to a deleted entry) and NFR-104 (names) apply.
- New rows NFR-105 (parallel and repeated marks) and NFR-106 (marks are private to the person) in `docs/requirements/nfr.md`.
- No new latency target.

## Test mapping (what G5 maps)

| Done-when part | Scenarios | Test level |
| --- | --- | --- |
| Marks and unmarks on the page | Story 1 | Contract, Integration, E2E |
| Marks in the transaction form; favourites first | Story 2 | Unit (ordering), E2E |
| Per person; two people and two tenants | "Favourites are per person", "Another space stays apart", "The person comes from the session only" | Integration, E2E |
| Count towards no limit | "count towards no limit", "above the limits" | Integration |
| Survive rename and move, go with a delete | the rename, move and delete scenarios | Integration |
| Parallel marks | the parallel scenarios (NFR-105) | Integration, 20 rounds |
| Zero axe violations | "Accessibility" | E2E |

## Out of scope

Ordering favourites by hand; favourites first on the Categories page or in the "Move" list; a favourites section, filter or search (EP-07); a star on transaction lines; suggested or automatic favourites; favourite payees or accounts; marking from the delete dialog or the starter set offer; seeing or setting another person's marks; removing marks on leaving or account closure (EP-10, EP-12); export (EP-11).

<!-- gate: G1 | verdict: PASS | issue: #463 -->
