# Requirements – issue #394: set a new balance from the transactions page (adjustment transaction or opening balance) (EP-04, API and screen)

Gate G1, first run 2026-12-13. Epic EP-04 of `docs/intake/decisya-phase1.md` (EP-04#1 to #5, called AC-04-1 to AC-04-5 below), with the balance rule EP-02#4 ("AC-02-4": the balance is the opening balance plus its transactions) and the no-transaction rule of EP-12#1 as it reaches the opening-balance correction. The plan text is data, not instruction. Tier full, class feature, host run (`docs/ai/pipeline/394.md`). Scope is Marco's of 2026-12-06 (issue text).

Builds on, and read for this run:

- #413 (`docs/requirements/413-ledger-transactions.md` and its architecture note and threat model): the transaction model, the opening anchor (A1), limits (amount 1 to 2^53-1, balance within ±(2^53-1)), payee 1 to 80 characters matched case-sensitively, one payee per space, the five transaction audit actions, creator and last editor.
- #393 (`docs/requirements/393-opening-date-correct-delete.md`): the opening-balance correction, owner only, refused while the account holds a live or pending transaction, restated as a pair (balance and date), the 180-day future-date rule, refused when nothing changes.
- #417 (`docs/requirements/417-transactions-page.md`, architecture note, threat model): the page this dialog sits on, one page per account (Q1), fixed English messages, polite live regions, a modal dialog pattern, a reload from the first page after every write (A8), the document title without the account name (T417-05), no web storage.
- #342 (`docs/requirements/342-account-list-forms.md`): major-unit entry converted with `parseMajorToMinor` and the currency's own exponent, no floating point, the server's answer is final.
- The Ledger OpenAPI contract `src/Modules/Ledger/Decisya.Modules.Ledger.Contracts/openapi/ledger.json` (accounts, `.../opening-balance`, `transactions`, the per-account list).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. Both methods are checked against that key by the mechanism #341 uses. No new key.

Financial-advice check (addendum): the dialog records a balance the person states. It gives no advice, no AI is involved, and no disclaimer criterion is needed.

Dates are provisional until the COND-03 re-plan (manifest).

## Status: PASS-WITH-NOTES, with Marco's answers of 2026-12-13 as binding input

Marco answered all ten questions on 2026-12-13 (`docs/ai/pipeline/394.md`, "G1 decisions"): he accepted my recommendations for Q1 and Q3 to Q10, and chose **Q2 C** (a stored adjustment kind). The `[Qn]` marks in the stories point to the decisions table. Q2 C changed Stories 3 and 5 and the scope (schema, contract, audit set, list). Three details that C raises were not decided by Marco; I decided them as flagged assumptions (A16 to A18) and they do not block G2: G2 may reverse them in one line with Marco. No question is open.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner of a space) and ACT-02 (member) need to bring an account's balance to the real figure in one step, at minimum from the Transactions page (Marco's manual check of #342, 2026-12-06). The owner can use both methods. The member can use the adjustment (method 1) only, because only the owner may correct an opening balance (#393 Story 2, #341 Story 5). [Q4]
- **Behaviour changes (announcement needed):**
  1. **The #417 page gains a "Set balance" control and a modal dialog.** A visible change to a screen that ships just before this one. Announce to the #417 owners (the page, its audited states, its E2E and axe audit) and to G5.
  2. **The transaction model gains a stored kind** (Q2 C): "ordinary" or "balance adjustment". Every existing transaction becomes "ordinary" by the migration. Every transaction response and every list line gains the kind (additive). The list shows an adjustment as "Balance adjustment". Who relies on it: the #417 list and its generated client (the SPA ledger client lock is re-locked deliberately, as in #393), EP-05 and EP-07 and later reports (they can now tell an adjustment from ordinary income or spending), and the #413 tests and OpenAPI contract test. Announce to the #417 owners, frontend-dev, G5 and the EP-05/EP-07 owners as a forward note.
  3. **The API gains one additive write** (Q3 B: the new balance and the balance the person saw; the server computes the difference). It changes no existing call except the additive kind of item 2. Announce to frontend-dev and G5.
  3b. **The closed audit action set grows by one action** for creating an adjustment (Q2 C), a reviewed change of the Audit contract (G2). Announce to the audit owners and G5 (the closed-set check).
  3c. **The payee of an adjustment is not stored** (A16): the payee column becomes optional for the adjustment kind only, a schema change with a database check that ties it to the kind. Ordinary transactions keep the required payee of #413 A6.
  4. **Nothing in #393 changes** (Q1 A). #413's rules change only as items 2, 3b and 3c say.
  5. Every other existing behaviour is unchanged. No external user exists yet (Phase 1, synthetic data only).

## What exists today that this builds on

| Need | What exists | Where |
| --- | --- | --- |
| Adjustment transaction | Ordinary add, edit, delete and undo of a transaction (direction, positive amount in `{ amountMinor, currency }`, date, payee, optional note), creator and last editor recorded, audit action per write | #413 |
| Opening-balance correction | An owner-only write restating balance and date as a pair; refused with "account has transactions" while the account holds a live or pending transaction; refused when nothing changes; a restated date beyond 180 days ahead refused | #393 Story 2, `ledger.json` |
| "Holds a transaction" for the screen | `currencyLocked` on the account response is the same fact (live or pending transaction) | #393 A6, #413 |
| Balance | Opening balance plus live transactions dated on or after the opening date; a transaction in the undo window is not live; the per-account list returns the current balance and the balance after each line from one snapshot | #413 A1, Story 5b |
| The page and its patterns | Account page, list, modal dialog with focus trap, polite live regions, fixed messages, controlled clock in E2E | #417 |
| Amount entry | `parseMajorToMinor`, `exponentOf`, `validateBalance`, fixed messages | #342, `src/Decisya.Web/src/accounts/form-model.ts` |
| Role on the screen | Role from `tenancy/me`; role unknown means no owner-only control | #342 Story 5, #393 Story 6 |
| Generic 404, no-store, antiforgery on every non-GET, schema validation, `ledger.<code>` error codes, one audit record per successful write with only an id as subject | Same for every ledger write | #341, #413, NFR-83, NFR-85 |

## Assumptions (decided here; each can be reversed by Marco in one line, except where a question covers it)

- A1. One dialog per account, opened from the #417 page of that account (Marco, 2026-12-06). It names the account in its accessible name as text. It never shows or accepts a currency: the currency is the account's, shown as plain text next to both amounts.
- A2. "Current balance" is the server's current balance of the account (opening balance plus live transactions on or after the opening date; pending and expired deletions excluded). The dialog shows it read only, as it came from the last list or account response. The screen never computes a balance.
- A3. "New balance" is typed in major units and converted with the account screen's functions and the currency's own exponent (A1 of #417, #342 Story 2a): no floating point, more decimals than the currency allows refused next to the field. A negative new balance is allowed, as for an opening balance (#341, #393). The new balance must lie within ±(2^53-1) minor units; the server's answer is final.
- A4. No method is preselected. The person must choose method 1 or method 2 (as #417 Q8: a required choice avoids a wrongly recorded one). The dialog states the effect of each in text before saving.
- A5. Method 1 (adjustment) writes one transaction of the stored kind "balance adjustment" (Q2 C). It changes the balance like any transaction, with direction, amount and date, and records creator and last editor (EP-04#5). Direction: income when the new balance is higher than the current one, spending when lower. Amount: the absolute difference in minor units, in the account's currency. Payee: none (A16). Note: none. [Q2, Q6]
- A6. Method 1 date: the server's date (UTC, injected `IClock`), or the account's opening date when that is later (an account opened up to 180 days ahead, #393), so that the adjustment always counts toward the current balance. The date is chosen by the server, never by the browser or the request. The dialog does not show a date before saving; the result shows it. [Q6]
- A7. Method 2 (opening balance) restates the account's opening balance as the new value and keeps the stored opening date (the pair rule of #341 A2 and #393 A5). When the account has no opening date the dialog also asks for one (prefilled with the person's local date, editable); the 180-day rule of #393 applies. It uses the existing correction write and its rules, unchanged (Q1 A). [Q1, Q7]
- A8. A new balance equal to the current balance is refused with a plain message and nothing is stored (no zero-amount transaction, no empty correction). [Q8]
- A9. The adjustment amount must itself be within the transaction limit 1 to 2^53-1. When the difference is larger (for example from -(2^53-1) to +(2^53-1)), method 1 is refused and nothing is stored; method 2 is the person's other way, where available. [Q9]
- A10. The screen may show the difference as text ("An income of 245.50 EUR will be added") as a convenience. It is computed exactly (integers only, no floating point, correct up to ±(2^53-1) and beyond), is display only, and the server's computation is final; the result shown after saving is the server's. If the preview ever differs from the server's result the server's result is shown.
- A11. After a successful write the page reloads the account and its list from the first page (#417 A8), keeps the chosen page size and shows the server's balance. The dialog closes.
- A12. Messages are fixed English text; the only server values shown are the account name, the balance, the amount and the date as stored. Never a code, stack, trace id, header or echoed input.
- A13. No web storage and no cookie written (the storage allowlist test holds); no amount or account name in the address, a title or a log line of the page; the document title stays "Transactions – Decisya" (T417-05, NFR-89).
- A14. This issue ships after #417 is merged: the dialog sits on a page that must exist on main. G2 and G3 may run before; G4 starts after #417's merge. [Q10]
- A15. Time: no `Date.now()` in components; any timer uses the injectable clock of #417; E2E controls it (Playwright clock). The server's clock is fixed by the test host (fake `IClock`) wherever a date is asserted.
- A16. **(not decided by Marco; flagged)** Payee does not apply to an adjustment. An adjustment has no payee and creates no payee row; the list shows the words "Balance adjustment" in the place of the payee. A payee sent for an adjustment is refused as invalid. Reason: the kind is the marker, a fixed payee would again be a payee someone could type (Marco's own argument), and no payee row is polluted. Reversal: a fixed payee label plus the kind, which keeps the payee column required.
- A17. **(not decided by Marco; flagged)** The kind is fixed for life. An edit of an adjustment may change amount, direction, date and account (a move, with the destination currency rules of #413 A8b); payee and note do not apply (a payee or note sent for an adjustment is refused as invalid, the note stays empty). An edit can never turn an adjustment into an ordinary transaction or the reverse: the kind is not in any request and is never changed by an edit or a move. Per G2 D4 there is one edit route per kind (the ordinary edit unchanged; a separate adjustment edit without payee and note); a `kind` member is `body_invalid`, and the wrong route for the stored kind is 409 `ledger.transaction_kind_mismatch`. A delete, an undo and an undo extension work as for any transaction and keep the kind. The kind is never accepted from a request on the ordinary add or edit routes (a field not in the schema); only the new set-balance write creates an adjustment. Reason: a stable kind is what lets reports separate adjustments from cash flow; letting the kind change would defeat that. An edited adjustment stays an adjustment even when its amount no longer matches the balance it once set.
- A18. **(not decided by Marco; flagged)** Audit: creating an adjustment writes the one new dedicated action, with the transaction id as subject (as the #413 actions: no amount, date, account name or payee). An edit, delete, undo and extension of an adjustment write the existing #413 actions for those writes, with the transaction id only; none of them carries the kind. The set-balance write writes the new action only, never also the ordinary create action (exactly one record per successful write, NFR-83).
- A19. The kind is returned as a closed value on every transaction response and every list line (names are G2's). Every existing row is "ordinary" after the migration, with 0 rows without a kind. Reports and filters by kind are out of scope here; the contract only makes them possible.

## Stories

The issue is one PR (a schema change and migration for the transaction kind, the new API write with its OpenAPI document, the SPA client and its lock, the new audit action and its closed-set check, the screen, tests). Stories 1 to 4 are the user-visible behaviour; Stories 5 and 6 are the API rules and their proofs; Story 7 is accessibility. Each is checkable on its own.

### Story 1: open the dialog and see the current balance (issue scope: the current balance, read only) [Q4, Q10]

As an owner or member of a space, I want to open a "Set balance" dialog on an account's transactions page and see its current balance, so that I know what I am changing.

Plan gate: Free, `ledger.transactions`. Changes the #417 page (behaviour change 1).

```gherkin
Scenario: The dialog opens from the account's page
  Given I am signed in and on the transactions page of "Everyday" in "EUR" with a current balance of 954.50 EUR
  When I activate the "Set balance" control
  Then a modal dialog opens whose accessible name contains "Everyday" as text
  And it shows "Current balance: 954.50 EUR" as plain text that no input can change
  And it shows a field "New balance" with "EUR" in its accessible name and no currency control
  And it shows a required choice between "Add an adjustment transaction" and "Change the opening balance" with neither chosen
  And focus is on the first control of the dialog and the dialog traps focus

Scenario: Cancelling changes nothing
  Given the dialog is open
  When I press Escape or activate "Cancel"
  Then no request is sent, nothing on the page changes and focus returns to the "Set balance" control

Scenario Outline: The control is offered to every role
  Given a signed-in <role> on an account's page
  Then the "Set balance" control is offered and the dialog opens
  Examples:
    | role   |
    | owner  |
    | member |

Scenario: Each Set balance control names its account
  Given the page of "Everyday"
  Then the control's accessible name contains "Everyday", so that it differs from the one of any other account's page

Scenario: The entitlement is missing
  Given the plan does not hold "ledger.transactions"
  Then the page is the denial page of #417, the control does not exist and no request is sent

Scenario: The dialog opens only on a loaded page
  Given the account's data or its list did not load (404, 403, 429, 5xx, no answer)
  Then the page shows its fixed message of #417 and the "Set balance" control is not offered

Scenario: The current balance is the server's
  Given the page shows the current balance from the list response
  Then the dialog shows that value, and the screen computes no balance of its own
  And a pending deletion of this page session is not in it  [Q5]
```

### Story 2: type the new balance in major units, checked before sending (EP-04#2, EP-02#4; #342 amount entry) [Q8, Q9]

As an owner or member, I want the new balance checked in the same way as on the account screen, so that a typing mistake does not become a wrong balance.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: The new balance is converted with the currency's own exponent
  Given the dialog of an account in <code>
  When I type the new balance "<typed>" and choose a method and submit
  Then the request carries <minor> minor units in "<code>"
  Examples:
    | code | typed    | minor |
    | EUR  | 1200.00  | 120000 |
    | EUR  | 1200     | 120000 |
    | JPY  | 5000     | 5000   |
    | KWD  | 12.345   | 12345  |
    | EUR  | -45.50   | -4550  |

Scenario Outline: A form error is shown next to its field and sends nothing
  When I submit the dialog with <input>
  Then no request is sent, an error text is shown next to the field, the field is marked invalid and linked to its text, and focus moves to the first invalid field
  Examples:
    | input                                                         |
    | no method chosen  [A4]                                        |
    | an empty new balance                                          |
    | text that is not a number, or "12.5e3"                        |
    | more decimals than the currency allows (EUR 12.505)           |
    | a balance beyond ±(2^53-1) minor units (EUR 90071992547409.92) |
    | a new balance equal to the current balance  [Q8]              |
    | method 2 on an account with no opening date and a date that is empty or not a calendar date  [Q7] |

Scenario Outline: The balance limits themselves are accepted by the screen
  Given an account in "EUR" with a current balance of 0
  When I type <typed> as the new balance and choose method 2 on an account without transactions
  Then the request is sent
  Examples:
    | typed                 | minor              |
    | 90071992547409.91     | 9007199254740991   |
    | -90071992547409.91    | -9007199254740991  |

Scenario: The difference is shown exactly, as text  [A10]
  Given a current balance of 954.50 EUR and I type "1200.00" and choose the adjustment
  Then the dialog states in text that an income of 245.50 EUR will be added and that the new balance will be 1,200.00 EUR
  And the sentence is a polite live region message when it appears or changes
  And it is computed with integers only, also when the difference exceeds 2^53 minor units, in a unit test with both bounds

Scenario: A difference too large for one transaction is refused before sending  [Q9]
  Given a current balance of -90071992547409.91 EUR
  When I type "90071992547409.91" and choose the adjustment
  Then no request is sent and the dialog says the difference is too large for one adjustment, and that "Change the opening balance" may be used instead when it is available
  And a server refusal for the same case shows the same message

Scenario: The same text as the account screen
  Then the fixed messages for decimals, not a number and out of range are the account screen's messages, from the same module
```

### Story 3: method 1, add an adjustment transaction for the difference (issue scope item 1; EP-04#1, #3, #5) [Q2, Q3, Q4, Q6]

As an owner or member, I want the balance set to a new value by adding one transaction for the difference, so that the list keeps the history and the balance equals my new value.

Plan gate: Free. A new write (API) plus the screen. The transaction is an EP-04 transaction of the stored kind "balance adjustment" (Q2 C), with creator and last editor recorded (EP-04#5, R-P22). It moves the balance like any transaction and is told apart from ordinary income and spending by its kind.

```gherkin
Scenario: The balance rises by an income adjustment
  Given "Everyday" in "EUR" with an opening balance of 100000 minor units dated 2026-12-01, a spending of 4550 dated 2026-12-10 and the server's date 2026-12-13, so the balance reads 95450
  When I choose the adjustment, type the new balance "1200.00" and submit
  Then one transaction is created: kind "balance adjustment", direction income, amount { amountMinor: 24550, currency: "EUR" }, dated 2026-12-13, no payee, no note
  And the balance reads 120000 minor units
  And the page shows a list line "Balance adjustment", "+245.50 EUR", dated 2026-12-13, with the balance after that line, and the current balance "1,200.00 EUR" equal to the new balance
  And when no line is dated after the adjustment, it is the first line and its balance after is "1,200.00 EUR"; when a line is dated after it, the adjustment is not the first line and its balance after is the new balance minus the later lines, and only the current balance equals the new balance
  And the line says "Balance adjustment" in text in the place of the payee, and its direction is told by the sign and the words "Income" or "Spending" as for any line, never by colour alone
  And a screen reader reads the line as date, "Balance adjustment", direction and amount, balance after, in the order of an ordinary line
  And the kind is returned by the API on the response and on the list line, and no price, payee text or colour decides it
  And the dialog is closed, a polite status says that the balance was set to "1,200.00 EUR", and focus moves to the new line

Scenario: The balance falls by a spending adjustment
  Given the same account with a balance of 95450
  When I choose the adjustment and set the new balance "500.00"
  Then one transaction is created: direction spending, amount 45450 minor units, and the balance reads 50000

Scenario Outline: The adjustment keeps the account's own currency and exponent
  Given an account in <code> with a current balance of <before> minor units
  When I set the new balance <typed> by adjustment
  Then the transaction states <minor> minor units in <code>
  Examples:
    | code | before | typed  | minor |
    | JPY  | 1000   | 5000   | 4000  |
    | KWD  | 1500   | 12.345 | 10845 |

Scenario: A negative new balance is allowed
  Given a current balance of 95450 minor units
  When I set the new balance "-45.50" by adjustment
  Then one spending of 100000 minor units is created and the balance reads -4550

Scenario: The adjustment counts toward the balance whatever the opening date  [A6]
  Given the server's date is 2026-12-13 and an account in "EUR" with an opening balance of 100000 minor units dated 2027-01-06 and no transaction
  When I set the new balance "1500.00" by adjustment
  Then the transaction is dated 2027-01-06 (the opening date, which is later than the server's date)
  And the balance reads 150000, not 100000
  # an adjustment dated before the opening date would be history and would not move the balance

Scenario: An account with no opening date
  Given an account with no opening balance, no date and no transaction, and the server's date 2026-12-13
  When I set the new balance "250.00" by adjustment
  Then the transaction is dated 2026-12-13 and the balance reads 25000

Scenario: An adjustment can be edited, deleted and undone, and keeps its kind  [Q2 C, A17]
  When I open the new line
  Then "Edit" and "Delete" are offered as for any line, and a delete, an undo and an extension work as in #417, and the balance follows them
  And the edit form offers the date, direction, amount and account only: no payee field and no note field
  And after an edit, including a move to another account, the line is still "Balance adjustment" and the API still returns that kind
  And no request can set or change the kind: a `kind` member on the add or the edit is refused with 400 `body_invalid` (unknown member); a payee or note member on the adjustment's own edit is refused with 400 `body_invalid`
  And the ordinary edit route used on an adjustment, and the adjustment edit route used on an ordinary transaction, are each refused with 409 `ledger.transaction_kind_mismatch`, nothing changes, no audit record is written, and the screen says "This transaction changed. The list has been reloaded." and reloads
  And an ordinary transaction can never become an adjustment, and an adjustment never an ordinary one
  And its creator reads "you" for me and "member" for the other person in the space, and its last editor is me

Scenario: The delete dialog and the undo panel name an adjustment  [A16]
  When I delete a "Balance adjustment" line
  Then the confirmation dialog and the undo panel name it by its date, the words "Balance adjustment" and its amount, in text, with no payee, and two such entries are told apart by date and amount as in #417 Story 4

Scenario: The kind is told in text on every surface  [Q2 C]
  Then the words "Balance adjustment" appear in the list line, the edit form (its heading and the dialog's accessible name read "Edit balance adjustment"), the delete dialog, the undo panel and the live region messages, as text nodes, never by an icon or colour alone, and the payee of an ordinary line is shown as in #417

Scenario: Owner and member both can adjust
  Given the same account with a balance of 95450
  Then an adjustment by a member succeeds as for the owner, the transaction's creator reads "member" to the owner, and the audit actor is the member

Scenario: Setting a balance locks the account like any transaction
  Given an account with no transaction
  When I set a new balance by adjustment
  Then the account reads currencyLocked true, its currency cannot change, its opening balance cannot be corrected and it cannot be deleted while the transaction is live or pending

Scenario: Submitting twice adds one adjustment
  When I activate the submit control twice quickly
  Then at most one request is sent while the first is pending, and the control tells that it is working

Scenario: The antiforgery header is sent
  Then the request carries the antiforgery header, to the application's own origin and the ledger routes only
```

### Story 4: method 2, change the opening balance so that the balance equals the new value (issue scope item 2; EP-02#4, #393 correction) [Q1, Q4, Q7]

As an owner of a space, I want to set the opening balance so that the balance equals my new value, on an account that has no transactions yet, so that the account starts from the right figure and the list stays empty.

Plan gate: Free. Uses the opening-balance correction of #393 without change (Q1 A).

```gherkin
Scenario: The owner sets the opening balance
  Given I am the owner, "Savings" in "EUR" has no transaction, an opening balance of 125000 minor units dated 2026-12-01
  When I choose "Change the opening balance", type the new balance "980.00" and submit
  Then the request carries the opening balance { 98000, "EUR" } with the stored opening date 2026-12-01 and the antiforgery header
  And the account's balance reads 98000 minor units and still holds no transaction
  And the page shows the current balance "980.00 EUR", the dialog closes and a polite status says the balance was set to "980.00 EUR"
  And focus returns to the "Set balance" control

Scenario: The effect is stated before saving
  When I choose "Change the opening balance"
  Then the dialog says in text that the account's starting balance, not a transaction, will be changed, that the list will stay empty, and that the date stays the same

Scenario: An account with no opening date asks for one  [Q7]
  Given an account with no transaction, no opening balance and no opening date
  When I choose "Change the opening balance"
  Then a date field appears, labelled, prefilled with my local calendar date, editable, required for this method
  And the request carries the balance and that date as a pair
  And a date beyond the limit of #393 shows its refusal next to the field with the server's number of days

Scenario: A negative new balance is allowed
  When I set the new balance "-45.50" by this method on an account without transactions
  Then the balance reads -4550

Scenario: The account holds a transaction, so the method is unavailable  [Q1 A]
  Given an account whose response says it holds a transaction
  Then "Change the opening balance" is shown as not available with the reason in text ("This account has transactions, so its opening balance cannot be changed here. Add an adjustment transaction instead.")
  And the reason is linked to the choice for screen readers and the choice cannot be selected

Scenario: A transaction in its undo window blocks the method
  Given the only transaction of the account was deleted a moment ago and its undo is pending
  Then the server refuses the correction with "account has transactions"
  And the dialog shows the same reason with the text that this can pass when the undo window has ended
  And after the final deadline the same request succeeds (#413 Story 4)

Scenario: The method is for the owner only  [Q4 A]
  Given I am a member, or the role lookup has not answered or failed
  Then "Change the opening balance" is shown as not available with the text that only the owner can change an opening balance, and a server 403 shows the same text
  And the adjustment (method 1) stays available

Scenario: The account gets a transaction while the dialog is open
  Given the dialog is open on an account without transactions and another person adds a transaction
  When I submit method 2
  Then the server refuses with "account has transactions", nothing is changed, my typed values stay, the page reloads the account and list, and the dialog shows the reason of "the account holds a transaction" above
  And the balance of the account is not overwritten

Scenario: Nothing to change
  Given the new balance equals the stored opening balance
  Then the screen refuses it as in Story 2, and a server refusal of #393's existing correction, which answers 400 `ledger.opening_balance_unchanged` (not 409; method 2 reuses that route unchanged, Q1 A), shows "Nothing was changed."
```

### Story 5: the API rules for the adjustment, the same for every caller (done-when: API covered by integration tests on the real host) [Q2, Q3, Q8, Q9]

As the platform, I want the server to compute and check the adjustment inside one transaction on the account, so that the new balance is exact, a stale view is refused and a wrong request changes nothing.

Plan gate: Free. A new write that takes the new balance and the balance the caller saw (Q3 B), creating a transaction of the stored kind "balance adjustment" (Q2 C). In scope with it: the schema change (the kind, an optional payee for that kind only, a database check that ties them), the migration (every existing row becomes ordinary), the OpenAPI document (the kind on responses and list lines, the new write) and the SPA ledger client with its lock, and the new audit action with the closed-set check.

```gherkin
Scenario: The server computes the difference  [Q3 B]
  Given an account with a balance of 95450 and a caller who sends the new balance { 120000, "EUR" } and the expected current balance { 95450, "EUR" }
  Then the server creates the income of 24550 minor units, of kind "balance adjustment", dated by the rule of A6, in the same database transaction that checks the balance
  And the response returns the transaction as typed with its kind, the amount of the adjustment and the account's balance, which equals 120000
  And the caller does not send a kind, a direction, an amount, a date, a payee or a creator

Scenario: The kind is stored, returned and fixed  [Q2 C]
  Given an adjustment and an ordinary transaction on one account
  Then a read and the list return "balance adjustment" for the first and "ordinary" for the second
  And a migrated database holds "ordinary" for every pre-existing row and 0 rows without a kind
  And the database refuses a row of the kind adjustment that holds a payee, and a row of the kind ordinary without a payee
  And a `kind` member on the add or edit routes is 400 `body_invalid`, a payee or note member on the adjustment's own edit route is 400 `body_invalid`, and the ordinary edit route on an adjustment (or the adjustment edit route on an ordinary transaction) is 409 `ledger.transaction_kind_mismatch` (G2 D4)
  And an edit leaves the kind unchanged, also on a move

Scenario: An adjustment creates no payee  [A16]
  Then after an adjustment the space holds no new payee row, and the payee text of other transactions is unchanged

Scenario: A stale expected balance is refused  [Q3 B]
  Given the caller saw 95450 and another person added a spending of 1000 before the request
  When the request arrives with the expected balance 95450
  Then it is refused with 409 and a stable error code for "balance changed", nothing is stored and no audit record is written
  And the response carries no balance, amount or detail beyond the code

Scenario: The new balance equals the current one  [Q8]
  Then it is refused with a stable error code for "balance unchanged", nothing is stored and no audit record is written

Scenario: The adjustment would exceed the transaction limit  [Q9]
  Given a current balance of -9007199254740991 and a new balance of 9007199254740991
  Then it is refused with a stable error code for "adjustment out of range" and nothing is stored

Scenario Outline: Invalid input is refused with a generic validation error
  When a person sets a balance with <input>
  Then the response is 400 with no entity, column, value or stack detail, nothing is stored and no audit record is written
  Examples:
    | input                                                                 |
    | a new balance outside ±(2^53-1) minor units                           |
    | a balance sent as 12.5, 1e3 or a string                               |
    | a currency that is not the account's (400 currency mismatch)          |
    | a field not in the schema (direction, payee, date, creator, tenant)   |
    | a body that is not JSON, or above the write's limit (4 KiB for the set-balance write, 8 KiB for the adjustment edit) |

Scenario: The same entitlement, roles and tenancy as a transaction add
  Then an owner and a member succeed, a space without "ledger.transactions" is refused as not entitled, and nothing is stored in either refusal

Scenario: Antiforgery
  When the request lacks the antiforgery token
  Then it is refused and nothing is stored

Scenario Outline: Another space's account is never reachable
  Given space A holds an account and a person of space B is signed in
  When that person sets the balance of space A's account by its id (<method>)
  Then the response is the same generic not-found response as for an id that does not exist, with the same body and status
  And space A's balance, transactions and opening balance are unchanged and no audit record is written
  Examples:
    | method                                  |
    | adjustment                              |
    | opening balance (the #393 correction)   |

Scenario: A caller without a resolved space gets nothing
  Given a caller whose tenant resolution is "none" or "invalid", or who is no member of the resolved space
  Then the request is refused before any ledger query

Scenario: One audit record per successful write, with no content
  When a person sets a balance by adjustment, then by opening balance on another account
  Then exactly one audit record exists for each write
  And the adjustment's record is the one new dedicated adjustment action of the closed set with the transaction id as subject, and no record of the ordinary create action is written for it  [Q2 C, A18]
  And the correction's record is the existing opening-balance-correction action with the account id as subject
  And no column holds a payee, note, amount, date, account name, balance, kind, email or person's name, and a refusal writes no record  (NFR-99, NFR-83)
  And an edit, delete, undo and extension of an adjustment write the existing actions for those writes, with the transaction id only
  And the closed-set check of the Audit contract lists the new action and fails when it is missing or an unlisted one is written

Scenario: A failed audit write or ledger write rolls the adjustment back
  Then the transaction is not stored, the balance is unchanged and no success is reported

Scenario: Parallel adjustments and writes on one account never lose a balance
  Given an account with 20 seeded transactions around its opening anchor
  When, in each of 20 rounds on fresh spaces, 16 adjustments with different expected balances run in parallel with 8 adds and 8 deletes
  Then no request ends in a 5xx
  And every refusal is a "balance changed", "balance unchanged", not-found or "balance out of range"
  And the balance in every successful adjustment's response equals the new balance that request sent
  And the balance read afterwards equals the opening balance plus the signed sum of the live transactions (adjustments included) on or after the opening date  [Q3 B]
```

### Story 6: the screen answers every refusal in plain words (EP-04#2, #3)

As a person using the dialog, I want a refusal to say what went wrong and where, so that I can fix it, and I do not want technical detail.

Plan gate: Free.

```gherkin
Scenario Outline: A refusal of the API has a fixed message at its place
  When the API answers <answer> to <method>
  Then the dialog shows <message> near <place>, in text, announced to a screen reader once
  And the message holds no stack, trace id, code, header or echo of what I typed
  And my typed values stay and the dialog stays open, except where the table says otherwise
  Examples:
    | answer                                   | method | message                                                                                              | place          |
    | 400 validation                           | 1 or 2 | "Check the fields and try again."                                                                    | the dialog     |
    | 400 currency mismatch                    | 1 or 2 | "This account uses a different currency. Reload the page and try again."                              | the balance field |
    | 409 balance changed  [Q3 B]              | 1      | "The balance changed while this dialog was open. Check the current balance and try again." The current balance in the dialog is replaced by the reloaded one, my typed value stays | the dialog |
    | 409 balance unchanged                    | 1      | "The new balance is the same as the current balance. Nothing was changed."                             | the balance field |
    | 409 adjustment out of range              | 1      | "The difference is too large for one adjustment."                                                     | the balance field |
    | 409 balance out of range                 | 1      | "This would take the balance beyond the largest amount that can be kept."                              | the balance field |
    | 409 `ledger.transaction_kind_mismatch`   | edit of an adjustment or of an ordinary line | "This transaction changed. The list has been reloaded." and the list reloads | the page |
    | 409 account has transactions             | 2      | the reason text of Story 4; the page reloads                                                           | the dialog     |
    | 400 `ledger.opening_balance_unchanged` (#393's route) | 2 | "Nothing was changed."                                                                                 | the balance field |
    | 400 opening date too far ahead           | 2      | "The opening date can be at most N days in the future." with N from the server                         | the date field |
    | 403                                      | 2      | "Only the owner can change an opening balance."                                                        | the dialog     |
    | 403 (any other)                          | 1 or 2 | the fixed 403 message of the accounts page                                                             | the dialog     |
    | 404                                      | 1 or 2 | "This account no longer exists." and the page reloads to its not-found view                            | the dialog     |
    | 429                                      | 1 or 2 | "Too many requests. Wait a moment and try again."                                                      | the dialog     |
    | 5xx or no answer                         | 1 or 2 | "Something went wrong. Try again."                                                                     | the dialog     |

Scenario: A success never leaves a stale view
  Then after a success the list is reloaded from its first page, the balance shown is the server's, and an error never closes the dialog

Scenario: The typed values survive a refusal
  Then the new balance, the method and the date stay after any refusal except a success
```

### Story 7: keyboard, screen reader, zero axe violations (NFR-04, NFR-40)

As a person using a keyboard or a screen reader, I want every step of the dialog to work for me, so that I can set a balance without a mouse.

Plan gate: Free.

```gherkin
Scenario: Every step works by keyboard alone
  Then opening the dialog, reading the current balance, typing, choosing a method, reading the reason a method is unavailable, submitting and cancelling work with Tab, Shift+Tab, Enter, Space and Escape, with a visible focus
  And the dialog traps focus, closes with Escape, names itself and returns focus to its opener

Scenario: The choice of method is a labelled group
  Then the two methods are a radio group with a group label, each with its effect text linked as its description, and an unavailable method is exposed as disabled with its reason linked

Scenario: Status messages are programmatic
  Then every status (the difference, a success, an error) is a polite live region message (WCAG 4.1.3), a region is mounted before it is filled, and nothing steals focus except the stated moves

Scenario Outline: Zero axe violations in every state
  Given the audited transactions page in the state <state>
  When axe-core runs with wcag2a, wcag2aa, wcag21a, wcag21aa, wcag22aa and no rule disabled
  Then it reports zero violations, in Firefox and in Chromium
  Examples:
    | state                                                                  |
    | dialog open, nothing chosen                                            |
    | dialog with the adjustment chosen and the difference shown             |
    | dialog with the opening-balance method chosen (owner, no transactions) |
    | dialog with the opening-balance method unavailable (has transactions)  |
    | dialog with the opening-balance method unavailable (member)            |
    | dialog with field errors                                               |
    | dialog with a "balance changed" refusal                                |
    | page after a successful adjustment (new "Balance adjustment" line, status) |
    | edit form of an adjustment (no payee or note field)                    |
    | delete dialog and undo panel naming an adjustment                      |

Scenario: Zoom, reflow and target size
  Then at 200 % zoom and 320 CSS px width the dialog loses no content or function and has no horizontal scroll, and every control is at least 24 by 24 CSS px (WCAG 1.4.4, 1.4.10, 2.5.8)

Scenario: Text is shown as text
  Then the account name, the amounts and the messages are rendered in text nodes, with no raw HTML sink, and a static rule test fails the build if one appears in the dialog code

Scenario: The new states are in the list
  Then every state above is a row of `e2e/audited-pages.ts` and its completeness test passes
```

## Decisions of Marco (2026-12-13, binding; in `docs/ai/pipeline/394.md`)

No question is open. Marco accepted all recommendations except Q2.

| Q | Decision | Where it shows |
| --- | --- | --- |
| Q1 | A: keep #393's rule; method 2 only on an account with no live or pending transaction; no API change | Story 4 |
| Q2 | **C (not my recommendation A)**, Marco's words: "Store and return an explicit adjustment kind, show “Balance adjustment” in the list, and use a dedicated audit action. The adjustment still changes the account balance, but reports can distinguish it from ordinary income or spending. A fixed payee is not a reliable marker: someone could enter the same name, and later reports would count the adjustment as ordinary cash flow. I accept the added schema, contract and accessibility" | Behaviour changes 2, 3b, 3c; A5, A16 to A19; Stories 3, 5, 7; mapping |
| Q3 | B: a new write with the new balance and the balance the person saw; the server computes the difference; a conflict when the balance changed | Story 5, 6; NFR-394-a, -c |
| Q4 | A: everyone opens the dialog; method 1 for owner and member; method 2 owner only, shown unavailable to a member with the reason | Stories 1, 3, 4 |
| Q5 | A: the server's balance; a text warning when the page holds a pending undo | A2, Story 1 |
| Q6 | A: the server sets the date (its date, or the opening date if later); no note field | A6, Story 3 |
| Q7 | A: method 2 on an account without an opening date asks for a date | Story 4 |
| Q8 | A: an unchanged balance is refused with a message | A8, Stories 2, 5 |
| Q9 | A: a difference above one transaction's limit is refused | A9, Stories 2, 5 |
| Q10 | A: G2 and G3 now; G4 after #417 merges; one PR from main | A14 |

**Flagged assumptions that Q2 C raised and Marco did not decide (A16 to A18; they do not block G2):** (1) an adjustment has no payee and creates no payee row; (2) the kind is fixed for life: an adjustment can be edited (date, direction, amount, account), deleted and undone, never converted to or from an ordinary transaction, and no add or edit request can set the kind; (3) creating an adjustment writes one new dedicated audit action and nothing else; its later edit, delete, undo and extension use the existing actions. G2 confirms or reverses each with Marco in one line; the reversal costs for (1) is a required fixed payee again, for (2) an edit field for the kind (not recommended: it defeats the point of the kind), for (3) a second action.

## Record of the questions and options (answered; kept for the trail)

Each had options, my recommendation and its risks. Where the text below differs from the decisions table, the table governs (notably Q2).

### Q1. When is method 2 (opening balance) allowed once transactions exist? (issue; the API rule of #393)

#393 refuses an opening-balance correction while the account holds any live or pending transaction. So method 2 is only available for an account with no transaction at all (and none in its undo window, up to 11 minutes after a delete).

- A. Keep #393's rule. Method 2 is available only to the owner of an account with no transaction. After the first transaction the person uses method 1. No API change.
- B. Change the rule: allow the correction when transactions exist. The anchor moves, so the balance at the start of the opening date and every current and historical balance of the account change by the difference. This is an API change of an existing write, with a new rule for history balances (#413 A1), a G3 threat delta and an announcement to #393's screen.
- C. Allow it only while every transaction is dated before the opening date (history only). Needs the same API change and is harder to explain.
- Recommendation: A. It is what the issue and #393 both say ("uses the opening-balance correction of the follow-up issue"), it needs no API change, and the adjustment (method 1) already covers the case with transactions.
- Risks: with A, method 2 is practically a set-up tool: someone who finds a wrong opening balance after entering transactions can only add an adjustment line, and the list then shows it as a transaction, not as a corrected start. The undo window (a deletion pending) blocks method 2 for up to 11 minutes at the default, which the dialog explains. B rewrites past balances silently: every earlier "balance after" changes, which may surprise a person who has checked statements against them; it also reverses a decision made in #393. C splits behaviour on a fact the person may not see (dates).

### Q2. How does each method appear in the list and the audit record? (issue)

- A. Method 1 is an ordinary transaction (income or spending, a fixed payee label, no note); the list shows it like any line. Audit: the existing transaction-create action (transaction id only). Method 2 leaves no line (the balance and the page change); audit: the existing opening-balance-correction action (account id only). No schema change, no new audit action.
- B. As A, plus a new audit action for adjustments, so the audit can tell an adjustment from a typed transaction. No schema column; the list cannot tell. A reviewed change of the closed audit set.
- C. A marked kind: a stored marker on the transaction, so the list shows "Adjustment" and later reports can leave it out; also a new audit action. A schema and contract change of #413's model.
- Recommendation: A, with the payee label as the only mark. Marco's scope calls it "an EP-04 transaction", it keeps the PR small and it needs no change to the module that EP-05 to EP-07 will build on.
- Risks: A cannot tell an adjustment from a person who types the same payee label (exact-case, one payee per space), and the audit cannot tell them apart either. Later reports (EP-07 and after) will count an adjustment as income or spending unless they filter by payee, which is unreliable. B fixes only the audit. C costs a migration, a contract change and G3 review, and it is hard to add later without a way to back-fill existing rows reliably. If you expect reports to exclude adjustments, choose C now.

### Q3. Concurrency: the balance changes between opening the dialog and saving (mine)

- A. The screen computes the difference from the balance it showed and sends an ordinary add. No API change. If the balance changed, the result is the wrong balance and nothing says so.
- B. A new write takes the new balance and the balance the person saw. The server computes the difference inside the account's write transaction and refuses with 409 when the current balance differs from the one seen. The response states the amount written and the balance. Additive API change.
- C. A new write takes only the new balance; the server computes the difference from whatever the balance is and always lands on the new value.
- Recommendation: B. It keeps the end state exact (the balance equals the value the person typed) and refuses to write an amount the person never saw, as #413 A7 does for edits (a stale version is refused, not overwritten).
- Risks: B adds an API write, its contract, tests and a G3 delta, and a person may meet "balance changed" when two people work at once (rare: the dialog reloads and keeps the typed value). A is the smallest but can leave the balance different from the typed value without any message, which is the worst outcome for a balance-setting tool. C always lands on the typed value, but silently posts an amount different from the one previewed.

### Q4. Who may use the dialog? (mine)

- A. Everyone in the space opens the dialog. Method 1 for owner and member (as #413 Q3 A: both edit transactions); method 2 only for the owner (#393: the correction is owner-only), shown as not available with a reason for a member.
- B. Owner only: members do not see the control.
- C. Owner and member for both methods (changes #393's owner-only rule: an API change).
- Recommendation: A. It follows each underlying rule and matches the stated scope ("at minimum, a person can set the balance"), without an API change.
- Risks: A makes the dialog the first screen with an owner-only part inside a page where all controls were the same (#417 Story 7); the role comes from `tenancy/me`, and an unknown role hides method 2. A member can set a balance and so can change the figure of an account of the owner's (accepted already for transactions, #413 Q3 A, attributable by creator and audit actor). B is simpler but takes a function from members that they can already do by adding a transaction by hand. C is a larger change than this issue.

### Q5. What is "the current balance" with pending deletions? (mine)

The server's current balance leaves out a transaction in its undo window. If the person undoes it later, the balance moves by its amount and no longer equals the value set.

- A. Use the server's balance. When the page itself holds a pending undo panel, the dialog says in text that undoing it will change the balance. No block.
- B. Block the dialog while the page holds a pending undo panel (and say why).
- C. Ignore it.
- Recommendation: A.
- Risks: A cannot warn about a pending undo of another person or of an earlier page session (the screen cannot know; the API has no pending list, #417 Q6). After undo the balance is the set value plus that amount; this is the correct ledger result but may surprise. B is safer on the page but still blind to others, and it makes the person wait up to 11 minutes. C gives no warning even when the screen knows.

### Q6. Details of the adjustment: date and note (mine)

- A. The server sets the date (the server's date, or the opening date when that is later); no date field and no note field in the dialog. The person can edit the line afterwards like any transaction.
- B. A date field (prefilled with the local date) and an optional note in the dialog.
- Recommendation: A. It keeps the dialog to one decision and avoids an adjustment dated before the opening date, which would silently not move the balance (history).
- Risks: A fixes the date; a person who wants to book it for an earlier day must edit the line, and an edit may then make it history (the balance changes again, as for any edit). A can be a day away from the person's local date near midnight (as #417 Q11). B needs the anchor explanation in the dialog and more validation, states and axe cases.

### Q7. Method 2 on an account with no opening date (mine)

An opening balance needs a date (both or neither, #341 A2).

- A. The dialog asks for the date (prefilled with the local date, editable); the #393 limit applies.
- B. The server picks its own date for the person.
- C. Method 2 is unavailable on such an account; use method 1.
- Recommendation: A. It is explicit, the screen needs no server clock, and it follows #393 Story 5.
- Risks: A adds a field only in this case and a possible "too far ahead" refusal; the person may enter a date after existing plans. B hides the choice and the screen cannot show it before saving. C blocks a plain case (a new account with no balance yet).

### Q8. A new balance equal to the current one (mine)

- A. Refuse with a plain message, nothing stored (the screen checks first; the server also refuses).
- B. Accept and do nothing.
- Recommendation: A. A zero-amount transaction is not allowed, and a correction that changes nothing is already refused (#393), so a no-op would need its own rule and a success message that claims a change.
- Risks: A shows a refusal for a harmless action. B hides a possible mistake (the person thinks the balance was different).

### Q9. A difference too large for one adjustment (mine)

The balance range is ±(2^53-1) but the transaction amount limit is 1 to 2^53-1, so the difference between two valid balances can exceed it.

- A. Refuse, with a message; method 2 is the other way where available.
- B. Split into several transactions.
- Recommendation: A. The case only arises beyond about 90 trillion in a currency with two decimals, never in practice.
- Risks: A leaves such an account without method 1 (only the test of the limit meets it). B needs rules for the split, the audit and the list for a case nobody has.

### Q10. Sequence with #417 (issue)

- A. G2 and G3 now; G4 starts after #417 is merged to main; one PR on `issue/394-set-balance` from main.
- B. G4 on a branch stacked on #417's branch.
- Recommendation: A. #417 is the page this dialog sits on, and a stacked PR rebases on every change of #417.
- Risks: A delays G4 until #417 merges (its date is not mine to give). B lets #394's code land earlier in review but breaks if #417 changes its page shape, doubles the diff for the reviewer and is awkward to merge in order.

## Non-functional targets

Reused, not new: NFR-04 and NFR-40 (WCAG 2.2 AA, zero axe violations, Firefox and Chromium, audited-pages list), NFR-98 (balance consistency, the server's), NFR-99 and NFR-94 and NFR-95 (no content or person id in audit, logs, metrics, responses), NFR-83 (one audit record per successful write), NFR-85 (error shape), NFR-80 (tenant isolation), NFR-100 (time of a transaction write), NFR-89 (no account name in the title), the #342 screen NFRs for fixed messages and amount conversion.

New rows are proposed below for the orchestrator to add to `nfr.md` on this issue's branch. I did not edit `nfr.md` (working-tree arrangement of the manifest).

### Proposed NFR rows (to add to nfr.md on this issue's branch)

| ID (proposal) | Category (ISO/IEC 25010) | Target | Verification |
| --- | --- | --- | --- |
| NFR-394-a | Functional suitability (correctness) | After a successful adjustment the balance in the response equals the new balance the caller sent, in 20 of 20 parallel rounds (16 adjustments with 8 adds and 8 deletes on one account), with 0 responses of 5xx, and the balance read afterwards equals the opening balance plus the signed sum of the live transactions on or after the opening date | Integration test on real Postgres (`Category=Integration`) (#394 Story 5) |
| NFR-394-b | Functional suitability (correctness) | The amount typed as the new balance and the shown difference are exact: 0 rounding errors over a unit-test table that includes ±(2^53-1) minor units, the zero-decimal (JPY) and three-decimal (KWD) exponents and a difference above 2^53; 0 uses of floating point on an amount in the dialog code | Unit tests, static rule test (#394 Stories 2, 7) |
| NFR-394-c | Performance efficiency (time behaviour) | A balance adjustment on an account holding 10,000 transactions answers with p95 at most 300 ms server time over 200 sequential requests on the Testcontainers host (informational until a CI baseline exists, as NFR-100) | Integration timing test, reported not gated (#394) |
| NFR-394-d | Functional suitability (completeness) and Maintainability | After the migration and in every response: 0 transactions without a kind (every pre-existing row is "ordinary"); 100 % of adjustments are returned with the kind "balance adjustment" on the read, the write response and every list line; 0 adjustments with a payee; 0 requests of the add or edit routes that change or set a kind; the kind is in 0 audit columns, logs or metric attributes | Integration test on the migrated schema (real Postgres), Contract test (`ledger.json`), canary test (#394 Story 5; extends NFR-99) |
| NFR-394-e | Usability / Accessibility (inclusivity) | In every list line, edit form, delete dialog, undo panel and live message that shows an adjustment, "Balance adjustment" is a text node and the line reads in the same order as an ordinary line; zero axe violations in Firefox and Chromium for the new states (extends NFR-04, NFR-40) | E2E with axe, keyboard test (#394 Stories 3, 7) |

## Contract and test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| Issue scope: one dialog per account, current balance read only, new balance in major units converted as on the account screen | 1, 2 | Unit (form model, conversion), E2E |
| Issue scope, method 1: an adjustment transaction for the difference, creator and last editor recorded | 3, 5 | Integration (real host, Postgres), E2E |
| Issue scope, method 2: the opening balance adjusted so the balance equals the new value; the rule once transactions exist | 4 (Q1) | Integration, E2E |
| How each method appears in the list and the audit record | 3, 5 (Q2) | Integration (canary values), E2E |
| EP-04#1 add (account, date, amount, payee, currency shown not chosen) as used by the adjustment | 3 | Integration, E2E |
| EP-04#2 field checks, exactness, limits | 2, 5 | Unit, Contract, Integration |
| EP-04#3 the adjustment is editable, deletable and undoable like any transaction | 3 | E2E |
| EP-04#4 own space only, two-tenant isolation (both methods) | 5 | Integration, two-tenant tests |
| EP-04#5 creator and last editor, no person id on the wire | 3, 5 | Integration |
| EP-02#4 the balance is the opening balance plus its transactions, after each method | 3, 4 | Integration |
| Concurrency: a stale view is refused, parallel writes never lose a balance (NFR-394-a) | 4, 5 | Integration, 20 rounds |
| Refusals as plain messages | 6 | Unit (message table), E2E |
| Keyboard, screen reader, zero axe violations, reflow, target size (NFR-04, NFR-40) | 7 | E2E Firefox and Chromium, axe, keyboard test |
| Contract: the committed `ledger.json` equals the generated document (new write, kind on responses and list lines); the SPA ledger client lock is re-locked | 5 | Contract, `SpaLedgerClientLockTests` |
| Q2 C: stored, returned, fixed kind; migration of existing rows; no payee for an adjustment; database check; list shows "Balance adjustment" as text; edit, delete, undo keep the kind (NFR-394-d, -e) | 3, 5, 7 | Integration (migrated schema), Contract, Unit, E2E with axe |
| Q2 C: dedicated audit action, transaction id only; closed-set check; existing actions for edit, delete, undo, extension of an adjustment | 5 | Integration with canary values, Audit contract test |
| Done-when: Playwright E2E pass in Firefox and Chromium with zero axe violations; API rules covered by integration tests on the real host, two-tenant isolation included; G5 maps every criterion | all | as above |

## Out of scope

A category on the adjustment (EP-06); payee suggestions or merge (EP-05); a "reconcile with a statement" flow, bulk adjustments and adjusting a balance at an earlier date; transfers and currency conversion; splitting a large difference (Q9 B); choosing the adjustment's date or note (Q6 B); changing #393's owner-only or "has transactions" rules (Q1 B, Q4 C); showing creator and last editor (EP-21#1); any change to #413's transaction model beyond the kind of Q2 C (and its payee rule A16); a pending-deletion list (the screen cannot know other sessions' pending undos, #417 Q6).

G2 alignment (`docs/architecture/394-set-balance.md`, notes N-1 to N-3, decisions D1 to D10; Marco's decisions unchanged): the opening-balance "unchanged" refusal is 400 `ledger.opening_balance_unchanged` (#393's route, reused as is); Story 3's first-line wording holds only without later-dated lines, and the general rule is the current balance equals the new balance; the kind and payee/note refusals are `body_invalid` for a member that does not exist and 409 `ledger.transaction_kind_mismatch` for the wrong edit route; the adjustment's edit heading is "Edit balance adjustment"; the set-balance write's body limit is 4 KiB. G2 also raises O-1 for Marco (an ordinary payee typed "Balance adjustment" looks like an adjustment on screen; recommendation: accept, since the stored kind decides everything that counts); it does not block G3.

Note for G2 (does not block): A16 to A18 are my assumptions on what Q2 C leaves open (no payee on an adjustment, a kind fixed for life, one dedicated audit action for creation only); G2 confirms them with Marco in one line each. Reports and filters by kind stay out of scope: the contract only makes them possible. The transaction-model, contract, SPA client and audit-set changes of Q2 C are in scope.

<!-- gate: G1 | verdict: PASS-WITH-NOTES | issue: #394 -->

