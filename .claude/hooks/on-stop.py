#!/usr/bin/env python3
"""Sends Claude back to run the checks when a worktree it changed hasn't passed them since.

A SessionStart and Stop hook (.claude/settings.json wires both; apply.sh merges them into a target's). It runs no
program at all, git included. Hooks run outside the sandbox, and a sandboxed command can write factory/checks.sh, the
build files, .gitattributes and .git/config, through which git runs commands of the repository's choosing (filters,
fsmonitor, a promisor remote's fetch). So it reads files and their modification times itself, and nothing else.

A passing factory/checks.sh writes TestResults/checks-passed, "full" or "docs" (a --docs run), timed at the moment the
run started. The worktree changed after it when a file or folder in it was modified later; a folder stands in for what
was removed from it. Build output, packages, test results and git's own folder are skipped (SKIPPED), and so is a folder
change that their own creation explains. So is a git-ignored file or folder the run wrote, such as a build's generated
CSS, while it's as the run left it: the run lists them in TestResults/checks-ignored, since git, which this hook doesn't
run, judges what's ignored. That list is written as the run passes, so its time marks the run's end: a folder last
changed between the run's start and its end is the run's own, such as one a build step created and removed a temporary
file in, and isn't counted, though the files in it still are. So a file deleted during a passing run doesn't send Claude
back; the pre-push hook and CI still run the checks. With no record, the session's start, which this hook notes at
SessionStart, is the line, so a session that changed nothing isn't sent back; a worktree made during the session looks
changed, so its first stop asks for the checks. Then it exits 2 telling Claude to run the checks itself, in its own
sandboxed shell. A "docs" record covers a session that changed only Markdown at the root or under docs/; a "full" record
covers everything before it.

The record is the worktree's to write, so a forged one, or a change made with its old modification time kept, only lets
Claude stop early: the pre-push hook and CI run the checks again, and they decide. It acts only in a linked worktree of
the project's own repository, which it tells from git's own records (the worktree's .git file, and the commondir and
gitdir files in the repository's worktrees/ folder); the main checkout is other sessions'. A worktree whose path holds a
quote, a backtick, a $ or a backslash is left alone, since its path goes into the command Claude is told to run. The
hook itself runs from the project's .claude/hooks, which the project's settings keep sandboxed commands from writing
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


def read_ignored(tree):
    """The git-ignored paths the passing run listed, and the list's time, or an empty set; a folder's path ends in /."""
    try:
        fd = os.open(os.path.join(tree, IGNORED), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        return set(), 0
    with os.fdopen(fd, "rb") as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_size > IGNORED_LIMIT:
            return set(), 0
        text = file.read(IGNORED_LIMIT).decode("utf-8", "surrogateescape")
    return {path for path in text.split("\0") if path}, info.st_mtime_ns


def changed_after(tree, line, run_end=0):
    """The paths in the worktree modified after line (nanoseconds); a folder's path ends in /. None past the budget.
    A git-ignored path the passing run listed is left out while it's no newer than the list. With run_end, the end of
    the passing run that started at line, a folder last changed during the run is the run's own and is left out too;
    the files in it are still judged on their own."""
    deadline, seen, changed = time.monotonic() + BUDGET_SECONDS, 0, []
    ignored, listed_at = read_ignored(tree)

    def as_listed(path, info):
        return path in ignored and info.st_mtime_ns <= listed_at
    for folder, folders, files in os.walk(tree, followlinks=False):
        relative = os.path.relpath(folder, tree)
        relative = "" if relative == "." else relative
        skipped = [name for name in folders if name in SKIPPED or os.path.join(relative, name) in SKIPPED_PATHS]
        folders[:] = [name for name in folders if name not in skipped]
        try:
            folder_info = os.lstat(folder)
        except OSError:
            continue
        folder_time = folder_info.st_mtime_ns
        if folder_time > line and folder_time > run_end and not as_listed(relative + "/", folder_info):
            # Creating a skipped folder (obj/, TestResults/), or a listed file or folder, touches its parent; that's no
            # change to the code.
            explained = 0
            for name in skipped + [name for name in folders + files if os.path.join(relative, name) in ignored or
                                   os.path.join(relative, name) + "/" in ignored]:
                try:
                    info = os.lstat(os.path.join(folder, name))
                except OSError:
                    continue
                if name in skipped or info.st_mtime_ns <= listed_at:
                    explained = max(explained, info.st_ctime_ns)
            if explained < folder_time:
                changed.append(relative + "/")
        for name in files:
            seen += 1
            path = os.path.join(relative, name)
            try:
                info = os.lstat(os.path.join(folder, name))
            except OSError:
                continue
            if info.st_mtime_ns > line and not as_listed(path, info):
                changed.append(path)
        if seen > BUDGET_ENTRIES or time.monotonic() > deadline:
            return None
    return changed


def is_doc(path):
    if path.startswith("docs/") and path.endswith("/"):
        return True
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
        # The list is written as the run passes, so its time is the run's end; checks-passed holds its start.
        after = changed_after(tree, line, read_ignored(tree)[1])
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
