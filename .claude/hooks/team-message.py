#!/usr/bin/env python3
"""Lets SendMessage reach only a team's members: a job's teammate or the team's lead.

A PreToolUse hook on SendMessage (.claude/settings.json wires it; apply.sh merges it into a target's). A session
starts agents and never messages them afterwards: a reviewer whose answer is cut off is started again with a prompt
asking for a compact answer. /workshop run --team needs SendMessage all the same, between its lead and each job's
teammate, `job-<n>`, which sends the builder's answer back to `team-lead`. So a message to `job-<n>` or `team-lead`
runs, and one to any other recipient (an agent's id, a reviewer, a broadcast), with no recipient, or that the hook
can't read, is refused with exit code 2 and a reason on stderr. Any other tool runs.

Only the lead may reach a `job-<n>`: a call whose input names an agent (`agent_type` or `agent_id`, which Claude Code
adds when the hook fires in a subagent or a teammate) may reach only `team-lead`, so one job's teammate can't steer
another's. A teammate in its own pane whose input names no agent looks like the lead, and the hook can't tell them
apart: Claude Code's team config names a `leadSessionId`, but it often isn't the lead's own session id, so it can't
tell them apart either. Any session may also name an agent `job-<n>` and keep messaging it, so the hook keeps #194's
rule as a habit, not as a boundary. Anything the hook doesn't expect refuses the message, and the settings run it with
`|| exit 2`, so a hook that can't start refuses it too.
"""

import json
import re
import sys

JOB = re.compile(r"job-[1-9][0-9]*")
LEAD = "team-lead"
REASON = (
    "SendMessage reaches only a team's members: the lead may message a job's teammate (job-<n>), and anyone the "
    "team's lead (team-lead). To have another agent go on, start a fresh agent with a prompt that says what to do, as "
    "the Workshop does for a reviewer whose answer was cut off."
)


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
        if not caller:
            return None
        return f"SendMessage to {json.dumps(to)} from {json.dumps(str(caller))} refused: only the lead messages a job."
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
