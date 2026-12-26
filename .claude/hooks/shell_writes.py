#!/usr/bin/env python3
"""PreToolUse hook (Bash|PowerShell|Monitor), optional: asks before the main session writes into a file git tracks
through the shell (issue #75 item 11).

A project turns it on by registering it in its own .claude/settings.json in the core form; `optional_hooks` in
.claude/base-settings.json names it, and floors.py judges a registration as strictly as a core hook's, but never
requires one. Bootstrap leaves it off.

For a call of the main session (no agent_type; a listed agent's shell writes are refused by agent_boundaries.py),
the command is split into simple commands, quotes respected, and these write forms are found:
- an output redirection (`>`, `>>`, `>|`, `N>`, `&>`, `*>`, `<>`, and `>&` to a file); `/dev/null`, `NUL`,
  `$null` and a descriptor copy such as `2>&1` write no file;
- `tee` and `Tee-Object`; `sed -i`, `perl -i` and `awk -i inplace`, every file operand;
- `Set-Content`, `Add-Content`, `Out-File` and `Clear-Content` (and their aliases), by path parameter or position.
A target is resolved against the payload's `cwd` (a Git Bash drive path `/c/...` names drive C on Windows). Outside
the repository, or not in the git index (a new or an ignored file): it passes. In the index, compared without regard
to case: the hook asks. A target the hook cannot name (a variable, PowerShell splatting, a wildcard, a brace
expansion, `~`, a substitution, a relative path after a `cd` in the same command), an index it cannot read, a
PowerShell parameter it does not know or a comma in a write cmdlet's arguments, and a program it cannot name in a
command that names a write program: it asks too. Assignments before a program are skipped by their form and never
expanded; arithmetic (`((...))`, `$((...))`, `$[...]`) is no here-document; PowerShell's typographic quotes and dashes
count as its syntax, never inside a quoted path. A Win32 long path (`//?/C:/...`, either slash) is judged as its
drive path; any other device or network path asks and is never resolved, so no host is contacted. Any error, a
here-document without its end line included, asks when the raw command holds a write form, and passes otherwise.

A guardrail with stated limits, not a boundary (docs/consumer-guide.md): a script or an interpreter that writes the
file itself, `eval`, `bash -c`, `sh -c`, `Invoke-Expression`, `Start-Process`, `cp`, `mv`, `Copy-Item`, `Move-Item`,
`New-Item -Force`, `dd`, `truncate`, `Export-*` cmdlets, wrappers such as `env`, `xargs`, `sudo` or `find -exec`, a
program named by a variable in a command that names no write program, files in a submodule and subagents not
listed in .claude/boundaries.json are not judged. The hook never denies: what an ask does in each permission mode is Claude
Code's. Asks are written to the local audit log (.agent-logs/hooks.jsonl).
"""
from __future__ import annotations

import sys

if sys.version_info < (3, 12):  # an older interpreter stops here with a clear message, not a traceback
    sys.stderr.write("norma: this needs Python 3.12 or newer, found %d.%d; fix the interpreter on PATH.\n" % sys.version_info[:2])
    sys.exit(2)

import json
import os
import re
from pathlib import Path

HOOK = "shell_writes"
RULE = "shell-write.tracked"
MAX_COMMAND = 64 * 1024
MAX_DEPTH = 8  # nested substitutions scanned
MAX_NAMED = 3
# the write programs and cmdlets by name, in any case; with a redirection, any write form at all. An error asks only
# when the raw command could write; a program the hook cannot name asks when the command names a write program
COARSE_PROGRAMS = re.compile(r"\btee\b|\bsed\b|\bperl\b|\b[gm]?awk\b|set-content|add-content|out-file|clear-content|"
                             r"tee-object|(?:^|[\s;|&({])(?:sc|ac|clc)(?=\s|$)", re.IGNORECASE)
COARSE = re.compile(r">|" + COARSE_PROGRAMS.pattern, re.IGNORECASE)
# PowerShell reads these as its quotes and as the dash of a parameter: they count as syntax only where PowerShell
# reads them so, and a path or an argument keeps them as written (issue #75 security review)
PS_SINGLE = "'\u2018\u2019\u201a\u201b"
PS_DOUBLE = '"\u201c\u201d\u201e'
PS_DASHES = "-\u2013\u2014\u2015"
ASSIGNMENT = re.compile(r"[A-Za-z_]\w*\+?=")
CD_PROGRAMS = {"cd", "pushd", "popd", "chdir", "set-location", "sl", "push-location", "pop-location"}
PREFIX_WORDS = {"command", "builtin", "exec", "time", "nohup", "!"}
NO_FILE = {"/dev/null", "/dev/stdout", "/dev/stderr", "/dev/tty", "nul", "nul:", "$null"}
WRITE_CMDLETS = {"set-content": "Set-Content", "sc": "Set-Content", "add-content": "Add-Content",
                 "ac": "Add-Content", "out-file": "Out-File", "clear-content": "Clear-Content",
                 "clc": "Clear-Content", "tee-object": "Tee-Object"}
CMDLET_PATH_PARAMETERS = {"path", "literalpath", "filepath", "pspath", "lp"}
CMDLET_VALUE_PARAMETERS = {"value", "encoding", "width", "inputobject", "stream", "filter", "include", "exclude",
                           "credential", "variable"}
CMDLET_SWITCHES = {"append", "nonewline", "force", "noclobber", "passthru", "whatif", "confirm", "asbytestream"}


class LexError(Exception):
    pass


try:
    # _hooklib from its source file, never from bytecode in __pycache__ (a planted .pyc would run in the hook)
    import importlib.util
    _LIB = Path(__file__).resolve().parent / "_hooklib.py"
    lib = importlib.util.module_from_spec(importlib.util.spec_from_file_location("_hooklib", _LIB))
    sys.modules["_hooklib"] = lib
    exec(compile(_LIB.read_bytes(), str(_LIB), "exec"), lib.__dict__)  # noqa: S102
    _LOAD_ERROR = None
except Exception as _exc:  # noqa: BLE001 - registered with onFailure "block": never fail, decide without it
    lib = None
    _LOAD_ERROR = type(_exc).__name__


class Word:
    __slots__ = ("text", "dynamic")

    def __init__(self) -> None:
        self.text = ""
        self.dynamic = False  # a variable, wildcard, `~` or substitution: the hook cannot name the file


def _quotes(powershell: bool) -> tuple[str, str, str]:
    """(single quotes, double quotes, escape character) of the shell."""
    return (PS_SINGLE, PS_DOUBLE, "`") if powershell else ("'", '"', "\\")


def _after_quote(text: str, j: int, powershell: bool) -> int:
    """The index just after the quoted text that opens at text[j]; LexError if it never closes. Escapes count inside
    double quotes; PowerShell's doubled quote is read as two quoted texts, which end at the same place."""
    single, double, escape = _quotes(powershell)
    closing = single if text[j] in single else double
    k = j + 1
    while k < len(text):
        c = text[k]
        if closing is double and c == escape:
            k += 2
            continue
        if c in closing:
            return k + 1
        k += 1
    raise LexError("an unclosed quote")


def _matching(text: str, i: int, opening: str, closing: str, powershell: bool = False) -> int:
    """The index just after the `closing` that matches the `opening` at text[i], quotes and escapes skipped;
    LexError if none."""
    single, double, escape = _quotes(powershell)
    depth, j = 0, i
    while j < len(text):
        ch = text[j]
        if ch == escape:
            j += 2
            continue
        if ch in single or ch in double:
            j = _after_quote(text, j, powershell)
            continue
        if ch == opening:
            depth += 1
        elif ch == closing:
            depth -= 1
            if depth == 0:
                return j + 1
        j += 1
    raise LexError(f"an unclosed {opening}")


def heredoc_delimiter(command: str, i: int) -> tuple[str, int] | None:
    """The delimiter word after `<<` at command[i] as bash compares it with each line: every quote and backslash in
    the word removed, nothing expanded (`E\\OF`, `'E'OF` and `"EOF"` all end at the line `EOF`); and the index after
    it. None when no word follows."""
    j, n = i, len(command)
    while j < n and command[j] in " \t":
        j += 1
    start, text = j, ""
    while j < n and command[j] not in " \t\r\n;&|<>()":
        c = command[j]
        if c == "\\" and j + 1 < n:
            text += command[j + 1]
            j += 2
        elif c in "'\"":
            end = command.find(c, j + 1)
            if end < 0:
                raise LexError("an unclosed quote")
            text += command[j + 1:end]
            j = end + 1
        else:
            text += c
            j += 1
    return (text, j) if j > start else None


def lex(command: str, powershell: bool, inner: list[str], nested: bool = False) -> list[tuple]:
    """Tokens: ("word", Word), ("op", text), ("redir", text) and ("comma",). The text of each substitution and
    arithmetic expression is added to `inner`, to be scanned on its own. A here-document whose end line never comes
    is a LexError at the top level (the caller then asks when the command could write); inside a substitution it
    ends with the text, as the substitution does."""
    tokens: list[tuple] = []
    word: Word | None = None
    heredocs: list[tuple[str, bool]] = []
    single, double, escape = _quotes(powershell)
    i, n = 0, len(command)

    def end_word():
        nonlocal word
        if word is not None:
            tokens.append(("word", word))
            word = None

    def current() -> Word:
        nonlocal word
        if word is None:
            word = Word()
        return word

    def arithmetic(start: int, end: int, body: str) -> None:
        """An arithmetic expression: a value the hook cannot name. Its `<<` is a shift, never a here-document; its
        text is scanned on its own too, since bash reads `((...))` that is no expression as commands."""
        w = current()
        w.dynamic = True
        w.text += command[start:end]
        inner.append(body)

    while i < n:
        ch = command[i]
        if ch == escape and i + 1 < n:
            if command[i + 1] in "\r\n":  # a line continuation
                i += 3 if command[i + 1:i + 3] == "\r\n" else 2
                continue
            current().text += command[i + 1]
            i += 2
            continue
        if ch in " \t\r":
            end_word()
            i += 1
            continue
        if ch == "\n":
            end_word()
            tokens.append(("op", "\n"))
            i += 1
            for delimiter, strip_tabs in heredocs:  # a here-document's body is text, not commands
                ended = False
                while i < n:
                    end = command.find("\n", i)
                    line = command[i:end if end >= 0 else n].rstrip("\r")
                    i = end + 1 if end >= 0 else n
                    if (line.lstrip("\t") if strip_tabs else line) == delimiter:
                        ended = True
                        break
                if not ended and not nested:
                    raise LexError("a here-document without its end line")
            heredocs = []
            continue
        if ch == "#" and word is None:
            end = command.find("\n", i)
            i = end if end >= 0 else n
            continue
        if powershell and ch == "<" and command[i + 1:i + 2] == "#":  # a block comment
            end = command.find("#>", i + 2)
            i = end + 2 if end >= 0 else n
            continue
        if powershell and ch == "@" and word is None and command[i + 1:i + 2] != "" \
                and command[i + 1] in single + double and command[i + 2:i + 3] in ("\n", "\r"):  # a here-string
            quotes = single if command[i + 1] in single else double
            end = re.compile(r"\r?\n[" + re.escape(quotes) + "]@").search(command, i + 2)
            if end is None:
                raise LexError("an unclosed here-string")
            w = current()
            w.text += command[i + 2:end.start()]
            w.dynamic = w.dynamic or (quotes == double and "$" in w.text)
            i = end.end()
            continue
        if powershell and ch == "@" and re.match(r"@[A-Za-z_]", command[i:i + 2]):  # splatting: a variable
            m = re.compile(r"@\w+").match(command, i)
            w = current()
            w.dynamic = True
            w.text += m.group()
            i = m.end()
            continue
        if ch in single:
            end = _after_quote(command, i, powershell)
            current().text += command[i + 1:end - 1]
            i = end
            continue
        if ch in double:
            w = current()
            j = i + 1
            while True:
                if j >= n:
                    raise LexError("an unclosed quote")
                c = command[j]
                # in bash's double quotes a backslash escapes only $ ` " \ and a line break (C:\Users stays as is)
                if c == escape and j + 1 < n and (powershell or command[j + 1] in '$`"\\\n'):
                    if command[j + 1] != "\n":
                        w.text += command[j + 1]
                    j += 2
                    continue
                if c in double:
                    break
                if c == "$" and command[j + 1:j + 2] == "(":
                    end = _matching(command, j + 1, "(", ")", powershell)
                    inner.append(command[j + 2:end - 1])
                    w.dynamic = True
                    j = end
                    continue
                if c == "`" and not powershell:
                    end = command.find("`", j + 1)
                    if end < 0:
                        raise LexError("an unclosed backtick")
                    inner.append(command[j + 1:end])
                    w.dynamic = True
                    j = end + 1
                    continue
                if c == "$":
                    w.dynamic = True
                w.text += c
                j += 1
            i = j + 1
            continue
        if not powershell and command.startswith("((", i) and word is None:  # (( arithmetic ))
            end = _matching(command, i, "(", ")")
            arithmetic(i, end, command[i + 2:end - 2])
            end_word()
            i = end
            continue
        if not powershell and command.startswith("$((", i):  # $(( arithmetic ))
            end = _matching(command, i + 1, "(", ")")
            arithmetic(i, end, command[i + 3:end - 2])
            i = end
            continue
        if not powershell and command.startswith("$[", i):  # $[ arithmetic ], the old form
            end = _matching(command, i + 1, "[", "]")
            arithmetic(i, end, command[i + 2:end - 1])
            i = end
            continue
        if ch in "$@" and command[i + 1:i + 2] == "(" and (ch == "$" or powershell):
            end = _matching(command, i + 1, "(", ")", powershell)
            inner.append(command[i + 2:end - 1])
            w = current()
            w.dynamic = True
            w.text += command[i:end]
            i = end
            continue
        if ch == "`" and not powershell:
            end = command.find("`", i + 1)
            if end < 0:
                raise LexError("an unclosed backtick")
            inner.append(command[i + 1:end])
            w = current()
            w.dynamic = True
            w.text += command[i:end + 1]
            i = end + 1
            continue
        if ch == "$":
            w = current()
            w.dynamic = True
            if command[i + 1:i + 2] == "{":
                end = _matching(command, i + 1, "{", "}", powershell)
                w.text += command[i:end]
                i = end
            else:
                m = re.compile(r"\$[\w:?!#*@$-]?[\w:]*").match(command, i)
                w.text += m.group()
                i = m.end()
            continue
        if ch == ">" or (ch == "<" and not powershell):
            op = next(form for form in (">>", ">|", ">&", "<<<", "<<-", "<<", "<>", "<&", ">", "<")
                      if command.startswith(form, i))
            if powershell and op not in (">>", ">&", ">"):
                op = ">"  # PowerShell knows >, >> and N>&1 only
            if word is not None and (word.text.isdigit() and not word.dynamic or powershell and word.text == "*"):
                word = None  # the descriptor (2>, or PowerShell's *>) belongs to the operator
            end_word()
            tokens.append(("redir", op))
            i += len(op)
            if op in ("<<", "<<-"):
                found = heredoc_delimiter(command, i)
                if found is not None:
                    heredocs.append((found[0], op == "<<-"))
                    i = found[1]
            continue
        if ch == "&" and command[i + 1:i + 2] == ">" and word is None and not powershell:
            end_word()
            op = "&>>" if command.startswith("&>>", i) else "&>"
            tokens.append(("redir", op))
            i += len(op)
            continue
        if ch in ";|&()" or (powershell and ch in "{}"):
            end_word()
            two = command[i:i + 2]
            if two in ("&&", "||", "|&", ";;"):
                tokens.append(("op", two))
                i += 2
            else:
                tokens.append(("op", ch))
                i += 1
            continue
        if powershell and ch == ",":
            end_word()
            tokens.append(("comma",))
            i += 1
            continue
        w = current()
        if ch in "*?[" or (ch == "~" and w.text == ""):
            w.dynamic = True
        if not powershell and ch == "{" and not w.dynamic:  # brace expansion: {a,b}, {1..3}, nested ones too
            rest_of_word = re.compile(r"[^\s;&|<>()]*").match(command, i).group()
            if "}" in rest_of_word and ("," in rest_of_word or ".." in rest_of_word):
                w.dynamic = True
        w.text += ch
        i += 1
    end_word()
    if heredocs and not nested:
        raise LexError("a here-document without its end line")
    return tokens


def simple_commands(tokens: list[tuple]) -> list[list[tuple]]:
    commands, current = [], []
    for token in tokens:
        if token[0] == "op":
            if current:
                commands.append(current)
            current = []
        elif token[0] == "word" and token[1].text in ("{", "}") and not token[1].dynamic and not current:
            continue  # a group's braces open no command of their own
        else:
            current.append(token)
    if current:
        commands.append(current)
    return commands


def program_name(word: Word) -> str:
    name = re.split(r"[/\\]", word.text)[-1].lower()
    return name[:-4] if name.endswith(".exe") else name


INPLACE = re.compile(r"(?:^|[/\\])inplace(?:\.awk)?$")  # gawk's in-place extension, by name or by file
# per editor: the short options that take a value, and those whose value is the script (so no operand is)
EDITOR_OPTIONS = {"sed": ("efl", "ef"), "perl": ("eEIMmx", "eE"), "awk": ("fFv", "f")}


def editor_targets(name: str, args: list[Word]) -> tuple[bool, list[Word]]:
    """(an in-place edit, its file operands) for sed, perl and awk (gawk, mawk)."""
    family = "awk" if name in ("awk", "gawk", "mawk") else name
    takes_value, gives_script = EDITOR_OPTIONS[family]
    in_place, script_given, operands, k = False, False, [], 0
    while k < len(args):
        text = args[k].text
        k += 1
        if text == "--":
            operands += args[k:]
            break
        long_name, has_value = text[2:].partition("=")[0], "=" in text
        if family == "awk" and (text == "-i" or text.startswith("--") and long_name and not has_value
                                and "include".startswith(long_name)) and k < len(args):
            in_place = in_place or bool(INPLACE.search(args[k].text))
            k += 1
        elif family == "awk" and (text.startswith("-i") and not text.startswith("--") and INPLACE.search(text[2:])
                                  or text.startswith("--") and has_value and long_name
                                  and "include".startswith(long_name) and INPLACE.search(text.partition("=")[2])):
            in_place = True
        elif family == "sed" and text.startswith("--") and long_name and "in-place".startswith(long_name):
            in_place = True  # sed takes any unambiguous start of a long option: --i, --in-pl
        elif family == "sed" and text.startswith("--") and long_name and (
                "expression".startswith(long_name) or len(long_name) >= 2 and "file".startswith(long_name)):
            script_given = True
            k += 0 if has_value else 1
        elif text.startswith("-") and not text.startswith("--") and len(text) > 1:
            for pos, c in enumerate(text[1:], start=1):  # a cluster such as -pi, -ne or -i.bak
                if c == "i" and family != "awk":
                    in_place = True
                    break  # the rest is a backup suffix
                if c in takes_value:
                    script_given = script_given or c in gives_script
                    k += 1 if pos == len(text) - 1 else 0  # the value is the next argument
                    break
        elif not text.startswith("-"):
            operands.append(args[k - 1])
    if not script_given and operands:
        operands = operands[1:]  # the first operand is the script
    if family == "awk":
        operands = [w for w in operands if not re.fullmatch(r"[A-Za-z_]\w*=.*", w.text)]  # var=value assignments
    return in_place, operands


def cmdlet_targets(args: list[tuple]) -> tuple[list[Word | None], bool]:
    """(the files a write cmdlet names, whether a file comes from a parameter the hook cannot judge)."""
    targets: list[Word | None] = []
    unknown, positional, variable, k = False, [], False, 0
    while k < len(args):
        token = args[k]
        if token[0] == "comma":
            unknown = True
            k += 1
            continue
        text = token[1].text
        if text[:1] in PS_DASHES and len(text) > 1 and not token[1].dynamic:  # a dash PowerShell reads as -
            name, _, attached = text[1:].partition(":")
            name = name.lower()
            if name in CMDLET_PATH_PARAMETERS:
                value = None
                if attached:
                    value = Word()
                    value.text = attached
                elif k + 1 < len(args) and args[k + 1][0] == "word":
                    value = args[k + 1][1]
                    k += 1
                targets.append(value)
            elif name in CMDLET_VALUE_PARAMETERS:
                variable = variable or name == "variable"
                if not attached:
                    k += 1
            elif name not in CMDLET_SWITCHES:
                unknown = True  # a shortened or unknown name could be a path parameter
            k += 1
            continue
        positional.append(token[1])
        k += 1
    if not targets and positional:
        targets.append(positional[0])
    if not targets and not variable:
        targets.append(None)  # a path from the pipeline or nowhere: the hook cannot name it
    return targets, unknown


PS_ASSIGNMENT = re.compile(r"\$[\w:]+(?:[-+*/%]|\?\?)?=")
PS_OPERATOR = re.compile(r"(?:[-+*/%]|\?\?)?=")


def ps_statement(program: Word, rest: list[tuple]) -> tuple[Word | None, list[tuple]]:
    """PowerShell's `$x = <value>`: the command the value runs and its arguments, or (None, []) when it runs none;
    (program, rest) unchanged when the statement is no assignment. A value glued to the `=` is read as a word."""
    glued = PS_ASSIGNMENT.match(program.text)
    if glued is not None:
        value = program.text[glued.end():]
    elif re.fullmatch(r"\$[\w:]+", program.text) and rest and rest[0][0] == "word" \
            and (operator := PS_OPERATOR.match(rest[0][1].text)) is not None:
        value, rest = rest[0][1].text[operator.end():], rest[1:]
    else:
        return program, rest
    if value:
        word = Word()
        word.text = value
        word.dynamic = bool(re.search(r"[$@*?\[`]", value))
        return word, rest
    words = [t for t in rest if t[0] == "word"]
    if not words:
        return None, []
    return words[0][1], rest[rest.index(words[0]) + 1:]


def find_writes(command: str, powershell: bool, depth: int = 0) -> list[tuple[str, Word | None, bool]]:
    """(form, target word or None when it cannot be named, after a cd in the same command) for each write."""
    if depth > MAX_DEPTH:
        raise LexError("substitutions nested too deep")
    inner: list[str] = []
    writes: list[tuple[str, Word | None, bool]] = []
    moved = False
    for items in simple_commands(lex(command, powershell, inner, nested=depth > 0)):
        args: list[tuple] = []
        k = 0
        while k < len(items):
            token = items[k]
            if token[0] == "redir":
                op = token[1]
                target = items[k + 1][1] if k + 1 < len(items) and items[k + 1][0] == "word" else None
                k += 2 if target is not None else 1
                if op is None or op.startswith("<") and op != "<>":
                    continue  # input
                if op == ">&" and target is not None and re.fullmatch(r"\d+-?|-", target.text):
                    continue  # a descriptor copy
                if powershell and target is not None and target.text.startswith("&") and target.text[1:].isdigit():
                    continue
                writes.append((f"redirection {op}", target, moved))
                continue
            args.append(token)
            k += 1
        words = [t for t in args if t[0] == "word"]
        start = 0
        # assignments before the program are skipped by their form alone, never expanded, whatever their value;
        # PowerShell's dot-sourcing `.` likewise
        while start < len(words) and (
                not powershell and (ASSIGNMENT.match(words[start][1].text)
                                    or not words[start][1].dynamic and words[start][1].text in PREFIX_WORDS)
                or powershell and not words[start][1].dynamic and words[start][1].text == "."):
            start += 1
        if start >= len(words):
            continue
        program, rest = words[start][1], args[args.index(words[start]) + 1:]
        if powershell and program.dynamic:  # `$x = <command>` runs the command
            program, rest = ps_statement(program, rest)
            while program is not None and program.text == "." and not program.dynamic:  # `$x = . Set-Content`
                following = [t for t in rest if t[0] == "word"]
                program, rest = (following[0][1], rest[rest.index(following[0]) + 1:]) if following else (None, [])
            if program is None:
                continue
        if program.dynamic:  # a program the hook cannot name: asks when the command names a write program
            if COARSE_PROGRAMS.search(command):
                writes.append(("a program the hook cannot name", None, moved))
            continue
        name = program_name(program)
        rest_words = [t[1] for t in rest if t[0] == "word"]
        if name in CD_PROGRAMS:
            moved = True
        elif name == "tee" and not powershell:
            writes += [("tee", w, moved) for w in rest_words if not w.text.startswith("-")]
        elif name in ("sed", "perl", "awk", "gawk", "mawk"):
            in_place, operands = editor_targets(name, rest_words)
            if in_place:
                writes += [(f"{name} in place", w, moved) for w in operands] or [(f"{name} in place", None, moved)]
        elif powershell and (name in WRITE_CMDLETS or name == "tee"):
            cmdlet = WRITE_CMDLETS.get(name, "Tee-Object")
            targets, unknown = cmdlet_targets(rest)
            writes += [(cmdlet, w, moved) for w in targets]
            if unknown:
                writes.append((f"{cmdlet} with a parameter the hook cannot judge", None, moved))
    for text in inner:
        writes += find_writes(text, powershell, depth + 1)
    return writes


def target_path(word: Word, cwd: Path, moved: bool, powershell: bool) -> Path | None:
    """The file a write names, or None when it cannot be known."""
    text = word.text
    if text.lower() in NO_FILE or text.lower().startswith("/dev/fd/"):
        return Path(os.devnull)
    if word.dynamic or text == "":
        return None
    if powershell or os.name == "nt":
        text = text.replace("\\", "/")
    if os.name == "nt" and text.startswith("//"):
        # the Win32 long-path form \\?\C:\... names a drive path; any other device or network path asks and is
        # never resolved, so no host is contacted while checking (issue #75 security review)
        long_form = re.match(r"//[?.]/([A-Za-z]:(?:/|$))", text)
        if long_form is None:
            return None
        text = text[long_form.start(1):]
    msys = re.match(r"^/(?:cygdrive/)?([A-Za-z])(?=/|$)", text)
    if os.name == "nt" and msys:
        text = msys.group(1) + ":" + (text[msys.end():] or "/")
    path = Path(text)
    if not path.is_absolute() and not (os.name == "nt" and text.startswith("/")):
        if moved:
            return None
        path = cwd / path
    elif os.name == "nt" and not path.drive:
        path = Path(cwd.anchor) / text.lstrip("/")
    return Path(os.path.realpath(path))


def session_cwd(payload: dict, root: Path) -> Path:
    cwd = payload.get("cwd")
    if isinstance(cwd, str) and 0 < len(cwd) <= 4096 and "\x00" not in cwd and os.path.isabs(cwd) \
            and not cwd.startswith(("\\\\", "//")) and Path(cwd).is_dir():
        return Path(cwd)
    return root


def decide(payload: dict, root: Path) -> list[tuple[str, str]]:
    """(form, file) for each write that needs the owner; file is "" when it cannot be named."""
    command = (payload.get("tool_input") or {}).get("command")
    if not isinstance(command, str) or not command.strip():
        return []
    powershell = payload.get("tool_name") == "PowerShell"
    if len(command) > MAX_COMMAND:
        return [("a command too long to check", "")] if COARSE.search(command) else []
    writes = find_writes(command, powershell)
    if not writes:
        return []
    cwd = session_cwd(payload, root)
    root_path = os.path.realpath(root)
    real_root = os.path.normcase(root_path)
    index: frozenset[str] | None = None
    index_read = False
    asks = []
    for form, word, moved in writes:
        path = target_path(word, cwd, moved, powershell) if word is not None else None
        if path is None:
            asks.append((form, ""))
            continue
        real = os.path.normcase(str(path))
        try:
            inside = os.path.commonpath([real, real_root]) == real_root and real != real_root
        except ValueError:  # another drive
            inside = False
        if not inside:
            continue
        rel = str(path)[len(root_path):].lstrip("\\/").replace(os.sep, "/")  # as written, case kept
        if not index_read:  # read once, and only when a write lands inside the repository
            paths = lib.tracked_paths(root)
            index = None if paths is None else frozenset(p.casefold() for p in paths)
            index_read = True
        if index is None:
            asks.append((form, rel + " (the git index cannot be read)"))
        elif rel.casefold() in index:
            asks.append((form, rel))
    return asks


def reason_for(asks: list[tuple[str, str]], printable) -> str:
    named = [f for _, f in asks if f]
    forms = sorted({form for form, _ in asks})
    parts = []
    if named:
        shown = ", ".join(printable(f, 120) for f in named[:MAX_NAMED]) + (", ..." if len(named) > MAX_NAMED else "")
        parts.append(f"this command writes the tracked file(s) {shown} through the shell")
    if len(named) < len(asks):
        parts.append("it writes a file the hook cannot name (a variable, wildcard, `~`, substitution, a path after "
                     "a `cd`, or a parameter it does not know)")
    return (f"{HOOK}: " + "; ".join(parts) + f" ({printable(', '.join(forms), 200)}). Change a tracked file with "
            "the Edit or Write tool, or approve this write if you meant it.")


def _emit(reason: str) -> None:
    print(json.dumps({"hookSpecificOutput": {"hookEventName": "PreToolUse", "permissionDecision": "ask",
                                             "permissionDecisionReason": reason}}))


def _plain(text: str, limit: int = 300) -> str:
    return "".join(c if c.isprintable() else "?" for c in text)[:limit]


def main() -> int:
    try:
        payload = json.load(sys.stdin)
    except Exception:  # noqa: BLE001 - nothing to judge
        return 0
    if not isinstance(payload, dict) or payload.get("agent_type"):
        return 0  # a subagent: a listed one is confined by agent_boundaries.py
    command = (payload.get("tool_input") or {}).get("command") if isinstance(payload.get("tool_input"), dict) else None
    if lib is None:
        if isinstance(command, str) and COARSE.search(command):
            _emit(f"{HOOK}: the hook cannot load _hooklib ({_LOAD_ERROR}), so it cannot tell whether this command "
                  "writes a tracked file. Approve only if it does not.")
        return 0
    try:
        asks = decide(payload, lib.ROOT)
    except Exception as exc:  # noqa: BLE001 - asks when the command could write, passes otherwise
        if isinstance(command, str) and COARSE.search(command):
            lib.emit("ask", f"{HOOK}: the command cannot be checked ({type(exc).__name__}); approve it only if it "
                            "writes no tracked file.")
            lib.audit(HOOK, payload, "ask", "shell-write.error")
        return 0
    if asks:
        lib.emit("ask", reason_for(asks, getattr(lib, "printable", _plain)))
        lib.audit(HOOK, payload, "ask", RULE, path=next((f for _, f in asks if f), None))
    return 0


if __name__ == "__main__":
    sys.exit(main())
