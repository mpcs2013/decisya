<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #429 -->
# Threat delta: Caddy rebuild on Go 1.26.12 and golang.org/x/net v0.64.0, then the pin (#429)

- Written 2026-12-20 by security-reviewer (G3, full tier, class ci-tooling), before G4. G1, G2 and G5 are skipped (manifest, Marco 2026-12-20).
- **Re-checked 2026-12-26** (the one G3 re-check, Marco 2026-12-26: "approve the G3 re-check of #429, as recommended"), on two points only: the M-2 (c) stop and the new builder digest. See "Re-check 2026-12-26" at the end. Marco chose route W on 2026-12-20 (D-1).
- **Scope.** The route for the five `caddy` rows on `main`: `stdlib` go1.26.10 GO-2026-7037, -7051 and -7052 (fixed in 1.26.12), and `golang.org/x/net` v0.62.0 GO-2026-7051 and -7052 (fixed in v0.64.0). The changes are:
  - the `golang` builder line and the x/net override in `deploy/caddy/image/`;
  - the `#265` test anchors;
  - the publish run on `main`;
  - the pin in its three copies.

  The scan code, `caddy_image.py`, `caddy-image.yml`, `exceptions.json`, the Caddyfile, the Compose overlay and every other alias are unchanged and not re-audited.
- **Sources read (Read, Grep and Glob only; no command run):**
  - the manifest `docs/ai/pipeline/429.md` and the frozen #428 notes in `docs/ai/pipeline/428.md:11` (F-1, F-2);
  - `docs/ai/pipeline/408.md` and `408-caddy-go-jose-v3.md` (E-1, ruling 4, M-5);
  - the precedents `self-built-caddy.md` (M-4, S-6), `image-scan-drift-265.md` (ruling 3, M-3) and `caddy-pin-295.md` (M295-1 to M295-4);
  - ADR-0021 (items 1 to 3, 5 to 8, T2, M5), ADR-0014 (pointer line :7, item 4), ADR-0015 through those, and ADR-0022 (items 1 to 4);
  - `docs/runbooks/caddy-image.md`, the whole file;
  - `deploy/caddy/image/Dockerfile` and `go.mod`, both in full;
  - `.github/workflows/caddy-image.yml`, in full;
  - `.github/rulesets/main.json` (the required checks);
  - the caddy lines of `ContainerImages.cs:140-153`, `images.Dockerfile:32-33` and `docker-compose.yaml:78`;
  - `tests/Decisya.Identity.Tests/ContainerImageParityTests.cs:69-144`;
  - `deploy/tests/test_caddy_image_inputs.py:60-130, 255-332, 485-549` and `deploy/tests/test_caddy_image_script.py:675-715, 870-946`;
  - searches of `deploy/tests`, `.claude/tests` and `.github/scripts` for `#265`, `x/net`, `1.26.10` and the current pin.
- **Data, not verified by me:** every upstream fact in the manifest (the Go 1.26.12 release and its announcement, the `golang:1.26.12-bookworm` digest and push time, the x/net v0.64.0 publish time and its `go.mod`), run 50536394500, and the state of open Dependabot PRs. I had no network access.
- Ids: T429-xx (threats), M-1 to M-5 (MUSTs, all fix-now), S-1 to S-3 (SHOULDs), D-1 to D-3 (Marco's decisions), R-1 (re-check finding). No address or host name appears below.
- **No High or Medium flaw found in unchanged code.**

## Verdict

**PASS-WITH-NOTES.** G4 may start once Marco has chosen a route under D-1. Route W is recommended. G4 works under M-1 to M-5.

- **The two-PR split of F-2 cannot give a green build on either of its PRs.** This is the finding that decides the route (ruling 1).
  - The build scan in `caddy-image.yml` is strict D-2: a finding with a fix blocks, and no exception is possible (ADR-0021 items 5 and 7).
  - A PR that moves only the `golang` line still carries x/net v0.62.0. Its two x/net rows are fixed in v0.64.0, so they block.
  - A PR that moves only x/net still carries go1.26.10. Its three stdlib rows are fixed in 1.26.12, so they block.
  - Whichever PR goes first, its PR build is red and its push run publishes nothing. Only the second PR's build can show "0 blocking and exactly one excepted row" (#408 M-5).
  - The `caddy-image` build is not a required check (`main.json:43-87`), so merging a red build is possible, but only by deliberately merging over a red security scan.
- **Waiting for the builder's cooldown removes the conflict.** The cooldown ends 2026-12-26 07:23 UTC. After that, both changes are outside their cooldowns, so T2 is not needed and one build-input PR may carry both, with a green build.
  - The chain still fits before the ADR-0022 deadline (about 2027-01-01) and well before E-1 expires (2027-01-18).
  - Nothing is deployed, and `stackctl` refuses these rows anyway (ADR-0022 item 4). The six days T2 would gain buy no reduction in exposure.
- **E-1 is not voided by either route** (ruling 4), provided M-3 holds.

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  GO[("Docker Hub: golang:1.26.12-bookworm<br/>sha256:d82c8c8d…adeb0, pushed 12-19 16:23 UTC<br/>(re-push; 39b7bfce…dfa7 not used)")]
  PX[("proxy.golang.org + sum.golang.org<br/>x/net v0.64.0, 12-08, and the seven<br/>modules it raises (M-2 c)")]
  subgraph IN["deploy/caddy/image (review-required)"]
    DF[/"Dockerfile builder line"/]
    GM[/"go.mod x/net override, go.sum"/]
    MT[/"modules.txt (unchanged)"/]
  end
  subgraph PRB["caddy-image.yml pull_request: build only"]
    B1["inputs, buildlist, inspect,<br/>strict Grype + active caddy entries (E-1)"]
  end
  subgraph PUSH["caddy-image.yml push on main"]
    B2["build"] --> P["publish (packages: write)"] --> V["verify (exact identity)"]
  end
  GH[("GHCR decisya-caddy:2.11.7-&lt;merge sha&gt;")]
  subgraph PIN["pin PR (Closes #429)"]
    C1[/"ContainerImages.cs"/] --> C2[/"images.Dockerfile"/] & C3[/"docker-compose.yaml (publish)"/]
  end
  S["ci.yml image-scan on main (dispatch): Done-when"]
  GO --> DF
  PX --> GM
  DF & GM & MT --> B1
  IN --> B2
  V --> GH -- "digest from publish output; Marco's cosign verify" --> C1
  C1 --> S
```

- **TB-B, the builder image to the build (changed).** The toolchain is the most powerful build input: it compiles every module and emits the binary. The cooldown is the control against a freshly hijacked image (T429-01).
- **TB-M, the module proxy to `go.mod` (changed).** The x/net override and any modules it raises (T429-02, T429-03).
- **TB-P, the PR sequence and the publish run (changed).** Which commit's image gets pinned, and which build proves it (T429-04, T429-05).
- **TB-A, GHCR to the pin (changed reference, same mechanism as #225 and #295).** Provenance of the pinned digest (T429-05).

## Rulings

### 1. The PR sequence

| Route | PRs | Proof each PR can give | Risks |
| --- | --- | --- | --- |
| **W: wait for the cooldown (recommended)** | **PR-1** (build inputs, `Refs #429`), opened after 2026-12-26 07:23 UTC: the builder line, the x/net override, `go.sum`, the anchors and docs. **Publish run** on `main` at PR-1's merge commit. **PR-2** (the pin, `fix(deploy)`, `Closes #429`). | PR-1's build is green: go1.26.12, x/net v0.64.0, 0 blocking, exactly one excepted row (go-jose v3). This is the full end state in one build. PR-2 then follows the #295 procedure. | Time-to-fix on the pinned image is about 6 days longer. Over the holidays the chain could slip past 2027-01-01: the drift row becomes overdue, which is a notification and not a block, and nothing is deployed. If Docker re-pushes the `1.26.12-bookworm` tag before 12-26, its new digest starts a new cooldown (M-2 (a) stops). |
| **T: T2 now, split per F-2** | **PR-1a** (x/net override, anchors, docs; no T2 needed, because the x/net cooldown ended 2026-12-15). **PR-1b** (T2: the `golang` line and its comments only). **Publish run** at PR-1b's merge commit. **PR-2** (pin, `Closes #429`). Order: x/net first, then T2. | PR-1a's build is **red by design**: the three stdlib rows block, the x/net rows are gone and go-jose v3 is excepted. Its push run fails at the scan and publishes nothing. PR-1b's build is the first green one, so it proves T2 condition 3 and the end state together. | Merging PR-1a means merging over a red, non-required security build, which weakens the habit that a red `caddy-image` build is a stop. Three PRs and two T2 records instead of two PRs. The builder is pinned inside its cooldown (T2's accepted residual, Low under #188 M-4). Gain: about 6 days on an image that is not deployed. |
| T, golang first | PR-1b, then PR-1a | Both red or both partial: the T2 PR's push run fails on the x/net rows, and the T2 image is never published | **Rejected.** The T2 PR would then never be the PR that publishes. |
| One combined PR inside the cooldown | — | — | **Rejected.** It breaks T2 condition 1 ("the PR changes nothing else"). It would need a one-off T1 waiver, which is what F-2 avoided. |

- **Only PR-2 carries `Closes #429`.** PR-1 (or PR-1a and PR-1b) carry `Refs #429`.
- **The pinned image must be the newest push build.** Its tag commit is the merge commit of the last PR that touches a `caddy-image.yml` push path (`deploy/caddy/image/**`, the workflow, `caddy_image.py`). No other change to those paths may merge between PR-1 and PR-2 (M-1 (c)).
- **PR-2 branches from `origin/main` after the publish run**, so that it contains the tag's commit.

### 2. T2 for `golang:1.26.12-bookworm@sha256:39b7bfce…dfa7` (route T only; superseded)

**Superseded (re-check 2026-12-26).** Marco chose route W (D-1, 2026-12-20), and the tag has since moved to `sha256:d82c8c8d…adeb0` (M-2 (a)), so this ruling no longer applies to any PR of #429. It stays below as the historical alternative only; a T2 for any digest would be a new G3 decision.

All of #188 M-4, as written in the runbook's T2 section, must hold for PR-1b:

1. **Scope.** PR-1b changes the `FROM … AS builder` line to `docker.io/library/golang:1.26.12-bookworm@sha256:39b7bfce54bd28bb8f0a8e9366dab21886e16a43ef28a182a072e64de713dfa7`. It also changes the comment on that line, which names "ADR-0021 T2" and `#429`, and the golang sentence of the "Pins resolved" comment (`Dockerfile:15-17`). It may also change the manifest and docs. Nothing else changes: no `go.mod`, `go.sum`, test, BusyBox, distroless or other file.
2. **Announcement.** The Go team's own announcement of go1.26.12 (golang-announce or the go.dev release history) calls it a security release and lists ids that cover GO-2026-7037, -7051 and -7052, or their CVE aliases. The manifest records the link and the ids. A pre-announcement, a third-party report or an agent summary is not enough.
3. **Digest read two ways on the commit day.** The Docker Hub tags API `digest` and the registry's `Docker-Content-Digest` (index `Accept` header) both equal `sha256:39b7bfce…dfa7`, and `tag_last_pushed` is still 2026-12-19T07:23:23Z. If the tag has moved, stop: a new digest is a new T2 decision.
4. **Build log.** PR-1b's `caddy-image` build shows `binary: go1.26.12` and passes the `GOVERSION` binding (`Dockerfile:54-59`). Its scan shows no GO-2026-7037, -7051 or -7052 row and 0 blocking, with go-jose v3 the only excepted row.
5. **24 hours.** Met: the image was pushed 2026-12-19 07:23 UTC. The manifest records whether the advisory reports exploitation in the wild (S-6, data only).
6. **Approval.** Marco writes it in his own words, with the date. The manifest quotes it verbatim. An orchestrator or agent message is never that approval, and the G0 approval does not cover it. The approval must name at least these, in his own wording:
   > "T2 for #429, `<date>`: I approve moving only the golang builder line of deploy/caddy/image/Dockerfile to golang:1.26.12-bookworm@sha256:39b7bfce54bd28bb8f0a8e9366dab21886e16a43ef28a182a072e64de713dfa7, pushed 2026-12-19 07:23 UTC, inside its cooldown (which ends 2026-12-26 07:23 UTC), under ADR-0021 T2 and #188 G3 M-4. I have read the Go 1.26.12 security announcement `<link>` and the two digest reads in the manifest."

**Ruling: waiting (route W) is better.** T2 exists to shorten exposure on a running edge. Here:
- nothing is deployed;
- `stackctl` refuses these rows whatever T2 does;
- W reaches the end state with one green build instead of a red merge;
- W leaves 4 to 5 days of slack before about 2027-01-01, and 3 weeks before E-1 expires.

T2 stays a valid choice under the conditions above if Marco prefers it.

### 3. The x/net v0.64.0 override and the `#265` anchors

- **Keep the id list and append to it (the D-4 question of #428's frozen draft).** The new line is:
  `require golang.org/x/net v0.64.0 // indirect; override GO-2026-6603,GO-2026-6604,GO-2026-6605,GO-2026-6606,GO-2026-6607,GO-2026-6608,GO-2026-6609,GO-2026-6610,GO-2026-6611,GO-2026-6612,GO-2026-6613,GO-2026-6617,GO-2026-6860,GO-2026-7051,GO-2026-7052 #429`
  - **Why keep it.**
    - The override is a deviation from Caddy v2.11.7's own x/net v0.59.0, and every listed id is still present in that upstream version. The full list is therefore the true reason for the deviation.
    - Dropping the old ids would understate it. When a Caddy release ships x/net between v0.60.0 and v0.63.x, a reviewer would no longer see which of the deviation's reasons remain.
    - This is the #265 precedent (M-3 (a): "the existing id list with GO-2026-6860 appended").
    - Keeping the list also keeps the `override GO-2026-6603,` fixture at `test_caddy_image_inputs.py:531` valid.
  - **Risk of keeping it:** none to the gate. The stale-override check is by version, not by id (`caddy_image.py buildlist`), and `OVERRIDE_COMMENT` accepts any number of ids.
  - **The issue reference is `#429`.** The format allows one issue (`#<issue>`, ADR-0021 item 3), and the last issue that moved the line is named, as #265 replaced #188.
- **The anchors move with the line, in the same PR (PR-1, or PR-1a under route T):**
  - `deploy/tests/test_caddy_image_inputs.py:287-288`: `endswith(" #265")` becomes `" #429"`, and the message changes with it;
  - `:500`: the regex ends `#429$`;
  - `:525`: the fixture becomes `"GO-2026-7052 #429"` to `"GO-2026-7052"`;
  - `:528`: the pattern is `GO-\S+ #429$` and the replacement `\1#429`;
  - `:534`: the fixture becomes `"GO-2026-7052 #429"` to `"GO-2026-7052 #265"`. The earlier issue must now be refused, which is a stronger red case than `#142`;
  - **`deploy/tests/test_caddy_image_script.py:942`**, which the brief does not list: `self.sub("GO-2026-6860 #265", …)` becomes `"GO-2026-7052 #429"`. Its fixture asserts that the text exists (`:899`), so without this change it fails, and it never passes silently.
  - Nothing else moves. The compress override keeps `#265` and the v4 override keeps `#212`. The `1.26.10` strings in `deploy_common.py:253`, `test_caddy_image_script.py:464, 687` and `.claude/tests/test_image_scan.py:307` are synthetic fixtures that only check presence, so they stay.
  - No test may be weakened: no regex may be loosened to accept any issue, and no red case may be removed.

### 4. E-1's void conditions

- E-1 is void if Caddy (v2.11.7, `go.mod:5`), smallstep/certificates (v0.30.2, `:100`) or go.step.sm/crypto (v0.91.0, `:147`) moves, if go-jose v3 moves from v3.0.5 (`:49`; #408 M-3), or if a module is added (`modules.txt`).
- **Neither route changes any of them by design.**
  - The toolchain is not a module.
  - ~~x/net v0.64.0's own requirements can raise only `golang.org/x/crypto`, `x/sys`, `x/term` and `x/text`.~~ **Corrected at the re-check (2026-12-26):** minimal version selection raises the whole closure, not only x/net's own requirements. x/net v0.64.0 raises `golang.org/x/crypto`, `x/sys`, `x/term` and `x/text`, and x/text v0.44.0's `go.mod` raises `x/sync`, `x/mod` and `x/tools` one level further. M-2 (c) lists the seven, with their exact versions. Minimal version selection only raises, no module is added, and none of the four premise modules is among the seven.
  - A raised `x/crypto` is not on the `caddypki` → smallstep `authority` → `go.step.sm/crypto/jose` path as a reachability change (#408 ruling 4).
- **What the PR body of each build-input PR must show** (M-3):
  - the `go.mod` diff, with lines :5, :49, :100 and :147 untouched;
  - no `modules.txt` and no `exceptions.json` in the diff;
  - the build's `caddy list-modules … equal to modules.txt: True`;
  - the `binary:` (`go version -m`) lines for caddy v2.11.7, go-jose/v3 v3.0.5, smallstep/certificates v0.30.2 and go.step.sm/crypto v0.91.0;
  - the Grype line. Under W, and in PR-1b under T, it must read 0 blocking with exactly one `EXCEPTED` row, `github.com/go-jose/go-jose/v3` GHSA-mgcc-cww5-fp2q. In PR-1a under T, the three stdlib rows are the only blocking rows.
  - Any other result: stop and return to G3.

### 5. The pin PR (PR-2)

- **The three copies, as in #295:**
  - `ContainerImages.cs`: `CaddyTag`, `CaddySha256` and the comment above them;
  - `images.Dockerfile`: the caddy comment and `FROM` line;
  - `docker-compose.yaml:78`: from a fresh AppHost publish only, never by hand.
- **Tests.** No literal Caddy pin test exists. `ContainerImageParityTests` (the tag regex, three-way equality) and the Compose drift check cover it, so no test has to move. A literal pin test in the style of the collector's (`:113-126`) is optional (S-3).
- **CI.** The PR's `image-scan` runs in delta mode, with `caddy` the only changed alias.
  - The head must show 0 new blocking and one excepted row (go-jose v3).
  - The five Go rows appear only at the base. They are logged as "fewer at the head", because the reference changed.
  - `caddy-image.yml` does not run, because no build path changes.
- **Runtime evidence:** `deploy-guards` (`test_caddy_image_tools.py` on the new digest) and the `Category=Integration` `CaddyRootTrustTests` in Api and Bff.
- **The Done-when** is a dispatched `image-scan` on `main` after the merge, with no GO-2026-7037, -7051 or -7052 row on `caddy` and go-jose v3 `excepted` (M-5).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T429-01 | TB-B builder image | T, E | A toolchain image pinned inside its cooldown, or one re-pushed under the same tag, emits a backdoored edge binary | Medium (inherent), Low likelihood | W: cooldown expired, digest read two ways on the commit day, push time unchanged; T: #188 M-4 in full, ruling 2; `GOVERSION` binding in every build | V15.2.1, V15.2 | M-2 (a) met for `d82c8c8d…adeb0` (manifest, read 2026-12-26 16:23:10 UTC; commit `21fc588` at 16:30:59 UTC); build proof open for G6 (M-3) |
| T429-02 | TB-M x/net override | T | The override raises more than M-2 (c)'s seven modules, or other versions than listed, or uses versions inside their cooldown, or `go.sum` is hand-edited | Medium | M-2 (b) to (d): `buildlist`, `go mod verify` and `tidy -diff`, proxy `.info` times, no `go get`; the exact list of M-2 (c) (re-check) | V15.2.1 | Local evidence met (manifest 2026-12-26); CI `buildlist` open for G6, fix-now |
| T429-03 | TB-M E-1 premises | T, R | A premise version or `modules.txt` changes while E-1 still excepts go-jose v3 | Low | Ruling 4; M-3; `modules.txt` check in every build | V15.2.1, V13.1 | Open, fix-now (M-3) |
| T429-04 | TB-P sequence | T, R | A red security build is merged as routine; the pinned image is not the newest push build, or was built without both fixes; a Dependabot merge on `/deploy/caddy/image` lands mid-chain (a Caddy bump voids E-1) | Medium (process) | Ruling 1; M-1 | V15.1.1 | Open, fix-now |
| T429-05 | TB-A pin provenance | S, T | The pinned digest is not the push-run image: a typo, a `dryrun-` image, a tag lookup or another identity | Medium (if missed) | M-4: digest from the publish output, Marco's `cosign verify`, verify job green, parity regex | V15.2, V15.2.1 | Open, fix-now |
| T429-06 | LAN edge: stdlib and x/net rows | D, T | Fixed Highs stay in the pinned pre-authentication edge image | High (pre-auth edge), not exposed | Nothing deployed; `stackctl` refuses (ADR-0022 item 4); this chain; the ADR-0022 deadline of about 2027-01-01 | V15.1.1, V15.2.1 | Mitigated (no exposure), tracked by #429 |
| T429-07 | Deadlines | D | The chain outlives E-1 (2027-01-18), so every Caddy build blocks again mid-chain | Low (fails closed) | M-5 dates | V15.1.1 | Open, fix-now |

## MUSTs for G4 (all fix-now)

- **M-1. Route, preconditions and file sets (T429-04).**
  - (a) Marco chooses W or T (D-1) in his own words. The manifest quotes the choice.
  - (b) **Before PR-1 (or PR-1a), the manifest records #408 M-4:** run 50536394500 (or a later dispatched run) on `main` shows `caddy` go-jose v3 GHSA-mgcc-cww5-fp2q `excepted`, and only #429's five ids as `caddy` FAIL rows. Today the #429 manifest lists the rows but does not state the `excepted` result, and `408.md:107` still says "pending". If the run shows anything else, stop.
  - (c) **No other change to a push path merges from PR-1 to PR-2.** Hold every Dependabot PR on `/deploy/caddy/image` (docker or gomod) until PR-2 merges. A Dependabot `golang` 1.26.12 PR or an x/net security-update PR duplicates PR-1. Marco closes or holds it; never merge both.
  - (d) **File sets.**
    - PR-1 (W): `deploy/caddy/image/Dockerfile` (builder line and its comments), `go.mod`, `go.sum`, `deploy/tests/test_caddy_image_inputs.py`, `deploy/tests/test_caddy_image_script.py`, the manifest and docs.
    - PR-1a (T): the same without the Dockerfile.
    - PR-1b (T): ruling 2, item 1.
    - Never touched in any PR: `modules.txt`, `main.go`, the BusyBox and distroless lines, `exceptions.json`, `image_scan.py`, `caddy_image.py`, `release_images.py`, `caddy-image.yml`, `ci.yml`, `dependabot.yml`, the ruleset, the Caddyfile.
    - PR-2: ruling 5 only.
  - (e) Under T, PR-1a merges with its red `caddy-image` build only if the red rows are exactly the three stdlib ids. The manifest says so before the merge.
- **M-2. Build inputs (T429-01, T429-02).**
  - (a) **Builder line (updated at the re-check, 2026-12-26).**
    - The builder is `docker.io/library/golang:1.26.12-bookworm@sha256:d82c8c8dab5c865232fec0667bc1d1e7796800739ec1cac0c9ba88dd744adeb0`, `tag_last_pushed` 2026-12-19T16:23:02Z (Marco 2026-12-26, under this item's stop). The earlier `sha256:39b7bfce…dfa7` (pushed 07:23:23 UTC) is not used.
    - Read two ways after its cooldown: Docker Hub tags API `digest` and the registry's `Docker-Content-Digest` (index `Accept` header) both equal `d82c8c8d…adeb0`, push time unchanged. **Met:** manifest, 2026-12-26 16:23:10 UTC.
    - The commit that moves the line, the push and the PR all come after 2026-12-26 16:23 UTC. **Met for the commit:** `21fc588`, 16:30:59 UTC.
    - If the tag moves again before PR-1's build, nothing changes: the line pins by digest, so the build uses `d82c8c8d…adeb0` whatever the tag says. Do not move the line to a newer digest inside this issue.
    - Update the "Pins resolved" comment (`Dockerfile:15-17`) for 1.26.12 and the read date. **Done** in `21fc588` (it names the 16:23 UTC push).
    - Route W needs no Go announcement (that was T2 condition 2). The proof that 1.26.12 fixes the three stdlib ids is the PR-1 build itself (M-3): `binary: go1.26.12`, the `GOVERSION` binding, and no GO-2026-7037, -7051 or -7052 row in its strict scan.
  - (b) **x/net.** Edit the line by hand to ruling 3's exact text, then run the runbook's `go mod tidy` step in a pinned builder container. Under W before 2026-12-26, or under T for PR-1a, use the builder pinned today (`1.26.10`, `632dff73…`), so that no in-cooldown image runs on the host. Never run `go get`.
  - (c) **Neighbours (rewritten at the re-check, 2026-12-26).** The override changes exactly these eight modules, at exactly these versions, and no other:

    | Module | `main` | PR-1 | Compiled | Raised through | Proxy `.info` Time |
    | --- | --- | --- | --- | --- | --- |
    | `golang.org/x/net` | v0.62.0 | v0.64.0 | yes | the override (ruling 3) | 2026-12-08T21:49:24Z |
    | `golang.org/x/crypto` | v0.58.0 | v0.60.0 | yes | x/net v0.64.0 | 2026-12-04T22:11:39Z |
    | `golang.org/x/sys` | v0.49.0 | v0.50.0 | yes | x/net v0.64.0 | 2026-11-06T19:57:40Z |
    | `golang.org/x/term` | v0.47.0 | v0.48.0 | yes | x/net v0.64.0 | 2026-11-09T16:29:12Z |
    | `golang.org/x/text` | v0.43.0 | v0.44.0 | yes | x/net v0.64.0 | 2026-11-09T16:29:39Z |
    | `golang.org/x/sync` | v0.24.0 | v0.25.0 | yes | x/text v0.44.0 | 2026-10-15T16:17:03Z |
    | `golang.org/x/mod` | v0.41.0 | v0.42.0 | no, graph only | x/text v0.44.0 | 2026-10-09T20:24:17Z |
    | `golang.org/x/tools` | v0.51.0 | v0.52.0 | no, graph only | x/text v0.44.0 | 2026-10-10T19:29:17Z |

    - **`go.mod`:** only the x/net override line and the `// indirect` lines of x/crypto, x/sync, x/sys, x/term and x/text change. No x/mod or x/tools line is added.
    - **`go.sum`:** exactly 12 lines change, the `h1:` and `/go.mod` lines of the six compiled modules above. No line for x/mod or x/tools. (Read in the branch diff at the re-check: met.)
    - **The PR-1 CI `buildlist` step** (`caddy_image.py buildlist`, summary "Caddy build list against upstream") must show:
      - the `golang.org/x/net` row with `ours` v0.64.0 and status `override`;
      - each of the other seven rows with `ours` exactly as in the PR-1 column and status `raised by an override`. The `upstream` column is Caddy v2.11.7's own version and is below `ours`;
      - every other row unchanged from the same table in the latest successful `caddy-image` run on `main` before PR-1. If that run's summary can no longer be read, use the manifest's before and after `go list -m all` record (596 modules, these eight the only differences): no other row may show an `ours` version that differs from `main`;
      - no `UNEXPLAINED` or `missing` row, no `PROBLEM` line and no stale override, and the closing line "every difference from the upstream build list is an annotated override or raised by one".
      G4 records the table rows for the eight, with the run id, in the manifest and the PR body. G6 checks them against this list.
    - **Cooldown:** every version above is between 18 and 78 days old on 2026-12-26, so the 7-day module cooldown (ADR-0021 T2) is met.
    - The `go` line stays `go 1.26.0`, and no `toolchain` line is added. If tidy changes either: stop.
    - **Stop** on any of these: another changed row; another version for one of the eight; a new module path (`modules.txt` or the module count changes); `UNEXPLAINED`, `missing` or a stale problem. G3's one re-check is now used, so the stop goes to Marco for a decision and does not come back as a second re-check.
  - (d) **`go.sum`** changes only for the moved modules. `go mod verify` and `go mod tidy -diff` pass in the build.
  - (e) **Anchors** exactly as in ruling 3. `deploy/tests` is green locally and in the PR's `deploy-guards`.
- **M-3. E-1 evidence in each build-input PR (T429-03).** The PR body and the manifest carry ruling 4's list: the untouched premise lines, no `modules.txt` or `exceptions.json` in the diff, `list-modules` equal, the four `go version -m` lines, and the Grype result. Under W, and in PR-1b under T, the build log also shows `binary: go1.26.12`, `golang.org/x/net v0.64.0`, and none of the five ids. Record the run ids. If any premise version differs, E-1 is void: stop and return to G3 (#408 M-5).
- **M-4. Publish run and pin (T429-05).** The #295 procedure (M295-1 to M295-3) applies unchanged:
  - (a) The push run is for the merge commit of the last build-input PR: event `push`, conclusion `success`, `verify` green. Copy the tag `2.11.7-<40 hex merge commit>` and the digest from its publish output; a registry lookup is corroboration only.
  - (b) Marco runs the printed `cosign verify` (`--runner docker`) and, if the attestation payload is missing, `verify-attestation --type cyclonedx`. The manifest records the result by shape and digest before G6.
  - (c) The manifest records the SBOM of the pinned digest: `stdlib` 1.26.12, x/net v0.64.0, caddy v2.11.7, go-jose v3 v3.0.5 and v4 v4.1.6, compress v1.20.2, smallstep/certificates v0.30.2 and go.step.sm/crypto v0.91.0. Any difference: do not pin.
  - (d) PR-2 uses commit type `fix(deploy)` and ruling 5's file set. The comments name #429, the run id and the verify result, and keep one "Earlier pin (#295)" history line. The PR's `image-scan` runs in delta mode with only `caddy` changed and head 0 new blocking, 1 excepted. `deploy-guards`, the drift check, `ContainerImageParityTests` and the Api and Bff `CaddyRootTrustTests` are green.
- **M-5. Done-when and dates (T429-06, T429-07).**
  - After PR-2 merges, a dispatched `image-scan` on `main` shows no GO-2026-7037, -7051 or -7052 row on `caddy`, and go-jose v3 `excepted`. Record its run id in the manifest. Only then is #429 done.
  - Target: PR-2 merged and that run green by 2027-01-01 (ADR-0022). Hard limit: before 2027-01-18 (E-1).
  - If the chain cannot finish by 2027-01-11, report it to Marco then, so that a renewal issue for E-1 can open 7 days ahead (#408 S-2).

## SHOULDs

- **S-1 (fix-now if PR-1 touches the runbook, else #243).** `docs/runbooks/caddy-image.md:48` still says the build uses Go 1.26.10 and x/net v0.60.0 (it has been v0.62.0 since #265). Bring it to 1.26.12 and v0.64.0 in PR-1 as a docs line.
- **S-2 (process).** Under route T, PR-1a's body says in its first line that its `caddy-image` build is expected red on exactly the three stdlib ids, and why. A red build is then never read as routine.
- **S-3 (optional, PR-2).** A literal Caddy pin assertion like the collector's (`ContainerImageParityTests.cs:113-126`) would catch a pin that is parity-equal but wrong. The #295 precedent did without one, and M-4 (c) covers it.

## Decisions for Marco

- **D-1. Route.** Recommendation: **W**, one build-input PR after 2026-12-26 07:23 UTC, then the pin PR.
  - Risks of W: about 6 more days of fixed Highs in an image that is not deployed. Holiday slippage past about 2027-01-01 (overdue is a notification only). A re-push of the tag restarts the cooldown.
  - Risks of T: one PR merged over a red, non-required security build. A builder pinned inside its cooldown (T2's Low residual). Three PRs and the T2 record and approval (ruling 2's text, in your own words).
- **D-2. The override annotation.** Recommendation: keep the cumulative id list, append GO-2026-7051 and -7052, and name `#429` (ruling 3).
  - Risk of keeping: none to the gate, and the line is longer.
  - Risk of dropping the old ids: the record understates why the module deviates from Caddy's build list, and the `:531` fixture must change.
- **D-3. Dependabot PRs on `/deploy/caddy/image`.** Hold them all until PR-2 merges, and close any duplicate of PR-1 (M-1 (c)). Risk of merging one mid-chain: a new push image that nothing pins. A Caddy bump would also void E-1 and send #429 back to G3.

## Always-check items

- BFF cookies, tokens, antiforgery, JWT validation, BOLA, tenant filter, validation, SQL and AI lanes: not touched.
- Secrets and logs: none enter the change. The verify output is recorded by shape and digest only.
- Dependencies: no new module, package or tool. x/net is a version change of an existing override. The raised neighbours are limited to M-2 (c)'s seven, all `golang.org/x` modules already in the graph. NuGet audit (orchestrator, 2026-12-26, locked restore, then `dotnet list package --vulnerable --include-transitive`): 39 of 39 projects have no vulnerable packages. No NuGet or npm change in the branch.
- CI and release: no workflow, action or permission change. The pin rides a `fix(deploy)` release (ADR-0021 item 6).
- Key change: none.

## Could not check

- The Go 1.26.12 announcement and its ids, the digest and push time of `golang:1.26.12-bookworm`, and whether the tag has been re-pushed since.
- x/net v0.64.0's `go.mod` requirements and the publish times of any raised module.
- Run 50536394500's `excepted` line for go-jose v3.
- Open Dependabot PRs on `/deploy/caddy/image`.
- At the re-check: the new digest's two reads, its push time, the proxy `.info` times, the `.mod` files of x/net v0.64.0, x/text v0.44.0 and x/sync v0.25.0, and the `go list -m all` before and after. All are the orchestrator's data in the manifest's "G4 evidence". I read the branch diff of `deploy/caddy/image` myself, and it matches that data. Why the tag was re-pushed is not known; the new digest's own full cooldown covers it.

## Re-check 2026-12-26

The one G3 re-check, approved by Marco on 2026-12-26. It covers only the two points below. Verdict unchanged: **PASS-WITH-NOTES**. G4 may continue with PR-1 under the updated M-2.

- **1. The M-2 (c) stop: accepted. The three extra rows are allowed for PR-1.**
  - **What happened.** `go mod tidy` in the pinned builder also raised `golang.org/x/sync` (v0.24.0 to v0.25.0, compiled), `x/mod` (v0.41.0 to v0.42.0) and `x/tools` (v0.51.0 to v0.52.0). x/mod and x/tools are in the module graph only and are not compiled. All three come through x/text v0.44.0's `go.mod`, one level below x/net v0.64.0.
  - **Why they are acceptable.**
    - They cannot be avoided: x/net v0.64.0 needs x/text v0.44.0, and minimal version selection then needs these three. The only ways round them are a `replace` or `exclude`, which would be a larger and unreviewed deviation from the graph.
    - None is a new module: 596 modules before and after, and `modules.txt` is unchanged. They come from the same publisher as x/net and are minor bumps of versions already in the graph.
    - None is an E-1 premise. Lines :5, :49, :100 and :147 are unchanged, so E-1 stands.
    - Each is between 72 and 78 days old, well past the 7-day cooldown.
    - x/mod and x/tools are not compiled into the binary, and `go.sum` has no line for them.
    - `buildlist` explains them on its own: its MVS closure over `go mod graph` (`caddy_image.py:516-523`) goes x/net to x/text to each of the three, so each shows as "raised by an override".
  - **The error was G3's.** Ruling 4 said x/net's own requirements bound the closure, and that was wrong. Ruling 4's sentence is corrected, and M-2 (c) now gives the exact list of eight with their versions, the `go.mod` and `go.sum` lines, and the rows the CI `buildlist` table must show.
  - **Finding R-1** (Low, fix-now, done in this file): the module list in ruling 4 and M-2 (c) was too narrow. This is not a flaw in the change, and it adds no work for G4 beyond recording the table rows.
- **2. The builder digest: accepted. Route W's references are updated.**
  - The builder is `sha256:d82c8c8d…adeb0`, the 2026-12-19 16:23:02 UTC re-push of `golang:1.26.12-bookworm`.
  - It was read two ways at 16:23:10 UTC, after its own 7-day cooldown, and both reads were equal. Commit `21fc588` moves the line, at 16:30:59 UTC, after the cooldown.
  - The data-flow diagram and M-2 (a) now name this digest, and the aged `39b7bfce…` is not used.
  - Ruling 2 (route T's T2) is marked superseded. Route W needs no Go announcement, because the PR-1 build proves the fix (M-2 (a), M-3).
  - No finding.
- **No High or Medium finding.** No High or Medium flaw found in unchanged code. Nothing else was re-audited.
