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

## Traceability

Gate G5, 2026-12-06. Host run. The test-engineer wrote only the .NET tests (the two contract classes and two cases in the tenancy class). The Vitest files and the E2E specs are frontend-dev's; this section maps them and does not change them. Names are quoted as in the files.

Abbreviations. `E2E` = `src/Decisya.Web/e2e/accounts.spec.ts`. `AXE` = `src/Decisya.Web/e2e/axe.spec.ts`, one test `axe: <name>` for each row of `e2e/audited-pages.ts`. Vitest paths are under `src/Decisya.Web/src/`. A Vitest name in brackets is its `describe`.

### Run state (what is and is not proved yet)

| Lane | State |
| --- | --- |
| Web checks | Main session, 2026-12-06, current tree: typecheck exit 0, lint exit 0, build exit 0, Vitest 22 files and 528 tests passed. (Earlier run at commit 5e32fae: 21 files, 523 tests.) |
| Contract (`SpaCurrencyTableTests`, `SpaLedgerClientLockTests`) | Re-run by the main session on 2026-12-06 after the fix: `SpaLedgerClientLockTests` 4 of 4 passed, `SpaCurrencyTableTests` 4 of 4 passed; build `-warnaserror` 0 warnings, 0 errors. The cause was that Directory.Build.props stamps `Decisya.RepoRoot` only on assemblies named `*.Tests`; Marco chose option (a): `tests/Decisya.ContractTests/Decisya.ContractTests.csproj` carries its own `Decisya.RepoRoot` AssemblyMetadata. The `SpaSourceFiles` metadata-then-walk-up lookup is unchanged. |
| E2E in Firefox and Chromium | **Mapped, binding run pending** (Marco, 2026-12-06). The binding run must show: both browsers pass; zero axe violations in all seven `/accounts` states; the journey path line `full` in both browsers (the annotation and console line `accounts-journey-path: full (<browser>, used 0 of 2 at start, full path required: true)`); and the M342-03 `pagehide`/`pageshow` case passing. |
| Two `/api/tenancy/me` role cases (Integration, Docker) | Written, not run here. **Binding run: CI** (Integration step), because another project's stack occupies the shared Docker. |
| Screen reader, visible focus | Manual, see the end of this section. |

### Red run per path (G2 R-W16, G3 M342-05 c): "Red run via R-W16 Vitest" (Marco, 2026-12-06)

The deliberate red run per path is met by the Vitest test of the pure module `e2e/accounts-journey.ts`, `accounts-journey.test.ts`. Checked against the file: it proves a missing proof step fails each path.

- `[the proof sets] fails the %s set when any one fact is removed (a skipped step or a removed assertion)`, run for `full`, `topped-up` and `at-limit`. For every fact of the path's set it removes that one fact and expects `compareFacts(...).missing` to equal exactly that fact. This is the red run: one case per path, each removing each fact in turn.
- `[the proof sets] pins the three sets exactly` and `accepts exactly the %s set` (three cases) fix what a green path is.
- `[the proof sets] fails the %s set when a fact of another path is added` (three cases) covers a path that proves too much (a shorter path posing as `full`).
- `[choosePath] fails used %i of %i when the run requires the full path` (three cases), `fails a plan with no limit, whatever the flag says`, and `uses the fixed fresh-stack message`: with the CI flag set, any path but `full` fails before the first write.
- `[the journey observes and never fulfils (M342-05 b)]`: `registers no route and calls no stub inside the journey`, `proves a fact only through prove(), and checks the sets at the end`, `finds the journey in the spec`.
- `[the flag that requires the full path]`: `is read by accountsJourneyRequiresFullPath exactly as `=== true``, `is read nowhere else under src/Decisya.Web`.
- `[the proof sets] counts the creates each path must observe`, `writes the path report line`.

Result: no case is missing for `full`, `topped-up` or `at-limit`. One limit, stated so it is not read as more than it is: Vitest pins that the spec contains `compareFacts(path, proved)` and the text `accounts-journey-path`; it does not run the spec. That the spec's closing `expect({ missing, extra }).toEqual({ missing: [], extra: [] })` fails on a gap is proved by reading the file (E2E line 411-412) and by the binding run, not by a Vitest case.

### Acceptance criteria

| Criterion | Tests |
| --- | --- |
| **AC-02-1** create with name, currency, optional opening balance and date; no IBAN or card field; a member sees but does not create | E2E: `[amounts become exact minor units] EUR 1250.00 is sent as 125000` and its seven sibling cases (`EUR 0.07`, `EUR 1250`, `EUR -45.50`, `JPY 5000`, `KWD 1500.000`, `CLF 1.2345`, `EUR 90071992547409.91`); `an account without an opening balance sends neither opening member and shows 0.00`; the journey `accounts journey on the real stack` (steps `the empty state`, `create accounts until the limit is used`). Fields: `the tab order is skip link, header, navigation, rename controls, the four fields, submit` lists exactly Name, Currency, Opening balance, Opening date. Field errors: `[field errors send nothing]` (15 cases: empty name, name of only spaces, 81 characters, no currency, amount with no date, date with no amount, not a number, too many decimals in EUR, 0.001 in EUR, trailing zeros, decimals in JPY, four decimals in KWD, beyond the range, date in the wrong format, date that does not exist). Double submit: `a double submit sends one request and exposes the unavailable state`. Markup: `names render as literal text, never as markup (M342-04 b)`. Server 400: `[refusals and failures use fixed messages] a 400 shows one fixed message and keeps what was typed`. Member: `[the member view is read-only]` all cases, `[the list fails closed and readable]`. Vitest: `accounts/form-model.test.ts` [name rules] [validateCreate] [the currency re-check (G1 Story 2a)]; `api/ledger.test.ts` [createAccount]; `api/tenancy.test.ts` [parseOwnRole] [fetchOwnRole]. Server role: Integration `TenancyPipelineIntegrationTests.Me_returns_exactly_Owner_as_the_role_of_the_jit_provisioned_owner` and `.Me_returns_exactly_Member_as_the_role_of_a_seeded_member` (binding run: CI). |
| **AC-02-2** limit 2; a third account is refused with a message that names the limit; the list shows "2 of 2" | E2E: journey step `the account beyond the limit is refused with the real 409` (real 409, alert text, 2 accounts, "2 of 2", form keeps the typed name, focus stays on the submit control); `a 409 names the limit of the server, not one of the page` (limit 5); `another tab created the account first: the refusal is shown and the list is reloaded`; `a limit of null shows the use alone`. Vitest: `accounts/alert-view.test.ts` `names the limit of the server in a limit refusal` and `writes the limit use as text`; `api/ledger.test.ts` [parseLimitRefusal] `reads only code and limit`; `accounts/accounts-boundary.test.ts` [R-W11: no limit in the screen source] (four cases); `api/ledger-contract.test.ts` `names the limit refusal code the client reads`. Server side stays #341's. |
| **AC-02-3** rename | E2E: `[rename] a rename succeeds and focus returns to the control with the new name`, `each rename control names its account, and only the name is editable`, `Cancel closes the form and returns focus to the rename control`, `an empty name is refused next to the field and sends nothing`, `a name of 81 characters is refused next to the field and sends nothing`, `a 404 closes the form, reloads the list and shows the fixed message`, `a 400 and a 403 stay in the rename form`; the journey steps `rename the first account to a canary name` and `a cancelled rename changes nothing`; `an account is created, renamed and a rename cancelled with the keyboard alone`. Vitest: `api/ledger.test.ts` [renameAccount] (`puts JSON to the fixed path of the account`, `makes no request for the id "%s" (M342-02 b)`, `maps a thrown fetch to a failure`); `accounts/form-model.test.ts` `sends the rename text exactly as typed`; `accounts/alert-view.test.ts` `maps the rename outcomes`. |
| **AC-02-4** a balance shown in its own currency | E2E: the exact-minor-units cases above (shown text `1,250.00 EUR`, `5,000 JPY`, `1,500.000 KWD`, `1.2345 CLF`); `a negative balance is shown as negative`; `[the member view is read-only] a member sees the list, the use and the statement, ...` (`1,250.00 EUR`, `5,000 JPY`). Vitest: `money/minor-units.test.ts` [R-W4: formatting and the wire]; `api/ledger.test.ts` `accepts a negative balance and a currency with another exponent`, `refuses an unknown currency code` (case of `refuses %s`). |

### Stories and scenarios

| Story and scenario | Tests |
| --- | --- |
| **1** The list shows each account with its balance and the limit use | Journey (after each create the item shows its balance and `.limit-use` reads the use); member case (two accounts, `2 of 2`); `[the list fails closed and readable]`. Vitest: `accounts/alert-view.test.ts` `writes the limit use as text`. |
| **1** No amount is converted or summed across currencies | E2E `[criterion 5: no amount is added across currencies] each account shows its own amount in its own currency and no combined value appears` (three accounts, two EUR and one JPY; the amounts found in main are exactly the three own amounts; `1,560.40` and any total/sum word absent). Vitest `accounts/no-cross-currency.test.ts` [G1 Story 1: no amount is converted or summed across currencies]: `scans a non-vacuous set of files`, `recognises the words of a cross-currency sum`, `strips comments but keeps code`, `holds no total, sum, exchange rate or reduce in the shipped code`, `shows each balance through formatMoney with the currency of that same account`. |
| **1** The limit use is text, not colour alone | `another tab created the account first: ...` (`1 of 2`, then `2 of 2`, read as text from `.limit-use`); `LIMIT_REACHED_SENTENCE` asserted in the journey. Reading order by a screen reader: manual (below). |
| **1** An empty space says so and shows the limit | Journey step `the empty state` (path `full`: the empty-list text, the submit control, `0 of 2`); `AXE: accounts, empty space, owner`. |
| **1** A negative balance is shown as negative | E2E `a negative balance is shown as negative`; `[R-W3: the typed amount ...]` negative cases in `money/minor-units.test.ts`. |
| **1** With no limit the page shows the use alone | E2E `a limit of null shows the use alone`; Vitest `api/ledger.test.ts` `reads a null limit and an empty list`. |
| **1** Reachable from the navigation and declares itself | Nav entry: `the tab order is skip link, header, navigation, ...` (link `Accounts`), journey navigation step. One h1 and the document title: journey (`heading level 1 "Accounts"`), `names render as literal text ... ` (`toHaveTitle('Accounts – Decisya')`), every `axe: accounts, ...` row (an h1 is awaited first). Route registration: `audited-pages.test.ts`. Focus on the h1 after a push navigation: E2E `[criterion 1: the h1 takes focus after a push navigation to Accounts] clicking the Accounts link in the Primary navigation focuses the level-1 heading` (signs in, lands on `/`, clicks the link, asserts the h1 is visible and focused). |
| **1** A signed-out visitor is not shown the page | E2E `a signed-out visitor sees the sign-in prompt and no account request is sent`; `a user whose plan lacks the key sees the denial page and no ledger request is sent`. |
| **1** The page fails closed and readable (403, 429, 5xx, network) | E2E `[the list fails closed and readable]`: `a 401`, `a 403`, `a 429`, `a 500`, `an aborted request`, `a body that is not an account list` (fixed message, no `SECRET DETAIL`, no list). Vitest `api/ledger.test.ts` `fails the whole list for an unusable body, a non-JSON body and a thrown fetch`, `treats a timeout as a failure`; `accounts/alert-view.test.ts` `maps the list failures`. |
| **2** The owner creates an account with an opening balance | Journey step `create accounts until the limit is used` (the exact body, the XSRF header, status 201, focus on the new heading, balance text, the use); exact-minor-units cases (form cleared in `an account without an opening balance ...`). |
| **2** The opening balance is optional | E2E `an account without an opening balance sends neither opening member and shows 0.00`; Vitest `api/ledger.test.ts` `sends neither opening member without an opening balance`; `form-model.test.ts` `accepts a name and a currency with no opening balance`. |
| **2** The currency's own exponent is used | The exact-minor-units E2E cases (JPY, EUR, KWD, negative EUR); `money/minor-units.test.ts` `round-trips at least 1000 seeded cases for exponent %i` (0, 2, 3, 4); `api/ledger.test.ts` `writes the exponent-specific amounts the form computed`. |
| **2** A form error is shown next to its field and sends nothing | E2E `[field errors send nothing]` (each case asserts the `.field-error` text, `aria-invalid`, the accessible description, focus on the field and no POST). Vitest `form-model.test.ts` `puts focus on the first invalid field in form order`, `reports both pairing errors independently of each other`. |
| **2** A name is shown exactly as typed and never run as markup | E2E `names render as literal text, never as markup (M342-04 b)`; Vitest `[S-c: the SPA source holds no script-injection or storage construct]` in `static-rules.test.ts`; `form-model.test.ts` `accepts markup as an ordinary name`. |
| **2** The server refuses the input | E2E `a 400 shows one fixed message and keeps what was typed`; `accounts/alert-view.test.ts` `maps the create outcomes`. |
| **2** A double submit sends one request | E2E `a double submit sends one request and exposes the unavailable state`. |
| **2** No field asks for an IBAN, a card or an account number | E2E tab-order test (exactly four fields and the submit control); `money/money-rules.test.ts` `finds no number input in the accounts screen`. |
| **2a** The typed amount becomes exact minor units (R-A2; AC-02-1, AC-02-4) | E2E `[amounts become exact minor units]` (seven rows of the table plus the 2^53-1 case); Vitest `money/minor-units.test.ts` [R-W3: the typed amount becomes exact minor units (G1 Stories 2 and 2a)], [R-W3: parse and format round trip] (`round-trips at least 1000 seeded cases for exponent %i`, `covers both signs and several magnitudes in the generated set`), [R-W4: formatting and the wire] (`accepts a wire amount only as a safe-integer number`, `converts to the wire only inside the range, and writes an integer`). |
| **2a** More decimal places than the currency has is refused | E2E `[field errors send nothing]` cases `too many decimals in EUR`, `0.001 in EUR`, `decimals in JPY`, `four decimals in KWD`; `[R-W3 ...]` `too-many-decimals` rows in `minor-units.test.ts`; `alert-view.test.ts` `writes the decimal-places text`. |
| **2a** Trailing zeros beyond the exponent are refused, not trimmed | E2E case `trailing zeros in EUR`; `minor-units.test.ts` row `['EUR', 2, '12.500', 'too-many-decimals']`. |
| **2a** Amounts a float would corrupt stay exact | E2E `EUR 90071992547409.91 is sent as 9007199254740991` and `an amount beyond the range`; `minor-units.test.ts` rows for `90071992547409.91` and its negative. |
| **2a** Changing the currency re-checks the typed amount | E2E `changing the currency checks the typed amount again`; Vitest `form-model.test.ts` [the currency re-check (G1 Story 2a)] `reports too many decimals when 5000.50 meets JPY, and nothing when it meets EUR`, and `M342-01 b: converts again at submit with the current currency, never a cached result`. |
| **2a** No floating-point arithmetic on amounts | `money/money-rules.test.ts` [R-W2: no floating-point construct in the amount code]: `scans a non-vacuous set of files`, `finds no %s`, `finds the number conversion exactly once, in toWireAmount`, `finds exactly one lint-disable comment, with its reason`, `still names the R-W1 file globs in the lint config`; and the seeded round trip above. |
| **3** The server refuses a third account and names the limit | Journey step `the account beyond the limit is refused with the real 409`; `a 409 names the limit of the server, not one of the page`. The announcement without moving focus: the alert role and `toBeFocused` on the submit control in both. |
| **3** The page already tells me before I try | Journey (`LIMIT_REACHED_SENTENCE` visible at `used >= limit`, form still reachable); `AXE: accounts, limit refusal shown`. |
| **3** The limit value comes from the server | `a 409 names the limit of the server, not one of the page` (limit 5); `accounts-boundary.test.ts` [R-W11] `has no numeric literal on a line that mentions the limit`, `builds the limit text from its argument only`. |
| **3** Another tab created the second account first | E2E `another tab created the account first: the refusal is shown and the list is reloaded`. |
| **4** The owner renames an account | See AC-02-3 (`a rename succeeds and focus returns to the control with the new name`). |
| **4** Each rename control names its account | E2E `each rename control names its account, and only the name is editable`; the tab-order test (`Rename Everyday`, `Rename Travel`). |
| **4** A rename can be cancelled with the keyboard | E2E `Cancel closes the form ...`; journey `a cancelled rename changes nothing` (Escape); the keyboard-only test. |
| **4** A rename error is shown next to the field | E2E `an empty name is refused ...` and `a name of 81 characters is refused ...` (rename). |
| **4** The account is gone or not mine | E2E `a 404 closes the form, reloads the list and shows the fixed message`. |
| **4** The currency is not editable here | E2E `each rename control names its account, and only the name is editable` (one input, the currency as text). |
| **5** The role comes from the caller's own membership | Vitest `api/tenancy.test.ts` `is owner for membership.role "Owner"`, `never exposes the tenant: the result is one of two strings`, `reads /api/tenancy/me with a timeout and no onForbidden`, `reads a member as not-owner`, `treats status %i as not-owner` (401, 403, 404, 429, 500, 503), `treats an unusable body, a network error and a timeout as not-owner`. E2E `[the member view is read-only]`: `an answer with no membership`, `a role in the wrong case`, `a 500`, `an aborted request` (`... leaves the list shown and no write control`). Server: the two Integration role cases (binding run: CI). |
| **5** The role value is never kept | Journey step `nothing about the accounts is kept on the device` (the secrets list includes `Owner`: address, title, cookies, local and session storage, IndexedDB); `device-storage-allowlist.test.ts` (six cases). |
| **5** A member sees the list and no create or rename control | E2E `a member sees the list, the use and the statement, and no control in the page or the tab order`; `AXE: accounts, two accounts, member`. |
| **5** An owner is not shown the member statement | E2E `an owner is not shown the member statement`. |
| **5** No write control while the role is unknown | E2E `a role lookup that never answers shows the list with no write control meanwhile` and the four lookup-failure cases above. |
| **5** A member's write is refused by the server anyway | E2E `a write 403 shows the owner-only message and reads the role again`; `a 403 re-fetches the manifest once and turns the page into the denial page when the key is gone`; `a 400 and a 403 stay in the rename form`. |
| **6** Zero axe violations in every state (seven) | `AXE: accounts, empty space, owner`; `AXE: accounts, two accounts, owner`; `AXE: accounts, two accounts, member`; `AXE: accounts, create form with field errors`; `AXE: accounts, rename form open`; `AXE: accounts, limit refusal shown`; `AXE: accounts, list request failed`. Vitest `audited-pages.test.ts` [the audited list covers the accounts screen in every state (#342, R-W14)]: `names seven distinct states`, `audits /accounts in the state %s`, `audits no other state of /accounts`. Binding run pending (both browsers). |
| **6** Every step by keyboard alone | E2E `the tab order is skip link, header, navigation, rename controls, the four fields, submit` (also asserts an outline on every stop); `an account is created, renamed and a rename cancelled with the keyboard alone`. No trap: the order test passes through twelve stops. |
| **6** Every field has a name and its error is tied to it | `[field errors send nothing]` (`aria-invalid` and `toHaveAccessibleDescription` per case); the tab-order labels (Name, Currency, Opening balance, Opening date). Format text: E2E `[criterion 4: the format hints are visible before any error] the currency, balance and date fields are described by their visible hints` (no `.field-error` present; each field has `HINT_CURRENCY`, `HINT_BALANCE`, `HINT_DATE` as its accessible description and the hint text is visible). Code change that came with it: `HINT_CURRENCY` in `src/accounts/messages.ts`, wired by `aria-describedby` in `CreateAccountForm.tsx`. |
| **6** Outcomes are announced | `getByRole('alert')` in the 400, 403, 409, 500, 404 cases; journey (focus on the new heading, on the rename control). No outcome announced twice: E2E `[criterion 2: no outcome is announced twice] a create and a rename announce nothing; the limit refusal is announced once, also after the reload` (a MutationObserver on live regions: nothing logged after a create or a rename; exactly one entry, the limit text, after the 409 and the list reload; one alert in the DOM). This proves the DOM announces once; what a screen reader speaks stays in the manual check. |
| **6** The list is a structure a screen reader can navigate | The `.account` items with `h3` and the rename names, and the axe rows. Headings: E2E `[criterion 3: the heading levels never skip]`, one test per state, `<state>: levels are 1 first, rise by at most one, and match the page` for all seven `ACCOUNTS_STATES` (first heading is h1, each level at most one above the previous, exact level sequence per state). The axe tags do not include `heading-order`, so this test is the check. Reading by a screen reader: manual. |
| **6** Zoom and reflow at 320 CSS pixels | E2E `the list and the forms need no horizontal scrolling at 320 CSS pixels`. |
| **7** No account data in the address, title or storage | Journey step `nothing about the accounts is kept on the device` (positive anchor first: the canary heading is visible; canary, created names, `1,250.00`, `1250.00`, `125000`, `Owner` absent from the address, title, `context.cookies()`, localStorage, sessionStorage, IndexedDB; cookie names inside the allowlist). Vitest `legal/device-storage-allowlist.test.ts`; `static-rules.test.ts` `has no ... web storage` (the S-c rules); `accounts-boundary.test.ts` `has no console call, no document title and no inline style in the accounts or money code`. |
| **7** Every write carries antiforgery | Journey (`hasXsrfHeader` on each POST, the refused POST and the PUTs); E2E exact-minor-units cases and `a rename succeeds ...` (header on every observed write); Vitest `api/ledger.test.ts` `posts JSON with the explicit content type and the minor units as an integer`. Own origin and accounts routes only: `accounts-boundary.test.ts` `calls fetch only under src/api`, `static-rules.test.ts` `holds no http or https URL other than the SVG namespace`, `holds no protocol-relative URL`, and the fixed paths in `api/ledger.test.ts`. |
| **7** Account data is not cached by the page | Journey step `leaving the page and returning asks the server again` (waits on the new request); Vitest `api/ledger.test.ts` `keeps no state between calls (nothing is cached)`. |
| **7** Static rules hold | `static-rules.test.ts` [S-c], [no third-party URL ...], [S-d]; `money/money-rules.test.ts` [R-W2]; `accounts-boundary.test.ts` [R-W10]. |
| **8** Test data exists for every state | Journey (owner user and a second, other user from `accountsOwnerFor` / `otherAccountsOwnerFor` in `e2e/support.ts`, path chosen by `choosePath`); the stubbed states in `e2e/ledger-stubs.ts` (`reachAccountsState`) for the seven axe states and the member. Contents of the seeded data are not checked by a test here. |

### NFR-88 and NFR-89

| Criterion | Tests |
| --- | --- |
| **NFR-88** axe, keyboard, screen reader on the account screens | The seven `AXE: accounts, ...` rows; the three keyboard and reflow E2E tests; `audited-pages.test.ts` [R-W14]. Screen reader and visible-focus spot check: manual (below). The `outline` check in the tab-order test is an automatic aid only. |
| **NFR-89** no account data in the address, title or device storage; antiforgery on every write; fixed error messages | Journey device-state step, `leaving the page ...` step and antiforgery assertions; `names render as literal text ...`; `[refusals and failures use fixed messages]` and `[the list fails closed and readable]` (`SECRET DETAIL` never shown); `accounts/alert-view.test.ts` [the fixed messages of D5]; `api/ledger.test.ts` [M342-02 a: hostile members never reach a prototype]. |

### G3 MUSTs

| MUST | Tests |
| --- | --- |
| **M342-01** (a) R-W1 to R-W6 | R-W1 and R-W2: `money/money-rules.test.ts` [R-W2] (`still names the R-W1 file globs in the lint config`); R-W3: `money/minor-units.test.ts` (1000 seeded cases per exponent 0, 2, 3, 4); R-W4: `[R-W4: formatting and the wire]`; R-W5 and R-W6: `money/currency-table.test.ts` and the contract class below. |
| **M342-01** (b) minor units computed again at submit | `accounts/form-model.test.ts` `M342-01 b: converts again at submit with the current currency, never a cached result`; E2E `changing the currency checks the typed amount again` (`500050` sent after JPY and back to EUR). |
| **M342-01** (c) own exponent per account; unknown code fails the list | `api/ledger.test.ts` `refuses %s` (`an unknown currency code`, `a lower-case currency`, `a balance currency that differs from the account`); `money/currency-table.test.ts` `answers null for a code it does not hold, never a guess`. |
| **M342-01** (d) drift checks fail on a missing or empty file and are not vacuous | .NET (Contract): `SpaCurrencyTableTests.The_spa_currency_table_equals_the_server_table_in_both_directions`, `.The_comparison_is_not_vacuous`, `.A_missing_table_file_fails_the_check`, `.An_empty_table_file_fails_the_check`; `SpaLedgerClientLockTests.The_lock_file_holds_the_sha256_of_the_committed_ledger_document`, `.A_crlf_checkout_of_the_document_gives_the_same_hash_as_an_lf_checkout`, `.A_missing_source_file_fails_the_check`, `.An_empty_source_file_fails_the_check`. Results: 4 of 4 and 4 of 4 passed (2026-12-06, see Run state). Vitest twins: `money/currency-table.test.ts` `equals the server table, codes and exponents, in both directions`, `is not vacuous`; `api/ledger-contract.test.ts` [the lock file] `holds the SHA-256 of the document, UTF-8 bytes with CRLF read as LF`, `is read, and not empty`. |
| **M342-02** (a) hostile members | `api/ledger.test.ts` [M342-02 a: hostile members never reach a prototype] (`parses a list whose account and body carry __proto__ and constructor members`, `does not treat an inherited member as present`). |
| **M342-02** (b) canonical UUID before a path | `api/ledger.test.ts` [renameAccount] `makes no request for the id "%s" (M342-02 b)` (`..`, `%2e%2e`, `a/b`, upper-case UUID, empty, space, `/../x`, `?x=1`); `refuses %s` (`an upper-case id`, `a path-like id`). |
| **M342-02** (c) `apiFetch`, JSON content type, antiforgery on each write | `api/ledger.test.ts` `posts JSON with the explicit content type ...`, `puts JSON to the fixed path of the account`; `accounts-boundary.test.ts` `calls fetch only under src/api`; journey `hasXsrfHeader` on every POST and PUT. |
| **M342-02** (d) only `code` and `limit` are read | `api/ledger.test.ts` [parseLimitRefusal] `reads only code and limit`; `accounts/alert-view.test.ts` `names the limit of the server in a limit refusal`; E2E `SECRET DETAIL` cases (400, 500, list 500). |
| **M342-02** (e) `parseOwnRole` | `api/tenancy.test.ts` (see Story 5); E2E `a role in the wrong case`. |
| **M342-03** pagehide and pageshow (Medium) | E2E `[nothing stays in the page after it enters the back-forward cache (M342-03)] pagehide clears the data synchronously and pageshow loads the session again` (canary name, `1,250.00` and the e-mail address absent after `pagehide`; a new `GET /bff/me` and a new list request after `pageshow`). Both browsers: binding run pending. |
| **M342-04** (a) names as text only; no console call | `accounts-boundary.test.ts` `has no console call, no document title and no inline style in the accounts or money code`; `static-rules.test.ts` [S-c]. |
| **M342-04** (b) markup, `onerror` and U+202E names; no dialog | E2E `names render as literal text, never as markup (M342-04 b)` (three names, no `b` or `img` in the list, `dialogs` empty; the CSP-violation monitor comes from the shared fixture). |
| **M342-04** (c) NFR-89 checks after the data exists | Journey step `nothing about the accounts is kept on the device`. |
| **M342-05** (a) positive anchors | Journey: the canary heading visible before the storage read; the other user's list 200 and `.limit-use` visible before the absence checks; `waitForRequest` in the no-cache step. Pinned: `accounts-journey.test.ts` `proves a fact only through prove(), and checks the sets at the end`. |
| **M342-05** (b) observe, never fulfil | `accounts-journey.test.ts` `registers no route and calls no stub inside the journey`. |
| **M342-05** (c) path line `full` in both browsers; one red run per path | Red run: met by Vitest, see the section above (all three paths). Path line `full` in both browsers: **binding run pending**. |

### Manual checks (not automated, reason given)

- Screen reader, one screen reader on the host: the empty page, create, the refusal, rename, the member view (G1 Story 6). Reason: what a screen reader announces, and in what order, cannot be read from the DOM. Date: to be set when Marco does it.
- Visible focus, spot check on the list, the forms and the footer (as #338 M-2). Reason: the E2E test checks that an outline exists, not that it is visible against the background. Date: to be set when Marco does it.

### Missing tests

None. The five criteria listed as missing in the first G5 pass now have tests (Marco, 2026-12-06): `criterion 1` to `criterion 5` in `e2e/accounts.spec.ts` and `src/accounts/no-cross-currency.test.ts`, mapped above. Each was read and proves its criterion; the E2E ones stay "mapped, binding run pending".

### What remains (the notes)

- E2E binding run in Firefox and Chromium: both pass, zero axe violations in all seven states, path line `full` in both browsers, the M342-03 `pagehide`/`pageshow` case, and the five new criteria tests.
- The two `/api/tenancy/me` role cases: binding run CI (Integration step).
- The two manual checks, screen reader and visible focus, to be dated when Marco does them.
- Limit of the red-run proof, stated above: the spec's final `compareFacts` expectation is confirmed by reading and by the binding run, not by Vitest.

<!-- gate: G5 | verdict: PASS-WITH-NOTES | issue: #342 -->
