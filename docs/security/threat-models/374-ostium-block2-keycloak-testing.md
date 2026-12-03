<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #374 -->
# Threat delta: Ostium block 2 (Keycloak test fixture) and one Ostium version, 0.6.3 (issue #374)

- **Scope.** A delta on `302-ostium-0-5-1.md` (#302) and `ostium-jwt-switch.md` (#164). It covers only what #374 changes:
  1. `Ostium.Authentication.Jwt`, `Ostium.Authentication.Jwt.Testing` and `Ostium.Backchannel` 0.5.1 → **0.6.3**. 0.6.0 changed `Ostium.Authentication.Jwt`: a wrapped configuration manager, the new closed reason `key_source_unavailable` and start-up checks (O-045). 0.6.1 to 0.6.3 changed only `Ostium.Keycloak.Realm` and `Ostium.Bff`, which Decisya does not restore (O-051, manifest).
  2. The new package `Ostium.Keycloak.Testing` 0.6.3, **tests only**. It replaces Decisya's three Keycloak fixtures, which ADR-0019 decision 2 lists for block 2: `tests/Decisya.Identity.Tests/KeycloakRealmFixture.cs`, `tests/Decisya.Api.Tests/Authentication/KeycloakApiFixture.cs` and `tests/Decisya.Bff.Tests/KeycloakBffFixture.cs`.
  3. The proof that the switch changes no behaviour.
  - Not in scope: the realm guard and `Ostium.Keycloak.Realm` (block 3), the BFF (block 4), the #337 spike tests (moved to #337 at G0). `ProductionKeycloakStack` and the `Production/*` tests are app-owned (#121: the production wrapper and the production realm). They are not part of the block-2 fixture and stay in Decisya. T164-01 to T164-21 and T302-01 to T302-11 are not re-audited. They apply to 0.6.3 unless a row below says otherwise.
- **Mode.** Threat delta, before code. G6 checks the MUSTs against the diff.
- **Inputs (read as data).**
  - Manifest `docs/ai/pipeline/374.md` (tier, the G0 scope change and the G0 facts, including the O-045 and O-051 summaries).
  - ADR-0019, decisions 2 to 4 and A1 to A6.
  - #302's manifest and threat model; `docs/architecture/ostium-jwt-switch.md` (CI table, the `realm-guard` row).
  - `Directory.Packages.props`, `NuGet.config` and the `Ostium.*` entries of every `packages.lock.json` (Api, Api.Tests, ArchitectureTests, **ContractTests**).
  - `.github/workflows/ci.yml`: `build-test`, `realm-guard`, `deploy-guards`.
  - The three fixtures and their users: the `AssemblyInfo.cs` files, the three `IntegrationCategoryTraitGuardTests`, `ContainerImageParityTests`, `KeycloakRealmFixtureSecretResolutionTests`, `DevRealmAcrValuesTests`, `RealmReimportTests`, `TenantSelfEditTests` and `PlaceholderSubstitutionRegressionTests`.
  - `tests/Decisya.ArchitectureTests/OstiumSupplyChainTests.cs`; `.claude/tests/test_build_policy.py`.
  - In the Api tests: `ApiTestFactory`, `TokenRejectionEventTests` and `ApiJwtOptionsTests`.
- **Not available.** The `Ostium.Keycloak.Testing` README and its package contents are not restored yet. This review does not know the fixture's API, its defaults or its dependencies. Every row that depends on them is turned into something G4 must read and record (M-3); no assumption about them is made here.
- **ASVS.** 5.0 at L2; L3 for V6 and V7, which #374 does not touch: no session or authenticator change, and the BFF stays frozen. Controls are mapped at section level as in #164 and #302. Check the requirement numbers against the official 5.0 text before they go into a compliance artefact. Supply-chain rows also map to NIST SSDF and SLSA v1.0.
- **Runs on:** host (manifest). No `.env` file, user-secrets or NuGet credential store was read. The branch holds only the untracked manifest (`git status --porcelain`).
- Reviewer: security-reviewer agent, 2026-12-02.

## Verdict

**PASS-WITH-NOTES.** Every High row has a design mitigation and a MUST. Two findings change how G4 can proceed, and Marco decides them before G4 changes a project graph (D-1, D-2):

1. **The switch breaks a recorded CI design: `realm-guard` stops restoring.**
   - `Decisya.Identity.Tests` must stay free of `Ostium.*` so that the always-run, required `realm-guard` job needs no feed access. This is #164 G2 D2, Story 6: `OstiumSupplyChainTests.The_BFF_and_the_identity_tests_have_no_Ostium_entry_in_project_or_lock_file`, and the `realm-guard` row in `ostium-jwt-switch.md` ("then this row changes").
   - `realm-guard` runs `dotnet test --project tests/Decisya.Identity.Tests` with `contents: read` only, no credential and `LOCKED_RESTORE=true`. Once Identity.Tests references `Ostium.Keycloak.Testing`, its restore fails with a 401 and the required check goes red. That failure is closed, not open.
   - The risk is in the fix. A credential at job level or on the `dotnet test` step gives the feed token to a process that runs the PR's test code. That widens T164's least-privilege rule (G3 M-5: credential on the restore step only).
   - G2 was skipped, so nobody has decided this yet.
2. **The fixture swap can silently delete Decisya controls.** Four test classes are keyed to Decisya's own fixture by type or by file path:
   - the three `IntegrationCategoryTraitGuardTests`;
   - `ContainerImageParityTests.The_Keycloak_fixture_uses_no_bind_mount_and_never_mentions_the_Docker_socket`, which reads `KeycloakRealmFixture.cs`;
   - `KeycloakRealmFixtureSecretResolutionTests`, which covers the CI fail-closed secret rule of #17 G3 item 1 and G6-07b.

   Deleting the fixture makes these classes fail or forces them out. If they go, the suite stays green and the controls are gone. M-5 makes G4 retarget each one.

No High or Medium flaw was found in code that #374 does not change. Low S-1 (missing Category traits) is fix-now, because the PR edits those files.

## Data flow and trust boundaries (change only)

```mermaid
flowchart LR
  subgraph SUP["TB-S1: Ostium (private repo, release key)"]
    sums["ostium-0.6.3.checksums + .sig<br/>(ns ostium-checksums)"]
    tag["tag v0.6.3 on 0527c5f (ns git)"]
    feed[("mpcs2013 feed<br/>Jwt, Jwt.Testing, Backchannel,<br/>Keycloak.Testing 0.6.3")]
  end
  subgraph WS["TB-S3: Marco's host (holds the release key)"]
    chk["Ostium check script<br/>--version 0.6.3 --expect-fingerprint"]
    run["dotnet build / test<br/>(fixture code runs in-process)"]
    dock[("Docker engine<br/>shared with other projects")]
  end
  subgraph CI["TB-C: GitHub Actions"]
    bt["build-test<br/>(packages: read, credential on restore step)"]
    rg["realm-guard (always-run, required)<br/>contents: read, NO feed access today"]
  end
  subgraph REPO["Decisya repository"]
    lock["packages.lock.json<br/>(+ Keycloak.Testing in 3 test projects)"]
    img["ContainerImages.cs<br/>(Keycloak tag@sha256)"]
    realm["deploy/keycloak/decisya-realm.json"]
  end
  kc["Keycloak test container<br/>(admin pw, client secret, dev pw as env)"]
  feed --> lock --> chk
  sums --> chk
  tag --> chk
  lock --> run
  lock --> bt
  lock -. "restore fails (401)" .-> rg
  run -- "Docker API" --> dock --> kc
  img -- "image reference" --> run
  realm -- "import" --> kc
```

- **TB-S1 to the repository:** unchanged trust anchor (the release key, A2). New: a fourth package, and the first Ostium package whose code drives the Docker API on Marco's host and on CI runners.
- **Test process to the Docker engine (new owner):** the code that decides which image starts, what is mounted, which environment the container gets and what is cleaned up moves from Decisya source into a package. On Marco's host the engine is shared with other projects (Lares, AetherSpark and others), so a wrong cleanup or reuse reaches containers that are not Decisya's.
- **Identity.Tests to the private feed (new):** today this project is feed-free on purpose (finding 1).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 / SSDF / SLSA | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T374-01 | Feed to restore, four packages at 0.6.3 | T | A replaced or republished package, or lock files regenerated from a tampered feed. The static constants are then copied from those lock files, and CI pins the wrong bytes. New: `Ostium.Keycloak.Testing` has no pinned value anywhere in Decisya yet, so its first value is the one that counts | High | Locked restore (NU1403); M-1 (constants transcribed from the signed 0.6.3 checksums file only; A3 over every lock entry and every restored `.nupkg`) | V15.2; SSDF PW.4.1, PW.4.4; SLSA consumer verification | M-1 |
| T374-02 | Signer pin and `--expect-fingerprint` | S, T | The expected fingerprint is read from `.github/allowed-signers/ostium` or from O-051. A branch that swaps both the signer line and the packages then verifies against itself | High | M-1 (value only from Marco's three-source comparison; the signer file is not in the diff); A2 | V15.2; SSDF PW.4.4, RV.2.2 | M-1 |
| T374-03 | New package code on Marco's host | T, E | `Ostium.Keycloak.Testing` runs in the test process with Docker-API access, which is root-equivalent on the engine. Through MSBuild `build/` or `buildTransitive/` files it runs at build time, on the machine that holds the release key (A3). A package built or tested before its hash is checked runs unverified code there | Medium | M-1 (hash comparison against the signed values **before** the first build or test of the branch; package contents listed; any `build/`, `buildTransitive/`, `tools/`, `analyzers/` or `contentFiles/` folder stops G4 for Marco) | V15.2; SSDF PW.4.1, PW.4.4 | M-1 |
| T374-04 | Fixture to Docker: image | T | The fixture starts a Keycloak image by tag (its own default, or a default when a call site forgets the image), or starts more containers (a database, a helper, a different Ryuk) that are not pinned by Decisya. That bypasses ADR-0007/0014 image pinning and the image scan's coverage | Medium | M-3 (image only from `ContainerImages.Reference(...)` with `@sha256`, passed at every call site, asserted on the built container; every other container listed) | V15.2, V13 (config); SSDF PW.4.1 | M-3 |
| T374-05 | Fixture to Docker: mounts, reuse, cleanup | T, D | The fixture bind-mounts host paths or the Docker socket into Keycloak (breaks the sandbox-sidecar safety of G4-17-18 / T-41-16). Or it reuses containers or uses fixed names: secrets persist across runs, and runs collide with other projects on the shared engine. Or it cleans up by a broad label or name and removes other projects' containers | Medium | M-3 (no bind mount or socket, no reuse, no fixed name, cleanup limited to its own session; G4 records it from the README and the built container configuration) | V13, V15.2 | M-3 |
| T374-06 | Fixture lifecycle in the unit lane | D, I | xUnit v3 runs `AssemblyFixture` `InitializeAsync` for **every** run, unit filters included (G6-01). A fixture that starts Keycloak or resolves secrets there makes the pre-push unit run start Docker. It also fails CI's unit step, where the realm secrets are unset by design, or pushes a fix that exports them to the unit step | Medium | M-3 (lazy start kept: no Docker and no secret resolution before the first Integration use; proven by the unit lane with Docker stopped or unreachable) | V13; SSDF PW.8.2 | M-3 |
| T374-07 | Fixture secrets | I, S | The fixture falls back to Testcontainers' `admin`/`admin`. Or it reads its own variable names instead of `DECISYA_BFF_CLIENT_SECRET` and `DECISYA_DEV_USER_PASSWORD`, so CI's "unset in CI fails" rule (#17 G3 item 1) silently becomes "generate a value". Or it drops the `RealmSecretRules` check, or writes a secret into an exception, test output or container-start log (G6-07b) | Medium | M-3 (random admin password per run; Decisya's names; the three resolution branches kept; canary run over test output); M-5 (the resolution tests retargeted, not deleted) | V13, V16 (logging), V11 (random) | M-3, M-5 |
| T374-08 | Realm import and container configuration | T | The fixture imports an Ostium sample realm next to or instead of `deploy/keycloak/decisya-realm.json`, possibly with known users. Or it changes Keycloak's start configuration (features, hostname, http, health, `start-dev` options), so the "same" tests run against a different identity provider configuration | Medium | M-3 (only Decisya's realm file; the container configuration before and after compared by environment variable name, command, ports and imported files); M-5 (same counts, same expectations) | V15.2, V13 | M-3, M-5 |
| T374-09 | `realm-guard` CI job | E, D | Identity.Tests gains `Ostium.*`, so `realm-guard` must read the feed. A fix that puts the credential at job level or on the `dotnet test` step hands `GITHUB_TOKEN` (packages: read) to PR test code. A feed outage now also blocks a required, always-run check | Medium | D-1 before G4 changes Identity.Tests' graph; M-4 (if feed access is chosen: restore step only, the test step with `--no-restore` and no credential, the job still unconditional; `OstiumSupplyChainTests` narrowed, not deleted) | V13 (least privilege), V15.2; SSDF PO.5.1 | D-1, M-4 |
| T374-10 | Test-only package reaching `src/` | E | `Ostium.Keycloak.Testing` (which carries Testcontainers and admin-token helpers) is referenced by, or flows transitively into, a `src/` project and ships in an image | Low | M-4 (static test: only `tests/` projects reference it, and no `src/` lock file contains it); the existing `Under_src_only_Decisya_Api_references_an_Ostium_package` stays | V15.2, V13 | M-4 |
| T374-11 | 0.6.0 wrapped configuration manager vs Decisya's test hosts | T, R | `ApiTestFactory` (and `AdminMfaProductionRealmTests`, `TokenRejectionEventTests`, `ApiJwtOptionsTests`, `LogCaptureTests`) replaces `JwtBearerOptions.ConfigurationManager` wholesale in `PostConfigure`. On 0.6.x this either trips a start-up check, so every Api test fails to start, or silently strips Ostium's wrapper, so Decisya's host tests no longer run the production composition. The second outcome is the dangerous one: the suite stays green while the A4 compensating control (host-level tests) proves less | Medium | M-2 (substitute only through a seam that Jwt.Testing 0.6.x supports and that keeps the wrapper; a test proves the wrapper is in the path; no start-up check switched off in tests or `src/`) | V9.2, V15.2; SSDF PW.8.2 | M-2 |
| T374-12 | New closed reason `key_source_unavailable` | R, I | `TokenRejectionEventTests.ClosedReasons` pins the closed list on purpose ("a silent change in the package's contract fails here"). The new reason must be added deliberately, and the metadata-outage path (`Metadata_unavailable_gives_a_bare_401_with_no_detail_leaked`) proven to log it, with no metadata URL, issuer or exception text in the record. A change of status or challenge shape would be a behaviour change | Low | M-2 | V16 (logging), V9.2 | M-2 |
| T374-13 | 0.6.0 start-up checks in real environments | D | A new start-up check refuses a configuration that Decisya's dev AppHost or published Compose stack uses, for example a trusted-root path or the loopback HTTPS relaxation. The Api then fails to start in an environment that no suite starts with 0.6.3 | Medium | M-2 (O-045's check list read against `AppHost.cs`, `ComposeStack.cs` and `docker-compose.yaml`; the #302 M-1 live dev check repeated on 0.6.3; the AppHost tests run) | V13, V9.2 | M-2 |
| T374-14 | Issuer rule after the wrapper change | S, D | The wrapper changes how discovery and keys are fetched. The #302 equality (authority = `iss`) still holds, but a back-channel or trust difference in the dev AppHost now fails closed as `key_source_unavailable` instead of working | Low | M-2 (live dev check: 200 through the BFF and no `auth.token.rejected` of **any** reason); the Api Keycloak suites unchanged | V9.2, V10 | M-2 |
| T374-15 | Lost controls in the swap | R, E | The guards keyed to Decisya's fixture type or file path are deleted or emptied with the fixture: the three `IntegrationCategoryTraitGuardTests` (a guard that finds no consumer fails, so it gets removed), the source scan for bind mounts and the Docker socket, and `KeycloakRealmFixtureSecretResolutionTests`. Green suite, fewer controls | Medium | M-5 (each one retargeted to the new fixture or to Decisya's glue; deletions listed with the control that replaces them) | V15.2, V13; SSDF PW.8.2 | M-5 |
| T374-16 | Known issue T-1 in `Ostium.Keycloak.Testing` (fixed in 0.7.1, D-023) | T, I | Decisya adopts 0.6.3 while a known defect in the same package is scheduled for 0.7.1. Its nature and severity are not in the inputs | Low (unknown, pending) | S-3 (Marco records what T-1 is and that Ostium lists no open High or Medium against 0.6.3 for the four packages; if T-1 is High or Medium and affects Decisya's use, stop) | SSDF RV.1.1 | S-3 |
| T374-17 | Advisory coverage | I | NuGetAudit never reports Ostium advisories (T164-18, T302-11) | Low | ADR-0019 decision 2 (Marco checks Ostium's open findings before each deployment); S-3 | SSDF RV.1.1 | Accepted (as #164) |

## Requirements for G4 and before merge

Five MUSTs, all **fix-now**.

- **M-1. One version, signed values, checked before any code runs (T374-01, T374-02, T374-03; Done-when 1).**
  - **Pins.** The four `Ostium.*` pins in `Directory.Packages.props` are 0.6.3, and nothing else in that file changes without being listed. `Testcontainers.*` stay at the central pins (4.16.0). If `Ostium.Keycloak.Testing` needs a higher version (NU1605 or NU1608) or brings a new package id, G4 stops for Marco's approval with a one-line justification (core rule).
  - **Order on Marco's host:**
    1. restore with `--force-evaluate` through the repository's `NuGet.config` (no source option, no suppression);
    2. compare every `Ostium.*` `contentHash` in every `packages.lock.json` with the signed 0.6.3 values, by script and character for character. The lock files to cover are Api, Api.Tests, ArchitectureTests and ContractTests, plus the new Keycloak.Testing entries in Identity.Tests, Api.Tests and Bff.Tests;
    3. only then build or test the branch.
  - **Constants.** Transcribe the values for `OstiumSupplyChainTests.SignedContentHashes` from the lines of the signed `docs/releases/0.6.3/ostium-0.6.3.checksums`, as O-051 quotes them, **never from a regenerated lock file**. G4 records that it did so. The resolved-version check, `test_build_policy.py`'s `test_ostium_pins_are_exactly_0_5_1` and the `Directory.Packages.props` and `keycloak` skill text move to 0.6.3 and four packages.
  - **Package contents.** G4 lists the top-level folders of the restored `ostium.keycloak.testing/0.6.3` package (`lib/`, `sbom/`, the README …) and its declared dependencies. Any `build/`, `buildTransitive/`, `tools/`, `analyzers/` or `contentFiles/` folder stops G4 for Marco.
  - **Checks.** `dotnet restore --locked-mode` passes. `dotnet list package --vulnerable --include-transitive` shows no High or Critical. `NuGet.config`, `.github/allowed-signers/ostium` and `.gitattributes` are not in the diff.
  - **Marco's A3 check.** Marco runs Ostium's check script with `--version 0.6.3` and `--expect-fingerprint <value>`, on his own branch, against the PR head after a locked restore. `<value>` comes only from his three-source comparison; today's expected value is `SHA256:rRaNoF/hJgpjYhrZ61pZ7jnRdOnQYYvDo/eEZpWCctI`, and anything else means stop under A5. The block shows all four packages locked (no `INFO not locked` for `Ostium.Keycloak.Testing`) and ends in `RESULT: PASS`. It names the checked commit, and no later commit touches `NuGet.config`, `Directory.Packages.props`, `Directory.Build.*`, `**/packages.lock.json`, `**/*.csproj` or `.github/allowed-signers/**` (the #164 and #302 binding rule). G7 does not mark the PR body ready without the block.
  - **Report state (A4).** G4 records whether the 0.6.3 checksums file has a `file` line (an ASVS report). It updates the Ostium row of `docs/compliance/standards-register.md` and NFR-59 to 0.6.3, with the gap open or closed.
- **M-2. The 0.6.x Jwt changes keep Decisya's host-level proof intact (T374-11 to T374-14).**
  - **Change list.** G4 records the change list of the four packages for 0.6.0 to 0.6.3 from O-045, O-051 and the signed release material (data), and the whole public surface of `Ostium.Keycloak.Testing` that Decisya will use. Two kinds of change return the issue to G3 before merge:
    - any Jwt behaviour change beyond the three items in O-045, such as the status code, the challenge, the event id or name, the log fields or the options;
    - any start-up check that Decisya's configuration does not already meet.
  - **Test seam.** Decisya's test hosts substitute keys and metadata only through a seam that `Ostium.Authentication.Jwt.Testing` 0.6.x documents and that keeps Ostium's wrapper and start-up checks in force. A blanket `PostConfigure` that replaces the wrapped `ConfigurationManager` must go, if the README says it bypasses the wrapper. No test and no `src/` code switches a start-up check off or adds an option to do so. If no such seam exists, stop and report a supplier gap through the exchange (Marco approves the text). Do not work around it.
  - **New reason.** `TokenRejectionEventTests.ClosedReasons` gains `key_source_unavailable` as a literal. The metadata-outage test also asserts exactly one `auth.token.rejected` record with `Reason=key_source_unavailable`, assuming O-045 says that path logs it (G4 records the source sentence). It keeps the bare 401 and empty body, and the record contains neither the issuer, the metadata address nor exception text. That assertion is also the proof that the wrapper sits in the test host's path: a stripped wrapper would log no such reason.
  - **Unchanged rows.** Every existing catalogue row and the #164 pinned-options test keep their expectations. If one differs on 0.6.3, G4 stops and reports a supplier defect (as in #164 and #302). It never adapts a test to make it pass.
  - **Start-up checks against real configuration.** G4 compares O-045's start-up checks with the Api configuration in `src/Decisya.AppHost/AppHost.cs`, `src/Decisya.AppHost/Deploy/ComposeStack.cs` and `deploy/compose/docker-compose.yaml`, and records the result per check. A needed configuration change in Compose or the AppHost goes back to G3.
  - **Issuer rule, live (#302 M-1 repeated on 0.6.3).** Marco or the main session starts the dev AppHost, signs in through the BFF as `dev-alice` and calls `/api/whoami` through the BFF, unmocked. The evidence records:
    - a 200;
    - no `auth.token.rejected` record of any reason in `decisya-api`'s logs;
    - `Api__Jwt__Authority` equal to the discovery `issuer` (scheme and port, and the word "equal"; never a token).

    The Api Keycloak suites and `AdminMfaProductionRealmTests` pass with no change to their expectations.
- **M-3. The fixture behaves on the host and in CI as Decisya's did (T374-04 to T374-08; Done-when 2).** G4 reads the `Ostium.Keycloak.Testing` README and the configuration of the containers the fixture builds. It records each of the following, and adds a test where marked:
  1. **Image.** The Keycloak image is `ContainerImages.Reference(KeycloakRegistry, KeycloakImage, KeycloakTag, KeycloakSha256)`, passed explicitly at every call site, with `@sha256:`.
     - *Test (Unit, no Docker):* for each fixture configuration Decisya uses, the configured image equals that reference and contains `@sha256:`.
     - A fixture default image is never relied on. If the fixture can start without an explicit image, the Decisya wrapper or test makes that a failure.
     - Any other container the fixture starts is listed. It is pinned by digest from `ContainerImages`, or it is a Testcontainers infrastructure container already present today (Ryuk), recorded with its version.
  2. **Mounts and Docker hygiene.**
     - No bind mount and no Docker socket in the Keycloak container. *Test:* the built container configuration has no bind mounts, replacing the source scan of `KeycloakRealmFixture.cs` (see M-5).
     - No `WithReuse`, no fixed container name, and no cleanup outside the fixture's own Testcontainers session.
  3. **Lazy start.** `InitializeAsync` of every `AssemblyFixture` starts no container and resolves no secret.
     - Proof: the unit filters (`--filter-not-trait "Category=Integration" --filter-not-trait "Category=AppHost"`) pass for Identity.Tests, Api.Tests and Bff.Tests with `CI=true` and the two `DECISYA_*` variables unset, and start no container (`docker ps` before and after shows no new Decisya container).
     - If Ostium's fixture starts eagerly, Decisya keeps a thin lazy wrapper. It does not export the secrets to the unit step.
  4. **Secrets.**
     - The admin password is random per run, never `admin`.
     - The realm placeholders come from `DECISYA_BFF_CLIENT_SECRET` and `DECISYA_DEV_USER_PASSWORD`, with the three branches of #17 G3 item 1: host fallback random and valid under `RealmSecretRules`; unset in CI fails, naming the variable; set but invalid fails everywhere, with the value never in the message or in `ToString()`.
     - Bff.Tests' and Api.Tests' current resolvers apply no `RealmSecretRules` check (Api) or have their own rules (`TestSecrets.ResolveOrFail`). Each keeps at least its current rule.
     - One Integration run with canary values (`Canaries.SecretShaped`) for both variables. Afterwards, no canary appears in the TRX files, the test output or any captured container log.
  5. **Realm and configuration.**
     - Only `deploy/keycloak/decisya-realm.json` is imported. No realm or user is bundled with the package.
     - Keycloak's environment variable names, command and arguments, exposed ports and imported files are recorded for one container before (the `main` fixture) and after. Any difference is listed and justified, and a difference that changes Keycloak's behaviour (features, hostname, `start-dev` options, health) returns to G3.
- **M-4. The project graph and CI follow a decision, not a workaround (T374-09, T374-10; D-1).**
  - G4 does not add `Ostium.*` to `Decisya.Identity.Tests` until Marco has decided D-1.
  - **If D-1 (a):**
    - `realm-guard` gets `permissions: { contents: read, packages: read }` and a separate step that runs `dotnet restore tests/Decisya.Identity.Tests/Decisya.Identity.Tests.csproj --locked-mode`, with `NuGetPackageSourceCredentials_ostium` on that step only (the `deploy-guards` pattern).
    - The test step adds `--no-restore` and carries no credential.
    - The job keeps no `needs`, no `if` and no `continue-on-error` (`test_ruleset.py`).
    - The `realm-guard` row in `docs/architecture/ostium-jwt-switch.md` is updated in the same PR.
  - **`OstiumSupplyChainTests`.**
    - `The_BFF_and_the_identity_tests_have_no_Ostium_entry_in_project_or_lock_file` is narrowed, not deleted. `src/Decisya.Bff` stays free of `Ostium.*`. Identity.Tests and Bff.Tests may hold only `Ostium.Keycloak.Testing` and what it pulls in transitively, listed by id. No `Ostium.Authentication.*` and no `Ostium.Bff`.
    - A new fact mirrors `Only_test_projects_reference_the_Ostium_test_kit` for `Ostium.Keycloak.Testing`: only projects under `tests/` reference it, and no lock file under `src/` contains it.
    - `Under_src_only_Decisya_Api_references_an_Ostium_package` stays unchanged.
  - **CI scope.** No new job, no change to another job's permissions, no cache.
- **M-5. No behaviour change, proven by counts and by kept controls (T374-08, T374-15; Done-when 2 and 3).**
  - **Baseline.** Run on a `git archive` copy of `origin/main` `1497c1f` in the scratch work folder (never `git stash`), with locked restore and Docker otherwise idle (shared engine: one project at a time). Record, per project and category (Unit or Architecture, Integration, AppHost), the total, passed, failed and skipped counts and the list of fully qualified test names. The projects are Identity.Tests, Api.Tests, Bff.Tests and AppHost.Tests.
  - **Branch.** The same runs, the same recording.
    - The name lists are equal, except for tests of Decisya's fixture internals that move with the code. Each of those is listed with the test that now holds its control.
    - Counts differ only by those listed tests and by the M-2, M-3 and M-4 additions.
    - Failures that also appear on the baseline (the #302 AppHost Keycloak start timeouts) are recorded as environmental, with the Keycloak augmentation time.
  - **Retargeted, not deleted.**
    - The three `IntegrationCategoryTraitGuardTests` find at least one consumer of the new fixture type (or Decisya's wrapper) and still require the Integration trait.
    - The bind-mount and socket check moves to the container-configuration test (M-3.2).
    - The three branches of `KeycloakRealmFixtureSecretResolutionTests` run against whatever resolves the secrets now.
  - **Unchanged and still in Decisya.** These Decisya-owned content tests keep their expectations: `RealmConfigurationTests`, `BffLoginFlowTests` (Identity and Bff), `DevRealmAcrValuesTests`, `TenantSelfEditTests`, `RealmReimportTests`, `PlaceholderSubstitutionRegressionTests`, `ProductionRealm*`, `Production/*` and `ContainerImageParityTests` (image rows).
    - The block-3 frozen files are not in the diff: `RealmGuard.cs`, `RealmGuardTests.cs`, `RealmExportFileTests.cs` and `ScanExclusionsTests.cs`.
    - `ProductionKeycloakStack.cs` and its linked copies are not in the diff.
    - `src/` shows no change, apart from comments if needed. The Api composition is the M-2 exception, and only if O-045 requires it.
  - **Traits.** Every test class that carries a `Category` trait on `main` carries the same value on the branch (a scripted comparison of class name and trait).

### SHOULD

**Fix-now (Low, a few lines in files the PR changes):**
- **S-1 (Done-when 3; CLAUDE.md "every test class carries a Category trait").** These classes have no `Category` trait today, and the PR edits them under M-5: `IntegrationCategoryTraitGuardTests` in Identity.Tests, Api.Tests and Bff.Tests, and `KeycloakRealmFixtureSecretResolutionTests`, or its successor. Add `[Trait("Category", "Unit")]`, as `Decisya.Modules.Ledger.Tests` already does. This leaves the unit-lane counts unchanged (they run under the not-Integration filter either way); the M-5 count comparison notes it.
- **S-2 (T374-07).** If the fixture exposes container logs, the Integration runs keep them only in memory or the test output. An upload of test artifacts in CI is not added here.

**Before deployment (as #302 S-3):**
- **S-3 (T374-16, T374-17).** In the PR evidence, Marco records:
  - what T-1 in `Ostium.Keycloak.Testing` is, with its severity;
  - that Ostium lists no open High or Medium finding against 0.6.3 for `Ostium.Authentication.Jwt`, `.Jwt.Testing`, `Ostium.Backchannel` or `Ostium.Keycloak.Testing` (ADR-0019 decision 2).

  If T-1 is High or Medium and touches what M-3 checks (images, mounts, secrets, cleanup), G4 stops and Marco decides.

**Backlog (#243):** none new.

## Decisions for Marco

- **D-1. How `realm-guard` restores once Identity.Tests depends on `Ostium.Keycloak.Testing` (finding 1, T374-09).** Decide before G4 changes Identity.Tests.
  - **(a) Give `realm-guard` feed read for restore only**, as `deploy-guards` already does: `packages: read`, a separate locked-restore step with the credential, and `--no-restore` on the test step (M-4).
    - Risk: the always-run required job now depends on the private feed being up, and it holds a package-read token on every event, fork PRs included (the A-003 residual already accepted for the other jobs).
    - Risk: #164 G2 D2 and Story 6 is reversed. The architecture note and the static test change in this PR.
  - **(b) Keep Identity.Tests feed-free and switch only Api.Tests and Bff.Tests in #374.** `KeycloakRealmFixture` then goes with block 3, which changes `realm-guard` anyway.
    - Risk: Done-when 2 ("Decisya's own Keycloak test fixture is gone") is not met, and the issue text changes. One Decisya fixture stays, so two fixture implementations run until block 3.
  - **(c) Move `RealmGuardTests` and the realm-guard cases into a feed-free project.**
    - Risk: it edits block-3 frozen files (ADR-0019: switched, not patched) and ruleset-pinned paths (`test_realm_guard_trigger.py`, `test_settings_adoption.py`). That is out of proportion for this issue.
  - **Recommendation: (a).** It matches an existing, reviewed pattern (`deploy-guards`), keeps the issue's Done-when, and keeps the credential off any step that runs PR code. The design note foresaw this change ("then this row changes"). G6 checks the M-4 form.
- **D-2. Which fixtures #374 replaces.** ADR-0019 decision 2 puts all three fixtures in block 2, `KeycloakBffFixture` included, although the BFF itself is block 4 and frozen. The Done-when uses the singular ("Decisya's own Keycloak test fixture").
  - Recommendation: all three in #374, subject to D-1. Switching Bff.Tests adds `Ostium.Keycloak.Testing` to `tests/Decisya.Bff.Tests` only, never to `src/Decisya.Bff` (M-4 keeps that apart).
  - Risk: Bff.Tests runs serialized (`ParallelMode.None`) because of Keycloak login races. A fixture with different start or session behaviour can bring back the race, so M-5's count comparison covers Bff.Tests Integration.
  - `ProductionKeycloakStack` is not a block-2 fixture and stays (recorded, no decision needed).

## Checks the orchestrator and Marco make

| When | Who | Check |
| --- | --- | --- |
| Before G4 edits a project | Marco | D-1 and D-2 |
| G4 | main session | M-1: pins, ordered restore, hash comparison before the first build, constants from the signed file, package contents, locked restore, vulnerable-package check, A4 state |
| G4 | identity-dev / platform-dev / backend-dev by path | M-2 test-seam and `key_source_unavailable` rows; M-3 image, mount, lazy-start and secret tests; M-4 static tests; M-5 retargeted guards; S-1 traits |
| G4 | main session, Marco running the AppHost if he prefers | M-2 live dev check; M-5 baseline and branch runs (shared Docker, one project at a time, bounded) |
| G6 | security-reviewer | MUSTs against the diff: no `ConfigurationManager` blanket replacement that strips the wrapper; no start-up check disabled; `realm-guard` form per D-1; no `src/` reference to `Ostium.Keycloak.Testing`; frozen block-3 files and `ProductionKeycloakStack` untouched; the `RESULT` block present and bound to the head |
| Before merge | Marco | A3 with `--version 0.6.3 --expect-fingerprint` (four packages locked); S-3 |

## Proportion note

T374-10, T374-12, T374-14, T374-16 and T374-17 are recorded for completeness. The MUSTs come from T374-01 to T374-09, T374-11, T374-13 and T374-15. The threat-model skill asks for the artifact path to be recorded under G3 in the manifest. This gate was told not to edit the manifest, so the orchestrator records it.

## Addendum 2026-12-03: logging check and the Wolverine log floor order

- **Why this returns to G3.** M-2 says that a start-up check Decisya's configuration does not already meet returns the issue to G3. G4 step 4 found one: `JwtLoggingSetupCheckCompositionTests.The_production_composition_raises_no_logging_setup_check_warning` fails on the production composition with one Warning, `Check=filtered_category_enabled`.
- **Change assessed (not yet made).** This is Marco's decision (A), 2026-12-03. `WolverineLogFloor` is registered **before** `AddDecisyaApiAuthentication` (`Program.cs:37`) instead of inside `AddDecisyaMessaging` (`Program.cs:40`), for example by a separate `AddDecisyaMessagingLogFloor()`. It stays an `IPostConfigureOptions<LoggerFilterOptions>`, so Ostium's block then sees the `Console` and `OpenTelemetry` provider names and adds per-provider level-None rules for them.
- **Inputs (read as data).**
  - Manifest `docs/ai/pipeline/374.md`: G4 step 4, the M-2 finding and decision (A).
  - `src/Decisya.Api/Program.cs` and `src/Decisya.Api/Messaging/DecisyaMessagingExtensions.cs` (the floor, lines 138-176).
  - `tests/Decisya.Api.Tests/Authentication/JwtLoggingSetupCheckCompositionTests.cs`, `tests/Decisya.Api.Tests/Messaging/MessagingRuntimeTests.cs:259-290` and `tests/Decisya.Api.Tests/Messaging/MessagingHost.cs`.
  - The `Ostium.Authentication.Jwt` 0.6.3 README, sections "Logging" and "Logging setup check at start-up".
  - #231's S-05 in `231-wolverine-tenant-safety.md`.
  - A search of `src/Decisya.Api` and `src/Decisya.ServiceDefaults` for `LoggerFilterOptions`, `AddFilter`, `SetMinimumLevel` and `ClearProviders`. The only `IPostConfigureOptions<LoggerFilterOptions>` in Decisya's code is the floor. `ServiceDefaults` only calls `ClearProviders`.
- Reviewer: security-reviewer agent, 2026-12-03. No `.env` file or user-secrets were read. Working tree: only the manifest is modified.

### Assessment

1. **Configuration cannot lower the floor after the move.** `Logging:LogLevel:*` and `Logging:<Provider>:LogLevel:*` become rules through `IConfigureOptions<LoggerFilterOptions>`, and so do `AddFilter` and `SetMinimumLevel`. The options factory runs every `Configure` before any `PostConfigure`, on a reload too. So the floor's first loop still sees, and raises, every configured `Wolverine*` or `JasperFx*` rule below Warning. Its second loop still adds the Warning rules for null, `Console` and `OpenTelemetry`. #231 S-05/T-14 is about configuration, and that holds.
2. **The floor is no longer the last `PostConfigure` (new exposure, Low).** Today two kinds of registration come before the floor and run before it: Ostium's block, and everything `AddWolverine` registers (`DecisyaMessagingExtensions.cs:61`, before `:64`). After the move, both run after the floor.
   - Ostium's block adds level-None rules for two `Microsoft.*` prefixes only. Rule selection matches by category, so those rules cannot change a `Wolverine*` or `JasperFx*` logger.
   - Whether WolverineFx 6.39.1 or JasperFx registers a `PostConfigure` on `LoggerFilterOptions` is **not known**. This review did not read package code. If either does, that code would now run after the floor, and the floor's first loop would not see the rules it adds.
   - The module registrations (`Program.cs:42-48`) already ran after the floor. Their exposure does not change.
   - Today nothing **prevents** a later `PostConfigure` from lowering the floor, and nothing **detects** it on the production composition: `The_Warning_floor_holds…` runs on `MessagingHost`, not on `Program`. M-6 and M-7 close this as a detection control.
3. **The token-log filter gets stronger.** The block gains per-provider None rules for `Console` and `OpenTelemetry`, so the T164/T302 logging rows hold with a stricter rule set. The check sees no rule that lets a filtered category through. `In_the_production_composition_no_provider_receives_JwtBearer_or_IdentityModel_records` already passes and stays a control.
4. **A new ordering dependency that a later change could break.** Two changes would return the warning:
   - moving the floor back after `AddDecisyaApiAuthentication`, for example while tidying `Program.cs`;
   - adding any provider-named `PostConfigure` after Ostium's block.

   Neither reopens the token categories: provider-specific rules for other categories do not match them, as the passing test shows. But the start-up warning would come back on every production start, and a warning that fires every time trains operators to ignore it. A real `filtered_category_enabled` from a diagnosis rule left in production would then go unnoticed. Without a test, nothing catches this (M-6).
5. **The easy workarounds weaken the control.** Each of these would also turn the red test green, and each hides a real future warning, which removes the detection control for token content in logs (Medium if done):
   - filtering the `Ostium.Authentication.Jwt` category above Warning;
   - removing `JwtLoggingSetupCheck` from the hosted services;
   - asserting the warning away in the composition test.

   M-8 forbids them.
6. **`MessagingHost` does not use `Program`.** It calls `AddDecisyaApiAuthentication` and then `AddDecisyaMessaging` (`MessagingHost.cs:76-90`). If the floor leaves `AddDecisyaMessaging`, the #231 floor test silently loses the floor and fails. If someone fixes that by editing the test's assertions, the control is weakened. M-7 keeps the floor reachable and the assertions unchanged.

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T374-18 | `LoggerFilterOptions` post-configure order: floor before the block and before `AddWolverine` | I, T | A `PostConfigure` registered after the floor (Wolverine/JasperFx internals not checked here, or a future module) adds or lowers a `Wolverine*`/`JasperFx*` rule that the floor no longer sees. Envelope detail then reaches the sinks (#231 T-14) | Low | M-6 (the ordered post-configure list is pinned on the production composition); M-7 (the floor is proven on the production composition) | V16 (logging), V13 | M-6, M-7 |
| T374-19 | Order regression: the floor moved back, or a provider-named `PostConfigure` after the block | R | `filtered_category_enabled` returns on every production start. Operators get used to it, and a real diagnosis rule left in production goes unnoticed. This is a detection loss; no token record reaches a sink | Low | M-6 (the composition test is the regression guard) | V16 | M-6 |
| T374-20 | Hiding the warning instead of meeting the check | I, R | The category filtered, the check removed, or the test assertion changed. The red test turns green and a real token-category re-enable later warns nobody | Medium (if done) | M-8 | V16, V13 | M-8 |

### Verdict

**PASS-WITH-NOTES, unchanged.** The verdict line at the top stays. Decision (A) does not weaken #231's floor against configuration, and it makes the token filter stricter. The new ordering dependency and the unverified Wolverine/JasperFx post-configure exposure become detection controls through the three MUSTs below, all **fix-now**. No High or Medium flaw was found in unchanged code.

### MUSTs for G4 (fix-now)

- **M-6. Pin the order and the resulting rule set on the production composition (T374-18, T374-19).**
  - **Warning test.** `JwtLoggingSetupCheckCompositionTests.The_production_composition_raises_no_logging_setup_check_warning` turns green with its assertion unchanged (no check record at all). It stays on `ApiTestFactory`, that is the real `Program`, in Production.
  - **Order test.** A test on the same composition resolves `IEnumerable<IPostConfigureOptions<LoggerFilterOptions>>` in registration order. It asserts that the list is exactly the pinned list:
    - the floor comes before Ostium's block;
    - every other entry is named and justified in the test;
    - an added entry fails the test.

    G4 records the list, including any entry that WolverineFx or JasperFx contributes. If such an entry exists and comes after the floor, G4 shows that it does not touch the `Wolverine*` or `JasperFx*` categories, or stops and reports to G3.
  - **Rule set.** The same test asserts that the effective rule set holds a level-None rule for `Microsoft.AspNetCore.Authentication.JwtBearer` and for `Microsoft.IdentityModel`:
    - with no provider;
    - for `Console`;
    - for `OpenTelemetry`.
  - **Comments.** The comment at `Program.cs:39-40` and the new method's XML doc say the floor must stay before `AddDecisyaApiAuthentication`, and why. The floor's summary changes from "after every other configuration" to "after every `Configure`, before Ostium's block", so the text no longer claims more than the code does.
- **M-7. The floor's guarantee is unchanged and proven where the order changed (T374-18).**
  - **Floor body.** The body of `WolverineLogFloor` is unchanged: `Providers`, `Categories`, the raise loop, the add loop, and still an `IPostConfigureOptions<LoggerFilterOptions>`.
  - **#231 test.** `MessagingRuntimeTests.The_Warning_floor_holds_for_the_Wolverine_and_JasperFx_categories_whatever_the_configuration_says` keeps its configuration and assertions, and passes.
  - **No silent loss.** A host that calls only `AddDecisyaMessaging` must not lose the floor without anyone noticing. Either:
    - `AddDecisyaMessaging` still ensures the floor idempotently (`TryAddEnumerable`, so the earlier registration wins and nothing is duplicated); or
    - `MessagingHost` mirrors `Program`'s new order, with the change limited to the call order.
  - **Same proof on `Program`.** The same lowering configuration as `MessagingRuntimeTests.cs:266-272` is applied to the `ApiTestFactory` Production host. The same five categories log nothing at Information or Debug and still log at Warning. The `Decisya.Control` check confirms the configuration took effect. This is what proves #231 S-05 on the composition whose order changed.
  - **Token test.** `In_the_production_composition_no_provider_receives_JwtBearer_or_IdentityModel_records` passes unchanged.
- **M-8. Meet the check; do not switch it off (T374-20; this repeats M-2's "no start-up check switched off" for this case).**
  - None of the following is in the diff:
    - a filter on the `Ostium.Authentication.Jwt` category;
    - a removal or replacement of `JwtLoggingSetupCheck` or of `ILoggerFactory`;
    - a change to `A_provider_specific_Trace_rule_is_reported_once_as_filtered_category_enabled`.
  - `WolverineSurfaceTests` still pins `JwtLoggingSetupCheck` among the hosted services.
  - **Allowed `src/` diff for this change:** `Program.cs` (registration order and its comment) and `DecisyaMessagingExtensions.cs` (registration entry point and doc). No change to `appsettings*.json`, the AppHost or Compose.

**Backlog (#243):** none. G6 checks M-6 to M-8 against the diff.
