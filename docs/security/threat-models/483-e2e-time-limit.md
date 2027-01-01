<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #483 -->

# Threat delta: CI, raise the Playwright limit to 30 minutes and the e2e job to 40 (issue #483)

Scope: the planned G4 change in the brief for #483 (manifest `docs/ai/pipeline/483.md`, class ci-tooling, Light tier; this delta is needed because `.github/scripts/fullstack.py` is review-required). Nothing is implemented on the branch yet. The change is:

- `.github/scripts/fullstack.py`: `PLAYWRIGHT_TIMEOUT` goes from 1200 to 1800.
- `.github/workflows/ci.yml`: the `e2e` job's `timeout-minutes` goes from 30 to 40.
- `.claude/tests/test_ci_fullstack.py`: `JOBS["e2e"]` goes from 30 to 40.

No product code, module, endpoint, tenant data flow, permission, trigger, secret or action pin changes.

ASVS 5.0 ids apply by analogy to CI tooling, as in the #123 (`full-stack-ci.md`) and #363 deltas:
- V15.1 and V15.2: resource-demanding work is bounded, and availability is defended.
- V15.3: defensive coding, fail closed.
- V13.3: secret management.
- V13.4 and V14.2: no unintended leak of data or artifacts.

Inputs, all read as data:
- the manifest;
- `fullstack.py` as it is on `main` (`run_bounded`, `_run_bounded`, `Stack.stop`, `run_with_stack`, `cmd_e2e`, `scan_and_stage`);
- the `e2e` job and the workflow `concurrency` block in `ci.yml`;
- `test_ci_fullstack.py` (`JOBS` and `JobShapeTests`);
- `.claude/project.json` (`repository.visibility: public`);
- the #123 threat model `full-stack-ci.md` (T123-02, T123-07, G4-123-02, G4-123-03).

Dependency audit: no output was given in the prompt, so it is reported missing. The change touches no dependency path, so this delta does not depend on it.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["GitHub events (Marco, Dependabot, a fork author)"]
    PR["pull_request / schedule / workflow_dispatch"]
  end
  subgraph TB2["GitHub-hosted ubuntu-latest runner, ephemeral VM<br/>job e2e: contents read, packages read, timeout-minutes 30 -> 40"]
    RS["Restore step<br/>github.token in this step's env only"]
    SETUP["setup, Aspire CLI, SPA build,<br/>AppHost build, Playwright browsers"]
    H["fullstack.py e2e<br/>RunSecrets: dev password + 7 stack params<br/>(random, masked, child env only)"]
    ST["AppHost + containers on localhost<br/>0600 apphost.log, throwaway volume"]
    PW["npx playwright test<br/>run_bounded: own process group,<br/>SIGKILL + 124 at 1200 -> 1800 s"]
    SC["scan_and_stage -> RUNNER_TEMP/upload/e2e"]
  end
  subgraph TB3["Artifact store"]
    AR[("e2e-results, 7 days<br/>failure() and not a fork PR")]
  end
  PR --> RS --> SETUP --> H --> ST
  H --> PW --> ST
  H -->|"after stop()"| SC -->|"upload step"| AR
```

The order of the two limits decides what happens when a run is slow:
- **Harness limit first (the designed path).** `run_bounded` kills the Playwright process group and returns 124. `run_with_stack` then prints the filtered tail, runs `diagnose()`, calls `stop()` (SIGINT, then SIGTERM, then SIGKILL, then the volume is removed) and runs `report_persisted_parameters()`. Next, `scan_and_stage` scans the results and stages them only if the scan is clean, the step fails, and the `failure()` upload sends what was staged.
- **Job limit first.** GitHub cancels the job. A cancelled job does not make `failure()` true, so the upload does not run. The staging directory gets files only after a completed clean scan (G4-123-02, T123-07). The VM is thrown away with the stack, the volume, the 0600 log and the run's values. The result fails closed, but the failure evidence and the cleanup log are lost.

Today the margin between the two limits is 1800 s − 1200 s = 600 s. After the change it is 2400 s − 1800 s = 600 s. The margin covers the setup steps, the harness's pre-Playwright work (dev cert, MSBuild, readiness up to 360 s, warm-up) and its post-Playwright work. It is unchanged. The brief says the three slow runs on 2026-12-31 were stopped by the harness at 1200 s, which is the designed path. So the observed margin was enough on the slow runner.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T483-01 | Harness limit and job limit | D, I | Only one of the two values is raised, or a later edit changes one alone. If the job limit drops to or below the harness limit plus setup, a slow run is cancelled before `stop()`, `scan_and_stage` and the upload. That fails closed (no upload), but the evidence is lost and the run reads as a cancel, not a timeout. No test pins `PLAYWRIGHT_TIMEOUT` today (`JOBS` pins only the job minutes). | Low | M-1, M-2 | V15.2, V15.3 | Open, fix-now |
| T483-02 | `run_bounded` for Playwright | D | A hung suite (a browser that never exits, a test stuck on a dialog) is no longer bounded, if the change also touches the kill path, wraps the call in a retry, or swaps the harness kill for a Playwright CLI timeout. | Low (only if the change grows past its plan) | M-3: the planned change is the constant only. The process-group SIGKILL and the 124 stay. The 40-minute job limit is the backstop. | V15.2, V15.3 | Open, fix-now |
| T483-03 | RunSecrets on the runner | I | The dev password and the 7 stack parameters live up to 10 minutes longer. | Low (throwaway per-run values) | Unchanged G4-123-03: values from `secrets`, masked on the first output line, only in explicit child environments, a localhost-only stack, an ephemeral VM; needles withhold matching lines and artifacts. A longer life adds no new path out. | V13.3, V13.4 | Accepted |
| T483-04 | `github.token` (Ostium feed credential) | I, E | The job token stays valid until the job ends, so up to 10 minutes longer on a slow run. | Low | Scope unchanged: `contents: read`, `packages: read`. The credential is in the Restore step's `env` only (G3 M-5 of #164). The harness's `base_env()` strips `GITHUB_*`, `ACTIONS_*` and every `*TOKEN*`, `*SECRET*` and `*PASSWORD*` name from Playwright's environment. Checkout uses `persist-credentials: false`. M-3 keeps all of these. | V13.3, V8.2 | Accepted |
| T483-05 | Runner minutes, public repository | D | A fork PR or a hung suite holds a runner for up to 40 minutes instead of 30. | Low | Each run is bounded by both limits. `concurrency` cancels a superseded PR run (`ci.yml` lines 36 to 38). Fork PRs get a read-only token and no artifact upload (fork guard). Standard GitHub-hosted runners carry no billed minutes for a public repository. The extra 10 minutes are used only by runs that pass 20 minutes of Playwright; a normal run (about 18.3 min of tests) ends as before. Each avoided re-run of a run stopped at 20 minutes saves a full job. Usage figures stay outside the repository (O-052). | V15.1, V15.2 | Accepted |
| T483-06 | Upload step | I | A change to the upload condition (for example `always()` or `!cancelled()`) to "keep evidence" after a job-limit cancel would upload a directory the scan never finished (T123-07). | Medium if done; not planned | M-3: the upload step is unchanged (`failure()` plus the fork guard), and the existing `test_exactly_two_uploads_from_the_staging_directories_and_never_for_forks` stays as it is. | V13.4, V14.2 | Open, fix-now |

No High threat. No High or Medium flaw in unchanged code was found in the parts this delta reads.

## MUSTs (G4 implements, G6 checks)

- **M-1 (T483-01).** `PLAYWRIGHT_TIMEOUT = 1800` exactly, and a test in `.claude/tests/test_ci_fullstack.py` pins it. Read it from the loaded harness (`load().PLAYWRIGHT_TIMEOUT == 1800`). Today no test pins it, so the issue's "the tests that pin both values pass" needs this new pin. `JOBS["e2e"]` is 40; `apphost-tests` and `zap` stay at 25.
- **M-2 (T483-01).** A test that ties the two values together. It reads the `e2e` job's `timeout-minutes` from `ci.yml` (through `job_lines("e2e")`) and the constant from the harness, and asserts `minutes * 60 - PLAYWRIGHT_TIMEOUT >= 600`. That keeps today's 10-minute margin for setup, readiness and the harness's own cleanup, scan and upload. Use `>=`, not a fixed difference, so a later raise of the job limit alone still passes.
- **M-3 (T483-02, T483-04, T483-06).** Only the two values change in `.github/`. `run_bounded`, `_run_bounded`, `Stack.stop`, `run_with_stack`, `cmd_e2e` (apart from the constant it reads) and `scan_and_stage` stay byte-identical. So do the `e2e` job's `if`, `needs`, `permissions`, every step, every `env`, every action pin and the upload condition, plus the workflow's triggers and `concurrency`. Playwright stays under `run_bounded`: no `--global-timeout` or `--timeout` argument in place of the harness kill, and no retry loop around it. G6 checks this with `git diff origin/main...HEAD` on the three files.

## SHOULDs

- **S-1.** In the G4 evidence, record from one of the slow runs of 2026-12-31 the harness lines `step=ready elapsed=…` and `step=playwright exit=124 elapsed=…`, and whether `containers still running after stop:` was printed. That shows the 600 s margin covered setup and cleanup on a slow runner, so the job limit was not the one that fired. (Times are not usage figures; no minutes totals.)
- **S-2.** Before G4, confirm that the Playwright config in `src/Decisya.Web` has no `globalTimeout` below 1800 s. If it has one, Playwright stops the suite first and the raise does nothing. This is functional, not a security finding.
- **S-3 (backlog, only if it recurs).** If 1800 s is reached again, record it in the Phase 1 backlog (#243). The next step is to shorten the suite (workers, or a Firefox/Chromium split), not a third raise. A split into matrix jobs repeats setup for each job, so state its runner-minutes cost when it is proposed.

## Verdict

PASS-WITH-NOTES. The change keeps both bounds hard and keeps their order (harness first, with the same 600 s margin). It does not change which values exist on the runner, who can reach them, or what is uploaded. It only lengthens by 10 minutes, on slow runs, the life of per-run throwaway values and of a read-only job token on an ephemeral VM. M-1 to M-3 are fix-now for G4, and G6 checks them. S-3 is backlog.
