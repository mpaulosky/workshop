#!/usr/bin/env bash
# Brings a repository the Workshop was applied to up to this clone's version, or to --version's tag:
#   reapply.sh [--dry-run] [--force] [--version <tag>] [--setup-github] <target>
#
# The same as apply.sh, which copies the owned files again, leaves the seeds the repository has and ends with the
# doctor's report, but it first checks that the target has factory/workshop.json, and says which version it's moving
# from. Every option but --force goes to apply.sh.
#
# It also refuses, before changing any file, while the target's repository has an open reapply pull request (a branch
# chore/<issue>-reapply-workshop): two reapplies at once change the same files. --force reapplies anyway, for a stale
# one a person means to replace. When gh is missing or can't reach GitHub, it says it couldn't check and carries on.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
force=false
args=()
for arg in "$@"; do
	if [[ "$arg" == --force ]]; then force=true; else args+=("$arg"); fi
done
if ((${#args[@]} == 0)); then
	echo "usage: reapply.sh [--dry-run] [--force] [--version <tag>] [--setup-github] <target>" >&2
	exit 1
fi
target="${args[-1]}"
record="$target/factory/workshop.json"
if [[ ! -f "$record" ]]; then
	echo "reapply.sh: $target has no factory/workshop.json, so the Workshop was never applied there: run apply.sh" >&2
	exit 1
fi

if [[ "$force" == false ]]; then
	# gh finds the repository from the target's remote, or GH_REPO when it's set.
	if ! command -v gh >/dev/null 2>&1; then
		echo "reapply.sh: gh isn't installed, so it couldn't check for an open reapply pull request" >&2
	elif ! open="$(cd "$target" && gh pr list --state open --json number,headRefName \
		--jq '[.[] | select(.headRefName | test("^chore/[0-9]+-reapply-workshop$")) | "#\(.number) (\(.headRefName))"]
			| join(", ")' 2>/dev/null)"; then
		echo "reapply.sh: gh couldn't list the open pull requests, so it couldn't check for an open reapply" >&2
	elif [[ -n "$open" ]]; then
		echo "reapply.sh: a reapply is already open in $target: $open." \
			"Merge or close it first, or run with --force to reapply anyway" >&2
		exit 1
	fi
fi

printf 'From %s (%s)\n' "$(jq -r '.version' "$record")" "$(jq -r '.commit[0:9]' "$record")"
exec "$source_dir/apply.sh" "${args[@]}"
