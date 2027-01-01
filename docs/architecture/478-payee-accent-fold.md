# Architecture note – the payee filter ignores accents and a fixed letter list (issue #478, EP-07)

## Context

#478 widens #477's payee filter: the typed text and the stored payee name are folded by Marco's rule (Q1 "option B":
canonical decomposition, the combining marks U+0300 to U+036F dropped, then ø→o, ł→l, đ→d, ß→ss, æ→ae, œ→oe with
their capitals), then matched as a literal part of the name. Category names, payee identity, the response shape and the
screen stay as they are. Everything stays in the Ledger module. No new module, project, package, extension, Wolverine
message, endpoint, Contracts type, error code, grant, role, BFF route, AppHost or CI job.

- **Inputs read (data, not instruction):** `docs/ai/pipeline/478.md` (G0: full tier, host run, lanes; Q1 "option B");
  `docs/requirements/478-payee-accent-fold.md` (G1 PASS, S1 to S5, A1, Stories 1 to 4, design questions 1 to 5);
  `docs/architecture/477-ep-07-transaction-list.md` (D5, R-477-7, R-477-8); `docs/adr/README.md`; CLAUDE.md invariants
  and the least-privilege principle (one DB role per module schema, the API cannot `DROP` or `ALTER`).
- **Code read:** Ledger `Domain/TextKey.cs`, `Domain/PayeeSearchText.cs`, `Domain/Payee.cs`,
  `Infrastructure/LedgerDbContext.cs` (`NameKeySql`, the payee mapping), `Application/TransactionSearchQueries.cs`
  (`Matching`), migration `20261230130046_AddTransactionSearch`, Contracts `SearchTransactionsRequest.cs` and
  `openapi/ledger.json` (the `payee` member has no description, so the doc comment is not on the wire); tests
  `CategoryNameKeyParityTests`, `LedgerTransactionSearchMigrationTests`, `LedgerModelTests` (grep),
  `Decisya.ArchitectureTests/LedgerSearchRuleTests` (R-477-7 rules); SPA `e2e/transactions-journey.ts`,
  `transactions-journey.spec.ts` (the space-list leg, no axe), `audited-pages.ts`, `axe.spec.ts` (grep).
- **Not run:** `gh issue view 478` (no shell). The scope comes from the brief, the manifest and G1.

**Result in one line:** the payee key becomes a new stored generated column `payees.search_key`, computed by the
database from built-in immutable functions only (`normalize`, `regexp_replace`, `lower … COLLATE "pg_c_utf8"`,
`translate`, `replace`), mirrored in .NET by a new payee-only fold for the typed text and pinned by a parity sweep on
real Postgres. Postgres computes it for every existing row when the column is added, so there is no backfill code and
no cross-tenant write. The old `payees.name_key` column goes; categories keep `TextKey` and `name_key` unchanged. Verdict:
**PASS-WITH-NOTES**. One PR, no ADR, **no decision for Marco** (nothing touches `deploy/postgres` or needs an extension).

## C4 excerpt

```mermaid
flowchart LR
  spa["Decisya.Web (no code change)<br/>e2e: + audited state transaction-list-folded"] -->|"POST /api/ledger/transactions/search (unchanged)"| bff["Decisya.Bff (no change)"]
  bff -->|Bearer| ep
  subgraph led["Decisya.Modules.Ledger"]
    ep["Endpoints: TransactionSearchInput (unchanged)"]
    q["Application: TransactionSearchQueries.Matching<br/>(SearchKey.Contains; empty key matches nothing)"]
    dom["Domain: PayeeSearchFold (new, payee only)<br/>PayeeSearchText (uses it), Payee.SearchKey (renamed)<br/>TextKey + CategoryName (unchanged)"]
  end
  pg[("postgres ledger<br/>payees.search_key (new, generated, stored)<br/>payees.name_key (dropped)<br/>categories / subcategories.name_key (unchanged)")]
  ep --> q --> dom
  q -- "one SELECT, tenant filter (unchanged)" --> pg
```

The container view is unchanged.

## The design question: where the fold is computed and stored

| Option | Least privilege | One rule, no drift | Existing payees | `Contains` and index | Size |
| --- | --- | --- | --- | --- | --- |
| (a) `unaccent` behind an immutable wrapper | **Fails:** `CREATE EXTENSION` is beyond the module and migrator practice; a custom rules file (the stock rules fold þ, ð, ligatures and more, against G1's "Þór / thor" row) means a file in the Postgres image (`deploy/postgres`). `unaccent()` is `STABLE`, so the wrapper lies about immutability | the dictionary lives outside the code; .NET still needs a mirror for A1 | generated column, fine | same | large; back to Marco |
| (b) key computed in .NET, written by the application | fine for new rows; the backfill of every space's payees is either a cross-tenant .NET job (invariant 1: an `[AllowCrossTenant]` audited admin handler) or SQL, which is a second implementation anyway | every payee write path must remember to set it (EP-05 rename later); rows inserted by SQL or tests get none | needs a backfill step | same | medium |
| **(c) chosen:** a stored generated column from **built-in** immutable functions, mirrored in .NET for the typed text, pinned by a parity sweep | **fine:** no extension, no new object kind, no grant; the migrator role adds a column as it did in #477 | the database owns the stored key for old and new rows with no write path involved; the needle mirror is pinned by R-478-2 (the #460 / #477 pattern, widened to a code-point sweep) | **by construction:** Postgres computes the column for every row when it is added | same as #477: literal `strpos`/escaped `LIKE` over the space's payees, no trigram (no extension) | small |
| (c') (c) plus an SQL function `ledger.payee_search_fold(text)` used for the needle too (`HasDbFunction`) | a new object kind in the schema and an `EXECUTE` grant question | the strongest, one definition | same | needle folded in the DB; A1 needs an extra SQL guard | medium; rejected for size, the parity sweep covers the drift risk |

## D1 – The stored key (`LedgerDbContext`, backend-dev)

A new constant beside `NameKeySql` (which stays, for categories and sub-categories):

```csharp
/// <summary>The payee search key (issue #478, G1 Q1 B): NFD, marks U+0300..U+036F dropped, pg_c_utf8 lower,
/// ø ł đ → o l d, ß æ œ → ss ae oe, NFC. The same function as PayeeSearchFold.Fold.</summary>
private const string PayeeSearchKeySql =
    "normalize(replace(replace(replace(translate(" +
    "lower(regexp_replace(normalize(name, NFD), '[\\u0300-\\u036F]', '', 'g') COLLATE \"pg_c_utf8\"), " +
    "U&'\\00F8\\0142\\0111', 'old'), U&'\\00DF', 'ss'), U&'\\00E6', 'ae'), U&'\\0153', 'oe'), NFC)";
```

- Every function is built in and `IMMUTABLE`; the pattern is a constant, never input. The SQL source stays ASCII
  (`U&` escapes). G4 may change the spelling (for example `translate` with the 112 marks instead of the regex) only if
  R-478-2 passes and the order below is kept.
- **Order, on both sides:** canonical decomposition → drop U+0300..U+036F → simple lowercase → the list (lower-case
  letters only; the capitals arrive lowered: Ø→ø, Ł→ł, Đ→đ, Æ→æ, Œ→œ, ẞ→ß) → NFC. Consequences G1 relies on: İ
  decomposes to I + U+0307 and becomes "i"; Ǿ to Ø + U+0301 and becomes "o"; Đ (U+0110) and Ð (U+00D0) stay
  different letters; the final NFC recomposes kana, Hangul and other marks outside the range, so "か" does not find
  "が" and "がんこ" stays distinct from "かんこ".
- Mapping: `payee.Property(p => p.SearchKey).HasColumnName("search_key").IsRequired()
  .HasComputedColumnSql(PayeeSearchKeySql, stored: true);` — **stored** (Postgres 18 makes an unmarked generated column
  virtual). No index on it, no length limit, no check constraint: the key may be longer than the name (80 "ß" give 160
  "s", G1 question 5).
- **Why a new column name, not a new expression on `name_key`:** `name_key` means the `TextKey` fold everywhere else
  in the module; keeping the name for another function invites the drift R-477-7 guards. EF also emits a clean drop
  and add for a renamed property, where changing a computed expression in place is provider-dependent.
- `Payee.NameKey` becomes `[Sensitive] public string SearchKey { get; private set; } = string.Empty;` with the doc
  "the payee filter's match column (issues #477, #478), computed by the database from Name; never written here".
  Payee data (Strictly confidential): it is deleted with its row and never leaves the server (no DTO carries it).

## D2 – The typed text (`Domain`, backend-dev)

```csharp
namespace Decisya.Modules.Ledger.Domain;

/// <summary>The payee search fold (issue #478, G1 Q1 B), used only by the payee filter; category names keep
/// <see cref="TextKey"/>. The same function as payees.search_key. Input must already be validated.</summary>
internal static class PayeeSearchFold
{
    internal static string Fold(string validated);
    // Normalize(FormD); drop chars U+0300..U+036F; ToLowerInvariant(); replace ø→o, ł→l, đ→d, ß→ss, æ→ae, œ→oe;
    // Normalize(FormC).
}
```

- `PayeeSearchText.TryCreate` keeps its validation and its limit on the **typed** text (S5: 80 scalars, 160 UTF-16
  units, after trimming, before folding) and builds `Key` with `PayeeSearchFold.Fold(trimmed)` instead of `TextKey.Fold`.
  The folded key is never trimmed or length-checked again.
- **A1:** `Key` may be empty (a text of marks only). `PayeeSearchText` gains `internal bool MatchesNothing =>
  Key.Length == 0;`. An empty key is a valid filter (200), never a 400 and never "no filter".
- `TransactionSearchQueries.Matching`: if `payee.MatchesNothing`, `matching = matching.Where(t => false)`; else the #477
  predicate with `p.SearchKey.Contains(key)`. Still one statement; an empty page still runs Q3's existence checks, so a
  foreign id still answers 404 exactly as with any other payee text that matches nothing. Without this branch,
  `Contains("")` would match every payee (`strpos(x, '') = 1`), the widening A1 forbids.
- `TextKey`, `CategoryName`, `NameKeySql` for categories and sub-categories, and every category handler stay
  byte-for-byte unchanged (S1).

## D3 – Migration and deploy SQL (main session)

- `dotnet ef migrations add FoldPayeeSearchKey` (Ledger; CLI and VS 2026 PMC, the #477 commands with this name) and the
  idempotent script `deploy/sql/ledger/<ts>_FoldPayeeSearchKey.sql`. Expected `Up`: `DropColumn name_key` on
  `ledger.payees`, `AddColumn search_key` (text, not null, the computed SQL, stored). `Down`: the reverse, re-adding
  `name_key` with `NameKeySql`. `HasPendingModelChanges()` false after.
- **Existing payees (Story 2):** adding a stored generated column rewrites `payees` and computes the key for every row
  of every space, inside the migrator's DDL. No data migration code, no application write, no tenant filter bypassed,
  no `[AllowCrossTenant]`. Before the first deploy the rewrite and its exclusive lock are trivial.
- **Grants:** none change. `payees` keeps its table-level grants across a dropped and an added column; the API role
  never writes a generated column. No extension, no `deploy/postgres`, no `deploy/compose`, no migrator change.

## Public surface and breaking changes

| Surface | Change | Who is affected |
| --- | --- | --- |
| `POST /api/ledger/transactions/search` `payee` | behaviour widens (G1 behaviour change); wire shape, codes, limits unchanged | the SPA (no code change); people who relied on "Cafe" not finding "Café" (no external user yet) |
| `SearchTransactionsRequest` doc comment on `Payee` | text only: "matched ignoring case, Unicode form, accents (U+0300 to U+036F) and the letters ø ł đ ß æ œ" | none; `ledger.json` carries no description for it, so no contract or SPA re-lock |
| `payees.name_key` → `payees.search_key` | schema change inside Ledger; internal | module tests only; EP-05 rename gets the new key for free; EP-12 wipe: nothing new |
| `Payee.NameKey` → `Payee.SearchKey` | internal member rename | module tests |

**No breaking change** of a public surface. Contracts types, `LedgerErrorCodes` (39) and the OpenAPI document are
unchanged.

## Decisions

- **D1** stored generated `payees.search_key` from built-in immutable SQL; `name_key` dropped from payees. No ADR.
- **D2** `PayeeSearchFold` in .NET for the typed text only; an empty key matches nothing. No ADR.
- **D3** one Ledger migration; existing rows keyed by Postgres on column add; no grant, no extension. No ADR.

**No ADR is needed:** no earlier ADR or invariant changes. Invariant 1 holds (every read through the tenant filter, no
cross-tenant write, the new column inherits the row's `tenant_id`); ADR-0005 holds (nothing crosses a module); the
least-privilege principle holds (no extension, no grant, no role change).

## Decision points for Marco

None. Option (a) would have been one (extension, `deploy/postgres`); the chosen design needs neither.

## Architecture-test rules to add or change

Owner: test-engineer (G4 fix-up for the renamed member and the amended rules, then G5). A new custom rule gets a red and
a green fixture and is proven red first.

| # | Rule | Assemblies / files | Test class |
| --- | --- | --- | --- |
| R-478-1 (amends R-477-7) | **Two folds, kept apart.** `TextKey.Fold` and `PayeeSearchFold.Fold` are the only Ledger members that call `string.Normalize`, `ToLowerInvariant` or `ToLower`. `TextKey.Fold` is called by exactly `CategoryName`; `PayeeSearchFold.Fold` by exactly `PayeeSearchText`. Red fixtures: `CategoryName` calling `PayeeSearchFold`; a third type calling `Normalize`. | Ledger | `LedgerSearchRuleTests` |
| R-478-2 | **Parity sweep on real Postgres.** `PayeeSearchText` key equals the stored `payees.search_key` for: every G1 row of Stories 1 to 3 in NFC and NFD; every code point U+0300..U+036F after "a"; the twelve list letters alone and in words; ẞ, Ǿ, İ, ı, Þ, ð, Ð; and a sweep of each scalar of U+0020..U+052F, U+1E00..U+1FFF, U+3040..U+30FF and U+AC00..U+D7A3 (controls, surrogates and noncharacters left out), each alone and followed by U+0301, inserted in one statement (not one round trip each). A difference is stop-and-report, never an exclusion. The #460 category parity test stays as it is. | Ledger | `PayeeSearchKeyParityTests` (new; the #477 payee case moves here from `CategoryNameKeyParityTests`) |
| R-478-3 (amends R-477-8) | **Model.** `payees.search_key` is a stored generated column with exactly `PayeeSearchKeySql`, not null; `payees` has no `name_key`; `categories.name_key` and `subcategories.name_key` keep `NameKeySql`; payee indexes unchanged (`ux_payees_tenant_name`); the last Ledger migration is `FoldPayeeSearchKey`; `HasPendingModelChanges()` false. | Ledger | `LedgerModelTests` |
| R-478-4 | **Migration with existing data (Story 2).** At `AddTransactionSearch`, two spaces each hold "Café Noord" (NFC), "João" (NFD), "Søren Straße" and transactions on them; after `FoldPayeeSearchKey` and the migrator role step, each space's search for "cafe", "joao", "soren strasse" finds its own lines only; payee ids, names (ordinal, character for character) and every transaction row are unchanged; `decisya_ledger` grants equal the before list. | Ledger, migrator | `LedgerPayeeFoldMigrationTests` (new; the #477 migration test's `name_key` probe keeps checking its own step) |
| R-478-5 (extends R-477-6) | **Personal data.** `PersonalDataLogRule` covers `Payee.SearchKey` instead of `NameKey`; `PayeeSearchFold` exposes nothing to `LedgerLog` or `LedgerTelemetry`. | Ledger | `PersonalDataLogRuleTests`, `LedgerPersonalDataTests` |

**SPA (frontend-dev, the one E2E case of G1 Story 4):** a new Layer-1 audited state `transaction-list-folded` in
`e2e/transaction-list-stubs.ts` (the stub answers one line "Café Noord" to a search whose body is exactly
`{ "payee": "cafe" }`), added to `TRANSACTION_LIST_STATES` in `e2e/audited-pages.ts` (8 → **9**) and to `axe.spec.ts`,
with its count pin in the audited-pages test; zero axe violations (WCAG 2.2 AA tags) in Firefox and Chromium. The
server fold itself is proven by integration (G5), not by this stub. The real-stack journey is unchanged. No SPA source
change.

## G4 order by lane

| Order | Owner | Delivers |
| --- | --- | --- |
| 1 | backend-dev | `Domain/PayeeSearchFold.cs` (new), `Domain/PayeeSearchText.cs` (fold, `MatchesNothing`, doc), `Domain/Payee.cs` (`SearchKey`), `Application/TransactionSearchQueries.cs` (predicate and A1 branch), `Infrastructure/LedgerDbContext.cs` (`PayeeSearchKeySql`, mapping), Contracts `SearchTransactionsRequest.cs` (doc comment only) |
| 2 | main session | `dotnet ef migrations add FoldPayeeSearchKey` (+ Designer, snapshot) under `src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/Migrations/` and `deploy/sql/ledger/<ts>_FoldPayeeSearchKey.sql`; `dotnet build -warnaserror` |
| 3 | test-engineer (G4 fix-up, then G5) | the rename in `tests/Modules/Decisya.Modules.Ledger.Tests/**` (`CategoryNameKeyParityTests`, `LedgerModelTests`, `LedgerPersonalDataTests`, `LedgerSchemaIntegrationTests`, `LedgerTransactionAuditTests`, `LedgerTransactionSearchMigrationTests` as needed) and `tests/Decisya.ArchitectureTests/LedgerSearchRuleTests.cs`; then R-478-1 to R-478-5 and the behaviour tests |
| 4 | frontend-dev | `src/Decisya.Web/e2e/transaction-list-stubs.ts`, `audited-pages.ts`, `axe.spec.ts`, the audited-pages count test |

Lane limits as #477: backend-dev writes no `tests/**`, `deploy/**` or migration and runs no `dotnet ef`; nobody changes
a csproj, `Directory.Packages.props`, the BFF, the migrator, `deploy/postgres` or `deploy/compose`. No contract re-lock.

**Stop-and-report points for G4:**
- Postgres refuses the expression in a generated column (not immutable), or the regex range does not drop exactly
  U+0300..U+036F.
- EF emits anything other than a drop of `name_key` and an add of `search_key` (for example an in-place
  `ALTER … SET EXPRESSION` through raw SQL, or a non-stored column).
- `SearchKey.Contains` translates to `ILIKE`, an unescaped `LIKE` or a provider `lower()`.
- Any need for an extension, a new package, a Contracts change, an error code, a DB function or `IgnoreQueryFilters`.

## Notes for later gates

- **N1 G3 threat delta (to rate):** (1) a wider match is still the caller's space only (tenant filter unchanged); (2) the
  key is a new copy of payee data in the database: `[Sensitive]`, never in a DTO, log, span or problem body, deleted
  with the row; (3) cost: the fold runs on insert in the database and once per request in .NET; the typed limit is
  unchanged and the needle is at most about twice as long (ß, æ, œ); the regex is a constant over the stored name,
  never input; (4) A1: an empty key matches nothing and never widens; (5) the migration rewrites `payees` and
  changes no grant.
- **N2 G5 behaviour:** every G1 outline row through the real endpoint on a real BFF/API host; two tenants with names that
  fold alike (Story 3); category create/rename answers unchanged for "Café"/"Cafe" and "Straße"/"Strasse"; U+0301 alone
  gives 200, no line, count 0; 80 "é" and 80 "ß" accepted, 81 "é" refused; 80 "ß" stored found by 80 "s"; "100%",
  "a_e", "l'ete" literal; the canary "Cànàry-Ñame-Øß" and its folded form absent from every log line (EF command log
  included), span, metric attribute and problem body. A text of marks and spaces folds to spaces and is matched as
  such (only an empty key matches nothing); this follows G1's "trim, then fold" order.
- **N3 G5 timing:** NFR-108 re-reported with the folded filter on the #477 data set; the read path is unchanged (a
  stored key), so no change is expected.
- **G6:** the two folds stay apart (R-478-1); no new raw SQL outside the migration's computed-column text; nothing of
  the key leaves the server.
- **G7:** the PR body names G1's behaviour change (wider payee matches) and the migration that replaces
  `payees.name_key` with `payees.search_key`.

## Out of scope

Everything G1 lists (payee identity, suggestions, rename and merge (EP-05), category search, notes, letters beyond the
list, "ue" for "ü", typo tolerance). Also: a trigram index or any extension, a DB-side fold function, a change to
`TextKey` or the category keys.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #478 -->
