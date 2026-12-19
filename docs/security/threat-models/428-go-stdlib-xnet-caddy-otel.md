<!-- gate: G3 | verdict: PASS-WITH-NOTES | issue: #428 -->
# Threat delta: OpenTelemetry collector 0.167.0 for GO-2026-7037, -7038, -7051 and -7052 (#428)

- Written 2026-12-19 by security-reviewer (G3, full tier, class ci-tooling), before G4.
- **Scope (after D-3).** Only the otelcollector pin moves:
  - from `docker.io/otel/opentelemetry-collector:0.166.0@sha256:5dfb4029…5334` to `0.167.0@sha256:5aa3a4501ec3748a48ec7bc1558ce8803d8250f3f859cd8fbc789f3f771dac83`;
  - in its three copies: `src/Decisya.AppHost/ContainerImages.cs` (:155-171), `.devcontainer/engine/images.Dockerfile` (:34-35, review-required, ADR-0010) and the regenerated `deploy/compose/docker-compose.yaml` (:97);
  - with the exact-pin test `ContainerImageParityTests` (:107-125).
- **Caddy is out of scope.** Its Go `stdlib` and `golang.org/x/net` rows go to #429 (D-3), blocked on #408; nothing here models it.
- **Unchanged, not re-audited:** `image_scan.py` (`BINARY_ONLY_ALIASES` keeps `docker.io/otel/opentelemetry-collector`, :74), `exceptions.json` (no `otelcollector` entry, so none goes stale), `dependabot.yml` (the `/.devcontainer/engine` entry ignores the collector, :95-100; `test_dependabot.py` :118-120 expects that), the stack overlay (`docker-compose.stack.yaml` :181-194), `deploy/otel-collector/config.yaml`, `stackctl.py` and `stack_smoke.py`.
- **Sources read (Read and Grep only):** the manifest `docs/ai/pipeline/428.md`; the precedent #384 (threat model, review, manifest); ADR-0014 (cooldown, item 4), ADR-0015 (binary-only images, D-2, no cooldown bypass), ADR-0022 (delta gate, drift deadlines); the three pin copies; `ContainerImageParityTests.cs` :83-200; `image_scan.py` :55-94 and :489-531; `exceptions.json`; `dependabot.yml`; `test_dependabot.py` :100-139; `config.yaml`; `AppHost.cs` :8-12; `docker-compose.stack.yaml` :150-194 and :306-328. Grep for `0.166.0`, `5dfb4029` and `0_166_0` over `src`, `tests`, `deploy`, `.devcontainer`, `.github`, `.claude` and `docs/runbooks`: only the three copies and the parity test.
- **Data, not verified by me.** The advisories, the versions, the push dates, the digests, the Grype results and run 50379044487 come from the manifest (the orchestrator's facts of 2026-12-19). I had no network access: I read no registry, release notes or advisory text.

## Verdict

**PASS-WITH-NOTES.** 0.167.0 is the right target:

- it is past its cooldown (pushed 2026-12-11 03:12 UTC, cooldown ended 2026-12-18 03:12 UTC), so no waiver is needed (ADR-0014 item 4; ADR-0015, "No cooldown bypass");
- per the manifest its SBOM carries the fixed versions: `stdlib` go1.27.5 (fixed 1.27.5) and `golang.org/x/net` v0.64.0 (fixed v0.64.0);
- the 0 Grype matches have a positive control. The same pinned Grype v0.120.0 and the same database (built 2026-12-19T06:18:18Z) report 7 matches, 5 High, on 0.166.0. So the database knows the four ids, and the result is not an empty catalogue: the SBOM lists 467 components.

G4 may start under M-1 to M-5. No finding changes the merge decision: no fix-now finding and no backlog finding. I found no High or Medium flaw in unchanged code.

**Exposure (unchanged from #384, not re-audited).** The collector runs only in the Compose stack: the AppHost builds `ComposeStack` only in publish mode (`AppHost.cs` :8-12). It has no published port and sits only on the `internal: true` `telemetry` network. Nothing is deployed. CI scans the image but does not run it. Under ADR-0022 item 2 the rows are High drift with a 30-day deadline from first seen (2026-12-18, so 2027-01-17). It is not 14 days, because the collector is not on a LAN request path. The upstream-drift rule (this issue merges first) is the stricter clock.

## Trust boundaries (delta)

- **TB-1. Docker Hub `otel/opentelemetry-collector` → the pin.** A third-party, binary-only, distroless image enters by index digest. The cooldown has expired and there is no waiver.
- **TB-2. Peers on `telemetry` (api, bff, migrator) → the OTLP receivers** (gRPC 4317, HTTP 4318, no authentication). This boundary is unchanged, but a minor release can change its listeners and defaults (M-3, M-4).
- **TB-3. The collector → the container log** through `debug` at `basic`. A changed default could copy attributes or bodies into the log (M-3).
- **Unchanged.** The collector holds no secrets and has no egress. Its only bind mount is the config, read-only. It runs as `10001:10001` with `cap_drop: ALL`, `read_only`, `mem_limit 192m`, `cpus 0.5` and `pids_limit 64`.

## Rulings

1. **Fix proof is by version, from two readers (M-2).** The four ids are fixed in a Go toolchain release and an `x/net` release. The proof is therefore the build info of `/otelcol`: `stdlib >= go1.27.5` and `golang.org/x/net >= v0.64.0`. One reader (the Grype SBOM) is on record. The second reader is the binary's own build info, read without running it, as in #384 M-2.
2. **No regression of the #384 fix.** `configgrpc` and `confighttp` must stay `>= v1.71.0` and on `v1.x`. A `v0.x` `confighttp` is affected whatever its number (#384 ruling 1).
3. **No exception route.** A fix exists, so D-2 voids any exception (ADR-0015). The parity test already forbids a Go exception on `otelcollector` (`ContainerImageParityTests.cs` :196-199). If any High or Critical row appears at 0.167.0, stop and report. Do not add an exception.
4. **Compatibility review covers defaults, not only keys.** `config.yaml` keeps upstream defaults for compression, message and body size, keepalive, CORS and internal telemetry. A default changed upstream in 0.167.0 changes Decisya's behaviour silently (#384 ruling 3).
5. **Contrib notes, only where the image uses contrib.** The core distribution's manifest gained contrib components in 0.166.0 (`filelog`, `resourcedetection`, `transform`; #384 M-3). Our config uses only core components (`otlp`, `memory_limiter`, `batch`, `debug`). Contrib's v0.167.0 notes are read for distribution-wide changes and for the components that the distribution manifest lists, and need only "not configured" unless such a change touches the image as a whole.

## Threats

| Id | Element / flow | STRIDE | Threat | Severity | Mitigation | ASVS 5.0 | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T428-01 | TB-2, Go `stdlib` go1.27.4 and `x/net` v0.63.0 in 0.166.0 (GO-2026-7037, -7038, -7051, -7052) | D, I (per advisory; not read by me) | A peer on `telemetry` exercises a known stdlib or `x/net` flaw in the receivers | High per the scan; reachable only after code execution in api, bff or migrator; nothing deployed | The bump (M-1, M-2); `mem_limit` and `pids_limit` contain a DoS to the collector | V15.1.1, V15.2.1, V15.2.2 | Open, closed by the merged pin |
| T428-02 | TB-1, the new pin | T, S | A re-pushed, hijacked or wrong-platform index is pinned, or the digest comes from one source only | Medium (stack only; no secrets) | M-1: commit-day re-read two ways, `tag_last_pushed` unchanged, platform list; S-1 signature | V15.2.1 | Open, M-1 |
| T428-03 | TB-2, TB-3, the 0.166 → 0.167 behaviour | I, E, D | A changed default opens a listener (internal metrics, health, pprof, zpages), widens the receivers, prints more through `debug`, removes or renames a key we use, or deprecates `batch` or `memory_limiter`, so the collector fails or runs without the limiter | Medium if it occurs | M-3 release-note review; M-4 hardened start | V13, V15.2.2, V16 | Open, M-3, M-4 |
| T428-04 | The pin copies | T | The stack, the sandbox or the scan uses another image than the one reviewed | Low | M-1 (c)-(f): three copies, the parity test, the drift check | V15.2.1 | Mitigated if M-1 holds |
| T428-05 | Scope and the Done-when | R | The PR carries caddy changes or an exception, or the Done-when is claimed before `main`'s scan shows it | Low (process) | M-5 | V15.1.1 | Open, M-5 |

## Findings

None that change the merge decision.

## MUSTs for G4

- **M-1. Pin and provenance on the commit day (T428-02, T428-04).**
  - (a) Re-read `docker.io/otel/opentelemetry-collector:0.167.0` two ways on the commit day: the Docker Hub tags API (`digest`, `tag_last_pushed`, `images[]`) and the registry `Docker-Content-Digest` with the index and manifest-list `Accept` headers. Both must equal `5aa3a450…dac83`, and the media type must be an index. `tag_last_pushed` must still be 2026-12-11T03:12:12Z. A later date is a re-push: the cooldown restarts. Stop and report.
  - (b) Record every platform entry and its manifest digest; `linux/amd64` must be present. Record the full amd64 manifest digest; #384's G6-384-01 asked for exactly this. Read the image config without running it: `User` `10001:10001`, `Entrypoint` `/otelcol`, `Cmd` `--config /etc/otelcol/config.yaml`. Record `ExposedPorts`. Any difference from 0.166.0's config: stop and report.
  - (c) Write the same reference into the three copies. Compose must equal a fresh publish (the drift check), with only the `image:` value changing.
  - (d) In `images.Dockerfile`, only the otelcollector comment line and its `FROM` line change. The postgres, redis, keycloak and caddy lines stay byte-equal.
  - (e) The `ContainerImages.cs` comment records the ids, the M-2 versions, the push time, the cooldown end ("no waiver"), the two-way read and the full amd64 manifest digest, plus "Earlier pin (#384): 0.166.0, 5dfb4029…".
  - (f) The exact-pin parity test moves to `0.167.0` and the new digest, and is renamed from `…0_166_0…`. It keeps all three assertions (constants, sandbox alias, Compose) and its summary text drops `go1.27.4`.
- **M-2. Fix proof from the build info, without running `/otelcol` (T428-01, rulings 1 to 3).**
  - Extract `/otelcol` from the verified `linux/amd64` layers into a scratch folder outside the repo. Either download the layers and check each against its manifest digest, as #384 did, or use `docker create` and `docker cp` with a unique name on the shared Docker, followed by `docker rm`. Then read its Go build info.
  - Use a second reader as well: the pinned syft of `.github/release/tools.Dockerfile` or the Grype SBOM already on record. The two must agree.
  - Record:
    - the Go version (`>= go1.27.5`);
    - `golang.org/x/net` (`>= v0.64.0`);
    - `configgrpc` and `confighttp` (`v1.x`, `>= v1.71.0`);
    - the main module path (`…/opentelemetry-collector-releases/core`);
    - `otelcol` `v0.167.0`;
    - `vcs.revision`, which must equal the releases repo's `v0.167.0` tag commit, and `vcs.modified=false`.
  - Any value below its floor, a mismatch between the readers, or a modified or foreign revision: stop and report.
  - Record the local Grype result already in the manifest (0 matches on 0.167.0; 7 on 0.166.0 with the same database) as the positive control.
- **M-3. Release-note review for 0.167.0 (T428-03, rulings 4 and 5).** The upstream notes are not in the repository. Read them, as data:
  - core's `CHANGELOG.md` and `CHANGELOG-API.md` sections for v0.167.0 and the stable-module release that ships with it;
  - the `opentelemetry-collector-releases` notes for v0.167.0;
  - `distributions/otelcol/manifest.yaml` at v0.166.0 and v0.167.0;
  - contrib's v0.167.0 notes, as far as ruling 5 requires.

  Record per item "no change" or the change, with the item from the notes:
  - (a) `otlp` receiver, gRPC and HTTP: default endpoints, compression, `max_recv_msg_size_mib` and `max_request_body_size`, keepalive, `include_metadata`, CORS, and the UTF-8 gates stay opt-in;
  - (b) `memory_limiter`: still in the distribution, our three fields unchanged, and any deprecation;
  - (c) `batch`: still present, and its deprecation status;
  - (d) `debug` at `basic`: no new option that defaults to more output;
  - (e) `service::telemetry`: `metrics.level: none` still opens no listener, no internal traces or export on by default, and `logs.level` unchanged;
  - (f) feature gates promoted to beta or stable that touch receivers, compression, exporters or internal telemetry;
  - (g) the distribution's component list (none of the four we use removed), and the image's user, entrypoint and config path.

  A new default listener, a wider receiver default, more `debug` output, or a removed or renamed key we use: stop and report. A `config.yaml` change in #428 needs a G3 re-check. A deprecation without a removal goes to #243.
- **M-4. Hardened isolated start (T428-03).** Run the pinned digest with a bounded run time and a unique name, using `--network none --read-only --user 10001:10001 --cap-drop ALL --security-opt no-new-privileges:true --memory 192m --pids-limit 64` and `deploy/otel-collector/config.yaml` mounted read-only at `/etc/otelcol/config.yaml`:
  - (a) `validate --config /etc/otelcol/config.yaml`, which must exit 0;
  - (b) a normal start for about 20 s, then stop and remove the container.

  From the log, record: version `0.167.0`; no `error` line; every warning (deprecations go to M-3's #243 line); only the OTLP gRPC server on 4317 and the HTTP server on 4318 started (no 8888, 13133, 1777 or 55679, and no other server line); not OOM-killed under 192m. Any other listener, any error, or a write failure under `--read-only`: stop and report.
- **M-5. Scope, suites and the evidence (T428-01, T428-05).**
  - (a) The diff holds only the three pin copies, the parity test and docs. None of these may appear in it: `exceptions.json`, `image_scan.py`, the overlay, `config.yaml`, `stackctl.py`, `stack_smoke.py`, `dependabot.yml`, a caddy pin or anything under `deploy/caddy/**` (that is #429).
  - (b) Before the PR, with bounded run times on a clean tree, these must be green: the fast .NET suite (the parity tests included), `ComposeStackPublishTests`, `deploy/tests` and the `.claude` suite. Record known pre-existing failures as such; the binding results come from CI.
  - (c) On the PR, `image-scan` (delta mode) scans `otelcollector` at the head. It must show no row at the head (the base's GO-2026-7037, -7038, -7051 and -7052 rows gone) and no provenance, `UNTRUSTED` or `check_binary_sbom` problem: SBOM version `0.167.0`, Go modules catalogued. `deploy-guards` and `build-test` must be green.
  - (d) The PR body carries `Closes #428` and no other closing keyword. It names #429 only as "follow-up", never with a closing word.
  - (e) The Done-when is met only after the merge: a scheduled or dispatched `image-scan` on `main` shows no GO-2026-7037, -7038, -7051 or -7052 row on `otelcollector`. Caddy's rows stay red there under #429. Record the run id in the manifest.

## SHOULDs

- **S-1 (Marco, before merge).** Run a keyless `cosign verify` of the new digest with the pinned cosign image of `tools.Dockerfile`, as in #384. Use the certificate identity of the releases repo workflow at `refs/tags/v0.167.0` and the GitHub Actions OIDC issuer. Without it, provenance rests on the official repository, the cooldown and the two-way read, which are detective only. A failed verification: stop and report.
- **S-2 (unchanged, backlog #243 line 384-1).** Receiver hardening (drop the unused HTTP receiver, explicit size caps, server compression limited to what the .NET exporters send) stays a separate change with its own G3. It is not part of #428.

## Residual risk at full scope

- **Before the merge.** 0.166.0 stays on `main` with the five High rows. It runs only when `stackctl up` or the smoke runs on a host, and `stackctl` refuses while any non-excepted High is present (ADR-0022 item 4). Nothing is deployed.
- **After the merge.**
  - **What prevents:** the fixed versions (M-2), the digest pin, the expired cooldown and the two-way read. For every remaining OTLP flaw class: no published port, an internal `telemetry` network, and an attacker who already needs code execution in api, bff or migrator.
  - **What detects:** Grype, for known advisories only, never a planted payload; M-4, for broken behaviour only; S-1, if Marco runs it; the daily drift scan on `main`.
  - **What contains:** `mem_limit 192m`, `cpus 0.5` and `pids_limit 64` confine exhaustion to the collector. The loss is telemetry; the app's logs still go to stdout.
- **What nothing in Decisya contains.** A malicious 0.167.0 image could read all telemetry (tenant ids, hashed user ids, trace data; PII masked at source), forge or drop it, and reach api, bff and migrator directly on `telemetry`. That is an existing property, unchanged here. The image holds no secret and has no egress. During M-4 it runs with `--network none` on the shared Docker engine.

## Could not check

- The advisory texts and the affected packages of GO-2026-7037, -7038, -7051 and -7052.
- The 0.167.0 release notes (M-3).
- Every registry fact: the digest, push date, platforms and signature (M-1, S-1).
- The build info of the binary (M-2).
- Run 50379044487.
