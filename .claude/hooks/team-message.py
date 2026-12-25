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
`claude/versions/<version>`, is the lead's Claude: the walk stops there and the message runs, whatever runs above it.

Any other walk is undecided: one that can't read a process's command line or parent, that reads an empty command line,
or that reaches the top of the tree, or a process it has already read, before it finds a Claude. Its message to a
`job-<n>` is refused, with a reason that says the sender couldn't be identified, since a pane teammate whose input
names no agent would otherwise pass for the lead. So team mode doesn't work on a machine without `/proc`, where no
sender can be identified. A message to `team-lead` never asks the walk.

One thing is left of the gap: the two flags are undocumented, seen on Claude Code 2.1.355, so a release that renames
them brings the gap back. Claude Code's team config names a `leadSessionId`, but it often isn't the lead's own session
id, so it can't tell the two apart. Any session may also name an agent `job-<n>` and keep messaging it, so the hook
keeps #194's rule as a habit, not as a boundary.

The tree's root and the process the walk starts at are fixed below, and nothing a caller sets can change them: a test
loads this file as a module and sets them there. Anything else the hook doesn't expect refuses the message, and the
settings run it with `|| exit 2`, so a hook that can't start refuses it too.
"""

import json
import os
import re
import sys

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


# The walk's answers. Only the lead's lets a message reach a job.
LEAD_CLAUDE = "lead"
TEAMMATE_CLAUDE = "teammate"
UNDECIDED = "undecided"


def launching_claude():
    """Whose Claude process launched the hook: the lead's, a teammate's, or undecided wherever the walk can't tell."""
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
                return UNDECIDED
            for flag in TEAMMATE_FLAGS:
                if any(argument == flag or argument.startswith(flag + b"=") for argument in arguments):
                    return TEAMMATE_CLAUDE
            if CLAUDE.fullmatch(arguments[0]):
                return LEAD_CLAUDE
            with open(os.path.join(ROOT, str(pid), "status"), "rb") as file:
                parents = [line.split()[1] for line in file.read().splitlines() if line.startswith(b"PPid:")]
            pid = int(parents[0])
    except Exception:  # a process that can't be read: its Claude could be a teammate's, so it never counts as a lead's
        pass
    return UNDECIDED  # also the top of the tree, or a process already read, with no Claude found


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
            launcher = launching_claude()
            if launcher == LEAD_CLAUDE:
                return None
            if launcher != TEAMMATE_CLAUDE:
                return (
                    f"SendMessage to {json.dumps(to)} refused: the sender couldn't be identified, and only the lead "
                    "messages a job."
                )
            sender = "a teammate"
        return f"SendMessage to {json.dumps(to)} from {sender} refused: only the lead messages a job."
    return f"SendMessage to {json.dumps(to)} refused."


def main():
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
