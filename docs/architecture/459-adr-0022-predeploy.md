# Architecture note – ADR-0022 amendment: upstream image findings in a monthly refresh before the first deploy (issue #459)

## Context

Issue #459 writes down a policy direction Marco set on 2026-12-27 (manifest `docs/ai/pipeline/459.md`, "Origin" and G0). The change class is docs-only, on the light tier: G1, G4 and G5 are skipped with his approval, and one combined security review follows (G6). Because D-6 adds a line to `CLAUDE.md`, a review-required path, that review carries a G3 threat delta, not `N/A` (manifest, "Consequence of D-6 for the gates").

- Decision: **[ADR-0022](../adr/0022-image-scan-pr-delta-gate.md), amendment 2026-12-27**, status **Proposed**. Marco accepts it in his own words. The orchestrator then sets it to Accepted, as for #414.
- It amends ADR-0022 item 2 (fix deadlines from first seen) and the use of ADR-0015 amendment item 3 for the time before the first deploy. It is an amendment, not a new ADR (adr-writer step 3), because option 2 stays the decision: the delta PR gate, drift on a schedule, and strict release and deploy. Only when item 2's deadlines start, and how drift is batched, change.
- Scope: no component, public surface, dependency or data flow is added. It changes a trust and gating policy, so this note uses the full form.

## C4 excerpt: where an upstream row can stop something

```mermaid
flowchart LR
  ADV(["Advisory feed<br/>(Grype database)"])
  subgraph ci["GitHub Actions"]
    PR["PR image-scan (required)<br/>delta / gate-change / validator<br/>UNCHANGED: fails only on a row new at the head"]
    MAIN["Full scan on main<br/>weekly schedule, push, dispatch<br/>BEFORE FIRST DEPLOY: red accepted,<br/>recorded in the month's refresh"]
    REL["release.yml build<br/>strict D-2 on api, bff, migrator<br/>UNCHANGED (not a required check)"]
    CAD["caddy-image.yml build<br/>strict D-2 on our Caddy<br/>UNCHANGED (not a required check)"]
  end
  REF["Monthly image-refresh issue<br/>(new process, no code)"]
  subgraph host["Any host other than a developer machine or CI runner"]
    SC["stackctl up / realm rebuild / keyring prepare<br/>fresh full scan, green or excepted<br/>UNCHANGED"]
  end
  ADV --> PR & MAIN & REL & CAD & SC
  MAIN -. "recorded in" .-> REF
  REF -- "one PR set per month:<br/>pins after the 7-day cooldown" --> PR
  REL -- "publish only if green" --> GHCR[("GHCR images")]
  CAD -- "publish only if green" --> GHCR
  SC -- "refuses on any open row" --> STACK[("Running stack")]
```

## Boundaries and contracts

- **Contracts types / messages (Wolverine):** none added or changed.
- **Gates (CI and deploy):** no code change. The required-check set (`test_ruleset.py` FLOOR), `image_scan.py`'s modes, `release_images.py`, `caddy_image.py` and `stackctl.py` stay as they are.
- **Process surface (new, documentation only):** the monthly image-refresh issue, and a definition of "the first deploy" (amendment decision 2).
- **Breaking changes:** none in code. The working rule "an upstream image finding gets its own issue at once" stops applying to image rows before the first deploy. That affects Marco and the orchestrator, nobody's code.

## Checking the "unchanged" claims against the code

| Claim in the issue | Holds? | Evidence and caveat |
| --- | --- | --- |
| `stackctl` still refuses any High or Critical without an active exception | **Holds** | `stackctl.py` `freshness_problems` / `deploy_gate_problems` gate `up`, `realm rebuild` and `keyring prepare` before any Runner call, and `check` reports. The scan record must be green, ≤ 24 h old, bound to the clone's scanner, `exceptions.json` and `image_scan.py`, and cover every image, with `api`, `bff` and `migrator` strict (`SCAN_STRICT`). Tests: `deploy/tests/test_stackctl.py` `FreshnessGateTests`. |
| Nothing other than `stackctl` deploys | **Holds for code, not for people** | The repository has no other deploy route (`deploy/compose/` holds `stackctl.py`, `stackguards.py` and the Compose files). But a bare `docker compose` run of the assembled files, or `dotnet run --project src/Decisya.AppHost` on another host, starts the same images without any scan gate. Only the runbook forbids it (`deployable-stack.md`, line 11). The amendment therefore defines the first deploy "by any route", and names this as procedural only. Making it code would need a code change (for example, a guard in the Compose overlay or AppHost refusing outside development), which is out of scope here. |
| PR `image-scan` stays in delta mode, so a PR is blocked only by a row new in an alias it changes | **Holds, with four edge cases** | `select_mode` / `compare_alias` in `image_scan.py`: in `delta` mode only changed aliases are scanned, and a row fails only if it is new at the head or its severity rose. In `gate-change` mode every alias is compared on the same database, so drift shows at both sides and passes. Upstream rows **can** still block a PR when (a) `full` mode is the fallback on a PR (a lane path the script does not classify, a head that is not a two-parent merge, base pins it cannot read); (b) an alias is re-pointed to another repository; (c) the base scan is unavailable in `delta` mode, so every head row counts as new; (d) the refresh PR's own new pin adds a row. (a)–(c) are fail-closed by design and rare. (d) is why amendment decision 3 leaves such a rebuild out for that month. No code change is needed. |
| A red scan on `main` blocks no PR or release | **Holds, with a gap** | Required checks are judged on the PR's own run. The ruleset's strict policy asks that the branch be up to date, not that `main` be green. `release.yml` and `caddy-image.yml` do not depend on CI runs (no `workflow_run`, no `needs` across workflows), and release-please does not read the result. **Gap (combined review, L-3):** `release.yml` also runs `build` on `pull_request` for its own paths (package files such as `Directory.Packages.props`, `**/packages.lock.json` and `src/**/*.csproj`, `.github/release/**`, `.github/image-scan/**` and more), with the same strict `release_images.py inspect`. While a release-base row is open, product PRs that touch those paths carry a red `build` check. It is not a required check and is not a stop for that PR. It means no release-please PR is merged yet. |
| The release workflow's strict scan | **Unchanged, and it can block a release** | `release.yml` `build` runs `release_images.py inspect` with strict D-2 on `api`, `bff` and `migrator`, release-base rows included. Item 3 never applies there, so a fixed base row cannot be excepted. It is not a required check, but `publish` runs only after a green `build`. **release-please creates the GitHub release and tag before `build` runs**, so a red release scan leaves a tag with no images (existing behaviour). The release-please PR itself touches none of the `pull_request` paths, so it gets no strict pre-check of its own. Hence D-2 as tightened (M-5): a release-please PR is merged only when the month's refresh has passed and the latest strict release scan of `main` is green (the Release `build` on the latest PR that ran it, or a `workflow_dispatch` dry run). The libc6 entries (`CVE-2016-20013`, #405) lapse on 2027-01-18; after that every release is red until a refresh deals with them. |
| The Caddy build scan | **Unchanged, and it can block a Caddy update** | `caddy-image.yml` scans our Caddy strictly before publishing (ADR-0021 item 5). A refresh whose Caddy build still has an unfixed High or Critical publishes no new image unless an exception is approved. Such an exception is not item 3 (item 3 never applies to an own build). |
| Product code keeps full G3/G6, and a High or Medium flaw in our code is reported at once | **Holds** | The issue skill is unchanged. `CLAUDE.md` gains one line under the two finding rules (D-6) that carves upstream image rows (amendment decision 1) out of them and sends those rows to this amendment. Every other finding keeps both rules: Decisya's code and configuration, NuGet and npm packages, Ostium packages, pinned actions and tools. The rules themselves are unchanged. NuGetAudit and `npm audit` still fail `build-test` on every code PR when an advisory is published. Those are dependency rows, not image rows, and are outside this amendment. |
| Existing exceptions keep their dates | **Holds, with a test to note** | No test reads the real clock against `exceptions.json`. An expired entry is ignored (`validate_exceptions`), and in `delta` mode its row is at the base (raw), so it does not block a PR. **But** `deploy/tests/test_stackctl.py` `test_the_libc6_exceptions_on_the_request_path_expire_in_30_days` asserts the live file's exact issue numbers, ids and expiry caps. Any refresh that adds, removes or renews an entry must edit that test, which is on a review-required path and is test-engineer work. |

## Decisions

- The pre-deploy mode for upstream image rows, the monthly refresh and the exit trigger: **ADR-0022 amendment 2026-12-27** (Proposed).
- No platform invariant in `CLAUDE.md` changes. The working agreement "A PR fixes High and Medium findings … A High or Medium security flaw is reported at once" gets its reading for upstream rows in one added line (D-6, approved 2026-12-28; written by the main session in this PR; worded as a carve-out after the combined review, L-1, approved by Marco 2026-12-28): "These two rules apply to every finding except upstream image rows (ADR-0022, amendment of 2026-12-27, decision 1): before the first deploy, those rows go to one image-refresh issue a month." Upstream image rows are the rows Grype reports in a third-party image, a Caddy build input or a release base. Every other finding keeps both rules: Decisya's code and configuration, NuGet and npm packages, Ostium packages, pinned actions and tools (combined review, M-2).
- No new ADR, because the decision itself (option 2) stands.

## Architecture-test rules to add

None. No boundary is introduced, and no code changes. The existing tests that hold the unchanged gates are named in the amendment's "Enforced by".

## Files aligned

| File | What changed |
| --- | --- |
| `docs/adr/0022-image-scan-pr-delta-gate.md` | A dated pointer in the header, and the amendment section at the end (Proposed) |
| `docs/adr/0015-container-image-cve-scan-grype.md` | A dated pointer line in the header |
| `docs/runbooks/ci-security-gates.md` | A "Before the first deploy" paragraph in "Image CVE scan". It adds no step, so there is no tool table |
| `docs/adr/README.md` | Row 0022: the amendment, Proposed |
| `CLAUDE.md` | One line under the two finding rules in "Keep issues small" (D-6). Project layer: written by the main session, not in this lane |

Deliberately left unchanged: ADR-0021 (T2 allows an early Go builder move but never requires one, so not using it before the first deploy changes nothing there), the ADR-0007 amendment (its pin rules apply to each refresh), `docs/runbooks/deployable-stack.md` (the `stackctl` steps are unchanged), and every manifest.

## Decision points for Marco (each with a recommendation and its risks)

**Marco's answer (2026-12-28, verbatim): "approve D-1 to D-8 for #459 as recommended".** Each point below records what was decided and where the amendment now says it:

| Point | Decided | Where in the amendment |
| --- | --- | --- |
| D-1 | The first deploy is any run of the stack or its images on a host other than a developer machine or an ephemeral CI runner, by any route, or serving anyone but Marco | Decision 2 (unchanged text) |
| D-2 | The release and Caddy strict scans stay strict; no release-please PR is merged before the month's refresh has passed. Tightened by L-3 (M-5, approved by Marco 2026-12-28): it is merged only when the month's refresh has passed and the latest strict release scan of `main` is green | Decision 5, release bullet (the release-please sentences added) |
| D-3 | A rebuild that adds a row is left out for the month and recorded, unless Marco decides otherwise | Decision 3, third qualifying condition (unchanged text) |
| D-4 | The refresh issue runs Light tier with G0, G4 (pin edits are code), one combined security review carrying a G3 threat delta (review-required paths), and G7, on the host | Decision 3, refresh bullet (was "Light tier" only) |
| D-5 | #223 lands before or with the first-deploy issue | Decision 4 (sentence added) |
| D-6 | One line in `CLAUDE.md` under the two finding rules, added by the main session in this PR, worded as a carve-out for upstream image rows after L-1 (quoted in "Decisions" above) | Decision 1 (the line quoted) |
| D-7 | The red-run record lives in the refresh issue's manifest; Marco copies it to the issue when he closes it | Decision 3, red-run bullet (was "recorded in that month's refresh issue") |
| D-8 | The first refresh issue is **#465** "chore(images): image refresh 2027-01", created by Marco on 2026-12-28, holding #454 and #427's PR-2, planned for the week of 2027-01-11; lapse dates `keycloak` 2027-01-14, `api`/`bff`/`migrator`/`caddy` 2027-01-18, `postgres`/`redis` 2027-01-26 (checked against `.github/image-scan/exceptions.json`) | Decision 5, last bullet |

These answers settle the points; they are not the acceptance of the amendment text, which stays **Proposed** until Marco accepts it in his own words at G7.

The points as put to Marco:

1. **D-1: What counts as "the first deploy".** *Recommended (written in the amendment):* the first time the stack, or any of its images, runs on a host other than a developer machine or an ephemeral CI runner, **by any route**, or serves anyone other than you. The NAS (#132), the VPS (#29) and the restore drill on a fresh host (#30) each count, whichever comes first.
   - *Risk:* a demo for someone else, even from your own machine, ends the mode and starts the deadlines.
   - *Alternative:* "the first `stackctl up` on a non-developer host". It is narrower and easier to tell. Its risk: an AppHost or bare Compose run on the NAS or VPS for a demo would carry known High rows and real exposure with no gate. Today nothing in code stops that.
2. **D-2: The release workflow's and the Caddy workflow's strict scans.** *Recommended (written):* out of scope, so both stay strict (ADR-0022 item 3, ADR-0021 item 5).
   - *Risk:* a release or a new Caddy image can wait up to a month. A release-please merge during a red period leaves a tag without images.
   - *Mitigation:* do not merge a release-please PR before the month's refresh has passed. (Tightened by L-3: also not before the latest strict release scan of `main` is green; see decision 5.)
   - *Alternative:* treat them like `main` (accept red). Rejected: that would publish images of ours with known rows, which breaks the ADR's property.
3. **D-3: A rebuild that adds a row.** *Recommended (written):* leave that image out for the month and record it, unless you decide otherwise. The delta gate would otherwise need an exception, which is the exception work this amendment removes.
   - *Risk:* an image can stay on an older pin with more fixed rows for another month.
4. **D-4: The refresh issue's gates.** Your words are "G0, one combined security review, G7". The locked `issue` skill adds two things a refresh always triggers:
   - G4 stays, because a pin edit in `src/Decisya.AppHost/ContainerImages.cs` is code (and the `test_stackctl.py` live-file test is test work);
   - the combined review carries a **G3 threat delta, not `N/A`**, because the pins sit on review-required paths (`.devcontainer/**`, `.github/release/**`, `.github/image-scan/**`, `deploy/tests/test_stackctl.py`).
   - `.devcontainer/**` also means the refresh runs on the host.
   - *Recommended:* accept the skill's set. The amendment says only "Light tier". *Risk if you keep the shorter list:* it conflicts with the locked core skill, and `gates.py` would not pass the issue.
5. **D-5: #223 (the daily drift run, the tracking issue, the deadline constants).** *Recommended:* #223 waits, then lands before or with the first-deploy issue, because item 2's deadlines start on that day.
   - *Risk if it waits longer:* after the first deploy the deadlines are tracked only by hand, and the weekly scan reports a new row up to 7 days late.
6. **D-6: Reading `CLAUDE.md`'s "A PR fixes High and Medium findings … reported at once, never deferred".** *Recommended:* add one line to `CLAUDE.md` (project layer; not my lane, a reviewed change by the main session, in this PR if you agree). It should say that upstream image rows follow ADR-0022 as amended, and that the rule covers findings in Decisya's own code and configuration. (Superseded by L-1: the line is now a carve-out for upstream image rows only, and every other finding keeps both rules; see "Decisions".)
   - *Risk if left:* G6 on a refresh PR could read an upstream High at the head as a finding the PR must fix, and the old rule comes back by reading.
7. **D-7: Where a red run is recorded.** Recording it in the refresh issue on GitHub is a write that only you make. *Recommended:* the orchestrator keeps the list in the refresh issue's manifest (`docs/ai/pipeline/<n>.md`), and you copy it to the issue when you close it.
   - *Risk:* the record stays on a branch until the refresh PR merges.
8. **D-8: The first refresh issue** (part of Done-when). You create it, for example "chore(images): image refresh 2027-01", Light tier, holding #454 and #427's PR-2. It must take the lapsing entries into account: Keycloak on 2027-01-14; `api`, `bff`, `migrator` and `caddy` on 2027-01-18; `postgres` and `redis` on 2027-01-26. *Recommended:* open it now, and run it in the week of 2027-01-11, so that the release-base libc6 entries are handled before releases turn red.

## Notes for later gates

- **G6 (combined review, with the G3 threat delta for the `CLAUDE.md` line):** check the claim table above against the same code, in particular the four PR edge cases, the release-please ordering and the live-file assertion in `test_stackctl.py`. Rule on whether the residual risk is stated in full (prevent, detect, procedural), and on whether the D-6 line narrows the finding rules only for upstream image rows.
- **G7:** Done-when needs Marco's acceptance of the amendment text in his own words. The first refresh issue exists (#465, D-8). The PR merges only after Marco accepts the amendment in his own words (combined review, M-1 and L-2), because the `CLAUDE.md` line and the ADR status must never disagree on `main`. In the same PR, the orchestrator then sets the status to Accepted in four places: ADR-0022 (the header pointer and the amendment status), the ADR-0015 pointer, the runbook paragraph in `docs/runbooks/ci-security-gates.md`, and the row in `docs/adr/README.md`. Until then, the PR body says `Refs #459`, not a closing keyword.
- **First refresh issue (its G2 or G4):** edit `test_the_libc6_exceptions_on_the_request_path_expire_in_30_days` in the same PR as any change to `exceptions.json`.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #459 -->
