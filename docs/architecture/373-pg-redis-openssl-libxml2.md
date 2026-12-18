# Architecture note: the Postgres pin moves to the Alpine-qualified tag `18-alpine3.24`; ADR-0007 amendment 2026-12-12 (issue #373)

- Written 2026-12-12 by architect (G2). Marco withdrew the G2 skip on 2026-12-12 (manifest, "Re-check decisions", F-3 / G2: "A pattern").
- Inputs, read as data: `docs/ai/pipeline/373.md` (the bullets "Upstream on 2026-12-12", "Route decision, replacing D-1", "G3 re-check (2026-12-12)" and "Re-check decisions"); `docs/security/threat-models/373-pg-redis-openssl-libxml2.md`, section "Re-check 2026-12-12" (F-3, F-4, S-1, N-1 to N-4, T373-08, T373-10); ADR-0007; ADR-0015 amendment item 3; `src/Decisya.AppHost/ContainerImages.cs` :13-50; `tests/Decisya.Identity.Tests/ContainerImageParityTests.cs` :201-232; the users of `ContainerImages.PostgresTag` under `tests/`; `.github/dependabot.yml` :72-94; `.claude/boundaries.json`.

## Scope

- **In scope:** the change of the Postgres tag from `18-alpine` to `18-alpine3.24` (D-5), which ADR-0007 treats as an image change (decision outcome; consequence "an image change is an ADR change … only digests bump freely"). It needs an ADR-0007 amendment, and the test that encodes the old tag changes as the amendment says.
- **Out of scope:** the Redis pin `8.10.5-alpine` (D-6). It is a patch bump within the tag rule `^8\.\d+\.\d+-alpine$`, so ADR-0007's Redis rule and its test hold (G3 re-check answer 2). Also out of scope: the exceptions, the `test_stackctl.py` cap, the timing (D-7, D-8) and the scan evidence. Those belong to G3 and G4.
- **No product change.** No module, `*.Contracts` type, Wolverine message, endpoint, tenant data flow, authentication, session or trust boundary changes. The verdict is not N/A, because the change alters an ADR's decision and an architecture-level test that enforces it.
- Applicable ADRs: [0007](../adr/0007-portable-storage.md) (amended here), [0014](../adr/0014-ci-supply-chain-pinning.md) (digest pins, 7-day cooldown), [0015](../adr/0015-container-image-cve-scan-grype.md) (amendment 2026-10-06 item 3, same-tag premise), [0016](../adr/0016-phase-0-hosting.md) (nothing deployed), [0022](../adr/0022-image-scan-pr-delta-gate.md) (PR delta gate).

## C4 excerpt (the one Postgres reference and its copies)

```mermaid
flowchart LR
  ADR[/"ADR-0007 + amendment 2026-12-12<br/>tag: 18-alpine or 18-alpine3.n"/]
  CS[/"src/Decisya.AppHost/ContainerImages.cs<br/>PostgresTag = 18-alpine3.24<br/>PostgresSha256 = ac1095d3d8f1…"/]
  TI["Decisya.TestInfrastructure and test fixtures<br/>(linked constants)"]
  DF[/".devcontainer/engine/images.Dockerfile<br/>FROM …postgres:18-alpine3.24@sha256:…"/]
  PUB["AppHost publish"]
  DC[/"deploy/compose/docker-compose.yaml<br/>(generated)"/]
  PT["ContainerImageParityTests<br/>tag matches ^18-alpine(3\.\d+)?$"]
  SCAN["image_scan.py + Grype<br/>item 3 judged on 18-alpine3.24"]
  ADR -. "encoded by" .-> PT
  CS --> TI
  CS -- "parity" --> DF
  CS --> PUB -- "drift check" --> DC
  PT -- "asserts" --> CS
  CS --> SCAN
```

## Decisions

### D1. ADR-0007 amendment 2026-12-12 (Proposed; Marco accepts the text)

ADR-0007 gains a dated amendment, "Amendment 2026-12-12 (issue #373): the Alpine-qualified tag of the same Postgres image", a header pointer, and a status in the index.

**The decision in one paragraph.** The one Postgres image reference stays `docker.io/library/postgres:<tag>@sha256:<index digest>`, with `<tag>` either `18-alpine` or `18-alpine3.<n>`. The registry, the image, PostgreSQL major 18 and the Alpine distribution are fixed. It is still one reference for the AppHost, Testcontainers, the agent-sandbox image list and Compose, all moved in one PR and pinned by digest. Patch-qualified tags are excluded, because they freeze at the next minor release. A move between allowed tags is a pin change, not a new ADR, if four things hold:
- both candidate heads are scanned with the pinned Grype against the same database, the High and Critical rows are recorded, and G3 rules on the move;
- the chosen variant is listed in the official-images `library/postgres` listing at the commit and on the merge day (a dropped variant is a frozen tag, never pinned, and a pinned variant that drops out is moved in a follow-up);
- a move to another Alpine release records the `icu-libs` and `musl` versions of both heads, and plans a collation refresh for deployed databases if they differ;
- the two-way digest read, the provenance record and the 7-day cooldown apply unchanged, with no waiver.

The reason is #373's scans of 2026-12-12. The floating `18-alpine` moved to Alpine 3.25 with three unfixed High busybox 1.38 ids, while `18-alpine3.24` (same PostgreSQL 18.7 build line, Alpine 3.24.4) cleared every OpenSSL and libxml2 row and leaves one class (a) id. A major upgrade, another distribution or base, another registry or image, every other image and the Redis rule stay as they were.

- **Status.** The amendment is written as Proposed. Marco decided the direction ("A pattern"), but an agent does not record acceptance of a text. When Marco accepts it, the orchestrator sets the amendment's status line and the index row to Accepted, with his name and date. The #373 pin commit waits for that (G3 N-3).
- **This move under the new rule.** The #373 move from `18-alpine` (`b6972e11…`) to `18-alpine3.24` (`ac1095d3d8f1…`) stays within one Alpine release and one build line: `18/alpine3.24`, PostgreSQL 18.7 and Alpine 3.24.4 on both. So the collation check records equal versions (G4's N-2 confirms them). The content comparison is the 2026-12-12 scan set (3.25 head vs 3.24 head), and G3 ruled on it in the re-check. The listing check is N-1.

### D2. The test change the amendment permits (G4, not G2)

In `tests/Decisya.Identity.Tests/ContainerImageParityTests.cs`, the fact at :226-232 changes as follows:
- `ContainerImages.PostgresTag.Should().Be("18-alpine")` becomes `ContainerImages.PostgresTag.Should().MatchRegex(@"^18-alpine(3\.\d+)?$")`.
- `PostgresRegistry.Should().Be("docker.io")` and `PostgresImage.Should().Be("library/postgres")` stay as they are.
- The method is renamed, because "unchanged from the existing sandbox line" is no longer true. The new name follows the Keycloak and Redis facts beside it. Proposed: `The_Postgres_tag_is_18_alpine_or_an_alpine_3_n_variant_and_the_registry_is_docker_io`.
- Nothing else changes. The repository:tag equality facts (`images.Dockerfile`, the fixtures, the generated Compose file) already compare the constants with each other, and every other user of `PostgresTag` under `tests/` reads the constant, not a literal.
- Same commit as the pin change (`ContainerImages.cs`, `images.Dockerfile`, the regenerated `deploy/compose/docker-compose.yaml`), so the ADR, the test and the pin never disagree on a commit (T373-10).
- **Lane.** `tests/Decisya.Identity.Tests/**` belongs to platform-dev (and identity-dev) in `.claude/boundaries.json`. devops does not have it. So devops makes the pin, `images.Dockerfile`, Compose and `exceptions.json` changes, and platform-dev or the main session edits the test. The orchestrator routes. The regex is fixed here, so no design choice is left.
- Red/green check for G4: the renamed fact passes with `18-alpine3.24`, and it would also pass with `18-alpine`. It fails for `18`, `18-trixie`, `18.7-alpine3.24`, `19-alpine3.24` and `18-alpine3`. A local check of the regex against these strings is enough. No new test is required.

### D3. What does not change

- `image_scan.py`, `release_images.py` and `exceptions.json` semantics: the scan takes the tag from the constants, and item 3 resolves `library/postgres:18-alpine3.24` (G3 re-check answer 1).
- The Redis tag rule and its test, and the Keycloak, Caddy and collector pins.
- `.github/dependabot.yml`: the `/.devcontainer/engine` entry still bumps the digest within the pinned tag. A Dependabot PR that changes the Postgres tag touches `images.Dockerfile` only and fails parity, as any one-file Postgres change does today. No ignore rule is added.

## Consequences

- Good:
  - The Postgres pin can follow the better Alpine variant of the same build with one recorded comparison, not a new ADR.
  - ADR-0015 item 3 stays meaningful: a busybox 1.37.0-r32 rebuild for Alpine 3.24 arrives under `18-alpine3.24`.
- Bad:
  - **Frozen-tag residual (F-4, T373-08), full scope.** `18-alpine3.24` stops being rebuilt when docker-library drops Alpine 3.24. This is detection only: the listing is read at the commit and on the merge day (N-1), then at the next move. Nothing automated reads it in between, and the scheduled scan cannot see it. Until the next move, or until the 30-day span of an item-3 entry ends, a frozen pin can keep item-3 entries on a false premise. Item 3's 30-day cap is the only bound. Prevention would need an automated listing check in the scan. That is a backlog idea for #243 at G7 (Low), not a requirement of this PR.
  - Staying on a pinned `3.<n>` means a deliberate move at each Alpine release (about twice a year), with the comparison.
- **Breaking change:** none for code, data or users. `ContainerImages.PostgresTag` changes value. Local AppHost runs, Testcontainers and the sandbox pull another tag of the same build. The data directory format is unchanged (same major and same Alpine release), and nothing is deployed.
- **CLAUDE.md:** no project invariant changes (ADR-0007 is not one of the six), so no CLAUDE.md issue is needed.

## Boundaries and public surface

- Contracts types / messages (Wolverine): none added or changed.
- Public surface: none. `ContainerImages` is `internal` and linked as source into the test projects. Its member set is unchanged and only a constant's value moves.

## NetArchTest rules to add

None. No .NET assembly, module or reference changes. The ADR-0007 rule is enforced by the existing `ContainerImageParityTests` fact, changed as in D2.

| Rule | Assemblies | Test class |
| --- | --- | --- |
| none | none | none |

## Notes for the verdict (PASS-WITH-NOTES)

1. The ADR-0007 amendment is Proposed. Marco accepts the text before the pin commit (N-3). The orchestrator then sets both status entries to Accepted.
2. G4 changes the test exactly as D2 says, in the same commit as the pin, in a lane that holds `tests/Decisya.Identity.Tests/**`.
3. The frozen-tag residual is detection only (Consequences). The listing reads of N-1 are the only control in this PR.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #373 -->
