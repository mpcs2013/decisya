# <Project> documentation set

<!-- The set's index, README.md at the set's root. docs_check.py reads its "Documents" table: one row per template,
or one per component (technical-spec) and per service (service-runbook). Keep the table's five columns and their
names exactly. -->

| Version | Date | Describes | Source commit | Mode |
| --- | --- | --- | --- | --- |
| 1 | YYYY-MM-DD | <project and release or phase> | `<short commit>` | <local or committed> |

<!-- Two or three plain sentences: what the set is for and who reads which document. -->

## How to read this set

| If you want to | Read |
| --- | --- |
| see how the solution is built | [Solution architecture](solution-architecture.md) |
| know what it must do | [Functional requirements](functional-requirements.md) |
| use it | [User guide](user-guide.md) |
| run a service of it | the service's runbook, below |
| look up a term | [Glossary](glossary.md) |

## Documents

<!-- Status is `current`, or, for a template that cannot apply to this project, `not applicable: <reason>;
approved: <approver> YYYY-MM-DD` with no document. Ask the owner before you list a template as not applicable, and
write the approval only after the owner gives it: the approver is the owner's name in local mode and the role `owner`
in committed mode. Version and Revision are the document's own, as its header gives them. -->

| Template | Document | Status | Version | Revision |
| --- | --- | --- | --- | --- |
| solution-architecture | [solution-architecture.md](solution-architecture.md) | current | 1 | 1 |
| adr-register | [adr-register.md](adr-register.md) | current | 1 | 1 |
| technical-spec | [specs/<component>.md](specs/<component>.md) | current | 1 | 1 |
| service-runbook | [runbooks/<service>.md](runbooks/<service>.md) | current | 1 | 1 |
| functional-requirements | [functional-requirements.md](functional-requirements.md) | current | 1 | 1 |
| user-guide | [user-guide.md](user-guide.md) | current | 1 | 1 |
| release-notes | [release-notes.md](release-notes.md) | current | 1 | 1 |
| glossary | [glossary.md](glossary.md) | current | 1 | 1 |
