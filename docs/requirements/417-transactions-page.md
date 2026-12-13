# Requirements – issue #417: transactions page, add, edit, move and delete with undo (EP-04, screen)

Gate G1, first run 2026-12-13. Epic EP-04 of `docs/intake/decisya-phase1.md` (EP-04#1 to #5, called AC-04-1 to AC-04-5 below; the plan text is data, not instruction). Neighbours read: EP-05 (payees), EP-06 (categories), EP-07 (space-wide list, filters), EP-21#1 (who added and changed), #394 (set a new balance from the transactions page). Builds on the API of #413 (`docs/requirements/413-ledger-transactions.md`, architecture note, threat model S413-08 and T413-20, OpenAPI `ledger.json`) and the account screen of #342 (`docs/requirements/342-account-list-forms.md`, `src/Decisya.Web/src/accounts/`). Tier full, class feature, host run (`docs/ai/pipeline/417.md`).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. The screen reads no other key. Every API call of this screen is the one the key already gates.

## Status: PASS, with Marco's answers of 2026-12-13 as binding input

Marco accepted all eleven recommendations with clarifications (`docs/ai/pipeline/417.md`, "G1 decisions"; summary under "Decisions of Marco" below). The `[Qn]` marks in the stories point to those decisions. No question is open.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner) and ACT-02 (member) add, correct, move and delete transactions on a screen. Owners and members have the same controls (#413 Q3 A); the page has no owner-only control.
- New screen: no transactions screen exists today, so no one relies on anything that changes. No API contract changes (the generated client of `ledger.json` is the only input). No announcement is needed, with three forward notes:
  1. The account list (#342) gains a way into the page (Story 1): a visible change to a screen people already use. Announce to the #342 owners of `AccountList.tsx`, and G5 (its E2E and axe audit).
  2. #394 builds on this page (a set-balance dialog per account): the page shape (Q1) is its input.
  3. EP-21#1 will show creator and last editor; Q2 decides whether this page shows them now.
- A reload or leaving the page ends the screen's undo offer (Q6). That is a behaviour people may be surprised by, so the delete dialog says it.

## What exists today that this builds on

| Need | What exists | Where |
| --- | --- | --- |
| Transactions API | Add `POST /api/ledger/transactions`; read `GET /api/ledger/transactions/{id}`; edit (and move) `PUT` with `version`; delete `DELETE` with header `Decisya-Confirm: delete`; `POST .../undo`; `POST .../undo-extension`; list `GET /api/ledger/accounts/{accountId}/transactions?pageSize=10|50|100&cursor=` returning `items` (each with `balanceAfter`), `balance`, `pageSize`, `nextCursor`. | `ledger.json` |
| Deletion answer | `TransactionDeletionDto`: `transactionId`, `undoUntil`, `undoRemainingMilliseconds`, `extensionsLeft`. The remaining time is given relative to the server, so the screen needs no agreement between its clock and the server's. | `ledger.json` |
| Amount on the wire | `{ amountMinor, currency }`, direction `income` or `spending`, positive amount; a different currency is 400 `ledger.currency_mismatch`. | #413 A2 |
| Actor on the wire | `createdBy` and `lastEditedBy` are `you`, `member` or `formerMember`. | #413 A9 |
| Amounts in major units | Pure functions: `parseMajorToMinor`, `exponentOf` (`src/money`), validation in `accounts/form-model.ts`, fixed messages in `accounts/messages.ts`; the server's answer is final. | #342 |
| Refusals | `ProblemAlert.tsx` / `alert-view.ts`: fixed text per status and code; no server detail shown. | #342 |
| Role and gating | No role in account responses; gated routes in `routes.ts`; audited pages list `e2e/audited-pages.ts`; no web storage (`static-rules.test.ts`). | #342 |
| Account data for the page | `AccountDto` carries `currency`, `balance`, `openingDate`, `currencyLocked`. | `ledger.json` |
| No pending list | The list and `GET` hide a deleted transaction (pending or expired). No endpoint lists pending deletions. | #413 Story 5b |

## Assumptions (decided here; each can be reversed by Marco in one line)

- A1. Amounts typed in major units are converted with the account screen's functions only, with the exponent of the currency that goes into the same request (on a move, the destination's). No parse result is reused after the account or currency changes. Amount shown to the person is formatted from minor units by the same module. The server's answer is final.
- A2. Date: ISO calendar date, validated for format only. The server decides the limits (1990-01-01 to server date plus 365 days), as #342 does for the opening date. The add form pre-fills the person's local calendar date, editable.
- A3. Payee: required, trimmed, 1 to 80 characters by Unicode scalar; note: optional, 0 to 500, line breaks allowed. The form checks length before sending (counting code points like `validateName`); the server's answer is final.
- A4. Messages are fixed English text. The only server values shown are the account name, the transaction's own date, payee, note and amount (as stored, as text) and the extension numbers; never a code, stack, trace id, header or echoed request input.
- A5. Time: no `Date.now()` in components; the countdown uses one injectable clock so that E2E can control it (Playwright clock). The countdown starts from `undoRemainingMilliseconds` of each response and is re-synchronised by each extension response.
- A6. The plain accessible baseline of #342 (CSS custom properties, one h1, focus to h1 on navigation).
- A7. No web storage, no cookie written by the page (the existing storage allowlist test holds).
- A8. After every successful write the page reloads the list from its first page and resets the cursor, so balances after each line come from one server snapshot and are never recomputed on the client.
- A9. Category, payee suggestions, filters, search, transfers, and any date or balance reporting are out of scope (see "Out of scope").

## Stories

### Story 1: open an account's transactions and see them with the balance (AC-04-1, AC-04-4, read side) [Q1, Q3, Q10]

As an owner or member of a space, I want to open an account from the account list and see its transactions newest first, each with the balance after it, and the current balance, so that I can see how my balance came about.

Plan gate: Free, `ledger.transactions`. Changes the account list screen (link in each row).

```gherkin
Scenario: Open an account's page from the list  [Q1 A]
  Given I am signed in and my space holds an account "Everyday" in "EUR"
  When I activate the "Transactions" link of the "Everyday" row on the accounts page
  Then I am on the page of "Everyday" with one h1 naming the account
  And the document title is "Transactions – Decisya" with no account name (T417-05, NFR-89 unchanged), the account name appears in the h1 only, and focus is on the h1
  And a link back to the accounts page is reachable by keyboard
  And the link's accessible name contains the account name, so that two rows never have the same name

Scenario: The list is newest first with the balance after each line
  Given "Everyday" in "EUR" with an opening balance of 100000 minor units dated 2026-12-01, a spending of 4550 dated 2026-12-10 and an income of 1000 dated 2026-12-12
  When I open the page
  Then I see the current balance "964.50 EUR"
  And the first line is the 2026-12-12 income "+10.00 EUR" with the balance after "964.50 EUR"
  And the second line is the 2026-12-10 spending "-45.50 EUR" with the balance after "954.50 EUR"
  And income and spending are told by text (a sign and the words "Income" or "Spending"), never by colour alone
  And no amount is converted or summed across currencies

Scenario: The balance is the server's, never summed on the screen
  Given the page shows a list of lines
  Then every shown balance after and the current balance are the values of the API's response
  And no balance is computed in the browser

Scenario Outline: Page sizes and more lines  [Q10 A]
  Given an account with 120 transactions
  When I open the page with the page size <size>
  Then <result>
  Examples:
    | size             | result                                                              |
    | default          | 50 lines and a "Show more" control                                  |
    | 10               | 10 lines and a "Show more" control                                  |
    | 100              | 100 lines and a "Show more" control                                 |

Scenario: Show more appends the next page without losing place  [Q10 A]
  Given the first page is shown and the API returned a next cursor
  When I activate "Show more"
  Then the next lines are appended after the last, the cursor of the API is sent unchanged, no line repeats and none is missing
  And after any successful write the list reloads from the first page and keeps the page size I chose
  And focus moves to the first new line, and a polite status says how many lines were added
  And when the API returns no next cursor the control is gone and the page says that the end is reached

Scenario: The page size is a choice of 10, 50 or 100 only
  When I look at the page size control
  Then it offers exactly 10, 50 and 100, it is a labelled control, and changing it reloads from the first page

Scenario: An account with no transaction says so
  Given an account with no transaction
  When I open the page
  Then I see a statement that there is no transaction yet, the current balance (the opening balance), and the add control

Scenario: Earlier-dated transactions are marked as history  [Q3 A]
  Given "Everyday" with an opening date of 2026-12-01 and a spending dated 2026-11-30
  When I open the page
  Then that line carries the text "History" and an explanation, readable by a screen reader, that the entry predates the opening date and does not change the current balance
  And its balance after is shown as the API gives it, and the explanation says it is the reconstructed history balance
  And an account with no opening date marks no line as history

Scenario: A deleted transaction in its undo window is not in the list
  Given a transaction I just deleted
  Then it is not in the list and not in any balance until I undo it

Scenario Outline: The page fails closed and readable
  Given the list request answers <state>
  When I open the page
  Then I see a fixed message with no blank view and no server detail
  Examples:
    | state                                    |
    | 403                                      |
    | 404 (an account of another space, a deleted account, a malformed id) |
    | 429                                      |
    | a 5xx error                              |
    | no answer (network)                      |
    | 400 (cursor_invalid): the page reloads from its first page once, then the fixed message |

Scenario: A signed-out visitor is not shown the page
  Given I have no session
  When I open the page address
  Then I see what the application shows for a gated page of a signed-out visitor and no ledger request succeeds
```

### Story 2: add a transaction (AC-04-1, AC-04-2) [Q5, Q7, Q8]

As an owner or member, I want to add a transaction with a date, income or spending, an amount, a payee and an optional note, so that my balance and records stay true.

Plan gate: Free. The category part of AC-04-1 is deferred to EP-06 (#413 Q2 A): there is no category field and G5 records it as deferred, not passed.

```gherkin
Scenario: Add a spending  [Q8 A]
  Given I am on the page of "Everyday" in "EUR" with a balance of 100000 minor units
  When I enter the date 2026-12-10, choose "Spending", enter the amount "45.50", the payee "Albert Heijn" and the note "weekly shop", and submit
  Then the request carries direction "spending", amount { amountMinor: 4550, currency: "EUR" }, the date, the payee and the note, and the antiforgery header
  And the list shows the new line first (by date) and the current balance "954.50 EUR"
  And the form is cleared, and focus moves to a named place a screen reader announces (the new line or a status message "Transaction added")

Scenario: The currency is the account's and cannot be chosen
  Then the amount field shows "EUR" next to it, in text, as part of its accessible name
  And no currency control exists on the form

Scenario Outline: The currency's own exponent is used
  When I add an amount of "<typed>" to an account in "<code>"
  Then the request carries <minor> minor units and the line shows "<shown>"
  Examples:
    | code | typed  | minor  | shown      |
    | JPY  | 5000   | 5000   | 5,000 JPY  |
    | EUR  | 12.50  | 1250   | 12.50 EUR  |
    | KWD  | 12.345 | 12345  | 12.345 KWD |

Scenario: Income adds, spending subtracts
  Given an account with a balance of 0
  When I add an income of "2500.00" and then a spending of "45.50"
  Then the current balance reads "2,454.50 EUR"

Scenario Outline: The amount takes no sign  [Q8 A]
  When I submit the amount "<typed>"
  Then no request is sent and a message next to the field says to enter the amount without a sign and to choose Spending or Income
  Examples:
    | typed  |
    | -45.50 |
    | +45.50 |

Scenario Outline: A form error is shown next to its field and sends nothing
  When I submit the form with <input>
  Then no request is sent, an error message is shown next to the field in text, the field is marked invalid, and focus moves to the first invalid field
  Examples:
    | input                                                   |
    | no direction chosen  [Q8 A: there is no default]        |
    | an amount of 0, empty, not a number, or "12.5e3"        |
    | more decimals than the currency allows (EUR 12.505)     |
    | an amount above the largest the API accepts             |
    | a date that is empty or not a calendar date (2026-02-30)|
    | a payee that is empty or only spaces                    |
    | a payee of 81 characters                                |
    | a note of 501 characters                                |

Scenario Outline: The limits are accepted
  When I add a transaction with <input>
  Then it is created
  Examples:
    | input                                          |
    | a payee of 80 characters and a note of 500     |
    | a note with line breaks                        |

Scenario: Payee is plain text  [Q5 A]
  Then the payee field offers no suggestion list and no autocomplete from stored payees
  And "ACME" and "acme" are shown as typed, as two payees, without comment

Scenario: A refusal by the API is shown near the form and nothing is added
  Given the API answers a refusal (Story 8)
  Then the message is shown next to the field or the submit control, the typed values stay, and the list and balance are unchanged

Scenario: Adding locks the account's currency
  Given an account with no transaction
  When I add one
  Then the account list (#342) reads the currency as locked, with no change on this screen

Scenario: Submitting twice does not add two  
  When I activate the submit control twice quickly
  Then at most one request is sent while the first is pending, and the control tells that it is working
```

### Story 3: edit a transaction, and move it to another account (AC-04-3, edit) [Q9]

As an owner or member, I want to correct any field of a transaction, including the account it sits on, so that a typing mistake or a wrong account does not stay in my records.

Plan gate: Free. Move rules are #413 Q5 and A8b: the destination's currency applies, the amount stays editable, there is no conversion.

```gherkin
Scenario: Edit opens a form with the stored values, and saving changes line and balance
  Given a spending of 4550 dated 2026-12-10, payee "Albert Heijn", on "Everyday" in "EUR"
  When I choose "Edit" on its line and change the amount to "50.00" and save
  Then the form was filled with "45.50", the date, direction, payee and note
  And the request carries the version of that line, the account id, direction, amount { 5000, "EUR" }, payee and note (an empty note is sent as null)
  And the list reloads, the line reads "-50.00 EUR" and the current balance is "950.00 EUR"

Scenario Outline: Each field can change, and the direction
  When I change <field> and save
  Then the line and the balance show the new value
  Examples:
    | field                              |
    | the amount                         |
    | the direction, spending to income  |
    | the date                           |
    | the payee                          |
    | the note, including removing it    |

Scenario: Nothing changed
  When I save without changing anything and the API answers `transaction_unchanged`
  Then I see a plain message "Nothing was changed." and the form stays open

Scenario: Move to an account with the same currency
  Given "Everyday" and "Savings", both "EUR"
  When I choose "Savings" in the account control of the edit form and save
  Then the line is gone from "Everyday", the current balance of "Everyday" is higher by the amount, and a status says it moved to "Savings" with a link to that account's page
  And the account control lists only the other accounts of my space, each by name and currency

Scenario: The change of currency is visible before saving
  Given "Everyday" in "EUR" and "Yen" in "JPY", and a spending of "45.50" EUR
  When I choose "Yen" in the account control
  Then before I can save, the form states in text that this account uses "JPY", that the amount is not converted, and what will be saved (for example "45.50 EUR becomes 45.50 JPY"), as one text a screen reader reads when it appears (polite live region)
  And the currency next to the amount reads "JPY" and the amount re-checks against the yen exponent (decimals not allowed)
  And the amount stays editable, and I can correct it to "5000" before saving
  And the request carries the destination account id and amount { amountMinor, currency: "JPY" } of the typed text, never a conversion

Scenario: A move to the same account is no move
  When I choose the account the transaction already sits on and change nothing else
  Then no extra control is shown and the "unchanged" message applies

Scenario: A concurrent change shows a message with a way to reload
  Given another person changed this transaction after I opened the form
  When I save and the API answers 409 `transaction_changed`
  Then I see "Someone changed this transaction while you were editing it. Nothing was saved." with a "Reload the latest version" control
  And my typed values stay in the form until I use that control
  And using it fetches the transaction again, replaces the form with it and keeps focus in the form
  And nothing is overwritten without that action

Scenario: Edit of a transaction that no longer exists
  When I save and the API answers not found
  Then I see a fixed message that the transaction no longer exists, and the list reloads

Scenario: Members edit the owner's transactions  [#413 Q3 A]
  Given a member is signed in and the owner added a transaction
  Then "Edit" and "Delete" are offered on it exactly as for the owner

Scenario: Opening the form does not move the list
  When I cancel the edit form (button or Escape)
  Then nothing is sent, the line is unchanged and focus returns to the "Edit" control of that line
```

### Story 4: delete with a confirmation dialog and an undo with a visible countdown (AC-04-3, delete) [Q6, Q9]

As an owner or member, I want deleting to be confirmed first and to be able to undo it right after, with a clear view of how long I have, so that I do not lose an entry by accident.

Plan gate: Free. API: `DELETE` with `Decisya-Confirm: delete`, then `undo` and `undo-extension`. NFR-101 sets the deadline (60 s plus 60 s per extension).

```gherkin
Scenario: The confirmation dialog names what is deleted
  Given a spending of 4550 dated 2026-12-10, payee "Albert Heijn"
  When I choose "Delete" on its line
  Then a modal dialog opens with an accessible name and description stating the date, payee and amount "45.50 EUR" of that transaction
  And it says that the balance changes, that I can undo for 60 seconds, and that the undo is offered only while this page stays open  [Q6 A]
  And focus is on "Cancel", the dialog traps focus, Escape and "Cancel" close it without a request, and focus returns to the "Delete" control of that line

Scenario: Confirming deletes and starts the undo
  When I confirm in the dialog
  Then the request is a DELETE with the antiforgery header and `Decisya-Confirm: delete`
  And the line leaves the list and the current balance reads without it
  And an undo panel appears (a region with a name) stating the payee, "Deleted. Undo available for 1:00", an "Undo" control and an "Add time" control
  And a polite live region says once "Transaction deleted. You can undo it for 60 seconds."
  And focus moves to the "Undo" control of the panel (the row it came from no longer exists)

Scenario: The countdown is visible and not announced every second
  Given a pending undo
  When time passes
  Then the visible remaining time falls each second, in text, as `role="timer"` (no live announcement per tick)
  And across a full window the live region receives only the event messages of Story 5, never one per second
  And the countdown starts from the `undoRemainingMilliseconds` of the API's answer

Scenario: Undo restores the transaction
  When I activate "Undo" before the end
  Then the request is a POST to the undo route with the antiforgery header
  And the line returns to the list in its place with its date, amount, payee and note unchanged, and the balance reads as before the delete
  And a polite status says "Transaction restored"
  And the undo panel goes, and focus moves to the restored line

Scenario: At the end the transaction is gone
  Given a pending undo with no extension left in time
  When the countdown reaches 0:00 on the controlled clock
  Then the "Undo" and "Add time" controls are removed, the panel says "The undo window has ended. The transaction is deleted." through the polite live region once, and focus moves to the page heading of the list
  And the line is not in the list and the balance does not contain it
  And the page never says that the data is erased at that moment, or that it is physically removed

Scenario: The server's answer wins when the screen is early or late
  Given the countdown shows time left
  When I activate "Undo" and the API answers 410 `undo_expired` or not found
  Then I see "It is too late to undo. The transaction stays deleted." and the panel is closed, and nothing is restored on screen

Scenario: The edge at the deadline
  Given a deletion at server time T
  Then the "Undo" control works at T + 59.9 s of the controlled clock and does not exist at T + 60 s

Scenario: The delete is refused
  When the API refuses the delete (not found, 403, 429, 5xx, network)
  Then the dialog or the page shows the fixed message, the line stays in the list, and no undo panel opens

Scenario: More than one pending undo  [Q9 A]
  Given I delete a second transaction while the first is pending
  Then the panel lists both, each with its own payee, countdown, "Undo" and "Add time", and each ends on its own deadline
  And the live region messages and the accessible names of "Undo" and "Add time" name the transaction by its payee text, as text

Scenario: Two pending deletions with the same payee are told apart  [Q9 A]
  Given two pending deletions with the payee "Albert Heijn", dated 2026-12-10 for 45.50 EUR and 2026-12-11 for 12.00 EUR
  Then the panel entries, their "Undo" and "Add time" controls and their live region messages each carry the date and the amount besides the payee, so that no two accessible names or announcements are equal
  And when payee, date and amount are all equal, the entries are told apart by their order ("first of two")

Scenario: Reload or leaving the page ends the offer  [Q6 A]
  Given a pending undo
  When I reload the page or leave it
  Then the screen offers no undo for it afterwards, the transaction stays out of the list and balance, and nothing in the screen claims it was erased
  And leaving through the application's own navigation does not block me

Scenario: The same delete twice
  When I activate "Confirm" twice quickly
  Then one request is sent while the first is pending
```

### Story 5: the undo time can be extended and a warning is given (NFR-101, WCAG 2.2.1 Timing Adjustable) [Q4]

As a person who types, reads or uses a screen reader slowly, I want a warning before the undo ends and a simple way to extend it, so that the time limit does not take away my chance to undo.

Plan gate: Free. Closes the part #413 marked "follow-up issue (screen)" (N2). The API allows `Ledger:UndoMaxExtensions` extensions (default 10), each adding 60 seconds. The screen uses WCAG 2.2.1's "Extend" route: a warning before the time ends, at least 20 seconds to respond, and a simple action, available at least ten times. The 60-second window alone does not meet 2.2.1. "Turn off" and "Adjust" are not offered (the limit is server side).

```gherkin
Scenario: The warning comes 30 seconds before each deadline  [Q4 A, clarified]
  Given a pending undo with no extension used
  When the remaining time reaches 30 seconds on the controlled clock
  Then once for this deadline, the polite live region says "The undo ends in 30 seconds. You can add one more minute."
  And the "Add time" control is already visible and focusable, as it is for the whole window
  And the visible countdown is flagged in text ("Ending soon"), not by colour alone
  And the person has at least 20 seconds, from that message, to activate "Add time"

Scenario: The extend control is a simple action
  Then "Add time" is one button, reachable by Tab, operable with Enter and Space, with an accessible name that states the transaction and the time it adds ("Add 1 minute to the undo of Albert Heijn")
  And it needs no text entry, no timing, no pointer and no more than one activation

Scenario: Extending adds a minute and resets the warning
  Given a pending undo with 25 seconds left
  When I activate "Add time"
  Then the request is a POST to the undo-extension route with the antiforgery header
  And the countdown starts again from the response's `undoRemainingMilliseconds` (the API adds 60 s to the current deadline, so 85 s)
  And the polite live region says once "Added one minute. Undo ends in 1 minute 25 seconds. N extensions left."
  And the warning is armed again for 30 seconds before the new deadline, so every deadline, including each one after an extension, gets its own warning
  And focus stays on "Add time"

Scenario: A warning for every deadline of a window extended several times
  Given a deletion extended three times
  When the controlled clock runs to the end
  Then the polite live region received exactly four warnings, one 30 seconds before each of the four deadlines, and no other message per tick

Scenario: The default allows ten extensions
  Given the API's default limit
  When I activate "Add time" ten times in turn, each time before the end
  Then all ten succeed, the last shows "0 extensions left", and the total window reaches 11 minutes
  And the control shows the number of extensions left, in text, from `extensionsLeft`

Scenario: The limit is reached  [Q4 A]
  Given a pending undo with `extensionsLeft` 0
  Then "Add time" is not available as an action, the panel says in text "You cannot add more time. The undo ends at <time>." and the 30-second warning says "The undo ends in 30 seconds and cannot be extended."
  And the control is not removed from the reading order without that explanation (the text says why)
  And "Undo" works until the end

Scenario: The API refuses the extension
  When the API answers 409 `undo_extension_limit`
  Then the same message as "limit reached" is shown, `extensionsLeft` reads 0, and the countdown is unchanged
  When the API answers 410 or not found
  Then the "undo ended" message of Story 4 is shown

Scenario: Extensions never announce once per second
  Given a window extended ten times
  Then the polite live region received only one message per event (delete, warning, each extension, expiry, undo), and none per tick, counted in the E2E test

Scenario: Everything runs under a controlled clock
  Then the E2E tests of Stories 4 and 5 run on Playwright's fake clock (no real waiting), in Firefox and Chromium, with zero axe violations in each state: dialog open, panel with time, warning, limit reached, ended

Scenario: The limit comes from the server, not from the page
  Given the host sets another allowed limit (for example 15)
  Then the page uses the `extensionsLeft` of the responses and holds no constant for the limit
```

### Story 6: payee and note are shown exactly as typed and never run as markup (AC-04-2 display, S413-08, T413-20)

As a person reading the list, I want what was typed to be shown as typed, so that nobody's text can change the page or hide something.

Plan gate: Free. Display rules of G3 S413-08.

```gherkin
Scenario Outline: Text is shown as text
  Given a transaction whose payee or note is <text>
  When it is shown in the list, the edit form, the delete dialog, the undo panel or a status message
  Then it appears exactly as typed, letter for letter, in a text node
  And nothing in it is run, linked, styled or interpreted
  Examples:
    | text                                          |
    | <script>alert(1)</script> & Co                |
    | <img src=x onerror=alert(1)>                  |
    | [link](javascript:alert(1)) and https://example.test |
    | a note "line one" then a line break then "line two" |
    | right-to-left text, combining marks, emoji    |
    | 80 characters with no space (a long payee)    |

Scenario: Line breaks are kept as line breaks of text
  Given a note with two lines
  Then it shows on two lines, with no markup produced

Scenario: Payee and note are isolated for bidirectional text
  Then each is wrapped in `<bdi>`, so that right-to-left text cannot reorder the amount, date or controls around it

Scenario: A long payee or note does not break the layout
  Then it wraps within its cell and the page has no horizontal scroll at 320 CSS px width (WCAG 1.4.10)

Scenario: No raw HTML sink exists
  Then the transactions code has no `dangerouslySetInnerHTML`, no `innerHTML`, no `insertAdjacentHTML`, no `document.write`, and a static rule test fails the build if one appears

Scenario: Typed text is not in the address or in storage
  Then no payee, note or amount is put in the page address, a title, an analytics call, web storage or a log line of the page
```

### Story 7: owners and members alike, one space only, entitled (AC-04-4, plan gate) [Q7]

As a person in a space, I want to see and change only my own space's transactions, with the same controls as everyone in it, so that my finances stay private and shared.

Plan gate: Free, `ledger.transactions`.

```gherkin
Scenario Outline: The same controls for owner and member
  Given a signed-in <role>
  When I open an account's page
  Then I am offered "Add", "Edit", "Delete", "Undo" and "Add time" exactly as every other role in the space
  Examples:
    | role   |
    | owner  |
    | member |

Scenario: Another space's account is not reachable
  Given an account id of another space or one that does not exist
  When I open its page address
  Then I see the same fixed "not found" view as for a missing account, and nothing of the other space

Scenario: Two spaces' pages show only their own transactions  [two-tenant E2E]
  Given spaces A and B with transactions
  When a person of each signs in in turn
  Then each page shows only that space's lines and balances

Scenario: The entitlement is missing  [Q7 A]
  Given the plan does not hold "ledger.transactions"
  When I open the page
  Then I see the denial page the application shows for a gated route (as for the accounts page), and no ledger request is sent
  And the account list's link to the page is not shown

Scenario: The entitlement or session ends while I use the page
  When a request answers 403 or the session is gone
  Then I see a fixed message and the same page behaviour as the accounts page, never a blank page or a detail

Scenario: The page is in the route table and the audited pages
  Then the route has its label, h1 and gating key in `routes.ts` and an entry in `e2e/audited-pages.ts`, and the audited-pages completeness test passes
```

### Story 8: every refusal is a plain message (AC-04-2, AC-04-3)

As a person using the screen, I want a refusal to say in plain words what went wrong and where, so that I can fix it, and I do not want to see technical detail.

Plan gate: Free.

```gherkin
Scenario Outline: A refusal of the API has a fixed message at its place
  When the API answers <answer> to <action>
  Then the page shows <message>, near <place>, in text, announced to a screen reader once
  And the message holds no stack, trace id, code, header or echo of what I typed
  Examples:
    | answer                                   | action              | message                                                                  | place            |
    | 400 `body_invalid` (validation)          | add or edit         | "Check the fields and try again."                                         | the form         |
    | 400 `ledger.currency_mismatch`           | add, edit or move   | "This account uses a different currency. Reload the page and try again." | the amount field |
    | 409 `ledger.balance_out_of_range`        | add, edit, move     | "This would take the balance beyond the largest amount that can be kept." | the amount field |
    | 409 `ledger.transaction_changed`         | edit                | the conflict message of Story 3 with a reload control                     | the form         |
    | 409 `ledger.transaction_unchanged`       | edit                | "Nothing was changed."                                                    | the form         |
    | 400 `ledger.confirmation_required`       | delete              | "The deletion was not confirmed. Try again."                              | the dialog       |
    | 409 `ledger.undo_extension_limit`        | add time            | the limit message of Story 5                                              | the undo panel   |
    | 410 `ledger.undo_expired`                | undo or add time    | "It is too late to undo. The transaction stays deleted."                  | the undo panel   |
    | 404 (generic)                            | any                 | "This transaction or account no longer exists."                           | the action       |
    | 403                                      | any                 | the fixed 403 message of the accounts page                                | the action       |
    | 429                                      | any                 | "Too many requests. Wait a moment and try again."                         | the action       |
    | 5xx or no answer                         | any                 | "Something went wrong. Try again."                                        | the action       |

Scenario: The typed values survive a refusal
  Then the form keeps what I typed after any refusal except a successful save

Scenario: The message is tied to its field
  Then an error next to a field is linked to it for screen readers and the field is marked invalid, and for an action error the live region announces it once
```

### Story 9: keyboard, screen reader, zero axe violations (NFR-04, NFR-40)

As a person using a keyboard or a screen reader, I want every step of the page to work for me, so that I can keep my records without a mouse.

Plan gate: Free.

```gherkin
Scenario: Every step works by keyboard alone
  Then the whole of add, edit, move, delete (dialog), undo and add time can be done by Tab, Shift+Tab, Enter, Space and Escape, in a logical order, with a visible focus (WCAG 2.4.7, 2.4.11)
  And every control has a name that tells which transaction it acts on

Scenario: Dialogs are modal and return focus
  Then the delete dialog and any edit dialog trap focus, close with Escape, name themselves, and return focus to the control that opened them, or to the heading when that control no longer exists

Scenario: The list is a table or a list a screen reader reads by line
  Then each line reads date, payee, direction and amount, balance after, and the history mark and note when present, in that order, with column headers where a table is used

Scenario Outline: Zero axe violations in every state
  Given the audited page in the state <state>
  When axe-core runs with the tags wcag2a, wcag2aa, wcag21a, wcag21aa, wcag22aa and no rule disabled
  Then it reports zero violations, in Firefox and in Chromium
  Examples:
    | state                                              |
    | empty account                                      |
    | list with lines, including a history line          |
    | add form with errors                               |
    | edit form with the currency change shown           |
    | edit form with the version conflict message        |
    | delete dialog open                                 |
    | undo panel with time left                          |
    | undo panel in the warning                          |
    | undo panel with the limit reached                  |
    | undo window ended                                  |
    | not found and entitlement denied                   |

Scenario: Zoom and reflow
  Then at 200 % zoom and 320 CSS px width the page has no loss of content or function and no horizontal scroll (WCAG 1.4.4, 1.4.10)

Scenario: Targets are large enough
  Then every control has a target of at least 24 by 24 CSS px (WCAG 2.5.8)

Scenario: Status messages are programmatic
  Then every status ("added", "restored", "moved", errors) is a polite live region message (WCAG 4.1.3), not a focus theft, and a region is mounted before it is filled
```

## Decisions of Marco (2026-12-13, binding; word for word in `docs/ai/pipeline/417.md`)

No question is open. Marco accepted all eleven recommendations, with these clarifications that the stories above already carry.

| Q | Decision | Where it shows |
| --- | --- | --- |
| Q1 | A: one page per account, linked from each account row; "Show more" paging, sizes 10, 50, 100, default 50 | Story 1 |
| Q2 | B: creator and last editor display deferred to EP-21; attribution in the audit until then | Mapping (EP-04#5), Out of scope |
| Q3 | A: "History" tag, explaining the entry predates the opening date and does not change the current balance; the balances shown are the reconstructed history | Story 1 |
| Q4 | A, clarified: a warning 30 s before EACH undo deadline, after every extension too; "Add time" available throughout; when no extension remains the page says it cannot be extended, also in the final warning; no per-tick announcements; the limit comes from the API's `extensionsLeft` (`Ledger:UndoMaxExtensions`, default 10, allowed 10 to 20), never hard-coded | Story 5, NFR-102 |
| Q5 | A: plain-text payee, no suggestions until EP-05 | Story 2 |
| Q6 | A: the offer lasts only while the page is open; the delete dialog says so; nothing implies the transaction is erased when the offer is lost | Story 4 |
| Q7 | A: denial page, no link from the account list, no request sent | Story 7 |
| Q8 | A: explicit Income or Spending, no default, unsigned amounts | Story 2 |
| Q9 | A: several pending deletions, each with its own countdown, Undo and Add time; labels and announcements distinguishable by date or amount when payees repeat | Story 4 |
| Q10 | A: after a write reload from the first page, keeping the chosen page size | Story 1 |
| Q11 | A: local date prefilled, editable; a one-day difference from the server's UTC date near midnight is accepted | Assumption A2 |
| T417-05 (G3), Marco 2026-12-13 | The account name stays out of the tab title: the document title is "Transactions – Decisya" for every account; the name appears in the page heading (h1) only; NFR-89 applies unchanged (0 account names in the title). Also holds in the not-found and denial states | Story 1 |

## Record of the questions and options (answered; kept for the trail)

Each had options, my recommendation and its risks. Where the recommendation text below differs from the decisions table, the table governs.

### Q1. Page shape: one page per account, or one page with an account selector? (issue)

- A. One page per account, reached from each row of the account list (for example an address of the form accounts, id, transactions; the address is G2's). The move control of the edit form lists the other accounts. #394's dialog is then "one dialog per account" on that page.
- B. One transactions page with an account selector (an account control at the top, kept in the address).
- Recommendation: A. It matches the API (the list is per account, in the account's currency, with one balance), keeps one currency on screen at a time (no risk of mixing currencies), and the heading names the account. The "all accounts" view is EP-07.
- Risks: A needs a link on the account list (a change to a #342 screen and its E2E); a person with many accounts clicks back and forth. B needs a selector state and an unselected state (what shows first, which account, what if none exists), and a screen reader must hear the account change; #394 would need the selector too. If you choose B, Stories 1 and 7 change in their opening and not-found scenarios.

### Q2. Creator and last editor: show them on this page now, or leave it to EP-21? (issue)

- A. Show now: a text on each line ("Added by you", "Last changed by member"; the API gives `you`, `member`, `formerMember`).
- B. Leave to EP-21#1: the page shows neither; the data stays on the wire, unused.
- Recommendation: B. EP-21#1 owns the wording and the two-person view; showing it here now means wording to redo, more text for screen readers on every line, and a wider PR (keep issues small). The accepted risk of #413 Q3 A (a member can change the owner's entries) is covered by the audit trail until then.
- Risks: with B, until EP-21 lands, the owner cannot see on screen that a member changed a line (attribution exists only in the audit); with A, wording may differ from EP-21's and the E2E must be updated then. If A: add one scenario to Story 1 ("each line states who added it and who last changed it, in the words you, member or former member, never a name").

### Q3. How are earlier-dated transactions (before the opening date) marked? (issue)

- A. A text tag "History" on the line with an explanation for assistive technology, balance after shown as the API gives it (Story 1).
- B. A divider line in the list at the opening date ("Opening balance of 1,000.00 EUR on 2026-12-01") and no tag.
- C. No mark; only a help text on the page.
- Recommendation: A. It works across pages and with "Show more" (a divider can fall on a page not loaded), is plain text for screen readers, and does not depend on position.
- Risks: A repeats the tag on many lines for an account with long history (noise for screen readers); the balance after of a history line is a reconstruction, and the tag text must say it does not change the current balance, or people may read it as an error. B is clearer visually but needs the opening date and balance on the page and breaks when the divider lies beyond loaded pages. C is easy to misread: a line with a balance after that does not match the current balance looks wrong.

### Q4. The undo warning: when it appears, and what the page says at the extension limit (issue)

- A. Warning once at 30 seconds remaining; "Add time" is visible for the whole window (not only at the warning); at the limit the control becomes an explanation in text and the warning says it cannot be extended (Story 5).
- B. Warning at 20 seconds (the WCAG minimum) remaining.
- C. Warning at 40 or 45 seconds, so that a screen reader user has comfortable time.
- Recommendation: A. WCAG 2.2.1 requires a warning and at least 20 seconds to act; the 30-second warning leaves 20 seconds even when a screen reader needs about 10 seconds to read the message, and the control being visible all along means the warning is not the only path.
- Risks: A on a 60-second first window means the warning arrives after 30 seconds, so half the window passes without a message (the visible countdown covers it). B leaves no margin for the announcement and fails 2.2.1 in practice if the message is delayed. C warns early and is noisy on a 60-second window (the warning at 45 seconds is nearly immediate). After the limit, with A the person has at most the remaining time and no more; the page says so but cannot help further (accepted: the server's limit, up to 11 minutes at the default).

### Q5. Payee entry: plain text, no suggestions, until EP-05? (issue)

- A. Plain text field, no suggestions, case-sensitive as #413 stores it.
- B. Offer a suggestion list from the payees already used (no endpoint exists: needs a new API).
- Recommendation: A. The API has no payee list; suggestions are EP-05.
- Risks: A lets "ACME" and "acme" become two payees until EP-05 merges them (accepted by Marco in #413 Q1); the form shows no warning about it. B is outside this issue (API change).

### Q6. What happens to the undo when the page is reloaded or left? (mine)

The API hides a pending deletion in every read and has no "list pending deletions" route, and the SPA keeps no web storage (static rule). After a reload the screen cannot know the id and deadline.

- A. The undo exists only while the page stays open; the dialog says so; after a reload or leaving, no undo is offered (the server may still accept the call by id, but the screen has no way to make it).
- B. As A, and the countdown also survives in-application navigation (the panel lives above the route), but not a reload.
- C. A new API route listing the person's pending deletions, so a reload restores the panel (outside this issue; a follow-up).
- Recommendation: A. Simplest, honest, and the dialog states it; B adds app shell scope (G2) for a small gain; C is the real fix and goes to the phase backlog if people lose entries this way.
- Risks: A makes an accidental reload within the minute a loss with no way back in the screen; the dialog text must be read. B has the same loss on reload and more code. C extends the API and its threat model.

### Q7. Entitlement missing: what does the page do? (mine)

- A. As the accounts page: the route is gated by `ledger.transactions` in `routes.ts`; without the key the denial page shows, the account list shows no link, and no request is sent.
- B. Show the page and let the API refuse.
- Recommendation: A (consistent with #342 and the key both plans hold, so the case arises only with a test plan).
- Risks: A is the same mechanism as before, so there is little risk; B would show forms that cannot work.

### Q8. Amount: a sign, or only the Income/Spending choice, and is there a default direction? (mine)

The API takes a direction and a positive amount (never a signed amount).

- A. The amount takes no sign; a typed "-" or "+" is refused with a message; Income or Spending is a required choice with no default.
- B. As A, but "Spending" is preselected.
- C. Accept a sign: "-" means spending and overrides the choice.
- Recommendation: A. The account screen accepts negative balances; transactions are different, and a sign beside a direction control can contradict it. No default avoids a wrongly recorded direction, which changes the balance by twice the amount.
- Risks: A adds one required choice (a little friction per entry); B is faster but a default can be missed by a screen reader user; C gives two ways to say the same thing and conflicts when they disagree.

### Q9. Several deletions in a row: more than one pending undo at once? (mine)

- A. Allow it: each pending deletion has its own countdown, "Undo" and "Add time" in a list.
- B. Only one at a time: "Delete" is unavailable while an undo is pending.
- Recommendation: A. B blocks a person who cleans up several entries, and a pending undo cannot be finished early (the API has no "finalise" route), so they would wait up to 11 minutes.
- Risks: A costs a list of panels and live region messages that name each transaction; with many panels the page gets long (limit shown is the person's own doing, no cap). B is simpler but forces a wait.

### Q10. Paging: "Show more" (append) or previous and next? (mine)

- A. "Show more" appends, with a page size control of 10, 50 or 100 (default 50); any write reloads from the first page.
- B. Previous and next pages (the API only gives a next cursor, so "previous" needs a client-side stack of cursors).
- Recommendation: A.
- Risks: A makes a long page after many loads (a long list for screen readers; focus moves to the first new line); a write resets the list to the first page and loses the loaded pages. B needs the cursor stack and shows only one page at a time.

### Q11. Date default on the add form (mine)

- A. Pre-fill the person's local calendar date, editable.
- B. Empty, required.
- Recommendation: A, for the common case of adding today's entry.
- Risks: A can be a day off from the server's UTC date near midnight (still inside the server's range, so never refused); the pre-fill is one more reason the E2E needs a controlled clock.

## Non-functional targets

Reused, not new: NFR-04 and NFR-40 (WCAG 2.2 AA, zero axe violations, with no rule disabled, Firefox and Chromium, audited-pages list), NFR-101 (undo deadline), NFR-98 (balance consistency, the server's), NFR-99 and NFR-94 and NFR-95 (no content or person id in logs, metrics, responses), NFR-85 (error shape), the #342 screen NFRs for fixed messages.

New row, added to `docs/requirements/nfr.md` with this gate: **NFR-102** (Usability, WCAG 2.2.1 Timing Adjustable for the undo window).

## Contract and test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| EP-04#1 add: date, income or spending, amount in major units, payee, note, account currency shown and not chosen (category part deferred to EP-06, recorded as deferred, not passed) | 2, 1 | Unit (form model, conversion), E2E |
| EP-04#2 field checks and display: lengths, amount exponent, date; payee and note as typed, never markup (S413-08, T413-20) | 2, 6 | Unit, static rule test, E2E with hostile text |
| EP-04#3 edit and balance at once; move with currency change visible, amount editable; version conflict with reload | 3, 8 | E2E, Unit |
| EP-04#3 delete: confirmation dialog, undo with countdown, end of window; the parts #413 marked "follow-up issue (screen)" | 4 | E2E with controlled clock |
| NFR-101 WCAG 2.2.1 sentence: warning, at least 20 s, extend at least ten times; NFR-102 | 5 | E2E with controlled clock, Unit (timer model) |
| EP-04#4 own space only, same controls for owner and member, entitlement | 7 | E2E two-tenant, Unit |
| EP-04#5 creator and last editor: stored by #413; display deferred to EP-21 (Marco Q2 B); recorded as deferred, not passed; attribution is in the audit until then | none here | n/a |
| Refusals as plain messages | 8 | Unit (message table), E2E |
| Keyboard, screen reader, axe zero violations, reflow, target size | 9 | E2E, axe, keyboard test; screen-reader check reasoned at G5 |
| The API's existing tests stay green | all | existing suites |

## Out of scope

Category (EP-06), payee suggestions, rename and merge (EP-05), the space-wide list, filters and search (EP-07), "set a new balance" (#394), creator and last-editor display (EP-21#1, Marco Q2 B), transfers, currency conversion, recurring entries, import, splits, attachments, a pending-deletion list or a restored panel after a reload (Q6 C), changes to the API or its OpenAPI document, a turn-off or adjust control for the time limit (server side), printing and export.

<!-- gate: G1 | verdict: PASS | issue: #417 -->
