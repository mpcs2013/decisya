#!/usr/bin/env python3
"""Base settings floor check: a project's checked-in .claude/settings.json must keep everything in
.claude/base-settings.json.

Usage:  python .claude/scripts/floors.py [--settings .claude/settings.json] [--base .claude/base-settings.json]
                                          [--root <project folder>]
Exit 0 = the floor holds; exit 2 = it does not (each problem is printed), or a file cannot be used.

The check is a tripwire for drift and for edits made under review, not a security boundary: it matches the text
and shape of settings, not behaviour; a shell command can get around any settings rule, and a user can override a
checked-in setting in their own local settings file. The hooks and the review of changes are the real guards.
It fails when the project's file:
  - lacks a base deny entry, or lists one in `ask` or `allow` as well;
  - does not register a core hook, or any registration of one has a narrower matcher (judged together), a
    shorter timeout, no `onFailure: "block"`, an interpreter other than the allowed tokens, arguments other than
    `-I <hook path>`, or any key that is not part of the exec form (so no asynchronous run);
  - sets something that can switch a guard off without touching it: `disableAllHooks`, an `env` entry whose name
    is not on the core's reviewed list (ADR 0008; the shared deny pattern names the reason for one that changes how
    programs load or run), a permission mode that bypasses permissions, `enableAllProjectMcpServers`, or a hook
    of any event that names a core hook, settings or lock file;
  - registers a core hook whose file is missing, not a regular file, or empty (its content is the lock's job).
A hook in the base's `optional_hooks` (issue #75 item 11) is never required, but a registration of it is judged as
strictly as a core hook's; under another event or in another path form it names a core hook and fails.
Messages name the base entry, never a value taken from the project file.
"""
from __future__ import annotations

import sys

if sys.version_info < (3, 12):  # an older interpreter stops here with a clear message, not a traceback
    sys.stderr.write("norma: this needs Python 3.12 or newer, found %d.%d; fix the interpreter on PATH.\n" % sys.version_info[:2])
    sys.exit(2)

import argparse
import json
import math
import os
import re
import subprocess
import sys
import importlib.util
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


try:
    claudecfg = _load("_claudecfg", SELF.parent / "_claudecfg.py")
except Exception as _exc:  # noqa: BLE001 - a missing or broken loader fails the floor, as documented, never a traceback
    sys.stderr.write(f"floors: .claude/scripts/_claudecfg.py cannot be loaded ({type(_exc).__name__}); the floor "
                     "cannot be checked\n")
    sys.exit(2)
MAX_BYTES = 262144
HOOK_KEYS = {"type", "command", "args", "timeout", "onFailure"}
ENTRY_KEYS = {"matcher", "hooks"}
TOOL_NAME = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")
MAX_TIMEOUT = 600  # Claude Code's own default for a command hook
# An `env` entry takes a name only from the core's reviewed list (ADR 0008); the one shared deny pattern, kept in
# _claudecfg.py with the pack check, is a second check that names the reason.
ENV_DENY = claudecfg.ENV_DENY
# Paths of the core hooks, settings and lock: no other hook may name them.
# a separator may be doubled, or a "." segment put in between: .claude//hooks and .claude/./hooks name the same folder
PROTECTED = re.compile(r"\.claude(?:[/\\]+\.(?=[/\\]))*[/\\]+(?:hooks|settings|base-settings|core\.lock|core\.manifest|packs)",
                       re.IGNORECASE)


class FloorError(Exception):
    pass


def _no_duplicates(pairs):
    seen = set()
    for key, _ in pairs:
        if key in seen:
            raise ValueError("duplicate key")
        seen.add(key)
    return dict(pairs)


def _not_a_number(name: str):
    raise ValueError(name)


def _finite(text: str) -> float:
    value = float(text)
    if not math.isfinite(value):
        raise ValueError(text)
    return value


def read_json(path: Path, label: str) -> dict:
    try:
        raw = path.read_bytes()
    except FileNotFoundError:
        raise FloorError(f"{label} is missing") from None
    except OSError:
        raise FloorError(f"{label} cannot be read") from None
    if len(raw) > MAX_BYTES:
        raise FloorError(f"{label} is larger than {MAX_BYTES} bytes")
    try:  # strict JSON, as Claude Code reads it: NaN, Infinity and a number too large to be finite are refused
        data = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=_no_duplicates, parse_constant=_not_a_number,
                          parse_float=_finite)
    except (ValueError, RecursionError):
        raise FloorError(f"{label} is not valid JSON, has a duplicate key or a number that is not finite") from None
    if not isinstance(data, dict):
        raise FloorError(f"{label} must be a JSON object")
    return data


def tool_set(matcher: object) -> set[str] | None:
    """The tool names a matcher covers; None when it covers every tool; raises for a form that cannot be judged."""
    if not isinstance(matcher, str):
        raise ValueError
    if matcher in ("", "*", ".*"):
        return None
    names = matcher.split("|")
    if not all(TOOL_NAME.fullmatch(n) for n in names):
        raise ValueError
    return set(names)


def _flat_path(token: str) -> str:
    parts: list[str] = []
    for segment in re.split(r"[/\\]+", token):
        if segment == ".":
            continue
        if segment == ".." and parts:
            parts.pop()
            continue
        parts.append(segment.rstrip(".") if segment.strip(".") else segment)
    return "/".join(parts)


def _flat(text: str) -> str:
    """A text whose path-like tokens have their separators collapsed to /, `.` segments dropped, `..` segments
    resolved and the trailing dots Windows ignores stripped: `.claude/x/../hooks` and `.claude./hooks` both name
    .claude/hooks. Each token (split at whitespace, quotes and `=`) on its own, so a `..` never reaches another
    argument; one pass, linear in the text."""
    return " ".join(_flat_path(token) for token in re.split(r"[\s'\"`=]+", text) if token)


def _texts(value, depth=0):
    """Every string inside a JSON value, without recursion limits being an issue (depth is capped)."""
    if depth > 8:
        return
    if isinstance(value, str):
        yield value
    elif isinstance(value, dict):
        for k, v in value.items():
            yield from _texts(k, depth + 1)
            yield from _texts(v, depth + 1)
    elif isinstance(value, list):
        for v in value:
            yield from _texts(v, depth + 1)


def hook_specs(base: dict) -> list[tuple[dict, bool]]:
    """(spec, required) for every core hook: the base hooks, then the optional ones (issue #75 item 11)."""
    optional = base.get("optional_hooks", {}).get("PreToolUse", [])
    return [(spec, True) for spec in base["hooks"]["PreToolUse"]] + [(spec, False) for spec in optional]


def hook_problems(settings: dict, base: dict, root: Path | None = None) -> list[str]:
    problems: list[str] = []
    interpreters = base["interpreters"]
    hooks = settings.get("hooks")
    entries = hooks.get("PreToolUse", []) if isinstance(hooks, dict) else []
    if not isinstance(entries, list):
        entries = []
    for spec, required in hook_specs(base):
        script, want_tools, want_timeout = spec["script"], tool_set(spec["matcher"]), spec["timeout"]
        label = "core hook" if required else "optional core hook"
        wanted_path = "${CLAUDE_PROJECT_DIR}/" + script
        found = 0
        reasons: list[str] = []
        covered: set[str] = set()
        covers_all = False
        for entry in entries:
            if not isinstance(entry, dict) or not isinstance(entry.get("hooks"), list):
                continue
            for hook in entry["hooks"]:
                if not isinstance(hook, dict) or not isinstance(hook.get("args"), list) or wanted_path not in hook["args"]:
                    continue
                found += 1
                reasons.extend(_hook_reasons(entry, hook, wanted_path, want_timeout, interpreters))
                try:
                    have = tool_set(entry.get("matcher", ""))
                except ValueError:
                    continue
                if have is None:
                    covers_all = True
                else:
                    covered |= have
        if found == 0:
            if required:  # an optional hook is off until a project registers it
                problems.append(f"core hook {script}: it is not registered")
            continue
        if not covers_all and (want_tools is None or not want_tools <= covered):
            reasons.append("its matcher is narrower than the base")
        if reasons:
            problems.append(f"{label} {script}: " + "; ".join(sorted(set(reasons))))
        if root is not None:
            target = root / script
            if not target.is_file() or target.is_symlink() or target.stat().st_size == 0:
                problems.append(f"{label} {script}: the file is missing, not a regular file, or empty")
    return problems


def _hook_reasons(entry, hook, wanted_path, want_timeout, interpreters) -> list[str]:
    """Why one registration of a core hook does not meet the floor (every registration of it must)."""
    why: list[str] = []
    if not set(entry) <= ENTRY_KEYS:
        why.append("its registration has a key that is not allowed")
    try:
        tool_set(entry.get("matcher", ""))
    except ValueError:
        why.append("its matcher form cannot be judged (use tool names joined with |)")
    if set(hook) != HOOK_KEYS:
        why.append("it must have exactly type, command, args, timeout and onFailure")
    if hook.get("type") != "command":
        why.append("type must be command")
    if hook.get("command") not in interpreters:
        why.append("the interpreter is not one of the allowed tokens")
    if hook.get("args") != ["-I", wanted_path]:
        why.append("args must be -I and the hook path")
    timeout = hook.get("timeout")
    if isinstance(timeout, bool) or not isinstance(timeout, int) or not want_timeout <= timeout <= MAX_TIMEOUT:
        why.append(f"timeout must be an integer from {want_timeout} to {MAX_TIMEOUT}")
    if hook.get("onFailure") != "block":
        why.append('onFailure must be "block"')
    return why


def deny_problems(settings: dict, base: dict) -> list[str]:
    perms = settings.get("permissions", {})
    if not isinstance(perms, dict):
        perms = {}
    lists = {name: perms.get(name, []) if isinstance(perms.get(name, []), list) else [] for name in ("deny", "ask", "allow")}
    problems = []
    for entry in base["deny"]:
        if entry not in lists["deny"]:
            problems.append(f"deny entry missing: {entry}")
        for other in ("ask", "allow"):
            if entry in lists[other]:
                problems.append(f"deny entry also listed in {other}: {entry}")
    return problems


def switch_off_problems(settings: dict, base: dict) -> list[str]:
    """Settings that can neutralise a guard without touching the text of the guard."""
    problems = []
    if settings.get("disableAllHooks"):
        problems.append("disableAllHooks must not be set")
    env = settings.get("env")
    if "env" in settings and not isinstance(env, dict):
        problems.append("env must be an object of names and values")  # never skipped as if it held nothing
    for i, name in enumerate(env if isinstance(env, dict) else {}, start=1):  # each entry by its place, never its text
        if not isinstance(name, str) or ENV_DENY.match(name):
            problems.append(f"env entry {i} sets a variable that changes how programs load or run")
        elif name not in claudecfg.SETTINGS_ENV_NAMES:
            problems.append(f"env entry {i} is not on the core's reviewed list of names (ADR 0008): remove it, or ask "
                            "Norma for the name through the channel its release notices come by; it reaches projects "
                            "with a Norma release")
    perms = settings.get("permissions")
    if isinstance(perms, dict) and perms.get("defaultMode") == "bypassPermissions":
        problems.append("permissions.defaultMode must not bypass permissions")
    if settings.get("enableAllProjectMcpServers"):
        problems.append("enableAllProjectMcpServers must not be set")
    core_paths = {"${CLAUDE_PROJECT_DIR}/" + s["script"] for s, _ in hook_specs(base)}
    hooks = settings.get("hooks")
    if isinstance(hooks, dict):
        for event, entries in hooks.items():
            for i, entry in enumerate(entries if isinstance(entries, list) else []):
                for j, hook in enumerate(entry.get("hooks", []) if isinstance(entry, dict) and isinstance(entry.get("hooks"), list) else []):
                    args = hook.get("args") if isinstance(hook, dict) else None
                    if event == "PreToolUse" and isinstance(args, list) and len(args) == 2 and args[1] in core_paths:
                        continue  # the registration of a core hook is judged above
                    if any(PROTECTED.search(t) or PROTECTED.search(_flat(t)) for t in _texts(hook)):
                        problems.append(f"a {event} hook names a core hook, settings, lock or pack file "
                                        f"(hooks.{event}[{i}].hooks[{j}]); a project's own guard lives outside "
                                        ".claude/hooks/ and .claude/scripts/")
    return problems


def local_settings_problems(root: Path | None) -> list[str]:
    """`.claude/settings.local.json` is each person's own file: committed, it would apply to every checkout and could
    switch the hooks off without this check ever reading it."""
    if root is None or not (root / ".git").exists():
        return []
    env = {**os.environ, "NoDefaultCurrentDirectoryInExePath": "1"}
    try:
        run = subprocess.run([claudecfg.trusted_program("git", root), "-C", str(root), "ls-files", "-z"],
                             capture_output=True, timeout=60, env=env, check=False)
    except (OSError, subprocess.TimeoutExpired):
        return ["the tracked files cannot be listed, so a committed .claude/settings.local.json cannot be ruled out"]
    if run.returncode != 0:
        return ["the tracked files cannot be listed, so a committed .claude/settings.local.json cannot be ruled out"]
    names = {n.decode("utf-8", "replace").lower() for n in run.stdout.split(b"\0") if n}
    if ".claude/settings.local.json" in names:
        return [".claude/settings.local.json is committed; it is each person's own file (remove it from git)"]
    return []


def problems_for(settings: dict, base: dict, root: Path | None = None) -> list[str]:
    return (deny_problems(settings, base) + hook_problems(settings, base, root) + switch_off_problems(settings, base)
            + local_settings_problems(root))


def check_base(base: dict) -> None:
    ok = (set(base) >= {"schema", "interpreters", "deny", "hooks"} and base["schema"] == 1
          and isinstance(base["interpreters"], list) and base["interpreters"]
          and isinstance(base["deny"], list) and isinstance(base["hooks"], dict)
          and isinstance(base["hooks"].get("PreToolUse"), list))
    optional = base.get("optional_hooks", {"PreToolUse": []})
    ok = ok and isinstance(optional, dict) and set(optional) == {"PreToolUse"} \
        and isinstance(optional["PreToolUse"], list)
    if ok:
        specs = base["hooks"]["PreToolUse"] + optional["PreToolUse"]
        scripts = [s.get("script") if isinstance(s, dict) else None for s in specs]
        ok = all(isinstance(s, dict) and set(s) == {"matcher", "script", "timeout"}
                 and isinstance(s["script"], str) and re.fullmatch(r"\.claude/hooks/[a-z_]+\.py", s["script"])
                 and isinstance(s["timeout"], int) and not isinstance(s["timeout"], bool)
                 for s in specs) and len(set(scripts)) == len(scripts)
    if not ok:
        raise FloorError(".claude/base-settings.json has the wrong shape")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--settings", default=str(ROOT / ".claude" / "settings.json"))
    parser.add_argument("--base", default=str(ROOT / ".claude" / "base-settings.json"))
    parser.add_argument("--root", default=None, help="the project folder, to check that the hook files exist")
    args = parser.parse_args(argv)
    try:
        base = read_json(Path(args.base), ".claude/base-settings.json")
        check_base(base)
        settings = read_json(Path(args.settings), ".claude/settings.json")
        root = Path(args.root) if args.root else (ROOT if args.settings == str(ROOT / ".claude" / "settings.json") else None)
        problems = problems_for(settings, base, root)
    except FloorError as exc:
        print(f"floors: {exc}", file=sys.stderr)
        return 2
    if problems:
        print("floors: the base settings floor does not hold:", file=sys.stderr)
        for problem in problems:
            print(f"  - {problem}", file=sys.stderr)
        return 2
    print("floors: ok")
    return 0


if __name__ == "__main__":
    for _stream in (sys.stdout, sys.stderr):  # UTF-8 whatever the console code page (issue #75 item 1)
        if hasattr(_stream, "reconfigure"):
            _stream.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main())
