<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #375 -->
# Threat delta: Ostium block 3 (realm rules) and every Ostium package on 0.7.0 (issue #375)

- **Scope.** A delta on `374-ostium-block2-keycloak-testing.md` (#374), `302-ostium-0-5-1.md` (#302), `ostium-jwt-switch.md` (#164) and `realm-guard-scope.md` (#77, #121). It covers only what #375 changes:
  1. `Ostium.Authentication.Jwt`, `.Jwt.Testing`, `Ostium.Backchannel` and `Ostium.Keycloak.Testing` 0.6.3 → **0.7.0**, and the new package **`Ostium.Keycloak.Realm` 0.7.0**. `Ostium.Bff` stays out (block 4).
  2. The new transitive package `System.Formats.Cbor` 10.0.15 under `Ostium.Keycloak.Testing`.
  3. The test-kit guard `OSTIUM0100` (#155) under Decisya's `-warnaserror` build.
  4. Decisya's realm guard is replaced by Ostium's rules: `RealmGuard.cs` with its users, `RealmSecretRules`, the realm-file invariants, and the CI `realm-guard` job. Both realm files are covered: `deploy/keycloak/decisya-realm.json` and `deploy/keycloak/production/realm-decisya.json`. So is the unset-placeholder check.
  5. The WebAuthn rules W-1 to W-8 are wired now, although today's realm files cannot meet all of them. The stricter rules that run either way are `webauthn.undeclared`, `service-account.audience-must-be-optional` (#223) and `claim.single-writer` with the claim-name split (#179).
  6. `Ostium.Authentication.Jwt` 0.7.0's changed logging check (#214, D-025); the back-channel host requirement (#225); the changes in `Ostium.Keycloak.Testing` 0.7.0 (#226, T-1).
  - **Not in scope.**
    - The BFF (block 4).
    - Using T-1 (`TestCertificateAuthority`, `KeycloakWebAuthnPages`, `TruststoreCertificates`) and the WebAuthn realm content. Both belong to #337's realm step.
    - T164-*, T302-* and T374-* are not re-audited. They apply to 0.7.0 unless a row below says otherwise.
- **Mode.** Threat delta, before code. G6 checks the MUSTs against the diff.
- **Delta base.** The branch starts from #374's head `774db8a`. `git diff --name-only origin/issue/374-ostium-block2-keycloak-testing...HEAD` shows only `docs/ai/pipeline/375.md` (2026-12-05). The working tree has the same file modified (`git status --porcelain`).
- **Inputs (read as data).**
  - Manifest `docs/ai/pipeline/375.md`: the tier, the early start, the G0 scope change, and "Facts at G0", which summarises the 0.7.0 release notice. The release notice and the package READMEs are not in the repository, and the packages are not restored. Every row that depends on a package detail becomes something G4 reads from the restored README and code and records. Nothing about them is assumed here.
  - ADR-0019 (decisions 2 to 4, A1 to A6) and ADR-0025 (decisions 1, 2, 4 and 8; M-5 to M-9).
  - `Directory.Packages.props`, `Directory.Build.props`, `Directory.Build.targets`, every `*.csproj` (the `Ostium.*` references and the `ProjectReference` graph) and the `Ostium.*` entries of every `packages.lock.json`.
  - `.github/workflows/ci.yml` (`realm-guard`); `.claude/project.json` (`review_required_paths`, `secret_guard.blocked_folders`); `.claude/tests/test_settings_adoption.py`, `test_realm_guard_trigger.py`, `test_ruleset.py`; `deploy/tests/test_ci_workflow.py`.
  - In Identity.Tests: `RealmGuard.cs`, `RealmGuardTests.cs`, `realm-guard-cases.json`, `ScanExclusions.cs`, `RealmExportFileTests.cs`, `ProductionRealmFileTests.cs`, `ProductionRealmParityTests.cs`, `KcAdminApiScopeChecks.cs`, `KeycloakRealmFixture.cs`, `RealmSecretRulesTests.cs` and the `Production/*` test list.
  - `src/Decisya.AppHost/RealmSecretRules.cs` and its call in `AppHost.cs:16`.
  - In ArchitectureTests: `OstiumSupplyChainTests.cs`.
  - In Api.Tests: `JwtLoggingSetupCheckCompositionTests.cs`, `JwtLogFloorOrderTests.cs` and `Trust/CaddyRootTrustTests.cs`.
  - For the back-channel trust: `deploy/caddy/Caddyfile`, `deploy/compose/docker-compose.yaml`, `src/Decisya.AppHost/Deploy/ComposeStack.cs`, `src/Decisya.Bff/Security/BackchannelRoot.cs` and `deploy/compose/stackguards.py` (the TLS checks).
  - Both realm files, searched for WebAuthn, service-account, `kc-admin-api`, `claim.name` and placeholder content.
- **ASVS.** 5.0 at L2, with L3 for V6 and V7. #375 changes no authenticator or session at run time. V6 applies here through the W-rules, which check the realm files that #337 will change. Controls are mapped at section level, as in #164, #302 and #374. Check the requirement numbers against the official 5.0 text before they go into a compliance artefact. Supply-chain rows also map to NIST SSDF and SLSA v1.0.
- **Runs on:** host (manifest). No `.env` file, user-secrets, NuGet credential store or `.local.ops/` content was read.
- Reviewer: security-reviewer agent, 2026-12-05.

## Verdict

**PASS-WITH-NOTES.** The High row (T375-01, supply chain) has a design mitigation and a MUST, the same as #374's. Three items need Marco's decision before G4 changes the part they touch (D-1 to D-3):

1. **`RealmSecretRules` is not only a test rule.** `src/Decisya.AppHost/AppHost.cs:16` calls `RealmSecretRules.EnsureDevUserPassword` before any AppHost resource starts (#17 G4-17-02). The file is linked into Identity.Tests as source.
   - Replacing it with Ostium's rules either adds an Ostium package to a `src/` project or drops the AppHost's fail-fast. Today `OstiumSupplyChainTests.Under_src_only_Decisya_Api_references_an_Ostium_package` forbids the first, and the second loses a control.
   - The manifest does not decide this (D-1).
2. **The test-kit guard is very likely MSBuild code inside the packages.** A build-time warning such as `OSTIUM0100` usually ships as `build/` or `buildTransitive/` files. #374 M-1 says any such folder stops G4 for Marco, because package build code then runs on the host that holds the release key.
   - At 0.7.0 that stop is expected, not a surprise. D-2 sets in advance what may be accepted, so the stop is not waived on the day.
3. **Decisya's repository scan (`RealmGuard.Offends`) holds Decisya-specific content.** Examples: the `.claude/` frontmatter and shell-marker rules (G6-77-01 to 10), the #121 stack-overlay terminator rule and the `stackguards.py` launch markers.
   - If Ostium's rules cannot express every row of `realm-guard-cases.json`, then "replaced" and "no behaviour change" conflict (D-3).

No High or Medium flaw was found in code that #375 does not change. Two Low observations on unchanged code go to the backlog: S-1 (back-channel certificate lifetimes are held by Caddy's defaults only), and the second part of T375-09 (the scan reads git-ignored folders).

## Data flow and trust boundaries (change only)

```mermaid
flowchart LR
  subgraph SUP["TB-S1: Ostium (private repo, release key)"]
    sums["ostium-0.7.0.checksums + .sig<br/>(ns ostium-checksums)"]
    tag["tag v0.7.0 on ce96508 (ns git)"]
    feed[("mpcs2013 feed<br/>Jwt, Jwt.Testing, Backchannel,<br/>Keycloak.Testing, Keycloak.Realm 0.7.0")]
  end
  nuget[("nuget.org<br/>System.Formats.Cbor 10.0.15")]
  subgraph WS["TB-S3: Marco's host (holds the release key)"]
    chk["Ostium check script<br/>--version 0.7.0 --expect-fingerprint"]
    msb["MSBuild: package build/ and<br/>buildTransitive/ files (OSTIUM0100)"]
    run["dotnet test: Ostium realm rules,<br/>repo scan, Keycloak fixture"]
    tree[("working tree incl. git-ignored<br/>.local.ops/, .env, .codex")]
  end
  subgraph CI["TB-C: GitHub Actions"]
    rg["realm-guard (always-run, required)<br/>packages: read on restore step only"]
    bt["build-test (-warnaserror)"]
  end
  subgraph REPO["Decisya repository"]
    prof["realm profile (Decisya literals and lists)<br/>+ enabled/pending rule list"]
    realms["decisya-realm.json<br/>production/realm-decisya.json"]
    apphost["src/Decisya.AppHost<br/>RealmSecretRules fail-fast"]
  end
  caddy["Caddy tls internal CA<br/>(root, intermediate, leaf)"]
  api["Api / BFF back channel<br/>(trusted root, no revocation)"]
  feed --> chk
  sums --> chk
  tag --> chk
  feed --> msb
  nuget --> msb
  msb --> run
  prof --> run
  realms --> run
  tree -. "scan reads" .-> run
  feed --> rg
  feed --> bt
  apphost -. "D-1" .-> prof
  caddy -- "leaf below root" --> api
```

- **TB-S1 to the repository:** the trust anchor is unchanged (A2, fingerprint `SHA256:rRaNoF/hJgpjYhrZ61pZ7jnRdOnQYYvDo/eEZpWCctI`).
  - New: a fifth package, whose first pinned value is the one that counts. In #374's A3 run it was `INFO not locked`.
  - New: probably the first Ostium package content that runs inside MSBuild (the `OSTIUM0100` guard).
- **Ostium rules to Decisya's realm decisions (new owner):** whether a realm file is acceptable is now decided by package code fed by a Decisya profile. A rule that is too wide, vacuous or switched off gives a green suite and a weaker guard.
- **Test process to the working tree:** the repository scan reads every file of the working tree, git-ignored folders included (`RealmGuardTests.No_file_in_the_working_tree_offends_the_scoped_guard`). That covers `.local.ops/`, `.env` and `.codex`. If package code does this scan, its walk and its messages are no longer Decisya's code.
- **Caddy CA to the back channel (unchanged, new requirement):** Ostium.Backchannel (Api) and `BackchannelRoot` (BFF, `X509RevocationMode.NoCheck`) trust Caddy's root and check no revocation (#225).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 / SSDF / SLSA | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T375-01 | Feed to restore, five packages at 0.7.0 | T | A replaced or republished package, or lock files regenerated from a tampered feed. The constants are then copied from those lock files and CI pins the wrong bytes. `Ostium.Keycloak.Realm` has no pinned value anywhere yet | High | Locked restore (NU1403); M-1 (constants from the signed 0.7.0 checksums lines only; A3 over every lock entry and every restored `.nupkg`) | V15.2; SSDF PW.4.1, PW.4.4; SLSA consumer verification | M-1 |
| T375-02 | Package MSBuild files on Marco's host | T, E | The guard's `build/` or `buildTransitive/` files run at evaluation time on the host that holds the release key. Today #374 M-1 stops on such a folder. Under schedule pressure the stop gets waived without a written criterion. VS 2026 with the solution open runs a design-time build right after restore, before any hash comparison | Medium | M-1 (order: restore, hash comparison, read the build files, then build; VS closed until the comparison passes); D-2 (acceptance criteria set in advance) | V15.2; SSDF PW.4.1, PW.4.4 | M-1, D-2 |
| T375-03 | New transitive `System.Formats.Cbor` 10.0.15 | T, E | A new third-party id enters three test projects without the PR-body justification (CLAUDE.md) or Marco's approval. G0 approved `Ostium.Keycloak.Realm` by name and listed Cbor only as a fact. Further new ids arrive unnoticed. Cbor is not in `Directory.Packages.props`, so transitive pinning does not cover it. Only the lock file pins it | Low | M-1 (lock-file package-set diff; any id other than `Ostium.Keycloak.Realm` and `System.Formats.Cbor` stops G4; justification line; not in any `src/` lock file; NuGetAudit with `TreatWarningsAsErrors` fails restore on an advisory) | V15.2; SSDF PW.4.1 | M-1 |
| T375-04 | `OSTIUM0100` silenced | E, T | The guard is switched off through `OstiumTestKitReason`, `NoWarn`/`WarningsNotAsErrors`/`MSBuildWarningsAsMessages` naming `OSTIUM0100`, or `ExcludeAssets` / `IncludeAssets` dropping `build`/`buildTransitive` on an Ostium reference. A test kit can then reach a shipped project with no error | Medium (if done) | M-2 (none of these anywhere; a static test; the guard proven live) | V15.2, V13; SSDF PO.5.1 | M-2 |
| T375-05 | `OSTIUM0100` on a Decisya test project | D, T | A false positive, for example on how the guard detects a test project, fails `-warnaserror`. The quick fix is a suppression | Low | M-2 (stop and report a supplier defect through the exchange; never suppress) | V15.2 | M-2 |
| T375-06 | Realm invariants in the swap | R, E | Decisya's realm-file tests are deleted with the guard because an Ostium rule "covers" them. The Ostium rule is narrower, or passes vacuously because the profile leaves the case out. The suite stays green and a control is gone. At risk: the placeholder set, the client-secret placement, the seeded-user shape, no key material, roles, `tenant_id`, the `roles` writers, parity P1 to P8, and production's no-user and placeholder rules | Medium | M-3 (an invariant-by-invariant mapping; a deletion only with an Ostium rule and a mutation case that the rule reports) | V13, V8.2, V9.2, V10 | M-3 |
| T375-07 | The Decisya profile | T | Ostium has no defaults, so the profile carries every literal and list. Typical mistakes: a wildcard, an over-wide list, an empty list that means "not checked" rather than "nothing allowed", or values that drift from `RealmSecretRules` and the realm files | Medium | M-3 (an exact-set meta-test over the profile; empty-list meaning recorded per list; one source for each value; review-required) | V13, V15.2 | M-3 |
| T375-08 | `RealmSecretRules` and the AppHost | T, D, E | (a) The AppHost loses its fail-fast before any resource starts. A weak or missing dev password is then caught later, or not at all. (b) The AppHost gains an Ostium reference without a decision. That widens `Under_src_only_…` and brings the test-kit guard into a non-test project (T375-04) | Medium | D-1; M-3 (the three resolution branches of #17 G3 item 1 kept; the canary rule kept) | V13, V11 (random), V16 | D-1, M-3 |
| T375-09 | Repository scan (launch-path guard) | I, T | A package scanner walks wider than today: links or junctions out of the clone, another root. Or it prints the matching line instead of the path, so a git-ignored secret file (`.env`) or `.local.ops/` (personal data) that contains a needle puts content into test output or TRX files on Marco's host. Today's scan reads those folders but reports paths only (unchanged code; no CI exposure, because a CI checkout has no git-ignored folders) | Low | M-3 (paths and rule ids only, proven by a canary; walk no wider than today's); backlog for the read itself | V16, V14 | M-3; backlog |
| T375-10 | CI `realm-guard` and review-required paths | E, R | `--filter-class "Decisya.Identity.Tests.RealmGuardTests"` no longer matches the replacement, so the required check runs nothing or the wrong class. The three `review_required_paths` entries for `RealmGuard.cs`, `RealmGuardTests.cs` and `realm-guard-cases.json` lose their meaning, and the replacement files are not review-required. Removing those entries narrows the project layer, which core rules forbid without the owner | Medium | M-3 (filter names the replacement; unconditional; test count recorded > 0; new files added to the list, the old entries kept unless Marco decides) | V13; SSDF PO.5.1 | M-3 |
| T375-11 | W-1 to W-8 not met by today's realm files | T, R | Rules the current realm cannot meet are switched off for this issue. After #337 adds WebAuthn they stay off, so the realm ships passkeys with no Ostium check of the level map (W-2), the step-up shape (W-3, ADR-0025 M-8) or closed self-service (W-7, M-9). Rules that pass only because no WebAuthn element exists count as controls when they prove nothing. A rule added in a later Ostium version is never classified | Medium | M-4 (a pinned list per rule id; a tripwire that fails once WebAuthn is declared while any rule is pending; catalogue coverage; no category-wide switch) | V6.3, V6.5 (L3), V10 | M-4 |
| T375-12 | Stricter rules that run either way | T, E | `webauthn.undeclared`, `service-account.audience-must-be-optional` (Admin API audience mapper, #223) or `claim.single-writer` (claim-name split, #179) are allow-listed to make the suite green. Or they pass vacuously, because the realm files hold no service-account client and no `kc-admin-api` (manifest search, confirmed here), so the rule never meets a case. The `roles` claim has two writers in `decisya-bff`, one per token type; if the split is read wrongly, it is allow-listed too widely | Medium | M-4 (each rule enforced on both files, with a mutation case it must report; writers declared exactly) | V9.2, V10, V8.2 | M-4 |
| T375-13 | Live realm check and its account | E, I | If Decisya runs Ostium's live check, a checker account or client may be added to a realm file, or given more than the roles it needs (`manage-*`, `view-events`, `view-users`), or used against the production stack without a threat model | Medium (if done) | M-4 (no checker in either realm file; test-container only; exact roles; production use is a separate issue with G3) | V8.2, V13 | M-4 |
| T375-14 | Jwt 0.7.0 logging check (#214) | I, R | The check now ignores provider rules for unrelated categories. Risks: the positive control stops proving the check fires; the pinned post-configure list is edited to follow a new Ostium type without review; D-025 is settled on assumption | Low | M-5 (the three composition and two floor-order tests unchanged; one new negative case for finding 1; the README sentence for finding 2) | V16, V13 | M-5 |
| T375-15 | Other 0.7.0 behaviour (Jwt, Backchannel, Keycloak.Testing #226, T-1 option) | T, D | An unlisted Jwt or Backchannel change alters status, challenge, reasons or options. A Decisya test depends on the old page-scan exception (none found: no `RegexMatchTimeoutException` catch and no `InvalidOperationException` expectation tied to the fixture in Identity, Api or Bff tests, 2026-12-05). `TruststoreCertificates` is set and changes the container (mount, `KC_TRUSTSTORE_PATHS`) | Low | M-5 (#374 M-2 and M-3.5 rules repeated on 0.7.0) | V9.2, V13 | M-5 |
| T375-16 | Back channel trusts Caddy's root with no revocation check (#225) | S, T | A leaked intermediate or leaf key below `caddy-root.crt` stays usable to impersonate Keycloak or the Api on the back channel until it expires. Today Caddy's `tls internal` defaults keep certificates below the root short-lived. Nothing in the Caddyfile sets a lifetime. But no guard pins that: a later `lifetime` or `intermediate_lifetime` in the Caddyfile or a `pki` block passes `stackguards.py`, which checks only the issuer module and `install_trust` | Low (Medium if a lifetime is lengthened) | S-1 (G4 records the pinned Caddy version's defaults); backlog (#243): a deploy guard refuses lifetime overrides | V12.3, V13 | S-1, backlog |
| T375-17 | Early start and rebase | T, R | The hashes or A3 are checked on the pre-rebase head. Or the rebase onto `origin/main` (with #371's `ci.yml` conflict) drops #374's `realm-guard` credential form or the restore-step count that `test_ci_workflow.py` pins | Low | M-1 (A3 on the rebased PR head; suites re-run there; no binding-path commit after it) | SSDF PW.4.4 | M-1 |
| T375-18 | Advisory coverage | I | NuGetAudit never reports Ostium advisories (T164-18, T302-11) | Low | ADR-0019 decision 2; S-3 | SSDF RV.1.1 | Accepted (as #164) |

## Requirements for G4 and before merge

Five MUSTs, all **fix-now**.

- **M-1. One version, signed values, checked before any package code runs (T375-01, T375-02, T375-03, T375-17; Done-when 1).** #374 M-1's shape, on 0.7.0:
  - **Pins.** The five `Ostium.*` pins in `Directory.Packages.props` are 0.7.0. `Ostium.Keycloak.Realm` is added. `Ostium.Bff` is not.
    - Nothing else in that file changes without being listed.
    - `System.Formats.Cbor` gets no central entry unless NuGetAudit or a version conflict requires one. The lock files pin it.
    - A NU1605, NU1608 or NU1109 stops G4 for Marco.
  - **Order on Marco's host.** The VS 2026 solution stays closed from the pin change until step 3 has passed, so that no design-time build runs package targets first.
    1. Restore with `--force-evaluate` through the repository's `NuGet.config`, with no source option and no suppression.
    2. Compare every `Ostium.*` `contentHash` in every `packages.lock.json` with the signed 0.7.0 values, by script and character for character. The lock files are Api, Api.Tests, ArchitectureTests, ContractTests, Identity.Tests, Bff.Tests, plus any project D-1 adds.
    3. List the top-level folders of each restored 0.7.0 package and read every `build/`, `buildTransitive/` and `analyzers/` file against D-2.
    4. Only then build or test the branch.
  - **Package set.** G4 diffs the package ids of every lock file between `774db8a` and the branch. The only new ids allowed are `Ostium.Keycloak.Realm` and `System.Formats.Cbor`. Any other id stops G4 for Marco.
    - The PR body carries a one-line justification for each, including Cbor: "transitive, test-only, from `Ostium.Keycloak.Testing` 0.7.0 (T-1)". Marco confirms Cbor at G7.
  - **Constants.** `OstiumSupplyChainTests.SignedContentHashes` gets the five values, transcribed from the lines of the signed `docs/releases/0.7.0/ostium-0.7.0.checksums` as O-053 point 10 quotes them, **never from a regenerated lock file**. G4 records that it did so.
    - The resolved-version fact moves to 0.7.0 and five packages.
    - `test_build_policy.py`'s pin test, the props comment and the `keycloak` skill text follow.
    - The id-equality assertion stays as it is, so an `Ostium.Bff` entry in any lock file still fails.
  - **Static additions.**
    - Identity.Tests' `allowedIds` grows by exactly `Ostium.Keycloak.Realm`. Bff.Tests stays at `Ostium.Keycloak.Testing` only.
    - `Under_src_only_Decisya_Api_references_an_Ostium_package` stays unchanged, unless D-1 (b) is chosen; then it names exactly `Decisya.AppHost.csproj` with `Ostium.Keycloak.Realm` and nothing else.
    - No lock file under `src/` contains `System.Formats.Cbor` or `Ostium.Keycloak.Testing`.
  - **Checks.** `dotnet restore --locked-mode` passes. `dotnet list package --vulnerable --include-transitive` shows no High or Critical. `NuGet.config`, `.github/allowed-signers/ostium` and `.gitattributes` are not in the diff.
  - **Marco's A3 check.** Ostium's check script runs with `--version 0.7.0` and `--expect-fingerprint <value>`.
    - Where: on **the head that becomes the PR**, after the rebase onto `origin/main` and a locked restore of that head.
    - `<value>`: only from Marco's three-source comparison. Today's expected value is `SHA256:rRaNoF/hJgpjYhrZ61pZ7jnRdOnQYYvDo/eEZpWCctI`; anything else means stop under A5.
    - The block shows all five packages locked. `INFO not locked` appears only for `Ostium.Bff`. The block ends in `RESULT: PASS`.
    - No later commit touches `NuGet.config`, `Directory.Packages.props`, `Directory.Build.*`, `**/packages.lock.json`, `**/*.csproj` or `.github/allowed-signers/**`.
  - **Report state (A4).** G4 records whether the 0.7.0 checksums carry the `file asvs.md` line (the manifest says they do). It moves the Ostium row of `docs/compliance/standards-register.md` and NFR-59 to 0.7.0.
  - **Rebase.** After the rebase, `realm-guard` keeps #374's form: `packages: read`, the credential on the restore step only, `--no-restore` on the test step. The restore-step count in `deploy/tests/test_ci_workflow.py` still matches. Every suite is re-run on the rebased head.
- **M-2. The test-kit guard stays live and unsuppressed (T375-04, T375-05).**
  - **Table.** G4 records which projects reference a test kit directly or transitively, and that each is a test project by the criterion the README gives for `OSTIUM0100`. G4 records the property value per project, for example `IsTestProject`.
    - Today the direct references are Api.Tests (`Jwt.Testing`, `Keycloak.Testing`), Bff.Tests and Identity.Tests (`Keycloak.Testing`).
    - No project references these three, so no transitive path exists (`ProjectReference` search, 2026-12-05).
    - `Ostium.Keycloak.Realm` is added to the table if the README classes it as a test kit.
  - **Forbidden everywhere.** None of these appears in any `*.csproj`, `Directory.Build.*` or `Directory.Packages.props`:
    - `OstiumTestKitReason`;
    - `OSTIUM0100` in `NoWarn`, `WarningsNotAsErrors` or `MSBuildWarningsAsMessages`;
    - `ExcludeAssets` or `IncludeAssets` on any `Ostium.*` `PackageReference`.

    A static fact in `OstiumSupplyChainTests` asserts this.
  - **Live proof.** G4 records once that the guard is wired into Decisya's build. One way: preprocess one test project (`dotnet msbuild -pp`) and record the import of the guard file. Another: in a scratch `git archive` copy, a throwaway non-test project referencing a test kit fails `-warnaserror` with `OSTIUM0100`.
  - **False positive.** If `OSTIUM0100` fires on a Decisya test project, G4 stops and reports a supplier defect through the exchange (Marco approves the text). It never suppresses the guard.
- **M-3. The realm guard is replaced with no behaviour change, invariant by invariant (T375-06 to T375-10; Done-when 2).**
  - **Mapping table** (in the G4 evidence). One row per current invariant, each mapped to an Ostium rule id (with the profile entry that feeds it) or kept as Decisya's own test. The invariants are:
    - every `RealmGuardTests` fact and every `realm-guard-cases.json` row;
    - every `RealmExportFileTests` fact;
    - `ProductionRealmFileTests`, `ProductionRealmParityTests` (P1 to P8 and the pinned allow-list) and `KcAdminApiScopeChecks`;
    - `RealmSecretRulesTests`, `KeycloakRealmFixtureSecretResolutionTests` and `PlaceholderSubstitutionRegressionTests`;
    - `ProductionUnsetPlaceholderTests`.

    A Decisya test is deleted only when its row names the Ostium rule **and** a mutation case shows that the rule reports the same violation on a modified copy of the realm file. Examples of mutation cases:
    - a third placeholder;
    - a secret on a second client;
    - a `privateKey` field;
    - a `clientRoles` entry on a seeded user;
    - an attribute mapper writing `roles`;
    - a `tenant_id` on the admin;
    - an unlisted parity path.

    Without such a case, the Decisya test stays.
  - **Profile.** Every literal and list Ostium asks for is declared once, in a Decisya-owned profile:
    - client ids, roles, claim names and writers, placeholders, and acr values and levels;
    - per realm file: dev, and production with `DECISYA_REALM_APP_ORIGIN` and the MFA flow.

    Values that already exist are referenced, not retyped: `RealmSecretRules` constants (subject to D-1), the realm and client names. A meta-test pins the profile's lists as an exact set, as `The_exemption_list_is_exactly_the_expected_set` and `The_allow_list_is_exactly_P1_to_P8` do today, so widening the profile is a reviewed diff. For each list, G4 records from the README what an empty list means. A list whose empty value means "not checked" is never left empty.
  - **Both realm files and the unset-placeholder check.** The rules run on both files.
    - Placeholders. Dev holds exactly `DECISYA_BFF_CLIENT_SECRET` and `DECISYA_DEV_USER_PASSWORD`. Production holds exactly `DECISYA_BFF_CLIENT_SECRET` and `DECISYA_REALM_APP_ORIGIN`.
    - Ostium's unset-placeholder check runs, in the form its README gives, and its result is recorded for each file. If it is a live check, it runs in the Integration lane.
    - `ProductionUnsetPlaceholderTests` stays unless the mapping above replaces it with a case showing that an unset value is refused.
  - **Secret rules.** Whatever D-1 chooses:
    - the AppHost still fails before any resource starts on a missing or invalid dev password, with the value never in the message or in `ToString()` (canary);
    - the fixture keeps the three branches of #17 G3 item 1;
    - the charset `^[A-Za-z0-9_-]+$` and the lengths (32 to 128, 16 to 128) do not change.
  - **Repository scan.** If Ostium's scanner replaces `RealmGuard.Offends`, then subject to D-3:
    - every row of `realm-guard-cases.json` gets the same verdict;
    - the six pinned meta-tests keep equivalent assertions: the exemption set, each rule decisive, the #121 rule, a non-vacuous scan (> 50 files), the SPA case and the in-scope label;
    - the walk starts at the repository root, skips exactly `.git` and `ScanExclusions`, and follows no link or junction out of the clone (G4 records the behaviour from the code);
    - a failure reports repository-relative paths and rule ids only. *Test:* a temporary file holding a needle and `Canaries.SecretShaped(32)` offends, and the canary does not appear in the failure message.
  - **CI and review.**
    - `realm-guard`'s `--filter-class` names the replacement class or classes. The job stays unconditional (no `needs`, `if` or `continue-on-error`). G4 runs the exact CI command once and records a test count > 0 (`--ignore-exit-code 8` is not added).
    - `realm-guard-cases.json` stays and still drives `test_realm_guard_trigger.py`.
    - The new profile and the replacement test files are added to `review_required_paths` in `.claude/project.json` and to `test_settings_adoption.py`.
    - The three existing entries stay unless Marco removes them in his own words.
  - **Counts.** As in #374 M-5, on Identity.Tests, Api.Tests, Bff.Tests and AppHost.Tests:
    - the baseline is a `git archive` copy of `774db8a` (never `git stash`);
    - G4 records totals per project and category, and the fully qualified name lists;
    - the differences are only the mapped deletions and the M-2 to M-5 additions, each listed.
- **M-4. No WebAuthn rule is silently left off, and the stricter rules really run (T375-11 to T375-13; Done-when 3).**
  - **Pinned classification.** For each realm file, a Decisya test holds an exact map from every rule id that `Ostium.Keycloak.Realm` 0.7.0 exposes to one status:
    - `enforced`: it runs and has met at least one mutation case;
    - `not-applicable-today`: it passes only because the file holds no WebAuthn element; recorded, not counted as a control;
    - `pending-#337`: it is off for a stated reason.
  - **Catalogue coverage.** The map's keys equal Ostium's rule catalogue. If the package exposes no catalogue, G4 transcribes the README list and records the source. A rule added by a later Ostium version fails the test until someone classifies it.
  - **Tripwire.** A test fails as soon as either realm file contains any WebAuthn element (policy, authenticator, credential type or required action), or the profile declares WebAuthn, while any rule is `pending-#337` or `not-applicable-today`. So #337 cannot land WebAuthn with a rule still off.
  - **Switching off.** A rule is switched off only one at a time, by id, through the mechanism the README documents. There is no category-wide or "all W-rules" switch.
  - **PR body.** It lists each `pending-#337` rule with its reason ("enabled by #337").
  - **Run either way.** These rules are `enforced` on both files, each with a mutation case it must report:
    - `webauthn.undeclared`: the profile states that WebAuthn is not declared. *Mutation:* a WebAuthn policy added to a copy of the realm.
    - `service-account.audience-must-be-optional`. *Mutations:* a service-account client with an audience mapper as a default scope; a client with `kc-admin-api` as a default scope (#223).
    - `claim.single-writer`. The profile declares exactly the writers that `RealmExportFileTests.Only_the_two_realm_role_mappers_write_the_roles_claim` pins (`decisya-bff/realm-roles-id-token` and `decisya-bff/realm-roles-access-token` for `roles`, and the one `tenant_id` mapper). G4 records from the README how the claim-name split (#179) treats the two `roles` writers, which write different token types. *Mutation:* an extra attribute mapper writing `roles`.

    `KcAdminApiScopeChecks` (the live #349 check) stays: the static rule cannot see the scopes Keycloak adds on import.
  - **Live check account.** Decisya runs Ostium's live check only in the Integration lane, against the test container.
    - Any checker account is created at test time through the fixture, never in either realm file. The existing `RealmExportFileTests` and `ProductionRealmFileTests` user rules keep that true.
    - Its roles are exactly `view-realm` and `view-clients`, plus `view-identity-providers` only once WebAuthn is declared. Never `view-events`, `view-users`, `query-*` or `manage-*`.
    - Running the live check against the deployed stack (`stackctl verify`) is a separate issue with its own G3.
- **M-5. The 0.7.0 behaviour changes are proven, not assumed (T375-14, T375-15).**
  - **Logging (#214, D-025).** These pass with their assertions unchanged on 0.7.0:
    - `JwtLoggingSetupCheckCompositionTests`: the no-warning test, the no-record test and the positive control `A_provider_specific_Trace_rule_added_after_the_block_is_reported_once_as_filtered_category_enabled`;
    - `JwtLogFloorOrderTests`: the pinned list `[WolverineLogFloor, Ostium.Authentication.Jwt.JwtLogCategoryFilter]` and the Warning floor.

    The pinned list changes only if 0.7.0's release material documents a rename or an added registration. In that case G4 quotes the sentence, and the floor stays first. Otherwise G4 stops and reports to G3.
  - **D-025 evidence.**
    - One new Unit test on the same composition: a provider-specific rule for an unrelated category (for example `Wolverine`), added after the block, raises **no** check record. This shows that finding 1 is fixed.
    - G4 quotes the 0.7.0 README sentence that states the order dependency (finding 2).
    - If either is missing, D-025 stays open and Marco tells Ostium.
    - The floor stays before `AddDecisyaApiAuthentication` even though #214 may make the order matter less (#374 M-6 stands).
  - **Other changes.** #374 M-2's rule applies to 0.7.0:
    - any Jwt or Backchannel change beyond #214 and #225 (docs) returns to G3: status, challenge, event, reasons, options or start-up checks;
    - `TokenRejectionEventTests.ClosedReasons`, the pinned-options test and `CaddyRootTrustTests` keep their expectations.
  - **Keycloak.Testing.**
    - No Decisya fixture sets `TruststoreCertificates` or uses T-1 types in this issue.
    - The #374 M-3.5 container record (image digest, command, ports, no mounts, environment names) is equal on 0.7.0. `KeycloakFixtureDeclarationTests` and the container-image tests pass unchanged. G4 re-records the rest once with `docker inspect` (environment names only, never values). A difference that changes Keycloak's behaviour returns to G3.
    - G4 lists the `Ostium.Keycloak.Testing` members Decisya calls and confirms that none depends on the page-scan exception type (#226).

### SHOULD

**Backlog (#243), Low, unchanged code:**
- **S-1 (T375-16, #225).**
  - G4 records, in the PR evidence, the leaf and intermediate certificate lifetimes of `tls internal` for the Caddy version pinned in `deploy/caddy/image`, from that version's documentation. Caddy's documented defaults are 12 h and 7 days; check them against the pinned version. G4 also records that the Caddyfile sets neither.
  - Backlog item: `stackguards.caddy_*` refuses any `lifetime`, `intermediate_lifetime` or root lifetime override in the adapted JSON (and `deploy/tests` proves it). The deployable-stack runbook states the #225 requirement, so the property is enforced, not only defaulted.
  - The BFF's own `BackchannelRoot` (`NoCheck`) has the same dependency. It is frozen until block 4, and the same guard covers it.
- **S-2 (T375-09, unchanged code).** Today's working-tree scan reads git-ignored folders, `.local.ops/` included, though it reports paths only. Backlog item: decide whether the scan skips the folders listed in `secret_guard.blocked_folders`, or scans tracked files plus the untracked files that are not ignored. A git-ignored file cannot reach `main`. Changing the scan set is a behaviour change, so it is not made in #375.

**Before deployment (as #374 S-3):**
- **S-3 (T375-18).** Marco records in the PR evidence that Ostium lists no open High or Medium finding against 0.7.0 for any of the five packages (ADR-0019 decision 2).

**Fix-now if the PR edits the file (Low, a few lines):**
- **S-4.** `RealmGuardTests`, `RealmExportFileTests`, `ProductionRealmFileTests` and `ProductionRealmParityTests` carry no `Category` trait. Any of them that the PR edits or replaces gets `[Trait("Category", "Unit")]`, as does every new test class. The unit-lane counts are unchanged, because the lanes filter on not-Integration.

**For #337 (recorded, no action here):**
- **S-5.** Adopting T-1 (`TestCertificateAuthority`, its private key's lifetime and location, `TruststoreCertificates` in the Keycloak container) needs a G3 delta in #337. The measured D-023 difference applies there: an ALTERNATIVE beside a deny-access branch stays a `webauthn.step-up-flow` finding, and #337 uses the conditional layout (L-b).

## Decisions for Marco

- **D-1. What replaces `RealmSecretRules` in the AppHost (T375-08).** Decide before G4 touches `RealmSecretRules.cs` or `AppHost.cs`.
  - **(a) The AppHost keeps its fail-fast, fed by the same values as Ostium's rule.** The AppHost stays free of Ostium. Identity.Tests feeds Ostium's placeholder rule from the linked constants. A parity test runs one case table through both and gets the same verdicts.
    - Risk: Done-when 2's "`RealmSecretRules` … replaced" holds for the tests, not for the AppHost line. The issue text needs a one-line note.
  - **(b) The AppHost references `Ostium.Keycloak.Realm`.** Precondition: the README does not class the package as a test kit.
    - Risk: the second `src/` project with an Ostium package. `Under_src_only_…` widens, the AppHost lock file enters A3, and Ostium code runs in the dev orchestrator.
    - Risk: if the package is a test kit, `OSTIUM0100` fails the AppHost build, and (b) is impossible without a forbidden suppression.
  - **(c) `RealmSecretRules` stays Decisya's in full.** Lengths and charset are app-owned values (ADR-0019, "app-owned … stay per app"). Only the check mechanism in tests is Ostium's.
    - Risk: the Done-when wording, as in (a). This is close to (a), without the parity test.
  - **Recommendation: (a).** It keeps `src/` unchanged and the fail-fast where it is. The parity test turns "replaced" into "proven equal". G6 checks the parity test and the unchanged canary test.
- **D-2. What may sit in the 0.7.0 packages' `build/`, `buildTransitive/` and `analyzers/` folders (T375-02).** Decide before the first restore of 0.7.0.
  - **Recommendation.** Accept a `build/` or `buildTransitive/` folder only when all of these hold:
    - Its files are `.props` or `.targets` that the README names for `OSTIUM0100`, and they are covered by the signed hash (they are inside the `.nupkg`).
    - They hold only property and item reads, `Warning` and `Error` tasks and conditions. No `Exec`, no `UsingTask` (inline or assembly), no `DownloadFile`, no `WriteLinesToFile` or `Copy` outside `obj/`, no import of a file outside the package, and no property that changes restore (sources, lock mode, audit).
    - G4 records each file's name and SHA-256 and quotes its task list.

    Anything beyond that stops G4. An `analyzers/` folder (compiler-hosted code) always stops G4.
  - Risk: package build code runs on the host that holds the release key, at every build. The signed hash, read before the first build, is what makes that acceptable.
- **D-3. Rows of the repository scan that Ostium's rules cannot express (T375-06, T375-09).** Decide when G4 has run `realm-guard-cases.json` against Ostium's scanner.
  - **(a) Keep `RealmGuard.cs` as Decisya-owned content for those rows only**, under the existing review-required entries. Ostium's scanner covers the rest.
    - Risk: two scanners until Ostium covers the rest; the freeze reads "switched, not patched".
  - **(b) Ask Ostium for the missing rule forms through the exchange, and keep `RealmGuard.cs` whole until then.**
    - Risk: Done-when 2 slips for the scan.
  - **Recommendation: (a)** if one or two app-specific rows differ, for example the `.claude` frontmatter or the overlay terminator rule. These are Decisya content under ADR-0019's own split. **(b)** if a generic row differs, for example the walk or the needle matching.
  - Never drop or relabel a case-table row to make the verdicts match.

## Checks the orchestrator and Marco make

| When | Who | Check |
| --- | --- | --- |
| Before the first 0.7.0 restore | Marco | D-2; VS 2026 solution closed |
| Before G4 edits `RealmSecretRules.cs` or `AppHost.cs` | Marco | D-1 |
| G4 | main session | M-1: pins, ordered restore, hash comparison, build-file reading, package-set diff, constants from the signed lines, locked restore, vulnerable-package check, A4 |
| G4 | identity-dev / platform-dev / backend-dev by path | M-2 static fact and live proof; M-3 mapping table, profile meta-test, mutation cases, scan canary, CI filter, review-required entries; M-4 classification map, tripwire, enforced rules; M-5 logging tests and the D-025 negative case; S-4 traits |
| After the scan cases ran | Marco | D-3 |
| G6 | security-reviewer | MUSTs against the diff. Specifically: no suppression of `OSTIUM0100`; no Decisya realm test deleted without its mapping row and mutation case; profile meta-test present; tripwire present; `realm-guard` filter and form; `review_required_paths` only added to; `JwtLogFloorOrderTests` and `JwtLoggingSetupCheckCompositionTests` assertions unchanged; `src/` changes only per D-1 |
| Before merge (rebased head) | Marco | A3 with `--version 0.7.0 --expect-fingerprint` (five packages locked); S-3; Cbor approval |

## Proportion note

- T375-03, T375-05, T375-09, T375-14 to T375-18 are recorded for completeness. The MUSTs come from T375-01, T375-02, T375-04, T375-06 to T375-08 and T375-10 to T375-13.
- S-1 and S-2 are Low findings in code #375 does not change. They go to #243 at G7.
- The threat-model skill asks for the artifact path to be recorded under G3 in the manifest. This gate was told not to edit the manifest, so the orchestrator records it.
- G6 runs on `origin/issue/374-ostium-block2-keycloak-testing...HEAD` before the rebase and on `origin/main...HEAD` after it.
