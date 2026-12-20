#!/usr/bin/env python3
"""Sends Claude back to work while the checks fail on the tree it changed.

A Stop hook (.claude/settings.json wires it; apply.sh merges it into a target's). When Claude stops, it runs this
copy's factory/checks.sh on the session's tree, `--docs` when the change is only Markdown, and exits 2 with the end of
the output when they fail, so Claude reads why and carries on. Exit 0 lets it stop.

It stays quiet when there's nothing to judge, and it never loops:
  - a tree with no change from origin/main, committed or not, is left alone, so a question costs nothing;
  - a tree whose change already passed isn't run again;
  - after 3 failed tries in a session it lets Claude stop and says so, since a failing check can't be argued with
    forever. The pre-push hook and CI run the same checks, so the failure still stops the push.
A run past 9 minutes lets Claude stop too: Claude Code cancels a hook at 10, and a hang isn't a failed check.

WORKSHOP_STOP_STATE names the folder that holds what it remembers for each session, for its tests; otherwise it's a
folder in the temporary one that only the person can open.
"""

import hashlib
import json
import os
import subprocess
import sys
import tempfile

TRIES = 3
SECONDS = 540
TAIL = 60


def git(tree, *args):
    result = subprocess.run(["git", "-C", tree, *args], capture_output=True, text=True, timeout=30)
    return result.stdout if result.returncode == 0 else None


def changed_paths(tree):
    """The paths the tree changes from origin/main, committed or not, or None when there's no change to judge."""
    status = git(tree, "status", "--porcelain")
    if status is None:
        return None
    committed = git(tree, "diff", "--name-only", "origin/main...HEAD") or ""
    paths = set(committed.split("\n")) | {line[3:].split(" -> ")[-1] for line in status.split("\n") if line}
    paths.discard("")
    return sorted(paths) or None


def fingerprint(tree, paths):
    """What the change is, so a tree that hasn't changed since it passed isn't run again."""
    digest = hashlib.sha256()
    for part in (git(tree, "rev-parse", "HEAD"), git(tree, "diff", "HEAD"), "\n".join(paths)):
        digest.update((part or "").encode())
    for path in paths:  # a new file isn't in the diff, so its bytes are
        try:
            with open(os.path.join(tree, path), "rb") as file:
                digest.update(file.read())
        except OSError:
            pass
    return digest.hexdigest()


def state_file(session):
    default = os.path.join(tempfile.gettempdir(), f"workshop-stop-{os.getuid()}")
    folder = os.environ.get("WORKSHOP_STOP_STATE") or default
    os.makedirs(folder, mode=0o700, exist_ok=True)
    safe = "".join(c for c in session if c.isalnum() or c in "-_") or "session"
    return os.path.join(folder, f"{safe}.json")


def load(path):
    try:
        with open(path, encoding="utf-8") as file:
            state = json.load(file)
        return state if isinstance(state, dict) else {}
    except (OSError, ValueError):
        return {}


def save(path, state):
    with open(path, "w", encoding="utf-8") as file:
        json.dump(state, file)


def main():
    try:
        event = json.load(sys.stdin)
    except ValueError:
        return 0
    checks = os.path.join(os.environ.get("CLAUDE_PROJECT_DIR") or "", "factory", "checks.sh")
    toplevel = git(event.get("cwd") or os.getcwd(), "rev-parse", "--show-toplevel")
    if not toplevel or not os.path.isfile(checks):
        return 0
    tree = toplevel.strip()
    paths = changed_paths(tree)
    if paths is None:
        return 0
    key = fingerprint(tree, paths)
    path = state_file(str(event.get("session_id") or ""))
    state = load(path)
    if state.get("passed") == key:
        return 0
    failures = state.get("failures", 0)
    if failures >= TRIES:
        message = f"Stopped after {TRIES} failed tries: the checks still fail. The pre-push hook and CI run them too."
        print(json.dumps({"systemMessage": message}))
        return 0
    docs_only = all(p.endswith(".md") or p.startswith("docs/") for p in paths)
    command = ["bash", checks, "--in", tree] + (["--docs"] if docs_only else [])
    try:
        run = subprocess.run(command, capture_output=True, text=True, timeout=SECONDS, cwd=tree)
    except subprocess.TimeoutExpired:
        message = f"The checks ran past {SECONDS} seconds, so Claude stopped without them. Run factory/checks.sh."
        print(json.dumps({"systemMessage": message}))
        return 0
    if run.returncode == 0:
        save(path, {"passed": key, "failures": 0})
        return 0
    save(path, {"failures": failures + 1})
    print("\n".join((run.stdout + run.stderr).strip().split("\n")[-TAIL:]), file=sys.stderr)
    print(f"Checks failed (try {failures + 1} of {TRIES}). Fix what they name, then stop again.", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
