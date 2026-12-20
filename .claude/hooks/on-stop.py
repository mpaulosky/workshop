#!/usr/bin/env python3
"""Sends Claude back to run the checks when a worktree it changed hasn't passed them since.

A SessionStart and Stop hook (.claude/settings.json wires both; apply.sh merges them into a target's). It runs nothing
of the tree's: hooks run outside the sandbox, and a sandboxed command can write factory/checks.sh, the build files,
.gitattributes and .git/config, so running the checks, the build or a git command that reads files (status, diff
against the worktree, which apply clean filters) would let a session escape the sandbox by stopping. Its git calls
only list paths and compare commits (ls-files, diff between trees and the index, rev-parse), with what a repository's
config can make git run turned off and git's own variables left out of their environment.

A passing factory/checks.sh writes TestResults/checks-passed: "full" or "docs" (a --docs run), the commit it ran on,
and, as its time, the moment the run started. The tree changed after it when a path git lists (tracked, untracked
but not ignored, or staged), or a path a commit since the record's changed, was modified later; for a path that's
gone, its nearest folder that's left stands in, since removing a file touches its folder. With no record, the session's
start is the line instead, so a session that changed nothing isn't sent back. Then it exits 2 telling Claude to run
the checks itself, in its own sandboxed shell. A change of only the root's and docs/ Markdown needs a "docs" record;
any other change needs "full". The record is the tree's to write, so a forged one only lets Claude stop early: the
pre-push hook and CI run the checks again, and they decide. A change made with its old modification time kept (cp -p,
touch -d) isn't seen, for the same reason.

It acts only in a linked worktree of the project's own repository, where the Workshop changes code (the main checkout
is other sessions'). After 3 times sending Claude back in a session without a pass between, it lets Claude stop and
says so. Anything that goes wrong lets Claude stop: a check that can't run isn't a failure.

The session's start and count are kept in $XDG_RUNTIME_DIR/workshop-stop or ~/.cache/workshop-stop, used only when
it's a real folder the person owns and only they can open; WORKSHOP_STOP_STATE names another, for its tests. Without
one, it never sends Claude back.
"""

import json
import os
import re
import shlex
import stat
import subprocess
import sys
import time

TRIES = 3
RECORD = os.path.join("TestResults", "checks-passed")
SAFE = ["-c", "core.fsmonitor=false", "-c", "core.untrackedCache=false", "-c", "core.hooksPath=/dev/null",
        "-c", "diff.external=", "-c", "submodule.recurse=false"]
COMMIT = re.compile(r"^[0-9a-f]{40}([0-9a-f]{24})?$")


def git(tree, *args):
    env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
    env["GIT_OPTIONAL_LOCKS"] = "0"
    result = subprocess.run(["git", *SAFE, "-C", tree, *args], capture_output=True, text=True, timeout=30, env=env)
    return result.stdout if result.returncode == 0 else None


def worktree(cwd, project):
    """The linked worktree of the project's repository that cwd is in, or None."""
    top = git(cwd, "rev-parse", "--show-toplevel")
    if not top:
        return None
    tree = top.strip()
    dirs = (git(tree, "rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir") or "").split("\n")
    own = git(project, "rev-parse", "--path-format=absolute", "--git-common-dir")
    if len(dirs) < 2 or not dirs[1] or not own:
        return None
    same = os.path.realpath(dirs[1]) == os.path.realpath(own.strip())
    linked = os.path.realpath(dirs[0]) != os.path.realpath(dirs[1])
    return tree if same and linked else None


def listed(output):
    return [path for path in (output or "").split("\0") if path]


def changed_after(tree, line, since_commit):
    """The paths modified after line (nanoseconds), from what git lists without reading a file's content."""
    paths = set(listed(git(tree, "ls-files", "-z", "--cached", "--others", "--exclude-standard")))
    paths.update(listed(git(tree, "diff", "--cached", "--name-only", "--no-renames", "-z", "HEAD")))
    if since_commit:
        paths.update(listed(git(tree, "diff", "--name-only", "--no-renames", "-z", since_commit, "HEAD")))
    root = os.path.realpath(tree)
    changed = []
    for path in sorted(paths):
        if path.startswith("TestResults/"):
            continue
        candidate = os.path.join(root, path)
        while True:
            try:
                modified = os.lstat(candidate).st_mtime_ns
                break
            except OSError:
                if os.path.realpath(candidate) == root:
                    modified = 0
                    break
                candidate = os.path.dirname(candidate)
        if modified > line:
            changed.append(path)
    return changed


def read_record(tree):
    """The record's kind, commit and time, or None when there's no plain file to read."""
    try:
        fd = os.open(os.path.join(tree, RECORD), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        return None
    with os.fdopen(fd, "rb") as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode):
            return None
        words = file.read(100).decode("ascii", "replace").split()
    kind = words[0] if words else ""
    commit = words[1] if len(words) > 1 and COMMIT.match(words[1]) else None
    return (kind, commit, info.st_mtime_ns) if kind in ("full", "docs") else None


def is_doc(path):
    return path.endswith(".md") and ("/" not in path or path.startswith("docs/"))


class State:
    """What the hook keeps for one session: when it started, and how often it was sent back."""

    def __init__(self, session):
        folder = os.environ.get("WORKSHOP_STOP_STATE")
        if not folder:
            base = os.environ.get("XDG_RUNTIME_DIR") or os.path.join(os.path.expanduser("~"), ".cache")
            folder = os.path.join(base, "workshop-stop")
        os.makedirs(folder, mode=0o700, exist_ok=True)
        self.dir_fd = os.open(folder, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        info = os.fstat(self.dir_fd)
        if info.st_uid != os.getuid() or info.st_mode & 0o077:
            os.close(self.dir_fd)
            raise PermissionError(folder)
        self.name = ("".join(c for c in session if c.isalnum() or c in "-_")[:100] or "session") + ".json"
        try:
            fd = os.open(self.name, os.O_RDONLY | os.O_NOFOLLOW, dir_fd=self.dir_fd)
            with os.fdopen(fd, encoding="utf-8") as file:
                data = json.load(file)
            self.data = data if isinstance(data, dict) else {}
        except (OSError, ValueError):
            self.data = {}

    def save(self):
        fd = os.open(self.name, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | os.O_NOFOLLOW, 0o600, dir_fd=self.dir_fd)
        with os.fdopen(fd, "w", encoding="utf-8") as file:
            json.dump(self.data, file)


def main():
    event = json.load(sys.stdin)
    try:
        state = State(str(event.get("session_id") or ""))
    except OSError:
        return 0
    if event.get("hook_event_name") == "SessionStart":
        if not isinstance(state.data.get("started"), int):  # a resumed session keeps its first start
            state.data["started"] = time.time_ns()
            state.save()
        return 0
    project = os.environ.get("CLAUDE_PROJECT_DIR") or ""
    if not project or not os.path.isfile(os.path.join(project, "factory", "checks.sh")):
        return 0
    tree = worktree(event.get("cwd") or project, project)
    if tree is None or any(not c.isprintable() for c in tree):
        return 0
    started = state.data.get("started") if isinstance(state.data.get("started"), int) else None
    record = read_record(tree)
    if record is None and started is None:
        return 0
    # What this session changed: a "docs" record covers it only when it's all documents.
    session = changed_after(tree, started, None) if started is not None else None
    session_docs = session is not None and all(is_doc(p) for p in session)
    if record is not None:
        kind, commit, line = record
        after = changed_after(tree, line, commit)
        if not after and (kind == "full" or session_docs):
            if state.data.get("tries"):
                state.data["tries"] = 0
                state.save()
            return 0
        pending = after or session or []
    elif not session:
        return 0
    else:
        pending = session
    docs = bool(pending) and all(is_doc(p) for p in pending) and (session is None or session_docs)
    tries = int(state.data.get("tries") or 0)
    if tries >= TRIES:
        message = f"Claude was sent back {TRIES} times to run the checks and stopped without a pass. Run them yourself."
        print(json.dumps({"systemMessage": message}))
        return 0
    state.data["tries"] = tries + 1
    state.save()
    command = shlex.join([os.path.join(project, "factory", "checks.sh"), "--in", tree] + (["--docs"] if docs else []))
    print(f"The checks haven't passed on this worktree since its last change. Run `{command}` in your own shell, fix "
          f"what fails, and stop again once they pass ({tries + 1} of {TRIES}).", file=sys.stderr)
    return 2


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception:  # a hook that breaks lets Claude stop; the pre-push hook and CI still run the checks
        sys.exit(0)
