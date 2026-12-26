<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #405 -->
# Threat delta: release base images to .NET 10.0.16 and libc6 2.39-0ubuntu8.13, CVE-2016-20013 renewal (issue #405)

- Scope: the planned G4 change only.
  - The two `FROM` digests in `.github/release/base-images.Dockerfile:14-15` move to aspnet `sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8` and runtime `sha256:9f6e8a4538c9480e1b8c5708ca42ab7396bfee0f7cbe4b823573b6280998a817`.
  - The three CVE-2016-20013 `libc6` entries for api, bff and migrator in `.github/image-scan/exceptions.json:40-66` are renewed in place, or removed.
  - The libc6 block of `deploy/tests/test_stackctl.py:753-756` changes with them.
  - Nothing else changes.
- Inputs (read as data):
  - the manifest `docs/ai/pipeline/405.md`, with the orchestrator's MCR facts of 2026-12-19;
  - the precedents `docs/security/threat-models/404-dotnet-10-0-16.md`, `docs/security/reviews/404.md`, `docs/ai/pipeline/404.md`, `320.md`, `325.md` and `166.md`, and `docs/security/threat-models/325-scan-drift-pg-redis.md` (the L-1 form);
  - ADR-0014 item 4, ADR-0015 (D-2 and its amendments) and ADR-0022 items 3 and 5.
- Evidence (read on `issue/405-release-bases-10-0-16` at `c73a252`, where only the manifest is new since `origin/main` `96524f9`):
  - `release.yml:16-33`: the PR trigger includes `.github/release/**` and `.github/image-scan/**`, so the Release `build` runs on this PR and on the #411 and #408 PRs.
  - `release.yml:74-78`: on a push to `main`, `build` runs only when release-please creates a release, or on a dispatch. `release.yml:172-180`: pull requests upload no artifact, so PR runs have no SBOM to download.
  - `release_images.py:516-518`: publish is framework-dependent (`--self-contained false`, `-r linux-x64`), so the .NET runtime in each image is the base image's shared framework.
  - `release_images.py:506-507`: the build log prints `build: .NET SDK <v>`. `:561`: `evaluate()` is called without a tag state, so strict D-2 applies (`image_scan.py:647-699`): a `fixed` finding ends its exception at once, while a `wont-fix` finding keeps it.
  - `release_images.py:604` and `image_scan.py:654`: an entry applies while the UTC date is on or before `expires`.
  - `image_scan.py:274-280`: an `added` date in the future fails validation, and so does a span over 90 days. `test_stackctl.py:780-783`: api and bff entries may span at most 30 days.
  - `Directory.Build.targets:46` (DECISYA0006): the regex `10\.0[^@]*-noble-chiseled-extra@sha256:<64 hex>` accepts either tag form.
  - `.claude/tests/test_release.py:129` requires exactly `10.0-noble-chiseled-extra@sha256:<64 hex>`, the floating tag.
  - `dependabot.yml:157-167`: the `/.github/release` docker entry, with a 7-day cooldown and the `fix` prefix.
- Level: ASVS 5.0 L2. Mapped at section level, as #325 and #404 are: V15.1.1 and V15.2.1 (remediation time frames, components within them), V15.1.2 (inventory, SBOM), and V13.2 (build and deploy configuration). Supply-chain terms follow SLSA v1 (pinned build inputs). Check the numbers against the official text before you copy them into a compliance artefact.
- Reviewer: security-reviewer agent, 2026-12-19. Mode: G3 threat delta, before code. Tools: Read, Grep and Glob only. No shell or git command was run. I read no advisory text, registry or catalog response. Statements about them come from the manifest and are marked as the orchestrator's.

## Verdict

**PASS-WITH-NOTES.** There is no High threat.
- The change removes a High local privilege escalation (CVE-2026-136270) and the eight .NET 10.0.15 runtime GHSAs from all three release images, as far as the orchestrator's MCR read shows (manifest `:12-13`).
- Two Medium threats are open, and M-1 to M-5 close them at G4 and G7:
  - T405-01: a pin that is not the read digest, or that is committed inside its cooldown;
  - T405-04: the shared-framework question, which this PR must answer with evidence (Done when).
- Nothing ships meanwhile. `publish` needs a green `build` (`release.yml:182-189`).

## Rulings

### 1. The pin

- **Pin the floating tag, record both.** Keep the `FROM` shape `mcr.microsoft.com/dotnet/<repo>:10.0-noble-chiseled-extra@sha256:<index digest> AS <alias>`, with only the digests changed. Reasons:
  - `.claude/tests/test_release.py:129` accepts only the floating form, and changing it would bring `.claude/**` into this issue.
  - The digest, not the tag, decides what is pulled (`release_images.py:518`).
  - Dependabot's digest updates follow the floating tag, as for #166 and #320.

  The comment records that the fixed `10.0.16-noble-chiseled-extra` tag resolves to the same digests on the commit day.
- **Two-way read, on the commit day.** For each repository and each of the two tags:
  - read the registry `Docker-Content-Digest` with the index `Accept` header, and check it equals the SHA-256 of the body;
  - read the MCR catalog API (`/api/v1/catalog/dotnet/<repo>/tags`, as #166 and #320 did).

  All four values per repository must equal the pin. Re-read on the merge day if it is a later day, as #325 P-3 did. If any read differs, or a tag has moved to a newer digest, stop and report. Never switch the pin quietly: a newer digest has its own cooldown.
- **The amd64 entry.** Record, with full 64-hex digests (the manifest gives 12 hex), the index entry with `platform.os` `linux` and `platform.architecture` `amd64` (aspnet `a3d371612b0b…`, runtime `5359d8fdfd52…`). Read the config `created`, `Env` and libc6 from that amd64 image, not from another architecture.
- **Push time and cooldown (ADR-0014 item 4).** Superseded by "Re-check 2026-12-20: push-time source" (amended M-1); the catalog bullets below are kept as the 2026-12-19 record. The push time is read from the MCR catalog API's last-modified time for each of the two tags, as #320 did.
  - The cooldown ends 7 days after the **latest** of three times: the amd64 config `created`, and the catalog times of the fixed tag and of the floating tag.
  - If a catalog time is later than `created`, count from that catalog time. #320 did the same (created 16:01, catalog 19:44, so the cooldown ended at 19:44).
  - If the catalog lists no time for a tag, does not list the tag, or gives another digest, the push time is unknown: stop and report. Do not fall back to `created`.
  - The pin commit is made no earlier than the cooldown end. This follows #325 M-1(b): prepare first, commit later. From `created` alone, the end is about 2026-12-22 16:30 UTC.
- **No waiver recommended.**
  - Nothing is deployed, and no image from an earlier release is in use (Marco, #404 G3 question (a)).
  - `publish` is blocked until `build` is green. Release-please PRs are held.
  - So waiting about three days adds no exposure. A waiver would be Marco's call, as for #166 and #404.
  - ADR-0014's "security updates are not delayed" covers Dependabot security updates. It does not cover a hand bump of a docker pin, and #166 and #404 each needed a waiver.
- **What G4 proves without running the images** (registry reads of the manifest, config and layer blobs, each digest-checked, plus the PR's Release logs):
  - Each base (amd64) has `DOTNET_VERSION=10.0.16`, and aspnet also has `ASPNET_VERSION=10.0.16`.
  - The layers hold exactly one version directory, `10.0.16`, under `usr/share/dotnet/shared/Microsoft.NETCore.App/`, and for aspnet also under `Microsoft.AspNetCore.App/`.
  - libc6 is `2.39-0ubuntu8.13` in the image's dpkg status (on chiseled images, `var/lib/dpkg/status.d/`). The libc6 entries renewed in ruling 2 rest on this.
- **Are the advisories gone?**
  - **CVE-2026-136270**: yes, on the evidence. Every earlier row gave `fix=2.39-0ubuntu8.13` (`404.md:73-75`), and both bases carry 8.13.
  - **The eight .NET 10.0.15 runtime GHSAs**: no repository file lists their ids or patched versions, so I cannot confirm them. The PR's Release `build` decides (M-2). If any of them has a patched version above 10.0.16, or none, it stays a FAIL row. That stops the merge, and no exception is written: D-2 is strict on the release path, and the Done when says "no new exception".

### 2. The three CVE-2016-20013 `libc6` entries (#325)

- **They still apply.**
  - It is the same advisory on the same package (`libc6`, source glibc 2.39). Ubuntu tracks glibc on noble as "ignored" (`wont-fix`) for every version, as the #325 re-check found (`325.md:67-69`).
  - The move from 8.9 to 8.13 fixes CVE-2026-136270, not this CVE.
  - On the release path, a `wont-fix` finding keeps its exception (`image_scan.py:681`). If Ubuntu ever marks it `fixed`, D-2 ends the entries at once.
- **When they lapse.** The entries apply through 2026-12-20 (UTC), because an entry applies while `today <= expires` (`image_scan.py:654`). They stop applying from **2026-12-21 00:00 UTC**, not on 2026-12-20 as the manifest says (`405.md:16`).
- **Renew in place.** Removing them would make the PR's Release `build` fail on three `Elevated(negligible)` rows, which breaks the Done when. Remove them only if the PR's Release `build` shows no CVE-2016-20013 row for an image. That entry then goes in a follow-up commit on the branch, so that no stale acceptance stays.
- **"No new exception".** In my reading, renewing an existing entry is not a new exception. The `(image, package, id)` key stays the same, on the same `wont-fix` basis, re-checked on the new digest. This is how #166 used the phrase ("Re-check the CVE-2016-20013 libc6 entries on this base-image bump"). The text is Marco's issue, so he confirms the reading in his own words (decision D-1).
- **Form.** Edit the three entries in place: no new object, no reordering, no reformatting of the file.
  - `issue` is `#405`. `added` is `D`, Marco's approval date, no earlier than his approval and no later than the commit date. `expires` is at most `D + 30`, the same for all three.
  - Each entry has exactly one `approved by Marco D`.
  - `D` is today or later. If it is 2026-12-19, `expires` is 2027-01-18; if 2026-12-20, `expires` is 2027-01-19.
  - `test_stackctl.py:755-756` changes to that `expires` and `#405`.
- **The texts for Marco's approval.** They follow the #325 L-1 form. G4 fills in `<D>`, `<D+30>` and `<status>` (the Ubuntu tracker's noble status on `<D>`, expected "ignored"). In JSON the inner quotes are escaped as `\"`. If the status is anything other than ignored or `wont-fix`, stop and report, and do not edit the entries.

  **api:**
  > Ubuntu rates it negligible and will not fix it (fix state: wont-fix); a denial of service in glibc crypt() SHA-crypt with very long keys, which the .NET apps never call. The Api is on the request path of a LAN-reachable service (the BFF calls it over the back-channel network through Caddy), so under G3's D-1 rule (S-120-07) it needs a recorded approval and a 30-day expiry. First accepted 2026-10-05 under #120 (S-120-07); renewed under #190 on 2026-10-24 and under #325 on 2026-11-20. Renewed under #405 as a fresh 30-day acceptance on the new base: re-checked `<D>`, Ubuntu fix state still wont-fix (source: the Ubuntu CVE tracker entry for CVE-2016-20013, "`<status>`" on noble; the Release / build rows of the #405 pull request are recorded in docs/ai/pipeline/405.md), libc6 2.39-0ubuntu8.13 in the .NET 10.0.16 aspnet base sha256:d423e62cc928... (.github/release/base-images.Dockerfile, #405), which fixes CVE-2026-136270 but not this CVE; approved by Marco `<D>`, added `<D>`, expires `<D+30>`, 30 days. A further renewal needs a new issue and a fresh G3.

  **bff:** the same text as api, with "The BFF is on the request path of a LAN-reachable service (Caddy proxies the LAN's app traffic to it)" in place of the Api sentence.

  **migrator:**
  > Ubuntu rates it negligible and will not fix it (fix state: wont-fix); a denial of service in glibc crypt() SHA-crypt with very long keys, which the .NET apps never call. The migrator is a one-shot job, not on a request path. First accepted 2026-10-04 under #119; aligned with the api and bff entries under #325 on 2026-11-20. Renewed under #405 with the same expiry as the api and bff entries: re-checked `<D>`, libc6 2.39-0ubuntu8.13 in the .NET 10.0.16 runtime base sha256:9f6e8a4538c9... (#405), fix state still wont-fix (Ubuntu CVE tracker, "`<status>`" on noble; the Release / build rows of the #405 pull request in docs/ai/pipeline/405.md); approved by Marco `<D>`, added `<D>`, expires `<D+30>`.

- **From the lapse on 2026-12-21 to this issue's merge:**
  - **Release `build` on pull requests:** every PR that touches the `release.yml` paths gets three more FAIL rows (`libc6 2.39-0ubuntu8.9 CVE-2016-20013 Elevated(negligible) fix=wont-fix`), one per image. These PRs are #411 and #408 (both change `exceptions.json`) and any nuget or lock-file PR. They add to CVE-2026-136270 and the runtime GHSAs. The check is not required, and nothing is pushed: a run that fails, not exposure.
  - **`main`:** a push runs only `release-please`. `build` runs on a release or a dispatch. Merging a held release-please PR in this window creates a tag and a GitHub release with no images (`404` residual). Keep them held.
  - **`main`'s image scan:** it does not scan the release images. It only logs `expired (not applied)` for the three entries (`image_scan.py:1090-1091`), a note and not a failure. The required checks are unaffected.
  - **Is a separate renewal PR before the lapse worth it?** No. Release stays red on the other rows anyway, so it would gain nothing.

### 3. The shared-framework question (#404 S-404-01)

The question is whether the code affected by GHSA-jhxf-6qff-p2jg (CVE-2026-128145) ships in the shared framework (`Microsoft.NETCore.App` or `Microsoft.AspNetCore.App`). If it does, the 10.0.16 package pins of #404 did not fix the running code. G4 produces this evidence (M-4):
- **(a) The advisory record.** The GitHub advisory database entry, read as data: each affected package with its version range and patched version, quoted. If it names `Microsoft.NETCore.App.Runtime.*`, `Microsoft.AspNetCore.App.Runtime.*` or an in-box assembly, the answer is yes.
- **(b) The scanner's view.** From the last red Release `build` before this PR (on `main` or a PR): the eight runtime GHSA rows with their package, version and `fix`, quoted. If GHSA-jhxf-6qff-p2jg is among them against a runtime package, the answer is yes on Grype's own evidence. Record whether it is.
- **(c) The images.** From the amd64 base layers, digest-checked:
  - the shared-framework version directories, which must be 10.0.16 only (ruling 1);
  - if (a) names an assembly, its entry and `fileVersion` in `Microsoft.NETCore.App.deps.json` (or `Microsoft.AspNetCore.App.deps.json`) under that directory.

  For api and bff, from the same release publish (`dotnet publish -c Release -r linux-x64 --self-contained false`, no run): the `Microsoft.Bcl.Cryptography` 10.0.16 entry in `Decisya.Api.deps.json` and `Decisya.Bff.deps.json`, and the framework reference in each `runtimeconfig.json`.
- **(d) CI's SDK.**
  - The Release `build` log line `build: .NET SDK <v>`, and the SDK that the PR's `build-test` job resolves.
  - For each, the runtime it carries, from Microsoft's 10.0 release metadata (data).
  - Test hosts roll forward to the newest installed 10.0 patch, so the SDK's runtime is the lower bound.
- **(e) If the answer is yes**, both the images (c) and CI's SDK runtime (d) must be 10.0.16 or later (Done when). If CI's is lower, stop and report to Marco (D-3). The fix (a `global.json` or `setup-dotnet` change) touches every CI lane and is outside this issue's scope.
- **(f) If the answer is no**, record (a) and (b) as the reason, and the PR body says so.

### 4. Order with the held release-please PRs, #411 (keycloak) and #408 (caddy)

- **Neither issue blocks the others.** #405 can merge at its earliest after the cooldown, about 2026-12-22 16:30 UTC or later. #411 (12-21/22) must merge before its keycloak entries lapse after 2026-12-23. #408 is due by 2026-12-23. The ruleset is strict, so whichever merges second rebases, and its CI runs again.
- **Conflicts G4 must avoid:**
  - **`exceptions.json`:**
    - #405's hunks sit inside the three libc6 objects (`:40-66`). The keycloak objects (`:4-39`, #411) are directly before them, and the caddy object (`:67-75`, #408) directly after. A keycloak or caddy edit next to those boundaries can conflict textually.
    - Resolve a conflict by taking `origin/main`'s version of every non-libc6 object and #405's version of the three libc6 objects. Never merge field by field.
    - After the rebase, `git diff origin/main...HEAD -- .github/image-scan/exceptions.json` shows only those three objects. The validator (`test_committed_file_is_valid`) and the duplicate-key check pass.
  - **`deploy/tests/test_stackctl.py` `test_the_libc6_exceptions_on_the_request_path_expire_in_30_days` (`:749-783`):**
    - The one method holds the libc6 block (`:753-756`, #405), the caddy cap (`:769-771`, #408), the keycloak cap (`:772-774`, #411) and the shared 30-day loop (`:780-783`).
    - #405 edits only `:755-756`. It does not restructure the method, add a caps map, or touch the caddy and keycloak lines or the loop.
  - **`.claude/tests/test_image_scan.py:490-493`** pins the caddy entry. It belongs to #408, and #405 does not touch it.
  - **Other Release red on #411 and #408.** If either merges before #405, its Release `build` is red on the rows of ruling 2, plus CVE-2026-136270 and the eight GHSAs. Its own review must compare the rows with that list. Any other row stops it. After #405 merges and they rebase, their Release `build` must be green.
  - **Dependabot.** It may open the same `/.github/release` digest bump (prefix `fix`) after its own cooldown. Never merge it alongside #405. It closes itself, or Marco closes it, once #405 is on `main`.
- **Release-please.** Hold the PRs until #405 is on `main` and a Release `build` of a commit that contains #405 is green for api, bff and migrator. That commit is #405's own last PR run, which the strict ruleset keeps up to date with `main`, or a dispatch on `main`. A dispatch pushes `sha-` tags and signs, so it is Marco's outward action. If #411 or #408 merge after #405, their green PR Release `build` keeps that true.

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  MCR(["MCR: aspnet / runtime 10.0-noble-chiseled-extra = 10.0.16-noble-chiseled-extra (external)"])
  CAT(["MCR catalog API: digest + last-modified (external, second read)"])
  UB(["Ubuntu CVE tracker / advisory DB (external, data)"])
  subgraph Repo["Repository (PR for #405)"]
    BI["base-images.Dockerfile: two index digests"]
    EX["exceptions.json: 3 libc6 entries renewed"]
    TS["test_stackctl.py: libc6 block"]
  end
  subgraph CI["GitHub Actions"]
    RB["release.yml build: publish on base, inspect (grype strict D-2, gitleaks, syft) - not required"]
    REQ["ci.yml required checks (claude-config, deploy-guards, image-scan delta, ...)"]
  end
  P(["publish / sign / release (needs build)"])
  M[("main (strict ruleset)")]
  MCR -- "B1: index digest, amd64 config, layers" --> BI
  CAT -- "B1': two-way read, push time" --> BI
  UB -- "B2: fix state" --> EX
  BI --> RB
  EX --> RB
  TS --> REQ
  RB -. "B3: green build only" .-> P
  REQ --> M
```

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id / SLSA | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T405-01 | B1, B1': the pin | T (supply chain) | The committed digest is not the one that was read and checked, or the commit falls inside the 7-day cooldown, or the amd64 image is not the one whose libc6 and .NET were read | Medium | M-1: four equal reads per repository on the commit day (and the merge day), full amd64 digests, push time from the catalog, commit after the latest time + 7 days, no waiver by an agent | V15.2.1, V13.2; SLSA: pinned build inputs | Open, fix-now (M-1, amended 2026-12-20) |
| T405-02 | B3: the Release `build` on the PR | T (finding masked) | The PR goes green while a row was hidden, or it merges red because the red is "expected" | Low | M-2: 0 FAIL for all three images; the only EXCEPTED rows are the three libc6 rows; the eight GHSA ids are shown absent; run id recorded | V15.2.1 | Open, fix-now (M-2) |
| T405-03 | B2: libc6 renewal | R / D | A renewal without Marco's dated approval, or with a stale fix state, or an entry left after the row is gone | Low | M-3: texts above, approved in Marco's words with date D; tracker re-checked on D; remove when no row; D-2 strict | V15.1.1, V15.2.1 | Open, fix-now (M-3) |
| T405-04 | Shared framework (S-404-01) | I / E | GHSA-jhxf-6qff-p2jg code is in-box. The images or CI tests then still run a vulnerable runtime while the PR claims "fixed" | Medium | M-4 evidence (a) to (f); D-3 if CI's runtime is below 10.0.16 | V15.1.2, V15.2.1 | Open, fix-now (M-4) |
| T405-05 | `exceptions.json` and `test_stackctl.py`, shared with #411 and #408 | T | A rebase conflict resolved by hand drops, duplicates or rewrites another issue's entry or cap | Low | M-5: hunks limited to the libc6 objects and lines; resolution rule; diff against `origin/main`; full suites after the rebase | V15.1.1 | Open, fix-now (M-5) |
| T405-06 | Release-please during the gap | D (availability of a release) | A held release PR merges before green, so a tag and release are created with no images | Low | Held by Marco; M-5 release order | V13.2 | Mitigated by process |

## Residual risk at full scope

- **Prevented:**
  - Nothing is pushed, signed or attached until the Release `build` is green (`release.yml:182-189`).
  - The lapse window adds failures, not exposure.
- **Only detected:**
  - Workstations and the dev AppHost run the host's shared framework, not the images. If the answer to ruling 3 is yes, they stay exposed until the host runtime is 10.0.16 or later, which is Marco's install (precedent: the #320 host runtimes).
  - CI's test runtime is bounded only by the evidence in M-4 (d). No check pins it.
- **Nothing contains:**
  - Images from earlier releases stay pullable with the 10.0.15 runtime, libc6 2.39-0ubuntu8.9 and CVE-2026-136270. Marco recorded on 2026-12-10 that nothing is deployed and no old image is in use.
  - CVE-2016-20013 stays in the new images as a negligible `wont-fix` (glibc `crypt()`, never called), accepted to `D + 30`.
- S-404-04 (setuid listing in `inspect`) stays in the backlog. With 8.13, the AT_SECURE flaw it was meant to judge is fixed.

## MUSTs

- **M-1. Pin evidence and cooldown (T405-01).** Replaced on 2026-12-20 by the amended M-1 in "Re-check 2026-12-20: push-time source"; G4 follows that text.
  - Keep the `FROM` shape and the floating tag. Change only the two digests.
  - The comment names:
    - #405, the 10.0.16 builds and libc6 2.39-0ubuntu8.13 (fixes CVE-2026-136270);
    - the two-way read for both tags with equal digests, the full amd64 digests, `created` and the catalog times;
    - the cooldown end, and "no waiver";
    - the previous pins (#320, 10.0.15; #166, 10.0.13).
  - Do the four reads per repository on the commit day, and re-read on the merge day if it is later.
  - The cooldown counts from the latest of `created` and the two catalog times. Commit no earlier than its end.
  - On any mismatch, moved tag or missing catalog time, stop and report.
  - From the amd64 images: `DOTNET_VERSION` and `ASPNET_VERSION`, the shared-framework directories and libc6, as ruling 1 lists.
  - The PR's Release log lines `<name>: base.digest label …; pinned …` for each image, recorded. The label must be the pinned index digest or its amd64 entry.
- **M-2. Green Release `build` on the PR (T405-02).**
  - For api, bff and migrator: `0 blocking`, the libc6 CVE-2016-20013 row `EXCEPTED`, and no other excepted row. Quote the three `grype <name>:` lines and record the run id.
  - The G4 evidence lists the eight 10.0.15 runtime GHSA ids, each with its package and its `fix` from the last red run. It shows that none of them, and no CVE-2026-136270 row, appears on the PR's run.
  - Any FAIL stops the merge and goes to Marco. No exception is written for it.
  - Every required check on the PR is green.
- **M-3. libc6 entries (T405-03).**
  - Use the ruling-2 texts as Marco approves them, in his own words with the date `D`. The fields are `#405`, `D` and `D + 30` at most. Each entry has exactly one `approved by Marco D`.
  - Re-check the Ubuntu tracker status on `D`. If it is anything other than ignored or `wont-fix`, stop.
  - `test_stackctl.py:755-756` follows the new values.
  - If the PR's run shows no CVE-2016-20013 row for an image, remove that entry and its assertion in a follow-up commit.
  - Marco confirms the reading that a renewal is not a "new exception" (D-1).
- **M-4. Shared-framework evidence (T405-04).** Evidence (a) to (f) of ruling 3 in the G4 evidence. The PR body states the answer and what it rests on. If the answer is yes and CI's SDK runtime is below 10.0.16, stop and report (D-3).
- **M-5. File set and order (T405-05, T405-06).**
  - The changed paths are exactly:
    - `.github/release/base-images.Dockerfile`;
    - `.github/image-scan/exceptions.json` (only the three libc6 objects);
    - `deploy/tests/test_stackctl.py` (only `:755-756`);
    - `docs/ai/pipeline/405.md`;
    - `docs/security/**`.
  - Never touched: other entries or caps, `test_image_scan.py`, `test_release.py`, `image_scan.py`, `release_images.py`, `release.yml`, `ci.yml`, `global.json`, `Directory.Build.targets`, `.claude/**`.
  - After any rebase onto `origin/main`:
    - apply the conflict rule of ruling 4;
    - re-run the full .NET unit suite, `deploy/tests` and `.claude/tests` (Git Bash preflight in its own call);
    - check that `git diff origin/main...HEAD -- .github/image-scan/exceptions.json` shows only the three objects.
  - The G7 PR body states:
    - the lapse window 2026-12-21 to merge;
    - that release-please PRs stay held until a green Release `build` of a commit that contains #405;
    - that earlier published images are unchanged.

## SHOULDs (backlog #243 unless stated)

- **S-405-01 (Low, unchanged code).** `release_images.py inspect` could log, for each image, the config `DOTNET_VERSION` and `ASPNET_VERSION` and the shared-framework version directories it unpacks. The next base bump could then answer "which runtime is in the image" from the Release log alone, without a separate registry read.
- S-404-04 stands as recorded in #404.

## Decisions for Marco

- **D-1. Approve the three libc6 texts (ruling 2) in your own words, with the date `D`.** Confirm that a renewal in place is not a "new exception" under the Done when.
  - Recommended: approve.
  - Risk: 30 more days of a negligible `wont-fix` denial of service on a code path the apps never call.
  - Option: remove the entries. The Release `build` then fails on three rows, the Done when is not met, and no image can be released.
- **D-2. Cooldown: no waiver (recommended).**
  - Risk: the merge waits until about 2026-12-22 16:30 UTC, or later if a catalog time is later. Nothing is deployed and publishing is blocked, so the wait adds no exposure.
  - Option: a one-off waiver, as for #166 and #404. It gains about three days of a green Release, which only matters if you want a release before then.
- **D-3 (only if M-4 finds the advisory in-box and CI's SDK runtime below 10.0.16).** Choose between three options:
  - a `global.json` or `setup-dotnet` change in its own issue (every CI lane; a Full-tier change);
  - amend the Done when to wait for the runner image;
  - accept with a date.

  I give a recommendation once the evidence exists.

## Notes (no effect on the merge decision)

- The manifest's "lapse tomorrow" (`405.md:16`) is one day early: the entries apply through 2026-12-20 UTC and lapse from 2026-12-21. Approval on 2026-12-19 or 2026-12-20 keeps the renewal continuous on the branch. `main` lapses either way until the merge.
- Rollback: revert the PR. The Release `build` then fails again on CVE-2026-136270 and the GHSAs, and on libc6 CVE-2016-20013 once past 2026-12-20. There is no data step.

## Re-check 2026-12-20: push-time source

- Asked for by Marco on 2026-12-20 ("approve the G3 re-check for #405 today", `405.md:21`). Reviewer: security-reviewer agent. Tools: Read, Grep and Glob only; no shell or git command. I read no registry, catalog or `dotnet/versions` response. The facts below are the orchestrator's (`405.md:21`), read as data.
- Inputs: `405.md:11-21`; the precedents `166.md:22,68,75`, `320.md:17-21`, `325.md:24,51,88,115`; ADR-0014 item 4 (`0014-ci-supply-chain-pinning.md:40`).
- **The verdict stays PASS-WITH-NOTES.** T405-01 stays Medium and open, closed by the amended M-1 below. Nothing else in this threat delta changes.

### What the cooldown counts from

- ADR-0014 item 4 does not say "push time". It says the cooldown exists "so a freshly hijacked release has a week to be noticed before a PR proposes it". So the cooldown counts from the time the release became **public**, under the tag Decisya follows. A creation time is only a lower bound on that time.
- The precedents each used a time that the **registry** gives for the tag, and they used the latest time they had:
  - #166: a two-way read (registry `HEAD` plus the MCR catalog). No cooldown was counted, because Marco waived it (`166.md:75`).
  - #320: counted first from the amd64 config `created` (16:01). The catalog's last-modified time (19:44) was 3 h 43 min later, and the cooldown end moved to it (`320.md:20-21`). This is the case that matters here: a publisher's creation time came hours before the registry's time.
  - #325: the Docker Hub tags API `last_pushed`, plus the registry `Docker-Content-Digest` (`325.md:51,88`).
- No registry-side time exists for MCR now (`405.md:21`).

### Ruling on `dotnet/versions` `image-info`

- **The file is allowed as the second digest source.** It is Microsoft's own record of what it published, with full digests and tag lists, and it comes over a channel (GitHub) that is independent of the registry. As a check that the digest and the tags match, it is as strong as the catalog was.
- **On its own, the file's manifest `created` (2026-12-15T16:53:55.8147113Z) does not satisfy M-1 as the push time.** It is a creation time that the publisher records, like the config `created`, and #320 shows that such a time can come hours before the time the registry gives. Using it alone would be the fallback to `created` that M-1 rules out, in another form.
- **It is enough together with the time of the `dotnet/versions` commit that first recorded these digests.** That commit is a public record that the digests were published. Anyone could notice the release from that time on, which is what ADR-0014 asks for. The cooldown counts from the **latest** of these times:
  - the file's manifest `created`;
  - the two amd64 config `created` times;
  - the committer times of the first commits that list each index digest;
  - any registry `Last-Modified` header on an index manifest response, if one is given.
- **The registry still decides the pin.** The file is evidence only. If the file and the registry disagree on anything, stop and report. Never pin from the file, and never pick one source over the other.
- **No waiver.** This ruling keeps Marco's D-2. It changes the source of the push time, not the 7-day rule.

### Amended M-1 (replaces M-1; G4 follows this text)

- **M-1. Pin evidence and cooldown (T405-01), amended 2026-12-20.**
  - Keep the `FROM` shape and the floating tag. Change only the two digests.
  - **Registry read, on the commit day.** For `dotnet/aspnet` and `dotnet/runtime`, read both `10.0-noble-chiseled-extra` and `10.0.16-noble-chiseled-extra`.
    - Use the index `Accept` header and read `Docker-Content-Digest`, then check that it equals the SHA-256 of the body.
    - All four values per repository must equal the pin: aspnet `sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8`, runtime `sha256:9f6e8a4538c9480e1b8c5708ca42ab7396bfee0f7cbe4b823573b6280998a817`.
    - Record the index entry with `platform.os` `linux` and `platform.architecture` `amd64`, with its full 64-hex digest. It must be aspnet `sha256:a3d371612b0bae49b72f9d625332a439fc739366ac56a0a7702fc09591a13ac2` and runtime `sha256:5359d8fdfd52c1cfde408ea9f821ad3b8dfe3240d556c406b82e64903a9f39b2`.
    - Record the amd64 config `created`.
    - Record any `Last-Modified` header the registry sends on the index response. If none is sent, write "none".
  - **`image-info` read, on the commit day.** Read `build-info/docker/image-info.dotnet-dotnet-docker-main.json` from `main` of `github.com/dotnet/versions`, as data.
    - Record the commit id the file was read at (full 40 hex), the read time (UTC), and the file's size and SHA-256.
    - For each repository, the file lists a manifest equal to the pinned index digest, and the tags of that manifest include both `10.0-noble-chiseled-extra` and `10.0.16-noble-chiseled-extra`.
    - Its amd64 entry equals the registry's full amd64 digest. Its amd64 `created` equals the config `created` read from the registry.
    - Record the manifest `created` verbatim.
  - **First-listing commit.** For each index digest, find the earliest `dotnet/versions` commit whose version of the file lists it, from the file's history (data only). Record its id (40 hex) and committer time.
    - If the history cannot be established, use the committer time of the commit read instead. That time is later, so the cooldown can only end later.
    - If any commit time is before the file's manifest `created`, the record is not consistent: stop and report.
  - **Cooldown.** It ends 7 days after the latest of these times:
    - the two manifest `created` times;
    - the two amd64 `created` times;
    - the two first-listing commit times;
    - any registry `Last-Modified`.

    Commit the pin no earlier than that end, and record the end with the time that set it.
  - **Stop and report, and do not commit, if:**
    - any registry read differs, or the header does not equal the body hash;
    - a tag resolves to another digest (a moved tag; a newer digest has its own cooldown);
    - the file does not list a pinned digest, or lists it without both tags;
    - the file's amd64 digest or amd64 `created` differs from the registry's;
    - the file lists either tag under another manifest;
    - the file cannot be read.

    Never switch the pin quietly, and never fall back to `created` alone.
  - **Merge day.** If the merge is on a later day, re-read the registry and the file the same way. Any difference stops the merge.
  - **From the amd64 images:** `DOTNET_VERSION` and `ASPNET_VERSION`, the shared-framework directories and libc6, as ruling 1 lists.
  - **The `FROM` comment** names:
    - #405, the 10.0.16 builds and libc6 2.39-0ubuntu8.13 (fixes CVE-2026-136270);
    - the registry two-way read for both tags, and the `dotnet/versions` `image-info` match, with the commit id and the first-listing commit;
    - the full amd64 digests;
    - the cooldown end and the time that set it, and "no waiver";
    - the previous pins (#320, 10.0.15; #166, 10.0.13).

    The MCR catalog is not named as a source.
  - **The PR's Release log** lines `<name>: base.digest label …; pinned …` for each image, recorded. The label must be the pinned index digest or its amd64 entry.

### Earliest commit time

- **No earlier than 2026-12-22 16:54 UTC.** That is 7 days after the manifest `created` of 2026-12-15T16:53:55.8147113Z, the latest of the times known now. The amd64 `created` times are 16:29:44Z and 16:29:38Z.
- It is later if the first-listing commit time, or a registry `Last-Modified`, is later than 16:53:55Z. The end is then that time plus 7 days. G4 records which time set it.
- This also replaces "about 2026-12-22 16:30 UTC" in ruling 1, D-2 and ruling 4. The order with #411 and #408 stays as ruling 4 gives it.

### Findings of this re-check

- **R405-01 (Medium, fix-now, T405-01).** The file's manifest `created` alone is a publisher's creation time. Counting the cooldown from it could start the cooldown before the release was public, against ADR-0014 item 4, as the #320 gap of 3 h 43 min shows. Closed when G4 records the first-listing commit time in the latest-of set (amended M-1).
