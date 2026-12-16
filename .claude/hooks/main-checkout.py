#!/usr/bin/env python3
"""Refuses a Bash command that would change a repository's main checkout.

A PreToolUse hook on Bash (.claude/settings.json wires it; apply.sh merges it into a target's). Other sessions may be
working in a main checkout, so a session changes a repository only in a worktree of it. A command that runs
git pull, checkout, switch, commit, merge, reset, rebase, stash (but stash list or show) or cherry-pick where git's
--git-dir and --git-common-dir are the same, a main checkout, is refused with exit code 2 and a reason on stderr. In a
linked worktree, outside a repository, or for any other git command, it runs.

It follows cd, pushd and git -C to the folder each git command runs in, with ~, the environment's variables and the
command's own (an assignment, each value of a for loop) expanded, reads $(...) and `...` inside quotes, restores the
folder when a subshell ends, reads bash -c, sh -c and eval's command, skips if, then, do and the like, a prefix such
as timeout, env or sudo, comments and heredocs' bodies. A folder it can't know lets the commands after it run, as do
--git-dir and --work-tree, which it leaves to git. It reads the shell's text, so a command built at run time escapes
it. /workshop keeps its own main checkout up to date with WORKSHOP_PULL=1 git pull --ff-only: that prefix lets a pull,
and only a pull, run.
"""

import json
import os
import re
import shlex
import subprocess
import sys

CHANGING = {"pull", "checkout", "switch", "commit", "merge", "reset", "rebase", "stash", "cherry-pick"}
STASH_READING = {"list", "show"}
PREFIXES = {"command", "env", "exec", "time", "nohup", "sudo", "xargs"}
KEYWORDS = {"if", "then", "else", "elif", "do", "while", "until", "!", "{", "}"}
TIMEOUT_VALUED = {"-s", "-k", "--signal", "--kill-after"}
ASSIGNMENT = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*=")
HEREDOC = re.compile(r"<<(-?)[ \t]*(['\"]?)([A-Za-z_][A-Za-z0-9_]*)\2")


def plain(command):
    """The command as one line of words and separators: comments, line continuations and heredocs' bodies removed, and
    each new line outside quotes a ";". Quotes stay for shlex, so a quoted # or new line is kept as it is."""
    out, i, n, quote, heredocs, word_start = [], 0, len(command), None, [], True
    while i < n:
        c = command[i]
        if quote == "'":
            out.append(c)
            quote = None if c == "'" else quote
            i += 1
        elif quote == '"':
            if c == "\\" and i + 1 < n:
                out.append(command[i : i + 2])
                i += 2
                continue
            out.append(c)
            quote = None if c == '"' else quote
            i += 1
        elif c == "\\" and i + 1 < n:
            if command[i + 1] != "\n":
                out.append(command[i : i + 2])
                word_start = False
            i += 2
        elif command.startswith("$'", i):
            i += 2
            while i < n and command[i] != "'":
                i += 2 if command[i] == "\\" else 1
            out.append("ansi-c")
            i += 1
            word_start = False
        elif c in "'\"":
            quote, word_start = c, False
            out.append(c)
            i += 1
        elif c == "#" and word_start:
            while i < n and command[i] != "\n":
                i += 1
        elif c == "\n":
            out.append(" ; ")
            i += 1
            for end, tabs in heredocs:
                while i < n:
                    stop = command.find("\n", i)
                    stop = n if stop == -1 else stop
                    line, i = command[i:stop], stop + 1
                    if (line.lstrip("\t") if tabs else line) == end:
                        break
            heredocs, word_start = [], True
        elif command.startswith("<<<", i):
            out.append(" <<< ")
            i += 3
            word_start = True
        elif (heredoc := HEREDOC.match(command, i)) is not None:
            heredocs.append((heredoc.group(3), heredoc.group(1) == "-"))
            out.append(" ")
            i = heredoc.end()
            word_start = True
        else:
            out.append(c)
            word_start = c in " \t;&|()<>"
            i += 1
    return "".join(out)


def words_and_separators(command):
    """Each simple command's words, and each separator as a string made only of ;&|() characters."""
    lexer = shlex.shlex(plain(command), posix=True, punctuation_chars=";&|()")
    lexer.whitespace_split = True
    lexer.commenters = ""
    current = []
    for word in lexer:
        if word and set(word) <= set(";&|()"):
            yield current
            yield word
            current = []
        else:
            current.append(word)
    yield current


def substitutions(command):
    """The commands inside each $(...) and `...` outside single quotes, quoted or not."""
    found, i, n, single = [], 0, len(command), False
    while i < n:
        c = command[i]
        if c == "'" and not single and not command.startswith("$'", i - 1):
            single = True
        elif c == "'" and single:
            single = False
        elif not single and c == "\\":
            i += 1
        elif not single and command.startswith("$(", i):
            depth, j = 1, i + 2
            while j < n and depth:
                depth += {"(": 1, ")": -1}.get(command[j], 0)
                j += 1
            found.append(command[i + 2 : j - 1])
            i = j
            continue
        elif not single and c == "`":
            j = command.find("`", i + 1)
            j = n if j == -1 else j
            found.append(command[i + 1 : j])
            i = j + 1
            continue
        i += 1
    return found


VARIABLE = re.compile(r"\$(?:\{([A-Za-z_][A-Za-z0-9_]*)\}|([A-Za-z_][A-Za-z0-9_]*))")


def resolved(base, path, variables):
    """The folders path can name from base: the command's own variables take each value they were given, then ~ and the
    environment's are expanded. A folder that can't be known is left out."""
    paths = [path]
    for _ in range(4):
        expanded = []
        for candidate in paths:
            match = next((m for m in VARIABLE.finditer(candidate) if (m.group(1) or m.group(2)) in variables), None)
            if match is None:
                expanded.append(candidate)
                continue
            for value in variables[match.group(1) or match.group(2)]:
                expanded.append(candidate[: match.start()] + value + candidate[match.end() :])
        paths = expanded[:16]
    folders = []
    for candidate in paths:
        candidate = os.path.expandvars(os.path.expanduser(candidate))
        if "$" in candidate or "`" in candidate:
            continue
        if os.path.isabs(candidate):
            folders.append(candidate)
        elif base is not None:
            folders.append(os.path.join(base, candidate))
    return folders


def is_main_checkout(folder):
    try:
        out = subprocess.run(
            ["git", "-C", folder, "rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir"],
            capture_output=True, text=True, timeout=10, check=True,
        ).stdout.split("\n")
    except (subprocess.SubprocessError, OSError):
        return False
    return len(out) >= 2 and out[0] != "" and os.path.realpath(out[0]) == os.path.realpath(out[1])


def refusal(command, folder, variables=None):
    """The reason to refuse the command run from folder, or None when it may run. A folder that can't be known, such as
    a cd to an unset variable, lets the commands after it run."""
    variables = dict(variables or {})
    for inner in substitutions(command):
        reason = refusal(inner, folder, variables)
        if reason:
            return reason
    try:
        parts = list(words_and_separators(command))
    except ValueError:
        return None
    subshells = []
    for words in parts:
        if isinstance(words, str):
            for c in words:
                if c == "(":
                    subshells.append(folder)
                elif c == ")" and subshells:
                    folder = subshells.pop()
            continue
        pulling_allowed, assignments = False, []
        while words:
            first = words[0]
            if ASSIGNMENT.match(first) or first in PREFIXES or first in KEYWORDS:
                pulling_allowed |= first == "WORKSHOP_PULL=1"
                if ASSIGNMENT.match(first):
                    assignments.append(first)
                words = words[1:]
            elif first == "timeout":
                words = words[1:]
                while words and words[0].startswith("-"):
                    words = words[2:] if words[0] in TIMEOUT_VALUED else words[1:]
                words = words[1:]
            else:
                break
        if not words:
            for assignment in assignments:
                name, value = assignment.split("=", 1)
                variables[name] = resolved(None, value, variables) or [value]
            continue
        name = os.path.basename(words[0])
        if name in ("cd", "pushd"):
            folders = resolved(folder, words[1] if len(words) > 1 else "~", variables)
            folder = folders[0] if folders else None
            continue
        if name == "for" and len(words) > 2 and words[2] == "in":
            variables[words[1]] = [v for w in words[3:] for v in (resolved(None, w, variables) or [w])]
            continue
        if name in ("for", "case", "select"):
            continue
        if name == "eval":
            reason = refusal(" ".join(words[1:]), folder, variables)
            if reason:
                return reason
            continue
        if name in ("bash", "sh", "zsh"):
            flags = [k for k, w in enumerate(words[1:-1], 1) if re.fullmatch(r"-[A-Za-z]*c[A-Za-z]*", w)]
            if flags:
                reason = refusal(words[flags[0] + 1], folder, variables)
                if reason:
                    return reason
            continue
        if name != "git":
            continue
        wheres, rest = [] if folder is None else [folder], words[1:]
        while rest and rest[0].startswith("-"):
            option = rest.pop(0)
            if option == "-C" and rest:
                path = rest.pop(0)
                wheres = [w for base in (wheres or [None]) for w in resolved(base, path, variables)]
            elif option in ("-c", "--git-dir", "--work-tree", "--namespace") and rest:
                rest.pop(0)
        if not wheres or not rest or rest[0] not in CHANGING:
            continue
        sub = rest[0]
        if sub == "stash" and len(rest) > 1 and rest[1] in STASH_READING:
            continue
        if sub == "pull" and pulling_allowed:
            continue
        for where in wheres:
            if is_main_checkout(where):
                return (
                    f"git {sub} would change {os.path.normpath(where)}, a repository's main checkout, which other "
                    "sessions may be working in. Work in a worktree of it: "
                    "git worktree add <dir> -b <branch> origin/main"
                )
    return None


def main():
    try:
        event = json.load(sys.stdin)
    except ValueError:
        return 0
    if event.get("tool_name") != "Bash":
        return 0
    command = (event.get("tool_input") or {}).get("command") or ""
    reason = refusal(command, event.get("cwd") or os.getcwd())
    if reason:
        print(reason, file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
