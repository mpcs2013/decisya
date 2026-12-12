# Requirements – #334: a pseudonymous internal person id (OQ-39)

- Issue: #334 (docs-only, full tier; G2 writes the ADR, G4 and G5 are skipped). Branch `issue/334-adr-person-id`.
- Origin: the accepted Phase 1 plan `docs/intake/decisya-phase1.md` (#331), as data: OQ-39, EP-04#5 (AC-04-5), EP-12#3 to #6 (AC-12-3 to AC-12-5), EP-13#5, EP-14#1, #2, #4, #5 (AC-14-2, AC-14-4), EP-17#3, EP-21#1 and #2, EP-28#2, NFR-05, NFR-09. The plan file does not carry OQ-39's own text. It is restated through `docs/requirements/333-admin-path-identity-service.md` section 2a and ADR-0026 (the person id is not the identity's id; the link between them lives in `IdentityOps`; closure sequence in ADR-0026 decision 10).
- Deliverable of this issue: the decision (ADR), not code. Each requirement below is something the ADR must meet and the later implementation issue must prove. The implementation issue is planned before EP-04's G4 (EP-04 planned start 2027-01-17); Marco accepts the ADR by 2027-01-08 (D-024, 2026-11-20).
- Plan gate (addendum check): the person id is a platform property of every plan. It has no entitlement feature key and gates nothing. No story here is financial advice, so no disclaimer criterion applies.
- No DPIA file exists under `docs/compliance` (searched: none). The plan makes the DPIA a release blocker before the first real user (EP-13#8); this ADR's decision feeds it.

## 1. Who needs this, and what changes for whom

| Who | Need |
| --- | --- |
| A person using Decisya (any role in a space) | Their entries and actions are attributed without their email or name being copied into records that stay (EP-04#5, EP-12#6, NFR-05). |
| The support operator and Marco as admin | A way to follow a person through audit records and cases without reading their email or name (EP-14#3, EP-28#2). |
| The data-protection side (Marco as business owner, the narrow legal review, the DPIA) | A defensible answer to "what stays after closure, and can it be linked back to the person" (EP-13#5, AC-12-5). |
| EP-04, EP-14, EP-17, EP-21 developers | One id type to store, display-resolve and count. |

**Does it change behaviour someone already relies on?** Yes, in three places, and each needs an announcement:

1. The members list returned to the SPA today carries the identity service's user id (`MemberDto.UserId`, marked sensitive). The SPA or a test may rely on it. The frontend and the test-engineer are told in the implementation issue's G1.
2. Audit records written so far carry the identity service's id as the actor (`AuditRecord.ActorUserId`). Anyone who reads audit rows (Marco, the security reviewer, the admin audit read of EP-14#3) will see a different value for new records.
3. Today the identity service's id is the member's key in Tenancy (a unique index on tenant and user, which makes the first-sign-in provisioning race-safe, NFR-32). That key changes, and the race-safety must survive the change.

Marco is the audience for the announcement (the ADR's consequences section and the implementation issue's PR body). Greenlight is told through the D-024 thread: the person-id effort and carrier come with this ADR on 2027-01-08.

## 2. Current state (read only, as of 2026-12-08)

| Where | What is stored today | Source |
| --- | --- | --- |
| Tenancy, membership | The member's own identity: the token's `sub` claim, a string, marked sensitive, matching the caller's user id; unique per tenant. | `src/Modules/Tenancy/Decisya.Modules.Tenancy/Domain/Membership.cs` |
| Tenancy, the contract returned to the SPA | The same value as `UserId` on each member, plus the role. | `src/Modules/Tenancy/Decisya.Modules.Tenancy.Contracts/MemberDto.cs`, `TenancyMembersResponse.cs` |
| Tenancy, first-sign-in provisioning and authorization | The caller's user id is used to find or create the membership and to check the owner role. | `Application/TenantMembershipGate.cs`, `Application/CallerTenantRole.cs`, `Endpoints/TenantOwnerAuthorizationHandler.cs`, `Endpoints/TenancyEndpoints.cs` |
| Audit | The actor: "the opaque IdP `sub` of the admin who ran the command", read by the writer from the current caller, not passed in (ADR-0013). The record's own subject is a separate opaque object id, not a person. | `src/Modules/Audit/Decisya.Modules.Audit/Domain/AuditRecord.cs`, `Application/AuditWriter.cs`, migration `20261001200914_AddAuditRecords` |
| Ledger | No creator or editor is stored: the Ledger module has no reference to a user id. EP-04 introduces it (AC-04-5). Ledger actions reach audit through the Audit contract only. | search of `src/Modules/Ledger`: no match |
| Phase 0 note | The audit table stores the raw `sub`; whether to pseudonymise or keep it on a legal-obligation basis was left open. | `docs/compliance/phase-0-exit.md` item 6 |
| ADR-0026 | `IdentityOps` already owns "the link from Decisya's person id to the identity id (OQ-39: the two are different)". The `PersonId` type does not exist yet; ADR-0026's architecture note lets `Decisya.SharedKernel` define it if EP-24 has not. | ADR-0026, `docs/architecture/333-admin-path-identity-service.md` |

Migration: none needed now. Every user so far is synthetic (issue text; D-024 of 2026-11-20 records that EP-13 and EP-02 audit records carry the identity-service id until the person-id work, "code-only rework"). This is a requirement, not an assumption: see P-9.

## 3. What the plan already decides (cited, not asked)

- **One id per person, across spaces.** The plan's "internal id" is the person's, not a space's: the profile is per person (EP-01#5); the measurement events carry the person's id and "the ISO week of that person's first sign-in" (EP-14#4); per-person counts come from the same id (EP-04#5, EP-17#3); a person can hold a space and join a household, and the owner is not told whether an invitee already has another space (EP-10#4, EP-14#4 "replaced on joining a household"). A per-space id could not give "that person's first sign-in" or a count per person. Marco confirmed this on 2026-12-08 (decision D-3).
- **The id is what the audit and measurement records hold as "who"** (EP-14#2, NFR-05), and no record holds an email or a person's name.
- **After a closure, audit and measurement records stay, and the transactions a member made stay, shown as "former member"** (EP-12#6, EP-13#5, EP-21#2).
- **After the closure completes, no record left in Decisya links the person's internal id to a sign-in identity or an email** (EP-12#5 step 3, tested by EP-12#9). The link is removed last, and only after the identity service has confirmed the deletion (ADR-0026 decision 10).
- **The support operator finds a pending self-service closure by an email address the operator holds; the queue shows no sign-in email; no audit record of the lookup holds an email** (EP-28#2, EP-12#9).

## 4. Requirements the ADR must meet

Each has an id for the ADR and the later issue to cite.

- **P-1 Purpose.** The ADR states that the person id exists to name a person in records Decisya keeps (membership, audit actor, measurement events, the creator and last editor of an entry, per-person counts) without carrying the identity service's id, an email or a name, and so that the identity can be deleted or replaced while those records stay valid.
- **P-2 Where it replaces the identity service's id.** The ADR lists each place and gives the order of the work: (a) the member of a space (Tenancy), (b) the actor in audit records (Audit, ADR-0013's writer still reads the actor from the current caller, so the caller carries the person id and the writer's contract does not let a caller pass one in), (c) the creator and last editor of an entry (EP-04), (d) the "who" and the per-person counts in measurement events (EP-14, EP-17), (e) the closure and operator records of ADR-0026. Only `IdentityOps` holds the identity service's id, and it holds it only in the link.
- **P-3 Never derived.** The id is not computed from an email, a name, the identity service's id, a credential, or any other personal value, and cannot be recomputed from one (no hash of them either). It is minted by Decisya, once per person, at the person's first sign-in or sign-up (EP-24 owns when). The ADR says whether it carries an embedded time (a time-ordered value would reveal the sign-up instant; the plan already records the sign-up week in measurement events) and gives the reason for its choice.
- **P-4 Never shown.** No page, message, notice, export, URL, log field or error text shown to a person ever carries the id. The SPA never receives another person's id. The tenant-facing API gives what the screen needs without it: a display label, "you" versus another member, "former member" (EP-21). Where it can reach a log or a trace it is marked `[Sensitive]` and never used as a metric attribute (CLAUDE.md observability rules). The one place it may be shown is the admin console, to the support operator, at the device-bound sign-in level only, with every lookup audited (decision D-1). It never appears in the product's own screens or in anything a space sees.
- **P-5 Across spaces.** The same person has the same id in every space they belong to, and leaving, being removed from, or being replaced in a space (EP-10) does not change it. Tenant scoping still applies to every record that holds it (platform invariant 1): the id never lets a read in one space reach another space's data.
- **P-6 Closure and erasure.** The ADR states, for each of the following, what happens at the moment the closure completes (EP-12#5): the profile (deleted, AC-12-5 step 3); the link to the identity (removed last, only after confirmation); membership rows of the person (removed or kept, with the reason); the id on entries in a household space (kept, shown as "former member"); the id in audit and measurement records (kept as the plan says, EP-13#5); the id in backups and in the identity change log (until they age out, EP-13#5). It states plainly that the id that stays is pseudonymous and not anonymous while any record can still be tied to a person by other data (for example an entry's content in a household space), and what the DPIA and the narrow legal review must confirm (note N-2). The ADR records the audit retention as "finite, set later with the narrow legal review"; the period and the removal job are out of scope here (decision D-2, section 7).
- **P-7 Retention versus erasure.** Appending to the audit table stays the only write (ADR-0013). The ADR does not let an erasure rewrite or delete an audit row to meet a closure. If it offers a way to make the id in retained rows unlinkable (for example, only deleting the link), it shows that the append-only role and the audit trigger rules stay as they are. Any option that changes an audit row after the fact needs an amendment to ADR-0013 and is stated as such.
- **P-8 Identity service's id changes.** The ADR states that the person id does not change when the identity service's id changes (an account recovery that ends in a new identity, a re-enrolment, an identity deleted and recreated for the same person after a restore). Only the link changes, by an audited operation of `IdentityOps`, in one transaction, never leaving a person with two live links or none while the account is open. It states what protects against linking a new identity to the wrong person (the recovery path's own proof is EP-25's, not decided here; the ADR only requires that the link change is allowed from the recovery completion and nowhere else). The plan says recovery is a re-enrolment (EP-25#4); if a new identity is never created in practice, the ADR says so and keeps the rule for a restore.
- **P-9 Migration and the real-user gate.** No data migration is planned: every user is synthetic. The ADR requires the implementation issue to land before EP-04's G4, and before any real user signs up (the invite-only beta, EP-13#8). If it lands later than the first record carrying a real identity id, the ADR requires a migration plan before the beta, with the old value removed from audit rows being impossible (append-only), so the ADR states how a later mapping would work or says it is refused.
- **P-10 Support and operator lookups.** The ADR gives each path the operator uses: from a support case or pending closure to the person (no email shown, as EP-28#2), from the person to audit records (EP-14#3), and from a report (EP-15, EP-17) to nothing personal (counts only). Every lookup is an audited admin command at the device-bound level (EP-28#2, NFR-05), and the lookup's own audit record holds the person id but no email.
- **P-11 Integrity of the link.** The link is one to one while the account is open, unique in both directions, and never holds a value for a person that is closed after the closure completes (EP-12#9's check). Where the identity service's id is used to look up a person, the lookup goes through `IdentityOps`, not by reading the identity's id in another module (ADR-0005, ADR-0026).

## 5. Stories and acceptance criteria

The role is the person or operator who needs the property. Each story is a PR of its own in the implementation issue's plan; stories 1 to 3 are the minimum before EP-04's G4.

### Story 1: Members are named by the person id

*As a person in a space, I want my membership to be tied to my internal person id and not to the identity service's id, so that my membership stays valid when my sign-in identity changes.*

```gherkin
Scenario: A first sign-in mints a person id and a membership that uses it
  Given a person with no Decisya account signs in for the first time through the identity service
  When Decisya provisions the person's space
  Then the person has one internal person id
  And the membership row holds that person id and the role "owner"
  And the membership row holds no identity service id, no email and no name
  And only the link held by the identity operations module ties the person id to the identity service's id

Scenario: The first-sign-in race still yields one membership
  Given a person with no membership signs in twice in parallel
  When both requests provision the space
  Then exactly one person id exists for the person
  And exactly one membership exists for that person in the space
  And no request ends in a server error

Scenario: A person in two spaces has one person id
  Given a person who owns space A and is a member of household space B
  When the memberships are read by an administrator through an audited admin command
  Then both memberships hold the same person id
```

### Story 2: Audit actors are the person id

*As Marco as admin, I want each audit record's actor to be the person id, so that the append-only audit holds nothing that identifies a person without the link.*

```gherkin
Scenario: An audited command records the person id as the actor
  Given a signed-in person whose person id is P and whose identity service id is I
  When the person runs a command that writes an audit record
  Then the new record's actor is P
  And the record holds no value equal to I, to the person's email or to the person's name

Scenario: A caller cannot choose the actor
  Given a module that writes an audit record
  When the module calls the audit writer
  Then the writer takes the actor from the current caller
  And the writer's contract has no parameter through which the module can pass an actor

Scenario: Audit rows stay append-only after the change
  Given the audit table with the new actor values
  When the application's database role tries to update or delete a row
  Then the database refuses it
```

### Story 3: An entry shows its creator and last editor by person id

*As a person in a two-person space, I want each transaction to record who added it and who changed it last by person id, so that I can see it as "you", the other member or "former member" without anyone's email or name being stored on the entry.* (EP-04#5, EP-21#1, #2)

```gherkin
Scenario: A transaction stores creator and last editor as person ids
  Given two members, Alice and Bob, in one space
  When Alice adds a transaction of 42.50 EUR and Bob later edits it
  Then the transaction's creator is Alice's person id
  And its last editor is Bob's person id
  And neither field holds an email, a name or an identity service id

Scenario: The screen resolves the ids without showing them
  Given the transaction above
  When Bob opens the transaction list
  Then the response shows the creator as another member and the last editor as "you"
  And no response body, page text or URL contains Alice's or Bob's person id

Scenario: A member who left shows as former member
  Given Alice added a transaction and then closed her account and the closure completed
  When Bob opens the transaction list
  Then the transaction is still there
  And its creator shows "former member"
```

### Story 4: Closing an account separates the person id from the identity

*As a person who closes my account, I want Decisya to leave no record that links my person id to my sign-in identity or my email, so that what stays is only what the privacy notice lists.* (EP-12#5, EP-12#9, NFR-09)

```gherkin
Scenario: After the closure completes, no link remains
  Given a synthetic account with a person id P whose closure is due
  And the identity service has confirmed the deletion of its identity
  When Decisya completes the closure
  Then no record in Decisya links P to an identity service id or an email
  And the profile is deleted
  And audit and measurement records that name P still exist and are unchanged

Scenario: The link outlives a failed deletion
  Given a closure that is due
  And the identity service's deletion call fails
  When the closure is retried
  Then the link between P and the identity stays
  And the account stays blocked
  And the closure shows as pending in the operator's queue

Scenario: A completed closure cannot be reversed by a restore
  Given a closure that has completed
  When a restore request is made
  Then the answer is the same as for an address with no account
  And P is not linked to any identity again
```

### Story 5: The person id survives a change of identity

*As a person who recovers my account, I want my history to stay mine if my sign-in identity is replaced, so that my entries and audit trail do not split into two people.*

```gherkin
Scenario: A recovery that replaces the identity keeps the person id
  Given a person with person id P linked to identity I1
  And a completed recovery case that ends in a new identity I2
  When the identity operations module changes the link
  Then P is linked to I2 and not to I1
  And P is the actor of the audit records written before and after
  And the membership and the entries of P are unchanged

Scenario: The link change is audited and atomic
  Given the same recovery
  When the link changes
  Then one audit record names the person id, the case reference and the outcome, and no email or identity service id
  And at no moment is P linked to two identities or to none while the account is open

Scenario: A link change is refused outside a completed recovery
  Given a person with person id P
  When any caller other than the completion of a recovery case asks to link P to another identity
  Then the request is refused and nothing changes
```

### Story 6: The operator works with the person id and never sees an email

*As the support operator, I want to follow a person through cases and audit records without their email or name, so that I can do the work without reading more than the case needs.* (EP-28#2, EP-14#3)

```gherkin
Scenario: The queue shows no sign-in email
  Given a pending closure for a synthetic person
  When the operator opens the queue
  Then the queue shows no sign-in email and no name

Scenario: The operator finds a pending closure from an email the operator holds
  Given a pending self-service closure for the email address X
  When the operator enters X into "request date recorded"
  Then the closure is found and the request date is recorded on it
  And no audit record of the lookup or of the date holds X

Scenario: An address with no pending closure gets one answer
  Given an address that matches no pending self-service closure
  When the operator enters it, once for an address with an account and once for one without
  Then both answers are the same: there is none
  And no account facts are returned

Scenario: A tenant user cannot reach the id
  Given a signed-in member of a space
  When the member calls any tenant-facing endpoint
  Then no response contains any person id
```

```gherkin
Scenario: The operator sees the person id only in the admin console at the device-bound level
  Given a pending closure for a synthetic person with person id P
  When the operator, signed in at the device-bound level, opens the admin console's audit read for that person
  Then the console shows P
  And the lookup writes an audit record that names the operator and P and holds no email or name

Scenario: Below the device-bound level the id is not shown
  Given an operator signed in below the device-bound level
  When the operator calls the admin console's audit read
  Then the request is refused
  And no person id is returned

Scenario: The person id is not in the product's own screens
  Given a signed-in member of a space with another member
  When the member opens any product screen or calls any tenant-facing endpoint
  Then no person id appears, the one the operator sees in the admin console included
```

### Story 7: A person id never leaks into logs, metrics or traces

*As Marco as owner of the observability rules, I want the person id kept out of what leaves the application, so that logs and metrics do not become a second place where a person is tracked.*

```gherkin
Scenario: Logs mask the person id
  Given a request by a signed-in person
  When the application writes its structured log lines for the request
  Then no line holds the person id unmasked
  And the user field is the hashed value the logging rules set

Scenario: Metrics carry no person id
  Given the module meters
  When the application records a measurement for a request
  Then no metric attribute holds a person id, a user id or an amount
```

## 6. Quality targets (non-functional)

New rows are added to `docs/requirements/nfr.md` (NFR-94 to NFR-96).

| Id | Target | Category |
| --- | --- | --- |
| NFR-94 | After the person-id work, 0 stored records in Tenancy, Audit and Ledger hold an identity service id, an email or a name of a person, except the link in the identity operations module's schema, which holds the identity service id and no email or name. Checked by an architecture or schema test over the migrations and the model. | Security |
| NFR-95 | The person id appears in 0 tenant-facing response bodies, URLs, page texts, log lines (unmasked) and metric attributes, over the whole set of tenant-facing endpoints and screens, shown by an automated test with two synthetic tenants. Its only display is the admin console at the device-bound level, each lookup audited (D-1). | Security (confidentiality) |
| NFR-96 | Replacing a person's identity changes 0 person ids, 0 memberships and 0 audit records, and leaves exactly 0 or 1 live link per person at every moment of the change, shown by an integration test on real Postgres (including a parallel first sign-in race: exactly 1 person id and 1 membership across repeated runs). | Reliability (recoverability) |

## 7. Decisions (Marco, 2026-12-08)

Marco answered the G1 open questions on 2026-12-08 ("Q1 admin console only, Q2 split, N-1 confirmed"). No open question remains.

- **D-1 (was Q1): support operator and the person id.** The support operator may see the person id only in the admin console, only at the device-bound sign-in level, and every lookup is audited. It never appears in the product's own screens or in anything a space sees (NFR-95 stands). Folded into P-4, P-10, Story 6 and NFR-95. Residual risk to carry into G3: an operator can copy the id out of the console into a ticket or email; the case record carries a case reference, not the id.
- **D-2 (was Q2): audit retention period.** Split out of #334. The ADR records the retention as "finite, set later with the narrow legal review". A separate issue sets the period, together with the job that removes expired records under its own database role. Out of scope for #334 and for this requirements file. The open item is the privacy notice's retention statement: EP-13#8 stays open until that issue lands. It does not block EP-04 or the implementation issue of this ADR. The ADR must not let any audit row be changed or removed by the application's own role (P-7) and must leave room for a separate retention role.
- **D-3 (was N-1): one person id per person, across all spaces.** Confirmed. P-5 stands.

## 8. Notes (not blocking)

- **N-1.** Resolved by D-3.
- **N-2.** Whether a pseudonymous id kept after the link is deleted counts as anonymous or still as personal data is for the narrow legal review and the DPIA (EP-13#8, EP-13#11). The ADR records what it assumes (pseudonymous, not anonymous) and does not rely on the other reading.
- **N-3.** The id's format and how it is minted (random or time-ordered, where the mint lives) are the architect's choice at G2, within P-3. `PersonId` may live in `Decisya.SharedKernel` if EP-24 has not defined it (ADR-0026 architecture note).
- **N-4.** A threat model comes before the identity change (CLAUDE.md). G3 covers the ADR; the implementation issue repeats the check on its diff.
- **N-5.** Names and routes of the members endpoint, the link table and the admin commands are left to the architect and the implementation issue: they are options the application sets, not requirements here.

<!-- gate: G1 | verdict: PASS-WITH-NOTES | issue: #334 -->
