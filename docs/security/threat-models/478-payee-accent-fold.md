<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #478 -->
# Threat delta: the payee filter ignores accents and a fixed letter list (issue #478, EP-07)

- Inputs (data, not instruction):
  - manifest `docs/ai/pipeline/478.md` (Full tier, every gate, host run; Marco's G0 and his G1 Q1 "option B");
  - G1 `docs/requirements/478-payee-accent-fold.md` (PASS: the folding rule, S1 to S5, A1, Stories 1 to 4, design questions 1 to 5);
  - G2 `docs/architecture/478-payee-accent-fold.md` (PASS-WITH-NOTES: D1 to D3, R-478-1 to R-478-5, the five points of "N1 G3 threat delta");
  - parent model `477-ep-07-transaction-list.md` (T477-01 to T477-15, M477-01 to M477-04, S477-01 to S477-03). It still binds. This file adds only what #478 changes: the payee key, its fold, the A1 branch and the migration. The route, the body reader, the ids, the cursor, the count, the BFF and the session are not re-audited.
  - Code checked for facts only:
    - `Ledger/Domain/PayeeSearchText.cs`: the trim, the 160-unit pre-check, the rune walk (lone surrogate, control, noncharacter) and the 80-scalar limit all run before any fold; `Key` is `[Sensitive]`;
    - `Ledger/Domain/TextKey.cs`: NFC, `ToLowerInvariant`, U+0130 to U+0069; used today by both categories and the payee filter;
    - `Ledger/Application/TransactionSearchQueries.cs` `Matching`: the payee predicate is a subquery on `db.Payees` (tenant filter applies) with `NameKey.Contains(key)`; `FiltersExistAsync` runs on every empty page;
    - `Ledger/Domain/Payee.cs`: `Name` and `NameKey` are `[Sensitive]`; payees are never updated or deleted;
    - `Ledger/Infrastructure/LedgerDbContext.cs`: `NameKeySql` is shared by payees, categories and sub-categories; `payees.name_key` is a stored generated column with no index;
    - `Decisya.Infrastructure.Migrator/MigrationRunner.cs`: module grants are re-applied at table level (`REVOKE ALL ON ALL TABLES IN SCHEMA` then `GRANT … ON ALL TABLES IN SCHEMA`), so a dropped and an added column need no grant of their own;
    - `tests/Decisya.Api.Tests/Authentication/LedgerEndpointPostgresTests.Search.cs` `Canary_values_leave_no_trace`: the payee canary is ASCII ("Zzcnry477 Payee"), so its raw and folded forms are the same string today (see M478-02).
- Mode: threat delta before code. Per my brief, no shell command and no git command were run, so the branch diff was not listed; the inputs above come from the manifest and the G1 and G2 notes. G6 lists the diff.
- Level: ASVS 5.0 Level 2. V6 and V7 (Level 3) are not engaged: no authentication, cookie or session change. Ids are at section level, as in the parent model; check them against the official 5.0 text before copying them into a compliance artefact.
- Ids: T478-xx (threats), M478-xx (MUSTs), S478-xx (SHOULDs). R-478-1 to R-478-5 are G2's rules.
- Dependency audit: no output was given in my brief, so it is **reported missing**. #478 adds no package, extension or DB function (G2), so this does not change G3. G6 needs the orchestrator's `dotnet list package --vulnerable --include-transitive` and `npm audit` (from `src/Decisya.Web`) output.
- Key change: none in scope (G0 to G2 name no trust file, `lock.*` or `usage.project_id`). G6 confirms it with the diff.
- Reviewer: security-reviewer agent, 2027-01-01, G3. Reads only; no network fetch; the manifest is not edited.
- Correction 2027-01-01 (from G4's tests, checked against G1 S5 and `PayeeSearchText.TryCreate`): M478-03 (c) had listed 80 "é" in NFD (160 typed scalars) as an accepted needle. It is over the 80-scalar limit on the typed text, so it is refused with 400 `ledger.payee_filter_invalid`; 80 "é" in NFC is accepted. The security intent (no input reaches a 500) is unchanged, and no rating or verdict changes.

## Verdict

**PASS-WITH-NOTES.** No High is left without a mitigation, and nothing blocks G4.

- **The wider match stays inside the space.** The payee predicate remains a subquery on `db.Payees`, which the tenant filter covers. A stored generated column can read only its own row. So `search_key` cannot mix spaces, and names that fold alike in two spaces stay apart (T478-01).
- **Option (c) is the least-privilege choice.** It needs no extension, no DB function, no grant, no backfill code and no `[AllowCrossTenant]`. Postgres computes the key for old rows inside the migrator's DDL. The migrator re-applies grants at table level, so the grant list is unchanged by construction (T478-02).
- **One evidence gap to close:** today's canary is ASCII, so "raw and folded" are the same string and a folded-form leak would go unseen. M478-02 requires G1's accented canary and lists each form to search for.
- **A1 is sound as designed.** An empty key is `WHERE false`, so it cannot widen, and the empty page still runs the existence checks, so a foreign id still answers the one 404. A needle of marks and spaces folds to spaces and matches payees that hold a space. That stays within the caller's own space, and it returns no more than having no payee filter does (T478-06, S478-02).
- **No residual for Marco.** R-460-HOUSEHOLD and T477-10 still cover search cost. The longer key and needle are bounded by a constant factor.

## Data flow and trust boundaries (what changes)

```mermaid
flowchart LR
  subgraph TB1["Browser (unchanged)"]
    ui["payee text in the POST body only"]
  end
  subgraph TB2["Decisya.Bff (unchanged)"]
    bff["antiforgery, rate limit"]
  end
  subgraph TB3["Decisya.Api process"]
    in["PayeeSearchText.TryCreate: validate the typed text (unchanged)<br/>then PayeeSearchFold.Fold (new; TextKey no longer used here)"]
    q["TransactionSearchQueries.Matching:<br/>MatchesNothing → WHERE false (new)<br/>else db.Payees.Where(SearchKey.Contains(@key)) through the tenant filter"]
  end
  subgraph TB4["Postgres, ledger schema"]
    py[("payees.search_key (new, stored, generated from the row's own name)<br/>payees.name_key (dropped)")]
    cat[("categories / subcategories.name_key (unchanged)")]
    mig["migrator role: FoldPayeeSearchKey DDL<br/>drop + add column, table rewrite, grants re-applied"]
  end
  ui --> bff -- Bearer --> in --> q
  q -- "bound parameter only" --> py
  mig -. "DDL, not the API role" .-> py
```

- **TB3:** new is one pure function over text that has already been validated. It takes no input-controlled pattern.
- **TB3 to TB4:** the read path is unchanged except for the column name. New is a DDL step under the migrator role, with no application write path. The key is a second copy of the payee name (Strictly confidential) in the same row, so it is deleted with that row.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T478-01 | The wider match across spaces (G2 N1 point 1) | I, E | Names that fold alike in two spaces ("Café Søren" / "Cafe Soren") show another space's lines or count. Or G4 rebuilds the payee predicate as a join or raw SQL on `search_key` that escapes the tenant filter. | High (inherent) | The predicate stays a `db.Payees` subquery (tenant filter); no `IgnoreQueryFilters` or raw SQL (R-477-1, `CrossTenantQueryRule`); a generated column reads only its own row; `ux_payees_tenant_name` unchanged. Bound by M478-01 | V8.2, V14.2 | Mitigated by design; M478-01 |
| T478-02 | Migration `FoldPayeeSearchKey` and the key for existing payees (G2 N1 point 5, D3) | T, E | The key for existing rows is filled by a cross-tenant application job, or by SQL that grants the API role more (a write, `ALTER`, `EXECUTE` on a new function). Or the column becomes writable, virtual (the Postgres 18 default) or nullable. | Low (DDL only, migrator role, pre-deploy; table-level grants re-applied by `MigrationRunner`) | D3: Postgres computes the stored column on add; no backfill code, no `[AllowCrossTenant]`, no extension, no function; R-478-3, R-478-4. Bound by M478-04 | V8.2, V13.2, V15.2 | Mitigated by design; M478-04 |
| T478-03 | The folded key as a new copy of payee data (G2 N1 point 2) | I | The folded form (different from the raw text once accents or list letters are in it) reaches a log line, scope, exception, span, metric attribute, problem body, the EF command text or a DTO. Today's canary is ASCII, so a leak of the folded form would pass the canary test unseen. | Medium (inherent: spending patterns are personal data) | `PayeeSearchText.Key` and `Payee.SearchKey` are `[Sensitive]`; R-478-5 (`PersonalDataLogRule` on `SearchKey`); no DTO carries the key; values are bound parameters (M477-02 (b)). Bound by M478-02 | V16.2, V14.2 | Mitigated by design; M478-02 |
| T478-04 | The needle as a pattern after folding (G2 stop point) | T | The fold or the new column name changes EF's translation to `ILIKE`, an unescaped `LIKE`, a provider `lower()` or client evaluation, so that `%`, `_` or `\` act as wildcards or the space's payees load into memory. | Low (own space only; result integrity) | The fold emits only letters of the input minus the dropped marks, plus `o l d s a e`; it never creates `%`, `_` or `\`; `SearchKey.Contains(key)` as `strpos` or escaped `LIKE`; G1 "100%", "a_e", "l'ete" rows. Bound by M478-03 (a) | V1.2, V2.2 | Mitigated by design; M478-03 |
| T478-05 | A1: an empty folded key (G2 N1 point 4) | I, T | `Contains("")` is `strpos(x, '') = 1`, so without the branch a text of marks only matches every payee. An early return for the empty key could also skip `FiltersExistAsync`, so a foreign id would no longer take the same path as an unknown one. | Low (own space only) | D2: `MatchesNothing` gives `matching.Where(t => false)` in the same statement, then the existence checks. Bound by M478-03 (b) | V2.2, V8.2 | Mitigated by design; M478-03 |
| T478-06 | A needle that folds to spaces only (G2 N2: "marks and spaces … matched as such") | T | U+0301 U+0020 U+0301 trims to itself and folds to " ", which matches every payee name holding a space. | Low (own space only; a subset of the unfiltered list; G1 rule followed as written) | G2 N2 names the behaviour; **S478-02** pins it in G5 | V2.2 | Accepted by design; S478-02 fix-now |
| T478-07 | Input that breaks a fold (G2 N1 point 3) | D, I | `Normalize(FormD)` or `ToLowerInvariant` throws on the needle, or the database expression raises on a stored name that `PayeeName` accepts (an astral scalar, a noncharacter, a long NFD expansion). A 500 writes an exception log on a route that carries personal data. A failure on insert breaks transaction creation for that payee. | Low (validation unchanged and before the fold; the built-ins take any valid UTF-8; the old `name_key` already ran `normalize` over the same names) | The #477 validation order; R-478-2 inserts the sweep as stored names. Bound by M478-03 (c) | V2.2, V15.3, V16.5 | Mitigated by design; M478-03 |
| T478-08 | Drift between the two folds, or across Unicode versions (G1 question 2) | T | The .NET fold and the Postgres expression differ for some scalar today, or after a .NET runtime or Postgres upgrade changes the Unicode tables. Stored keys computed under older tables go stale (a stored generated column is not recomputed on upgrade). | Low (false negatives or false positives in the caller's own space only; no cross-space path) | R-478-2 code-point sweep on real Postgres, run by the integration suite on every PR (image and SDK bumps included); R-478-1 keeps the folds apart; **S478-01** (backlog) for upgrades after the first deploy | V15.2 | Mitigated for now; S478-01 |
| T478-09 | Cost of the longer key and needle (G2 N1 point 3) | D | Canonical decomposition and the two-letter replacements make the key and the needle longer than the name. | Low (the typed limit is unchanged, so the needle is at most about three times the typed text; the key is similar; the fold runs once per request and once per insert; the regex is a constant over the stored name and never takes input; no new index) | T477-10 and S477-03 stand; NFR-108 re-reported (G2 N3) | V2.4, V15.2 | Accepted (R-460-HOUSEHOLD) |
| T478-10 | The table rewrite of `payees` (G2 N1 point 5) | D, T | Adding a stored generated column rewrites `payees` under an exclusive lock. Or drop and add run as two steps, leaving a window in which the model reads a missing column. | Low (pre-deploy, synthetic data; EF applies a migration in one transaction) | D3; the idempotent script from the same migration; R-478-4. Bound by M478-04 | V15.2 | Mitigated by design; M478-04 |
| T478-11 | Category keys changed by mistake (S1) | T | `CategoryName` or the category `NameKeySql` picks up the new fold, so that "Cafe" and "Café" collide and a category create or rename answers differently. | Low (integrity within the space) | R-478-1 (each fold has exactly one caller type); R-478-3 (the category columns keep `NameKeySql`); the G1 Story 3 category scenario | V15.3 | Mitigated by design |

The Postgres server log (T477-14, S477-02) is unchanged: the folded needle is a bound parameter like the raw one, and the same backlog line covers it. Not applicable: V3, V4, V5, V6, V7, V9, V10, V11, V12, V17 (no browser, route, file, authentication, session, token, crypto or transport change).

## MUSTs (bind G4 and G5 in this issue)

**M478-01 (T478-01; fix-now): the folded match sees only the ambient space.**
G4 backend-dev (`TransactionSearchQueries.Matching`); G5 (Api real host, the search isolation tests).
- G1 Story 3 as written: spaces A and B with "Café Søren" and "Cafe Soren", with transactions on the same dates. For each space and each of "cafe soren" and "café søren", every item and the `count` belong to the caller's space only.
- "João" only in space B: space A's answer for "joao" is byte-identical (apart from `traceId`) to its answer for a text that matches nothing anywhere.
- The payee predicate is still a `db.Payees` subquery. The R-477-1 ban on `IgnoreQueryFilters`, raw SQL and `EF.Constant` holds for the search path.

**M478-02 (T478-03; fix-now): neither the typed text nor its folded form leaves the request.**
G4 backend-dev (`PayeeSearchFold`, `PayeeSearchText`, `Payee.SearchKey`); G5 (the NFR-107 canary test, the captured-SQL test, `PersonalDataLogRuleTests`, `LedgerPersonalDataTests`).
- (a) The canary run of M477-02 (a) adds G1's non-ASCII canary payee "Cànàry-Ñame-Øß". It is stored on a line and sent as the filter in NFC and again in NFD, on a 200, a 400 (`ledger.payee_filter_invalid`, the canary plus U+0001) and a 404.
- (b) The canary list holds every form of it, each searched separately (ordinal-ignore-case does not fold accents):
  - the raw text in NFC and in NFD;
  - the #477 fold `cànàry-ñame-øß`;
  - the #478 fold `canary-name-oss`.

  No log record (EF Core and hosting included, every level), scope, exception, span, event, metric attribute, problem body or header holds any of them. The test computes the expected folded form as a literal, not by calling the production fold.
- (c) In the captured `CommandText` of the search statement, none of those forms appears. The folded needle is in the parameter values, and the statement reads `search_key`.
- (d) R-478-5 as written. No DTO, Contracts type or OpenAPI member carries `SearchKey`.

**M478-03 (T478-04, T478-05, T478-07; fix-now): the folded needle is matched literally, an empty key matches nothing, and no input reaches a 500.**
G4 backend-dev (`PayeeSearchFold`, `PayeeSearchText`, `TransactionSearchQueries`); G5 (Api host cases, the captured-SQL test, `PayeeSearchKeyParityTests`).
- (a) **Literal.**
  - The captured payee predicate is `strpos(<search_key>, @p) > 0`, or a `LIKE` whose parameter the provider escapes. It is never `ILIKE`, an unescaped `LIKE`, a provider `lower()` or client evaluation.
  - G1's "100%", "a_e" and "l'ete" rows, plus `%`, `_` and `\` alone, are matched literally on the real host.
- (b) **A1.**
  - U+0301 alone, and U+0301 U+0300 together, each answer 200 with `items: []` and `count: 0`, and the captured statement has no payee parameter.
  - The same filter with space B's `accountId` answers the one 404, byte-identical (apart from `traceId`) to an unknown id. With an own `accountId` that has rows, it answers 200 empty.
- (c) **No 500.**
  - Every M477-03 (b) refusal case still answers 400 before the fold.
  - These needles are accepted and never write an exception log: 80 "ß", 80 "é" in NFC, and 80 astral scalars. 81 "é" in NFC and 80 "é" in NFD (160 scalars) are refused with 400 `ledger.payee_filter_invalid` (G1 S5: the limit counts the typed text), never a 500.
  - These are stored as payee names through the real create endpoint, then found or not found without a 500: an astral scalar, a scalar whose NFD is three code points and is not recomposed (for example U+FB2C), and, if `PayeeName` accepts it, U+FDD0.
  - 80 stored "ß" is found by 80 "s" (G1).

**M478-04 (T478-02, T478-10; fix-now): the migration keys existing payees in DDL only and grants nothing new.**
Main session (the migration and `deploy/sql/ledger/<ts>_FoldPayeeSearchKey.sql`); G5 (`LedgerModelTests`, `LedgerPayeeFoldMigrationTests`, `LedgerRoleIntegrationTests`).
- R-478-3 and R-478-4 as written: two spaces with pre-change data; each space finds only its own lines; payee ids, names and every transaction row are unchanged.
- `role_table_grants` for the Ledger role are equal before and after the migration and after a re-run. No new extension, no new function in the `ledger` schema, no `EXECUTE` grant.
- An `UPDATE` of `payees.search_key` by the API role fails with SQLSTATE 428C9. `payees.name_key` no longer exists. The column is stored, not virtual.
- `Up` is one drop and one add in the migration's single transaction. The idempotent script comes from the same migration. `Down` restores `name_key` with `NameKeySql`.

## SHOULDs

| Id | Item | Disposition |
| --- | --- | --- |
| S478-01 | **Unicode drift on upgrades (T478-08).** The first-deploy upgrade runbook should run two steps after any Postgres major upgrade (and any minor upgrade whose notes change Unicode tables or `pg_c_utf8`): re-run R-478-2 against the upgraded server, and recompute the stored keys (a no-op `UPDATE payees SET name = name` per space under the migrator, or a rewrite). The same holds for #460's category `name_key`, whose unique index makes a stale key a uniqueness bug, not only a search miss. | **backlog**: one #243 line at G7, as an input to the deploy runbook work |
| S478-02 | **Pin the spaces-only needle (T478-06).** A G5 case: U+0301 U+0020 U+0301 answers 200 with exactly the payees that hold a space (never the lines without a payee, never a 500). This records G2 N2's behaviour so that a later change to it is deliberate. | **fix-now** (Low; a few lines in a test file this PR changes) |

S477-02 and S477-03 stand unchanged; #478 needs no new #243 line for them.

## Residual for Marco

None needs acceptance in this issue. Marco already accepted, in Q1, that results widen and that the fixed letter list is Decisya's to maintain. A later change to the list is a new migration that recomputes `search_key`, with the same DDL-only pattern. After the first deploy, that change takes its own G3 for the table rewrite's lock.

## G2's five points, rated

| # | Point | Rating | Needs |
| --- | --- | --- | --- |
| 1 | The wider match is still the caller's space only | High inherent (T478-01) | **MUST** M478-01 |
| 2 | The key is a new copy of payee data | Medium inherent (T478-03) | **MUST** M478-02 |
| 3 | Cost: the fold, the longer needle, the constant regex | Low (T478-09); the fold's robustness Low (T478-07) | **MUST** M478-03 (c) |
| 4 | A1: the empty key matches nothing | Low (T478-05) | **MUST** M478-03 (b) |
| 5 | The migration rewrites `payees` and changes no grant | Low (T478-02, T478-10) | **MUST** M478-04 |
| added | The spaces-only needle | Low (T478-06) | S478-02 fix-now |
| added | Unicode drift across upgrades | Low (T478-08) | S478-01 backlog |
| added | The ASCII canary cannot see a folded-form leak | part of T478-03 | **MUST** M478-02 (a), (b) |

## Notes for G4, G5 and G6

- Stop and return to G2 and G3 if G4 needs any of the following:
  - an extension, a DB function, `HasDbFunction`, raw SQL in the search, `IgnoreQueryFilters` or `EF.Constant`;
  - a non-stored `search_key`;
  - an application backfill;
  - a grant or migrator change;
  - any use of `PayeeSearchFold` outside `PayeeSearchText`, above all for payee identity or find-or-create (S2).
- `PayeeSearchFold` should be a plain character walk. If G4 uses a `Regex`, it must be a constant character class (linear time), never built from input.
- G6 checks:
  - M478-01 to M478-04 and S478-02, mapped by test name;
  - the captured SQL of the payee predicate and of the A1 branch;
  - `[Sensitive]` on `SearchKey` and on `Key`;
  - the computed-column text equals G2's `PayeeSearchKeySql` (or a spelling that R-478-2 proves), in the model, the migration and the idempotent script;
  - `Directory.Packages.props`, the lock files, `package.json`, `package-lock.json`, `deploy/postgres` and `deploy/compose` unchanged;
  - the dependency audit output from the orchestrator, clean.
- Documents checked for G3: the manifest and the G1 and G2 notes hold no IP address literal, e-mail address, secret, token prefix or private-key marker. This file holds none either.
- No High or Medium flaw in unchanged code needs reporting on its own.
