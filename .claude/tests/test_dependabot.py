"""Dependabot PRs skip commitlint, and only Dependabot's own (#113; G4-113-01 to 03).

ci.yml: both commitlint steps in build-test carry the same exemption, compared as a whole expression
(a `||` or a misplaced `!` would skip the verdict for human PRs, and commitlint's continue-on-error
would then fail open). dependabot.yml: the three ignore rules sit in their own entries only.
No test can prove Dependabot honours an ignore; docs/runbooks/main-ruleset.md has the manual check.
Stdlib only, like the other tests here.
"""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CI = ROOT / ".github" / "workflows" / "ci.yml"
DEPENDABOT = ROOT / ".github" / "dependabot.yml"

STEPS = ("Commit messages (Conventional Commits)", "Commit messages verdict and mirror drift check")
EXEMPTION = ("github.event_name == 'pull_request' && !( "
             "github.event.pull_request.user.login == 'dependabot[bot]' && "
             "github.actor == 'dependabot[bot]' && "
             "startsWith(github.head_ref, 'dependabot/'))")


def job_block(text: str, job: str) -> list[str]:
    """The lines of one top-level job under `jobs:` (two-space indent)."""
    lines = text.splitlines()
    start = next((i for i, ln in enumerate(lines) if ln == f"  {job}:"), None)
    assert start is not None, f"job {job} not found in ci.yml"
    end = next((i for i in range(start + 1, len(lines)) if re.match(r"^  \S", lines[i])), len(lines))
    return lines[start:end]


def step_block(job: list[str], name: str) -> list[str]:
    start = next((i for i, ln in enumerate(job) if re.match(rf"^      - name: {re.escape(name)}\s*$", ln)), None)
    assert start is not None, f"step {name!r} not found in build-test"
    end = next((i for i in range(start + 1, len(job)) if re.match(r"^      - ", job[i])), len(job))
    return job[start:end]


def step_if(step: list[str]) -> str:
    """The step's `if:` value, plain or folded (`>-`), whitespace-normalised; fails if absent or repeated."""
    idx = [i for i, ln in enumerate(step) if re.match(r"^        if:", ln)]
    assert len(idx) == 1, f"expected one if: in step, found {len(idx)}"
    first = step[idx[0]].split("if:", 1)[1].strip()
    if first not in (">-", ">", "|", "|-"):
        return " ".join(first.split())
    parts = []
    for ln in step[idx[0] + 1:]:
        if not ln.startswith("          "):  # deeper than the step keys
            break
        parts.append(ln.strip())
    return " ".join(" ".join(parts).split())


def entries(text: str) -> dict[tuple[str, str], str]:
    """(ecosystem, directory) -> the entry's text. Fails closed if the layout cannot be read."""
    chunks = re.split(r"(?m)^  - package-ecosystem:", text)[1:]
    assert chunks, "no '  - package-ecosystem:' entries found in dependabot.yml"
    found = {}
    for chunk in chunks:
        eco = chunk.splitlines()[0].strip()
        m = re.search(r"(?m)^    directory:\s*(\S+)\s*$", chunk)
        assert m, f"entry {eco} has no directory"
        # A trailing comment belongs to the next entry; keep only the entry's own indented lines.
        own = [ln for ln in chunk.splitlines()[1:] if ln.startswith("    ") or not ln.strip()]
        found[(eco, m.group(1))] = "\n".join(own)
    return found


def ignore_rules(entry: str) -> list[tuple[str, tuple[str, ...]]]:
    """(dependency-name, update-types) for each rule under `ignore:`; `allow:` rules are not ignores (#188)."""
    block = re.search(r"(?m)^    ignore:[ ]*\n((?:(?!    \S).*\n?)*)", entry)
    rules = []
    for m in re.finditer(r'(?m)^      - dependency-name:\s*"?([^"\s]+)"?\s*$((?:\n        \S.*)*)', block.group(1) if block else ""):
        types = re.search(r"update-types:\s*\[([^\]]*)\]", m.group(2))
        rules.append((m.group(1), tuple(t.strip().strip("'\"") for t in types.group(1).split(",")) if types else ()))
    return rules


class CommitlintExemptionTests(unittest.TestCase):
    def setUp(self):
        self.job = job_block(CI.read_text(encoding="utf-8"), "build-test")

    def test_both_steps_carry_exactly_the_exemption(self):
        for name in STEPS:
            with self.subTest(step=name):
                self.assertEqual(step_if(step_block(self.job, name)), EXEMPTION)

    def test_only_commitlint_continues_on_error(self):
        lint, verdict = (step_block(self.job, n) for n in STEPS)
        self.assertTrue(any(re.match(r"^        continue-on-error:\s*true\b", ln) for ln in lint))
        self.assertFalse(any("continue-on-error" in ln for ln in verdict), "the verdict step must fail the job")

    def test_build_test_has_only_the_push_skip(self):
        """#363 D2 (G3 M-3): the only job-level if is the exact push skip, true on every pull request."""
        self.assertEqual([ln for ln in self.job if re.match(r"^    if\b", ln)], ["    if: github.event_name != 'push'"],
                         "the required check must always report on a pull request")


class DependabotLabelTests(unittest.TestCase):
    """G-002 point 5 (#281, G3 M-4): Dependabot adds no labels of its own. The setting is per entry, with no
    top-level default, so one missed entry would keep adding labels and recreate deleted ones."""

    def test_every_entry_adds_no_labels(self):
        found = entries(DEPENDABOT.read_text(encoding="utf-8"))
        self.assertEqual(len(found), 12, "a new entry needs labels: [] too; update this count with it")
        for key, text in found.items():
            with self.subTest(entry=key):
                self.assertEqual(re.findall(r"(?m)^    labels:.*$", text), ["    labels: []"])


class DependabotIgnoreTests(unittest.TestCase):
    EXPECTED = {
        ("npm", "/src/Decisya.Web"): [("typescript", ("version-update:semver-major",)),
                                      ("eslint", ("version-update:semver-major",))],
        # G4-113-01: Dependabot names it without the quay.io registry; no update-types (all bumps).
        # #188 (ADR-0021): our own Caddy image is pinned by hand from a verified publish run, never by Dependabot.
        # #247: the collector, like Keycloak, changes with ContainerImages.cs in one PR (ContainerImageParityTests).
        ("docker", "/.devcontainer/engine"): [("keycloak/keycloak", ()), ("mpcs2013/decisya-caddy", ()),
                                              ("otel/opentelemetry-collector", ())],
        # #188 (ADR-0021 item 8): Go builder patch bumps only; a Go minor or major is a hand change.
        # #247: Dependabot named it library/golang in #207, so both names carry the rule.
        ("docker", "/deploy/caddy/image"): [("golang", ("version-update:semver-major", "version-update:semver-minor")),
                                            ("library/golang", ("version-update:semver-major", "version-update:semver-minor"))],
        # #119: a .NET major is an ADR-level change (ADR-0009); digest and minor bumps still come.
        ("docker", "/.github/release"): [("dotnet/aspnet", ("version-update:semver-major",)),
                                         ("dotnet/runtime", ("version-update:semver-major",))],
        # #164 (ADR-0019 A6): no PAT for the private feed, so Dependabot never moves Ostium.*; every
        # version change is Marco's, with the A3 check.
        ("nuget", "/"): [("Ostium.*", ())],
    }

    def test_ignore_rules_are_exact_and_scoped(self):
        found = entries(DEPENDABOT.read_text(encoding="utf-8"))
        for key, rules in self.EXPECTED.items():
            self.assertIn(key, found, f"dependabot.yml entry {key} not found")
        for key, text in found.items():
            with self.subTest(entry=key):
                self.assertEqual(sorted(ignore_rules(text)), sorted(self.EXPECTED.get(key, [])))


def groups(entry: str) -> dict[str, tuple[list[str], tuple[str, ...]]]:
    """Group name -> (patterns, update-types), in file order, for the inline form under `groups:`:
    `name: { patterns: [...] }` or, since #363 D3, `name: { patterns: [...], update-types: [...] }`
    (update-types is () when absent). A trailing `# comment` is allowed.

    Fails closed (#247 G6 L-1, #363 G3 M-5): any other form (block style, any other key such as
    `applies-to`, an inline `groups: {...}`) or a repeated name raises instead of being skipped.
    """
    block = re.search(r"(?m)^    groups:[ ]*\n((?:(?!    \S).*\n?)*)", entry)
    if block is None:
        assert not re.search(r"(?m)^    groups:", entry), "groups: in a form this test cannot read"
        return {}
    lines = [ln for ln in block.group(1).splitlines() if ln.strip() and not ln.strip().startswith("#")]
    found = {}
    for m in re.finditer(r"(?m)^      ([\w-]+):\s*\{\s*patterns:\s*\[([^\]]*)\]\s*"
                         r"(?:,\s*update-types:\s*\[([^\]]*)\]\s*)?\}\s*(?:#.*)?$", block.group(1)):
        assert m.group(1) not in found, f"group {m.group(1)} defined twice"
        types = tuple(t.strip().strip("'\"") for t in m.group(3).split(",")) if m.group(3) is not None else ()
        found[m.group(1)] = ([p.strip().strip("'\"") for p in m.group(2).split(",")], types)
    assert len(lines) == len(found), f"a group this test cannot read: {lines}"
    return found


CATCH_ALL = (["*"], ("minor", "patch"))  # #363 D3 (Option R): routine minor and patch updates as one PR


class DependabotGroupTests(unittest.TestCase):
    """#247: under the up-to-date rule, updates that must move together come as one PR. #363 D3 (Option R,
    G3 M-5): a minor/patch catch-all comes last in three entries, so the named groups keep their own PRs."""
    EXPECTED = {
        ("nuget", "/"): {"aspire": (["Aspire.*"], ()), "opentelemetry": (["OpenTelemetry.*"], ()),
                         "efcore": (["Microsoft.EntityFrameworkCore.*", "Npgsql.*"], ()),
                         "nuget-minor-patch": CATCH_ALL},
        # React 19 refuses mismatched react and react-dom versions (#201 and #203 each failed alone).
        ("npm", "/src/Decisya.Web"): {"react": (["react", "react-dom"], ()), "npm-minor-patch": CATCH_ALL},
        # init and analyze move together (#209 and #210 each failed alone).
        ("github-actions", "/"): {"codeql": (["github/codeql-action/*"], ()), "actions-minor-patch": CATCH_ALL},
    }

    def test_groups_are_exact_scoped_and_ordered(self):
        found = entries(DEPENDABOT.read_text(encoding="utf-8"))
        for key in self.EXPECTED:
            self.assertIn(key, found, f"dependabot.yml entry {key} not found")
        for key, text in found.items():
            with self.subTest(entry=key):
                # list of items: the order matters, the catch-all must come after the named groups
                self.assertEqual(list(groups(text).items()), list(self.EXPECTED.get(key, {}).items()))

    def test_groups_parse(self):
        entry = ('    groups:\n      react: { patterns: ["react", "react-dom"] }\n'
                 '      rest: { patterns: ["*"], update-types: ["minor", "patch"] }   # last\n'
                 '    commit-message: { prefix: "chore" }\n')
        self.assertEqual(groups(entry), {"react": (["react", "react-dom"], ()), "rest": CATCH_ALL})
        self.assertEqual(groups("    schedule: { interval: weekly }\n"), {})

    def test_unreadable_groups_fail(self):
        for bad in ('    groups:\n      all:\n        patterns: ["*"]\n',
                    '    groups:\n      all: { patterns: ["*"], applies-to: security-updates }\n',
                    '    groups:\n      all: { patterns: ["*"], update-types: ["minor"], applies-to: version-updates }\n',
                    '    groups:\n      all: { patterns: ["*"], update-types: "minor" }\n',
                    '    groups: { all: { patterns: ["*"] } }\n',
                    '    groups:\n      a: { patterns: ["x"] }\n      a: { patterns: ["*"] }\n'):
            with self.subTest(entry=bad), self.assertRaises(AssertionError):
                groups(bad)


class DependabotScheduleTests(unittest.TestCase):
    """#363 D3 (Option R, G3 M-5): the interval of every entry, and the 7-day cooldown on each. Security updates
    are a repository setting and are not affected by these intervals."""
    EXPECTED = {
        ("github-actions", "/"): "weekly",
        ("nuget", "/"): "weekly",
        ("pre-commit", "/"): "monthly",
        ("npm", "/src/Decisya.Web"): "weekly",
        ("docker", "/.devcontainer"): "monthly",
        ("docker", "/.devcontainer/egress"): "monthly",
        # holds the Postgres and Redis digests the ADR-0022 drift deadlines depend on
        ("docker", "/.devcontainer/engine"): "weekly",
        # ADR-0021: the Caddy builder and its Go modules stay weekly
        ("docker", "/deploy/caddy/image"): "weekly",
        ("gomod", "/deploy/caddy/image"): "weekly",
        ("docker", "/.github/image-scan"): "weekly",
        ("docker", "/.github/zap"): "weekly",
        ("docker", "/.github/release"): "weekly",
    }

    def test_every_entry_has_its_interval_and_the_cooldown(self):
        found = entries(DEPENDABOT.read_text(encoding="utf-8"))
        self.assertEqual(set(found), set(self.EXPECTED), "a new or removed entry needs its interval pinned here")
        for key, text in found.items():
            with self.subTest(entry=key):
                self.assertEqual(re.findall(r"(?m)^    schedule:.*$", text),
                                 [f"    schedule: {{ interval: {self.EXPECTED[key]} }}"])
                self.assertEqual(re.findall(r"(?m)^    cooldown:.*$", text), ["    cooldown: { default-days: 7 }"])


class ZapEntryTests(unittest.TestCase):
    def test_the_zap_pin_is_kept_current_after_the_cooldown(self):
        # #123 (ADR-0020): Dependabot is the only thing that moves .github/zap/Dockerfile.
        found = entries(DEPENDABOT.read_text(encoding="utf-8"))
        self.assertIn(("docker", "/.github/zap"), found)
        text = found[("docker", "/.github/zap")]
        self.assertRegex(text, r"(?m)^    cooldown:\s*\{\s*default-days:\s*7\s*\}\s*$")
        self.assertRegex(text, r"(?m)^    schedule:\s*\{\s*interval:\s*weekly\s*\}\s*$")


class DetectorTests(unittest.TestCase):
    """The parsers fail closed (red cases)."""

    def step(self, cond_lines):
        return ["      - name: x", *cond_lines, "        run: echo"]

    def test_weakened_conditions_do_not_match(self):
        bad = ["github.event_name == 'pull_request' || !(", "github.actor == 'dependabot[bot]'"]
        self.assertNotEqual(step_if(self.step(["        if: >-", *("          " + b for b in bad)])), EXEMPTION)
        self.assertEqual(step_if(self.step(["        if: github.event_name == 'pull_request'"])),
                         "github.event_name == 'pull_request'")

    def test_missing_if_fails(self):
        with self.assertRaises(AssertionError):
            step_if(self.step([]))

    def test_rules_parse_and_registry_name_differs(self):
        entry = ('    ignore:\n      - dependency-name: "quay.io/keycloak/keycloak"\n'
                 '      - dependency-name: "eslint"\n        update-types: ["version-update:semver-major"]\n')
        self.assertEqual(ignore_rules(entry), [("quay.io/keycloak/keycloak", ()),
                                               ("eslint", ("version-update:semver-major",))])
        self.assertNotIn(("keycloak/keycloak", ()), ignore_rules(entry))

    def test_unreadable_dependabot_layout_fails(self):
        with self.assertRaises(AssertionError):
            entries("version: 2\nupdates: []\n")


if __name__ == "__main__":
    unittest.main()
