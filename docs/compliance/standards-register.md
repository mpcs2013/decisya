# Standards register

See `docs/PHASE-0.md` for the full table with owners and evidence. Re-checked by `compliance-auditor` at every phase exit.

| Standard | Evidence artifact |
| --- | --- |
| ISO/IEC/IEEE 12207 | Phase docs + GitHub milestones |
| NIST SSDF SP 800-218 | docs/security/ssdf-checklist.md |
| OWASP ASVS 5.0 L2 | docs/security/asvs-l2.md |
| OWASP Top 10 (2025) | CI: analyzers/CodeQL, ZAP baseline |
| OWASP LLM Top 10 | Phases 5–7 prompt-injection suite |
| OWASP SAMM | docs/security/samm.md |
| SLSA L2 | SBOM + cosign in release workflow |
| Supplier: Ostium identity packages (ADR-0019 and its 2026-10-17 amendment, from #164; pinned version **0.7.0** since #375, 0.6.3 from #374, 0.5.1 from #302): `Ostium.Authentication.Jwt`, `Ostium.Authentication.Jwt.Testing`, `Ostium.Backchannel`, the test-only `Ostium.Keycloak.Testing` (since #374) and the test-only `Ostium.Keycloak.Realm` (since #375; five packages) | Per pinned `Ostium.*` package: CycloneDX SBOM inside the package (`sbom/bom.cdx.json`), covered by the signed SHA-512. Provenance chain, checked by Marco with Ostium's check script for every version change, with the `RESULT: PASS` block in the PR. The chain covers: the tag signed with the release key (namespace `git`); the checksums file `docs/releases/<version>/ostium-<version>.checksums` on Ostium's `main`, signed with the same key (namespace `ostium-checksums`); the key pinned by fingerprint `SHA256:rRaNoF/hJgpjYhrZ61pZ7jnRdOnQYYvDo/eEZpWCctI` in `.github/allowed-signers/ostium`; the SourceLink commit equal to the tag commit; the lock-file SHA-512 equal to the signed value. ASVS 5.0 V6, V7, V9 and V10 test report for the pinned version, committed next to the checksums file and covered by its signature; outside readers cannot inspect it. **Gap closes with #374, subject to Marco's A3 consumer check on the PR head showing the `file` line: the signed checksums file of 0.6.3 (pinned from #374 until #375) carries a `file asvs.md` line, Ostium's ASVS mapping `docs/releases/0.6.3/asvs.md` (SHA-512 `P99fqkZKs9QEznOSYWe+jzGb9eR4qq87j5HaxgBXCzZfYFncQ0t5TSx/JcFAScd5Zv3dGD1KVRKfSX+V3H3dQQ==`). 0.1.1 to 0.5.1 had no report (no `file` line; Marco's check of 0.5.1 in #302: "checksums format (5 package lines, 0 file lines)").** **Since #375 the pinned version is 0.7.0 (exchange O-053, released 2026-12-05), whose signed checksums file also carries a `file asvs.md` line (#375 G0 facts). Marco's A3 consumer check of 0.7.0 (`--version 0.7.0`) on #375's PR head (`30b096f`, 2026-12-06): `RESULT: PASS`, with "checksums format (6 package lines, 1 file lines)", `PASS file asvs.md`, all 13 lock entries, the five restored packages and their SourceLink commits; the gap is closed for 0.7.0.** The mapping is Ostium's own assessment, not an independent audit; its content is not reproduced here. Every later version change needs an A3 check that shows the `file` line; without it the gap reopens (ADR-0019 amendment A4) |
| GDPR | docs/compliance/dpia.md |
| ISO/IEC 25010 | docs/requirements/nfr.md |
| OTel semantic conventions | docs/observability/signal-catalogue.md |
| WCAG 2.2 AA | axe-core in Playwright |
| Conventional Commits + SemVer | commitlint, release-please |
| arc42 / C4 / ADR | docs/architecture, docs/adr |
