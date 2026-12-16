#!/usr/bin/env python3
"""Refuses a Bash command that would change a repository's main checkout.

A PreToolUse hook on Bash (.claude/settings.json wires it; apply.sh merges it into a target's). Other sessions may be
working in a main checkout, so a session changes a repository only in a worktree of it. A command that runs
git pull, checkout, switch, commit, merge, reset, rebase, stash (but stash list or show) or cherry-pick where git's
--git-dir and --git-common-dir are the same, a main checkout, is refused with exit code 2 and a reason on stderr. In a
linked worktree, outside a repository, or for any other git command, it runs.

It follows cd and git -C to the folder each git command runs in, reads bash -c and sh -c's command, and skips
heredocs' bodies. /workshop keeps its own main checkout up to date with WORKSHOP_PULL=1 git pull --ff-only: that prefix
lets a pull, and only a pull, run.
"""

import json
import os
import re
import shlex
import subprocess
import sys

CHANGING = {"pull", "checkout", "switch", "commit", "merge", "reset", "rebase", "stash", "cherry-pick"}
STASH_READING = {"list", "show"}
SEPARATORS = {";", "&&", "||", "|", "&", "(", ")", "|&", ";;"}
PREFIXES = {"command", "env", "exec", "time", "nohup", "sudo"}
ASSIGNMENT = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*=")


def without_heredocs(command):
    """The command with each heredoc's body removed, so a body that mentions git isn't read as a command."""
    lines, kept, ends = command.split("\n"), [], []
    for line in lines:
        if ends:
            if line.strip() == ends[0] or (line.lstrip("\t") == ends[0]):
                ends.pop(0)
            continue
        kept.append(line)
        ends.extend(m.group(2) for m in re.finditer(r"<<-?\s*(['\"]?)([A-Za-z_][A-Za-z0-9_]*)\1", line))
    return "\n".join(kept)


def simple_commands(command):
    """Each simple command's words, split at the shell's separators and new lines."""
    text = without_heredocs(command).replace("\\\n", " ")
    lexer = shlex.shlex(text.replace("\n", " ; "), posix=True, punctuation_chars=";&|()")
    lexer.whitespace_split = True
    current = []
    for word in lexer:
        if word in SEPARATORS:
            if current:
                yield current
            current = []
        else:
            current.append(word)
    if current:
        yield current


def is_main_checkout(folder):
    try:
        out = subprocess.run(
            ["git", "-C", folder, "rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir"],
            capture_output=True, text=True, timeout=10, check=True,
        ).stdout.split("\n")
    except (subprocess.SubprocessError, OSError):
        return False
    return len(out) >= 2 and out[0] != "" and os.path.realpath(out[0]) == os.path.realpath(out[1])


def refusal(command, folder):
    """The reason to refuse the command run from folder, or None when it may run."""
    try:
        commands = list(simple_commands(command))
    except ValueError:
        return None
    for words in commands:
        pulling_allowed = False
        while words and (ASSIGNMENT.match(words[0]) or words[0] in PREFIXES):
            pulling_allowed |= words[0] == "WORKSHOP_PULL=1"
            words = words[1:]
        if not words:
            continue
        name = os.path.basename(words[0])
        if name == "cd":
            target = words[1] if len(words) > 1 else "~"
            if "$" not in target:
                folder = os.path.join(folder, os.path.expanduser(target))
            continue
        if name in ("bash", "sh") and "-c" in words[1:-1]:
            reason = refusal(words[words.index("-c") + 1], folder)
            if reason:
                return reason
            continue
        if name != "git":
            continue
        where, rest = folder, words[1:]
        while rest and rest[0].startswith("-"):
            option = rest.pop(0)
            if option == "-C" and rest:
                where = os.path.join(where, os.path.expanduser(rest.pop(0)))
            elif option in ("-c", "--git-dir", "--work-tree", "--namespace") and rest:
                rest.pop(0)
        if not rest or rest[0] not in CHANGING:
            continue
        sub = rest[0]
        if sub == "stash" and len(rest) > 1 and rest[1] in STASH_READING:
            continue
        if sub == "pull" and pulling_allowed:
            continue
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
