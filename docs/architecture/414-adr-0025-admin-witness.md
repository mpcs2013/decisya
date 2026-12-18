# Architecture note – ADR-0025 amendment 2: admins device-bound and enrolled under witness until X-6 (issue #414)

## Context

Issue #414 writes down a decision Marco took on 2026-12-12 (exchange D-024, his answer to Greenlight's Q2(b); manifest `docs/ai/pipeline/414.md`). The decision is binding. G1, G3, G4, G5 and G6 are skipped with Marco's approval: the change class is docs-only, and no code or tests change.

- Decision: **[ADR-0025](../adr/0025-authenticators-at-asvs-level-3.md), amendment 2**, status **Proposed (2026-12-12)**. Marco accepts the text in his own words by 2026-12-23. The orchestrator then sets the status to Accepted, and D-024 gets the acceptance notice.
- Earlier work it builds on: the #266 note [`266-end-user-authenticators-l3.md`](266-end-user-authenticators-l3.md), the #266 threat delta [`266-end-user-authenticators-l3.md`](../security/threat-models/266-end-user-authenticators-l3.md) (M266-04, S266-01), and Decisya's current baseline contract D-019 (which superseded D-016).
- **Scope.** The issue changes one trust claim: what the `device-bound` level is said to prove for the platform admins and the Keycloak master-realm operator. It adds no component, public surface, dependency or data flow, and changes none of the classes, levels, routes or policies. It is an authentication change, so this note uses the full form rather than N/A (architect addendum).

## The amendment in one paragraph

While Ostium's open item X-6 is unresolved, every certificate in the Keycloak server's truststore can anchor an attestation chain. So an AAGUID on Decisya's allow-list does not prove the manufacturer, even though Keycloak verifies the chain (COND-01, met); the gap is the trust anchors. Until then, the class of the platform admins and the master-realm operator is **"device-bound, enrolled under witness at the workstation"**, not "attested". No manufacturer assurance is claimed from an AAGUID alone (decision 7). Decision 9's admin bullet is amended to say so. ADR-0025's own consequence text ("What changes on a negative from the spike", M266-04) and the admin clause carried into D-019 provide for this change, so it is an amendment, not a new ADR. The enrolment stays one sitting per account at Marco's workstation (decision 5). The master-realm operator's two keys are enrolled in one sitting, with Keycloak's stock WebAuthn registration action switched on for that sitting only. This is recorded as the decided procedure; it has not been carried out. If X-6 does not establish attestation, the witnessed wording stays, and the go-live gate's admin item closes against it. Restoring "attested" needs a further dated amendment, and Greenlight is told in D-024. The baseline itself changes when D-019's successor is pinned.

## C4 excerpt: the admin sign-in edge (unchanged flow, changed claim)

```mermaid
flowchart LR
  A(["Platform admin / master-realm operator<br/>browser + 2 security keys"])
  OP(["Enrolment sitting at Marco's workstation<br/>(the witness)"])
  subgraph decisya["Decisya stack"]
    BFF["Decisya.Bff<br/>admin route class: requests device-bound"]
    API["Decisya.Api<br/>/api/admin = device-bound, proof ≤ 1800 s<br/>(unchanged)"]
    KC["Keycloak<br/>chain verified (COND-01)<br/>anchors = whole truststore (X-6 open)"]
  end
  OP -. "registers the two keys, one sitting" .-> KC
  A -- "cookie only" --> BFF
  BFF -- "authorize: admin level" --> KC
  A -- "WebAuthn ceremony (UV)<br/>class: device-bound, enrolled under witness" --> KC
  KC -- "token: acr = device-bound" --> BFF -- "Bearer" --> API
```

## Boundaries and contracts

- **Contracts types / messages (Wolverine):** none added or changed. No module, `*.Contracts` type or Wolverine message is affected. Admin and level facts still never ride on a message (G6-231-01).
- **Token contract (Keycloak → BFF → Api):** unchanged. The `acr` model name `device-bound` stays. For admins it names the witnessed class while X-6 is open.
- **Api policies:** unchanged. AC-24-8's policy (two keys each, no TOTP, `/api/admin` at that level) and the Api's `/api/admin` level check with its 1800 s proof age stay. Only the label of what the level proves for admins changes.
- **Realm contract:** unchanged by this issue. The realm issue (#337, F-1) designs the WebAuthn content. The master realm is operator configuration, not a realm file. The sitting-only switch of its registration action is held by the F-6 runbook and the go-live gate.
- **Breaking changes:** none in code or contracts. The claim narrows for two readers:
  - Greenlight: D-019's admin clause reads "enrolled under witness" when its successor is pinned. Its AC-24-8 (BL-C34) already provides for that wording.
  - The go-live gate's admin item: it closes against the witnessed wording.

## Decisions

- The admin class while X-6 is open, the interim rule and the enrolment procedure: **ADR-0025 amendment 2** (Proposed). It is an amendment under ADR-0025 decision 7's own re-open rule, not a new ADR, because no class, level, policy or route changes.
- No `CLAUDE.md` invariant changes.

## Files aligned

Each has a dated note; no earlier text is rewritten.

| File | What changed |
| --- | --- |
| `docs/adr/0025-authenticators-at-asvs-level-3.md` | Amendment 2 under "Amendments". Dated pointers in the header (they cover the title, decisions 1 and 2, and the Consequences), in decision 5, in decision 7 after the re-open rule, and in decision 9 after the D-012 text |
| `docs/adr/README.md` | Row 0025: amendment 2 Proposed 2026-12-12 |
| `docs/security/threat-models/266-end-user-authenticators-l3.md` | Notes after the B-boundary bullets (the B4 "attested ceremony" edge), after M266-04 (the admin branch applied, the end-user branch not), and after answer 2 "Admins" |
| `docs/architecture/266-end-user-authenticators-l3.md` | Notes after the "Admin" flow bullet (the "attested key" edge, the master-realm sitting) and after the level-model rules (level 3 for admins) |
| `docs/requirements/266-end-user-authenticators-l3.md` | Note after Q2, which also covers the scenario "Admins and attestation follow the decision" |
| `docs/requirements/nfr.md` | NFR-65: a dated parenthetical on the class. The count of two and the check are unchanged |

**Deliberately left unchanged:**
- **End-user classes** everywhere: ADR-0025 decisions 1, 2, 4 and 6, NFR-67, threat delta T266-02's "attested key" (an attacker's own end-user key). This amendment does not change them. The end-user branch of decision 7 is not applied here (note 2).
- **`docs/intake/decisya-phase1.md`** (EP-24#8, the BL-C29 lines). Greenlight's intake is outside every agent's write lane, and EP-24#8 already provides for the witnessed wording "as BL-C34 says". It changes when Greenlight re-issues the plan against D-019's successor.
- **`docs/ai/pipeline/266.md`** and every other manifest: historical records, and outside my lane.
- **`docs/security/reviews/266.md`**: the G6 record of 2026-11-03. It calls no admin key "attested", and it already names the witnessed-enrolment amendment.
- **ADR-0025's quoted ASVS wording** ("an attested and trusted execution environment") and decision 9's blockquote: the quote is OWASP's, and the blockquote is the contract text as accepted. The pointer after the blockquote gives the amended reading.
- Every other "attest" in `docs/`: cosign and npm supply-chain attestations, which are unrelated.

## Consequences

- AC-24-8's policy and the `/api/admin` check stay. The level label changes: for admins, `device-bound` means "enrolled under witness at the workstation" while X-6 is open.
- **No code, realm file, configuration or test changes.** No G4 or G5 work follows from this issue.
- While X-6 is open, the admins do not meet the "attested" part of the Level 3 clause. ADR-0025 decision 10's V6.3.3 admin row is recorded against the witnessed class when the admin move lands (F-9).
- Restoring "attested" needs a further dated amendment that names the evidence (for example, anchors limited to a committed snapshot of the allow-listed models, S266-01), with Greenlight told in D-024.

## Architecture-test rules to add

None. No boundary is introduced. The existing rules from the #266 note still apply unchanged (the `/api/admin` coupling test, the identity check's counts).

## Notes for Marco

1. **V6.3.3 for admins at Level 3.** G3 called witnessed enrolment for one or two admins "a sound equivalent in practice, but … not 'attested'". Whether the admin row passes at Level 3 as V6.3's "equivalent mechanism", or passes under a documented relaxation, is the security reviewer's assessment in F-9. The amendment does not decide it. *Risk if left:* the row could later be read as a plain Pass at Level 3.
2. **The end-user `device-bound` class has the same anchor gap and no witness.** The amendment leaves the end-user classes alone, as the decision scopes it. ADR-0025 decision 7's end-user branch (suspend the class; every sensitive operation goes to support) is therefore not applied. *Recommendation:* decide it in D-024 when X-6 has an outcome, and at the latest before #337 enables the end-user `device-bound` class. *Risk if left:* an end-user key that claims an allow-listed AAGUID under a chain anchored anywhere in the truststore would reach the step-up level.
3. **The master realm's registration action.** The procedure switches it on for one sitting only. *Proposed for F-6, Marco decides:* `verify`'s master-realm check also reports the action as off outside the sitting, next to "two device-bound credentials and no OTP". Without that, only the runbook holds it.
4. **NFR-65** is the product owner's file. The edit is a dated label note only (target and check unchanged). The product owner can reword it at the next G1 that touches NFR-65.

<!-- gate: G2 | verdict: PASS-WITH-NOTES | issue: #414 -->
