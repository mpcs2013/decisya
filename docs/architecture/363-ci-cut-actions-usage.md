# Architecture note – CI: cut Actions usage (label events, Dependabot volume, push to main) (issue #363)

## Context

Three cuts to where CI spends its job minutes (manifest `docs/ai/pipeline/363.md`, exchange O-052):
- **Cut 1:** a label change re-runs the whole of `ci.yml` (#279, PR #280).
- **Cut 3:** the push of a merge to `main` re-runs what the pull request already ran.
- **Cut 2:** the Dependabot volume.

No product module, `*.Contracts` type, Wolverine message, endpoint or schema changes. What changes is the CI trust boundary: which events start which jobs, and which checks the `main` ruleset requires. That is a data-flow change, so this is the full note and not N/A.

Builds on [ci-hardening.md](ci-hardening.md) (D3 triggers, D4 CodeQL, D6 required checks), [full-stack-ci.md](full-stack-ci.md), [ADR-0015](../adr/0015-container-image-cve-scan-grype.md), [ADR-0020](../adr/0020-full-stack-ci-apphost-target-zap-baseline.md), [ADR-0021](../adr/0021-self-built-caddy-edge-image.md) item 8, and [ADR-0022](../adr/0022-image-scan-pr-delta-gate.md) (mode selection: `image_scan.py select_mode()` returns full on every event other than `pull_request`).

**No ADR is needed.** No ADR decision changes:
- ADR-0015 and ADR-0022 keep `image-scan` on PRs, on the push and on the schedule.
- ADR-0021 fixes the two `/deploy/caddy/image` Dependabot entries at weekly, and they stay weekly.

What does change are three test-pinned threat-model MUSTs: G6-77-05 (realm-guard), G4-120-03/T120-05 (deploy-guards) and the #123 "no job-level `if`" rule for the full-stack jobs. G3 confirms or rejects those revisions (D2).

## C4 excerpt (CI, not product)

```mermaid
flowchart LR
  subgraph events["GitHub events"]
    PRD["pull_request<br/>opened · synchronize · reopened"]
    PRL["pull_request<br/>labeled · unlabeled"]
    PUSH["push main<br/>(PR merges only: ruleset, strict)"]
    SCH["schedule (weekly) · workflow_dispatch"]
  end
  subgraph labels["pr-labels.yml (new)"]
    DL["delivery-labels<br/>labels.py check (event file only)"]
  end
  subgraph ci["ci.yml"]
    CH["changes"]
    BT["build-test · realm-guard · claude-config<br/>apphost-tests · e2e · zap · deploy-guards"]
    CQ["codeql (public + code lanes)"]
    IS["image-scan (images lane)"]
  end
  RS[("ruleset main<br/>11 required contexts, strict")]
  PRD --> DL
  PRL --> DL
  PRD --> CH & BT & CQ & IS
  SCH --> CH & BT & CQ & IS
  PUSH --> CH --> CQ & IS
  PUSH -. "job-level if: skipped" .-> BT
  DL & CH & BT & CQ & IS --> RS
```

## Boundaries and contracts

- **New workflow, new required context:** `.github/workflows/pr-labels.yml`, job `delivery-labels`, which is also the check name. `ci.yml` no longer reacts to label events.
- **Changed:** the `pull_request` types and concurrency in `ci.yml`; `claude-config` loses its "Delivery labels" step; seven `ci.yml` jobs get one exact job-level condition; `dependabot.yml` gets schedules or groups (Marco's choice, D3).
- **Unchanged:**
  - `labels.py` and `gates.py` (Norma-locked);
  - `release.yml` and `caddy-image.yml`: they use the default `pull_request` types, so label events never started them; they have no dependency on CI;
  - the `changes` lanes regexes, so the parity with the locked `prepush.py` holds;
  - every job and check name in `ci.yml`.
- **Breaking for open PRs only:** once the live ruleset requires `delivery-labels`, a PR whose merge commit lacks `pr-labels.yml` waits until it is updated with `main`. Under `strict` it must be updated anyway (D5 order).

## Decisions

### D1. Cut 1: the label check moves to its own workflow

**`pr-labels.yml`** (devops):

```yaml
name: PR labels
on:
  pull_request:
    types: [opened, synchronize, reopened, labeled, unlabeled]
permissions:
  contents: read
defaults:
  run:
    shell: bash
# No concurrency block, on purpose (#279, PR #280; #363 D1): no run of this workflow is ever cancelled.
jobs:
  delivery-labels:
    runs-on: ubuntu-latest
    timeout-minutes: 5
    steps:
      - uses: actions/checkout@<the same SHA as ci.yml>  # v7.0.1
        with:
          persist-credentials: false
      - name: Delivery labels
        run: python3 -B .claude/scripts/labels.py check --event "$GITHUB_EVENT_PATH"
```

**Triggers.** All five types are needed:
- `labeled` and `unlabeled` re-check a label change.
- `synchronize` is needed because check runs attach to the head SHA. Under `strict`, every new head needs its own `delivery-labels` result.
- `opened` and `reopened`: the release-please PR is started by Marco's close and reopen.

There is no `push`, `schedule` or `workflow_dispatch` trigger, because `labels.py` fails on any event without a pull request.

**Job shape:**
- One job, with no `needs`, no job-level `if` and no step-level `if`. The workflow triggers only on `pull_request`, so the step's old `if: github.event_name == 'pull_request'` would only add a way to skip.
- No `env`, and no `${{ }}` in `run:`.

**Permissions:** `contents: read` only. `labels.py` reads the runner's event file and `.claude/project.json`; it needs no token and calls nothing.

**Checkout:**
- A normal shallow checkout of the PR merge commit. That is the same trust as today's `claude-config` step: the PR's own `labels.py`, which is locked, and its own `project.json`, which is review-required. Workflows are core review-required (`gates.py`, `.github/workflows/*.yml`).
- Sparse checkout is rejected: `_claudecfg.load_project` also reads `.claude/packs/*.json` and `.claude/github-features.json`, and a Norma bump may read more.

**`ci.yml`:**
- `pull_request` drops its `types:` line, which leaves the three defaults.
- The `-label-<run_id>` clause leaves the concurrency group.
- `cancel-in-progress` becomes `${{ github.event_name == 'pull_request' }}`. On a PR it still cancels only an older commit's run, or an `opened` run replaced by `reopened`. Push, schedule and dispatch runs are no longer cancelled; see D2.
- `claude-config` drops the "Delivery labels" step and keeps "Pipeline gates" unchanged. Keeping the step on opened, synchronize and reopened was rejected: a PR opened before its labels are added would fail `claude-config`, and since no label event re-runs CI, it would stay red until the next push.

**Required checks after the change** (11 contexts, `integration_id` 15368, `strict_required_status_checks_policy: true`): `changes`, `build-test`, `codeql`, `claude-config`, `realm-guard`, `image-scan`, `deploy-guards`, `apphost-tests`, `e2e`, `zap`, `delivery-labels`.

**The #279 constraint holds.** No run can report a required check as skipped, cancelled or success in a way that hides an earlier failure on the same commit:

| Case | What happens |
| --- | --- |
| A label event | It starts no `ci.yml` run at all. The #279 failure (a cancelled label run being the newest CI run on a commit) cannot occur, and a label event can no longer re-roll a flaky CI failure on the same commit. |
| A `pr-labels` run versus a `ci.yml` failure | The check names are disjoint (G4-80-05 uniqueness), so neither workflow can mask the other's result. |
| PR opened before its labels | The `opened` run fails. Each `labeled` event starts a new run; none is cancelled, and the newest run reads the newest payload. It turns green once both labels are present. |
| Label removed after a green run | The `unlabeled` run is the newest and fails, so the PR is blocked. |
| A `pr-labels` run cancelled (by hand or by GitHub) | The newest run is cancelled, not success, so the PR is blocked (fails closed). Recover by toggling a label or pushing. A re-run replays the old payload. |
| Re-running an older green run after a newer red one | The #279 evidence (run 482 re-run left the PR `BLOCKED`) says an older run does not become the newest. This is observed behaviour, not documented (G3 residual). |
| Dependabot PRs | The workflow must run on them, or the required check never reports. They get a read-only token and no secrets; this job needs neither. The exemption stays inside `labels.py` (`gates.dependency_bot_branches`: branch `dependabot/`, author `dependabot[bot]`, and either the bot as the actor or any label change), not in a workflow `if:`. The check runs and reports success ("exempt"). Dependabot's own `labeled` events now cost two seconds-long runs instead of two full CI runs. A human push to a Dependabot branch still fails, as today (runbook: never push there). |

### D2. Cut 3: what a push to `main` runs

**Why the push run is redundant.** The ruleset requires a PR for every change to `main` (no bypass actors, `non_fast_forward`). `strict: true` means the PR was tested on a merge commit whose tree equals the tree that lands. GitHub's merge, squash and rebase methods always create new SHAs, so a push run's check runs never land on a PR head SHA. Those properties are already pinned by `test_ruleset.py` G4-80-01. If `strict` or the PR rule were ever relaxed, this decision would lose its basis and must be revisited.

**Mechanism (chosen):**
- Seven jobs carry exactly `if: github.event_name != 'push'`. This is a constant `true` on `pull_request`, `schedule` and `workflow_dispatch`, so no PR check can be skipped by it.
- `schedule` and `workflow_dispatch` stay full (`changes` yields `ALL`). The one exception is `codeql` on `schedule`, which, as before, skips because that payload carries no `repository.visibility` (ci-hardening D3). `workflow_dispatch` runs `codeql`.

| Job | On push | Why |
| --- | --- | --- |
| `changes` | runs | It is needed by `codeql` and `image-scan`; seconds. It keeps no `if` (G4-80-03 chain). |
| `codeql` | runs, with its `if` unchanged (public and code lanes) | Default-branch analysis: the baseline that PR code-scanning results are compared against, and the place where alerts on `main` close. Its analysis key is `ci.yml:codeql`, so it must stay this job in this workflow. A separate push-only CodeQL workflow is rejected for that reason. |
| `image-scan` | runs, step-gated as today | On push, `select_mode` gives a **full** scan when the images lane changed: `main`'s post-merge full state (ADR-0022), not a repeat of the PR's delta. Otherwise only the checkout runs. |
| `build-test`, `realm-guard`, `claude-config`, `apphost-tests`, `e2e`, `zap`, `deploy-guards` | skipped (job-level) | Same tree as the PR run. That includes gitleaks, the address scan and commitlint (which is PR-only already). |

**Rejected options:**
- **Step-level gating.** It still starts seven runners. And `deploy-guards`, `realm-guard` and `claude-config` would need step `if:`s, which `deploy/tests/test_ci_workflow.py` forbids outright.
- **Dropping `push` entirely.** It loses CodeQL on `main`, since the schedule skips CodeQL, and it loses the post-merge full image scan.
- **A separate push workflow.** It duplicates the CodeQL job and splits its analysis key.

**Push concurrency.** Push runs are no longer cancelled (D1's `cancel-in-progress` expression). With cancellation, two quick merges lose the older run's CodeQL and image scan, because the newer run's lanes see only its own `before..after` diff. GitHub still drops a *pending* run when a third arrives, which is acceptable for a solo flow, and the weekly run covers it.

**`release.yml` and `caddy-image.yml`:** they trigger on push themselves (no `workflow_run`, no `needs` on CI). They are not affected.

### D3. Cut 2: Dependabot (Marco's choice; the 7-day cooldown stays on all 12 entries)

Security updates are a repository setting. They ignore `schedule`, and groups apply only to version updates unless `applies-to: security-updates` is set, so they stay immediate and individual under every option below.

| Entry | Today | **Option R (recommended)** | Option S (schedule only) |
| --- | --- | --- | --- |
| `github-actions` `/` | weekly, `codeql` group | weekly; add `actions-minor-patch: { patterns: ["*"], update-types: ["minor", "patch"] }` after `codeql` | weekly |
| `nuget` `/` | weekly, 3 groups | weekly; add `nuget-minor-patch` (same form) after `efcore` | weekly |
| `npm` `/src/Decisya.Web` | weekly, `react` group | weekly; add `npm-minor-patch` (same form) after `react` | weekly |
| `pre-commit` `/` | weekly | **monthly** (gitleaks only; it can never merge alone because of `test_gitleaks_parity.py`) | monthly |
| `docker` `/.devcontainer`, `/.devcontainer/egress` | weekly | **monthly** (the optional sandbox, ADR-0011) | monthly |
| `docker` `/.devcontainer/engine` | weekly | weekly (Postgres and Redis digests: the drift fixes under ADR-0022 deadlines) | weekly |
| `docker` and `gomod` `/deploy/caddy/image` | weekly | weekly (ADR-0021 item 8 fixes it) | weekly |
| `docker` `/.github/image-scan`, `/.github/zap`, `/.github/release` | weekly | weekly (scanner currency; `ZapEntryTests`; base-image fixes ship as `fix` releases) | weekly |

- **Option R's risk:** one failing package fails the whole minor/patch group PR (the #247 ERESOLVE class). Recovery is an `ignore` for that package or a hand PR. Majors stay individual. Dependabot assigns a dependency to the first group it matches, so the existing groups keep their own PRs (G4 confirms this on the first run).
- **Option S's risk:** small effect. The volume comes mostly from `nuget`, `npm` and `github-actions`, each of which starts a full CI run.

**Why Dependabot adds labels despite `labels: []`:**
- **Known:** by default Dependabot labels each PR `dependencies` plus an ecosystem label (`.NET`, `javascript`, `docker`, `github_actions`) and creates those labels if they are missing. The `labels` option replaces the defaults, and it also applies to security updates of that entry.
- **Unknown:** the documentation does not say what an empty list does. PR #361 (labels 3 s after opening) shows Dependabot behaving as if the option were unset. Whether that is intended, or a defect, is not documented.
- **Decision:** keep `labels: []` (G-002/#281, pinned by `DependabotLabelTests`). After D1 the cost is two seconds-long `delivery-labels` runs, and `labels.py` exempts the PR. Setting an explicit label instead would put a label outside the set and reopen G-002, so it is rejected.

### D4. File set, lanes and tests

All of it lands in one commit range, so no intermediate push is red. Nothing locked is touched (`core.lock.json` lists no `.claude/tests` file).

| Owner (`boundaries.json`) | Files |
| --- | --- |
| **devops** (`.github/**`, `deploy/**`, `docs/runbooks/**`) | `.github/workflows/pr-labels.yml` (new, D1); `.github/workflows/ci.yml` (types, concurrency, `claude-config` step removed, seven push conditions, comments on `realm-guard`, `claude-config` and `deploy-guards`); `.github/dependabot.yml` (D3 as approved); `.github/rulesets/main.json` (add `{ "context": "delivery-labels", "integration_id": 15368 }`) |
| | `deploy/tests/test_ci_workflow.py`: in `test_the_job_is_never_skipped`, the only `if` allowed is the job-level line `    if: github.event_name != 'push'`, exactly once; no step-level `if`, no `needs`, everything else unchanged; docstring updated |
| | `docs/runbooks/main-ruleset.md`: 11 contexts. "Reported on `main`" becomes "reported on a PR, or on a `workflow_dispatch` run of `main`", because push runs now skip most jobs and `delivery-labels` never runs on `main`. Rollback order (D5) |
| | `docs/runbooks/release.md`: "Delivery labels" points to `pr-labels.yml`. Step 2's reason changes: a hand label no longer re-runs CI as Marco; it stays "do not label Dependabot PRs". New: toggle a label to refresh a stale or cancelled run |
| **main session** (`.claude/**` is denied to every project agent) | `.claude/tests/test_ruleset.py`, `test_dependabot.py`, `test_ci_fullstack.py` (below) |
| unchanged | `test_ci_changes.py`, `test_ci_gates_fail_closed.py` (`image-scan` stays unconditional), `test_ci_integration.py`, `test_realm_guard_trigger.py`, `test_release.py`, `test_ci_pins.py` (it already globs every workflow and requires one checkout SHA) |

**`test_ruleset.py`:**
- `FLOOR` and `NEVER_CONDITIONAL` add `delivery-labels`.
- New `PUSH_SKIP = "github.event_name != 'push'"` and `PUSH_SKIPPED = {build-test, realm-guard, claude-config, apphost-tests, e2e, zap, deploy-guards}`. A required job's job-level `if` is either codeql's skip-safe condition or a whitespace-normalised fullmatch of `PUSH_SKIP` (plain form, no `${{ }}`). For the never-conditional jobs, no `needs`, and an `if` only of that exact form; `delivery-labels` gets none at all. The set of jobs carrying `PUSH_SKIP` must equal `PUSH_SKIPPED`, so `changes`, `codeql`, `image-scan` and `delivery-labels` never carry it.
- `parse_workflow` fails closed on a job key repeated within one job. Without that, `test_10` and `test_g6_80_01` would insert a second `if:` that the real one overwrites, and the red case would pass.
- Label types are allowed only in `pr-labels.yml`; the `ci.yml` `pull_request` trigger has no `types:`.
- `pr-labels.yml` is pinned:
  - triggers exactly `{pull_request}` with the five types;
  - no `concurrency:` key;
  - exactly one job, `delivery-labels`, with job permissions absent or `contents: read` and top-level `contents: read` only;
  - exactly two steps: the pinned checkout with `persist-credentials: false`, and the step text from D1;
  - no `if:`, no `env:`, no `${{` in `run:`.
- `claude-config` contains no `labels.py`.
- The `ci.yml` concurrency block is pinned to its two new exact lines. This replaces `test_label_event_runs_neither_cancel_nor_are_cancelled`.
- Red cases, each flagged:
  - label types back in `ci.yml`;
  - `PUSH_SKIP` on `changes`, `codeql`, `image-scan` or `delivery-labels`;
  - `!= 'pull_request'`, `== 'push'`, `!= 'Push'`, `${{ github.event_name != 'push' }}`, `PUSH_SKIP && x` and `PUSH_SKIP || x`;
  - a `concurrency:` block, a second job, a `push` trigger or `pull-requests: read` in `pr-labels.yml`;
  - a step `if:` on the label step;
  - a repeated job key.

**`test_dependabot.py`:**
- `test_build_test_has_no_job_level_if` becomes "the only job-level `if` is exactly `PUSH_SKIP`".
- A new `DependabotScheduleTests` pins `(ecosystem, directory) → interval` for all 12 entries, with `cooldown: { default-days: 7 }` on each.
- Under Option R, `groups()` accepts an optional inline `update-types: [...]`, `DependabotGroupTests.EXPECTED` adds the three catch-all groups after the existing ones (order checked), and the `update-types` red case in `test_unreadable_groups_fail` is replaced by a malformed one.

**`test_ci_fullstack.py`:** `test_each_job_always_reports...` allows exactly the `PUSH_SKIP` job-level line and nothing else.

### D5. Marco's steps outside the repository, in this order

Applying the ruleset **before** the merge leaves no unguarded window. In between, other open PRs wait for `delivery-labels`, which fails closed, and `strict` would make them update after #363 anyway. Agents never run steps 3 to 7.

| # | Step | GitHub web UI / VS Code | CLI (Marco's login) |
| --- | --- | --- | --- |
| 0 | Before G4: choose D3 Option R or S | – | – |
| 1 | After G6, on the #363 PR: `delivery-labels` reported, and label events started no CI run | PR → *Checks*: "PR labels / delivery-labels" green; *Actions → CI*: one run per push | `gh pr checks <pr>` |
| 2 | Read the ruleset diff | PR → *Files changed* → `.github/rulesets/main.json` (only the `delivery-labels` entry added) | `git fetch origin` then `git diff origin/main origin/issue/363-ci-cut-actions-usage -- .github/rulesets/main.json` |
| 3 | Apply from the reviewed PR head | *Settings → Rules → Rulesets → main*: import or edit with that file, *Save changes* | `git show origin/issue/363-ci-cut-actions-usage:.github/rulesets/main.json > <scratch file outside the repo>`, then `gh api -X PUT repos/mpcs2013/decisya/rulesets/23835975 --input <that file>` |
| 4 | Verify | "Require status checks to pass" lists the 11 contexts of D1, strict on | `gh api repos/mpcs2013/decisya/rules/branches/main` |
| 5 | Prove the block on the #363 PR itself | Remove `phase:1` → `delivery-labels` red, merge box "Merging is blocked"; re-add it → green | `gh pr edit <pr> --remove-label "phase:1"`, `gh pr view <pr> --json mergeStateStatus` → `BLOCKED`; `gh pr edit <pr> --add-label "phase:1"` → `CLEAN` |
| 6 | Merge #363 promptly (other PRs are waiting after step 3) | merge box | `gh pr merge <pr>` with your usual method |
| 7 | Check the push run, then update other PRs | *Actions → CI*: the merge run shows `changes`, `codeql` and `image-scan`, the other seven skipped; *Update branch* on human PRs | `gh run list --workflow CI --branch main --event push --limit 1`, `gh run view <id> --json jobs --jq '.jobs[] \| {name, conclusion}'`; on Dependabot PRs comment `@dependabot rebase` |
| 8 | Next Monday | the scheduled run ran every job (`codeql` skipped, as before) | `gh run list --workflow CI --event schedule --limit 1` |

**Rollback:**
1. Apply a ruleset without `delivery-labels` **first**. Otherwise the revert PR, which has no `pr-labels.yml`, never reports the check and waits forever.
2. Then merge the revert.

## Architecture-test rules to add

No assembly boundary changes, so there are no NetArchTest rules. The CI boundaries are enforced by these tests:

| Rule | Scope | Test |
| --- | --- | --- |
| Only `pr-labels.yml` reacts to label events. `ci.yml` uses the default PR types. | `.github/workflows/*` | `test_ruleset.py` `LabelTriggerTests` |
| `delivery-labels` is required, unconditional, has no `needs`, its runs are never cancelled, it has read-only `contents` and runs exactly the label step | `pr-labels.yml`, `main.json` | `test_ruleset.py` (`FLOOR`, `NEVER_CONDITIONAL`, new pr-labels pins) |
| A push skips exactly the seven `PUSH_SKIPPED` jobs, by one exact condition that is true on every PR | `ci.yml` | `test_ruleset.py`, `test_dependabot.py`, `test_ci_fullstack.py`, `deploy/tests/test_ci_workflow.py` |
| `changes`, `codeql` and `image-scan` still run on push; `image-scan` has no job-level `if` | `ci.yml` | `test_ruleset.py`, `test_ci_gates_fail_closed.py` (unchanged) |
| A job key repeated within one job fails closed | parser | `test_ruleset.py` `ParserTests` |
| The Dependabot interval per entry, the 7-day cooldown, `labels: []` and the groups | `dependabot.yml` | `test_dependabot.py` |

## Notes for G3

- **Revisions to confirm.** G6-77-05, G4-120-03/T120-05 and the #123 "no job-level `if`" rule for the full-stack jobs are relaxed for push only, by one exact condition. The skip-counts-as-passed hazard needs a PR-evaluated check run, and a push run's check runs land only on new `main` SHAs (D2). Today's push runs already report "success with steps skipped" on lane-false pushes, so this is not a new class.
- **Residual: out-of-order events.** If GitHub creates the runs for two label events out of order, the result usually fails closed. The exception is a label added and then removed within seconds, which could leave a green newest run. Only Marco labels PRs, and the merge box shows the labels.
- **Residual: newest-run rule not documented.** "Newest run per workflow on a commit decides" is the #279 observation, not documented GitHub behaviour.
- **Trust unchanged:** the label check runs the PR's own `labels.py` and `project.json`, as `claude-config` does today.

## Observations for the caller (not decided here)

- **Norma:** Norma's guide puts the label step in `claude-config` with `labeled`/`unlabeled` on the whole CI workflow, which re-runs all of CI per label event. A separate label-only workflow (D1) could be the guide's form. This belongs in the Norma findings batch.
- **ADR-0022 schedule:** item 2 says the drift scan runs daily; `ci.yml`'s cron is weekly (`17 5 * * 1`). Out of scope here; a candidate for #243.
- **CodeQL on `.claude/`-only changes:** a merge touching only `.claude/` sets the `dotnet` lane (parity with the locked `prepush.py`), so `codeql` runs on its push. Out of scope; a candidate for #243.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #363 -->
