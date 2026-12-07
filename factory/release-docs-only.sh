#!/usr/bin/env bash
# Exits 0 when every file named on stdin, one a line, is one the release workflow writes, and 1 otherwise or when
# stdin names none. CI then runs only the lints (docs/plans/releases.md).
set -euo pipefail

result=1
while IFS= read -r file || [[ -n "$file" ]]; do
	[[ -n "$file" ]] || continue
	case "$file" in
	README.md | docs/index.html) ;;
	docs/blogs/*/*) exit 1 ;;
	docs/blogs/*.md) ;;
	*) exit 1 ;;
	esac
	result=0
done
exit "$result"
