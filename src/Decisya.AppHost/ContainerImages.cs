namespace Decisya.AppHost;

/// <summary>
/// Single source of truth for the container image references the AppHost pins by digest
/// (ADR-0007, extended to Keycloak by issue #17). This file is linked as source into
/// <c>tests/Decisya.Identity.Tests</c> (<c>Linked/ContainerImages.cs</c>), so the
/// Testcontainers fixture and the AppHost resolve to the exact same image at compile time,
/// and <c>ContainerImageParityTests</c> compares both against
/// <c>.devcontainer/engine/images.Dockerfile</c> (the sandbox's own copy).
/// </summary>
internal static class ContainerImages
{
    public const string PostgresRegistry = "docker.io";
    public const string PostgresImage = "library/postgres";
    public const string PostgresTag = "18-alpine3.24"; // ADR-0007 (amended 2026-12): major/image change = ADR change
    // Issue #265: tag 18-alpine, rebuilt upstream; the multi-arch index digest was pushed
    // 2026-11-06 01:09:38 UTC (Docker Hub tag_last_pushed). It was read two ways on 2026-11-09, both
    // equal: the Docker Hub tags API ("digest") and the registry Docker-Content-Digest. Provenance
    // (build attestation): docker-library/postgres at commit e00e1bd34ec5c8a8e7ad89b273b3d42efaf6d5bc,
    // path 18/alpine3.24; PG_VERSION 18.6, unchanged; Alpine 3.24.3 -> 3.24.4; libcurl 8.23.0-r0.
    // One-off cooldown waiver recorded by Marco on 2026-11-09 (#265, ADR-0014 item 4; ADR-0015
    // 2026-10-06 amendment item 3, "No cooldown bypass"):
    // docker.io/library/postgres:18-alpine@sha256:123b17998ccaf47e53b502e8c6a1e79afd8f579c6f3eec83c563da026f957395,
    // pushed 2026-11-06 01:09:38 UTC, is pinned before its 7-day cooldown ends (2026-11-13 01:09 UTC),
    // because #265 must merge before the go-jose v3 exception lapses on 2026-11-12. The rebuild fixes
    // libcurl (8.23.0-r0: CVE-2026-92392 and the other libcurl findings) and brotli-libs
    // (CVE-2026-111497). It does NOT fix zlib CVE-2026-4738, which ADR-0015 item 3 covers until
    // 2026-12-09 while the tag resolves to this digest. Precedents #142, #185, #195. It sets no
    // precedent: every later Postgres bump waits out the cooldown or needs its own recorded waiver.
    // Earlier pin (#195, waiver 2026-10-26): 10a5c69a...
    // Issue #325 (G3 D-A = A4, Marco 2026-11-20): tag 18-alpine, moved from 123b1799... to the index
    // digest sha256:b6972e1115a4ff8eba5d7f7d19184926d1e16d7d1136ae1e1a7ebf286da0f015. It was read two
    // ways, both equal: the Docker Hub tags API (at G3, 2026-11-20) and the registry
    // Docker-Content-Digest of the digest reference (2026-11-22). Pushed 2026-11-15 04:08 UTC; the
    // 7-day cooldown ended 2026-11-22 04:08 UTC, so no waiver. Provenance (build attestation):
    // docker-library/postgres at commit 185fae3519025ac5715b35134e440af1948f4de2, context
    // 18/alpine3.24. It is PostgreSQL 18.7 (PG_VERSION=18.7 in the image config) on Alpine 3.24.4.
    // It clears 51 of the 70 High/Critical rows of the previous pin 123b1799... (zlib, krb5-libs,
    // libxslt and the 38 PostgreSQL 18.6 rows). On the 2026-11-22 Grype database it still carries
    // 19 High rows, and no exception covers any of them: G3's four OpenSSL 3.5.9-r0 ids on libssl3
    // and libcrypto3 (8 rows, owned by the follow-up bump S-3 to the first rebuild with OpenSSL
    // 3.5.9-r1, deadline 2026-12-18); five newer OpenSSL ids (CVE-2026-107493, -107494, -121482,
    // -124709, -84786) on both packages (10 rows) and libxml2 2.13.9-r2 CVE-2026-86144 (1 row),
    // those 11 owned by issue #347. It is not the tag head: on 2026-11-22 18-alpine = 18.7-alpine =
    // sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71, pushed 2026-11-21
    // 16:07 UTC (cooldown to 2026-11-28), which carries the same 19 rows, so it is not the
    // follow-up's target: S-3 bumps to the first rebuild that carries OpenSSL 3.5.9-r1 (none exists
    // yet). No postgres OpenSSL exception (A4).
    // Earlier pin (#265): 123b17998ccaf47e53b502e8c6a1e79afd8f579c6f3eec83c563da026f957395.
    // Issue #373 (Marco's route decision 2026-12-12, D-5; fallback D-8 (a)): tag 18-alpine3.24, index
    // digest sha256:ac1095d3d8f13389d89c7e136adc59e9052b550bb5be1cd5f32348e81502a35a, pushed 2026-12-10
    // 19:08 UTC (cooldown ended 2026-12-17 19:08 UTC), so no waiver. Provenance (N-2, manifest table of
    // 2026-12-12): docker-library/postgres, context 18/alpine3.24; PostgreSQL 18.7 on Alpine 3.24.4. It
    // cleared the OpenSSL and libxml2 rows of the #325 pin b6972e11... (the #347 entries were removed).
    // Tag state at the commit (2026-12-18): the tag 18-alpine3.24 already resolved to 35e90594..., pushed
    // 2026-12-16 10:08 UTC, not to that pin. It was the digest reviewed under D-8 (a). Commit-day
    // scan (2026-12-18, Grype v0.120.0): 18 High rows, NO exception (no new exceptions, Marco 2026-12-18):
    // busybox 1.37.0-r31 CVE-2026-140044, CVE-2026-124747, CVE-2026-38753, -38754, -38755 on busybox,
    // busybox-binsh and ssl_client (fixed in r32 to r35), and krb5-libs 1.22.3-r0 CVE-2026-137717,
    // -144713, -144714 (fixed in 1.22.4-r0). The then new head 35e90594... (cooldown to 2026-12-23
    // 10:08 UTC) had no krb5 row on that day but still busybox r31; the follow-up is issue #427.
    // Earlier pin (#325): b6972e1115a4ff8eba5d7f7d19184926d1e16d7d1136ae1e1a7ebf286da0f015.
    // Issue #427 (D-2, Marco 2026-12-27): tag 18-alpine3.24, moved to index digest
    // sha256:35e905948140421ac0f2eb620a4c387d3d9de12d20e6654f14917dbd2851e0df. Provenance: the
    // official-images library/postgres listing for 18-alpine3.24 (GitCommit
    // 5f4fd2610c1a678ef1bc7ec2962e39f32d895387, Directory 18/alpine3.24), equal to the build
    // attestation's context; PostgreSQL 18.7 on Alpine 3.24.4. Tag state at the commit: the tag
    // 18-alpine3.24 resolves to this digest, read two ways on 2026-12-27; index pushed 2026-12-16
    // 10:08 UTC. No waiver (the cooldown ended 2026-12-23 10:08 UTC). It clears krb5-libs
    // CVE-2026-137717, -144713 and -144714. It keeps the 15 busybox rows (CVE-2026-124747, -140044,
    // -38753, -38754, -38755 on busybox, busybox-binsh and ssl_client), with no entry (D-3 (ii)), and
    // krb5-libs CVE-2026-155441, covered by the #427 item-3 exception while the tag resolves to this
    // digest. It is an interim pin (#427 D-2): a second PR pins a rebuild with busybox 1.37.0-r35 and
    // krb5 1.22.5.
    // Earlier pin (#373): ac1095d3d8f13389d89c7e136adc59e9052b550bb5be1cd5f32348e81502a35a.
    public const string PostgresSha256 = "35e905948140421ac0f2eb620a4c387d3d9de12d20e6654f14917dbd2851e0df";

    public const string KeycloakRegistry = "quay.io";
    public const string KeycloakImage = "keycloak/keycloak";
    // 26.7.5, published 2026-09-30; bumped on 2026-10-03 (issue #28, Marco's decision) to
    // pick up the fixed bundled Java libraries the image-scan gate flagged in 26.7.4
    // (jackson 2.21.6/2.21.7, bcprov 1.85, netty 4.1.137). Major 26 only: the declarative
    // user-profile component format, --import-realm and the management port 9000 are all
    // 26 behaviour (G2, issue #17).
    // Issue #268: 26.8.1, the rebuild (build 26.8.1-2, pushed 2026-10-31 10:46 UTC). The digest is
    // the multi-arch index digest, read two ways, both equal: image inspection of the tag
    // (Decisya, 2026-11-03) and Quay's public tag API (Ostium, 2026-11-07). Chosen under option A
    // (Marco, 2026-11-03); it is now Ostium's Keycloak baseline in its release notice O-035 (D-008).
    // Replaces 26.7.5 (sha256:37dbaf6f0722...).
    // Issue #349: 26.8.2, build 26.8.2-3 (tag pushed 2026-11-19 07:42 UTC). Index digest read two
    // ways on 2026-11-23, both equal: Quay's public tag API (tag 26.8.2 manifest_digest,
    // is_manifest_list true) and the registry index (`docker buildx imagetools inspect --raw`,
    // SHA-256 of the body); linux/amd64 manifest
    // sha256:75b5c435a83b530caba5923922f93d47b2e3f8b4ad9e79200581122996653e55.
    // Ostium's Keycloak baseline since 2026-11-22 (exchange notice O-047, D-008).
    // Decisya's ADR-0022 cooldown waived by Marco for this digest only, no precedent (2026-11-22);
    // the merge waits for the cooldown's end (2026-11-26 07:42 UTC) unless the deadline requires
    // otherwise.
    // It clears CVE-2026-114938 (Critical) and CVE-2026-114939 to -114942 (High) in
    // java-21-openjdk-headless on the 26.8.1 pin. It still carries CVE-2026-91403 and four
    // sqlite-libs Highs (exceptions under #349) and guava GHSA-xxph-c9ww-hj94 (no exception route;
    // deploy refused under D-008).
    // Replaces 26.8.1 (sha256:3f3c5f8e03c6...).
    // Issue #411: 26.8.2, build 26.8.2-5 (pushed 2026-12-14 07:54:38 UTC). Index digest read two
    // ways on 2026-12-22, both equal: Quay's public tag API (tag 26.8.2 manifest_digest,
    // is_manifest_list true) and the registry Docker-Content-Digest with the index Accept header
    // (equal to the SHA-256 of the body); linux/amd64 manifest
    // sha256:0b4b4b816b16e81ffaac5d1db0860e8ec41a490e8d28b1a0a8493d8dd34e8ab4. Cooldown ended
    // 2026-12-21 07:54 UTC; Marco's waiver of 2026-12-18 lapsed unused (W-6). Pinned on Decisya's
    // own scan (D-008 point 6); Ostium's notice O-057 names build 26.8.2-4, not this build.
    // It clears sqlite-libs CVE-2026-119373, -119379 and -119586 and glibc CVE-2026-136270
    // (glibc, glibc-common, glibc-langpack-en). It keeps CVE-2026-91403 (exception under #411)
    // and guava GHSA-xxph-c9ww-hj94 (no exception route; deploy refused under D-008). Upstream
    // drift on 26.8.2-3 and this build alike, no exception, blocking under ADR-0022 item 2
    // (#243 S-411-07): sqlite-libs CVE-2026-154739 and -154740 (fixed in 3.34.1-13.el9_9, which no
    // 26.8.2 build carries; no exception because the started Keycloak JVM maps NSS through the
    // JDK's libsystemconf, G3 re-check 2026-12-22 (2)); glibc CVE-2026-146838 (three packages);
    // NSS CVE-2026-149235 (six packages).
    // Replaces 26.8.2-3 (sha256:7e66a96e4739...).
    public const string KeycloakTag = "26.8.2";
    // The multi-arch index digest: GET
    // https://quay.io/api/v1/repository/keycloak/keycloak/tag/?specificTag=26.8.2&onlyActiveTags=true
    // -> tag "26.8.2" manifest_digest (is_manifest_list: true).
    public const string KeycloakSha256 = "8671e6d0c04be1cbad611282a4f01180c548af08a2b028686b00245e90c24406";

    public const string RedisRegistry = "docker.io";
    public const string RedisImage = "library/redis";
    // ADR-0007: major 8 only (Valkey is the drop-in for any future protocol fork).
    public const string RedisTag = "8.10.5-alpine";
    // The multi-arch index digest, confirmed two ways (issue #18 G4 evidence):
    // 1) GET https://hub.docker.com/v2/repositories/library/redis/tags/8.10.3-alpine
    //    -> top-level "digest"
    // 2) GET https://registry-1.docker.io/v2/library/redis/manifests/8.10.3-alpine
    //    (registry token from
    //    https://auth.docker.io/token?service=registry.docker.io&scope=repository:library/redis:pull,
    //    Accept: application/vnd.oci.image.index.v1+json)
    //    -> Docker-Content-Digest response header
    // Issue #183: rebuilt upstream under the same tag (digest pushed 2026-10-22T00:07Z); carries
    // Alpine zlib 1.3.2-r1 (fixes CVE-2026-85091) and OpenSSL 3.5.9. Read the same two ways;
    // merged 2026-10-22 inside the 7-day cooldown (ADR-0014) under the same one-off waiver (#185).
    // Issue #265 (D-3): the tag moved; the pinned 615b4ced... was an older multi-arch index. The new
    // index digest was read the same two ways on 2026-11-09 (Docker Hub tags API and the registry
    // Docker-Content-Digest), both equal. Pushed 2026-10-26 15:05 UTC (cooldown ended 2026-11-02).
    // That earlier digest still carried zlib CVE-2026-4738, covered by the #265 exception
    // (ADR-0015 item 3).
    // Issue #325 (D-C, Marco 2026-11-20): moved from 8.10.2-alpine to 8.10.3-alpine, the patch tag
    // upstream still rebuilds (8.10.2-alpine was last pushed 2026-10-26; 8.10-alpine is the same
    // digest as 8.10.3-alpine). The index digest was read two ways on 2026-11-20 (Docker Hub tags
    // API and the registry Docker-Content-Digest), both equal. Pushed 2026-11-11 21:05 UTC,
    // cooldown ended 2026-11-18, so no waiver. Redis 8.10.3 on Alpine 3.23.8. It still carries
    // zlib CVE-2026-4738 (the #265 exception, ADR-0015 item 3) and OpenSSL 3.5.9-r0
    // (CVE-2026-95691, -95692, -88823, -107496 on libssl3 and libcrypto3, #325 exceptions R-1 to
    // 2026-12-02). It also carries five newer OpenSSL ids (CVE-2026-107493, -107494, -121482,
    // -124709, -84786) on both packages (10 rows), not excepted, owned by issue #347. Earlier pin (#265): 9f8d2d789b9a1d1e3f283f979aa9cbf393373806472e1ccd460e2f9c869b833b.
    // Issue #373 (Marco's route decision 2026-12-12, D-6): 8.10.5-alpine, index digest
    // sha256:2a58d42216369bf49c5054fd0c6dd01586c1805f84af3ec93a3bcb88f8d119cd, pushed 2026-12-11 03:05
    // UTC (cooldown ended 2026-12-18 03:05 UTC), so no waiver. Provenance (N-2, manifest table of
    // 2026-12-12): Redis 8.10.5 on Alpine 3.23.8, a patch bump inside 8.10. Tag state at the commit:
    // the tag resolves to this pin (2026-12-18 18:06 UTC read). It clears the zlib and OpenSSL rows of
    // the #325 pin 7958cfbb... (the #347 entries are removed). Commit-day scan (2026-12-18, Grype
    // v0.120.0): 15 High rows on busybox 1.37.0-r30 (busybox, busybox-binsh, ssl_client). CVE-2026-140044
    // x 3 is covered by three #373 item-3 exceptions to 2027-01-08. CVE-2026-124747, -38753, -38754,
    // -38755 x 3 are blocking with NO exception (no new exceptions, Marco 2026-12-18); a follow-up issue
    // must pin a redis image with busybox r34 or later (fixes r32 to r34) to clear them.
    // Earlier pin (#325): 7958cfbb9d152f87dadfbc89f1b0b15938f0b81ff8982feb327476f4911935c3.
    public const string RedisSha256 = "2a58d42216369bf49c5054fd0c6dd01586c1805f84af3ec93a3bcb88f8d119cd";

    // Issue #120 (ADR-0018, D2): the deployable stack's edge, Caddy with `tls internal`. Not run by
    // the dev AppHost; the publish-mode model (Deploy/ComposeStack.cs) writes this exact reference
    // into the generated Compose file, and the scan target `caddy` scans the same digest.
    // Issue #429 (ADR-0021 item 6): the self-built, signed image. It was built, published and
    // verified by the caddy-image.yml push run 51998879660 on main at 9d6fca8 (the #429 PR-1 merge,
    // which moved the builder to Go 1.26.12 and golang.org/x/net to v0.64.0 in deploy/caddy/image,
    // fixing GO-2026-7037, -7051 and -7052). The tag and digest come from that run's publish output,
    // never from a tag lookup. Marco's local `cosign verify` of this reference passed on 2026-12-26
    // and is recorded in the #429 manifest (docs/ai/pipeline/429.md). ADR-0021 is the record of why.
    // Earlier pin (#295): tag 2.11.7-02966b4..., digest a9e0acce...
    public const string CaddyRegistry = "ghcr.io";
    public const string CaddyImage = "mpcs2013/decisya-caddy";
    public const string CaddyTag = "2.11.7-9d6fca86709b048e87f83023ee58cd0355756566";
    public const string CaddySha256 = "b267e253ab9c6775b66d1c13b690cd41ad251ac8ceac4475522fa3b3f6440a4d";

    // Issue #120 (ADR-0018, D5): the OpenTelemetry collector (core distribution, distroless,
    // non-root) on the internal `telemetry` network; the `debug` exporter only, so nothing leaves
    // the box. Scan target alias `otelcollector`. 0.161.0: latest release past the 7-day
    // cooldown on 2026-10-05; the index digest was read the same two ways as Caddy's.
    // Issue #384: bumped to 0.166.0 for GHSA-vf52-ppm4-c35w (configgrpc/confighttp zstd decoder,
    // fixed in 1.71.0). The main session checked the binary on 2026-12-06 by extracting /otelcol
    // from the verified layers without running it: go1.27.4, configgrpc v1.72.0 and confighttp
    // v1.72.0, vcs.revision d104c3c = the releases repo's v0.166.0 tag. The index digest was read
    // two ways on 2026-12-06 (Docker Hub tags API `digest` and the registry's
    // Docker-Content-Digest, plus the RepoDigest after `docker pull`), all 5dfb4029.... The tag
    // was pushed 2026-11-25, past the 7-day cooldown (ended 2026-12-02), no waiver. linux/amd64
    // manifest: sha256:eb2ba41336360f803f17538beaa916d3797f068a65a65f7efadaa0650be038b3.
    // Issue #428: bumped to 0.167.0 for GO-2026-7037, -7038, -7051 and -7052 (Go stdlib go1.27.4
    // and golang.org/x/net v0.63.0 in 0.166.0; fixed in go1.27.5 and x/net v0.64.0). The main
    // session checked the binary on 2026-12-19 by extracting /otelcol from the verified layers
    // without running it: go1.27.5, x/net v0.64.0, configgrpc and confighttp v1.73.0, otelcol
    // v0.167.0, vcs.revision 6b458ff = the releases repo's v0.167.0 tag, vcs.modified=false; the
    // Grype SBOM agrees on every Go module. The index digest was read two ways on 2026-12-19
    // (Docker Hub tags API `digest` and the registry's Docker-Content-Digest), both 5aa3a450....
    // The tag was pushed 2026-12-11 03:12 UTC, past the 7-day cooldown (ended 2026-12-18), no
    // waiver. linux/amd64 manifest:
    // sha256:1f521278916286b9e59d77fcdee568f8b6496a2815cb91c59bebb3adea61d2f1.
    // Earlier pin (#384): 0.166.0, 5dfb4029...
    public const string OtelCollectorRegistry = "docker.io";
    public const string OtelCollectorImage = "otel/opentelemetry-collector";
    public const string OtelCollectorTag = "0.167.0";
    public const string OtelCollectorSha256 = "5aa3a4501ec3748a48ec7bc1558ce8803d8250f3f859cd8fbc789f3f771dac83";

    public static string Reference(string registry, string image, string tag, string sha256)
        => $"{registry}/{image}:{tag}@sha256:{sha256}";
}
