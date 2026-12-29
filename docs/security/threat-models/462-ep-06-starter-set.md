<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #462 -->
# Threat delta: the starter set, offered once (issue #462, EP-06, slice S3)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/462.md` (Full tier, every gate, host run; Marco's G0 and his G1 Q1 answers: four languages, the reviews hold only the merge);
  - G1 `docs/requirements/462-ep-06-starter-set.md` (PASS: the set, the rules, Stories 1 to 4);
  - G2 `docs/architecture/462-ep-06-starter-set.md` (PASS-WITH-NOTES: D1 to D5, the race table, R-462-1 to R-462-10, R-W47 to R-W49, the eight points under "G3 threat delta");
  - parent models `460-ep-06-categories.md` (M460-01 to M460-05, R-460-HOUSEHOLD, the S3 note) and `461-ep-06-categories-screens.md` (M461-01 to M461-05). Those still bind. This file adds only what #462 changes; the #460 API, the #461 screens and the BFF are not re-audited.
  - Code checked for facts only:
    - `Application/CategoryBooks.cs`: `EnsureAsync` absorbs only the `ux_category_books_tenant` 23505 and clears the tracker;
    - `Application/CategoryBookLock.cs`: one filtered `ExecuteUpdate`, returns the rows locked;
    - `Application/CreateCategoryHandler.cs`: ensure, lock, count, then `Withdraw` only while `Pending`, in the same transaction as the audit append;
    - `Domain/CategoryBook.cs`: `Withdraw` throws from any state but `Pending`;
    - `Endpoints/LedgerOwnerAuthorizationHandler.cs`: deny by default, server-side role, runs before any ledger query;
    - `Endpoints/CategoryEndpoints.cs`: `Ledger.Owner` through `RequireAuthorization(LedgerModule.OwnerPolicy)` per route;
    - `Endpoints/LedgerJson.cs`: `UnmappedMemberHandling.Disallow`, `AllowDuplicateProperties = false`, `RespectNullableAnnotations` and `RespectRequiredConstructorParameters` set;
    - `Audit.Contracts/AuditAction.cs`: codes end at 21;
    - `Decisya.Bff/RateLimiting/BffRateLimiterFactory.cs`: chained class and API limiters exist.
- Mode: threat delta before code. `git diff --name-only origin/main...HEAD` lists the manifest, the G1 and the G2 notes. `git status --porcelain` shows the manifest modified (the orchestrator's). No code exists yet.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are given at section level, as in the parent models; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T462-xx (threats), M462-xx (MUSTs), S462-xx (SHOULDs), R-462-FINAL (the residual for Marco). R-462-1 to R-462-10 without a letter are G2's architecture rules.
- Dependency audit: no output was given in my brief, so it is reported missing. #462 adds no package (G2, "Packages: none"), so this does not change G3. G6 needs the orchestrator's `dotnet list package --vulnerable --include-transitive` and `npm audit` (from `src/Decisya.Web`) output.
- Key change: none (no trust file, `lock.*` or `usage.project_id` in the diff).
- Reviewer: security-reviewer agent, 2026-12-29, G3. Reads only; no network fetch; the manifest is not edited.

## Verdict

**PASS-WITH-NOTES.** No High exists, and nothing blocks G4.

- **No new trust boundary.** The two `POST`s sit in the existing `/api/ledger` group: entitlement, membership gate, tenant filter, `Ledger.Owner`, BFF antiforgery and rate limit. They carry no id, so there is no object to point at another space. The only write target is the ambient space's own `category_books` row, through the tenant filter. The only request value is a closed four-value enum.
- **No free text arrives.** The 64 names are server constants. The SPA holds no copy, so the preview cannot drift from what the accept inserts.
- **The real risks are integrity under concurrency and failure:** a doubled or half-added set, a set added beside a member's fresh category, a limit passed, an offer reopened, or a 5xx or `40P01`. G2's design answers all of them with the class-0 lock that #460 proved, one transaction per answer, and `StarterOfferRule.IsOpen` as the only predicate. Five MUSTs turn this into evidence.
- **I found no gap in G2's design.** One SHOULD (S462-01, fix-now) extends #461's screen evidence to the offer. Of G2's eight points, every one rates Low except the race and the all-or-nothing write, which are Medium inherent and bound by MUSTs.
- **One residual for Marco, Low** (R-462-FINAL): an answer is final, the decline asks for no confirmation, and a member's first create also ends the offer. This is G1's product rule.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Browser (untrusted)"]
    sp["CategoriesPage + StarterSetOffer (owner only, display hint)<br/>language choice = component state; one reload per outcome"]
    cl["api/ledger.ts: acceptStarterSet(language), declineStarterSet()<br/>parseCategoryList fails closed on starterSet"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    bff["antiforgery on every non-safe verb, rate limit"]
  end
  subgraph TB3["Decisya.Api process"]
    ep["POST /category-starter-set/accept {language} (4 KiB, strict JSON)<br/>POST /category-starter-set/decline (no body read)<br/>Ledger.Owner before body and query"]
    h["Accept/Decline handlers: tenant precondition, EnsureAsync,<br/>class-0 lock, count, IsOpen, 16 inserts + book state + audit, one tx"]
    q["ListAsync: categories, then book (only when empty)<br/>starterSet = 64 constants or null"]
  end
  subgraph TB4["Postgres, role decisya_ledger / audit writer"]
    cb[("category_books: S, I, U; no DELETE<br/>starter_offer pending|accepted|declined|withdrawn")]
    cat[("categories, subcategories")]
    ar[("audit.audit_records: INSERT only<br/>+ codes 22, 23 in both checks (Audit migration)")]
  end
  sp --> cl -- "cookie + X-XSRF-TOKEN; language in body only" --> bff -- Bearer --> ep --> h
  h -- "class 0 first" --> cb
  h -- "same transaction" --> cat
  h -- "same transaction, ids only" --> ar
  q --> cb
  q -- "owners and members" --> bff
```

- **TB1 to TB3:** mechanisms unchanged. New are two owner-only writes with no id and one closed value, and a list answer member that every member of the space receives.
- **TB3 to TB4:** no grant change and no Ledger migration (R-462-10). The Audit migration widens two check constraints; the migrator runs it, never the API role.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T462-01 | Accept and decline: who may answer (G2 point 1) | E | A member, a non-member, or a `None`/`Invalid` tenant answers for the space. `Ledger.Owner` is left off one route, or the body is read and the state queried before the policy runs, so a member learns the offer state from 400/409 versus 403. A space's answer touches another space's book (BOLA through the ambient tenant). | Medium (inherent: an answer is permanent) | `RequireAuthorization(OwnerPolicy)` on both routes; the owner handler reads the server-side role, denies by default and runs before the endpoint; the group's entitlement and membership gate; no skip metadata (R-462-5); no id in route or body (R-462-6); the class-0 lock, the book load and the count go through the tenant filter. Bound by M462-01 | V8.2, V8.3, V8.4 | Mitigated by design; M462-01 |
| T462-02 | Cross-site answer, above all the bodiless decline | S, T | A page on another site makes the owner's browser `POST` the decline (it needs no body and no `Decisya-Confirm`), which ends the offer for good. | Low (BFF antiforgery on every non-safe verb; `SameSite=Strict`; CORS locked to the BFF origin) | BFF antiforgery; `X-XSRF-TOKEN` from `apiFetch`; `LedgerOpenApi` marks it required. Bound by M462-01 (d) | V3.5, V4.1 | Mitigated (existing); M462-01 |
| T462-03 | The accept body and the language value (G2 point 2) | T, D | A `names`, `tenantId` or `categories` member smuggles free text or another space into the accept. A lenient parse (`Enum.TryParse`, case-insensitive match, a number such as `1`, `pt-PT` mapped to `pt`) widens the closed set. The value is echoed in a problem body or log. A refusal runs after a query or a write. | Low (`LedgerJson` already refuses unknown and duplicate members, nulls and numbers for strings) | 4 KiB `LimitBody`; `LedgerJson.Options`; `StarterSet.TryParse` ordinal and exact over the four `StarterSetLanguages` constants; both 400s before any query; problem bodies with `code` only. Bound by M462-02 | V2.2, V4.1, V16.5 | Mitigated by design; M462-02 |
| T462-04 | All or nothing (G1 Story 1) | T | A failure between the first insert and the commit leaves part of the set, a set without its audit record, or the book `accepted` with no set. A caught exception still commits. The pre-approved two-save fallback commits between saves. A `23505`/`23503` is mapped to a 409, which hides a defect and leaves a partial state. | Medium (inherent: a half set is permanent, because the offer is then closed) | One transaction holds `EnsureAsync`, the lock, the 16 inserts, `book.Accept()` and the audit append. No `catch` in the accept; the fallback stays in that same transaction; `23505`/`23503` are not mapped and propagate (G2 step 6). Bound by M462-03 | V2.3, V15.3, V16.3 | Mitigated by design; M462-03 |
| T462-05 | Parallel accepts, declines and creates (NFR-103; G2 point 6) | T, D | Two accepts add two sets (in two languages). An accept and a create add the set beside a fifth or sixth category, or two "Food" entries. An accept and a decline both succeed. The `EnsureAsync` race ends in a 500. The new handlers add a wait edge and a `40P01`. A count runs before the lock is granted. | Medium (inherent) | Every participant ensures, then takes class 0, then counts (READ COMMITTED: each statement after the grant sees every earlier holder's commit). `IsOpen` refuses any held category even if a defect left the book `pending`. The accept's lock order equals a create's (class 0, own rows, audit). No account lock is taken. `EnsureAsync` absorbs only the book index's 23505. Bound by M462-04 | V15.4, V2.3 | Mitigated by design; M462-04 |
| T462-06 | The offer state as an oracle, and a false "open" (G2 point 5) | I, T | `ListAsync` reads the book before the categories, so a list shows the offer beside a just-created category, or an answered offer reads as open. The 409 tells "accepted", "declined" and "withdrawn" apart. | Low (the owner's own space; members already see the list) | G2's order: categories first, the book second, only when empty, so by I-1 a `pending` read can only be true. The parser fails a non-null `starterSet` with categories. One `starter_set_unavailable` body for every closed state. Bound by M462-04 (c) | V8.3, V15.4 | Mitigated by design; M462-04 |
| T462-07 | Members receive `starterSet` (G2 point 4) | I | Every member gets the 64 names and learns that the owner has not answered yet. | Low (constant product text, no personal data; the bit is about the member's own space, whose empty list the member already sees) | Owner-only answers on the server; the SPA shows no offer to `not-owner` or `unknown`. G2 rejected a server-side role filter (out of scope) | V8.2, V14.2 | Accepted by design (G2 D1) |
| T462-08 | Audit actions 22 and 23 and their migration (G2 points 7, 8) | R, T | An answer commits without its record, or a refusal writes one. A record holds the language, a name or a count. An action misses `IsLedgerAction`, so an empty subject or a `None` ambient passes. The migration drops a check and fails to re-add it, or lists a wrong code, so the closed set opens. | Medium (the audit is the only detector for R-462-FINAL) | `AppendAsync(entry, tx)` before commit; subject = book id only; `IsLedgerAction` widened; both checks list exactly codes 1 to 23; the migration runs in its transaction under the migrator, with F341-03's rollback wording. Bound by M462-05 | V16.3, V16.4, V13.2 | Mitigated by design; M462-05 |
| T462-09 | Language and names in telemetry, logs, errors, URLs (NFR-104) | I | The chosen language (a hint at the household's origin) or a name reaches a span tag, a metric, a log line, a problem body, a URL or an exception message. | Low | No `LedgerLog`/`LedgerTelemetry` member takes a language (R-462-9); `[Sensitive]` on the DTO names; fixed paths; the body only. Bound by M462-05 (b) | V16.2, V14.2 | Mitigated by design; M462-05 |
| T462-10 | Request volume: answers, list reads, SPA re-reads | D | Each refused answer still takes the class-0 row lock and writes `lock_version`, so a stream of 409s holds up the space's category writes. A stale offer loops `GET /categories` into a 429 that locks the person out of every screen. A double activation sends two answers. | Low (owner only; the space harms only itself; the BFF rate limit bounds it) | BFF rate limiter; G2's one `reload()` per outcome, no automatic retry, `aria-disabled` while in flight; a list with categories costs no extra statement. Bound by S462-01 and M461-03 | V2.4, V4.1 | Mitigated by design; S462-01 |
| T462-11 | The constant names, and a reviewer's change after G5 | T, D | A reviewed name carries a non-breaking space, an NFD sequence, a bidi or zero-width character, or repeats a key at its level. The accept then throws on `CategoryName.TryCreate` (a 500 for every owner), or stores a name that a user cannot type back. | Low | R-462-2 pins the 64 strings, NFC, U+0020 only, `TryCreate` with `Value` equal to the literal, unique keys; a change after G5 is its own commit and reruns it (G1 "Before merge"). React text in `<bdi>` (M461-01) | V2.2, V1.2 | Mitigated by design (R-462-2) |
| T462-12 | Finality (G1 "Final") | T, R | A stolen owner session or a mis-click on "No, thanks" declines for good; a member's first create withdraws the offer; there is no restore path. | Low (convenience only: the owner can type the 16 names; no category or transaction is lost) | Owner policy; antiforgery; `SameSite=Strict`; the in-flight guard; the offer text states finality; audit with actor. R-462-FINAL | V8.3, V16.3 | Accepted (R-462-FINAL, G1) |
| T462-13 | Strict `starterSet` parsing on the transactions page (G2 Q1 risk) | D | A malformed `starterSet` fails the whole list, so the transactions page shows "categories unavailable". | Low (needs a server defect; only for a space with no category) | Fail-closed parser (R-W49); the contract test deep-equals `ledger.json` (R-462-8) | V15.3 | Accepted by design (G2 D1) |

Not applicable: V5 (no file), V6, V7, V9, V10 (no authentication, session or token change), V11, V12 (unchanged), V17.

## MUSTs (bind G4 and G5 in this issue)

**M462-01 (T462-01, T462-02; fix-now): both answers keep the full authorization chain, and nobody but the owner learns or changes the offer state.**
G4 backend-dev (`CategoryEndpoints`, both handlers); G5 (`Decisya.Api.Tests`, `Decisya.Bff.Tests`, `EntitlementMarkerTests`).
- (a) R-462-5 as written: both routes carry `Ledger.Owner` and their `LedgerOperationMetadata`, with no `SkipTenantMembershipMetadata` or `NoEntitlementRequiredAttribute`.
- (b) On the real host, a member sends each of these to both routes and gets the same 403, with 0 ledger writes, 0 audit records and the offer still open: a valid accept body, an invalid language, an unknown member, a malformed body. A non-member and a `None` or `Invalid` tenant are refused before any ledger query (the unreachable-database host).
- (c) Two-tenant matrix: an accept and a decline in space A leave space B's book state, categories and audit count unchanged. B's offer is still open.
- (d) `Decisya.Bff.Tests`: an accept and a decline without `X-XSRF-TOKEN` give 403 and nothing is forwarded. The layer-1 E2E asserts the header on both answers and no `Decisya-Confirm`.

**M462-02 (T462-03; fix-now): the language is a closed, exact allow-list checked before any query, and nothing else rides in the body.**
G4 backend-dev (`Domain/StarterSet`, `CategoryEndpoints`); G5 (`StarterSetTests`, `Decisya.Api.Tests`).
- (a) `StarterSet.TryParse` compares ordinally against the four `StarterSetLanguages` constants. No `Enum.Parse`/`Enum.TryParse`, case folding or tag normalisation is used anywhere on the path. R-462-2's refusal list also covers `" en"`, `"en "`, `"1"`, `"English"` and `"pt_PT"`.
- (b) On the real host, with the database made unreachable, each case is refused with a 400: `{"language":1}`, `{"language":null}`, `{}`, `{"language":"en","names":[]}`, `{"language":"en","tenantId":"…"}`, a duplicated `language` member, a non-JSON content type and a body over 4 KiB. These give `body_invalid`, and `it`, `EN`, `de-CH`, `pt-BR` and `pt-PT` give `language_invalid`. The refusal comes before any query, so it cannot depend on the database.
- (c) Every problem body holds `code` only. None echoes the sent value.

**M462-03 (T462-04; fix-now): an accept adds the whole set with its record and its state change, or nothing.**
G4 backend-dev (`AcceptStarterSetHandler`); G5 (`Decisya.Modules.Ledger.Tests` fault matrix).
- (a) One `BeginTransactionAsync` holds `EnsureAsync`, the lock, every insert, `book.Accept()` and `AppendAsync(entry, tx)`. The handler has no `catch` that continues to the commit. If G2's fallback (two `SaveChangesAsync`) is taken, both run inside that same transaction, before the audit append.
- (b) G2's three faults (the `INSERT` into `ledger.subcategories` after part of the batch ran, `ThrowAfterAppendWriter`, `ThrowOnCommitInterceptor`), each for a space with no book row and for a space with a `pending` row. In each case there are 0 categories, 0 sub-categories and 0 audit records, the book is `pending` or absent, the offer is still open on the next list read, and a second accept then succeeds once.
- (c) The accept maps no `23505` or `23503` (G6 checks the source). A limit refusal at step 4 leaves no book row behind when none existed.

**M462-04 (T462-05, T462-06; fix-now): every answer serializes on class 0, the set is added at most once, and the offer is never shown or taken while closed.**
G4 backend-dev (both handlers, `CategoryQueries`, `StarterOfferRule`); G5 (NFR-103 matrices, `LedgerLockRuleTests`, `StarterOfferRuleTests`).
- (a) R-462-1 and R-462-3 as written. In both handlers the call order is: tenant precondition, `EnsureAsync`, `TakeAsync` equal to 1, book load, count, then `IsOpen`. `IsOpen` is the only offer predicate: no other comparison of `StarterOffer` decides an answer or the list.
- (b) G2's four matrices, 20 rounds each on fresh spaces, half with no book row and half with a `pending` row: 8 mixed-language accepts; accepts against 40 creates from an owner and a member; accept "English" against create "Food"; accept against decline. Each round gives exactly G1's outcomes, at most 5 categories, one set in one language, one audit record per success, 0 5xx and 0 `40P01`.
- (c) G1's three history rows (declined; accepted then all 4 deleted; a member's category created and deleted) each give no `starterSet` and a 409 to both answers. The 409 bodies for `accepted`, `declined`, `withdrawn` and "pending but holds a category" are byte-identical apart from `traceId`. `ListAsync` reads the categories before the book (G6 checks the source).

**M462-05 (T462-08, T462-09; fix-now): an answer leaves exactly one record of ids only, the audit catalog stays closed, and no language or name leaves the Ledger tables.**
G4 backend-dev (`AuditAction`, converter, `AuditWriter`, `AuditDbContext`, `LedgerTelemetry`, the DTO attributes); main session (the Audit migration and its script); G5 (`AuditModelTests`, `AuditWriterTests`, `AuditActionFamilyScanTests`, `PersonalDataLogRuleTests`, the NFR-104 canaries).
- (a) R-462-7 as written. The catalog checks list exactly codes 1 to 23, read from the database catalog after the migration, not only from the EF model. The migration and its `deploy/sql/audit` script drop and re-add both checks in one migration transaction, with F341-03's rollback wording.
- (b) One record per successful answer: subject = book id, the actor from the ambient caller, and no language, name or count in any column. No record for a refusal (400, 403, 409) or a failed accept.
- (c) NFR-104 canary: for an accept in each of the four languages, a decline and each refusal, neither the language code nor a distinctive starter name (for example "Rechnungen & Nebenkosten") appears in an audit column, a captured log record, an exception text, a span or span event, a metric tag, a problem body or a URL. R-462-9 holds.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S462-01 | **The offer's screen evidence (T462-10, T462-07).** R-W48 and R-W49 as written. Extend #461's tests to the offer: (a) `e2e/categories.spec.ts` counts exactly one list `GET` after each of the answer outcomes (204, 409, 429, 500, 401, 403) and no second write on a double activation, as in M461-03 (c). (b) `e2e/storage.spec.ts`: after a language change and after an accept, neither the chosen code nor a starter name is in `document.title`, `location.href`, `history.state`, `localStorage` or `sessionStorage`, as in M461-01 (c) (G1: the choice is not stored). (c) The member state `categories-member-offer-hidden` renders no offer control. | **fix-now** (Low; a few cases in test files this PR changes) |

Backlog: none.

## Residual for Marco (accepted by name at G7)

**R-462-FINAL (T462-12): the offer can end for good without the owner meaning it.** There are three paths:
- a mis-click on "No, thanks", which asks for no second confirmation (G1);
- a stolen owner session that declines;
- a member's first category, which withdraws the offer (A13).

No path restores the offer.
- **Prevented by:** the owner policy on both answers, BFF antiforgery, `SameSite=Strict`, the in-flight guard against a double activation, and the offer text that states the choice is final.
- **Detected by:** the audit records (`ledger.starter_set.decline`, `ledger.category.create`) with actor, book id, time and trace id. No alert is raised.
- **Contained by:** nothing technical. The owner can create the same 16 entries by hand within the limits. No category, transaction or amount is lost.
- **My recommendation: accept.** This is G1's "Final" rule and A13, both Marco's decisions. Risk: an owner who declines by mistake loses the one-step setup. A restore would need a support path or a new operation, which G1 excludes from scope.

T462-07 (members receive the set) and T462-13 (strict parsing) need no acceptance of their own: they are G2 design choices with no personal data and no effect outside the space.

## G2's eight points, rated

| # | Point | Rating | Needs |
| --- | --- | --- | --- |
| 1 | Owner-only `POST`s; authorization before the body and any query | Medium inherent (T462-01) | **MUST** M462-01 |
| 2 | Closed language enum before any query; 4 KiB strict body | Low (T462-03) | **MUST** M462-02 |
| 3 | Antiforgery on both | Low (T462-02); the BFF is the control | **MUST** M462-01 (d) |
| 4 | 64 constant strings to owners and members, as text in `<bdi>` | Low (T462-07, T462-11) | Accepted by design; R-462-2; M461-01 |
| 5 | The answer state as an owner-visible oracle of their own space | Low (T462-06) | **MUST** M462-04 (c) (one 409 body) |
| 6 | Class-0 serialization, no deadlock | Medium inherent (T462-05) | **MUST** M462-04 |
| 7 | Audit records with ids only | Medium (T462-08) | **MUST** M462-05 |
| 8 | No new grant, no `DELETE` | Low; R-462-10 proves it | Nothing beyond R-462-10 |

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs any of these: `IgnoreQueryFilters`, raw SQL, a Ledger migration or grant change, a new lock class, a retry, a mapped `23505`/`23503` in the accept, a server-side role filter on `starterSet`, a package, or a BFF, AppHost or configuration change. G2's four stop points stand.
- G6 checks:
  - G2's six G6 items;
  - the call order and the single transaction in both handlers (M462-03 (a), M462-04 (a));
  - `TryParse` ordinal over the constants, with no `Enum.Parse` (M462-02 (a));
  - the catalog checks read from the database and the migration's rollback wording (M462-05 (a));
  - R-462-1 to R-462-10, R-W47 to R-W49 and the M462 tests above, mapped by name;
  - `Directory.Packages.props`, the lock files, `package.json` and `package-lock.json` unchanged;
  - the dependency audit output from the orchestrator, clean.
- Documents checked for G3: the manifest and the G1 and G2 notes hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own.
