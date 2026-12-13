#!/usr/bin/env bash
# Opens the reapply of the Workshop's latest Release, when this repository is behind it: workshop_update.sh
#
# Run from the repository's root, on the commit the reapply branches from (workshop-update.yml runs it on main), with
# gh signed in (GH_TOKEN, and GH_REPO for this repository). It:
#
#   - reads the Workshop's repository (source) and the version applied from factory/workshop.json, and stops when
#     there's none (the Workshop isn't applied here), when the version is source's latest Release, or when a reapply
#     pull request is already open;
#   - opens the issue "Reapply the Workshop <tag>", or reuses the open one, and stops when the only one is closed: a
#     person declined that Release;
#   - labels the issue manual-run and reads the label back: GitHub drops a label the token may not set without a word,
#     so a run whose label didn't stick fails;
#   - clones source at the tag (WORKSHOP_URL in its place, for the tests), runs its reapply.sh on this repository on
#     the branch chore/<issue>-reapply-workshop, commits the result, pushes it, and opens its pull request;
#   - has that pull request also close each open manual-run issue that tracks source's issues (naming source#<n>) when
#     the tag delivers every one: closed as completed by a pull request whose merge commit the tag has. Anything
#     unclear leaves the issue open for a person.
#
# A reapply moves the repository to a Release the Workshop's own repository already checked, so the pull request gets
# auto-merge armed and merges itself once Checks pass; closing it and its issue holds the Release back. Exit 0 when it
# opened a pull request or had nothing to do, nonzero when any step fails.
set -euo pipefail

notice() { printf '::notice::%s\n' "$*"; }
warning() { printf '::warning::%s\n' "$*"; }

# Whether the Workshop's issue <n> was fixed at <tag>: closed as completed by a pull request in the Workshop's own
# repository whose merge commit the clone has at or before the tag. Anything unclear, a failed call included, is a no.
fixed_at() {
	local source="$1" clone="$2" tag="$3" n="$4" issue pr oid
	issue="$(gh issue view "$n" --repo "$source" --json state,stateReason,closedByPullRequestsReferences 2>/dev/null)" ||
		return 1
	jq -e '.state == "CLOSED" and .stateReason == "COMPLETED"' <<<"$issue" >/dev/null || return 1
	for pr in $(jq -r --arg source "$source" '.closedByPullRequestsReferences[]?
		| select((.repository.owner.login + "/" + .repository.name | ascii_downcase) == ($source | ascii_downcase))
		| .number' <<<"$issue"); do
		oid="$(gh pr view "$pr" --repo "$source" --json state,mergeCommit 2>/dev/null |
			jq -r 'select(.state == "MERGED") | .mergeCommit.oid // empty')" || continue
		[[ -n "$oid" ]] || continue
		git -C "$clone" merge-base --is-ancestor "$oid" "$tag" 2>/dev/null && return 0
	done
	return 1
}

# The open manual-run issues that track the Workshop's issues (naming <source>#<n> in their body) and that <tag>
# delivers, every named issue fixed at it: one "- Closes #<issue>, which tracked ..." line each. An issue naming none,
# or any not fixed at the tag, stays open for a person.
tracking_issues() {
	local source="$1" clone="$2" tag="$3" issues number refs ref fixed
	issues="$(gh issue list --state open --label manual-run --limit 200 --json number,body,labels)" || {
		warning "couldn't list the open manual-run issues, so the reapply closes no issue that tracks the Workshop's"
		return 0
	}
	# owner/repo#n, not preceded by what would make it part of a longer name or path.
	jq -r --arg source "$source" '.[]
		| select(any(.labels[]; .name == "manual-run"))
		| [.number, ([(.body // "") | scan("(?<![A-Za-z0-9_./-])([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)#([0-9]+)")
			| select((.[0] | ascii_downcase) == ($source | ascii_downcase)) | .[1] | tonumber] | unique | map(tostring)
			| join(" "))]
		| select(.[1] != "") | join(" ")' <<<"$issues" |
		while read -r number refs; do
			fixed=()
			for ref in $refs; do
				fixed_at "$source" "$clone" "$tag" "$ref" || continue 2
				fixed+=("$source#$ref")
			done
			printf -- '- Closes #%s, which tracked %s.\n' "$number" "$(join_and "${fixed[@]}")"
		done
}

# "a", "a and b", "a, b and c".
join_and() {
	local out="$1"
	shift
	while (($# > 1)); do
		out+=", $1"
		shift
	done
	if (($#)); then out+=" and $1"; fi
	printf '%s' "$out"
}

# reapply.sh replaces this file while it runs, and bash reads a script as it goes: the body is a function, read whole
# before any of it runs, and the call and exit are one group, read whole too, so nothing after the replacement is read.
main() {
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

	# The tag's issue: an open one is reused, and a closed one means a person declined this Release (a merged reapply moves
	# workshop.json to the tag, so it never gets here), so nothing is opened until the next Release.
	title="Reapply the Workshop $tag"
	issues="$(gh issue list --state all --search "\"$title\" in:title" --json number,title,state)"
	issue="$(jq -r --arg title "$title" '[.[] | select(.title == $title and .state == "OPEN")][0].number // empty' <<<"$issues")"
	declined="$(jq -r --arg title "$title" '[.[] | select(.title == $title)][0].number // empty' <<<"$issues")"
	if [[ -z "$issue" && -n "$declined" ]]; then
		notice "#$declined was closed, so $tag was declined: nothing is opened until the next Release"
		exit 0
	fi
	if [[ -z "$issue" ]]; then
		url="$(gh issue create --title "$title" \
			--body "The Workshop's Release $tag is out; this repository is on $version. The pull request that closes this reapplies it.")"
		issue="${url##*/}"
	fi
	gh issue edit "$issue" --add-label manual-run >/dev/null
	if ! gh issue view "$issue" --json labels | jq -r '.labels[].name' | grep -x manual-run >/dev/null; then
		echo "#$issue has no manual-run label after it was added: give RELEASE_PR_PAT read and write access to issues" >&2
		exit 1
	fi

	work="$(mktemp -d)"
	trap 'rm -rf "$work"' EXIT
	git clone -q --branch "$tag" "${WORKSHOP_URL:-https://github.com/$source.git}" "$work/workshop"
	branch="chore/$issue-reapply-workshop"
	git switch -q -c "$branch"
	"$work/workshop/reapply.sh" "$PWD" >"$work/reapply.out" 2>&1 || {
		cat "$work/reapply.out" >&2
		exit 1
	}
	delivered="$(tracking_issues "$source" "$work/workshop" "$tag")" || {
		warning "couldn't read the open manual-run issues, so the reapply closes no issue that tracks the Workshop's"
		delivered=""
	}
	git add -A
	git commit -q -m "chore(workshop): $title"
	# No reapply pull request is open, so a branch of this name on the origin is one an earlier run left: replace it.
	git push -q -f -u origin "$branch"

	{
		printf 'Closes #%s.\n\n' "$issue"
		printf 'Reapplies the Workshop from %s to %s.\n\n' "$version" "$tag"
		if [[ -n "$delivered" ]]; then
			printf '%s delivers what these issues tracked:\n\n%s\n\n' "$tag" "$delivered"
		fi
		printf 'Auto-merge is armed: this merges itself once Checks pass. Close it and its issue to stay on %s.\n\n' \
			"$version"
		printf 'What reapply.sh printed:\n\n```text\n'
		cat "$work/reapply.out"
		printf '```\n'
	} >"$work/body.md"
	gh pr create --base main --head "$branch" --title "chore(workshop): $title" --body-file "$work/body.md"
	gh pr merge "$branch" --auto --squash
}

{
	main "$@"
	exit
}
