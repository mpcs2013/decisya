# Base images of the release images (#119, ADR-0017). This file is NEVER built. It exists so that
# Dependabot's docker ecosystem keeps the pins current and .github/scripts/release_images.py reads the
# two FROM lines as the -p:ContainerBaseImage values (api and bff use "aspnet", the migrator "runtime").
# Directory.Build.targets (DECISYA0006) refuses any other base: tag ends in -noble-chiseled-extra, digest present.
#
# Every base must run on x86-64-v2 (NAS Celeron J3455, no AVX; ADR-0016 trigger F6). Ubuntu 24.04 amd64
# chiseled images do. A RHEL/UBI 10 base needs x86-64-v3 and is not allowed.
#
# Pins resolved 2026-12-26 (#405) by the main session: the .NET 10.0.16 builds (DOTNET_VERSION/ASPNET_VERSION
# 10.0.16, created 2026-12-15) with libc6 2.39-0ubuntu8.13, which fixes CVE-2026-136270, and the .NET 10.0.15
# runtime advisories (GHSA-jhxf-6qff-p2jg among them). Multi-arch index digests, read on 2026-12-26 from the registry
# (Docker-Content-Digest with the index Accept header, equal to the body's SHA-256) for both the
# 10.0.16-noble-chiseled-extra tag and the floating 10.0-noble-chiseled-extra tag, with equal digests, and matched
# against Microsoft's dotnet/versions image-info file at commit f72ab848782d13df87fdf801a624a7402792844d (first
# listed in 9187a8c8c67fecb11c2c93133e9420c00b0c361e, 2026-12-15T18:04:41Z). linux/amd64 (pulled): aspnet
# sha256:a3d371612b0bae49b72f9d625332a439fc739366ac56a0a7702fc09591a13ac2, runtime
# sha256:5359d8fdfd52c1cfde408ea9f821ad3b8dfe3240d556c406b82e64903a9f39b2. Cooldown ended 2026-12-22 18:05 UTC
# (set by the first-listing commit), no waiver. Previous pins: #320 (10.0.15, aspnet cae5b962..., runtime
# b64d614c...), #166 (10.0.13).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8 AS aspnet
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled-extra@sha256:9f6e8a4538c9480e1b8c5708ca42ab7396bfee0f7cbe4b823573b6280998a817 AS runtime
