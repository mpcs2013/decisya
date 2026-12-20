# <Project> Technical Specification: <component>

| Version | Revision | Date | Describes | Source commit | Written by | Approved by | Supersedes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | YYYY-MM-DD | <project and release or phase> | `<short commit>` | Claude (solution-overview skill) | pending | none |

> **What changed since the previous version:** first version.

<!-- One file per component, specs/<component>.md, the component's name in lower case with hyphens. For a developer
who changes or calls this component: what it does, its interfaces, its data and its limits, from its code and tests.
Links to the set's other documents start with ../ from here. -->

## Start here

<!-- Two or three plain sentences: what the component is for and where it sits (link to the architecture's
building blocks). -->

**Choose your path.**

| If you want to | Read |
| --- | --- |
| call it | [2. Interfaces](#2-interfaces) |
| change it | [4. Behaviour](#4-behaviour), then [8. Tests that show it](#8-tests-that-show-it) |
| configure it | [6. Configuration](#6-configuration) |
| know where it fails | [5. Errors and limits](#5-errors-and-limits) |

**Quick glossary.** The full glossary is [the set's glossary](../glossary.md).
<!-- The terms this specification cannot be read without. -->

| Term | Meaning |
| --- | --- |
| | |

## 1. Purpose and scope

<!-- What the component does and what it leaves to others. -->

Sources: <path[:line-range]>

## 2. Interfaces

<!-- Each interface it offers and each it uses: name, kind, inputs, outputs, errors, with the file that defines
it. -->

Sources: <path[:line-range]>

## 3. Data

<!-- What it stores or passes on: entities, formats, where they live, who owns them. -->

Sources: <path[:line-range]>

## 4. Behaviour

<!-- The main flows as a diagram or a numbered sequence, then "In words." for a diagram. -->

Sources: <path[:line-range]>

## 5. Errors and limits

<!-- What it does on bad input, a missing dependency or a timeout; its known limits. -->

Sources: <path[:line-range]>

## 6. Configuration

<!-- Each setting: name, default, effect, where it is read. Real values as placeholders (rule 6). -->

Sources: <path[:line-range]>

## 7. Dependencies

<!-- Other components and third-party packages it needs, and why. -->

Sources: <path[:line-range]>

## 8. Tests that show it

<!-- The tests that cover its interfaces and behaviour, by file; what no test covers. -->

Sources: <path[:line-range]>

## 9. Security notes

<!-- What it trusts, what it checks, what it never logs. -->

Sources: <path[:line-range]>

## 10. Open questions

<!-- What the repository did not confirm (rule 4). -->
