#!/usr/bin/env python3
"""Lets SendMessage reach only a team's members: a job's teammate or the team's lead.

A PreToolUse hook on SendMessage (.claude/settings.json wires it; apply.sh merges it into a target's). A session
starts agents and never messages them afterwards: a reviewer whose answer is cut off is started again with a prompt
asking for a compact answer. /workshop run --team needs SendMessage all the same, between its lead and each job's
teammate, `job-<n>`, which sends the builder's answer back to `team-lead`. So a message to `job-<n>` or `team-lead`
runs, and one to any other recipient (an agent's id, a reviewer, a broadcast), with no recipient, or that the hook
can't read, is refused with exit code 2 and a reason on stderr. Any other tool runs.
"""

import json
import re
import sys

MEMBER = re.compile(r"job-[1-9][0-9]*|team-lead")
REASON = (
    "SendMessage reaches only a team's members, a job's teammate (job-<n>) or the team's lead (team-lead). "
    "To have another agent go on, start a fresh agent with a prompt that says what to do, as the Workshop does for "
    "a reviewer whose answer was cut off."
)


def main():
    try:
        event = json.load(sys.stdin)
    except (json.JSONDecodeError, UnicodeDecodeError):
        print("SendMessage refused: the hook couldn't read the tool call. " + REASON, file=sys.stderr)
        return 2
    if not isinstance(event, dict) or event.get("tool_name") != "SendMessage":
        return 0
    tool_input = event.get("tool_input")
    to = tool_input.get("to") if isinstance(tool_input, dict) else None
    if isinstance(to, str) and MEMBER.fullmatch(to):
        return 0
    print(f"SendMessage to {json.dumps(to)} refused. " + REASON, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main())
