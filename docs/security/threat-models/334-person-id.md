<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #334 -->
# Threat delta: a pseudonymous internal person id (issue #334, ADR-0028, OQ-39)

- Inputs:
  - manifest `docs/ai/pipeline/334.md` (docs-only class, full tier; Marco's G1 D-1 to D-3 and G2 Q-1 to Q-3, 2026-12-08);
  - G1 `docs/requirements/334-person-id.md` (P-1 to P-11, Stories 1 to 7) and NFR-94 to NFR-96 (`docs/requirements/nfr.md`);
  - G2 `docs/architecture/334-person-id.md` (its note N-A lists the residuals to rate);
  - ADR-0028 `docs/adr/0028-pseudonymous-internal-person-id.md` (Proposed);
  - for facts only: ADR-0012 point 6, ADR-0026 decision 10, `CallerContextMiddleware`, `TenantMembershipGate`, `UserIdHasher`, the BFF's log enrichment (`AuthEvents`, `RateLimitResponses`), `docs/security/personal-data-catalogue.json`, the `UserIdHashKey` secret in `deploy/compose/docker-compose.stack.yaml`.
- Mode: threat delta of the **target design**, before acceptance. #334 ships documents only. The MUSTs below are changes to ADR-0028 and its architecture note, made **before Marco accepts the ADR**; G6 checks them. The fix-now items are a few lines each in the same files. The SHOULDs go to I-1a's or I-1b's G2 (as acceptance inputs) or to the phase backlog #243.
- Level: ASVS 5.0 L2, with V6 and V7 at L3. Ids are given at section level, as in the baseline. Check the numbers against the official 5.0 text before copying them into a compliance artefact.
- Ids: T334-xx (threats), M334-xx (MUSTs), F334-xx (fix-now, a few lines), S334-xx (SHOULDs), Q334-x (Marco's questions). P-, D-, R-P and I-1x ids are G1's, G2's and the ADR's.
- Reviewer: security-reviewer agent, 2026-12-08, G3. Reads only; no network fetch. The skill's step "record the path in the manifest" is left to the orchestrator: the caller told me not to edit the manifest.

## Verdict

**PASS-WITH-NOTES.** Option 1 with format (f1) is the right design:
- Decisya alone mints the id, from the OS random generator, with no input (P-3).
- One deletable row in one schema, with one role holding only `SELECT` and `INSERT`, is the only link.
- "Who" in an audit record comes from the link resolved from the validated token, never from a claim, a realm attribute or a request. The writer still reads it itself (R-P07).
- No audit row is ever rewritten (P-7), and the type cannot be bound from a route, a query or a header.

Rejecting the realm attribute (option 2) and the keyed hash (option 3) is correct: both leave a second link that deleting Decisya's row does not remove.

**No High.** Two **Medium** threats sit in the design as written:
- T334-01: the HTTP refusal covers only the typed form. A `Guid` or `string` taken from `Value` or `ToCanonicalString()`, or a property-level `[JsonConverter]`, carries a person id past it, and the canary sweep that would catch it is opt-in per endpoint.
- T334-02: the resolver mints a new person and a new link for any validated identity that has no link. A request that arrives with a still-valid token after the closure removed the link re-creates a row holding the erased person's identity id, which no later closure removes.

Both are text changes to the ADR and the note (M334-01, M334-02). **If the ADR reaches G6 without them, G6 gives BLOCK.**

## Data flow and trust boundaries (target, after I-1b)

```mermaid
flowchart LR
  U(["Person's browser<br/>(cookie only)"])
  OP(["Operator workstation<br/>(device-bound)"])
  subgraph stack["Decisya stack"]
    BFF["BFF<br/>session by identity id<br/>logs: HMAC(K, identity id)"]
    subgraph API["Api process"]
      CC["CallerContextMiddleware<br/>scope + IPersonResolver<br/>logs: HMAC(K, person id)"]
      HTTP["HTTP JSON options<br/>refusing converter"]
      IDO["IdentityOps<br/>mint + link"]
      MOD["Tenancy / Audit / Ledger<br/>person id only"]
      ADM["Admin<br/>only display of a person id"]
    end
    PG[("Postgres<br/>identity_ops.identity_links<br/>(identity id ↔ person id)")]
    LOGS[("Telemetry store<br/>(OQ-08 retention)")]
  end
  KC(["Keycloak<br/>sub, tenant_id attribute"])
  U -- "B1 cookie" --> BFF
  KC -- "B0 tokens (sub, tenant_id, roles)" --> BFF
  BFF -- "B2 Bearer" --> CC
  CC -- "B3 scope + IdentitySubject" --> IDO -- "B4 decisya_identity_ops" --> PG
  CC --> MOD
  MOD -- "B5 response" --> HTTP --> BFF
  OP -- "B6 /api/admin" --> BFF --> ADM
  BFF -. "trace_id" .-> LOGS
  CC -. "trace_id" .-> LOGS
```

- **B0 to B3** are unchanged in trust: the identity and the tenant claim come from the validated token. What is new is that B3 **writes**: the first authenticated request of any identity with no link inserts a person and a link (T334-02, T334-06).
- **B5** is the confidentiality boundary NFR-95 rests on (T334-01).
- **B6** is the one place a person id is shown (D-1, T334-04).
- **LOGS** joins both processes' hashes on the same `trace_id` under the same key (T334-03).

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 id | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T334-01 | B5, HTTP boundary | I | The refusing converter catches only a value of type `PersonId`. Three ordinary lines carry a person id past it: a DTO member set from `PersonId.Value` (a `Guid`) or `ToCanonicalString()` (a `string`); a `[JsonConverter(typeof(PersonIdJsonConverter))]` on a **property**, which takes precedence over the options' converters in System.Text.Json (property attribute, then options, then type attribute); a serializer call with `JsonSerializerOptions.Default` or `.Web`, which R-P12's scan for `new JsonSerializerOptions` does not see. No rule limits who reads `Value` or `ToCanonicalString()`. R-P20 detects only on endpoints someone adds to it by hand. | **Medium** | M334-01. Present: masked `ToString()`, `[Sensitive]` type, no `IParsable`, R-P12, R-P20 | V8.3, V14.2, V15.3, V16.2 | Fix-now (ADR decisions 1 and 6; note R-P12, R-P20, new rule) |
| T334-02 | B3, mint after closure | I, R | Decision 2 provisions for any validated identity with no link. ADR-0026 decision 10 removes the link right after the identity's deletion is confirmed. Any request that still carries a valid token for that identity then mints a new person and a **new link holding the erased identity id**. Examples: a BFF session opened during a support closure's grace period (the identity stays enabled), an open tab polling, a request in flight. The membership gate then re-creates a tenant and an owner membership for the new person. The identity no longer exists, so nobody ever closes that account: the row stays for good, and EP-12#9 ("no record links…") is false without anyone noticing. | **Medium** | M334-02 | V14.2, V7.4, V8.2 | Fix-now (ADR decisions 2 and 9; constraint on ADR-0026 D-4 and EP-12's G2) |
| T334-03 | LOGS, BFF and Api hashes (N-A 5) | I | The BFF writes `HMAC(K, identity id)`, and after I-1b the Api writes `HMAC(K, person id)`. Both use the same key (`Decisya__Observability__UserIdHashKey` is mounted into api, bff and migrator) and the same domain label. Each request's lines share a `trace_id`. Within the telemetry retention the log store is therefore a **hashed second link**: anyone holding the logs and K can test a known identity id against a known person id. Decision 9's "Logs" row and decision 7 mention only "the BFF's own lines". | Low (the backups already hold the full link for longer, and the ADR accepts that) | F334-01; Q334-1 | V14.2, V16.2 | Fix-now (ADR decisions 7 and 9) |
| T334-04 | B6, operator copy-out (N-A 1, D-1) | I | The operator copies a person id out of the console into a ticket or an email. | Low | Accepted by D-1. Present: device-bound level, every lookup audited, case records carry a case reference. | V14.2, V16.3 | Accepted (D-1) |
| T334-05 | B3 to B4, one indexed read per request (N-A 2) | D | Every authenticated request needs `identity_ops`: one unique-index read on a new connection pool. An outage of that pool or role returns 500 for every request, and that includes I-1a's interim, when nothing reads the person id yet. A burst exhausts the new pool before the module pools. | Low | Unique index; fail-closed 500; no cache (correct: a cache would outlive a link removal). S334-03 | V15.1, V2.4 | Backlog (I-1a G2) |
| T334-06 | B3, platform scope (N-A 3, Q-1 (a)) | S, E, T | A fixed `TenantId` with no tenant row could be reached from a source other than the claim. It could also be counted as a tenant by a report. | Low | Present: R-P11 refuses the claim before routing; ADR-0012 S-5's existence check refuses it as an admin target (no tenant row); only the middleware mints it. S334-01 | V8.2, V8.3 | Mitigated; backlog for defence in depth |
| T334-07 | B5, converter fails at run time (N-A 4) | D | An endpoint that returns a `PersonId` fails with the generic 500 instead of failing the build. | Low | Fails closed. R-P12 and R-P20 catch it before merge once M334-01 (d) makes R-P20 cover every route | V16.5, V15.3 | Mitigated with M334-01 |
| T334-08 | Interim I-1a to I-1b (N-A 6) | I, D | Message scopes have no person id (`PersonId` throws). NFR-94 does not hold yet. If a real user signs up before I-1b, their identity id enters append-only audit rows. I-1b's migration guard then **detects** it by refusing to run, but it cannot remove those rows, and no retention is set yet (D-2). | Low | `PersonId` throws (fails closed); R-P23 freezes `UserId` readers; no deployed stack; the migration guard. S334-02, Q334-2 | V14.2, V13.1 | Backlog |
| T334-09 | B3, who is the actor | S, T | A module, a claim or a request chooses the audit actor or the entry creator. | Low | Link resolved from the validated `sub` only; R-P01, R-P02, R-P07, R-P22; `RequestCaller.Set` once | V8.2, V16.3 | Mitigated by design |
| T334-10 | B3, first-sign-in race | T | Two parallel first requests mint two persons for one identity. | Low | Global unique index on `identity_id`, `23505` caught by name, one re-read (R-P16) | V15.4 | Mitigated by design |
| T334-11 | B3, an identity under another scope | E, R | An identity linked under tenant A presents tenant B. The design refuses it (generic 403), but the refusal is not a security event: only `provisioned` has a counter. A realm attribute change or a misconfigured mapper shows only as users' 403s. | Low | Refused, with no second person (R-P17). F334-03 | V16.3, V8.2 | Fix-now (note, telemetry) |
| T334-12 | B4, resolver writes through a passed scope | E | ADR-0012 point 6 allows a Contracts **query** that returns a fact. The resolver also inserts under the passed scope. An implementation that works around the unresolved ambient tenant with `IgnoreQueryFilters` would bypass invariant 1. | Low | R-P02 (only the middleware calls it), R-P17. F334-04 | V8.2, V15.2 | Fix-now (ADR decision 4) |
| T334-13 | Catalogue and logging rule | I | The catalogue additions omit the members that turn a person id or an identity id into plain values: `PersonId::Value`, `PersonId::ToCanonicalString`, `IdentitySubject::Value`, and the link entity's `IdentityId`. A string read from a `[Sensitive]` member is not masked (catalogue comment), so a log of `p.ToCanonicalString()` would pass the rule. | Low | M334-01 (c) | V16.2 | Fix-now (with M334-01) |
| T334-14 | B3, identity id without issuer | S | The link stores `sub` only. It is safe while the Api accepts one issuer. A second accepted issuer, such as a separate admin realm, could map two identities to one person. | Low | Single issuer today (Ostium JWT). S334-04 | V9.2 | Backlog |
| T334-15 | Durable envelopes (later) | S, T | When durable messaging arrives, the envelope's caller id becomes the audit actor on receive. A writable transport would then choose "who". | Low (in-process only today) | ADR-0024; #243 items 231-1 and 231-5. S334-05 | V9.1, V16.3 | Backlog (#243 231-1) |

The id's entropy (122 random bits from `Guid.NewGuid()`, the OS CSPRNG) meets V11.5. The id is not a capability anyway: no endpoint accepts it outside the admin console. V6 (L3), V7 (L3), V9 and V10 are unchanged by this ADR except T334-02's session ordering. The BFF, the cookie and the token handling stay as they are.

## MUSTs (before Marco accepts ADR-0028)

**M334-01 (T334-01, T334-07, T334-13; Medium, fix-now): the HTTP and log boundary hold for the value, not just the type.**
This lands in ADR-0028 decisions 1, 6 and 7, and in the note's rules R-P12, R-P20, R-P21 and a new rule (R-P24). The implementation is I-1a's, and R-P20's is I-1b's.
- (a) **Correct the precedence sentence.** Decision 1 and the note say that the options' converters take precedence over a converter on the type. They should add that a `[JsonConverter]` on a property takes precedence over both. R-P12 adds: no property or field of type `PersonId` or `PersonId?` carries a `[JsonConverter]` attribute anywhere. The source scan also fails on `JsonSerializerOptions.Default` or `JsonSerializerOptions.Web`, and on any `JsonSerializer` or `Results.Json` / `TypedResults.Json` call with explicit options, in an endpoint namespace, unless those options hold `PersonIdRefusingJsonConverter`.
- (b) **New rule R-P24 (IL method-reference scan, like R-P01).** `PersonId.Value` and `PersonId.ToCanonicalString()` may be referenced only by a pinned list:
  - `PersonId` itself and `PersonIdJsonConverter`;
  - `PersonIdValueConverter`;
  - the envelope stamp;
  - the log enrichment's hash input (I-1b);
  - the admin handlers that display the id (EP-14#3, EP-28), each added under its own G3.

  Any new reader fails. Decision 6's admin exception ("an explicit string field built by the admin handler") then holds by rule, not by care.
- (c) **R-P21 and decision 7.** The catalogue also lists `PersonId::Value`, `PersonId::ToCanonicalString` and `IdentitySubject::Value` as members, and the link entity's identity-id property, in `user-identifier`. A `Guid` or a `string` derived from them is then tainted for `PersonalDataLogRule`.
- (d) **R-P20 enumerates its endpoints.** It reads them from the Api's `EndpointDataSource` and fails on any tenant-facing route that has no canary scenario, instead of relying on "every later module adds its endpoints". The canary sweep then covers new endpoints by default. It is the detective control behind (a) and (b).

**M334-02 (T334-02; Medium, fix-now): no token for a closed identity can reach the resolver once the link is gone.**
This lands in ADR-0028 decision 9 (the "link" row), decision 2 and Consequences, as a constraint on ADR-0026 D-4's and EP-12's G2. The implementation is theirs. It changes nothing in I-1a or I-1b.
- (a) **Decision 9, "The link".** Before IdentityOps removes a link:
  - the person's BFF sessions are ended **again** after the deletion is confirmed (OP-4), because a support closure's grace period leaves the identity enabled and the person can sign in during it;
  - the removal waits at least the longest lifetime of any token the Api accepts, plus the allowed clock skew, counted from that session end. The value is a Decisya option with no default in shared code.

  IdentityOps refuses an earlier removal, as it already refuses one without a confirmed deletion.
- (b) **Decision 2** states the property this protects: the resolver provisions for any validated identity with no link, so the link's absence must never coincide with a usable token for that identity.
- (c) **Consequences** name the residual: if (a) fails, an orphan link holding an erased identity id, plus a re-created empty tenant, outlives the closure. EP-12#9's acceptance test covers this case: a request with a token issued before deletion, sent after completion, creates no link. The wait's value is set with EP-12; it needs no decision now.

## Fix-now, a few lines (SHOULD level, same files)

- **F334-01 (T334-03; ADR decisions 7 and 9, "Logs" row; N-A 5).** These lines replace "after a closure, logs hold no value derived from the identity id beyond the BFF's own lines":
  - Within the telemetry retention (OQ-08), the log store pairs `HMAC(K, identity id)` from the BFF with `HMAC(K, person id)` from the Api on each request's `trace_id`. With the key, that is a hashed link, of the same kind as the backups.
  - OQ-08's telemetry retention must not exceed the backup retention.
  - The DPIA covers both (EP-13#8).

  Q334-1 asks whether the BFF keeps its `user_id`.
- **F334-02 (ADR decision 7; one line).** The person-id hash uses its own domain label (for example `decisya.person_id.v1`), not the label of today's identity-id hash. Values from before and after I-1b, and the BFF's, can then never be confused in a log query. The key stays the same.
- **F334-03 (T334-11; the note's "Telemetry").** Add a tagless counter `decisya.identity_ops.persons.refused` and one fixed-text warning log line, with no identity or tenant value, for `Refused`. The hashed `user_id` is absent at that point, which is correct.
- **F334-04 (T334-12; ADR decision 4).** Say that the resolver **extends** ADR-0012 point 6 to one write. The resolver builds its own short-lived context with a module-internal `ICurrentTenant` fixed to the passed resolution, as point 6 prescribes, and never `IgnoreQueryFilters`. R-P17 is its proof. The ADR-0012 amendment needs no new text, because point 6 already says that "G2 reviews each new one". This is that review.

## SHOULDs (backlog: #243, or the named issue's G2 as an acceptance input)

- **S334-01 (T334-06; I-1a G2).** Defence in depth for the platform scope:
  - `TenantMembershipGate` refuses to create a tenant row whose id equals the platform scope.
  - Any report that groups by `tenant_id` (EP-15, EP-17) excludes it.
  - R-P11 adds a red case for each.
- **S334-02 (T334-08; EP-13#8).** The beta's release-blocker list names "I-1a and I-1b merged" next to the DPIA. See Q334-2.
- **S334-03 (T334-05; I-1a G2).** The `identity_ops` connection string sets an explicit pool size and command timeout. A resolver failure is counted (tagless) and returns the generic 500. The I-1a PR body states that every authenticated request now depends on `identity_ops`.
- **S334-04 (T334-14; ADR-0028 decision 3, one line, or #243).** State the single-issuer assumption. Any change that makes the Api accept a second issuer must qualify the stored identity id with the issuer, under its own G3.
- **S334-05 (T334-15; #243 item 231-1).** The durable-messaging design treats the envelope's caller id as integrity-protected, because it becomes the audit actor on receive.
- **S334-06 (T334-04; EP-14#3 and EP-28 G2).** The console shows the person id only on the audit-read screen that needs it. Case and queue screens use the case reference, which decision 12 already says for the queue.

## Residuals of the note's N-A, rated

| N-A item | Rating | Prevented / detected / contained |
| --- | --- | --- |
| 1. Operator copy-out (D-1) | **Low**, accepted | Not prevented. Detected only partly: the lookup's audit record shows who looked and when, not where the value went. Once copied, **nothing contains it**: the copy sits outside Decisya's erasure reach. It opens nothing (no endpoint accepts it), and after closure no link remains to resolve it. |
| 2. One indexed read per request | **Low** | Prevented by the unique index (bounded cost). An outage of `identity_ops` is not contained: every authenticated request fails with 500 (fails closed). A burst is contained only by the BFF's existing rate limits (S334-03). |
| 3. The platform scope | **Low** | Prevented at the claim (R-P11) and at the admin target (ADR-0012 S-5's existence check). Tenant creation from another source and report grouping are not yet covered (S334-01). |
| 4. HTTP converter at run time | **Low** as availability; the confidentiality side is **Medium** until M334-01 | It prevents the typed form only. The `Guid` and `string` forms are prevented by R-P24 and detected by R-P20 once it covers every route (M334-01). |
| 5. BFF hashes of the identity id | **Low** | Not prevented. Contained by the telemetry retention only, and by the key's custody. With the key, the log store re-links within that retention (F334-01). |
| 6. The interim I-1a to I-1b | **Low** | `PersonId` fails closed in message scopes. R-P23 prevents new `UserId` readers. The real-user case is detected only, by I-1b's migration refusal, after the fact. Nothing removes identity ids already written to append-only rows until D-2's retention exists (S334-02, Q334-2). |

## Questions for Marco

**Q334-1. Does the BFF keep its hashed `user_id` (T334-03)?**
- **(a) Keep it, and state the log pairing at full scope (F334-01). Recommended.**
  - BFF-only lines (sign-in, sign-out, rate-limit refusals) never reach the Api. Without `user_id`, a per-person sign-in investigation is impossible.
  - Risks: within the telemetry retention, the log store plus the key re-links a person id to an identity id. This is the same exposure as the backups, for no longer than they last if OQ-08 respects F334-01's bound. The DPIA must list it.
- **(b) Drop `user_id` from the BFF's lines and keep only `trace_id` and the session-partition hash.**
  - Upside: the logs hold no value derived from the identity id, so EP-12#9 holds for the logs too.
  - Risks: no per-person view of sign-in failures, brute force or refusals at the BFF. Incident work on an account then needs the Keycloak events (90 days) instead. A change to the BFF and its tests, and probably an Ostium exchange item if the enrichment moves to the BFF package.

**Q334-2. Is the real-user gate procedural or technical (T334-08)?**
- **(a) Procedural: the beta's release-blocker list (EP-13#8) names I-1a and I-1b merged (S334-02). Recommended.**
  - No deployed stack exists, the beta already waits for the DPIA, and I-1b removes the old columns, so the gate ends itself.
  - Risk: if the beta opens first by mistake, the guard only detects it, and real identity ids stay in append-only rows until D-2's retention job exists.
- **(b) Technical: the Api refuses to start with the beta sign-up setting on unless the person-id migrations are applied.**
  - Upside: it prevents the case instead of detecting it.
  - Risks: code and a test for a state that ends when I-1b merges, and one more start-up refusal to maintain.

## Residual risk after #334 (with M334-01 and M334-02 in the ADR)

- **R-PSEUDO (accepted by the ADR, N-2):** a retained person id stays personal data. Entry content in a household space, a backup holding the link, an operator's notes, the person themselves and, within the telemetry retention, the log store (F334-01) can tie it back to the person. Nothing technical contains it beyond the retention periods. The DPIA and the narrow legal review decide whether that is enough.
- **R-COPYOUT (D-1):** a copied id is outside every Decisya control.
- **R-INTERIM:** until I-1b merges, NFR-94 does not hold. The real-user case is detect-only (Q334-2).
- **R-CLOSURE-TAIL:** M334-02 rests on the session end and the wait being implemented in ADR-0026 D-4 and EP-12. Until then, no closure exists to trigger it.

**Documents checked for IP literals, UUID literals, email addresses and secret values: none found.** I searched ADR-0028, the G2 note and G1. The platform scope's value is to be "chosen once in I-1a"; it is a fixed, non-secret id and belongs in source.
