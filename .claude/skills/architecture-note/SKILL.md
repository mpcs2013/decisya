---
name: architecture-note
description: "Writes the gate G2 architecture note for an issue under docs/architecture/: C4 excerpt, component boundaries, the public surface, ADR links and the architecture-test rules to add, or a short N/A note with a reason when nothing structural changes. Use for gate G2 of every feature issue."
---
# architecture-note

## Steps
1. Read the issue's title and Done-when from your brief (the architect has no shell, so never `gh issue view`), the G1 requirements named in `docs/ai/pipeline/<n>.md`, `docs/adr/README.md` and any existing note under `docs/architecture/`.
2. Decide: does the issue add a component, change a component's public surface (options, hooks, extension points), add a dependency between components or a third-party dependency, or change authentication, session, trust or data flow?
   - **No:** write the N/A form of `assets/template.md` with the reason (the verdict `N/A`).
   - **Yes:** fill the full form. A decision that changes an earlier ADR or an invariant needs an ADR (`adr-writer`) first. The verdict is `PASS`, or `PASS-WITH-NOTES` when the design holds but carries notes the later gates must act on (list them in the note).
   - **The requirements cannot be designed as written** (they contradict each other, an ADR or an invariant, or need a scope decision): write the note with the reason and the verdict `BLOCK`. A BLOCK never passes; the issue goes back to G1 or to the owner.
3. Save as `docs/architecture/<slug>.md` (same slug as the requirements file).

## Done when
The note exists with its verdict line, and every new boundary names the architecture-test rule that enforces it.
