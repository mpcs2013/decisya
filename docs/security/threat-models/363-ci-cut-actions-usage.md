<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #363 -->

# Threat delta: CI, cut Actions usage (label events, Dependabot volume, push to main) (issue #363)

Scope: the design in `docs/architecture/363-ci-cut-actions-usage.md` (G2, D1 to D5) and Marco's D3 = Option R (manifest `docs/ai/pipeline/363.md`). Nothing is implemented on the branch yet (`git diff --name-only origin/main...HEAD` is empty). No product code, module, endpoint or tenant data flow changes. What changes is the CI trust boundary: which events start which jobs, what the `main` ruleset requires, and how Dependabot batches updates.

As in the #246, #261 and #279 deltas, ASVS 5.0 ids apply by analogy to CI tooling:
- V15.2: supply chain.
- V15.3: defensive coding, fail closed.
- V8.2: authorization design (merge gate, token scope).
- V1.2: injection prevention (untrusted event data).
- V13.3: secret management.

Inputs, all read as data: the manifest and the G2 note; `ci.yml`, `dependabot.yml`, `.github/rulesets/main.json`, `.claude/project.json`; the Norma-locked `labels.py`; `.claude/tests/test_ruleset.py`, `test_dependabot.py` and `deploy/tests/test_ci_workflow.py`; the #279 and #80 (`main-ruleset.md`) deltas. Actions usage figures stay outside the repository (exchange O-052 point 5); none are written here.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["GitHub events (actor: Marco, Dependabot, a fork author)"]
    PRD["pull_request opened / synchronize / reopened"]
    PRL["pull_request labeled / unlabeled<br/>(labels: triage or higher only)"]
    PUSH["push main (PR merges only: ruleset,<br/>strict, bypass_actors [])"]
    BG["break-glass push<br/>(ruleset disabled by the owner)"]
    SCH["schedule weekly / workflow_dispatch"]
  end
  subgraph TB2["Runner, read-only token, no secrets"]
    DL["pr-labels.yml: delivery-labels<br/>PR's own labels.py + project.json<br/>reads $GITHUB_EVENT_PATH only"]
    CH["ci.yml: changes"]
    SEV["ci.yml: build-test (gitleaks), realm-guard,<br/>claude-config, apphost-tests, e2e, zap,<br/>deploy-guards (address scan)"]
    CQ["codeql (security-events: write)"]
    IS["image-scan"]
  end
  subgraph TB3["Merge gate"]
    RS[("ruleset main: 11 contexts,<br/>integration 15368, strict")]
  end
  subgraph TB4["Dependabot (version updates)"]
    DB["grouped minor/patch PRs,<br/>monthly or weekly, cooldown 7 d"]
    SEC["security updates:<br/>immediate, individual"]
  end
  PRD --> DL & CH & SEV
  PRL --> DL
  PUSH --> CH --> CQ & IS
  PUSH -. "job-level if: skipped" .-> SEV
  BG -. "same as PUSH: skipped" .-> SEV
  SCH --> CH & SEV
  DB --> PRD
  SEC --> PRD
  DL & CH & SEV & CQ & IS --> RS
```

## Rulings on the caller's questions

### D1: the label check in `pr-labels.yml`

- **Trigger and token.** `pull_request` is the right trigger, and the only acceptable one. Under `pull_request` a fork or Dependabot PR runs with a read-only token and no repository secrets. `pull_request_target` would run with a write-capable token in the base context; combined with a checkout of PR code that is the classic "pwn request". G4-80-06 already flags it in every workflow; M-1 keeps it pinned for the new file. `contents: read`, no job `permissions`, no `env`, and `persist-credentials: false` mean the PR-controlled Python process holds no token at all.
- **Untrusted event content.** `labels.py` reads only the runner's event file (path set by the runner, not by the PR) and prints only label names, through `safe()`: printable ASCII, control characters escaped, 80 characters at most, and every line starts with `labels: `, so no printed text can begin a workflow command. It never prints the title or the branch. Labels are set only by users with triage or higher, so a fork author cannot choose them. With no `${{ }}` in `run:`, there is no script injection path. Accepted as designed (T-03).
- **Trust of the checked-out code.** The job runs the PR's own `labels.py`, `project.json` and `pr-labels.yml`, so a PR can make its own label check pass. That is the same trust as today's `claude-config` step and as every other CI job; review is the control, and the CI lock check is still #243 item 246-1. No change.
- **Dependabot and fork PRs.** Dependabot PRs must run the workflow, or the required check never reports. The exemption stays in `labels.py` (branch, author, and the bot as actor or any label change). A human label on a Dependabot PR no longer re-runs CI, so it no longer fails `claude-config`'s actor-based exemption (#279 T-08): a simplification, not a loosening, since the commit content is unchanged. A human push to a Dependabot branch still fails both checks. Fork runs from first-time contributors wait for approval, which leaves the check pending (fails closed).
- **`ci.yml` changes.** Dropping `labeled`/`unlabeled` from `ci.yml`, removing the label step from `claude-config`, and `cancel-in-progress: ${{ github.event_name == 'pull_request' }}` are accepted. On a PR, cancellation still affects only an older commit's run, or an `opened` run replaced by `reopened` on the same commit; in both cases the newest run is the one that completes.
- **The #279 constraint (newest run per workflow on a commit decides).** I checked the G2 case table and agree with it, with two additions:
  - **D2 creates one new path, and it is unpinned today:** push runs now report seven required checks as *skipped* (success). That is safe only because those check runs land on `main` SHAs that no PR head can equal: a PR head must contain `main`'s tip (strict), and GitHub's merge, squash and rebase methods all create new SHAs. If the `push` trigger in `ci.yml` were ever widened beyond `branches: [main]`, a push to a PR's branch would put skipped-as-success check runs on the PR head SHA. Whichever run GitHub creates last would decide, so a skipped push run could mask a failing PR run. Nothing pins the `push` branch filter today (only a parser fixture names it). This is T-07 and is fixed by M-3.
  - **Remaining ways to leave a PR mergeable without a valid label check:**
    - the live ruleset lacks `delivery-labels` (D5 order, M-4);
    - a PR weakens its own `pr-labels.yml` (review; the M-1 pins make CI's `claude-config` fail on that PR);
    - a re-run of an older green `delivery-labels` run, out-of-order run creation, or an event GitHub drops (T-05).

    The last three are owner actions or platform faults, and labels grant nothing: no workflow condition reads labels (pinned by `test_no_workflow_reads_labels_or_runs_on_pull_request_target`). A deleted or renamed job leaves the check "Expected", which fails closed.

### D2: what a push to `main` runs

**Ruling: accepted.** The three test-pinned rules (G6-77-05 for `realm-guard`, G4-120-03/T120-05 for `deploy-guards`, and the #123 "no job-level `if`" rule for `apphost-tests`, `e2e` and `zap`) may be relaxed for **push only**, with exactly `if: github.event_name != 'push'`, under these conditions:
- **The form is a deny-list of one event.** It is a constant `true` on `pull_request`, `schedule`, `workflow_dispatch`, and on any event added later (for example `merge_group`). A positive form such as `== 'pull_request'` would skip on the schedule and on future events, so it is rejected. GitHub compares strings case-insensitively, but the tests still require the exact text.
- **What the original rules protected still holds on every PR.** G6-77-05 guarded against SPA-only PRs and trigger drift, G4-120-03 against a skipped address scan on docs-only PRs, and #123 against skipped full-stack checks. Each is about a PR-evaluated check, and the condition is never false on a PR.
- **The basis is pinned.** The PR rule, `strict`, `non_fast_forward` and `bypass_actors: []` stay pinned in `main.json` (G4-80-01), and the `push` trigger gets pinned to `branches: [main]` (M-3, T-07). The `ci.yml` comment states that if any of these is relaxed, D2 must be revisited.
- **Schedule and dispatch stay full.** This is proved by the form and checked live at D5 step 8. `codeql` on `schedule` skips as before (no `repository.visibility` in that payload).
- **The secret scan on `main` is not needed per push.**
  - The PR's gitleaks scanned the same commits (merge method) or the same tree (squash and rebase, under strict).
  - gitleaks does not scan commit messages, so the merge-time squash message adds nothing it would have scanned.
  - The weekly and dispatched runs keep gitleaks; Q-1 asks G4 to record whether those events scan the full history.
- **The realm guard and the address scan on `main` are not needed per push.** They read the tree, which equals the PR's tested merge tree, and the weekly and dispatched runs keep both.
- **A commit that reaches `main` other than through a PR.** There are no bypass actors, and `release.yml` and release-please do not push to `main`. The only path is the owner's documented break-glass (`main-ruleset.md`: enforcement `disabled`, fix, back to `active`). Such a push now gets only `changes`, `codeql` and `image-scan`, so the secret, realm and address checks would wait up to a week for the schedule. Push-time CI was only ever detection, never prevention (the content is public once pushed). Low (T-08); M-4 adds a mandatory `workflow_dispatch` run on `main` to the end of break-glass.
- **Push concurrency.** Push runs are no longer cancelled. GitHub may still drop a pending push run when a third arrives, and the next run's `before..after` lanes then miss the dropped range until the weekly run. Accepted (T-09).

### D3: Option R (grouped minor/patch, monthly moves)

**Ruling: accepted.**
- **Security updates stay outside the groups.** Groups apply only to version updates unless a group sets `applies-to: security-updates`, so security updates stay immediate (no schedule, no cooldown) and individual. M-5 makes that pin explicit.
- **The 7-day cooldown is the main control against a freshly compromised minor or patch release.** It stays on all 12 entries.
- **Every CI gate runs on a grouped PR exactly as on a single one:**
  - `dotnet restore --locked-mode` and the locked-restore proof step;
  - `dotnet list package --vulnerable`;
  - `npm ci --ignore-scripts` and the SPA package guard;
  - `npm audit` and `npm audit signatures`;
  - CodeQL and the full-stack jobs.
- **A grouped PR whose `packages.lock.json` or `package-lock.json` is stale fails locked restore** or `npm ci` for the whole group. It fails closed, and only the volume of review work changes.
- **Residual review dilution.** One bad package hides among several in a larger diff, and lockfile churn grows (T-10, Low). Majors stay individual. An `ignore` added to recover from a failing group is a `dependabot.yml` change, which is review-required.
- **Monthly `/.devcontainer` and `/.devcontainer/egress`.** Dependabot security updates do not cover Docker base images, so base-image CVE fixes for the optional sandbox and its egress proxy can now trail by about five weeks (monthly plus the cooldown). This is Low (T-11): the sandbox is optional and local. Marco chose it; S-2 is a backlog item for the sandbox runbook.

### D5: ruleset order and rollback

**Ruling: the order is correct.**
- **Ruleset before merge.** Applying the ruleset before the merge leaves no unguarded window. Between steps 3 and 6, other PRs wait for a `delivery-labels` that their merge commit cannot report, which fails closed, and `strict` makes them update after #363 anyway.
- **The reverse order would leave a gap.** Merging first, then applying the ruleset, leaves PRs updated with `main` mergeable with no label check in the required set (T-12).
- **Rollback.**
  - Rolling back D1 needs the ruleset change first, then the revert. Between those two steps no other PR may merge, because `delivery-labels` is no longer required and the label step is not yet back in `claude-config`.
  - Rolling back D2 alone is a `ci.yml`-only revert and needs no ruleset change. The runbook should say so, so that a D2 rollback does not touch the ruleset.
- **Step 5 is the only live proof** that `delivery-labels` blocks a merge (`BLOCKED` with a label removed, `CLEAN` after it is re-added). It is a merge precondition that Marco records on the PR. G6 cannot verify it.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T-01 | `pr-labels.yml` trigger and token | E, I | `pull_request_target`, a write permission, or a token in the step's environment gives PR-controlled code (fork, Dependabot) write access or secrets | High (inherent, if misconfigured) | `pull_request` only, top-level `contents: read`, no job `permissions`, no `env`, `persist-credentials: false`; G4-80-06 (all workflows) plus the M-1 pins | V8.2, V15.2 | Open (G4, M-1) |
| T-02 | `delivery-labels` job shape | T | A fail-open shape reports success on a bad label set: step or job `continue-on-error`, `\|\| true`, a step or job `if`, a `name:` that differs from the id, a matrix, a second job, or a `concurrency` block that cancels the newest run | Medium (inherent) | M-1 exact pins and red cases; `main.json` and `FLOOR` add `delivery-labels` (M-2); G4-80-04/05 uniqueness covers every workflow | V15.3 | Open (G4, M-1, M-2) |
| T-03 | Event file into `labels.py` | T, I | Workflow-command or shell injection through label names, title or branch | Low | No `${{ }}` in the file's `run:`, the runner-set path, `safe()` escaping, every output line prefixed `labels: `, labels set only by triage or higher | V1.2 | Mitigated (pinned by M-1) |
| T-04 | PR checkout runs the PR's own checker | T | A PR edits `labels.py`, `project.json` or `pr-labels.yml` so that its own label check passes | Low | Unchanged trust (as in `claude-config` today); review; `labels.py` is locked; CI lock check #243 item 246-1 | V15.2 | No action (pre-existing) |
| T-05 | Newest-run rule for `delivery-labels` | T | A re-run of an older green run, out-of-order run creation, or a dropped event leaves a green newest run while a label is wrong. The rule itself is observed (#279), not documented | Low | Labels grant nothing (no `if:` reads labels, pinned); only Marco labels; the merge box shows the labels; M-4 runbook line: refresh by toggling a label or pushing, never re-run an older run | V15.3 | Accepted (residual) |
| T-06 | Push-skip condition on required jobs | T, E | The condition is widened (`!= 'pull_request'`, `&&`/`\|\|`, an expression wrapper) or put on `changes`, `codeql`, `image-scan` or `delivery-labels`, so a PR-evaluated required check is skipped, and a skipped required check counts as passed | Medium (inherent) | M-3: one exact, whitespace-normalised condition on exactly the seven jobs, checked in all four test files with red cases; a repeated job key fails closed | V15.3, V8.2 | Open (G4, M-3) |
| T-07 | `ci.yml` `push` branch filter (new dependency from D2) | T, E | A later edit widens `push` beyond `main` (more branches, a wildcard, `branches-ignore`, no filter). Push runs on a PR's branch then put skipped (success) required check runs on the PR head SHA, which can mask a failing PR run | Medium (latent; not pinned today) | M-3: pin `push: branches: [main]` exactly, with red cases | V15.3, V8.2 | Open (fix-now, M-3) |
| T-08 | Break-glass commit to `main` | R, I | A commit that bypasses the PR path gets no gitleaks, realm guard or address scan until the weekly run | Low | Ruleset `bypass_actors: []` (G4-80-01); M-4: break-glass ends with a `workflow_dispatch` run on `main` whose result is read; weekly full run | V13.3, V15.3 | Open (fix-now, M-4) |
| T-09 | Push-run concurrency | D | A pending push run dropped by GitHub loses CodeQL and the full image scan for that range until the weekly run | Low | `cancel-in-progress` is false on push; weekly run; solo merge cadence | V15.3 | Accepted |
| T-10 | Grouped Dependabot PRs | T | Review dilution: a compromised minor or patch release hides in a group; one failing package stalls the whole group | Low | 7-day cooldown; every CI gate unchanged (locked restore, audits, signatures, `--ignore-scripts`); majors individual; security updates untouched (M-5); S-3 review aid | V15.2 | Open (G4, M-5) |
| T-11 | Monthly sandbox images | T | Base-image CVE fixes for the optional sandbox and its egress proxy arrive about five weeks late (no Dependabot security updates for Docker) | Low | Marco's D3 choice; `/.devcontainer/engine` stays weekly; S-2 | V15.2 | Accepted (backlog S-2) |
| T-12 | Ruleset change order and rollback | D, E | Merge before the ruleset, or a ruleset rollback with other merges before the revert, leaves PRs mergeable without a label check; the reverse order blocks PRs (fails closed) | Low | D5 order; M-4 runbook with the step-5 proof as a merge precondition and the rollback hold | V15.3 | Open (G4, M-4) |

No High stands without a mitigation: T-01 is inherent and covered by existing and new pins. T-06 and T-07 are the Mediums. T-07 is new in this design and is fixed in this PR (M-3).

## MUSTs (all fix-now, G4)

**M-1: `pr-labels.yml` is exactly D1's file, pinned in `test_ruleset.py` (proves D1, part 1).**

Exact text pins:
- `on:` is only `pull_request` with `types: [opened, synchronize, reopened, labeled, unlabeled]`;
- top-level `permissions: contents: read`, no job `permissions`, no `concurrency:`, no `env:` at any level, and no `${{` anywhere in the file;
- one job, `delivery-labels`, with no `name:`, `if:`, `needs:`, `strategy:`, `continue-on-error:` or `container:`, and with `timeout-minutes`;
- exactly two steps:
  - the checkout at `ci.yml`'s SHA, with only `persist-credentials: false` under `with:` (no `ref:`);
  - the label step, with only `name:` and `run:`, and `run:` exactly `python3 -B .claude/scripts/labels.py check --event "$GITHUB_EVENT_PATH"`.

Red cases, each flagged:
- `pull_request_target`, a `push`, `schedule` or `workflow_dispatch` trigger, a missing default type;
- `pull-requests: read` or any write permission;
- a `concurrency:` block, a second job, a job `name:`, a job or step `if:`;
- step or job `continue-on-error`, `|| true` on the run line, a step `env:` with an expression, a checkout `ref:`.

**M-2: the `ci.yml` side of D1 and the ruleset file.**
- `ci.yml`'s `pull_request` trigger has no `types:`, and `labeled`/`unlabeled` may appear only in `pr-labels.yml`, across every workflow. `claude-config` holds no `labels.py`.
- The concurrency block is pinned to its two exact lines, with `cancel-in-progress: ${{ github.event_name == 'pull_request' }}`.
- `main.json` has exactly the 11 contexts, each with `integration_id` 15368, strict and `bypass_actors: []` unchanged.
- `FLOOR` and `NEVER_CONDITIONAL` include `delivery-labels`.
- `test_no_workflow_reads_labels_or_runs_on_pull_request_target` still passes over the new file.

**M-3: the push skip is exact, and its basis is pinned (proves D2).**
- `test_ruleset.py`, `test_dependabot.py`, `test_ci_fullstack.py` and `deploy/tests/test_ci_workflow.py` each accept only the job-level line `if: github.event_name != 'push'` (whitespace-normalised fullmatch, plain form, no `${{ }}`), on exactly the seven `PUSH_SKIPPED` jobs. No new step-level `if` appears in `deploy-guards`, `realm-guard` or `claude-config`, and those jobs still have no `needs`.
- `changes`, `codeql` (condition unchanged), `image-scan` and `delivery-labels` never carry it.
- `parse_workflow` fails closed on a repeated job key.
- **New (T-07):** a test pins `ci.yml`'s `push` trigger to exactly `branches: [main]`. Red cases: another branch, a wildcard, `branches-ignore`, `tags`, a bare `push:`.
- The `ci.yml` comment next to the seven conditions states the basis: PR rule, strict, `non_fast_forward`, no bypass actors, `push` only on `main`. It also states that relaxing any of them reverts D2.
- Red cases as listed in G2 D4, plus the push-branch cases.

**M-4: runbooks (`docs/runbooks/main-ruleset.md`, `docs/runbooks/release.md`, both changed by this PR).**
- `main-ruleset.md`:
  - D5's order: ruleset applied from the reviewed file before the merge.
  - Step 4 verifies `enforcement: active`, `bypass_actors: []`, strict true and the 11 contexts.
  - Step 5 (`BLOCKED`, then `CLEAN`) is a merge precondition Marco records on the PR.
  - D1 rollback: ruleset first, then the revert, and no other merge in between. A D2-only rollback is `ci.yml` only, with no ruleset change.
  - Break-glass gains a last step: run `workflow_dispatch` on `main` and read the result before closing the record (T-08).
- `release.md`: refresh a stale or cancelled `delivery-labels` result by toggling a label or pushing, never by re-running an older run (T-05). Keep "do not label Dependabot PRs by hand".

**M-5: `dependabot.yml` as approved, pinned in `test_dependabot.py`.**
- `(ecosystem, directory) → interval` is pinned for all 12 entries: monthly only for `pre-commit /`, `docker /.devcontainer` and `docker /.devcontainer/egress`.
- `cooldown: { default-days: 7 }` and `labels: []` on every entry.
- The three catch-all groups follow the existing groups, in order, each exactly `patterns: ["*"]` with `update-types: ["minor", "patch"]`.
- `groups()` returns `update-types` and still fails closed on any other group key (`applies-to`, `exclude-patterns`, `dependency-type`, block style). That keeps security updates ungrouped.

Live proof, Marco's steps (outside G4): D5 step 1 (label events started no CI run), step 5 (block proof), step 7 (the push run shows exactly `changes`, `codeql` and `image-scan` running) and step 8 (the next scheduled run is full).

## SHOULDs

- **S-1 (Info):** on the first Option R run, record in the #243 entry whether the existing groups kept their own PRs (first-match assignment) and whether security updates still arrived individually. If they did not, revisit the group order.
- **S-2 (Low, backlog #243):** `docs/runbooks/agent-sandbox.md`: before a sandbox run on hostile content, merge any open `/.devcontainer` or `/.devcontainer/egress` Dependabot PR, or check the base digest's age (T-11).
- **S-3 (Low, backlog #243):** a review aid for grouped PRs in `docs/runbooks/ci-security-gates.md`. Read the group's package table entry by entry. For the github-actions group, confirm that each new SHA is the tag's commit in the upstream repository.
- **S-4 (Info, for the Norma findings batch, already named by G2):** a separate label-only workflow as the guide's form.

## Open questions for G4

- **Q-1:** what the pinned `gitleaks/gitleaks-action` v3.0.0 scans on `schedule` and `workflow_dispatch`: the full history, or a range? Record the answer from the action's own documentation or source. If it is a range, say which. T-08's "weekly run detects" and M-4's dispatch step depend on it.
