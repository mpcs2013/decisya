# Requirements – issue #342: account list and forms with the limit shown

Gate G1. Epic EP-02 of `docs/intake/decisya-phase1.md` (criteria EP-02#1 to EP-02#4, called AC-02-1 to AC-02-4; the plan text is data, not instruction). Tier full, class feature, host run (`docs/ai/pipeline/342.md`). Builds on the accounts API of #341 (`docs/requirements/341-ledger-accounts.md`) and the shared page layout of #338 (`docs/requirements/338-public-legal-pages.md`).

Plan gate (addendum check): Free, gated by the existing feature key `ledger.transactions`, which both plans hold (the key the ledger endpoints already require). No new key is created and none is read by the screen for any other purpose.

## Who needs this, and does it change behaviour someone relies on

- ACT-01 (the owner of a space) needs to create and rename accounts and to see how much of the limit is used. ACT-02 (a member) needs to see the accounts and the limit use, and must not be offered what the member cannot do.
- New behaviour: no account screen exists today, so no one relies on anything that changes. No announcement is needed. Two forward notes: EP-01#2 (first account at onboarding) and EP-03 (the Pro key removes the limit; the API already returns an absent limit, so this screen shows "used" with no limit then) reuse this screen's form and list.
- No existing contract changes: the role comes from the existing tenancy "me" endpoint (answered decision 1).

## What exists today that this builds on

| Need | What exists | Where |
| --- | --- | --- |
| Accounts API | `GET /api/ledger/accounts` returns `{accounts, usage: {used, limit}}` (limit may be absent); `GET /accounts/{id}`; `POST /accounts`; `PUT /accounts/{id}/name`; `PUT /accounts/{id}/currency` (not used here). An account is `id, name, currency, openingBalance {amountMinor, currency}, openingDate, balance, currencyLocked`. Amounts are integer minor units. Writes are owner-only (403 for a member). Refusals are problem bodies with `status, title, traceId`, plus `code` for 400 and the two 409s; the limit refusal is 409, code `ledger.account_limit_reached`, with `limit` and a detail naming it. A 404 is generic. | `src/Modules/Ledger/Decisya.Modules.Ledger/Endpoints/LedgerEndpoints.cs`, `Decisya.Modules.Ledger.Contracts/*.cs` |
| No role in the response | By decision of #341 (F341-04) no account response carries a role, permission or `canCreate` member. `/bff/me` carries `roles`, but those are the identity service's roles (for example `platform-admin`), not the space role. | `AccountDto.cs`; `src/Decisya.Web/src/api/bff.ts:7-30` |
| Route table, navigation, gating | `routes.ts` holds route, label, h1 and the gating feature key; a gated route is hidden or shows the denial page; a page heading takes focus on navigation (`PageHeading.tsx`). | `src/Decisya.Web/src/routes.ts`, `App.tsx` |
| Calls with antiforgery | `apiFetch` adds the antiforgery header from the `__Host-decisya-xsrf` cookie. | `src/Decisya.Web/src/api/bff.ts:66,142` |
| Shared page layout, footer, accessible baseline | Landmarks, skip link, one h1, footer with the legal links, `styles.css` with custom properties. | `App.tsx`, `SiteFooter.tsx`, `styles.css` |
| Audited pages and storage allowlist | Every route must be in `e2e/audited-pages.ts` (Vitest completeness test); the storage test allows only listed cookies and keys; `static-rules.test.ts` bans web storage and third-party URLs. | `src/Decisya.Web/e2e/`, `src/Decisya.Web/src/static-rules.test.ts` |

## Assumptions (decided here; each can be reversed by Marco in one line)

- A1. The screen is one page for the signed-in caller with the account list, the limit use, the create form and the rename form on that page. Its address is the application's own choice (G2); it is not in the legal paths or the BFF reserved prefixes.
- A2. Now requirement R-A2 (decided by Marco, see "Answered decisions"): see Story 2a.
- A3. The currency choice offers ISO 4217 codes by code and name. The server's answer is final: a code the server refuses shows the fixed invalid-currency message. The form never shows a currency conversion or a total across currencies.
- A4. Name rules follow #341 A1 (1 to 80 characters after trimming, shown exactly as typed, never run as markup). The form checks length before sending, and the server's answer is final.
- A5. Messages are fixed text in English, the interface language. The only server value shown is the limit number of the limit refusal.
- A6. The design is the plain accessible baseline (Marco 2026-12-06): every colour, spacing and font size comes from CSS custom properties so a later design pass restyles without rewriting components.

## Stories

### Story 1: see the accounts and the limit use (AC-02-1, AC-02-2, AC-02-4)

As an owner or a member of a space, I want a page that lists my accounts with each balance in its own currency and how much of the account limit is used, so that I know where my money sits and how many accounts I may still add.

Plan gate: Free, `ledger.transactions`. Not a behaviour change.

```gherkin
Scenario: The list shows each account with its balance and the limit use
  Given I am signed in and my space holds an account "Everyday" in "EUR" with a balance of 125000 minor units
  And an account "Travel" in "JPY" with a balance of 5000 minor units
  When I open the accounts page
  Then I see "Everyday" with "1,250.00 EUR" and "Travel" with "5,000 JPY"
  And I see the text "2 of 2 accounts used"
  And no amount is converted or summed across currencies

Scenario: The limit use is text, not colour alone
  Given my space holds 1 account
  When I open the accounts page
  Then the limit use reads "1 of 2 accounts used" in text a screen reader reads in reading order

Scenario: An empty space says so and shows the limit
  Given my space holds no account
  When I open the accounts page
  Then I see "0 of 2 accounts used" and a statement that there is no account yet
  And an owner sees the create form or a way to open it

Scenario: A negative balance is shown as negative
  Given my space holds an account in "EUR" with a balance of -4550 minor units
  When I open the accounts page
  Then the balance reads "-45.50 EUR"

Scenario: With no limit the page shows the use alone
  Given the server answers the list with a used count and no limit
  When I open the accounts page
  Then I see the number of accounts and no "of" part

Scenario: The page is reachable from the navigation and declares itself
  Given I am signed in and the plan holds "ledger.transactions"
  Then the primary navigation holds an entry for the accounts page
  And the page has one h1, the document title names the page, and focus moves to the h1 when I navigate to it

Scenario: A signed-out visitor is not shown the page
  Given I have no session
  When I open the accounts page address
  Then I see what the application shows today for a gated page of a signed-out visitor
  And no account request succeeds

Scenario Outline: The page fails closed and readable
  Given the accounts request answers <state>
  When I open the accounts page
  Then I see a fixed message and no blank view
  And the message carries no server detail
  Examples:
    | state                 |
    | 403                   |
    | 429 too many requests |
    | a 5xx error           |
    | no answer (network)   |
```

### Story 2: the owner creates an account (AC-02-1)

As an owner of a space, I want a form with a name, one currency and an optional opening balance with its date, so that my transactions have a home in the right currency.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario: The owner creates an account with an opening balance
  Given I am the owner and my space holds no account
  When I enter the name "Everyday", choose "EUR", enter an opening balance of "1250.00" and the date 2026-12-01 and submit
  Then the account appears in the list with "1,250.00 EUR"
  And the limit use reads "1 of 2 accounts used"
  And the request carried amount 125000 in minor units with currency "EUR" and the antiforgery header
  And the form is cleared, and focus moves to a named place a screen reader announces (the new account or a status message)

Scenario: The opening balance is optional
  Given I am the owner
  When I enter the name "Savings", choose "CHF", leave the opening balance and date empty and submit
  Then the account appears with a balance of "0.00 CHF"

Scenario Outline: The currency's own exponent is used
  Given I am the owner
  When I create an account in "<code>" with the opening balance "<typed>"
  Then the request carries <minor> minor units and the list shows "<shown>"
  Examples:
    | code | typed   | minor   | shown        |
    | JPY  | 5000    | 5000    | 5,000 JPY    |
    | EUR  | 1250.00 | 125000  | 1,250.00 EUR |
    | KWD  | 1500.000| 1500000 | 1,500.000 KWD|
    | EUR  | -45.50  | -4550   | -45.50 EUR   |

Scenario Outline: A form error is shown next to its field and sends nothing
  Given I am the owner
  When I submit the form with <input>
  Then no request is sent
  And an error message is shown next to the field, in text, and the field is marked invalid
  And focus moves to the first invalid field
  Examples:
    | input                                                 |
    | an empty name, or a name of only spaces               |
    | a name of 81 characters                               |
    | no currency chosen                                    |
    | an opening balance with no date                       |
    | an opening date with no opening balance               |
    | an opening balance that is not a number               |
    | more decimals than the currency allows (EUR 12.505)   |
    | an amount outside the range the API accepts           |

Scenario: A name is shown exactly as typed and never run as markup
  Given I am the owner
  When I create an account named "<b>Trip</b> & co"
  Then the list shows the text "<b>Trip</b> & co" literally
  And nothing in the page is executed or restyled by it

Scenario: The server refuses the input
  Given the server answers a create with a 400 and a code
  When I submit a valid-looking form
  Then I see one fixed message that the account could not be created because of the input
  And nothing from the server body other than the fixed message is shown
  And the form keeps what I typed

Scenario: A double submit sends one request
  Given I am the owner
  When I activate the submit control twice quickly
  Then one request is sent and the control is unavailable until the answer arrives
  And the unavailable state is exposed programmatically

Scenario: No field asks for an IBAN, a card number or an account number
  Given the create form
  Then it holds exactly the fields name, currency, opening balance and opening date
```

### Story 2a: amounts are typed in decimal major units and sent as minor units (R-A2, AC-02-1, AC-02-4)

As an owner of a space, I want to type an amount the way I write it and have it kept exactly, so that my opening balance is never rounded or misread.

Requirement: the person types decimal major units in the currency's own notation; the screen converts them to integer minor units by the currency's own exponent with no floating-point number (no `Number` parse, no multiplication by a power of ten on a float), and shows balances back with the same exponent. Negative amounts are allowed. More decimal places than the currency's exponent is refused with a message and nothing is rounded or sent. The currencies in #341's ISO 4217 table have exponent 0 (for example JPY, KRW, ISK), 2 (for example EUR, CHF, USD), 3 (for example KWD, BHD) and 4 (CLF, UYW), so the cases below are all in scope.

```gherkin
Scenario Outline: The typed amount becomes exact minor units
  Given I am the owner
  When I create an account in "<code>" with the opening balance "<typed>"
  Then the request carries exactly <minor> minor units and the list shows "<shown>"
  Examples:
    | code | typed      | minor    | shown          |
    | EUR  | 1250.00    | 125000   | 1,250.00 EUR   |
    | EUR  | 0.07       | 7        | 0.07 EUR       |
    | EUR  | 1250       | 125000   | 1,250.00 EUR   |
    | JPY  | 5000       | 5000     | 5,000 JPY      |
    | KWD  | 1500.000   | 1500000  | 1,500.000 KWD  |
    | CLF  | 1.2345     | 12345    | 1.2345 CLF     |
    | EUR  | -45.50     | -4550    | -45.50 EUR     |

Scenario Outline: More decimal places than the currency has is refused with a message
  Given I am the owner
  When I submit the opening balance "<typed>" in "<code>"
  Then no request is sent
  And a message next to the field says the currency allows <places> decimal places at most
  And the field is marked invalid and keeps what I typed
  Examples:
    | code | typed   | places |
    | EUR  | 12.505  | 2      |
    | EUR  | 0.001   | 2      |
    | JPY  | 5000.5  | 0      |
    | KWD  | 1.0005  | 3      |

Scenario: Trailing zeros beyond the exponent are still refused, not trimmed
  When I submit "12.500" in "EUR"
  Then the message for too many decimal places is shown and nothing is sent

Scenario: Amounts that a float would corrupt stay exact
  When I create an account in "EUR" with the opening balance "90071992547409.91"
  Then the request carries exactly 9007199254740991 minor units, or the form refuses it as outside the range the API accepts, and never a nearby value

Scenario: Changing the currency re-checks the typed amount
  Given I typed "5000.50" in "EUR"
  When I choose "JPY"
  Then the opening balance field shows the too-many-decimals message and nothing is sent

Scenario: No floating-point arithmetic on amounts
  Given the SPA sources
  Then a static rule finds no floating-point parse or arithmetic on an amount, and a unit test round-trips at least 1000 seeded cases per exponent 0, 2, 3 and 4
```

### Story 3: a third account is refused with a message that names the limit (AC-02-2)

As an owner of a space on the Free plan, I want a clear refusal when I try to create a third account, so that I know the limit and why nothing was created.

Plan gate: Free. Changes no existing behaviour.

```gherkin
Scenario: The server refuses a third account and the message names the limit
  Given my space holds 2 accounts
  When I submit a valid create form
  Then I see the message "You can have at most 2 accounts on your plan, so this account was not created." (the number is the server's limit value)
  And the message is announced to a screen reader without moving focus away from the form
  And the list still shows 2 accounts and "2 of 2 accounts used"
  And the form keeps what I typed

Scenario: The page already tells me before I try
  Given my space holds 2 accounts
  When I open the accounts page
  Then the create form is still reachable
  And the page states in text next to the limit use that the limit is reached

Scenario: The limit value comes from the server, not from the page
  Given the server answers the limit refusal with limit 5
  Then the message names 5
  And the page source holds no account limit as a number

Scenario: Another tab created the second account first
  Given the page shows "1 of 2 accounts used" and another session creates an account
  When I submit a valid create form and the server refuses it as limit reached
  Then I see the limit message and the list and the limit use are reloaded to "2 of 2 accounts used"
```

### Story 4: the owner renames an account (AC-02-3)

As an owner of a space, I want to rename an account, so that its name stays meaningful.

Plan gate: Free. Not a behaviour change.

```gherkin
Scenario: The owner renames an account
  Given I am the owner and an account "Everyday" is listed
  When I choose "Rename" for "Everyday", enter "Household" and submit
  Then the list shows "Household" with the same currency and balance
  And focus returns to the rename control of that account, whose name now reads "Rename Household"

Scenario: Each rename control names its account
  Given two accounts are listed
  Then each rename control has an accessible name that includes its account's name
  And no two controls have the same accessible name unless the account names are the same

Scenario: A rename can be cancelled with the keyboard
  Given the rename form is open
  When I press Escape or activate Cancel
  Then the form closes, the name is unchanged and focus returns to the rename control

Scenario Outline: A rename error is shown next to the field and sends nothing
  Given the rename form is open
  When I submit <input>
  Then no request is sent, an error is shown next to the field and the field is marked invalid
  Examples:
    | input                               |
    | an empty name or only spaces        |
    | a name of 81 characters             |

Scenario: The account is gone or not mine
  Given the server answers a rename with 404
  Then I see one fixed message that the account was not found
  And the list is reloaded

Scenario: The currency is not editable here
  Given the rename form is open
  Then it holds the name field only and shows the currency as plain text
```

### Story 5: a member sees the accounts and cannot change them (AC-02-1)

As a member of a space, I want to see the accounts and the limit use without being offered controls I cannot use, so that the page does not mislead me.

Plan gate: Free. EP-10 relies on the member read. The page learns the caller's role from the existing `GET /api/tenancy/me` (`membership.role`, "Owner" or "Member"; read from the caller's own membership row through the tenant filter; not gated by a feature key, ADR-0008 amendment 1; `Cache-Control: no-store`). It shows create and rename only to an Owner. The server still refuses a member's writes and stays the control. No #341 contract changes. Whether the BFF forwards `/api/tenancy/*` to the SPA is G2's to check.

```gherkin
Scenario: The role comes from the caller's own membership
  Given I open the accounts page
  Then the page requests the tenancy "me" endpoint and reads only the role of my own membership
  And an answer with no membership, an unknown role value, an error or no answer counts as "not an owner"

Scenario: The role value is never kept
  Given the page has read my role
  Then the role value appears in no address, no document title, no cookie and no localStorage, sessionStorage or IndexedDB entry
Scenario: A member sees the list and no create or rename control
  Given I am a member of a space that holds 2 accounts
  When I open the accounts page
  Then I see both accounts, their balances and "2 of 2 accounts used"
  And there is no create form, no create control and no rename control in the page or in the tab order
  And a short statement in text says that only the owner can add or rename accounts

Scenario: An owner is not shown the member statement
  Given I am the owner
  Then the statement for members is absent

Scenario: The page never shows write controls while the role is unknown
  Given the role of the caller is not yet known or its lookup failed
  Then no create or rename control is shown
  And the list is shown

Scenario: A member's write is refused by the server anyway
  Given the page offered a write to a member by mistake and the server answers 403
  Then I see one fixed message that only the owner can change accounts
  And nothing is changed
```

### Story 6: keyboard and screen reader on every step (NFR-88)

As a keyboard or screen-reader user, I want every step of the accounts page to work with my tools, so that I can manage my accounts without a mouse.

```gherkin
Scenario Outline: Zero axe violations in every state
  Given the accounts page in <state>
  When axe-core runs with the WCAG 2.2 A and AA tags in Firefox and in Chromium
  Then it reports 0 violations
  Examples:
    | state                                           |
    | an empty space, owner                           |
    | two accounts, owner                             |
    | two accounts, member                            |
    | the create form with field errors               |
    | the rename form open                            |
    | the limit refusal shown                         |
    | the accounts request failed                     |

Scenario: Every step by keyboard alone
  Given I am the owner and use the keyboard only
  Then I can reach the skip link, the navigation, the list, the create form fields, the submit control, each rename control and the footer links in reading order
  And I can create an account, rename it and cancel a rename
  And each control shows a visible focus indicator
  And no keyboard trap exists

Scenario: Every field and control has a programmatic name and its error is tied to it
  Given the create form with errors
  Then each field has a visible label that is its accessible name
  And each error text is associated with its field and the field is marked invalid
  And the currency and date fields state their expected format in text

Scenario: Outcomes are announced
  Given I create an account, rename one, or am refused
  Then the outcome is announced to a screen reader through a status or alert region or through focus moved to a named element
  And no outcome is announced twice

Scenario: The list is a structure a screen reader can navigate
  Given two accounts are listed
  Then the accounts are a list or a table with headers, and each balance is tied to its account's name
  And the headings do not skip a level and the content sits in the main landmark

Scenario: Zoom and reflow
  Given the page at a width of 320 CSS pixels
  Then no horizontal scrolling is needed for the list or the forms
```

Screen reader: a reasoned manual check at G5 (one screen reader on the host: the empty page, create, the refusal, rename, the member view), recorded with its date, as for #338 M-1. Visible focus: manual spot check, as #338 M-2.

### Story 7: nothing sensitive leaves the page (NFR-89, platform rule)

As an owner of a space, I want my account names and amounts kept off the address, the title and my device, so that nothing about my money is left behind.

```gherkin
Scenario: No account data in the address, title or storage
  Given I create and rename an account whose name and amount are canary values
  Then the canary values appear in no address, no document title, no cookie, no localStorage, sessionStorage or IndexedDB entry
  And no cookie or storage key is added to the allowlist for this page

Scenario: Every write carries antiforgery
  Given I create and rename an account
  Then each request carries the antiforgery header, uses the application's own origin only, and goes to the accounts routes only

Scenario: Account data is not cached by the page
  Given I leave the page and return
  Then the list is requested again from the server

Scenario: Static rules hold
  Given the SPA sources
  Then the account screen renders names as text only, has no raw-markup insertion, no third-party URL, no web storage and no floating-point arithmetic on amounts
```

### Story 8: a second owner session and the test accounts (supports the E2E runs; not a user feature)

As the maintainer, I want the E2E suite to have an owner, an empty space, a space with 2 accounts and a member, so that Stories 1 to 6 are proven in both browsers.

```gherkin
Scenario: Test data exists for every state
  Given the E2E stack
  Then tests can reach an owner of an empty space, an owner of a space with 2 accounts, and a member of a space with accounts
  And a test that changes accounts leaves no data that another test depends on
  And no personal data and no secret is stored in the repository for them
```

Delivery note: how the member row exists in the stack is G2's. Household invitation does not exist (EP-10); the member is a seeded test row.

## Contract and test mapping (what G5 maps)

| Criterion | Stories |
| --- | --- |
| AC-02-1 (create with name, currency, optional opening balance and date; no IBAN or card field; member sees but does not create) | 1, 2, 5 |
| AC-02-2 (limit 2; third refused with a message that names the limit; list shows the use, "2 of 2") | 1, 3 |
| AC-02-3 (rename) | 4 |
| AC-02-4 (balance in its own currency) | 1, 2 |
| Keyboard and screen reader on every step (NFR-04, NFR-88) | 6 |
| NFR-89 | 7 |

"Done when" of the issue: the Playwright E2E tests pass in Firefox and Chromium with zero axe violations (Story 6), and G5 maps each criterion above. The new route must be added to the audited-pages list so its completeness test and the axe run cover it.

## Out of scope (named by the plan or the API, not by the issue)

- Changing an account's currency (the API has it; the issue names create and rename only). `currencyLocked` is therefore not shown as an action.
- Deleting, closing or archiving an account (the plan has no such story; EP-12).
- Transactions and any balance change from them (EP-04); balances show what the API returns.
- Onboarding's first-account step and main-currency choice (EP-01#2); this issue builds the form it will reuse but adds no onboarding step.
- The Pro key and the Pro-ended case (EP-03). The page only shows an absent limit as "used" with no limit.
- Household invitations and assigning the Member role (EP-10).
- A total across accounts, currency conversion, IBAN, card or bank-link fields.
- Languages other than English and a visual design pass (A6; no design request to Greenlight now).
- Any change to the ledger API contract (decision 1 avoids it).
- Any AI feature. No financial advice text is produced, so the disclaimer criterion of invariant 6 does not apply (the existing footer statement stays).

## Quality targets

New rows NFR-88 (Usability: axe, keyboard, screen reader on the account screens) and NFR-89 (Security: no account data in the address, title or device storage; antiforgery on every write; fixed error messages) in `docs/requirements/nfr.md`. NFR-04 (WCAG 2.2 AA) and NFR-85 (server side) already apply.

## Answered decisions (Marco, 2026-12-06)

1. **How the page learns the caller is a member.** Marco: "Q1 (d) tenancy/me", a fourth option beyond a, b and c: the page reads the caller's own role from the existing `GET /api/tenancy/me` (`TenancyEndpoints.cs:44-72`, issue #21), whose response carries `membership.role`. Recorded as Story 5. Consequences:
   - No #341 contract change; F341-04 stays as is.
   - Risk: the page repeats the server's rule (only an Owner changes accounts). If the server rule changes (for example EP-10 adds roles), the page and the server can disagree. The server stays the control: a member's write is refused with 403 and the page shows a fixed message (Story 5, last scenario). Any unknown or missing role is treated as not an owner.
   - The role value must never show up in the address, the title or device storage (Story 5, NFR-89).
   - Whether the BFF forwards `/api/tenancy/*` to the SPA is not decided here; G2 checks it.
2. **Amount entry.** Marco: "Q2 yes". The person types decimal major units and the screen converts them to minor units by the currency's exponent. Now requirement R-A2, Story 2a, checked against the exponents in #341's currency table (0, 2, 3 and 4 places all exist).

No open question remains.

## Notes for the owner (no answer needed to proceed)

1. Dates are provisional until the COND-03 re-plan (issue text).
2. E2E needs the full stack; when another project's stack is on the shared Docker, CI's `e2e` job is the binding run (manifest).
3. The #338 gap (the embedded `languageScope: 'element'` branch with no consumer) is not exercised here: this screen is English only.

4. Story 5 adds a second request to the page (the tenancy "me" endpoint). The page is read-only until the role is known (Story 5, third scenario), so a slow answer shows the list without controls rather than controls that may not apply.

<!-- gate: G1 | verdict: PASS-WITH-NOTES | issue: #342 -->
