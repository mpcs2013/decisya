<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #373 -->
# Threat delta: postgres onto an 18-alpine rebuild with the OpenSSL and libxml2 fixes, or the fallback; redis rows before 2026-12-18 (#373, #325 S-3)

- Written 2026-12-01 by security-reviewer (G3, full tier), before G4. Marco's timing decision "G3 now, decide fallback" (manifest): this file rules on both postgres routes and the redis renewal, and drafts the texts. Marco picks the route by the date in ruling 4.
- **Scope.** Only the planned change:
  - the postgres pin (a rebuild, a re-pin to the head, or no change);
  - the 29 #347 entries in `exceptions.json` (10 postgres, 19 redis), and any new postgres entries;
  - the `deploy/tests/test_stackctl.py` caps.

  `image_scan.py`, `release_images.py`, ADR-0015/0022, `ci.yml`, the Compose files, `stackguards.py`, and the keycloak, caddy and libc6 entries do not change and are not re-audited.
- **Sources read (Read and Grep only; I ran no scanner and read no registry):**
  - the manifest; my #347 threat model (rulings, k5tls addendum, M-1 to M-6, O-1 to O-4); `docs/ai/pipeline/347.md` (G4 evidence on `b6972e11…`, including the XInclude importers);
  - #325's threat model (S-3, P-1, the `<CVE sentence>` per older id); `docs/ai/pipeline/325.md` :55-62;
  - ADR-0015 amendment item 3 (:89-98); ADR-0022 items 1-5;
  - `image_scan.py`: `approval_date` :208-219, `exception_errors` :222-295, `resolve_tag_state` :405-426, `_keeps_fixed_exception` :634-644, `evaluate` :647-699, constants :64-109 (`MAX_FIXED_EXCEPTION_DAYS` 30, `MAX_EXCEPTION_DAYS` 90);
  - `exceptions.json` (the 29 `#347` entries, all `added` 2026-11-26, `expires` 2026-12-18);
  - `test_stackctl.py` :718-747 (cap map `{"#347": "2026-12-18"}`, a 30-day span for **every** postgres and redis entry, no "dev-only");
  - `ContainerImages.cs` :14-15, :50, :87, :113 (pins only); `deployable-stack.md` :266-281 (the three exception classes).
- **Scan data.** I searched the three Grype v0.120.0 JSONs of 2026-12-01 (database built 2026-12-01T06:28:10Z): the match ids, namespaces, severities, fix states and versions, the artifact names and versions, and the NVD description and CVSS vector of every new libxml2 id. What I found:
  - postgres `b6972e11…` and `0115267a…` have the same 25 High rows;
  - redis `7958cfbb…` has the same 19 rows as on 2026-11-26.

  The registry and Alpine secdb facts are the orchestrator's (manifest), taken as data.

## Verdict

**PASS-WITH-NOTES.** G4 may start once Marco has decided D-1 to D-3 and approved the texts for his route (D-4). These facts decide the plan:

1. **What the script does with each row has not changed** (#347 ruling 1):
   - An `unknown` row is excepted by any active matching entry, whatever the tag state.
   - A `fixed` row is excepted only under item 3: the tag must be `unchanged`, the package `apk`, and the span 30 days or less.
   - **On postgres `b6972e11…` (tag moved), 15 of the 25 rows cannot be excepted today:** the 8 S-3 OpenSSL rows and the 7 libxml2 rows.
   - **The 4 rows of CVE-2026-107493 and -124709 join them** on the day Grype's database carries Alpine's 3.5.9-r2 fix. The #347 entries for these rows are then void, not lapsed. This can happen on any day before 2026-12-18, whatever this issue does (ruling 2.3).
2. **A rebuild probably will not fix OpenSSL in time (F-1).** In both images, libssl3 and libcrypto3 come from the Alpine base layer, and docker-library rebuilds do not upgrade them. Alpine listed 3.5.9-r1 on 2026-11-19, but the postgres rebuild of 2026-11-21 still ships 3.5.9-r0, and redis has not been rebuilt since 2026-11-11. libxml2 is installed by `apk add` at build time, so any rebuild picks up the newest libxml2. The likely shape of a rebuild before 2026-12-11 is "libxml2 fixed, OpenSSL not". Ruling 1 accepts that shape as a partial route A.
3. **Fallback B1 (re-pin to the head `0115267a…`) is the only route without a rebuild that meets the Done-when.** The image content is identical: PostgreSQL 18.7, Alpine 3.24.4, OpenSSL 3.5.9-r0, libxml2 2.13.9-r2. It is bookkeeping only, and it holds only while `18-alpine` stays at `0115267a…`. The tag has not moved for 10 days.
4. **Reachability of the six new libxml2 ids:**
   - Class (b), "loaded but the path is not reached", for CVE-2026-86140 (DTD validation) and -86142 (XPointer).
   - Class (a), "not present", for CVE-2026-11979: the bug is in the xmlcatalog tool, not the library. G4 confirms the tool is absent.
   - **Class (c), "reachable, but only by internal peers", for CVE-2026-86138, -86139 and -86143.** These are length overflows in parser, URI and output code. A database role that runs SQL XML functions may reach that code. The advisory text is one sentence per id, and nothing more is known about it (ruling 2.4).
5. **Redis: renew R-A in place under #373.** All 19 rows stay excepted, 9 to 13 of them under item 3 while `8.10.3-alpine` is unchanged.
6. **Expiry 2027-01-08 for every #373 entry.** This needs Marco's approval date D on or after 2026-12-09: `test_stackctl.py` caps every postgres and redis span at 30 days.

No High or Medium flaw found in unchanged code.

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  DH[Docker Hub: postgres 18-alpine head / a new rebuild; redis 8.10.3-alpine] -->|TB-1 pin, 7-day cooldown| PIN[ContainerImages.cs + images.Dockerfile]
  SEC[Alpine secdb -> Grype database] -->|fix state per row| SCAN
  EXC[exceptions.json] -->|TB-2| SCAN[image_scan.py evaluate: CI schedule, PR delta/validator, stackctl]
  PIN --> SCAN
  REG[registry tag lookup] -->|tag state| SCAN
  APP[Api / migrator / Keycloak, DB roles] -->|TB-3 internal pg-app / pg-kc, SQL incl. XML functions| P[(Postgres + libxml2)]
  BFF[BFF] -->|TB-3 internal cache, ACL| R[(Redis)]
```

- **TB-1** Docker Hub → the postgres pin (route A or B1): supply chain, under the 7-day cooldown.
- **TB-2** `exceptions.json` plus the Grype database → the scan decision. New in this delta: the database flips rows from `unknown` to `fixed` without any change in the repository.
- **TB-3** Internal peers → Postgres. New in this delta: libxml2 code that SQL can reach (class (c) ids). There is no published port and the stack is not deployed (D-008).

## Rulings

### 1. Postgres route A: a rebuild

**Acceptance criteria.** The rebuild is a new `18-alpine` index digest, same variant (`18/alpine3.24`, PostgreSQL 18.x). It qualifies only if all of the following hold.
- **(a) Content.** Scanned with the pinned Grype, it shows:
  - libssl3/libcrypto3 at the current version or later, and libxml2 at the current version or later (no regression);
  - at least one of: OpenSSL **3.5.9-r1 or later**, or libxml2 **2.13.9-r3 or later**;
  - no High or Critical row whose id is outside today's 25. Otherwise: stop and report.
- **(b) Cooldown.** The cooldown ends before the commit. Push time + 7 days, with no waiver (ruling 2.5).
- **(c) Remaining `fixed` rows.** Every row the rebuild leaves with a fix state of `fixed` can be excepted only under item 3. So the new pin must be the `18-alpine` head at commit time and on the merge day. If it is not: stop and report, because those rows would stay red.

**What each content level clears** (rows today: 10 for the five new OpenSSL ids, 8 S-3, 7 libxml2):

| Rebuild carries | Cleared | Left | Covered by | Robust to a later tag move? |
| --- | --- | --- | --- | --- |
| **A-ideal:** OpenSSL ≥ 3.5.9-r2, libxml2 ≥ 2.13.9-r5 | 19 (8 S-3, 4 for 107493/124709, 7 libxml2) once Grype carries r2 | 6 (CVE-2026-107494, -121482, -84786 × 2), `unknown` | T-1 | **Yes**: `unknown` rows ignore the tag state |
| OpenSSL 3.5.9-r1, libxml2 ≥ r5 | 15 | 10 (the five new ids; 107493/124709 turn `fixed` r2 later) | T-1 | Only 6 of them; the r2 pair needs the tag |
| **A-partial (likely, F-1):** OpenSSL 3.5.9-r0, libxml2 ≥ r5 | 7 | 18 OpenSSL (10 `unknown`, 8 `fixed`) | T-1 + T-2 | No: the 8 (later 12) `fixed` rows need the tag |
| libxml2 r3 or r4 only | 1 or 6 | 24 or 19 | T-1 + T-2 + T-3 | No |

- Before Grype's database carries r2, an A-ideal image still shows CVE-2026-107493 and -124709 by NVD CPE (`< 3.5.10`), with a fix state of `unknown`. They then take T-1 with the fix sentence P-R2c until the database catches up.
- **Recommendation:**
  - Take any rebuild that meets (a) to (c).
  - A-ideal is the target.
  - A-partial is still better than B1: it removes 7 rows with real fixes, and its OpenSSL rows rest on item 3 exactly as B1's do.
- **Last date it can appear:** pushed **before 2026-12-11 00:00 UTC**, which puts its cooldown end no later than 2026-12-17 23:59 UTC. That leaves the evidence, the AppHost and Integration runs, CI and the merge on 2026-12-17/18, which is tight. A push on 2026-12-09 or earlier leaves room.
- **Pin evidence:** as #325 M-1 and #347 M-3. See M-2 below.
- **Risks:**
  - It may not arrive (F-1).
  - A further rebuild during the cooldown makes the new pin not-head, and its `fixed` rows then fail (c).
  - A PostgreSQL minor change (18.8) would need the full Integration and AppHost runs; M-2 runs them anyway.

### 2. Postgres route B: no qualifying rebuild in time

#### 2.1 The options

| | **B1: re-pin to the head `0115267a…`** (cooldown ended 2026-11-28 16:07 UTC) | **B2: stay on `b6972e11…`** | **B3: cooldown waiver for a late rebuild** |
| --- | --- | --- | --- |
| Five new ids × 2 (10; `unknown` today) | T-1 rewritten for the new digest; excepted whatever the tag state | T-1 renewed in place; excepted | as route A |
| 107493/124709 after Grype carries r2 (4) | **kept by item 3** while the tag holds | **void (FAIL)**; no entry can cover them | as route A |
| S-3 8 rows (`fixed` r1) | T-2, item 3 while the tag holds | FAIL | as route A |
| libxml2 7 rows (`fixed` r3/r4/r5) | T-3, item 3 while the tag holds | FAIL | as route A |
| `main` at merge | 25 excepted, 0 FAIL | 10 excepted, 15 FAIL (later 6 and 19) | depends on content |
| Done-when | met while `18-alpine` = `0115267a…` | **not met**: Marco amends it, as in #347 | met |
| Security gain | none (identical content) | none | real fixes up to 7 days early |
| Cost | pin change (Integration and AppHost runs), 25 entries, 4 text templates | 10 in-place renewals | a seventh "one-off" waiver (#265 S-1, #325 A3) |

- **Recommendation: B1, then B2 as the last resort. No B3.**
  - **B1** is the only fallback that meets the Done-when without a waiver. Its failure mode is visible and fails closed: any `18-alpine` rebuild voids 15 to 19 item-3 entries at once, and the scan goes red with "tag moved". The bump then follows as route A.
  - **B2** is the fallback if `0115267a…` is no longer the head on the decision day or on the merge day, and the new head is still inside its cooldown or fails ruling 1 (a).
    - B1 may also go to a new head that has cleared its cooldown, if its content is at least as good as `b6972e11…`. That is route A in substance: apply ruling 1.
- **B3 is rejected.** It would pin an image under 7 days old. Nothing is deployed (D-008), and the deploy gate refuses any non-excepted row anyway. What the waiver buys is a green scan up to 7 days earlier, not less exposure. Unlike #325 A3, it would carry real fixes. That makes it defensible only if Marco needs a deployable stack within the window, which the guava block rules out today.
- **Risks of B1:**
  - The content is unchanged, so this is bookkeeping only.
  - A rebuild after the merge voids most entries at once (expected, and visible).
  - A rebuild between commit and merge stops the merge (M-1), and B2 then applies.
  - There is one more pin change to evidence.
- **Risks of B2:**
  - `main` stays red on 15 to 19 High rows until a rebuild.
  - The ADR-0022 deadlines pass: S-3 on 2026-12-18, CVE-2026-86144 about 2026-12-21, the six new ids about 2026-12-30. OVERDUE is a notification, not a block.
  - The Done-when must be amended.

#### 2.2 Which rows can be covered, and how

- `unknown` rows (T-1): on any pin, by an active entry.
- `fixed` rows (T-2, T-3, and the r2 pair once Grype carries r2): only on a pin that is the tag head (B1, or route A per ruling 1 (c)).
- **An entry for a `fixed` row on `b6972e11…` is never written.** It would validate and never apply (#347 F-1, #325 T325-01).

#### 2.3 CVE-2026-107493 and -124709 once Grype carries Alpine's 3.5.9-r2

Today Grype matches them on both images by NVD CPE with a fix state of `unknown`, and the 2026-12-01 database still lacks r2. Once Alpine's v3.24 fix reaches the database, the postgres rows become `fixed` 3.5.9-r2. The redis rows change the same way only if Alpine v3.23 lists r2 too, which nobody has checked; M-1 reads it.

| Route | Effect on the 4 postgres rows | Effect on the 4 redis rows |
| --- | --- | --- |
| Now, under #347 | the #347 entries void at once (tag moved): 4 more FAIL rows on `main`, possibly before #373 merges. Not a lapse, so the Done-when clause on lapsed entries does not see it; G4 records it if it happens | still excepted under item 3 (tag unchanged, span 22 days). The #347 text says "applies whatever the tag state", which is then wrong (F-2) |
| A-ideal (pin carries r2) | rows disappear once Grype carries r2; until then T-1 with P-R2c | n/a |
| A with OpenSSL r0/r1, pin is the head | item 3 (T-1 with P-R2) | T-4 with R-R2, item 3 |
| B1 | item 3 while `0115267a…` is the head (T-1 with P-R2) | same |
| B2 | **FAIL**: T-1 with P-R2 still describes it truthfully ("ends at once when the tag moves") | same |

The #373 texts use one fix sentence that stays true before and after the database update (F-2).

#### 2.4 Reachability per new libxml2 id (postgres; the library is `libxml2` 2.13.9-r2)

- **Advisory content known to me:** the one-sentence NVD description and the CVSS 3.1 vector in the Grype record. Each id is rated High by Alpine.
- **Not known:**
  - the overflow thresholds;
  - which public entry points reach the named internal functions in the Alpine 2.13.9 backport;
  - whether any input under PostgreSQL's 1 GB value limit can trigger the length overflows.

  I do not rely on any of these. Points marked **(upstream)** come from my knowledge of PostgreSQL, libxml2 or libxslt source, not from this image.

| Id | Alpine fix | NVD vector | Affected code (advisory) | Reached by PostgreSQL, libxslt, xsltproc, xml2? | Class |
| --- | --- | --- | --- | --- | --- |
| CVE-2026-86144 | r3 | (Alpine 7.8; NVD 5.6) | XInclude does not pass the caller's parse flags | Not by the server: `postgres` imports no `xmlXInclude*` (observed, #347). libxslt and `/usr/bin/xsltproc` import it (observed). libxslt is reached only through `pgxml.so` (xml2), which the repository never creates and only a superuser can create (upstream: xml2 is not a trusted extension). The stack never runs xsltproc | (b) |
| CVE-2026-86142 | r4 | 7.8 AV:L/PR:L | `xmlXPtrEvalXPtrPart`, the XPointer evaluator (heap overflow) | PostgreSQL's `xpath()` and `XMLTABLE` use XPath, not XPointer (upstream). XPointer runs through XInclude or a direct `xmlXPtrEval`. libxslt's `document()` evaluates XPointer fragments (upstream), reachable only through xml2. G4 records the `xmlXPtr*` importers (M-3) | (b) |
| CVE-2026-86140 | r4 | 7.8 AV:L/PR:L | `xmlSnprintfElements` (valid.c), which formats DTD-validation errors (stack overflow) | Only when a document is validated against a DTD. PostgreSQL parses with `XML_PARSE_NOENT`/`XML_PARSE_DTDATTR` and never sets `XML_PARSE_DTDVALID`, and calls no `xmlValidate*` (upstream; the import half is checked in M-3, the parse flags are not observable without the source, S-2) | (b) |
| CVE-2026-86138 | r4 | 7.8 AV:L/PR:L | `xmlDictAddQString` (dict.c), integer overflow → heap overflow | The dictionary interns names during **every** parse, so any SQL that parses an XML value may reach it (`xml` input, `xmlparse`, `xpath`). Whether a value under 1 GB can reach the overflow is not established | **(c)** |
| CVE-2026-86139 | r4 | 7.8 AV:L/PR:L | `xmlURIEscapeStr` (uri.c), integer overflow | Callers inside libxml2 (URI building, HTML attribute output, I/O paths) are not known for this build. PostgreSQL does no HTML serialisation (upstream). Treated as reachable through libxml2 internals | **(c)** |
| CVE-2026-86143 | r4 | 7.3 AV:L/PR:L | output layer (xmlIO): negative length to a write callback | PostgreSQL serialises through libxml2 save/output buffers (for example `XMLSERIALIZE … INDENT`, upstream), so the path is plausibly reached. Triggering needs an overflow-sized output | **(c)** |
| CVE-2026-11979 | r5 | 7.8 AV:L/PR:N/UI:R | the `xmlcatalog` tool in `--shell` mode (`usershell()`, stack buffers). The maintainers dispute it ("a bug") | The library is not affected. The scan lists no `libxml2-utils` artifact, which suggests the tool is absent (inference: Grype would match each installed subpackage). G4 confirms (M-3) | (a) |

- **Class (c) bar** (`deployable-stack.md` :271): the code is reachable only by internal peers. Here that means a database role able to run arbitrary SQL. The only peers are the Api, the migrator and Keycloak, on `pg-app`/`pg-kc` (`internal: true`), and each holds its own credential. Decisya's code calls no SQL XML function (the #347 search; G4 repeats it). An attacker needs code execution in a peer, or a stolen database credential, plus a working memory-corruption exploit.
- **Residual at full scope (prevent vs detect):**
  - **What it gives.** A successful exploit runs code as the `postgres` OS user inside the container. That bypasses the per-module roles and reads every schema, Keycloak's included.
  - **What contains it.** Today, the fact that nothing is deployed, plus network isolation. Once the stack is deployed, only the credential boundary and the peers' own hardening. **No control detects it.**
  - **Rating: Low**, given AV:L, the credential precondition and no deployment. The 30-day exceptions are acceptable on that basis.
  - **This changes the moment the stack is deployed.** Every class (c) entry is then a deploy-time risk that Marco accepts by name, and the texts state it.

#### 2.5 Waiver ruling

No cooldown waiver under #373, whatever the route (B3 above). If a qualifying rebuild is pushed on or after 2026-12-11, it is pinned after its cooldown, in #373 if the issue has not merged, otherwise in a follow-up issue.

### 3. Redis

- **R-A renewal (recommended).** Stay on `8.10.3-alpine` (`7958cfbb…`) and renew all 19 #347 entries in place under `#373`: R-1 (8), the five new ids (10) and zlib (1). Texts T-4 to T-6 below.
  - `added` D, `expires` 2027-01-08, span 30 days or less. Item 3 requires this for every `fixed` row (R-1, zlib, and the r2 pair once v3.23 lists it), and `test_stackctl.py` requires it for all entries.
  - No new reachability evidence is needed: the digest is the same, and #325's and #347's evidence on it carry over. M-1 re-reads the tag two ways, the official-images listing and the scan.
  - **The five OpenSSL ids once r2's fix reaches the scanner:**
    - If Alpine v3.23 lists 3.5.9-r2, CVE-2026-107493 and -124709 turn `fixed` and are kept by item 3 while the tag is unchanged. T-4 with R-R2 says so; if v3.23 does not list r2, R-U.
    - The other three stay `unknown` (fixed only in OpenSSL 3.5.10).
  - **Risks:**
    - The frozen-tag premise (T347-06): `8.10.3-alpine` has not been rebuilt since 2026-11-11 although Alpine published r1 on 2026-11-19. That supports F-1: no fixed 8.10.3 image exists, which is exactly what item 3 infers, so the premise holds. M-1 re-checks that 8.10.3 is still maintained.
    - Any rebuild voids 9 to 13 entries at once (fails closed).
- **A rebuild of `8.10.3-alpine`, if one appears.** Take it only if all of these hold:
  - it carries OpenSSL 3.5.9-r1 or later;
  - Redis is still 8.10.3 with the same four bundled modules;
  - its cooldown ends before the commit, with no waiver;
  - #325's M-2 redis checks and #347's M-2 are re-run on the new digest: module list and linkage, `GCM-SIV` count (case-insensitive), libz size and symbols, the scanelf lists.

  The entries are then rewritten for the new digest, in new texts and with a G3 re-check. A rebuild pushed on or after 2026-12-11 cannot clear its cooldown before 2026-12-18. From its push, the item-3 rows are red until it is pinned in a follow-up issue. Nothing is deployed.
- **R-B (8.12.x)** stays out of scope (#347 S-3, backlog).

### 4. Dates

| What | Date | Why |
| --- | --- | --- |
| Last push of a route-A rebuild | before **2026-12-11 00:00 UTC** (better ≤ 2026-12-09) | 7-day cooldown ends ≤ 2026-12-17; one day for merge |
| **Marco chooses A, B1 or B2 (D-1)** | **2026-12-11** | the last day route A can still be decided and B1 still have 5 days of G4, CI and Integration/AppHost runs |
| Text approval D (D-4) | **2026-12-09 ≤ D ≤ the commit date** | `expires` 2027-01-08 needs a span ≤ 30 days |
| `expires` of every #373 entry | **2027-01-08** (Friday) | the first full working week after the holidays; one re-check date for postgres and redis |
| Merge | **by 2026-12-17**; hard limit 2026-12-18 | the #347 entries are active through 2026-12-18 (`today <= expires`) and lapse on 2026-12-19 |
| Cap in `test_stackctl.py` | `{"#373": "2027-01-08"}` | every postgres and redis entry |

- If Marco approves before 2026-12-09, `expires` = D + 30, which falls on or before 2027-01-08 and inside the holidays. I do not recommend it.
- An earlier B1 is possible, but Marco would then approve twice (the redis texts need D ≥ 2026-12-09 for the 2027-01-08 date).

### 5. Form

- Edit every #347 entry **in place**: same `image`/`package`/`id`; `issue` `#373`; new `added`/`expires`; new text. A second entry with the same key fails the validator.
- Remove entries whose row a new pin clears; a stale entry is a false record (#325 F-2).
- Append new entries (T-2, T-3).
- `package` is Grype's `artifact.name` (`libssl3`, `libcrypto3`, `libxml2`, `zlib`).
- Each text has exactly one `approved by Marco D`; earlier acceptances are worded "first accepted … under #…".
- No backtick, no IP literal, no "dev-only", and no claim about the dev host.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T373-01 | TB-2, item-3 entries (T-2, T-3, the r2 pair) | T, R | Written on a tag that is not the head, or that moves before the merge: they validate, never apply, and read as an acceptance | Medium (process) | Ruling 2.2; M-1 tag reads at commit and on the merge day; M-4 local evaluation; post-merge scan (M-5) | V15.1.1, V15.2.1 | Open, fix-now |
| T373-02 | TB-1, route A or B1 pin | T, S | A rebuild pinned inside its cooldown, or a pin that is not the scanned digest | Medium | M-2; no waiver (ruling 2.5) | V15.2.1 | Open, G4 |
| T373-03 | OpenSSL, nine ids, postgres and redis | D, I, T | A QUIC, DANE, CMS/PKCS#7, PEM_X509_INFO or AES-GCM-SIV path is reached by a peer | Low (class (b)) | #325/#347 rulings; M-3 on any new postgres digest; k5tls (M-6 of #347) | V15.2.1 | Accepted to 2027-01-08 if M-3 holds |
| T373-04 | libxml2 CVE-2026-86138, -86139, -86143 | T, E, D | A role that can run SQL corrupts backend memory through XML parse or serialise, and escalates past the per-module roles | Low (class (c), AV:L, credential needed, not deployed) | Ruling 2.4; internal networks; no XML SQL in the repository; a deploy-time acceptance named in the text | V15.2.1, V15.1.1 | Accepted to 2027-01-08 (B1, or route A while the rows remain) |
| T373-05 | libxml2 CVE-2026-86140, -86142, -86144; -11979 | T, I, D | DTD validation, XPointer or XInclude reached; xmlcatalog run | Low ((b); (a)) | Ruling 2.4; M-3 import evidence; xml2 never created; xsltproc and xmlcatalog never run | V15.2.1 | Accepted to 2027-01-08 if M-3 holds |
| T373-06 | TB-2, texts vs Grype's database | R | A text states "fix state unknown" after the database flips to `fixed` (r2) | Low | F-2; the P-R2/R-R2 sentences | V15.1.1 | Open, fix-now |
| T373-07 | Approval record | R | An entry dated before Marco's approval, approved by an agent's message, or with two approval phrases | Medium (process) | M-5 | V15.1.1 | Open, fix-now |
| T373-08 | Redis `8.10.3-alpine` | T | A frozen tag keeps item-3 entries on a premise that no longer holds | Low | M-1 official-images check; 30-day span | V15.2.1 | Open, G4 |

## Findings

- **F-1 (fix-now by decision, Medium, process).** Route A for OpenSSL rests on a premise the evidence does not support. In both images libssl3/libcrypto3 come from the Alpine base layer, and docker-library rebuilds do not upgrade them:
  - Alpine listed 3.5.9-r1 on 2026-11-19;
  - the postgres rebuild `0115267a…` of 2026-11-21 still ships 3.5.9-r0;
  - redis has not been rebuilt since 2026-11-11.

  An OpenSSL fix therefore most likely needs an Alpine 3.24 base refresh. libxml2 is installed at build time and will follow any rebuild. This is inference: G4 records the layer that owns `/usr/lib/libssl.so.3` and `/usr/lib/libxml2.so.2` on any rebuild (M-2). **Consequence:** do not wait on route A alone. Ruling 1 accepts A-partial, and D-1 falls on 2026-12-11 with B1 ready.
- **F-2 (fix-now, Low, a few lines in `exceptions.json`, which this PR changes).** The #347 texts for the five new ids say "fix state unknown … so the entry applies whatever the tag state". Once Grype carries r2, that is false for CVE-2026-107493 and -124709:
  - postgres: void on the moved tag;
  - redis: kept only by item 3, if v3.23 lists r2.

  The #373 texts replace this with a sentence that stays true either way (P-R2, R-R2).

## MUSTs for G4

- **M-1. Upstream, scan and tag evidence (T373-01, T373-08).** Gather it on the decision day, at commit time and on the merge day.
  - The `18-alpine` head and `8.10.3-alpine`, each read two ways (Docker Hub tags API `digest`, and the registry `Docker-Content-Digest` with the index `Accept` header). Record the push times.
  - The official-images `library/redis` listing for 8.10.3.
  - Alpine secdb v3.24 and v3.23: `openssl` 3.5.9-r2 (CVE-2026-107493, -124709) and the libxml2 fixes.
  - A scan of every pin that gets entries, with the pinned Grype. Record the database build time and, per row, `artifact.name`, version, id, namespace and `fix.state`.
  - Write an entry only for a row that is present, and pick each fix sentence from this evidence.
  - **Stop and report** if:
    - any High or Critical row is outside today's 25 (postgres) or 19 (redis);
    - a B1 or route-A pin is not the head at commit time or on the merge day (B2 then applies, and G3 re-checks only the change of route);
    - 8.10.3 is no longer listed.
- **M-2. Pin evidence, route A or B1 only (T373-02).**
  - Two-way digest read; push time; cooldown end; commit no earlier than that; no waiver.
  - Provenance from the build attestation: source `docker-library/postgres`, revision, path `18/alpine3.24`, PG_VERSION, Alpine version.
  - `apk info -v` for libssl3, libcrypto3, libxml2 and krb5-libs, and for route A the layer that owns libssl and libxml2 (F-1).
  - A scan that equals M-1; ruling 1 (a) to (c) for route A.
  - The `ContainerImages.cs` comment with the provenance, the tag state at commit, "no waiver" and one line of history (`b6972e11…`, #325).
  - `images.Dockerfile` kept equal (`ContainerImageParityTests`). The Compose file regenerated by the publish, never edited by hand.
  - The Postgres Integration suites (Identity, Api, Bff) and the AppHost tests, with bounded run times, on the shared Docker (one project at a time).
- **M-3. Reachability evidence, `docker run --rm --network none`, on every postgres digest that gets a new or rewritten entry (B1: `0115267a…`; route A: the new pin; B2 reuses #347's evidence on `b6972e11…`) (T373-03, T373-05).**
  - #347's M-2 OpenSSL scanelf list and M-6 (k5tls: owner and version, `scanelf -N`, krb5.conf grep, keytab, `KRB5` env). Expected: as on `b6972e11…`, with libcurl (loaded only by libpq-oauth) and k5tls as the only importers. Any other importer: stop.
  - For T-2: the `GCM-SIV` count, case-insensitive, in `postgres` and `pgcrypto.so`. Expected 0, with a control in `libcrypto.so.3` above 0. And `scanelf -s CMS_encrypt,CMS_encrypt_ex,OSSL_QUIC_client_method,OSSL_QUIC_client_thread_method`: no importer.
  - For T-3, `scanelf -q -s <list> -R /usr/local /usr/lib /lib /bin /sbin /usr/bin /usr/sbin`, with this list: `xmlXIncludeProcess,xmlXIncludeProcessFlags,xmlXIncludeProcessFlagsData,xmlXIncludeProcessTree,xmlXIncludeProcessTreeFlags,xmlXIncludeProcessTreeFlagsData,xmlXIncludeProcessNode,xmlXIncludeNewContext,xmlXPtrEval,xmlXPtrNewContext,xmlValidateDocument,xmlValidateDtd,xmlValidateElement,xmlValidateOneElement,xmlCtxtValidateDocument,xmlCtxtValidateDtd,xmlValidGetValidElements,xmlURIEscapeStr,xmlURIEscape,xmlDictQLookup,xmlSaveToBuffer,xmlSaveToIO,xmlOutputBufferCreateIO,xmlOutputBufferCreateBuffer`.
    - Expected: `postgres` and `/usr/local/lib/postgresql/*.so` other than `pgxml.so` import no `xmlXInclude*`, `xmlXPtr*` or `xmlValidate*`/`xmlCtxtValidate*`/`xmlValidGetValidElements`. If one does: stop.
    - The XInclude/XPointer importers are expected to be libxslt and `/usr/bin/xsltproc`. Record them by name. Any other: stop.
    - Importers of the class (c) entry points (dict, URI, save/output) are recorded, not gated.
    - Record which files need `libxml2.so.2` and `libxslt.so.1`.
  - For CVE-2026-11979: `apk info -e libxml2-utils`, `command -v xmlcatalog`, and `find / -xdev -name xmlcatalog`. Expected: none. If one is present: stop (T-3's class (a) sentence would be false).
  - A search of `src/` and `deploy/` at commit time for `CREATE EXTENSION`, `xml2`, `xmlparse`, `xpath`, `XMLTABLE`, `xmlserialize`, `::xml` and an `xml` column type. Expected: none outside comments. If any is found: stop.
- **M-4. File set, caps and a local evaluation.**
  - Changed paths: `exceptions.json`, `deploy/tests/test_stackctl.py`, docs and the manifest; under A or B1 also `ContainerImages.cs`, `images.Dockerfile` and the Compose file (publish); and any `.claude/tests` fixture that pins these entries' issues or dates (outside my search scope).
  - Never touched: `image_scan.py`, `release_images.py`, `.github/image-scan/Dockerfile`, `ci.yml`.
  - Caps: `{"#373": "2027-01-08"}`, message "every postgres and redis entry belongs to #373". Keep the 30-day loop and the "no postgres #265" assertion.
  - **Local evaluation before the commit.** Load `image_scan.py` with `python -I`, run `exception_errors()`, then `evaluate()` on the M-1 JSONs with the M-1 tag state. Expected, before or after r2 reaches Grype:

    | Route | Postgres | Redis |
    | --- | --- | --- |
    | B1 | 25 excepted, 0 FAIL; 15 (19) with the "still at the pinned digest" note | 19 excepted, 0 FAIL; 9 (13) with that note |
    | B2 | 10 (6) excepted, 15 (19) FAIL, note "tag moved" | 19 excepted, 0 FAIL; 9 (13) with that note |
    | Route A | the counts from the ruling 1 table, 0 FAIL | 19 excepted, 0 FAIL; 9 (13) with that note |

    Any other count: stop.
  - Before the push: the full .NET unit suite, `deploy/tests` and `.claude/tests` (Git Bash preflight in its own call).
- **M-5. Approvals, dates, merge and the post-merge check (T373-07).**
  - Marco approves each template for his route in his own words, with a date D, where 2026-12-09 ≤ D ≤ the commit date.
  - `added` = D. Exactly one `approved by Marco D` per text.
  - A word-for-word comparison by script against the approved templates, with the placeholders filled.
  - Merge by 2026-12-17, never after 2026-12-18.
  - After the merge, a dispatched `image-scan` on `main` must show the M-4 counts, no `stale` note, and no "exception not applied" note on a #373 entry except under B2's moved-tag rows. Anything else: stop and report.

## SHOULDs

- **S-1 (backlog #243).** Add #373 to the existing S-2 line (ADR-0015 item 3 premise; the fourth case). Add one new observation (F-1): docker-library rebuilds do not upgrade base-layer apk packages, so an OS fix arrives only with an Alpine base refresh. A real remedy is structural and needs its own issue, G2 and G3, and an ADR (for example, a thin own-build layer that upgrades named packages, which then falls under the strict own-build path). One line at G7.
- **S-2 (G4, record only).** Read PostgreSQL 18.7's `src/backend/utils/adt/xml.c` from the release source (as data) and record its parse options. Expected: no `XML_PARSE_DTDVALID` or `XML_PARSE_XINCLUDE`. If one is present, stop, because the T-3 sentences for CVE-2026-86140 and -86144 would be wrong. If not read, the texts keep "(upstream, not observed in this image)".
- **S-3 (orchestrator, until 2026-12-10).** Read the `18-alpine` head and Alpine secdb once a day, and append each read to the manifest, so that D-1 rests on dated facts.
- **S-4 (existing backlog lines, unchanged).** Redis 8.12.x as its own issue (#347 S-3); stop loading the four modules (#325 S-4).

## Exception texts (for Marco's approval, D-4)

- **Placeholders:**
  - `D` is the approval date. `<scan date>` is the M-1 scan date.
  - `<digest12>` is the first 12 hex digits of the pin. `<pgv>`, `<alpv>`, `<osslv>` and `<xmlv>` are the versions on the pin.
  - `<CVSS>` is 7.7 for CVE-2026-107493 and 7.5 for the other four new OpenSSL ids.
  - `<evidence>` is `docs/ai/pipeline/347.md` under B2 and `docs/ai/pipeline/373.md` on a new digest.
  - Every other word is fixed. `<CVE sentence>` comes from the lists below, without quotation marks.
- **Fields:** `issue` `#373`, `added` D, `expires` `2027-01-08`.
- **Which templates per route:**
  - Route A: T-1, T-4, T-5 and T-6, plus T-2 and T-3 only for rows that are left and `fixed`.
  - B1: T-1 to T-6.
  - B2: T-1, T-4, T-5 and T-6.

### Fix sentences

- **P-U** (postgres; CVE-2026-107494, -121482, -84786; and the r2 pair while secdb v3.24 lists no fix):
  > Grype rates it High (CVSS 3.1 `<CVSS>`); fix state unknown on `<scan date>` (matched by NVD CPE, OpenSSL fixes it in 3.5.10; the Alpine secdb lists no fix for v3.24 on `<scan date>`), so the entry applies whatever the tag state; if Grype later reports an Alpine fix, ADR-0015 item 3 governs, and the entry holds only while the tag 18-alpine resolves to this digest.
- **P-R2** (postgres; CVE-2026-107493, -124709; secdb v3.24 lists 3.5.9-r2, the pin carries an earlier release):
  > Grype rates it High (CVSS 3.1 `<CVSS>`); Alpine fixes it in openssl 3.5.9-r2 (secdb v3.24), which this image does not carry. While Grype matches it by NVD CPE with fix state unknown, the entry applies whatever the tag state; once Grype reports the Alpine fix, ADR-0015 item 3 governs, and the entry holds only while the tag 18-alpine resolves to this digest and ends at once when the tag moves.
- **P-R2c** (postgres, route A only; the pin carries 3.5.9-r2 or later, but Grype does not yet know the fix):
  > Grype rates it High (CVSS 3.1 `<CVSS>`) by NVD CPE with fix state unknown; Alpine fixes it in openssl 3.5.9-r2 (secdb v3.24), which this image carries, so the row ends once Grype's database carries the Alpine fix; until then the entry applies whatever the tag state.
- **R-U** and **R-R2** (redis): P-U and P-R2 with `v3.24` replaced by `v3.23` and `18-alpine` replaced by `8.10.3-alpine`.

### T-1: postgres, five new ids × {libssl3, libcrypto3}; replaces #347's O-1 entries in place

> `<id>`, `<package>` `<osslv>` (Alpine apk, upstream openssl) in the Postgres 18-alpine image (sha256:`<digest12>`..., PostgreSQL `<pgv>`, Alpine `<alpv>`): `<fix sentence: P-U | P-R2 | P-R2c>` `<CVE sentence>` Reachability, class (b), loaded but the vulnerable path is not reached (G4 evidence on this digest, docker run --network none, recorded in `<evidence>`): the server links libssl and libcrypto and uses libcrypto for SCRAM digests, HMAC and random numbers on every login, and libssl only for TLS over TCP, which the stack keeps off (S-120-12 guard); the server runs no QUIC endpoint, is not a DANE-enabled TLS client, creates or verifies no CMS or PKCS#7 message, and loads certificate files only through OpenSSL's own loaders, which pass no caller stack to PEM_X509_INFO_read_bio_ex. No binary or library that the server links, directly or through the libraries it links, other than libssl and libcrypto, imports the OpenSSL QUIC client or server methods, SSL_new_listener, CMS_verify, PKCS7_verify, CMS_encrypt, SSL_dane_enable, SSL_CTX_dane_enable or the PEM_X509_INFO read functions; `<importer clause>`. Postgres sits on the internal pg-app and pg-kc networks only and publishes no port, and only authenticated database roles reach it; the stack is not deployed today (deploy gate shut by Keycloak's guava, ADR-0022, D-008). Void if the server or any library or extension it loads, other than k5tls.so as described above, imports one of those functions, if a process in the container runs a QUIC endpoint, a DANE-enabled TLS client, CMS or PKCS#7 verification or an OAuth client flow, or if the stack adds Kerberos or GSSAPI configuration (a krb5.conf or keytab of its own, a KRB5 variable, krb_server_keyfile, an HTTPS KDC or an http_anchors setting, or a gss or hostgssenc line in pg_hba.conf). Ends when a Postgres image with an OpenSSL that fixes it is pinned, or at once if Grype reports a fix while 18-alpine no longer resolves to this digest. History: first accepted on 2026-11-26 under #347; renewed under #373 as a fresh acceptance. Issue #373, approved by Marco D; added D, expires 2027-01-08. Not renewed past this expiry without a new issue and a fresh G3.

- `<importer clause>`: #347's fixed `<importer clause>` (k5tls addendum, item 3), word for word. It is valid only if M-3 finds the same two importers; otherwise stop.
- **Changes from #347's approved O-1, as revised by the k5tls addendum:**
  1. `3.5.9-r0`, `PostgreSQL 18.7` and `Alpine 3.24.4` become placeholders (unchanged values under B1 and B2).
  2. The fix sentence: P-U, P-R2 or P-R2c replaces "fix state unknown (… v3.24 on 2026-11-26), so the entry applies whatever the tag state." (F-2).
  3. The evidence reference becomes `<evidence>`.
  4. New: "History: first accepted on 2026-11-26 under #347; renewed under #373 as a fresh acceptance."
  5. The closing becomes `Issue #373 … expires 2027-01-08.`

### T-2: postgres, S-3's four older ids × 2 (B1, or route A with OpenSSL below r1 and the pin as head); new entries

> `<id>`, `<package>` `<osslv>` (Alpine apk, upstream openssl) in the Postgres 18-alpine image (sha256:`<digest12>`..., PostgreSQL `<pgv>`, Alpine `<alpv>`): Grype rates it High; Alpine fix 3.5.9-r1 exists (secdb v3.24), but no official 18-alpine rebuild carries it, so ADR-0015 item 3 applies while the tag 18-alpine resolves to this digest, and the entry ends at once when the tag moves. `<CVE sentence>` Reachability, class (b), loaded but the vulnerable path is not reached (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the server links libssl and libcrypto and uses libcrypto for SCRAM digests, HMAC and random numbers on every login, and libssl only for TLS over TCP, which the stack keeps off (S-120-12 guard); none of these uses AES-GCM-SIV, CMS encryption or QUIC; pgcrypto, which the repository does not create, maps its cipher names through a fixed table (bf, aes, des, 3des, cast5 in cbc or ecb; PGP in CFB) that cannot select GCM-SIV, and neither the postgres binary nor pgcrypto.so contains the GCM-SIV cipher name. No file in the image other than libssl and libcrypto imports CMS_encrypt, CMS_encrypt_ex or the OpenSSL QUIC client methods. Postgres sits on the internal pg-app and pg-kc networks only and publishes no port, and only authenticated database roles reach it; the stack is not deployed today (deploy gate shut by Keycloak's guava, ADR-0022, D-008). Void if the server or any library or extension it loads uses AES-GCM-SIV, CMS encryption or the OpenSSL QUIC client, or if a process in the container runs a QUIC, HTTP/3 or OAuth client flow. Ends when a Postgres image with OpenSSL 3.5.9-r1 or later is pinned. History: proposed under #325, not written then because the tag had moved; accepted under #373. Issue #373, approved by Marco D; added D, expires 2027-01-08. Not renewed past this expiry without a new issue and a fresh G3.

- `<CVE sentence>`: #325's four sentences (CVE-2026-95692, -88823, -107496, -95691), unchanged.
- **Changes from #325's P-1:** the item-3 sentence names the tag and secdb v3.24; the GCM-SIV count is now evidence; the libcurl slot is replaced by "No file in the image … imports" (M-3 found no CMS or QUIC importer on `b6972e11…`; G4 confirms on the pin); "only authenticated database roles reach it"; the history and closing are new.

### T-3: postgres, libxml2 (B1, or route A for the ids still `fixed` on a head pin); new entries, one per id present

> `<id>`, libxml2 `<xmlv>` (Alpine apk) in the Postgres 18-alpine image (sha256:`<digest12>`..., PostgreSQL `<pgv>`, Alpine `<alpv>`): Grype rates it High (Alpine record); Alpine fix `<fix release>` exists (secdb v3.24), but no official 18-alpine rebuild carries it, so ADR-0015 item 3 applies while the tag 18-alpine resolves to this digest, and the entry ends at once when the tag moves. `<CVE sentence>` `<reachability>` The repository calls no SQL XML function, creates no xml column and creates no extension. Postgres sits on the internal pg-app and pg-kc networks only and publishes no port, and only authenticated database roles reach it; the stack is not deployed today (deploy gate shut by Keycloak's guava, ADR-0022, D-008). `<void>` Ends when a Postgres image with libxml2 `<fix release>` or later is pinned. Issue #373, approved by Marco D; added D, expires 2027-01-08. Not renewed past this expiry without a new issue and a fresh G3.

`<fix release>`: 2.13.9-r3 (CVE-2026-86144), 2.13.9-r4 (-86138, -86139, -86140, -86142, -86143), 2.13.9-r5 (-11979).

`<CVE sentence>`:
- CVE-2026-86144: #347's sentence, unchanged.
- CVE-2026-86138: "Affected code: xmlDictAddQString in libxml2's dict.c, the dictionary that stores qualified names during parsing (integer overflow leading to a heap buffer overflow; NVD CVSS 3.1 7.8, local attack vector)."
- CVE-2026-86139: "Affected code: xmlURIEscapeStr in libxml2's uri.c, which escapes a URI string (integer overflow; NVD CVSS 3.1 7.8, local attack vector)."
- CVE-2026-86140: "Affected code: xmlSnprintfElements in libxml2's valid.c, which formats the element list of a DTD validation error (stack buffer overflow; NVD CVSS 3.1 7.8, local attack vector); only programs that validate documents against a DTD."
- CVE-2026-86142: "Affected code: xmlXPtrEvalXPtrPart in libxml2's XPointer evaluator (heap buffer overflow; NVD CVSS 3.1 7.8, local attack vector); only programs that evaluate XPointer expressions, directly or through XInclude."
- CVE-2026-86143: "Affected code: libxml2's output layer (xmlIO), where an integer overflow lets a negative length reach an output write callback (NVD CVSS 3.1 7.3, local attack vector); only programs that serialise XML through an output buffer."
- CVE-2026-11979: "Affected code: the xmlcatalog command-line tool in --shell mode, whose input parsing overflows fixed-size stack buffers on a long line (NVD CVSS 3.1 7.8, local attack vector, user interaction required); the libxml2 maintainers treat it as a bug; the library itself is not affected."

`<reachability>` and `<void>`:
- **XI**, CVE-2026-86144:
  - Reachability: "Reachability, class (b), loaded but the vulnerable path is not reached (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the server links libxml2 for the xml type and its functions but never runs XInclude processing; the postgres binary imports no xmlXInclude function, and PostgreSQL installs its own external entity loader, which loads no external resource. The only other files that import XInclude are libxslt, which processes XInclude only when a caller turns it on and is reached only through the xml2 contrib extension, which the repository never creates and only a superuser can create, and /usr/bin/xsltproc, a command-line tool that no process in the stack runs."
  - Void: "Void if the server or any library or extension it loads, other than libxslt, imports an xmlXInclude function, if the xml2 extension is created, or if any process in the container runs XInclude processing or xsltproc."
- **XP**, CVE-2026-86142:
  - Reachability: "Reachability, class (b), loaded but the vulnerable path is not reached (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the server's XML functions use XPath, never XPointer, and run no XInclude; the postgres binary imports no xmlXPtr or xmlXInclude function. The only other files that import them are libxslt, reached only through the xml2 contrib extension, which the repository never creates and only a superuser can create, and /usr/bin/xsltproc, a command-line tool that no process in the stack runs."
  - Void: "Void if the server or any library or extension it loads, other than libxslt, imports an xmlXPtr or xmlXInclude function, if the xml2 extension is created, or if any process in the container evaluates XPointer or runs xsltproc."
- **XV**, CVE-2026-86140:
  - Reachability: "Reachability, class (b), loaded but the vulnerable path is not reached (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the server parses XML without DTD validation (PostgreSQL's own parse options, `<from PostgreSQL 18.7's source as recorded | upstream, not observed in this image>`) and the postgres binary imports no xmlValidate or xmlCtxtValidate function."
  - Void: "Void if the server or any library or extension it loads, other than libxslt, imports an xmlValidate or xmlCtxtValidate function, if the xml2 extension is created, or if any process in the container validates a document against a DTD."
- **XC**, CVE-2026-86138, -86139, -86143:
  - Reachability: "Reachability, class (c), reachable only by internal peers (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the server links libxml2 for the xml type and its functions, so a database role that can run SQL can make the server parse or serialise an XML value that may reach this code; whether a value within PostgreSQL's 1 GB limit can trigger the overflow is not established, and this entry does not rely on it. The only peers are the Api, the migrator and Keycloak, each holding its own database credential; an attacker needs code execution in one of them, or a stolen database credential, and a working memory-corruption exploit, which would run as the postgres user and reach every schema. Accepting this entry for a deployed stack is a deploy-time risk that Marco accepts by name."
  - Void: "Void if the repository calls an SQL XML function or creates an xml column, if a peer other than the Api, the migrator and Keycloak can reach the server, or if the server publishes a port."
- **XA**, CVE-2026-11979:
  - Reachability: "Reachability, class (a), not present (G4 evidence on this digest, docker run --network none, recorded in docs/ai/pipeline/373.md): the affected code is in the xmlcatalog program, not in the library; the image has no xmlcatalog program (libxml2-utils is not installed), and no process in the stack runs one."
  - Void: "Void if an xmlcatalog program is present in the image or any process in the container runs it."

### T-4: redis, five new ids × 2, renewed in place (#347 O-2, new-id form)

**Changes from #347's approved O-2:**
1. The `<fix sentence>` becomes R-U (CVE-2026-107494, -121482, -84786, and the r2 pair if secdb v3.23 lists no r2), or R-R2 (CVE-2026-107493, -124709, if v3.23 lists r2).
2. New sentence before the closing: "History: first accepted on 2026-11-26 under #347; renewed under #373 as a fresh acceptance."
3. The closing `Issue #347, approved by Marco D; added D, expires 2026-12-18.` becomes `Issue #373, approved by Marco D; added D, expires 2027-01-08.`

Every other word is as approved on 2026-11-26, including the evidence reference (`docs/ai/pipeline/347.md and docs/ai/pipeline/325.md`, same digest).

### T-5: redis R-1, four older ids × 2, renewed in place (#347 O-2, R-1 form)

**Changes from #347's approved O-2 R-1 form:**
1. In the R-1 `<fix sentence>`, "renewed under #347 as a fresh acceptance." becomes "renewed under #347 on 2026-11-26 and under #373 as a fresh acceptance."
2. The closing changes as in T-4, item 3.

### T-6: redis zlib CVE-2026-4738, renewed in place (#347 O-3)

**Changes from #347's approved O-3:**
1. "(re-read two ways under #347)" becomes "(re-read two ways under #373)".
2. "renewed under #347 as a fresh acceptance, approved by Marco D; added D, expires 2026-12-18." becomes "renewed under #347 on 2026-11-26 and under #373 as a fresh acceptance, approved by Marco D; added D, expires 2027-01-08."
3. `issue` becomes `#373`.

## Decisions for Marco

- **D-1. Postgres route, by 2026-12-11** (rulings 1, 2, 4).
  - **Recommended:** route A if a rebuild that meets ruling 1 is pushed before 2026-12-11 00:00 UTC; A-partial counts.
  - **Otherwise B1:** re-pin to `0115267a…` while it is the head.
  - **B2** only if B1 becomes impossible.
  - **No waiver (B3).**
  - **Risks:**
    - A may not come (F-1).
    - B1 changes no content and voids on the next rebuild (fails closed, visible).
    - B2 leaves 15 to 19 red rows, passes the ADR-0022 deadlines (OVERDUE notifications) and needs a Done-when amendment.
- **D-2. Redis R-A renewal** (ruling 3). Recommended.
  - Risks: the frozen-tag premise (M-1 checks it). A rebuild voids 9 to 13 entries at once.
- **D-3. Expiry 2027-01-08 for every #373 entry, with D on or after 2026-12-09.**
  - Alternative: D + 30 with an earlier D. Not recommended, because the re-check would fall in the holidays.
- **D-4. Approve the templates for your route** (T-1 to T-6 and the fix sentences), in your own words, with a date. Approving D-1 to D-3 does not approve the texts.

## Could not check

- The registry, Docker Hub and Alpine secdb facts: they are the orchestrator's 2026-12-01 reads. In particular, whether secdb v3.23 lists openssl 3.5.9-r2 (M-1).
- Whether docker-library rebuilds upgrade base-layer packages (F-1 is inference from dates and versions; M-2 records the layer).
- The libxml2 advisories beyond their one-line NVD descriptions: the overflow thresholds, and the internal callers in the Alpine 2.13.9 backport.
- PostgreSQL's parse options, external entity loader and XML serialisation path, libxslt's XPointer use, and the xml2 trust level: all upstream knowledge (S-2 for the parse options).
- Whether `xmlcatalog` is in the image: inferred from the artifact list (M-3).
- `.claude/tests` pins of entry issues or dates: outside my search scope.
