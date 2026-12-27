# Image allow-list for the agent-sandbox container-engine sidecar (issue #41;
# docs/architecture/agent-sandbox-docker-sidecar.md, "Images: no registry on the allow-list").
#
# NEVER BUILT. `sandbox.py up --with-docker` parses this file with a strict regex and, for each
# `FROM` line, pulls the image on the HOST (full internet, the same trust path as the base images
# in ../Dockerfile and ./Dockerfile), then streams it into the sidecar via `podman load`. No
# registry is ever reachable from the sidecar or from any nested container (T-41-14).
#
# One line per allowed test image. Every entry MUST be pinned by `@sha256:` and followed by
# `AS <alias>`. Any other non-comment, non-blank line makes `sandbox.py` refuse to start the
# engine. Content: Postgres and Keycloak (#17) -- the minimum for each issue's Done-when. Add
# any further image only in the issue that first needs it, with a one-line justification in
# that PR body (CLAUDE.md working agreement).
#
# renovate/dependabot: tracked by the docker ecosystem entry for /.devcontainer/engine in
# .github/dependabot.yml if it can resolve digests from a file named "images.Dockerfile" that is
# never built; otherwise a documented monthly manual bump (docs/runbooks/agent-sandbox.md).
# Digest recorded 2026-09-24 (G4 evidence, docs/ai/pipeline/41.md): the image the throwaway
# Testcontainers smoke test in the Done-when uses.
# #265: one-off cooldown waiver recorded by Marco on 2026-11-09 (#265, ADR-0014 item 4; ADR-0015 2026-10-06 amendment item 3, "No cooldown bypass"): docker.io/library/postgres:18-alpine@sha256:123b17998ccaf47e53b502e8c6a1e79afd8f579c6f3eec83c563da026f957395, pushed 2026-11-06 01:09:38 UTC, was pinned before its 7-day cooldown ended (2026-11-13 01:09 UTC), because #265 must merge before the go-jose v3 exception lapses on 2026-11-12. The rebuild fixes libcurl (8.23.0-r0: CVE-2026-92392 and the other libcurl findings) and brotli-libs (CVE-2026-111497). It did NOT fix zlib CVE-2026-4738, which ADR-0015 item 3 covered while the tag resolved to that digest (superseded by the #325 pin below; the zlib exception is removed). Precedents #142, #185, #195. It sets no precedent: every later Postgres bump waits out the cooldown or needs its own recorded waiver.
# #325 (D-A = A4): the earlier 18-alpine rebuild, pushed 2026-11-15 04:08 UTC (cooldown ended 2026-11-22 04:08 UTC, no waiver); PostgreSQL 18.7 on Alpine 3.24.4; it clears 51 of the 70 High/Critical rows of the earlier pin (zlib, krb5-libs, libxslt and the 38 PostgreSQL 18.6 rows; the #265 zlib exception is removed). On the 2026-11-22 Grype database it still carries 19 High rows and NO exception covers any of them: G3's four OpenSSL 3.5.9-r0 ids on libssl3 and libcrypto3 (8 rows, owned by the follow-up bump S-3 to the first rebuild with OpenSSL 3.5.9-r1, deadline 2026-12-18), plus five newer OpenSSL ids (CVE-2026-107493, CVE-2026-107494, CVE-2026-121482, CVE-2026-124709, CVE-2026-84786) on both packages (10 rows) and libxml2 CVE-2026-86144 (1 row), those 11 owned by issue #347. The current tag head (18.7, pushed 2026-11-21) carries the same rows and is not a fix. Earlier pin (#265): 123b17998ccaf47e53b502e8c6a1e79afd8f579c6f3eec83c563da026f957395
# #373 (D-5, D-8 (a)), earlier pin: 18-alpine3.24, index pushed 2026-12-10 19:08 UTC (cooldown ended 2026-12-17), PostgreSQL 18.7 on Alpine 3.24.4. On 2026-12-18 the tag already resolves to 35e90594... (pushed 2026-12-16 10:08 UTC); this is the reviewed digest. Commit-day scan (2026-12-18): 18 High rows, NO exception: busybox 1.37.0-r31 (CVE-2026-140044, -124747, -38753, -38754, -38755 on busybox, busybox-binsh, ssl_client; fixed r32 to r35) and krb5-libs 1.22.3-r0 (CVE-2026-137717, -144713, -144714; fixed 1.22.4-r0). Pinning the new head (cooldown ends 2026-12-23 10:08 UTC) clears only the krb5 rows; the busybox rows need an official rebuild with busybox 1.37.0-r35 or later; a follow-up issue owns them. Earlier pin (#325): b6972e1115a4...
# #427 (D-2): interim pin, 18-alpine3.24, index pushed 2026-12-16 10:08 UTC (cooldown ended 2026-12-23, no waiver), PostgreSQL 18.7 on Alpine 3.24.4; it clears krb5 CVE-2026-137717, -144713, -144714 and keeps the 15 busybox rows (no entry, D-3 (ii)) and krb5-libs CVE-2026-155441 (item-3 entry E-1, #427). Must equal ContainerImages.cs and the Compose file. Earlier pin (#373): ac1095d3d8f1...
FROM docker.io/library/postgres:18-alpine3.24@sha256:35e905948140421ac0f2eb620a4c387d3d9de12d20e6654f14917dbd2851e0df AS postgres
# Digest recorded 2026-10-03 (issue #28, bumped from 26.7.4 after image-scan found fixed Criticals;
# first recorded 2026-09-26 in docs/ai/pipeline/17.md, G4-17-17): the image the throwaway Keycloak
# Testcontainers fixture (issue #17) uses.
# #349: 26.8.2 (build 26.8.2-3, Ostium baseline O-047), index pushed 2026-11-19 07:42 UTC; cooldown waived by Marco 2026-11-22 for this index digest only. Earlier pin (#268): 26.8.1, sha256:3f3c5f8e03c6...
# #411: 26.8.2, build 26.8.2-5, index pushed 2026-12-14 07:54:38 UTC (cooldown ended 2026-12-21 07:54 UTC; Marco's waiver of 2026-12-18 lapsed unused, W-6); pinned on Decisya's own scan (D-008 point 6). Must equal ContainerImages.cs and the Compose file. Earlier pin (#349): 26.8.2-3, sha256:7e66a96e4739...
FROM quay.io/keycloak/keycloak:26.8.2@sha256:8671e6d0c04be1cbad611282a4f01180c548af08a2b028686b00245e90c24406 AS keycloak
# #325 (D-C): 8.10.3-alpine, index pushed 2026-11-11 21:05 UTC (cooldown ended 2026-11-18), read two ways 2026-11-20; carries zlib CVE-2026-4738 (#265 exception) and OpenSSL 3.5.9-r0 (four ids, #325 exceptions R-1). It also carries five newer OpenSSL ids (CVE-2026-107493, CVE-2026-107494, CVE-2026-121482, CVE-2026-124709, CVE-2026-84786) on libssl3 and libcrypto3 (10 rows), NOT excepted and owned by issue #347. Earlier pin (#265): 9f8d2d789b9a...
# #373 (D-6): 8.10.5-alpine, index pushed 2026-12-11 03:05 UTC (cooldown ended 2026-12-18), Redis 8.10.5 on Alpine 3.23.8; the tag resolves to this digest at the commit. Earlier pin (#325): 7958cfbb9d15...
FROM docker.io/library/redis:8.10.5-alpine@sha256:2a58d42216369bf49c5054fd0c6dd01586c1805f84af3ec93a3bcb88f8d119cd AS redis
# #225 (ADR-0021 item 6), re-pinned in #295 and #429: the self-built, signed Caddy 2.11.7 image built on Go 1.26.12 with the x/net v0.64.0 and compress overrides (#429, GO-2026-7037, -7051, -7052 fixed), digest from caddy-image.yml push run 51998879660 on main 9d6fca8 (the #429 PR-1 merge). Must equal ContainerImages.cs and the Compose file. Earlier pin (#295): 02966b4..., a9e0acce...
FROM ghcr.io/mpcs2013/decisya-caddy:2.11.7-9d6fca86709b048e87f83023ee58cd0355756566@sha256:b267e253ab9c6775b66d1c13b690cd41ad251ac8ceac4475522fa3b3f6440a4d AS caddy
# #428: 0.167.0 (GO-2026-7037, -7038, -7051, -7052 fixed: Go stdlib go1.27.5, golang.org/x/net v0.64.0), index pushed 2026-12-11 03:12 UTC (cooldown ended 2026-12-18, no waiver), read two ways 2026-12-19. Must equal ContainerImages.cs and the Compose file. Earlier pin (#384): 0.166.0, 5dfb4029...
FROM docker.io/otel/opentelemetry-collector:0.167.0@sha256:5aa3a4501ec3748a48ec7bc1558ce8803d8250f3f859cd8fbc789f3f771dac83 AS otelcollector
