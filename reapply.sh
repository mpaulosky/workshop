#!/usr/bin/env bash
# Brings a repository the Workshop was applied to up to this clone's version: reapply.sh [--dry-run] <target>
#
# The same as apply.sh, which copies the owned files again and leaves the seeds the repository has, but it first
# checks that the target has factory/workshop.json, and says which version it's moving from.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
target="${*: -1}"
record="$target/factory/workshop.json"
if [[ ! -f "$record" ]]; then
	echo "reapply.sh: $target has no factory/workshop.json, so the Workshop was never applied there: run apply.sh" >&2
	exit 1
fi
printf 'From %s (%s)\n' "$(jq -r '.version' "$record")" "$(jq -r '.commit[0:9]' "$record")"
exec "$source_dir/apply.sh" "$@"
