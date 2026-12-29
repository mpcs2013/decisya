# Requirements – issue #462: starter set, offered once (EP-06, slice S3)

Gate G1, 2026-12-29 (re-run with Marco's answer to Q1). This file narrows the shared requirements to the starter set and does not repeat them:

- `docs/requirements/460-ep-06-categories.md`: D6, D12, A13, A14, Story 6, and the name rules (D8, D16, D18, A1).
- `docs/architecture/460-ep-06-categories.md`: the offer state, "Starter set (S3, A13, A14)", the two operations, codes and audit actions, the "S3" note.
- `docs/requirements/461-ep-06-categories-screens.md` and `docs/architecture/461-ep-06-categories-screens.md`: the categories page as delivered.

Where this file says nothing, those apply. Where it differs (four languages, the names), this file replaces them. Plan gate: `ledger.transactions` (every plan), Free limits.

## Status: PASS

No open question. The one merge condition, the wording reviews (see "Before merge"), is met: all three came in on 2026-12-29.

## Decisions of this issue (Marco 2026-12-29)

| Q | Marco, verbatim | Decision |
| --- | --- | --- |
| Q1 | "German, France and Portugal. I can review France and Portugal. I have someone else that can review German." and "approve Portuguese and running G2 to G6 as recommended" | The set comes in four languages: English, Deutsch (for Germany), Français (for France) and Português (for Portugal, European Portuguese). This widens D6 and D12, which named three, and replaces D12's German and French wording. Marco reviews French and Portuguese; a native German speaker whom Marco names reviews German. G2 to G6 run while the reviews are pending; only the merge waits. |

The issue's Done-when now reads "... sees the 4 x 3 set in English, Deutsch, Français or Português; ...". Its last sentence names the German and French reviews; under Q1 the Portuguese one is required too.

The interface stays English. The legal pages keep English, Deutsch and Français.

## Who needs it, and behaviour changes

ACT-01 (owner) of a space with no category: a sorted list in one step. ACT-02 (member) gets the names once the owner has added them, and sees no offer.

Changes to announce (no external user exists yet):

1. An owner's empty categories page now shows the offer, for existing spaces too (A13). Announce to frontend-dev and test-engineer (E2E and axe states).
2. The category list answer says whether the offer is open, and two operations are added. Announce to the readers of `ledger.json`; existing stubs and parser tests change deliberately.

## The set

The German, French and Portuguese names are reviewed (2026-12-29): French and Portuguese by Marco, German by a native German speaker Marco named.

| Level | English (`en`) | Deutsch (`de`) | Français (`fr`) | Português (`pt`) |
| --- | --- | --- | --- | --- |
| Category 1 | Home | Wohnen | Logement | Habitação |
| sub | Rent or mortgage | Miete oder Hypothek | Loyer ou crédit immobilier | Renda ou crédito à habitação |
| sub | Furnishings | Einrichtung | Ameublement | Mobiliário |
| sub | Maintenance | Unterhalt | Entretien | Manutenção |
| Category 2 | Bills & Utilities | Rechnungen & Nebenkosten | Factures et charges | Faturas e serviços |
| sub | Electricity | Strom | Électricité | Eletricidade |
| sub | Water & Sewer | Wasser & Abwasser | Eau et assainissement | Água e saneamento |
| sub | Internet & Mobile | Internet & Telefon | Internet et mobile | Internet e telemóvel |
| Category 3 | Food | Essen | Alimentation | Alimentação |
| sub | Groceries | Lebensmittel | Courses | Supermercado |
| sub | Restaurants | Restaurants | Restaurants | Restaurantes |
| sub | Takeaway | Essen zum Mitnehmen | Plats à emporter | Take-away |
| Category 4 | Transport | Mobilität | Transports | Transportes |
| sub | Public transport | Öffentliche Verkehrsmittel | Transports en commun | Transportes públicos |
| sub | Fuel | Benzin | Carburant | Combustível |
| sub | Car costs | Autokosten | Frais de voiture | Despesas com o carro |

Each name is stored exactly as written: precomposed letters (NFC), ordinary spaces (U+0020) only. By reading the table, each is 1 to 80 visible characters, none is reserved, and no name repeats at its level within a language. A test proves this against the server's name rules for all four columns.

## Rules

- **Who:** only the owner accepts or declines; the server enforces it. A member, or a person whose role the page cannot determine, sees no offer.
- **When:** the offer is open while it is unanswered and the space has never held a category (A13). Any first category, created by the owner or a member, ends it for good.
- **Language:** the owner chooses "English", "Deutsch", "Français" or "Português" in the offer, each written in its own language. English is preselected; the browser's language and the legal pages' choice are not used. It decides the names only. The interface stays English, the choice is not stored as a preference, and the names are never translated afterwards.
- **All or nothing:** an accept adds 4 categories and 12 sub-categories in the chosen language, or nothing. There is no partial or merged add. A space that holds any category is refused, so on Free the set always fits (4 of 5 categories, 3 of 5 sub-categories each). If the set would ever not fit a limit, the accept is refused whole and the offer stays open.
- **Final:** an accept or a decline is never undone. Declining asks for no second confirmation; the offer's text says it is final.
- **Preview:** the offer shows exactly the names an accept would add, in the table's order. The added list follows the page's order (D9).

## Stories

### Story 1: add the starter set (Done-when: offered, four languages, all or nothing)

As the owner of a space with no category, I want to add a ready set in my language, so that I can start sorting without typing it.

```gherkin
Scenario: The offer on an empty space
  Given a space with no category and an unanswered offer
  When the owner opens the categories page
  Then a section "Starter categories" shows the 4 categories and 12 sub-categories
  And it reads "Add 4 categories with 3 sub-categories each. You can rename or delete them later."
  And it reads "This is offered once. If you choose No, or add a category yourself, it is not offered again."
  And a group "Language of the names" offers "English" (preselected), "Deutsch", "Français" and "Português"
  And each language name carries its own language
  And it offers "Add these categories" and "No, thanks"
  And "There is no category yet.", "0 of 5 categories used" and the create control are still shown

Scenario Outline: The preview follows the choice and declares its language
  When the owner chooses "<language>"
  Then the previewed names are the "<language>" column and carry the language "<tag>"
  And the page stays "en" and no request is sent
  Examples:
    | language  | tag   |
    | English   | en    |
    | Deutsch   | de    |
    | Français  | fr    |
    | Português | pt-PT |

Scenario Outline: Accepting adds the set in the chosen language
  Given the offer is shown
  When the owner chooses "<language>" and "Add these categories"
  Then the space holds exactly the 4 categories and 12 sub-categories of the "<language>" column, letter for letter
  And the page states "4 of 5 categories used" and, on each category, "3 of 5 sub-categories used"
  And the status reads "Starter categories added.", focus is on the list heading and the offer is gone
  And no transaction changes and exactly one audit record is written, holding no name and no language
  Examples:
    | language  |
    | English   |
    | Deutsch   |
    | Français  |
    | Português |

Scenario: One place stays free
  Given the set was added
  When a person creates a fifth category
  Then it is created, and a sixth is refused with the existing limit message

Scenario: Starter names are ordinary names
  Given the set was added
  When the owner renames, moves or deletes one of its entries
  Then it behaves as any other entry

Scenario: All or nothing
  Given one write of the set, or the audit write, fails
  When the owner accepts
  Then no category or sub-category of the set exists and no audit record is written
  And the offer is still open and the page says "Something went wrong. Try again."

Scenario Outline: A language that is not offered is refused
  When an accept request carries <input>
  Then it is refused as invalid, nothing is added and the offer is still open
  Examples:
    | input                                     |
    | the language "it"                         |
    | the language "EN", "de-CH" or "pt-BR"     |
    | no language                               |
    | a field not in the schema (names, tenant) |

Scenario: A space that holds a category is refused
  Given a space that holds 1 category or more
  When the owner sends an accept request
  Then it is refused with "ledger.starter_set_unavailable" and nothing changes
```

### Story 2: decline, and never be asked again (Done-when: declining is final)

As the owner of a space, I want to decline the starter set once, so that it does not come back.

```gherkin
Scenario: Declining is final
  Given the offer is shown
  When the owner chooses "No, thanks"
  Then no category is created and exactly one audit record is written
  And the status reads "Starter categories declined.", focus is on the list heading and the offer is gone
  And it is not shown after a reload or a new sign-in

Scenario Outline: The offer does not return
  Given <history>
  When the owner opens the categories page
  Then no offer is shown
  And an accept or decline request is refused with "ledger.starter_set_unavailable" and changes nothing
  Examples:
    | history                                                        |
    | the offer was declined                                         |
    | the offer was accepted and all 4 categories were later deleted |
    | a member created one category and the owner deleted it         |

Scenario: One space's answer leaves another's offer alone
  Given spaces A and B with no category and unanswered offers
  When the owner of space A accepts or declines
  Then space B's offer is still open and space B holds no category
```

### Story 3: only the owner answers

As the owner of a space, I want only the owner to answer the offer, so that no member decides how the space starts.

```gherkin
Scenario: A member is not offered the set
  Given a member of a space with no category and an unanswered offer
  When the member opens the categories page
  Then no offer is shown and the empty page and create control are as before

Scenario Outline: A member's answer is refused
  When a member sends <request>
  Then it is refused as forbidden, nothing changes and the offer is still open
  Examples:
    | request           |
    | an accept request |
    | a decline request |

Scenario: An answer without antiforgery is refused
  When an accept or decline request arrives without the antiforgery token
  Then it is refused and nothing changes
```

### Story 4: simultaneous requests and stale pages (Done-when: parallel accepts and creates)

As the owner of a space, I want a double click or a second tab to leave one clean result, so that my categories are never doubled or half added.

```gherkin
Scenario: Parallel accepts add the set once
  When 8 accept requests in mixed languages arrive in parallel for a space with an open offer
  Then exactly 1 succeeds and 7 are refused with "ledger.starter_set_unavailable"
  And the space holds the set of one language only, with one audit record for the accept
  And no request ends in a 5xx
  # 20 rounds on fresh spaces

Scenario: Parallel accepts and creates
  When accept requests and 40 category creates with different names, from an owner and a member, arrive in parallel
  Then either the whole set exists once and at most 1 other category was created,
    or no entry of the set exists and at most 5 categories were created
  And the space never holds more than 5 categories and no request ends in a 5xx
  # 20 rounds

Scenario: A create with a starter name at the same time as an accept
  When an accept in "English" and a create of the category "Food" arrive in parallel
  Then the space holds exactly one "Food"
  And either the accept succeeded and the create is refused as "name in use",
    or the create succeeded and the accept is refused with "ledger.starter_set_unavailable"
  # 20 rounds

Scenario: Accept and decline at the same time
  When an accept and a decline arrive in parallel
  Then exactly one succeeds, the other is refused with "ledger.starter_set_unavailable"
  And the space holds the whole set or no category, matching the one that succeeded
  # 20 rounds

Scenario Outline: A stale offer gets a specific message
  Given the offer is shown and it was ended elsewhere
  When the owner chooses "<action>"
  Then the message reads "The starter categories are no longer on offer, so nothing was changed."
  And the list is read again, the offer is gone and focus is on the list heading
  Examples:
    | action               |
    | Add these categories |
    | No, thanks           |

Scenario: A second activation while sending
  When the owner activates "Add these categories" or "No, thanks" again before the answer
  Then no second request is sent

Scenario Outline: Other failures keep the offer usable
  When an answer to the offer fails with <failure>
  Then the existing categories page handling and message apply, nothing is resent without a new action
  And the list is read again, and the offer is shown only if it is still open
  Examples:
    | failure                       |
    | a server error or no response |
    | a rate limit                  |
    | an ended session              |
    | a forbidden answer            |
```

## Screen rules

- The rules of #461 apply to the offer (names as React text in `<bdi>`, controls, focus, one status region).
- **Accessibility:** WCAG 2.2 AA (NFR-04). The offer works by keyboard alone. Zero axe violations in Firefox and Chromium (NFR-40) for: the offer in English, Deutsch, Français and Português, the stale-offer message, a failed accept, and the member's empty page.

No new measurable target, so `docs/requirements/nfr.md` is unchanged (NFR-04, NFR-40, NFR-103 and NFR-104 cover this slice).

## Before merge: wording reviews

These are merge conditions, not automated tests. G2 to G6 do not wait for them. All three reviews are in (2026-12-29): French and Portuguese by Marco, German by a native German speaker Marco named.

| Language | Reviewer (role) |
| --- | --- |
| Deutsch | a native German speaker whom Marco names |
| Français | Marco |
| Português | Marco |

The PR body records each review by language, role and date, with no personal name. A name a reviewer changes is updated in the same PR, in this table, the code and the tests that pin it, and must still pass the name rules. A change after G5 is a small commit of its own before merge.

## Out of scope

Favourites (#463); translating the interface; adding Portuguese to the legal pages; a language preference; choosing single entries of the set; adding the set to a space that has held a category; restoring the offer; showing the offer during onboarding (EP-01); the paid-plan limits (EP-03).

<!-- gate: G1 | verdict: PASS | issue: #462 -->
