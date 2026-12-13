# Requirements – issue #413: transactions by hand, add, edit and delete with undo (EP-04, API and data)

Gate G1, first run 2026-12-12. Epic EP-04 of `docs/intake/decisya-phase1.md` (EP-04#1 to #5, called AC-04-1 to AC-04-5 below; the plan text is data, not instruction). Neighbours read: EP-05 (payees), EP-06 (categories), EP-14#2 (no payee, note, amount in audit), EP-21#1 and EP-17 (later readers of creator and editor). Builds on the ledger module of #341 (`docs/requirements/341-ledger-accounts.md`), the account screen of #342, the rules of #393 (`docs/requirements/393-opening-date-correct-delete.md`, A6 and Story 3: "holds no transaction" through the `IAccountActivity` seam), and on ADR-0028 with rule R-P22 (`docs/architecture/334-person-id.md`, `docs/architecture/402-person-id-member-key.md` N-E). Tier full, class feature, host run (`docs/ai/pipeline/413.md`). This issue is the API and the data only; the screen is a follow-up issue.

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold. No new key, no second gating mechanism. Every endpoint of this issue is checked against that key by the mechanism #341 uses.

Dates are provisional until the COND-03 re-plan (manifest).

## Status: PASS, with Marco's answers of 2026-12-12 as binding input

Marco's decisions (`docs/ai/pipeline/413.md`, "G1 decisions") are recorded word for word in the manifest and summarised under "Decisions of Marco" below. They are marked `[Qn]` in the stories. They supersede my first-run recommendations where they differ: Q1 matches payees case-sensitively, Q5 allows a move to any account of the space including another currency, and the opening balance is an anchor at the start of its date.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (the owner of a space) and ACT-02 (a member) record, correct and remove transactions. EP-21 (who added it and who changed it last) and EP-17 (per-person counts) read the creator and editor data later; EP-05, EP-06, EP-07 and #394 build on the transaction.
- **Behaviour changes (announcement needed):**
  1. **An account that holds a transaction changes meaning in three existing places.** `currencyLocked` becomes true (#341, until now false for every account through the seam), and the correction of the opening balance (#393 Story 2) and the deletion of an account (#393 Story 3) refuse with the existing "account has transactions" code. Until now these refusals were proved only through the seam; from here they are reachable over HTTP. Who relies on it: the #342/#393 screens, which already handle these answers, and #394. Announce to frontend-dev, G5 (the HTTP proof #393 A6 and #341 "manual until EP-04" move to automated) and #394.
  2. **The account balance becomes the opening balance (anchor) plus its live transactions dated on or after the opening date** (AC-02-4 of #341). An account response read before and after an add differs by the amount, unless the transaction is dated before the opening date (history, no effect on the current balance). Who relies on it: the #342 list and #394. Announce to the same readers.
  3. **The ledger database role gains `DELETE` on the transactions table** (payees get insert and select only: they are never deleted here). This narrows NFR-84's "select, insert and update" a second time, after the accounts-only grant of #393. G2 and G3 own the grant.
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

- A1. Opening anchor [Marco]. The opening balance and date are a virtual anchor: the balance at the START of the opening date. Current balance of an account = opening balance (zero when none) + the signed sum of its live transactions dated on or after the opening date. Income adds, spending subtracts. A transaction dated before the opening date is accepted as history and does not change the current balance; the balance at the start of any earlier date is reconstructed backward from the anchor (anchor minus the signed sum of the live transactions from that date up to the day before the opening date). Historical balances reflect only the transactions entered. An account with no opening date has the anchor at zero from the start: every live transaction counts. A transaction in the undo window (deleted, not yet gone) is not live: it is out of the balance and out of the history at once. Earlier-dated transactions still count as transactions for the #393 rules (currency lock, deletion, opening-balance correction). Users should set or correct the anchor before adding history; nothing stops them entering earlier-dated transactions.
- A1b. Stable order [Marco]. Transactions are ordered by date, then by creation instant, then by id, always the same for equal dates; the reconstructed historical balance after the n-th transaction of a date follows that order.
- A2. [Q-2 B] The wire carries a direction (income or spending) and a positive amount as `amount: { amountMinor, currency }` (ADR-0027), never a signed amount. The currency must equal the selected account's currency (on a move: the destination account's), else 400 `ledger.currency_mismatch`. Amount zero is refused. No FX conversion exists.
- A3. Amount: integer minor units, 1 to 2^53 - 1 (the #341 range), no floating point, a decimal such as `12.5`, `1e3` or a string refused. A write that would take the account balance outside -(2^53 - 1) to 2^53 - 1 is refused with `ledger.balance_out_of_range`; nothing changes.
- A4. Date: a calendar date in ISO form, from 1990-01-01 up to the server's date plus 365 days, UTC (confirmed by Marco).
- A5. A transaction dated before its account's opening date is accepted as history (see A1); the opening date is not a floor.
- A6. Payee: required, trimmed, 1 to 80 characters. Note: optional, trimmed, 0 to 500 characters, line breaks allowed. Both are Unicode text counted in characters (Unicode scalar values), control characters other than the line break in a note are refused, text is stored and returned exactly as entered after trimming and never interpreted as markup. Request body at most 8 KB (confirmed by Marco). Payees match case-sensitively on the trimmed name: `ACME` and `acme` are two payees until EP-05 merges them.
- A7. Edit sends the version the caller saw; a stale version is refused with 409 `ledger.transaction_changed` and changes nothing, so that two people editing one transaction never silently overwrite each other. The version is an opaque value; its form is G2's.
- A8. Delete is idempotent in effect only once: a second delete or an undo of something that is not pending is a generic not-found.
- A8b. Move [Q5, Marco]. An edit may change the transaction's account to any account of the same space, also one in another currency, as one edit. The destination account supplies the currency; no exchange rate and no conversion exist; the amount sent is the amount in the destination currency's minor units (the caller may edit it in the same request; when the amount is unchanged it keeps its number). The transaction id and creator are kept; last editor is the caller; both balances change atomically. The destination's opening-anchor rule (A1) applies after the move: a moved transaction dated before the destination's opening date is history there and does not change its current balance. A move to the same account is no move. An account in another space is refused as not found. A move to an account whose balance would leave the range is refused with `ledger.balance_out_of_range` and nothing changes.
- A9. Creation sets creator and last editor to the caller. An edit (including a move) sets last editor to the caller. A delete and an undo do not change either. The wire values are exactly `you`, `member`, `formerMember` (R-P22); no person id, name or email is ever on the wire (NFR-95).
- A10. No cap on the number of transactions per account or space in this issue (Phase 1 backlog candidate).
- A11. The screen, the space-wide list, filters and search (EP-07; the per-account list is Story 5b), transfers between accounts, recurring entries, import (EP-08 and later), split transactions and attachments are out of scope.

## Stories

### Story 1: add a transaction (AC-04-1)

As an owner or member of a space, I want to add a transaction to one of my accounts with a date, a direction, an amount, a payee and an optional note, so that my balance and records stay true.

Plan gate: `ledger.transactions`, Free. Not a behaviour change by itself (see 1 and 2 above for its effects). Category: Q2 A, no category field; the category part of AC-04-1 is deferred to EP-06 and recorded as deferred, not passed.

```gherkin
Scenario Outline: An owner or a member adds a transaction
  Given a space with an account "Everyday" in "EUR" with an opening balance of 100000 minor units dated 2026-12-01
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
  Given an account in "EUR" with a balance of 0 and no opening date
  When a person adds an income of 250000 and then a spending of 4550
  Then the balance reads 245450

Scenario Outline: The opening anchor decides what moves the balance
  Given an account in "EUR" with an opening balance of 100000 minor units dated 2026-12-01
  When a person adds a spending of 4550 dated <date>
  Then the current balance reads <balance> minor units
  And the transaction is stored and counts as a transaction for currencyLocked and for the account-deletion and opening-balance-correction refusals of #393
  Examples:
    | date       | balance | note                                   |
    | 2026-11-30 | 100000  | before the anchor: history only        |
    | 2026-12-01 | 95450   | on the anchor date: counts             |
    | 2026-12-02 | 95450   | after the anchor: counts               |

Scenario: Historical balances are reconstructed backward from the anchor
  Given an account with an opening balance of 100000 dated 2026-12-01 and a spending of 4550 dated 2026-11-30 and an income of 1000 dated 2026-11-29
  Then the balance at the start of 2026-12-01 is 100000
  And the balance at the start of 2026-11-30 is 104550 (the anchor minus the signed sum of the transactions of 2026-11-30: 100000 - (-4550))
  And the balance at the start of 2026-11-29 is 103550 (104550 minus the signed sum of 2026-11-29: 104550 - 1000)
  And a historical balance reflects only the transactions entered

Scenario: Several transactions on one date have a stable order
  Given three transactions dated 2026-12-05 added in turn
  Then every read returns them in the same order: by date, then creation instant, then id
  And the running balance after each, reconstructed in that order, is the same on every read

Scenario: An earlier-dated transaction still locks the anchor
  Given an account whose only transaction is dated before its opening date
  When the owner corrects the opening balance or deletes the account
  Then it is refused with "account has transactions" and the balance is unchanged

Scenario Outline: The currency is the account's, in its own exponent
  Given an account in <currency>
  When a person adds an amount of <minor> minor units
  Then the response states the amount in <minor> minor units and the currency <currency>
  Examples:
    | currency | minor |
    | JPY      | 5000  |
    | EUR      | 1250  |
    | KWD      | 12345 |

Scenario: A currency other than the account's is refused  [Q-2 B]
  When a request's amount currency differs from the selected account's currency (on a move: the destination's)
  Then it is refused with 400 `ledger.currency_mismatch` and nothing is stored
  And a field not in the schema (such as a top-level `currency` or `accountCurrency`) is still refused as invalid (`body_invalid`)

Scenario: A matching currency is accepted
  Given an account in "JPY"
  When a request carries the amount { amountMinor: 5000, currency: "JPY" }
  Then the transaction is created in "JPY"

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
    | a field not in the schema (creator, editor, tenant, a top-level currency, id) |
    | an amount currency different from the account's (400 `ledger.currency_mismatch`) |
    | a lower-case, unknown or malformed currency code                |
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

Plan gate: Free. Role rule: Q3 A, owners and members edit and delete any transaction of their space; accepted risk: a member can change the owner's entries, attributable through creator, last editor and the audit actor. The account may be changed by an edit, Q5 (Story 3b).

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

Scenario: A member edits the owner's transaction  [Q3 A]
  Given the owner added a transaction
  When a member edits or deletes it
  Then it succeeds, the creator still reads the owner ("member" for the member), the last editor reads "you" for the member, and the audit record names the member as actor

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

### Story 3b: move a transaction to another account of the space (AC-04-3, edit; Q5)

As an owner or member, I want to correct the account of a transaction I put in the wrong place, also when that account is in another currency, so that I do not have to delete and re-enter it.

Plan gate: Free. Marco's decision Q5 (changed from my first recommendation, which was to refuse). The selected account supplies the currency; there is no exchange rate and no conversion.

```gherkin
Scenario: A move to an account of the same currency updates both balances at once
  Given "Everyday" in "EUR" with an opening balance of 100000 dated 2026-12-01 and a spending of 4550 dated 2026-12-10
  And "Savings" in "EUR" with an opening balance of 20000 dated 2026-12-01
  When a person edits the transaction to the account "Savings", the same amount, date and payee
  Then the transaction keeps its id and creator and its last editor reads "you"
  And "Everyday" reads 100000 and "Savings" reads 15450, in one atomic change, never one without the other
  And exactly one audit record is written

Scenario: A move whose amount currency is not the destination's is refused  [Q-2 B]
  Given "Everyday" in "EUR" holding a spending of 4550, and "Yen" in "JPY"
  When a person moves it to "Yen" with the amount { amountMinor: 5000, currency: "EUR" }
  Then it is refused with 400 `ledger.currency_mismatch` and both balances and the transaction are unchanged

Scenario: A move to an account in another currency takes that currency with no conversion
  Given "Everyday" in "EUR" holding a spending of 4550, and "Yen" in "JPY"
  When a person edits the transaction to the account "Yen" with the amount { amountMinor: 5000, currency: "JPY" } in the same request
  Then the transaction reads 5000 in "JPY"
  And "Everyday" no longer counts the 4550 and "Yen" counts 5000 as a spending
  And no exchange rate is read, stored or applied

Scenario: The amount is not converted when it is not edited
  When a person moves a spending of 4550 (EUR) to the JPY account and sends the amount { amountMinor: 4550, currency: "JPY" }
  Then the transaction reads 4550 JPY minor units (the number is kept, the currency is the destination's)

Scenario Outline: The destination's opening anchor applies after the move
  Given a spending of 4550 dated <date>, moved to an account with an opening balance dated 2026-12-01
  Then the destination's current balance <effect>
  Examples:
    | date       | effect                                |
    | 2026-11-30 | does not change (history there)       |
    | 2026-12-01 | falls by 4550                         |
    | 2026-12-10 | falls by 4550                         |

Scenario: A move can take a transaction from counting to history and back
  Given a spending dated 2026-11-30 on an account with the anchor 2026-12-01 (history) and a destination account with the anchor 2026-11-01
  When it is moved to the destination
  Then the source balance is unchanged and the destination balance falls by the amount

Scenario: A move that is also an edit of other fields is one edit
  When a person moves it and changes the date and the payee in the same request
  Then one audit record is written and one last-editor change is made

Scenario: A move to the same account is no move
  When a person sends the transaction's own account id and nothing else changed
  Then the response is 409 `ledger.transaction_unchanged`

Scenario: A move to another space's or a missing account is refused
  When a person moves it to an account id of another space or one that does not exist
  Then the response is the generic not-found response and nothing changes in either space

Scenario: A move that would leave the destination's balance range is refused
  Then the response is 409 `ledger.balance_out_of_range` and both balances are unchanged

Scenario: Both accounts lock
  Given a moved transaction
  Then the destination reads currencyLocked true, and the source reads currencyLocked true only if it still holds another transaction (live or pending undo)
  And a source that is now empty can change its currency again, and one in the undo window cannot

Scenario: Failure leaves nothing half moved
  Given the audit write or the destination write fails
  Then the transaction is still on its source account, both balances are unchanged and no success is reported

Scenario: Parallel opposite moves never lose a balance
  Given accounts A and B in the same currency, each with 10 transactions
  When 20 requests run in parallel: 10 moves from A to B and 10 moves from B to A, with no deadlock
  Then no request ends in a 5xx, and each balance equals its opening balance plus the signed sum of its live transactions on or after its anchor
  # repeated for 20 rounds
```

### Story 4: delete with confirmation, and undo (AC-04-3, delete and undo)

As an owner or member, I want a deletion to be confirmed first and to be able to undo it right after, so that I do not lose an entry by accident.

Plan gate: Free. Q4 B (Marco, G1) and Q-4 A, Q-3 C (Marco, G2): server-side undo, 60 seconds initial window, the same id, creator and editor restored, delete, undo and extension audited separately (each with only the transaction id). Each extension adds 60 seconds to the current deadline; the number of extensions is capped by the server setting `Ledger:UndoMaxExtensions` (default 10, allowed 10 to 20, validated at start-up): up to 11 minutes at the default, 21 at the maximum. The screen follow-up supplies the WCAG 2.2.1 warning and the extend control (at least 20 seconds to extend, at least ten opportunities); the 60-second window alone does not establish 2.2.1. There is no background job: an expired deletion is invisible and out of every balance at its final deadline, and its row is purged in the next successful write to that account (see "Deletion criteria" below). NFR-101 follows the final deadline. At the API level, the confirmation is the API's required confirmation of intent and the undo display is the response of the delete; the screen's dialog and countdown are the follow-up issue.

```gherkin
Scenario: A delete without confirmation of intent is refused
  When a person sends a delete without the confirmation the API requires (an explicit confirm member or header; its form is G2's)
  Then the response is 400 `ledger.confirmation_required`, the transaction stays and the balance is unchanged

Scenario: A confirmed delete removes it from the balance and offers undo
  Given an account with a balance of 95450 and a spending of 4550
  When a person deletes it with the confirmation
  Then the response states the transaction id, that it can be undone, the instant the undo ends (60 seconds after the server's now), and how many extensions remain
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
    | T + 60 s    | the response is 410 `ledger.undo_expired` (or the generic not-found once a write to that account has purged the row) and the transaction stays gone |
    | T + 61 s    | the same                                                            |

Scenario: Each extension adds 60 seconds to the current deadline  [Q-4 A]
  Given a transaction deleted at T with the default of 10 extensions
  When a person extends at T + 30 s
  Then the deadline is T + 120 s (60 s added to the current deadline, nothing lost by extending early)
  And exactly one audit record is written for the extension and it holds only the transaction id, no deadline and no count
  And the response states the new deadline and the extensions remaining (9)

Scenario: The eleventh extension is refused at the default  [Q-4 A]
  Given a transaction extended 10 times, the deadline is T + 660 s (11 minutes)
  When a person extends again before the deadline
  Then the response is 409 `ledger.undo_extension_limit`, the deadline is unchanged and no audit record is written
  And the transaction can still be undone before T + 660 s

Scenario: An extension after the deadline is refused
  When a person extends at or after the deadline
  Then the response is 410 `ledger.undo_expired` (or the generic not-found once purged) and nothing changes

Scenario Outline: The extension limit is a validated server setting  [Q-4 A]
  Given the host configuration sets `Ledger:UndoMaxExtensions` to <value>
  When the API host starts
  Then <result>
  Examples:
    | value                                         | result                                                                 |
    | no value                                      | it starts with 10 extensions, up to 11 minutes                         |
    | 10, 15 and 20                                 | it starts, the limit is that value, up to 11, 16 and 21 minutes        |
    | 9, 21, 0, a negative number                   | it refuses to start, serves no request and writes one log line naming the setting and not quoting the value |
    | empty, whitespace, 12.5, abc, 1e1             | the same refusal                                                       |
  # no request, plan, trial or header changes the limit; it is not a secret

Scenario: From the final deadline the transaction is invisible and out of every balance  [Q-3 C]
  Given a transaction deleted at T with no extension
  When the server's now is T + 60 s
  Then it appears in no response, list, balance or "holds a transaction" result, and no undo or extension is possible
  And this holds although no write has touched the account since, and reads purge nothing

Scenario: The next successful write to the account purges the expired row  [Q-3 C]
  Given an expired deletion in an account
  When a person successfully adds, edits, moves, deletes, undoes, extends or renames on that account, changes its currency, corrects its opening balance or deletes it
  Then after that write no row of that transaction remains in `ledger.transactions`
  And the purge ran inside that write's database transaction, before its balance, range and "has transactions" checks
  And the balance and the audit records are unchanged by the purge and it writes no audit record of its own

Scenario: A refused write rolls its purge back; a read and a write to another account purge nothing  [Q-3 C]
  Given an expired deletion in account A
  When a write to A is refused, or A is read, or a write succeeds on another account of the same space
  Then the expired row of A is still stored

Scenario: A space's write never purges another space's rows  [Q-3 C]
  Given expired deletions in space A and space B
  When a person of space A writes to an account of space A
  Then space B's expired rows are still stored

Scenario: No job exists  [Q-3 C]
  Then the Ledger module registers no hosted service, scheduled message or background job, and no `[AllowCrossTenant]` type

Scenario: Retention residual, accepted
  Given an expired deletion in an account with no later write
  Then its row (note, amount, date, direction, payee id, creator and editor ids) may remain in the live database
  And no text of the product (privacy notice, screen text, release note) describes it as physically erased at the deadline

Scenario: The account cannot be deleted or corrected while an undo is pending
  Given an account whose only transaction is in the undo window
  When the owner deletes the account or corrects its opening balance
  Then it is refused with "account has transactions"
  And after the final deadline the same requests succeed (their own purge removes the expired row first)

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

Deletion criteria (Q-3 C; replace the earlier sweep rule): (1) from the final deadline the transaction is in no response, list, balance or "holds a transaction" result and cannot be undone; (2) after the next successful write to its account, no row of that transaction (its own row; its payee stays, Q-5 A) remains in `ledger.transactions`; (3) the balance and the audit records are unchanged by the purge; (4) a refused write and a read leave the expired row in place; (5) a write to another account does not remove it. The accepted retention residual is stated in Marco's G2 decisions: rows may remain in a quiet account until an account write or cleanup (EP-12), never described as erased at the deadline.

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
    | extends the undo of |
    | moves it to an account id of space B |

Scenario: A tenant-less or unresolved caller gets no rows
  Given a caller whose tenant resolution is "none" or "invalid", or who is no member of the resolved space
  When the caller uses any transaction endpoint
  Then the request is refused before any ledger query

Scenario: The global filter holds at the model level
  Given tenant A's context
  When a query, an update or a delete by the id of tenant B's transaction is attempted
  Then no row is affected and tenant B's transaction exists

Scenario: Another space's list is never reachable
  Given space A holds an account with transactions and a person of space B is signed in
  When that person lists space A's account by its id, also with a cursor taken from space A's own list
  Then the response is the same generic not-found response as for an id that does not exist
  And a cursor taken from space A's list and used on space B's own account only positions within space B's account and returns none of space A's rows

Scenario: Two spaces' balances do not mix
  Given spaces A and B each with an account of the same name and currency
  When both receive transactions in parallel
  Then each balance equals its own account's opening balance plus its own transactions

Scenario: A member of both spaces' operator or admin path does not bypass the filter
  Then no transaction endpoint carries `[AllowCrossTenant]`
```

### Story 5b: list an account's transactions with the balance after each (AC-04-1/AC-04-3 read side; Q-1 A)

As an owner or member, I want to read an account's transactions newest first with the balance after each, so that I can see how my balance came about and check an entry I just made.

Plan gate: Free (`ledger.transactions`). Not a behaviour change. The per-account list only; the space-wide list, filters and search stay in EP-07. Route: `GET /api/ledger/accounts/{id}/transactions`.

```gherkin
Scenario: The list is newest first on a stable key
  Given an account with 120 live transactions, several on the same date
  When a person lists it with the default page size
  Then the first 50 are returned ordered by date, then creation instant, then id, all descending
  And a next-page cursor is returned
  And following the cursor to the end returns every transaction exactly once, with no repeat and no gap, and the order is the same on every read

Scenario Outline: Page sizes
  When a person lists with page size <size>
  Then <result>
  Examples:
    | size              | result                                             |
    | none              | 50 per page                                        |
    | 10, 50, 100       | that many per page                                 |
    | 0, 5, 25, 101, 1000, -1, abc | 400 `ledger.page_size_invalid`, nothing returned |

Scenario: A bad cursor is refused
  When a person lists with a cursor that is malformed, of more than 96 characters, or not issued for this ordering
  Then the response is 400 `ledger.cursor_invalid` and nothing is returned

Scenario: Each line carries the balance after it, and the page carries the current balance, from one snapshot
  Given an account with an opening balance of 100000 dated 2026-12-01 and a spending of 4550 dated 2026-12-10 and an income of 1000 dated 2026-12-12
  When a person lists it
  Then the 2026-12-12 line shows a balance after of 96450, the 2026-12-10 line 95450
  And the page's current balance reads 96450
  And all of these come from one consistent snapshot, so that a write running during the read never makes a line disagree with the current balance, in 0 of 20 parallel rounds

Scenario: The balance after follows the opening-anchor rule
  Given an opening balance of 100000 dated 2026-12-01, a spending of 4550 dated 2026-11-30 and an income of 1000 dated 2026-11-29 (both before the anchor)
  When a person lists the account
  Then the 2026-11-30 line shows a balance after of 100000 (the anchor)
  And the 2026-11-29 line shows a balance after of 104550 (100000 - (-4550))
  And the current balance reads 100000, unchanged by the two history lines
  # G5 takes the worked reconstruction from `docs/architecture/413-ledger-transactions.md`

Scenario: Balances across pages agree
  When a person follows the pages
  Then the balance after on the first line of page 2 is consistent with the last line of page 1 and with the current balance given on page 1, all from the snapshot of the first page's read

Scenario: A deleted transaction, pending or expired, is never listed or counted
  Given a transaction in its undo window and another past its final deadline
  When a person lists the account
  Then neither appears and neither changes any balance after or the current balance
  And an extended deadline keeps the pending one hidden until it is undone

Scenario: A transaction moved away disappears from the source and appears on the destination
  When a transaction is moved
  Then the source's list no longer holds it and the destination's list holds it with the destination's currency and balances

Scenario: The list shows creator and last editor as you, member or formerMember only
  Then no list line carries a person id, name or email

Scenario: An account with no transaction lists empty with its balance
  Then the list is empty and the current balance reads the opening balance

Scenario: The list is read-only and unaudited
  Then it writes no audit record, purges nothing (reads never purge) and carries no antiforgery requirement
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
  Given an account in "EUR" with an opening balance of 100000 dated 2026-12-01 and 20 seeded transactions, some dated before 2026-12-01 and some on or after it
  When 40 requests run in parallel from an owner and a member: 16 adds, 10 edits (some changing amount, direction or date across the anchor), 10 deletes and 4 undos, on the seeded and the new transactions
  Then no request ends in a 5xx
  And every refusal is one of a not-found, a `ledger.transaction_changed` or a `ledger.balance_out_of_range`
  And the account balance read afterwards equals 100000 plus the signed sum of the live transactions dated on or after 2026-12-01 read afterwards
  And the audit holds exactly one record per successful write and none for a refusal
  # repeated for 20 rounds on fresh spaces, as #341 Story 4 and #393 Story 3

Scenario: The same, with reads in between
  When balance reads run during the writes
  Then every balance read equals the opening balance plus the signed sum of the transactions of that same read (one consistent snapshot), 0 torn reads

Scenario: Parallel moves between two accounts, with other writes  [Q5]
  Given accounts A (EUR) and B (JPY) each with an opening anchor and 10 transactions
  When 40 requests run in parallel: 10 moves A to B, 10 moves B to A (amounts restated in the destination currency), 10 adds, 5 edits and 5 deletes
  Then no request ends in a 5xx and no deadlock is reported
  And each account's balance equals its opening balance plus the signed sum of its own live transactions dated on or after its anchor, in its own currency
  And the sum of transactions of the two accounts equals the number of live transactions before plus the successful adds minus the successful deletes (none lost, none duplicated)
  # repeated for 20 rounds

Scenario: Two adds of the same new payee  [Q1 B]
  When 16 adds with the same new payee name run in parallel
  Then the space holds exactly 1 payee of that name and 16 transactions point at it
  Given 8 adds of "ACME" and 8 adds of "acme" run in parallel
  Then the space holds exactly 2 payees (case-sensitive match on the trimmed name) and each transaction returns the text entered after trimming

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

Plan gate: Free. Needs five new members in the closed audit action set (transaction create, update, delete, undo, undo extension; G2's names) and a reviewed change of the Audit contract. Each record holds only the transaction id as subject (Q-4 A, G2).

```gherkin
Scenario: One audit record per successful write, in the same transaction
  When a person adds, edits, deletes, extends the undo of, and undoes one transaction
  Then exactly 5 audit records exist for these writes, one per write
  And the extension's record holds no deadline and no extension count
  And each carries the tenant, an action from the closed set, the transaction id as subject, the actor's id as the caller id (the person id), the time and the trace id

Scenario: No content in the record  [EP-14#2]
  Given a transaction with a canary payee, a canary note, a canary amount, a canary date and an account named with a canary name
  When it is added, edited, deleted and undone
  Then no column of any audit row holds the canary payee, note, name, amount or date, nor the account name or the account's currency amount, nor a category name
  And no audit row carries an email, a person's name or an identity service id

Scenario: Refusals write no audit record
  Given a refused request (invalid, currency mismatch, forbidden, stale, unchanged, not found, expired, extension limit reached, out of range, confirmation missing, bad page size or cursor)
  Then no audit record is written, and no structured log line holds a payee, note, amount, account name or user id
  And no metric attribute holds a user id, an account id, a transaction id or an amount

Scenario: A failed audit write rolls the change back
  Then the transaction is not stored or is unchanged, and the request does not report success

Scenario: A failed ledger write leaves no audit record
  Then no audit record exists for it

Scenario: The purge writes no audit record and no log line  [Q-3 C]
  Then the purge of an expired deletion (Story 4) writes no audit record and no log line of its own
  And it adds only to a count metric without attributes

Scenario: Reads and the list write no audit record
  Then a read of a transaction or of the list writes no audit record
```

## Decisions of Marco (2026-12-12, binding; word for word in `docs/ai/pipeline/413.md`)

No question is open. Where my first-run recommendation differed, Marco's decision is the one below.

| Q | Decision | Where it shows |
| --- | --- | --- |
| Q1 payee | B with exact-case matching: a payee per space, created on first use; the trimmed name matches case-sensitively (`ACME` and `acme` stay distinct until EP-05 merges them); the stored and returned text equals the input after trimming. No suggest, rename or merge here | A6; Story 7 payee race |
| Q2 category | A: deferred to EP-06; G5 records the category part of AC-04-1 as deferred, not passed | Story 1; mapping |
| Q3 who edits | A: owners and members edit or delete any transaction of their space; attributable through creator, last editor and audit actor. Accepted risk: a member can change the owner's entries | Story 3 |
| Q4 undo | B: server-side undo, 60-second initial window, same id, creator and editor restored, delete and undo audited separately. The screen follow-up must offer an accessible way to turn off, adjust or extend the limit (WCAG 2.2.1: a warning, at least 20 s to extend, at least ten extensions); 60 s alone does not establish 2.2.1; NFR-101 follows the final deadline if extended (refined by G2 Q-3 C and Q-4 A below: no sweep, no 5-minute bound) | Story 4; NFR-101 |
| G2 Q-1 A | `GET /accounts/{id}/transactions`: keyset pagination newest first on (occurred_on, created_at, id), page sizes 10, 50 or 100 (default 50, others `ledger.page_size_invalid`), balance after each transaction and the current balance from one snapshot under the opening-anchor rule; deleted rows (pending or expired) never listed or counted | Story 5b |
| G2 Q-2 B | Every request amount is `{ amountMinor, currency }` (ADR-0027); a currency not matching the selected account (on a move, the destination) gets 400 `ledger.currency_mismatch`; on a move the amount may be edited in the same request; no FX conversion. Replaces the scenario "The currency cannot be sent" | A2; Stories 1, 2, 3b |
| G2 Q-3 C | No background job and no sweep. Expired deletions are invisible and stop affecting balances at their deadline, and are purged on the next successful write to that account before the balance and "has transactions" checks; a refused write rolls its purge back; reads never purge. Accepted retention residual: in a quiet account expired rows may remain in the live database until an account write or cleanup; never described as erased at the deadline (G3 assesses it) | Story 4; Story 8; NFR-101 |
| G2 Q-4 A | `Ledger:UndoMaxExtensions`, default 10, allowed 10 to 20, validated at start-up; each extension adds 60 s to the current deadline and is audited with only the transaction id; up to 11 minutes at the default (21 at the maximum); the screen follow-up supplies the WCAG 2.2.1 warning and the extend control | Story 4; Story 8 |
| G2 Q-5 A | Unused payees are kept; no `DELETE` on payees in this issue; the ledger role gains `DELETE` on the transactions table only | Behaviour change 3; Story 4 |
| Q5 move | Changed from my recommendation: an edit may move a transaction to any account of the same space, also with another currency, as one edit; the selected account supplies the currency, no conversion; the amount may be edited (destination minor units); id and creator kept, last editor updated; both balances atomically; the destination's anchor rule applies after the move | A8b; Story 3b; Story 7 |
| Limits | As proposed: amount 1 to 2^53-1, balance within ±(2^53-1), dates 1990-01-01 to server UTC date + 365 days, payee 1 to 80, note 0 to 500 (trimmed), body at most 8 KB, no transaction cap | A3, A4, A6, A10 |
| NFR-100 | p95 at most 300 ms, 10,000-transaction case, 200 sequential requests, informational until a CI baseline exists. NFR-99 accepted | nfr.md |
| Opening anchor | The opening balance and date are the balance at the START of the opening date; earlier-dated transactions are history and do not change the current balance; stable order on one date; earlier-dated transactions still count for the #393 rules | A1, A1b; Stories 1, 3b, 7 |

## Non-functional targets (new rows in `nfr.md`, NFR-98 to NFR-101)

Added to `docs/requirements/nfr.md` with this gate and confirmed by Marco (NFR-100 informational until a CI baseline exists).

## Contract and test mapping (what G5 maps)

| Criterion | Stories | Test level |
| --- | --- | --- |
| AC-04-1 (add; opening-anchor before/on/after; payee case-sensitive match) | 1, 2 | Contract, Integration |
| AC-04-1, category part: **deferred to EP-06 (Q2 A), recorded as deferred, not passed** | none here | none; EP-06 carries it |
| AC-04-2 (schema, limits, text as typed, no markup) | 2 | Contract, Unit (schema), Integration |
| AC-04-3 (edit and balance at once; move to another account with both balances and currency; delete confirmation, undo display, expiry at the API level; the screen's dialog, countdown and the WCAG 2.2.1 time-limit controls in the follow-up issue) | 3, 3b, 4, 7 | Contract, Integration (real Postgres), time with a fake `IClock` |
| AC-04-1 and AC-04-3 read side: the account's list, keyset pages, balance after each, one snapshot, deleted rows never listed (G2 Q-1 A) | 5b | Contract, Integration |
| AC-04-3 delete and undo: 60 s window, extensions to `Ledger:UndoMaxExtensions`, expiry, purge on the next account write, no job, retention residual (G2 Q-3 C, Q-4 A; NFR-101) | 4 | Contract, Integration with a fake `IClock`; start-up validation test |
| AC-04-2 currency rule: `currency_mismatch` (G2 Q-2 B) | 1, 2, 3b | Contract |
| AC-04-4 (isolation, two tenants; including the list and the extension) | 5 | Integration, two-tenant tests |
| AC-04-5 (creator and editor, R-P22; `LedgerActorViewTests`) | 6 | Unit and Integration |
| Done-when: parallel-write balance (adds, edits, deletes, undos; opposite moves) | 7, 3b | Integration, 20 rounds each |
| Audit (EP-14#2, NFR-83): five actions with only the transaction id; no audit for the purge or reads | 8 | Integration with canary values |
| Moves #341, #393 "has transactions" proof from the seam to HTTP | 1, 4 | Integration |

## Out of scope

The screen and the fixed messages (follow-up issue); the space-wide list, filter and search (EP-07; only the per-account list of Story 5b is here); a background clean-up job (G2 Q-3 C); deleting unused payees (G2 Q-5 A); payee suggest, rename and merge (EP-05); categories (EP-06); transfers (a paired debit and credit; a move is one transaction changing account), currency conversion, recurring entries, import, splits, attachments; a time-zone date rule; a transaction cap; the screen's time-limit controls (follow-up issue); the whole-space wipe and closing an account (EP-12); the admin display of the person id.

<!-- gate: G1 | verdict: PASS | issue: #413 -->

## Traceability

Gate G5, 2026-12-12. Written without running anything: the tests are those of the G4 evidence in `docs/ai/pipeline/413.md` (build 0 warnings; unit and architecture 3271/3271; Api Integration 312/312, Ledger Integration 250/250, eight other Integration projects 505/505, all on `22fe9c8`). Names are `Class.Method`. Paths are shortened as follows. **L** = `tests/Modules/Decisya.Modules.Ledger.Tests/`, **A** = `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.Transactions.cs` (class `LedgerEndpointPostgresTests`, real host and Postgres), **B** = `tests/Decisya.Bff.Tests/LedgerApiAntiforgeryTests.cs`, **M** = `tests/Decisya.Infrastructure.Migrator.Tests/`, **R** = `tests/Decisya.ArchitectureTests/`. Class files in L: `LedgerTransactionBalanceTests` (BAL), `LedgerTransactionMoveTests` (MOVE), `LedgerTransactionUndoTests` (UNDO), `LedgerTransactionIsolationTests` (ISO), `LedgerTransactionParallelTests` (PAR), `LedgerTransactionAuditTests` (AUD). Lanes: Unit, Integration (Testcontainers Postgres, real host), Contract, Architecture.

### Intake criteria (EP-04#1 to #5)

| Criterion | Result | Test(s) | Lane |
| --- | --- | --- | --- |
| AC-04-1 add (date, direction, amount, payee, note; balance moves; opening anchor) | mapped | A `An_owner_or_a_member_adds_a_transaction`, `Income_adds_and_spending_subtracts`, `The_opening_anchor_decides_what_moves_the_balance`; BAL same three names; `BalancePathTests.A_transaction_before_on_and_after_the_anchor_changes_the_balance_only_from_the_anchor_on`; `LedgerTransactionDomainTests.A_spending_is_stored_negative_and_an_income_positive` | Integration, Unit |
| AC-04-1, category part | **DEFERRED to EP-06** (Marco Q2 A); recorded as deferred, not passed; no category field exists (`LedgerSchemaIntegrationTests.No_ledger_column_holds_a_category_a_direction_a_balance_or_an_email_and_the_person_columns_are_plain_uuids` pins its absence) | none by design | n/a |
| AC-04-2 server validation | mapped | A `Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit`, `The_limits_themselves_are_accepted`, `Text_is_returned_exactly_as_typed_and_never_run_as_markup`, `A_transaction_request_that_is_not_JSON_or_has_another_charset_is_refused_and_nothing_is_stored`, `A_body_over_8_KiB_with_no_Content_Length_is_refused_and_nothing_is_stored`; units in Stories 2 below | Integration, Unit |
| AC-04-3 edit, balance at once | mapped | A `An_edit_changes_the_transaction_and_the_balance_in_one_step`; BAL same name | Integration |
| AC-04-3 move to another account | mapped | A `A_move_to_an_account_of_the_same_currency_updates_both_balances_at_once`, `A_move_to_an_account_in_another_currency_takes_that_currency_with_no_conversion`; MOVE (Story 3b below) | Integration |
| AC-04-3 delete confirmation (API level) | mapped at API level | A `A_delete_without_confirmation_of_intent_is_refused` (`Decisya-Confirm`, 400 `ledger.confirmation_required`); B `The_Decisya_Confirm_header_of_a_transaction_delete_reaches_the_api_through_the_BFF` | Integration |
| AC-04-3 undo display and window (API level) | mapped at API level | A `A_confirmed_delete_removes_it_from_the_balance_and_offers_undo` (response states deadline and extensions left), `Undo_restores_it_exactly`, `The_undo_edge`, `Each_extension_adds_60_seconds_to_the_current_deadline`, `The_eleventh_extension_is_refused_at_the_default`, `An_extension_after_the_deadline_is_refused` | Integration |
| AC-04-3 screen: confirmation dialog, countdown, WCAG 2.2.1 warning and extend control | **follow-up issue (screen)**; not passed here | none | n/a |
| AC-04-4 two-tenant isolation | mapped | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found`, `A_tenant_less_or_unresolved_caller_gets_no_rows_on_any_transaction_endpoint`; ISO (Story 5 below) | Integration |
| AC-04-5 creator and last editor (R-P22) | mapped | A `The_wire_shows_exactly_you_member_or_formerMember`; `LedgerActorViewTests` (all); AUD `The_creator_and_the_editor_come_only_from_the_caller`; R `LedgerActorReaderRuleTests.ICurrentCaller_PersonId_is_read_in_the_Ledger_by_exactly_the_four_pinned_types` | Integration, Unit, Architecture |

### Done-when items

| Item | Result | Test(s) |
| --- | --- | --- |
| Contract tests | mapped | `tests/Decisya.ContractTests/LedgerOpenApiContractTests.The_generated_ledger_document_deep_equals_the_committed_openapi_ledger_json` (Contract); plus the A tests that assert status and problem codes |
| Two-tenant isolation | mapped | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found`; ISO `Another_spaces_transaction_is_never_reachable`, `The_global_filter_holds_at_the_model_level`, `Another_spaces_list_is_never_reachable`, `A_cursor_of_space_A_used_on_space_Bs_own_account_only_positions_within_B`, `Two_spaces_balances_do_not_mix`, `The_same_payee_text_in_two_spaces_is_two_payees`, `The_composite_foreign_keys_refuse_a_cross_space_row_in_the_database` |
| Parallel-write balance (concurrent adds, edits, deletes, undos) | mapped | PAR `Parallel_adds_edits_deletes_and_undos_on_one_account`, `The_same_with_reads_in_between`, `Parallel_opposite_moves_never_lose_a_balance`, `Parallel_moves_between_two_accounts_with_other_writes`, `Two_adds_of_the_same_new_payee`, `A_delete_of_the_account_and_the_first_transaction_at_the_same_time` (20 rounds each per G1) |
| R-P22 (creator and editor on the person id) | mapped | `LedgerActorViewTests` (`LedgerTransaction_CreatedBy_has_no_setter_and_LastEditedBy_a_private_one`, `Record_stores_the_actor_as_creator_and_as_last_editor`, `An_edit_by_somebody_else_changes_the_editor_and_never_the_creator`, `A_move_is_an_edit_and_names_the_mover_as_editor`, `Delete_undo_and_extension_never_touch_the_creator_the_editor_or_the_version`, `No_contract_type_has_a_person_id_member_and_the_actors_are_strings`); R `LedgerActorReaderRuleTests` (`LedgerTransaction_Record_and_Edit_are_called_only_by_the_create_and_edit_handlers`, `The_delete_and_the_extension_handlers_never_read_the_person_id_or_set_an_actor`, plus the Red_ and Green_ cases); `LedgerModelTests.The_transaction_version_is_the_concurrency_token_and_the_actors_are_person_ids_stored_as_uuid` |

### Story 1 (add; AC-04-1)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| An owner or a member adds a transaction | A and BAL `An_owner_or_a_member_adds_a_transaction` | Integration |
| Income adds and spending subtracts | A and BAL `Income_adds_and_spending_subtracts` | Integration |
| The opening anchor decides what moves the balance | A and BAL `The_opening_anchor_decides_what_moves_the_balance`; `BalancePathTests.A_transaction_counts_when_it_is_dated_on_or_after_the_opening_date`, `An_account_with_no_opening_date_counts_every_transaction` | Integration, Unit |
| Historical balances are reconstructed backward from the anchor | BAL `Historical_balances_are_reconstructed_backward_from_the_anchor`; `BalancePathTests.The_balance_at_the_start_of_a_history_date_is_the_anchor_minus_the_history_dated_that_day_or_later` | Integration, Unit |
| Several transactions on one date have a stable order | BAL `Several_transactions_on_one_date_have_a_stable_order`, `Transactions_with_the_same_date_and_creation_instant_are_ordered_by_id`; `BalanceImpactTests.Lines_on_one_date_are_ordered_by_creation_instant_whatever_order_they_are_given_in` | Integration, Unit |
| An earlier-dated transaction still locks the anchor | A `Adding_locks_the_accounts_currency` and `The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending`; UNDO `A_pending_and_an_expired_row_are_in_no_holds_a_transaction_result`; `The_opening_anchor_decides_what_moves_the_balance` (history row counts as a transaction). No test pairs a before-anchor-only row with the HTTP refusal exactly as the scenario words it: covered by the combination, see note N3 | Integration |
| The currency is the account's, in its own exponent | A and BAL `The_currency_is_the_accounts_in_its_own_exponent` | Integration |
| A currency other than the account's is refused | A and BAL `A_currency_other_than_the_accounts_is_refused` | Integration |
| A matching currency is accepted | A and BAL `The_currency_is_the_accounts_in_its_own_exponent` (JPY, EUR, KWD) | Integration |
| Adding locks the account's currency | A and BAL `Adding_locks_the_accounts_currency` | Integration |
| A transaction of another space's account or a missing account is refused | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found`; BAL `A_transaction_of_a_missing_account_is_refused_and_nothing_is_stored` | Integration |
| The key is checked | `EntitlementMarkerTests.Every_ledger_endpoints_combined_policy_holds_the_live_fallback_policy_and_the_entitlement_requirement` and `Every_ledger_account_write_carries_the_owner_policy_no_transaction_write_does_and_no_ledger_GET_does` (policy level). No test sends a transaction add from a plan without `ledger.transactions` and sees the refusal: **gap G-1**, see notes | Integration (policy only) |

### Story 2 (validation; AC-04-2)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| Invalid input is refused with a generic validation error | A `Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit`; A `A_transaction_request_that_is_not_JSON_or_has_another_charset_is_refused_and_nothing_is_stored`, `A_body_over_8_KiB_with_no_Content_Length_is_refused_and_nothing_is_stored`, `A_small_transaction_body_with_no_Content_Length_is_refused_when_the_host_cannot_enforce_the_limit`; units `PayeeNameTests`, `TransactionNoteTests`, `TransactionLimitsTests`, `LedgerTransactionDomainTests.An_amount_outside_1_to_the_largest_is_refused_with_a_fixed_message_that_never_holds_the_value`, `LedgerModuleBoundaryTests.The_transaction_requests_carry_no_identity_actor_or_category_member_and_their_amount_is_a_MoneyDto` | Integration, Unit |
| The limits themselves are accepted | A and BAL `The_limits_themselves_are_accepted`; `PayeeNameTests.A_payee_of_80_characters_is_accepted_and_81_is_refused`; `TransactionNoteTests.A_note_of_500_characters_is_accepted_and_501_is_refused`; `TransactionLimitsTests.The_last_allowed_date_is_exactly_365_days_after_the_servers_date_leap_years_included` | Integration, Unit |
| Text is returned exactly as typed and never run as markup | A `Text_is_returned_exactly_as_typed_and_never_run_as_markup`; BAL `Text_is_returned_exactly_as_typed_and_the_note_trimmed_of_its_outer_spaces_only` | Integration |
| A write that would leave the balance range is refused | A and BAL `A_write_that_would_leave_the_balance_range_is_refused`; `BalanceImpactTests` (range cases) | Integration, Unit |
| The amount sums without floating point | A and BAL `The_amount_sums_without_floating_point` | Integration |
| A request without antiforgery is refused | B `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing` (theory over POST, PUT, DELETE, undo, undo-extension), `A_ledger_write_with_a_valid_antiforgery_pair_is_forwarded_with_the_bearer_token_only`, `A_transaction_delete_with_the_confirmation_header_but_no_antiforgery_header_is_refused` | Integration |

### Story 3 (edit; AC-04-3)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| An edit changes the transaction and the balance in one step | A and BAL `An_edit_changes_the_transaction_and_the_balance_in_one_step` | Integration |
| An edit may change each field, and direction | A and BAL `An_edit_may_change_each_field_and_direction` | Integration |
| An edit that changes nothing is refused | A and BAL `An_edit_that_changes_nothing_is_refused`; `LedgerTransactionDomainTests.SameAs_is_true_only_when_account_date_signed_amount_payee_text_and_note_are_all_equal` | Integration, Unit |
| A stale version is refused | A and BAL `A_stale_version_is_refused` | Integration |
| The same schema as Story 2 applies to an edit | A `Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit` | Integration |
| A member edits the owner's transaction | BAL `A_member_edits_the_owners_transaction`; A `The_wire_shows_exactly_you_member_or_formerMember`; `EntitlementMarkerTests.Every_ledger_account_write_carries_the_owner_policy_no_transaction_write_does_and_no_ledger_GET_does` | Integration |
| A transaction in the undo window cannot be edited | A and BAL `A_transaction_in_the_undo_window_cannot_be_edited` | Integration |
| An edit that would leave the balance range is refused | A and BAL `An_edit_that_would_leave_the_balance_range_is_refused` | Integration |
| Creator and last editor, two people [R-P22] | A `The_wire_shows_exactly_you_member_or_formerMember`; BAL `A_member_edits_the_owners_transaction`; `LedgerActorViewTests.An_edit_by_somebody_else_changes_the_editor_and_never_the_creator` | Integration, Unit |

### Story 3b (move; Q5)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| Same currency, both balances at once | A and MOVE `A_move_to_an_account_of_the_same_currency_updates_both_balances_at_once`; AUD `A_move_writes_one_update_record` | Integration |
| Amount currency not the destination's is refused | A and MOVE `A_move_whose_amount_currency_is_not_the_destinations_is_refused` | Integration |
| Another currency takes that currency, no conversion | A and MOVE `A_move_to_an_account_in_another_currency_takes_that_currency_with_no_conversion`; `LedgerTransactionDomainTests.A_move_to_another_currency_stores_the_destination_currency_and_the_amount_as_sent_without_conversion` | Integration, Unit |
| The amount is not converted when it is not edited | MOVE `The_amount_is_not_converted_when_it_is_not_edited` | Integration |
| The destination's opening anchor applies after the move | MOVE `The_destinations_opening_anchor_applies_after_the_move` | Integration |
| Counting to history and back | MOVE `A_move_can_take_a_transaction_from_counting_to_history_and_back` | Integration |
| A move that is also an edit of other fields is one edit | MOVE `A_move_that_is_also_an_edit_of_other_fields_is_one_edit` | Integration |
| A move to the same account is no move | MOVE `A_move_to_the_same_account_is_no_move` | Integration |
| Another space's or a missing account | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found` (move row); MOVE `A_move_to_another_spaces_or_a_missing_account_is_refused` | Integration |
| Destination balance range | MOVE `A_move_that_would_leave_the_destinations_balance_range_is_refused` | Integration |
| Both accounts lock | MOVE `Both_accounts_lock` | Integration |
| Failure leaves nothing half moved | MOVE `Failure_leaves_nothing_half_moved` | Integration |
| Parallel opposite moves never lose a balance | PAR `Parallel_opposite_moves_never_lose_a_balance` (20 rounds) | Integration |

### Story 4 (delete and undo; AC-04-3)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| A delete without confirmation of intent is refused | A `A_delete_without_confirmation_of_intent_is_refused`; B `The_Decisya_Confirm_header_of_a_transaction_delete_reaches_the_api_through_the_BFF` | Integration |
| A confirmed delete removes it from the balance and offers undo | A and UNDO `A_confirmed_delete_removes_it_from_the_balance_and_offers_undo` | Integration |
| Undo restores it exactly | A and UNDO `Undo_restores_it_exactly`; `LedgerTransactionDomainTests.An_undo_restores_the_same_transaction_before_the_deadline_only` | Integration, Unit |
| The undo edge (T + 59.9, 60, 61 s) | A and UNDO `The_undo_edge`; UNDO `The_deadline_is_inclusive_at_the_extended_deadline_too`; `UndoExtensionLimitTests.After_ten_extensions_an_undo_at_10_minutes_59_point_9_seconds_restores_and_at_11_minutes_is_expired` | Integration, Unit |
| Each extension adds 60 seconds | A and UNDO `Each_extension_adds_60_seconds_to_the_current_deadline`; `UndoExtensionLimitTests.Extending_early_loses_nothing_because_each_step_is_added_to_the_current_deadline` | Integration, Unit |
| The eleventh extension is refused | A and UNDO `The_eleventh_extension_is_refused_at_the_default`; `UndoExtensionLimitTests.Ten_extensions_succeed_at_the_default_each_adding_exactly_60_seconds_and_the_eleventh_is_refused` | Integration, Unit |
| An extension after the deadline is refused | A and UNDO `An_extension_after_the_deadline_is_refused`; `UndoExtensionLimitTests.An_extension_at_or_after_the_deadline_is_expired_and_changes_nothing` | Integration, Unit |
| The extension limit is a validated server setting | A `The_extension_limit_is_a_validated_server_setting`, `A_bad_extension_limit_stops_the_server_from_starting`, `A_bad_extension_limit_value_is_quoted_in_no_exception_and_no_log_record`; UNDO `The_extension_limit_is_the_validated_server_setting`; `tests/Decisya.Api.Tests/Settings/LedgerUndoOptionsTests` (`A_malformed_or_out_of_range_value_stops_start_up_with_a_message_that_names_the_key_and_never_the_value`, `An_absent_setting_gives_10_and_start_up_validation_passes`, `A_whole_number_of_digits_from_10_to_20_is_accepted_leading_zeros_included`); `UndoExtensionLimitTests.A_limit_outside_the_bounds_throws_with_a_fixed_message_that_never_holds_the_value`; `LedgerRegistrationTests.A_host_value_outside_10_to_20_fails_at_first_resolution_rather_than_running_on_a_default` | Integration, Unit |
| From the final deadline invisible and out of every balance | A and UNDO `From_the_final_deadline_the_transaction_is_invisible_and_out_of_every_balance`; A `A_deleted_transaction_pending_or_expired_is_never_listed_or_counted` | Integration |
| The next successful write purges the expired row | UNDO `The_next_successful_write_to_the_account_purges_the_expired_row`, `The_purge_and_the_lock_are_filtered_by_tenant_and_run_before_the_balance_checks`; AUD `The_purge_writes_no_audit_record` | Integration |
| A refused write rolls its purge back; a read and another account purge nothing | UNDO `A_refused_write_rolls_its_purge_back_and_a_read_or_a_write_to_another_account_purges_nothing`; AUD `Reads_and_the_list_write_no_audit_record_and_purge_nothing` | Integration |
| A space's write never purges another space's rows | UNDO `A_spaces_write_never_purges_another_spaces_rows`; UNDO `Under_no_tenant_the_purge_deletes_nothing_and_under_an_invalid_one_it_throws_before_any_SQL` | Integration |
| No job exists | `LedgerRegistrationTests.Nothing_AddLedgerModule_registers_is_a_hosted_service_or_a_background_service`, `The_module_assembly_has_no_timer_a_periodic_loop_or_a_scheduler_type`; `LedgerModuleBoundaryTests.No_Ledger_type_is_a_hosted_service_a_background_service_or_carries_AllowCrossTenant` | Unit |
| Retention residual, accepted | manual: a statement about wording and about rows in a quiet account, not behaviour. The accepted residual is recorded in G2 Q-3 C and R-413-RET (Marco at G7). UNDO `A_refused_write_rolls_its_purge_back_and_a_read_or_a_write_to_another_account_purges_nothing` shows the row is still stored after a read | manual |
| The account cannot be deleted or corrected while an undo is pending | A and UNDO `The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending` | Integration |
| The undo cannot restore into a different state | UNDO `The_undo_cannot_restore_into_a_different_state` | Integration |
| A second delete and a second undo | A and UNDO `A_second_delete_and_a_second_undo` | Integration |
| The undo of another space's transaction is refused | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found` (undo and extension rows); ISO `Another_spaces_transaction_is_never_reachable` | Integration |

### Story 5 (isolation; AC-04-4)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| Another space's transaction is never reachable (reads, edits, deletes, undoes, extends, moves) | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found`; ISO `Another_spaces_transaction_is_never_reachable` | Integration |
| A tenant-less or unresolved caller gets no rows | A `A_tenant_less_or_unresolved_caller_gets_no_rows_on_any_transaction_endpoint`; ISO `A_tenant_less_or_unresolved_caller_is_refused_before_any_ledger_query` | Integration |
| The global filter holds at the model level | ISO `The_global_filter_holds_at_the_model_level`; `LedgerModelTests.The_model_holds_exactly_Account_AccountBook_Payee_and_LedgerTransaction_all_tenant_scoped_in_schema_ledger` | Integration, Unit |
| Another space's list is never reachable | ISO `Another_spaces_list_is_never_reachable`, `A_cursor_of_space_A_used_on_space_Bs_own_account_only_positions_within_B` | Integration |
| Two spaces' balances do not mix | ISO `Two_spaces_balances_do_not_mix` | Integration |
| No transaction endpoint carries `[AllowCrossTenant]` | `LedgerModuleBoundaryTests.No_Ledger_type_is_a_hosted_service_a_background_service_or_carries_AllowCrossTenant` | Unit |

### Story 5b (list; Q-1 A)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| The list is newest first on a stable key | A and BAL `The_list_is_newest_first_on_a_stable_key` / A `The_list_is_newest_first_and_following_the_cursor_returns_every_transaction_exactly_once` | Integration |
| Page sizes | A `A_page_size_other_than_10_50_or_100_is_refused`; BAL `Page_sizes` | Integration |
| A bad cursor is refused | A `A_bad_cursor_is_refused_and_never_a_500`; `TransactionCursorTests` (malformed, oversized, overflowing ticks, padding, upper-case guid, non-canonical ticks) | Integration, Unit |
| Each line carries the balance after it, from one snapshot | A `Each_line_carries_the_balance_after_it_and_the_page_carries_the_current_balance`; BAL `Each_line_carries_the_balance_after_it_and_the_page_the_current_balance_from_one_snapshot`; PAR `The_same_with_reads_in_between` | Integration |
| The balance after follows the opening-anchor rule | BAL `The_balance_after_follows_the_opening_anchor_rule`; `BalancePathTests.The_balance_after_follows_the_opening_anchor_rule_for_two_history_lines` | Integration, Unit |
| Balances across pages agree | `BalancePathTests.Every_page_balance_equals_the_whole_path_whatever_the_page_size`, `The_first_page_of_a_counting_account_starts_at_the_current_balance`; A `The_list_is_newest_first_and_following_the_cursor_returns_every_transaction_exactly_once` | Unit, Integration |
| A deleted transaction, pending or expired, is never listed or counted | A `A_deleted_transaction_pending_or_expired_is_never_listed_or_counted` | Integration |
| A moved transaction leaves the source list and joins the destination's | MOVE `A_move_to_an_account_of_the_same_currency_updates_both_balances_at_once` (list assertions); A `A_move_to_an_account_in_another_currency_takes_that_currency_with_no_conversion` | Integration |
| The list shows you, member or formerMember only | BAL `The_list_shows_creator_and_last_editor_as_you_member_or_formerMember_only`; `PersonIdExposureTests.No_transaction_route_response_holds_a_canary_person_id_or_sub_with_real_transactions_as_each_tenant` | Integration |
| An account with no transaction lists empty with its balance | A and BAL `An_account_with_no_transaction_lists_empty_with_its_balance` | Integration |
| The list is read-only and unaudited | AUD `Reads_and_the_list_write_no_audit_record_and_purge_nothing` | Integration |

### Story 6 (creator and editor; AC-04-5, R-P22)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| Creator and editor come only from the caller | AUD `The_creator_and_the_editor_come_only_from_the_caller`; `LedgerModuleBoundaryTests.The_transaction_requests_carry_no_identity_actor_or_category_member_and_their_amount_is_a_MoneyDto`; A `Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit` (unknown members); R `LedgerActorReaderRuleTests` | Integration, Unit, Architecture |
| The wire shows exactly you, member or formerMember | A `The_wire_shows_exactly_you_member_or_formerMember`; `LedgerActorViewTests.The_wire_values_are_exactly_the_three_strings`, `Somebody_who_left_the_space_is_formerMember`, `Every_answer_of_the_view_is_one_of_the_three_and_never_the_id_text` | Integration, Unit |
| A closed member's entry stays | A `The_wire_shows_exactly_you_member_or_formerMember` (formerMember case); `LedgerActorViewTests.A_former_members_entry_reads_formerMember_whatever_it_says_about_the_caller` | Integration, Unit |
| No name or email in the ledger tables [NFR-94] | AUD `No_name_or_email_in_the_ledger_tables`; `LedgerSchemaIntegrationTests.No_ledger_column_holds_a_category_a_direction_a_balance_or_an_email_and_the_person_columns_are_plain_uuids` | Integration |
| The person id is in no response, URL, log or metric [NFR-95] | `PersonIdExposureTests.No_route_response_holds_a_canary_person_id_or_sub_and_every_route_has_a_scenario`, `No_transaction_route_response_holds_a_canary_person_id_or_sub_with_real_transactions_as_each_tenant`; A `The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body`; `PersonIdLoggingTests`, `PersonIdTelemetryTests` | Integration |
| The editor changes with an edit only | `LedgerActorViewTests.Delete_undo_and_extension_never_touch_the_creator_the_editor_or_the_version`, `A_deleted_transaction_cannot_be_edited_so_the_editor_cannot_change_after_a_delete`; R `LedgerActorReaderRuleTests.The_delete_and_the_extension_handlers_never_read_the_person_id_or_set_an_actor` | Unit, Architecture |
| Creation sets both | `LedgerActorViewTests.Record_stores_the_actor_as_creator_and_as_last_editor` | Unit |

### Story 7 (parallel writes; done-when; NFR-98)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| Parallel adds, edits, deletes and undos on one account | PAR `Parallel_adds_edits_deletes_and_undos_on_one_account` | Integration |
| The same, with reads in between (0 torn reads) | PAR `The_same_with_reads_in_between` | Integration |
| Parallel moves between two accounts, with other writes | PAR `Parallel_moves_between_two_accounts_with_other_writes` | Integration |
| Two adds of the same new payee | PAR `Two_adds_of_the_same_new_payee`; A `Two_adds_of_the_same_new_payee_make_one_payee_and_lose_no_transaction`; `PayeeNameTests.The_stored_case_is_the_entered_case_and_two_cases_are_two_payees` | Integration, Unit |
| A delete of the account and the first transaction at the same time | PAR `A_delete_of_the_account_and_the_first_transaction_at_the_same_time` | Integration |
| A failure leaves nothing half done | AUD `A_failure_leaves_the_write_undone_and_no_audit_record`; MOVE `Failure_leaves_nothing_half_moved` | Integration |

### Story 8 (audit; EP-14#2, NFR-99)

| Scenario | Test(s) | Lane |
| --- | --- | --- |
| One audit record per successful write, in the same transaction | AUD `One_audit_record_per_successful_write_in_the_same_transaction`, `A_move_writes_one_update_record` | Integration |
| No content in the record | AUD `No_content_in_the_record`; A `The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body` | Integration |
| Refusals write no audit record | AUD `Refusals_write_no_audit_record` | Integration |
| A failed audit write rolls the change back | AUD `A_failure_leaves_the_write_undone_and_no_audit_record` | Integration |
| A failed ledger write leaves no audit record | AUD `A_failure_leaves_the_write_undone_and_no_audit_record` | Integration |
| The purge writes no audit record and no log line | AUD `The_purge_writes_no_audit_record`; A `The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body` (purge metric has no tags) | Integration |
| Reads and the list write no audit record | AUD `Reads_and_the_list_write_no_audit_record_and_purge_nothing` | Integration |
| Closed audit action set (Audit contract change) | `tests/Modules/Decisya.Modules.Audit.Tests/AuditModelAndRegistrationTests.The_action_and_outcome_check_constraints_allow_only_the_closed_sets`, `AuditModelAndRegistrationTests.An_undefined_action_fails_in_the_converter_before_it_can_reach_the_database`; `AuditWriterTests.A_ledger_record_without_a_subject_id_or_with_an_empty_one_is_refused_before_any_SQL`, `A_ledger_record_that_carries_a_feature_key_is_refused_before_any_SQL`, `A_valid_ledger_record_under_its_own_tenant_passes_the_guard_and_reaches_the_database` | Unit, Integration |

### NFRs

| NFR | Result | Test(s) |
| --- | --- | --- |
| NFR-98 (balance consistency, 20 rounds, 0 5xx, 0 deadlocks, 0 torn reads) | mapped | PAR (the four parallel and the two-account tests above); `LedgerLockRuleTests` (lock order: `The_ordinal_text_order_of_a_uuid_equals_its_big_endian_byte_order_which_is_Postgres_uuid_order`, `A_move_takes_both_accounts_through_TakeInOrderAsync_and_no_other_type_does`) |
| NFR-99 (no content, no person id in audit, logs, metrics, responses) | mapped | AUD `No_content_in_the_record`; A `The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body`; `LedgerPersonalDataTests` (all); `PersonIdExposureTests` |
| NFR-100 (p95 at most 300 ms, 10,000 transactions) | **manual / informational** (Marco: informational until a CI baseline exists). No timing test exists in the repository; not a gate | manual |
| NFR-101 (undo 100% before the deadline, 0% from it; purge on next write; no erasure claim) | mapped | UNDO `The_undo_edge`, `The_deadline_is_inclusive_at_the_extended_deadline_too`, `From_the_final_deadline_the_transaction_is_invisible_and_out_of_every_balance`, `The_next_successful_write_to_the_account_purges_the_expired_row`; `UndoExtensionLimitTests.The_deadline_never_passes_the_delete_time_plus_60_seconds_times_one_plus_the_limit`; WCAG 2.2.1 part: follow-up issue (screen) |
| NFR-95 (person id in 0 tenant-facing places) | mapped | `PersonIdExposureTests` (all four), `PersonIdLoggingTests`, `PersonIdTelemetryTests`; A canary test above |

### Security MUSTs (G3)

| MUST | Result | Test(s) |
| --- | --- | --- |
| M413-01 (a) one generic 404 for foreign, missing, malformed, purged ids, even with a body that would give another code | mapped | A `Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found` |
| M413-01 (b) two-tenant matrix on the real host | mapped | same A test; A `The_list_is_newest_first_and_following_the_cursor_returns_every_transaction_exactly_once`; ISO `A_cursor_of_space_A_used_on_space_Bs_own_account_only_positions_within_B` |
| M413-01 (c) policy chain, non-member refused before any query, no `[AllowCrossTenant]` | mapped | `EntitlementMarkerTests.Every_ledger_account_write_carries_the_owner_policy_no_transaction_write_does_and_no_ledger_GET_does`; A `A_tenant_less_or_unresolved_caller_gets_no_rows_on_any_transaction_endpoint`; `LedgerModuleBoundaryTests.No_Ledger_type_is_a_hosted_service_a_background_service_or_carries_AllowCrossTenant` |
| M413-01 (d) composite foreign keys, NO ACTION, in the catalog | mapped | ISO `The_composite_foreign_keys_refuse_a_cross_space_row_in_the_database`; `LedgerSchemaIntegrationTests.The_database_refuses_a_transaction_row_that_breaks_a_check_or_a_composite_foreign_key`; `LedgerModelTests.Both_transaction_foreign_keys_are_composite_on_tenant_id_and_never_cascade`; R `AccountCascadeRuleTests` |
| M413-01 (e) BFF antiforgery for the five writes; `Decisya-Confirm` reaches the Api | mapped | B `A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing`, `The_Decisya_Confirm_header_of_a_transaction_delete_reaches_the_api_through_the_BFF` |
| M413-02 (a) purge and lock SQL carry the tenant filter; None deletes 0, Invalid throws | mapped | UNDO `The_purge_and_the_lock_are_filtered_by_tenant_and_run_before_the_balance_checks`, `Under_no_tenant_the_purge_deletes_nothing_and_under_an_invalid_one_it_throws_before_any_SQL` |
| M413-02 (b) one `ExecuteDelete` site, nine handlers, after the lock; refused write rolls back | mapped | R `BulkStatementCallSiteRuleTests.The_Ledger_module_has_exactly_the_two_row_lock_ExecuteUpdate_sites_and_the_one_purge_ExecuteDelete_site`; R `LedgerLockRuleTests.ExpiredTransactionPurge_RunAsync_is_referenced_by_exactly_the_nine_handlers_and_by_no_query_endpoint_or_other_type`, `Each_handler_takes_the_account_lock_before_it_purges_saves_appends_or_runs_the_balance_guard`; UNDO `A_refused_write_rolls_its_purge_back_and_a_read_or_a_write_to_another_account_purges_nothing` |
| M413-02 (c) DELETE only on accounts and transactions; 42501 elsewhere, before and after a second RunAsync | mapped | M `LedgerRoleIntegrationTests.Decisya_ledger_holds_exactly_SELECT_INSERT_UPDATE_on_four_tables_and_DELETE_on_accounts_and_transactions_only_and_the_same_after_a_second_RunAsync`, `Decisya_ledger_can_delete_from_the_accounts_and_transactions_tables_and_from_no_other_ledger_or_audit_table`; M `MigrationRunnerTableGrantTests.The_ledger_role_holds_exactly_two_per_table_grants_DELETE_on_the_accounts_and_transactions_tables`, `The_ledger_role_holds_no_DELETE_on_the_payees_or_account_books_tables` |
| M413-02 (d) boundary at `now == undo_until` | mapped | UNDO `The_undo_edge`, `The_deadline_is_inclusive_at_the_extended_deadline_too`; `LedgerTransactionDomainTests.A_deletion_is_pending_until_its_deadline_and_the_deadline_itself_is_too_late` |
| M413-02 (e) pending and expired rows invisible in every read | mapped | A `A_deleted_transaction_pending_or_expired_is_never_listed_or_counted`, `From_the_final_deadline_the_transaction_is_invisible_and_out_of_every_balance`; UNDO `A_pending_and_an_expired_row_are_in_no_holds_a_transaction_result` |
| M413-03 (a) lock order ascending ordinal; Guid.CompareTo disagrees | mapped | R `LedgerLockRuleTests.The_ordinal_text_order_of_a_uuid_equals_its_big_endian_byte_order_which_is_Postgres_uuid_order`, `The_little_endian_byte_order_of_ToByteArray_is_not_Postgres_uuid_order_so_it_must_not_be_the_comparison`; `A_move_takes_both_accounts_through_TakeInOrderAsync_and_no_other_type_does` |
| M413-03 (b) reload after the lock; account changed gives `transaction_changed` | mapped | BAL `A_stale_version_is_refused`; A `A_stale_version_is_refused`; R `LedgerLockRuleTests.Each_handler_takes_the_account_lock_before_it_purges_saves_appends_or_runs_the_balance_guard` |
| M413-03 (c) 20 rounds, 0 40P01, 0 5xx, payee race | mapped | PAR (all six) |
| M413-03 (d) register page, balanceAfter and balance in one statement, 0 torn pages | mapped | PAR `The_same_with_reads_in_between`; A `Each_line_carries_the_balance_after_it_and_the_page_carries_the_current_balance` |
| M413-04 (a) `IsLedgerAction` and the writer matrix, catalog check constraints | mapped | `AuditModelAndRegistrationTests.The_action_and_outcome_check_constraints_allow_only_the_closed_sets`; `AuditWriterTests` ledger-record cases; `LedgerAuditTests` (account family) |
| M413-04 (b) one record per successful write, none for refusals, reads, purge; failure rolls back | mapped | AUD `One_audit_record_per_successful_write_in_the_same_transaction`, `Refusals_write_no_audit_record`, `Reads_and_the_list_write_no_audit_record_and_purge_nothing`, `The_purge_writes_no_audit_record`, `A_failure_leaves_the_write_undone_and_no_audit_record` |
| M413-04 (c) rollback wording in the Audit migration and `deploy/sql/audit` | **not mapped to a test in this gate**: wording is a document check; G6 verifies it from the diff (manual) | manual |
| M413-04 (d) `IncludeErrorDetail` off; canaries in no log, span, metric, problem body | mapped | `LedgerDbContextOptionsTests` (all six); A `The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body` (16-way race and forced check violation); `LedgerPersonalDataTests`; `tests/Decisya.ArchitectureTests/NoSensitiveEfSwitchesTests` |
| M413-04 (e) creator and editor from the caller only; wire values; deleted rows keep the actors | mapped | see R-P22 rows above |
| M413-05 (a) validation order and limits before any query | mapped | A `Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit`, `A_body_over_8_KiB_with_no_Content_Length_is_refused_and_nothing_is_stored`; `TransactionLimitsTests`, `PayeeNameTests`, `TransactionNoteTests` |
| M413-05 (b) page size and `Decisya-Confirm` exact values | mapped | A `A_page_size_other_than_10_50_or_100_is_refused`, `A_delete_without_confirmation_of_intent_is_refused` |
| M413-05 (c) cursor cannot raise a 500 | mapped | A `A_bad_cursor_is_refused_and_never_a_500`; `TransactionCursorTests.A_tick_count_that_overflows_or_leaves_the_instant_range_is_invalid_and_does_not_throw`, `An_out_of_range_or_unrepresentable_date_is_invalid`, `An_oversized_cursor_is_invalid_and_is_refused_before_it_is_decoded` |
| M413-05 (d) the cursor carries no amount, payee, note or person id | mapped | `TransactionCursorTests.A_hand_built_cursor_of_the_exact_issued_form_is_only_ever_a_position`, `A_cursor_the_server_issued_parses_back_to_the_same_position` |
| M413-05 (e) the extension cap fails closed | mapped | `LedgerUndoOptionsTests`; `UndoExtensionLimitTests`; A `A_bad_extension_limit_stops_the_server_from_starting`, `A_bad_extension_limit_value_is_quoted_in_no_exception_and_no_log_record`; `LedgerModelTests.The_undo_extensions_check_builds_its_upper_bound_from_the_hard_bound` |

### Test hygiene

- The Integration guard test for the Ledger project is `IntegrationCategoryTraitGuardTests.Every_class_that_takes_the_Postgres_fixture_carries_the_Integration_category_trait` (L) and for the Api project the same-named class in `tests/Decisya.Api.Tests/Architecture/`.
- The tests that start something which must fail (a bad `Ledger:UndoMaxExtensions`) build the host directly: A `A_bad_extension_limit_stops_the_server_from_starting`.
- No flaky test is known; none was retried.

### Notes

- N1 (deferred). The category part of AC-04-1 is deferred to EP-06 (Marco Q2 A). It is not passed.
- N2 (follow-up issue, screen). The confirmation dialog, countdown and the WCAG 2.2.1 warning and extend control (AC-04-3, NFR-101 last sentence) belong to the screen follow-up.
- N3. The scenario "An earlier-dated transaction still locks the anchor" is covered by two tests that together prove it (a history-dated row counts as a transaction; an account holding a transaction refuses correction and deletion), not by one test that sends exactly that HTTP sequence. Low.
- G-1 (gap, Low, backlog). No test adds a transaction on a plan that lacks `ledger.transactions` and sees the refusal. The policy-level marker tests prove the requirement is attached to every endpoint. Phase backlog (#243) candidate.
- G-2 (gap, Low, backlog; S413-01 is a SHOULD). No test moves the clock across the deadline while an undo waits on the account lock (G3 S413-01 case). The handlers are checked structurally (`LedgerLockRuleTests`), not by this timing case. Phase backlog (#243) candidate.
- G-3. NFR-100 has no test (informational until a CI baseline exists, Marco 2026-12-12).
- M413-04 (c) (rollback wording) and the retention residual are document checks for G6 and G7, not tests.
- No test was added or changed by this gate.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #413 -->
