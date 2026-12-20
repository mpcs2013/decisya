#!/usr/bin/env python3
"""The usage capture (ADR 0006): an issue's Claude Code development usage, in counts only.

Usage (from the repository root, by the main session; never by a listed agent):
  python .claude/scripts/capture.py start <n> --where this-machine|sandbox
  python .claude/scripts/capture.py finish <n> [--other-accounts] [--no-start]

`start` (at G0) records the issue's start time and where it runs, as start-<n>.json in the capture folder
(usage.capture_folder in .claude/project.json). `finish` (after the owner confirms the merge) reads Claude Code's
session records for this repository and writes capture-<id>.json, format 1.0.0: usage per model, source and agent for
issue <n>, and a second capture, with issue null, for usage on branches that belong to no issue. To find this
repository's sessions it opens only the project folders whose name is the one Claude Code gives (after the path) a
root of this repository, a worktree a start or finish saw, or an existing subfolder of one of them; never a folder
that only starts with such a name, nor one whose name an existing path outside the repository also gives (two paths'
folder names can collide): it follows the name from the drive root, listing folder names only, never into a link, a
share or a folder the secret guard blocks, and a folder it cannot clear stays closed and the capture is partial. It
parses the first records of each session file there up to the first that has a `cwd`, and keeps only whether that
`cwd` is this repository's. Records are taken
by the issue's `issue/<n>-` branch, not by time, so work before a late start is counted while its records are still
on the machine; the retention check uses the earlier of the start and the branch's first record. With `usage.finish` set to
`hold` in .claude/project.json, `finish` reads and writes nothing. Of this repository's records it keeps only the usage fields of assistant records, counts each
message id once (ledger.jsonl) and never prints a value from a record.
A capture is linked into place and never overwritten. A gap is a `partial` or `missing` status with a reason, never a
zero. The capture folder sits in the main checkout, shared by every worktree, and must be ignored by git as a folder;
the script writes nothing otherwise. Session records live per user account: when another account worked on the issue,
--other-accounts marks the capture `partial`, and the same finish under that account captures its share.
A number with no start record and no usage on its branch is refused and no capture is written: a mistyped number or a
finish before its start would otherwise leave a permanent `missing` capture (issue #64 item 30). --no-start records
that gap as a `missing` capture anyway, for an issue whose start was forgotten and whose records are gone.

Each worktree a start or finish sees is remembered (worktrees.json), and its records are read while git still lists it
as a worktree of this repository: a worktree deleted without `git worktree remove` stays listed until git prunes it.
A remembered path git no longer lists is dropped, since nothing else on disk ties it to this repository, and the
capture is partial. A project folder is opened only if every session file in it gives a `cwd` of this repository: one
that holds another path's session (a removed path that gave the same name), or a session whose `cwd` cannot be read,
stays closed, and the capture is partial.

Exit 0 = done; 1 = stopped, with the reason: git could not be run; there is no main checkout, or the folder is not a
plain folder or not git-ignored as a folder; another capture is running; a capture name exists; the folder cannot hold
a second link; the ledger or worktrees.json could not be written; a capture's temporary file could not be removed; or
another file error in the folder (each capture written before the stop is printed); 2 = usage, or
.claude/project.json cannot be used.
"""
from __future__ import annotations

import sys

if sys.version_info < (3, 12):  # an older interpreter stops here with a clear message, not a traceback
    sys.stderr.write("norma: this needs Python 3.12 or newer, found %d.%d; fix the interpreter on PATH.\n" % sys.version_info[:2])
    sys.exit(2)

import argparse
import codecs
import contextlib
import importlib.util
import json
import os
import re
import secrets
import stat
import subprocess
from datetime import datetime, timedelta, timezone
from pathlib import Path

SELF = Path(__file__).resolve()
ROOT = SELF.parents[2]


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

FORMAT_VERSION = "1.0.0"
MAX_FILE_BYTES = 512 * 1024 * 1024  # a session record file larger than this is skipped (the capture is then partial)
MAX_LINE_BYTES = 16 * 1024 * 1024
MAX_HEAD_BYTES = 64 * 1024 * 1024  # how far into a session file its `cwd` is looked for
MAX_META_BYTES = 1024 * 1024
MAX_TOKENS = 10 ** 12  # a count above this is not a real count
MAX_ENTRIES = 50
RETENTION_DAYS = 30  # Claude Code removes session records older than this by default
MODEL = re.compile(r"[A-Za-z0-9._:/@+-]+(?:\[[a-z0-9]{1,8}\])?")
AGENT = re.compile(r"[A-Za-z0-9._-]+(?::[A-Za-z0-9._-]+)?")
MESSAGE_ID = re.compile(r"[A-Za-z0-9_-]{1,200}")
ISSUE_BRANCH = re.compile(r"issue/([1-9][0-9]{0,8})-")
SYNTHETIC = "<synthetic>"  # the model name of a message Claude Code writes itself
TOKEN_FIELDS = (("input_tokens", "input_tokens"), ("output_tokens", "output_tokens"),
                ("cache_read_input_tokens", "cache_read_tokens"), ("cache_creation_input_tokens", "cache_creation_tokens"))


class CaptureError(Exception):
    pass


def git(*args: str, cwd: Path = ROOT) -> subprocess.CompletedProcess:
    try:
        return subprocess.run([claudecfg.trusted_program("git", ROOT), *args], cwd=cwd, capture_output=True,
                              text=True, encoding="utf-8", check=False, timeout=60)
    except (OSError, subprocess.TimeoutExpired):
        raise CaptureError("git could not be run; nothing written") from None


def utc(moment: datetime) -> str:
    return moment.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def parse_time(text: object) -> datetime | None:
    """A record's time in UTC, or None for anything that is not a plausible time (a year far off cannot be printed)."""
    if not isinstance(text, str) or len(text) > 40:
        return None
    try:
        moment = datetime.fromisoformat(text.replace("Z", "+00:00"))
        if moment.tzinfo is None:
            return None
        moment = moment.astimezone(timezone.utc)
    except (ValueError, OverflowError):
        return None
    return moment if 2000 <= moment.year <= 9998 else None


# IO_REPARSE_TAG_CLOUD and IO_REPARSE_TAG_CLOUD_1 to _F: a folder a cloud-sync client (OneDrive, for example) keeps
# as a placeholder. It is a real folder, not a link to another place, so a folder with this tag counts as plain.
CLOUD_TAG_MASK, CLOUD_TAG = 0xFFFF0FFF, 0x9000001A


def plain(path: Path, kind: str) -> bool:
    """Whether a path is itself a regular file ("file") or folder ("dir"): never a link, junction or other reparse
    point, except a cloud-sync placeholder folder. Checked without following one, so a link to a network share is
    never contacted. A file placeholder still does not count: reading it would fetch it from the cloud."""
    try:
        info = os.lstat(path)
    except (OSError, ValueError):
        return False
    reparse = getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    cloud = kind == "dir" and (getattr(info, "st_reparse_tag", 0) & CLOUD_TAG_MASK) == CLOUD_TAG
    if stat.S_ISLNK(info.st_mode) or (reparse and not cloud):
        return False
    return stat.S_ISDIR(info.st_mode) if kind == "dir" else stat.S_ISREG(info.st_mode)


def main_checkout() -> Path:
    """The main checkout, which holds the capture folder for every worktree: one ledger and one lock per repository,
    so two worktrees never count a message twice, and removing a worktree never removes a capture."""
    run = git("rev-parse", "--path-format=absolute", "--git-common-dir")
    common = Path(run.stdout.strip()) if run.returncode == 0 and run.stdout.strip() else None
    if common is None or common.name.lower() != ".git" or not plain(common.parent, "dir"):
        raise CaptureError("the repository has no main checkout that is a plain folder (not a link or junction; a "
                           "cloud-sync folder counts as plain) to hold the capture folder; nothing written")
    return common.parent


def capture_folder(project: dict) -> Path:
    """The capture folder in the main checkout, after checking that git ignores the folder itself: no line can then
    re-include a file in it, and a capture leaves the machine only by the copy job."""
    rel = project["usage"]["capture_folder"]
    base = main_checkout()
    refused = (f"usage.capture_folder {rel} is not ignored by git as a folder: add /{rel}/ to .gitignore; "
               "nothing written")
    if git("check-ignore", "-q", f"{rel}/probe", cwd=base).returncode != 0:
        raise CaptureError(refused)
    path = base
    for part in rel.split("/"):
        path = path / part
        if os.path.lexists(path) and not plain(path, "dir"):
            raise CaptureError(f"usage.capture_folder {rel} is not a plain folder (a link or a file); nothing written")
    created = not os.path.lexists(path)
    path.mkdir(parents=True, exist_ok=True)
    if git("check-ignore", "-q", rel, cwd=base).returncode != 0:  # the folder, now that it exists
        if created:
            with contextlib.suppress(OSError):
                path.rmdir()
        raise CaptureError(refused)
    return path


# --- reading Claude Code's session records ---

def same_path(path: str | os.PathLike) -> str:
    """A path as text, for comparison: never resolved, so a path from a record never touches the file system."""
    return os.path.normcase(os.path.normpath(path))


def on_local_disk(text: str) -> bool:
    """Whether a path is local: not a UNC path (\\\\<host>\\<share>, //<host>/<share>) and, on Windows, not on a mapped
    network drive. Asking never contacts a share. On other systems a network mount looks like any folder."""
    if text.startswith(("\\\\", "//")):
        return False
    if os.name != "nt":
        return True
    import ctypes
    from ctypes import wintypes
    drive = os.path.splitdrive(text)[0]
    kind = ctypes.windll.kernel32.GetDriveTypeW
    kind.argtypes, kind.restype = [wintypes.LPCWSTR], wintypes.UINT
    return bool(drive) and kind(drive + "\\") != 4  # DRIVE_REMOTE


def short_form(path: str | os.PathLike) -> str | None:
    """The Windows 8.3 short form of one of this repository's own paths, or None. Never called on a path from a
    record; a UNC path or a path on a mapped network drive is passed over, so this never contacts a share."""
    text = str(path)
    if os.name != "nt" or not on_local_disk(text):
        return None
    import ctypes
    from ctypes import wintypes
    get = ctypes.windll.kernel32.GetShortPathNameW
    get.argtypes, get.restype = [wintypes.LPCWSTR, wintypes.LPWSTR, wintypes.DWORD], wintypes.DWORD
    buffer = ctypes.create_unicode_buffer(32768)
    size = get(text, buffer, len(buffer))
    return buffer.value if 0 < size < len(buffer) else None


def still_ours(worktree: Path, common: Path) -> bool:
    """Whether an existing worktree git lists is still one of this repository's: its `.git` is a plain file (no link)
    whose `gitdir:` names a folder in this repository's `worktrees` folder. Only that one small file is read; git
    never runs there (issue #64, security review)."""
    dotgit = worktree / ".git"
    if not plain(dotgit, "file"):
        return False
    try:
        with open(dotgit, "rb") as fh:
            raw = fh.read(4097)
        text = raw.decode("utf-8").strip() if len(raw) <= 4096 else ""
        if not text.startswith("gitdir:"):
            return False
        gitdir = Path(text[len("gitdir:"):].splitlines()[0].strip())
        gitdir = gitdir if gitdir.is_absolute() else worktree / gitdir
        return same_path(os.path.realpath(gitdir.parent)) == same_path(os.path.realpath(common / "worktrees"))
    except (OSError, UnicodeDecodeError, ValueError, IndexError):
        return False


def root_forms() -> tuple[set[str], set[str]]:
    """This repository's root and every worktree git lists, as the paths a session's `cwd` would hold: (the long
    forms, resolved and as given; the 8.3 short forms of those that exist, since a session started through a short
    path records that form). A short form cannot be worked out once its folder is gone, so only long forms are
    remembered."""
    roots = [ROOT]
    listing = git("worktree", "list", "--porcelain").stdout
    listed = [Path(line[len("worktree "):]) for line in listing.splitlines() if line.startswith("worktree ")]
    common = git("rev-parse", "--path-format=absolute", "--git-common-dir").stdout.strip()
    # the first listed is the main checkout; a linked worktree that exists counts only while it is still this
    # repository's: another repository made at a deleted worktree's path is listed again, without its prunable mark
    roots += [path for i, path in enumerate(listed)
              if i == 0 or not os.path.lexists(path) or (common and still_ours(path, Path(common)))]
    forms = {form for root in roots for form in (str(root), os.path.realpath(root))}
    shorts = {short for form in forms if (short := short_form(form))}
    long = {same_path(form) for form in forms}
    return long, {same_path(short) for short in shorts} - long


def repository_roots() -> list[str]:
    """Every form of this repository's roots (root_forms)."""
    long, short = root_forms()
    return sorted(long | short)


def belongs_here(cwd: object, roots: list[str]) -> bool:
    """Whether a record's `cwd` is a repository root or inside one. Only a local absolute path is compared: a network
    path (\\\\<host>\\<share>, //<host>/<share>) is never taken, so no share is ever contacted."""
    if not isinstance(cwd, str) or not 0 < len(cwd) <= 4096 or "\x00" in cwd:
        return False
    if cwd.startswith(("\\\\", "//")) or not os.path.isabs(cwd):
        return False
    path = same_path(cwd)
    return any(path == root or path.startswith(root.rstrip(os.sep) + os.sep) for root in roots)


FOLDER_CHAR = re.compile(r"[^A-Za-z0-9]")  # Claude Code names a project folder after its path, these as "-"
MAX_FOLDER_NAME = 200  # a longer folder name may be cut there and given a suffix, so only its first part decides
MAX_SUBFOLDER_VISITS = 10_000  # folders looked at while matching one name to a subfolder; past it, no match


def encoded(path: str) -> str:
    """The project folder name Claude Code gives a path, compared without case (the drive letter's case varies
    between sessions)."""
    # Claude Code replaces each UTF-16 unit, so a character outside the Basic Multilingual Plane gives two
    return FOLDER_CHAR.sub(lambda m: "--" if ord(m.group(0)) > 0xFFFF else "-", path).lower()


def folder_names(roots: list[str]) -> set[str]:
    """The project folder names Claude Code gives this repository's roots."""
    return {encoded(root) for root in roots}


def same_name(name: str, own: str) -> bool:
    """Whether a folder name is the name `own`; a long one is compared by the part Claude Code keeps."""
    return name == own or len(own) > MAX_FOLDER_NAME and name[:MAX_FOLDER_NAME] == own[:MAX_FOLDER_NAME]


def may_belong(name: str, names: set[str]) -> bool:
    """Whether a project folder's name is the name of one of this repository's roots: the repository, a worktree, or
    a worktree a start or finish saw before. A session started in a subfolder is matched by subfolder_match."""
    name = name.lower()
    return any(same_name(name, own) for own in names)


def child_prefix(folder: Path) -> str:
    """The start every subfolder's name takes: the folder's own name and the separator's "-" (a drive root, D:\\,
    already ends in its separator), taken from the path itself, never by joining names."""
    return encoded(str(folder / "x"))[:-1]


def fits(name: str, prefix: str) -> bool:
    """Whether a folder name may continue with `prefix`; past MAX_FOLDER_NAME only the part Claude Code keeps counts."""
    return name.startswith(prefix) if len(prefix) <= MAX_FOLDER_NAME else \
        name[:MAX_FOLDER_NAME] == prefix[:MAX_FOLDER_NAME]


def path_kind(path: Path) -> str | None:
    """What a path is, checked without following it: "dir" or "file" as plain() takes them, "link" for a link,
    junction or other reparse point (never followed, so a link to a share is never contacted), "other", None when
    nothing is there, or "unknown" when it cannot be checked (access denied, for example)."""
    try:
        info = os.lstat(path)
    except (FileNotFoundError, NotADirectoryError):
        return None
    except (OSError, ValueError):
        return "unknown"
    reparse = getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    cloud = stat.S_ISDIR(info.st_mode) and (getattr(info, "st_reparse_tag", 0) & CLOUD_TAG_MASK) == CLOUD_TAG
    if stat.S_ISLNK(info.st_mode) or (reparse and not cloud):
        return "link"
    return "dir" if stat.S_ISDIR(info.st_mode) else "file" if stat.S_ISREG(info.st_mode) else "other"


def name_search(name: str, start: Path, blocked: list[str], limit: int,
                what: str) -> tuple[list[tuple[Path, str]], set[str]]:
    """The existing paths under `start` that Claude Code gives the project folder name `name` (lower case), each with
    its path_kind, and why the search could not rule out another. The name is followed level by level, each level's
    name taken from its path: a folder is entered only when the name continues its name and "-", so a path that only
    shares a name and a "-" is never entered (issue #51 item 1). Only names are listed; no file is opened. A link or
    junction is never followed (one that itself gives the name is a path that gives it), a folder the secret guard
    blocks is never listed (issue #53 item 3), and the search stops after `limit` entries."""
    found: list[tuple[Path, str]] = []
    reasons: set[str] = set()
    visits = 0

    def walk(folder: Path) -> bool:  # False stops the whole search
        nonlocal visits
        try:
            with os.scandir(folder) as entries:
                names = sorted(entry.name for entry in entries)
        except OSError:
            reasons.add(f"the {what} could not list a folder on the way")
            return True
        for entry in names:
            visits += 1
            if visits > limit:
                reasons.add(f"the {what} stopped at {limit} folders")
                return False
            path = folder / entry
            exact, deeper = same_name(name, encoded(str(path))), fits(name, child_prefix(path))
            if not (exact or deeper):
                continue
            if claudecfg.guard_blocks(entry, blocked):
                reasons.add(f"the {what} never enters a folder the secret guard blocks")
                continue
            kind = path_kind(path)
            if kind == "unknown":  # listed but not checkable: it may give the name, or lead to a path that does
                reasons.add(f"the {what} could not check a folder on the way")
                continue
            if exact and kind in ("dir", "link"):
                found.append((path, kind))
            if deeper and kind in ("dir", "link") and len(child_prefix(path)) > MAX_FOLDER_NAME:
                # past the part of a name Claude Code keeps, every folder below would fit: the name no longer leads,
                # so the walk stops here and says so (issue #64 item 15)
                reasons.add(f"the {what} cannot follow a name past {MAX_FOLDER_NAME} characters")
            elif deeper and kind == "link":
                reasons.add(f"the {what} never follows a link or junction")
            elif deeper and kind == "dir" and not walk(path):
                return False
        return True

    walk(start)
    return found, reasons


def subfolder_match(name: str, roots: list[str], limits: set[str] | None = None, *,
                    blocked: list[str] | tuple[str, ...]) -> bool:
    """Whether a project folder's name is the one Claude Code gives an existing plain subfolder of a root (a session
    started there), found by name_search, so a sibling path that only shares a root's name and a "-" (<root>-x,
    <root>.x, <root>_x without a subfolder x) is never taken. Another path can still give the same name; shared_name
    then keeps the folder closed. A root on a Windows network share (a UNC path or a mapped drive) is never searched;
    when a name could be such a root's subfolder, or the search could not rule a subfolder out, the reason goes into
    `limits`."""
    name = name.lower()
    for root in roots:
        if not fits(name, child_prefix(Path(root))):  # the name alone: nothing on disk is touched for this
            continue
        if not on_local_disk(root):
            if limits is not None:
                limits.add("a session started in a subfolder of a root on a network share may be missing: such a "
                           "root is never searched")
            continue
        found, reasons = name_search(name, Path(root), list(blocked), MAX_SUBFOLDER_VISITS, "subfolder search")
        if limits is not None:
            limits |= {f"a session started in a subfolder may be missing: {reason}" for reason in reasons}
        if any(kind == "dir" for _, kind in found):
            return True
    return False


MAX_NAME_CHECK_VISITS = 10_000  # entries looked at while checking one folder name from the drive root; past it, closed


def drive_root(name: str) -> Path | None:
    """Where a project folder name's path starts: on Windows the drive its name begins with (c-- is C:\\), elsewhere
    /; None for a name no local path gives (a UNC path's begins with --)."""
    if os.name == "nt":
        drive = re.match(r"([a-z])--", name)
        return Path(drive.group(1).upper() + ":\\") if drive else None
    return Path("/") if name.startswith("-") else None


def shared_name(name: str, roots: list[str], limits: set[str], *, blocked: list[str] | tuple[str, ...]) -> bool:
    """Whether a project folder of this repository stays closed (issue #53 item 1): an existing path outside this
    repository's roots gives the same name (a subfolder <root>\\x and a sibling <root>-x, or a path split differently
    higher up), so its session files would be among this repository's, or the search from the drive root could not
    rule such a path out (a link, a blocked folder, a folder it could not list, its limit, or a name it cannot follow
    without contacting a share). The reason goes into `limits`, so the capture is partial."""
    name = name.lower()
    closed = "a project folder of this repository was not opened"
    start = drive_root(name)
    if start is None or not on_local_disk(str(start)):
        limits.add(f"{closed}: its name cannot be checked without contacting a network share")
        return True
    found, reasons = name_search(name, start, list(blocked), MAX_NAME_CHECK_VISITS, "folder-name check")
    if any(not belongs_here(str(path), roots) for path, _ in found):
        limits.add(f"{closed}: another path on this machine gives it the same name")
        return True
    limits |= {f"{closed}: {reason}" for reason in reasons}
    return bool(reasons)


ANY_NAME = re.compile(r".+")
SESSION_FILE = re.compile(r".+\.jsonl")
AGENT_FILE = re.compile(r"agent-[A-Za-z0-9_-]{1,100}\.jsonl")


def listed(folder: Path, kind: str, names: re.Pattern[str]) -> list[Path]:
    """The plain files or folders directly in a plain folder whose names match, listed without following a link."""
    if not plain(folder, "dir"):
        return []
    try:
        with os.scandir(folder) as found:
            entries = sorted(entry.name for entry in found)
    except OSError:
        return []
    return [folder / name for name in entries if names.fullmatch(name) and plain(folder / name, kind)]


def lines(fh, budget: int | None = None):
    """The lines of a file, each at most MAX_LINE_BYTES: a longer line is consumed in pieces and given as None. With a
    budget, reading stops once that many bytes are read, even inside a line."""
    while raw := fh.readline(MAX_LINE_BYTES + 1):
        if len(raw) <= MAX_LINE_BYTES or raw.endswith(b"\n"):
            yield raw
        else:
            while (rest := fh.readline(MAX_LINE_BYTES)) and not rest.endswith(b"\n"):
                if budget is not None and fh.tell() > budget:
                    return
            yield None
        if budget is not None and fh.tell() > budget:
            return


# The pieces of a record as json.loads takes them, each matched at a known position, so a scan is linear in the line
# whatever it holds (the security review of issue #68): white space; a whole string with only the escapes JSON
# defines and no raw control character (the unrolled form, which also fails in linear time when it does not close);
# a number or literal, NaN and Infinity included, as json.loads accepts them.
_WS = re.compile(rb"[ \t\r\n]*")
_STRING = re.compile(rb'"[^\x00-\x1f"\\]*(?:\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4})[^\x00-\x1f"\\]*)*"')
_SCALAR = re.compile(rb"-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?|true|false|null|NaN|-?Infinity")
# a line nested deeper counts as no record: Claude Code's records nest a few levels; json.loads, which the scan
# replaced, stopped only near Python's recursion limit, so a record between the two depths now gives no `cwd`
_MAX_DEPTH = 500
_NO_CWD = object()


def top_level_cwd(raw: bytes) -> object:
    """The top-level `cwd` of one record line, or _NO_CWD when the line has none or is not a whole JSON object. The
    line is checked against JSON's grammar piece by piece, but only the top-level key names and the `cwd` value are
    decoded: every other value, the message first, is stepped over, never built (issue #68 item 2). A `cwd` that is
    not a string gives None, and so does a top-level `cwd` key given twice, however spelt: a record that names two
    paths is no record of this repository's (issue #75 item 10). Two differences from json.loads, on purpose: that
    one, where json.loads keeps the last value; and bytes that are not UTF-8 inside another value are not decoded, so
    they do not hide the `cwd`; in a top-level key or the `cwd` itself they make the line no record."""
    raw = raw.removeprefix(codecs.BOM_UTF8)
    pos = _WS.match(raw).end()
    if raw[pos:pos + 1] != b"{":
        return _NO_CWD
    found, stack, expect, cwd_next, cwd_keys = _NO_CWD, [], "value", False, 0
    while True:
        pos = _WS.match(raw, pos).end()
        char = raw[pos:pos + 1]
        if not char:
            return _NO_CWD  # cut off
        if expect in ("value", "value or ]"):
            is_cwd, cwd_next = cwd_next, False
            if char == b"]" and expect == "value or ]":
                stack.pop()
                pos, expect = pos + 1, "after"
            elif char in (b"{", b"["):
                if len(stack) >= _MAX_DEPTH:
                    return _NO_CWD
                found = None if is_cwd else found  # an object or array: not a path
                stack.append(char)
                pos, expect = pos + 1, ("key or }" if char == b"{" else "value or ]")
            elif char == b'"':
                if (match := _STRING.match(raw, pos)) is None:
                    return _NO_CWD
                if is_cwd:
                    try:
                        found = json.loads(match.group())
                    except ValueError:  # not UTF-8: no path
                        return _NO_CWD
                pos, expect = match.end(), "after"
            elif (match := _SCALAR.match(raw, pos)) is not None:
                found = None if is_cwd else found  # a number or literal: not a path
                pos, expect = match.end(), "after"
            else:
                return _NO_CWD
        elif expect in ("key", "key or }"):
            if char == b"}" and expect == "key or }":
                stack.pop()
                pos, expect = pos + 1, "after"
            elif char == b'"' and (match := _STRING.match(raw, pos)) is not None:
                # only a top-level key is decoded; the keys inside the message are stepped over
                try:
                    cwd_next = len(stack) == 1 and json.loads(match.group()) == "cwd"
                    cwd_keys += cwd_next
                except ValueError:  # not UTF-8: not a record
                    return _NO_CWD
                pos, expect = match.end(), ":"
            else:
                return _NO_CWD
        elif expect == ":":
            if char != b":":
                return _NO_CWD
            pos, expect = pos + 1, "value"
        elif char == b",":  # after a value
            pos, expect = pos + 1, ("key" if stack[-1] == b"{" else "value")
        elif char == (b"}" if stack[-1] == b"{" else b"]"):
            stack.pop()
            pos, expect = pos + 1, "after"
        else:
            return _NO_CWD
        if not stack and expect == "after":
            break
    if _WS.match(raw, pos).end() != len(raw):
        return _NO_CWD  # nothing may follow the record
    return None if cwd_keys > 1 else found


def first_cwd(path: Path) -> object:
    """The `cwd` of the first record that has one at its top level, reading at most the first 200 lines or
    MAX_HEAD_BYTES of a session file, whatever its size: an oversized file of this repository is still found, and
    reported as a gap. Of another path's file only the top-level key names and the `cwd` are decoded (top_level_cwd)."""
    try:
        with path.open("rb") as fh:
            for count, raw in enumerate(lines(fh, MAX_HEAD_BYTES)):
                if count >= 200:
                    break
                if raw is None or b'"cwd"' not in raw:
                    continue  # a key spelled with an escape is passed over, as no record of Claude Code's has one
                if (cwd := top_level_cwd(raw)) is not _NO_CWD:
                    return cwd
    except OSError:
        return None
    return None


def record_files(config: Path, roots: list[str], limits: set[str] | None = None, *,
                 blocked: list[str] | tuple[str, ...]) -> list[tuple[Path, str | None]]:
    """The session record files of this repository, each with its subagent role, if any. Only a folder whose name is
    a root's (may_belong) or an existing subfolder's (subfolder_match), and that no other existing path names
    (shared_name), is a candidate. It is opened only if every session file in it gives a `cwd` of this repository: a
    removed path can have given the same name, and nothing else on disk tells its sessions apart (issue #64 item 14).
    A subagent's file is taken by its session's or its own `cwd`. Only plain folders and files are listed; a link or
    junction anywhere is passed over."""
    files = []
    names = folder_names(roots)
    limits = set() if limits is None else limits
    for folder in listed(config / "projects", "dir", ANY_NAME):
        if not (may_belong(folder.name, names) or subfolder_match(folder.name, roots, limits, blocked=blocked)):
            continue
        if shared_name(folder.name, roots, limits, blocked=blocked):
            continue
        session_files = listed(folder, "file", SESSION_FILE)
        if not all(belongs_here(first_cwd(f), roots) for f in session_files):
            limits.add("a project folder of this repository was not opened: a session in it is another path's, or "
                       "its path cannot be read")
            continue
        sessions = {f.name[:-len(".jsonl")] for f in session_files}
        files += [(folder / f"{name}.jsonl", None) for name in sorted(sessions)]
        for session in listed(folder, "dir", ANY_NAME):
            for path in listed(session / "subagents", "file", AGENT_FILE):
                if session.name in sessions or belongs_here(first_cwd(path), roots):
                    files.append((path, subagent_role(path)))
    return files


def subagent_role(record_file: Path) -> str | None:
    """`agentType` from the meta file beside a subagent's record file, when it is a valid agent name."""
    meta = record_file.with_name(record_file.name[:-len(".jsonl")] + ".meta.json")
    try:
        if not plain(meta, "file") or os.lstat(meta).st_size > MAX_META_BYTES:
            return None
        role = json.loads(meta.read_bytes()).get("agentType")
    except (OSError, ValueError, RecursionError, AttributeError):
        return None
    return role if isinstance(role, str) and len(role) <= 100 and AGENT.fullmatch(role) else None


def usage_entry(record: object, agent: str | None) -> dict | None:
    """The fields the capture keeps from one assistant record, or None for any other record. Nothing else is read.
    A record outside the caps gives {"problem", "issue"} and, when its message id is usable, "id" and "skip"."""
    if not isinstance(record, dict) or record.get("type") != "assistant":
        return None
    message = record.get("message")
    if not isinstance(message, dict) or not isinstance(message.get("usage"), dict):
        return None
    branch = record.get("gitBranch")
    match = ISSUE_BRANCH.match(branch) if isinstance(branch, str) else None
    issue = int(match.group(1)) if match else None
    usage, message_id = message["usage"], message.get("id")
    if not isinstance(message_id, str) or not MESSAGE_ID.fullmatch(message_id):
        return {"problem": "a record without a usable message id", "issue": issue}
    counts = {}
    for source, target in TOKEN_FIELDS:
        value = usage.get(source, 0)
        if type(value) is not int or not 0 <= value <= MAX_TOKENS:
            return {"problem": "a token count outside its bounds", "issue": issue, "id": message_id, "skip": True}
        counts[target] = value
    split = usage.get("cache_creation")
    if isinstance(split, dict):
        five, hour = split.get("ephemeral_5m_input_tokens"), split.get("ephemeral_1h_input_tokens")
        if type(five) is int and type(hour) is int and five >= 0 and hour >= 0 \
                and five + hour == counts["cache_creation_tokens"]:
            counts["cache_creation_5m_tokens"], counts["cache_creation_1h_tokens"] = five, hour
    model = message.get("model")
    if model == SYNTHETIC and not any(counts.values()):
        return None  # a message Claude Code makes itself (an API error, for example), with no usage
    if not isinstance(model, str) or len(model) > 100 or not MODEL.fullmatch(model):
        return {"problem": "a model name outside the caps", "issue": issue, "id": message_id, "skip": True}
    return {"id": message_id, "model": model, "source": "subagent" if record.get("isSidechain") is True else "main",
            "agent": agent, "time": parse_time(record.get("timestamp")), "issue": issue, "counts": counts}


ANY_ISSUE = "any"  # a problem that no branch can be named for, such as an unreadable file: it marks every capture


def read_usage(files: list[tuple[Path, str | None]], problems: set[tuple[object, str]]) -> dict[str, dict]:
    """{message id: entry} for every assistant record with usage in these files, each message once. Problems are
    added as (issue, reason): the issue the record's branch names, None for no issue, or ANY_ISSUE."""
    entries: dict[str, dict] = {}
    for path, agent in files:
        try:
            if os.lstat(path).st_size > MAX_FILE_BYTES:
                problems.add((ANY_ISSUE, "a session record file over the size cap was skipped"))
                continue
            with path.open("rb") as fh:
                for raw in lines(fh):
                    if raw is None:
                        problems.add((ANY_ISSUE, "a session record over the length cap was skipped"))
                        continue
                    if b'"usage"' not in raw:
                        continue
                    try:
                        entry = usage_entry(json.loads(raw), agent)
                    except (ValueError, RecursionError):
                        continue
                    if entry is None:
                        continue
                    if "id" not in entry:
                        problems.add((entry["issue"], entry["problem"]))
                        continue
                    entries.setdefault(entry["id"], entry)  # one message spans several records with one usage
        except OSError:
            problems.add((ANY_ISSUE, "a session record file could not be read"))
    return entries


# --- the capture file ---

def by_model(entries: list[dict], problems: set[str]) -> list[dict]:
    groups: dict[tuple, dict] = {}
    for entry in entries:
        key = (entry["model"], entry["source"], entry["agent"] if entry["source"] == "subagent" else None)
        group = groups.setdefault(key, {"counts": {}, "split": True})
        for name, value in entry["counts"].items():
            group["counts"][name] = group["counts"].get(name, 0) + value
        group["split"] = group["split"] and "cache_creation_5m_tokens" in entry["counts"]
    rows = []
    for (model, source, agent), group in sorted(groups.items(), key=lambda kv: (kv[0][0], kv[0][1], kv[0][2] or "")):
        row = {"model": model, "source": source}
        if agent:
            row["agent"] = agent
        row.update({name: group["counts"].get(name, 0) for _, name in TOKEN_FIELDS})
        if group["split"]:
            row["cache_creation_5m_tokens"] = group["counts"]["cache_creation_5m_tokens"]
            row["cache_creation_1h_tokens"] = group["counts"]["cache_creation_1h_tokens"]
        rows.append(row)
    if len(rows) > MAX_ENTRIES:
        problems.add(f"more than {MAX_ENTRIES} model, source and agent entries")
        rows = sorted(rows, key=lambda r: -(r["input_tokens"] + r["output_tokens"]))[:MAX_ENTRIES]
    return rows


def write_capture(folder: Path, project_id: str, issue: int | None, entries: list[dict], reasons: list[str],
                  problems: set[str]) -> tuple[str, str]:
    """Write one capture and count its messages; returns (file name, status). Linked into place, so an existing name
    stops it; the ledger takes the ids the moment the capture exists, before the temporary name is removed."""
    now = datetime.now(timezone.utc)
    captured_at = utc(now)
    capture_id = now.strftime("%Y%m%dT%H%M%SZ") + "-" + secrets.token_hex(4)
    rows = by_model([e for e in entries if not e.get("skip")], problems)
    reasons = reasons + sorted(problems)
    times = [e["time"] for e in entries if not e.get("skip") and e.get("time")]
    if not rows:
        status, window = "missing", None
        reasons = reasons or ["no usage was found for the issue" if issue else "no usage was found"]
    else:
        status = "partial" if reasons else "complete"
        start, end = min(times, default=now), min(max(times, default=now), now)
        window = {"from": utc(min(start, end)), "to": utc(end)}
    usage = {"status": status, "by_model": rows}
    if status != "complete":
        usage["missing_reason"] = "; ".join(reasons)[:200]
    capture = {"format_version": FORMAT_VERSION, "project_id": project_id, "capture_id": capture_id,
               "captured_at": captured_at, "issue": issue, "window": window, "usage": usage}
    name = f"capture-{capture_id}.json"
    temporary = folder / f"tmp-{capture_id}.json"  # a name the copy job never matches
    with open(temporary, "x", encoding="utf-8", newline="\n") as fh:
        fh.write(json.dumps(capture, indent=2) + "\n")
    try:
        os.link(temporary, folder / name)  # fails when the name exists: a capture is never overwritten
    except OSError as exc:
        with contextlib.suppress(OSError):
            temporary.unlink()
        if isinstance(exc, FileExistsError):
            raise CaptureError(f"{name} exists; nothing overwritten") from None
        raise CaptureError("the capture folder cannot hold a second link to a file; nothing written") from None
    try:
        add_to_ledger(folder, [e["id"] for e in entries])
    except OSError as exc:
        torn = isinstance(exc, LedgerTorn)
        try:
            (folder / name).unlink()
        except OSError:  # the temporary name stays, so the capture keeps two links and the copy job never takes it
            raise CaptureError(f"the ledger could not be written and {name} could not be removed; remove it and "
                               f"{temporary.name}, then finish again" + (TORN if torn else "")) from None
        with contextlib.suppress(OSError):
            temporary.unlink()
        raise CaptureError(f"the ledger could not be written, so {name} was removed again"
                           + (TORN if torn else "; nothing counted")) from None
    try:
        temporary.unlink()
        single = os.lstat(folder / name).st_nlink == 1
    except OSError:
        single = False
    if not single:  # the copy job refuses a file with a second link
        raise CaptureError(f"{name} was written and counted, but {temporary.name} could not be removed; remove it "
                           "once nothing holds it open, and the copy job then takes the capture")
    return name, status


CAPTURE_FILE = re.compile(r"capture-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}\.json")


def earlier_captures(folder: Path, issue: int) -> list[str]:
    """The names of the capture files in the folder that hold usage for `issue` (complete or partial), oldest first.
    Only this script's own files are read, each within MAX_META_BYTES; an unreadable one is passed over."""
    names = []
    for path in listed(folder, "file", CAPTURE_FILE):
        try:
            if path.stat().st_size > MAX_META_BYTES:
                continue
            data = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError, RecursionError):
            continue
        if isinstance(data, dict) and data.get("issue") == issue and type(data.get("issue")) is int \
                and isinstance(data.get("usage"), dict) and data["usage"].get("status") in ("complete", "partial"):
            names.append(path.name)
    return names


def read_ledger(folder: Path) -> set[str]:
    ledger = folder / "ledger.jsonl"
    if not ledger.is_file():
        return set()
    counted = set()
    for line in ledger.read_text(encoding="utf-8").splitlines():
        try:
            value = json.loads(line).get("message_id")
        except (ValueError, RecursionError, AttributeError):
            continue
        if isinstance(value, str):
            counted.add(value)
    return counted


class LedgerTorn(OSError):
    """A failed append that could not be cut back: the ledger may name messages that no capture holds."""


TORN = ("; ledger.jsonl could not be cut back and may name some of its messages, which no capture then counts: "
        "tell the owner")


def add_to_ledger(folder: Path, ids: list[str]) -> None:
    """Append the ids in one write. A last line an earlier stop left unfinished is ended first, so no id joins it; a
    failed write is cut back to the ledger's length before and the OSError raised, or LedgerTorn when it cannot be."""
    text = "".join(json.dumps({"message_id": message_id}) + "\n" for message_id in sorted(ids)).encode("utf-8")
    if not text:
        return
    path = folder / "ledger.jsonl"
    with open(path, "ab") as fh:
        size = fh.seek(0, os.SEEK_END)
        if size:
            with open(path, "rb") as head:
                head.seek(size - 1)
                if head.read(1) != b"\n":
                    text = b"\n" + text
        try:
            fh.write(text)
            fh.flush()
            os.fsync(fh.fileno())
        except OSError:
            try:
                fh.truncate(size)
            except OSError:
                raise LedgerTorn("the ledger could not be cut back") from None
            raise


# --- the two commands ---

WORKTREES = "worktrees.json"  # every worktree root seen at a start or finish; local, never copied


def known_roots(folder: Path, dropped: list[str] | None = None) -> list[str]:
    """This repository's roots: the main checkout and every worktree git lists (root_forms), so a worktree deleted
    without `git worktree remove` keeps its records read until git prunes it. worktrees.json remembers the roots a
    start or finish saw; one git no longer lists is dropped and named in `dropped`, so the capture says its records
    are not read, whether the path exists (never a worktree, or now another project's; issue #53 item 2) or not
    (nothing on disk ties a removed path to this repository; issue #64 item 13). No path of a remembered root is ever
    checked, and git never runs inside one, since git in another repository can run that repository's configured
    commands. The list is kept up to date as a side effect."""
    path = folder / WORKTREES
    seen: set[str] = set()
    try:
        data = json.loads(path.read_text(encoding="utf-8")) if plain(path, "file") else []
    except (OSError, ValueError, RecursionError):
        data = []
    if isinstance(data, list):
        seen = {same_path(r) for r in data if isinstance(r, str) and 0 < len(r) <= 4096 and "\x00" not in r
                and os.path.isabs(r)}
    long, short = root_forms()
    if dropped is not None:  # a short form an earlier release remembered is not dropped while its folder exists
        dropped.extend(sorted(seen - long - short))
    remembered = sorted(long)  # every listed root is current, so nothing else is kept
    roots = sorted(long | short)
    if remembered != sorted(seen):
        temporary = folder / f"tmp-worktrees-{secrets.token_hex(4)}.json"
        try:
            with open(temporary, "x", encoding="utf-8", newline="\n") as fh:
                fh.write(json.dumps(remembered, indent=2) + "\n")
            os.replace(temporary, path)
        except OSError:
            with contextlib.suppress(OSError):
                temporary.unlink()
            raise CaptureError(f"{WORKTREES} could not be written; nothing else was written") from None
    return roots


def start(project: dict, issue: int, where: str) -> str:
    folder = capture_folder(project)
    dropped: list[str] = []
    known_roots(folder, dropped)  # a worktree made for the issue is remembered once a start runs in it
    note = (f"\ncapture: {len(dropped)} remembered worktree path(s) no longer this repository's dropped from "
            f"{WORKTREES}" if dropped else "")
    path = folder / f"start-{issue}.json"
    try:
        with open(path, "x", encoding="utf-8", newline="\n") as fh:
            fh.write(json.dumps({"issue": issue, "started_at": utc(datetime.now(timezone.utc)), "where": where}) + "\n")
    except FileExistsError:
        return f"capture: issue #{issue}: start already recorded ({path.name} kept){note}"
    return f"capture: issue #{issue}: start recorded ({path.name}){note}"


def issue_start(folder: Path, issue: int) -> tuple[datetime | None, str | None]:
    path = folder / f"start-{issue}.json"
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError, RecursionError):
        return None, None
    if not isinstance(data, dict):
        return None, None
    where = data.get("where") if data.get("where") in ("this-machine", "sandbox") else None
    return parse_time(data.get("started_at")), where


def finish(project: dict, issue: int, config: Path, other_accounts: bool = False, no_start: bool = False) -> None:
    if project["usage"].get("finish", "run") == "hold":
        # held by one reviewed line in project.json (issue #32 item 8): a later finish takes the held usage, while its
        # records are still on the machine
        print(f"capture: issue #{issue}: finish is held (usage.finish is hold in .claude/project.json); nothing read "
              "or written")
        return
    folder = capture_folder(project)
    lock = folder / "capture.lock"
    try:
        lock.open("x").close()  # one finish at a time per folder, so two worktrees never count one message twice
    except FileExistsError:
        raise CaptureError("another capture is running; if none is, remove capture.lock from the capture folder") from None
    try:
        _finish(folder, project["usage"]["project_id"], issue, config, other_accounts,
                blocked=project["secret_guard"]["blocked_folders"], no_start=no_start)
    finally:
        lock.unlink()


def _finish(folder: Path, project_id: str, issue: int, config: Path, other_accounts: bool, *,
            blocked: list[str] | tuple[str, ...], no_start: bool = False) -> None:
    problems: set[tuple[object, str]] = set()
    limits: set[str] = set()
    dropped: list[str] = []
    roots = known_roots(folder, dropped)
    if dropped:  # its records from when it was a worktree may sit in a folder another project now shares
        limits.add("a remembered worktree path is no longer this repository's, so its records are not read")
    entries = read_usage(record_files(config, roots, limits, blocked=blocked), problems)
    problems |= {(ANY_ISSUE, reason) for reason in limits}  # a subfolder session may be missing from every capture
    counted = read_ledger(folder)
    fresh = [e for e in entries.values() if e["id"] not in counted]
    started, where = issue_start(folder, issue)
    if started is None and not no_start and not any(e["issue"] == issue for e in entries.values()):
        # a mistyped number, or a finish before its start, would leave a permanent `missing` capture (item 30)
        raise CaptureError(f"issue #{issue} has no start record and no usage on its branch, so no capture was written; "
                           f"run `capture.py start {issue}` first, or `finish {issue} --no-start` to record the gap as a "
                           "missing capture")
    # records are taken by the issue's branch, not by time, so work before a late start is counted while its records
    # are still on the machine; the retention check therefore uses the earlier of the start and the first record
    first = min((e["time"] for e in entries.values() if e["issue"] == issue and e.get("time")), default=None)
    began = min(started, first) if started and first else started
    reasons = []
    if started is None:
        reasons.append("the issue's start was not recorded")
    elif began < datetime.now(timezone.utc) - timedelta(days=RETENTION_DAYS):
        reasons.append("records older than the retention period may be gone")
    if where == "sandbox":
        reasons.append("the issue ran in a sandbox, whose records are not on this machine")
    if other_accounts:  # each account holds only its own records; its own finish captures them
        reasons.append("another account worked on the issue, whose records this one cannot read")
    for scope, scope_reasons in ((issue, reasons), (None, [])):
        chosen = [e for e in fresh if e["issue"] == scope]
        found = {reason for key, reason in problems if key in (scope, ANY_ISSUE)}
        found |= {e["problem"] for e in chosen if e.get("skip")}
        if scope is None and not chosen:
            continue  # no new usage outside an issue: no capture for it
        counted_before = sum(1 for e in entries.values() if e["issue"] == scope and e["id"] in counted
                             and not e.get("skip"))
        if scope is not None and not chosen and counted_before and not found:
            # a second finish for an issue an earlier one captured (issue #64 item 11): nothing is new, so no capture
            # says "missing" for usage that is already counted. When a record could not be read, new usage may be in
            # it, so a capture with no messages records that, `missing` with the reason (issue #64, security review).
            earlier = earlier_captures(folder, scope)
            where = ", ".join(earlier) if earlier else "a capture no longer in the capture folder"
            print(f"capture: issue #{issue}: already captured, {counted_before} messages in {where}; no new usage, "
                  "no capture written", flush=True)
            continue
        name, status = write_capture(folder, project_id, scope, chosen, scope_reasons, found)
        label = f"issue #{issue}" if scope else "no issue"
        # printed at once, so a stop at the next capture still names this one
        print(f"capture: {label}: {status}, {sum(1 for e in chosen if not e.get('skip'))} messages -> {name}",
              flush=True)
        if scope is not None and not chosen and counted_before:
            # a later finish with nothing new but a record it could not read: the capture is `missing` with 0
            # messages, which alone reads as lost usage; say what an earlier capture already counted (issue #68 item 3)
            earlier = earlier_captures(folder, scope)
            where = ", ".join(earlier) if earlier else "a capture no longer in the capture folder"
            print(f"capture: issue #{issue}: {counted_before} messages were already captured in {where}; this capture "
                  "adds none and records only that a session record could not be read (its missing_reason)",
                  flush=True)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    begin = sub.add_parser("start")
    begin.add_argument("issue", type=int)
    begin.add_argument("--where", required=True, choices=("this-machine", "sandbox"))
    end = sub.add_parser("finish")
    end.add_argument("issue", type=int)
    end.add_argument("--other-accounts", dest="other_accounts", action="store_true")
    end.add_argument("--no-start", dest="no_start", action="store_true")  # record a gap for a number never started
    args = parser.parse_args(argv)
    if args.issue < 1:
        print("capture: the issue number must be 1 or more", file=sys.stderr)
        return 2
    try:
        project = claudecfg.load_project(ROOT / ".claude" / "project.json")
    except claudecfg.ProjectConfigError as exc:
        print(f"capture: {exc}", file=sys.stderr)
        return 2
    config = Path(os.environ.get("CLAUDE_CONFIG_DIR") or Path.home() / ".claude")
    try:
        if args.command == "start":
            print(start(project, args.issue, args.where))
        else:
            finish(project, args.issue, config, args.other_accounts, args.no_start)
    except CaptureError as exc:
        print(f"capture: {exc}", file=sys.stderr)
        return 1
    except OSError as exc:  # a file the capture folder holds could not be made, read or removed
        print(f"capture: stopped on a file error in the capture folder ({type(exc).__name__}); each capture written "
              "before the stop is printed above", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    for _stream in (sys.stdout, sys.stderr):  # UTF-8 whatever the console code page (issue #75 item 1)
        if hasattr(_stream, "reconfigure"):
            _stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main())
