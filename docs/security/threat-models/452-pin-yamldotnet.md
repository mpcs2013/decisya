<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #452 -->
# Threat delta: central YamlDotNet 18.1.2 pin, GHSA-r5w3-c3gf-w53h (issue #452)

- **Scope.** One new central line, `<PackageVersion Include="YamlDotNet" Version="18.1.2" />` (`Directory.Packages.props:109-113`, commit `a2b5a77`), and the two lock entries it implies (`src/Decisya.AppHost/packages.lock.json`, `tests/Decisya.AppHost.Tests/packages.lock.json`: `Transitive` 18.1.0 becomes `CentralTransitive` 18.1.2). No new id enters any lock file. Branch `issue/452-pin-yamldotnet`, `git diff --name-only origin/main...HEAD` after `git fetch origin`: those three files plus `docs/ai/pipeline/452.md` and `docs/security/reviews/452.md`. `git status --porcelain` is empty.
- **Inputs.** Manifest `docs/ai/pipeline/452.md` (G0, "G3 un-skipped", G4 evidence `:33-60`), the G6 combined review `docs/security/reviews/452.md`, ADR-0014 item 4 (`docs/adr/0014-ci-supply-chain-pinning.md:40`), `.github/dependabot.yml:17-36`, `.github/workflows/ci.yml:590-638` (`deploy-guards`). All read as data.
- **Dependency audit (the orchestrator's evidence; I did not run it).** As recorded in the manifest (`:57-58`) and in G6 (`:8`): locked restore exit 0 with no NU1903; `dotnet list package --vulnerable --include-transitive --no-restore` at `a2b5a77` shows no vulnerable package in all 39 projects and no YamlDotNet row. Before the pin: YamlDotNet 18.1.0, High, GHSA-r5w3-c3gf-w53h, in Decisya.AppHost and Decisya.AppHost.Tests only.
- **Level.** ASVS 5.0 L2, mapped at section level as in #404: V15.1/V15.2 (component inventory, dependency integrity and patching), V13.2 (build and deploy configuration).
- **Reviewer.** security-reviewer agent, 2026-12-22. Mode: G3 threat delta, written after G4 and G6 (ruling below). I did not read the advisory text, so this review does not depend on it. Its effect is taken from the upstream diff recorded at G4: `YamlDotNet/RepresentationModel` node hashing, plus one test.

## Verdict

**PASS-WITH-NOTES.** No High threat and no open Medium. All three MUSTs are met or can be checked on the PR. The notes are two rulings (order and tier) and two SHOULDs. Nothing here changes the G6 PASS.

## Rulings

| Question | Ruling |
| --- | --- |
| **G3 written after G4 and G6** | **Accepted for this change, and not a precedent.** A threat delta comes before code so that its MUSTs can shape the change. Here the change is one exact version of an id already in the graph, at the first fixed release. There was no design choice to shape. The checks a G3 written before code would have asked for (registration, range, provenance, and that the restored package is byte-identical to the verified one) were run before any edit and are recorded at G4 (`452.md:35-46`). G6 then checked the result. G6 does not need to be re-run: each MUST below either was checked by G6 or is the PR-CI condition G6 already set (G6 merge condition 2). For a package id that is new to the graph, G3 still runs before G4. |
| **Light tier with a G3 artifact** | **Light stays.** The Full-tier criterion "a new third-party package" covers a new id entering the graph, and none enters here. `gates.py` reads the new central line as a new package, and the issue skill's tier rule (`.claude/skills/issue/SKILL.md:51`) then adds G3 whatever the tier. G3 now has its own artifact, and G6 had its own already. So for the `dependency` class, the gate set is the one Full would require (G0, G3, G4, G6, G7). The light-tier BLOCK rule therefore does not apply. The `G3 N/A` line has been removed from the G6 file, so only one G3 verdict exists. |

## Data flow and trust boundaries (delta)

```mermaid
flowchart LR
  NG(["nuget.org: YamlDotNet 18.1.2 (external, 2 days old, no dependencies)"])
  subgraph DEV["Developer host / CI runner (trusted build boundary)"]
    LR["locked restore: contentHash tICOyA2d...98w== in 2 lock files"]
    AH["Decisya.AppHost: Aspire 13.6.5 hosting (dev orchestration, DCP kubeconfig via KubernetesClient)"]
    PUB["AppHost publish: writes deploy/compose/docker-compose.yaml"]
    DG["deploy-guards (required): fresh publish == committed compose"]
  end
  IMG(["Release images: Api, Bff, migrator (no YamlDotNet in their lock files)"])
  NG -- "B1: restore, cooldown not applied (security update)" --> LR --> AH --> PUB --> DG
  DG -. "committed YAML only; no YamlDotNet at runtime" .-> IMG
```

YamlDotNet runs only inside the build boundary: in the AppHost during local orchestration, in its tests, and in the Compose publish. What reaches the deployed stack is the committed `docker-compose.yaml`, which is text. No release image carries the assembly: a Grep of every `packages.lock.json` under `src/` and `tests/` finds YamlDotNet only in the two AppHost lock files. The YAML it handles is written from the AppHost model or generated locally (DCP's kubeconfig), never taken from a user or a network peer.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T452-01 | B1, nuget.org to restore | T | The 2-day-old release has been hijacked, and the 7-day cooldown that would give time to notice is not applied | Medium | ADR-0014 item 4 exempts security updates from the cooldown. G4 provenance: the nupkg SHA-512 equals the catalog `packageHash`, `dotnet nuget verify --all` passes (NuGet.org repository signature), the catalog commit is upstream tag `v18.1.2`, upstream `v18.1.1...v18.1.2` is 2 commits in 5 files (RepresentationModel plus a test), the package has no dependencies, and the restored copy is byte-identical. The lock `contentHash` plus locked restore keep it exact (M-1). Exposure is limited to the build boundary. Residual: a repository signature proves that nuget.org ingested the package, not who wrote it | V15.2 | Mitigated |
| T452-02 | AH, YAML parsing | D | The advisory's flaw (RepresentationModel node hashing) is triggered by crafted YAML | Low | The pin moves to the fixed 18.1.2 with no audit suppression. The AppHost handles no YAML from outside (see the data flow) | V15.2 | Mitigated |
| T452-03 | PUB to deploy | T | 18.1.2 changes the publish output, so the deployed Compose file drifts silently | Low | The required `deploy-guards` drift check (`ci.yml:626-638`) compares a fresh publish byte for byte with `deploy/compose/docker-compose.yaml` on every PR (M-2) | V13.2 | Verify on PR |
| T452-04 | Pin lifetime | T / E | The pin outlives its reason, hides a later advisory or holds Aspire below a version it needs | Low | NuGetAudit `all` plus the CI vulnerable-packages step still report any later advisory on the pinned version. If an Aspire update needs a higher YamlDotNet than the pin, restore fails with NU1109 instead of silently using the lower version. Dependabot's nuget entry has no `ignore` for YamlDotNet, so bumps arrive as PRs (`dependabot.yml:17-36`). The removal condition is written next to the pin (M-3) | V15.1, V15.2 | Mitigated |

## MUSTs

| Id | Requirement | Status |
| --- | --- | --- |
| M-1 | The pin is exact and enforced: YamlDotNet 18.1.2 appears with hash `tICOyA2d...98w==` in exactly the two AppHost lock files and in no other lock file. Restore is locked. No `NuGetAuditSuppress`, `NoWarn` or `WarningsNotAsErrors` is added | **Met** (G6 rulings "Lock diff" and "ASVS V15.2"; Grep above) |
| M-2 | On the PR's own CI run: no NU1903, no YamlDotNet row in "Vulnerable packages", and every required check green, including `deploy-guards` (the Compose drift check) and `apphost-tests` | **Verify at G7** (same as G6 merge condition 2) |
| M-3 | The removal condition is recorded next to the pin ("Drop the pin once Aspire resolves 18.1.2 or later on its own"), and Dependabot is not stopped from proposing YamlDotNet updates | **Met** (`Directory.Packages.props:109-112`; `dependabot.yml` has no YamlDotNet `ignore`) |

## SHOULDs

- **S-1.** At the next Aspire bump, check the AppHost lock without the pin. If Aspire resolves 18.1.2 or later on its own, drop the line in that same PR, as the comment says. No new issue is needed. The bump PR carries the check.
- **S-2.** Record in the manifest the AppHost, Integration, `.claude` and `deploy` suites on `a2b5a77`, each with its exact command and result (G6 merge condition 1). This review relies on that record and does not repeat the condition.

## Findings

None. Backlog #243: no new item.
