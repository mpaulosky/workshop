#!/usr/bin/env python3
"""Sends Claude back to run the checks when the tree it changed hasn't passed them since.

A Stop hook (.claude/settings.json wires it; apply.sh merges it into a target's). It runs nothing of the tree's: hooks
run outside the sandbox, and a sandboxed command can write factory/checks.sh, the build files and .git/config, so
running them here would let a session escape the sandbox by stopping. Instead it reads the record a passing
factory/checks.sh leaves, TestResults/checks-passed ("full", or "docs" for a --docs run), and when the tree changed
after it, or has none, it exits 2 telling Claude to run the checks itself, in its own sandboxed shell.

"Changed after" is by modification time: each file the tree changes from origin/main, committed or not (untracked
files one by one), and the folder holding it, which a deletion touches. A change of only Markdown needs a "docs"
record; any other change needs "full". The record is the tree's to write, so a forged one only lets Claude stop early:
the pre-push hook and CI run the checks again, and they decide.

It never loops: after 3 times sending Claude back in a session without a pass between, it lets Claude stop and says so;
with no safe folder for the count, it sends Claude back once. It leaves alone a tree with no change, one that isn't a
checkout or worktree of the project's own repository, and a project with no factory/checks.sh. Its git calls turn off
what a repository's config can make git run (fsmonitor, hooks, external diff, textconv). Anything that goes wrong lets
Claude stop: a check that can't run isn't a failure.

WORKSHOP_STOP_STATE names the folder that holds the count for each session, for its tests. Otherwise it's
$XDG_RUNTIME_DIR/workshop-stop or ~/.cache/workshop-stop, used only when it's a real folder the person owns and only
they can open.
"""

import json
import os
import stat
import subprocess
import sys

TRIES = 3
RECORD = os.path.join("TestResults", "checks-passed")
SAFE = ["-c", "core.fsmonitor=false", "-c", "core.hooksPath=/dev/null", "-c", "diff.external=",
        "-c", "core.untrackedCache=false"]


def git(tree, *args):
    result = subprocess.run(["git", *SAFE, "-C", tree, *args], capture_output=True, text=True, timeout=30,
                            env={**os.environ, "GIT_OPTIONAL_LOCKS": "0"})
    return result.stdout if result.returncode == 0 else None


def same_repository(tree, project):
    """Whether tree is a checkout or worktree of the project's repository, by their shared git folder."""
    common = [git(path, "rev-parse", "--path-format=absolute", "--git-common-dir") for path in (tree, project)]
    return all(common) and os.path.realpath(common[0].strip()) == os.path.realpath(common[1].strip())


def changed_paths(tree):
    """Each path the tree changes from origin/main, committed or not, every untracked file on its own."""
    status = git(tree, "status", "--porcelain=v1", "-z", "--untracked-files=all")
    if status is None:
        return []
    paths, entries = set(), status.split("\0")
    index = 0
    while index < len(entries):
        entry = entries[index]
        index += 1
        if len(entry) < 4:
            continue
        paths.add(entry[3:])
        if entry[0] in "RC" or entry[1] in "RC":  # a rename's or copy's source follows as its own entry
            paths.add(entries[index])
            index += 1
    committed = git(tree, "diff", "--no-ext-diff", "--no-textconv", "--name-only", "-z", "origin/main...HEAD")
    paths.update((committed or "").split("\0"))
    return sorted(p for p in paths if p and not p.startswith("TestResults/"))


def newest_change(tree, paths):
    """The latest modification time among the changed files and the folders that hold them."""
    newest = 0
    for path in paths:
        for candidate in (os.path.join(tree, path), os.path.dirname(os.path.join(tree, path))):
            try:
                newest = max(newest, os.lstat(candidate).st_mtime_ns)
            except OSError:
                pass
    return newest


def passed(tree, paths):
    """Whether the checks passed on the tree after its last change, at the depth the change needs."""
    try:
        record = os.path.join(tree, RECORD)
        info = os.lstat(record)
        if not stat.S_ISREG(info.st_mode):
            return False
        with open(record, encoding="utf-8") as file:
            kind = file.read(16).strip()
    except OSError:
        return False
    docs_only = all(p.endswith(".md") for p in paths)
    return (kind == "full" or (kind == "docs" and docs_only)) and info.st_mtime_ns >= newest_change(tree, paths)


def state_folder():
    """A folder only the person can open, or None."""
    folder = os.environ.get("WORKSHOP_STOP_STATE")
    if not folder:
        base = os.environ.get("XDG_RUNTIME_DIR") or os.path.join(os.path.expanduser("~"), ".cache")
        folder = os.path.join(base, "workshop-stop")
    os.makedirs(folder, mode=0o700, exist_ok=True)
    info = os.lstat(folder)
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.getuid() or info.st_mode & 0o077:
        return None
    return folder


def tries(session, change, active):
    """The count of times this session was sent back: read, then written with change applied (None resets it). With no
    folder to keep it in, Claude Code's own flag stands in: sent back once already counts as every try."""
    folder = state_folder()
    if folder is None:
        return TRIES if active and change == 0 else 0
    safe = "".join(c for c in session if c.isalnum() or c in "-_")[:100] or "session"
    path = os.path.join(folder, f"{safe}.json")
    count = 0
    try:
        fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
        with os.fdopen(fd, encoding="utf-8") as file:
            count = int(json.load(file).get("tries", 0))
    except (OSError, ValueError, AttributeError, TypeError):
        pass
    count = 0 if change is None else count + change
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | os.O_NOFOLLOW, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as file:
        json.dump({"tries": count}, file)
    return count


def main():
    event = json.load(sys.stdin)
    project = os.environ.get("CLAUDE_PROJECT_DIR") or ""
    if not project or not os.path.isfile(os.path.join(project, "factory", "checks.sh")):
        return 0
    toplevel = git(event.get("cwd") or project, "rev-parse", "--show-toplevel")
    if not toplevel or not same_repository(toplevel.strip(), project):
        return 0
    tree = toplevel.strip()
    paths = changed_paths(tree)
    session, active = str(event.get("session_id") or ""), bool(event.get("stop_hook_active"))
    if not paths or passed(tree, paths):
        tries(session, None, active)
        return 0
    if tries(session, 0, active) >= TRIES:
        message = f"Claude was sent back {TRIES} times to run the checks and stopped without a pass. Run them yourself."
        print(json.dumps({"systemMessage": message}))
        return 0
    count = max(tries(session, 1, active), 1)
    docs = " --docs" if all(p.endswith(".md") for p in paths) else ""
    checks = os.path.join(project, "factory", "checks.sh")
    print(f"The checks haven't passed on {tree} since its last change. Run `{checks} --in {tree}{docs}` in your own "
          f"shell, fix what fails, and stop again once they pass ({count} of {TRIES}).", file=sys.stderr)
    return 2


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception:  # a hook that breaks lets Claude stop; the pre-push hook and CI still run the checks
        sys.exit(0)
