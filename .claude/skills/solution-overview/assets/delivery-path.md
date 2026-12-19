# <Project> Delivery Path

<!-- Title: "Release Path" when the project ships releases that others install, "Delivery Path" otherwise. -->

| Version | Revision | Date | Describes | Source commit | Written by | Approved by | Supersedes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | YYYY-MM-DD | <project and release> | `<short commit>` | Claude (solution-overview skill) | pending | none |

> **What changed since the previous version:** first version.

<!-- One paragraph: for whoever installs, deploys or updates the solution; how a change or release gets from the
repository to its users, and which checker they trust at each stage. -->

## Start here

<!-- Two or three plain sentences for a reader who knows nothing of the project: what is delivered, to whom, and
what this guide answers. No term from the glossary without its meaning. -->

**Choose your path.**

| If you want to | Read |
| --- | --- |
| know how a release reaches you, in five minutes | [1. Summary](#1-summary), then [2. How a change or release travels](#2-how-a-change-or-release-travels) |
| know what you can trust, and what you cannot | [3. Who checks whom](#3-who-checks-whom), then [4. What the checks prove, and what they do not](#4-what-the-checks-prove-and-what-they-do-not) |
| install, update or roll back now | [7. Steps](#7-steps) |
| understand an error message | [8. Errors, mapped to stages](#8-errors-mapped-to-stages) |
| see what the solution does | [<Project> Product Guide](product-guide.md) |

**Quick glossary.** <!-- The five to eight terms the overview cannot be read without, one line each. The full
glossary is at the end, in section 10. -->

| Term | Meaning |
| --- | --- |
| | |

## Contents

**Overview**

1. [Summary](#1-summary)
2. [How a change or release travels](#2-how-a-change-or-release-travels)
3. [Who checks whom](#3-who-checks-whom)
4. [What the checks prove, and what they do not](#4-what-the-checks-prove-and-what-they-do-not)

**[Reference](#reference)**

5. [Inside the key step](#5-inside-the-key-step)
6. [What you supply](#6-what-you-supply)
7. [Steps](#7-steps)
8. [Errors, mapped to stages](#8-errors-mapped-to-stages)
9. [Gaps found](#9-gaps-found)
10. [Glossary](#10-glossary)

## 1. Summary

<!-- What is delivered, how, and where the trust comes from at each stage. -->

> **Known gaps** (details in [section 9](#9-gaps-found)). <One line per gap, or "none found".>

## 2. How a change or release travels

```mermaid
flowchart LR
  subgraph SRC["<source repository>"]
    A["<source>"]
  end
  subgraph REL["<build or release>"]
    B["<artifact>"]
  end
  subgraph USE["<environment or consumer>"]
    C["<install or deploy>"]
  end
  A --> B --> C
```

**In words.** <two to five sentences that say what the diagram shows, for a reader who skips it>

Sources: <path[:line-range], ...>

## 3. Who checks whom

| Stage | Checker | Comes from | Checks | Can the change edit it? | Document / code |
| --- | --- | --- | --- | --- | --- |
| **A** <stage> | | | | | |

## 4. What the checks prove, and what they do not

| Proves | Does not prove |
| --- | --- |
| | |

## Reference

> Detail for looking things up once the overview is read: each check, the inputs, the steps, the messages, the gaps,
> every term.

## 5. Inside the key step

<!-- A sequence diagram of the most important install, deploy or release command: each check in the order the code
runs it. Then a table of what each check refuses and its message. -->

```mermaid
sequenceDiagram
  actor M as Maintainer
  participant T as <tool>
  M->>T: <command>
```

**In words.** <two to five sentences that say what the diagram shows, for a reader who skips it>

| Check | Refused with |
| --- | --- |
| | |

Sources: <path[:line-range], ...>

## 6. What you supply

| Input | Purpose | Required | Defined in |
| --- | --- | --- | --- |
| | | | |

## 7. Steps

**First install or first deployment**

1. <step>

**Update**

1. <step>

**Rollback**

- <step>

## 8. Errors, mapped to stages

| Message | Stages | Meaning and fix |
| --- | --- | --- |
| | | |

## 9. Gaps found

<!-- Where the code and the documentation disagree, or a step depends on a document the reader does not have. Write
"No gaps found." when there are none. -->

## 10. Glossary

<!-- Every term this guide uses, the quick glossary's included, in alphabetical order. A term the Architecture Guide
explains at length links there instead of repeating it. -->

| Term | Meaning |
| --- | --- |
| | |
