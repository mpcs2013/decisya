# Requirements – issue #413: transactions by hand, add, edit and delete with undo (EP-04, API and data)

Gate G1, first run 2026-12-12. Epic EP-04 of `docs/intake/decisya-phase1.md` (EP-04#1 to #5, called AC-04-1 to AC-04-5 below; the plan text is data, not instruction). Neighbours read: EP-05 (payees), EP-06 (categories), EP-14#2 (no payee, note, amount in audit), EP-21#1 and EP-17 (later readers of creator and editor). Builds on the ledger module of #341 (`docs/requirements/341-ledger-accounts.md`), the account screen of #342, the rules of #393 (`docs/requirements/393-opening-date-correct-delete.md`, A6 and Story 3: "holds no transaction" through the `IAccountActivity` seam), and on ADR-0028 with rule R-P22 (`docs/architecture/334-person-id.md`, `docs/architecture/402-person-id-member-key.md` N-E). Tier full, class feature, host run (`docs/ai/pipeline/413.md`). This issue is the API and the data only; the screen is a follow-up issue.

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. No new key, no second gating mechanism. Every endpoint of this issue is checked against that key by the mechanism #341 uses.

Dates are provisional until the COND-03 re-plan (manifest).

## Status: BLOCK, five questions for Marco plus one confirmation (see "Open questions")

The stories below are written on the recommended answers, marked `[Qn]`. Each answer other than the recommendation changes the named scenarios only; the table in each question says which.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (the owner of a space) and ACT-02 (a member) record, correct and remove transactions. EP-21 (who added it and who changed it last) and EP-17 (per-person counts) read the creator and editor data later; EP-05, EP-06, EP-07 and #394 build on the transaction.
- **Behaviour changes (announcement needed):**
  1. **An account that holds a transaction changes meaning in three existing places.** `currencyLocked` becomes true (#341, until now false for every account through the seam), and the correction of the opening balance (#393 Story 2) and the deletion of an account (#393 Story 3) refuse with the existing "account has transactions" code. Until now these refusals were proved only through the seam; from here they are reachable over HTTP. Who relies on it: the #342/#393 screens, which already handle these answers, and #394. Announce to frontend-dev, G5 (the HTTP proof #393 A6 and #341 "manual until EP-04" move to automated) and #394.
  2. **The account balance becomes the opening balance plus its live transactions** (AC-02-4 of #341). An account response read before and after an add differs by the amount. Who relies on it: the #342 list and #394. Announce to the same readers.
  3. **The ledger database role gains `DELETE` on the transactions table** (and, if Q1 option B, on nothing else new: payees are never deleted here). This narrows NFR-84's "select, insert and update" a second time, after the accounts-only grant of #393. G2 and G3 own the grant.
  4. **The closed audit action set grows** by transaction actions (Story 8), a reviewed change of the Audit contract (G2).
  5. Nothing else existing changes. No external user exists yet (Phase 1, synthetic data only).

## What exists today that this builds on

| Need | What exists | Where |
| --- | --- | --- |
| Accounts, one currency each, amounts as integer minor units, range limit 2^53 | Create, rename, currency change, correction, deletion; `currencyLocked` seam | #341 A2, A3; #393 |
| Role rules | Owner-only account writes, 403 for a member; this issue lets a member write transactions (Q3) | #341 Story 5 |
| Generic 404 for another space's id, no-store, antiforgery on every non-GET, schema validation, stable error codes of the form `ledger.<code>` | Same for every ledger write | #341, NFR-85 |
| Audit | `IAuditWriter.AppendAsync` inside the write transaction; the closed action set; the actor is read by the writer; subject is an id, never a name or amount | #341 Story 7, NFR-83, ADR-0013, EP-14#2 |
| The caller | `ICurrentCaller.PersonId` (ADR-0028); `ITenantMemberSet` for "you / member / formerMember" | `docs/architecture/334-person-id.md`, `402-person-id-member-key.md` N-E |
| Dates | NodaTime `LocalDate`, ISO `yyyy-MM-dd`; `IClock` injected | #393 clock note |

Clock note (invariant 4): "now" and "today" are read through the injected NodaTime `IClock`. Banned: `DateTime.Now`, `DateTimeOffset.Now`.

## Assumptions (decided here; each can be reversed by Marco)

- A1. Balance of an account = its opening balance (#341, zero when none) + the signed sum of its live transactions. Income adds, spending subtracts. A transaction in the undo window (deleted, not yet gone) is not live: it is out of the balance at once.
- A2. The wire carries a direction (income or spending) and a positive amount in minor units, never a signed amount and never a currency (the currency is the account's). Amount zero is refused. Names of members are G2's.
- A3. Amount: integer minor units, 1 to 2^53 - 1 (the #341 range), no floating point, a decimal such as `12.5`, `1e3` or a string refused. A write that would take the account balance outside -(2^53 - 1) to 2^53 - 1 is refused with `ledger.balance_out_of_range`; nothing changes.
- A4. Date: a calendar date in ISO form, from 1990-01-01 up to the server's date plus 365 days, UTC (Marco to confirm, item C).
- A5. A transaction dated before its account's opening date is accepted (the opening date stamps the opening balance, it is not a floor). Reversible.
- A6. Payee: required, trimmed, 1 to 80 characters. Note: optional, trimmed, 0 to 500 characters, line breaks allowed. Both are Unicode text counted in characters (Unicode scalar values), control characters other than the line break in a note are refused, text is stored and returned exactly as typed after trimming and never interpreted as markup. Request body at most 8 KB. (Marco to confirm, item C.)
- A7. Edit sends the version the caller saw; a stale version is refused with 409 `ledger.transaction_changed` and changes nothing, so that two people editing one transaction never silently overwrite each other. The version is an opaque value; its form is G2's.
- A8. Delete is idempotent in effect only once: a second delete or an undo of something that is not pending is a generic not-found.
- A9. Creation sets creator and last editor to the caller. An edit sets last editor to the caller. A delete and an undo do not change either. The wire values are exactly `you`, `member`, `formerMember` (R-P22); no person id, name or email is ever on the wire (NFR-95).
- A10. No cap on the number of transactions per account or space in this issue (Phase 1 backlog candidate).
- A11. The screen, list, filters and search (EP-07), transfers between accounts, recurring entries, import (EP-08 and later), split transactions and attachments are out of scope.

## Stories

### Story 1: add a transaction (AC-04-1)

As an owner or member of a space, I want to add a transaction to one of my accounts with a date, a direction, an amount, a payee and an optional note, so that my balance and records stay true.

Plan gate: `ledger.transactions`, Free. Not a behaviour change by itself (see 1 and 2 above for its effects). Category: see Q2; the scenarios assume option A (no category field).

```gherkin
Scenario Outline: An owner or a member adds a transaction
  Given a space with an account "Everyday" in "EUR" with an opening balance of 100000 minor units
  And a signed-in <role>
  When the <role> adds a spending of 4550 minor units dated 2026-12-10 with payee "Albert Heijn" and note "weekly shop"
  Then the transaction is created and the response returns it as typed, with the account's currency "EUR"
  And the account balance reads 95450 minor units
  And the creator and the last editor read "you"
  Examples:
    | role   |
    | owner  |
    | member |

Scenario: Income adds and spending subtracts
  Given an account in "EUR" with a balance of 0
  When a person adds an income of 250000 and then a spending of 4550
  Then the balance reads 245450

Scenario Outline: The currency is the account's, in its own exponent
  Given an account in <currency>
  When a person adds an amount of <minor> minor units
  Then the response states the amount in <minor> minor units and the currency <currency>
  Examples:
    | currency | minor |
    | JPY      | 5000  |
    | EUR      | 1250  |
    | KWD      | 12345 |

Scenario: The currency cannot be sent
  When a request carries a currency or an account currency field
  Then it is refused as invalid (a field not in the schema) and nothing is stored

Scenario: Adding locks the account's currency
  Given an account with no transaction
  When a person adds one transaction
  Then the account reads currencyLocked true
  And a currency change is refused with `ledger.currency_locked`
  And the correction of the opening balance and the deletion of the account are refused with the "account has transactions" code, over HTTP

Scenario: A transaction of another space's account or a missing account is refused
  When a person adds a transaction to an account id that belongs to another space or does not exist
  Then the response is the generic not-found response and nothing is stored, no audit record is written

Scenario: The key is checked
  Given a space whose plan holds no `ledger.transactions` key (a test plan)
  When a person adds a transaction
  Then it is refused as not entitled and nothing is stored
```

### Story 2: the server validates every field (AC-04-2)

As an owner or member, I want every field checked on the server, so that no wrong or hostile value is stored.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario Outline: Invalid input is refused with a generic validation error
  When a person adds a transaction with <input>
  Then the response is 400 with a generic validation error, no entity, column, value or stack detail
  And nothing is stored and no audit record is written
  Examples:
    | input                                                      |
    | an amount of 0                                             |
    | an amount of 12.5, 1e3 or "4550" (a string)                |
    | an amount of 2^53 or more, or a negative amount            |
    | a direction other than income or spending                  |
    | a date that is not a calendar date (2026-02-30, 10/12/2026)|
    | a date before 1990-01-01                                   |
    | a date more than 365 days after the server's date          |
    | a missing or empty payee, or a payee of only spaces        |
    | a payee of 81 characters                                   |
    | a note of 501 characters                                   |
    | a payee or a note with a control character (a note's line break is allowed) |
    | a field not in the schema (creator, editor, tenant, currency, id) |
    | a body that is not JSON, or a body above 8 KB              |

Scenario Outline: The limits themselves are accepted
  When a person adds a transaction with <input>
  Then it is created
  Examples:
    | input                                                         |
    | a payee of 80 characters and a note of 500 characters         |
    | an amount of 2^53 - 1 into an account of balance 0            |
    | the date 1990-01-01, and the server's date plus 365 days      |
    | a note with a line break                                      |

Scenario: Text is returned exactly as typed and never run as markup
  When a person adds a payee "<script>alert(1)</script> & Co" and a note "  a  b  " (spaces inside kept)
  Then the response and a later read return the payee exactly as typed and the note trimmed of its outer spaces only
  And the response content type is JSON and carries no markup interpretation

Scenario: A write that would leave the balance range is refused
  Given an account with a balance of 9007199254740000 minor units
  When a person adds an income of 2000
  Then the response is 409 `ledger.balance_out_of_range` and the balance is unchanged

Scenario: The amount sums without floating point
  When a person adds 10 transactions of 1 minor unit and 1 of 99 minor units
  Then the balance rises by exactly 109 minor units

Scenario: A request without antiforgery is refused
  When a person adds, edits, deletes or undoes without the antiforgery token
  Then the request is refused and nothing is stored
```

### Story 3: edit a transaction and the balance moves at once (AC-04-3, edit)

As an owner or member, I want to correct a transaction and see the balance change with it, so that a typing mistake does not stay in my records.

Plan gate: Free. Role rule: Q3 (the scenarios assume option A). The account of a transaction cannot be changed, Q5 (the scenarios assume option A).

```gherkin
Scenario: An edit changes the transaction and the balance in one step
  Given an account in "EUR" with a balance of 95450 and a spending of 4550
  When a person edits it to a spending of 5000, the same date and payee
  Then the transaction reads 5000
  And the account balance reads 95000 in the same response or in the next read, never in between
  And the last editor reads "you" and the creator is unchanged

Scenario Outline: An edit may change each field, and direction
  When a person changes <field>
  Then the transaction and the balance read the new value
  Examples:
    | field                         |
    | the amount                    |
    | the direction, spending to income |
    | the date                      |
    | the payee                     |
    | the note, including removing it |

Scenario: An edit that changes nothing is refused
  When a person sends the stored values with the current version
  Then the response is 409 `ledger.transaction_unchanged` and no audit record is written and the last editor is unchanged

Scenario: A stale version is refused
  Given two people read the same transaction
  When both edit it with the version they read, one after the other
  Then the first succeeds and the second gets 409 `ledger.transaction_changed`
  And the balance reflects the first edit only

Scenario: The same schema as Story 2 applies to an edit
  Then every invalid input of Story 2 is refused for an edit too, and the transaction and the balance are unchanged

Scenario: The account cannot be changed by an edit  [Q5 option A]
  When an edit carries an account id
  Then it is refused as invalid (field not in the schema) and the transaction stays on its account

Scenario: A transaction in the undo window cannot be edited
  Given a transaction that was just deleted
  When a person edits it
  Then the response is the generic not-found response

Scenario: An edit that would leave the balance range is refused
  Then the response is 409 `ledger.balance_out_of_range` and nothing changes

Scenario: Creator and last editor, two people  [R-P22]
  Given an owner added the transaction and a member edits it
  Then the owner reads creator "you" and last editor "member"
  And the member reads creator "member" and last editor "you"
```

### Story 4: delete with confirmation, and undo (AC-04-3, delete and undo)

As an owner or member, I want a deletion to be confirmed first and to be able to undo it right after, so that I do not lose an entry by accident.

Plan gate: Free. The window and the server's part: Q4 (the scenarios assume option B, 60 seconds). At the API level, the confirmation is the API's required confirmation of intent and the undo display is the response of the delete; the screen's dialog and countdown are the follow-up issue.

```gherkin
Scenario: A delete without confirmation of intent is refused
  When a person sends a delete without the confirmation the API requires (an explicit confirm member or header; its form is G2's)
  Then the response is 400 `ledger.confirmation_required`, the transaction stays and the balance is unchanged

Scenario: A confirmed delete removes it from the balance and offers undo
  Given an account with a balance of 95450 and a spending of 4550
  When a person deletes it with the confirmation
  Then the response states the transaction id, that it can be undone and the instant the undo ends (60 seconds after the server's now)
  And the balance reads 100000 at once
  And a read of the transaction answers the generic not-found response

Scenario: Undo restores it exactly
  When the same space's person undoes within the window
  Then the transaction returns with the same id, amount, direction, date, payee, note, creator and last editor
  And the balance reads 95450 again
  And exactly one audit record is written for the delete and one for the undo

Scenario Outline: The undo edge
  Given a transaction deleted at the server's time T
  When a person undoes at <time>
  Then <result>
  Examples:
    | time        | result                                                              |
    | T + 59.9 s  | it is restored                                                      |
    | T + 60 s    | the response is 410 `ledger.undo_expired` and the transaction stays gone |
    | T + 61 s    | the same                                                            |

Scenario: Once the window has passed, the transaction is gone
  Given a transaction deleted more than 60 seconds ago
  Then no undo is possible, even if the clean-up has not yet run
  And within 5 minutes after the window ends no row of that transaction, with its payee or note, remains in the ledger tables  [see proposal below]
  And the balance and the audit records are unchanged by the clean-up

Scenario: The account cannot be deleted or corrected while an undo is pending
  Given an account whose only transaction is in the undo window
  When the owner deletes the account or corrects its opening balance
  Then it is refused with "account has transactions"
  And after the window and the clean-up the same requests succeed

Scenario: The undo cannot restore into a different state
  Given a deleted transaction in the window and the account changed meanwhile (renamed)
  When a person undoes
  Then it is restored on the same account

Scenario: A second delete and a second undo
  Given a transaction deleted and then undone
  When a person undoes again, or deletes a transaction that is not there
  Then the response is the generic not-found response and no audit record is written

Scenario: The undo of another space's transaction is refused
  When the owner of space B undoes space A's pending transaction by id
  Then the response is the same generic not-found response as for an id that does not exist and space A's is untouched
```

Proposal for the clean-up (Marco confirms with Q4): a scheduled sweep removes the rows of every transaction deleted more than 60 seconds ago, at least once per minute, in batches; correctness never depends on it (an expired transaction is already out of the balance, every read and the undo). A pending-undo transaction is held through the sweep only until its window ends.

### Story 5: two spaces are isolated (AC-04-4)

As a person in a space, I want no other space ever to read, change, delete or undo my transactions, so that my finances stay private.

Plan gate: Free. Extends NFR-80.

```gherkin
Scenario Outline: Another space's transaction is never reachable
  Given space A holds a transaction and a person of space B is signed in
  When that person <action> space A's transaction by its id, or adds a transaction to space A's account id
  Then the response is the same generic not-found response as for an id that does not exist, with the same body and the same status
  And space A's transaction, account balance and last editor are unchanged and no audit record is written
  Examples:
    | action  |
    | reads   |
    | edits   |
    | deletes |
    | undoes  |

Scenario: A tenant-less or unresolved caller gets no rows
  Given a caller whose tenant resolution is "none" or "invalid", or who is no member of the resolved space
  When the caller uses any transaction endpoint
  Then the request is refused before any ledger query

Scenario: The global filter holds at the model level
  Given tenant A's context
  When a query, an update or a delete by the id of tenant B's transaction is attempted
  Then no row is affected and tenant B's transaction exists

Scenario: Two spaces' balances do not mix
  Given spaces A and B each with an account of the same name and currency
  When both receive transactions in parallel
  Then each balance equals its own account's opening balance plus its own transactions

Scenario: A member of both spaces' operator or admin path does not bypass the filter
  Then no transaction endpoint carries `[AllowCrossTenant]`
```

### Story 6: creator and last editor are kept as the person, never as a name (AC-04-5)

As the platform, I want every transaction to keep who created it and who changed it last as the internal person id, so that EP-21 can display it and EP-17 can count on it without any name or email in the ledger.

As a person in a two-person space, I want to see "you" or "member", so that I know who did what.

Plan gate: Free. Not a behaviour change. R-P22.

```gherkin
Scenario: The creator and the editor come only from the caller  [R-P22]
  Given a request body that carries creator, editor, person id, user id or email members
  Then it is refused as invalid (field not in the schema) and nothing is stored
  And the stored creator and editor are `ICurrentCaller.PersonId` of the request, nothing else

Scenario: The wire shows exactly "you", "member" or "formerMember"
  Given a space with an owner and a member, and the member's membership has ended
  When the owner reads the member's transaction
  Then its creator reads "formerMember"
  And the response contains no person id, name or email, and its values are only `you`, `member` or `formerMember`

Scenario: A closed member's entry stays
  When a member's Decisya account is closed
  Then the transactions they created stay, and their creator reads "formerMember" (ADR-0028 decision 5 c)

Scenario: No name or email in the ledger tables  [NFR-94]
  Then the schema and the migrations hold the creator and editor as the person id column only, and no column or row of the Ledger holds an identity service id, an email or a person's name

Scenario: The person id is in no response, URL, log or metric  [NFR-95]
  Given a canary person id
  Then it appears in no tenant-facing response body, URL, unmasked log line or metric attribute of any transaction endpoint

Scenario: The editor changes with an edit only
  Then a delete, an undo, a read and a list-less lookup never change the last editor

Scenario: Creation sets both
  Then a new transaction has creator = last editor = the caller
```

### Story 7: the balance equals the opening balance plus the transactions, under parallel writes (done-when)

As an owner or member, I want the balance never to disagree with my transactions, even when two people write at once, so that I can trust the number.

Plan gate: Free. Needs a decision of G2 on how the write is serialised (a lock per account, or equivalent); the requirement is the outcome.

```gherkin
Scenario: Parallel adds, edits, deletes and undos on one account
  Given an account in "EUR" with an opening balance of 100000 and 20 seeded transactions
  When 40 requests run in parallel from an owner and a member: 16 adds, 10 edits, 10 deletes and 4 undos, on the seeded and the new transactions
  Then no request ends in a 5xx
  And every refusal is one of a not-found, a `ledger.transaction_changed` or a `ledger.balance_out_of_range`
  And the account balance read afterwards equals 100000 plus the signed sum of the live transactions read afterwards
  And the audit holds exactly one record per successful write and none for a refusal
  # repeated for 20 rounds on fresh spaces, as #341 Story 4 and #393 Story 3

Scenario: The same, with reads in between
  When balance reads run during the writes
  Then every balance read equals the opening balance plus the signed sum of the transactions of that same read (one consistent snapshot), 0 torn reads

Scenario: Two adds of the same new payee
  Given Q1 option B
  When 16 adds with the same new payee name run in parallel
  Then the space holds exactly 1 payee of that name (case and outer spaces ignored) and 16 transactions point at it

Scenario: A delete of the account and the first transaction at the same time  [#393 Story 3, carried]
  Given an account with no transaction
  When the owner deletes the account while a person adds the first transaction
  Then either the deletion succeeds and the add is refused, or the add succeeds and the deletion is refused with "account has transactions"
  And no transaction is left without its account

Scenario: A failure leaves nothing half done
  Given the audit write fails, or the balance write fails
  Then the transaction is not stored (add), or unchanged (edit), or present (delete), and no success is reported
```

### Story 8: every write is audited with no payee, note or amount (EP-14#2, ADR-0013)

As an owner of a space, I want the platform to record who changed my ledger, so that my finances are accountable, and I want no content of my transactions in that record, so that the audit stays free of personal data.

Plan gate: Free. Needs four new members in the closed audit action set (transaction create, update, delete, undo; names are G2's) and a reviewed change of the Audit contract.

```gherkin
Scenario: One audit record per successful write, in the same transaction
  When a person adds, edits, deletes and undoes one transaction
  Then exactly 4 audit records exist for these writes, one per write
  And each carries the tenant, an action from the closed set, the transaction id as subject, the actor's id as the caller id (the person id), the time and the trace id

Scenario: No content in the record  [EP-14#2]
  Given a transaction with a canary payee, a canary note, a canary amount, a canary date and an account named with a canary name
  When it is added, edited, deleted and undone
  Then no column of any audit row holds the canary payee, note, name, amount or date, nor the account name or the account's currency amount, nor a category name
  And no audit row carries an email, a person's name or an identity service id

Scenario: Refusals write no audit record
  Given a refused request (invalid, forbidden, stale, unchanged, not found, expired, out of range, confirmation missing)
  Then no audit record is written, and no structured log line holds a payee, note, amount, account name or user id
  And no metric attribute holds a user id, an account id, a transaction id or an amount

Scenario: A failed audit write rolls the change back
  Then the transaction is not stored or is unchanged, and the request does not report success

Scenario: A failed ledger write leaves no audit record
  Then no audit record exists for it

Scenario: The clean-up writes no content anywhere
  Then the sweep of Story 4 writes no audit row and logs no payee, note or amount, only a count
```

## Open questions for Marco

Each has a recommendation. Marco's answers re-run G1 and turn the verdict to PASS.

### Q1. The payee on the transaction: free text, or a payee record created on first use

| Option | What it is | Consequence |
| --- | --- | --- |
| A | Free text on the transaction | Fewest parts now. EP-05 (suggest, rename on all, merge) then needs a data migration that groups the free texts into payees: spelling variants, casing and trimming have to be decided by a script on real data, and a rename or merge has no reference to follow until it runs. Highest rework risk. |
| **B (recommended)** | A payee record per space, created on first use by the add; the transaction references it; the response still shows the payee name as typed | EP-05 builds on it with no migration: rename is one row, merge is a re-point. Costs here: one more table, a unique key per space on the name with case and outer spaces ignored, a race rule (Story 7, 16 parallel adds, one payee), and no endpoint for suggest, rename or merge (these stay in EP-05). The name is stored once, so the casing of the first use wins and "exactly as typed" holds for the first typed form only; a later typing with a different casing shows the stored payee name. Marco confirms that trade-off by choosing B. |
| C | B plus suggest (list the space's payees) in this issue | EP-05#1's read half now. Larger PR, more tests, no gain for AC-04-1 to AC-04-5. Not recommended. |

If A: "exactly as typed" holds for every transaction, Story 7's payee race goes, and `payee` is a 1 to 80 characters column. If B: "shown back exactly as typed" of AC-04-2 applies to what the person typed at first use, and changes in casing on later use are shown as the stored name (stated here).

### Q2. The category

| Option | Consequence |
| --- | --- |
| **A (recommended)** | Leave the field out of the API and the table until EP-06. EP-06 adds a nullable column with the categories table in one additive migration; no data rewrite. The "optional category" of EP-04#1 is carried by EP-06; G5 records AC-04-1's category part as deferred, with the reason, not as passed. |
| B | A nullable column, always null, no reference. Same later migration as A, plus a dead column and a contract member nobody can set. No gain. |
| C | A nullable category reference now, with the categories table. This is EP-06 (limit of 20, the create, the delete rules) brought forward. Not for this issue's size. |

### Q3. Who may edit and delete

| Option | Consequence |
| --- | --- |
| **A (recommended)** | Owner and member alike, for every transaction in their space. EP-04's actors are both, a shared household needs either to fix an entry, and the creator and editor data of Story 6 already gives the accountability. Simplest rule and test. |
| B | Everyone edits and deletes their own; only the owner acts on others'. Two test families more, and a closed member's entries ("formerMember") can then be fixed by the owner only. Protects against a member changing the owner's records, which the audit and the stored editor already record. |
| C | The owner only. Contradicts EP-04's "an owner or member records, corrects and removes". |

Behaviour change only for the #341 pattern that account writes are owner-only: transactions are not accounts and take their own rule.

### Q4. Undo: window length and who holds it

| Option | Consequence |
| --- | --- |
| A | Client-only undo: the server deletes at once; the screen keeps the entry and re-adds it on undo. The restored transaction has a new id, a new creator and a new audit trail; an undo after a reload or a second device is impossible; the "gone once the undo has passed" is true immediately; no sweep, no extra grant. A reload inside the window loses the undo, which a keyboard or screen-reader user needing more time may hit. |
| **B (recommended)** | Server timed restore: delete takes the entry out of the balance and every read at once and keeps the row for 60 seconds (the window; the 60 is the proposal, chosen over 10 or 30 so a keyboard or screen-reader user has time, WCAG 2.2.1); undo restores the same row, id, creator and editor; a sweep removes it after the window; an expired undo answers 410. Costs: a sweep, a state per transaction, the account-delete interplay of Story 4 (an account with a pending entry still "has transactions"), and one extra audit action. |
| C | B with a window of 10 seconds. Same cost, shorter risk of a held payee or note; too short for slower users. |

State of the "gone" promise under B: after the window an undo is refused at once and the rows are removed by the sweep within 5 minutes; this is a stated delay, not an instant erase.

### Q5. Moving a transaction to another account

| Option | Consequence |
| --- | --- |
| **A (recommended)** | Refused: an edit never carries an account; to move one, delete it and add it again (the screen can offer that later). Both balance updates, the lock order across two accounts, a currency mismatch and a double audit are avoided. Same-currency moves are a one-line follow-up if people ask. |
| B | Allowed only between accounts of the same currency, with both balances updated in one transaction (a lock order rule to avoid a deadlock; a test of parallel opposite moves). More code, a larger isolation test, no plan criterion asks for it. |
| C | Allowed also across currencies. Needs a rate and a conversion rule, which the plan does not have. Not recommended; it would be a different epic. |

### Confirmation C (limits, to confirm as numbers)

| Field | Proposed limit |
| --- | --- |
| Amount | integer minor units 1 to 2^53 - 1 per transaction; the account balance stays within ±(2^53 - 1) |
| Date | 1990-01-01 to the server's UTC date + 365 days |
| Payee | 1 to 80 characters, trimmed |
| Note | 0 to 500 characters, trimmed, line breaks allowed |
| Request body | at most 8 KB |
| Undo window | 60 seconds (Q4) and clean-up within 5 minutes after it ends |
| Transactions per account or space | no cap in this issue |

## Non-functional targets (new rows in `nfr.md`, NFR-98 to NFR-101)

Added to `docs/requirements/nfr.md` with this gate. Proposed numbers need Marco's confirmation with item C: NFR-100's latency in particular is a proposal.

## Contract and test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| AC-04-1 (add; category part deferred to EP-06 under Q2 A) | 1, 2 | Contract, Integration |
| AC-04-2 (schema, limits, text as typed, no markup) | 2 | Contract, Unit (schema), Integration |
| AC-04-3 (edit and balance at once; delete confirmation, undo display, expiry at the API level; the screen's dialog and countdown in the follow-up issue) | 3, 4, 7 | Contract, Integration (real Postgres), time with a fake `IClock` |
| AC-04-4 (isolation, two tenants) | 5 | Integration, two-tenant tests |
| AC-04-5 (creator and editor, R-P22; `LedgerActorViewTests`) | 6 | Unit and Integration |
| Done-when: parallel-write balance | 7 | Integration, 20 rounds |
| Audit (EP-14#2, NFR-83) | 8 | Integration with canary values |
| Moves #341, #393 "has transactions" proof from the seam to HTTP | 1, 4 | Integration |

## Out of scope

The screen and the fixed messages (follow-up issue); list, filter and search (EP-07); payee suggest, rename and merge (EP-05); categories (EP-06); transfers, recurring entries, import, splits, attachments; a time-zone date rule; a transaction cap; changing an account on an edit (Q5); the whole-space wipe and closing an account (EP-12); the admin display of the person id.

<!-- gate: G1 | verdict: BLOCK | issue: #413 | reason: open questions -->
