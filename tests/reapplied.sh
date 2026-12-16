#!/usr/bin/env bash
# Says whether a change touches what a reapply copies, so CI's Targets check builds the targets only then:
#   git diff --no-renames --name-only <base> HEAD | tests/reapplied.sh
#
# It reads the changed paths, one a line, and prints each one a reapply copies or that decides what it copies: a path
# owned.txt lists (a line ending in / is a folder), owned.txt and retired.txt themselves, templates/, apply.sh,
# reapply.sh, .claude/settings.json, whose hooks a reapply merges, and the check's own files. It exits 0 when it
# printed any, and 1 when it printed none.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
mapfile -t reapplied < <(grep -v '^\s*\(#\|$\)' "$source_dir/owned.txt")
reapplied+=(owned.txt retired.txt templates/ apply.sh reapply.sh .claude/settings.json tests/target.sh
	tests/reapplied.sh .github/workflows/ci.yml)

found=1
while IFS= read -r file; do
	[[ -n "$file" ]] || continue
	for path in "${reapplied[@]}"; do
		if [[ "$file" == "$path" || ("$path" == */ && "$file" == "$path"*) ]]; then
			echo "$file"
			found=0
			break
		fi
	done
done
exit "$found"
