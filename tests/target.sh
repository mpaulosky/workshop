#!/usr/bin/env bash
# Reapplies this clone's Workshop to a repository that applies it, and builds the result, so a change to the engine
# or owned.txt that breaks a target fails here before a Release, not in the target's reapply pull request:
#   tests/target.sh <owner/repo> [<dir>]
#
# It clones the repository's main into <dir> (a new temporary folder by default, which it removes as it exits), or
# takes the clone already there, reapplies this clone onto a branch in it (reapply.sh --force, with no doctor), builds
# its .slnx and runs its Workshop.Tests.Repository, the target's own tests that use the engine's API and its config.
# It removes the clone's origin first, so apply.sh makes no labels or settings on the real repository. On a failure it
# names the repository, the step and each error line, as GitHub annotations when it runs in Actions. Cloning needs
# the repository public.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if (($# < 1 || $# > 2)) || [[ ! "$1" =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]]; then
	echo "usage: tests/target.sh <owner/repo> [<dir>]" >&2
	exit 1
fi
repo="$1"
log="$(realpath "$(mktemp)")"
# The folder it made, removed with the log however it exits, so runs don't fill $TMPDIR; a <dir> it was given is kept.
# Both are absolute, as the script changes folder before it exits.
made=""
trap 'rm -rf -- "$log" ${made:+"$made"}' EXIT
if (($# == 2)); then
	dir="$2"
else
	made="$(realpath "$(mktemp -d)")"
	dir="$made/target"
fi

# Writes a line as an annotation when it runs in Actions. A target's output can't issue a workflow command through it.
annotate() {
	[[ "${GITHUB_ACTIONS:-}" == true ]] || return 0
	local line="${2//::/: :}"
	echo "::error title=$repo ($1)::${line//$'\n'/ }"
}

# Names the repository and the step that failed, with each error line the step's output had, then exits 1.
fail() {
	local step="$1" line
	echo "tests/target.sh: $repo failed at $step" >&2
	annotate "$step" "$repo failed at $step"
	{ grep -E '^(apply|reapply)\.sh:|: error( [A-Z]+[0-9]+)? *:|error:|failed|refuse' "$log" || true; } |
		sed "s#$dir/##g" | sort -u | head -30 |
		while IFS= read -r line; do
			echo "  ${line//::/: :}" >&2
			annotate "$step" "$line"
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

if [[ ! -d "$dir/.git" ]]; then
	run clone git clone -q --depth 1 "https://github.com/$repo.git" "$dir"
fi
# From inside the clone, so the target's global.json picks the SDK, as it does in its own CI.
cd "$dir"
dir="$(pwd)"
if git remote get-url origin >/dev/null 2>&1; then
	git remote remove origin
fi
git checkout -q -b "workshop-target-check-$$"
run reapply env WORKSHOP_NO_DOCTOR=1 "$source_dir/reapply.sh" --force .
git add -A
git -c user.name=workshop -c user.email=workshop@localhost commit -q -m "Reapply the Workshop" --allow-empty

# apply.sh refused at the reapply unless the root has exactly one .slnx.
mapfile -t solutions < <(find . -maxdepth 1 -name '*.slnx' -printf '%f\n')
# A repository with Node tools installs them first, as its checks.sh does: a build can run them, as for Tailwind.
if [[ -f package.json ]]; then
	run "pnpm install" pnpm install --frozen-lockfile
fi
run build dotnet build "${solutions[0]}"
tests="factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj"
run "repository tests" dotnet test --project "$tests" --no-build
echo "==> $repo: builds and passes its repository tests with this Workshop"
