<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #402 -->
# Threat delta: person id as member key, audit actor and envelope caller (issue #402, ADR-0028 part 2 of 2)

- Inputs:
  - manifest `docs/ai/pipeline/402.md` (feature, full tier, host run, no skips);
  - G1 `docs/requirements/402-person-id-member-key.md` (Stories 1 to 9, BC-1 to BC-7);
  - G2 `docs/architecture/402-person-id-member-key.md` (PASS-WITH-NOTES; decisions N-1 to N-6, the stricter `RequestCaller.Set`, `BeginForPerson` and `HashPerson` under `decisya.person_id.v1`, the guards and their fixed texts, the R16 swap, the G4 order, notes N-A to N-G);
  - ADR-0028 (decisions 4, 6, 8, 9, 10, 13), the #334 threat model (R-PSEUDO, R-COPYOUT, R-INTERIM, R-CLOSURE-TAIL), the #401 threat model and G6 review (B401-02, T401-09, T401-13, R-LINK-BEFORE-GATE, R-STICKY-SCOPE, R-P08 (d)).
  - For facts, read on 2026-12-12 from `main` (the branch changes docs only: `git diff --name-only origin/main...HEAD` lists the three G0 to G2 files): `RequestCaller`, `CallerContextMiddleware`, `ReservedScopes`, `EnvelopeFacts`, `EnvelopeTenantStamp`, `EnvelopeTenantMiddleware`, `MessageCallerBindings`, `PersonId`, `UserIdHasher`, `LogEnrichmentContext`, the BFF's `SessionPartitionHasher`, `TenantMembershipGate`, `TenantMembershipMiddleware`, `TenancyEndpoints`, `TenantOwnerAuthorizationHandler`, `CallerTenantRole`, `AuditWriter`, `CallerActor`, `MigrationRunner`, `ServiceDefaults/Extensions.cs` (exported sources), `AppHost.cs` (Postgres, databases, volume), `deploy/postgres/init/10-keycloak-db.sh` and `20-decisya-db.sh`, the architecture rule `UnstampedBusRule`.
- Mode: threat delta of the concrete G4 plan, before code. It does **not** re-rate what #334's and #401's G3 rated. G6 checks the MUSTs and the fix-now items against the diff.
- Level: ASVS 5.0 L2, with V6 and V7 at L3. Ids are given at section level, as in #334 and #401. Check them against the official 5.0 text before copying them into a compliance artefact. **V6 and V7 are not engaged:** no cookie, session, token-validation, sign-in or MFA behaviour changes; the change sits after JWT validation (V8, V14, V15, V16, V13).
- Ids: T402-xx (threats), M402-xx (MUSTs), F402-xx (fix-now findings), B402-xx (backlog).
- Reviewer: security-reviewer agent, 2026-12-12, G3. Reads only; no source, test or manifest edited; no network fetch. No dependency audit at this gate: the plan adds no package and changes no build file (G2 "No build-file change and no new package"); G6 runs `dotnet list package --vulnerable --include-transitive`.

## Verdict

**PASS-WITH-NOTES.** The plan completes ADR-0028 as #334's G3 rated it, and every refinement tightens:
- the identity id leaves every module: `ICurrentCaller` keeps only `PersonId` and `IsPlatformAdmin`, and the only readers of the `sub` left in the Api are `CallerIdentity`, the caller-context middleware (into `IdentitySubject`) and `GET /api/whoami` (R-P14 static part);
- the members list stops returning other members' identity ids to the owner (today `MemberDto` carries `userId`, the raw `sub`); it now carries `role` and `isCaller` only;
- `RequestCaller.Set` turns "tenant scope without a person" into an early `ArgumentException` at the one setter, and makes "`Invalid` means not set" an invariant the envelope middleware relies on;
- the envelope accepts only the canonical person id and now refuses the reserved platform scope;
- the guards refuse instead of rewriting, inside the migration's transaction, with fixed text.

**No High, no Medium.** Four Low findings, each a few lines in a file this PR creates or changes (F402-01 to F402-04, fix-now). One Low goes to the backlog (B402-01). The MUSTs below are controls already in the plan. If G6 finds one dropped, G6 gives BLOCK.

## Data flow and trust boundaries (after #402)

```mermaid
flowchart LR
  U(["Browser<br/>(cookie only)"])
  subgraph stack["Decisya stack"]
    BFF["BFF (unchanged)<br/>user_id = HMAC(K, label user_id.v1, sub)"]
    subgraph API["Api process"]
      CC["CallerContextMiddleware<br/>resolve person (as #401)<br/>Set(resolution, person, admin, mfa)<br/>BeginForPerson: HMAC(K, label person_id.v1, P)"]
      GATE["TenantMembershipGate<br/>key (tenant_id, person_id)"]
      TEN["Tenancy endpoints, owner policy,<br/>ITenantMemberSet (filter only)"]
      AUD["AuditWriter<br/>actor = ICurrentCaller.PersonId"]
      STAMP["EnvelopeTenantStamp<br/>header = canonical P (overwrites)"]
      RECV["EnvelopeTenantMiddleware<br/>tenant, reserved scope, TryParse P"]
    end
    MIG["Migrator (owner connection)<br/>two guarded migrations"]
    PG[("Postgres: database decisya<br/>(same volume holds database keycloak)")]
  end
  U -- "B1 cookie" --> BFF -- "B2 Bearer" --> CC
  CC --> GATE --> TEN
  TEN --> AUD
  STAMP -- "B3 in-process envelope (MediatorOnly)" --> RECV
  MIG -- "B4 DDL + grants" --> PG
  OP(["Marco: runbook step<br/>(container local socket)"]) -- "B5 DROP/CREATE DATABASE decisya" --> PG
```

- **B2** is unchanged in trust. What changes is the key every module uses after it: the person id resolved by #401, never the `sub`.
- **B3** stays in-process (MediatorOnly; the unstamped buses are banned by rule R14, `UnstampedBusRule`). Its header now names a person and becomes the audit actor in a message scope (T402-08).
- **B4** gains two destructive-looking migrations whose only safe outcome on a non-empty table is refusal (T402-12).
- **B5** is new: a manual, destructive step on a server whose volume also holds Keycloak's database (T402-14).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T402-01 | Gate, person key | S, E | The gate provisions or admits under the wrong key: a person read at construction time (before `Set`), or a membership matched by anything but the caller's own person in the ambient tenant. | Low | M402-01; R16 swap (bans `get_PersonId` and `get_ResolvedPerson` at construction) | V8.2, V8.3, V15.3 | Mitigated by plan |
| T402-02 | Gate, race catch | T, D | The 23505 filter widens with the rename (a name pattern, a second constraint, or the new 23514 check), so a failure is masked as "lost the race" or a second insert runs. | Low | M402-01: ordinal match on `PK_tenants` and `ux_memberships_tenant_person` only; 23514 propagates; one re-read, no retry | V15.4, V16.5 | Mitigated by plan |
| T402-03 | Refused non-member (N-1, B401-02, T401-13) | I, T | A link minted under an existing tenant where the gate then refuses the caller stays, with the identity id beside a foreign tenant id. A later closure, erasure or report that reads `identity_links` by `tenant_id` as "the tenant's persons" would act on a non-member. | Low | G2 N-1 (a): one row per identity (global unique `identity_id`), 2101/2102 + refused counter, no second link (Story 9); binding text on the G2 of EP-12, EP-15, EP-17, EP-18, EP-25, EP-28 and ADR-0026 D-4; R-P10 forces any new IdentityOps read surface through a G2. B402-01 | V8.4, V14.2, V16.3 | Accepted (residual R-ORPHAN-LINK) |
| T402-04 | Members list and owner policy | E, I | BOLA: the owner check or the list reads outside the tenant filter, decides on an identity id, or the DTO carries an id (`Guid`/`string` from `Value`, a property `[JsonConverter]`). | Low | M402-02; R-P12, R-P20 (enumerated), R-P24 | V8.2, V8.3, V14.2 | Mitigated by plan |
| T402-05 | `ITenantMemberSet` | I | The new Contracts query leaves the tenant (`IgnoreQueryFilters`, a captured tenant) or queries under `None`/`Invalid`. | Low | M402-02; existing cross-tenant rule; `TenantMemberSetTests` with two tenants and a placeholder connection | V8.2, V8.4 | Mitigated by plan |
| T402-06 | Audit actor | S, R | The actor is chosen by the caller (an `AuditEntry` member), or a placeholder is written when no person is resolved. | Low | M402-03; R-P07; `ck_audit_records_actor` redefined, never dropped; append-only grants unchanged (42501 tests) | V16.3, V8.2 | Mitigated by plan |
| T402-07 | `RequestCaller.Set` | E, R | A tenant or admin scope exists without a person, so a module fails late or attributes work to nobody; or a tenant-less non-admin gets a person. | Low | M402-03: preconditions 1 to 4 before the once-only check; `PersonId` abstract (T401-09 closed) | V8.2, V15.3 | Mitigated by plan |
| T402-08 | B3, envelope caller | S, T | A non-canonical or forged caller id becomes the audit actor of a message scope. N-A: the check is syntax, not provenance; a Keycloak `sub` is also a canonical UUID. | Low | M402-04; stamp overwrites any caller-supplied header; R14 bans the unstamped buses; no transport (MediatorOnly). Durable messaging stays T334-15 (#243 item 231-1) | V9.1, V16.3, V2.2 | Mitigated; provenance residual (R-ENVELOPE-PROVENANCE) |
| T402-09 | B3, reserved scope | E | An envelope naming the platform scope runs a handler under a tenant id reserved for admin links. | Low | M402-04 (refused as `malformed` before the caller is read); the stamp cannot produce it (admin scope is `None`, claim equal to the scope is a 403) | V8.2, V8.4 | Mitigated (defence in depth) |
| T402-10 | Log hash | I | The Api's `HashPerson(P)` collides with or is testable against another label under the same key; a raw person id or `sub` reaches a log line; an Api path keeps calling `Begin(string, string)` (the old label). | Low | M402-04: own label `decisya.person_id.v1\0`, prefix-distinct from `decisya.user_id.v1\0` and the BFF's `decisya.bff.ratelimit.session.v1\0` (all three verified distinct at their first differing byte); HMAC-SHA256, same 32-byte minimum key from the environment; `UserIdHasher` pinned reader (R-P24); masker in the catalogue. Gap: F402-04 | V11.4, V16.2, V14.2 | Mitigated; gap fix-now |
| T402-11 | Exported telemetry | I | A person id, `sub` or amount sits in a tag of a source the host exports but R-P15 does not listen to. | Low | R-P15 listens on `Decisya.*` only, while `ServiceDefaults/Extensions.cs:84-102` exports `Decisya.*`, `Ostium.*`, ASP.NET Core and HttpClient. F402-03 | V16.2, V14.2 | Open (fix-now) |
| T402-12 | B4, guards | T, I | The guard runs after DDL, outside the migration's transaction, or not at all on one path; its message carries a row value; a migration deletes or rewrites rows to pass. | Low | M402-05. One gap: an operation with `suppressTransaction: true`, or an index built `CONCURRENTLY`, runs outside EF's transaction, so a later `RAISE` would not roll it back. F402-02 | V15.3, V16.5, V14.2 | Mitigated; gap fix-now |
| T402-13 | B4, split schema | D | The Migrator migrates Tenancy (and grants), then the Audit guard refuses: Tenancy is keyed by person, Audit is not. G2's "nothing changed" holds per context, not per Migrator run. | Low | The Migrator exits non-zero and gates the Api (AppHost and stack). If an Api ever ran anyway, every audit write fails on the missing column, so audited commands fail closed. Recovery is the runbook step. | V15.3, V13.1 | Mitigated (fails closed) |
| T402-14 | B5, runbook | D, E | The step removes the volume (and Keycloak's database and users with it), or recreates a **stack** database without the hardening `20-decisya-db.sh` applies at first init (owner `decisya_migrator`, `REVOKE ALL ON DATABASE decisya FROM PUBLIC`, `REVOKE ALL ON SCHEMA public FROM PUBLIC`). A plain `CREATE DATABASE decisya;` as `postgres` matches the dev AppHost, but on a stack it yields a `postgres`-owned database that PUBLIC may connect to; the non-superuser migrator then cannot create schemas, and the obvious repair widens grants. | Low | G2: drop only `decisya`, never the volume, local socket. Gap: F402-01 | V13.2, V14.2 | Open (fix-now) |
| T402-15 | Removal of `UserId` | I | A module or a test double reaches the `sub` another way after the member goes. | Low | R-P03 (exact shape), R-P14 static part (`CallerIdentity.get_UserId` pinned to three types), R-P05/R-P06 (no identity column), `RequestCaller` the only `ICurrentCaller` in `src` (verified by Grep) | V14.2, V15.2 | Mitigated by plan |
| T402-16 | Tenant-less non-admin lines (BC-6, N-D) | R | Api lines of a tenant-less non-admin lose `user_id`, so a misconfigured identity is followed only by `trace_id` to the BFF's line. | Low | Accepted by G2; the BFF keeps `Hash(sub)`; `trace_id` joins them (R-LOGPAIR, accepted by Marco) | V16.3 | Accepted |

## MUSTs (in the plan; G6 verifies each against the diff)

- **M402-01 (T402-01, T402-02; Story 1, Story 9, NFR-96, NFR-32): the gate keys by the caller's person and catches one race only.** The reserved-tenant check stays the first statement, before any query. `caller.PersonId` is read once, at use time, after it. Membership is matched only by `PersonId` through the tenant filter, and an existing tenant is never joined. The catch matches SQLSTATE 23505 **and** the ordinal constraint name `PK_tenants` or `ux_memberships_tenant_person`; anything else (23514 included) propagates with no second insert. A refusal is the generic 403, fixed-text 2101/2102 (no identity, person or tenant value in message or state) and the refused counter. Proof: R-P16 (20 parallel requests × 20 runs, real Postgres: 1 person, 1 link, 1 membership, 0 5xx), `TenantMembershipGateConstraintMatchingTests`, and R-P17 with the refused non-member (two requests: 403 each, 1 link, 0 memberships).
- **M402-02 (T402-04, T402-05; Story 2, NFR-95): object-level authorization and no id at the boundary.** `TenantOwnerAuthorizationHandler`, `CallerTenantRole`, `GetMeAsync` and `GetMembersAsync` read only through `TenancyDbContext`'s filter, by `caller.PersonId`, never `IgnoreQueryFilters`, never an identity id. `/api/tenancy/members` stays under `Tenancy.Owner` and `no-store`, and its items have exactly `role` and `isCaller`. `TenantMemberSet` is internal and unattributed, returns empty with **no query** unless the ambient resolution is `Tenant`, and reads the tenant at use time. R-P20 enumerates every tenant-facing route from `EndpointDataSource` with two tenants and fails on an uncovered one.
- **M402-03 (T402-06, T402-07; Story 3, Story 8): the caller carries only a person, and the writer fails closed.** `ICurrentCaller` declares exactly `PersonId` (abstract) and `IsPlatformAdmin`. `RequestCaller.Set` checks preconditions 1 to 4 (no `Invalid`; no uninitialized person; a person required for `Tenant` and for a platform admin; none for a tenant-less non-admin) before the once-only check. `AuditWriter` reads `ICurrentCaller.PersonId` itself, after the ambient check and before any SQL, and turns its `InvalidOperationException` into its own fixed text with no row written. `AuditEntry` and `AppendAsync` gain nothing. `CallerActor.IsKnown` swallows `InvalidOperationException` only. R16 bans `get_PersonId` (on `ICurrentCaller` and `RequestCaller`) and `get_ResolvedPerson` at construction.
- **M402-04 (T402-08, T402-09, T402-10; Story 4, Story 5): the person id leaves the request only as the canonical header or a keyed hash.**
  - Send: the stamp writes `caller.PersonId.ToCanonicalString()` and overwrites any caller-supplied value.
  - Receive, in this order: tenant; reserved scope refused as `malformed`; `PersonId.TryParse` only, else `no-caller`; fresh scope `Set(resolution, person, false, false)`, populated scope refused on any difference in resolution, `ResolvedPerson`, admin or MFA; then `BeginForPerson`. A refusal is `Stop`, no handler, no audit row, log 6000 with no header value.
  - Logs: `HashPerson` is HMAC-SHA256 under the existing key over `"decisya.person_id.v1\0" + canonical text`, first 16 bytes as hex; uninitialized throws; `Hash(string)` and its label stay for the BFF. No Api type calls `Begin(string, string)`. R-P14 (canary P in D, N and upper-case forms, canary `sub`, stdout and OTLP) and R-P24 (pinned readers: the five named) hold.
- **M402-05 (T402-12; Story 7, NFR-94): the guards refuse, inside the transaction, and touch no row.** Each migration's `Up` and `Down` start with the guard (`LOCK TABLE … IN ACCESS EXCLUSIVE MODE`, then `RAISE … ERRCODE 'P0001'` with the fixed `RefusalMessage`, which holds no single quote and no row value). The scaffolded nil default is deleted from the added `uuid not null` column. Neither migration source nor script contains `DELETE FROM`, `UPDATE … SET`, `TRUNCATE`, `DeleteData`, `UpdateData`, **`suppressTransaction: true` or `CONCURRENTLY`** (F402-02). Grants are unchanged. Proof: R-P19 through `MigrationRunner.RunAsync` on real Postgres (seeded table: P0001, exact message, table, columns, row and `__EFMigrationsHistory` unchanged; empty tables: new columns, index, checks, grants as before).

## Findings

| Id | Severity | ASVS 5.0 id | Where | Finding | Fix | Disposition |
| --- | --- | --- | --- | --- | --- | --- |
| F402-01 | Low | V13.2, V14.2 | `docs/runbooks/development-database.md` (new, devops) | G2 says a stack database "follows the same rule", but the dev command (`CREATE DATABASE decisya;` as `postgres`) drops the stack's first-init hardening from `deploy/postgres/init/20-decisya-db.sh:53-58`. The step also leaves a `pg_dump` file inside a persistent container. | The runbook (1) keeps the dev form as G2 wrote it; (2) gives the stack form, verbatim from the init script: `CREATE DATABASE decisya OWNER decisya_migrator;`, `REVOKE ALL ON DATABASE decisya FROM PUBLIC;`, then in `decisya` `REVOKE ALL ON SCHEMA public FROM PUBLIC;`. Or it says that a stack recreation is out of scope and must stop for its own issue; (3) names the commands never to use: `docker volume rm`, `docker compose down -v`, and removing the volume from the VS 2026 Containers window; (4) deletes the dump inside the container after `docker cp`, and puts the copy outside the repository; (5) puts no password on a command line (local socket only). | fix-now |
| F402-02 | Low | V15.3 | R-P19 (`PersonIdMigrationGuardTests`, new) and both migration sources | The guard's "one transaction" property holds only while every operation in the migration runs inside EF's transaction. `migrationBuilder.Sql(…, suppressTransaction: true)` or a `CONCURRENTLY` index runs outside it, and a later `RAISE` would not undo it. | Add `suppressTransaction: true` and `CONCURRENTLY` to R-P19's source scan of both `.cs` files and both scripts, with a red fixture. | fix-now |
| F402-03 | Low | V16.2 | R-P15 (`PersonIdTelemetryTests`, new) | The listeners cover `Decisya.*` only. The host also exports `Ostium.*`, ASP.NET Core and HttpClient (`ServiceDefaults/Extensions.cs:84-102`), and NFR-95 covers every exported metric attribute. | Listen on every source the host exports (or on all sources) during the canary request and message. Keep the assertion as it is. | fix-now |
| F402-04 | Low | V11.4, V16.2 | R-P14 static part (`PersonIdLogInputRuleTests`, new) and `UserIdHasherTests` | (a) The ban on `ILogEnrichmentContext.Begin(String,String)` covers `Decisya.Api` only. A module that later references ServiceDefaults could log an identity-id hash under the old label, and no rule would see it (no module references it today, verified by Grep). (b) Domain separation rests on three labels under one key: `user_id.v1`, `person_id.v1` and `bff.ratelimit.session.v1`. Only two of them are compared (Story 5). | (a) Scope the ban to every `Decisya.*` assembly except `Decisya.Bff` and `Decisya.ServiceDefaults`. (b) One unit case: the three labels are pairwise distinct and none is a prefix of another. | fix-now |
| B402-01 | Low | V8.4, V14.2 | the G2 and G3 of EP-12, EP-18, EP-25, EP-28 and ADR-0026 D-4 | N-1's containment is procedural: binding text, plus R-P10 forcing a G2. No rule can yet stop an IdentityOps query from treating `identity_links` filtered by `tenant_id` as "the tenant's persons", because no such surface exists. | The first issue that adds an IdentityOps read, delete or relink surface adds (1) a test: a refused non-member's orphan link under T survives T's erasure and goes with the identity's closure, selected by person id; and (2) a rule or test: no IdentityOps query selects links by `tenant_id` alone. Record in #243 as an input to those G3s. | backlog (#243) |

Findings to count for G6: F402-01 to F402-04 (fix-now, Low) and B402-01 (backlog, Low).

## Residual risk at full scope (after the MUSTs and the fix-now items)

| Residual | Rating | Prevented / detected / contained |
| --- | --- | --- |
| **R-ORPHAN-LINK** (N-1, T402-03; continues R-LINK-BEFORE-GATE) | **Low** | **Not prevented.** A `tenant_id` claim naming an existing tenant where the identity has no membership causes it: a realm misconfiguration, a second account given the same attribute, or two new identities racing for one new tenant (the loser gets 2102). This rests on #401's premise that the attribute is admin-managed in the realm; not re-verified here. **Bounded:** one row per identity (global unique `identity_id`), no second link on repeat. **Detected:** 2101/2102 and the refused counter. The line's enrichment carries the foreign `tenant_id` and the hashed person, never the identity id, so finding the identity needs the link itself. **Not contained** technically until a relink (EP-18 or EP-25) or the identity's closure removes the row. Until then the identity is also refused under every other tenant, its intended one included (R-STICKY-SCOPE), and only owner SQL or a recreated development database repairs it. The row records that the identity presented T, so the foreign tenant id sits beside the identity id in `identity_ops` until closure. Misuse by a later feature is contained only by G2 text and R-P10 (B402-01). |
| **R-ENVELOPE-PROVENANCE** (N-A, T402-08) | **Low** | The receive side cannot tell a person id from a canonical-looking `sub`. Prevented today by provenance: one in-process writer that overwrites, unstamped buses banned (R14), no transport. **Nothing contains it once a transport or durable store exists**, until #243 item 231-1's G3 makes the header integrity-protected (T334-15, S334-05). |
| **R-LOGPAIR** (accepted by Marco with ADR-0028) | **Low** | Unchanged in kind. The Api now writes `HMAC(K, person)` and the BFF `HMAC(K, sub)`, paired on `trace_id`. With K, the log store re-links them within the telemetry retention. Contained only by K's custody and OQ-08's retention bound. |
| **R-INTERIM** | **Low → closed for Tenancy and Audit at merge** | Until merge, a real user's identity id could reach append-only audit rows. After merge, NFR-94 holds for Tenancy and Audit, proven by R-P05 and R-P06. The real-user gate stays procedural (EP-13#8 names "I-1a and I-1b merged"). A stack database with rows would make the guard refuse (detect only). |
| **R-DEVDB** (T402-14) | **Low** | The step is manual and destructive. Only the runbook's text (F402-01) and the fact that `DROP DATABASE` names one database protect Keycloak's database. Nothing technical stops a volume removal. Recovery from that is a realm re-import plus new dev users (the realm users would be lost). |
| R-PSEUDO, R-COPYOUT, R-CLOSURE-TAIL, R-STICKY-SCOPE, R-AVAIL-IDOPS | unchanged | As #334 and #401 state them. ADR-0028 decision 9's link-removal wait (R-CLOSURE-TAIL) still rests on EP-12 and ADR-0026 D-4. |

## Changes the architecture note needs (the architect's to make before G4 starts)

1. R-P19: add `suppressTransaction: true` and `CONCURRENTLY` to the source scan (F402-02).
2. R-P15: listen on every exported source, not `Decisya.*` only (F402-03).
3. R-P14 static part: the scope is every `Decisya.*` assembly except Bff and ServiceDefaults. `UserIdHasherTests` adds the three-label case (F402-04).
4. "Development database": the stack form or an explicit out-of-scope line, the never-use commands, dump clean-up, and no password in argv (F402-01).

## Notes for G4 and G5 (not findings)

- Story 9's "warning with no identity, tenant or person value" is read as G2 N-B reads it: the message and its state. The enrichment fields stay. G5 asserts that no raw P, raw `sub` or tenant value appears in the message or its state.
- G1 Story 4's example "an identity service id (a sub claim)" holds only for a non-canonical `sub` (G2 N-A). G5 uses such a form and says so. A canonical-looking `sub` is accepted by design and is the R-ENVELOPE-PROVENANCE residual.
- R-P08 (d) (G2 N-3) closes #401 G6's watch item; G6 checks that the signature scan has both red fixtures.
- Documents checked (G1, G2): no IP literal, no secret value, and no UUID literal other than the nil UUID in the check constraints and the guard description, which is not an identifier. The platform-scope value must not appear in this PR's docs or PR body.

## Decisions for Marco

None. Every item above is a few lines in a file this PR creates or changes, or a backlog input to a named later G2/G3. Nothing changes ADR-0028, an invariant or a floor.

One fact for Marco to confirm before the next deploy that carries this merge: **if any deployed stack database exists** (for example the NAS Container Manager deploy), its `decisya` database must be recreated empty with the stack form of F402-01 **before** the Migrator runs there. Otherwise the guard refuses and that stack's Api does not start, which is safe but is an outage.
