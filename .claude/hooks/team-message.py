#!/usr/bin/env python3
"""Lets SendMessage reach only a team's members: a job's teammate or the team's lead.

A PreToolUse hook on SendMessage (.claude/settings.json wires it; apply.sh merges it into a target's). A session starts
agents and never messages them afterwards: a reviewer whose answer is cut off is started again with a prompt asking for
a compact answer. /workshop run --team needs SendMessage all the same, between its lead and each job's teammate,
`job-<n>`, the builder itself, which sends its answer back to `team-lead`. So a message to `job-<n>` or `team-lead`
runs, and one to any other recipient (an agent's id, a reviewer, a broadcast), with no recipient, or that the hook can't
read, is refused with exit code 2 and a reason on stderr. Any other tool runs.

Only the lead may reach a `job-<n>`: a call whose input names an agent (`agent_type` or `agent_id`, which Claude Code
adds when the hook fires in a subagent or a teammate) may reach only `team-lead`, so one job's teammate can't steer
another's. A teammate in its own pane may fire the hook with an input that names no agent, so for a message to a
`job-<n>` the hook also finds the Claude process that launched it. It walks up from its own parent, one parent at a
time, reading each process's command line and parent from `/proc`. A process with `--agent-name` or
`--parent-session-id` as a whole argument, or as the start of one that goes on with `=`, is a teammate's, and the
message is refused. A process without them whose program is named `claude`, or is a path ending in
`claude/versions/<version>`, is the nearest Claude: the walk stops there, whatever runs above it, and the message runs
only when that Claude is a recorded lead.

The lead is recognised by its own record: for a message to a `job-<n>` whose input names no agent, the nearest Claude
above the hook must match a record by its process id and its start time from `/proc`. The lead writes it at the start of
each run, by running this file with `--record` as its only argument, outside the sandbox: that records the nearest
Claude above the command, unless it's a teammate's, prints `RECORDED <pid>` and exits 0, or exits 1 with a reason. Each
lead has a file of its own, named by its process id, in `~/.cache/workshop-team-leads/<repository>/`, where sandboxed
commands can't write, and recording removes the files of processes that are gone. A record that's missing, can't be read
or gives another start time doesn't count, and the refusal says that the sender isn't a recorded lead.

Any other walk is undecided: one that can't read a process's command line or parent, that reads an empty command line,
or that reaches the top of the tree, or a process it has already read, before it finds a Claude. Its message to a
`job-<n>` is refused, with a reason that says the sender couldn't be identified. So team mode doesn't work on a machine without `/proc`, where no
sender can be identified. A message to `team-lead` never asks the walk or a record.

The flags `--agent-name` and `--parent-session-id` stay as a second refusal, so a release that renames them doesn't make
a teammate the lead. They are undocumented, seen on Claude Code 2.1.355. Claude Code's team config names a
`leadSessionId`, but it often isn't the lead's own session id, so it can't tell the two apart. The records guard against
mistakes and aren't a hard boundary, since a Claude allowed to run a command outside the sandbox could record itself.
Any recorded lead may also name an agent `job-<n>` and keep messaging it, so the hook keeps #194's rule as a habit, not
as a boundary.

The tree's root and the process the walk starts at are fixed below, and nothing a caller sets can change them: a test
loads this file as a module and sets them there. Only `HOME` moves the records. Anything else the hook doesn't expect refuses the message, and the
settings run it with `|| exit 2`, so a hook that can't start refuses it too.
"""

import json
import os
import re
import stat
import sys
import tempfile

JOB = re.compile(r"job-[1-9][0-9]*")
LEAD = "team-lead"
REASON = (
    "SendMessage reaches only a team's members: the lead may message a job's teammate (job-<n>), and anyone the "
    "team's lead (team-lead). To have another agent go on, start a fresh agent with a prompt that says what to do, as "
    "the Workshop does for a reviewer whose answer was cut off."
)

# Where the processes are read, and the process the walk starts at: the hook's parent, so its own arguments never count.
ROOT = "/proc"
START = os.getppid()
TEAMMATE_FLAGS = (b"--agent-name", b"--parent-session-id")
CLAUDE = re.compile(rb"(?:.*/)?claude(?:/versions/[^/]+)?", re.DOTALL)


# A process id as a record's file is named, and a whole record: the process id and the start time.
PID = re.compile(r"[1-9][0-9]*")
RECORD = re.compile(rb"([1-9][0-9]*) ([0-9]+)\n")

# The walk's answers. Only a plain Claude, one with no teammate's flag, can be a lead, and only its record says it is.
PLAIN_CLAUDE = "plain"
TEAMMATE_CLAUDE = "teammate"
UNDECIDED = "undecided"


def launching_claude():
    """Which Claude launched the hook, a plain one or a teammate's, and its process id, or undecided and None."""
    try:
        seen = set()
        pid = START
        while pid > 0 and pid not in seen:
            seen.add(pid)
            with open(os.path.join(ROOT, str(pid), "cmdline"), "rb") as file:
                arguments = file.read().split(b"\0")
            if arguments[-1] == b"":
                arguments.pop()  # each argument ends with a NUL
            if not arguments:
                return UNDECIDED, None
            for flag in TEAMMATE_FLAGS:
                if any(argument == flag or argument.startswith(flag + b"=") for argument in arguments):
                    return TEAMMATE_CLAUDE, pid
            if CLAUDE.fullmatch(arguments[0]):
                return PLAIN_CLAUDE, pid
            with open(os.path.join(ROOT, str(pid), "status"), "rb") as file:
                parents = [line.split()[1] for line in file.read().splitlines() if line.startswith(b"PPid:")]
            pid = int(parents[0])
    except Exception:  # a process that can't be read: its Claude could be a teammate's, so it never counts as a lead's
        pass
    return UNDECIDED, None  # also the top of the tree, or a process already read, with no Claude found


def start_time(pid):
    """When a process started, as the digits `/proc` gives, or None when it can't be read."""
    try:
        with open(os.path.join(ROOT, str(pid), "stat"), "rb") as file:
            line = file.read()
        # The second field is the program's name in brackets, which may hold spaces and brackets itself, so the fields
        # are counted from the last bracket: the start time is the 22nd of the line, the 20th after the name.
        value = line[line.rindex(b")") + 1 :].split()[19]
        return value if re.fullmatch(rb"[0-9]+", value) else None
    except (OSError, ValueError, IndexError):
        return None


def record_folders():
    """The folders down to this repository's records, outermost first, or None when the home folder gives none."""
    home = os.path.expanduser("~")
    if not os.path.isabs(home) or not home.strip("/"):  # a blank HOME comes back as "/"
        return None
    # Three folders up from this file, wherever a link to it stands: the one that holds its .claude.
    checkout = os.path.dirname(os.path.dirname(os.path.dirname(os.path.realpath(__file__))))
    folders = [home]
    for name in (".cache", "workshop-team-leads", os.path.basename(checkout)):
        folders.append(os.path.join(folders[-1], name))
    return folders[1:]


def recorded_start(folder, pid):
    """The start time in a process's record, or None when there is no valid record of that process."""
    try:
        # Never through a link, and never waiting for a named pipe's writer.
        descriptor = os.open(os.path.join(folder, str(pid)), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
        with open(descriptor, "rb") as file:
            if not stat.S_ISREG(os.fstat(descriptor).st_mode):
                return None
            record = RECORD.fullmatch(file.read())
        return record[2] if record and record[1] == str(pid).encode() else None
    except OSError:
        return None


def is_recorded_lead(pid):
    folders = record_folders()
    start = start_time(pid)
    return folders is not None and start is not None and recorded_start(folders[-1], pid) == start


def is_gone(folder, pid):
    """Whether the process a record names has ended: no process has its id, or one that started at another time."""
    try:
        os.stat(os.path.join(ROOT, pid))
    except FileNotFoundError:
        return True
    start = start_time(pid)
    recorded = recorded_start(folder, pid)
    return start is not None and recorded is not None and recorded != start


def remove_gone_records(folder):
    """Removes what it can: another lead may be removing the same files, and one that stays does no harm."""
    try:
        names = os.listdir(folder)
    except OSError:
        return
    for name in names:
        try:
            if PID.fullmatch(name) and is_gone(folder, name):
                os.unlink(os.path.join(folder, name))
        except OSError:
            pass


def write_record(folder, pid, start):
    """Puts the record in place whole, replacing what stands at its name, a link itself and not what it leads to."""
    descriptor, new = tempfile.mkstemp(prefix=".new-", dir=folder)
    try:
        with open(descriptor, "wb") as file:
            file.write(b"%d %s\n" % (pid, start))
        os.replace(new, os.path.join(folder, str(pid)))
    except BaseException:
        os.unlink(new)
        raise


def record_lead():
    """Records the Claude that launched the hook as a lead. Returns its process id and None, or None and the reason."""
    launcher, pid = launching_claude()
    if launcher == TEAMMATE_CLAUDE:
        return None, "the Claude above this command is a teammate's."
    if launcher != PLAIN_CLAUDE:
        return None, "no Claude could be identified above this command."
    start = start_time(pid)
    if start is None:
        return None, f"the start time of process {pid} can't be read."
    folders = record_folders()
    if folders is None:
        return None, "HOME is blank or isn't a full path."
    for folder in folders:
        try:
            os.mkdir(folder, 0o700)
        except FileExistsError:
            pass
    write_record(folders[-1], pid, start)
    remove_gone_records(folders[-1])
    return pid, None


def refusal(event):
    """None to let the call run, or why it's refused."""
    if not isinstance(event, dict) or event.get("tool_name") != "SendMessage":
        return None
    tool_input = event.get("tool_input")
    to = tool_input.get("to") if isinstance(tool_input, dict) else None
    if not isinstance(to, str):
        return f"SendMessage to {json.dumps(to)} refused."
    if to == LEAD:
        return None
    if JOB.fullmatch(to):
        caller = event.get("agent_type") or event.get("agent_id")
        if caller:
            sender = json.dumps(str(caller))
        else:
            launcher, pid = launching_claude()
            if launcher == PLAIN_CLAUDE:
                if is_recorded_lead(pid):
                    return None
                return (
                    f"SendMessage to {json.dumps(to)} refused: the sender isn't a recorded lead, and only the lead "
                    "messages a job."
                )
            if launcher != TEAMMATE_CLAUDE:
                return (
                    f"SendMessage to {json.dumps(to)} refused: the sender couldn't be identified, and only the lead "
                    "messages a job."
                )
            sender = "a teammate"
        return f"SendMessage to {json.dumps(to)} from {sender} refused: only the lead messages a job."
    return f"SendMessage to {json.dumps(to)} refused."


def record():
    try:
        pid, reason = record_lead()
    except Exception as error:  # the lead starts no teammate without a record, so it's told why there is none
        pid, reason = None, f"{type(error).__name__}: {error}"
    if reason is not None:
        print(f"The lead isn't recorded: {reason}", file=sys.stderr)
        return 1
    print(f"RECORDED {pid}")
    return 0


def main():
    if sys.argv[1:] == ["--record"]:
        return record()
    try:
        reason = refusal(json.load(sys.stdin))
    except BaseException as error:  # anything unexpected refuses: the hook stands in for a deny rule
        reason = f"SendMessage refused: the hook couldn't judge the call ({type(error).__name__})."
    if reason is None:
        return 0
    print(f"{reason} {REASON}", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
