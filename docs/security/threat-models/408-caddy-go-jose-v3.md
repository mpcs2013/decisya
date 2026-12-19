<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #408 -->
# Threat delta: go-jose v3 GHSA-mgcc-cww5-fp2q in the self-built Caddy image after the #265 exception lapsed (#408)

- Written 2026-12-19 by security-reviewer (G3, full tier, class ci-tooling), before G4. G2 is skipped pending this ruling (manifest).
- **Scope.** The route for the one `caddy` row `github.com/go-jose/go-jose/v3` v3.0.5 GHSA-mgcc-cww5-fp2q (`not-fixed`), and, for route R-1, the renewed entry in `.github/image-scan/exceptions.json` and its cap in `deploy/tests/test_stackctl.py`. The caddy Go `stdlib` and `golang.org/x/net` rows (GO-2026-7037, -7051, -7052) are #429's and are ruled on only for ordering (ruling 4). `image_scan.py`, `caddy_image.py`, `stackguards.py`, the Caddyfile, the Compose overlay, `caddy-image.yml`, `ci.yml` and every non-`caddy` entry are unchanged and not re-audited.
- **Sources read (Read, Grep and Glob only; no command run):**
  - the manifest `docs/ai/pipeline/408.md` (issue facts of 2026-12-12, routes R-1 to R-3, the orchestrator's upstream facts of 2026-12-19);
  - the precedents `caddy-image-go-jose-212.md`, `image-scan-drift-265.md`, `caddy-item4-renewal.md`, `caddy-pin-295.md`, `428-go-stdlib-xnet-caddy-otel.md`, the reviews `212.md` and `265.md` (go-jose lines), and the #212 G3 M-5 source check (`docs/ai/pipeline/212.md:19`);
  - ADR-0021 (items 2, 3, 5, 6, 7, 8, T2, "Bad" consequences) and ADR-0022 (items 1 to 5); ADR-0015 through those two and the precedents;
  - `docs/runbooks/caddy-image.md` (override and T2 rows, :42, :138-154);
  - `deploy/caddy/Caddyfile` (whole file), `deploy/caddy/image/go.mod`, `Dockerfile`, `modules.txt`;
  - `.github/image-scan/exceptions.json` (whole file); `.github/scripts/image_scan.py` `approval_date` :208-219, `exception_errors` :222-295, `evaluate` :647-699, constants :66-109; `.github/workflows/caddy-image.yml` :16-35;
  - `deploy/compose/stackguards.py` `caddy_problems` :1267-1340; `deploy/compose/docker-compose.stack.yaml` :140-179;
  - `deploy/tests/test_caddyfile.py` :295-341, `deploy/tests/test_stackctl.py` :525-554 and :739-783, `deploy/tests/test_caddy_image_script.py` :503-628, `.claude/tests/test_image_scan.py` :472-493;
  - searched `deploy/tests`, `.claude/tests` and `deploy/` Caddyfiles for `go-jose`, `acme_server`, `#233` and `mgcc`.
- **Data, not verified by me:** every upstream fact (Caddy v2.11.8/v2.11.9 `go.mod` contents, no fixed v3 tag, Caddy master dropping v3 on 2026-11-06), the scan runs 48651864985 and 50478218389, and the advisory text. I had no network access.
- Ids: T408-xx (threats), M-1 to M-5 (MUSTs, all fix-now), S-1 to S-3 (SHOULDs), D-1 to D-4 (Marco's decisions). No address or host name appears below.
- **No High or Medium flaw found in unchanged code.**

## Verdict

**PASS-WITH-NOTES, for route R-1 (recommended).** G4 may start once Marco has chosen R-1 (D-1) and approved the entry text E-1 in his own words with its date (D-3), under M-1 to M-5.

- **The class (b) argument still holds on today's tree** (ruling 2). Caddy, smallstep/certificates, go.step.sm/crypto and go-jose v3 are at exactly the versions of the #212 source check, the module set is unchanged, and the Caddyfile still has `admin off`, `tls internal` on every site and no `acme_server`.
- **The lapsed entry is now blocking the fix path, not only the scan.** The build scan in `caddy-image.yml` is strict and takes only active `caddy` entries, so with no active v3 entry every Caddy build (PR and push) fails on this row. That includes #429's rebuild for the stdlib and x/net Highs, which sit on the pre-authentication request path. Renewing a not-reachable exception therefore lowers the net risk on the edge.
- **If Marco picks R-2,** this G3 does not cover it: G2 is required, and a fresh G3 on the concrete build list. R-2 also does not remove the need for R-1, because #429 needs a green build before R-2 could land (ruling 5).
- **If Marco picks R-3,** there is nothing to implement. The row is overdue from 2026-12-24, and #429 stays blocked with it (ruling 1).

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  EXC[/"exceptions.json<br/>v3 entry: lapsed 2026-12-09 → renewed (R-1)"/]
  GOMOD[/"deploy/caddy/image go.mod<br/>Caddy v2.11.7, smallstep v0.30.2,<br/>go.step.sm/crypto v0.91.0, go-jose v3 v3.0.5"/]
  subgraph B["caddy-image.yml (PR build / push publish)"]
    G["strict Grype: evaluate() without ref or tag_state,<br/>active caddy entries only"]
  end
  subgraph S["ci.yml image-scan on main (schedule / dispatch)"]
    F["full scan of the pinned caddy"]
  end
  PIN[("pinned decisya-caddy image")]
  EDGE["edge Caddy: tls internal, admin off,<br/>no acme_server, internal issuer only"]
  GOMOD --> G
  EXC --> G
  EXC --> F
  G -- "#429 rebuild publishes only if green" --> PIN --> F
  PIN --> EDGE
  LAN(["LAN client (NAS firewall)"]) -- "HTTPS 8443/8444, pre-auth" --> EDGE
```

- **TB-E, the LAN to the edge (unchanged).** The exception rests on configuration premises: no network path makes Caddy parse a peer's JWK (T408-01).
- **TB-X, `exceptions.json` to the scan decisions (changed by one entry).** The same entry feeds the strict build scan, the scheduled scan and the deploy gate (T408-02, T408-03).
- **TB-S, the Go build list (unchanged by R-1; changed by R-2 and by #429).** The premises bind to exact versions (T408-04, T408-05).

## Rulings

### 1. Which route

| Route | What it does | Risks | Ruling |
| --- | --- | --- | --- |
| **R-1: renew for 30 days** | Replaces the lapsed entry in place with E-1. Only `exceptions.json`, one test cap and docs change. | The High stays linked in the LAN-edge binary for up to 30 more days. Exposure exists only if a premise fails, and nothing is deployed. Premises 3 and 4 (table in ruling 2) rest on review, not a guard. This is the third acceptance (#212, #265, #408), so it could become a habit; each one still needs a new issue, a fresh G3 and Marco's fresh approval. The PR's own CI does not exercise the entry: an `exceptions.json`-only change runs the validator and no scan (ADR-0022 item 1), and `exceptions.json` is not a `caddy-image.yml` path (`caddy-image.yml:27-35`). Only the post-merge run proves it (M-4). | **Recommended.** It closes the ADR-0022 row inside its deadline. It also unblocks every `caddy-image.yml` build, #429's security rebuild included. |
| **R-2: raise smallstep/certificates and go.step.sm/crypto so that v3 drops out** | Changes the edge's internal CA library in our own build. | Builds the CA behind `tls internal`, the edge's only issuer and the root that Keycloak, the BFF and the Api trust, on a module set no Caddy release shipped. Caddy v2.11.7's `caddypki` compiled against a newer smallstep API may fail to compile, or may change issuance, lifetimes or the `caddy-data` storage format. It raises many neighbours (#265 M-3 (b) treats an unexplained raised row as a stop). ADR-0021 item 3 allows "raising a module to a version that fixes a published advisory". Here the advisory is in go-jose v3, not in smallstep, so whether item 3 covers it is a G2 question and may need an ADR-0021 clarification. Module pins keep the 7-day cooldown (ADR-0021 T2). It cannot land by 2026-12-23. It shares `go.mod` and the build with #429, so #429 would wait behind it while the stdlib and x/net Highs stay on the edge. | **Not in this issue** (ruling 5). It is the strongest end state, and a follow-up candidate. |
| **R-3: wait for a Caddy release without v3** | Nothing changes. | The row stays FAIL on `main` and is overdue from 2026-12-24 (ruling 3). With strict D-2 and no active entry, every `caddy-image.yml` build fails on this row. So #429 cannot build, publish or pin, and the stdlib and x/net Highs stay in the pinned edge image for as long as Caddy takes to release. Dependabot PRs on the Caddy build inputs stay red too. `stackctl` refuses the stack (ADR-0022 item 4), and nothing is deployed. | **Not recommended.** R-3 is the exit condition of R-1 anyway: the entry ends when such a release is pinned. |

### 2. The reachability premises on today's tree

The #212 G3 M-5 source check (`docs/ai/pipeline/212.md:19`) was made at Caddy v2.11.7 with smallstep/certificates v0.30.2. It found that the internal issuer builds the authority with no provisioners, that it signs with empty `SignOptions`, and that only `acmeserver` sets provisioners. Today's `go.mod` has the same versions: `caddy/v2 v2.11.7` (:5), `go-jose/v3 v3.0.5` (:49), `smallstep/certificates v0.30.2` (:100) and `go.step.sm/crypto v0.91.0` (:147). The only changes since #212 are the x/net and compress overrides (:70, :172, from #265), and they are not on the `caddypki` → smallstep `authority` → `go.step.sm/crypto/jose` path. **The argument holds.**

| # | Premise | Committed evidence | Guarded by a test today? |
| --- | --- | --- | --- |
| 1 | `tls internal` on every site, no other issuer, Caddy never an ACME client | `Caddyfile:69` in the `(edge)` snippet, imported at :83, :120, :166, :190; "No ACME and no egress" :47 | **Yes.** `stackguards.py:1316-1324` (every policy's issuers are `internal`, a policy per 8443 site); red cases `test_caddyfile.py:316-320, 334-335` |
| 2 | Admin API off in every form | `Caddyfile:52` `admin off`; no `--resume` or config loader: image `CMD` `Dockerfile:96`, no `command` override and a read-only Caddyfile mount (`docker-compose.stack.yaml:172-179`) | **Yes.** `stackguards.py:1326-1327`; red case `test_caddyfile.py:322-323, 336`; tamper check after assemble `test_stackctl.py:525-554` |
| 3 | No `acme_server` directive or handler | No match in the only Caddyfile (`deploy/caddy/Caddyfile`). The handler is compiled in (`modules.txt:42`) | **Partly.** An `acme_server` handler inside the compared proxy route list changes the edge table (`stackguards.py:1302-1309`). One placed outside that list is not compared (#212 ruling 1). No dedicated guard: #233's test is not in the tree (no `acme_server` match in `deploy/tests` or `stackguards.py`) |
| 4 | No `pki` CA other than the implicit `local` | No `pki` block in the Caddyfile; `skip_install_trust` :51 | **No.** `stackguards.py:1328-1330` checks only `local`'s `install_trust`. A second CA would not be flagged |
| 5 | No module that verifies JWS or JWT or fetches a JWKS | `modules.txt` (135 standard modules, unchanged since #212) | **Yes, in every build:** `caddy list-modules` must equal `modules.txt` (ADR-0021 item 2). Not a unit test |
| 6 | Component path at the checked versions | `go.mod` :5, :49, :100, :147 | **No.** Review only. E-1 makes any other version a voiding premise, so a change needs a new G3 |

### 3. ADR-0022 deadline

- The row is a High on the request path of a LAN-reachable service (S-120-07), so the deadline is **14 days from first seen** (ADR-0022 item 2).
- `evaluate()` applies an entry while `today <= expires_date` (`image_scan.py:654`), so the #265 entry excepted the row through 2026-12-09 inclusive. The first run that could show it as FAIL is 2026-12-10, which matches the manifest's run 48651864985.
- Counting from 2026-12-09, as the brief does (the conservative reading), the deadline is **2026-12-23**. Counting from 2026-12-10 it is 2026-12-24.
- **On 2026-12-19 the row is not overdue.** Four days are left on the conservative reading. Being overdue adds a notification, never a block (ADR-0022 item 2). The row already blocks `stackctl` regardless of its age.
- I found no code that computes first-seen dates or deadlines (searched `.github`). The tracking issue's own first-seen date governs; I could not read it.
- **R-1 must merge, and a dispatched run must show the row `excepted`, by the end of 2026-12-23 UTC** (M-4).

### 4. #429's rebuild under a renewed exception, and the PR order

- **Yes, #429's rebuild can be published while E-1 covers the v3 row.** E-1 covers "every build from deploy/caddy/image", and its premises are configuration plus exact versions of Caddy, smallstep, go.step.sm/crypto and go-jose v3.
  - A Go toolchain move under T2 (1.26.12) and an x/net override (v0.64.0) change neither.
  - x/net's own requirements may raise `x/crypto`, `x/sys`, `x/text` or `x/term`. `go.step.sm/crypto` uses `x/crypto`, but a raise does not create a path that parses a peer's JWK: reachability is set by configuration.
- **It cannot be published without the renewal.** The strict build scan fails on the v3 row with no active entry. That fails closed and enforces the order by itself.
- **The order (M-5):**
  1. #408 (R-1) merges. Its PR publishes nothing, because `exceptions.json` is not a `caddy-image.yml` path. So "one publish run" holds without combining the two issues.
  2. A dispatched `image-scan` on `main` shows the v3 row `excepted` (M-4).
  3. #429's build-input PR: its `caddy-image.yml` PR build shows 0 blocking and exactly one `EXCEPTED` row, go-jose v3.
  4. The push run publishes and verifies.
  5. #429's pin PR (ADR-0021 item 6).
  6. A dispatched scan shows no blocking `caddy` row. That meets both issues' Done-when.
- **#429 must not carry #408's entry.** That would mean one issue per PR, two security decisions in one G6, and #408's 2026-12-23 deadline tied to #429's T2 approval and module cooldown. Nothing is gained, since #408 triggers no build.
- **The whole #429 chain must finish before E-1 expires.** With D = 2026-12-19 that is 2027-01-18. A lapse in the middle of the chain would block it again.

### 5. R-2 belongs in its own follow-up issue

- It is a different change class: a build-list change to the edge's CA library. It needs G2, may need an ADR-0021 item 3 clarification, and needs its own G3 on the concrete build list, Caddy's own tests on the result, and the trust integration tests.
- It cannot meet this issue's deadline.
- It shares `go.mod` with #429, so it must run after #429 and never interleave with it.
- It does not remove the need for R-1, which is needed as a bridge either way.
- **When to open it** is Marco's decision (D-4). Under the Phase 1 tooling freeze it qualifies only as "fixes a High security flaw". The finding is rated High but is not reachable here. My recommendation is a #243 line with a trigger: if no Caddy release without go-jose/v3 is tagged by D + 16 (two weeks before E-1 expires), open the R-2 issue then. Whichever comes first, a release (the R-3 exit) or R-2, ends the renewal chain.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T408-01 | TB-E LAN → edge, go-jose v3 | D | JWK parsing becomes reachable before authentication (an `acme_server`, a second `pki` CA, the admin API, a non-internal issuer, a JOSE module, a version change) while the entry still hides the High | Low (not reachable); Medium if a premise failed | Ruling 2 premises; guards for 1, 2 and 5; E-1 voiding premises, now including exact versions; 30 days; nothing deployed; S-1 for premises 3 and 4 | V15.2.1, V13.1 | Accepted to D+30 under R-1 |
| T408-02 | TB-X exception record | R, T | The approval is not Marco's own, or it is dated after `added`, or appears twice; `added` is in the future or later than the commit; the span is over 30 days; a duplicate entry rejects the whole file (every scan and the Caddy build exit 2); another entry is edited along the way | Medium (process) | M-1, M-2; validator `image_scan.py:274-292`; `test_stackctl.py:769-783`; `test_caddy_image_script.py:600-610`; `test_image_scan.py:490-493` | V15.1.1 | Open, fix-now |
| T408-03 | TB-X entry lifetime | D, R | The entry lapses again unnoticed, as on 2026-12-09, when 10 days passed before this issue. Every Caddy build fails and the security rebuild chain stalls | Low (fails closed) | M-5 (the chain fits inside D+30); S-2 | V15.1.1 | Open, backlog |
| T408-04 | TB-S #429 rebuild under E-1 | T | #429 changes Caddy, smallstep, go.step.sm/crypto, go-jose v3 or `modules.txt` while E-1 still excepts v3 | Low | E-1 voiding premise on exact versions; M-5 hands the check to #429's G3; `buildlist` and `modules.txt` in every build | V15.2.1 | Open, fix-now (M-5) |
| T408-05 | TB-S R-2 | T, D | The edge CA library moves to an unreleased combination inside this issue, without G2: broken issuance or trust, unexplained neighbours, cooldown skipped | Medium (if done here) | Ruling 5: not in #408; follow-up with G2 and its own G3 | V15.2.1, V15.1.1 | Mitigated by scope |
| T408-06 | PR shape, Done-when | R, T | The PR touches `go.mod`, the Caddyfile, `image_scan.py` or `ci.yml` (which changes the CI mode or voids premises), or the Done-when is claimed while #429's caddy rows still FAIL | Low (process) | M-4, D-2 | V15.1.1 | Open, fix-now |

## Findings that change the merge decision

None beyond the MUSTs. The cap in `test_stackctl.py:770-771` (`#265`, `<= "2026-12-09"`) must move with the entry. That is part of M-2 and takes a few lines in a file the PR changes. Backlog: S-1 (carried, #233) and S-2 (#243).

## MUSTs for G4 (all fix-now)

- **M-1. Marco's decision and approval (T408-02, D-1, D-3).**
  - Marco chooses the route.
  - For R-1, Marco approves E-1 in his own words with the date D, after reading ruling 2. The manifest quotes his message verbatim with its date.
  - An orchestrator or agent message is never that approval. The G0 approval and the skip approvals do not cover the entry text.
- **M-2. Exactly one entry change, and its cap (T408-02).**
  - Replace the lapsed #265 entry in place with E-1. It is still in the file: a second entry with the same (image, package, id) rejects the whole file.
  - The fields:
    - `issue` `#408`;
    - `added` = D, not before Marco's approval and not after the commit date;
    - `expires` ≤ D + 30;
    - exactly one `approved by Marco D` in the justification.
  - The `$comment` and every other entry stay byte-identical.
  - Change `deploy/tests/test_stackctl.py:770-771` to assert `#408` ("every caddy entry belongs to #408") and `expires <= "<D+30>"`. The 30-day loop at :780-783 stays.
  - These must pass unchanged:
    - `deploy/tests/test_caddy_image_script.py:600-610` (one approval, not after `added`, at most 30 days, no "item 4 bound)");
    - `.claude/tests/test_image_scan.py:490-493` (exactly one `caddy` entry, one approval phrase).
- **M-3. Premise and upstream facts on the commit day (T408-01).** Record in the manifest:
  - `go.mod` still has Caddy v2.11.7, go-jose v3 v3.0.5, smallstep/certificates v0.30.2 and go.step.sm/crypto v0.91.0;
  - `modules.txt` and `deploy/caddy/Caddyfile` are unchanged since `96524f9`;
  - read from the module proxy (as data) on the commit day: no go-jose v3 release after v3.0.5, and the newest Caddy release still requires go-jose/v3. Put that date in E-1's "read" phrase.
  - If a fixed v3 or a Caddy release without v3 exists by then, stop and report. Marco then decides between a bridge entry that states the fact and the bump, and the bump's own G3 re-checks the component path.
- **M-4. PR shape, runs and deadline (T408-06).**
  - Changed paths are exactly `.github/image-scan/exceptions.json`, `deploy/tests/test_stackctl.py`, the manifest and docs.
  - Never touched: `deploy/caddy/**`, `stackguards.py`, `image_scan.py`, `caddy_image.py`, `release_images.py`, `ci.yml`, `caddy-image.yml`, `.github/image-scan/Dockerfile`, the ruleset.
  - The PR's `image-scan` runs the validator only, with no scanner call. Any scan mode: stop.
  - `deploy-guards` green; `deploy/tests` and `.claude/tests` green before the push.
  - After the merge, a dispatched `image-scan` on `main`, with its run id recorded, shows:
    - `caddy` `github.com/go-jose/go-jose/v3` GHSA-mgcc-cww5-fp2q `excepted`;
    - as the only `caddy` FAIL rows, #429's stdlib and x/net ids.

    Anything else: stop and report.
  - Merge and dispatch by the end of 2026-12-23 UTC.
- **M-5. Order with #429 (T408-03, T408-04).**
  - #429's build-input PR starts only after #408 has merged, and it carries no `exceptions.json` change.
  - #429's G3 confirms that its build list keeps the four versions in M-3 and `modules.txt`, and that every row raised by its overrides is off the jose path. Its PR build must show 0 blocking and exactly one `EXCEPTED` row, go-jose v3.
  - If #429 must change any of the four versions, E-1 is void: #429 stops and returns to G3.
  - The manifest records the plan for #429 to pin before D+30.

## SHOULDs

- **S-1 (backlog, carried: #212 S-2, #265 S-2, #233).** `caddy_problems` should refuse any `acme_server` handler anywhere in the adapted JSON, and any `pki` certificate authority other than `local`, with red cases in `test_caddyfile.py`. That turns premises 3 and 4 into guards. This is the third acceptance that rests on review for them. It is not fix-now, because the R-1 PR changes neither file.
- **S-2 (backlog #243).** Open the renewal issue for a request-path `caddy` exception at least 7 days before it expires. The 2026-12-09 lapse went unhandled for 10 days and blocked the Caddy security rebuild. Carried with it: #212 S-3, which adds `.github/image-scan/exceptions.json` to the `caddy-image.yml` `pull_request` paths only (never `push`), so that a `caddy` entry change re-proves the build scan on its own PR.
- **S-3 (D-4).** R-2 as its own follow-up issue, on the trigger in ruling 5.

## Exception entry for Marco's approval (E-1, R-1 only)

`D` is the date of Marco's approval. `added` = D, `expires` ≤ D + 30, and `<read date>` is the commit-day date of M-3. With D = 2026-12-19, `expires` is 2027-01-18. The template is not valid JSON for the validator until G4 substitutes the values.

```json
{
  "id": "GHSA-mgcc-cww5-fp2q",
  "image": "caddy",
  "package": "github.com/go-jose/go-jose/v3",
  "justification": "GHSA-mgcc-cww5-fp2q (CVE-2026-116587), github.com/go-jose/go-jose/v3 v3.0.5 in the Caddy v2.11.7 binary of the self-built image (the pinned ghcr.io/mpcs2013/decisya-caddy image and every build from deploy/caddy/image): denial of service when parsing JWKs that contain RSA keys (High, CVSS 3.1 AV:N/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:H). No fixed v3 release exists (fix state: not-fixed, v3.0.5 is the latest), and no Caddy release drops v3 (read <read date>: the newest release, v2.11.9, still requires v3.0.5; Caddy's master dropped v3 on 2026-11-06, unreleased); v4 is raised to 4.1.6 under ADR-0021 item 3 (#212). Remove when a fixed v3 or a Caddy release without v3 is pinned. Component path: caddypki, then the smallstep/certificates v0.30.2 authority, then go.step.sm/crypto v0.91.0 jose, linked into the binary. Class (b), the vulnerable path is not reachable in the deployed configuration (G3 ruling 1 of #212 and its source check at these versions, re-checked under #408): tls internal signs a certificate request made in-process, with no token and no JWK from a peer; Caddy's internal issuer builds the smallstep authority with no provisioners, and only the acme_server directive configures provisioners, which the Caddyfile does not use; the admin API is off; every site uses the internal issuer only; no other standard module verifies JOSE. The Go toolchain pin and the golang.org/x/net and github.com/klauspost/compress overrides (ADR-0021 T2 and item 3) do not touch this path. Void at once, whatever the expiry, if any of these changes: an acme_server directive or a pki CA other than the implicit local one; the admin API turned on in any form; a TLS issuer other than internal, or Caddy as an ACME client; a module added to the build that verifies JWS or JWT or fetches a JWKS; a Caddy version other than v2.11.7, or a smallstep/certificates or go.step.sm/crypto version other than the ones above. Impact if a premise failed: availability only, on the LAN edge before authentication. Caddy is the LAN edge, so under G3 S-120-07 and ADR-0021 item 7 the approval is recorded here: first accepted 2026-10-29 under #212, renewed 2026-11-09 under #265, lapsed after 2026-12-09; renewed under issue #408, approved by Marco D; added D, expires D+30, 30 days. A further renewal needs a new issue, a fresh G3 and a fresh approval.",
  "issue": "#408",
  "added": "D",
  "expires": "D+30"
}
```

**Validator check** (`exception_errors`, `image_scan.py:222-295`):
- exactly the seven keys, all strings;
- the id matches `ID_RE`, `caddy` is in `EXCEPTION_IMAGES`, the package matches `PACKAGE_RE`, and `#408` matches `ISSUE_RE`;
- 30 days ≤ 90, and `added` is not in the future on the CI run date;
- `caddy` is an own-build image, so the justification needs exactly one `approved by Marco D`, not after `added`. "First accepted", "renewed" and "lapsed" deliberately avoid a second phrase;
- no duplicate after the in-place replacement.

The text has no address and no host name.

## Decisions for Marco

- **D-1. Route.** Recommendation: **R-1**. The risks of each route are in ruling 1. In short:
  - R-1 keeps a not-reachable High for 30 more days, and two of its premises rest on review (S-1);
  - R-2 changes the edge's CA on an unreleased module set and cannot land by 2026-12-23;
  - R-3 leaves the row overdue and blocks #429's security rebuild until Caddy releases.
- **D-2. The Done-when.** "No blocking caddy row" cannot be met by #408 alone: #429's stdlib and x/net rows are caddy rows too (run 50478218389: caddy 6 blocking).
  - Recommended: amend it to "no blocking caddy go-jose v3 row" (as in #265 D-1 and #268).
  - Otherwise #408 closes only after #429's pin.
  - Risk: none added; this is scope only.
- **D-3. Approve E-1** in your own words with the date. Your G0 approval of 2026-12-19 is not an approval of the entry text.
- **D-4. R-2.**
  - Recommended: a #243 line with the trigger in ruling 5, so the R-2 issue opens only if no Caddy release without v3 exists by D + 16.
  - The alternative is to open it now, to run after #429. It qualifies under the tooling freeze only as a High fix, and that High is not reachable here.
  - Risk of waiting: a fourth renewal if Caddy has not released by D+30.

## Notes for the orchestrator

- **N-1.** The PR's CI cannot prove E-1 against a scan: the change is validator-only, and `caddy-image.yml` does not run on it. The proof is the post-merge dispatched run (M-4), then #429's PR build (M-5).
- **N-2 (drift, not #408's).** The api, bff and migrator libc6 entries expire 2026-12-20 (`exceptions.json:44-64`), and the keycloak entries expire 2026-12-23 (:8-35). From 2026-12-21, the release path's strict scan and the drift scan will show them unless they are renewed. This is not a flaw, and there is no escalation.

## Could not check

- The upstream facts (Caddy releases and their `go.mod` files, go-jose v3 tags, Caddy master's change of 2026-11-06), and the advisory text.
- The tracking issue's recorded first-seen date (ruling 3), and runs 48651864985 and 50478218389.
- Which modules, if any, R-2 would have to move. That is G2's work if Marco chooses it.
