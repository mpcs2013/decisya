# <Project> Service Runbook: <service>

| Version | Revision | Date | Describes | Source commit | Written by | Approved by | Supersedes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | YYYY-MM-DD | <project and release or phase> | `<short commit>` | Claude (solution-overview skill) | pending | none |

> **What changed since the previous version:** first version.

<!-- One file per service that runs (a process, a job, a container), runbooks/<service>.md. For whoever operates the
service: how to start, stop and check it, what to do when it misbehaves, and whom to call. Every step is a real
command from the repository; every real host, account or address is a placeholder (rule 6). People are named by role,
never by name. Links to the set's other documents start with ../ from here. -->

## Start here

<!-- Two or three plain sentences: what the service does, where it runs, and what breaks when it stops. -->

**Choose your path.**

| If you want to | Read |
| --- | --- |
| check that it runs | [3. Start, stop and check](#3-start-stop-and-check) |
| act on an alert or a symptom | [4. Symptoms and actions](#4-symptoms-and-actions) |
| bring it back after a failure | [5. Recovery](#5-recovery) |
| know whom to call | [6. Escalation](#6-escalation) |

**Quick glossary.** The full glossary is [the set's glossary](../glossary.md).
<!-- The terms this runbook cannot be read without. -->

| Term | Meaning |
| --- | --- |
| | |

## 1. What the service is

<!-- Its purpose, the component it runs (link to its specification), where it runs, per environment. -->

Sources: <path[:line-range]>

## 2. Dependencies

<!-- What it needs to run (other services, stores, secrets by name only, never by value) and what needs it. -->

Sources: <path[:line-range]>

## 3. Start, stop and check

<!-- Each step as a numbered list with the exact command, for each shell the project supports; the result that
shows it worked. -->

Sources: <path[:line-range]>

## 4. Symptoms and actions

| Symptom | Check | Action |
| --- | --- | --- |
| | | |

Sources: <path[:line-range]>

## 5. Recovery

<!-- Restoring the service and its data after a failure, and how to confirm it is back. -->

Sources: <path[:line-range]>

## 6. Escalation

<!-- Who acts next, by role, and what they need from you. -->

Sources: <path[:line-range]>

## 7. Changes and releases

<!-- How a new version of the service is rolled out and rolled back. -->

Sources: <path[:line-range]>

## 8. Open questions

<!-- What the repository did not confirm (rule 4). -->
