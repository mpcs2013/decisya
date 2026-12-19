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

## Traceability

Gate G5, 2026-12-15, test-engineer. Every acceptance criterion of Stories 1 to 7, the intake criteria, the G2 rules R-394-1 to R-394-10 (R-W24, R-W34 to R-W40 mapped), and the G3 MUSTs M394-01 to M394-05 map to a test below or are marked manual with a reason. **Not run by me** (no dotnet, no npm in this lane): the orchestrator builds with `dotnet build -warnaserror` and runs the classes listed under "How to run". Test names of the Gherkin criteria follow the scenario titles, as for #413.

Abbreviations (all under `tests/`; every .NET class carries its `[Trait("Category", …)]`, AwesomeAssertions only, real host or real Postgres, never a mocked DbContext):

| Short | Class (file) | Trait |
| --- | --- | --- |
| SC | `LedgerBalanceAdjustmentScenarioTests` (`Modules/Decisya.Modules.Ledger.Tests`) | Integration |
| ISO | `LedgerBalanceAdjustmentIsolationTests` (same project) | Integration |
| AUD | `LedgerBalanceAdjustmentAuditTests` (same project) | Integration |
| LIFE | `LedgerAdjustmentKindLifecycleTests` (same project) | Integration |
| MIG | `LedgerTransactionKindMigrationTests` (same project) | Integration |
| PAR | `LedgerBalanceAdjustmentParallelTests` (same project, heavy collection) | Integration |
| API | `LedgerEndpointPostgresTests`, partial `Authentication/LedgerEndpointPostgresTests.BalanceAdjustments.cs` (`Decisya.Api.Tests`) | Integration |
| DOM | `LedgerBalanceAdjustmentDomainTests`, `LedgerTransactionKindTests`, `LedgerBalanceAdjustmentInputTests` (Ledger.Tests, G4 step 3) | Unit |
| AAC | `AuditBalanceAdjustmentActionTests` (`Modules/Decisya.Modules.Audit.Tests`, G4 step 3) | Unit |
| KCR | `LedgerKindContractRuleTests` (Ledger.Tests) | Architecture |
| MOD | `LedgerModelTests` (Ledger.Tests; two tests added at G5) | Unit |
| HRR | `LedgerAdjustmentHandlerRuleTests` (`Decisya.ArchitectureTests`) | Architecture |
| AAS | `AuditAdjustmentActionScanTests` with `AuditAdjustmentActionRule` (`Decisya.ArchitectureTests`) | Architecture |
| EMT | `EntitlementMarkerTests` (`Decisya.Api.Tests`; positive list added at G5) | Unit |
| BFF | `LedgerApiAntiforgeryTests` (`Decisya.Bff.Tests`, G4 step 3) | Integration |
| CON | `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` (`Decisya.ContractTests`) | Contract |
| E2E | `e2e/set-balance.spec.ts`, `e2e/axe.spec.ts` with `e2e/audited-pages.ts`, `e2e/transactions-journey.spec.ts` (frontend-dev) | E2E |
| VIT | Vitest: `set-balance-model.test.ts`, `alert-view.test.ts`, `form-model.test.ts`, `register-model.test.ts`, `undo-model.test.ts`, `transactions-boundary.test.ts`, `accounts-boundary.test.ts`, `api/ledger-transactions.test.ts`, `api/ledger-contract.test.ts`, `audited-pages.test.ts`, `transactions-journey.test.ts`, `money/money-rules.test.ts` (frontend-dev) | SPA |

### Intake and issue criteria

| Criterion | Result | Test(s) |
| --- | --- | --- |
| Issue scope: one dialog per account, current balance read only, new balance in major units converted as on the account screen | mapped | E2E Story 1 and 2 tests (`names the account, shows the server balance as text…`, the five-row `… minor units in the request` outline); VIT `set-balance-model.test.ts` ("validateSetBalance: the conversion of Story 2") |
| Issue scope, method 1 (adjustment transaction for the difference; creator and last editor) | mapped | SC `The_balance_rises_by_an_income_adjustment`, `The_balance_falls_by_a_spending_adjustment`, `Owner_and_member_both_can_adjust`; API `An_owner_or_a_member_sets_the_balance_by_an_adjustment`; E2E `raises the balance by an income…` |
| Issue scope, method 2 (opening-balance adjustment; rule once transactions exist, Q1 A) | mapped | E2E Story 4 tests (owner sets the opening balance, has-transactions reason, member reason, 403, race, unchanged); API (existing #393) `The_owner_corrects_the_opening_balance_and_date`, `The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending`, owner-only 403; API `Setting_a_balance_locks_the_account_like_any_transaction`; PAR `The_correction_of_the_opening_balance_and_a_set_balance_on_an_account_without_transactions_never_both_win` |
| Issue scope: how each method appears in the list and the audit record (Q2 C) | mapped | SC `The_balance_rises_by_an_income_adjustment` (list line kind and null payee); API same + `An_adjustment_keeps_its_kind_over_the_wire…`; AUD `One_audit_record_per_successful_write_with_the_transaction_id_only`; E2E Story 3 list-line assertions |
| EP-04#1 add as used by the adjustment | mapped | SC, API (above) |
| EP-04#2 field checks, exactness, limits | mapped | DOM `LedgerBalanceAdjustmentInputTests` (shape, order, ranges), API `Each_refusal_has_its_status_and_stable_code_and_stores_nothing`, `A_difference_beyond_one_transaction_…`, `A_set_balance_body_that_is_not_JSON…`, `The_set_balance_body_limit_is_4_KiB…`; SC out-of-range tests; VIT `set-balance-model.test.ts` (both bounds, beyond 2^53) |
| EP-04#3 editable, deletable, undoable like any transaction | mapped | LIFE `An_adjustment_keeps_its_kind_through_an_edit_a_move_a_delete_ten_extensions_an_undo_and_a_second_delete`; API `An_adjustment_keeps_its_kind_over_the_wire_and_no_request_can_change_it`; E2E `an adjustment can be edited…`, `a move of an adjustment…`, `the delete dialog, the undo panel…` |
| EP-04#4 own space only, two-tenant isolation, both methods | mapped | ISO (all tests); API `Another_spaces_account_and_adjustment_are_never_reachable_and_every_new_route_answers_the_one_generic_not_found` |
| EP-04#5 creator and last editor, no person id on the wire | mapped | SC `Owner_and_member_both_can_adjust`; LIFE `An_adjustment_edit_changes_the_amount_direction_and_date_and_keeps_its_kind`; API canary (person-id scan) `The_new_balance_the_expected_balance_and_the_difference_never_reach_a_log_…`; `PersonIdExposureTests` (G4 added both routes) |
| EP-02#4 the balance is the opening balance plus its transactions, after each method | mapped | SC `The_adjustment_counts_toward_the_balance_whatever_the_opening_date` (compares with `ExpectedBalanceAsync`); PAR (identity after 20 rounds); API `Parallel_set_balances_beside_adds_…` |
| Concurrency (stale view refused; parallel writes never lose a balance, NFR-394-a) | mapped | PAR `Parallel_adjustments_with_adds_and_deletes_on_one_account_never_lose_a_balance` (20 rounds × 32 requests), API `Parallel_set_balances_beside_adds_through_the_real_host_…` (HTTP half) |
| Refusals as plain messages | mapped | E2E Story 6 outline (nine refusals) + `409 balance changed`, `404`, kind-mismatch; VIT `alert-view.test.ts` |
| Keyboard, screen reader, zero axe violations, reflow, target size | mapped, see note N-3 (N-4 closed) | E2E Story 7 tests, including `…at 200 % zoom… the dialog at 200 % zoom (640 CSS px) loses no content or function` (WCAG 1.4.4) and `… no horizontal scrolling at 320 CSS pixels` (WCAG 1.4.10); `axe.spec.ts` over the ten new `audited-pages.ts` states; VIT `audited-pages.test.ts` |
| Contract: `ledger.json` equals the generated document; SPA lock re-locked | mapped | CON (G4 step 2 evidence: 9/9 after re-lock); VIT `api/ledger-contract.test.ts` |
| Q2 C: stored, returned, fixed kind; migrated rows; no payee; database check; list shows "Balance adjustment" (NFR-394-d, -e) | mapped | MIG (all five tests); LIFE; SC; API; E2E; DOM `LedgerTransactionKindTests`, `LedgerBalanceAdjustmentDomainTests`; MOD (two new tests) |
| Q2 C: dedicated audit action, closed set, existing actions for edit/delete/undo/extension | mapped | AUD; AAC (closed set, writer matrix, converter); AAS; API `An_adjustment_keeps_its_kind_over_the_wire…` (audit sequence) |
| Done-when: E2E in Firefox and Chromium with zero axe violations | **mapped, run evidence in the manifest** | E2E run 1 and 2 (754 + 8 local; the two journey facts run in CI only, note N-2) |
| Done-when: API rules covered by integration tests on the real host, two-tenant isolation included | mapped | API partial `BalanceAdjustments` (host) and ISO, SC, AUD, LIFE, MIG, PAR (real Postgres, real role) |

### Story 1 (open the dialog, current balance)

| Scenario | Test(s) |
| --- | --- |
| The dialog opens from the account's page | E2E `names the account, shows the server balance as text, offers no currency and no chosen method, and focuses the first control` |
| Cancelling changes nothing | E2E `${how} sends nothing, changes nothing and returns focus to the control` (Escape, Cancel) |
| The control is offered to every role | E2E `the control is offered to a ${role}, and the dialog opens` (owner, member) |
| Each Set balance control names its account | E2E `each control names its own account` |
| The entitlement is missing | E2E `the denial page has no control and no ledger request is sent`; server side: EMT `Every_ledger_endpoints_combined_policy_holds_the_live_fallback_policy_and_the_entitlement_requirement` and the new `The_ledger_operations_are_exactly_these_sixteen_…` (both routes hold `Entitlement:ledger.transactions`) |
| The dialog opens only on a loaded page | E2E `a register that did not load (${status}) shows its fixed message and no control`, `an account that is not found has no control` |
| The current balance is the server's | E2E `shows the server balance, which leaves out a deletion in its undo window, and warns that undoing it changes the balance`; SC `The_current_balance_is_the_registers_with_history_a_pending_deletion_and_a_future_dated_line` (the server's counting rule) |

### Story 2 (typed balance, checked before sending)

| Scenario | Test(s) |
| --- | --- |
| Converted with the currency's own exponent (EUR, JPY, KWD, negative) | E2E five rows `… minor units in the request`; VIT `validateSetBalance: the conversion of Story 2`; SC `The_adjustment_keeps_the_accounts_own_currency_and_exponent`; DOM `Minor_units_follow_the_currencys_own_exponent` |
| A form error is shown next to its field and sends nothing (7 rows) | E2E `${entry.name}: the error is next to its field, the field is marked and linked, and nothing is sent`; VIT `validateSetBalance: every field error of Story 2`, "the date of method 2 (Q7)" |
| The balance limits themselves are accepted | E2E `the balance limit ${typed} is accepted by the screen: the request is sent`; VIT `accepts the balance limits themselves…`; SC `A_difference_of_exactly_the_transaction_limit_or_less_is_accepted_…`; API `A_difference_beyond_one_transaction_is_refused_and_the_largest_one_is_accepted` |
| The difference is shown exactly, as text; live region; both bounds | E2E `shows the difference exactly as text in a live region that is mounted first, and recomputes it`; VIT `previewOf (A10)`, `differenceOf … exact at the bounds … beyond 2 to the power 53` |
| A difference too large for one transaction is refused before sending; a server refusal says the same | E2E `refuses a difference too large…`, `says the same words for a server refusal of the difference`; VIT `refuses a difference too large for one adjustment…`; SC/API server refusal |
| The same text as the account screen | VIT `accounts-boundary.test.ts` (R-W24, one module `shared/balance-entry.ts`) |

### Story 3 (method 1)

| Scenario | Test(s) |
| --- | --- |
| The balance rises by an income adjustment (all assertions, kind on read and list, no payee, text in the payee's place, status, focus) | SC `The_balance_rises_by_an_income_adjustment`; API `An_owner_or_a_member_sets_the_balance_by_an_adjustment`; E2E `raises the balance by an income: the exact request, the new line as text, the status and the focus` (asserts the line's text order and `X-XSRF-TOKEN` on the stub) |
| The balance falls by a spending adjustment | SC `The_balance_falls_by_a_spending_adjustment`; API `The_balance_falls_by_a_spending_adjustment_and_may_go_negative`; E2E `lowers the balance by a spending…` |
| Keeps the account's own currency and exponent | SC `The_adjustment_keeps_the_accounts_own_currency_and_exponent` (JPY, KWD) |
| A negative new balance is allowed | SC `A_negative_new_balance_is_allowed`; API (as above); E2E |
| Counts toward the balance whatever the opening date; no opening date | SC `The_adjustment_counts_toward_the_balance_whatever_the_opening_date` (4 rows); API `The_server_dates_the_adjustment_by_its_date_or_the_opening_date_when_that_is_later` (3 rows, with `Date`, `X-Client-Date` and `X-Today` headers that must not matter, M394-02 (d)) |
| Edited, deleted, undone, keeps its kind (edit form without payee and note; kind and payee/note members refused; wrong route 409; creator "you"/"member") | LIFE (all); API `An_adjustment_keeps_its_kind_over_the_wire_and_no_request_can_change_it`; E2E `an adjustment can be edited, with no payee and no note, and keeps its kind`, `a move of an adjustment to another currency…`, `${route} on the other kind says the transaction changed…`; SC `Owner_and_member_both_can_adjust` (creator text) |
| The delete dialog and the undo panel name an adjustment | E2E `the delete dialog, the undo panel and the announcements name an adjustment in text, with no payee`, `two deleted adjustments are told apart by date and amount`; VIT `undo-model.test.ts`, `register-model.test.ts` |
| The kind is told in text on every surface | E2E (above, plus the edit form heading) ; VIT `transactions-boundary.test.ts` (R-W35: one `BALANCE_ADJUSTMENT_LABEL`, payee rendered only in `TransactionSubject.tsx`) |
| Owner and member both can adjust | SC `Owner_and_member_both_can_adjust`; API theory (owner, member); E2E `a member sets a balance as the owner does` |
| Setting a balance locks the account like any transaction | SC and API `Setting_a_balance_locks_the_account_like_any_transaction` |
| Submitting twice adds one adjustment | E2E `a second activation while the first request is pending sends no second request` |
| The antiforgery header is sent | E2E (`xsrf: true` on the adjustment stub, and the journey fact `set-balance-adjustment`, CI only, note N-2); server refuses without it: BFF (both routes added at G4) |

### Story 4 (method 2)

| Scenario | Test(s) |
| --- | --- |
| The owner sets the opening balance; effect stated; no opening date asks for one; negative allowed | E2E `the owner sets the opening balance with the stored date, and focus returns to the control`, `a negative balance is allowed`, `an account with no opening date asks for one…`; the effect text: VIT `messages` in `transactions-boundary.test.ts` and the E2E |
| The account holds a transaction, so the method is unavailable (reason linked, not selectable) | E2E `an account that holds a transaction offers the method as unavailable, with its reason linked, and method 1 stays`; VIT `methodTwoAvailability` truth table |
| A transaction in its undo window blocks the method | API (existing) `The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending` (409 `account_has_transactions`, success after the deadline); E2E `an account that gets a transaction while the dialog is open…` (the reason text carries the undo-window sentence) |
| The method is for the owner only (member, role unknown, server 403) | E2E `a member gets the owner-only reason, and method 1 stays`, `a role lookup that never answers…`, `a 403 on method 2 says only the owner can, and reads the role once, never in a loop`; server: API (existing #393 owner-only), EMT positive list (five account writes keep `Ledger.Owner`) |
| The account gets a transaction while the dialog is open | E2E (as above); PAR `The_correction_of_the_opening_balance_and_a_set_balance_…never_both_win` |
| Nothing to change | E2E `the "unchanged" refusal of the correction says nothing was changed, next to the balance field`; API (existing #393) 400 `ledger.opening_balance_unchanged` (G2 N-1) |

### Story 5 (API rules)

| Scenario | Test(s) |
| --- | --- |
| The server computes the difference | SC `The_balance_rises_by_an_income_adjustment`, `…falls…`; API `An_owner_or_a_member_sets_the_balance_by_an_adjustment`; KCR `The_set_balance_request_has_exactly_the_new_and_the_expected_balance_both_money` (no kind, direction, amount, date, payee or creator in the request) |
| The kind is stored, returned and fixed (read and list, migrated rows, DB checks, kind member, wrong route, move keeps it) | MIG `Every_existing_row_reads_ordinary_after_the_migration_and_no_default_is_left`, `Both_checks_exist_validated_in_the_catalogue_…`, `The_database_refuses_an_adjustment_with_a_payee_or_a_note_an_ordinary_row_without_a_payee_and_an_unknown_kind`, `An_insert_that_forgets_the_kind_…`; LIFE; API `An_adjustment_keeps_its_kind_over_the_wire…`; MOD, KCR |
| An adjustment creates no payee | SC `The_balance_rises_by_an_income_adjustment` (payee rows equal), LIFE `An_adjustment_edit_changes_…`, API (payee count 0), HRR `The_set_balance_handler_never_references_PayeeBook_…` |
| A stale expected balance is refused (409, nothing stored, no audit, no detail) | SC `A_refused_set_balance_stores_nothing` ("a stale expected balance", checked before "unchanged"); API `Each_refusal_has_its_status_and_stable_code_and_stores_nothing` (409 `ledger.balance_changed`, body has only problem members, no balance echoed) |
| The new balance equals the current one | SC (same theory) ; API (409 `ledger.balance_unchanged`) |
| The adjustment would exceed the transaction limit | SC `A_difference_beyond_one_transaction_is_refused_and_nothing_is_stored`; API `A_difference_beyond_one_transaction_is_refused_and_the_largest_one_is_accepted` (409 `ledger.adjustment_out_of_range`) |
| Invalid input is refused with a generic validation error (5 rows) | API `Each_refusal_has_its_status_and_stable_code_and_stores_nothing` (shape, currency, range, string/fraction/exponent, schema members, arrays), `A_set_balance_body_that_is_not_JSON_or_has_another_charset…`, `The_set_balance_body_limit_is_4_KiB_and_the_adjustment_edits_is_8_KiB` (G2 N-5); DOM `LedgerBalanceAdjustmentInputTests` |
| The same entitlement, roles and tenancy as a transaction add | API owner/member theory; EMT (entitlement policy on both routes, no `Ledger.Owner`); the refusal of a space without the key is the group policy, proved structurally for all sixteen operations (the same policy refuses every ledger route; #341 covers the refusal over HTTP) |
| Antiforgery | BFF (`POST …/balance-adjustments` and `PUT …/balance-adjustment` without `X-XSRF-TOKEN` refused, nothing forwarded) |
| Another space's account is never reachable (adjustment; opening balance) | ISO `Another_spaces_account_and_adjustment_are_never_reachable` (7 rows), `A_foreign_account_is_not_found_whatever_the_body_would_otherwise_say` (5 rows); API isolation test (foreign vs missing, byte-identical shape, A and B unchanged) |
| A caller without a resolved space gets nothing | SC `A_caller_without_a_resolved_space_is_refused_before_any_ledger_query`; API `A_caller_with_no_membership_or_no_tenant_is_refused_before_any_ledger_query_on_both_new_routes` |
| One audit record per successful write, with no content | AUD `One_audit_record_per_successful_write_with_the_transaction_id_only`, `No_content_in_the_record`; API `An_adjustment_keeps_its_kind_over_the_wire…` (audit sequence), canary test; AAC; AAS |
| A failed audit write or ledger write rolls the adjustment back | AUD `A_failure_leaves_the_write_undone_and_no_audit_record` (set balance and adjustment edit × audit, ledger write, commit); API canary (500 on audit fault and on a forced check violation, then the success path still works) |
| Parallel adjustments and writes never lose a balance | PAR; API `Parallel_set_balances_beside_adds_…` |

### Story 6 (refusals in plain words) and Story 7 (accessibility)

Story 6: E2E `Story 6: the refusals of method 1` (nine rows), `409 balance changed…`, `404…`, `a refused amount does not close the dialog…`, plus the method 2 rows of Story 4 and the kind-mismatch row of Story 3; VIT `alert-view.test.ts` (R-W38, no status, code, title, detail or trace id).
Story 7: E2E `keyboard only…`, `an unavailable method is skipped by the keyboard…`, `the controls are at least 24 by 24 CSS pixels and the dialog needs no horizontal scrolling at 320 CSS pixels` (WCAG 1.4.10, 2.5.8), `Story 7: keyboard, text and reflow › at 200 % zoom › the dialog at 200 % zoom (640 CSS px) loses no content or function` (WCAG 1.4.4; `set-balance.spec.ts:1150`), `the account name with markup and bidi controls is text…`, `nothing about the balance is kept on the device…`; zero axe violations: `axe.spec.ts` over the ten audited states (`set-balance-open`, `set-balance-adjustment-preview`, `set-balance-opening-owner`, `set-balance-opening-has-transactions`, `set-balance-opening-member`, `set-balance-errors`, `set-balance-changed`, `transactions-after-adjustment`, `edit-adjustment`, `delete-adjustment-undo`) in Firefox and Chromium; "The new states are in the list": VIT `audited-pages.test.ts`; "Text is shown as text": VIT `transactions-boundary.test.ts` (R-W36 no raw HTML sink). Screen reader reading is manual, see N-3.

### G3 MUSTs

| MUST | Test(s) |
| --- | --- |
| M394-01 (a) one generic 404, whatever the body | ISO `A_foreign_account_is_not_found_whatever_the_body_would_otherwise_say`; API isolation test (stale, unchanged, USD, beyond-one-transaction bodies; pending and live ids; stale version) |
| M394-01 (b) positive list of owner/no-owner routes | EMT `The_ledger_operations_are_exactly_these_sixteen_with_the_owner_policy_on_exactly_the_five_account_writes` (method and pattern, no prefix exemption, no lowered count) plus the existing count test |
| M394-01 (c) two-tenant matrix | ISO; API isolation test (B sets A's balance, edits A's adjustment, moves it into B's account, ordinary edit on it, B's own adjustment into A's account, method 2 on A's empty account; A's rows, `lock_version`, opening balance, audit unchanged) |
| M394-01 (d) non-member and None/Invalid tenant refused before any ledger query | SC (module level, command count 0), API (command log empty on both routes) |
| M394-01 (e) BFF antiforgery | BFF |
| M394-02 (a) order and the register's counting rule | SC `The_current_balance_is_the_registers_…`; HRR (`SummarizeAsync` and `BalanceGuard.AllowsAsync` referenced); the lock/purge order rule `LedgerLockRuleTests.Each_handler_takes_the_account_lock_before_…` (G4 list now ten handlers) |
| M394-02 (b) exact arithmetic, never a 500 | SC out-of-range and range-edge tests; API `A_new_balance_that_pushes_a_later_dated_line_out_of_range_…` (409 `balance_out_of_range`) |
| M394-02 (c) only `newBalance` and `expectedBalance` from the request | KCR; API body-schema rows |
| M394-02 (d) the server's date, the `Date` header ignored | SC date theory, API date theory with hostile headers |
| M394-02 (e) every refusal leaves nothing, fault matrix | SC `A_refused_set_balance_stores_nothing` (rows, payees, audit, balance, `lock_version`); AUD fault matrix |
| M394-02 (f) concurrency and the method 2 against method 1 race | PAR (both tests) |
| M394-03 (a) R-394-1, R-394-2, kind members refused | DOM `Kind_has_no_setter_and_no_method_writes_it`; `LedgerActorReaderRuleTests` (exact per-member readers of `Record`, `Edit`, `RecordAdjustment`, `EditAdjustment`); KCR; API |
| M394-03 (b) kind check directly after the version check; moves keep the kind | LIFE `The_kind_check_comes_directly_after_the_version_check`, `The_ordinary_edit_route_on_an_adjustment_…`, `The_adjustment_edit_route_on_an_ordinary_transaction_…`, the life-cycle test |
| M394-03 (c) the database is the second layer, from `pg_constraint`, validated | MIG `Both_checks_exist_validated_in_the_catalogue_…`, `The_database_refuses_…` |
| M394-03 (d) no null-payee 500: delete, undo, ten extensions, second delete, list and get | LIFE life-cycle test, `An_expired_deleted_adjustment_is_purged_…`, `The_register_reads_an_adjustment_and_an_ordinary_line_side_by_side…`; API life-cycle test |
| M394-03 (e) migration shape, no default | MIG `Every_existing_row_reads_ordinary_…`; MOD; the script text was hand-checked by the main session at G4 step 2 (no script-text test exists; see N-5) |
| M394-04 (a) closed set, 14 and 11 codes, writer matrix | AAC; `AuditModelAndRegistrationTests`, `AuditWriterTests` (G4 fix-up); `LedgerAuditTests` (28 rows, action 14) |
| M394-04 (b) one record per success, subject only, none for a refusal | AUD; API; PAR (action counts); AAS |
| M394-04 (c) audit migration and script wording | main session hand-check at G4 step 2; no test (note N-5) |
| M394-04 (d) the four new outcomes mapped in the report and the refusal map | SC and LIFE (each outcome reached); API (each status and code); the canary test's metric reasons `balance_changed`, `balance_unchanged`, `transaction_changed` |
| M394-04 (e) canaries in logs, spans, metrics, audit columns, problem bodies | API `The_new_balance_the_expected_balance_and_the_difference_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body` (success, six refusals, audit failure, forced check violation); AUD `No_content_in_the_record` |
| M394-05 (a) to (e) the screen trusts the server, fails closed, text as text | VIT `api/ledger-transactions.test.ts` (R-W37), `transactions-boundary.test.ts` (R-W35, R-W36), `set-balance-model.test.ts`, `alert-view.test.ts`; E2E (role read once, request counts, in-flight guard, text nodes, no storage); journey facts `set-balance-opening` and `set-balance-adjustment` (CI only, N-2) |

### G2 architecture-test rules

| Rule | Test(s) | Red and green |
| --- | --- | --- |
| R-394-1 kind fixed | DOM `Kind_has_no_setter_and_no_method_writes_it`, `The_kind_of_an_…_survives_an_edit_a_delete_and_an_undo`, `Edit_refuses_a_balance_adjustment…`, `EditAdjustment_refuses_an_ordinary_transaction…`; `LedgerActorReaderRuleTests.LedgerTransaction_Record_Edit_and_the_two_adjustment_members_are_called_only_by_…` (exact per-member readers) | existing fixtures of the reader rule |
| R-394-2 requests | KCR (`No_ledger_request_has_a_kind_type_payee_id_balance_or_difference_member`, `The_contracts_hold_exactly_the_eight_request_types…`, the two exact-members tests, `The_ordinary_transaction_requests_keep_a_required_non_nullable_payee`, the identity list over the two new requests) | **new rule, own fixtures**: `Red_each_forbidden_member_name_is_reported_in_any_letter_case` (5 records), `Green_the_two_balances_of_the_set_balance_request_are_not_forbidden_names`, `Red_a_nullable_payee_is_reported_and_green_a_required_payee_passes` |
| R-394-3 public surface | `LedgerOpeningDateRulesTests` (G4 lists: types, 29 codes, three exported module types), KCR `The_wire_kinds_are_exactly_ordinary_and_balanceAdjustment`, `A_transaction_response_carries_kind_after_direction_…` | n/a (exact lists) |
| R-394-4 model | MOD `The_kind_is_a_varchar_32_not_null_text_code_…`, `The_two_kind_checks_carry_the_text_of_the_design_…`, `Both_transaction_foreign_keys_…` (payee optional), `The_named_keys_indexes_and_checks_exist`, `The_migration_snapshot_matches_the_model_with_no_pending_changes`; DOM `LedgerTransactionKindTests` (converter round trip, undefined value throws) | n/a (model assertions) |
| R-394-5 lock, purge, transaction discipline, no PayeeBook | `LedgerLockRuleTests` (ten handlers), `ExplicitTransactionRule`, `LedgerActorReaderRuleTests` (G4 lists); HRR (`PayeeBook_is_referenced_only_by_…`, `The_set_balance_handler_never_references_PayeeBook_…`, `…computes_the_balance_with_the_registers_counting_rule…`) | **new rule**: `Red_a_type_other_than_the_two_ordinary_writers_that_resolves_a_payee_is_reported` (3 rows), `Green_the_same_reference_from_an_ordinary_writer_passes`, `Red_a_same_named_handler_in_another_assembly_is_never_exempt`, `Red_a_handler_without_the_counting_rule…` |
| R-394-6 endpoint metadata | EMT (counts at G4, positive list at G5) | the positive list is itself the red guard: a route that gained or lost the owner policy or its operation changes a tuple |
| R-394-7 audit | AAC, `AuditModelAndRegistrationTests`, `AuditWriterTests`, `AuditActionFamilyScanTests` (Ledger family), AAS (single use) | **new rule**: five red rows, two handler-names-another-action rows, a handler-does-not-append row, green rows, a comment row, and a red/green on the real handler's own text |
| R-394-8 contract | CON | n/a (deep equality with the committed document) |
| R-394-9 DI | `LedgerRegistrationTests` (G4); the real host starts with scope validation: API `The_real_host_starts_with_scope_validation_and_every_transaction_operation_resolves_from_a_request_scope` | n/a |
| R-394-10 personal data and amounts | KCR (`A_transaction_response_carries_kind_…`: `[Sensitive]` and nullable payee and note), `LedgerPersonalDataTests` (every payee/note member), `PersonalDataLogRuleTests` unchanged; API canary test | n/a |
| R-W24, R-W34 to R-W40 (SPA) | VIT: `transactions-boundary.test.ts`, `accounts-boundary.test.ts`, `set-balance-model.test.ts`, `api/ledger-transactions.test.ts`, `alert-view.test.ts`, `api/ledger-contract.test.ts`, `audited-pages.test.ts`, `transactions-journey.test.ts`, `money/money-rules.test.ts` | frontend-dev's |

### frontend-dev's six reported deviations from the G2 note

| # | Deviation | Verdict |
| --- | --- | --- |
| 1 | An empty new balance shows `FIELD_BALANCE_EMPTY` ("Enter the new balance.") instead of `FIELD_AMOUNT_NEEDED`, whose text names the opening balance | **Accepted.** G1 Story 2 asks for an error text next to the field; the reused text would mislead on method 1. Covered by VIT and the E2E error rows |
| 2 | No `lineLabel` in #417's tree; `TransactionSubject` and `subjectParts` instead | **Accepted.** G1 asks for the words as text in the list line, edit form, delete dialog, undo panel and announcements; the E2E asserts each |
| 3 | R-W26 "never `disabled`" exempts `SetBalanceDialog.tsx`, pinned to exactly one native `disabled` (the opening-balance radio); the `bdi` threshold 6 to 3 (R-W35 replaces the per-file payee count) | **Accepted for the exemption** (G1 Story 4 and 7 require an unavailable method "exposed as disabled" with its reason linked). **For G6 to read**: the lowered `bdi` threshold weakens a rule on its face; it is replaced by R-W35 (payee rendered only in `TransactionSubject.tsx`), which is the stricter rule, but the diff of `transactions-boundary.test.ts` deserves the reviewer's eye |
| 4 | `UndoLabel.payee` is `string | null`; the label key is the displayed text | **Accepted.** It is O-1 A (Marco): an adjustment and a payee typed "Balance adjustment" both get date and amount; E2E `an ordinary payee typed "Balance adjustment" stays an ordinary line…` |
| 5 | The preview paragraph is keyed by its text so each sentence is announced | **Accepted.** G1 Story 2 asks for a polite live region message "when it appears or changes" |
| 6 | The transactions boundary allows `../api/tenancy` (`fetchOwnRole`, `OwnRole`) and `calendar-date` from `set-balance-model.ts` | **Accepted.** R-W24 (changed) names the tenancy import; Q7 needs the calendar check; `money-rules.test.ts` (R-W2) lists the file |

### Notes, gaps and what could not be mapped

- **N-1 (condition met).** I wrote the .NET tests without running them. The verdict below held only if the orchestrator's `dotnet build -warnaserror` was clean and the classes in "How to run" green. Three integration tests had timed out or failed in the full run; re-run alone on 2026-12-19 (manifest "G5 run evidence") they passed: `LedgerAdjustmentKindLifecycleTests.A_stale_version_of_an_adjustment_is_refused` 1/1, `LedgerAuditTests.The_database_refuses_a_malformed_audit_row_inserted_with_raw_SQL_as_the_owner_and_as_decisya_ledger` 19/19, Api `LedgerEndpointPostgresTests.Parallel_creates_through_the_real_host_never_pass_the_limit_and_never_return_a_5xx` 3/3. The condition is met; CI's Integration job on the PR stays the binding run.
- **N-2 (CI only).** The real-stack journey's two new facts (`set-balance-opening`, `set-balance-adjustment`, `own-accounts` path) ran in neither local E2E run (Marco's space had two accounts, so the path was `existing-account`). Their binding run is CI's `e2e` job. No gap for frontend-dev; an open fact for G7.
- **N-3 (manual).** A real screen reader pass (reading order "date, Balance adjustment, direction and amount, balance after"; polite announcements) is manual, as for #417. What is automated: the accessible text order of the line (E2E), live-region mounting (E2E), zero axe violations.
- **N-4 (closed).** G1 Story 7 names "200 % zoom and 320 CSS px". 320 CSS px (WCAG 1.4.10) has `… no horizontal scrolling at 320 CSS pixels`. The 200 % zoom gap (WCAG 1.4.4) is closed by `src/Decisya.Web/e2e/set-balance.spec.ts:1150`, "Story 7: keyboard, text and reflow › at 200 % zoom › the dialog at 200 % zoom (640 CSS px) loses no content or function" (commit `170d54d`): 640 by 400 CSS px viewport with deviceScaleFactor 2; no horizontal scroll on the page or in the dialog; every dialog control scrolled into view, in the viewport and at least 24 by 24 CSS px; Cancel and submit enabled. I read the test and it matches. The owner's local run on 2026-12-19 passed 6/6 (Firefox 3, Chromium 3, `--repeat-each=3`). CI's `e2e` job stays the binding run.
- **N-5 (manual, no test).** The text of the two migration scripts' rollback headers and the idempotent `deploy/sql` scripts (M394-03 (e), M394-04 (c)) has no test: the main session hand-checked them at G4 step 2 and G6 reads the diff. The `Up` of `AddTransactionKind` is proved by behaviour (MIG), not by text.
- **N-6 (not automated, by design).** NFR-394-c (timing of an adjustment on an account with 10,000 transactions, p95 at most 300 ms) is "informational until a CI baseline exists" in G1; I wrote no timing test. It is a candidate for the phase backlog (#243), not a failure.
- **N-7 (G2 edge, not testable with the default configuration).** The 366-day edge (`Ledger:OpeningDateMaxDaysAhead = 366`, a later edit meeting `transaction_date_invalid`) needs a non-default setting; the 180-day edge at the default is covered (SC). Recorded as accepted by G2 D6.
- **N-8 (kind rows in the DB "second layer" for method 2).** Method 2 reuses #393's route unchanged; its owner-only 403 is proved by the existing #393 tests and the EMT positive list, and is not repeated.
- **Unmapped: none.** Every criterion above maps to at least one test, or is marked manual (N-3, N-5), CI-only (N-2) or informational (N-6).

### How to run (orchestrator, PowerShell, from `C:\`, one project at a time as in the G4 evidence)

- Build: `dotnet build -warnaserror -nodeReuse:false` (a nullable or analyzer finding in a new file comes back to me).
- Fast: `dotnet test --no-build --filter-not-trait "Category=Integration" --filter-not-trait "Category=E2E" --filter-not-trait "Category=AppHost"` (covers KCR, MOD, HRR, AAS, EMT, DOM, AAC).
- Ledger integration: `dotnet test --project tests/Modules/Decisya.Modules.Ledger.Tests --no-build --filter-trait "Category=Integration"` (SC, ISO, AUD, LIFE, MIG, PAR; PAR is heavy, 20 rounds each).
- Api integration: `dotnet test --project tests/Decisya.Api.Tests --no-build --filter-class "*LedgerEndpointPostgresTests"`.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #394 -->

