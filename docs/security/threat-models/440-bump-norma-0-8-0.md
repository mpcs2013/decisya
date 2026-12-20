<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #440 -->

# Threat delta: bump Norma 0.7.0 to 0.8.0 (issue #440)

Scope (manifest, Marco's G0 decisions):
- install Norma 0.8.0 with the same four packs (`dotnet`, `intake`, `npm`, `status`), in Marco's terminal with no Claude session open, as in #432;
- no new pack (`planning` and `python` are not adopted);
- G4 required for the install's evidence;
- no key change.

No product code, module, contract, endpoint or tenant data flow changes. As in the #322 and #432 deltas, ASVS 5.0 ids apply by analogy to developer tooling:
- V15.2: supply chain (the release, its checker and its trust inputs);
- V15.3: defensive coding, fail closed;
- V8.2: authorization design (agent lanes, grants, who writes the gate records);
- V16.3: integrity of security records (gate artifacts, notice lines, the delivery report, rollback).

## Inputs

All inputs were read as data:
- the manifest `docs/ai/pipeline/440.md`; the #432 delta and review as precedent;
- the verified release documents: CHANGELOG section 0.8.0, `docs/runbooks/bump-a-consumer.md` ("Steps", "The order on each path", "Rollback");
- the extracted bundle, read only and never run: `core/.claude/...` and `packs/<pack>/.claude/...`;
- `temp/norma-0-8-0/bundle-diff.txt`;
- Decisya's `core.lock.json`, `project.json`, `settings.json`, `boundaries.json`, `.gitignore`, `.pre-commit-config.yaml`, the addenda, `docs/ai/README.md`, the G5 rows of every manifest, and the `.claude/tests` suites named below.

Facts taken from the manifest and not re-checked here:
- the status record (schema 2, issued 2026-12-20, `64d025a8…b1f`);
- the checker (`main`'s own 0.7.0 `lock.py`, `6b57c1b5…294c`, not retired);
- `notice: ok` on snapshot `58dfca6`, same signer, six `file:` lines; the bundle is `8f74980f…0ada`, 1,177,600 bytes.

This agent made no shell call (the caller's tool rule), so `origin/main`, the clean tree and the dependency audit are as the caller stated them. No audit output was given; this bump changes no package, lock file or workflow, so the audit has no delta here (N/A).

## What changes, as it bears on Decisya

I compared each file below between the bundle and the installed copy.

**Settings floor: unchanged.** `base-settings.json` keeps the same 35 `deny` entries in the same order, the same two hooks with the same matchers and timeouts, and the same interpreters. It adds only `optional_hooks` (naming `shell_writes.py`) and one sentence in `$comment`. Nothing is narrowed or widened.

**Grants: one removed, none added.**
- `packs/dotnet.json` drops the `security-reviewer` entry (`dotnet list package --vulnerable` and its `--include-transitive` form). Every other key is byte-identical: the test-engineer and tech-writer grants, `allowed_options`, `lint_patterns`, the pre-push steps and the key specs.
- `_claudecfg.py`: `GRANT_PROGRAMS`, `EXACT_GRANTS`, `UV_RUN_*`, `REVIEWED_OPTIONS` and `REVIEWED_VERBS` are identical. New: the loader keys `lint_invisible_suffixes`, `gates.package_manifest_paths` and `docs_set` (all optional, all only refuse or add checks), a refusal of a `lint_invisible_paths` entry in a `.local.` or capture folder, the docs-set root rules, `secret_file_name`, and a faster `invisible_at` with the same answer.
- Decisya's `project.json` uses none of the new keys and has no `lint_invisible_paths`, so the new loader accepts it unchanged.
- The `npm` pack is unchanged: the security-reviewer keeps its four `npm audit` grants.

**Agents.** The `tools:` lines of the security-reviewer, tech-writer and test-engineer are identical. The bodies add: a narrower brief rule is the agent's own to keep; the security-reviewer records audit output from its prompt and never runs the dotnet pack's audit; "not even a placeholder `echo`"; and G5 writes `docs/traceability/<slug>.md` and never edits the G1 requirements file. Nothing is relaxed.

**`issue` skill.**
- G5's artifact moves to `docs/traceability/<slug>.md`.
- G4 and G5 prompts carry `git status --porcelain`.
- A tool rule in a prompt never narrows what an agent can run.
- At G3 and G6 the orchestrator runs the dotnet audit from its own shell, with `LOCKED_RESTORE=true` (Decisya's `locked_restore.env_name`), `MSBUILDDISABLENODEREUSE=1` and `--disable-build-servers`, and gives the output to the reviewer.
- Each change is stricter or moves work to the main session.

**`_hooklib.py`.**
- New: `tracked_paths`, a read-only git index reader used by `roster.py` and `shell_writes.py`. It runs no subprocess and returns None on any doubt.
- `CORE_SCRIPTS` gains `docs_check`, so a tools line could name `python .claude/scripts/docs_check.py` exactly. No Decisya agent's tools line does.
- Every other definition sits at the same offset, shifted by the 91 inserted lines; I did not compare them byte by byte (R-1).

**`shell_writes.py` (new, inactive).**
- It only asks, and never denies, before the main session writes a file in the git index through a redirection, `tee`, an in-place editor or a PowerShell write cmdlet. It ignores subagents.
- It runs only when `settings.json` registers it. Decisya's `settings.json` does not, and `floors.py` never requires it.
- If it were registered, `floors.py` would judge the registration as strictly as a core hook's. `test_settings_adoption.py` pins `PreToolUse` to exactly the two core hooks, so a registration would also need that test changed. Registering it is the owner's decision (S-1).

**`docs_check.py` (new)** and lint check 22 act only when the owner starts `/solution-overview docs`. The default root `.local.docs/handbook` is git-ignored by `/.local.*/`. The secret guard does not block it (the entry `.local.ops` blocks `.local.o…` only), and it overlaps no gate owner's lane.

**`lint.py`.**
- `BANNED` is unchanged. Check 21 still reads every `.md`, `.json`, `.py`, `.cs` and `.csproj` under `.claude/` and `CLAUDE.md`. Only the `lint_invisible_paths` part now reads git-tracked files alone, and Decisya lists none.
- New warning: a core agent's lane beyond its default. `CORE_WRITE_DEFAULTS` holds only the architect, product-owner and tech-writer, and their Decisya lanes stay inside their defaults, so Decisya gets no warning.
- Grep found no invisible character and none of `test_decisya_lint.py`'s three banned texts anywhere in the bundle.

**`gates.py`.**
- `CORE_REVIEW_REQUIRED`, `TRUST_FILES`, the `REVIEW_REQUIRED_PATHS` build and `GATE_OWNER` are byte-identical, so `ReviewRequiredTests` holds.
- New: `package_manifest_paths` (unused here). A verdict line may sit anywhere on its own line, because older manifests still name the requirements file for G5.
- **`artifact_path_problem` still checks every G5 artifact against the test-engineer's lane in `boundaries.json`.** `check_gate` and `status.py report` (lines 780-793) call it. See T-06.

**`prepush.py`.** Pack steps now start `dotnet` through `trusted_program`: on Windows only `dotnet.exe`, only from a drive-rooted PATH entry outside every checkout. A missing program fails the step with its reason (fails closed, T-10).

**`literals.py`.**
- New rule: an IPv4 address at a sentence's end, and a four-part dotted number followed by a full stop, are now findings. Output is now written as UTF-8.
- In Decisya only `status.py` loads it, for free-text delivery fields (`end --missing`, `phase-exit --scope-change`/`--lesson`, and `report`, which re-reads stored records).
- Lint, the pre-commit hooks and the deploy-guards address scan (`deploy/tests/test_no_home_addresses.py`, Decisya's own) do not call it. **So the new rule cannot newly fail lint, pre-commit or deploy-guards on existing docs.** It can only stop a status record or the Phase 1 report (T-11, S-3).

**`floors.py`.** Base deny and core hook checks are unchanged. Optional hooks are judged only if registered, and other project hooks under `.claude/hooks/` stay refused.

**`lock.py`.** Only the usage text and the entry block change (UTF-8 output). The definitions keep their offsets (+1 line), and the bytecode rule is unchanged. The installed 0.7.0 `lock.py write` installs 0.8.0 (CHANGELOG).

**No key change.**
- The bundle has no signer file.
- `core.lock.json`'s signer `SHA256:FN0F…noCo` is the notice's signer.
- `project.json` `lock` holds only `signers_file`, and `usage.project_id` is `GL-0001`.
- `.github/allowed-signers/` needs no edit.

**Not read line by line** (R-1): `bootstrap.py`, `capture.py`, `commitlint.py`, `intake.py`, `labels.py`, `prereqs.py`, `roster.py`, the unchanged-offset part of `_hooklib.py`, `lock.py` beyond the points above, and the changed `solution-overview` and `traceability` skill texts.

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Independent source (Marco)"]
    SR["status record 2026-12-20<br/>(schema 2)"]
  end
  subgraph TB2["Exchange release folder (untrusted until notice: ok)"]
    N["NOTICE.md + .sig"]
    B["norma-v0.8.0.tar, documents"]
  end
  subgraph TB3["GitHub: origin/main = snapshot 58dfca6"]
    S["lock.py 0.7.0, signers files,<br/>project.json lock"]
  end
  subgraph TB4["Marco's terminal (no Claude session)"]
    C["python -I snapshot lock.py notice<br/>(done: notice: ok)"]
    W["installed 0.7.0 lock.py write<br/>--packs dotnet,intake,npm,status"]
  end
  subgraph TB5["Working tree / PR head"]
    CORE[".claude core 0.8.0<br/>(hooks, _claudecfg, gates, lint, packs)"]
    OWN["Decisya layer: boundaries lane,<br/>addendum line, one guardrail case"]
  end
  subgraph TB6["Sessions and gate records"]
    H["hooks: agent_boundaries, secret_guard<br/>(shell_writes present, not registered)"]
    G["gates.py / status.py<br/>G5 artifact must be in the lane"]
  end
  SR --> C
  N --> C
  S --> C
  B -->|"hash = file: line"| W --> CORE
  CORE --> H
  OWN --> H
  OWN --> G
  CORE --> G
  CORE -->|"lint, floors, verify, suites"| CI["CI claude-config + pre-push"]
  OWN --> CI
  CI --> PR["PR -> G6 -> Marco merges"]
```

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T-01 | Bundle and notice (TB2 to TB4) | S, T | A bundle other than the checked one is installed, or `main` moves before the install | Low | `notice: ok`, same signer; hash only from the `file:` line; re-hash right before step 5; re-check if `origin/main` moved. M-1 | V15.2 | Open (G4) |
| T-02 | Install (TB4) | T | A Claude session open on the clone, stale bytecode, changed `--packs`, a `project.json` edit, or a suite run without `-B` after the install. Then `verify` fails, or stale code runs in place of the reviewed code | Medium (inherent) | ACTION line 1 (delete every `__pycache__`); `-B` until merged; `verify` last. M-1, M-4 | V15.2, V15.3 | Open (G4) |
| T-03 | Hook decisions (TB6) | E | A changed loader, hook library or pack lets an agent run or write something it could not before | Low | Deny floor, grant tables and tools lines unchanged; the only pack change removes a grant; `docs_check` in `CORE_SCRIPTS` is reachable only through a tools line naming it, and none does; the guardrail suites must pass with only M-3 (c) changed. M-4 | V8.2 | Mitigated (confirm at G4) |
| T-04 | Decisya's pinned allow case vs the removed grant | D | `test_guardrail_cases.py:175` expects the security-reviewer's `dotnet list package --vulnerable --include-transitive` to be allowed; under 0.8.0 the hook denies it, so the suite fails locally, at pre-push and in CI. A careless fix deletes the case or re-grants the audit in `boundaries.json` `tools` | Low (fails closed) | Record the stricter decision: flip the case to `deny` with a comment, keep it. No `tools` grant. M-3 (c) | V8.2, V15.3 | Open (fix-now) |
| T-05 | Addendum vs the removed grant | E, D | `security-reviewer.md:15` names the two audit commands. The core agent text says "the commands come from the project's stack pack or addendum", so the reviewer can read the line as an order to run them. The call is denied and the run freezes, or the reviewer records no audit | Low | Reword line 15 into a pass criterion over the orchestrator's output, keeping the phrase `test_decisya_addenda.py` pins. M-3 (b) | V15.2 | Open (fix-now) |
| T-06 | G5 artifacts vs the test-engineer lane (TB6) | T, D, R | (1) Without `docs/traceability/**`, the next G5 write is denied and its manifest fails `gates.py` (INVALID PATH). (2) If `docs/requirements/**` is removed, `artifact_path_problem` fails G5 for every manifest that records it there: 11 Phase 1 issues (230, 231, 338, 341, 342, 393, 394, 401, 402, 413, 417) and the Phase 0 ones. `status.py report` calls `check_gate` (lines 780-793), so the Phase 1 delivery report breaks too | Medium (if the lane is removed) | Add `docs/traceability/**`; keep `docs/requirements/**`. M-3 (a); G4 proves it with `gates.py 417` and `gates.py 440`. M-4 | V8.2, V16.3 | Open (fix-now) |
| T-07 | Kept `docs/requirements/**` lane | T | The test-engineer keeps write access to G1 requirements files, which it no longer needs for new work | Low | The 0.8.0 test-engineer text forbids editing the requirements file; the lane hook freezes on any other path; G6 reads every changed file. Revisit at the Phase 1 exit (S-2) | V8.2 | Residual (backlog #243) |
| T-08 | Trust files (TB3, TB5) | T, E | A key change enters the bump (a signers or notice-signers file, a `lock` key or `usage.project_id`) | Medium (if it happened) | Prove it absent; G7's key-change check finds none. M-2 | V8.2, V15.2 | Open (G4, G6) |
| T-09 | `shell_writes.py` on disk, not registered | T | A later unreviewed registration with a weakened form | Low | `floors.py` judges any registration strictly; `settings.json` is review-required; `test_settings_adoption.py` pins the two core hooks exactly. S-1 | V15.3 | Mitigated |
| T-10 | `prepush.py` trusted lookup | D | `dotnet.exe` not found on a drive-rooted PATH entry outside the clone, so the pre-push build step fails | Info (fails closed) | Marco's push runs the hook as git does (M-4 (4)); a failure is reported, never `--no-verify` | V15.3 | Noted |
| T-11 | `literals.py` new rule vs `status.py` | D | A stored status record or a later `--missing`/`--lesson` text with a four-part dotted number before a full stop now stops `end`, `phase-exit` or the Phase 1 report | Info (fails closed) | S-3; never edit `literals.py` or bypass the check | V16.3 | Noted |
| T-12 | Rollback | T, R | A later `git revert` returns to a release the owner has withdrawn | Low | The Rollback line in the PR body. M-5 | V15.2, V16.3 | Open (G7) |
| T-13 | Partial review (R-1) | R | A flaw in a changed file not read line by line | Low | Norma's release review; Decisya's suites; G6 diff review of the installed files against the bundle | V15.2 | Residual |

There is no High. T-02, T-06 and T-08 are the Mediums. The procedure below closes each one, and each fails closed if skipped: `verify` refuses bytecode or a changed file, `gates.py` refuses a G5 artifact outside the lane, and G7 refuses a key change without evidence.

## Rulings on the manifest's open items

**(a) Test-engineer lane:**
- **Add `docs/traceability/**`.**
- **Keep `docs/requirements/**`.**

The CHANGELOG says the entry "can be removed" and that "manifests already recorded stay valid as written". In 0.8.0 both are true only while the lane keeps covering the old G5 paths, because `gates.py` `artifact_path_problem` checks each recorded G5 artifact against the test-engineer's current lane. Removing it would invalidate G5 on every manifest listed in T-06 and break the Phase 1 report. The residual (T-07) is Low and goes to the Phase 1 exit review (S-2).

**(b) `.claude/addenda/security-reviewer.md:15`: reword it, fix-now.** It is a pass criterion, but it names the commands where the core agent text looks for "the commands" to run. Replace the whole line with exactly:

```
- Dependencies: no High or Critical in the dependency audit output the orchestrator runs and gives you at G3 and G6 (`dotnet list package --vulnerable --include-transitive` or `npm audit`, the npm form from `src/Decisya.Web`); you never run either. Without that output in your prompt, report it missing.
```

- It keeps the text `test_decisya_addenda.py:22` pins (``dotnet list package --vulnerable --include-transitive` or `npm audit` ``), so that test needs no edit.
- It holds none of the words `test_no_addendum_drops_a_core_check` rejects.
- It keeps the High/Critical criterion and adds the "report it missing" rule the core text has. Nothing is weakened.

## MUSTs (all fix-now, G4 unless named)

**M-1: install from the checked bundle, in Marco's terminal, in the runbook's order.**

Before step 5:
- No Claude Code session is open on this clone, under either Windows account.
- The tree is clean apart from this PR's own files, M-3's three edits included.
- Run `git fetch origin`; `origin/main` is still `58dfca6`. If it moved, check the notice again on the new tip with the newest status record.
- Delete every `__pycache__` folder and `.pyc` file under `.claude/` (ACTION line 1).
- Re-hash the bundle: SHA-256 `8f74980f53ae3f2b7fb3f9f118bbda28672fb1521626ff8e2f7eefd1e5410ada`, 1,177,600 bytes, kept outside the repository.
- Make no `project.json` edit. No ACTION line needs one; `lint_invisible_paths` is absent.

Then run `python -B .claude/scripts/lock.py write --bundle <bundle> --tag v0.8.0 --packs dotnet,intake,npm,status`. It must print `lock: ok (norma 0.8.0, packs: dotnet, intake, npm, status, …)`. I expect 64 files (the 53 locked now plus the 11 new core files). If the count differs, compare it with the bundle's `core.manifest` before going on.

Evidence in the G4 record:
- `git diff --name-only origin/main...HEAD` lists exactly:
  - the 23 changed and 11 new files of `bundle-diff.txt`, `core.lock.json` and `core.manifest`;
  - M-3's three files and `docs/ai/README.md`;
  - the manifest and the G3/G6 files (and the test-engineer addendum, if S-2's line is taken).
- No other `.claude/` path: no `settings.json`, `project.json`, other addendum, own agent, `planning`/`python` pack file or workflow.
- `core.lock.json` names `0.8.0`/`v0.8.0`, signer `SHA256:FN0FhN2iaOAzUvB2d6zWXoORMikapGpRS1wXUt9noCo`, and exactly the four packs.
- The installed `core.manifest` equals the bundle's line for line.

**M-2: no key change, proven.**
- `git diff origin/main...HEAD -- .github/allowed-signers .claude/project.json` is empty (the branch form, as G6-432-01 asked).
- `project.json` `lock` holds only `signers_file`, and `usage.project_id` stays `GL-0001`.
- `NormaSignerTests` passes unchanged.
- `python .claude/scripts/gates.py 440` reports no G7 key-change problem.
- Any change here makes this a key change, and G6 gives BLOCK until the owner's `key-change-check` evidence is in the PR.

**M-3: the three Decisya files the bump requires, at runbook step 3, made by the main session (`.claude/**` is in every agent's shared deny), each change minimal.**
- (a) `.claude/boundaries.json`, test-engineer lane: add `"docs/traceability/**"` after `"docs/requirements/**"` and keep both (ruling (a)). Change no other lane, deny entry, Docker list or route.
- (b) `.claude/addenda/security-reviewer.md` line 15: the exact text under ruling (b). Change nothing else in that file.
- (c) `.claude/tests/test_guardrail_cases.py:175`: change `"allow"` to `"deny"`, with a comment saying the case was allowed and that since Norma 0.8.0 the orchestrator runs the audit, so the dotnet pack grants it no more.
  - Delete no case, and keep line 117's deny case.
  - Add no `tools` grant to `boundaries.json`.
  - This is the only test edit. Any other red guardrail case means the core no longer holds a Decisya floor: stop and report it, never edit or skip it (ADR-0023).

Between step 3 and step 5 these edits run against the 0.7.0 hooks, so (c) is red until the install. Run no suite until step 5.

**M-4: the checks after the install, with the installed 0.8.0 scripts, in this order.**
1. `python -B .claude/scripts/roster.py`, then `python -B .claude/scripts/lint.py`, `floors.py`, `prereqs.py interpreter` and `roster.py --check`.
   - `lint.py` and `floors.py` report no problem. Report every lint warning; I expect none.
   - The roster diff is limited to what the CHANGELOG names: the security-reviewer row loses its two `dotnet list package` items, the `solution-overview` description changes, and the test-engineer lane gains `docs/traceability/**`.
2. Every `.claude/tests` suite in full, bounded, from Git Bash after the `which bash` preflight, with `python -B` and a clean `TEMP`/`TMP`/`TMPDIR`.
   - `test_guardrail_carryover.py`, `test_settings_adoption.py`, `test_decisya_addenda.py`, `test_decisya_lint.py`, `test_commitlint.py`, `test_manifest_tiers.py`, `test_capture_canary.py` and `test_local_only_paths.py` pass unchanged.
   - `test_guardrail_cases.py` passes with only M-3 (c).
3. `deploy/tests`, then the .NET unit suite (PowerShell, `C:\`, `LOCKED_RESTORE=true`, build first, then `test --no-build`).
4. The pre-push hook once, as a git hook runs it, or Marco's real push recorded as that run (G6-432-02). Its build step now finds `dotnet.exe` by the trusted lookup. A "not found" fails the push: report it, never `--no-verify`.
5. Delete any bytecode the runs wrote under `.claude/`, then `python .claude/scripts/lock.py verify`. It must print `lock: ok (norma 0.8.0, …)` with no bytecode or file problem.
6. `git fetch origin`, then `python .claude/scripts/gates.py 440` and `python .claude/scripts/gates.py 417`. The second must still pass G5 with its `docs/requirements/` artifact, which proves ruling (a). Then read `git diff`.

The new `literals.py` rule needs no G4 step: lint, pre-commit and deploy-guards do not run it (S-3). If anything else fails, report the exact error and stop.

**M-5 (G7): the PR body records the check, the actions and the rollback.**
- The `notice:` and `snapshot:` lines from `notice-check.txt`, the bundle hash and the checker used.
- One row per CHANGELOG 0.8.0 ACTION and pack line, each with what was done:
  - `__pycache__` deleted;
  - `lint_invisible_paths`: N/A;
  - roster rendered in the install commit;
  - `docs/traceability/**` added, `docs/requirements/**` kept with its reason;
  - the addendum reworded;
  - the dotnet audit now run by the orchestrator.
- The one test edit, with its reason.
- The no-key-change statement in branch form, and the reason the PR has no "Key-change evidence" section.
- Rollback:
  - Before a `git revert`, get the newest status record from Marco, and stop if `withdrawn_releases` lists 0.7.0 or its tag object.
  - Revert, then add the `downgrade` marker to `core.lock.json`.
  - 0.7.0's `lock.py` reads schema 2 records, so the next check needs no fixed checker.
- Suite evidence: command, result and commit, on a clean tree.

## SHOULDs

- **S-1 (owner's decision; my recommendation: not in this bump, backlog #243):** whether Decisya registers `shell_writes.py`.
  - Registering it changes the review-required `settings.json` and the pinned `test_settings_adoption.py`, so it is its own issue with G3 and G6.
  - It asks and never denies, and only in the main session. In auto mode an ask goes to the automated check, so it adds little over the Edit/Write habit.
  - It fixes no High or Medium, so the Phase 1 tooling freeze does not admit it now.
  - Risk of not registering: a shell redirect into a tracked file stays unprompted, as today. `git diff` before every commit stays the control.
- **S-2 (Low, backlog #243):**
  - Consider adding one line to `.claude/addenda/test-engineer.md`: the lane keeps `docs/requirements/**` only because manifests before 0.8.0 record G5 there, and the test-engineer never edits a requirements file.
  - At the Phase 1 exit, review whether the lane can narrow once no open report reads those manifests.
  - Report to Norma (`temp/norma-findings/pending.md`): the CHANGELOG's "can be removed" conflicts with `gates.py` checking older G5 artifacts against the current lane.
- **S-3 (Info):** the new IPv4 and version rule reaches only `status.py`.
  - Before the Phase 1 exit, describe versions and addresses in status text without a four-part dotted number before a full stop.
  - If `report` stops on an `ipv4` literal in a stored record, re-record that issue's end with `status.py end <n> --missing … --replace` in reworded text.
  - Never edit `literals.py`, never skip the check.
- **S-4 (Info, orchestrator):** from this bump on, follow the `issue` skill's audit rule at G3 and G6.
  - Run `dotnet list package --vulnerable --include-transitive --no-restore` after a locked restore, from PowerShell at `C:\` with `LOCKED_RESTORE=true` and `MSBUILDDISABLENODEREUSE=1`.
  - Run `npm audit` from `src/Decisya.Web`.
  - Give the reviewer both outputs and the restore and changed-files lines. For this PR, G6 records the audit as N/A unless the diff gains a package, lock or workflow file.

## Checks at G4, in the runbook's order

1. "Every later bump": done (manifest). Re-check only if `origin/main` moved (M-1).
2. Step 2: re-hash the bundle (M-1).
3. Step 3: M-3 (a), (b) and (c); no `.gitignore`, `settings.json`, CI or `project.json` change; bytecode deleted in Marco's terminal.
4. Step 4: no `project.json` edit.
5. Step 5: `lock.py write` in Marco's terminal (M-1).
6. Steps 6 and 7: M-4.
7. Step 8: `git add -A`, `roster.py`, `git add -A`, `lint.py`, then commit, with the roster page in the install commit. The PR body carries M-5.
8. G6 confirms M-1's file list, M-2 and M-3 from the diff.
