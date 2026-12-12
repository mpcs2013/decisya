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
