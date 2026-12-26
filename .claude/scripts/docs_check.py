#!/usr/bin/env python3
"""Check the documentation set that the solution-overview skill writes (`/solution-overview docs`; issue #75 item 13).

Usage (from the repository root):
  python .claude/scripts/docs_check.py --preflight   the root only: run before the skill writes anything
  python .claude/scripts/docs_check.py               the root and the set the skill wrote
Exit 0 = ok; 1 = problems (each printed); 2 = .claude/project.json or .claude/boundaries.json cannot be used.

The root is `docs_set.root` in .claude/project.json, or `.local.docs/handbook`. Its first segment decides the mode:
exactly `.local.docs` is local mode (git ignores the root and tracks nothing in it; old revisions in `_archive/`),
every other root is committed mode (no `_archive/`, no HTML, "Approved by" holds `owner` and a date, never a name,
and no IP address, email address or machine path in a document).

The root: never mixed with a gate owner's write lane, the gate manifests' folder, the usage capture folder, a folder
the secret guard blocks or a reference folder, and reached through no link or junction (`_claudecfg.py`, one rule for
the loader, lint and this check).

The set: `README.md` at the root is the index. Its "Documents" table holds one row per template, or per component
and per service: the document's link and `current`, or no link and `not applicable: <reason>; approved: <approver>
YYYY-MM-DD` (the owner's approval; `owner` in committed mode, `pending` never passes). Each document opens with the
header table, holds the "What changed" callout, a "Start here" section and at least one `Sources:` line, keeps no
template text (`<Project>`, `YYYY-MM-DD`, an HTML comment), holds no raw invisible character and no line over 4000
characters, and links only to
documents of the set that exist, and to their headings. No file of the set is left out of the index.

It judges form, never truth: that a section exists says nothing about whether its content is right. Only the names
the set may hold are read (the root's `*.md`, `specs/*.md`, `runbooks/*.md`), each as a regular file, never through a
link; git runs only in local mode, to ask whether it ignores the root and tracks nothing in it.
"""
from __future__ import annotations

import sys

if sys.version_info < (3, 12):  # an older interpreter stops here with a clear message, not a traceback
    sys.stderr.write("norma: this needs Python 3.12 or newer, found %d.%d; fix the interpreter on PATH.\n" % sys.version_info[:2])
    sys.exit(2)

import argparse
import datetime
import importlib.util
import os
import re
import stat
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SELF = Path(__file__).resolve()


def _load(name: str, path: Path):
    """A sibling module from its source file, never from bytecode in __pycache__; one module object per file."""
    module = sys.modules.get(name)
    if module is not None and Path(getattr(module, "__file__", "") or "").resolve() == path:
        return module
    module = importlib.util.module_from_spec(importlib.util.spec_from_file_location(name, path))
    sys.modules[name] = module
    exec(compile(path.read_bytes(), str(path), "exec"), module.__dict__)  # noqa: S102
    return module


claudecfg = _load("_claudecfg", SELF.parent / "_claudecfg.py")
hooklib = _load("_hooklib", SELF.parents[1] / "hooks" / "_hooklib.py")
literals = _load("_norma_literals", SELF.parent / "literals.py")

# template: (the document's path rule, one per set or many)
TEMPLATES = {
    "solution-architecture": (re.compile(r"solution-architecture\.md"), False),
    "adr-register": (re.compile(r"adr-register\.md"), False),
    "technical-spec": (re.compile(r"specs/[a-z0-9][a-z0-9-]{0,59}\.md"), True),
    "service-runbook": (re.compile(r"runbooks/[a-z0-9][a-z0-9-]{0,59}\.md"), True),
    "functional-requirements": (re.compile(r"functional-requirements\.md"), False),
    "user-guide": (re.compile(r"user-guide\.md"), False),
    "release-notes": (re.compile(r"release-notes\.md"), False),
    "glossary": (re.compile(r"glossary\.md"), False),
}
INDEX = "README.md"
WRITTEN_BY = "Claude (solution-overview skill)"
HEADER = ("Version", "Revision", "Date", "Describes", "Source commit", "Written by", "Approved by", "Supersedes")
CALLOUT = "> **What changed since the previous version:**"
MAX_BYTES = 2_000_000
PUBLIC_CLASSES = ("ipv4", "ipv6", "email", "machine")  # committed mode; a foreign id is the project's own there
DATE = r"\d{4}-\d{2}-\d{2}"
APPROVAL = re.compile(rf"(?P<approver>.{{1,60}}) (?P<date>{DATE})")
APPROVER = re.compile(r"[A-Za-z][A-Za-z .'-]{0,59}")
# bounded, so a crafted line is read in linear time (the security review of issue #75 item 13)
LINK = re.compile(r"\[[^\]\n]{0,500}\]\(([^)\s]{1,500})\)")
MAX_CELL = 1000
BACKTICKS = re.compile(r"`+")
# a fence opener: three or more backticks or tildes; a backtick fence's info string holds no backtick (CommonMark)
FENCE_OPEN = re.compile(r"^ {0,3}(`{3,}(?=[^`]*$)|~{3,})")
COMMENT = "<!--"


def blank_code_spans(line: str) -> str:
    """The line with every inline code span blanked, as CommonMark reads them: a backtick run opens a span that the
    next run of exactly the same length closes; an opener with no such run is literal text. One pass over the runs,
    so a crafted line costs linear time (the release review of issue #75)."""
    runs = [(m.start(), m.end()) for m in BACKTICKS.finditer(line)]
    closer: list[int | None] = [None] * len(runs)
    last: dict[int, int] = {}
    for k in range(len(runs) - 1, -1, -1):  # the next run of the same length, for every run
        width = runs[k][1] - runs[k][0]
        closer[k] = last.get(width)
        last[width] = k
    out, k = list(line), 0
    while k < len(runs):
        j = closer[k]
        if j is None:
            k += 1
            continue
        out[runs[k][0]:runs[j][1]] = " " * (runs[j][1] - runs[k][0])
        k = j + 1
    return "".join(out)


def prose_lines(text: str) -> list[str]:
    """The text's lines with every fenced block and inline code span blanked: what Markdown shows as code is an
    example, so an HTML comment or a link there is never a template comment or a link between documents (the
    documentation set's first run, issue #75). Line numbers stay as they are."""
    out, fence = [], None
    for line in text.split("\n"):
        if fence is not None:
            out.append("")
            # it closes on the same character, at least as many, with nothing but spaces after them
            if re.fullmatch(r" {0,3}" + re.escape(fence[0]) + "{" + str(len(fence)) + r",}[ \t]*", line):
                fence = None
            continue
        if (m := FENCE_OPEN.match(line)) is not None:
            fence = m.group(1)
            out.append("")
            continue
        # a line past MAX_LINE is reported on its own and keeps its raw text, so no crafted line slows the check
        out.append(line if len(line) > MAX_LINE else blank_code_spans(line))
    return out


def leftover_problems(where: str, text: str) -> list[str]:
    """Template text: a placeholder anywhere, and an HTML comment outside code."""
    problems = []
    for number, (line, prose) in enumerate(zip(text.split("\n"), prose_lines(text)), start=1):
        found = [m.group() for m in LEFTOVER.finditer(line) if m.group() != COMMENT]
        if COMMENT in prose:
            found.append(COMMENT)
        if found:
            problems.append(f"{where}:{number}: holds template text ({found[0]})")
    return problems
# a line longer than this is a problem, never scanned for links: the scan stays fast on any document (the
# security re-check of issue #75 item 13)
MAX_LINE = 4000
LEFTOVER = re.compile(r"<Project>|YYYY-MM-DD|<!--|<(?:component|service|release|date of the release|short commit|"
                      r"project and release or phase|path\[:line-range\]|local or committed)>")
ARCHIVE_NAME = re.compile(r"(?:[a-z0-9-]+__)?[a-z0-9-]+-v[1-9]\d*-r[1-9]\d*\.(?:md|html)")


def _real_date(text: str) -> bool:
    try:
        datetime.date.fromisoformat(text)
    except ValueError:
        return False
    return True


def _cells(line: str) -> list[str]:
    return [cell.strip() for cell in line.strip().strip("|").split("|")]


def anchor(heading: str) -> str:
    """GitHub's anchor for a heading: lower case, punctuation removed, spaces as hyphens."""
    return re.sub(r"[^\w\- ]", "", heading.strip().lower()).replace(" ", "-")


def root_problems(project: dict, boundaries: dict) -> tuple[str, list[str]]:
    """(the root, why it cannot be used): the rules of the loader, lint and the disk, the default root included."""
    root = claudecfg.docs_root(project)
    found = [p for p in (claudecfg.docs_root_shape_problem(root, project),
                         claudecfg.docs_root_gate_problem(root, boundaries),
                         claudecfg.docs_root_disk_problem(root, ROOT)) if p]
    return root, [f"docs_set.root {root} {p}" for p in found]


def _git(*args: str) -> subprocess.CompletedProcess | None:
    try:
        env = dict(os.environ, GIT_TERMINAL_PROMPT="0", GIT_NO_LAZY_FETCH="1")
        for name in ("GIT_LITERAL_PATHSPECS", "GIT_GLOB_PATHSPECS", "GIT_NOGLOB_PATHSPECS", "GIT_ICASE_PATHSPECS"):
            env.pop(name, None)
        return subprocess.run([claudecfg.trusted_program("git", ROOT), *args], cwd=ROOT, capture_output=True,
                              stdin=subprocess.DEVNULL, env=env, timeout=60, check=False)
    except (OSError, subprocess.TimeoutExpired, FileNotFoundError):
        return None


def local_mode_problems(root: str) -> list[str]:
    """Local mode: git ignores the root and tracks nothing in it, so no document reaches a commit."""
    ignored = _git("check-ignore", "-q", f"{root}/probe")
    if ignored is None or ignored.returncode not in (0, 1):
        return [f"git could not be asked whether it ignores {root}/"]
    problems = [] if ignored.returncode == 0 else [f"git does not ignore {root}/; add /{root.split('/')[0]}/ to the "
                                                   "clone's exclude file (the skill's step 2)"]
    tracked = _git("ls-files", "-z", "--", f":(literal){root}")
    if tracked is None or tracked.returncode != 0:
        problems.append(f"git could not list the files it tracks in {root}/")
    elif tracked.stdout.strip(b"\0"):
        problems.append(f"git tracks files in {root}/; local documents must never reach a commit")
    return problems


def _entries(folder: Path) -> list[str]:
    """A folder's names; none when it is missing or cannot be listed (the root check refuses a link, a junction or a
    file in its place)."""
    try:
        return sorted(os.listdir(folder))
    except OSError:
        return []


def not_applicable(status: str) -> tuple[str, str, str] | None:
    """(reason, approver, date) of `not applicable: <reason>; approved: <approver> YYYY-MM-DD`, or None."""
    prefix = "not applicable: "
    if len(status) > MAX_CELL or not status.startswith(prefix) or "; approved: " not in status:
        return None
    reason, _, approval = status[len(prefix):].rpartition("; approved: ")
    m = APPROVAL.fullmatch(approval)
    return (reason, m["approver"], m["date"]) if reason.strip() and m else None


def _read(path: Path) -> str | None:
    """A regular file's text, never through a link; None when it is not one, is too large or is not UTF-8."""
    try:
        info = os.lstat(path)
        if not stat.S_ISREG(info.st_mode) or info.st_size > MAX_BYTES:
            return None
        return path.read_bytes().decode("utf-8")
    except (OSError, UnicodeDecodeError):
        return None


def index_rows(text: str) -> list[list[str]] | None:
    """The rows of the index's "Documents" table (template, document, status, version, revision), or None."""
    lines = text.splitlines()
    try:
        start = lines.index("## Documents")
    except ValueError:
        return None
    table = [line for line in lines[start + 1:] if line.startswith("|")]
    if len(table) < 2 or _cells(table[0])[:5] != ["Template", "Document", "Status", "Version", "Revision"]:
        return None
    rows = []
    for line in lines[lines.index(table[0], start) + 2:]:
        if not line.startswith("|"):
            break
        rows.append(_cells(line))
    return rows


def header(text: str) -> dict[str, str] | None:
    """The header table's one row, by column name, or None when the document does not open with it."""
    lines = [line for line in text.splitlines() if line.strip()]
    if len(lines) < 4 or not lines[0].startswith("# ") or tuple(_cells(lines[1])) != HEADER:
        return None
    row = _cells(lines[3])
    return dict(zip(HEADER, row)) if len(row) == len(HEADER) else None


def header_problems(rel: str, row: dict[str, str], mode: str) -> list[str]:
    problems = []
    for key in ("Version", "Revision"):
        if not re.fullmatch(r"[1-9]\d*", row[key]):
            problems.append(f"{rel}: the header's {key} must be a whole number from 1")
    if not (re.fullmatch(DATE, row["Date"]) and _real_date(row["Date"])):
        problems.append(f"{rel}: the header's Date must be a real date, YYYY-MM-DD")
    if not row["Describes"]:
        problems.append(f"{rel}: the header must say which release or phase it describes")
    if not re.fullmatch(r"`[0-9a-f]{7,40}`", row["Source commit"]):
        problems.append(f"{rel}: the header's Source commit must be a commit id of 7 to 40 hex digits in backticks")
    if row["Written by"] != WRITTEN_BY:
        problems.append(f"{rel}: the header's Written by must be {WRITTEN_BY}")
    approved = row["Approved by"]
    if approved != "pending":
        m = re.fullmatch(rf"(?P<who>.+?),? (?P<date>{DATE})", approved)
        if m is None or not _real_date(m["date"]) or not APPROVER.fullmatch(m["who"]):
            problems.append(f"{rel}: the header's Approved by must be pending, or the approver and a date")
        elif mode == "committed" and m["who"] != "owner":
            problems.append(f"{rel}: in committed mode Approved by holds the role owner and a date, never a name")
    supersedes = row["Supersedes"]
    if supersedes != "none":
        local = re.fullmatch(r"\[[^\]]+\]\((?:\.\./)*_archive/[^)\s]+\)", supersedes)
        committed = re.fullmatch(r"`[0-9a-f]{7,40}`", supersedes)
        if (mode == "local" and not local) or (mode == "committed" and not committed):
            problems.append(f"{rel}: the header's Supersedes must be none, or "
                            + ("a link into _archive/" if mode == "local" else "the previous revision's commit"))
    return problems


def document_problems(rel: str, text: str, mode: str) -> list[str]:
    problems = []
    row = header(text)
    if row is None:
        problems.append(f"{rel}: does not open with the title and the header table ({' | '.join(HEADER)})")
    else:
        problems += header_problems(rel, row, mode)
    lines = text.splitlines()
    if not any(line.startswith(CALLOUT) for line in lines):
        problems.append(f"{rel}: has no '{CALLOUT}' callout")
    if "## Start here" not in lines:
        problems.append(f"{rel}: has no '## Start here' section")
    if not any(line.startswith("Sources: ") for line in lines):
        problems.append(f"{rel}: has no 'Sources:' line")
    problems += leftover_problems(rel, text)
    if (at := claudecfg.invisible_at(text)) is not None:
        problems.append(f"{rel}:{text.count(chr(10), 0, at) + 1}: holds a raw invisible or bidirectional character")
    if mode == "committed":
        for number, line in enumerate(lines, start=1):
            for name in PUBLIC_CLASSES:
                if literals.PATTERNS[name].search(line):
                    problems.append(f"{rel}:{number}: holds a literal of the class {name}; committed documents use a "
                                    "placeholder (rule 6)")
    return problems


def link_problems(rel: str, text: str, documents: dict[str, str]) -> list[str]:
    """Links between the set's documents resolve, lexically, to a document of the set and to one of its headings;
    a link that leaves the set or names a scheme is not judged, and no link is ever opened."""
    problems = []
    folder = rel.rsplit("/", 1)[0] if "/" in rel else ""
    long_lines = [number for number, line in enumerate(text.splitlines(), start=1) if len(line) > MAX_LINE]
    problems += [f"{rel}:{number}: is longer than {MAX_LINE} characters; break it into shorter lines"
                 for number in long_lines[:3]]
    text = "\n".join(line for line in text.splitlines() if len(line) <= MAX_LINE)
    for target in LINK.findall("\n".join(prose_lines(text))):
        if re.match(r"[a-z][a-z0-9+.-]*:", target, re.IGNORECASE):
            continue
        path, _, fragment = target.partition("#")
        if path:
            parts = [p for p in (folder.split("/") if folder else []) + path.split("/") if p not in ("", ".")]
            resolved: list[str] = []
            for part in parts:
                if part == "..":
                    if not resolved:
                        resolved = ["..", "outside"]
                        break
                    resolved.pop()
                else:
                    resolved.append(part)
            name = "/".join(resolved)
            if resolved[:1] == [".."] or name.startswith("_archive/"):
                continue  # outside the set, or an archived revision
            if name not in documents:
                problems.append(f"{rel}: links to {path}, which is not a document of the set")
                continue
        else:
            name = rel
        if fragment and fragment not in {anchor(line.lstrip("#")) for line in documents[name].splitlines()
                                         if line.startswith("#")}:
            problems.append(f"{rel}: links to #{fragment} in {name}, which has no such heading")
    return problems


def set_problems(root: str, mode: str, boundaries: dict) -> tuple[list[str], int]:
    """(problems, documents checked) for the set the skill wrote."""
    base = ROOT / root
    if not os.path.isdir(base):
        return [f"{root}/ does not exist; the set has not been written"], 0
    index = _read(base / INDEX)
    if index is None:
        return [f"{root}/{INDEX}: the set's index is missing, not a regular file, or not UTF-8"], 0
    rows = index_rows(index)
    if rows is None:
        return [f"{root}/{INDEX}: has no '## Documents' table with the columns Template, Document, Status, Version, "
                "Revision"], 0
    problems: list[str] = []
    seen: dict[str, list[str]] = {name: [] for name in TEMPLATES}
    listed: dict[str, tuple[str, str]] = {}
    for number, row in enumerate(rows, start=1):
        where = f"{root}/{INDEX}: Documents row {number}"
        if len(row) != 5 or row[0] not in TEMPLATES:
            problems.append(f"{where}: needs five cells and a template of the set ({', '.join(TEMPLATES)})")
            continue
        template, document, status, version, revision = row
        seen[template].append(status)
        if status == "current":
            m = re.fullmatch(r"\[[^\]]*\]\(([^)\s]+)\)", document)
            rule, _ = TEMPLATES[template]
            if m is None or not rule.fullmatch(m.group(1)):
                problems.append(f"{where}: a current document is a link to its path ({rule.pattern})")
            elif m.group(1) in listed:
                problems.append(f"{where}: lists {m.group(1)} twice")
            else:
                listed[m.group(1)] = (version, revision)
        elif (parsed := not_applicable(status)) is not None:
            _, approver, approved_on = parsed
            if document not in ("", "-"):
                problems.append(f"{where}: a template that does not apply names no document")
            if approver == "pending" or not APPROVER.fullmatch(approver) or not _real_date(approved_on):
                problems.append(f"{where}: not applicable needs the owner's approval: 'approved: <approver> "
                                "YYYY-MM-DD', never pending")
            elif mode == "committed" and approver != "owner":
                problems.append(f"{where}: in committed mode the approval names the role owner, never a person")
        else:
            problems.append(f"{where}: the status is 'current', or 'not applicable: <reason>; approved: <approver> "
                            "YYYY-MM-DD'")
    for template, statuses in seen.items():
        if not statuses:
            problems.append(f"{root}/{INDEX}: has no row for the template {template}")
        elif len(statuses) > 1 and any(s != "current" for s in statuses):
            problems.append(f"{root}/{INDEX}: the template {template} is both written and not applicable")
    # every file the set may hold is listed, and nothing else of the set's kinds is there
    present = [n for n in _entries(base) if n.endswith(".md") and n != INDEX]
    present += [f"{sub}/{n}" for sub in ("specs", "runbooks") for n in _entries(base / sub) if n.endswith(".md")]
    for name in present:
        if name not in listed:
            problems.append(f"{root}/{name}: is not listed in the index")
    written = [INDEX, *present, *(n for n in listed if n not in present)]
    written += [n for n in _entries(base) if n.endswith(".html")]
    written += [f"{sub}/{n}" for sub in ("specs", "runbooks", "_archive") for n in _entries(base / sub)]
    for name in dict.fromkeys(written):
        if problem := claudecfg.docs_path_gate_problem(f"{root}/{name}", boundaries):
            problems.append(f"{root}/{name}: {problem}")
    if mode == "committed":
        for name in _entries(base) + [f"{sub}/{n}" for sub in ("specs", "runbooks") for n in _entries(base / sub)]:
            if name.endswith(".html"):
                problems.append(f"{root}/{name}: committed mode writes no HTML (owner's decision on issue #75 item 13)")
    archive = base / "_archive"
    if mode == "committed" and os.path.lexists(archive):
        problems.append(f"{root}/_archive/: committed mode keeps no archive; git history holds old revisions")
    for name in _entries(archive) if mode == "local" else []:
        if not ARCHIVE_NAME.fullmatch(name):
            problems.append(f"{root}/_archive/{name}: is not an archived revision's name (<document>-v<n>-r<n>)")
    documents: dict[str, str] = {INDEX: index}
    for name in listed:
        text = _read(base / name)
        if text is None:
            problems.append(f"{root}/{name}: is listed but missing, not a regular file, too large or not UTF-8")
        else:
            documents[name] = text
    for name, text in documents.items():
        if name == INDEX:
            continue
        problems += [f"{root}/{p}" for p in document_problems(name, text, mode)]
        row = header(text)
        if row is not None and (row["Version"], row["Revision"]) != listed[name]:
            problems.append(f"{root}/{name}: the index lists version {listed[name][0]} revision {listed[name][1]}, "
                            f"the header {row['Version']} and {row['Revision']}")
    for name, text in documents.items():
        problems += [f"{root}/{p}" for p in link_problems(name, text, documents)]
    problems += leftover_problems(f"{root}/{INDEX}", index)
    if (at := claudecfg.invisible_at(index)) is not None:
        problems.append(f"{root}/{INDEX}:{index.count(chr(10), 0, at) + 1}: holds a raw invisible or bidirectional "
                        "character")
    if mode == "committed":
        for number, line in enumerate(index.splitlines(), start=1):
            for name in PUBLIC_CLASSES:
                if literals.PATTERNS[name].search(line):
                    problems.append(f"{root}/{INDEX}:{number}: holds a literal of the class {name}")
    return problems, len(documents) - 1


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--preflight", action="store_true", help="check the root only, before anything is written")
    args = parser.parse_args(argv)
    try:
        project = claudecfg.load_project(ROOT / ".claude" / "project.json")
        boundaries = hooklib.parse_boundaries((ROOT / ".claude" / "boundaries.json").read_text(encoding="utf-8-sig"))
    except claudecfg.ProjectConfigError as exc:
        print(f"docs_check: {exc}; run python .claude/scripts/lint.py", file=sys.stderr)
        return 2
    except (OSError, ValueError, RecursionError, hooklib.ConfigError) as exc:
        print(f"docs_check: .claude/boundaries.json cannot be used ({type(exc).__name__}); run python "
              ".claude/scripts/lint.py", file=sys.stderr)
        return 2
    root, problems = root_problems(project, boundaries)
    mode = claudecfg.docs_mode(root)
    if not problems and mode == "local" and not args.preflight:
        problems += local_mode_problems(root)
    count = 0
    if not problems and not args.preflight:
        problems, count = set_problems(root, mode, boundaries)
    for problem in problems:
        print(f"docs_check: {hooklib.printable(problem, 400)}")
    if problems:
        print(f"docs_check: {len(problems)} problem(s)")
        return 1
    print(f"docs_check: ok ({root}, {mode} mode" + (")" if args.preflight else f", {count} documents)"))
    return 0


if __name__ == "__main__":
    for _stream in (sys.stdout, sys.stderr):  # UTF-8 whatever the console code page (issue #75 item 1)
        if hasattr(_stream, "reconfigure"):
            _stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main(sys.argv[1:]))
