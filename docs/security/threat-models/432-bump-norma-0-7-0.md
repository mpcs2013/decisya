<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #432 -->

# Threat delta: bump Norma 0.5.0 to 0.7.0 (issue #432)

Scope (manifest, Marco's G0 decisions):
- install Norma 0.7.0 with the same four packs (`dotnet`, `intake`, `npm`, `status`), in Marco's terminal with no Claude session open, as in #322;
- no new pack (`planning` and `python` are not adopted);
- no key change.

No product code, module, contract, endpoint or tenant data flow changes. As in the #261, #279, #281 and #322 deltas, ASVS 5.0 ids apply by analogy to developer tooling:
- V15.2: supply chain (the release, its checker and its trust inputs);
- V15.3: defensive coding, fail closed;
- V8.2: authorization design (agent lanes, grants, who writes the trust files);
- V13.4: unintended information leakage (what the capture reads);
- V16.3: integrity of security records (notice lines, rollback record).

## Inputs

All inputs were read as data:
- the manifest `docs/ai/pipeline/432.md`, and the #322 delta as precedent;
- the verified release documents: the CHANGELOG entries 0.6.0 and 0.7.0, and `docs/runbooks/bump-a-consumer.md` ("Steps", "The order on each path", "Rollback");
- the extracted bundle, read only and never run: `core/.claude/...` and `packs/<pack>/.claude/...`;
- `temp/norma-0-7-0/bundle-diff.txt`, `notice-check.txt` and `status-record-2026-12-05.json`;
- Decisya's `core.lock.json`, `project.json`, `.github/workflows/ci.yml` (the claude-config job), the 9 addenda and the `.claude/tests` suites that touch the changed scripts.

Facts taken from the manifest and not re-checked here:
- the status record's SHA-256;
- the snapshot `lock.py` (`ed207a71…4441`, the installed 0.5.0 copy, not retired);
- `notice: ok` on snapshot `a1ab29d`, with six `file:` lines; the bundle is `dc830075…f124f39`, 1,054,720 bytes.

This agent made no shell call (the caller's tool rule), so the clean tree and `origin/main` are as the caller stated them.

## What changes, as it bears on Decisya

I compared the files below between the bundle and the installed copies. Each item says what changes.

**Hooks: no decision changes.**
- `agent_boundaries.py`: only the deny message changes. It gains extra text for an `allowlist.escape` deny (write forward slashes) and for an `option solution` deny (full suites are the main session's).
- `secret_guard.py`: only `blocked_reason()`'s text changes. It now says that a blocked name counts anywhere, a search pattern included.
- Unchanged: `CORE_PATTERNS`, `patterns_for`, `root_search` and the reference-folder logic.
- `_hooklib.py`, `base-settings.json`, every `packs/*.json`, `floors.py`, `prepush.py`, `bootstrap.py`, `labels.py` and `literals.py` are byte-identical.
- So 0.7.0 adds no allowed form, narrows no deny and changes no settings floor.
- No Decisya test pins the changed message text.

**`_claudecfg.py`, which the hooks load to read `project.json` and the grant rules.**
- Identical: `GRANT_PROGRAMS`, `EXACT_GRANTS`, `UV_RUN_*`, `REVIEWED_OPTIONS` and `REVIEWED_VERBS`.
- New: `invisible_at` (the check-21 rule), `worktree_roots`, and a `trusted_program` that refuses when it cannot read the checkouts.
- New: `_rel_path` refuses a segment that ends in `.`.
- All of these only refuse.
- This clone has no `.git/worktrees`. `project.json` has no dot-ending segment (manifest, 0.7.0 ACTION line).
- A refusal of `project.json` would make both hooks deny every call (secret_guard denies every session). That fails closed; T-04.

**Agents.**
- The `tools:` lines of all five changed agents are identical (architect, product-owner, security-reviewer, tech-writer, test-engineer).
- The bodies add rules: one command per call, no `cd` and no global git option, and Grep and Glob paths never set to the root.
- They name the skill files to read.
- The security-reviewer gains a key-change "Always check": no current Key-change evidence on a key change means BLOCK.
- Nothing is relaxed.

**`issue` skill.**
- G2 accepts PASS-WITH-NOTES and BLOCK; BLOCK never passes.
- G5 also maps every test a G3 MUST or SHOULD names, and every ADR "Enforced by" test.
- G7 needs Key-change evidence on a key-change branch.
- The tool rules gain the one-command rules.
- New: "On Windows (G4, G5): run no build or test command".
- New: "A `package.json` outside the root: run no npm script". The orchestrator runs `npm audit` from that folder at G3 and G6.
- Decisya's `package.json` is in `src/Decisya.Web`, so this applies (S-1).
- Every change adds a rule. No addendum contradicts them. The addenda only describe lanes and commands, and the stricter core text wins (`rules/core.md`).

**`rules/core.md`.** The only change is that the commit-message limit covers every line. `commitlint.py` already enforced body and footer lines at 100; only its docstring changes. The goldens (`body-101`, `footer-101`, `body-url-120` = 1) and the #322 trusted-git test still fit.

**`gates.py`.**
- `CORE_REVIEW_REQUIRED` and the `REVIEW_REQUIRED_PATHS` build are byte-identical, so `ReviewRequiredTests` holds.
- New: the G7 key-change check (`is_key_change`, `g7_key_change_problem`). It compares the `project.json` `lock` keys, `usage.project_id` and the trust files against the merge base.
- `core.lock.json` alone is not a key change.
- It fails closed when origin cannot be fetched (outside CI) or the merge base cannot be read.
- CI's claude-config job checks out with `fetch-depth: 0`.
- Every git run now uses `GIT_TERMINAL_PROMPT=0` and `GCM_INTERACTIVE=never`, with a 120 s limit.
- `TIER_LINE` and `TIER_LIKE` are untouched (`test_manifest_tiers.py`).

**`lint.py`.**
- New check 21 reads every `.md`, `.json`, `.py`, `.cs` and `.csproj` under `.claude/` (tests and fixtures included) and `CLAUDE.md`. It fails on any Cf, Cc, Co, Zl or Zp character, a variation selector, a tag character or an invisible letter. A BOM is allowed only at the start of a file.
- **Decisya's `.claude/tests/test_ci_fullstack.py:417` holds a raw U+FEFF inside a string literal** (`write_text("<U+FEFF>" + text, ...)`). Check 21 fails on it, locally and in CI's claude-config job (T-05, M-3).
- The only other hit is the installed `roster.py:65`. The bump replaces it with a copy that has none.
- New warnings: a `prereqs` key naming no skill (Decisya's `prereqs` is `{}`) and own-agent rule warnings.
- The bundle holds none of `test_decisya_lint.py`'s three banned texts.

**`capture.py`.**
- It reads less than before. It lists only folder names under `~/.claude/projects`, and opens only this repository's candidate folders.
- It opens a folder only when every session's first top-level `cwd` is this repository's.
- From another path's file it decodes only the top-level key names and that `cwd`.
- `finish` refuses a number with no start record.
- `test_capture_canary.py` writes a start first and keeps checking that only counts are written.

**`lock.py`** (`6b57c1b5…`, read for `verify`'s bytecode rule only):
- `verify` fails on any `.pyc` or `__pycache__` in a core folder.
- **`.claude/scripts/__pycache__/` holds `commitlint`, `gates` and `prepush` `.pyc` files now.** Decisya's own tests write them when they import core modules without `-B` (T-02).
- The install itself is done by the installed 0.5.0 `lock.py write`. The CHANGELOG says the locked `lock.py` of 0.1.0 to 0.6.0 installs 0.7.0.

**No key change.**
- The bundle carries no signer file.
- `core.lock.json`'s signer stays `SHA256:FN0F…noCo`; the notice is signed by the same key as 0.5.0.
- `project.json` `lock` is still only `signers_file`, with no `revoked_file`, `notice_signers_file`, `repository_url` or `key_change_serial`.
- `.github/allowed-signers/` needs no edit.

**Not read line by line** (residual R-1): `lock.py` beyond `verify`'s bytecode rule, `prereqs.py`, `roster.py`, `status.py`, `intake.py` and the changed skill texts. For `lock.py` and the checker, the 0.6.0 entry records a human specialist review (PASS).

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph TB1["Independent source (Marco)"]
    SR["status record 2026-12-05<br/>(schema 1, SHA-256 given separately)"]
  end
  subgraph TB2["Exchange release folder (untrusted until notice: ok)"]
    N["NOTICE.md + .sig"]
    B["norma-v0.7.0.tar, documents"]
  end
  subgraph TB3["GitHub: origin/main = snapshot a1ab29d"]
    S["lock.py 0.5.0, signers file,<br/>project.json lock"]
  end
  subgraph TB4["Marco's terminal (no Claude session)"]
    C["python -I snapshot lock.py notice<br/>(done: notice: ok)"]
    W["installed 0.5.0 lock.py write<br/>--packs dotnet,intake,npm,status"]
  end
  subgraph TB5["Working tree / PR head"]
    CORE[".claude core 0.7.0<br/>(hooks, _claudecfg, gates, lint, lock)"]
    OWN["Decisya layer: settings, boundaries,<br/>project.json, addenda, own tests"]
  end
  subgraph TB6["Next Claude session"]
    H["hooks load _claudecfg + project.json"]
  end
  SR --> C
  N --> C
  S --> C
  B -->|"hash = file: line"| W --> CORE
  CORE --> H
  OWN --> H
  CORE -->|"lint 21, verify, gates"| CI["CI claude-config + pre-push"]
  OWN --> CI
  CI --> PR["PR -> G6 -> Marco merges"]
```

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T-01 | Bundle and notice (TB2 to TB4) | S, T | A bundle other than the checked one is installed, or `main` moves before the install, so the check no longer matches a fresh snapshot | Low | `notice: ok` with the same signer; hash taken only from the `file:` line; re-hash right before step 5; re-check if `origin/main` moved. M-1 | V15.2 | Open (G4) |
| T-02 | Install (TB4) | T | A Claude session open on the clone, stale bytecode (3 `.pyc` now in `.claude/scripts/__pycache__`), changed `--packs`, a `project.json` edit, or a suite run without `-B` after the install. `verify` then fails, or stale code runs in place of the reviewed code | Medium (inherent) | #322's procedure; delete bytecode in Marco's terminal; run Python suites with `-B` until merged; `verify` last. M-1, M-4 | V15.2, V15.3 | Open (G4) |
| T-03 | Hook decisions (TB6) | E | A changed hook or loader lets an agent run or write something it could not before | Low | Decision code, `_hooklib.py`, grant tables, settings floor and pack data are unchanged (above); the black-box guardrail suites must pass unchanged. M-4 | V8.2 | Mitigated (confirm at G4) |
| T-04 | Hooks depend on `_claudecfg.py` (TB6) | D | The new loader refuses `project.json` (dot-ending segment) or the trusted lookup refuses the checkouts, so every Bash call is denied in every session | Low (fails closed) | No dot segment, no worktrees; run `lint.py` first after the install; Marco repairs or reverts from his terminal | V15.3 | Open (G4) |
| T-05 | `lint.py` check 21 vs Decisya's own test | D | `test_ci_fullstack.py:417` (raw U+FEFF) fails lint locally and in CI. A careless fix drops the BOM case, excludes the file or adds an allowance | Low (fails closed) | Replace the raw character with the escape `"\ufeff"`, same test meaning; no other edit. M-3 | V15.3 | Open (fix-now) |
| T-06 | Trust files (TB3, TB5) | T, E | A key change enters the bump (a signers or notice-signers file, a `lock` key or `usage.project_id`), so a later notice is checked against an unreviewed key | Medium (if it happened) | Prove it absent from the diff; G7's key-change check must find none. M-2 | V8.2, V15.2 | Open (G4, G6) |
| T-07 | Rollback | T, R | A later `git revert` returns to a release the owner has withdrawn; `lock.py verify` does not read the status record | Low | The 0.6.0 Rollback rule in the PR body. M-5 | V15.2, V16.3 | Open (G7) |
| T-08 | `gates.py` git runs | D | A fetch that needs credentials now fails at once instead of prompting, so G7 and the review-required check fail outside CI | Info (fails closed) | Sign in with a plain `git fetch` first; the repository is public over https | V15.3 | Noted |
| T-09 | `capture.py` reads | I | The capture reads more of another project's session records | Info | 0.6.0 and 0.7.0 narrow what it opens and decodes; `test_capture_canary.py` | V13.4 | Mitigated |
| T-10 | Partial review (R-1) | R | A flaw in a changed file not read line by line | Low | Norma's specialist review on lock and checker code; Decisya's suites; G6 diff review | V15.2 | Residual |

There is no High. T-02 and T-06 are the Mediums. Each is closed by the procedure below and fails closed if skipped: `verify` refuses bytecode or a changed file, and G7 refuses a key change without evidence.

## MUSTs (all fix-now, G4 unless named)

**M-1: install from the checked bundle, in Marco's terminal, in the runbook's order.**

Before step 5:
- No Claude Code session is open on this clone, under either Windows account.
- The tree is clean apart from this PR's own files.
- `git fetch origin`; `origin/main` is still `a1ab29d`. If it moved, run the notice check again on the new tip, with the newest status record, before installing.
- Delete every `__pycache__` folder and `.pyc` file under `.claude/` (today: `.claude/scripts/__pycache__/` and `.claude/tests/__pycache__/`).
- Re-hash the bundle: SHA-256 `dc8300758faa358a3d981834660df1adac98ff044e6be26a6bdd3a5d07124f39`, 1,054,720 bytes, kept outside the repository.
- Make no `project.json` edit.

Then run `python .claude/scripts/lock.py write --bundle <bundle> --tag v0.7.0 --packs dotnet,intake,npm,status`. It must print `lock: ok (norma 0.7.0, …)`.

Evidence in the G4 record:
- `git diff --name-only` over `.claude/` lists exactly the 28 files of `bundle-diff.txt` plus `core.lock.json` and `core.manifest`.
- It also lists M-3's test file, and `docs/ai/README.md` if `roster.py` re-renders it.
- No other `.claude/` path changes: no hook beyond the two named, no `_hooklib.py`, `base-settings.json`, pack file, `settings.json`, `boundaries.json`, `project.json`, addendum or own agent.
- `core.lock.json` names `0.7.0`/`v0.7.0`, signer `SHA256:FN0FhN2iaOAzUvB2d6zWXoORMikapGpRS1wXUt9noCo`, and exactly the four packs.

**M-2: no key change, proven.**
- `git diff origin/main...HEAD -- .github/allowed-signers .claude/project.json` is empty.
- `project.json` `lock` holds only `signers_file`, and `usage.project_id` stays `GL-0001`.
- `NormaSignerTests` (both signer files byte-exact, no `notice_signers_file` key) passes unchanged.
- `python .claude/scripts/gates.py 432` reports no G7 key-change problem.
- Any change here makes this a key change. Then G6 gives BLOCK until the owner's `key-change-check` evidence is in the PR (0.6.0 ACTION lines).

**M-3: fix check 21 in Decisya's own file, without weakening anything.**
- In `.claude/tests/test_ci_fullstack.py` line 417, replace the raw U+FEFF in the string literal with the escape `"\ufeff"`. The test still writes a BOM-prefixed `secrets.json` fixture, as .NET does.
- Change nothing else in that file.
- Add no `lint_invisible_paths` exception and skip no check.
- After the install, `lint.py` must report no problem. Report every warning it prints. A hit in a git-ignored file under `.claude/` (lint reads those too; this delta's search did not) is fixed or reported, never committed around.

**M-4: the checks after the install, with the installed 0.7.0 scripts, in this order.**
1. `python .claude/scripts/roster.py`, then `python .claude/scripts/lint.py` (no problem), `python .claude/scripts/floors.py`, `python .claude/scripts/prereqs.py interpreter` and `python .claude/scripts/roster.py --check`.
2. Every `.claude/tests` suite in full, bounded, from Git Bash after the `which bash` preflight, with `python -B`, with a clean `TEMP`/`TMP`/`TMPDIR`.
   - These must pass unchanged: `test_guardrail_carryover.py`, `test_guardrail_cases.py`, `test_settings_adoption.py`, `test_decisya_addenda.py`, `test_decisya_lint.py`, `test_commitlint.py`, `test_manifest_tiers.py`, `test_capture_canary.py` and `test_local_only_paths.py`.
   - A red guardrail case means the core no longer holds a Decisya floor. Stop and report it; never edit or skip a guardrail test (ADR-0023). M-3's one-line escape is the only test edit.
3. `deploy/tests`, then the .NET unit suite.
4. The pre-push hook once, as a git hook runs it, with git's `libexec\git-core` first on PATH.
5. Delete any bytecode the runs wrote under `.claude/scripts/`, then `python .claude/scripts/lock.py verify`. It must print `lock: ok (norma 0.7.0, packs: dotnet, intake, npm, status, …)` with no bytecode or file problem.
6. `git fetch origin`, then `python .claude/scripts/gates.py 432`, then read `git diff`.

If anything else fails, report the exact error and stop.

**M-5 (G7): the PR body records the check and the rollback.**
- List the `notice:` and `snapshot:` lines from `notice-check.txt`.
- List the CHANGELOG actions table: the dot-segment check done; fixed checker v2 N/A; `key-change-check --status-record` N/A; G7 key-change evidence N/A (no key change, M-2); `lint.py` check 21 done (M-3); `reference_folders` N/A; rollback rule stated.
- The Rollback line follows 0.6.0. Before a `git revert` of this bump, obtain the newest status record from Marco. Stop if it lists 0.5.0 or v0.5.0's tag object under `withdrawn_releases`.
- Revert with `git revert`, then add the `downgrade` marker to `core.lock.json`.
- Once records are issued in schema 2, a Decisya back on 0.5.0 checks its next notice with the fixed checker's `bump` mode (version 2), since 0.5.0's `lock.py` refuses a schema 2 record.

## SHOULDs

- **S-1 (Info, orchestrator):** from this bump on, apply the `issue` skill's new prompt rules.
  - On Windows, G4 and G5 agents run no build or test; this matches Decisya's practice.
  - Because `package.json` is in `src/Decisya.Web`, add "Run no npm script" for G3 to G6. At G3 and G6, run `npm audit` yourself from `src/Decisya.Web` and give the reviewer its output.
  - Both are stricter than before and need no Decisya edit.
- **S-2 (Low, backlog #243):** consider `lint_invisible_paths` for `docs/ai/pipeline` and `docs/security`, the gate state and verdict files a hidden character could alter. It is a `project.json` change, an owner decision of its own.
- **S-3 (Info):** `gates.py` now fails G7 and the review-required check outside CI when the fetch fails. Run a plain `git fetch origin` first if a credential prompt is expected.
- **S-4 (Info, existing backlog):** Decisya's CI still has no `lock.py verify --base` step (#243 item 246-1). The `downgrade` marker in M-5 is checked only once that step exists. This is not a new item.

## Checks at G4, in the runbook's order

1. Point "Every later bump": done (manifest). Re-check only if `origin/main` moved (M-1).
2. Step 2: re-hash the bundle (M-1).
3. Step 3: M-3's escape, no `.gitignore`, `settings.json`, `boundaries.json` or CI change, and bytecode deleted in Marco's terminal.
4. Step 4: no `project.json` edit.
5. Step 5: `lock.py write` in Marco's terminal (M-1).
6. Steps 6 and 7: M-4.
7. Step 8: `git add -A`, `roster.py`, `git add -A`, `lint.py`, then commit. The PR body carries M-5.
8. G6: confirms M-1's file list, M-2 and M-3 from the diff.
