---
name: traceability
description: "Maps every Gherkin acceptance criterion of an issue, and every test its G3 review and its ADRs require, to the tests that prove it and records the result for gate G5. Use after implementation (G4) and whenever someone asks which tests cover a story."
---
# traceability

## Steps
1. Read the G1 requirements file named in `docs/ai/pipeline/<n>.md`; list every `Scenario:`. Read it only: it is
   G1's artifact, and G5 writes its own file.
2. List the tests the other gates require (the paths are in the manifest): each test the G3 artifact (the threat model or the security review) names under a MUST or a SHOULD, and each test an ADR lists under "Enforced by", for every ADR the G2 note cites or this issue adds or changes. Without a G3 artifact or a cited ADR, there are none.
3. List the tests with the project's test-listing command (it comes from the stack pack or the test-engineer addendum).
4. Map each scenario, and each required test from step 2, to one or more existing tests by name. One with no test: write the test (test-engineer) or mark it `manual` with a reason (for example, it needs a human visual check).
5. Write the G5 file at the path the manifest's G5 row names (`docs/traceability/<slug>.md`, the same `<slug>` as the
   requirements file), and link the requirements file from it:

```markdown
# Traceability: <the requirements file's title>

Requirements: [docs/requirements/<slug>.md](../requirements/<slug>.md)

## Traceability

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | A valid input is accepted | `InputTests.A_valid_input_is_accepted` | Unit |

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 MUST 2 | A token for another tenant is refused | `TenantTests.Another_tenants_token_is_refused` | Unit |
| ADR 0004, Enforced by | The fallback policy denies by default | `PolicyTests.Fallback_denies` | Integration |

<!-- gate: G5 | verdict: PASS | issue: #<n> -->
```

Leave out the second table when step 2 found no required test. Use `verdict: BLOCK` while any scenario or required
test has neither a test nor a `manual` reason, so a missing test shows at G5, not at G6.

## Done when
Every scenario and every required test has a row, and the verdict line is PASS.
