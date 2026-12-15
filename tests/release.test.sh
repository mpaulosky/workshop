#!/usr/bin/env bash
# Tests the release cadence: the shell of release.yml's and ci.yml's steps that pick what a run releases, run against
# stand-ins for gh and dotnet, then the blog post writer (release_post.test.cs) on made-up pull requests.
#
#   tests/release.test.sh
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
passes=0

pass() { passes=$((passes + 1)); }
fail() {
	failures=$((failures + 1))
	printf 'FAIL: %s\n' "$*" >&2
}
equals() {
	local name="$1" expected="$2" actual="$3"
	if [[ "$expected" == "$actual" ]]; then pass; else fail "$name: expected [$expected], got [$actual]"; fi
}

# The `run` script of the step in a workflow whose id or name is given, as GitHub runs it.
step_script() {
	python3 - "$1" "$2" <<'PY'
import sys, yaml
workflow, wanted = sys.argv[1], sys.argv[2]
for job in yaml.safe_load(open(workflow))["jobs"].values():
    for step in job.get("steps", []):
        if wanted in (step.get("id"), step.get("name")):
            print(step["run"])
            sys.exit(0)
sys.exit(f"no step {wanted} in {workflow}")
PY
}

# --- ci.yml's "Check the milestone" --------------------------------------------------------------------------------

for ci in .github/workflows/ci.yml templates/.github/workflows/ci.yml; do
	step_script "$source_dir/$ci" "Check the milestone" >"$work/milestone.sh"
	milestone_check() {
		env -i PATH="$PATH" MILESTONE="$1" TITLE="$2" AUTHOR_TYPE="$3" HEAD_REF="$4" HEAD_REPO="$5" REPOSITORY=o/r \
			bash -e "$work/milestone.sh" >/dev/null 2>&1 && echo pass || echo fail
	}
	equals "$ci: a pull request with no milestone fails" fail "$(milestone_check "" "feat: A" User feat/1-a o/r)"
	equals "$ci: one with a milestone passes" pass "$(milestone_check "v1" "feat: A" User feat/1-a o/r)"
	equals "$ci: a bot's passes" pass "$(milestone_check "" "Bump x" Bot dependabot/x o/r)"
	equals "$ci: a [skip-release] one passes" pass "$(milestone_check "" "docs: B [skip-release]" User docs/b o/r)"
	equals "$ci: a reapply from the repository passes" pass \
		"$(milestone_check "" "chore: Reapply" User chore/9-reapply-workshop o/r)"
	equals "$ci: a reapply branch from a fork fails" fail \
		"$(milestone_check "" "chore: Reapply" User chore/9-reapply-workshop fork/r)"
	equals "$ci: another chore branch fails" fail "$(milestone_check "" "chore: C" User chore/9-tidy o/r)"
done

# --- release.yml's plan: what a run releases -------------------------------------------------------------------------

# What the plan job and the release job run on, read from the workflow, since the concurrency group repeats the
# plan's condition and a test of one would pass without the other.
python3 - "$source_dir/.github/workflows/release.yml" >"$work/jobs.txt" <<'PY'
import sys, yaml
jobs = yaml.safe_load(open(sys.argv[1]))["jobs"]
print(" ".join(jobs["plan"]["if"].split()))
print(jobs["release"]["strategy"]["matrix"]["pr"])
print(jobs["docs"]["steps"][[s.get("name") for s in jobs["docs"]["steps"]].index("Write missing blog posts and release tables")]["env"].get("QUEUE", ""))
PY
plan_if="$(sed -n 1p "$work/jobs.txt")"
for condition in "(github.event_name == 'push' && vars.RELEASE_CADENCE != 'milestone')" \
	"(github.event_name == 'milestone' && vars.RELEASE_CADENCE == 'milestone')" "github.event_name == 'workflow_dispatch'"; do
	equals "the plan job runs on $condition" 1 "$(grep -cF "$condition" <<<"$plan_if")"
done
# shellcheck disable=SC2016 # GitHub expressions, compared as written.
equals "the release job releases the plan's matrix" '${{ fromJSON(needs.plan.outputs.matrix) }}' "$(sed -n 2p "$work/jobs.txt")"
# shellcheck disable=SC2016
equals "the docs job writes a post for each Release the run published" '${{ needs.plan.outputs.matrix }}' \
	"$(sed -n 3p "$work/jobs.txt")"

step_script "$source_dir/.github/workflows/release.yml" queue >"$work/queue.sh"
mkdir -p "$work/bin"
# release_queue.cs answers with QUEUE. `gh api .../pulls/<n> --jq <filter>` applies the filter to PULL_<n>, a pull
# request's JSON ({} without one), as gh does; GH_FAILS makes every call fail.
cat >"$work/bin/dotnet" <<'SH'
#!/usr/bin/env bash
echo "$QUEUE"
SH
cat >"$work/bin/gh" <<'SH'
#!/usr/bin/env bash
[[ -n "${GH_FAILS:-}" ]] && exit 1
[[ "$1" == api ]] || exit 1
pr="${2##*/}"
var="PULL_${pr}"
[[ "$3" == --jq ]] || exit 1
jq -r "$4" <<<"${!var:-{\}}"
SH
chmod +x "$work/bin/dotnet" "$work/bin/gh"

closed='{"milestone": {"number": 7, "state": "closed", "title": "First milestone"}}'
also_closed='{"milestone": {"number": 6, "state": "closed", "title": "Earlier, still owed"}}'
open_='{"milestone": {"number": 8, "state": "open", "title": "Later"}}'

# Prints the run's prs, matrix and milestones outputs, or "failed".
plan() {
	local output="$work/output"
	: >"$output"
	if env -i PATH="$work/bin:$PATH" GITHUB_OUTPUT="$output" REPOSITORY=o/r INPUT_PR_NUMBER= "$@" \
		bash -e "$work/queue.sh" >"$work/plan.log" 2>&1; then
		grep -E '^(prs|matrix|milestones)=' "$output" | tr '\n' ' '
	else
		echo failed
	fi
}

equals "with no cadence, a push releases each PR" "prs=[4,5] matrix=[4,5] milestones= " \
	"$(plan QUEUE='[4,5]' CADENCE= EVENT=push)"
equals "with the milestone cadence, a run by hand releases every PR as one" "prs=[4,5] matrix=[5] milestones= " \
	"$(plan QUEUE='[4,5]' CADENCE=milestone EVENT=workflow_dispatch)"
equals "a milestone's close releases every PR as one when one is in a closed milestone" \
	"prs=[4,5] matrix=[5] milestones=First milestone " \
	"$(plan QUEUE='[4,5]' CADENCE=milestone EVENT=milestone PULL_4="$closed" PULL_5="$open_")"
equals "a milestone's close warns of the PRs it releases without a closed milestone" \
	"::warning::Also released, though their milestone is open or unset: #5." "$(grep '^::warning::' "$work/plan.log")"
# The close of Later, say, that replaced the pending run of First milestone's close: the Release is First milestone's.
equals "a Release is named for the closed milestones that hold its PRs, not the event's" \
	"prs=[3,4,5] matrix=[5] milestones=Earlier, still owed, First milestone " \
	"$(plan QUEUE='[3,4,5]' CADENCE=milestone EVENT=milestone PULL_3="$also_closed" PULL_4="$closed" PULL_5="$closed")"
equals "a milestone's close releases nothing when no PR is in a closed milestone" "prs=[] matrix=[] milestones= " \
	"$(plan QUEUE='[4,5]' CADENCE=milestone EVENT=milestone PULL_4="$open_")"
equals "a milestone's close with nothing owed releases nothing" "prs=[] matrix=[] milestones= " \
	"$(plan QUEUE='[]' CADENCE=milestone EVENT=milestone)"
equals "a milestone that gh can't read stops the run" failed \
	"$(plan QUEUE='[4,5]' CADENCE=milestone EVENT=milestone GH_FAILS=1)"
plan_yaml_env="$(
	python3 - "$source_dir/.github/workflows/release.yml" <<'PY'
import sys, yaml
steps = yaml.safe_load(open(sys.argv[1]))["jobs"]["release"]["steps"]
print(next(s for s in steps if s.get("name") == "Create release")["env"]["MILESTONE"])
PY
)"
# shellcheck disable=SC2016 # A GitHub expression, compared as written.
equals "Create release titles the Release with the plan's milestones" '${{ needs.plan.outputs.milestones }}' \
	"$plan_yaml_env"

# --- release.yml's "Reserve release tag": the bump -----------------------------------------------------------------

step_script "$source_dir/.github/workflows/release.yml" "Reserve release tag" >"$work/reserve.sh"

# Runs the step in a clone whose origin has v1.1.0, and prints its bump and tag.
reserve() {
	local repo="$work/reserve-$1"
	shift
	git init --quiet --bare "$repo/origin.git"
	git init --quiet "$repo/clone"
	git -C "$repo/clone" -c user.name=T -c user.email=t@example.com commit --quiet --allow-empty -m one
	git -C "$repo/clone" -c user.name=T -c user.email=t@example.com tag -a v1.1.0 -m v1.1.0
	git -C "$repo/clone" remote add origin "$repo/origin.git"
	git -C "$repo/clone" push --quiet origin HEAD:main --tags
	: >"$repo/output"
	(cd "$repo/clone" && env -i PATH="$work/bin:$PATH" HOME="$repo" GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 \
		GITHUB_OUTPUT="$repo/output" REPOSITORY=o/r PR_NUMBER=5 MERGE_SHA="$(git rev-parse HEAD)" "$@" \
		bash -e "$work/reserve.sh" >/dev/null 2>&1) || echo failed
	grep -E '^(bump|tag)=' "$repo/output" | tr '\n' ' '
}

minor='{"labels": [{"name": "semver:minor"}]}'
equals "a milestone Release takes the largest bump of all its PRs" "bump=minor tag=v1.2.0 " \
	"$(reserve milestone CADENCE=milestone QUEUE_JSON='[4,5]' LABELS_JSON='["bug"]' PULL_4="$minor")"
equals "a milestone Release of patches is a patch" "bump=patch tag=v1.1.1 " \
	"$(reserve patch CADENCE=milestone QUEUE_JSON='[4,5]' LABELS_JSON='[]' PULL_4='{"labels": []}')"

# --- release.yml's "Create release": the Release's title and notes ------------------------------------------------

step_script "$source_dir/.github/workflows/release.yml" "Create release" >"$work/create.sh"
mkdir -p "$work/create-bin"
# gh finds no Release, so the step creates one; each argument it's given goes on a line of gh.log.
cat >"$work/create-bin/gh" <<'SH'
#!/usr/bin/env bash
[[ "$2" == view ]] && exit 1
printf '%s\n' "$@" >"$GH_LOG"
SH
chmod +x "$work/create-bin/gh"

# Prints the created Release's title, then its notes.
create_release() {
	env -i PATH="$work/create-bin:$PATH" GH_LOG="$work/gh.log" RUNNER_TEMP="$work" TAG=v1.2.0 PR_NUMBER=5 \
		PR_URL=https://github.com/o/r/pull/5 MERGE_SHA=abc BUMP=minor BASE_VERSION=1.1.0 QUEUE_JSON='[4,5]' "$@" \
		bash -e "$work/create.sh" >/dev/null 2>&1
	python3 - "$work/gh.log" <<'PY'
import sys
args = open(sys.argv[1]).read().split("\n")
print(args[args.index("--title") + 1])
print(args[args.index("--notes") + 1:][: args[args.index("--notes") + 1:].index("--verify-tag")])
PY
}

created="$(create_release CADENCE=milestone MILESTONE="First milestone")"
equals "a milestone's Release is titled with it" "Release v1.2.0: First milestone" "$(head -1 <<<"$created")"
equals "a milestone's Release names its PRs" "1" "$(grep -c "'Included PRs: #4, #5'" <<<"$created")"
equals "the Source PR stays the newest" "1" "$(grep -c "'Source PR: #5'" <<<"$created")"
created="$(create_release CADENCE= MILESTONE=)"
equals "a merge Release keeps its title" "Release v1.2.0" "$(head -1 <<<"$created")"
equals "a merge Release names no PRs" "0" "$(grep -c "Included PRs" <<<"$created" || true)"

# --- The blog post --------------------------------------------------------------------------------------------------

if post_output="$(cd "$source_dir/tests" && dotnet run --file release_post.test.cs 2>&1)"; then
	pass
else
	fail "release_post.test.cs:"$'\n'"$post_output"
fi

printf '%d passed, %d failed\n' "$passes" "$failures"
[[ "$failures" -eq 0 ]]
