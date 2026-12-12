#!/usr/bin/env bash
# Opens the reapply of the Workshop's latest Release, when this repository is behind it: workshop_update.sh
#
# Run from the repository's root, on the commit the reapply branches from (workshop-update.yml runs it on main), with
# gh signed in (GH_TOKEN, and GH_REPO for this repository). It:
#
#   - reads the Workshop's repository (source) and the version applied from factory/workshop.json, and stops when
#     there's none (the Workshop isn't applied here), when the version is source's latest Release, or when a reapply
#     pull request is already open;
#   - opens the issue "Reapply the Workshop <tag>", labelled manual-run, or reuses the open one;
#   - clones source at the tag (WORKSHOP_URL in its place, for the tests), runs its reapply.sh on this repository on
#     the branch chore/<issue>-reapply-workshop, commits the result, pushes it, and opens its pull request.
#
# A reapply replaces the Gate that would judge it, so a person reviews and merges the pull request: auto-merge is
# never armed. Exit 0 when it opened a pull request or had nothing to do, nonzero when any step fails.
set -euo pipefail

notice() { printf '::notice::%s\n' "$*"; }

record=factory/workshop.json
if [[ ! -f "$record" ]]; then
	notice "no $record, so the Workshop isn't applied here"
	exit 0
fi
source="$(jq -r '.source' "$record")"
version="$(jq -r '.version' "$record")"

tag="$(gh release view --repo "$source" --json tagName --jq .tagName)"
if [[ "$tag" == "$version" ]]; then
	notice "on $tag, the latest Release of $source"
	exit 0
fi

open_pr="$(gh pr list --state open --json number,headRefName \
	--jq '.[] | select(.headRefName | test("^chore/[0-9]+-reapply-workshop$")) | .number' | head -n 1)"
if [[ -n "$open_pr" ]]; then
	notice "#$open_pr is an open reapply pull request: merge or close it first"
	exit 0
fi

title="Reapply the Workshop $tag"
issue="$(gh issue list --state open --search "\"$title\" in:title" --json number,title \
	--jq ".[] | select(.title == \"$title\") | .number" | head -n 1)"
if [[ -z "$issue" ]]; then
	url="$(gh issue create --title "$title" --label manual-run \
		--body "The Workshop's Release $tag is out; this repository is on $version. The pull request that closes this reapplies it.")"
	issue="${url##*/}"
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
git clone -q --branch "$tag" "${WORKSHOP_URL:-https://github.com/$source.git}" "$work/workshop" 2>/dev/null
branch="chore/$issue-reapply-workshop"
git switch -q -c "$branch"
"$work/workshop/reapply.sh" "$PWD" >"$work/reapply.out" 2>&1 || {
	cat "$work/reapply.out" >&2
	exit 1
}
git add -A
git commit -q -m "chore(workshop): $title"
git push -q -u origin "$branch"

{
	printf 'Closes #%s.\n\n' "$issue"
	printf 'Reapplies the Workshop from %s to %s.\n\n' "$version" "$tag"
	printf 'A reapply replaces the Gate that would judge it, so a person reviews and merges this: auto-merge is not armed.\n\n'
	printf 'What reapply.sh printed:\n\n```text\n'
	cat "$work/reapply.out"
	printf '```\n'
} >"$work/body.md"
gh pr create --base main --head "$branch" --title "chore(workshop): $title" --body-file "$work/body.md"
