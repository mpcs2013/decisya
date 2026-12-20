# <Project> Solution Architecture

| Version | Revision | Date | Describes | Source commit | Written by | Approved by | Supersedes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | YYYY-MM-DD | <project and release or phase> | `<short commit>` | Claude (solution-overview skill) | pending | none |

> **What changed since the previous version:** first version.

<!-- One paragraph: for architects and developers who change the solution; how it is built and why. The
architecture as it stands at the source commit, never as it is planned. -->

## Start here

<!-- Two or three plain sentences: what the solution is, its main parts, and what this document answers. -->

**Choose your path.**

| If you want to | Read |
| --- | --- |
| the solution in five minutes | [1. Summary](#1-summary), then [2. Context and scope](#2-context-and-scope) |
| where a change belongs | [5. Building blocks](#5-building-blocks) |
| how it runs and where | [6. Runtime](#6-runtime), then [7. Deployment](#7-deployment) |
| what may go wrong | [10. Risks and technical debt](#10-risks-and-technical-debt) |
| a part in detail | its technical specification, from [11. Components](#11-components) |

**Quick glossary.** The full glossary is [the set's glossary](glossary.md).
<!-- The five to eight terms this document cannot be read without, one line each. -->

| Term | Meaning |
| --- | --- |
| | |

## 1. Summary

<!-- Five lines at most: what the solution does, for whom, its main parts, the one decision that shapes it most. -->

Sources: <path[:line-range]>

## 2. Context and scope

<!-- A diagram of the solution and everything outside it that it talks to (people, systems, services), then
"In words.": two to five sentences. Keep a part the project lacks in the diagram, dashed, "not in this project". -->

Sources: <path[:line-range]>

## 3. Constraints

<!-- What the solution must live with: platforms, languages, regulations, organisation; each with its source. -->

Sources: <path[:line-range]>

## 4. Solution strategy

<!-- The few decisions that shape the whole solution, each with its ADR from the [ADR register](adr-register.md). -->

Sources: <path[:line-range]>

## 5. Building blocks

<!-- A diagram of the parts and how they depend on each other, then "In words.", then a table: part, what it does,
where it lives in the repository. -->

Sources: <path[:line-range]>

## 6. Runtime

<!-- The two or three scenarios that matter most (a request, a job, a failure), each as a short sequence. -->

Sources: <path[:line-range]>

## 7. Deployment

<!-- Where each part runs, per environment, with every real host, account or address as a placeholder (rule 6). -->

Sources: <path[:line-range]>

## 8. Cross-cutting concepts

<!-- Security, data and persistence, errors, logging and monitoring, configuration: how the solution handles each,
once, for every part. A guardrail a person can get around is a guardrail, not security (rule 8). -->

Sources: <path[:line-range]>

## 9. Quality requirements

<!-- The qualities the solution is built for (performance, availability, security, maintainability), each with what
shows it: a test, a check, a measurement. -->

Sources: <path[:line-range]>

## 10. Risks and technical debt

<!-- Known risks and debt, each with its effect and who owns it. -->

Sources: <path[:line-range]>

## Reference

## 11. Components

<!-- One row per component: name, purpose, its technical specification (specs/<component>.md), its runbook when it
is a service. -->

| Component | Purpose | Specification | Runbook |
| --- | --- | --- | --- |
| | | | |

Sources: <path[:line-range]>

## 12. Interfaces

<!-- Each interface the solution offers or uses: name, kind (HTTP, queue, file, CLI), direction, owner. -->

Sources: <path[:line-range]>

## 13. Open questions

<!-- What the repository did not confirm (rule 4). -->
