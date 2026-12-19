# Architecture note – <title> (issue #<n>)

## Context
<What the issue changes, in two or three sentences. Links: requirements, ADRs.>

## C4 excerpt
```mermaid
flowchart LR
  %% containers/components touched by this issue
```

## Boundaries and contracts
- <component / public types / options / hooks / endpoints added or changed>

## Decisions
- <decision> — ADR-NNNN or "no ADR needed because …"

## Architecture-test rules to add
| Rule | Scope | Test class |
| --- | --- | --- |

## Notes for later gates
<With PASS-WITH-NOTES: each note the later gates must act on, one line each, naming the gate (G3 to G6). With PASS,
leave this section out.>

<!-- gate: G2 | verdict: PASS | issue: #<n> -->

---
N/A form (use instead of everything above when nothing structural changes):

# Architecture note – <title> (issue #<n>)
No new component, public surface, dependency or data flow: <one-sentence reason>. Existing decisions that apply: ADR-NNNN.

<!-- gate: G2 | verdict: N/A | issue: #<n> | reason: <one-sentence reason> -->

---
BLOCK form (use instead of everything above when the requirements cannot be designed as written):

# Architecture note – <title> (issue #<n>)
## Why this cannot be designed as written
- <the requirement, story or acceptance criterion> conflicts with <another requirement, ADR-NNNN or the invariant>:
  <one or two sentences>.

## What would unblock it
<The change to the requirements, or the scope decision the owner needs to make.>

<!-- gate: G2 | verdict: BLOCK | issue: #<n> | reason: <one-sentence reason> -->
