"""stackctl.py and stackguards.py unit tests (issue #120, D10 item 10, G3 G4-120-01 to 03, S-120-03).

No Docker needed: the Docker calls are replaced by a fake runner, or the `--static-only` form of the
check is used. Every test builds its own stack folder in a scratch folder outside any Git tree, in
documentation-range values.

The canary test at the bottom is the one that matters most: it runs every command, including the
failing ones, and proves that no secret value (and no derived value) is ever printed.
"""
from __future__ import annotations

import base64
import contextlib
import hashlib
import hmac
import inspect
import io
import json
import os
import re
import subprocess
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from unittest import mock

from deploy_common import (
    COMPOSE_DIR, FIXTURE_VALUES, GENERATED, ROOT, FakeRunner, ScanRunner, clean_environment, env_text, grype_match, guards,
    images_txt, make_scan_repo, make_stack, offline_scan_module, quiet, scratch_dir, stackctl, unlink_force, vendor_entry,
    write_fresh_result, write_force,
)

POSIX = os.name == "posix"
NOW = datetime(2026, 10, 30, 12, 0, 0, tzinfo=timezone.utc)


def ip(*octets):
    """Addresses are built from parts: deploy/tests is scanned for address literals too."""
    return ".".join(str(o) for o in octets)


def run(argv, runner_factory=None):
    return quiet(stackctl.main, argv, runner_factory=runner_factory)


def read_secrets(stack: Path) -> dict:
    return {p.name: p.read_text(encoding="utf-8") for p in (stack / "secrets").iterdir()}


def problems_of(stack: Path) -> list:
    with clean_environment():
        return stackctl.static_problems(stack, ROOT)


def has(problems, fragment) -> bool:
    return any(fragment in p for p in problems)


class ValueGuardTests(unittest.TestCase):
    def test_the_fixture_is_valid(self):
        self.assertEqual(guards.env_problems(dict(FIXTURE_VALUES)), [])

    def test_bad_values_are_refused_by_type(self):
        digest = "a" * 64
        cases = {
            "DECISYA_APP_HOST": ["App.p0.home.arpa", "app_p0.home.arpa", "app", "app.p0.home.arpa\nrespond 200", "app.p0.home.arpa ",
                                 "app..home.arpa", "-app.home.arpa", "a" * 64 + ".home.arpa", "app.p0.home.arpa{", "ap p.home.arpa"],
            "DECISYA_HTTPS_PORT": ["80", "8444", "abc", "8443.0", "", "-8443", "8443 8443"],
            "DECISYA_BIND_ADDRESS": ["0.0.0.0", ip(224, 0, 0, 1), ip(255, 255, 255, 255), "192.0.2.10/24", "::1", "localhost",
                                     ip(169, 254, 1, 1), "192.0.2.256", "192.0.2.10 192.0.2.11"],
            # #178: the admin port is fixed to 8444, like the HTTPS port to 8443.
            "DECISYA_ADMIN_PORT": ["80", "8443", "9443", "8445", "abc", "8444.0", "", "-8444", "8444 8444", "8444\n", "{$X}"],
            "DECISYA_API_IMAGE": ["ghcr.io/mpcs2013/decisya-api:latest", "ghcr.io/mpcs2013/decisya-api@sha256:" + digest.upper(),
                                  "ghcr.io/mpcs2013/decisya-api@sha256:" + digest[:63], "ghcr.io/mpcs2013/decisya-bff@sha256:" + digest,
                                  "docker.io/x/decisya-api@sha256:" + digest, "ghcr.io/mpcs2013/decisya-api@sha256:" + digest + "\n"],
        }
        for key, values in cases.items():
            for value in values:
                with self.subTest(key=key, value=value[:12]):
                    self.assertIsNotNone(guards.value_problem(key, value))

    def test_good_values_are_accepted(self):
        for key, value in FIXTURE_VALUES.items():
            with self.subTest(key=key):
                self.assertIsNone(guards.value_problem(key, value))
        self.assertIsNone(guards.value_problem("DECISYA_ADMIN_PORT", "8444"))

    def test_the_admin_port_is_a_required_key_with_its_own_message(self):
        for label, change, fragment in (
            ("missing", None, "DECISYA_ADMIN_PORT: missing"),
            ("empty", "", "DECISYA_ADMIN_PORT: empty"),
            ("the HTTPS port", "8443", "DECISYA_ADMIN_PORT: must be 8444"),
            ("another port", "9443", "DECISYA_ADMIN_PORT: must be 8444"),
            ("not a number", "abc", "DECISYA_ADMIN_PORT: must be an integer"),
        ):
            with self.subTest(case=label):
                values = dict(FIXTURE_VALUES)
                if change is None:
                    del values["DECISYA_ADMIN_PORT"]
                else:
                    values["DECISYA_ADMIN_PORT"] = change
                self.assertTrue(has(guards.env_problems(values), fragment), guards.env_problems(values))
        self.assertIn("DECISYA_ADMIN_PORT", guards.ENV_KEYS)

    def test_a_missing_empty_or_foreign_key_is_refused(self):
        values = dict(FIXTURE_VALUES)
        del values["DECISYA_ID_HOST"]
        values["DECISYA_API_HOST"] = ""
        values["COMPOSE_FILE"] = "x"
        values["COMPOSE_PROFILES"] = "x"
        problems = guards.env_problems(values)
        self.assertTrue(has(problems, "DECISYA_ID_HOST: missing"))
        self.assertTrue(has(problems, "DECISYA_API_HOST: empty"))
        self.assertTrue(has(problems, "COMPOSE_FILE: not allowed"))
        self.assertTrue(has(problems, "COMPOSE_PROFILES: not allowed"))

    def test_the_three_hosts_must_differ(self):
        values = dict(FIXTURE_VALUES, DECISYA_API_HOST=FIXTURE_VALUES["DECISYA_APP_HOST"])
        self.assertTrue(has(guards.env_problems(values), "must all be different"))

    def test_the_retired_source_allow_list_keys_are_refused(self):
        # #178: the NAS firewall is the source control. An older .env that still carries either key fails loud.
        for key, value in (("DECISYA_LAN_SUBNET", "192.0.2.0/24"), ("DECISYA_WORKSTATION_ADDRESS", "192.0.2.20"),
                           ("DECISYA_LAN_SUBNET", ""), ("DECISYA_WORKSTATION_ADDRESS", "192.0.2.20/32")):
            with self.subTest(key=key, value=value):
                problems = guards.env_problems(dict(FIXTURE_VALUES, **{key: value}))
                self.assertTrue(has(problems, "%s: not allowed" % key), problems)
        self.assertNotIn("DECISYA_LAN_SUBNET", guards.ENV_KEYS)
        self.assertNotIn("DECISYA_WORKSTATION_ADDRESS", guards.ENV_KEYS)
        self.assertEqual(guards.CADDY_ENV_KEYS, guards.HOST_KEYS)

    def test_the_allow_list_overlap_check_is_gone(self):
        self.assertFalse(hasattr(guards, "overlap_problems"))

    def test_the_bind_address_may_not_sit_inside_a_committed_subnet(self):
        problems = guards.env_problems(dict(FIXTURE_VALUES, DECISYA_BIND_ADDRESS="10.120.0.2"))
        self.assertTrue(has(problems, "committed"))

    def test_no_problem_text_repeats_a_value(self):
        values = dict(FIXTURE_VALUES, DECISYA_BIND_ADDRESS=ip(224, 0, 0, 1), DECISYA_ADMIN_PORT="4444")
        text = "\n".join(guards.env_problems(values))
        self.assertNotIn(ip(224, 0, 0, 1), text)
        self.assertNotIn("4444", text)

    def test_env_file_parsing(self):
        values, problems = guards.parse_env_text("# c\n\nA=1\nA=2\nB='x'\nnot a pair\n1BAD=x\nC=3\n")
        self.assertEqual(values, {"A": "1", "C": "3"})
        self.assertEqual(len(problems), 4)
        self.assertTrue(has(problems, "duplicate key A"))
        self.assertTrue(has(problems, "quotes"))


class ScramTests(unittest.TestCase):
    def test_verifier_shape_and_determinism(self):
        salt = b"0123456789abcdef"
        verifier = stackctl.scram_verifier("pencil", salt=salt)
        self.assertRegex(verifier, r"^SCRAM-SHA-256\$4096:[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+:[A-Za-z0-9+/=]+$")
        self.assertEqual(verifier, stackctl.scram_verifier("pencil", salt=salt))
        self.assertNotEqual(verifier, stackctl.scram_verifier("pencil2", salt=salt))
        self.assertNotEqual(stackctl.scram_verifier("pencil"), stackctl.scram_verifier("pencil"))  # random salt

    def test_verifier_checks_out_the_scram_proof_flow(self):
        salt, password = b"0123456789abcdef", "pencil"
        verifier = stackctl.scram_verifier(password, salt=salt)
        _, rest = verifier.split("$", 1)
        iterations, rest = rest.split(":", 1)
        salt_b64, keys = rest.split("$", 1)
        stored_b64, server_b64 = keys.split(":", 1)
        self.assertEqual(base64.b64decode(salt_b64), salt)
        salted = hashlib.pbkdf2_hmac("sha256", password.encode(), salt, int(iterations))
        client_key = hmac.new(salted, b"Client Key", hashlib.sha256).digest()
        auth_message = b"n=user,r=nonce,r=nonce+server,s=salt,i=4096,c=biws,r=nonce+server"
        signature = hmac.new(base64.b64decode(stored_b64), auth_message, hashlib.sha256).digest()
        proof = bytes(a ^ b for a, b in zip(client_key, signature))
        recovered = bytes(a ^ b for a, b in zip(proof, signature))
        self.assertEqual(hashlib.sha256(recovered).digest(), base64.b64decode(stored_b64))
        self.assertEqual(hmac.new(salted, b"Server Key", hashlib.sha256).digest(), base64.b64decode(server_b64))

    def test_sql_is_built_only_from_a_known_role_and_a_verifier(self):
        verifier = stackctl.scram_verifier("x" * 40, salt=b"0123456789abcdef")
        sql = stackctl.alter_role_sql("keycloak", verifier)
        self.assertIn("SET log_statement = 'none';", sql)
        self.assertIn("SET log_min_error_statement = 'panic';", sql)
        self.assertIn('ALTER ROLE "keycloak" PASSWORD \'SCRAM-SHA-256$4096:', sql)
        for bad_role in ('keycloak"; DROP ROLE x; --', "Keycloak", "a b", ""):
            with self.assertRaises(stackctl.StackError):
                stackctl.alter_role_sql(bad_role, verifier)
        with self.assertRaises(stackctl.StackError):
            stackctl.alter_role_sql("keycloak", verifier + "'; DROP")


class SecretGenerationTests(unittest.TestCase):
    def test_every_secret_file_is_produced_by_exactly_one_credential(self):
        produced = []
        for logical in stackctl.LOGICAL_SECRETS:
            produced += list(stackctl.files_for(logical, stackctl.generate_credential(logical)))
        # #122: the key ring's certificate pair comes from the BFF image's generator, one credential, four files.
        produced += list(stackctl.files_for(stackctl.DP_LOGICAL, ("QUJD", "p" * 48)))
        self.assertEqual(sorted(produced), sorted(set(produced)), "a file has two generators")
        self.assertEqual(set(produced), set(stackctl.SECRET_FILE_NAMES))
        self.assertEqual(set(stackctl.SECRET_FILE_NAMES), set(guards.ALL_SECRETS))
        # 17 + 2 (#341: Migrator__LedgerRolePassword and ConnectionStrings__ledger, both from ledger_db)
        # + 2 (#401: Migrator__IdentityOpsRolePassword and ConnectionStrings__identity_ops, both from identity_ops_db).
        self.assertEqual(len(produced), 21)

    def test_credential_forms(self):
        for logical in stackctl.LOGICAL_SECRETS:
            value = stackctl.generate_credential(logical)
            if logical == "user_id_hash_key":
                self.assertEqual(len(base64.b64decode(value, validate=True)), 32)
            else:
                self.assertRegex(value, r"^[A-Za-z0-9]{48}$")
        self.assertNotEqual(stackctl.generate_password(), stackctl.generate_password())

    def test_connection_strings_never_carry_error_detail_or_persisted_security_info(self):
        for logical in ("migrator_db", "tenancy_db", "entitlements_db", "ledger_db", "identity_ops_db", "redis"):
            for name, content in stackctl.files_for(logical, "x" * 48).items():
                if name.startswith("ConnectionStrings__"):
                    self.assertNotRegex(content.lower(), r"include error detail|persist security info")
                    self.assertFalse(content.endswith("\n"))

    def test_redis_acl_comes_from_the_one_policy_and_holds_only_a_hash(self):
        password = "p" * 48
        files = stackctl.files_for("redis", password)
        acl = files["redis_acl"]
        self.assertNotIn(password, acl)
        self.assertFalse(acl.endswith("\n"))
        digest = hashlib.sha256(password.encode()).hexdigest()
        lines = acl.split("\n")
        self.assertEqual(lines, [line.format(bff_hash=digest) for line in stackctl.REDIS_ACL_POLICY])
        self.assertTrue(lines[0].startswith("user default off resetpass"))
        self.assertIn("user health on nopass -@all +ping", lines)
        self.assertEqual(files["ConnectionStrings__redis"], "redis:6379,user=decisya-bff,password=" + password)


class AssembleTests(unittest.TestCase):
    def test_assemble_lays_out_the_stack_with_non_default_names_and_a_manifest(self):
        with scratch_dir() as parent:
            stack = make_stack(parent, secrets_init=False)
            self.assertEqual(sorted(p.name for p in stack.iterdir()),
                             sorted([".env", "MANIFEST.sha256", "config", "images.txt", "secrets", "stack.generated.yaml", "stack.overlay.yaml", "trust"]))
            self.assertFalse(any(stackctl.COMPOSE_DEFAULT_NAME.fullmatch(p.name) for p in stack.iterdir()))
            self.assertEqual((stack / "stack.generated.yaml").read_bytes(), GENERATED.read_bytes())
            manifest = stackctl.parse_manifest((stack / "MANIFEST.sha256").read_text(encoding="utf-8"))
            self.assertEqual(set(manifest), {dest for _, dest in stackctl.ASSEMBLE_MAP})
            for dest, digest in manifest.items():
                self.assertEqual(digest, hashlib.sha256((stack / dest).read_bytes()).hexdigest())
            self.assertTrue((stack / "config" / "caddy" / "Caddyfile").is_file())
            # #121: exactly the production realm, its password list and the identity check join the wrapper
            # in config/keycloak. The dev realm and the SQL migrations are never copied.
            self.assertEqual(sorted(p.name for p in (stack / "config" / "keycloak").iterdir()),
                             ["common-passwords.txt", "entrypoint-stack.sh", "identity-check.sql", "realm-decisya.json"])
            self.assertEqual([p.name for p in (stack / "config").rglob("*") if "realm" in p.name], ["realm-decisya.json"])
            self.assertEqual((stack / "config" / "keycloak" / "realm-decisya.json").read_bytes(),
                             (ROOT / "deploy" / "keycloak" / "production" / "realm-decisya.json").read_bytes())

    def test_the_environment_template_is_copied_once_and_never_overwritten(self):
        with scratch_dir() as parent:
            stack = make_stack(parent, secrets_init=False)
            (stack / ".env").write_text("MARKER=1\n", encoding="utf-8")
            code, _ = run(["assemble", "--stack", str(stack), "--published", str(GENERATED), "--repo", str(ROOT)])
            self.assertEqual(code, 0)
            self.assertEqual((stack / ".env").read_text(encoding="utf-8"), "MARKER=1\n")

    def test_a_second_assemble_keeps_the_secrets(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            before = read_secrets(stack)
            code, _ = run(["assemble", "--stack", str(stack), "--published", str(GENERATED), "--repo", str(ROOT)])
            self.assertEqual(code, 0)
            self.assertEqual(read_secrets(stack), before)

    def test_drift_between_published_and_committed_stops_assemble(self):
        with scratch_dir() as parent:
            drifted = parent / "published.yaml"
            drifted.write_bytes(GENERATED.read_bytes() + b"\n# drift\n")
            stack = parent / "stack"
            code, output = run(["assemble", "--stack", str(stack), "--published", str(drifted), "--repo", str(ROOT)])
            self.assertEqual(code, 2)
            self.assertIn("drift", output)
            self.assertFalse(stack.exists())

    @unittest.skipUnless((ROOT / ".git").exists(), "needs a Git working tree")
    def test_a_stack_folder_inside_a_git_tree_is_refused(self):
        inside = ROOT / "deploy" / "tests" / "_never_created_stack"
        self.assertTrue(stackctl.location_problems(inside))
        code, output = run(["assemble", "--stack", str(inside), "--published", str(GENERATED), "--repo", str(ROOT)])
        self.assertEqual(code, 2)
        self.assertIn("Git working tree", output)
        self.assertFalse(inside.exists())

    @unittest.skipUnless(POSIX, "POSIX modes")
    def test_modes_on_a_posix_host(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            self.assertEqual(os.stat(stack / "secrets").st_mode & 0o777, 0o700)
            self.assertEqual(os.stat(stack / ".env").st_mode & 0o777, 0o600)
            for name in stackctl.SECRET_FILE_NAMES:
                self.assertEqual(os.stat(stack / "secrets" / name).st_mode & 0o777, 0o444)
            # Postgres runs an executable init script instead of sourcing it (an `exit` would end the entrypoint).
            self.assertTrue(os.stat(stack / "config" / "postgres" / "init" / "20-decisya-db.sh").st_mode & 0o111)

    def test_every_init_script_and_mounted_file_is_in_the_assemble_map(self):
        sources = {source for source, _ in stackctl.ASSEMBLE_MAP}
        for path in (ROOT / "deploy" / "postgres" / "init").glob("*"):
            self.assertIn(path.relative_to(ROOT).as_posix(), sources, "an init script that assemble would not copy")
        for source in sources:
            self.assertTrue((ROOT / source).is_file(), source)
        # #121: the one production realm file, and no other realm file, is assembled.
        self.assertEqual([s for s in sources if "realm" in s], ["deploy/keycloak/production/realm-decisya.json"])
        for source in sources:
            self.assertFalse(source.startswith("deploy/keycloak/") and source.count("/") == 2 and source.endswith(".json"),
                             "a file straight in deploy/keycloak (the dev realm folder) is never assembled")


class SecretsCommandTests(unittest.TestCase):
    def test_init_writes_every_file_in_the_right_shape(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = read_secrets(stack)
            self.assertEqual(set(secrets), set(stackctl.SECRET_FILE_NAMES))
            for name, text in secrets.items():
                self.assertFalse(text.endswith(("\n", "\r")), name)
            self.assertEqual(stackctl.secret_problems(stack / "secrets"), [])

    def test_init_refuses_when_any_target_exists_and_changes_nothing(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            before = read_secrets(stack)
            code, output = run(["secrets", "init", "--stack", str(stack)])
            self.assertEqual(code, 2)
            self.assertIn("refusing to overwrite", output)
            self.assertEqual(read_secrets(stack), before)

    def test_init_refuses_when_one_target_exists(self):
        with scratch_dir() as parent:
            stack = make_stack(parent, secrets_init=False)
            (stack / "secrets" / "redis_acl").write_text("x", encoding="utf-8")
            code, _ = run(["secrets", "init", "--stack", str(stack)])
            self.assertEqual(code, 2)
            self.assertEqual([p.name for p in (stack / "secrets").iterdir()], ["redis_acl"])

    def test_rotate_replaces_one_credential_and_its_derived_files_only(self):
        for logical, changed in (
            ("tenancy_db", {"Migrator__TenancyRolePassword", "ConnectionStrings__tenancy"}),
            ("entitlements_db", {"Migrator__EntitlementsRolePassword", "ConnectionStrings__entitlements"}),
            ("ledger_db", {"Migrator__LedgerRolePassword", "ConnectionStrings__ledger"}),
            ("identity_ops_db", {"Migrator__IdentityOpsRolePassword", "ConnectionStrings__identity_ops"}),
            ("redis", {"redis_acl", "ConnectionStrings__redis"}),
            ("bff_client", {"Bff__Oidc__ClientSecret"}),
            ("user_id_hash_key", {"Decisya__Observability__UserIdHashKey"}),
            ("keycloak_bootstrap", {"keycloak_bootstrap_admin_password"}),
        ):
            with self.subTest(logical=logical), scratch_dir() as parent:
                stack = make_stack(parent)
                before = read_secrets(stack)
                code, _ = run(["secrets", "rotate", logical, "--stack", str(stack)])
                self.assertEqual(code, 0)
                after = read_secrets(stack)
                self.assertEqual({n for n in after if after[n] != before[n]}, changed)
                self.assertEqual(stackctl.secret_problems(stack / "secrets"), [], "derived files must stay in step")
                self.assertEqual(sorted(p.name for p in (stack / "secrets").iterdir()), sorted(stackctl.SECRET_FILE_NAMES), "no .old or temporary copy")

    def test_a_database_role_needs_an_explicit_choice(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            before = read_secrets(stack)
            for logical in ("postgres_superuser", "migrator_db", "keycloak_db"):
                code, output = run(["secrets", "rotate", logical, "--stack", str(stack)])
                self.assertEqual(code, 2, logical)
                self.assertIn("--apply-db", output)
            code, _ = run(["secrets", "rotate", "tenancy_db", "--apply-db", "--stack", str(stack)])
            self.assertEqual(code, 2)
            self.assertEqual(read_secrets(stack), before)

    def test_apply_db_sends_a_verifier_over_stdin_and_never_the_password_in_argv(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            fake = FakeRunner()
            code, _ = run(["secrets", "rotate", "keycloak_db", "--apply-db", "--stack", str(stack)], runner_factory=lambda s: fake)
            self.assertEqual(code, 0)
            args, sql = fake.calls[0]
            self.assertEqual(args[:4], ["exec", "-T", "postgres", "psql"])
            password = read_secrets(stack)["keycloak_db_password"]
            self.assertNotIn(password, " ".join(args))
            self.assertNotIn(password, sql)
            self.assertIn('ALTER ROLE "keycloak" PASSWORD \'SCRAM-SHA-256$4096:', sql)
            self.assertIn("SET log_min_error_statement = 'panic';", sql)

    def test_a_failed_alter_role_leaves_every_file_unchanged(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            before = read_secrets(stack)
            code, output = run(["secrets", "rotate", "migrator_db", "--apply-db", "--stack", str(stack)], runner_factory=lambda s: FakeRunner(returncode=1))
            self.assertEqual(code, 2)
            self.assertIn("no file was changed", output)
            self.assertEqual(read_secrets(stack), before)

    def test_rotate_only_replaces_and_never_creates(self):
        with scratch_dir() as parent:
            stack = make_stack(parent, secrets_init=False)
            code, output = run(["secrets", "rotate", "redis", "--stack", str(stack)])
            self.assertEqual(code, 2)
            self.assertEqual(list((stack / "secrets").iterdir()), [])

    def test_retire_empties_the_bootstrap_password_and_the_check_accepts_it(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            code, _ = run(["secrets", "retire", "keycloak_bootstrap", "--stack", str(stack)])
            self.assertEqual(code, 0)
            self.assertEqual((stack / "secrets" / "keycloak_bootstrap_admin_password").read_bytes(), b"")
            self.assertEqual(stackctl.secret_problems(stack / "secrets"), [])

    def test_a_missing_or_malformed_secret_file_is_flagged(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            unlink_force(secrets / "redis_acl")
            write_force(secrets / "keycloak_db_password", b"short")
            write_force(secrets / "Decisya__Observability__UserIdHashKey", b"not base64!")
            write_force(secrets / "ConnectionStrings__tenancy", ("Host=postgres;Port=5432;Database=decisya;Username=decisya_tenancy;Password=" + "a" * 48 + ";Include Error Detail=true").encode())
            write_force(secrets / "Bff__Oidc__ClientSecret", ("a" * 48 + "\n").encode())
            write_force(secrets / "stray", b"x")
            problems = stackctl.secret_problems(secrets)
            for fragment in ("secret redis_acl: missing", "secret keycloak_db_password: must be at least 32",
                             "secret Decisya__Observability__UserIdHashKey: must be base64", "secret ConnectionStrings__tenancy: must be the generated",
                             "secret Bff__Oidc__ClientSecret: ends with a newline", "unexpected entry stray"):
                self.assertTrue(has(problems, fragment), fragment)

    def test_a_stack_that_predates_the_ledger_role_fails_closed(self):
        # #341 M341-04: the ledger secrets are required, so an older secrets folder is reported by name.
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            unlink_force(secrets / "Migrator__LedgerRolePassword")
            unlink_force(secrets / "ConnectionStrings__ledger")
            problems = stackctl.secret_problems(secrets)
            self.assertTrue(has(problems, "secret Migrator__LedgerRolePassword: missing"))
            self.assertTrue(has(problems, "secret ConnectionStrings__ledger: missing"))

    def test_a_stack_that_predates_the_identity_ops_role_fails_closed(self):
        # #401: the identity_ops secrets are required, so an older secrets folder is reported by name.
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            unlink_force(secrets / "Migrator__IdentityOpsRolePassword")
            unlink_force(secrets / "ConnectionStrings__identity_ops")
            problems = stackctl.secret_problems(secrets)
            self.assertTrue(has(problems, "secret Migrator__IdentityOpsRolePassword: missing"))
            self.assertTrue(has(problems, "secret ConnectionStrings__identity_ops: missing"))

    def test_an_identity_ops_connection_string_with_error_detail_is_flagged(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            write_force(secrets / "ConnectionStrings__identity_ops", ("Host=postgres;Port=5432;Database=decisya;Username=decisya_identity_ops;Password=" + "a" * 48 + ";Include Error Detail=true").encode())
            self.assertTrue(has(stackctl.secret_problems(secrets), "secret ConnectionStrings__identity_ops: must be the generated"))

    def test_the_identity_ops_secrets_go_to_the_migrator_and_the_api_respectively(self):
        self.assertIn("Migrator__IdentityOpsRolePassword", guards.SECRET_CONSUMERS["migrator"])
        self.assertIn("ConnectionStrings__identity_ops", guards.SECRET_CONSUMERS["api"])
        for service, names in guards.SECRET_CONSUMERS.items():
            if service != "migrator":
                self.assertNotIn("Migrator__IdentityOpsRolePassword", names, service)
            if service != "api":
                self.assertNotIn("ConnectionStrings__identity_ops", names, service)

    def test_a_ledger_connection_string_with_error_detail_is_flagged(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            write_force(secrets / "ConnectionStrings__ledger", ("Host=postgres;Port=5432;Database=decisya;Username=decisya_ledger;Password=" + "a" * 48 + ";Include Error Detail=true").encode())
            self.assertTrue(has(stackctl.secret_problems(secrets), "secret ConnectionStrings__ledger: must be the generated"))

    def test_a_half_finished_rotation_is_detected(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            secrets = stack / "secrets"
            write_force(secrets / "ConnectionStrings__ledger", stackctl.connection_string("decisya_ledger", "z" * 48).encode())
            self.assertTrue(has(stackctl.secret_problems(secrets), "ConnectionStrings__ledger does not carry"))
            write_force(secrets / "ConnectionStrings__identity_ops", stackctl.connection_string("decisya_identity_ops", "z" * 48).encode())
            self.assertTrue(has(stackctl.secret_problems(secrets), "ConnectionStrings__identity_ops does not carry"))
            write_force(secrets / "ConnectionStrings__tenancy", stackctl.connection_string("decisya_tenancy", "z" * 48).encode())
            write_force(secrets / "ConnectionStrings__redis", stackctl.redis_connection_string("y" * 48).encode())
            problems = stackctl.secret_problems(secrets)
            self.assertTrue(has(problems, "ConnectionStrings__tenancy does not carry"))
            self.assertTrue(has(problems, "redis_acl does not carry the hash"))

    @unittest.skipUnless(POSIX, "POSIX modes")
    def test_a_world_writable_secrets_folder_or_file_is_flagged(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            os.chmod(stack / "secrets", 0o777)
            self.assertTrue(has(stackctl.secret_problems(stack / "secrets"), "mode 0700"))
            os.chmod(stack / "secrets", 0o700)
            os.chmod(stack / "secrets" / "redis_acl", 0o666)
            self.assertTrue(has(stackctl.secret_problems(stack / "secrets"), "writable by group or others"))


class StaticCheckTests(unittest.TestCase):
    def rewrite_env(self, stack, **changes):
        values = dict(FIXTURE_VALUES)
        for key, value in changes.items():
            if value is None:
                values.pop(key, None)
            else:
                values[key] = value
        (stack / ".env").write_text(env_text(values), encoding="utf-8")

    def append_env(self, stack, line):
        """A key outside the allow-list: `rewrite_env` writes only the known keys, so it cannot add one."""
        with open(stack / ".env", "a", encoding="utf-8") as handle:
            handle.write(line + "\n")

    def test_a_fresh_stack_has_no_static_problem(self):
        with scratch_dir() as parent:
            self.assertEqual(problems_of(make_stack(parent)), [])

    def test_each_defect_is_named(self):
        def tamper_overlay(stack):
            (stack / "stack.overlay.yaml").write_text((stack / "stack.overlay.yaml").read_text(encoding="utf-8") + "\n# edited\n", encoding="utf-8")

        def tamper_caddyfile(stack):
            path = stack / "config" / "caddy" / "Caddyfile"
            path.write_text(path.read_text(encoding="utf-8") + "\n# edited\n", encoding="utf-8")

        def default_name(stack):
            (stack / "docker-compose.yaml").write_text("services: {}\n", encoding="utf-8")

        def extra_override(stack):
            (stack / "compose.override.yaml").write_text("services: {}\n", encoding="utf-8")

        def compose_file_key(stack):
            with open(stack / ".env", "a", encoding="utf-8") as handle:
                handle.write("COMPOSE_FILE=docker-compose.yaml\n")

        def other_digest(stack):
            values = dict(FIXTURE_VALUES, DECISYA_BFF_IMAGE="ghcr.io/mpcs2013/decisya-bff@sha256:" + "d" * 64)
            (stack / "images.txt").write_text(images_txt(values), encoding="utf-8")

        def extra_config(stack):
            (stack / "config" / "extra.sh").write_text("echo\n", encoding="utf-8")

        def key_in_trust(stack):
            (stack / "trust" / "root.key").write_text("-----BEGIN PRIVATE KEY-----\n", encoding="utf-8")

        def two_certs(stack):
            (stack / "trust" / "caddy-root.crt").write_text("-----BEGIN CERTIFICATE-----\nAA\n-----END CERTIFICATE-----\n" * 2, encoding="ascii")

        cases = [
            ("overlay edited after assemble", tamper_overlay, "was changed after assemble"),
            ("Caddyfile edited after assemble", tamper_caddyfile, "was changed after assemble"),
            ("a Compose default name", default_name, "Compose default name"),
            ("a compose override file", extra_override, "Compose default name"),
            ("COMPOSE_FILE in the environment file", compose_file_key, "COMPOSE_FILE: not allowed"),
            ("an image that differs from images.txt", other_digest, "DECISYA_BFF_IMAGE differs from the digest"),
            ("images.txt missing", lambda s: (s / "images.txt").unlink(), "images.txt is missing"),
            ("environment file missing", lambda s: (s / ".env").unlink(), "environment file is missing"),
            ("a port other than 8443", lambda s: self.rewrite_env(s, DECISYA_HTTPS_PORT="8444"), "must be 8443"),
            ("an empty value", lambda s: self.rewrite_env(s, DECISYA_API_HOST=""), "DECISYA_API_HOST: empty"),
            ("a missing key", lambda s: self.rewrite_env(s, DECISYA_ID_HOST=None), "DECISYA_ID_HOST: missing"),
            ("a leftover LAN key (#178)", lambda s: self.append_env(s, "DECISYA_LAN_SUBNET=192.0.2.0/24"), "DECISYA_LAN_SUBNET: not allowed"),
            ("a leftover workstation key (#178)", lambda s: self.append_env(s, "DECISYA_WORKSTATION_ADDRESS=192.0.2.20"), "DECISYA_WORKSTATION_ADDRESS: not allowed"),
            ("the admin port missing", lambda s: self.rewrite_env(s, DECISYA_ADMIN_PORT=None), "DECISYA_ADMIN_PORT: missing"),
            ("the admin port empty", lambda s: self.rewrite_env(s, DECISYA_ADMIN_PORT=""), "DECISYA_ADMIN_PORT: empty"),
            ("the admin port 8443", lambda s: self.rewrite_env(s, DECISYA_ADMIN_PORT="8443"), "DECISYA_ADMIN_PORT: must be 8444"),
            ("the admin port 9443", lambda s: self.rewrite_env(s, DECISYA_ADMIN_PORT="9443"), "DECISYA_ADMIN_PORT: must be 8444"),
            ("a non-digest image", lambda s: self.rewrite_env(s, DECISYA_API_IMAGE="ghcr.io/mpcs2013/decisya-api:latest"), "DECISYA_API_IMAGE: must be"),
            ("an unexpected file", lambda s: (s / "notes.txt").write_text("x", encoding="utf-8"), "unexpected file notes.txt"),
            ("an extra file under config", extra_config, "unexpected file config/extra.sh"),
            ("a key file in trust", key_in_trust, "unexpected entry root.key"),
            ("two certificates in trust", two_certs, "exactly one certificate"),
            ("a missing secret", lambda s: unlink_force(s / "secrets" / "redis_acl"), "secret redis_acl: missing"),
        ]
        for label, mutate, fragment in cases:
            with self.subTest(case=label), scratch_dir() as parent:
                stack = make_stack(parent)
                mutate(stack)
                problems = problems_of(stack)
                self.assertTrue(has(problems, fragment), "%s: expected %r in %s" % (label, fragment, problems))

    def test_a_compose_variable_in_the_shell_is_refused(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            with mock.patch.dict(os.environ, {"COMPOSE_PROFILES": "x"}):
                problems = stackctl.static_problems(stack, ROOT)
            self.assertTrue(has(problems, "COMPOSE_* variables are set in the shell"))

    def test_the_runner_strips_compose_and_stack_variables_from_the_environment(self):
        keep = {"PATH": os.environ.get("PATH", ""), "COMPOSE_FILE": "x", "COMPOSE_PROFILES": "y", "DECISYA_APP_HOST": "z", "OTHER": "kept"}
        with mock.patch.dict(os.environ, keep):
            environment = stackctl.Runner(Path(".")).environment()
        self.assertEqual({k for k in environment if k.startswith(("COMPOSE_", "DECISYA_"))}, set())
        self.assertEqual(environment["OTHER"], "kept")

    def test_the_runner_always_passes_both_files_a_project_directory_and_the_environment_file(self):
        argv = stackctl.Runner(Path("/s")).base()
        self.assertEqual(argv.count("-f"), 2)
        self.assertEqual(argv[argv.index("-f") + 1].replace("\\", "/"), "/s/" + stackctl.GENERATED_NAME)
        self.assertIn("--project-directory", argv)
        self.assertIn("--env-file", argv)

    def test_docker_checks_are_skipped_with_a_clear_message_when_the_environment_file_is_wrong(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            self.rewrite_env(stack, DECISYA_API_HOST="")
            problems = stackctl.docker_problems(stack, ROOT, FakeRunner())
            self.assertEqual(problems, ["Docker checks skipped: fix the environment file first"])


def caddy_container(bindings: dict) -> dict:
    """`docker inspect` of a Caddy container that is fine in every respect but its published ports."""
    return {
        "Config": {"Labels": {"com.docker.compose.project": "decisya", "com.docker.compose.service": "caddy"}},
        "HostConfig": {"CapDrop": ["ALL"], "SecurityOpt": ["no-new-privileges:true"], "PortBindings": bindings},
        "Mounts": [],
        "NetworkSettings": {"Networks": {"decisya_edge": {}, "decisya_backchannel": {}, "decisya_idp": {}}},
    }


class _VerifyRunner(FakeRunner):
    """A FakeRunner with the given running containers (none by default)."""

    def __init__(self, containers=()):
        super().__init__()
        self.containers = list(containers)

    def inspect_project(self):
        return self.containers

    def docker_subnets(self):
        return []


class PublishedPortInspectTests(unittest.TestCase):
    """G-C3 (#178): after start, Caddy's PortBindings are exactly 8443/tcp and 8444/tcp, each on the bind
    address and its own port. `verify` passes the admin port to the guard."""

    BIND = FIXTURE_VALUES["DECISYA_BIND_ADDRESS"]

    def good(self, **changes):
        bindings = {"8443/tcp": [{"HostIp": self.BIND, "HostPort": "8443"}], "8444/tcp": [{"HostIp": self.BIND, "HostPort": "8444"}]}
        bindings.update(changes)
        return bindings

    def caddy_problems(self, bindings, **kwargs):
        kwargs = dict({"bind": self.BIND, "port": "8443", "admin_port": "8444"}, **kwargs)
        return [p for p in guards.inspect_problems([caddy_container(bindings)], **kwargs) if "caddy" in p]

    def test_the_two_ports_on_the_bind_address_pass(self):
        self.assertEqual(self.caddy_problems(self.good()), [])

    def test_each_defect_is_named(self):
        cases = (
            ("only 8443", {"8443/tcp": self.good()["8443/tcp"]}, "must publish 8443/tcp and 8444/tcp only"),
            ("only 8444", {"8444/tcp": self.good()["8444/tcp"]}, "must publish 8443/tcp and 8444/tcp only"),
            ("a third port", dict(self.good(), **{"9443/tcp": [{"HostIp": self.BIND, "HostPort": "9443"}]}), "must publish 8443/tcp and 8444/tcp only"),
            ("8444 on all interfaces", self.good(**{"8444/tcp": [{"HostIp": "0.0.0.0", "HostPort": "8444"}]}), "published 8444/tcp is not the configured"),
            ("8444 without a host address", self.good(**{"8444/tcp": [{"HostIp": "", "HostPort": "8444"}]}), "published 8444/tcp is not the configured"),
            ("8444 on another host port", self.good(**{"8444/tcp": [{"HostIp": self.BIND, "HostPort": "9444"}]}), "published 8444/tcp is not the configured"),
            ("8444 twice", self.good(**{"8444/tcp": [{"HostIp": self.BIND, "HostPort": "8444"}, {"HostIp": "::", "HostPort": "8444"}]}), "published 8444/tcp is not the configured"),
            ("8443 on all interfaces", self.good(**{"8443/tcp": [{"HostIp": "0.0.0.0", "HostPort": "8443"}]}), "published 8443/tcp is not the configured"),
        )
        for label, bindings, fragment in cases:
            with self.subTest(case=label):
                problems = self.caddy_problems(bindings)
                self.assertTrue(has(problems, fragment), problems)

    def test_verify_passes_the_admin_port_from_the_environment_file(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            clear = stackctl.verify_problems(stack, _VerifyRunner([caddy_container(self.good())]))
            self.assertFalse(has(clear, "published"), clear)
            wrong = self.good(**{"8444/tcp": [{"HostIp": "0.0.0.0", "HostPort": "8444"}]})
            problems = stackctl.verify_problems(stack, _VerifyRunner([caddy_container(wrong)]))
            self.assertTrue(has(problems, "published 8444/tcp is not the configured"), problems)


class FileContentTests(unittest.TestCase):
    def test_redis_conf_documents_the_one_acl_policy(self):
        text = (ROOT / "deploy" / "redis" / "redis.conf").read_text(encoding="utf-8")
        comment = " ".join(re.sub(r"^#\s?", "", line).strip() for line in text.splitlines() if line.startswith("#"))
        comment = re.sub(r"\s+", " ", comment)
        for line in stackctl.REDIS_ACL_POLICY:
            documented = line.replace("{bff_hash}", "<sha256 of the password>")
            self.assertIn(documented, comment, "redis.conf and REDIS_ACL_POLICY disagree")

    def test_redis_conf_directives(self):
        code = [l.strip() for l in (ROOT / "deploy" / "redis" / "redis.conf").read_text(encoding="utf-8").splitlines()
                if l.strip() and not l.strip().startswith("#")]
        for directive in ("aclfile /run/secrets/redis_acl", "protected-mode yes", 'save ""', "appendonly no", "maxmemory 64mb", "maxmemory-policy noeviction"):
            self.assertIn(directive, code)
        self.assertFalse([l for l in code if l.startswith(("requirepass", "user ", "masterauth"))])

    def test_the_environment_template_is_all_keys_with_empty_values(self):
        path = COMPOSE_DIR / "stack.env.example"
        keys = []
        for line in path.read_text(encoding="utf-8").splitlines():
            if not line.strip() or line.startswith("#"):
                continue
            self.assertRegex(line, r"^[A-Z0-9_]+=$", "every value must be empty")
            keys.append(line.rstrip("="))
        self.assertEqual(sorted(keys), sorted(guards.ENV_KEYS))
        self.assertEqual(len(keys), len(set(keys)))

    def test_no_file_in_the_compose_folder_has_an_env_style_name(self):
        self.assertEqual([p.name for p in COMPOSE_DIR.iterdir() if p.name.startswith(".env")], [])

    def test_both_init_scripts_keep_the_password_out_of_argv_and_the_log(self):
        init_dir = ROOT / "deploy" / "postgres" / "init"
        expected_scripts = (
            "20-decisya-db.sh",
            "10-keycloak-db.sh",
        )
        present = sorted(p.name for p in init_dir.glob("*.sh"))
        for name in expected_scripts:
            self.assertIn(name, present)
        for name in sorted(expected_scripts):
            text = (init_dir / name).read_text(encoding="utf-8")
            with self.subTest(script=name):
                self.assertIn("\\getenv", text)
                self.assertIn("SET log_statement = 'none';", text)
                self.assertIn("SET log_min_error_statement = 'panic';", text)
                code = [l for l in text.splitlines() if not l.strip().startswith(("#", "--"))]
                self.assertFalse([l for l in code if re.search(r"\b(echo|printf)\b|set -x", l)], "the script must print nothing")

    def test_the_collector_exports_nowhere_and_stays_at_basic_verbosity(self):
        text = (ROOT / "deploy" / "otel-collector" / "config.yaml").read_text(encoding="utf-8")
        block = re.search(r"^exporters:\n((?:[ \t]+.*\n|\n)*)", text, re.MULTILINE).group(1)
        self.assertEqual(re.findall(r"^  (\w[\w/-]*):", block, re.MULTILINE), ["debug"])
        self.assertEqual(set(re.findall(r"verbosity:\s*(\w+)", text)), {"basic"})
        pipelines = re.findall(r"processors:\s*\[([^\]]*)\]", text)
        self.assertEqual(len(pipelines), 3)
        for processors in pipelines:
            self.assertTrue(processors.split(",")[0].strip() == "memory_limiter", "memory_limiter must be the first processor")

    def test_the_image_scan_covers_caddy_and_the_collector(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location("_scan", ROOT / ".github" / "scripts" / "image_scan.py")
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        self.assertEqual(module.ALIASES, ("postgres", "keycloak", "redis", "caddy", "otelcollector"))
        self.assertEqual(set(module.EXCEPTION_IMAGES) - set(module.ALIASES), {"api", "bff", "migrator"})
        refs = module.parse_targets((ROOT / "src" / "Decisya.AppHost" / "ContainerImages.cs").read_text(encoding="utf-8"))
        self.assertEqual(set(refs), set(module.ALIASES))

    def test_the_libc6_exceptions_on_the_request_path_expire_in_30_days(self):
        import datetime
        import json
        data = json.loads((ROOT / ".github" / "image-scan" / "exceptions.json").read_text(encoding="utf-8"))
        by_image = {e["image"]: e for e in data["exceptions"] if e["id"] == "CVE-2016-20013"}
        for image in ("api", "bff", "migrator"):
            self.assertEqual(by_image[image]["expires"], "2027-01-18")
            self.assertEqual(by_image[image]["issue"], "#405")
        caps = {"#427": "2027-01-26"}
        pinned = {"postgres": set(), "redis": set(), "keycloak": set()}
        for entry in data["exceptions"]:
            self.assertFalse(entry["image"] == "postgres" and entry["issue"] == "#265",
                             "#325 F-2: the new postgres pin clears zlib, so no postgres entry carries #265")
            if entry["image"] in ("postgres", "redis"):
                self.assertIn(entry["issue"], caps, "every postgres and redis entry belongs to #427")
                self.assertLessEqual(entry["expires"], caps[entry["issue"]])
                pinned[entry["image"]].add((entry["id"], entry["package"]))
                span = (datetime.date.fromisoformat(entry["expires"]) - datetime.date.fromisoformat(entry["added"])).days
                self.assertLessEqual(span, 30, "ADR-0015 item 3 allows at most 30 days")
                self.assertNotIn("dev-only", entry["justification"], "the justification must describe the deployed context")
            if entry["image"] == "caddy":
                self.assertEqual(entry["issue"], "#408", "every caddy entry belongs to #408 (G3 M-2, route R-1)")
                self.assertLessEqual(entry["expires"], "2027-01-18")
            if entry["image"] == "keycloak":
                self.assertEqual(entry["issue"], "#411", "every keycloak entry belongs to #411 (G3 re-check 2026-12-22 (2))")
                self.assertLessEqual(entry["expires"], "2027-01-14")
                pinned["keycloak"].add((entry["id"], entry["package"]))
                self.assertNotIn("dev-only", entry["justification"], "the justification must describe the deployed context")
        self.assertEqual(pinned["postgres"], {("CVE-2026-155441", "krb5-libs")}, "#427 D-1: postgres carries only the krb5-libs CVE-2026-155441 entry on the interim pin; its busybox rows have no entry (D-3 (ii))")
        self.assertEqual(pinned["redis"], {("CVE-2026-140044", p) for p in ("busybox", "busybox-binsh", "ssl_client")},
                         "#427 D-3 (i): redis carries exactly the three busybox CVE-2026-140044 entries, renewed in place")
        self.assertEqual(pinned["keycloak"], {("CVE-2026-91403", "java-21-openjdk-headless")},
                         "#411: keycloak carries only E-1; the sqlite, glibc, NSS and guava rows have no entry")
        import datetime
        for entry in data["exceptions"]:
            if entry["image"] in ("api", "bff", "caddy", "keycloak"):
                days = (datetime.date.fromisoformat(entry["expires"]) - datetime.date.fromisoformat(entry["added"])).days
                self.assertLessEqual(days, 30, "%s %s: S-120-07 allows at most 30 days" % (entry["image"], entry["id"]))


class RetiredItem4Tests(unittest.TestCase):
    """ADR-0015 item 4 is retired (issue #225, ADR-0021 E1): the deploy guard that refused on its entries is
    gone. Every test uses a fixture clone and a recording fake runner, never the live exceptions.json."""

    GO_SHAPED_ID = "CVE-2026-99001"

    def test_stackctl_has_no_item_4_guard_and_no_override(self):
        self.assertFalse(hasattr(stackctl, "vendor_binary_problems"))
        parser = stackctl.build_parser()
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            parser.parse_args(["up", "--stack", "x", "--allow-vendor-binary"])

    def test_a_go_shaped_caddy_entry_no_longer_makes_up_or_check_refuse(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            repo = make_scan_repo(parent, [vendor_entry(self.GO_SHAPED_ID), vendor_entry(self.GO_SHAPED_ID, "golang.org/x/net")])
            write_fresh_result(stack, repo)  # written after the clone is final: it is bound to exceptions.json's hash
            factory, runners, _ = recording()
            with clean_environment(), \
                    mock.patch.object(stackctl, "static_problems", return_value=["sentinel static problem"]), \
                    mock.patch.object(stackctl, "docker_problems", return_value=[]):
                code, output = run(["up", "--stack", str(stack), "--repo", str(repo)], runner_factory=factory)
            self.assertEqual(code, 1)
            self.assertIn("sentinel static problem", output, "up must reach its next step")
            self.assertNotIn("no vendor fix released", output)
            self.assertNotIn("item-4", output)
            self.assertEqual(len(runners), 1, "up built its one Runner")
            with clean_environment():
                code, output = run(["check", "--stack", str(stack), "--static-only", "--repo", str(repo)])
            self.assertNotIn("no vendor fix released", output)
            self.assertNotIn("item-4", output)
            self.assertNotIn("vendor-binary", output)

    def test_valid_through_is_the_earliest_expires(self):
        from datetime import date as _date
        entries = [
            {"image": "caddy", "package": "p", "id": "CVE-2026-99001", "expires_date": _date(2026, 11, 12)},
            {"image": "caddy", "package": "p", "id": "CVE-2026-99002", "expires_date": _date(2026, 11, 5)},
        ]
        used = {("caddy", "p", "CVE-2026-99001"), ("caddy", "p", "CVE-2026-99002")}
        self.assertEqual(stackctl._valid_through(object(), {"image": "caddy", "package": "p"}, entries, used), "2026-11-05")
        self.assertIsNone(stackctl._valid_through(object(), {"image": "caddy", "package": "other"}, entries, used))


def clock(now=NOW):
    """The freshness gate's one clock (stackctl._utc_now), fixed."""
    return mock.patch.object(stackctl, "_utc_now", return_value=now)


def recording():
    """A runner factory that records every Runner it builds, and a counter of every call they received."""
    runners = []

    def factory(stack):
        runner = FakeRunner()
        runners.append(runner)
        return runner

    def total():
        return sum(len(r.calls) + len(r.runs) + len(r.generated) for r in runners)

    return factory, runners, total


class FreshnessGateTests(unittest.TestCase):
    """The deploy freshness gate (ADR-0022 item 4, issue #222, G3 M-3, M222-3, S-2). Every refusal happens
    before a Runner is built, so it makes zero Runner calls. `keyring reset` is not gated (M222-4)."""

    COMMANDS = ("up", "realm rebuild", "keyring prepare")

    @staticmethod
    def argv(command, stack, repo):
        if command == "up":
            return ["up", "--stack", str(stack), "--repo", str(repo)]
        if command == "realm rebuild":
            return ["realm", "rebuild", "--confirm", "--stack", str(stack), "--repo", str(repo)]
        return ["keyring", "prepare", "--stack", str(stack), "--repo", str(repo)]

    def attempt(self, command, stack, repo, now=NOW):
        factory, runners, total = recording()
        with clean_environment(), clock(now):
            code, output = run(self.argv(command, stack, repo), runner_factory=factory)
        self.assertEqual(runners, [], "%s: the gate must refuse before a Runner is even built" % command)
        self.assertEqual(total(), 0, "%s: no Docker or Compose call" % command)
        self.assertIn(code, (1, 2), "%s: %s" % (command, output))
        return output

    def refused_with(self, writer, *fragments, label=""):
        """Each command, in a fresh scratch scene whose result file `writer(path, stack, repo)` prepares."""
        for command in self.COMMANDS:
            with self.subTest(command=command, case=label), scratch_dir() as parent:
                stack = make_stack(parent)
                repo = make_scan_repo(parent)
                writer(stackctl.scan_result_path(stack), stack, repo)
                output = self.attempt(command, stack, repo)
                self.assertIn("scan result", output)
                for fragment in fragments:
                    self.assertIn(fragment, output)

    def refused_by_record(self, mutate, *fragments, age=timedelta(minutes=1), label=""):
        self.refused_with(lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW, age=age, mutate=mutate), *fragments, label=label)

    def test_no_result_refuses(self):
        self.refused_with(lambda path, stack, repo: None, "there is no scan result", label="no file")

    def test_an_unreadable_result_refuses(self):
        def oversize(path, stack, repo):
            path.write_bytes(b" " * (guards.SCAN_RESULT_MAX_BYTES + 1))

        def link(path, stack, repo):
            target = path.with_name("elsewhere.json")
            write_fresh_result(stack, repo, now=NOW)
            os.replace(path, target)
            os.symlink(target, path)

        def group_writable(path, stack, repo):
            write_fresh_result(stack, repo, now=NOW)
            os.chmod(path, 0o664)

        def directory(path, stack, repo):
            path.mkdir()

        cases = [
            ("not JSON", lambda path, stack, repo: path.write_text("{not json", encoding="utf-8"), "is not JSON"),
            ("a list", lambda path, stack, repo: path.write_text("[]", encoding="utf-8"), "not a JSON object"),
            ("a string", lambda path, stack, repo: path.write_text('"green"', encoding="utf-8"), "not a JSON object"),
            ("oversize", oversize, "larger than"),
            ("a directory", directory, "not a regular file"),
            ("wrong schema", lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(schema=2)), "unknown schema"),
            ("schema true", lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(schema=True)), "unknown schema"),
            ("unknown key", lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(first_seen="2026-01-01")), "wrong keys"),
            ("missing key", lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.pop("verdict")), "wrong keys"),
        ]
        if POSIX:
            cases += [("a link", link, "link or not a regular file"), ("group-writable", group_writable, "writable by group or others")]
        for label, writer, fragment in cases:
            self.refused_with(writer, fragment, label=label)

    @unittest.skipUnless(POSIX, "file ownership is checked on POSIX only")
    def test_a_result_owned_by_another_account_refuses(self):
        """G3 S-2, G6-222 L-1: a result file another account owns is never trusted."""
        with mock.patch.object(stackctl.os, "geteuid", return_value=os.geteuid() + 1):
            self.refused_with(lambda path, stack, repo: write_fresh_result(stack, repo, now=NOW),
                              "owned by another account", label="other owner")

    def test_a_result_older_than_24_hours_refuses(self):
        with scratch_dir() as parent, clock():
            stack, repo = make_stack(parent), make_scan_repo(parent)
            write_fresh_result(stack, repo, now=NOW, age=timedelta(hours=24))
            self.assertEqual(stackctl.freshness_problems(stack, repo), [], "exactly 24 hours old still passes")
            write_fresh_result(stack, repo, now=NOW, age=timedelta(hours=24, seconds=1))
            self.assertTrue(has(stackctl.freshness_problems(stack, repo), "older than 24 hours"))
        self.refused_by_record(None, "older than 24 hours", age=timedelta(hours=24, seconds=1))

    def test_a_result_in_the_future_refuses(self):
        self.refused_by_record(None, "in the future", age=timedelta(seconds=-1))

    def test_a_scan_time_before_db_built_refuses(self):
        # Scanned at 11:59:00, the database "built" at 11:59:30, and it is 12:00:00 now.
        self.refused_by_record(lambda r: r.update(db_built="2026-10-30T11:59:30Z"), "before the database build time")

    def test_a_host_clock_before_db_built_refuses(self):
        self.refused_by_record(lambda r: r.update(db_built="2026-10-30T13:00:00Z"), "host clock is before the database build time")

    def test_an_unparsable_time_refuses(self):
        self.refused_by_record(lambda r: r.update(scanned_at="30 Oct 2026"), "scanned_at is not", label="scanned_at")
        self.refused_by_record(lambda r: r.update(db_built="yesterday"), "db_built is not", label="db_built")

    def test_an_untrusted_scan_refuses(self):
        self.refused_by_record(lambda r: r.update(untrusted=["keycloak: scanner exit 1"]), "cannot be trusted", "keycloak: scanner exit 1")

    def test_a_red_result_refuses(self):
        self.refused_by_record(lambda r: r.update(verdict="red"), "verdict is not green")

    def test_a_different_pinned_set_refuses(self):
        def changed(r):
            ref = r["refs"]["postgres"]
            r["refs"]["postgres"] = ref[:-1] + ("0" if ref[-1] != "0" else "1")

        self.refused_by_record(changed, "scanned reference of postgres differs", label="changed")
        self.refused_by_record(lambda r: r["refs"].update(extra="docker.io/library/extra:1@sha256:" + "0" * 64), "does not run: extra", label="extra")
        for name in ("api", "bff", "migrator", "caddy"):
            self.refused_by_record(lambda r, n=name: r["refs"].pop(n), "did not cover %s" % name, label="missing " + name)

    def test_a_different_scanner_refuses(self):
        self.refused_by_record(lambda r: r.update(scanner=r["scanner"][:-1] + ("0" if r["scanner"][-1] != "0" else "1")), "another scanner")

    def test_a_different_exceptions_hash_refuses(self):
        self.refused_by_record(lambda r: r.update(exceptions_sha256="0" * 64), "exceptions.json changed since the scan")

    def test_a_different_image_scan_hash_refuses(self):
        self.refused_by_record(lambda r: r.update(image_scan_sha256="0" * 64), "image_scan.py changed since the scan")

    def test_an_exception_expired_since_the_scan_refuses(self):
        entry = {"image": "caddy", "package": "stdlib", "type": "go-module", "id": "CVE-2026-99001"}
        self.refused_by_record(lambda r: r.update(excepted=[{**entry, "valid_through": "2026-10-29"}]), "expired since", label="yesterday")
        with scratch_dir() as parent, clock():
            stack, repo = make_stack(parent), make_scan_repo(parent)
            write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(excepted=[{**entry, "valid_through": "2026-10-30"}]))
            self.assertEqual(stackctl.freshness_problems(stack, repo), [], "an exception valid through today still holds")
            write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(excepted=[{**entry, "valid_through": "soon"}]))
            self.assertTrue(has(stackctl.freshness_problems(stack, repo), "valid_through"))

    def test_a_non_excepted_finding_refuses_whatever_its_age(self):
        finding = {"image": "keycloak", "package": "guava", "type": "java-archive", "id": "CVE-2026-99002", "severity": "High", "fix": "unknown"}
        for age in (timedelta(minutes=1), timedelta(hours=23)):
            self.refused_by_record(lambda r: r.update(findings=[finding]), "keycloak guava CVE-2026-99002 High", age=age, label="age %s" % age)
        # A first-seen date or a deadline in the record changes nothing: it is not a key of the schema.
        self.refused_by_record(lambda r: r.update(findings=[finding], first_seen="2026-10-01", deadline="2099-01-01"), "wrong keys", label="age fields")
        source = inspect.getsource(guards.scan_result_problems)
        for word in ("first_seen", "deadline", "grace"):
            self.assertNotIn(word, source)

    def test_a_stale_assembly_refuses_even_with_a_fresh_green_result(self):
        """G3 M222-3: realm rebuild and keyring prepare run no static_problems, so the gate also compares the
        assembled files with the clone."""
        pinned = guards.load_scan_refs(ROOT)["keycloak"]
        for command in ("realm rebuild", "keyring prepare"):
            with self.subTest(command=command), scratch_dir() as parent:
                stack = make_stack(parent)
                with clock():
                    write_fresh_result(stack, ROOT, now=NOW)
                    self.assertEqual(stackctl.freshness_problems(stack, ROOT), [], "the scan result itself is fresh and green")
                generated = stack / stackctl.GENERATED_NAME
                text = generated.read_text(encoding="utf-8")
                self.assertIn(pinned, text)
                write_force(generated, text.replace(pinned, pinned[:-64] + "0" * 64).encode("utf-8"))
                output = self.attempt(command, stack, ROOT)
                self.assertIn("stack.generated.yaml", output)
                self.assertNotIn("scan result", output)

    def test_check_reports_the_same_problem(self):
        class NoDocker(FakeRunner):
            def config_json(self):
                raise stackctl.StackError("no Docker in this test")

        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            for flags in (["--static-only"], []):
                with self.subTest(flags=flags), clean_environment(), clock():
                    code, output = run(["check", "--stack", str(stack), "--repo", str(repo)] + flags, runner_factory=lambda s: NoDocker())
                    self.assertEqual(code, 1, output)
                    self.assertIn("there is no scan result", output)
            write_fresh_result(stack, repo, now=NOW, mutate=lambda r: r.update(untrusted=["redis: scanner exit 1"]))
            with clean_environment(), clock():
                code, output = run(["check", "--stack", str(stack), "--repo", str(repo), "--static-only"])
            self.assertIn("redis: scanner exit 1", output)

    def test_no_override_flag_or_environment_variable(self):
        parser = stackctl.build_parser()
        for base in (["up"], ["check"], ["keyring", "prepare"], ["realm", "rebuild"]):
            for flag in ("--force", "--skip-scan", "--allow-stale", "--max-age"):
                with self.subTest(command=base, flag=flag), self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
                    parser.parse_args(base + ["--stack", "x", flag])
        for function in (stackctl.freshness_problems, stackctl._read_scan_result, stackctl.scan_result_path, stackctl.deploy_gate_problems,
                         stackctl.scan_bindings, stackctl.deploy_refs, guards.scan_result_problems, guards.parse_utc, guards.deploy_ref_set):
            source = inspect.getsource(function)
            self.assertNotIn("os.environ", source, function.__name__)
            self.assertNotIn("getenv", source, function.__name__)
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            with mock.patch.dict(os.environ, {"DECISYA_SKIP_SCAN": "1", "DECISYA_ALLOW_STALE_SCAN": "1", "CI": "true"}), clock():
                self.assertTrue(stackctl.freshness_problems(stack, repo))

    def test_the_max_age_is_exactly_24_hours(self):
        self.assertEqual(guards.MAX_SCAN_AGE, timedelta(hours=24))

    def test_the_freshness_gate_is_the_first_step_of_up_and_stackctl_has_no_item_4_guard(self):
        self.assertFalse(hasattr(stackctl, "vendor_binary_problems"))
        source = inspect.getsource(stackctl.cmd_up)
        self.assertNotIn("vendor_binary", source)
        self.assertLess(source.index("freshness_problems"), source.index("runner_factory(stack)"))
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            factory, runners, total = recording()
            with clean_environment():  # no result file at all: the gate refuses before any Runner exists
                code, output = run(["up", "--stack", str(stack), "--repo", str(repo)], runner_factory=factory)
            self.assertEqual(code, 1, output)
            self.assertIn("there is no scan result", output)
            self.assertEqual((runners, total()), ([], 0))

    def test_a_fresh_green_result_lets_up_reach_its_next_step(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            write_fresh_result(stack, repo)
            factory, runners, _ = recording()
            with clean_environment(), mock.patch.object(stackctl, "static_problems", return_value=["sentinel static problem"]), \
                    mock.patch.object(stackctl, "docker_problems", return_value=[]):
                code, output = run(["up", "--stack", str(stack), "--repo", str(repo)], runner_factory=factory)
            self.assertEqual(code, 1)
            self.assertIn("sentinel static problem", output)
            self.assertNotIn("scan result", output)
            self.assertEqual(len(runners), 1)

    def test_it_never_raises_and_makes_no_runner_call(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            write_fresh_result(stack, repo)
            for error in (SystemExit(0), RuntimeError("boom"), OSError("denied")):
                with self.subTest(error=type(error).__name__), mock.patch.object(stackctl, "scan_bindings", side_effect=error):
                    problems = stackctl.freshness_problems(stack, repo)
                    self.assertEqual(len(problems), 1)
                    self.assertIn("could not be checked", problems[0])


class ScanCommandTests(unittest.TestCase):
    """`stackctl scan` (ADR-0022 item 4, issue #222, G3 M-3, S-3). The scanner is a fake Grype."""

    def scan(self, stack, repo, runner, now=NOW):
        with clean_environment(), offline_scan_module(), clock(now):
            return run(["scan", "--stack", str(stack), "--repo", str(repo)], runner_factory=lambda s: runner)

    @staticmethod
    def result(stack):
        return json.loads(stackctl.scan_result_path(stack).read_text(encoding="utf-8"))

    def test_the_scan_argv_mounts_no_stack_folder_socket_or_token(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            runner = ScanRunner()
            code, output = self.scan(stack, repo, runner)
            self.assertEqual(code, 0, output)
            scan = guards.load_scan_module(repo)
            allowed_env = {"%s=%s" % (k, v) for k, v in {**scan.SCAN_ENV, **scan.DB_UPDATE_ENV}.items()}
            self.assertEqual(len(runner.runs), 1 + 8, "one database update and one scan per image")
            banned_flags = {"--mount", "--env-file", "--privileged", "--pid", "--ipc", "--volumes-from", "--network", "--net", "--device"}
            for argv in runner.runs:
                self.assertEqual(argv[:3], ["docker", "run", "--rm"])
                self.assertFalse(banned_flags & set(argv), argv)
                self.assertNotIn("host", argv)
                mounts = [argv[i + 1] for i, a in enumerate(argv[:-1]) if a == "-v"]
                self.assertIn(len([m for m in mounts if m.endswith(":/db")]), (1,))
                self.assertEqual([m for m in mounts if not m.endswith((":/db", ":/out"))], [])
                for mount in mounts:
                    host = Path(mount.rsplit(":/", 1)[0]).resolve()
                    for forbidden in (stack.resolve(), repo.resolve()):
                        self.assertNotIn(forbidden, [host, *host.parents], mount)
                # S-3: each -e value is exactly K=V of the scanner's own table; a bare `-e KEY` would forward a host variable.
                values = [argv[i + 1] for i, a in enumerate(argv[:-1]) if a == "-e"]
                self.assertTrue(values)
                for value in values:
                    self.assertIn(value, allowed_env)
                self.assertEqual(argv.count("-e"), len(values))
                joined = " ".join(argv).lower()
                for word in (str(stack).lower(), "docker.sock", "token", "password", "secret"):
                    self.assertNotIn(word, joined)

    def test_scan_dirs_are_fresh_private_and_outside_the_stack_and_the_clone(self):
        seen = {}

        class Watching(ScanRunner):
            def run(self, argv, input_text=None, timeout=600):
                if argv[-2:] == ["db", "update"]:
                    db = Path(next(argv[i + 1] for i, a in enumerate(argv[:-1]) if a == "-v")[:-len(":/db")])
                    seen["root"] = db.parent
                    seen["mode"] = os.stat(db.parent).st_mode & 0o777
                    seen["db_mode"] = os.stat(db).st_mode & 0o777
                return super().run(argv, input_text, timeout)

        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            runner = Watching()
            code, output = self.scan(stack, repo, runner)
            self.assertEqual(code, 0, output)
            if POSIX:
                self.assertEqual(seen["mode"], 0o700, "the parent folder keeps other host users out")
                self.assertEqual(seen["db_mode"], 0o777)
            outs = [m for argv in runner.runs for m in (argv[i + 1] for i, a in enumerate(argv[:-1]) if a == "-v") if m.endswith(":/out")]
            self.assertEqual(len(outs), 8)
            self.assertEqual(len(set(outs)), 8, "a fresh output folder per image")
            self.assertFalse(seen["root"].exists(), "the scan folder is removed afterwards")
            for forbidden in (stack.resolve(), repo.resolve()):
                self.assertNotIn(forbidden, [seen["root"], *seen["root"].parents])
            # A TMPDIR inside the stack folder or the clone is refused before anything runs.
            for label, inside, fragment in (("stack", stack / "config", "inside the stack folder"), ("clone", repo / ".github", "inside the clone")):
                with self.subTest(tmpdir=label), mock.patch.object(tempfile, "tempdir", str(inside)):
                    refused = ScanRunner()
                    code, output = self.scan(stack, repo, refused)
                    self.assertEqual(code, 2, output)
                    self.assertIn(fragment, output)
                    self.assertEqual(refused.runs, [])
                    self.assertEqual(list(inside.glob("decisya-scan-*")), [], "the refused folder is removed")

    def test_scan_makes_no_compose_call(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            runner = ScanRunner()
            code, _ = self.scan(stack, repo, runner)
            self.assertEqual(code, 0)
            self.assertEqual(runner.calls, [])
            self.assertTrue(all(argv[1] == "run" for argv in runner.runs))

    def test_the_result_binds_time_scanner_db_built_and_both_hashes(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            code, output = self.scan(stack, repo, ScanRunner())
            self.assertEqual(code, 0, output)
            record = self.result(stack)
            bindings = stackctl.scan_bindings(stack, repo)
            self.assertEqual(record["schema"], 1)
            self.assertEqual(record["scanned_at"], "2026-10-30T12:00:00Z")
            self.assertEqual(record["db_built"], "2026-10-30T01:00:00Z")
            self.assertEqual(record["scanner"], bindings["scanner"])
            self.assertEqual(record["exceptions_sha256"], stackctl.sha256_file(repo / ".github" / "image-scan" / "exceptions.json"))
            self.assertEqual(record["image_scan_sha256"], stackctl.sha256_file(repo / ".github" / "scripts" / "image_scan.py"))
            self.assertEqual(record["refs"], bindings["refs"])
            self.assertEqual((record["untrusted"], record["findings"], record["excepted"], record["verdict"]), ([], [], [], "green"))
            self.assertEqual(set(record), set(guards.SCAN_RESULT_KEYS))
            with clock():
                self.assertEqual(stackctl.freshness_problems(stack, repo), [], "a scan result the gate accepts")
            with clock(NOW + timedelta(hours=24, seconds=1)):
                self.assertTrue(stackctl.freshness_problems(stack, repo))

    def test_the_scan_covers_exactly_the_assembled_set_with_api_bff_migrator(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            runner = ScanRunner()
            self.scan(stack, repo, runner)
            scanned = [a[len("registry:"):] for argv in runner.runs for a in argv if a.startswith("registry:")]
            third_party = guards.load_scan_refs(repo)
            expected = [third_party[a] for a in guards.THIRD_PARTY_ALIAS.values()] + [FIXTURE_VALUES[k] for k in guards.IMAGE_KEYS]
            self.assertEqual(sorted(scanned), sorted(expected))
            self.assertEqual(set(self.result(stack)["refs"]), set(guards.SCAN_REF_NAMES))
            self.assertEqual(self.result(stack)["refs"]["bff"], FIXTURE_VALUES["DECISYA_BFF_IMAGE"])

    def test_api_bff_and_migrator_are_evaluated_strictly(self):
        fixed = grype_match("libx", "apk", "CVE-2026-99010", "High", fix_state="fixed", fix_versions=["1.0.1"])
        entry = lambda image: {  # noqa: E731 - an item-3-shaped entry: an apk finding with a fix, 20 days
            "id": "CVE-2026-99010", "image": image, "package": "libx", "issue": "#222", "added": "2026-10-20", "expires": "2026-11-09",
            "justification": "Fixture: a fixed apk finding while no rebuilt image exists."}
        with scratch_dir() as parent:
            stack = make_stack(parent)
            third = guards.load_scan_refs(make_scan_repo(parent / "probe"))["postgres"]
            # The same entry keeps the finding excepted in a third-party image (tag unchanged: item 3) ...
            repo = make_scan_repo(parent / "third", [entry("postgres")])
            code, output = self.scan(stack, repo, ScanRunner({third: [fixed]}))
            self.assertEqual((code, self.result(stack)["verdict"]), (0, "green"), output)
            self.assertEqual([e["id"] for e in self.result(stack)["excepted"]], ["CVE-2026-99010"])
            # ... but not in a release image: no item 3 and no item 4 for api, bff or migrator.
            repo = make_scan_repo(parent / "release", [entry("bff")])
            code, output = self.scan(stack, repo, ScanRunner({FIXTURE_VALUES["DECISYA_BFF_IMAGE"]: [fixed]}))
            self.assertEqual(code, 1, output)
            record = self.result(stack)
            self.assertEqual([(f["image"], f["package"], f["id"], f["type"]) for f in record["findings"]], [("bff", "libx", "CVE-2026-99010", "apk")])
            self.assertEqual((record["excepted"], record["verdict"]), ([], "red"))
            with clock():
                self.assertTrue(has(stackctl.freshness_problems(stack, repo), "bff libx CVE-2026-99010"))

    def test_the_own_build_caddy_is_strict_at_the_deploy_gate(self):
        # ADR-0021 item 7, #225 G3 M225-2: offline_scan_module resolves every tag as unchanged, so item 3 would
        # keep a fixed deb finding with a 20-day entry. For the self-built caddy image it must not.
        fixed = grype_match("libx", "deb", "CVE-2026-99020", "High", fix_state="fixed", fix_versions=["1.0.1"])
        entry = lambda image: {  # noqa: E731 - an item-3-shaped entry: an OS package finding with a fix, 20 days
            "id": "CVE-2026-99020", "image": image, "package": "libx", "issue": "#225", "added": "2026-10-20", "expires": "2026-11-09",
            "justification": "Fixture: a fixed deb finding while no rebuilt image exists. Exception approved by Marco 2026-10-20."}
        with scratch_dir() as parent:
            stack = make_stack(parent)
            refs = guards.load_scan_refs(make_scan_repo(parent / "probe"))
            repo = make_scan_repo(parent / "own", [entry("caddy")])
            code, output = self.scan(stack, repo, ScanRunner({refs["caddy"]: [fixed]}))
            self.assertEqual(code, 1, output)
            record = self.result(stack)
            self.assertEqual([(f["image"], f["package"], f["id"], f["type"]) for f in record["findings"]], [("caddy", "libx", "CVE-2026-99020", "deb")])
            self.assertEqual((record["excepted"], record["untrusted"], record["verdict"]), ([], [], "red"))
            # The same entry keeps the finding excepted in a third-party image (tag unchanged: item 3).
            repo = make_scan_repo(parent / "third", [entry("postgres")])
            code, output = self.scan(stack, repo, ScanRunner({refs["postgres"]: [fixed]}))
            self.assertEqual((code, self.result(stack)["verdict"]), (0, "green"), output)
            self.assertEqual([e["id"] for e in self.result(stack)["excepted"]], ["CVE-2026-99020"])

    def test_a_fixed_caddy_finding_stays_red_without_any_entry(self):
        fixed = grype_match("libx", "deb", "CVE-2026-99021", "High", fix_state="fixed", fix_versions=["1.0.1"])
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            refs = guards.load_scan_refs(repo)
            code, output = self.scan(stack, repo, ScanRunner({refs["caddy"]: [fixed]}))
            self.assertEqual(code, 1, output)
            self.assertEqual([f["id"] for f in self.result(stack)["findings"]], ["CVE-2026-99021"])
            self.assertEqual(self.result(stack)["untrusted"], [], "the fake scanner emits the Caddy and stdlib components")

    def test_the_result_is_written_atomically_0600_beside_the_stack(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            self.scan(stack, repo, ScanRunner())
            path = stackctl.scan_result_path(stack)
            self.assertEqual(path, stack.parent / "stack.image-scan.json")
            self.assertTrue(path.is_file())
            if POSIX:
                self.assertEqual(path.stat().st_mode & 0o777, 0o600)
            self.assertEqual([p.name for p in stack.parent.iterdir() if p.name.startswith(".tmp-")], [], "no temporary file is left")
            self.assertEqual(stackctl.layout_problems(stack), [], "the result is outside the stack folder")
            self.assertNotIn(path.name, [p.name for p in stack.iterdir()])

    def test_a_failed_db_update_or_untrusted_scan_writes_a_red_result(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            third = guards.load_scan_refs(repo)
            runner = ScanRunner(fail_db=True)
            code, output = self.scan(stack, repo, runner)
            self.assertEqual(code, 1, output)
            self.assertEqual(len(runner.runs), 1, "no image is scanned after a failed update")
            record = self.result(stack)
            self.assertEqual(record["verdict"], "red")
            self.assertTrue(has(record["untrusted"], "db update failed"))
            code, output = self.scan(stack, repo, ScanRunner(fail_refs=[third["redis"]]))
            self.assertEqual(code, 1, output)
            record = self.result(stack)
            self.assertEqual(record["verdict"], "red")
            self.assertTrue(has(record["untrusted"], "redis: scanner exit 1"))
            with clock():
                self.assertTrue(has(stackctl.freshness_problems(stack, repo), "cannot be trusted"))
            # Two database builds in one run: every name is untrusted.
            code, output = self.scan(stack, repo, ScanRunner(built_for={third["redis"]: "2026-10-30T02:00:00Z"}))
            self.assertEqual(code, 1, output)
            record = self.result(stack)
            self.assertEqual(len(record["untrusted"]), 1 + 8)
            self.assertTrue(has(record["untrusted"], "different database build times"))

    def test_a_finding_is_recorded_and_an_excepted_one_carries_valid_through(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            repo = make_scan_repo(parent, [{
                "id": "CVE-2026-99011", "image": "redis", "package": "libexcepted", "issue": "#222", "added": "2026-10-20",
                "expires": "2026-11-09", "justification": "Fixture: a finding with no fix, excepted for this test."}])
            refs = guards.load_scan_refs(repo)
            runner = ScanRunner({refs["redis"]: [grype_match("libexcepted", "apk", "CVE-2026-99011"), grype_match("libopen", "apk", "CVE-2026-99012", "Critical")]})
            code, output = self.scan(stack, repo, runner)
            self.assertEqual(code, 1, output)
            record = self.result(stack)
            self.assertEqual([(f["image"], f["package"], f["id"], f["severity"]) for f in record["findings"]], [("redis", "libopen", "CVE-2026-99012", "Critical")])
            self.assertEqual(record["excepted"], [{"image": "redis", "package": "libexcepted", "type": "apk", "id": "CVE-2026-99011", "valid_through": "2026-11-09"}])
            self.assertIn("FINDING: redis libopen CVE-2026-99012 Critical", output)

    def test_invalid_exceptions_stop_the_scan_and_write_no_result(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            repo = make_scan_repo(parent, exceptions_text='{"exceptions": [{"id": "nope"}]}')
            runner = ScanRunner()
            code, output = self.scan(stack, repo, runner)
            self.assertEqual(code, 2, output)
            self.assertEqual(runner.runs, [])
            self.assertFalse(stackctl.scan_result_path(stack).exists())

    def test_scan_is_not_behind_the_gate(self):
        with scratch_dir() as parent:
            stack, repo = make_stack(parent), make_scan_repo(parent)
            self.assertFalse(stackctl.scan_result_path(stack).exists())
            code, output = self.scan(stack, repo, ScanRunner())
            self.assertEqual(code, 0, output)


class CanaryTests(unittest.TestCase):
    """No secret value, and no value derived from one, is ever printed by any command."""

    @staticmethod
    def sensitive(stack: Path) -> set:
        found = set()
        for text in read_secrets(stack).values():
            if len(text) >= 16:
                found.add(text)
            match = re.search(r"[Pp]assword=([A-Za-z0-9]+)$", text)
            if match:
                found.add(match.group(1))
            found.update(re.findall(r"#([0-9a-f]{64})", text))
            for line in text.split("\n"):
                if len(line) >= 16:
                    found.add(line)
        return found

    def test_no_command_prints_a_secret_value(self):
        canary = "CANARY-NOT-A-REAL-SECRET-0123456789abcdef"
        output = []
        sensitive = set()
        with scratch_dir() as parent, clean_environment():
            stack = parent / "stack"
            code, text = run(["assemble", "--stack", str(stack), "--published", str(GENERATED), "--repo", str(ROOT)])
            output.append(text)
            # The certificate generator needs the BFF image from the environment file; Docker is faked.
            (stack / "images.txt").write_text(images_txt(FIXTURE_VALUES), encoding="utf-8")
            (stack / ".env").write_text(env_text(FIXTURE_VALUES), encoding="utf-8")
            for argv, factory in (
                (["secrets", "init", "--stack", str(stack)], lambda s: FakeRunner()),
                (["secrets", "init", "--stack", str(stack)], lambda s: FakeRunner()),  # refused
                (["check", "--stack", str(stack), "--static-only", "--repo", str(ROOT)], None),
            ):
                code, text = run(argv, runner_factory=factory)
                output.append(text)
                if argv[0] == "secrets" and "init" in argv and (stack / "secrets").is_dir():
                    sensitive |= self.sensitive(stack)
            for argv, factory in (
                (["secrets", "rotate", "tenancy_db", "--stack", str(stack)], None),
                (["secrets", "rotate", "redis", "--stack", str(stack)], None),
                (["secrets", "rotate", "user_id_hash_key", "--stack", str(stack)], None),
                (["secrets", "rotate", "keycloak_db", "--files-only", "--stack", str(stack)], None),
                (["secrets", "rotate", "keycloak_db", "--apply-db", "--stack", str(stack)], lambda s: FakeRunner()),
                (["secrets", "rotate", "migrator_db", "--apply-db", "--stack", str(stack)], lambda s: FakeRunner(returncode=1)),
                (["secrets", "rotate", "migrator_db", "--stack", str(stack)], None),  # refused: no flag
                (["secrets", "rotate", "dataprotection_cert", "--stack", str(stack)], lambda s: FakeRunner()),
                (["secrets", "rotate", "dataprotection_cert", "--stack", str(stack)], lambda s: FakeRunner()),  # refused: previous pair not empty
                (["secrets", "add", "dataprotection_cert", "--stack", str(stack)], lambda s: FakeRunner()),  # refused: files exist
                (["secrets", "retire", "dataprotection_previous", "--stack", str(stack)], None),
                (["secrets", "retire", "keycloak_bootstrap", "--stack", str(stack)], None),
                (["check", "--stack", str(stack), "--static-only", "--repo", str(ROOT)], None),
            ):
                before = self.sensitive(stack)
                code, text = run(argv, runner_factory=factory)
                output.append(text)
                sensitive |= before | self.sensitive(stack)
            # A malformed file whose content is a canary: the problem names the file, never the content.
            write_force(stack / "secrets" / "Bff__Oidc__ClientSecret", canary.encode())
            write_force(stack / "secrets" / "keycloak_db_password", (canary + "\n").encode())
            code, text = run(["check", "--stack", str(stack), "--static-only", "--repo", str(ROOT)])
            self.assertEqual(code, 1)
            output.append(text)
            sensitive.add(canary)
            # And through a real process, as an operator runs it.
            proc = subprocess.run([sys.executable, str(COMPOSE_DIR / "stackctl.py"), "check", "--stack", str(stack), "--static-only", "--repo", str(ROOT)],
                                  capture_output=True, text=True, encoding="utf-8", errors="replace")
            output.append(proc.stdout + proc.stderr)
        joined = "\n".join(output)
        self.assertGreater(len(sensitive), 10, "the canary must have real values to look for")
        for value in sensitive:
            self.assertNotIn(value, joined, "a secret value reached the output")

    def test_problem_messages_name_files_never_values(self):
        with scratch_dir() as parent:
            stack = make_stack(parent)
            write_force(stack / "secrets" / "Bff__Oidc__ClientSecret", b"CANARY-VALUE-xyz")
            problems = stackctl.secret_problems(stack / "secrets")
            self.assertTrue(problems)
            self.assertNotIn("CANARY-VALUE-xyz", "\n".join(problems))


if __name__ == "__main__":
    unittest.main()
