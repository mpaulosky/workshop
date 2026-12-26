#!/usr/bin/env python3
"""Sends Claude back to run the checks when a worktree it changed hasn't passed them since.

A SessionStart and Stop hook (.claude/settings.json wires both; apply.sh merges them into a target's). It runs no
program at all, git included. Hooks run outside the sandbox, and a sandboxed command can write factory/checks.sh, the
build files, .gitattributes and .git/config, through which git runs commands of the repository's choosing (filters,
fsmonitor, a promisor remote's fetch). So it reads files and their times itself, and nothing else.

The Stop hook judges a change by files, never by a folder's time. A file changed when it was modified after the
passing run's start, when the list that run wrote, TestResults/checks-files, names it and it's gone, or when the list
doesn't name it and it was made, moved or renamed after that start. With no pass, the session's start takes the run's
place. A sandbox's placeholder, which is an empty file no one may write or a link to /dev/null, is never on the list
and is no change. With no list, one over 16 MiB or one that isn't a plain file, a deleted file isn't seen; the
pre-push hook and CI still run the checks.

A passing factory/checks.sh writes TestResults/checks-passed, "full" or "docs" (a --docs run), timed at the moment the
run started, and TestResults/checks-files, the files there as it passed. Build output, packages, test results and
git's own folder are skipped (SKIPPED). So is a git-ignored file the run wrote, such as a build's generated CSS, while
it's as the run left it: the run lists them in TestResults/checks-ignored, since git, which this hook doesn't run,
judges what's ignored. A file deleted while a passing run is still going isn't on that run's list, so it doesn't send
Claude back. The session's start, which this hook notes at SessionStart, is the line with no record, so a session that
changed nothing isn't sent back; a worktree made during the session looks changed, so its first stop asks for the
checks. Then it exits 2 telling Claude to run the checks itself, in its own sandboxed shell. A "docs" record covers a
session that changed only Markdown at the root or under docs/, and its list keeps the other files an earlier pass
listed, so it never covers a deleted code file; a "full" record covers everything before it.

The record and the lists are the worktree's to write, so a forged one, or a change made with its old modification time
kept, only lets Claude stop early, or sends it back at most 3 times; no path a list names is opened or printed. The
pre-push hook and CI run the checks again, and they decide. It acts only in a linked worktree of the project's own
repository, which it tells from git's own records (the worktree's .git file, and the commondir and gitdir files in the
repository's worktrees/ folder); the main checkout is other sessions'. A worktree whose path holds a quote, a backtick,
a $ or a backslash is left alone, since its path goes into the command Claude is told to run. The hook itself runs from
the project's .claude/hooks, which the project's settings keep sandboxed commands from writing
(sandbox.filesystem.denyWrite): otherwise a sandboxed command could rewrite the hook. After 3 times sending Claude back
in a session without a pass between, it lets Claude stop and says so. Anything that goes wrong, or a worktree too large
to look through in time, lets Claude stop: a check that can't run isn't a failure.

The session's start and count are kept in $XDG_RUNTIME_DIR/workshop-stop or ~/.cache/workshop-stop, used only when it's
a real folder the person owns and only they can open; WORKSHOP_STOP_STATE names another, for its tests. A file in it
that isn't the person's own plain file with one name is ignored, and each write replaces the file rather than writing
through whatever is at its name. Without such a folder, or without a session id, it never sends Claude back.
"""

import json
import os
import shlex
import stat
import sys
import time

TRIES = 3
RECORD = os.path.join("TestResults", "checks-passed")
IGNORED = os.path.join("TestResults", "checks-ignored")
IGNORED_LIMIT = 1 << 20
FILES = os.path.join("TestResults", "checks-files")
FILES_LIMIT = 16 << 20
SKIPPED = {".git", "bin", "obj", "node_modules", "TestResults", ".worktrees", ".vs", ".idea", ".pnpm-store",
           "__pycache__", "coverage"}
SKIPPED_PATHS = {os.path.join(".claude", "worktrees"), os.path.join("factory", "jobs")}
BUDGET_SECONDS = 20
BUDGET_ENTRIES = 200_000


def read_text(path, limit=4096):
    """A small plain file's text, never following a link, or None."""
    try:
        fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        return None
    with os.fdopen(fd, "rb") as file:
        if not stat.S_ISREG(os.fstat(file.fileno()).st_mode):
            return None
        return file.read(limit).decode("utf-8", "replace")


def common_dir(checkout):
    """The repository's shared git folder for a checkout, and whether the checkout is a linked worktree. A linked
    worktree counts only when git's own records agree: its folder is under the shared folder's worktrees/, and that
    folder's gitdir file names this checkout's .git, so a folder a sandboxed command made can't pass as one."""
    dot_git = os.path.join(checkout, ".git")
    try:
        info = os.lstat(dot_git)
    except OSError:
        return None, False
    if stat.S_ISDIR(info.st_mode):
        return os.path.realpath(dot_git), False
    text = read_text(dot_git)
    if not text or not text.startswith("gitdir:"):
        return None, False
    git_dir = os.path.realpath(os.path.join(checkout, text[len("gitdir:"):].strip()))
    common = (read_text(os.path.join(git_dir, "commondir")) or "").strip()
    if not common:
        return None, False
    common = os.path.realpath(os.path.join(git_dir, common))
    back = (read_text(os.path.join(git_dir, "gitdir")) or "").strip()
    if os.path.dirname(git_dir) != os.path.join(common, "worktrees") or not back:
        return None, False
    if os.path.realpath(os.path.join(git_dir, back)) != os.path.realpath(dot_git):
        return None, False
    return common, True


def worktree(cwd, project):
    """The linked worktree of the project's repository that cwd is in, or None."""
    folder = os.path.realpath(cwd)
    while not os.path.lexists(os.path.join(folder, ".git")):
        parent = os.path.dirname(folder)
        if parent == folder:
            return None
        folder = parent
    common, linked = common_dir(folder)
    own, _ = common_dir(os.path.realpath(project))
    return folder if linked and common and common == own else None


def read_list(tree, name, limit):
    """The paths a passing run listed in the worktree's file at name, and the list's time. No paths when there's no
    such plain file or it's larger than limit bytes."""
    try:
        fd = os.open(os.path.join(tree, name), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        return set(), 0
    with os.fdopen(fd, "rb") as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode):
            return set(), 0
        data = file.read(limit + 1)
    if len(data) > limit:
        return set(), 0
    # Decoded as os.walk decodes the names it finds, so a name that isn't UTF-8 matches too.
    return {path for path in os.fsdecode(data).split("\0") if path}, info.st_mtime_ns


def is_placeholder(path, info):
    """Whether it's what a sandbox puts at a name it protects: an empty file no one may write, or a link to /dev/null.
    list_files_there in factory/checks.sh leaves out the same."""
    if stat.S_ISLNK(info.st_mode):
        return os.readlink(path) == os.devnull
    return info.st_size == 0 and not info.st_mode & 0o222


def changed_after(tree, line):
    """The files in the worktree changed after line (nanoseconds), or None past the budget: the ones modified later, the
    ones the passing run's list names that are gone, and the ones it doesn't name that were made, moved in or renamed
    later, which only the change time shows for a file that kept its old modification time. A file on the list isn't
    judged by its change time, which a mode changed and changed back moves too. A git-ignored file the run wrote is left
    out while it's no newer than the list that names it."""
    deadline, seen, changed, there = time.monotonic() + BUDGET_SECONDS, 0, [], set()
    listed, _ = read_list(tree, FILES, FILES_LIMIT)
    ignored, ignored_at = read_list(tree, IGNORED, IGNORED_LIMIT)
    for folder, folders, files in os.walk(tree, followlinks=False):
        relative = os.path.relpath(folder, tree)
        relative = "" if relative == "." else relative
        # os.walk calls a link to a folder a folder, and it's a file here.
        links = [name for name in folders if os.path.islink(os.path.join(folder, name))]
        skipped = {name for name in folders if name in SKIPPED or os.path.join(relative, name) in SKIPPED_PATHS}
        folders[:] = [name for name in folders if name not in skipped and name not in links]
        for name in files + links:
            seen += 1
            path, full = os.path.join(relative, name), os.path.join(folder, name)
            try:
                info = os.lstat(full)
                if not (stat.S_ISREG(info.st_mode) or stat.S_ISLNK(info.st_mode)) or is_placeholder(full, info):
                    continue
            except OSError:
                continue
            there.add(path)
            if name in skipped or (path in ignored and info.st_mtime_ns <= ignored_at):
                continue
            changed_at = info.st_mtime_ns if path in listed else max(info.st_mtime_ns, info.st_ctime_ns)
            if changed_at > line:
                changed.append(path)
        if seen > BUDGET_ENTRIES or time.monotonic() > deadline:
            return None
    return changed + list(listed - there)


def is_doc(path):
    """Whether a pass of the documents covers a change of the file; list_earlier_code in factory/checks.sh
    tells documents the same way."""
    return path.endswith(".md") and ("/" not in path or path.startswith("docs/"))


def read_record(tree):
    """The record's kind and time, or None."""
    try:
        fd = os.open(os.path.join(tree, RECORD), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        return None
    with os.fdopen(fd, "rb") as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode):
            return None
        words = file.read(100).decode("ascii", "replace").split()
    return (words[0], info.st_mtime_ns) if words and words[0] in ("full", "docs") else None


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
        self.name = "".join(c for c in session if c.isalnum() or c in "-_")[:100] + ".json"
        self.data = {}
        try:
            fd = os.open(self.name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=self.dir_fd)
        except OSError:
            return
        with os.fdopen(fd, "rb") as file:
            info = os.fstat(file.fileno())
            # Only a plain file of the person's own with no other name: a planted link or pipe is ignored.
            if stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and info.st_uid == os.getuid():
                try:
                    data = json.loads(file.read(4096))
                    self.data = data if isinstance(data, dict) else {}
                except ValueError:
                    pass

    def save(self):
        """Writes a new file and renames it over the old name, so nothing planted at the name is written through."""
        temporary = f".{self.name}.{os.getpid()}.tmp"
        fd = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=self.dir_fd)
        with os.fdopen(fd, "w", encoding="utf-8") as file:
            json.dump(self.data, file)
        os.replace(temporary, self.name, src_dir_fd=self.dir_fd, dst_dir_fd=self.dir_fd)

    def clear_tries(self):
        if self.data.get("tries"):
            self.data["tries"] = 0
            self.save()
        return 0


def main():
    event = json.load(sys.stdin)
    session_id = str(event.get("session_id") or "")
    if not any(c.isalnum() for c in session_id):
        return 0
    try:
        state = State(session_id)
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
    if tree is None or any(not c.isprintable() or c in "`$'\"\\" for c in tree):
        return 0
    started = state.data.get("started") if isinstance(state.data.get("started"), int) else None
    record = read_record(tree)
    if record is None and started is None:
        return 0
    session = changed_after(tree, started) if started is not None else []
    if session is None:
        return 0
    session_docs = all(is_doc(p) for p in session)
    if record is not None:
        kind, line = record
        after = changed_after(tree, line)
        if after is None:
            return 0
        if not after and (kind == "full" or session_docs):
            return state.clear_tries()
        pending = after if kind == "full" else (after or session)
        docs = bool(pending) and all(is_doc(p) for p in pending) and (kind == "full" or session_docs)
    elif not session:
        return state.clear_tries()
    else:
        pending, docs = session, session_docs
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
