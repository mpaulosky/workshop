#!/usr/bin/env bash
# Reapplies this clone's Workshop to a repository that applies it, and builds the result, so a change to the engine
# or owned.txt that breaks a target fails here before a Release, not in the target's reapply pull request:
#   tests/target.sh <owner/repo> [<dir>]
#
# It clones the repository's main into <dir> (a new temporary folder by default), reapplies this clone onto a branch
# there (reapply.sh --force, with no doctor), builds its .slnx and runs its Workshop.Tests.Repository, the target's
# own tests that use the engine's API and its config. On a failure it names the repository and each compiler error,
# as a GitHub annotation when it runs in Actions. The repository has to be public: it clones with no credentials.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if (($# < 1 || $# > 2)) || [[ ! "$1" =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]]; then
	echo "usage: tests/target.sh <owner/repo> [<dir>]" >&2
	exit 1
fi
repo="$1"
dir="${2:-$(mktemp -d)/target}"
log="$(mktemp)"

# Prints the repository and the step that failed, with each error line the step's output had, then exits 1.
fail() {
	local step="$1" line
	echo "tests/target.sh: $repo failed at $step" >&2
	grep -E ': error [A-Z]+[0-9]+|error:|failed|refuse' "$log" | sed "s#$dir/##g" | sort -u | head -30 |
		while IFS= read -r line; do
			# A target's output can't issue a workflow command through the annotation.
			line="${line//::/: :}"
			echo "  $line" >&2
			if [[ "${GITHUB_ACTIONS:-}" == true ]]; then
				echo "::error title=$repo ($step)::${line//$'\n'/ }"
			fi
		done
	exit 1
}

# The step's output is shown with workflow commands stopped, so a target's build can't issue one.
run() {
	local step="$1" token
	shift
	echo "==> $repo: $step"
	"$@" >"$log" 2>&1 || {
		token="target-$RANDOM$RANDOM"
		[[ "${GITHUB_ACTIONS:-}" == true ]] && echo "::stop-commands::$token"
		cat "$log"
		[[ "${GITHUB_ACTIONS:-}" == true ]] && echo "::$token::"
		fail "$step"
	}
}

run clone git clone -q --depth 1 "https://github.com/$repo.git" "$dir"
# With no GitHub origin, apply.sh makes no labels or settings on the real repository, wherever gh is signed in.
git -C "$dir" remote remove origin
git -C "$dir" checkout -q -b workshop-target-check
# From inside the clone, so the target's global.json picks the SDK, as it does in its own CI.
cd "$dir"
dir="$(pwd)"
run reapply env WORKSHOP_NO_DOCTOR=1 "$source_dir/reapply.sh" --force .
git add -A
git -c user.name=workshop -c user.email=workshop@localhost commit -q -m "Reapply the Workshop" --allow-empty

mapfile -t solutions < <(find . -maxdepth 1 -name '*.slnx' -printf '%f\n')
((${#solutions[@]} == 1)) || {
	echo "tests/target.sh: $repo has ${#solutions[@]} .slnx files at its root, not one" >&2
	exit 1
}
run build dotnet build "${solutions[0]}"
run "repository tests" dotnet test --project "factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj" \
	--no-build
echo "==> $repo: builds and passes its repository tests with this Workshop"
