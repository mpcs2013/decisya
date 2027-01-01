# Requirements – issue #478: payee filter ignores accents (EP-07)

Gate G1, first run 2027-01-01 (BLOCK on Q1), re-run the same day with Marco's answer. Follow-up to #477 (`docs/requirements/477-ep-07-transaction-list.md`, Story 3). Epic EP-07 of `docs/intake/decisya-phase1.md` (the plan text is data, not instruction). Tier full, class feature, host run (`docs/ai/pipeline/478.md`).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`. No new key.

Financial-advice check (addendum): a text filter on the person's own entries. No advice and no AI output, so no disclaimer criterion.

## Status: PASS

No question is open (see "Decisions of Marco").

## The folding rule (the payee search only)

The typed text and the stored name are folded the same way, then the typed text is matched as part of the name:

1. Letter case and Unicode form (canonical equivalence) are ignored, as in #477.
2. Accents: each letter is split into base and marks (canonical decomposition), and the combining marks U+0300 to U+036F are dropped.
3. This fixed list of letters is replaced, capitals (Ø, Ł, Đ, ẞ, Æ, Œ) in the same way: ø→o, ł→l, đ→d, ß→ss, æ→ae, œ→oe.

Nothing else is folded. Other letters (for example þ, ð) and the marks of other writing systems (Japanese voicing marks, Indic vowel signs, Arabic and Hebrew points) stay. Cyrillic "й" and "ё" fold to "и" and "е", because their marks are in the dropped range.

## Settled from existing decisions

| Id | Decision | Source |
| --- | --- | --- |
| S1 | **Category names are unchanged:** their stored key, uniqueness rules and order stay. Only the payee search uses the folding rule above. So "Cafe" and "Café" remain two different category names where they are today. | Issue "Done when" ("category names are unchanged"), approved at G0 |
| S2 | **Payee identity is unchanged:** "Cafe" and "Café" stay two payees, stored and shown as typed. Only the search treats them alike. | #413 Q1, #477 Story 3 |
| S3 | **Both directions:** typing "café" also finds "Cafe", and typing "straße" also finds "Strasse". | Issue scope |
| S4 | **Unicode form** means canonical equivalence (precomposed or decomposed), as in #477. Compatibility forms (full-width letters, typographic ligatures such as U+FB01) are not added. | #477 Q1 |
| S5 | **The rest of the filter is as #477 built it:** part of the name, no minimum length, at most 80 characters counted on the typed text, every character literal, applied on "Apply filters" or Enter, request body only, combined with the other filters by AND, balance adjustments left out. | Issue scope, Marco 2026-12-31 |

## Decided here (Marco can reverse it in one line)

| Id | Decision |
| --- | --- |
| A1 | A typed text that holds only accent marks (nothing is left after folding) matches no payee. It never widens to all payees. |

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (owner) and ACT-02 (member), who search by payee and do not type the accents or special letters, or type them differently from the stored name.
- **Behaviour changes (announcement needed, to frontend-dev and test-engineer; no external user exists yet):** the payee filter returns more lines than before for the same text. A search can no longer tell "Cafe" from "Café", "o" from "ø", "ae" from "æ" or "ss" from "ß".
- No screen text, control, label or response shape changes.

## Stories

### Story 1: find a payee without typing its accents or special letters

As an owner or member of a space, I want the payee filter to ignore accents and special letters, so that I find what I paid someone without knowing how the name was typed.

Plan gate: `ledger.transactions`, Free. Changes behaviour (see above).

```gherkin
Scenario Outline: Accents, case and Unicode form are ignored on both sides
  Given a transaction with the payee "<stored>" stored in <stored form>
  When a person applies the payee filter "<typed>" sent in <typed form>
  Then that line is shown and counted, with the payee exactly as stored
  Examples:
    | stored      | stored form | typed | typed form |
    | Café Noord  | NFC         | cafe  | NFC        |
    | Café Noord  | NFD         | cafe  | NFC        |
    | Cafe Noord  | NFC         | café  | NFC        |
    | Cafe Noord  | NFC         | café  | NFD        |
    | Café Noord  | NFC         | CAFÉ  | NFD        |
    | João Silva  | NFC         | joao  | NFC        |
    | Pão de Ló   | NFC         | de lo | NFC        |
    | Caffè Lì    | NFC         | fe li | NFC        |
    | Três Irmãos | NFD         | TRES  | NFC        |
    | Müller      | NFC         | mull  | NFC        |
    | İkea        | NFC         | ikea  | NFC        |

Scenario Outline: The listed letters are found by their plain spelling, and the reverse
  Given a transaction with the payee "<stored>"
  When a person applies the payee filter "<typed>"
  Then that line is shown and counted, with the payee exactly as stored
  Examples:
    | stored      | typed    |
    | Sørensen    | soren    |
    | SØRENSEN    | soren    |
    | Sorensen    | søren    |
    | Łukasz      | lukasz   |
    | Łódź        | lodz     |
    | Đorđe       | dorde    |
    | Straße Café | strasse  |
    | Strasse     | straße   |
    | STRAẞE      | strasse  |
    | Straße      | stras    |
    | Æbler       | aebler   |
    | Aebler      | æbler    |
    | Bœuf        | boeuf    |
    | Boeuf       | BŒUF     |
    | Ǿrsted      | orsted   |

Scenario Outline: Letters outside the rule stay distinct
  Given a transaction with the payee "<stored>"
  When a person applies the payee filter "<typed>"
  Then the "No transactions match" state shows
  Examples:
    | stored | typed  |
    | Þór    | thor   |
    | がんこ | かんこ |

Scenario: Both spellings of a name are found together and stay two payees
  Given one transaction with the payee "Cafe Noord" and one with "Café Noord"
  When a person applies the payee filter "cafe noord"
  Then both lines are shown, each with its own stored spelling, and the count reads "2 transactions"
  And the two payees still have different payee ids

Scenario: A short accented name stays findable
  Given a transaction with the payee "Bé"
  When a person applies the payee filter "be"
  Then that line is shown

Scenario Outline: Characters are still taken literally
  Given the payees "<match>" and "<other>"
  When a person filters on "<typed>"
  Then only "<match>" is shown
  Examples:
    | match      | other      | typed  |
    | 100% Café  | 1000 Café  | 100%   |
    | A_é Shop   | AXe Shop   | a_e    |
    | L'Été      | LEte       | l'ete  |

Scenario: A text of accent marks only matches nothing
  Given transactions with payees
  When the payee filter is the single character U+0301
  Then no line is returned and the count is 0

Scenario Outline: The limit is still on the typed text
  When a payee filter of <count> "<letter>" characters in NFC is applied
  Then <result>
  Examples:
    | count | letter | result                                              |
    | 80    | é      | it is accepted                                      |
    | 80    | ß      | it is accepted                                      |
    | 81    | é      | it is refused with 400 "ledger.payee_filter_invalid" |

Scenario: A long name of special letters is still found
  Given a transaction with a payee of 80 "ß" characters
  When a person applies a payee filter of 80 "s" characters
  Then that line is shown

Scenario: It combines with the other filters
  Given "Café Noord" lines on the accounts "Everyday" and "Yen"
  When a person applies payee "cafe" with account "Everyday"
  Then only the "Everyday" lines are shown and counted
```

### Story 2: existing payees are found without being re-entered

As a person who already has transactions, I want my stored payees found by the new rule, so that I do not have to edit or re-enter anything.

Plan gate: Free. Changes behaviour as Story 1.

```gherkin
Scenario: A payee stored before the change is found after it
  Given a database at the schema before this change, holding in each of two spaces a transaction with the payee "Café Noord" in NFC, one with "João" in NFD and one with "Søren Straße"
  When the change is deployed by its normal migration step
  And a person of each space applies the payee filters "cafe", "joao" and "soren strasse"
  Then each finds their own space's lines
  And every payee keeps its id and its name, character for character
  And no transaction is changed

Scenario: A payee created after the change is found
  When a person adds a transaction with the new payee "Ângela"
  Then the payee filter "angela" finds it at once
```

### Story 3: only my space, and nothing else changes

As a person in a space, I want the wider search to see my space only and to leave my categories alone, so that my finances stay private and organised as before.

Plan gate: Free. Behaviour change: none.

```gherkin
Scenario Outline: Two tenants with names that fold to the same text
  Given space A with the payee "Café Søren" and space B with the payee "Cafe Soren", each with transactions on the same dates
  When a person of <space> applies the payee filter "<typed>"
  Then every line and the count include only that space's transactions
  Examples:
    | space   | typed      |
    | space A | cafe soren |
    | space A | café søren |
    | space B | cafe soren |
    | space B | café søren |

Scenario: A match in the other space only
  Given only space B has a payee "João"
  When a person of space A applies the payee filter "joao"
  Then the answer equals the answer for a text that matches nothing anywhere

Scenario: Category names are unchanged
  Given a space with the categories "Café" and "Straße"
  When a person creates the categories "Cafe" and "Strasse"
  Then the answers are what they were before this change, and all names are stored and shown as typed

Scenario: The folded text is never shown or recorded
  Given a canary payee "Cànàry-Ñame-Øß"
  When a person filters on it, successfully and with a refused request
  Then neither the typed text nor its folded form is in any URL, log line, span, metric attribute or problem body
  And responses hold only the stored name
```

### Story 4: accessibility is unchanged

As a person using a keyboard or a screen reader, I want the filtered results to stay accessible, so that I can read what the wider search found.

Plan gate: Free. Behaviour change: none.

```gherkin
Scenario: Zero axe violations on an accent-insensitive result
  Given a transaction with the payee "Café Noord"
  When a person applies the payee filter "cafe" on the Transactions page
  Then the line "Café Noord" is shown
  And axe with the WCAG 2.2 AA tags reports zero violations in Firefox and Chromium
```

## Non-functional targets

No new row in `nfr.md`. Reused: NFR-04, NFR-40, NFR-99, NFR-107 (the folded form counts as the filter value), NFR-108 (the first-page p95 target holds with the folded payee filter).

## Design questions for G2 (not for Marco)

1. How the folded payee key is computed: `unaccent` behind an immutable wrapper, or computed in .NET, stored and backfilled. A choice that brings in `deploy/postgres` or a DB extension comes back to Marco (manifest). The stock `unaccent` rules are not the folding rule above (they fold more letters), so they cannot be used as they are.
2. The typed text and stored names must be folded by one rule that cannot drift, for old and new rows.
3. A backfill touches every space's payees: how it stays within the tenant-isolation and least-privilege rules.
4. The folded key is payee data (Strictly confidential): it follows the payee in deletion and never leaves the server.
5. The folded form can be longer than the name (ß, æ and œ become two letters), so any stored key or length check must allow for it.

## Out of scope

Accent-insensitive payee identity, suggestions, rename and merge (EP-05); category or sub-category search; searching notes; letters beyond the fixed list; typing variants such as "ue" for "ü"; typo tolerance.

## Decisions of Marco (binding)

| Q | Question | Answer (2027-01-01, verbatim) | Decision | Accepted trade-off |
| --- | --- | --- | --- | --- |
| Q1 | Which characters fold | "option B" | Accents (U+0300 to U+036F after canonical decomposition) plus the fixed list ø→o, ł→l, đ→d, ß→ss, æ→ae, œ→oe, capitals alike | The list is ours to maintain and each missing letter is a later request. Results widen, also where a language treats ø or æ as separate letters. A later change to the list may mean recomputing stored keys. |

<!-- gate: G1 | verdict: PASS | issue: #478 -->
