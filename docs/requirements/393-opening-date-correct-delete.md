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

## Traceability

Gate G5 (test-engineer, 2026-12-07). Every acceptance criterion of Stories 1 to 8, NFR-90 to NFR-93 and the MUSTs M393-01 to M393-05 (with S393-03 and S393-04) is mapped to named tests, or marked `manual` or `gap` with a reason.

**Status of the evidence (read first).**
- The G5 author had no shell; the new .NET tests were written by reading. The main session then built and ran them (2026-12-07), and the results below replace the earlier "not run" status.

| Check | Result (main session, 2026-12-07) |
| --- | --- |
| `dotnet build decisya.slnx -warnaserror -nodeReuse:false` | 0 warnings, 0 errors (after fixing 11 compile errors: NodaTime has no public `DaysSinceEpoch`, now `Period.Between(..., PeriodUnits.Days).Days`; and CA2263, now `Be<int?>()`) |
| .NET unit lane (no Integration, no AppHost) | 2607 tests, 2606 passed on the first run. The one failure, `The_exported_types_of_the_module_are_still_exactly_three`, saw the public EF migration class `AddAccounts` of #341; the test now excludes the `Infrastructure.Migrations` namespace and still fails for any other new public type. `LedgerOpeningDateRulesTests` passes 15/15 |
| Integration, `Decisya.Modules.Ledger.Tests` | 111/111 |
| Integration, `Decisya.Infrastructure.Migrator.Tests` | 37/37 |
| Integration, `Decisya.Bff.Tests` | 110/110 |
| Integration, `Decisya.Api.Tests` | 216/221. The 5 failures: the three `Parallel_creates_through_the_real_host_never_pass_the_limit_and_never_return_a_5xx` cases (the same way on `main` on this host, A/B in the manifest's G4 evidence), and the two new HTTP races `A_deletion_and_16_creates_at_the_limit_never_pass_it_in_any_order_through_the_real_host` and `A_deletion_that_holds_the_lock_first_lets_exactly_one_of_16_creates_succeed_through_the_real_host`. Every unexpected 500 in that run was `53300: sorry, too many clients already` (75); the other 500s are the intended fault-injection tests. **Binding run: CI (local 53300 limit)** for these five rows |
| Web: typecheck, lint, build; Vitest | exit 0 each; 22 files, 675 tests |

- E2E rows are "mapped, binding run pending": the binding run is CI `e2e` (both browsers pass, zero axe violations in the thirteen `/accounts` states, the journey's path line `full` in both browsers).
- Api Integration rows other than the five above passed locally; the five are "binding run: CI (local 53300 limit)": the two HTTP race rows of Story 3 and the parallel-create rows of the #341 limit.
- Frontend tests were written by frontend-dev at G4 (and the Story 8 E2E test afterwards) and are cited by their titles as found in the files; this gate did not change them.

### Key to the test locations

| Short name | Location |
| --- | --- |
| **OD** | `tests/Modules/Decisya.Modules.Ledger.Tests/OpeningDateLimitTests.cs` (Unit) |
| **ACD** | `tests/Modules/Decisya.Modules.Ledger.Tests/AccountOpeningCorrectionDomainTests.cs` (Unit) |
| **LR** | `tests/Modules/Decisya.Modules.Ledger.Tests/LedgerOpeningDateRulesTests.cs` (Architecture) |
| **LOS** | `.../LedgerOpeningDateScenarioTests.cs` (Integration, real `decisya_ledger` role, Postgres 18) |
| **LCS** | `.../LedgerCorrectionScenarioTests.cs` (Integration) |
| **LDS** | `.../LedgerDeleteScenarioTests.cs` (Integration) |
| **LDR** | `.../LedgerDeleteRaceTests.cs` (Integration, 20 rounds) |
| **LCI** | `.../LedgerCorrectDeleteIsolationTests.cs` (Integration, two tenants) |
| **LAU** | `.../LedgerAuditTests.cs` (G4 fix-up: sixteen rows, eight codes, `pg_constraint` catalog text, `ledger.account.purge` refused) |
| **API** | `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.OpeningDate.cs` (partial of the #341 class; real Api host, fixed `IClock`, Integration) |
| **MIG-U** | `tests/Decisya.Infrastructure.Migrator.Tests/MigrationRunnerTableGrantTests.cs` (Unit) |
| **MIG-I** | `tests/Decisya.Infrastructure.Migrator.Tests/LedgerRoleIntegrationTests.cs` (Integration) |
| **ARC** | `tests/Decisya.ArchitectureTests/LedgerOpeningDateSourceRuleTests.cs`, `AccountCascadeRuleTests.cs`, `BulkStatementCallSiteRuleTests.cs`, `AuditActionFamilyScanTests.cs`, `ExplicitTransactionRule` |
| **BFF** | `tests/Decisya.Bff.Tests/LedgerApiAntiforgeryTests.cs` (Integration; two rows added) |
| **CON** | `tests/Decisya.ContractTests`: `LedgerOpenApiContractTests`, `SpaLedgerClientLockTests` |
| **E2E** | `src/Decisya.Web/e2e/accounts.spec.ts` (Playwright, Firefox and Chromium, stubbed states) |
| **JNY** | `src/Decisya.Web/e2e/accounts-journey.ts` (real stack) with `src/Decisya.Web/src/accounts-journey.test.ts` (Vitest) |
| **AXE** | `src/Decisya.Web/e2e/axe.spec.ts` with `e2e/audited-pages.ts` and `src/audited-pages.test.ts` (Vitest) |
| **VT** | Vitest files under `src/Decisya.Web/src`: `api/ledger.test.ts`, `api/ledger-contract.test.ts`, `accounts/form-model.test.ts`, `accounts/alert-view.test.ts`, `accounts/accounts-boundary.test.ts` |

Method names below are the Gherkin titles with underscores, in the class named; "(theory)" means the case rows of G1's Examples tables.

### Story 1: a future opening date within the limit (NFR-90)

| Scenario | Tests |
| --- | --- |
| Future date inside the limit is accepted with a day count (1, 30, 180) | OD `A_future_opening_date_inside_the_limit_is_accepted_with_a_day_count` (theory); LOS and API, same name (theory; API also reads the account as a member); E2E `owner and member see the count the server sent, as text, singular and plural, and none for a past date` |
| Today or earlier carries no warning | OD, LOS, API `A_date_of_today_or_earlier_carries_no_warning` (theory; API asserts the member is present and null); API `An_account_with_no_opening_date_carries_a_null_day_count_in_the_list` |
| Beyond the limit is refused, nothing stored | OD `A_date_beyond_the_limit_is_refused`; LOS and API `A_date_beyond_the_limit_is_refused_and_nothing_is_stored` (theory: `code`, `maxDaysAhead`, fixed `detail`, no account, no audit record); E2E `a date beyond the limit is refused next to the field with the number of the server` |
| The server decides today | API `The_server_decides_today` (a `Date` header and `X-` headers from 2026-12-20, a `today` body member refused as `body_invalid`); OD `Today_is_the_UTC_date_whatever_the_instants_offset_in_another_zone_would_say`; E2E `a browser clock moved far away changes nothing: the page shows the server count`; VT `accounts-boundary.test.ts` R-W17 `finds no Date, Temporal, getTime, toISOString or Date.now`; LR `IClock_is_taken_by_application_types_only_never_by_the_domain_or_an_endpoint`; ARC `LedgerOpeningDateSourceRuleTests.Over_the_real_source_tree_today_has_one_source_and_the_setting_key_one_home` |
| Boundary follows the server's date at midnight | OD `The_boundary_follows_the_servers_date_at_midnight`; LOS and API, same name (23:59:59 then 00:00:00 UTC) |
| A date with no opening balance is still refused | API `A_date_with_no_opening_balance_is_still_refused_as_in_341`; the #341 theory `Invalid_input_is_refused_with_a_generic_validation_error_and_nothing_is_stored` |
| The limit is a setting of the server, default 180 | API `The_limit_is_a_setting_of_the_server_with_a_default_of_180_days` (30 set: day 30 accepted, day 31 refused naming 30; a header, a body member, a trial change nothing); LOS same name; OD `The_default_is_180_days_and_the_bounds_are_1_to_366`, `The_limit_set_to_30_names_30_in_its_boundary`; LR `The_limit_resolves_from_the_root_with_scope_validation_on_and_holds_the_hosts_value`, `No_request_type_has_a_member_named_for_today_a_clock_a_zone_or_the_limit`; ARC `A_red_fixture_that_names_the_setting_key_in_the_module_fails_the_scan` |
| A bad setting stops the server from starting | API `A_bad_setting_stops_the_server_from_starting` (sixteen values: empty, spaces, `abc`, `12.5`, `+30`, `-5`, `0`, `367`, `100000`, overflow, padded, `1e2`, hex, comma, full-width digits); API `A_bad_settings_value_is_quoted_in_no_exception_and_no_log_record` (distinctive `98765x`); OD `A_limit_outside_the_bounds_throws_with_a_fixed_message_that_never_holds_the_value`; LR `A_host_value_outside_the_bounds_fails_at_first_resolution_rather_than_running_on_a_default` |
| A valid setting at the bounds starts the server | API `A_valid_setting_at_the_bounds_starts_the_server_and_the_boundary_follows_it` (1, 366, `0180`); OD `A_limit_inside_the_bounds_is_kept` |
| A stored date beyond the limit is never rechecked by a rename or a read | LOS and API `A_stored_date_beyond_the_limit_is_never_rechecked_by_a_rename_or_a_read` |
| Currency change restating a date beyond the limit is refused (D9) | LOS and API `A_currency_change_that_restates_a_date_beyond_the_limit_is_refused`; OD `A_restated_date_beyond_the_limit_that_differs_from_the_stored_one_is_refused` |
| Currency change restating the unchanged stored date is accepted | LOS and API `A_currency_change_that_restates_the_unchanged_stored_date_is_accepted_even_beyond_the_limit`; OD `A_restated_date_equal_to_the_stored_one_is_accepted_even_beyond_the_limit` |
| Currency change restating a different date inside the limit is accepted | LOS and API `A_currency_change_that_restates_a_different_date_inside_the_limit_is_accepted`; OD `A_restated_date_that_differs_but_lies_inside_the_limit_is_accepted` |
| Correction restating the unchanged stored date beyond the limit is accepted | LCS and API `A_correction_that_restates_the_unchanged_stored_date_beyond_the_limit_is_accepted` |
| Extras (D9 and R-393-8): a restated null is never refused; a create always applies the rule | OD `A_restated_null_date_is_never_refused_whatever_is_stored`; LOS `A_currency_change_that_restates_neither_balance_nor_date_is_never_refused_by_the_limit`, `A_create_always_applies_the_limit_even_for_a_date_a_stored_account_already_holds` |

### Story 2: correct the opening balance and date

| Scenario | Tests |
| --- | --- |
| The owner corrects the opening balance and date | ACD `The_owner_corrects_the_opening_balance_and_date`; LCS and API, same name (one audit record, action `ledger.account.opening_balance_correct`, subject the account id) |
| The corrected date follows the future-date rule | LCS and API `The_corrected_date_follows_the_future_date_rule` (30 days ahead accepted; beyond refused with `maxDaysAhead`, account unchanged, no record) |
| A negative opening balance is allowed | ACD, LCS, API `A_negative_opening_balance_is_allowed` (API: `..._in_a_correction`) |
| Both or neither | API `Both_or_neither_in_a_correction` (one member null: `opening_pair_invalid`; both null: cleared, one record); LCS `Restating_neither_clears_the_opening_balance_to_zero_with_no_date_and_writes_one_audit_record`; ACD `Restating_neither_clears_the_opening_balance_to_zero_with_no_date`, `A_balance_without_a_date_or_a_date_without_a_balance_is_a_programming_error` |
| Invalid input gives a generic validation error (range, decimal, other currency, not a calendar date, unknown field, not JSON) | API `Invalid_input_to_a_correction_is_refused_with_a_generic_validation_error_and_the_account_is_unchanged` (eleven rows); API `A_correction_with_a_wrong_content_type_or_charset_is_refused_and_nothing_is_stored`; the #341 theories `A_request_that_is_not_JSON...`, `A_body_over_4_KiB...`, `A_charset_other_than_utf_8...` extended with the `opening-balance` route; LCS `A_correction_in_another_currency_than_the_accounts_is_refused_and_the_account_is_unchanged` |
| S393-04: `{}` and a missing member never clear the balance | API `A_correction_body_with_a_member_missing_is_refused_and_never_clears_the_balance` (five bodies, `body_invalid`) |
| A correction that changes nothing is refused | ACD `A_correction_that_changes_nothing_is_recognised_as_unchanged` and its `not_unchanged` theory; LCS and API `A_correction_that_changes_nothing_is_refused` |
| An account that holds a transaction cannot be corrected here | LCS `An_account_that_holds_a_transaction_cannot_be_corrected_here` and `The_refusals_follow_the_order_of_the_architecture_note` (through `IAccountActivity`, A6); ACD `An_account_that_holds_a_transaction_cannot_be_corrected_and_nothing_changes`. **HTTP 409: handler-level until EP-04, Marco 2026-12-07 ("409: handler-level until EP-04"; no `InternalsVisibleTo` for `Decisya.Api.Tests`), see Notes 1** |
| A member cannot correct | API `A_member_cannot_correct_and_the_refusal_runs_before_any_ledger_query` (403, zero ledger commands, non-vacuous capture); E2E `a member sees the list, the use and the statement, and no control in the page or the tab order` |
| A request without antiforgery is refused | BFF `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (new row `PUT .../opening-balance`) and the forwarding case with a valid pair; E2E `a save sends both members with the header, shows the new balance and returns focus to the control` |

### Story 3: delete an account that holds no transaction (NFR-91, NFR-92)

| Scenario | Tests |
| --- | --- |
| The owner deletes an account with no transaction | LDS and API `The_owner_deletes_an_account_with_no_transaction` (204 with no body and `no-store`, read 404, list used 1 of 2, other account unchanged, one audit record `ledger.account.delete`); LDS `The_last_account_of_a_space_can_be_deleted_when_it_holds_no_transaction` (decision 5); JNY (real stack) `delete-204` |
| The freed place can be used at once | LDS and API `The_freed_place_can_be_used_at_once`; JNY `freed-place-used` |
| A deletion and a create at the limit never pass it | LDR `A_deletion_that_holds_the_lock_first_lets_exactly_one_of_16_creates_succeed` (**ordered**, 20 rounds, exactly 1 success and 15 refusals); LDR `A_deletion_and_16_creates_at_the_limit_never_pass_it_in_any_order` (**unordered**, 20 rounds, at most 2 accounts, successes in {0, 1}, audit = 3 + successes); API `A_deletion_that_holds_the_lock_first_lets_exactly_one_of_16_creates_succeed_through_the_real_host` and `A_deletion_and_16_creates_at_the_limit_never_pass_it_in_any_order_through_the_real_host` (one round each, no 5xx); LDR `A_deletion_racing_a_write_to_the_same_row_leaves_a_stable_outcome_and_a_matching_audit_count` (rename, correction, currency change; M393-03 (b)) |
| An account that holds a transaction cannot be deleted here | LDS `An_account_that_holds_a_transaction_cannot_be_deleted_here_even_when_it_is_the_last_one` (M393-03 (c); account kept, no record, lock row rolled back); LDS `The_has_transactions_check_runs_after_the_row_is_deleted_and_while_its_row_lock_is_held` (answers true after the delete, `FOR UPDATE NOWAIT` proves the row lock, delete rolled back); LCI `A_foreign_id_learns_nothing_whatever_the_request_would_otherwise_answer`. **HTTP 409: handler-level until EP-04, Marco 2026-12-07 ("409: handler-level until EP-04"; no `InternalsVisibleTo` for `Decisya.Api.Tests`), see Notes 1** |
| A transaction that arrives while the deletion runs is never lost | **Carried to EP-04** (G2 "Carried to EP-04", five hard rules; NFR-92 says "through the seam until EP-04"). Proved through the seam: LDS `The_has_transactions_check_runs_after_the_row_is_deleted_and_while_its_row_lock_is_held`; ARC `AccountCascadeRuleTests` (no cascading key onto `Account`, red and green fixtures) |
| A member cannot delete | API `A_member_cannot_delete_and_the_refusal_runs_before_any_ledger_query`; E2E `a 403 shows the owner-only message and reads the role again` (delete) and the member case above |
| A deletion is not repeatable | LDS and API `A_deletion_is_not_repeatable` (second is 404, no second record); LDS `A_space_that_never_held_an_account_gets_the_generic_not_found_and_writes_nothing` |
| A request without antiforgery is refused | BFF same theory, new row `DELETE /api/ledger/accounts/{id}`; JNY observes the `DELETE` with `X-XSRF-TOKEN` and 204 |
| The ledger role can delete accounts and nothing else new | MIG-I `Decisya_ledger_can_delete_from_the_accounts_table_and_from_no_other_ledger_or_audit_table`; `Decisya_ledger_holds_exactly_SELECT_INSERT_UPDATE_and_DELETE_on_accounts_only_and_the_same_after_a_second_RunAsync` (exact ACL, G4 fix-up); `A_table_added_to_ledger_later_gets_SELECT_INSERT_and_UPDATE_but_no_DELETE_and_the_accounts_grant_stays` (M393-02 (c), two passes); `Tenancy_and_Entitlements_get_no_per_table_grant_from_the_ledger_step`; `A_run_that_finds_the_ledger_grants_widened_narrows_them_again_and_never_widens_anything`; MIG-U (R-393-9 validation: privilege outside the list, table with quote, upper case, dot, space, newline, over 63 characters, the history table, null; message never names the value); ARC `BulkStatementCallSiteRuleTests` (no `ExecuteDelete`, one `ExecuteUpdate` site, `AccountBookLock.TakeAsync`) |

### Story 4: the screen shows and explains the future date

| Scenario | Tests (all E2E rows: mapped, binding run pending) |
| --- | --- |
| Warning after saving a future date; one day in the singular; stays on the list; text not colour | E2E `owner and member see the count the server sent, as text, singular and plural, and none for a past date`, `a saved future date is announced once in the polite region and the next write empties it`; VT `alert-view.test.ts` `writes the warning in the singular and the plural`; VT `ledger.test.ts` `keeps the server day count %i as it is` |
| A date beyond the limit is refused next to the field, with the server number (45 in a test), no limit in the page source | E2E `a date beyond the limit is refused next to the field with the number of the server`, `a refusal without a usable number uses the fixed text, and the account limit member is never read as days`; VT `alert-view.test.ts` `maps the date refusal with the server number, never a number of the page`; VT `accounts-boundary.test.ts` R-W18 `has no numeric literal beyond 0 and 1 on a line that mentions days`, `builds the day texts from their argument only`; VT `ledger.test.ts` `parseOpeningDateRefusal (R-W19) reads only code and maxDaysAhead` |
| Another 400 keeps the fixed message of #342 | E2E `another 400 on create keeps the fixed message of #342`, `a 400 shows one fixed message and keeps what was typed` |
| The page does not decide today | E2E `a browser clock moved far away changes nothing: the page shows the server count`; VT R-W17 `finds no Date, Temporal, getTime, toISOString or Date.now`, `keeps the lint rule that bans the globals` |

### Story 5: the screen corrects the opening balance and date (E2E: mapped, binding run pending)

| Scenario | Tests |
| --- | --- |
| The owner corrects an account from the list (prefill in the currency's notation, request with the header, focus back) | E2E `a form opens with the stored values in the currency notation, focus on the balance, the currency as text`, `a save sends both members with the header, shows the new balance and returns focus to the control`; JNY `correct-put-200`, `correct-listed`, `future-warning` |
| Each correction control names its account | E2E `each delete control names its account and opens a native modal with focus on Cancel` and the tab-order case; VT `accounts-boundary.test.ts` S393-02 `sends the request with the id bound when the control was activated` |
| The form follows the amount rules of #342 | E2E `the amount is read with the exponent of the account currency: decimals in JPY are refused`, `... is refused next to the field and sends nothing` (each row); VT `form-model.test.ts` `validateCorrection (R-W20)` (`trims the typed text and converts it with the exponent...`, `puts focus on the balance before the date`, `knows no date limit`) |
| Clearing the opening balance | E2E `emptying both fields clears the opening balance: both members are sent as null`; VT `ledger.test.ts` `sends both members as null to clear`; VT `form-model.test.ts` `treats both fields empty as a clear`; API `Both_or_neither_in_a_correction` |
| A correction can be cancelled with the keyboard | E2E `Escape and Cancel close the form with focus on the control and send nothing`, `only one inline form is open at a time across the list`; JNY `correct-cancelled` |
| An account that holds a transaction offers no correction | E2E `an account that holds a transaction offers no correction or deletion, for the owner and the member`, `a member sees the sentence for an account with transactions and no control`; AXE state `accounts-has-transactions-owner` |
| The server refuses because a transaction exists | E2E `a 409 "has transactions" closes the form, shows one fixed message and the control is gone after the reload` (stubbed; the real 409 waits for EP-04); VT `alert-view.test.ts` `maps the correction outcomes (D5 of #393)` |
| Other refusals use fixed messages (404, 403, unchanged, 429 / 5xx / none) | E2E `a 404 closes the form, reloads the list, shows the fixed message and focuses "Your accounts"`, `a 403 keeps the form, shows the owner-only message and reads the role again`, `"unchanged" and another 400 stay in the form with a fixed message`, `a 500 shows one generic message, no server text, and reloads the list once` |
| A double submit sends one request | E2E `a double submit sends one request and exposes the unavailable state` (correction) |
| The currency is shown as text only | E2E `a form opens with the stored values in the currency notation, focus on the balance, the currency as text` |
| A member sees no correction control; role unknown shows none | E2E `a member sees the list, the use and the statement, and no control in the page or the tab order`; `an unknown role (%s) shows the list and neither the correction nor the delete control` (rows) |

### Story 6: the screen deletes an account after a confirmation (E2E: mapped, binding run pending)

| Scenario | Tests |
| --- | --- |
| The owner deletes after confirming (names the account, 0 transactions, cannot be undone; the count falls; focus and status) | E2E `a confirm deletes the account the dialog names, the second of the list included, with one DELETE and no body`; JNY `delete-204`; VT `alert-view.test.ts` `writes the deletion text with the name` |
| Cancelling changes nothing (Escape, Cancel; focus back on Delete) | E2E `Escape and Cancel close the dialog, send nothing and return focus to that account's Delete control`; JNY `delete-cancelled` |
| Each delete control names its account | E2E `each delete control names its account and opens a native modal with focus on Cancel`; JNY (exact accessible name) `locates the delete control by its exact accessible name and never by substring` (VT) |
| The freed place is visible and usable | JNY `freed-place-used`; E2E `a confirm deletes the account...` (the limit sentence goes) |
| An account that holds a transaction offers no deletion | E2E `an account that holds a transaction offers no correction or deletion, for the owner and the member` |
| The server refuses because a transaction exists | E2E `a 409 "has transactions" shows one fixed message, reloads, and focus goes to that account's Rename control` |
| Other refusals use fixed messages | E2E `a 404 closes the dialog, reloads the list, shows the fixed message and focuses "Your accounts"`, `a 403 shows the owner-only message and reads the role again`, `... shows one generic message, keeps the account listed and reloads the list once` (rows) |
| A double confirm sends one request | E2E `a double confirm sends one request and exposes the unavailable state` |
| A member sees no delete control; the role is unknown | E2E member and `an unknown role (%s)` cases above; VT `alert-view.test.ts` `says add, change or delete in the owner-only texts` |

### Story 7: isolation and audit (invariant 1, BOLA, ADR-0013; NFR-91)

| Scenario | Tests |
| --- | --- |
| Another space's account cannot be corrected or deleted (generic 404 equal to a missing id, nothing written) | LCI `Another_spaces_account_cannot_be_corrected_or_deleted_and_the_answer_is_the_one_for_a_missing_id`, `A_foreign_id_learns_nothing_whatever_the_request_would_otherwise_answer`; API `Another_spaces_account_cannot_be_corrected_or_deleted_and_the_answer_is_the_generic_404_for_a_missing_id` (five bodies that would otherwise give each code, plus a malformed id, on both routes; M393-01 (b)) |
| A deletion in one space leaves another space's count alone (only its own lock row taken) | LDS and API `A_deletion_in_one_space_leaves_another_spaces_count_and_lock_row_alone` |
| A deletion cannot reach another tenant's row through the global filter | LCI `A_deletion_cannot_reach_another_tenants_row_through_the_global_filter` (stub with B's id under A: no row), `A_stub_row_that_carries_tenant_B_deleted_under_tenant_A_throws_the_tenant_guard_before_any_SQL`, `Both_spaces_correct_and_delete_their_own_accounts_and_never_each_others` (the two-tenant matrix); API `Both_spaces_correct_and_delete_their_own_accounts_and_never_each_others`; LDS `The_delete_predicate_holds_both_the_account_id_and_the_tenant` (SQL capture, M393-01 (c)) |
| A correction and a deletion each write one audit record in the same transaction (closed set, subject the account id, actor, time, trace id, no name, amount, date) | LCS `The_owner_corrects_the_opening_balance_and_date`, `The_audit_record_of_a_correction_holds_no_name_amount_or_date`; LDS `The_deletion_record_keeps_no_name_amount_or_date`; API `Each_correction_and_deletion_leaves_one_audit_record_with_the_account_id_and_no_name_amount_or_date`; LAU (sixteen rows, eight codes, catalog text of the two checks, a raw insert of `ledger.account.purge` refused); `AuditWriterTests`, `AuditModuleBoundaryTests` (eight values), ARC `AuditActionFamilyScanTests` (G4 fix-up); ARC `ExplicitTransactionRule` (the two handlers) |
| The deletion record keeps no name | LDS `The_deletion_record_keeps_no_name_amount_or_date` (canary name; the id survives and points at nothing) |
| A failed audit write rolls the change back | LCS `A_failed_audit_write_rolls_the_correction_back`; LDS `A_failed_audit_write_rolls_the_deletion_back_and_the_account_still_exists`; API `A_failed_audit_write_rolls_a_correction_and_a_deletion_back_and_the_request_does_not_report_success` (500) |
| A failed account write leaves no audit record | LCS `A_failed_account_write_leaves_no_audit_record`, `A_commit_that_fails_leaves_the_correction_undone_and_no_audit_record`; LDS `A_failed_account_write_leaves_no_audit_record`, `A_commit_that_fails_leaves_the_account_and_no_audit_record`; API `A_failed_account_write_leaves_no_audit_record_for_a_correction_or_a_deletion` (a check constraint and a delete trigger as the database owner) |
| Refusals write no audit record; no name, amount or user id in a log line or a metric | every refusal row above asserts the audit count unchanged; API `The_name_the_amount_and_the_date_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body_on_the_correction_and_deletion_paths` (success, too far, unchanged, mismatch, 404s, the two 500 paths; metric tags carry no id or tenant); the #341 canary test (operations and reasons lists now include the new values) |
| No tenant means no rows | LCS `No_tenant_means_no_rows_and_a_refused_correction_runs_no_query`; LDS `No_tenant_means_no_rows_and_a_refused_delete_runs_no_query` (zero commands); API `A_caller_with_no_tenant_or_no_membership_cannot_correct_or_delete` (also anonymous 401) |

### Story 8: keyboard, screen reader, nothing on the device (NFR-93)

| Scenario | Tests (E2E rows: mapped, binding run pending) |
| --- | --- |
| Zero axe violations in every new state (six states, both browsers) | AXE `axe.spec.ts` for `accounts-future-warning-owner`, `accounts-correct-open`, `accounts-correct-errors`, `accounts-delete-confirm-open`, `accounts-has-transactions-owner`, `accounts-two-member-warning`; VT `audited-pages.test.ts` `names the six states of #393 (R-W21)`, `names thirteen distinct states` |
| Every new step by keyboard alone | E2E `the whole correction is done with the keyboard alone`, `the whole deletion is done with the keyboard alone`, `Enter on the opened dialog does not delete: it activates Cancel`, `the tab order is skip link, header, navigation, each account's three controls, the four fields, submit` |
| Outcomes and warnings are announced once | E2E `a saved future date is announced once in the polite region and the next write empties it`, `a create and a rename announce nothing; the limit refusal is announced once, also after the reload` |
| No account data on the device | JNY storage step (cookies, `localStorage`, `sessionStorage`, IndexedDB, title, address; before any deletion); E2E `an open delete dialog holds no name after pagehide`, `a deletion outcome in the status region holds no name after pagehide`; VT `accounts-boundary.test.ts` `renders the dialog and the status region inside the page: no portal, no document.body`. E2E `G1 Story 8 (NFR-89): correction and deletion leave nothing on the device` / `the correction form, a refused date, a warning and the delete dialog keep no value in the url, title, cookies, storage or IndexedDB` (`accounts.spec.ts` 2210-2326, read by G5: canary name, amounts `4321.98` in three notations, a refused and an accepted date, the server's limit 4567 and day count 7321 as numbers and as texts; checked after the list, the open form, the refusal, the saved warning, the open dialog and the deleted account against url, title, cookie values, `localStorage`, `sessionStorage` and IndexedDB, with the three stores asserted empty; it proves Story 8 for the correction and delete states) (mapped, binding run pending: CI `e2e`) |
| Static rules hold | VT `accounts-boundary.test.ts` R-W17, R-W18, R-W10 (`keeps the two new components to the ledger client, the money module and their own folder (R-W10)`), `wraps every inline name in bdi`, `opens the dialog as a native modal with focus on Cancel, never on the confirm button` |
| The new audited states are in the list | VT `audited-pages.test.ts` `audits /accounts in the state %s`, `audits no other state of /accounts` |
| (NFR-93) a screen reader announces the outcomes | **manual**: no assistive-technology run is possible in this pipeline. Reasoned check: the live region (`role="status"`) is always in the DOM, the dialog is a native `<dialog>` opened with `showModal()` with `aria-labelledby` and `aria-describedby`, focus moves to named places (asserted in the E2E rows above), and axe reports no violation. Marco may run NVDA on Firefox once before release |

### Non-functional rows and the security MUSTs

| Id | Tests |
| --- | --- |
| NFR-90 | OD (days 0, 1, limit, limit + 1; midnight UTC; every limit 1 to 366), LOS, API (boundary, setting, bad values, no client input), LR, ARC source scan; VT R-W17 and R-W18 |
| NFR-91 | LCI, LDS, LCS, API (403 before any query, generic 404, two-tenant matrix, audit one-to-one, fault paths), MIG-I and MIG-U (grants), LAU |
| NFR-92 | LDR (ordered and unordered, 20 rounds each, plus the three interleavings), API (one round each), LDS (the row lock under the check). The "first transaction racing a deletion" half waits for EP-04 (Gaps 2) |
| NFR-93 | AXE, E2E keyboard and focus rows, VT audited pages; screen reader `manual` (above) |
| M393-01 (a)-(e) | (a) `EntitlementMarkerTests` (seven endpoints, owner policy on every non-GET, G4 fix-up) and `HealthEndpointTests` route lists; (b) API generic 404 test above, LCI; (c) LDS `The_delete_predicate_holds_both_the_account_id_and_the_tenant`, LCI stub tests, ARC `BulkStatementCallSiteRuleTests`; (d) API member tests with the zero-command capture, LCS and LDS no-tenant tests; (e) BFF two new rows |
| M393-02 (a)-(d) | MIG-U (a), MIG-I (b, c), the migrator's code and `LedgerModule.DatabaseRole` doc comment (d, read at G6) |
| M393-03 (a)-(e) | (a) LDS lock-held test, ARC `BulkStatementCallSiteRuleTests`, ARC `ExplicitTransactionRule`; (b) LDR; (c) LDS last-account test; (d) ARC `AccountCascadeRuleTests` (red `CascadeFixture`, `SetNullFixture`; green `RestrictFixture`, `NoActionFixture`; live Ledger model); (e) orchestrator at G7 |
| M393-04 (a)-(d) | (a) `AuditWriterTests` (enumerates the enum); (b) LAU catalog text and raw-insert refusals; (c) the migration and script headers (read at G6); (d) LCS, LDS, API fault tests and canary tests |
| M393-05 (a)-(d) | (a, b) API bad-setting tests, OD bounds; (c) LR, ARC source scan (key in one file, no environment form in source); (d) OD, API `The_server_decides_today`, ARC source scan (one `InUtc(`) |
| S393-03 | OD `The_largest_and_smallest_dates_give_a_day_count_or_none_and_never_throw`; LOS `A_stored_date_of_9999_12_31_gives_a_real_day_count_on_a_list_a_read_and_a_rename`; API `A_stored_date_of_9999_12_31_gives_a_real_day_count_and_no_5xx_on_a_list_a_read_and_a_rename` |
| S393-04 | API `A_correction_body_with_a_member_missing_is_refused_and_never_clears_the_balance` |
| S393-01, S393-02 (frontend) | JNY Vitest `deletableNames` and `every DELETE addresses an account of this run (S393-01 a)`; VT `accounts-boundary.test.ts` `S393-02` group |
| R-393-1 to R-393-11 | R-393-1, R-393-2, R-393-10 at G4 fix-up (`BulkStatementCallSiteRuleTests`, `ExplicitTransactionRule`, `AuditActionFamilyScanTests`, `AuditWriterTests`); R-393-3 LR and ARC `LedgerOpeningDateSourceRuleTests` (red and green rows); R-393-4 OD, LR and ARC; R-393-5 `EntitlementMarkerTests`; R-393-6 LR `The_exported_types_of_the_module_are_still_exactly_three`, `The_public_members_of_LedgerModule_are_exactly_the_ones_G2_lists`, `The_contracts_export_the_341_types_plus_the_correction_request_and_thirteen_codes`, `AccountDto_ends_with_the_day_count...`; R-393-7 LR `The_two_new_handlers_are_scoped_and_the_limit_is_a_singleton_built_by_a_factory` (`ValidateScopes` and `ValidateOnBuild` with the real Api host: every API test here builds that host); R-393-8 LR `The_domain_types_hold_no_DateTime_DateTimeOffset_TimeZoneInfo_double_or_float`; R-393-9 MIG-U, MIG-I; R-393-11 CON (G4 run: 9 of 9); R-W17 to R-W22 VT (G4 run: 675) |

### Gaps and notes for the caller

1. **HTTP 409 `account_has_transactions` (both routes): proved at handler level until EP-04 (Marco, 2026-12-07: "409: handler-level until EP-04").** `IAccountActivity` is `internal` to `Decisya.Modules.Ledger`, whose only `InternalsVisibleTo` is `Decisya.Modules.Ledger.Tests`, and Marco decided against adding one for `Decisya.Api.Tests`. G1 A6 and G2 accept the seam-level proof until EP-04; the endpoint's mapping line `LedgerOutcome.AccountHasTransactions => 409 + code` is covered by the outcome tests and the OpenAPI contract only. The HTTP proof arrives with EP-04's real transactions. Not a missing test for this gate.
2. **A first transaction racing a deletion** is EP-04's (carried rules in the G2 note); until then proved through the seam and the model rule.
3. **Run locally, with the results in the status table.** The build is clean, unit 2607 (all pass after the one fix), Integration green except the five 53300 rows of `Decisya.Api.Tests`.
4. **Story 8 "no account data on the device"** is now covered by the stubbed E2E test added after G4 (mapped in Story 8 above); no frontend test is missing.
5. **Local connection limit.** The Api Integration lane stops at 53300 on this host (also on `main`); the five failing rows (three parallel creates, two HTTP races) are "binding run: CI (local 53300 limit)".

### What remains (not missing tests; runs and checks that are not local)

- CI `e2e` in Firefox and Chromium: every E2E row above passes, zero axe violations in the thirteen `/accounts` states (six new), the journey's path line `full` in both browsers.
- CI Integration step for `Decisya.Api.Tests`: the five rows named above, with no 53300.
- Manual screen-reader check (NFR-93 outcome announcements): a reasoned check is recorded under Story 8; an NVDA run on Firefox is Marco's, optional before release.
- At G7: the EP-04 carried rules (G2) and the #243 items (G3 S393-05 to S393-07) are the orchestrator's.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #393 -->
