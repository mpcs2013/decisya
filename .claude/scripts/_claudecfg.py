"""Shared parsing for lint.py and roster.py, and the one
loader of the project facts in .claude/project.json for the hooks and scripts.

Standard library only; no import-time side effects beyond constants and re.compile.
The project loader has no defaults, no cache and no environment: a missing, unreadable, malformed
or wrong-type file raises ProjectConfigError, whose text names the file, the key path and the
expected type but never a value from the file.
"""
from __future__ import annotations

import json
import os
import re
import stat
import unicodedata
from pathlib import Path

SKILL_REF = re.compile(r"`([a-z0-9][a-z0-9-]*)` skill|\bskill `([a-z0-9][a-z0-9-]*)`|\bthe `([a-z0-9][a-z0-9-]*)`\s+skill")


def parse_frontmatter(text: str) -> tuple[dict[str, str], int, list[tuple[int, str]]]:
    """(key/value pairs, index of the first body line, [(line, problem)]). The rules match what
    Claude Code's YAML loader rejects: unquoted values containing ': ' or starting with a YAML
    indicator, malformed or unclosed quotes, block lists (a line that is not 'key: value')."""
    lines = text.splitlines()
    problems: list[tuple[int, str]] = []
    if not lines or lines[0] != "---":
        return {}, 0, [(1, "missing frontmatter (--- on line 1)")]
    data: dict[str, str] = {}
    for i, line in enumerate(lines[1:], start=2):
        if line == "---":
            return data, i, problems
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        m = re.match(r"^([A-Za-z][\w-]*):\s*(.*)$", line)
        if not m:
            problems.append((i, f"frontmatter line is not 'key: value': {line[:60]}"))
            continue
        key, value = m.groups()
        if value.startswith('"'):
            try:
                value = json.loads(value)
            except json.JSONDecodeError:
                problems.append((i, f"'{key}' is a malformed double-quoted string"))
        elif value.startswith("'"):
            if not value.endswith("'"):
                problems.append((i, f"'{key}' single-quoted string is not closed"))
            value = value[1:-1].replace("''", "'")
        elif ": " in value or value.endswith(":") or value[:1] in "[{&*!|>%@`":
            problems.append((i, f"'{key}' value must be quoted (contains ': ' or a YAML indicator; the file would fail to load)"))
        data[key] = value
    problems.append((1, "frontmatter is not closed with ---"))
    return data, 0, problems


def skill_refs(body: str) -> list[str]:
    """Skill names referenced in a text, in order of first appearance, deduplicated."""
    seen: list[str] = []
    for m in SKILL_REF.finditer(body):
        name = next(g for g in m.groups() if g)
        if name not in seen:
            seen.append(name)
    return seen


# --- the project layer, .claude/project.json ---
PROJECT_REL = ".claude/project.json"
PROJECT_MAX_BYTES = 65536
PROJECT_MAX_DEPTH = 16
# C0/C1 controls, zero-width and bidi characters, BOM: the same class as _hooklib._BAD_CHARS.
_BAD_CHARS = re.compile("[\x00-\x1f\x7f-\x9f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]")
_REL_PATH = re.compile(r"[A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)*")
_FOLDER = re.compile(r"\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+")
_PROJECT_ID = re.compile(r"GL-[0-9]{4}")  # the tracking project's id, as the capture format 1.0.0 requires
_PACK_NAME = re.compile(r"[a-z][a-z0-9-]{0,29}")
_ENV_NAME = re.compile(r"[A-Z][A-Z0-9_]{0,63}")
PACK_MAX_BYTES = 16384
PACK_MAX_KEYS = 20
PACK_KINDS = ("string", "string_list", "pairs", "object", "env_name")
PACK_TOP_KEYS = {"schema", "name", "keys", "agent_tools", "prepush_steps", "prepush_env", "allowed_options", "allowed_verbs",
                 "lint_patterns"}
_NAME = re.compile(r"[a-z][a-z0-9-]{0,39}")
_TAG = re.compile(r"[a-z][a-z0-9-]{0,30}")
_BOT_BRANCH = re.compile(r"[a-z][a-z0-9-]{0,30}/")  # a bot's branch prefix, such as dependabot/
_BOT_LOGIN = re.compile(r"[A-Za-z0-9][A-Za-z0-9-]{0,38}\[bot\]")  # a GitHub App bot login, such as dependabot[bot]
# the delivery label set (ADR 0007): exactly one kind: and one phase: label on every issue and the pull requests
# that serve it; a project adopts it with the `labels` section of project.json
LABEL_KINDS = ("feature", "fix", "rework", "tooling", "docs")
PHASE_LABEL = re.compile(r"phase:([0-9]{1,3}(?:\.[0-9]{1,3})?)")  # phase:1, or phase:0.4 for a release milestone
_EXTRA_LABEL = re.compile(r"[ -~]{1,50}")  # a label GitHub or a tool sets, such as dependencies
# a person who may approve a skipped gate: precomposed (NFC) letters, joined by one or two of space . ' -; combining
# marks are refused, so a name in a script that needs them is written without them or not at all
_APPROVER = re.compile(r"[^\W\d_]+(?:[ .'-]{1,2}[^\W\d_]+)*\.?")
# the word `gates.py init` writes before anyone approves; as a name it would approve every skip
_APPROVER_PLACEHOLDER = "pending"
_TOOL = re.compile(r"[A-Za-z0-9][A-Za-z0-9 .+#-]{0,39}")
_INLINE_FLAG = re.compile(r"\(\?[aiLmsux-]+[:)]|\(\?#")
# a back-reference, named group or conditional in one item would point at another item's
# group once the items are joined, so a valid-looking item could silently never match.
_GROUP_REFERENCE = re.compile(r"\\[1-9]|\\g<|\(\?P<|\(\?P=|\(\?\(")
# a path-class item is anchored and matches none of these (no catch-all).
_PATH_CLASS_PROBES = ("", "x", "x/y", "x/y.z", "zz/zz9.zz9")
_TYPE_NAMES = {bool: "a boolean", int: "an integer", float: "a number", str: "a string", list: "an array",
               dict: "an object", type(None): "null"}


class ProgramNotFound(FileNotFoundError):
    """A program the scripts start was not found where it may be trusted. A FileNotFoundError, so every caller that
    already handles a missing program (OSError) handles this one the same way."""


def inside_repository(path: Path, repo: Path) -> bool:
    """Whether a found program lies in the repository, by its resolved path or by file identity with the repository
    folder or any folder above it (a junction, a link, an 8.3 or UNC alias). When that cannot be told, it counts as
    inside: the lookup fails closed."""
    try:
        resolved = path.resolve()
    except (OSError, RuntimeError, ValueError):
        return True
    if resolved == repo or resolved.is_relative_to(repo):
        return True
    for folder in (resolved, *resolved.parents):
        try:
            if os.path.samefile(folder, repo):
                return True
        except OSError:
            continue
    return False


# Characters a reviewer cannot see, or that reorder what is shown (issue #64 item 20 and its security review): every
# format (Cf: zero-width, bidirectional controls, tag characters) and control (Cc) character but tab, line feed and
# carriage return, the line and paragraph separators, private-use characters (Co), the variation selectors (the
# Mongolian ones too), and the letters that show nothing (combining grapheme joiner, the Hangul fillers, the Khmer
# inherent vowels). Unassigned code points are left to the packs: Python's Unicode data lags behind, so a newly
# assigned character in a project's own text would read as unassigned. Code points, so no such character is written
# in this file.
_INVISIBLE_POINTS = frozenset((0x034F, 0x115F, 0x1160, 0x17B4, 0x17B5, 0x180F, 0x3164, 0xFFA0))
_INVISIBLE_RANGES = ((0x180B, 0x180D), (0xFE00, 0xFE0F), (0xE0000, 0xE007F), (0xE0100, 0xE01EF))


# Every character but tab, line feed, carriage return and printable ASCII: only these can be invisible, so the rule
# below runs on them alone (issue #75 item 7: lint spent most of its time testing ordinary ASCII text one character
# at a time). An ASCII character found here is a control character, always invisible.
_CANDIDATE = re.compile(r"[^\t\n\r\x20-\x7e]")


def _invisible(ch: str) -> bool:
    point = ord(ch)
    return (unicodedata.category(ch) in ("Cf", "Cc", "Co", "Zl", "Zp") or point in _INVISIBLE_POINTS
            or any(low <= point <= high for low, high in _INVISIBLE_RANGES))


def invisible_at(text: str) -> int | None:
    """The index of the first character in `text` a reviewer cannot see, or None. Lint and roster use it. The intake,
    status and planning packs keep their own, stricter rule for the text values they read (unassigned and surrogate
    code points refused too), with this function's added code points copied in."""
    for match in _CANDIDATE.finditer(text):
        if _invisible(match.group()):
            return match.start()
    return None


# a Windows PATH entry is taken only when it names its drive and its root, `C:\...`: `\tools` (rooted, no drive) means
# that folder on whatever drive is current, and Python 3.12's os.path.isabs accepts it (issue #64 item 17)
_DRIVE_ROOTED = re.compile(r"[A-Za-z]:[\\/]")
_GIT_FILE_BYTES = 4096  # git's own pointer files (.git, commondir, worktrees/*/gitdir) hold one path
_GIT_CONFIG_BYTES = 65536


def _git_file(path: Path) -> str | None:
    """The first line of one of git's small pointer files, or None when it cannot be read as one."""
    try:
        with open(path, "rb") as fh:
            raw = fh.read(_GIT_FILE_BYTES + 1)
        if len(raw) > _GIT_FILE_BYTES:
            return None
        text = raw.decode("utf-8").strip()
    except (OSError, UnicodeDecodeError):
        return None
    return text.splitlines()[0].strip() if text else None


def _git_core_setting(common: Path, key: str) -> str | None:
    """`core.<key>` from a repository's own config file (the last value, as git takes it, quotes removed), or None when
    the file cannot be read or does not set it. Included files are not read."""
    try:
        with open(common / "config", "rb") as fh:
            raw = fh.read(_GIT_CONFIG_BYTES + 1)
        if len(raw) > _GIT_CONFIG_BYTES:
            return None
        text = raw.decode("utf-8")
    except (OSError, UnicodeDecodeError):
        return None
    section, value = None, None
    for line in text.splitlines():
        line = line.strip()
        if line.startswith("["):
            section = line[1:line.find("]")].strip().lower() if "]" in line else None
        elif section == "core" and "=" in line:
            name, _, setting = line.partition("=")
            if name.strip().lower() == key:
                value = setting.strip().strip('"')
    return value


def worktree_roots(root: Path | str) -> list[Path] | None:
    """`root` and every other checkout of the same repository: the main checkout and each linked worktree, read from
    git's own files (`.git`, `commondir`, `worktrees/*/gitdir`, the repository's config), never by running git, since
    this decides which git may run (issue #64 item 18). A relative path in one of them is taken from that file's own
    folder, as git takes it. None when a checkout cannot be told, so the caller refuses: a pointer file that cannot be
    read, or a linked worktree whose main checkout is neither the parent of a `.git` folder, nor named by
    core.worktree, nor absent (core.bare). Outside a git checkout, `root` alone."""
    root = Path(root)
    roots = [root]
    dotgit = root / ".git"
    try:
        if dotgit.is_dir():
            common, main_known = dotgit.resolve(), True
        elif dotgit.is_file():
            pointer = _git_file(dotgit)
            target = pointer[len("gitdir:"):].strip() if pointer and pointer.startswith("gitdir:") else ""
            if not target:  # no pointer, or an empty one, which would name the checkout itself
                return None
            gitdir = Path(target)
            gitdir = (gitdir if gitdir.is_absolute() else root / gitdir).resolve()
            if os.path.lexists(gitdir / "commondir"):  # a linked worktree
                common_rel = _git_file(gitdir / "commondir")
                if not common_rel:
                    return None
                common = Path(common_rel)
                common, main_known = (common if common.is_absolute() else gitdir / common).resolve(), False
            else:  # the main checkout of a repository kept elsewhere (a separate git folder, a submodule)
                common, main_known = gitdir, True
        elif os.path.lexists(dotgit):
            return None
        else:
            return roots
        if not main_known:
            if common.name == ".git":
                roots.append(common.parent)
            elif (_git_core_setting(common, "bare") or "").lower() != "true":
                tree = _git_core_setting(common, "worktree")
                if not tree:
                    return None
                roots.append((Path(tree) if Path(tree).is_absolute() else common / tree).resolve())
        worktrees = common / "worktrees"
        if worktrees.is_dir():
            for entry in sorted(worktrees.iterdir()):
                pointer = _git_file(entry / "gitdir")
                if not pointer:
                    return None
                path = Path(pointer)
                path = (path if path.is_absolute() else entry / path).resolve()
                if path.name != ".git":
                    return None
                roots.append(path.parent)
    except (OSError, RuntimeError, ValueError):
        return None
    unique: list[Path] = []
    for item in roots:
        if item not in unique:
            unique.append(item)
    return unique


def trusted_program(name: str, root: Path | str | None = None, *, windows_suffixes: tuple[str, ...] = (".exe",)) -> str:
    """The absolute path of `name` on PATH, never one the repository can supply (issue #61, item 2.1).

    On Windows a bare program name is looked up in the current folder before PATH, and a script's current folder is
    the repository: a `git.exe` committed at its root would run instead of git. The search here takes PATH entries in
    order and leaves out every entry that is not absolute ('' or '.', the current folder), on Windows every entry
    without a drive and its root (`\\tools`) and every `\\\\` form (UNC, `\\\\?\\`), and every program inside `root`
    or any other checkout of the same repository (worktree_roots). On Windows it takes only `<name>.exe`:
    a `.cmd` or `.bat` of the same name would run through cmd.exe, which reads `&` in an argument as a second command.
    It also sets NoDefaultCurrentDirectoryInExePath for this process and the programs it starts. Raises
    ProgramNotFound when none is left, or when the checkouts cannot be told (worktree_roots).

    `windows_suffixes` widens the Windows file names only for a caller whose arguments are all constants (prereqs.py's
    version probes): cmd.exe then reads nothing a repository or a user controls. Every other caller keeps `.exe`."""
    windows = os.name == "nt"
    if windows:
        os.environ["NoDefaultCurrentDirectoryInExePath"] = "1"
    roots = worktree_roots(root) if root is not None else []
    if roots is None:
        raise ProgramNotFound(f"{name} is not looked up: the checkouts of this repository cannot be read from its git "
                              "files; run `git worktree prune` (or `git worktree repair`), then run again; with a git "
                              "folder kept apart from the checkout, run from the main checkout")
    repos = [r.resolve() for r in roots]
    if not windows:
        filenames = [name]
    elif name.lower().endswith(tuple(s.lower() for s in windows_suffixes)):
        filenames = [name]  # given with its suffix, such as python.exe
    else:
        filenames = [f"{name}{suffix}" for suffix in windows_suffixes]
    for entry in os.environ.get("PATH", "").split(os.pathsep):
        entry = entry.strip().strip('"')
        if not entry or not os.path.isabs(entry) or windows and (entry.replace("/", "\\").startswith("\\\\")
                                                                 or not _DRIVE_ROOTED.match(entry)):
            continue
        for filename in filenames:  # in order, as Windows tries PATHEXT within one folder
            candidate = Path(entry) / filename
            if not candidate.is_file() or not windows and not os.access(candidate, os.X_OK):
                continue
            if any(inside_repository(candidate, repo) for repo in repos):
                continue
            return str(candidate)
    raise ProgramNotFound(f"{name} was not found on PATH outside the repository")



class ProjectConfigError(Exception):
    """.claude/project.json cannot be used. str() is safe to show: fixed text, key paths, JSON type
    names and positions only, never a value, key or other content of the file."""

    def __init__(self, kind: str, problem: str, line: int = 1):
        super().__init__(f"{PROJECT_REL} {problem}")
        self.kind, self.problem, self.line = kind, problem, line


def load_project(path) -> dict:
    """The validated project facts; a new dict on every call. Raises ProjectConfigError only."""
    try:
        mode = os.lstat(path).st_mode
    except FileNotFoundError:
        raise ProjectConfigError("missing", "is missing") from None
    except OSError as exc:
        raise ProjectConfigError("unreadable", f"is unreadable ({type(exc).__name__})") from None
    if stat.S_ISLNK(mode):
        raise ProjectConfigError("unreadable", "is unreadable (a symbolic link)")
    if not stat.S_ISREG(mode):
        raise ProjectConfigError("unreadable", "is unreadable (not a regular file)")
    try:
        with open(path, "rb") as fh:
            if not stat.S_ISREG(os.fstat(fh.fileno()).st_mode):  # swapped after the check above
                raise ProjectConfigError("unreadable", "is unreadable (not a regular file)")
            data = fh.read(PROJECT_MAX_BYTES + 1)
    except OSError as exc:
        raise ProjectConfigError("unreadable", f"is unreadable ({type(exc).__name__})") from None
    if len(data) > PROJECT_MAX_BYTES:
        raise ProjectConfigError("unreadable", f"is unreadable (larger than {PROJECT_MAX_BYTES} bytes)")
    try:
        text = data.decode("utf-8-sig")
    except UnicodeDecodeError:
        raise ProjectConfigError("malformed", "is malformed (not UTF-8 text)") from None
    return parse_project(text, Path(path).parent / "packs")


class _DuplicateKey(Exception):
    pass


def _no_duplicate_keys(pairs: list[tuple[str, object]]) -> dict:
    """Unlike _hooklib's helper, the error carries no key."""
    seen = set()
    for key, _ in pairs:
        if key in seen:
            raise _DuplicateKey()
        seen.add(key)
    return dict(pairs)


def _nesting_depth(text: str) -> int:
    """The deepest [ or { nesting outside JSON strings, found without recursion."""
    depth = deepest = 0
    in_string = escaped = False
    for ch in text:
        if in_string:
            if escaped:
                escaped = False
            elif ch == "\\":
                escaped = True
            elif ch == '"':
                in_string = False
        elif ch == '"':
            in_string = True
        elif ch in "[{":
            depth += 1
            deepest = max(deepest, depth)
        elif ch in "]}":
            depth -= 1
    return deepest


def parse_project(text: str, packs_dir: Path | None = None) -> dict:
    """Validate project.json text. `packs_dir` is the folder holding the data file of each installed pack;
    without it a project that declares a pack fails closed."""
    if _nesting_depth(text) > PROJECT_MAX_DEPTH:
        raise ProjectConfigError("malformed", f"is malformed (nested deeper than {PROJECT_MAX_DEPTH} levels)")
    try:
        data = json.loads(text, object_pairs_hook=_no_duplicate_keys)
    except _DuplicateKey:
        raise ProjectConfigError("malformed", "is malformed (a duplicate key)") from None
    except json.JSONDecodeError as exc:
        raise ProjectConfigError("malformed", f"is malformed (not valid JSON at line {exc.lineno}, column {exc.colno})",
                                 exc.lineno) from None
    except (ValueError, RecursionError):  # e.g. an integer past Python's digit limit
        raise ProjectConfigError("malformed", "is malformed (not valid JSON)") from None
    if not isinstance(data, dict):
        raise ProjectConfigError("wrong-type", f"has a wrong type: the top level must be an object, not {_type_name(data)}")
    _check_characters(data)
    _keys(data, ["schema", "repository", "packs", "agent_boundaries", "secret_guard", "gates", "prepush", "prereqs",
                 "lock", "templates", "usage"], "",
          optional={"$comment", "lint_patterns", "lint_invisible_paths", "lint_invisible_suffixes", "labels",
                    "docs_set"})
    if "$comment" in data:
        _string(data["$comment"], "$comment", 1, 2000)
    if _integer(data["schema"], "schema") != 1:
        _invalid("schema", "must be 1")
    _project_sections(data)
    # derived, never read from the file: the key check above refuses it in project.json
    for key, value in _packs(data["packs"], packs_dir).items():
        data["pack_" + key] = value
    _check_opt_ins(data, packs_dir)
    return data


# --- GitHub features by visibility (core/.claude/github-features.json) ---
# An opt-in setting that relies on a GitHub feature is refused when GitHub Pro does not include that feature for the
# project's repository.visibility, so a private project is never set up for something it would pay for or not get.
FEATURES_REL = "github-features.json"
FEATURE_STATUSES = {"included", "not-included", "not-applicable"}
VISIBILITIES = ("public", "private")
USAGE_FINISH = ("run", "hold")  # usage.finish: whether `capture.py finish` runs; absent means run
# core opt-ins: (key path, GitHub feature it needs, whether it is set)
CORE_OPT_INS = (("gates.dependency_bot_branches", "dependabot", lambda d: bool(d["gates"]["dependency_bot_branches"])),)


def load_features(path: Path) -> dict:
    """The feature map; ProjectConfigError (kind feature-map) when it cannot be used."""
    try:
        data = json.loads(Path(path).read_text(encoding="utf-8-sig"), object_pairs_hook=_no_duplicate_keys)
        features = data["features"]
        ok = data.get("schema") == 1 and isinstance(features, dict) and all(
            isinstance(f, dict) and f.get("public") in FEATURE_STATUSES and f.get("private") in FEATURE_STATUSES
            for f in features.values())
    except (OSError, ValueError, KeyError, TypeError, AttributeError, _DuplicateKey, RecursionError):
        ok = False
    if not ok:
        raise ProjectConfigError("feature-map", "cannot be checked: the GitHub feature map .claude/github-features.json "
                                                "is missing or invalid")
    return features


def _check_opt_ins(data: dict, packs_dir: Path | None) -> None:
    visibility = data["repository"]["visibility"]
    needed = [(where, feature) for where, feature, is_set in CORE_OPT_INS if is_set(data)]
    needed += data.pop("pack__feature_opt_ins", [])  # internal: never part of the returned facts
    if not needed:
        return
    if packs_dir is None:
        raise ProjectConfigError("feature-map", "cannot be checked: the GitHub feature map is not available")
    features = load_features(Path(packs_dir).parent / FEATURES_REL)
    for where, feature in needed:
        status = features.get(feature, {}).get(visibility)
        if status != "included":
            _invalid(where, f"needs a GitHub feature that GitHub Pro does not include for a {visibility} repository "
                            "(see .claude/github-features.json)")


def _type_name(value: object) -> str:
    return _TYPE_NAMES.get(type(value), "another type")


def _wrong(path: str, expected: str, value: object) -> None:
    raise ProjectConfigError("wrong-type", f"has a wrong type: {path} must be {expected}, not {_type_name(value)}")


def _invalid(path: str, rule: str) -> None:
    raise ProjectConfigError("invalid-value", f"has an invalid value at {path}: {rule}")


def _check_characters(data: object) -> None:
    """No control, zero-width or bidi character in any key or string, walked without recursion."""
    stack = [data]
    while stack:
        value = stack.pop()
        if isinstance(value, str):
            if _BAD_CHARS.search(value):
                raise ProjectConfigError("invalid-value", "has an invalid value: a key or string contains a control, "
                                                          "zero-width or bidi character")
        elif isinstance(value, dict):
            stack.extend(value.keys())
            stack.extend(value.values())
        elif isinstance(value, list):
            stack.extend(value)


def _keys(obj: dict, required: list[str], path: str, optional: frozenset | set = frozenset()) -> None:
    for key in required:
        if key not in obj:
            raise ProjectConfigError("missing-key", f"is missing the required key {path + '.' if path else ''}{key}")
    if any(key not in required and key not in optional for key in obj):
        raise ProjectConfigError("unknown-key", f"has a key that is not in the schema in {path or 'the top level'}")


def _object(value: object, path: str) -> dict:
    if not isinstance(value, dict):
        _wrong(path, "an object", value)
    return value


def _integer(value: object, path: str) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        _wrong(path, "an integer", value)
    return value


def _string(value: object, path: str, low: int = 1, high: int = 200) -> str:
    if not isinstance(value, str):
        _wrong(path, "a string", value)
    if not low <= len(value) <= high:
        _invalid(path, f"must hold {low} to {high} characters")
    return value


def _array(value: object, path: str, low: int, high: int, unique: bool = False) -> list:
    if not isinstance(value, list):
        _wrong(path, "an array", value)
    if not low <= len(value) <= high:
        _invalid(path, f"must hold {low} to {high} items")
    if unique and len(set(map(str, value))) != len(value):
        _invalid(path, "must not repeat an item")
    return value


def _strings(value: object, path: str, low: int, high: int, unique: bool = False, length: int = 200) -> list[str]:
    for i, item in enumerate(_array(value, path, low, high, unique)):
        _string(item, f"{path}[{i}]", 1, length)
    return value


def _match(value: str, pattern: re.Pattern[str], path: str, label: str) -> None:
    if not pattern.fullmatch(value):
        _invalid(path, f"must match {label}")


def _rel_path(value: str, path: str) -> None:
    _match(value, _REL_PATH, path, "a repository-relative path")
    if any(segment in (".", "..") for segment in value.split("/")):
        _invalid(path, "must not have a '.' or '..' segment")
    # Windows drops a name's trailing dots: `...` is the folder itself and `.git.` is `.git`, past every name check
    if any(segment.endswith(".") for segment in value.split("/")):
        _invalid(path, "must not have a segment that ends in '.' (Windows drops it, so the path names another one)")


# A project's repository identity (ADR 0014, #61 scope item 3): the canonical form of the URL git contacts. Only
# https and ssh; the scp-like `user@host:path` is ssh. Credentials are removed, a query or fragment is refused, the
# host is lower-cased, a default port dropped, one trailing "/" and then one trailing ".git" removed; the path keeps
# its case.
KEY_CHANGE_SERIAL_MAX = 2 ** 53 - 1
REPOSITORY_URL_MAX = 300
_URL_FORM = re.compile(r"(https|ssh)://([^/]*)(/.*)?")
_SCP_FORM = re.compile(r"(?:[^@/:]+@)?([^@/:]+):(.+)")
_HOST = re.compile(r"[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)*")
# RFC 3986 pchar without a percent escape and without "@", so text shaped like a credential (a token holding "/")
# never reaches a canonical URL through its path
_SEGMENT = re.compile(r"[A-Za-z0-9._~!$&'()*+,;=:-]+")
_DEFAULT_PORTS = {"https": "443", "ssh": "22"}


NOTICE_SIGNERS_DEFAULT = "allowed_notice_signers"


def notice_signers_path(lock: dict) -> str:
    """The notice-signers file's path: `lock.notice_signers_file`, or `allowed_notice_signers` in the folder of
    `lock.signers_file` when the key is absent (ADR 0014). The file itself is required from 0.5.0 on."""
    if "notice_signers_file" in lock:
        return lock["notice_signers_file"]
    folder = lock["signers_file"].rpartition("/")[0]
    return f"{folder}/{NOTICE_SIGNERS_DEFAULT}" if folder else NOTICE_SIGNERS_DEFAULT


def canonical_repository_url(url: str) -> str | None:
    """The canonical `<scheme>://<host>[:<port>]/<path>` of a git remote URL, or None when the URL cannot be made
    canonical (another scheme, a local path, a query or fragment, a bad host, port or path segment). The result never
    holds a user name, password or token. A stored identity is compared byte for byte with this result."""
    if not isinstance(url, str) or not 1 <= len(url) <= 2000 or not url.isascii() \
            or any(c in url for c in "?#\\ ") or any(ord(c) < 33 or ord(c) == 127 for c in url):
        return None
    form = _URL_FORM.fullmatch(url)
    if form:
        scheme, authority, path = form.group(1), form.group(2), form.group(3) or ""
        hostport = authority.rpartition("@")[2]
        host, colon, port = hostport.partition(":")
        if colon and not (port.isdigit() and port[0] != "0" and int(port) <= 65535):
            return None
    elif "://" in url:
        return None
    else:
        scp = _SCP_FORM.fullmatch(url)
        # one letter is a Windows drive (C:/repo), never a host; `<transport>::<address>` runs a git remote helper,
        # never ssh, so a path that starts with ":" is refused
        if not scp or len(scp.group(1)) == 1 or scp.group(2).startswith(":"):
            return None
        scheme, host, port, path = "ssh", scp.group(1), "", "/" + scp.group(2)
    host = host.lower()
    if not _HOST.fullmatch(host):
        return None
    if path.endswith("/"):
        path = path[:-1]
    if path.endswith(".git"):
        path = path[:-4]
    if path.endswith(("/", ".git")):  # still ambiguous: the canonical form must be its own canonical form
        return None
    segments = path.split("/")[1:]
    if not path.startswith("/") or not segments or any(s in ("", ".", "..") or not _SEGMENT.fullmatch(s)
                                                         for s in segments):
        return None
    port_part = f":{port}" if port and port != _DEFAULT_PORTS[scheme] else ""
    canonical = f"{scheme}://{host}{port_part}{path}"
    return canonical if len(canonical) <= REPOSITORY_URL_MAX else None


_REPEATS = {"MAX_REPEAT", "MIN_REPEAT", "POSSESSIVE_REPEAT"}


def _repeats_ambiguously(pattern: str) -> bool:
    """True when a repeat that can run more than once contains another repeat or an alternation, or when the
    pattern has more than six such repeats: the shapes that make a regular expression take exponential or high
    polynomial time on a crafted input (for example `(a|aa)+`, `(a+)+`). Fails closed when the pattern cannot
    be parsed or is nested very deeply."""
    try:
        from re import _parser
        tree = _parser.parse(pattern)
    except Exception:  # noqa: BLE001 - any parse problem means the pattern is not accepted
        return True
    count = 0

    def walk(items, under_repeat: bool, depth: int) -> bool:
        nonlocal count
        if depth > 30:
            return True
        for op, arg in items:
            name = str(op)
            if name in _REPEATS:
                _low, high, sub = arg
                multi = high > 1
                if multi and under_repeat:
                    return True
                count += multi
                if walk(sub, under_repeat or multi, depth + 1):
                    return True
            elif name == "BRANCH":
                if under_repeat:
                    return True
                if any(walk(alt, under_repeat, depth + 1) for alt in arg[1]):
                    return True
            elif name == "SUBPATTERN":
                if walk(arg[3], under_repeat, depth + 1):
                    return True
            elif name in ("ASSERT", "ASSERT_NOT"):
                if walk(arg[1], under_repeat, depth + 1):
                    return True
            elif name == "ATOMIC_GROUP":
                if walk(arg, under_repeat, depth + 1):
                    return True
            elif name == "GROUPREF_EXISTS":
                return True
        return False

    return walk(tree, False, 0) or count > 6


def _pattern(value: str, path: str) -> re.Pattern[str]:
    if _INLINE_FLAG.search(value):
        _invalid(path, "must not use an inline flag")
    if _GROUP_REFERENCE.search(value.replace("\\\\", "")):
        _invalid(path, "must not use a back-reference, named group or conditional")
    try:
        compiled = re.compile(value)
    except (re.error, OverflowError, RecursionError, ValueError):  # e.g. x{9999999999} overflows
        _invalid(path, "must compile as a regular expression")
    if _repeats_ambiguously(value):
        _invalid(path, "must not repeat an alternation or another repeat")
    return compiled


def _patterns(value: object, path: str, low: int, path_class: bool, probes: bool = False, high: int = 50) -> list[str]:
    for i, item in enumerate(_strings(value, path, low, high)):
        where = f"{path}[{i}]"
        compiled = _pattern(item, where)
        if path_class:
            if not item.startswith(("^", "(^|/)")):
                _invalid(where, "must start with '^' or '(^|/)'")
            if any(compiled.search(probe) for probe in _PATH_CLASS_PROBES):
                _invalid(where, "must not match an empty or arbitrary path")
        elif probes and any(compiled.search(probe) for probe in _PATH_CLASS_PROBES):
            _invalid(where, "must not match an empty or arbitrary path")
    # the exact string an engine compiles: path classes and ignore lists are joined with "|" and searched
    joined = "|".join(value) if (path_class or probes) else "^(" + "|".join(value) + ")$"
    try:
        re.compile(joined)
    except (re.error, OverflowError, RecursionError, ValueError):
        _invalid(path, "must compile when its items are joined")
    return value


def guard_blocks(folder: str, blocked: list[str]) -> bool:
    """Whether the secret guard's pattern for one of the blocked folders matches this folder name: the stem `.<a>.`
    of a folder `.<a>.<b>`, or `.local.` and the first letter of `<b>` (hooks/secret_guard.py, patterns_for; a test
    keeps the two rules equal)."""
    for name in blocked:
        stem = name[:name.index(".", 1)].lower()
        key = stem + "." + (name[len(stem) + 1].lower() if stem == ".local" else "")
        if folder.lower().startswith(key):
            return True
    return False


def _project_sections(data: dict) -> None:
    section = _object(data["agent_boundaries"], "agent_boundaries")
    _keys(section, ["cd_targets"], "agent_boundaries")
    for i, item in enumerate(_strings(section["cd_targets"], "agent_boundaries.cd_targets", 0, 20, unique=True)):
        _rel_path(item, f"agent_boundaries.cd_targets[{i}]")

    section = _object(data["secret_guard"], "secret_guard")
    _keys(section, ["blocked_folders"], "secret_guard", optional={"reference_folders"})
    for i, item in enumerate(_strings(section["blocked_folders"], "secret_guard.blocked_folders", 0, 10, unique=True)):
        _match(item, _FOLDER, f"secret_guard.blocked_folders[{i}]", "a dot-folder name with one inner dot")
    # reference folders (ADR 0012): read freely, every write asks the owner; matched by exact name, at the root
    seen: set[str] = set()
    for i, item in enumerate(_strings(section.get("reference_folders", []), "secret_guard.reference_folders", 0, 10)):
        where = f"secret_guard.reference_folders[{i}]"
        _match(item, _FOLDER, where, "a dot-folder name with one inner dot")
        if item.lower() in seen:
            _invalid(where, "is listed twice")
        seen.add(item.lower())
        if guard_blocks(item, section["blocked_folders"]):
            _invalid(where, "must not be a folder a blocked_folders entry covers")

    section = _object(data["repository"], "repository")
    _keys(section, ["visibility"], "repository")
    if _string(section["visibility"], "repository.visibility", 1, 10) not in VISIBILITIES:
        _invalid("repository.visibility", "must be public or private")

    section = _object(data["gates"], "gates")
    _keys(section, ["approvers", "ci_tooling_paths", "dependency_paths", "review_required_paths", "docs_line_from",
                    "dependency_bot_branches"], "gates", optional={"package_manifest_paths"})
    # the people who may approve a skipped gate; gates.py accepts "approved: <one of them> YYYY-MM-DD"
    approvers = _strings(section["approvers"], "gates.approvers", 1, 10, length=60)
    for i, item in enumerate(approvers):
        _match(item, _APPROVER, f"gates.approvers[{i}]", "a person's name (letters joined by spaces or . ' -)")
        if item.casefold() == _APPROVER_PLACEHOLDER:
            _invalid(f"gates.approvers[{i}]", "must be a person's name, not the placeholder gates.py init writes")
    if len({a.casefold() for a in approvers}) != len(approvers):
        _invalid("gates.approvers", "each name may appear once")
    # each entry names the bot's branch prefix and its GitHub login: anyone can name a branch, only the bot opens a
    # pull request as that login
    bots = _array(section["dependency_bot_branches"], "gates.dependency_bot_branches", 0, 5)
    for i, item in enumerate(bots):
        path = f"gates.dependency_bot_branches[{i}]"
        item = _object(item, path)
        _keys(item, ["branch", "login"], path)
        _match(_string(item["branch"], path + ".branch", 1, 40), _BOT_BRANCH, path + ".branch",
               "a branch prefix such as dependabot/")
        _match(_string(item["login"], path + ".login", 1, 45), _BOT_LOGIN, path + ".login",
               "a bot login such as dependabot[bot]")
    if len({b["branch"] for b in bots}) != len(bots):
        _invalid("gates.dependency_bot_branches", "each branch prefix may appear once")
    if not 0 <= _integer(section["docs_line_from"], "gates.docs_line_from") <= 1_000_000:
        _invalid("gates.docs_line_from", "must be between 0 and 1000000")
    _patterns(section["ci_tooling_paths"], "gates.ci_tooling_paths", 1, path_class=True)
    _patterns(section["dependency_paths"], "gates.dependency_paths", 1, path_class=True)
    _patterns(section["review_required_paths"], "gates.review_required_paths", 0, path_class=False)
    if "package_manifest_paths" in section:  # manifests core does not read (Maven, Gradle): a change needs G3
        _patterns(section["package_manifest_paths"], "gates.package_manifest_paths", 1, path_class=True,
                  high=PACKAGE_MANIFEST_PATHS_MAX)
        for i, item in enumerate(section["package_manifest_paths"]):  # gates.py matches them without case
            if any(re.search(item, probe, re.IGNORECASE) for probe in _PATH_CLASS_PROBES):
                _invalid(f"gates.package_manifest_paths[{i}]", "must not match an empty or arbitrary path")

    section = _object(data["prepush"], "prepush")
    _keys(section, ["commit_message_check", "ignore_paths", "ignore_markdown"], "prepush", optional={"warn_prefixes"})
    if "warn_prefixes" in section:  # extra paths that make the pre-push check warn; they only add a warning
        for prefix in _strings(section["warn_prefixes"], "prepush.warn_prefixes", 1, 20, unique=True, length=100):
            _rel_path(prefix.rstrip("/"), "prepush.warn_prefixes")
    check = _string(section["commit_message_check"], "prepush.commit_message_check")
    _rel_path(check, "prepush.commit_message_check")
    if not check.endswith(".py"):
        _invalid("prepush.commit_message_check", "must name a .py file")
    for key in ("ignore_paths", "ignore_markdown"):
        _patterns(section[key], f"prepush.{key}", 0, path_class=False, probes=True)

    if "labels" in data:  # the delivery label set is adopted; extra lists the other labels a pull request may carry
        section = _object(data["labels"], "labels")
        _keys(section, ["extra"], "labels")
        for i, label in enumerate(_strings(section["extra"], "labels.extra", 0, 20, unique=True, length=50)):
            _match(label, _EXTRA_LABEL, f"labels.extra[{i}]", "printable ASCII")
            if label.lower().startswith(("kind:", "phase:")):
                _invalid(f"labels.extra[{i}]", "must not start with kind: or phase:")

    if "lint_patterns" in data:  # extra banned patterns for lint.py, in the packs' form; they only add a ban
        for i, item in enumerate(_array(data["lint_patterns"], "lint_patterns", 1, LINT_PATTERNS_MAX)):
            where = f"lint_patterns[{i}]"
            _keys(_object(item, where), ["pattern", "message"], where, optional={"allowed_if"})
            _match(_string(item["message"], f"{where}.message"), _LINT_MESSAGE, f"{where}.message", "printable ASCII")
            for key in ("pattern", "allowed_if"):
                if key in item:
                    _pattern(_string(item[key], f"{where}.{key}", 1, 300), f"{where}.{key}")

    section = _object(data["lock"], "lock")
    _keys(section, ["signers_file"], "lock",
          optional={"revoked_file", "notice_signers_file", "key_change_serial", "repository_url"})
    _rel_path(_string(section["signers_file"], "lock.signers_file"), "lock.signers_file")
    if "revoked_file" in section:  # the revoked-keys file CI passes to lock.py --revoked; gates.py reviews its edits
        _rel_path(_string(section["revoked_file"], "lock.revoked_file"), "lock.revoked_file")
        if section["revoked_file"].lower() == section["signers_file"].lower():
            _invalid("lock.revoked_file", "must be another file than lock.signers_file")
    if "notice_signers_file" in section:  # ADR 0014: the norma-notice signers, derived from the signers file
        _rel_path(_string(section["notice_signers_file"], "lock.notice_signers_file"), "lock.notice_signers_file")
    # the effective path, the default included, is never the signers or the revoked-keys file: one file in two trust
    # roles would let `lock.py notice-signers --write` overwrite the release signer line or the revoked keys
    if notice_signers_path(section).lower() in (section["signers_file"].lower(),
                                                section.get("revoked_file", "").lower()):
        _invalid("lock.notice_signers_file", "must be another file than lock.signers_file and lock.revoked_file; "
                 "when the key is absent its default is allowed_notice_signers beside the signers file, so name "
                 "another file in lock.notice_signers_file")
    # the project's enrolled identity and the highest key-change statement serial it accepted: enrollment adds both
    # together (ADR 0014, #61 scope item 3), so one without the other is refused
    if ("key_change_serial" in section) != ("repository_url" in section):
        _invalid("lock", "must hold key_change_serial and repository_url together, or neither")
    if "key_change_serial" in section:
        serial = _integer(section["key_change_serial"], "lock.key_change_serial")
        if not 0 <= serial <= KEY_CHANGE_SERIAL_MAX:
            _invalid("lock.key_change_serial", f"must be from 0 to {KEY_CHANGE_SERIAL_MAX}")
        url = _string(section["repository_url"], "lock.repository_url", 1, REPOSITORY_URL_MAX)
        if canonical_repository_url(url) != url:
            _invalid("lock.repository_url", "must be a canonical https or ssh repository URL without credentials")

    # the usage capture (ADR 0006): its folder leaves the machine through a copy job, so it is git-ignored (lint.py),
    # outside .claude/ and .git/, and never a folder the secret guard blocks
    section = _object(data["usage"], "usage")
    _keys(section, ["capture_folder", "project_id"], "usage", optional={"finish"})
    # `finish: hold` holds `capture.py finish` with one reviewed line (issue #32 item 8); a later finish counts what it
    # held, since records are taken by branch and counted once
    if "finish" in section and section["finish"] not in USAGE_FINISH:
        _invalid("usage.finish", f"must be one of {', '.join(USAGE_FINISH)}")
    folder = _string(section["capture_folder"], "usage.capture_folder", 1, 100)
    _rel_path(folder, "usage.capture_folder")
    if folder.split("/")[0].lower() in {".claude", ".git"}:
        _invalid("usage.capture_folder", "must be outside .claude/ and .git/")
    if any(guard_blocks(part, data["secret_guard"]["blocked_folders"]) for part in folder.split("/")):
        _invalid("usage.capture_folder", "must not be a folder the secret guard blocks")
    references = {name.lower() for name in data["secret_guard"].get("reference_folders", [])}
    if any(part.lower() in references for part in folder.split("/")):
        _invalid("usage.capture_folder", "must not be or lie in a reference folder (secret_guard.reference_folders)")
    _match(_string(section["project_id"], "usage.project_id", 7, 7), _PROJECT_ID, "usage.project_id",
           "GL- and four digits")

    # extra files and folders that lint check 21 covers beside .claude/ and CLAUDE.md (issue #68 item 6): they only
    # add, and never reach into a folder the secret guard blocks, a reference folder, a `.local.` folder or the usage
    # capture folder, which lint must not read (issue #75 item 5; checked after usage, whose folder it compares)
    if "lint_invisible_paths" in data:
        blocked = data["secret_guard"]["blocked_folders"]
        references = {name.lower() for name in data["secret_guard"].get("reference_folders", [])}
        capture = data["usage"]["capture_folder"].lower().split("/")
        entries = _strings(data["lint_invisible_paths"], "lint_invisible_paths", 1, LINT_INVISIBLE_PATHS_MAX,
                           unique=True, length=100)
        if len({entry.lower() for entry in entries}) != len(entries):
            _invalid("lint_invisible_paths", "each path may appear once, compared without case")
        for i, entry in enumerate(entries):
            where = f"lint_invisible_paths[{i}]"
            _rel_path(entry, where)
            parts = entry.split("/")
            if parts[0].lower() in {".claude", ".git"}:
                _invalid(where, "must be outside .claude/ and .git/ (check 21 covers .claude/ already)")
            if any(guard_blocks(part, blocked) for part in parts):
                _invalid(where, "must not be or lie in a folder the secret guard blocks")
            if any(part.lower() in references for part in parts):
                _invalid(where, "must not be or lie in a reference folder (secret_guard.reference_folders)")
            if any(part.lower().startswith(".local.") for part in parts):
                _invalid(where, "must not be or lie in a .local. folder (each is the project's own local data)")
            if [part.lower() for part in parts[:len(capture)]] == capture:
                _invalid(where, "must not be or lie in the usage capture folder (usage.capture_folder)")
    # further file types check 21 reads under those paths (issue #75 item 6): a file whose name ends with one is read;
    # never a type that names secrets (a dotenv file, a key or certificate store)
    if "lint_invisible_suffixes" in data:
        suffixes = _strings(data["lint_invisible_suffixes"], "lint_invisible_suffixes", 1,
                            LINT_INVISIBLE_SUFFIXES_MAX, unique=True, length=31)
        for i, suffix in enumerate(suffixes):
            where = f"lint_invisible_suffixes[{i}]"
            _match(suffix, _LINT_SUFFIX, where, "a dot and 1 to 30 lower-case letters, digits, '.', '_' or '-'")
            if secret_file_name(suffix):
                _invalid(where, "must not name a secret file type (a dotenv file, a key or certificate store)")

    # the documentation set's root (issue #75 item 13): its mode follows from the root alone; checked after usage and
    # secret_guard, whose folders it compares
    if "docs_set" in data:
        section = _object(data["docs_set"], "docs_set")
        _keys(section, ["root"], "docs_set")
        root = _string(section["root"], "docs_set.root", 1, DOCS_ROOT_MAX)
        if problem := docs_root_shape_problem(root, data):
            _invalid("docs_set.root", problem)

    skills = _object(data["prereqs"], "prereqs")
    if len(skills) > 50:
        _invalid("prereqs", "must hold 0 to 50 items")
    for s, (skill, phases) in enumerate(skills.items(), start=1):
        where = f"prereqs entry {s}"
        _match(skill, _NAME, where, "a skill name")
        _object(phases, where)
        if not 1 <= len(phases) <= 10:
            _invalid(where, "must hold 1 to 10 items")
        for p, (phase, checks) in enumerate(phases.items(), start=1):
            at = f"{where} phase {p}"
            _match(phase, _NAME, at, "a phase name")
            for c, item in enumerate(_array(checks, at, 1, 20), start=1):
                cell = f"{at} check {c}"
                _keys(_object(item, cell), ["kind", "target", "label", "issue"], cell)
                kind = _string(item["kind"], f"{cell}.kind", 1, 10)
                target = _string(item["target"], f"{cell}.target", 1, 300)
                if kind == "path":
                    _rel_path(target, f"{cell}.target")
                elif kind == "type":
                    _pattern(target, f"{cell}.target")
                else:
                    _invalid(f"{cell}.kind", "must be path or type")
                _string(item["label"], f"{cell}.label", 1, 120)
                _string(item["issue"], f"{cell}.issue", 1, 120)

    section = _object(data["templates"], "templates")
    _keys(section, ["adr_tags", "runbook_tools"], "templates")
    for i, item in enumerate(_strings(section["adr_tags"], "templates.adr_tags", 1, 20, unique=True)):
        _match(item, _TAG, f"templates.adr_tags[{i}]", "a lower-case tag")
    for i, item in enumerate(_strings(section["runbook_tools"], "templates.runbook_tools", 1, 4, unique=True)):
        _match(item, _TOOL, f"templates.runbook_tools[{i}]", "a tool name")

# --- installed packs: the project declares them, each pack's data file says what it may configure ---
# A pack ships `.claude/packs/<name>.json`. The loader runs no pack code; it only reads this data and checks
# `packs.<name>` in project.json against it with a fixed set of kinds (PACK_KINDS). Error text names a pack by its
# position in the `packs` object ("packs entry 2"), never by the name taken from the file.
_KIND_PARAMS = {
    "string": {"pattern", "min", "max"},
    "string_list": {"item_pattern", "min_items", "max_items", "unique", "max_length"},
    "pairs": {"options", "value_pattern", "max_pairs"},
    "object": {"keys"},
    "env_name": {"names"},  # ADR 0008: the names the pack accepts, reviewed in core with the pack's data
}
_RESERVED_NAMES = {"con", "prn", "aux", "nul", *(f"com{i}" for i in range(1, 10)), *(f"lpt{i}" for i in range(1, 10))}
# The one deny pattern for environment names (ADR 0008), for a `settings.json` `env` entry (floors.py) and a pack's
# `env_name` list alike, the wider of the two the checks had: names that change how programs are found, load code or
# run, or where they read their configuration (HOME moves ~/.gitconfig; uv, pip and the Python tools read packages,
# plugins and configuration from UV_INDEX, UV_ENV_FILE, PYTEST_ADDOPTS, ...; MSBuild reads every variable as a
# property). It is a second check: a name is taken only from a reviewed allow-list, and no listed name matches this.
ENV_DENY = re.compile(r"(?:PATH|PATHEXT|PYTHON|GIT_|LD_|DYLD_|NODE_|DOTNET_|CLAUDE_|HOME$|USERPROFILE$|XDG_"
                      r"|BASH_ENV$|ENV$|COMSPEC$|NPM_CONFIG_|CORECLR_|COMPLUS_|MSBUILD"
                      r"|SYSTEMROOT$|PROGRAMDATA$|ALLUSERSPROFILE$"  # lock.py passes the first two
                      r"|UV_|PIP_|PIPAPI_|PYTEST_|MYPY|RUFF_|COV_CORE_|VIRTUAL_ENV$|APPDATA$|LOCALAPPDATA$)",
                      re.IGNORECASE)
_ENV_DENY = ENV_DENY
# The names a `.claude/settings.json` `env` entry may set (ADR 0008): reviewed in core, never in a project. None is
# reviewed yet, since no consuming project sets one; a project that needs one asks Norma through the channel its
# release notices come by.
SETTINGS_ENV_NAMES: frozenset[str] = frozenset()
ENV_NAMES_MAX = 20


# --- extra Bash grants for agents (pack data `agent_tools`, boundaries.json `tools`) ---
# The same grammar as a Bash(...) entry of an agent's tools: line: an exact command, or a prefix ending in " *". A
# grant must start with a program and subcommand pair from GRANT_PROGRAMS, a list reviewed in core: names are
# matched exactly, so no path, suffix (`.exe`, `3.12`), other case or leading option can reach a program that runs
# other programs or skip the hook's option checks. Adding a pair is a core change with a security review.
# Accepted residual: build and test commands run code from the repository, so an agent granted them can run what it
# has written into its own write lanes (see the pack's documentation).
# EXACT_GRANTS are whole commands a grant may name exactly (never as a prefix): read-only queries whose subcommand
# also has writing forms (`dotnet new <template>`, `npm audit fix`), so no pair for them is on the list.
_GRANT = re.compile(r"[A-Za-z0-9._/=-]+(?: [A-Za-z0-9._/=-]+)*(?: \*)?")
GRANT_MAX_LENGTH = 200
GRANT_MAX_AGENTS = 10
GRANT_MAX_ITEMS = 20
GRANT_PROGRAMS = {
    "dotnet": frozenset({"build", "test", "format"}),
    "npm": frozenset({"test"}),
    "git": frozenset({"status", "diff", "log", "show"}),
}
# `uv run` runs any program, so it never joins GRANT_PROGRAMS (ADR 0005, amendment of 2026-10-29). Its reviewed form
# is a fixed prefix: uv's locked run without a sync (nothing is installed or fetched; the pre-push `uv sync --locked`
# step is what checks the lock, since `--no-sync` skips that check) of one reviewed tool and, where the tool has one,
# its subcommand. The hook then allows only the tool's options that the installed packs select from
# REVIEWED_OPTIONS[tool].
UV_RUN_PREFIX = ("uv", "run", "--locked", "--no-sync", "--offline", "--no-python-downloads")
UV_RUN_TOOLS = {"ruff": (("check",), ("format", "--check")), "mypy": ((),), "pytest": ((),), "pip-audit": ((),)}
# Tools that take no bare word after the prefix: pip-audit reads a path argument as a project to install into a fresh
# environment from the index, so its options take their values only in the --name=value form.
UV_RUN_NO_ARGUMENTS = frozenset({"pip-audit"})
# Tools that run only from the repository root, never after a `cd`: pip-audit runs `python -m pip` from the working
# folder, so a `pip.py` or `pip/` there (bootstrap denies them only at the root) would run instead of pip.
UV_RUN_ROOT_ONLY = frozenset({"pip-audit"})
GRANT_PREFIXES = tuple(UV_RUN_PREFIX + (tool,) + sub for tool, subs in UV_RUN_TOOLS.items() for sub in subs)
EXACT_GRANTS = frozenset({
    "dotnet --version", "dotnet --list-sdks", "dotnet new list",
    "dotnet list package --vulnerable", "dotnet list package --vulnerable --include-transitive",
    # read-only audit forms (ADR 0011): no `fix`, no `--force`, no registry or configuration option; npm writes only
    # its own cache and logs, outside the repository
    "npm audit", "npm audit --json", "npm audit --omit=dev", "npm audit --omit=dev --json",
    "uv --version", " ".join(UV_RUN_PREFIX + ("ruff", "--version")), " ".join(UV_RUN_PREFIX + ("mypy", "--version")),
})


def uv_run_tool(words: list[str] | tuple[str, ...]) -> tuple[str, list[str]] | None:
    """(tool, the words after its reviewed prefix) when `words` start with a reviewed `uv run` prefix, else None."""
    for prefix in sorted(GRANT_PREFIXES, key=len, reverse=True):
        if tuple(words[:len(prefix)]) == prefix:
            return prefix[len(UV_RUN_PREFIX)], list(words[len(prefix):])
    return None


def grant_problem(grant: object) -> str | None:
    """Why one grant is not allowed, or None. Fixed text only, never the grant itself."""
    if not isinstance(grant, str) or not 1 <= len(grant) <= GRANT_MAX_LENGTH or not _GRANT.fullmatch(grant):
        return "a grant must be an exact command or a prefix ending in ' *' (letters, digits, ._/=- only)"
    if grant in EXACT_GRANTS:
        return None
    words = grant.split(" ")
    if uv_run_tool(words) is not None:
        return None
    if len(words) < 2 or words[1] not in GRANT_PROGRAMS.get(words[0], ()):
        return "a grant must start with a program and subcommand pair from the reviewed list in core"
    return None


def grants_problem(value: object) -> str | None:
    """Why a whole {agent: [grant, ...]} map is not allowed, or None."""
    if not isinstance(value, dict) or len(value) > GRANT_MAX_AGENTS:
        return f"must map at most {GRANT_MAX_AGENTS} agent names to lists of grants"
    for agent, grants in value.items():
        if not isinstance(agent, str) or not _NAME.fullmatch(agent):
            return "an agent name is not allowed"
        if not isinstance(grants, list) or not 1 <= len(grants) <= GRANT_MAX_ITEMS or len(set(map(str, grants))) != len(grants):
            return f"each agent needs 1 to {GRANT_MAX_ITEMS} distinct grants"
        for grant in grants:
            problem = grant_problem(grant)
            if problem:
                return problem
    return None


# --- build and test steps a pack adds to the pre-push check (pack data `prepush_steps`) ---
# Data, not code: each step is a title and an argument list that starts with a reviewed program and subcommand pair
# (STEP_PROGRAMS) or a reviewed `uv run` prefix (GRANT_PREFIXES). Other words are plain literals or a placeholder for
# one of the pack's own keys: `{key}` for a string key (one argument), `{key...}` for a string_list or pairs key (its
# items, each one argument).
_STEP_TITLE = re.compile(r"[A-Za-z0-9 ,.()'_-]{1,60}")
_STEP_WORD = re.compile(r"[A-Za-z0-9._/=:-]{1,60}")
STEP_PLACEHOLDER = re.compile(r"\{([a-z][a-z0-9_]{0,39})(\.\.\.)?\}")
STEP_MAX = 5
STEP_MAX_WORDS = 20
# Steps may also restore or sync packages, which agent grants never may (both fetch from the network).
STEP_PROGRAMS = {**GRANT_PROGRAMS, "dotnet": GRANT_PROGRAMS["dotnet"] | {"restore"}, "uv": frozenset({"sync"})}
_ENV_VALUE = re.compile(r"[A-Za-z0-9._-]{1,40}")


def _spec_at(keys: dict, path: object) -> dict | None:
    """The key spec at a dotted path such as `locked_restore.env_name`, or None."""
    if not isinstance(path, str) or not re.fullmatch(r"[a-z][a-z0-9_]{0,39}(\.[a-z][a-z0-9_]{0,39})?", path):
        return None
    first, _, rest = path.partition(".")
    spec = keys.get(first)
    if rest:
        spec = spec.get("keys", {}).get(rest) if isinstance(spec, dict) and spec.get("kind") == "object" else None
    return spec if isinstance(spec, dict) else None


def prepush_env_problem(env: object, keys: dict) -> str | None:
    """`prepush_env` = {"name_from": "<key path of an env_name key>", "value": "<literal>"}: when the project sets
    that key, every pre-push step of the pack runs with that variable set to the value."""
    if not isinstance(env, dict) or set(env) != {"name_from", "value"}:
        return "prepush_env must have exactly name_from and value"
    spec = _spec_at(keys, env["name_from"])
    if spec is None or spec.get("kind") != "env_name":
        return "prepush_env.name_from must name an env_name key of the pack"
    if not isinstance(env["value"], str) or not _ENV_VALUE.fullmatch(env["value"]):
        return "prepush_env.value is not allowed"
    return None


def steps_problem(steps: object, keys: dict) -> str | None:
    """Why a pack's `prepush_steps` list is not allowed, or None. Fixed text only."""
    if not isinstance(steps, list) or not 1 <= len(steps) <= STEP_MAX:
        return f"prepush_steps must hold 1 to {STEP_MAX} steps"
    for step in steps:
        if not isinstance(step, dict) or not {"title", "argv"} <= set(step) <= {"title", "argv", "only_with"}:
            return "a step must have title and argv, and may have only_with"
        if "only_with" in step and _spec_at(keys, step["only_with"]) is None:
            return "a step's only_with must name a key of the pack"
        if not isinstance(step["title"], str) or not _STEP_TITLE.fullmatch(step["title"]):
            return "a step title is not allowed"
        argv = step["argv"]
        if not isinstance(argv, list) or not 2 <= len(argv) <= STEP_MAX_WORDS or not all(isinstance(w, str) for w in argv):
            return f"a step argv must hold 2 to {STEP_MAX_WORDS} strings"
        if argv[1] not in STEP_PROGRAMS.get(argv[0], ()) and uv_run_tool(argv) is None:
            return "a step must start with a program and subcommand pair from the reviewed list in core"
        for word in argv[2:]:
            m = STEP_PLACEHOLDER.fullmatch(word)
            if m is None:
                if not _STEP_WORD.fullmatch(word):
                    return "a step word is not allowed"
                continue
            spec = keys.get(m.group(1))
            want = ("string_list", "pairs") if m.group(2) else ("string",)
            if not isinstance(spec, dict) or spec.get("kind") not in want:
                return "a step placeholder must name a key of the pack of the matching kind"
    return None


# --- what a pack may allow inside the hook's command checks, and the lint patterns it adds ---
# The engines stay in the core; a pack only selects from these reviewed lists. Without a pack that selects them, a
# listed agent may use no dotnet option and no npm verb. A new entry is a core change with a security review.
REVIEWED_OPTIONS = {"dotnet": frozenset({
    # MSBuild and the .NET CLI keep adding options that write a chosen file (-getResultOutputFile, --artifacts-path,
    # --packages), so the hook allows only listed options.
    "warnaserror", "c", "configuration", "v", "verbosity", "nologo", "no-restore", "no-incremental", "no-build",
    "no-dependencies", "f", "framework", "r", "runtime", "a", "arch", "os", "m", "maxcpucount", "interactive",
    "project", "filter-trait", "filter-not-trait", "filter-class", "filter-not-class", "filter-method",
    "filter-not-method", "filter-namespace", "filter-not-namespace", "treenode-filter", "list-tests",
    "minimum-expected-tests", "ignore-exit-code", "verify-no-changes", "include", "exclude", "severity",
    # shorter test output (Microsoft.Testing.Platform): an agent's tool shows only so much of it
    "no-progress", "no-ansi",
    "locked-mode", "force-evaluate", "vulnerable", "include-transitive", "outdated", "deprecated", "format",
    "highest-minor", "highest-patch", "version", "info", "list-sdks", "list-runtimes", "help", "h",
}),
    # The tools a reviewed `uv run` prefix starts (UV_RUN_TOOLS); the hook accepts `--name`, `--name=value` or exactly
    # `-X`, never a cluster or an attached value. Never what loads code, reads another configuration,
    # writes a chosen file or fetches: pytest -p, -c, -o/--override-ini, --rootdir, --confcutdir, --basetemp,
    # --junitxml; ruff --fix, --unsafe-fixes, --config, --output-file, --add-noqa, --watch; mypy --config-file,
    # --python-executable, --install-types, --cache-dir and the report options; pip-audit --fix, -o/--output,
    # --cache-dir and the index options.
    "pytest": frozenset({
        "q", "quiet", "v", "verbose", "x", "exitfirst", "k", "m", "maxfail", "tb", "r", "l", "showlocals",
        "no-header", "strict-markers", "strict-config", "co", "collect-only", "lf", "last-failed", "ff",
        "failed-first", "durations", "s", "capture", "color", "version", "h", "help",
    }),
    "ruff": frozenset({
        "output-format", "statistics", "exit-zero", "select", "ignore", "extend-select", "extend-ignore",
        "show-fixes", "diff", "quiet", "q", "no-cache", "version", "h", "help",
    }),
    "mypy": frozenset({
        "strict", "show-error-codes", "pretty", "no-error-summary", "show-column-numbers", "no-incremental",
        "warn-unused-ignores", "p", "package", "m", "module", "version", "h", "help",
    }),
    # no -s/--vulnerability-service: it can send the package list to a commercial service
    "pip-audit": frozenset({
        "strict", "desc", "format", "progress-spinner", "skip-editable", "l", "local", "aliases", "ignore-vuln",
        "version", "h", "help",
    }),
}
# No -v/--version: npm reads a following true/false as that flag's value and the next word as the command.
REVIEWED_VERBS = {"npm": frozenset({"run", "run-script", "test", "ls", "outdated", "audit"})}
LINT_PATTERNS_MAX = 30
LINT_INVISIBLE_PATHS_MAX = 20
LINT_INVISIBLE_SUFFIXES_MAX = 20
PACKAGE_MANIFEST_PATHS_MAX = 10

# --- the documentation set (issue #75 item 13): its root, its mode, and the folders it may never share ---
DOCS_ROOT_DEFAULT = ".local.docs/handbook"
DOCS_ROOT_MAX = 100
DOCS_LOCAL_FOLDER = ".local.docs"  # a root below it is local mode: git-ignored, as the overview set
DOCS_OVERVIEW_FOLDER = ".local.docs/overview"
# the agents that own a gate (gates.py GATE_OWNER; a test keeps the two equal) and the gate manifests' folder
GATE_OWNER_AGENTS = frozenset({"product-owner", "architect", "security-reviewer", "test-engineer"})
GATE_MANIFEST_FOLDER = "docs/ai/pipeline"
# the paths the set writes below its root, probed against each gate owner's lane globs; the files it really wrote
# are judged again by docs_check.py (docs_path_gate_problem)
DOCS_PROBES = ("README.md", "x.md", "x.html", "specs/x.md", "specs/x.html", "runbooks/x.md", "runbooks/x.html",
               "_archive/x.md", "_archive/x.html")
DOCS_SUBFOLDERS = ("specs", "runbooks", "_archive")


def docs_root(project: dict) -> str:
    """The documentation set's root: docs_set.root, or the default."""
    return (project.get("docs_set") or {}).get("root", DOCS_ROOT_DEFAULT)


def docs_mode(root: str) -> str:
    """`local` for a root whose first segment is exactly .local.docs, `committed` for every other root."""
    return "local" if root.split("/")[0] == DOCS_LOCAL_FOLDER else "committed"


def _overlaps(a: list[str], b: list[str]) -> bool:
    """Whether one folder is, lies in or contains the other (segments compared without case)."""
    a, b = [p.casefold() for p in a], [p.casefold() for p in b]
    return a[:len(b)] == b or b[:len(a)] == a


def docs_root_shape_problem(root: str, project: dict) -> str | None:
    """Why the set's root cannot be used, from the text and project.json alone; None when it can. The loader runs it
    on docs_set.root, and lint and docs_check.py on the root in use, the default included."""
    if not _REL_PATH.fullmatch(root) or len(root) > DOCS_ROOT_MAX:
        return "must be a repository-relative folder of at most 100 characters"
    parts = root.split("/")
    if any(part in (".", "..") or part.endswith(".") for part in parts):
        return "must have no '.' or '..' segment and no segment that ends in '.'"
    folded = [part.casefold() for part in parts]
    if {".claude", ".git", ".github"} & set(folded):
        return "must have no .claude, .git or .github segment"
    if folded[0] == DOCS_LOCAL_FOLDER and parts[0] != DOCS_LOCAL_FOLDER:
        return "must write .local.docs exactly so, in lower case (git's exclude line is case-sensitive)"
    if docs_mode(root) == "local":
        if len(parts) < 2:
            return "must be a folder of its own below .local.docs/, not .local.docs/ itself"
        if _overlaps(parts, DOCS_OVERVIEW_FOLDER.split("/")):
            return "must not be or lie in the overview set's folder .local.docs/overview/"
    if any(part.startswith(".local.") for part in folded[1 if docs_mode(root) == "local" else 0:]):
        return "must hold no .local. folder other than .local.docs as its first segment"
    if any(guard_blocks(part, project["secret_guard"]["blocked_folders"]) for part in parts):
        return "must not be or lie in a folder the secret guard blocks (secret_guard.blocked_folders)"
    references = {name.casefold() for name in project["secret_guard"].get("reference_folders", [])}
    if any(part in references for part in folded):
        return "must not be or lie in a reference folder (secret_guard.reference_folders)"
    if _overlaps(parts, project["usage"]["capture_folder"].split("/")):
        return "must not be, lie in or contain the usage capture folder (usage.capture_folder)"
    if _overlaps(parts, GATE_MANIFEST_FOLDER.split("/")):
        return f"must not be, lie in or contain the gate manifests' folder {GATE_MANIFEST_FOLDER}/"
    return None


def _lane_folder(glob: str) -> list[str]:
    """The literal folder a lane glob starts with: up to the last '/' before its first wildcard."""
    cut = min([glob.index(c) for c in "*?[" if c in glob] or [len(glob)])
    head = glob[:cut]
    return [part for part in head[:head.rfind("/")].split("/") if part] if "/" in head else []


def _lane_regex(glob: str) -> re.Pattern[str]:
    out, i = "", 0
    while i < len(glob):
        if glob.startswith("**", i):
            out, i = out + ".*", i + 2
        elif glob[i] == "*":
            out, i = out + "[^/]*", i + 1
        else:
            out, i = out + re.escape(glob[i]), i + 1
    return re.compile(f"^{out}$", re.IGNORECASE)


def docs_root_gate_problem(root: str, boundaries: dict) -> str | None:
    """Why the root is mixed with a gate folder: it is, lies in or contains a gate owner's lane folder, or a path the
    set writes falls in such a lane (compared without case); None otherwise."""
    parts = root.split("/")
    for agent in sorted(GATE_OWNER_AGENTS):
        for glob in (boundaries.get("agents") or {}).get(agent, []):
            if not isinstance(glob, str):
                continue
            folder = _lane_folder(glob)
            if (folder and _overlaps(parts, folder)) or any(_lane_regex(glob).match(f"{root}/{probe}")
                                                            for probe in DOCS_PROBES):
                return f"must not be mixed with a gate folder: it overlaps {agent}'s write lane {glob}"
    return None


def docs_path_gate_problem(path: str, boundaries: dict) -> str | None:
    """Why a path the set wrote falls in a gate owner's write lane (compared without case); None otherwise."""
    for agent in sorted(GATE_OWNER_AGENTS):
        for glob in (boundaries.get("agents") or {}).get(agent, []):
            if isinstance(glob, str) and _lane_regex(glob).match(path):
                return f"lies in {agent}'s write lane {glob}; the set is never mixed with a gate folder"
    return None


def docs_root_disk_problem(root: str, repo: Path) -> str | None:
    """Why the root on disk cannot be used: a link or junction in any existing part of its path, a deepest existing
    part that resolves to another folder, a root that is no folder, or a specs/, runbooks/ or _archive/ in it that is
    a link, a junction or a file (the security review of issue #75 item 13); None otherwise, also when the root does
    not exist yet."""
    repo = Path(repo)
    current = existing = repo
    try:
        for part in root.split("/"):
            current = current / part
            if current.is_symlink() or current.is_junction():
                return "must not pass through a link or junction"
            if not os.path.lexists(current):
                break
            existing = current
        stated = os.path.normcase(os.path.abspath(repo.resolve() / existing.relative_to(repo)))
        if os.path.normcase(str(existing.resolve())) != stated:
            return "must resolve to the folder it names (a short name, link or junction names another one)"
        if existing != current or existing == repo:
            return None  # the root does not exist yet
        if not stat.S_ISDIR(os.lstat(existing).st_mode):
            return "must be a folder"
        for name in DOCS_SUBFOLDERS:
            folder = existing / name
            if os.path.lexists(folder) and (folder.is_symlink() or folder.is_junction()
                                            or not stat.S_ISDIR(os.lstat(folder).st_mode)):
                return f"must hold {name}/ only as a folder of its own, never a link, junction or file"
    except OSError:
        return "cannot be checked on disk"
    return None
_LINT_SUFFIX = re.compile(r"\.[a-z0-9][a-z0-9._-]{0,29}")
# file types a project may not add to check 21: it reads them, and they hold keys (issue #75, design review)
SECRET_SUFFIXES = (".pem", ".key", ".pfx", ".p12", ".p8", ".snk", ".jks", ".keystore", ".kdbx", ".ppk", ".asc",
                   ".gpg", ".der", ".crt", ".keytab", ".envrc", ".netrc", ".tfvars", ".env")


def secret_file_name(name: str) -> bool:
    """Whether a file name, or a file type a project lists, names a secret: a dotenv file (`.env`, `.env.<x>` or a
    name ending with `.env`; `.env.example` is the one exception, as the secret guard has it) or a key or certificate
    store. Check 21 never reads such a file, whatever type list matched it (the security review of issue #75: a
    listed `.local` matched `.env.local`, and the core `.json` a `.env.json`)."""
    lower = name.casefold()
    if lower == ".env.example":
        return False
    return lower.endswith(SECRET_SUFFIXES) or ".env." in lower or lower.startswith(".env")
_LINT_MESSAGE = re.compile(r"[ -~]{1,200}")


def selection_problem(value: object, reviewed: dict[str, frozenset], what: str) -> str | None:
    """Why a pack's `{program: [names]}` selection is not allowed, or None."""
    if not isinstance(value, dict) or not value or not set(value) <= set(reviewed):
        return f"{what} must map reviewed programs to lists"
    for program, names in value.items():
        if not isinstance(names, list) or not 1 <= len(names) <= 200 or len(set(map(str, names))) != len(names):
            return f"{what} must hold 1 to 200 distinct names per program"
        if not all(isinstance(n, str) and n in reviewed[program] for n in names):
            return f"{what} may only select names from the reviewed list in core"
    return None


def _lint_patterns(entry: int, value: object) -> list[tuple[str, str, str | None]]:
    """A pack's lint patterns, [{pattern, message, allowed_if?}], each pattern held to the pack pattern rules."""
    if not isinstance(value, list) or not 1 <= len(value) <= LINT_PATTERNS_MAX:
        _pack_invalid(entry, f"lint_patterns must hold 1 to {LINT_PATTERNS_MAX} items")
    out = []
    for item in value:
        if not isinstance(item, dict) or not {"pattern", "message"} <= set(item) <= {"pattern", "message", "allowed_if"}:
            _pack_invalid(entry, "a lint pattern must have pattern and message, and may have allowed_if")
        if not isinstance(item["message"], str) or not _LINT_MESSAGE.fullmatch(item["message"]):
            _pack_invalid(entry, "a lint message is not allowed")
        _pack_pattern(entry, item["pattern"])
        if "allowed_if" in item:
            _pack_pattern(entry, item["allowed_if"])
        out.append((item["pattern"], item["message"], item.get("allowed_if")))
    return out


def _pack_invalid(entry: int, reason: str) -> None:
    raise ProjectConfigError("pack-invalid", f"has an installed pack (packs entry {entry}) whose data file is "
                                             f"invalid ({reason})") from None


def _packs(value: object, packs_dir: Path | None) -> dict:
    """Check every installed pack; returns what the packs add, merged: agent grants, pre-push steps and environment
    (per pack, in the order the packs are declared), allowed options and verbs, and lint patterns."""
    packs = _object(value, "packs")
    if len(packs) > 10:
        _invalid("packs", "must hold 0 to 10 items")
    grants: dict[str, set[str]] = {}
    steps: dict[str, list[dict]] = {}
    envs: dict[str, dict] = {}
    options: dict[str, set[str]] = {}
    verbs: dict[str, set[str]] = {}
    lint: list[tuple[str, str, str | None]] = []
    opt_ins: list[tuple[str, str]] = []  # (key path, GitHub feature) for each set key whose spec names a feature
    for entry, (name, config) in enumerate(packs.items(), start=1):
        _match(name, _PACK_NAME, "packs", "a pack name")
        if name in _RESERVED_NAMES:
            _invalid("packs", "must not use a reserved device name")
        spec = _load_pack_data(name, packs_dir, entry)
        _check_object(_object(config, f"packs entry {entry}"), spec["keys"], f"packs entry {entry}")
        for agent, items in spec.get("agent_tools", {}).items():
            grants.setdefault(agent, set()).update(items)
        if "prepush_steps" in spec:
            steps[name] = spec["prepush_steps"]
        if "prepush_env" in spec:
            envs[name] = spec["prepush_env"]
        for program, names in spec.get("allowed_options", {}).items():
            options.setdefault(program, set()).update(names)
        for program, names in spec.get("allowed_verbs", {}).items():
            verbs.setdefault(program, set()).update(names)
        lint += spec.get("_lint_patterns", [])
        opt_ins += [(f"packs entry {entry}.{key}", sub["github_feature"]) for key, sub in spec["keys"].items()
                    if "github_feature" in sub and key in config]
    return {"agent_tools": {agent: sorted(items) for agent, items in sorted(grants.items())},
            "prepush_steps": steps, "prepush_env": envs,
            "allowed_options": {p: sorted(n) for p, n in sorted(options.items())},
            "allowed_verbs": {p: sorted(n) for p, n in sorted(verbs.items())},
            "lint_patterns": lint, "_feature_opt_ins": opt_ins}


def _load_pack_data(name: str, packs_dir: Path | None, entry: int) -> dict:
    if packs_dir is None:
        raise ProjectConfigError("pack-missing", "declares a pack but the pack data folder is not available")
    path = Path(packs_dir) / f"{name}.json"
    try:
        mode = os.lstat(path).st_mode
    except FileNotFoundError:
        raise ProjectConfigError("pack-missing", f"declares a pack (packs entry {entry}) whose data file in "
                                                 ".claude/packs/ is missing") from None
    except OSError:
        _pack_invalid(entry, "unreadable")
    if stat.S_ISLNK(mode) or not stat.S_ISREG(mode):
        _pack_invalid(entry, "not a regular file")
    try:
        with open(path, "rb") as fh:
            if not stat.S_ISREG(os.fstat(fh.fileno()).st_mode):  # the file was swapped after the check above
                _pack_invalid(entry, "not a regular file")
            raw = fh.read(PACK_MAX_BYTES + 1)
    except OSError:
        _pack_invalid(entry, "unreadable")
    if len(raw) > PACK_MAX_BYTES:
        _pack_invalid(entry, "too large")
    try:
        text = raw.decode("utf-8-sig")
    except UnicodeDecodeError:
        _pack_invalid(entry, "not UTF-8 text")
    if _nesting_depth(text) > PROJECT_MAX_DEPTH:
        _pack_invalid(entry, "nested too deep")
    try:
        spec = json.loads(text, object_pairs_hook=_no_duplicate_keys)
    except (_DuplicateKey, ValueError, RecursionError):
        _pack_invalid(entry, "not valid JSON or a duplicate key")
    if not isinstance(spec, dict) \
            or not {"schema", "name", "keys"} <= set(spec) <= PACK_TOP_KEYS \
            or spec["schema"] != 1 or spec["name"] != name or not isinstance(spec["keys"], dict) \
            or len(spec["keys"]) > PACK_MAX_KEYS:
        _pack_invalid(entry, "wrong top level")
    if "agent_tools" in spec and grants_problem(spec["agent_tools"]):
        _pack_invalid(entry, "agent_tools: " + grants_problem(spec["agent_tools"]))
    for key, sub in spec["keys"].items():
        if not isinstance(key, str) or not _NAME.fullmatch(key.replace("_", "-")):
            _pack_invalid(entry, "a key name is not allowed")
        _check_spec(entry, sub, 1)
    if "prepush_env" in spec and prepush_env_problem(spec["prepush_env"], spec["keys"]):
        _pack_invalid(entry, prepush_env_problem(spec["prepush_env"], spec["keys"]))
    if "prepush_steps" in spec and steps_problem(spec["prepush_steps"], spec["keys"]):
        _pack_invalid(entry, steps_problem(spec["prepush_steps"], spec["keys"]))
    for field, reviewed in (("allowed_options", REVIEWED_OPTIONS), ("allowed_verbs", REVIEWED_VERBS)):
        if field in spec and selection_problem(spec[field], reviewed, field):
            _pack_invalid(entry, selection_problem(spec[field], reviewed, field))
    if "lint_patterns" in spec:
        spec["_lint_patterns"] = _lint_patterns(entry, spec["lint_patterns"])
    return spec


def _pack_pattern(entry: int, text: object) -> None:
    if not isinstance(text, str) or not 1 <= len(text) <= 300 or _INLINE_FLAG.search(text) \
            or _GROUP_REFERENCE.search(text.replace("\\\\", "")):
        _pack_invalid(entry, "a pattern is not allowed")
    try:
        re.compile(text)
    except (re.error, OverflowError, RecursionError, ValueError):
        _pack_invalid(entry, "a pattern does not compile")
    if _repeats_ambiguously(text):
        _pack_invalid(entry, "a pattern repeats an alternation or another repeat")


def _check_spec(entry: int, spec: object, depth: int) -> None:
    if not isinstance(spec, dict) or spec.get("kind") not in PACK_KINDS or depth > 3:
        _pack_invalid(entry, "a key spec is not allowed")
    kind = spec["kind"]
    if not set(spec) <= {"kind", "required", "github_feature"} | _KIND_PARAMS[kind]:
        _pack_invalid(entry, "a key spec has an unknown parameter")
    if "github_feature" in spec and not (isinstance(spec["github_feature"], str) and _NAME.fullmatch(spec["github_feature"])):
        _pack_invalid(entry, "github_feature must name a feature of the GitHub feature map")
    if "required" in spec and not isinstance(spec["required"], bool):
        _pack_invalid(entry, "required must be true or false")
    for param in ("pattern", "item_pattern", "value_pattern"):
        if param in spec:
            _pack_pattern(entry, spec[param])
    for param in ("min", "max", "min_items", "max_items", "max_pairs", "max_length"):
        if param in spec and (isinstance(spec[param], bool) or not isinstance(spec[param], int)
                              or not 0 <= spec[param] <= 1000):
            _pack_invalid(entry, "a limit is not allowed")
    if "unique" in spec and not isinstance(spec["unique"], bool):
        _pack_invalid(entry, "unique must be true or false")
    if spec.get("min", 0) > spec.get("max", 1000) or spec.get("min_items", 0) > spec.get("max_items", 1000):
        _pack_invalid(entry, "a minimum is above its maximum")
    if kind == "string" and "pattern" not in spec:
        _pack_invalid(entry, "a string key needs a pattern")
    if kind == "pairs":
        options = spec.get("options")
        if not isinstance(options, list) or not 1 <= len(options) <= 50 \
                or not all(isinstance(o, str) and 1 <= len(o) <= 60 for o in options) or "value_pattern" not in spec:
            _pack_invalid(entry, "pairs need options and a value pattern")
    if kind == "env_name":
        # an allow-list, never a deny list (ADR 0008): each name a reviewed, neutral one that the deny pattern lets pass
        names = spec.get("names")
        if not isinstance(names, list) or not 1 <= len(names) <= ENV_NAMES_MAX \
                or not all(isinstance(n, str) and _ENV_NAME.fullmatch(n) and not ENV_DENY.match(n) for n in names) \
                or len(set(names)) != len(names):  # the type first: set() of a list item would raise
            _pack_invalid(entry, "an env_name key needs a list of names it accepts")
    if kind == "object":
        keys = spec.get("keys")
        if not isinstance(keys, dict) or not 1 <= len(keys) <= PACK_MAX_KEYS:
            _pack_invalid(entry, "an object spec needs keys")
        for key, sub in keys.items():
            if not isinstance(key, str) or not _NAME.fullmatch(key.replace("_", "-")):
                _pack_invalid(entry, "a key name is not allowed")
            _check_spec(entry, sub, depth + 1)


def _check_object(obj: dict, keys: dict, path: str) -> None:
    for key, sub in keys.items():
        if sub.get("required", False) and key not in obj:
            raise ProjectConfigError("missing-key", f"is missing the required key {key} in {path}")
    if any(key not in keys for key in obj):
        raise ProjectConfigError("unknown-key", f"has a key that is not in the schema in {path}")
    for key, value in obj.items():
        _check_value(value, keys[key], f"{path}.{key}")


def _check_value(value: object, spec: dict, path: str) -> None:
    kind = spec["kind"]
    if kind == "string":
        _match(_string(value, path, spec.get("min", 1), spec.get("max", 200)), re.compile(spec["pattern"], re.S),
               path, "the allowed form")
    elif kind == "env_name":
        name = _string(value, path, 1, 64)
        _match(name, _ENV_NAME, path, "an upper-case environment variable name")
        if ENV_DENY.match(name):
            _invalid(path, "must not name an environment variable that changes how programs load or run")
        if name not in spec["names"]:
            _invalid(path, f"must be one of the names the pack accepts: {', '.join(spec['names'])} (ADR 0008; "
                           "another name needs a Norma release)")
    elif kind == "string_list":
        items = _strings(value, path, spec.get("min_items", 0), spec.get("max_items", 50), spec.get("unique", False),
                         spec.get("max_length", 200))
        if "item_pattern" in spec:
            pattern = re.compile(spec["item_pattern"], re.S)
            for i, item in enumerate(items):
                _match(item, pattern, f"{path}[{i}]", "the allowed form")
    elif kind == "pairs":
        flat = _strings(value, path, 0, spec.get("max_pairs", 20) * 2, length=100)
        if len(flat) % 2:
            _invalid(path, "must hold option and value pairs")
        pattern = re.compile(spec["value_pattern"], re.S)
        for i in range(0, len(flat), 2):
            if flat[i] not in spec["options"]:
                _invalid(f"{path}[{i}]", "must be one of the allowed options")
            _match(flat[i + 1], pattern, f"{path}[{i + 1}]", "the allowed form")
    else:  # object
        _check_object(_object(value, path), spec["keys"], path)
