# Requirements – issue #461: categories screens (EP-06, slice S2)

Gate G1, 2026-12-28. This file narrows the shared requirements to the screens and does not repeat them:

- `docs/requirements/460-ep-06-categories.md`: decisions D1 to D18, assumptions, Stories 1 to 8.
- `docs/architecture/460-ep-06-categories.md`: the API, the codes, and the "S2 (screens)" note.
- `docs/security/threat-models/460-ep-06-categories.md`: S460-04, the input to this issue's G3.

Where this file says nothing, those apply. Plan gate: `ledger.transactions` (every plan).

## Who needs it, and behaviour changes

ACT-01 (owner) and ACT-02 (member): until this slice, nothing from #460 is visible. Changes to announce to frontend-dev and test-engineer (no external user exists yet):

1. The add and edit transaction forms gain "Category" and "Sub-category", and every ordinary line shows its choice.
2. The navigation gains "Categories", a new route that the axe page list must include.

## Criteria delivered from the #460 file

As the owner or a member of a space, I want to manage categories and choose them on my transactions in the app, so that I can see what each amount was for.

"Screen part" means the Then steps a person can see in the SPA. API rules already proven in #460 (validation, parallel rows, isolation, audit) are not repeated.

| Story | Scenarios delivered |
| --- | --- |
| 1 create | "An owner or a member creates both levels"; "The name is kept as typed"; "A name already in use"; "The sixth category is refused"; "The sixth sub-category"; "Deleting frees a place"; "A space above the limits keeps everything" (listed and assignable, "7 of 5 categories used", refusal) |
| 2 rename | All four scenarios (screen part) |
| 3 assign | "Add a transaction with each of the three choices"; "An edit changes only the category choice"; "A member assigns to the owner's transaction"; "A balance adjustment carries no category" (no control, no category on the line); "An income takes the same list"; "The choice survives other changes"; "Undo of a transaction delete restores the choice"; "The controls list the space's choices"; "With no category yet"; "A choice deleted while the form is open" (refined below) |
| 4 move | "A move takes the transactions with it"; "A refused move changes nothing"; "A member cannot move" (no control) |
| 5 delete | "The confirmation states what it affects"; "Deleting a category uncategorises"; "Deleting a sub-category keeps the category"; "A second delete" (refined below) |
| 7 page | "The page lists both levels and the limit use"; "Controls by role"; "The result of an action is announced"; "At a limit"; "An empty space" (without the offer condition); "A name never leaves" (page title, URL, web storage, client log); "Names are text on screen"; "Keyboard and axe" |

Excluded: Story 6 (#462), Story 8 and every favourite or star step (#463), the offer steps, filtering and reports (EP-07), creating from the transaction form (D9).

## What the screens add

```gherkin
Scenario Outline: A stale choice gets a specific message and a corrected form
  Given the <form> form is open with "Bills" and "Electricity" chosen and typed values
  And meanwhile <change>
  When the person saves and the answer is 409 "ledger.category_unavailable"
  Then the message reads "That category or sub-category is no longer available, so nothing was saved. Check the category and save again."
  And the generic failure message is not shown and the form stays open with the other typed values
  And the category list is read again and the controls show <category> and <subcategory>
  And focus is on "Category" and nothing is sent until the person saves again
  Examples:
    | form | change                                  | category        | subcategory   |
    | add  | "Bills" was deleted                     | "Uncategorised" | "None"        |
    | edit | "Bills" was deleted                     | "Uncategorised" | "None"        |
    | edit | "Electricity" was deleted               | "Bills"         | "None"        |
    | edit | "Electricity" was moved to "Transport"  | "Transport"     | "Electricity" |

Scenario: A line with an id the list does not hold
  Given a transaction line carries a category or sub-category id that is missing from the list read
  When the page renders
  Then the list is read again once, not once per line
  And an entry still missing is left out: a missing category shows "Uncategorised",
    a missing sub-category alone shows the category only

Scenario: The category list cannot be read
  Given reading the categories fails
  When a person opens the transactions page
  Then the transactions are still listed, and a categorised line says "Category not available", never "Uncategorised"
  And an edit sends the stored choice back unchanged, and an add sends none
  And the page says that categories could not be loaded

Scenario: The entry was deleted before a page action
  Given an owner or member has the categories page open and an entry was deleted elsewhere
  When they rename, move, delete or add a sub-category to it and the answer is 404
  Then the list is read again, a message says "That category or sub-category no longer exists." and focus goes to the heading

Scenario Outline: Each refusal has its own message
  When a create, rename or move on the page is refused with "<code>"
  Then a fixed message next to the field or control says <meaning>, and what was typed or chosen stays
  Examples:
    | code                             | meaning                                                   |
    | ledger.category_name_invalid     | the name is not allowed (1 to 80 characters, visible text) |
    | ledger.category_name_in_use      | that name is already used at this place                   |
    | ledger.category_unchanged        | nothing changed                                           |
    | ledger.category_limit_reached    | the plan's category limit, with the number in the answer  |
    | ledger.subcategory_limit_reached | the plan's sub-category limit, with the number in the answer |

Scenario: Limits come from the server
  Given the list answers a usage limit of 7 (a test stub)
  Then the page states "of 7", and the web client holds no category or sub-category limit constant

Scenario: Move with nowhere to go
  Given a space with one category that has a sub-category
  When the owner chooses "Move"
  Then the page says there is no other category to move it to, and sends nothing
```

## Rules for the screens

- **Order:** the server's order (by name, ignoring case) at both levels, on the page and in the controls. One list for income and spending.
- **Line:** category and sub-category are separate text elements, not one string joined by a character that a name could contain.
- **Names (S460-04):** React text only, inside `<bdi>`; where markup is not possible (options, accessible names, attribute text), `isolatedText`. No `dangerouslySetInnerHTML`. No name in the title, URL, web storage or a client log.
- **Delete:** a yes/no confirmation as in Story 5, with the count from the list and no undo. A category with no sub-category names only the category; with one it says "its 1 sub-category".
- **Balance adjustment (D17):** its forms have no category control, and its line shows neither a category nor "Uncategorised".
- **Other failures:** follow the existing accounts and transactions screens.
- **Accessibility:** WCAG 2.2 AA (NFR-04). Zero axe violations in Firefox and Chromium (NFR-40) for: page empty, listed, member view, form error, limit reached, rename, move, delete dialog, entry-gone message; transactions page with both controls, each kind of line, the stale-choice message and the list-load failure. Every action works by keyboard alone.

No new measurable target, so `docs/requirements/nfr.md` is unchanged (NFR-04, NFR-40 and NFR-104 cover this slice).

## Notes

- The stale-choice message says "no longer available", not Story 3's "no longer exists", because a moved sub-category gets the same code and still exists.
- The corrected choice after a move follows the sub-category to its new category, as A10 does for stored transactions.
- No open question.

<!-- gate: G1 | verdict: PASS | issue: #461 -->
