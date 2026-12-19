# <Project> Product Guide

| Version | Revision | Date | Describes | Source commit | Written by | Approved by | Supersedes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | YYYY-MM-DD | <project and release> | `<short commit>` | Claude (solution-overview skill) | pending | none |

> **What changed since the previous version:** first version.

<!-- One paragraph: what the solution does for the reader's team, in their terms. -->

## Start here

<!-- Two or three plain sentences for a reader who knows nothing of the project: what it is, who it is for, and
what this guide answers. No term from the glossary without its meaning. -->

**Choose your path.**

| If you want to | Read |
| --- | --- |
| know what you get, in five minutes | [The idea in one picture](#the-idea-in-one-picture), then [1. At a glance](#1-at-a-glance) |
| know what it promises, and what it does not | [5. Guarantees and limits](#5-guarantees-and-limits) |
| see how a piece of work runs | [3. The workflow](#3-the-workflow) |
| look up a part, a file or a term | [Reference](#reference) |
| see how the parts are built | [<Project> Architecture Guide](architecture-guide.md) |
| install, deploy or update it | [<Project> Delivery Path](delivery-path.md) |

**Quick glossary.** <!-- The five to eight terms the overview cannot be read without, one line each. The full
glossary is at the end, in section 10. -->

| Term | Meaning |
| --- | --- |
| | |

## The idea in one picture

<!-- One diagram of what goes in and what comes out (for example, a request in and a reviewed change out), with the
records each step leaves and where people decide. Then what one piece of work leaves in the repository, as a folder
tree; mark it "Example" where names are invented. -->

```mermaid
flowchart LR
  IN["<what goes in>"] --> STEPS["<the steps>"] --> OUT["<what comes out>"]
```

**In words.** <two to five sentences that say what the diagram shows, for a reader who skips it>

**Legend.** <what each layer or colour means>.

## Contents

- [Start here](#start-here)
- [The idea in one picture](#the-idea-in-one-picture)

**Overview**

1. [At a glance](#1-at-a-glance)
2. [The layers](#2-the-layers)
3. [The workflow](#3-the-workflow)
4. [How access is controlled](#4-how-access-is-controlled)
5. [Guarantees and limits](#5-guarantees-and-limits)

**[Reference](#reference)**

6. [Data flow: which file drives what](#6-data-flow-which-file-drives-what)
7. [When things run](#7-when-things-run)
8. [Every part: why, what, where, when](#8-every-part-why-what-where-when)
9. [Adopting and updating](#9-adopting-and-updating)
10. [Glossary](#10-glossary)

## 1. At a glance

| | |
| --- | --- |
| **Why** | |
| **What you get** | |
| **What changes for your team** | |
| **What stays yours** | |
| **What it needs** | |
| **What it does not do** | |

## 2. The layers

<!-- A diagram of the layers or components and who owns each, its "In words." paragraph, then a table. -->

| Layer | Locked or shared | Changes through | Limit |
| --- | --- | --- | --- |
| | | | |

Sources: <path[:line-range], ...>

## 3. The workflow

<!-- The stages as a table (stage, owner, artifact, check); which kinds of work run which stages; what happens when a
review finds something. -->

| Stage | Step | Owner | Artifact | Skill or check |
| --- | --- | --- | --- | --- |
| | | | | |

### Walkthrough: one example

> **Example.** <say which parts are invented and which are real>.

<!-- Stage by stage, with short excerpts of the files each stage writes, including one refusal or failure and how
it is handled. -->

## 4. How access is controlled

<!-- The permission or guard model as a decision diagram with its "In words." paragraph, if the project has one;
otherwise "not in this project" and what controls access instead. -->

Sources: <path[:line-range], ...>

## 5. Guarantees and limits

| What <Project> guarantees | What <Project> does not claim |
| --- | --- |
| | |

Sources: <path[:line-range], ...>

## Reference

> Detail for looking things up once the overview is read: the files, the timing, every part, adoption, every term.

## 6. Data flow: which file drives what

```mermaid
flowchart LR
  CFG["<configuration>"] --> PART["<part>"]
  PART --> OUT["<what it writes>"]
```

**In words.** <two to five sentences that say what the diagram shows, for a reader who skips it>

<!-- Say what the solution writes in the repository and whether it calls any network service. -->

Sources: <path[:line-range], ...>

## 7. When things run

| Moment | What runs | Who runs it |
| --- | --- | --- |
| | | |

Sources: <path[:line-range], ...>

## 8. Every part: why, what, where, when

> **How to read these tables.**
> - **Where** is the path in the repository. <Say which paths are at the root and which share a prefix.>
> - <What every row of a kind shares, so the cells don't repeat it.>

### <Kind of part>

| Part | Layer | Why | What | Where | When |
| --- | --- | --- | --- | --- | --- |
| | | | | | |

## 9. Adopting and updating

**First install or onboarding**

1. <step>

**Each update**

1. <step>

The release or deployment path is in [<Project> Delivery Path](delivery-path.md). The architecture overview is in
[<Project> Architecture Guide](architecture-guide.md).

## 10. Glossary

<!-- Every term this guide uses, the quick glossary's included, in alphabetical order. A term the Architecture Guide
explains at length links there instead of repeating it. -->

| Term | Meaning |
| --- | --- |
| | |
