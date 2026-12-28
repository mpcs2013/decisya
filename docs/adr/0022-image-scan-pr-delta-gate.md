# 0022. Gate a pull request on its own image changes; track upstream drift on a schedule with fix deadlines; keep the strict gate at release and deploy

- Status: Accepted (Marco, 2026-10-30)
- Date: 2026-10-30
- Deciders: Marco
- Tags: security, tooling, hosting
- Issue: #216. Architecture note: [adr-0022-pr-gate-delta.md](../architecture/adr-0022-pr-gate-delta.md). Threat delta (G3): `docs/security/threat-models/adr-0022-pr-gate-delta.md`.
- Revises, for the pull-request path only:
  - [ADR-0015](0015-container-image-cve-scan-grype.md) decision item 3 (policy: any High or Critical fails, whether or not a fix exists);
  - ADR-0015 decision item 5 (when it runs: the `image-scan` step on images-lane changes, `ci.yml:81`; the weekly `schedule`, `ci.yml:9-10`).
- Unchanged, and still in force for release and deploy:
  - ADR-0015 decision items 1, 2 and 4;
  - the ADR-0015 amendment 2026-10-06 (item 1 binary-only images, item 2 the one-off waiver, item 3 fixed OS packages) and its D-2 rule (an upstream fix ends an exception at once);
  - the ADR-0015 amendment 2026-10-17 (item 4, Caddy `go-module`, sunset 2026-11-30), for as long as it exists ([ADR-0021](0021-self-built-caddy-edge-image.md) E1 retires it with #188 PR-2);
  - ADR-0021 (the strict build scan of the self-built Caddy image in `caddy-image.yml`).
- On acceptance, ADR-0015 and ADR-0021 (item 8, last bullet: "The weekly `image-scan` keeps scanning the pinned `caddy`") each get a dated pointer line to this ADR: the ADR-0015 pointer is added with #216, the ADR-0021 pointer with the implementation issue. Their decisions are not otherwise rewritten. ADR-0015 applies unchanged while this ADR is Proposed, and after acceptance until the implementation PR merges (G3 M-5).
- The implementation conditions M-2 to M-5 of the G3 delta (`docs/security/threat-models/adr-0022-pr-gate-delta.md`) are the "Done when" conditions of the implementation issue; they are not restated here.
- 2026-12-27 (#459): the [amendment of 2026-12-27](#amendment-2026-12-27-issue-459-upstream-image-findings-in-a-monthly-refresh-before-the-first-deploy) (**Accepted**, Marco, 2026-12-28) suspends item 2's fix deadlines for upstream image rows until the first deploy and handles those rows in one image-refresh issue per month. Items 1, 3, 4 and 5 are unchanged.

## Context and problem statement

ADR-0015 makes `image-scan` a required check. On a pull request its step runs when the change touches a file of the images lane (`ci.yml:81`):
- `src/Decisya.AppHost/ContainerImages.cs` or `.devcontainer/engine/images.Dockerfile` (the pins and their parity file);
- `.github/image-scan/**` (the scanner pin `Dockerfile` and `exceptions.json`);
- `.github/release/**` (the release base and tool pins);
- `.github/scripts/image_scan.py` or `.github/workflows/ci.yml`.

It then scans all five pinned aliases (`postgres`, `keycloak`, `redis`, `caddy`, `otelcollector`) and fails on any High or Critical in any of them "whether or not a fix exists" (decision item 3). The scanner reads a live advisory database, so a pull request fails on findings that were published after it was opened and that its change did not cause.

Evidence:
- 1 to 24 October: 38 of 90 failed pull-request jobs were upstream drift (N-004/N-005 cause (e)).
- 23 to 30 October: Keycloak (twice), Postgres (twice), Caddy (three upstream rebuilds that fixed nothing), curl, brotli, guava and zod each blocked unrelated work (#190, #192, #195, #187, #212). Each needed an issue, a threat delta, Marco's approvals, exceptions with expiry dates, and often a cooldown waiver; several were invalidated days later by the next upstream rebuild.
- On 2026-10-30 the images lane became unmergeable by policy: Keycloak bundles guava with a fix (GHSA-xxph-c9ww-hj94, fixed in guava 33.7.2) that no Keycloak release carries, and D-2 allows no exception for a fixed `java-archive` finding. The chain #213 → #214 → #215 is paused.
- Nothing is deployed. The findings blocked development, not exposure.

The question: how do we keep the property "no known High or Critical reaches a running stack (any image) or a published image of ours (release, `caddy-image.yml`) without a recorded decision" while no longer making every pull request answer for the world's advisory feed?

## Decision drivers

- What runs (a deploy) and what is published (a release) must stay strictly gated.
- A pull request should fail for what it changes, not for news about images it does not touch.
- Drift must stay visible, owned and time-boxed, not silently tolerated.
- Fewer exceptions written under deadline pressure (each one costs review and expires).
- No new third-party action or token beyond what the workflow already uses.

## Considered options

1. **Status quo** (ADR-0015 as amended): every images-lane pull request answers for all current findings.
2. **Gate the pull request on its own changes (delta), track drift on a schedule with fix deadlines, keep release and deploy strict.**
3. **Status quo plus wider exception rules** (a new amendment item for vendor-bundled libraries with a fix but no vendor release), keeping every pull request on the full gate.
4. **Advisory-only scanning** (no blocking anywhere).

## Decision outcome

Chosen option: **2**.

1. **Pull-request gate = delta.** The pull request's `image-scan` scans each alias the pull request changes (its pin in `ContainerImages.cs`, or its line in the parity file) at the base and at the head, with the same scanner and the same database, and fails only on a High or Critical finding (package, id) present at the head and absent at the base. Unchanged images are not gated on a pull request. A change that only edits `exceptions.json` runs the validator, not the scan.
   - **Gate-change comparison** (Marco, 2026-10-30, "option 1"). A pull request that changes the scan code (`.github/scripts/image_scan.py`), the scanner pin (`.github/image-scan/Dockerfile`) or `ci.yml` changes the gate itself. It scans every pinned alias at the base and at the head and fails on any High or Critical finding (alias, package, id; the exact key of G3 M-2) present at the head and absent at the base.
     - The base is scanned with the base's scan code, scanner pin and policy (from `main`), the head with the pull request's. Both use the same database snapshot.
     - A failed, missing or untrusted base or head scan fails closed: every head finding counts as new.
     - A head that reports fewer findings than the base is logged. That alone is not a reason to pass, and it does not fail the comparison. Review (review-required paths, G6) stays the control against a scanner that under-reports, as it is today under the full scan.
     - 2026-10-30 (#222, approved by Marco 2026-10-30; G3 re-check R-1 and #222 G3 S-5): when the scanner pin and the alias reference are both unchanged, a raw base match key (alias, package name, package type, id, any severity, before any policy) that is missing at the head fails the comparison. "Fewer findings at the head is logged, not failed" applies only when the scanner pin changes.
     - No file-name heuristics beyond the existing images-lane path list (`ci.yml:81`).
2. **Drift = scheduled scan on `main`, daily** (today weekly, `ci.yml:9-10`), a full scan of every pinned image with the current policy. A red run opens or updates one tracking issue ("image drift") listing each finding with its first-seen date. Fix deadlines from first seen: **Critical 7 days, High 30 days**; on the request path of a LAN-reachable service (S-120-07) **High 14 days**. A finding is closed by a pin bump, an approved exception, or a recorded "not affected" statement (reachability, as today's class (a)/(b) arguments). A deadline is time to fix, not a grace period: every High or Critical without an active exception blocks `stackctl up` (item 4) whatever its age, from the day it is first seen. "Overdue" adds a notification (an OVERDUE marker, the issue assigned to Marco, a red scheduled run), not a new block, and never a pull-request blocker.
   - **Release blocker for third-party images = the deploy gate** (G2 Q1 option (c), G3 M-1). A third-party image reaches a running stack only through `stackctl`, so item 4 is where it is blocked. `release.yml` and `caddy-image.yml` stay strict for our own images (item 3). No release-time drift check is added, and the tracking issue is never gate input: nothing gates on its contents or its first-seen dates.
   - **"Not affected" counts only as an exception.** The deploy gate honours only `exceptions.json`, so a "not affected" statement lets a deploy through only as a valid exception entry, and D-2 with its two narrowings (amendment items 3 and 4) still voids it for a fixed finding. Consequence (the guava case): Keycloak's bundled guava with GHSA-xxph-c9ww-hj94 is a fixed `java-archive` finding, so `stackctl up` refuses until a Keycloak release carries guava 33.7.2 or later. Any way round D-2 needs a new ADR-0015 amendment with its own G3, never this ADR.
3. **Release stays strict, unchanged:** the release workflow's strict D-2 scan of our own images (`api`, `bff`, `migrator`; `release_images.py`, `evaluate()` without `ref`) and the self-built Caddy build scan (ADR-0021, `caddy-image.yml`) still block on any High or Critical without an approved exception.
4. **Deploy stays strict, strengthened:** `stackctl up` (and `check`) refuses unless a full scan of the exact pinned set is green or fully excepted and not older than 24 hours. "The exact pinned set" means every image the assembled stack runs, `api`, `bff` and `migrator` included (evaluated strictly, as on the release path). The gate covers every `stackctl` command that creates or starts containers, not only `up` (G3 M-3 has the detail). This is in addition to today's item-4 refusal (`stackctl.py:1325-1329` for `up`, `:1186` for `check`), for as long as item 4 exists. The deploy is where risk starts, so the full gate lives there.
5. **Exceptions keep their rules** (approval in Marco's words, reachability argument, expiry, S-120-07 bounds, D-2 and its two narrowings), but they are needed at release and deploy, and for drift past its deadline, not to unblock unrelated pull requests.

### Consequences

- Good:
  - A pull request fails only for what it introduces; this week's guava, curl, brotli and rebuild churn would have produced one drift issue with deadlines instead of three issue chains, a waiver and 30-odd exceptions.
  - Drift gets an owner and a deadline instead of an emergency.
  - The strict gate moves to where exposure starts (deploy) and is stronger there (fresh full scan required).
- Bad:
  - `main` can carry a known High or Critical for up to its deadline (7/14/30 days). Today it carries them too, but blocked; the difference is that work continues meanwhile. Mitigated by the deadlines and the deploy gate.
  - A pin-changing pull request scans twice (base and head): more minutes (free on the public repository; to be costed if it turns private, N-007).
  - The deploy gate depends on a fresh scan, so a deploy needs network access to the scanner database at deploy time (or a scan artefact not older than 24 hours).
  - The scheduled run needs `issues: write` for the tracking issue: a workflow-permission change (full tier, G3).
  - Gate-change comparison: the pull request's own code runs the head scan, so the defence against a gate that under-reports is review, unchanged from today; a scanner bump that finds more at the head still goes red (fails closed).
- Enforced by (red tests, designed in the implementation issue's G2 and G3 and written by its G5; the architecture note lists the owners):
  - `.claude/tests/test_image_scan.py`: the delta comparison (a new High or Critical at the head fails; a finding present at both passes; an unchanged alias is not scanned; an alias new at the head is gated on all its findings; a gate-change pull request (scan code, scanner pin or `ci.yml`) fails on a finding new at the head in any alias, passes on findings present at both, scans the base with the base's scan code and scanner, and fails closed when the base scan fails; an `exceptions.json`-only change runs the validator and makes no scanner call; a failed or untrusted base or head scan fails closed); the deadline constants by exact value (Critical 7, High 30, High on the LAN request path 14);
  - the workflow tests (`.claude/tests/test_ruleset.py` and the `ci.yml` tests): `image-scan` stays a required check with no job-level `if`; the daily schedule; `issues: write` only on the tracking job, never on a job that runs pull-request code; the tracking step uses `gh` with the job token and no third-party action;
  - `deploy/tests/test_stackctl.py`: the freshness check with red tests (no scan, a scan older than 24 hours, a red scan, a scan of a different pinned set or one missing `api`, `bff` or `migrator`, a non-excepted finding of any age, each refusing before any Docker or Compose call, in every command that creates or starts containers; `check` reports the same problem);
  - unchanged: the existing `test_image_scan.py` and `test_stackctl.py` tests of D-2, items 3 and 4, and the release path.

## What changes for the open work

- The paused chain (#213 → #214 → #215): under option 2 its pull request would be gated only on the images it changes (Postgres, Caddy) against `main`, so pre-existing and newly published findings would move to the drift issue. Its many bridge entries would no longer be needed to merge; they would matter only for a deploy.
- #187's bridge, #195's waiver and #212's exception remain valid records; whether to keep or drop them after the switch is decided in the implementation issue.

## Rollout

1. Done: this issue (#216): G2 architect, G3 security review, then Marco accepted this ADR (2026-10-30).
2. If accepted: one implementation issue (full tier: it changes a required check and workflow permissions): `image_scan.py` delta mode with tests, the daily schedule and the tracking step in CI, the `stackctl` freshness check with red tests, and the pointer lines in ADR-0015 and ADR-0021; its "Done when" carries G3 M-2 to M-5.
   - The implementation pull request is itself gated by the gate-change comparison of item 1. This is a bootstrap: the pull request's own run executes its own `ci.yml`, so the comparison logic under review gates its own merge. The controls are the base scan running `main`'s code (an M-2 detail for the implementation issue), G6 on the diff, and Marco's review. ADR-0015 still applies to every other pull request until the merge. No bypass.
3. Then the chain resumes under the new gate, after the implementation PR merges (ADR-0015 applies until then).

## Amendment 2026-12-27 (issue #459): upstream image findings in a monthly refresh before the first deploy

- Status: **Accepted (Marco, 2026-12-28).** Marco set the direction on 2026-12-27 (issue #459; `docs/ai/pipeline/459.md`, "Origin") and approved the eight decision points of the architecture note (D-1 to D-8) on 2026-12-28. He accepted this text and its residual risk on 2026-12-28, in his own words: "accept the ADR-0022 amendment and its residual risk as written".
- Architecture note: [459-adr-0022-predeploy.md](../architecture/459-adr-0022-predeploy.md). Security review (light tier, combined): `docs/security/reviews/459.md`.
- The decision above stays Accepted. This amendment changes item 2 (fix deadlines and drift handling) for the time before the first deploy, and the use of ADR-0015 amendment item 3 in that time. Items 1, 3, 4 and 5, ADR-0015, ADR-0021 and the ADR-0007 amendment are unchanged.

### Context

- Nothing is deployed (ADR-0016; #29, #30 and #132 are open). Of the 37 issues closed since 2026-11-20, 15 were `kind:fix`, mostly upstream image and dependency rows on this undeployed stack.
- Item 2 gives every upstream row a deadline from the day it is first seen. So each new advisory has started an issue, a G3 delta, item-3 exceptions with 30-day spans and Marco's approvals. Meanwhile `stackctl` refuses to start the stack on any High or Critical without an active exception, whatever its age (item 4). The deadlines therefore protect a stack that does not run.
- The daily drift run and its tracking issue (#223) are not built yet. The weekly `schedule` in `ci.yml` runs the full scan.

Forces:
- **Solo-developer time:** product work must move (Marco, 2026-12-27: "we need to prioritize the solution and balance when possible or really required the security topics").
- **Security:** this ADR's property must still hold: no known High or Critical reaches a running stack or a published image of ours without a recorded decision.
- **Visibility:** drift stays recorded and owned.

### Considered options

1. **Keep item 2 as written.** Rejected: it means one issue per finding on a stack that runs only on developer machines and CI runners.
2. **No upstream fix work before the first deploy, one refresh per month, deadlines from the first deploy** (chosen).
3. **Advisory-only `image-scan` until the first deploy.** Rejected: it would also drop the pull-request delta gate (a pin change must not add rows) and the strict publication scans.
4. **Wider exception rules** (longer item-3 spans, exceptions for fixed vendor rows). Rejected: more exception work, not less, and it loosens D-2 (ADR-0015).

### Decision

1. **Upstream rows.** A row is upstream when Grype reports it:
   - in a third-party image (`postgres`, `redis`, `keycloak`, `otelcollector`);
   - in a build input of our own Caddy image (ADR-0021: the Go toolchain and modules, BusyBox, distroless);
   - in a release base (`.github/release/**`) of `api`, `bff` or `migrator`.

   A row in a package Decisya chooses (NuGet, npm) or in Decisya's own code is not upstream. NuGetAudit, `npm audit`, G3 and G6 keep handling those, and a High or Medium flaw in Decisya's own code is still reported at once. `CLAUDE.md`'s working agreements say so in one line under the two finding rules, added with #459 (D-6, worded as a carve-out after the combined review, L-1): "These two rules apply to every finding except upstream image rows (ADR-0022, amendment of 2026-12-27, decision 1): before the first deploy, those rows go to one image-refresh issue a month." Every other finding keeps both rules: Decisya's code and configuration, NuGet and npm packages, Ostium packages, pinned actions and tools.
2. **The first deploy** is the first time the stack, or any of its images, runs on a host other than a developer machine or an ephemeral CI runner, by any route, or serves anyone other than Marco. `stackctl` stays the only allowed route (item 4).
3. **Before the first deploy:**
   - Upstream rows get no fix deadline (item 2's 7, 14 and 30 days do not run) and no item-3 exception work: no item-3 entry is added or renewed for them.
   - **One image-refresh issue per month** takes every qualifying upstream rebuild at once. It runs on the Light tier with G0, G4 (a pin edit is code), one combined security review that carries a G3 threat delta (the pins sit on review-required paths), and G7, on the host (`.devcontainer/**` changes). A rebuild qualifies when:
     - it is at least 7 days old on the day the refresh PR is opened (ADR-0014 cooldown), with no waiver. ADR-0021 T2 allows an early Go builder move but never requires one, and the refresh does not use it;
     - the pin rules allow it (the ADR-0007 amendment for Postgres, ADR-0021 for the Caddy inputs);
     - it passes item 1: it adds no High or Critical row against the current pin. A rebuild that adds one is left out that month and recorded, unless Marco decides otherwise.
   - A red `image-scan` on `main` (the schedule, a push run or a dispatch) caused only by upstream rows is accepted between refreshes. It is not a stop and starts no new issue. The orchestrator records the run in the manifest of that month's refresh issue (`docs/ai/pipeline/<n>.md`), and Marco copies the record to the issue when he closes it.
   - Dependabot `docker` PRs for these images are taken over by the refresh. They are not merged on their own.
4. **Leaving this mode.** The issue that prepares the first deploy (#29, #132 or whichever comes first) runs a refresh first. It closes every row with a pin or an approved exception before `stackctl up`, and item 4 refuses otherwise. #223 (the daily drift run, the tracking issue and the deadline constants) lands before or with that issue. From that day item 2 applies as written. Fix deadlines (Critical 7 days, High 30 days, High on the request path 14 days) count from that day for every row still open. A row first seen earlier counts as first seen on that day.
5. **Unchanged:**
   - `stackctl` (`up`, `realm rebuild`, `keyring prepare`; `check` reports) still refuses any High or Critical without an active exception, on a fresh full scan of every image the stack starts (item 4).
   - The pull-request `image-scan` keeps item 1: delta, gate-change, validator, and the full-scan fallback.
   - The release scan and the Caddy build scan stay strict (item 3, ADR-0021 item 5). A release or a new Caddy image is not published while one of its images has a High or Critical without an approved exception. It waits for the refresh, or for an exception under the usual rules. A release-please PR is merged only when that month's refresh has passed and the latest strict release scan of `main` is green. That scan is the Release workflow's `build` on the latest pull request that ran it, or a `workflow_dispatch` dry run on `main`. A release-base row can appear after the refresh, so the refresh alone is not enough. This keeps a red release scan from leaving a tag without images, because release-please creates the tag and the release before `build` runs.
   - Product code keeps full G3 and G6.
   - Exceptions already in `exceptions.json` keep their dates. When one lapses, its rows go into the next refresh.
   - #454 and #427's PR-2 fold into the first refresh, **#465** "chore(images): image refresh 2027-01" (created by Marco on 2026-12-28), planned for the week of 2027-01-11. It deals with the entries that lapse: `keycloak` on 2027-01-14; `api`, `bff`, `migrator` and `caddy` on 2027-01-18; `postgres` and `redis` on 2027-01-26.

### Consequences

- Good:
  - Upstream rows cost one issue a month instead of one issue per finding. Product work no longer stops for them.
  - The two places where risk starts (a deploy, a publication) keep their strict gates, so no known High or Critical reaches a running stack or a published image without a recorded decision.
  - The first-deploy issue starts with a clean, fresh scan.
- Bad:
  - `main` and the developer machines run images with known High or Critical rows for up to about five weeks after a fix exists (one month plus the 7-day cooldown), and longer when there is no fix.
  - The weekly scheduled run can stay red for weeks. A red run then says less, and a regression of our own can hide behind it until someone reads the rows.
  - A release or a new Caddy image can wait up to a month, because its strict scan is unchanged.
  - The first-deploy issue gets bigger: a refresh, then every row closed before `stackctl up`.
- **Residual risk, stated plainly.** Before the first deploy, known vulnerable third-party images run on developer machines (AppHost, Testcontainers) and on CI runners, with synthetic data only.
  - These controls **prevent** harm: the `stackctl` gate (a deploy), the strict release and Caddy scans (a publication), and the delta gate (a pin change that adds rows).
  - These **detect** it: the weekly and push full scans on `main`, and the monthly refresh. A push run on `main` scans only when the images lane changes (`ci.yml`, the `image-scan` step's `if`). The weekly schedule is therefore the only reliable detector, and a new row can show up to 7 days late.
  - These are **procedural only**, with no code behind them:
    - the definition of the first deploy;
    - the monthly cadence;
    - never starting the stack on another host by a route other than `stackctl` (an AppHost run or a bare Compose run there is not gated by any code);
    - D-2, the release-please hold. If it is broken, the result is a tag and a release without images, not a vulnerable publication;
    - D-3, a left-out rebuild is recorded;
    - D-7, the red-run record;
    - the judgement that a red run is caused only by upstream rows. Each FAIL row must be an upstream row by decision 1; a scan problem (`SCAN NOT TRUSTED`, a configuration or validator error, R-1) is never "upstream only" (M-4).
  - While a release-base row is open, the Release workflow's `build` is also red on pull requests that touch its `pull_request` paths (package files, `.github/release/**`, `.github/image-scan/**` and more). It is not a required check, so it does not stop those pull requests. It means no release-please PR is merged yet.
- Enforced by: no new code. The existing tests keep the gates that stay unchanged: `deploy/tests/test_stackctl.py` (the freshness gate), `.claude/tests/test_image_scan.py` and `.claude/tests/test_image_scan_delta.py` (strict D-2 on the release path, the delta and gate-change modes), and `.claude/tests/test_ruleset.py` (`image-scan` stays a required check).
