#!/usr/bin/env python3
"""Warns the person when the temporary folder is nearly full.

A SessionStart hook, and a PreToolUse hook on Bash (.claude/settings.json wires both; apply.sh merges them into a
target's). When $TMPDIR or /tmp has less than 2 GB free, command output starts to disappear without a word, so it shows
the person a warning naming the folder and its largest entries, by what they take on disk, for them to choose what to
delete. Each entry gets an even share of 2 seconds to be sized, and one it couldn't finish shows as "at least". It only
warns: it never deletes, never blocks the call, and exits 0 whatever happens. WORKSHOP_TEMP_FREE_BYTES stands in for
the disk's free space, for its tests.
"""

import json
import os
import sys
import time

THRESHOLD = 2 * 1024**3
LARGEST = 5
SIZING_SECONDS = 2.0
NAME_LENGTH = 80


def shown(text, limit=None):
    """text as the warning shows it: anyone can name a file in /tmp, so each character that doesn't print is a ?, and a
    name past the limit is cut short."""
    text = "".join(c if c.isprintable() else "?" for c in text)
    return text if limit is None or len(text) <= limit else text[: limit - 1] + "…"


def human(size):
    for unit in ("B", "KB", "MB", "GB"):
        if size < 1024 or unit == "GB":
            return f"{size:.0f} {unit}" if unit == "B" else f"{size:.1f} {unit}"
        size /= 1024
    return f"{size:.1f} GB"


def free_bytes(folder):
    injected = os.environ.get("WORKSHOP_TEMP_FREE_BYTES")
    if injected is not None:
        return int(injected)
    stat = os.statvfs(folder)
    return stat.f_bavail * stat.f_frsize


def disk_size(stat):
    return stat.st_blocks * 512


def size_of(path, deadline):
    """What path takes on disk, and whether it was all counted before the deadline; links aren't followed."""
    if not os.path.isdir(path) or os.path.islink(path):
        return disk_size(os.lstat(path)), True
    total = 0
    for root, _, files in os.walk(path, onerror=lambda _: None):
        for name in files:
            try:
                total += disk_size(os.lstat(os.path.join(root, name)))
            except OSError:
                pass
        if time.monotonic() > deadline:
            return total, False
    return total, True


def largest(folder):
    """The folder's largest entries, each given an even share of what's left of the sizing time."""
    try:
        entries = os.listdir(folder)
    except OSError:
        return []
    end, sizes = time.monotonic() + SIZING_SECONDS, []
    for left, name in zip(range(len(entries), 0, -1), entries):
        now = time.monotonic()
        try:
            size, whole = size_of(os.path.join(folder, name), now + max(end - now, 0) / left)
        except OSError:
            continue
        sizes.append((size, whole, name))
    return sorted(sizes, reverse=True)[:LARGEST]


def warning():
    folders, seen = [], set()
    for folder in (os.environ.get("TMPDIR"), "/tmp"):
        if folder and os.path.isdir(folder) and os.path.realpath(folder) not in seen:
            seen.add(os.path.realpath(folder))
            folders.append(folder)
    lines = []
    for folder in folders:
        free = free_bytes(folder)
        if free >= THRESHOLD:
            continue
        lines.append(f"{shown(folder)} is nearly full: {human(free)} free. Command output may start to disappear.")
        for size, whole, name in largest(folder):
            amount = human(size) if whole else f"at least {human(size)}"
            lines.append(f"  {amount}  {os.path.join(shown(folder), shown(name, NAME_LENGTH))}")
    if lines:
        lines.append("Nothing was deleted; choose what to remove.")
    return "\n".join(lines)


def main():
    try:
        sys.stdin.read()
        message = warning()
    except Exception:  # a warning that fails mustn't stop the call
        return 0
    if message:
        print(json.dumps({"systemMessage": message}))
    return 0


if __name__ == "__main__":
    sys.exit(main())
