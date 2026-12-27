<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #427 -->
# Threat delta: postgres and redis rebuilds for busybox r35 and krb5 1.22.5 (#427, #373 follow-up)

- Written 2026-12-27 by security-reviewer (G3, full tier, class ci-tooling), before G4.
- **Scope.** Only what #427 can change:
  - the postgres pin (`18-alpine3.24`) and the redis pin (`8.10.5-alpine`), in all three copies;
  - the postgres and redis entries in `exceptions.json`, new or renewed;
  - the `deploy/tests/test_stackctl.py` caps.

  `image_scan.py`, `release_images.py`, ADR-0015 and ADR-0022, `ci.yml`, `stackguards.py`, and the keycloak, caddy and libc6 entries do not change here, and I did not re-audit them.
- **Sources read (Read, Grep, and the git commands my tools line allows; I ran no scanner and read no registry):**
  - the #427 manifest (all of it); the #373 manifest; the #373 G3 artifact (including the 2026-12-12 re-check);
  - the #347 G3 k5tls addendum and the M-6 record in `docs/ai/pipeline/347.md` :48-53;
  - ADR-0015 (item 3 of the 2026-10-06 amendment); ADR-0022 (items 1, 2 and 4); ADR-0007 with its 2026-12-12 amendment;
  - `exceptions.json` (8 entries; the three redis CVE-2026-140044 entries, `#373`, expiring 2027-01-08; no postgres entry);
  - `test_stackctl.py` :749-781 (the cap `{"#373": "2027-01-08"}`, the 30-day span, `pinned["postgres"] == set()`, the exact redis key set);
  - `image_scan.py` :79-80 and `_keeps_fixed_exception` :634-644;
  - `ContainerImages.cs` :13-64 and :114-154, `images.Dockerfile` :23 and :32, `docker-compose.yaml` :1-39, `docker-compose.stack.yaml` :40-89, `AppHost.cs` :113-186.
  - Searches of `src/` and `deploy/` for `gss`, `krb`, `kerberos`, `pg_hba`, `hostgssenc`, `GssEncryptionMode` and `POSTGRES_HOST_AUTH`. They found only pin-history comments, lock-file hashes, and the `stackguards.py` :759-760 ban on `POSTGRES_HOST_AUTH_METHOD`.
- **Branch state.** `git diff --name-only origin/main...HEAD` lists only `docs/ai/pipeline/427.md`, and `git status --porcelain` is clean. No code has changed yet.
- **Inputs taken as data, not checked by me:**
  - every registry, Docker Hub, Alpine secdb and scan fact in the manifest (the orchestrator's 2026-12-26 and 2026-12-27 reads);
  - the dependency audit (orchestrator, 2026-12-26, on `4b2c947`, `LOCKED_RESTORE=true` locked restore, then `dotnet list package --vulnerable --include-transitive --no-restore`): 39 of 39 projects have no vulnerable packages, and no NuGet or npm change is on this branch.
  - **Missing:** the `npm audit` output (addendum). This does not change the decision, because #427 changes no npm file.
  - **Missing:** the advisory text of CVE-2026-155441 (affected component and function, CVSS vector). Neither the manifest nor my brief has it (F-3).

## Verdict

**PASS-WITH-NOTES.** G4 may start on Marco's decisions D-1 to D-4 below. No High or Medium flaw found in unchanged code. These facts decide the route:

1. **No exception of any kind can cover a postgres row on today's pin (F-1).**
   - Every postgres row is `fixed`, so only ADR-0015 item 3 can except it. Item 3 needs the tag to still resolve to the pin (`_keeps_fixed_exception`, `image_scan.py:639`).
   - `18-alpine3.24` moved off `ac1095d3…` on 2026-12-16. An entry on that pin would validate and never apply, which is a false record (#373 ruling 2.2).
   - So option (c) for the Critical, and any busybox entry on postgres, first needs the head `35e90594…` pinned. Decisions 1 and 2 are linked.
2. **A "not affected" statement only counts as an `exceptions.json` entry** (ADR-0022 item 2).
   - The deploy gate and the scan read nothing else. A statement recorded only in the manifest does not make the scan green and does not meet the Done-when.
   - So option (c) is an item-3 entry on a head pin, or nothing.
3. **No single foreseeable pin clears everything (F-2).**
   - The 2026-12-16 rebuild moved krb5-libs from 1.22.3 to 1.22.4 but kept busybox r31, and `alpine:3.24` was last pushed on 2026-11-08.
   - So krb5-libs is installed by `apk add` when docker-library builds the image, and busybox comes from the Alpine base layer (inference, consistent with #373 S-1).
   - The first docker-library rebuild after the Alpine fix will likely carry krb5 1.22.5. busybox r35 also needs a refreshed `alpine:3.24` base, and the same holds for redis on `alpine:3.23`. Nobody can give a date for that.
4. **Today the scan gives no signal when postgres is rebuilt.** `main`'s postgres tag state is already `moved`, so a further rebuild does not change the scan's state. Pinning the head brings the signal back: the next rebuild turns the state to `moved`, and the run goes red where everyone sees it.
5. **Which GSSAPI paths the postgres server can reach** (observed here and under #347; points marked "upstream" are my knowledge of PostgreSQL and MIT krb5, not observed in this image):
   - `postgres` links `libgssapi_krb5` (#347 M-2 NEEDED list).
   - Decisya configures no Kerberos: no krb5.conf or keytab of its own, no `KRB5` variable, no `krb_server_keyfile`, and no `gss` or `hostgssenc` line. The stack keeps the image's default pg_hba, and `POSTGRES_HOST_AUTH_METHOD` is banned.
   - On `b6972e11…`, #347 M-6 found the stock krb5.conf, no keytab and no `KRB5` variable. Nobody has re-observed this on `ac1095d3…` or `35e90594…`.
   - **Upstream:** on a TCP connection, a GSSAPI-enabled server answers a client's GSS-encryption request and calls `gss_accept_sec_context` on the client's token before it reads pg_hba.conf and before any password. So the token parsing in libgssapi_krb5 and libkrb5 (mechglue, SPNEGO, the krb5 and IAKERB acceptors) can be reached **without authentication** by any peer that can open a TCP connection to postgres.
   - Unix-socket connections never negotiate GSS: the `pg_isready` healthcheck, the init scripts and `stackctl`'s `exec psql`.
   - **Who can reach postgres:**
     - in the stack: the Api, the migrator and Keycloak, on `pg-app` and `pg-kc` (both `internal: true`); no published port; the stack is not deployed (D-008, guava);
     - in development: any process on Marco's host, through the AppHost's published port (`AppHost.cs:182-186`) and the Testcontainers host ports (loopback, per the #87 note; inference);
     - CI runners (ephemeral).

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  AL[alpine:3.24 / alpine:3.23 base: busybox] -->|base refresh, date unknown| DL
  APK[Alpine v3.24 index: krb5-libs 1.22.5-r0] -->|apk add at build| DL[docker-library rebuild: postgres 18-alpine3.24, redis 8.10.5-alpine]
  DL -->|TB-1 7-day cooldown, two-way digest read, provenance| PIN[ContainerImages.cs + images.Dockerfile + Compose]
  EXC[exceptions.json item-3 entries] -->|TB-2 tag unchanged, apk, 30 days| SCAN[image_scan.py: daily schedule, PR delta, stackctl]
  PIN --> SCAN
  REG[registry tag lookup] -->|tag state| SCAN
  PEER[Api / migrator / Keycloak; dev host processes] -->|TB-3 TCP startup packet, GSSENCRequest before pg_hba| PG[(postgres: libgssapi_krb5 / libkrb5)]
  HC[healthcheck CMD-SHELL] -->|fixed string, unix socket| PG
```

- **TB-1** docker-library to the pins: supply chain, under the 7-day cooldown. A waiver lifts the cooldown for one digest.
- **TB-2** `exceptions.json` plus the tag state to the scan's decision: an item-3 entry holds only while the tag resolves to the pin.
- **TB-3** a TCP peer to postgres's GSS acceptor, before authentication (upstream). This is the boundary that decides whether CVE-2026-155441 is reachable.

## Rulings on the five questions

### 1. The Critical krb5-libs CVE-2026-155441 (postgres; first seen 2026-12-26, deadline 2027-01-02)

- **(a) Wait, and accept the row as overdue.**
  - From 2027-01-02, ADR-0022 adds an OVERDUE notification. It adds no block.
  - `stackctl` already refuses any non-excepted row, and the stack is refused anyway (guava).
  - The row stays on `main` until a rebuild with krb5 1.22.5 has passed its cooldown: at the earliest 2027-01-03, plus the time to merge.
  - Evidence needed: none beyond the scan. The pin of the first qualifying rebuild is evidenced under M-4.
  - Exposure while waiting: dev and CI only (fact 5).
- **(b) A one-off cooldown waiver for the first qualifying rebuild.**
  - It would clear the Critical on `main` a few days early. Because nothing is deployed, it buys a green scan and a deadline met, not less exposure in a running stack.
  - That is #373's B3 argument (ruling 2.5), which Marco followed on 2026-12-12 ("no waiver"). It would also be the sixth one-off waiver (#142, #185, #195, #265, #349).
  - Evidence it would need, beyond M-4:
    - Marco's waiver in his own words, for one named digest;
    - the build attestation (docker-library/postgres revision, path `18/alpine3.24`) matched against the official-images listing's `GitCommit` for `18-alpine3.24`;
    - the two-way digest read;
    - a scan that shows krb5-libs 1.22.5-r0 or later and no High or Critical row outside today's 16;
    - before the pin, only read-only `--network none` inspection (#373 N-2).
  - **Not recommended**, unless M-2 finds the vulnerable code reachable before authentication and exploitable for more than denial of service (see D-1).
- **(c) A reachability ruling, leading to an item-3 entry.**
  - **Prerequisite: the interim pin `35e90594…` (fact 1).**
  - The entry spans at most 30 days, and holds only while `18-alpine3.24` resolves to `35e90594…`. It ends at once when the qualifying rebuild is pushed, so the Critical turns red again during that rebuild's cooldown (fails closed, visible).
  - Evidence: M-2. **How I will rule, once M-2 is in:**
    - **Class (a), not present.** The affected code is in a package that is not installed (for example the KDC, kadmind or kpropd in `krb5-server`), or in a plugin no file loads. An entry is acceptable.
    - **Class (b), not reached.** The code is installed, but only a Kerberos client or KDC exchange reaches it, which needs configuration Decisya does not have (a realm, a KDC, a keytab, PKINIT). An entry is acceptable, with void clauses on that configuration (the #347 k5tls clause pattern).
    - **Class (c) or worse.** The code is in the acceptor's token parsing (AP-REQ or ASN.1 decoding, SPNEGO, IAKERB), which any TCP peer reaches before authentication (fact 5). **No entry** for a Critical on that path: the precondition is only a TCP connection, not a credential.
  - A "not affected" statement in the manifest alone is not a route (fact 2).
- **(d) Combinations.** These are possible: (c) with (a) as its fallback, or (c) with (b). My recommendation is D-1.

### 2. The interim pin `postgres:18-alpine3.24@sha256:35e905948140…`

- **Pin it now in #427, as a first PR.** Reasons:
  - It clears the three krb5 1.22.4 Highs well before their deadline (2027-01-17 at the earliest).
  - It is the only way to make any postgres exception possible: the Critical under (c), and busybox under D-3 (fact 1).
  - It brings back the automatic signal for the next rebuild (fact 4).
- **Cost and risk:**
  - It is a digest bump within the same tag, so it needs no ADR-0007 move rules. The build is the same (PostgreSQL 18.7, Alpine 3.24.4), so a collation check is not required; M-1 records `icu-libs` and `musl` anyway.
  - Its PR's delta scan is green: every head key (postgres, package, id) is also at the base, krb5-libs CVE-2026-155441 included.
  - The Integration and AppHost suites need a run on the new pin.
- **Waiting for one pin that clears everything** has no foreseeable date (fact 3). It would carry the krb5 Highs past their deadline and leave option (c) unavailable. I do not recommend it.
- **"One issue, one PR":**
  - CLAUDE.md says "one issue per PR". A PR serves one issue; nothing there says an issue has only one PR. #429 merged as "pr-1" (#456) and a second PR (#457).
  - So #427 can stay open across two PRs:
    - **PR-1:** the interim pin, the redis renewal and any approved entries. Its body says "Refs #427", with no closing keyword.
    - **PR-2:** the pin of the rebuilds that clear the rows, with `Closes #427`.
  - The Done-when is judged only after PR-2. Marco decides this as D-2.

### 3. The busybox rows (postgres r31: 15; redis r30: 12 blocking plus 3 excepted)

- **Deadlines, High 30 days from first seen** (ADR-0022 item 2). Postgres and redis are not on the request path of a LAN-reachable service, so the 14-day rule does not apply. The tracking issue's first-seen dates govern, and the orchestrator confirms them (M-4).

  | Rows | First seen on `main` | Deadline |
  | --- | --- | --- |
  | postgres CVE-2026-140044 × 3 | 2026-12-10 (push run 48651864985, #373 manifest :26) | **2027-01-09** |
  | redis CVE-2026-140044 × 3 | by 2026-12-12 at the latest (#373 manifest :27); excepted since 2026-12-18 | 2027-01-11 at the latest |
  | busybox CVE-2026-124747, -38753, -38754, -38755 on both images (12 + 12 rows); postgres krb5-libs CVE-2026-137717, -144713, -144714 | by 2026-12-18 (scanner database) and on the 2026-12-21 scheduled run | **2027-01-17** (2027-01-20 if the tracking issue says 12-21) |

- **On 2027-01-08 the three redis entries are active for their last day.** They lapse on 2027-01-09, UTC (`today <= expires`).
  - With no rebuild and no renewal, redis shows 15 blocking rows from 2027-01-09, and its CVE-2026-140044 rows are then at or past their deadline.
  - Renewal is possible because the redis pin is still the head: item 3, in place, issue `#427`, a fresh approval, at most 30 days.
  - Renewal needs: the tag read two ways, the official-images listing, and no 8.10.6 (otherwise the tag is frozen, #373 F-4). The class (a) evidence of 2026-12-12 is on the same digest, so it carries over.
- **The four other busybox ids** have no reachability ruling yet: #373 took no exception for them, and I have no advisory text for them.
  - They can take item-3 entries on a head pin (redis now, postgres after the interim pin), but only after a G3 re-check of the texts.
  - That re-check needs, per id: the Alpine secdb and NVD/CNA description, the affected applet and the CVSS vector.
  - Per image, it needs:
    - `busybox --list`;
    - which applets the entrypoint and the stack run. Postgres's healthcheck is `CMD-SHELL`, so busybox `ash` runs a fixed string every 10 seconds; redis's healthcheck is `CMD`, with no shell;
    - that `ssl_client`, which only busybox `wget` uses for HTTPS, is run by nothing in either container.
  - Whether to take more exceptions at all is Marco's call (D-3). On 2026-12-18 he chose "no new exceptions" for #373.

### 4. The Alpine 3.25 line (`18-alpine` = `8b91ad9f…`)

- **Out of scope for #427. No ADR-0007 change is needed, and G2 does not return.**
  - The 2026-12-12 amendment (decision 2) already allows a move "back to `18-alpine`" as a pin change under its rules: a content comparison, the listing, a collation check across Alpine releases, and the unchanged pin rules.
  - The parity test's `^18-alpine(3\.\d+)?$` accepts it.
- **On content, the move is not worth it now:**
  - 10 High or Critical rows against 16, but the same Critical and the same kind of busybox rows, all of them `fixed` with no rebuild;
  - a move across Alpine releases needs the collation check, and probably a refresh plan for Marco's persisted dev volume if `icu-libs` differs.
- It becomes an option, still without G2, only if a 3.25 build clears every row before a 3.24 build does. In that case G3 rules on the move under the amendment.

### 5. Dates and who watches

| Date (UTC) | What | Who |
| --- | --- | --- |
| 2026-12-27 | D-1 to D-4 | Marco |
| from 2026-12-27 | M-2 evidence on `35e90594…` (out of cooldown since 2026-12-23) | orchestrator |
| **by 2026-12-31** (Thursday) | PR-1 committed and merged, so that a class (a) or (b) krb5 entry (if any) is active before the Critical's deadline | orchestrator prepares; Marco approves texts, pushes and merges |
| 2027-01-02 (Saturday) | Critical deadline: the manifest records "excepted" or "overdue" | orchestrator, first session on or after this date |
| **2027-01-06** (Wednesday) | Last day to start a redis renewal PR if PR-1 has not carried it | orchestrator reports to Marco |
| **2027-01-08** (Friday) | Last active day of the three `#373` redis entries; the renewal must merge on or before this UTC date | Marco |
| 2027-01-09 | postgres CVE-2026-140044 deadline | — |
| 2027-01-17 | deadline for the other busybox ids and the krb5 Highs (if not pinned away) | — |
| D + 30 at most | `expires` of every `#427` entry. One common date for all of them; 2027-01-29 if D = 2026-12-30 | Marco's approval date D |

- **Who checks for a rebuild.** The orchestrator (main session), at the start of every session (the "upstream drift first" habit), and at least on 2026-12-29, 2026-12-31, 2027-01-02 (or the first session after it), 2027-01-05 and 2027-01-07. It reads the items in M-4 and appends each read, dated, to the manifest.
- **The automatic detector** is the daily scheduled scan.
  - It signals a redis rebuild today (the tag is unchanged, so a rebuild turns it to `moved`).
  - It signals a postgres rebuild only once the interim pin has merged (fact 4).
  - It never signals a frozen tag, such as Redis 8.10.6 shipping.
- **Who decides:** Marco, on every pin, entry text and waiver.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T427-01 | TB-3, krb5-libs CVE-2026-155441 (postgres) | T, E, D | A TCP peer reaches the vulnerable krb5 code before authentication through GSS-encryption negotiation | High until M-2 rules (Critical; reachability unknown) | Not deployed; `stackctl` refuses any non-excepted row; internal networks in the stack; dev and CI peers only; D-1; linked issue #427 | V15.1.1, V15.2.1 | Open, #427 (M-2, D-1) |
| T427-02 | TB-2, item-3 entries on a pin that is not the head | T, R | An entry written on `ac1095d3…` validates, never applies, and reads as an acceptance | Medium (process) | F-1; entries only on a head pin; M-3 local evaluation with a moved-tag control; tag reads at the commit and before the merge | V15.1.1 | Open, fix-now (M-3) |
| T427-03 | TB-1, interim or rebuilt pins | S, T | A pin inside its cooldown, or a pin that is not the scanned digest | Medium | M-1 and M-4: two-way digest read, provenance, listing, no waiver unless Marco records one | V15.2.1 | Open, G4 |
| T427-04 | TB-2, redis entries expiring 2027-01-08 | D, R | The entries lapse with their rows still present; or they are renewed on a frozen tag (8.10.6 shipped) | Medium (process) | D-3; M-3 (renew by 2027-01-08 UTC, listing, 8.10.6 check); M-4 watch | V15.2.1 | Open, fix-now by decision |
| T427-05 | Detection of postgres rebuilds | R | `main`'s tag state is already `moved`, so a new rebuild gives no signal, and the qualifying rebuild is missed | Low | Fact 4; M-4 manual reads until the interim pin merges | V15.2.1 | Open, G4 (M-4) |
| T427-06 | busybox rows, both images | I, T | An applet with a busybox flaw runs on attacker-controlled input | Low pending advisory text (internal networks; fixed-string healthcheck; no wget or httpd in the stack; not deployed) | D-3; per-id evidence before any entry; re-check of texts | V15.2.1 | Open, D-3 |
| T427-07 | Approval record | R | An entry dated before Marco's approval, approved by an agent's message, or with two approval phrases | Medium (process) | M-3 | V15.1.1 | Open, fix-now (M-3) |

## Findings

- **F-1 (fix-now by decision, Medium, process): option (c) cannot work on today's pin.**
  - What happens: an item-3 entry for the Critical, or for any busybox row, on `ac1095d3…` would never apply (fact 1).
  - Fix: decide D-2 (the interim pin) before or together with D-1, and write a postgres entry only after the interim pin is in the same PR.
- **F-2 (fix-now by decision, Medium, process): the redis exceptions expire before any rebuild can be foreseen.**
  - What happens: the three `#373` entries lapse on 2027-01-09, and busybox fixes need an Alpine base refresh (fact 3). With no decision, redis has 15 blocking rows from 2027-01-09, and the Done-when can then be met for redis only by exceptions or a base refresh.
  - Fix: decide D-3 so that a renewal, if chosen, merges by 2027-01-08 UTC.
- **F-3 (fix-now, Low, manifest lines): the advisory content of CVE-2026-155441 is not recorded.**
  - What is missing: the affected component and function, the CVSS vector, and whether the attacker needs no authentication. Neither the manifest nor my brief has them.
  - Without them, the reachability ruling of option (c) cannot be made.
  - Fix: the orchestrator records them as data (M-2, item 1) before the G3 re-check of any krb5 text.

## MUSTs for G4

- **M-1. Interim pin evidence (if D-2 is approved; T427-03).**
  - **Reads**, at the commit and again just before the merge:
    - `18-alpine3.24` read two ways (the Docker Hub tags API `digest`, and the registry `Docker-Content-Digest` with the index Accept header): it must equal `35e905948140421ac0f2eb620a4c387d3d9de12d20e6654f14917dbd2851e0df`;
    - the push time, 2026-12-16 10:08:59 UTC;
    - the official-images `library/postgres` listing: `18-alpine3.24`, `Directory: 18/alpine3.24`, and a `GitCommit` equal to the build attestation's revision.
  - **Image record:** PG_VERSION 18.7, Alpine 3.24.4, `apk info -v krb5-libs busybox busybox-binsh ssl_client icu-libs musl`.
  - **Scan** with the pinned Grype, recording the database build time. It must show exactly the 15 busybox rows and krb5-libs 1.22.4-r0 CVE-2026-155441, and no other High or Critical row.
  - **Stop and report if the tag has moved** before the commit or the merge. Under D-2's fallback, PR-1 then merges with the pin but without postgres entries, as #373 D-8 (a).
  - **Files:**
    - all three copies change;
    - the `ContainerImages.cs` comment gives the provenance, the tag state at the commit, "no waiver", what the pin clears (the three krb5 1.22.4 Highs) and what it keeps, and the line "Earlier pin (#373): ac1095d3…";
    - the Compose file is regenerated by the AppHost's publish, never edited by hand.
  - **Suites:** the Identity, Api and Bff Integration suites and the AppHost tests on the pin, one project at a time, with bounded run times.
- **M-2. Reachability evidence for CVE-2026-155441, before any krb5 entry text (T427-01, F-3).**
  1. **Advisory, as data, in the manifest:** the Alpine secdb record, the NVD or CNA description and CVSS vector, and the MIT krb5 advisory if there is one. Record the component and function, and whether the attacker needs no authentication.
  2. **On `35e90594…`**, with `docker run --rm --network none --read-only --cap-drop ALL --security-opt no-new-privileges --entrypoint /bin/sh`, no mount, no environment variable and no secret:
     - `apk info -e krb5 krb5-server krb5-server-ldap krb5-pkinit`;
     - `apk info -L krb5-libs`;
     - the file that holds the affected code, and `scanelf -N` for its importers;
     - the `postgres` NEEDED list;
     - #347 M-6 repeated: the stock `/etc/krb5.conf`, no `include` or `includedir`, no `/etc/krb5.keytab`, no `KRB5` variable, and the contents of `/usr/lib/krb5/plugins`;
     - the `pg_hba` line that the image's `docker-entrypoint.sh` writes (expected: `host all all all scram-sha-256`, no `gss` or `hostgssenc`).
  3. **Upstream, as data:** PostgreSQL 18.7's `backend_startup.c` and `be-secure-gssapi.c` from the release source. Record whether the server answers a GSS-encryption request and calls `gss_accept_sec_context` before reading pg_hba and without a keytab.
  4. **The repository search** of `src/` and `deploy/` (done above) is repeated at the commit if either changes.
  - **Stop and report** if any of these is true:
    - a keytab, a realm or KDC line, or a `KRB5` variable is present;
    - a `gss` or `hostgssenc` line is present;
    - an installed server package (`krb5-server`) is present;
    - the affected function is in the acceptor's token path. Then no entry: D-1 falls back to (a).
- **M-3. Entry rules, caps and local evaluation (T427-02, T427-04, T427-07).**
  - **Where entries go.** An entry goes only on a pin that is the tag head at the commit and on the merge day, for `apk` rows, with a span of at most 30 days.
  - **Approval.** `added` is Marco's approval date D, with D no later than the commit date. Each text has exactly one `approved by Marco D`.
  - **Texts.** Each text is drafted by me in a G3 re-check of this artifact once M-2 and the per-id busybox evidence exist. A script compares each text word for word with the approved version.
  - **Redis renewal** (if D-3 approves it):
    - in place (same `image`, `package` and `id`), with `issue` `#427`, a new `added` and `expires`, and a history sentence ("first accepted on 2026-12-12 under #373");
    - it merges on or before 2027-01-08 UTC, after `8.10.5-alpine` and `8.10-alpine` are read two ways, the listing is read, and Redis 8.10.6 is confirmed not to exist.
  - **`test_stackctl.py`:**
    - the cap map gains `"#427"` with the common expiry;
    - the 30-day span and the "no dev-only" assertions stay;
    - the exact key sets for postgres and redis change to the approved sets, and to nothing else;
    - the `#373 D-8 (a)` message changes with them.
  - **Local evaluation** before the commit (`image_scan.py` loaded with `python -I`):
    - `exception_errors()` with today set to the commit date returns no error;
    - `evaluate()` with `tag_state="unchanged"` gives the approved counts with the pinned-digest note;
    - a control with `tag_state="moved"` gives 0 excepted per image.
    - Any other count is a stop.
  - **Never touched:** `image_scan.py`, `release_images.py`, `.github/image-scan/Dockerfile`, `ci.yml`, `stackguards.py`.
- **M-4. Rebuild watch and the final pins (T427-03, T427-05).**
  - **Reads**, by the orchestrator, on the dates in ruling 5, each appended dated to the manifest:
    - the last scheduled `image-scan` on `main`, its "tag state" lines and its "now at" digests;
    - the Docker Hub tags `postgres:18-alpine3.24`, `postgres:18-alpine`, `redis:8.10.5-alpine`, `redis:8.10-alpine`, `alpine:3.24` and `alpine:3.23`;
    - whether `redis:8.10.6-alpine` exists;
    - the official-images listings.
  - **On any new head:**
    - scan it with the pinned Grype and record its krb5-libs and busybox versions and its cooldown end;
    - inspect it only read-only with `--network none` until the cooldown ends;
    - pin it only after the cooldown, unless Marco records a waiver in his own words for that digest (D-1 (b)).
  - **PR-2 pins** a head only if it clears every postgres or redis row that no approved entry covers. Otherwise stop and report.
  - **After each merge,** a dispatched `image-scan` on `main` shows, for postgres and redis, the counts predicted by M-3's local evaluation, with no `stale` note.

## SHOULDs

- **S-1 (backlog #243).** Add to #373's S-1 line: fixed busybox rows on official images wait for an Alpine base refresh, not a docker-library rebuild (fact 3, second case after OpenSSL). The structural remedy is ADR-0007's rejected option 4 (an own-built layer); it needs its own issue, G2, G3 and ADR. One line at G7.
- **S-2 (backlog #243).** The daily scan cannot see a rebuild of a pinned tag once that tag is `moved` (fact 4), nor a frozen tag (ADR-0007 amendment, "Bad"). A log line comparing the "now at" digest with the last-seen one would close this; it needs its own issue under the gate-change rules. One line at G7.
- **S-3 (G7).** PR-1's body says "Refs #427" and has no closing keyword. The manifest keeps a PR-1 section and a PR-2 section, and G6 reviews each PR's diff (PR-2 counts as the one re-check).

## Decisions for Marco

- **D-1. The Critical krb5-libs CVE-2026-155441.**
  - **Recommended: (d), that is (c) then (a), with D-2.**
    - Pin `35e90594…` now (D-2), and gather M-2 on it.
    - If M-2 gives class (a) or (b), approve an item-3 entry in PR-1, after my re-check of its text, aiming to merge by 2026-12-31.
    - If M-2 gives class (c), or the advisory is not available in time, accept the row as overdue from 2027-01-02 and pin the first qualifying rebuild after its cooldown. No waiver.
  - **Risks of (c):**
    - it rests on M-2's advisory read and on upstream knowledge of the GSS path, which nobody has observed in this image;
    - the entry ends at once when the rebuild is pushed, so the Critical turns red again for that rebuild's cooldown;
    - it adds an exception for a Critical, which Marco has not done for postgres before.
  - **Risks of (a):**
    - the Critical stays on `main` past its deadline, at least to 2027-01-03 plus the merge, and longer if the rebuild comes later;
    - an OVERDUE notification;
    - exposure stays on the dev host and in CI: any local process can reach the pre-authentication GSS path, if M-2 places the bug there.
    - Prevention: nothing in the dev environment. Detection: the scan.
  - **(b), a waiver,** is not recommended. It buys a green scan, not less exposure in a stack, and it is the sixth one-off waiver.
    - It is defensible only if M-2 finds a pre-authentication memory-corruption path and Marco wants the dev host's exposure closed some days early.
    - Its risk is the supply-chain window that the cooldown exists for.
    - If chosen, it covers one named digest, with the evidence listed under ruling 1 (b).
- **D-2. The interim pin `35e90594…`, in PR-1 of #427, with #427 open until PR-2.**
  - **Recommended.**
  - **Risks:**
    - one more pin change to evidence and test (M-1);
    - two G6 reviews and two G7 bodies for one issue;
    - the Done-when is judged only at PR-2;
    - a rebuild between commit and merge ends any postgres entry at once. Fallback: merge without postgres entries, as #373 D-8 (a).
  - **Alternative: wait for one pin.** Not recommended: no foreseeable date (fact 3), the krb5 Highs pass 2027-01-17, and option (c) stays impossible.
  - **Alternative: one PR now, amend the Done-when and open a follow-up issue, as #373 did.** Possible, but it spawns another issue.
- **D-3. The busybox rows and the redis exceptions of 2027-01-08.**
  - **Recommended:**
    - (i) Renew the three redis CVE-2026-140044 entries in place under #427, in PR-1. If PR-1 slips, a renewal-only change merges by 2027-01-08 UTC. Same class (a) evidence on the same digest; the tag and the listing are re-read.
    - (ii) For the four other ids on both images, and CVE-2026-140044 on postgres after the interim pin: you decide whether to take item-3 entries at all.
      - If yes, the orchestrator records the per-id evidence (ruling 3), and I re-check texts per id.
      - If no, the rows stay blocking until base refreshes, and pass 2027-01-09 and 2027-01-17 as OVERDUE.
  - **Risks of (i):** the frozen-tag premise if 8.10.6 ships (M-3 checks for it).
  - **Risks of (ii) "yes":** more entries to keep, each ending at once on a rebuild, plus the classing work per id.
  - **Risks of (ii) "no":** the Done-when is not met until both base images are refreshed, a date nobody can give.
- **D-4. The Alpine 3.25 line.**
  - **Recommended:** out of scope for #427. No ADR change and no G2, because the 2026-12-12 amendment already covers a move to `18-alpine`. Revisit only if a 3.25 build clears every row first.
  - **Risk:** the 3.25 head has 6 fewer rows today, and those rows stay on `main`.

## Could not check

- Every registry, Docker Hub, official-images, Alpine secdb and scan fact: these are the orchestrator's reads (M-1, M-4).
- The CVE-2026-155441 advisory content (F-3), and the advisory content of busybox CVE-2026-124747, -38753, -38754 and -38755.
- Whether docker-library installs krb5-libs at build time and takes busybox from the base layer: inference from versions and dates (fact 3).
- PostgreSQL's pre-authentication GSS-encryption path, and MIT krb5's acceptor behaviour without a keytab: upstream knowledge (M-2, item 3).
- The krb5 configuration on `ac1095d3…` and `35e90594…`: observed only on `b6972e11…` under #347 (M-2, item 2).
- The bind address of the Testcontainers and AppHost host ports: inferred from the #87 note, not re-audited.
- The `npm audit` output: not in my prompt. No npm change is on this branch.
