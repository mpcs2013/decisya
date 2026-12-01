"""#80: the `main` ruleset as code (.github/rulesets/main.json) agrees with the workflows
(docs/security/threat-models/main-ruleset.md, G4-80-01 to 07, 15).

Offline and pure (G4-80-07): it reads repository files only, never the live ruleset. Marco checks
the live state by hand (runbook, G4-80-11). Every red case below mutates an in-memory copy.
The workflow reader is deliberately small: it reads `on:` and `jobs:` by indentation and fails
closed on YAML it does not understand (anchors, aliases, merge keys, flow-style jobs, tabs).
"""
import copy
import json
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RULESET = ROOT / ".github" / "rulesets" / "main.json"
WORKFLOWS = ROOT / ".github" / "workflows"

ACTIONS_APP = 15368  # the GitHub Actions app; checks from any other source do not count (G4-80-01)
FLOOR = {"build-test", "claude-config", "codeql", "image-scan", "realm-guard", "deploy-guards",
         "apphost-tests", "e2e", "zap", "delivery-labels"}  # G4-80-02; image-scan since #28, deploy-guards since #120,
# the full-stack three since #123 (M2), delivery-labels since #363 (D1)
# The only required job allowed a job-level `if` other than the push skip (G4-80-04); skipped counts as passed.
SKIP_SAFE = {"codeql": "GHAS: runs only on a public repository and on code changes (#28)"}
# G6-80-13: the only condition text the skip-safe job's if may carry.
SKIP_SAFE_CONDITION = {"codeql": "github.event.repository.visibility == 'public'"}
NEVER_CONDITIONAL = {"realm-guard", "claude-config", "deploy-guards", "delivery-labels"}  # G6-77-05; deploy-guards:
# G4-120-03; delivery-labels: #363 G3 M-2. #363 D2 relaxes it for push only: see PUSH_SKIP.
INPUT_KEYS = {"name", "target", "enforcement", "bypass_actors", "conditions", "rules"}

# #363 D2 (G3 M-3, T-06, T-07): on the push of a merge to main these jobs are skipped by exactly this plain
# condition, which is true on every pull_request, schedule and workflow_dispatch run. Exactly these jobs carry it;
# changes, codeql, image-scan and delivery-labels never do. Safe only while push triggers on branches [main] alone
# (PUSH_BRANCHES): a skipped (passed) check then lands only on new main commits, never on a pull request head.
PUSH_SKIP = "github.event_name != 'push'"
PUSH_SKIPPED = {"build-test", "realm-guard", "claude-config", "apphost-tests", "e2e", "zap", "deploy-guards"}
PUSH_BRANCHES = "branches: [main]"
# #363 D1 (G3 M-1): the one workflow that reacts to label events, and its one job (the required check).
LABEL_WORKFLOW = "pr-labels.yml"
LABEL_JOB = "delivery-labels"


class WorkflowParseError(ValueError):
    pass


# #279 (G3 T-06, M-3), #363 D1: the delivery label check must re-run when a label changes. Only the label
# workflow lists types, and exactly the three default events plus the two label events; every other workflow
# with a required job uses the default types (no `types:`), so a label change starts none of its jobs. A list
# that drops a default event leaves a required check waiting forever on that event (G6-80-13).
PR_DEFAULT_TYPES = {"opened", "synchronize", "reopened"}
PR_LABEL_TYPES = {"labeled", "unlabeled"}


def pr_trigger_problem(trigger: str, workflow: str = "") -> str | None:
    """Why a pull_request trigger block can leave a required check waiting, or None; fails closed on other forms."""
    code = [line.split(" #", 1)[0].rstrip() for line in trigger.splitlines() if line.strip() and not _comment(line)]
    if any(re.search(r"\b(paths|paths-ignore|branches|branches-ignore)\b", line) for line in code):
        return "is filtered by path or branch"
    has_types = any(re.search(r"\btypes\b", line) for line in code)
    if workflow != LABEL_WORKFLOW:
        return "lists types; only the label workflow may (#363 D1)" if has_types else None
    m = re.fullmatch(r"    types: \[([a-z_, ]+)\]", code[0]) if len(code) == 1 else None
    if not m:
        return "must list exactly the five types as one flow list on its own line (#363 D1)"
    types = [t.strip() for t in m.group(1).split(",")]
    if "" in types or len(types) != len(set(types)) or set(types) != PR_DEFAULT_TYPES | PR_LABEL_TYPES:
        return f"lists types {types}; exactly {sorted(PR_DEFAULT_TYPES | PR_LABEL_TYPES)} are required"
    return None


# GitHub's job-level keys; anything else at a job's first indent level fails closed (G6-80-01).
JOB_KEYS = {"name", "needs", "if", "runs-on", "permissions", "environment", "concurrency", "outputs", "env",
            "defaults", "steps", "timeout-minutes", "strategy", "continue-on-error", "container", "services",
            "uses", "with", "secrets"}


def _comment(line: str) -> bool:
    return line.lstrip().startswith("#")


def parse_workflow(text: str) -> dict:
    """{'on': {trigger: block text}, 'jobs': {id: {key: value text}}} from a GitHub workflow."""
    if "\t" in text:
        raise WorkflowParseError("tab character")
    lines = text.splitlines()
    for line in lines:
        code = line.split(" #", 1)[0]
        if re.search(r":\s+[&*][A-Za-z_][\w-]*\s*$|^\s*-\s+[&*][A-Za-z_]|<<:", code):
            raise WorkflowParseError(f"YAML anchor, alias or merge key: {line.strip()[:60]}")

    def block(start: int, indent: int) -> list[str]:
        out = []
        for line in lines[start + 1:]:
            if line.strip() and not line.lstrip().startswith("#") and len(line) - len(line.lstrip()) <= indent:
                break
            out.append(line)
        return out

    on, jobs = None, None
    for i, line in enumerate(lines):
        m = re.match(r"^(on|\"on\"|'on'|true|jobs):(.*)$", line)
        if not m:
            continue
        key, rest = m.group(1).strip("\"'"), m.group(2).split(" #", 1)[0].strip()
        if key in ("on", "true"):
            on = {}
            if rest.startswith("["):
                on = {t.strip(): "" for t in rest.strip("[]").split(",") if t.strip()}
            elif rest:
                on = {rest: ""}
            else:
                body = block(i, 0)
                for j, sub in enumerate(body):
                    tm = re.match(r"^  ([A-Za-z_]+):(.*)$", sub)
                    if tm:
                        nested = []
                        for more in body[j + 1:]:
                            if re.match(r"^  \S", more) and not _comment(more):  # G6-80-02
                                break
                            nested.append(more)
                        on[tm.group(1)] = tm.group(2) + "\n" + "\n".join(nested)
        else:
            if rest:
                raise WorkflowParseError("flow-style jobs")
            jobs = {}
            body = block(i, 0)
            current, expect_key = None, False
            for j, sub in enumerate(body):
                if not sub.strip() or _comment(sub):
                    continue  # comment-only lines carry no structure
                indent = len(sub) - len(sub.lstrip())
                jm = re.match(r"^  ([A-Za-z_][\w-]*):\s*(#.*)?$", sub)
                if jm:
                    current, expect_key = jobs.setdefault(jm.group(1), {}), True
                    continue
                # G6-80-01: fail closed on any job-level line the reader does not understand
                if indent < 4 or current is None:
                    raise WorkflowParseError(f"unexpected line in jobs: {sub.strip()[:60]}")
                if expect_key and indent != 4:
                    raise WorkflowParseError(f"a job's first key must be indented 4 spaces: {sub.strip()[:60]}")
                expect_key = False
                if indent > 4:
                    continue  # part of the previous key's nested value
                km = re.match(r"^    ([A-Za-z_][\w-]*):( |$)(.*)$", sub)
                if not km or km.group(1) not in JOB_KEYS:
                    raise WorkflowParseError(f"unknown or malformed job key: {sub.strip()[:60]}")
                if km.group(1) in current:  # #363 G2 D4: a second key would silently overwrite the first
                    raise WorkflowParseError(f"job key repeated within one job: {sub.strip()[:60]}")
                value = km.group(3).split(" #", 1)[0].strip()
                nested = []
                for more in body[j + 1:]:
                    if re.match(r"^ {0,4}\S", more) and not _comment(more):  # G6-80-02
                        break
                    nested.append(more)
                current[km.group(1)] = (value + "\n" + "\n".join(nested)).strip()
    if on is None or jobs is None:
        raise WorkflowParseError("no top-level on: or jobs:")
    return {"on": on, "jobs": jobs}


def condition_text(raw: str | None) -> str:
    """A job's `if:` value without the comment lines the reader keeps in a value, whitespace-normalised."""
    return " ".join(" ".join(ln for ln in (raw or "").splitlines() if not _comment(ln)).split())


def needs_of(job: dict) -> list[str]:
    raw = job.get("needs", "")
    if not raw:
        return []
    if raw.startswith("["):
        return [n.strip() for n in raw.split("\n", 1)[0].strip("[]").split(",") if n.strip()]
    if "\n" in raw or raw.startswith("-"):
        return [re.sub(r"^\s*-\s*", "", ln).strip() for ln in raw.splitlines() if ln.strip().startswith("-")]
    return [raw]


def ruleset_problems(rs: dict) -> list[str]:
    """G4-80-01 and 02: the file is a valid, fully pinned PUT body."""
    p = []
    extra = set(rs) - INPUT_KEYS
    if extra:
        p.append(f"G4-80-01: read-only or unknown keys {sorted(extra)} (only {sorted(INPUT_KEYS)})")
    if "bypass_actors" not in rs or rs.get("bypass_actors") != []:
        p.append("G4-80-01: bypass_actors must be present and exactly []")
    if rs.get("enforcement") != "active":
        p.append(f"G4-80-01: enforcement must be 'active', not {rs.get('enforcement')!r}")
    if rs.get("target") != "branch" or rs.get("conditions") != {"ref_name": {"include": ["~DEFAULT_BRANCH"], "exclude": []}}:
        p.append("G4-80-01: target must be branch and conditions exactly ~DEFAULT_BRANCH")
    rules = {r.get("type"): r.get("parameters", {}) for r in rs.get("rules", [])}
    for required in ("deletion", "non_fast_forward", "pull_request", "required_status_checks"):
        if required not in rules:
            p.append(f"G4-80-01: rule {required} is missing")
    pr = rules.get("pull_request", {})
    if pr and (pr.get("required_approving_review_count") != 0 or pr.get("required_review_thread_resolution") is not True
               or pr.get("dismiss_stale_reviews_on_push") is not True):
        p.append("G4-80-01: pull_request needs 0 approvals (solo author), thread resolution and stale-review dismissal")
    rsc = rules.get("required_status_checks", {})
    if rsc:
        if rsc.get("strict_required_status_checks_policy") is not True:
            p.append("G4-80-01: strict_required_status_checks_policy must be true")
        if rsc.get("do_not_enforce_on_create", False) is not False:
            p.append("G4-80-01: do_not_enforce_on_create must be false")
        for check in rsc.get("required_status_checks", []):
            if check.get("integration_id") != ACTIONS_APP:
                p.append(f"G4-80-01: {check.get('context')} must carry integration_id {ACTIONS_APP} (GitHub Actions)")
    missing = FLOOR - set(contexts(rs))
    if missing:
        p.append(f"G4-80-02: floor contexts missing from the ruleset: {sorted(missing)}")
    return p


def contexts(rs: dict) -> list[str]:
    for rule in rs.get("rules", []):
        if rule.get("type") == "required_status_checks":
            return [c.get("context") for c in rule.get("parameters", {}).get("required_status_checks", [])]
    return []


def workflow_problems(rs: dict, workflows: dict[str, str]) -> list[str]:
    """G4-80-03 to 06: every required context is one real, unconditional-enough PR job."""
    p, parsed = [], {}
    for name, text in workflows.items():
        try:
            parsed[name] = parse_workflow(text)
        except WorkflowParseError as exc:
            p.append(f"G4-80-04: {name} cannot be read safely ({exc}); simplify the YAML")
        # G4-80-06: nothing may forge a status, and no privileged PR trigger
        if re.search(r"""\b["']?(checks|statuses)["']?\s*:\s*["']?write\b|\bwrite-all\b""", text):  # G6-80-03: quoted too
            p.append(f"G4-80-06: {name} grants checks/statuses write or write-all (a job could forge a required status)")
        # declared with a value: inline (`read-all`, `{ contents: read }`) or a block (G6-80-16: empty does not count)
        if not re.search(r"^permissions:[ ]*([a-z{].*\S|\n  [a-z])", text, re.MULTILINE):
            p.append(f"G4-80-06: {name} has no top-level permissions: and would inherit the repository default (G6-80-03)")
        if re.search(r"\bpull_request_target\b", text):
            p.append(f"G4-80-06: {name} triggers on pull_request_target")
    required = contexts(rs)
    push_skippers, push_skip_workflows = set(), set()
    check_names = {}
    for name, wf in parsed.items():
        for job_id, job in wf["jobs"].items():
            if "${{" in job.get("name", ""):  # G6-80-04: a rendered name could equal a required check
                p.append(f"G4-80-05: {name}:{job_id} has an expression in name:, which can render to a required check name")
            check_names.setdefault(job.get("name", job_id).strip("\"'") or job_id, []).append(f"{name}:{job_id}")
    pr_jobs = {}
    for name, wf in parsed.items():
        if "pull_request" not in wf["on"]:
            continue
        trigger = wf["on"]["pull_request"]
        for job_id, job in wf["jobs"].items():
            pr_jobs.setdefault(job_id, []).append((name, job, trigger))
    for context in required:
        owners = check_names.get(context, [])
        if len(owners) != 1:  # G4-80-05
            p.append(f"G4-80-05: required check {context} is reported by {len(owners)} jobs ({owners}); exactly one")
        found = pr_jobs.get(context, [])
        if len(found) != 1:  # G4-80-04
            p.append(f"G4-80-04: required check {context} has {len(found)} jobs with that id in pull_request workflows; "
                     "a renamed or removed job leaves the check waiting forever")
            continue
        name, job, trigger = found[0]
        if job.get("name", context).strip("\"'") != context:
            p.append(f"G4-80-04: {context} sets name: {job['name']}; the check name must equal the job id")
        if "strategy" in job and "matrix" in job["strategy"]:
            p.append(f"G4-80-04: {context} uses a matrix (the check name changes per leg)")
        if "uses" in job:
            p.append(f"G4-80-04: {context} is a reusable-workflow job")
        condition = job.get("if")
        push_skip = condition is not None and condition_text(condition) == PUSH_SKIP
        if push_skip:
            push_skippers.add(context)
            push_skip_workflows.add(name)
        if condition is not None:
            if re.fullmatch(r"(\$\{\{\s*)?false(\s*\}\})?", condition.split("\n", 1)[0].strip()):
                p.append(f"G4-80-04: {context} has a constant-false if (it never runs, and skipped counts as passed)")
            elif push_skip:
                if context not in PUSH_SKIPPED:  # #363 G3 M-3: changes, codeql, image-scan, delivery-labels never
                    p.append(f"G4-80-04: {context} carries the push skip; only {sorted(PUSH_SKIPPED)} may (#363 D2)")
            elif context not in SKIP_SAFE:
                p.append(f"G4-80-04: {context} has a job-level if; only {sorted(SKIP_SAFE)} may, besides the exact push "
                         f"skip {PUSH_SKIP!r} on {sorted(PUSH_SKIPPED)} (skipped counts as passed)")
            elif SKIP_SAFE_CONDITION[context] not in condition:  # G6-80-13: the skip-safe reason is pinned
                p.append(f"G4-80-04: {context}'s if no longer contains {SKIP_SAFE_CONDITION[context]!r}")
            elif re.search(r"\bfalse\b|\b(\d+)\s*==\s*(?!\1\b)\d+", condition):  # G6-80-16: a constant-false part
                p.append(f"G4-80-04: {context}'s if contains a constant-false part")
        if "continue-on-error" in job:  # G6-80-13: a failing job would still report success
            p.append(f"G4-80-04: {context} sets continue-on-error")
        if context in NEVER_CONDITIONAL and ("needs" in job or (condition is not None and not push_skip)):
            p.append(f"G4-80-04: {context} must have neither needs nor an if other than the push skip (G6-77-05, #363 D2)")
        trigger_problem = pr_trigger_problem(trigger, name)  # types: G6-80-13; only the label workflow (#279, #363)
        if trigger_problem:
            p.append(f"G4-80-04: {name}'s pull_request trigger {trigger_problem}; required checks would wait forever")
        # G4-80-03 (option a): a skipped dependency must not turn into a green merge
        seen, todo = set(), needs_of(job)
        while todo:
            dep = todo.pop()
            if dep in seen:
                continue
            seen.add(dep)
            if dep not in required:
                p.append(f"G4-80-03: {context} needs {dep}, which is not required; if {dep} fails, {context} is skipped and "
                         "a skipped required check counts as passed")
            for _, dep_job, _ in pr_jobs.get(dep, []):
                todo.extend(needs_of(dep_job))
    # #363 G3 M-3: exactly the seven jobs carry the push skip (a dropped one runs again on push, an added one
    # would skip a check the default branch needs).
    if push_skippers != PUSH_SKIPPED:
        p.append(f"G4-80-04: the push skip is on {sorted(push_skippers)}; it must be on exactly {sorted(PUSH_SKIPPED)}")
    # #363 G3 T-07: the push skip is safe only while push triggers on main alone; a wider filter would put
    # skipped (passed) required checks on a pull request's head commit.
    for name in sorted(push_skip_workflows):
        push = parsed[name]["on"].get("push")
        code = [ln.split(" #", 1)[0].rstrip() for ln in (push or "").splitlines() if ln.strip() and not _comment(ln)]
        if push is not None and code != ["    " + PUSH_BRANCHES]:
            p.append(f"T-07: {name}'s push trigger must be exactly `{PUSH_BRANCHES}` while jobs carry the push skip "
                     f"(found {code})")
    if LABEL_WORKFLOW in workflows:
        p.extend(label_workflow_problems(workflows[LABEL_WORKFLOW]))
    return p


# #363 D1 (G3 M-1): the label workflow's steps, exactly. The checkout carries only persist-credentials (no ref),
# and the label step only name and run, with the exact run line: no if, no continue-on-error, no `|| true`.
LABEL_STEPS = [
    "      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1  # v7.0.1",
    "        with:",
    "          persist-credentials: false",
    "      - name: Delivery labels",
    "        run: python3 -B .claude/scripts/labels.py check --event \"$GITHUB_EVENT_PATH\"",
]
LABEL_JOB_KEYS = {"runs-on", "timeout-minutes", "steps"}


def label_workflow_problems(text: str) -> list[str]:
    """#363 D1 (G3 M-1): pr-labels.yml is pinned: pull_request only, contents: read only, no concurrency, no env,
    no expression syntax, one job with no name, if, needs or continue-on-error, and exactly the two steps."""
    p = []
    code = "\n".join(ln for ln in text.splitlines() if not _comment(ln))
    try:
        wf = parse_workflow(text)
    except WorkflowParseError as exc:
        return [f"M-1: {LABEL_WORKFLOW} cannot be read safely ({exc})"]
    if set(wf["on"]) != {"pull_request"}:
        p.append(f"M-1: {LABEL_WORKFLOW} must trigger on pull_request only, not {sorted(wf['on'])}")
    perms = re.search(r"(?m)^permissions:[ ]*\n((?:  .*\n?)*)", code)
    if not perms or perms.group(1).rstrip("\n") != "  contents: read":
        p.append(f"M-1: {LABEL_WORKFLOW}'s top-level permissions must be exactly contents: read")
    # #363 G6 F-1: a custom shell (`shell: true {0}`) would make the label step pass on any label set
    shells = re.findall(r"(?m)^\s*shell\s*:.*$", code)
    if not re.search(r"(?m)^defaults:\n  run:\n    shell: bash\n", code) or len(shells) != 1:
        p.append(f"M-1: {LABEL_WORKFLOW} must set exactly one shell, the top-level `defaults: run: shell: bash` "
                 f"(found {shells})")
    for banned, why in ((r"(?m)^\s*concurrency\s*:", "a concurrency block (a cancelled run could block the merge)"),
                        (r"(?m)^\s*env\s*:", "an env block"), (r"\$\{\{", "expression syntax"),
                        (r"\bcontinue-on-error\b", "continue-on-error"), (r"\|\|", "an `||` (it could hide a failure)")):
        if re.search(banned, code):
            p.append(f"M-1: {LABEL_WORKFLOW} has {why}")
    if set(wf["jobs"]) != {LABEL_JOB}:
        p.append(f"M-1: {LABEL_WORKFLOW} must have exactly one job, {LABEL_JOB}, not {sorted(wf['jobs'])}")
    else:
        job = wf["jobs"][LABEL_JOB]
        if set(job) != LABEL_JOB_KEYS:
            p.append(f"M-1: {LABEL_JOB} has keys {sorted(job)}; exactly {sorted(LABEL_JOB_KEYS)} are required")
        # #363 G6 F-1: a self-hosted label would run fork code on a persistent runner; the timeout is required
        for key, value in (("runs-on", "ubuntu-latest"), ("timeout-minutes", "5")):
            if job.get(key) != value:
                p.append(f"M-1: {LABEL_JOB}'s {key} must be exactly {value} (found {job.get(key)!r})")
    steps = text.split("\n    steps:\n", 1)
    found = [ln.rstrip() for ln in steps[1].splitlines() if ln.strip() and not _comment(ln)] if len(steps) == 2 else []
    if found != LABEL_STEPS:
        p.append(f"M-1: {LABEL_JOB}'s steps must be exactly the pinned checkout and the label step (found {found})")
    return p


def real_inputs() -> tuple[dict, dict[str, str]]:
    rs = json.loads(RULESET.read_text(encoding="utf-8"))
    workflows = {p.name: p.read_text(encoding="utf-8") for p in sorted(WORKFLOWS.glob("*.y*ml"))}
    return rs, workflows


def problems(rs: dict, workflows: dict[str, str]) -> list[str]:
    return ruleset_problems(rs) + workflow_problems(rs, workflows)


class RealRepositoryTests(unittest.TestCase):
    def test_ruleset_file_and_workflows_agree(self):
        rs, workflows = real_inputs()
        self.assertEqual(problems(rs, workflows), [])

    def test_changes_is_required(self):
        """Marco's decision for T80-03: option (a)."""
        self.assertIn("changes", contexts(real_inputs()[0]))

    def test_exactly_the_eleven_contexts(self):
        """#363 G3 M-2: the floor, changes and nothing else, each once."""
        found = contexts(real_inputs()[0])
        self.assertEqual(len(found), 11)
        self.assertEqual(set(found), FLOOR | {"changes"})

    def test_gate_step_is_injection_safe_and_narrow(self):
        """G4-80-13, G6-80-05: values only through env; Dependabot exempt only as author, actor and branch."""
        text = real_inputs()[1]["ci.yml"]
        step = text.split("- name: Pipeline gates", 1)[1].split("\n  codeql:", 1)[0]
        run = step.split("run: |", 1)[1]
        self.assertNotIn("${{", run)
        for needed in ('"$PR_AUTHOR" = \'dependabot[bot]\'', '"$ACTOR" = \'dependabot[bot]\'', "dependabot/*)"):
            self.assertIn(needed, run)
        self.assertNotIn("if:", step.split("run: |", 1)[0].replace("if: github.event_name == 'pull_request'", ""))

    def test_offline(self):
        """G4-80-07: no network or subprocess in this test."""
        source = Path(__file__).read_text(encoding="utf-8")
        for banned in ("import subprocess", "import socket", "urllib", "http.client", "requests"):
            self.assertNotIn(banned, source.replace('"' + banned + '"', ""))


class RedHelpers:
    """Shared fixtures for the red-case classes (not a TestCase, so nothing runs twice)."""

    def setUp(self):
        self.rs, self.wf = real_inputs()

    def assertFlags(self, rule, rs=None, wf=None):
        found = problems(rs if rs is not None else self.rs, wf if wf is not None else self.wf)
        self.assertTrue(any(rule in msg for msg in found), f"expected a {rule} problem, got {found}")
        return found

    def ci(self, old, new, count=1):
        wf = dict(self.wf)
        self.assertIn(old, wf["ci.yml"])
        wf["ci.yml"] = wf["ci.yml"].replace(old, new, count)
        return wf

    def rules(self, rs=None):
        return {r["type"]: r for r in (rs or self.rs)["rules"]}


class RedCaseTests(RedHelpers, unittest.TestCase):
    """G4-80-15: each defect fails with a message naming its rule."""

    def test_01_renamed_job(self):
        self.assertFlags("G4-80-04", wf=self.ci("\n  realm-guard:", "\n  realm-guard2:"))

    def test_02_removed_job(self):
        text = self.wf["ci.yml"]
        start = text.index("\n  realm-guard:")
        end = text.index("\n  claude-config:")
        self.assertFlags("G4-80-04", wf={**self.wf, "ci.yml": text[:start] + text[end:]})

    def test_03_floor_context_removed(self):
        rs = copy.deepcopy(self.rs)
        checks = self.rules(rs)["required_status_checks"]["parameters"]["required_status_checks"]
        checks[:] = [c for c in checks if c["context"] != "realm-guard"]
        self.assertFlags("G4-80-02", rs=rs)
        text = self.wf["ci.yml"]
        start, end = text.index("\n  realm-guard:"), text.index("\n  claude-config:")
        self.assertFlags("G4-80-02", rs=rs, wf={**self.wf, "ci.yml": text[:start] + text[end:]})

    def test_04_enforcement(self):
        for value in ("disabled", "evaluate"):
            with self.subTest(value=value):
                self.assertFlags("G4-80-01", rs={**self.rs, "enforcement": value})

    def test_05_bypass(self):
        self.assertFlags("G4-80-01", rs={**self.rs, "bypass_actors": [{"actor_id": 5, "actor_type": "RepositoryRole",
                                                                       "bypass_mode": "always"}]})
        rs = dict(self.rs)
        del rs["bypass_actors"]
        self.assertFlags("G4-80-01", rs=rs)

    def test_06_approvals(self):
        rs = copy.deepcopy(self.rs)
        self.rules(rs)["pull_request"]["parameters"]["required_approving_review_count"] = 1
        self.assertFlags("G4-80-01", rs=rs)

    def test_07_deletion_and_force_push(self):
        for rule in ("deletion", "non_fast_forward"):
            with self.subTest(rule=rule):
                rs = copy.deepcopy(self.rs)
                rs["rules"] = [r for r in rs["rules"] if r["type"] != rule]
                self.assertFlags("G4-80-01", rs=rs)

    def test_08_integration_id(self):
        for mutate in (lambda c: c.pop("integration_id"), lambda c: c.update(integration_id=1)):
            rs = copy.deepcopy(self.rs)
            mutate(self.rules(rs)["required_status_checks"]["parameters"]["required_status_checks"][0])
            self.assertFlags("G4-80-01", rs=rs)

    def test_09_not_strict(self):
        rs = copy.deepcopy(self.rs)
        self.rules(rs)["required_status_checks"]["parameters"]["strict_required_status_checks_policy"] = False
        self.assertFlags("G4-80-01", rs=rs)

    def test_10_conditional_jobs(self):
        self.assertFlags("G4-80-04", wf=self.ci("\n  build-test:\n", "\n  build-test:\n    if: github.actor != 'x'\n"))
        # #28 removed zap-baseline; a required job given a job-level if is still flagged
        self.assertFlags("G4-80-04", wf=self.ci("\n  image-scan:\n", "\n  image-scan:\n    if: github.event_name == 'schedule'\n"))

    def test_11_changes_not_required(self):
        rs = copy.deepcopy(self.rs)
        checks = self.rules(rs)["required_status_checks"]["parameters"]["required_status_checks"]
        checks[:] = [c for c in checks if c["context"] != "changes"]
        self.assertFlags("G4-80-03", rs=rs)

    def test_12_name_collisions(self):
        extra = "on:\n  pull_request:\njobs:\n  realm-guard:\n    runs-on: ubuntu-latest\n    steps:\n      - run: exit 0\n"
        self.assertFlags("G4-80-05", wf={**self.wf, "evil.yml": extra})
        self.assertFlags("G4-80-05", wf=self.ci("\n  codeql:\n", "\n  codeql:\n    name: realm-guard\n"))

    def test_13_forgery(self):
        self.assertFlags("G4-80-06", wf=self.ci("\n  realm-guard:\n", "\n  realm-guard:\n    permissions: { checks: write }\n"))
        self.assertFlags("G4-80-06", wf=self.ci("on:\n  pull_request:\n", "on:\n  pull_request_target:\n  pull_request:\n"))

    def test_14_filtered_trigger(self):
        self.assertFlags("G4-80-04", wf=self.ci("on:\n  pull_request:\n", "on:\n  pull_request:\n    paths-ignore: ['docs/**']\n"))

    def test_15_read_only_key(self):
        self.assertFlags("G4-80-01", rs={**self.rs, "id": 23835975})

    def test_16_parser_fails_closed(self):
        self.assertFlags("G4-80-04", wf=self.ci("\n  realm-guard:\n", "\n  realm-guard: &guard\n"))
        self.assertFlags("G4-80-04", wf=self.ci("    runs-on: ubuntu-latest", "\truns-on: ubuntu-latest"))


class G6BypassTests(RedHelpers, unittest.TestCase):
    """The G6 reviewer's constructed bypasses (docs/security/reviews/80.md); each must now be flagged."""

    def test_g6_80_01_misindented_or_quoted_keys(self):
        cases = {
            "keys indented 3": ("\n  realm-guard:\n", "\n  realm-guard:\n   if: false\n"),
            "keys indented 6": ("\n  realm-guard:\n", "\n  realm-guard:\n      if: false\n"),
            "quoted if": ("\n  build-test:\n", "\n  build-test:\n    \"if\": false\n"),
            "spaced if": ("\n  build-test:\n", "\n  build-test:\n    if : false\n"),
        }
        for label, (old, new) in cases.items():
            with self.subTest(case=label):
                self.assertFlags("G4-80-04", wf=self.ci(old, new))

    def test_g6_80_01_second_workflow_indented_jobs(self):
        extra = ("permissions: { contents: read }\non:\n  pull_request:\njobs:\n    realm-guard:\n"
                 "      runs-on: ubuntu-latest\n")
        self.assertFlags("G4-80-04", wf={**self.wf, "evil.yml": extra})

    def test_g6_80_02_comment_does_not_hide_a_filter(self):
        self.assertFlags("G4-80-04", wf=self.ci("on:\n  pull_request:\n", "on:\n  pull_request:\n  # note\n    paths-ignore: ['x']\n"))

    def test_g6_80_03_quoted_write_and_missing_permissions(self):
        self.assertFlags("G4-80-06", wf=self.ci("\n  realm-guard:\n", "\n  realm-guard:\n    permissions: { checks: 'write' }\n"))
        self.assertFlags("G4-80-06", wf=self.ci("\n  realm-guard:\n", "\n  realm-guard:\n    permissions: { \"statuses\": \"write\" }\n"))
        self.assertFlags("G4-80-06", wf=self.ci("\npermissions:", "\n# permissions removed\nx-permissions:"))

    def test_g6_80_04_expression_name(self):
        # on a job that is not required, so nothing else flags it; since #28 every job is required,
        # so the test injects one
        extra = "\njobs:\n  extra-job:\n    name: ${{ 'realm' }}-guard\n    runs-on: ubuntu-latest\n    steps:\n      - run: echo x\n"
        self.assertFlags("G4-80-05", wf=self.ci("\njobs:\n", extra))

    def test_g6_80_13_codeql_condition_and_continue_on_error(self):
        self.assertFlags("G4-80-04", wf=self.ci("github.event.repository.visibility == 'public' &&", "${{ 1 == 2 }} &&"))
        self.assertFlags("G4-80-04", wf=self.ci("\n  realm-guard:\n", "\n  realm-guard:\n    continue-on-error: true\n"))
        self.assertFlags("G4-80-04", wf=self.ci("on:\n  pull_request:\n", "on:\n  pull_request:\n    types: [opened]\n"))


class LabelTriggerTests(RedHelpers, unittest.TestCase):
    """#279 (G3 T-06, M-3) and #363 D1 (G3 M-1, M-2): only pr-labels.yml reacts to label events, with exactly the
    five types; ci.yml uses the default types; the label workflow and the label step are pinned."""

    def labels_wf(self, old, new, count=1):
        wf = dict(self.wf)
        self.assertIn(old, wf[LABEL_WORKFLOW])
        wf[LABEL_WORKFLOW] = wf[LABEL_WORKFLOW].replace(old, new, count)
        return wf

    def test_the_real_ci_trigger_has_no_types(self):
        self.assertRegex(self.wf["ci.yml"], r"(?m)^on:\n  pull_request:\n  push:\n    branches: \[main\]\n")

    def test_types_in_ci_are_flagged(self):
        for line in ("    types: [opened, synchronize, reopened, labeled, unlabeled]\n",
                     "    types: [opened, synchronize, reopened]\n"):
            with self.subTest(line=line):
                self.assertFlags("G4-80-04", wf=self.ci("on:\n  pull_request:\n", "on:\n  pull_request:\n" + line))

    def test_the_label_workflow_needs_exactly_the_five_types(self):
        five = "    types: [opened, synchronize, reopened, labeled, unlabeled]\n"
        for line in ("    types: [opened, reopened, labeled, unlabeled]\n",
                     "    types: [opened, synchronize, reopened]\n",
                     "    types: [opened, synchronize, reopened, labeled, unlabeled, edited]\n",
                     "    types: [opened, synchronize, reopened, labeled, labeled]\n",
                     "    types:\n      - opened\n      - synchronize\n      - reopened\n      - labeled\n      - unlabeled\n",
                     five + "    paths: ['src/**']\n", ""):
            with self.subTest(line=line):
                self.assertFlags("G4-80-04", wf=self.labels_wf(five, line))

    def test_the_label_step_lives_only_in_the_label_workflow(self):
        job = self.wf["ci.yml"].split("\n  claude-config:", 1)[1].split("\n  codeql:", 1)[0]
        self.assertNotIn("labels.py", job)
        self.assertEqual(label_workflow_problems(self.wf[LABEL_WORKFLOW]), [])
        others = [name for name, text in self.wf.items() if name != LABEL_WORKFLOW and "labels.py" in text]
        self.assertEqual(others, [])

    def test_the_label_workflow_pins_are_flagged(self):
        step = "      - name: Delivery labels\n"
        run = "        run: python3 -B .claude/scripts/labels.py check --event \"$GITHUB_EVENT_PATH\""
        cases = {
            "concurrency": ("\njobs:\n", "\nconcurrency:\n  group: x\n  cancel-in-progress: true\njobs:\n"),
            "second job": ("\njobs:\n", "\njobs:\n  other:\n    runs-on: ubuntu-latest\n    steps:\n      - run: exit 0\n"),
            "push trigger": ("on:\n  pull_request:\n", "on:\n  push:\n  pull_request:\n"),
            # any permission beyond contents: read (G2 named the pull-request one; test_offline bans that word here)
            "extra permission": ("permissions:\n  contents: read\n", "permissions:\n  contents: read\n  issues: read\n"),
            "env": ("\njobs:\n", "\nenv:\n  X: y\njobs:\n"),
            "step if": (step, step + "        if: github.event_name == 'pull_request'\n"),
            "step continue-on-error": (step, step + "        continue-on-error: true\n"),
            "or true": (run, run + " || true"),
            "expression": (run, run + " ${{ github.event.number }}"),
            "checkout ref": ("          persist-credentials: false\n",
                             "          persist-credentials: false\n          ref: ${{ github.head_ref }}\n"),
            "job if": ("    runs-on: ubuntu-latest\n", "    if: github.actor != 'x'\n    runs-on: ubuntu-latest\n"),
            "job needs": ("    runs-on: ubuntu-latest\n", "    needs: other\n    runs-on: ubuntu-latest\n"),
            "job name": ("    runs-on: ubuntu-latest\n", "    name: delivery-labels\n    runs-on: ubuntu-latest\n"),
            "job continue-on-error": ("    runs-on: ubuntu-latest\n", "    continue-on-error: true\n    runs-on: ubuntu-latest\n"),
            "push skip": ("    runs-on: ubuntu-latest\n", "    if: github.event_name != 'push'\n    runs-on: ubuntu-latest\n"),
            # #363 G6 F-1
            "custom shell": ("    shell: bash\n", "    shell: true {0}\n"),
            "no defaults": ("defaults:\n  run:\n    shell: bash\n", ""),
            "step shell": (step, step + "        shell: sh\n"),
            "self-hosted": ("    runs-on: ubuntu-latest\n", "    runs-on: self-hosted\n"),
            "runner list": ("    runs-on: ubuntu-latest\n", "    runs-on: [self-hosted, linux]\n"),
            "no timeout": ("    timeout-minutes: 5\n", ""),
            "other timeout": ("    timeout-minutes: 5\n", "    timeout-minutes: 360\n"),
        }
        for label, (old, new) in cases.items():
            with self.subTest(case=label):
                found = problems(self.rs, self.labels_wf(old, new))
                self.assertTrue(any(m.startswith(("M-1", "G4-80")) for m in found), f"{label}: {found}")

    def test_no_workflow_reads_labels_or_runs_on_pull_request_target(self):
        for name, text in self.wf.items():
            with self.subTest(workflow=name):
                self.assertNotRegex(text, r"\bpull_request_target\b")
                self.assertNotRegex(text, r"pull_request\.labels|event\.label\b|\.labels\.\*")

    def test_the_ci_concurrency_block_is_pinned(self):
        """#363 D1/D2 (G3 M-2): no label group any more (label events start no CI run); only pull_request runs are
        cancelled by a newer push, so a push run on main keeps its CodeQL and image scan. The label workflow has no
        concurrency block at all (#279, PR #280: a cancelled run could block the merge)."""
        block = self.wf["ci.yml"].split("\nconcurrency:\n", 1)[1].split("\n\n", 1)[0]
        self.assertEqual(block.splitlines(), [
            "  group: ci-${{ github.workflow }}-${{ github.event_name }}-${{ github.event.pull_request.number || "
            "github.ref }}",
            "  cancel-in-progress: ${{ github.event_name == 'pull_request' }}",
        ])
        self.assertNotRegex(self.wf[LABEL_WORKFLOW], r"(?m)^\s*concurrency\s*:")

    def test_labels_extra_is_release_pleases_only(self):
        """G-002 point 5 (#281, D-019): no other labels than the set and release-please's own."""
        project = json.loads((ROOT / ".claude" / "project.json").read_text(encoding="utf-8"))
        self.assertEqual(project["labels"]["extra"], ["autorelease: pending", "autorelease: tagged"])

    def test_g6_80_16_constant_false_and_empty_permissions(self):
        self.assertFlags("G4-80-04", wf=self.ci("visibility == 'public' &&", "visibility == 'public' && false &&"))
        self.assertFlags("G4-80-04", wf=self.ci("visibility == 'public' &&", "visibility == 'public' && 1 == 2 &&"))
        text = self.wf["ci.yml"]
        emptied = re.sub(r"\npermissions:\n(  .*\n)+", "\npermissions:\n", text, count=1)  # the whole block
        self.assertNotEqual(emptied, text)
        self.assertFlags("G4-80-06", wf={**self.wf, "ci.yml": emptied})


class PushSkipTests(RedHelpers, unittest.TestCase):
    """#363 D2 (G3 M-3, T-06, T-07): exactly seven jobs skip the push of a merge to main, by one exact plain
    condition; changes, codeql, image-scan and delivery-labels never do; push triggers on main alone."""
    BUILD_TEST = "\n  build-test:\n    runs-on: ubuntu-latest\n    needs: changes\n    if: github.event_name != 'push'\n"

    def test_the_real_skip_is_on_exactly_the_seven_jobs(self):
        wf = parse_workflow(self.wf["ci.yml"])
        carriers = {job for job, keys in wf["jobs"].items() if condition_text(keys.get("if")) == PUSH_SKIP}
        self.assertEqual(carriers, PUSH_SKIPPED)
        self.assertEqual(self.wf["ci.yml"].count("\n    if: github.event_name != 'push'\n"), 7)

    def test_a_different_condition_is_flagged(self):
        self.assertIn(self.BUILD_TEST, self.wf["ci.yml"])
        for cond in ("github.event_name != 'pull_request'", "github.event_name == 'push'", "github.event_name != 'Push'",
                     "${{ github.event_name != 'push' }}", "github.event_name != 'push' && github.actor != 'x'",
                     "github.event_name != 'push' || github.actor != 'x'", "always()"):
            with self.subTest(cond=cond):
                self.assertFlags("G4-80-04", wf=self.ci(self.BUILD_TEST, self.BUILD_TEST.replace(
                    "if: github.event_name != 'push'", "if: " + cond)))

    def test_the_skip_on_another_job_is_flagged(self):
        for job in ("changes", "image-scan"):
            with self.subTest(job=job):
                self.assertFlags("G4-80-04", wf=self.ci(f"\n  {job}:\n    runs-on: ubuntu-latest\n",
                                                        f"\n  {job}:\n    if: github.event_name != 'push'\n"
                                                        "    runs-on: ubuntu-latest\n"))
        # codeql already has an if: a second one is a repeated key, and the parser fails closed
        self.assertFlags("G4-80-04", wf=self.ci("\n  codeql:\n", "\n  codeql:\n    if: github.event_name != 'push'\n"))

    def test_a_dropped_skip_is_flagged(self):
        self.assertFlags("G4-80-04", wf=self.ci(self.BUILD_TEST, self.BUILD_TEST.replace(
            "    if: github.event_name != 'push'\n", "")))

    def test_a_wider_push_trigger_is_flagged(self):
        for new in ("  push:\n    branches: [main, 'release/*']\n", "  push:\n",
                    "  push:\n    branches-ignore: [gh-pages]\n", "  push:\n    branches: ['**']\n"):
            with self.subTest(new=new):
                self.assertFlags("T-07", wf=self.ci("  push:\n    branches: [main]\n", new))


class ParserTests(unittest.TestCase):
    def test_a_repeated_job_key_fails_closed(self):
        """#363 G2 D4: without this, a red case's second if: would be silently overwritten by the real one."""
        with self.assertRaises(WorkflowParseError):
            parse_workflow("on: push\njobs:\n  a:\n    if: x\n    runs-on: u\n    if: y\n")

    def test_reads_triggers_jobs_and_needs(self):
        wf = parse_workflow("name: x\non:\n  pull_request:\n  push:\n    branches: [main]\njobs:\n  a:\n    runs-on: u\n"
                            "  b:\n    needs: [a]\n    if: always()\n  c:\n    needs:\n      - a\n      - b\n")
        self.assertEqual(set(wf["on"]), {"pull_request", "push"})
        self.assertEqual(needs_of(wf["jobs"]["b"]), ["a"])
        self.assertEqual(needs_of(wf["jobs"]["c"]), ["a", "b"])
        self.assertEqual(wf["jobs"]["b"]["if"], "always()")
        commented = parse_workflow("on: [pull_request]\njobs:\n  # a comment between jobs: and the first job\n  a:\n"
                                   "    # and one inside a job\n    runs-on: u\n")
        self.assertEqual(set(commented["jobs"]), {"a"})

    def test_flow_triggers_and_fail_closed_forms(self):
        self.assertEqual(set(parse_workflow("on: [push, pull_request]\njobs:\n  a:\n    runs-on: u\n")["on"]),
                         {"push", "pull_request"})
        for bad in ("on: push\njobs: {a: {runs-on: u}}\n", "on: push\njobs:\n  a: *x\n", "on: push\njobs:\n  a:\n    <<: *d\n",
                    "on: push\n", "jobs:\n  a:\n    runs-on: u\n"):
            with self.subTest(bad=bad), self.assertRaises(WorkflowParseError):
                parse_workflow(bad)


if __name__ == "__main__":
    unittest.main()
