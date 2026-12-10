<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #401 -->
# Threat delta: person id type, identity link and caller resolution (issue #401, ADR-0028 part 1 of 2)

- Inputs:
  - manifest `docs/ai/pipeline/401.md` (feature, full tier, host run);
  - G1 `docs/requirements/401-person-id-link.md` (Stories 1 to 8) and NFR-94 to NFR-97 (`docs/requirements/nfr.md`);
  - G2 `docs/architecture/401-person-id-link.md` (PASS-WITH-NOTES; N-5 lists the residuals to rate);
  - ADR-0028 and its threat model `docs/security/threat-models/334-person-id.md`, already accepted. This delta does **not** re-rate what #334's G3 rated (the design, T334-01 to T334-15). It rates only what this plan adds or makes concrete.
  - For facts, read on 2026-12-09 from `main` plus this branch (the branch changes docs only): `CallerContextMiddleware`, `CallerIdentity`, `RequestCaller`, `TenantResolution`/`TenantId` parsing, `TenantDbContext` (save-time guard), `TenantMembershipGate`, `MigrationRunner`, `Program.cs` (middleware order, exception handlers), `AppHost.cs`, `docker-compose.stack.yaml`, `stackguards.py` (`SECRET_CONSUMERS`), `ci.yml` (integration loop), the BFF rate limits, `ApiBoundaryTests` (ProjectReference pin), `tests/Decisya.TestInfrastructure`.
- Mode: threat delta of the concrete G4 plan, before code. G6 checks the MUSTs and the fix-now items against the diff.
- Level: ASVS 5.0 L2, with V6 and V7 at L3. Ids are given at section level, as in #334 and the baseline. Check the numbers against the official 5.0 text before copying them into a compliance artefact.
- Ids: T401-xx (threats), M401-xx (MUSTs: controls already in the plan that G6 verifies), S401-xx (SHOULDs; each marked fix-now or backlog), B401-xx (backlog). R-P, N- and S334 ids are G2's and #334's.
- Reviewer: security-reviewer agent, 2026-12-09, G3. Reads only; no network fetch; no dependency audit at this gate (the plan adds no package; G6 runs `dotnet list package --vulnerable --include-transitive`). The skill's step "record the path in the manifest" is left to the orchestrator: the caller told me not to edit the manifest.

## Verdict

**PASS-WITH-NOTES.** The plan implements ADR-0028 as #334's G3 rated it, and every refinement tightens:
- the resolver failure is fail-closed (generic 500, no handler runs, `RequestCaller.Set` never runs);
- the platform-scope claim is refused before the admin check and before any query, and Tenancy now refuses a reserved tenant id at its only tenant-creating path (verified: `TenantMembershipGate` is the one place in `src` that adds a `Tenant`);
- the resolver's context is not in DI and writes through `TenantDbContext`'s save-time guard (verified: an added entity whose `TenantId` differs from the passed scope throws before SQL);
- the new role holds `SELECT` and `INSERT` only, through the existing converging grant step;
- the secrets follow the #341 pattern and the stack's exact per-service secret table.

**No High, no Medium.** Four Low items are a few lines each in files this PR creates or changes (S401-01 to S401-04, fix-now). Two Low items go to the backlog or to #402's G2 (B401-01, B401-02). The MUSTs below are controls already in the plan. If G6 finds one dropped, G6 gives BLOCK.

## Data flow and trust boundaries (after #401, interim until #402)

```mermaid
flowchart LR
  U(["Browser<br/>(cookie only)"])
  KC(["Keycloak<br/>sub, tenant_id, roles"])
  subgraph stack["Decisya stack"]
    BFF["BFF (unchanged)<br/>300 req/min/session to the Api"]
    subgraph API["Api process"]
      EH["UseExceptionHandler<br/>generic 500"]
      CC["CallerContextMiddleware<br/>1 claims (as today)<br/>2 claim = platform scope: 403<br/>3 scope: claim tenant | platform (admin) | none<br/>4 IdentitySubject.TryCreate, else 403<br/>5 IPersonResolver<br/>6 RequestCaller.Set once"]
      IDO["IdentityOps<br/>PersonResolver: own context,<br/>ResolverScope(passed scope)"]
      GATE["Tenancy membership gate<br/>reserved tenant: 403 before any query"]
      H["Handlers"]
    end
    MIG["Migrator<br/>owner connection"]
    PG[("Postgres<br/>identity_ops.identity_links<br/>role decisya_identity_ops: SELECT, INSERT")]
  end
  subgraph test["Test hosts only (never src)"]
    DBL["In-memory IPersonResolver double"]
  end
  U -- "B1 cookie" --> BFF
  KC -- "B0 tokens" --> BFF
  BFF -- "B2 Bearer" --> CC
  CC -- "B3 scope + subject (one write on first request)" --> IDO
  IDO -- "B4 identity_ops pool 20, 5 s / 5 s" --> PG
  MIG -- "B5 migration + grants" --> PG
  CC --> GATE --> H
  CC -. "exception" .-> EH
  DBL -. "replaces IDO on placeholder hosts" .-> CC
```

- **B2 to B3** are unchanged in trust: the identity and the tenant claim come from the validated token (Ostium JWT, single issuer). New: B3 is a **database read on every authenticated tenant or admin request**, and a write on the first one, before routing and before authorization policies.
- **B4** is a new connection pool and role. **B5** gains one migration and one role.
- The test double is a new **test-only** substitute for B3/B4 (T401-08).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T401-01 | B3/B4, resolver failure | D, E | `identity_ops` fails (outage, revoked grant, pool timeout) and the request reaches a handler without a person, or the failure detail reaches the client. | Low | M401-01. Exceptions propagate to `UseExceptionHandler` (verified first in the pipeline, generic in every environment); `Set` never runs; outage test in two forms with canary sub. | V16.5, V13.2, V15.3 | Mitigated |
| T401-02 | B2/B3, platform scope claimed | S, E | A token whose `tenant_id` equals the platform scope is treated as a tenant: a link, a tenant row or an Owner membership is created under the scope reserved for admins. | Low | M401-02. Step 2 compares the **parsed** `TenantId` (verified: `TryParse` trims and is case-insensitive, so variants match), before the admin check and before the resolver. Tenancy refuses a reserved ambient tenant before any query (S334-01); the gate is the only tenant-creating path. | V8.2, V8.4 | Mitigated |
| T401-03 | Platform scope value in source | E, T | R-P11's IL scan pins the readers of `IdentityOpsScopes.get_Platform`. A copy of the **literal** (`new Guid("…")`, `TenantId.Parse("…")`) in another `src` type mints the scope without calling the getter, and no rule sees it. | Low | S401-03 (fix-now) | V8.2, V15.2 | Open (fix-now) |
| T401-04 | B5, grants | E, I | The new role, or another module role, holds more than `SELECT`/`INSERT` on the only identity-id ↔ person-id link. | Low | M401-03. `ProvisionModuleRoleAsync` revokes then grants in one transaction (verified), revokes PUBLIC and the history table; audit step revokes from the new role. Gap: a grant on `identity_ops` to **another** module role is never revoked by a re-run (only R-P18 at CI time would see it). S401-04 | V13.2, V8.4 | Mitigated; gap fix-now |
| T401-05 | B3, write through a passed scope | E | The resolver reads or inserts outside the passed scope (`IgnoreQueryFilters`, ambient tenant, raw ADO.NET). | Low | M401-04. Own context, not in DI (R-P08 e); `ResolverScope`; `TenantDbContext`'s save guard refuses an added row whose `TenantId` differs from the scope (verified); R-P17 on real Postgres. | V8.4, V15.2 | Mitigated |
| T401-06 | B4, connection string | D, I | `IdentityOpsConnection.Limit` overrides pool size and timeouts only. A string carrying `Pooling=false` disables the pool cap (one server connection per request); one carrying `Include Error Detail=true` puts the 23505 `Detail` (`Key (identity_id)=(<sub>)`) into a propagated exception and the 500's log line. Today the strings are generated (AppHost, `stackctl`) and error detail is banned by `ApiBoundaryTests` and `stackguards`, so this is detect-at-CI, not prevent-at-run. | Low | S401-01 (fix-now) | V13.2, V16.2, V14.2 | Open (fix-now) |
| T401-07 | B4, pool and server limits | D | Every authenticated request now needs an `identity_ops` connection. Postgres runs with the default `max_connections` (no override in the stack) while the three existing module pools keep Npgsql's default cap of 100 each. A burst on any module pool can exhaust the server's slots, and then every authenticated request gets the 500, not only that module's. | Low | Pool 20 and 5 s bounds (S334-03); BFF 300 req/min per session (verified); fail-closed. B401-01 | V13.2, V15.1 | Backlog |
| T401-08 | Test double | T (false assurance), E | The double never refuses and ignores the scope. A middleware regression that passes a `None` scope or the wrong tenant, or that resolves a moved identity, stays green on every placeholder host; only the Integration tests catch it, and the pre-push hook does not run them. A double that ships in production would remove the link check altogether. | Low | M401-05 (the Api's ProjectReference pin keeps `TestInfrastructure` out of production; real resolver tests run in CI on every PR). S401-02 (fix-now) | V15.2, V15.3 | Mitigated; fidelity fix-now |
| T401-09 | `ICurrentCaller.PersonId` default member | D | An implementer that does not override it throws on read. | Low | Fails closed with fixed text. Only `RequestCaller` implements `ICurrentCaller` in `src` (verified); the shape test pins the interim shape; #402 makes it abstract. | V15.3 | Mitigated |
| T401-10 | AppHost parameter, Compose secret | I | The role password reaches a service that does not need it, or is weak, or lands in source. | Low | #341 pattern: generated 32-character alphanumeric secret parameter, matches the Migrator's validation; `SECRET_CONSUMERS` is an exact per-service table (verified), so a mount on the BFF fails `stackguards`; `connection_string()` omits error detail; composition tests. | V13.3, V13.2 | Mitigated |
| T401-11 | CI integration loop | T | The CI change widens permissions, adds an action or exposes a secret. | Low | One more path in the existing loop; no action, permission, secret, job or runner change; public repository, so no cost. `test_ci_integration.py` requires the entry. | V15.2 | Mitigated |
| T401-12 | B3, first scope is sticky (N-1) | D, R | An identity whose tenant claim changes, that gains or loses the admin role, or that first arrived with the role **and** a tenant (the R-2 misconfiguration), is refused with 403 for good. This includes Marco's own admin identity. | Low | ADR-0028 decision 4. Detected: `persons.refused` and warning 8001. Recovery: owner SQL or a recreated development database only (no application role has `UPDATE` or `DELETE`), until EP-18 or EP-25. PR body names it (G2 N-1). | V8.2, V16.3 | Accepted (ADR-0028) |
| T401-13 | B3 before the membership gate | I, T | The link is minted under the claim's tenant **before** the gate decides membership. A caller whose claim names a tenant where the gate refuses them (an existing tenant, no membership of their own) keeps a link under that tenant's id. No row reads it in #401; from #402 on, a closure or relink that selects links by `tenant_id` would touch a non-member's link. | Low | B401-02 (#402 G2 input) | V8.4, V14.2 | Backlog |
| T401-14 | B3, admin without MFA | E | An admin token without the MFA level reaches the resolver (it runs before authorization) and provisions the platform-scope link. | Low | The link grants nothing; every `/api/admin` route still needs `Admin.PlatformAdmin` and `Api.AdminMfa`. The token is already validated. | V8.2, V6.3 | Mitigated by design |
| T401-15 | New log events and the 500 path | I | A log line, span or exception carries the sub, the tenant or the person id. | Low | Events 2003, 2005, 2103, 8000, 8001 fixed text; span attribute `result` only; counters tagless; the resolver runs before log enrichment, so the 500 line carries `trace_id` and no hashed `user_id`; EF sensitive logging banned; Story 8 and outage tests with canaries. S401-01 closes the error-detail half. | V16.2, V16.5 | Mitigated |

The behaviour changes in G2's table that are not listed above (sub over 255 characters or with control characters refused with 2005; the HTTP converter on three options instances; `AddTenancyModule` taking the reserved ids as a required parameter with no default) only tighten. They need no rating beyond #334's.

## MUSTs (in the plan; G6 verifies each against the diff)

- **M401-01 (T401-01, NFR-97): fail closed.** The middleware has no `catch` around `ResolveOrProvisionAsync`; any exception other than the one named 23505 reaches `UseExceptionHandler`. `Refused` and a failed `IdentitySubject.TryCreate` give the generic 403. `RequestCaller.Set` runs only after a `Resolved` or `Provisioned` result for a tenant caller or a platform admin. Proof: `IdentityOpsOutageTests` (both forms, no row, test-only endpoint not hit) and `CallerContextTests`.
- **M401-02 (T401-02): the platform scope is never a tenant.** Step 2 runs before step 3 and before the resolver, compares parsed `TenantId` values, and writes the generic 403. `TenantMembershipGate.EnsureAsync` checks the reserved set as its first statement, before any query. `AddTenancyModule` takes the set as a required parameter with no default and copies it into a frozen set. Proof: R-P11, including the S334-01 red case on real Postgres.
- **M401-03 (T401-04): least privilege.** `decisya_identity_ops` gets exactly `["SELECT", "INSERT"]`, no `TableGrant`, and joins the audit step's `moduleRoles` (revoke only, never a writer). Proof: R-P18 exact ACL, 42501 for `UPDATE`, `DELETE`, `TRUNCATE`.
- **M401-04 (T401-05): the resolver cannot leave its scope.** `IdentityOpsDbContext` is not registered in DI (R-P08 e). The resolver builds it only from the passed scope, never calls `IgnoreQueryFilters`, uses no raw SQL, and throws for a non-`Tenant` scope before any query. Proof: R-P17 with two tenants on real Postgres.
- **M401-05 (T401-08): the double stays in tests, and the real path runs in CI on every PR.** The double lives under `tests/`; `Decisya.Api.csproj`'s ProjectReference pin moves from 6 to exactly 7 (adds `Decisya.Modules.IdentityOps` only). `tests/Modules/Decisya.Modules.IdentityOps.Tests` joins the `ci.yml` integration loop, and `Decisya.Api.Tests` (Story 1, Story 3, race, isolation, outage) stays in it.

## Fix-now (Low, a few lines in files this PR creates or changes)

- **S401-01 (T401-06, T401-15): `IdentityOpsConnection.Limit` pins two more keys.** Besides pool size 20, minimum 0, command timeout 5 s and timeout 5 s, it sets `Pooling = true` and `IncludeErrorDetail = false`, whatever the input says. `IdentityOpsModuleTests` adds both to its "whatever the input" case. The redaction of the 23505 detail then holds by code for this connection, not only by the source scan and `stackguards`.
- **S401-02 (T401-08): the double honours the contract it replaces.**
  - It throws `InvalidOperationException` for a non-`Tenant` scope, as the real resolver does.
  - It remembers the scope of each subject's first call and returns `Refused` when the same subject arrives under another scope.

  If an existing test fails because of the second point, that test relies on behaviour N-1 removes. G5 reports it in the G5 record and the PR body; it never loosens the double to keep it green.
- **S401-03 (T401-03): one copy of the literal in `src`.** `IdentityOpsContractsTests` (R-P10) also scans `src/**` and `deploy/**` text files for the platform value, in any case and with or without hyphens. It fails unless the only hit is `IdentityOpsScopes.cs`. The test file's own pinned copy is the second and last copy. This covers what the IL reader rule cannot see.
- **S401-04 (T401-04): the grant step converges for every module role.** After `ProvisionModuleRoleAsync` for IdentityOps, `MigrationRunner` revokes all privileges on schema `identity_ops`, its tables and its sequences from the other module roles (`decisya_tenancy`, `decisya_entitlements`, `decisya_ledger`), as the audit step already does for `audit`. R-P18's "after a run that finds the ACL widened" case includes another module role that holds `SELECT` on `identity_links`.

## Backlog

- **B401-01 (T401-07; #243, Low): pool budget against the server.** Set an explicit maximum pool size on the Tenancy, Entitlements and Ledger connections. Then make sure the sum of every pool, plus Keycloak and the Migrator, stays below the stack's `max_connections`, which is set explicitly, and pin that in `deploy/tests`. This concerns code that #401 does not change. #401 only makes the shared failure reach every request.
- **B401-02 (T401-13; #402 G2 input, Low): a link under a tenant where membership was refused.** #402's G2 states what happens to such a link when the gate refuses, and whether the gate's refusal should log the case. EP-12 (closure) and EP-18/EP-25 (relink) must not select links by `tenant_id` alone as "the tenant's persons".

## Residuals of G2's N-5, rated at full scope

| Item | Rating | Prevented / detected / contained |
| --- | --- | --- |
| New write on the authentication path (ADR-0012 point 6 extended to one insert) | **Low** | Prevented: the passed scope, the save-time guard, no DI registration, the reachability rule R-P02. Detected: R-P17 and R-P08 (e) in CI. A wrong scope chosen by the **middleware** itself is detected only by `CallerContextTests` and the Integration tests (S401-02 strengthens the unit side). |
| The double in test hosts | **Low** | Prevented from reaching production by the Api's ProjectReference pin (M401-05). Not prevented: a local push is green with the real path broken, because pre-push runs no Integration test. Detected: CI on every PR. Contained: the PR cannot merge red. |
| The 5 s bounds | **Low** | During an `identity_ops` outage, each authenticated request waits up to 5 s, then gets the 500. The pool bounds how many wait. **Nothing contains the outage itself**: the whole authenticated product is unavailable by design (NFR-97). Detection is `resolutions.failed` and the 500 log lines only; no alert and no health check exists for any module database, so someone must look. |
| The 403 for a moved identity (N-1) | **Low** | Not prevented: a realm edit, an admin-role toggle or the R-2 misconfiguration at first sign-in triggers it. Detected: `persons.refused` and warning 8001. Recovery needs owner SQL or a recreated development database; **nothing repairs it automatically** until EP-18 or EP-25. It can lock out Marco's own admin identity. |

## Changes the architecture note needs (the architect's to make)

1. "Internal module surface", `IdentityOpsConnection.Limit` bullet, and the (S334-03) rule row: add `Pooling = true` and `IncludeErrorDetail = false` (S401-01).
2. "Test hosts": the double throws for a non-`Tenant` scope and returns `Refused` on a scope mismatch; G5 reports any existing test that changes (S401-02).
3. Rule R-P10: add the source scan for the literal (S401-03).
4. "Schema, migration, role and grant step" and rule R-P18: the revoke from the other module roles, and the widened case with another role (S401-04).
5. "Notes": a line carrying B401-02 to #402's G2, beside N-2.

## Notes for G4 and G5 (not findings)

- `IdentityOpsOutageTests` alters a **cluster-wide** role (`NOLOGIN`) and terminates its backends. It should run in its own non-parallel collection, or on its own container, so the race test and the other `identity_ops` tests on a shared container do not fail at random. A flaky NFR-96 test invites a weaker assertion.
- The documents checked (G1, G2) carry no UUID or IP literal. The platform value must appear only in `IdentityOpsScopes.cs` and its pin test, never in a doc, a log or the PR body.

## Questions for Marco

None. Every item above is a few lines in a file this PR changes, or an input to a named later G2. Nothing here changes ADR-0028, an invariant or a floor.

## Residual risk after #401 (with the MUSTs and S401-01 to S401-04)

- **R-AVAIL-IDOPS:** every authenticated tenant and admin request depends on one pool and one role. An outage fails closed and is detected only by the counter and the logs. Recovery is automatic once the database returns. Nothing alerts.
- **R-STICKY-SCOPE (N-1, T401-12):** a moved identity is locked out until EP-18 or EP-25. The only repair is owner SQL.
- **R-LINK-BEFORE-GATE (T401-13):** a link can sit under a tenant the person does not belong to. It is harmless in #401 and bounded by B401-02 in #402.
- #334's residuals (R-PSEUDO, R-COPYOUT, R-INTERIM, R-CLOSURE-TAIL) are unchanged. R-INTERIM holds until #402 merges, and the real-user gate (EP-13#8) still names "#401 and #402 merged".
