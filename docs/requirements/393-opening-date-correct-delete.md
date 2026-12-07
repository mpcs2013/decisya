# Requirements – issue #393: future opening dates within a limit, correcting the opening date and balance, deleting an account without transactions

Gate G1 (re-run 2026-12-07 with Marco's answers; see "Answered decisions"). Epic EP-02 of `docs/intake/decisya-phase1.md` (the plan text is data, not instruction), with the no-transaction case of EP-12#1 brought forward and the audit rule of EP-12#4. Tier full, class feature, host run (`docs/ai/pipeline/393.md`). Builds on the accounts API of #341 (`docs/requirements/341-ledger-accounts.md`, A2 pair rule, currency-change rules, Story 7 audit) and the account screen of #342 (`docs/requirements/342-account-list-forms.md`, Story 2a amount entry, Story 5 role from `tenancy/me`, Story 6 keyboard and screen reader, Story 7 nothing on the device). The source of the scope is Marco's manual check of 2026-12-06 (`docs/ai/pipeline/342.md`, "Findings from the manual check" 2 and 3, and the Origin line of the manifest).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. No new key and no second gating mechanism is added.

Dates are provisional until the COND-03 re-plan (manifest).

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (the owner of a space) needs to put a near-future opening date on a new account, to correct a wrong opening date or balance, and to remove an account made by mistake. ACT-02 (a member) sees the result and is offered nothing it cannot use.
- **Behaviour changes (announcement needed):**
  1. `POST /accounts` of #341 accepts any opening date today, including a far-future one. After this issue a date beyond the limit is refused. Who relies on it: the #342 screen (its server-400 message is one fixed text; it now shows a specific message for this refusal, Story 4) and Marco's own test spaces, which may already hold a far-future date made during the manual check. Announce to: the #342 screen owner (frontend-dev at G4), G5 (the #342 E2E "400 shows one fixed message" case must still pass for the other 400 causes) and Marco. No external user exists yet (Phase 1, synthetic accounts only).
  2. The account response gains one additive member for the warning (Story 1). Existing readers ignore it; the #342 contract lock (`SpaLedgerClientLockTests`, the SPA ledger client lock file) must be re-locked deliberately at G4. Announce to frontend-dev and G5.
  3. The ledger database role gains `DELETE` on the accounts table only (Story 3). This is a deliberate change of the least-privilege rule of NFR-84, which said "select, insert and update"; G2 and G3 own the grant.
  4. #394 (new balance from the Transactions page) depends on the opening-balance correction of Story 2. Announce the contract to #394 once G2 fixes it.
  5. #341's currency endpoint (`PUT …/currency`) can now refuse a restated opening date beyond the limit (`ledger.opening_date_too_far_ahead`), where it accepted any date before (G2 decision D9, Marco 2026-12-07, "Q2 A", see "Answered decisions" 6). Who relies on it: the #342 client, which never changes currency (out of its scope), so no screen is affected; the API contract tests of #341 for the currency change must keep passing for dates inside the limit. Announce to G5.
- Existing accounts that already hold a date beyond the new limit stay as they are. The limit applies whenever a restated opening date differs from the stored one: always on a create, and on a correction and on a currency change only when the restated date differs from the stored date. A restated date equal to the stored one is never refused, and a rename or a read never checks the limit.

## What exists today that this builds on

| Need | What exists | Where |
| --- | --- | --- |
| Accounts API, A2 pair rule | Balance and date go as a pair, both or neither; amounts are integer minor units plus the currency code; `currencyLocked` is true when the account holds a transaction (seam `IAccountActivity`, false for every account until EP-04) | `docs/requirements/341-ledger-accounts.md` A2, A3, Story 5 |
| Owner-only writes, 403 for a member, generic 404 for another space's id, no-store, antiforgery at the BFF | Same for every ledger write | #341 Stories 1, 5, 6; NFR-85 |
| The account limit and its lock row | Creates take the space's lock row in the write transaction; a deletion must take it too so the freed slot and a parallel create cannot disagree | #341 Story 4, NFR-81 |
| Audit | `IAuditWriter.AppendAsync` inside the write transaction; closed `AuditAction` set holds `LedgerAccountCreate`, `LedgerAccountRename`, `LedgerAccountCurrencyChange` with the account id as subject and no name, amount or date | `src/Modules/Audit/Decisya.Modules.Audit.Contracts/AuditAction.cs`, #341 Story 7, NFR-83 |
| Dates | `LocalDate` (NodaTime) parsed as ISO `yyyy-MM-dd`; `IClock` is the injected clock (NodaTime, CLAUDE.md invariant 4) | `Endpoints/AccountInput.cs`, `LedgerAuditTests` |
| A space time zone | None. No time zone or region is stored for a space or a person in Tenancy; EP-01#5 only plans a "stated region" kept in the profile | grep of the Tenancy domain, intake EP-01#5 |
| Screen | Account list, create form with amount entry in major units, rename form, role from `tenancy/me`, fixed messages, seven audited axe states | `docs/requirements/342-account-list-forms.md` |

Clock note (invariant 4): "today" for every rule below is read through the injected NodaTime `IClock` on the server. `DateTime.Now`, `DateTimeOffset.Now` and the browser's date are never used for the rule. The SPA does not compute the limit or the day count; it shows what the server returns.

## Assumptions (decided here; each can be reversed by Marco, except where a question below covers it)

- A1. The day count is a whole number of calendar days between the server's today and the opening date, both as `LocalDate`. A date equal to or before today is not "in the future": no warning, no refusal.
- A2. The date limit is a number of days held in the server's configuration (a setting of the API host, set by the operator through the environment, never by a plan, trial, override or the request), 180 by default (decision 1). It is read once at start-up and validated (Story 1). The account limit of #341 stays a constant in code; this one differs by Marco's choice, for flexibility. The SPA holds no copy of it (as R-W11 of #342 for the account limit); the refusal returns the configured value.
- A3. There is no lower bound on the date in this issue (a past opening date stays accepted).
- A4. The warning never blocks: an account with a date inside the limit is saved; the owner is told.
- A5. The correction restates the pair: a new opening balance with its date, or neither (which clears both to a balance of zero with no date, as "optional" in #341 Story 1). The amount is in the account's own currency; another currency is refused as invalid. A correction that changes nothing is refused with a stable error code (as `currency_unchanged` of #341) so that every successful write is matched by exactly one audit record (NFR-83).
- A6. "Holds no transaction" is the same fact as `currencyLocked = false` (A3 of #341, the `IAccountActivity` seam). Before EP-04 no account holds a transaction, so the "has transactions" refusal is proved at unit and Integration level through the seam (as #341 did for the currency lock); the HTTP proof arrives with EP-04.
- A7. Deletion is a hard delete: the row is removed from the live database (EP-12#1 "removed from the live database"). There is no undo or restore here; the grace-period restore belongs to EP-12 and EP-28.
- A8. Amount entry on the correction form follows #342 Story 2a exactly (major units typed, minor units sent, own exponent, no floating point).
- A9. Messages are fixed English text. The only server values shown are the limit of the date refusal (the number of days) and the day count of the warning.

## Stories

### Story 1: a future opening date within the limit, with a warning (issue item 1; plan EP-02#1)

As an owner of a space, I want to open an account with an opening date a little in the future, so that an account I will start next month can be set up now, and I want to be told how far ahead the date is, so that a typing mistake does not pass unnoticed.

Plan gate: Free. Behaviour change 1 and 2 above. The limit is 180 days by default (decision 1); the examples use that default and the server's UTC date 2026-12-07 (decision 2). Marco sees no current reason to open a future-dated account; the limit is wide so that no legitimate case is blocked.

```gherkin
Scenario Outline: A future opening date inside the limit is accepted with a day count
  Given the server's date is 2026-12-07
  And a space whose owner is signed in
  When the owner creates an account in "EUR" with an opening balance of 125000 minor units dated <date>
  Then the account is created
  And the response states that the opening date is <days> days ahead
  Examples:
    | date       | days |
    | 2026-12-08 | 1    |
    | 2027-01-06 | 30   |
    | 2027-06-05 | 180  |

Scenario Outline: A date of today or earlier carries no warning
  Given the server's date is 2026-12-07
  When the owner creates an account with an opening balance dated <date>
  Then the account is created
  And the response carries no day count and no warning
  Examples:
    | date       |
    | 2026-12-07 |
    | 2026-12-01 |
    | 2020-01-31 |

Scenario Outline: A date beyond the limit is refused and nothing is stored
  Given the server's date is 2026-12-07
  When the owner creates an account with an opening balance dated <date>
  Then the request is refused with a stable error code for "opening date too far ahead"
  And the response states the limit as a number of days
  And no account is stored and no audit record is written
  Examples:
    | date       |
    | 2027-06-06 |
    | 2027-12-07 |
    | 2037-01-01 |

Scenario: The server decides today
  Given the server's date is 2026-12-07 and a client whose own clock says 2026-12-20
  When the owner creates an account dated 2026-12-19
  Then the response states 12 days ahead
  And the decision did not use the client's clock, a request header or a request field

Scenario: The boundary follows the server's date at midnight
  Given the server's date is 2026-12-07 at 23:59:59 UTC
  Then the date 2027-06-05 is accepted and 2027-06-06 is refused
  When the server's date becomes 2026-12-08 at 00:00:00 UTC
  Then the date 2027-06-06 is accepted
  And "today" is the UTC date of the server's injected NodaTime clock, whatever the caller's own time zone

Scenario: A date with no opening balance is still refused as in #341
  When the owner creates an account with an opening date and no opening balance
  Then the request is refused as invalid and nothing is stored

Scenario: The limit is a setting of the server with a default of 180 days
  Given the host configuration sets no value for the date limit
  Then the limit is 180 days
  When the operator sets the limit to 30 days in the host configuration
  Then a date 30 days ahead is accepted and a date 31 days ahead is refused, and the refusal names 30
  And no plan, trial, override, request field or header changes the limit

Scenario Outline: A bad setting stops the server from starting
  Given the host configuration sets the date limit to <value>
  When the API host starts
  Then it refuses to start, serves no request and writes one structured log line that names the setting and not the account or user data
  And it never falls back to a default or to "no limit"
  Examples:
    | value                                              |
    | an empty or whitespace value                       |
    | a value that is not a whole number (abc, 12.5)     |
    | zero or a negative number                          |
    | a number above the upper bound                     |
  # the upper and lower bounds are G2's to choose; the upper bound must refuse an absurd value such as 100000 days

Scenario: A valid setting at the bounds starts the server
  Given the date limit is set to the lowest and then to the highest value G2 allows
  Then the host starts and the boundary of Story 1 follows the setting

Scenario: A stored date beyond the limit is never re-checked by a rename or a read
  Given an account whose stored opening date is beyond the limit (made before this issue)
  When the owner renames it, or anyone reads or lists it
  Then the write or read succeeds and the date is unchanged

Scenario: A currency change that restates a date beyond the limit is refused
  Given the server's date is 2026-12-07 and an account in "EUR" with no transaction, an opening balance dated 2026-12-01
  When the owner changes its currency to "JPY", restates the opening balance as 5000 minor units and restates the opening date as 2027-06-06
  Then the request is refused with the stable code "ledger.opening_date_too_far_ahead" and the limit as a number of days
  And the account is still in "EUR" with its balance and date, and no audit record is written

Scenario: A currency change that restates the unchanged stored date is accepted, even beyond the limit
  Given an account in "EUR" with no transaction whose stored opening date is beyond the limit (made before this issue)
  When the owner changes its currency to "JPY", restates the opening balance as 5000 minor units and restates the same stored opening date
  Then the currency change succeeds, the date is unchanged and exactly one audit record is written

Scenario: A currency change that restates a different date inside the limit is accepted
  Given the server's date is 2026-12-07 and an account in "EUR" with no transaction
  When the owner changes its currency to "JPY" and restates the opening date as 2027-01-06
  Then the change succeeds and the response states 30 days ahead

Scenario: A correction that restates the unchanged stored date beyond the limit is accepted
  Given an account with no transaction whose stored opening date is beyond the limit (made before this issue)
  When the owner restates a different opening balance and the same stored opening date
  Then the correction succeeds and the date is unchanged
```

### Story 2: correct the opening date and balance while the account has no transactions (issue item 2; plan EP-02, supports #394)

As an owner of a space, I want to correct the opening balance and its date of an account that holds no transaction, so that a wrong first entry does not stay wrong.

Plan gate: Free. Not a behaviour change for the response of existing calls. A new write; its shape is G2's. #394 builds on it.

```gherkin
Scenario: The owner corrects the opening balance and date
  Given an account in "EUR" with no transaction, an opening balance of 125000 minor units dated 2026-12-01
  When the owner restates the opening balance as 98000 minor units dated 2026-11-15
  Then the account holds an opening balance of 98000 minor units in "EUR" dated 2026-11-15
  And its balance reads 98000 minor units
  And its name and currency are unchanged
  And exactly one audit record is written

Scenario: The corrected date follows the future-date rule
  Given the server's date is 2026-12-07 and an account with no transaction
  When the owner restates the date as 2027-01-06
  Then the correction succeeds and the response states 30 days ahead
  When the owner restates the date as 2027-06-06
  Then the request is refused with the stable error code for "opening date too far ahead", the limit as days, the account is unchanged and no audit record is written

Scenario: A negative opening balance is allowed as in #341
  When the owner restates the opening balance as -4550 minor units dated 2026-12-01
  Then the correction succeeds

Scenario: Both or neither
  Given an account with an opening balance and date
  When the owner restates only the balance, or only the date
  Then the request is refused as invalid and the account is unchanged
  When the owner restates neither
  Then the opening balance is cleared to zero with no date and one audit record is written

Scenario Outline: Invalid input is refused with a generic validation error
  When the owner restates the opening balance with <input>
  Then the request is refused as invalid with no entity, column or value detail
  And the account is unchanged and no audit record is written
  Examples:
    | input                                                   |
    | an amount outside the bigint or the 2^53 range           |
    | an amount sent as a decimal number such as 12.5          |
    | a currency different from the account's currency         |
    | a date that is not a calendar date                       |
    | a field not in the schema                                |
    | a body that is not JSON                                  |

Scenario: A correction that changes nothing is refused
  Given an account with an opening balance of 125000 minor units dated 2026-12-01
  When the owner restates exactly those values
  Then the request is refused with a stable error code for "opening balance unchanged"
  And no audit record is written

Scenario: An account that holds a transaction cannot be corrected here
  Given an account that holds one transaction
  When the owner restates its opening balance
  Then the request is refused with a stable error code for "account has transactions"
  And the account is unchanged and no audit record is written

Scenario: A member cannot correct
  Given a space with an owner and a member who is signed in
  When the member restates an account's opening balance
  Then the request is refused as forbidden and the account is unchanged and no audit record is written

Scenario: A request without antiforgery is refused
  When the owner restates the opening balance without the antiforgery token
  Then the request is refused and nothing is stored
```

### Story 3: delete an account that holds no transaction (issue item 3; plan EP-12#1, no-transaction case)

As an owner of a space, I want to delete an account that holds no transaction, so that an account made by mistake does not use one of my two places.

Plan gate: Free. A new write. It changes the ledger role's rights (behaviour change 3). The confirmation is plain (decision 4) and the last account may be deleted too (decision 5, a recorded narrowing of EP-12#1).

```gherkin
Scenario: The owner deletes an account with no transaction
  Given a space with 2 accounts, neither holding a transaction
  When the owner deletes one of them
  Then the account no longer exists and a read of it answers the generic not-found response
  And the list holds 1 account and states used 1 of limit 2
  And the other account is unchanged
  And exactly one audit record is written

Scenario: The freed place can be used at once
  Given a space with 2 accounts and the limit of 2 reached
  When the owner deletes one account
  And the owner creates a new account with valid input
  Then the new account is created and the space holds 2 accounts

Scenario: A deletion and a create at the limit never pass it
  Given a space with 2 accounts without transactions
  When 1 deletion and 16 valid create requests arrive in parallel from the owner
  Then the space never holds more than 2 accounts
  And exactly 1 create succeeds and 15 are refused as "limit reached"
  And no request ends in a 5xx
  And the audit holds exactly one record for the deletion and one for the successful create
  # repeated for 20 rounds on fresh spaces, as #341 Story 4

Scenario: An account that holds a transaction cannot be deleted here
  Given an account that holds one transaction
  When the owner deletes it
  Then the request is refused with the stable error code for "account has transactions"
  And the account still exists and no audit record is written

Scenario: A transaction that arrives while the deletion runs is never lost
  Given an account with no transaction
  When a deletion and the first transaction of that account run at the same time
  Then either the deletion succeeds and the transaction is refused, or the deletion is refused and the account and its transaction exist
  And no transaction is left without its account
  # proved through the IAccountActivity seam until EP-04; the rule is carried to EP-04 as a hard requirement

Scenario: A member cannot delete
  Given a space with an owner and a member who is signed in
  When the member deletes an account
  Then the request is refused as forbidden and the account still exists and no audit record is written

Scenario: A deletion is not repeatable
  Given an account the owner has just deleted
  When the owner deletes it again
  Then the response is the generic not-found response and no second audit record is written

Scenario: A request without antiforgery is refused
  When the owner deletes an account without the antiforgery token
  Then the request is refused and the account still exists

Scenario: The ledger role can delete accounts and nothing else new
  Given the role the API uses for the ledger schema
  Then it can delete rows of the accounts table only
  And it cannot delete from any other ledger table or from the audit table, cannot DROP or ALTER, and holds no right on another module's schema
```

### Story 4: the screen shows and explains the future date (issue item 1; EP-02#1)

As an owner of a space, I want the screen to warn me about a future opening date and to say plainly when a date is too far ahead, so that I can fix a typing mistake before it matters.

As a member, I want to see the same warning on the list, so that I know why an account's opening date is ahead.

Plan gate: Free. Behaviour change 1 for the #342 screen.

```gherkin
Scenario: A warning is shown after saving a future date
  Given I am the owner and the server's date is 2026-12-07
  When I create an account with an opening balance dated 2027-01-06 and submit
  Then the account appears in the list
  And I see the text "The opening date is 30 days in the future." next to that account
  And the number 30 comes from the server's response, not from the page

Scenario: One day reads in the singular
  When I create an account dated the day after the server's date
  Then the warning reads "The opening date is 1 day in the future."

Scenario: The warning stays on the list while the date is ahead
  Given an account whose opening date is 12 days ahead
  When I or a member open the accounts page
  Then the account shows "The opening date is 12 days in the future." in text, not colour alone
  And an account with a date of today or earlier shows no such text

Scenario: A date beyond the limit is refused next to the field
  Given the server answers a create or a correction with the "opening date too far ahead" code and a limit of 180 (or of any other configured value)
  Then I see next to the opening date field, in text, "The opening date can be at most 180 days in the future."
  And the field is marked invalid, focus moves to it, the form keeps what I typed and nothing else changes
  And the number is the server's configured value (a test answers 45 and the page shows 45); the page source holds no date limit as a number

Scenario: Another 400 keeps the fixed message of #342
  Given the server answers a create with a 400 and another code
  Then I see the one fixed message of #342 Story 2 and no server detail

Scenario: The page does not decide today
  Given the browser's clock differs from the server's
  Then the page shows the day count the server returned and computes no date difference of its own
```

### Story 5: the screen corrects the opening balance and date (issue item 2)

As an owner of a space, I want a "Correct opening balance" action on an account that holds no transaction, so that I can fix the first entry without deleting the account.

Plan gate: Free. A member is not offered it (#342 Story 5).

```gherkin
Scenario: The owner corrects an account from the list
  Given I am the owner and "Everyday" in "EUR" holds no transaction, opened at 1,250.00 EUR dated 2026-12-01
  When I choose "Correct opening balance" for "Everyday"
  Then a form opens with the balance "1250.00" and the date "2026-12-01" filled in, in the currency's own notation
  When I enter "980.00" and "2026-11-15" and submit
  Then the list shows "980.00 EUR" for "Everyday" and the request carried 98000 minor units in "EUR" with the antiforgery header
  And focus returns to the correction control of that account, whose name now includes the account name

Scenario: Each correction control names its account
  Given two accounts are listed
  Then each "Correct opening balance" control has an accessible name that includes its account's name

Scenario: The form follows the amount rules of #342
  Then the typed amount is converted to minor units by the currency's own exponent with no floating point, a negative amount is allowed, more decimals than the currency allows is refused next to the field with nothing sent, a balance without a date and a date without a balance are refused next to their fields (both or neither), and the date limit refusal of Story 4 applies

Scenario: Clearing the opening balance
  When I empty both the balance and the date and submit
  Then the account shows a balance of zero and no opening date

Scenario: A correction can be cancelled with the keyboard
  Given the correction form is open
  When I press Escape or activate Cancel
  Then the form closes, nothing changes and focus returns to the correction control

Scenario: An account that holds a transaction offers no correction
  Given an account whose response says it holds a transaction
  Then it shows no "Correct opening balance" control and a sentence in text says its opening balance cannot be changed here because it has transactions

Scenario: The server refuses because a transaction exists
  Given the page offered the control and the server answers "account has transactions"
  Then I see one fixed message that the opening balance cannot be changed because the account has transactions
  And the list is reloaded and the control is gone

Scenario Outline: Other refusals use fixed messages
  Given the server answers a correction with <answer>
  Then I see one fixed message and no server detail
  Examples:
    | answer                                                       |
    | 404 (the account is gone: the list is reloaded)               |
    | 403 (only the owner can change accounts)                      |
    | "opening balance unchanged" (nothing was changed)             |
    | 429, 5xx or no answer                                         |

Scenario: A double submit sends one request
  When I activate the submit control twice quickly
  Then one request is sent and the control is unavailable, exposed programmatically, until the answer arrives

Scenario: The currency is shown as text only
  Given the correction form is open
  Then it holds the balance and the date only and shows the currency as plain text

Scenario: A member sees no correction control
  Given I am a member
  Then there is no "Correct opening balance" control in the page or the tab order
```

### Story 6: the screen deletes an account after a confirmation (issue item 3)

As an owner of a space, I want to delete an account that holds no transaction after being asked to confirm, so that I do not delete one by accident.

Plan gate: Free. The confirmation is plain, with no typed name (decision 4). EP-12#1 asks that the confirmation state how many transactions go with the account: here it says 0.

```gherkin
Scenario: The owner deletes after confirming
  Given I am the owner, "Travel" holds no transaction and the page shows "2 of 2 accounts used"
  When I choose "Delete" for "Travel"
  Then a confirmation names "Travel", states that no transactions go with it, states that its opening balance and date go and that this cannot be undone
  When I confirm
  Then "Travel" is gone from the list and the page shows "1 of 2 accounts used"
  And focus moves to a named place a screen reader announces and an outcome message says the account was deleted

Scenario: Cancelling changes nothing
  Given the confirmation is open
  When I press Escape or activate Cancel
  Then no request is sent, the account is unchanged and focus returns to the "Delete" control of that account

Scenario: Each delete control names its account
  Given two accounts are listed
  Then each "Delete" control has an accessible name that includes its account's name

Scenario: The freed place is visible and usable
  Given I deleted an account at "2 of 2 accounts used"
  Then the page no longer says the limit is reached and the create form creates an account

Scenario: An account that holds a transaction offers no deletion
  Given an account whose response says it holds a transaction
  Then it shows no "Delete" control and a sentence in text says it cannot be deleted here because it has transactions

Scenario: The server refuses because a transaction exists
  Given the page offered the control and the server answers "account has transactions"
  Then I see one fixed message that the account has transactions and cannot be deleted here
  And the list is reloaded

Scenario Outline: Other refusals use fixed messages
  Given the server answers a deletion with <answer>
  Then I see one fixed message and no server detail
  Examples:
    | answer                                                             |
    | 404 (the account is already gone: the list is reloaded)            |
    | 403 (only the owner can change accounts)                           |
    | 429, 5xx or no answer (the account stays listed)                   |

Scenario: A double confirm sends one request
  When I activate the confirm control twice quickly
  Then one request is sent and the control is unavailable until the answer arrives

Scenario: A member sees no delete control
  Given I am a member
  Then there is no "Delete" control in the page or the tab order, and the existing statement says only the owner can change accounts

Scenario: The role is unknown
  Given the role lookup failed or has not answered
  Then no correction or delete control is shown and the list is shown
```

### Story 7: two spaces are isolated, every write is audited (invariant 1, BOLA; ADR-0013)

As an owner of a space, I want no other space ever to read, correct or delete my accounts, and I want the platform to record who did it, so that my finances stay private and accountable.

Not a behaviour change. Extends NFR-80 and NFR-83. Needs two new members in the closed audit action set and a reviewed change of the Audit contract (G2); the subject of the record is the account id.

```gherkin
Scenario: Another space's account cannot be corrected or deleted
  Given space A holds an account and the owner of space B is signed in
  When the owner of space B corrects or deletes space A's account by its id
  Then the response is the same generic not-found response as for an id that does not exist
  And space A's account is unchanged and still exists, and no audit record is written

Scenario: A deletion in one space leaves another space's count alone
  Given space A holds 2 accounts and space B holds 2 accounts
  When the owner of space A deletes one account
  Then space A states used 1 of limit 2 and space B still states used 2 of limit 2
  And only space A's lock row is taken

Scenario: A deletion cannot reach another tenant's row through the global filter
  Given tenant A's context
  When a delete by the id of tenant B's account is attempted at the model level
  Then no row is affected and tenant B's account exists

Scenario: A correction and a deletion each write one audit record in the same transaction
  Given an owner who corrects the opening balance of an account and then deletes it
  Then exactly 2 audit records exist for these writes, one per write
  And each carries the tenant, an action from the closed set (one for an opening-balance correction, one for an account deletion), the account id as subject, the actor's id as the caller id, the time and the trace id
  And none carries the account name, an amount, a currency amount or the opening date

Scenario: The deletion record keeps no name
  Given an account named with a canary value that is deleted
  Then no column of any audit row holds the canary name
  And the record states the kind of deletion and the self-service path through its action and actor
  And it holds the account id, which after the deletion points at nothing

Scenario: A failed audit write rolls the change back
  Given the audit write fails during a correction or a deletion
  Then the opening balance is unchanged, or the account still exists, and the request does not report success

Scenario: A failed account write leaves no audit record
  Given the account write fails during a correction or a deletion
  Then no audit record exists for it

Scenario: Refusals write no audit record
  Given a refused request (invalid, forbidden, date too far ahead, has transactions, unchanged, not found)
  Then no audit record is written, and a structured log line and a metric hold no account name, amount or user id

Scenario: No tenant means no rows
  Given a caller whose tenant resolution is "none" or "invalid", or who is no member of the resolved space
  When the caller corrects or deletes an account
  Then the request is refused before any ledger query
```

### Story 8: keyboard, screen reader and nothing left on the device for the new states (NFR-88, NFR-89)

As a keyboard or screen-reader user, I want the new controls and messages to work with my tools and leave nothing on my device, so that I can manage my accounts without a mouse and without a trace.

```gherkin
Scenario Outline: Zero axe violations in every new state
  Given the accounts page in <state>
  When axe-core runs with the WCAG 2.2 A and AA tags in Firefox and in Chromium
  Then it reports 0 violations
  Examples:
    | state                                                              |
    | an account with a future-date warning, owner                       |
    | the correction form open                                           |
    | the correction form with field errors, including date too far      |
    | the delete confirmation open                                       |
    | an account that holds a transaction (no correct or delete control) |
    | two accounts, member (with a warning shown)                        |

Scenario: Every new step by keyboard alone
  Given I am the owner and use the keyboard only
  Then I can reach each correction and delete control in reading order, correct an account, cancel a correction, open the confirmation, cancel it and delete an account
  And each control shows a visible focus indicator, and no keyboard trap exists
  And the confirmation holds focus inside it while open and returns focus as stated in Story 6

Scenario: Outcomes and warnings are announced once
  Given I correct, delete, am refused or see a warning
  Then the outcome is announced to a screen reader through a status or alert region or through focus on a named element, and not twice

Scenario: No account data on the device
  Given I correct and delete accounts whose names and amounts are canary values
  Then the canary values, the dates and the day counts appear in no address, no document title, no cookie and no localStorage, sessionStorage or IndexedDB entry
  And every correction and every deletion carries the antiforgery header, to the application's own origin and the accounts routes only

Scenario: Static rules hold
  Given the SPA sources
  Then the new components render names as text only, hold no date limit and no day count as a number, make no date arithmetic on the browser's clock and no floating-point arithmetic on an amount

Scenario: The new audited states are in the list
  Then every new state above is a row of the audited-pages list, so its completeness test and the axe run cover it
```

## Contract and test mapping (what G5 maps)

| Criterion | Stories |
| --- | --- |
| EP-02#1 (create with name, currency, optional opening balance and date) extended: the future-date rule | 1, 4 |
| Opening-balance and date correction while no transaction (issue item 2; #394 depends) | 2, 5 |
| Deletion of an account with no transaction (issue item 3; EP-12#1 no-transaction case) | 3, 6 |
| EP-02#2 (limit of 2) kept: the freed place | 3 (freed place, race), 6 |
| Isolation (NFR-80), audit (NFR-83, EP-12#4) | 7 |
| NFR-88, NFR-89 for the new states | 8 |

"Done when" of the issue: the API rules (Stories 1 to 3 and 7) are covered by integration tests on the real host, two-tenant isolation included; the screen changes (Stories 4 to 6 and 8) pass the Playwright E2E tests in Firefox and Chromium with zero axe violations; G5 maps every criterion above. The HTTP proof of "has transactions" waits for EP-04 (A6); until then it is proved through the seam at Integration level, and the mapping says so.

## Out of scope (named by the issue)

- Changing an account's currency (the API has it; no screen for it here).
- Deleting an account that holds transactions, and anything about what happens to transactions on deletion (EP-12#1, with its device-bound step-up where it applies).
- The whole-space wipe and closing one's Decisya account (EP-12#2, #3).
- Setting a new balance from the Transactions page, by an adjustment transaction or otherwise (#394, EP-04).
- Restoring a deleted account, a grace period, an undo, an archive or a soft delete (EP-12, EP-28).
- A lower bound for past opening dates.
- A time zone on the user profile or the space (Marco's possible later item, decision 2): goes to the phase backlog. "Today" stays the UTC date.
- Any way for a plan, a person or a request to change the date limit; only the operator's server setting does.
- A change to the account limit of 2, to onboarding (EP-01#2), to the Pro key (EP-03) or to household roles (EP-10).
- Any AI feature. No financial advice text is produced, so the disclaimer criterion of invariant 6 does not apply.

## Quality targets

New rows NFR-90 to NFR-93 in `docs/requirements/nfr.md`; NFR-89 is widened to name the date limit of the refusal and the day count of the warning as the second server values the screen may show. NFR-80, NFR-83, NFR-84, NFR-85, NFR-88 and NFR-04 also apply.

## Answered decisions (Marco, 2026-12-07)

No open question remains.

1. **The future-date limit.** Marco: "I prefer 180 days, just to be safe. I don't want to have a possible future blocked and an unhappy user. Such value should a system variable, to have some flexibility. Despite, I cannot find now a reason to create such account in the future." Recorded as Story 1 and A2:
   - The limit is 180 days by default, counted in days from the server's today (a date up to and including today plus 180 days is accepted, one day more is refused).
   - It is a setting of the server's configuration, not a constant in code. The refusal names the configured value; the page holds no copy.
   - The setting is validated at start-up and fails closed: a missing-by-mistake (empty), non-numeric, zero, negative or absurd value stops the host from starting, with no fallback to a default or to "no limit". A setting that is simply not set uses the default of 180. The lower and upper bounds are G2's to choose.
   - His remark: he sees no current reason for a future-dated account. The warning and the limit therefore exist as a guard, not as a feature he expects to be used; a wide limit was chosen so that no legitimate case is blocked.
   - Risk accepted: 180 days lets a wrong month within six months pass with a warning only, and that date would later shift the start of the balance (EP-04 reads the opening date). A setting changed later applies to new writes only; accounts already saved stay saved. The setting is a new surface for G3 (who may change it, and that it is not reachable from a request).
2. **Whose "today".** Marco: "Any date in the backend system use UTC. Maybe we should have a time zone on the user profile." Recorded: "today" is the UTC date of the server's injected NodaTime `IClock` (invariant 4). A time zone on the user profile is out of this issue and goes to the phase backlog (#243) as a possible later item, to be listed by the orchestrator at G7 for Marco's one command. Known limitation kept: a person far ahead of UTC who types their own today is shown a 1-day warning, and at the limit edge the accepted last day moves by up to one day for them; the warning never blocks, so the worst case is a refusal one day early or late at the edge.
3. **Wording.** Marco: "agree". Warning "The opening date is N days in the future." and "The opening date is 1 day in the future." for 1; refusal "The opening date can be at most L days in the future." with L from the server; the warning never needs a confirmation tick (A4).
4. **Confirmation.** Marco: "agree, if no transactions exist in the account." A plain confirmation that names the account, says it has no transactions, says its opening balance and date go and that this cannot be undone; no typed name (Story 6). Deletion with transactions stays out of scope (EP-12).
5. **The last account.** Marco: "as recommended". Deleting an account with no transactions is a normal owner write, even when it is the space's last account. This is a deliberate narrowing of EP-12#1 (`docs/intake/decisya-phase1.md:191`), which treats deleting the space's last ledger account like a wipe. It answers OQ-26 for the no-transaction case only. Reason: such an account holds only a name, a currency and an opening balance, so nothing a wipe would destroy is lost. Accounts that hold transactions keep the strict default of EP-12#1 (device-bound step-up, or a support case, restorable for its grace period) and are out of scope here. Follow-ups: Greenlight is told in the D-024 thread (Decisya's entry due 2026-12-21), so the next baseline carries the narrowing; G3 must weigh it. Risk: if Decisya later confirms the strict default for the last account in every case, a later issue must add the step-up for it.
6. **The limit on a restated date (G2 decision D9, `docs/architecture/393-opening-date-correct-delete.md`).** Marco, 2026-12-07: "Q2 A" (his answer at G2). Recorded: the 180-day limit (the setting of decision 1) applies to a restated opening date on a create, on the correction and on the currency change (`PUT …/currency`), but on the last two only when the restated date differs from the stored one. A restated date equal to the stored one is accepted; a rename and a read never check the limit. This refines the earlier G1 sentence that said the limit is checked "never on rename, currency change or read". Reason: the currency change restates the opening balance and so could carry a new date past the limit; an unchanged date is not a new decision of the owner and must not block fixing a currency on an account saved before this issue. Risk accepted: #341's currency endpoint gains a new 400 (behaviour change 5). Scenarios: Story 1.

**Decided already (cited, not open):** the audit record of a deletion keeps no account name, no amount and no date. EP-12#4 says it "holds no payee, note, amount or account name", #341 Story 7 and NFR-83 say the same for every ledger write, and A5 of #341 says refusals are not audited. The record keeps the account id as its subject (an opaque identifier that points at nothing after the deletion), the actor's id, the tenant, the time and the trace id. EP-12#4 also lists "how many records went": here that count is always 0, so the closed action alone states it; G2 decides whether a count column is worth adding now or left to EP-12.

## Notes for the owner (no answer needed to proceed)

1. The issue needs these G2 decisions: the shape of the correction and deletion endpoints and of the warning member; the audit contract change (two new closed actions); the `DELETE` grant on the accounts table only (behaviour change 3); the name, source and the lower and upper bounds of the date-limit setting and its start-up validation; and the "has transactions" rule seam. G3 must weigh the setting as a new configuration surface and the narrowing of EP-12#1 (decision 5).
2. EP-04 inherits a hard rule from Story 3: creating the first transaction of an account and deleting that account must be decided in one transaction under the account's lock, so no transaction is ever left without an account. Carry it into EP-04's G1.
3. CI's `e2e` job is the binding E2E run when another project's stack occupies the shared Docker (manifest lesson from #342).

<!-- gate: G1 | verdict: PASS-WITH-NOTES | issue: #393 -->
