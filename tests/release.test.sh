#!/usr/bin/env bash
# Tests the release cadence: the shell of release.yml's and milestone.yml's steps that pick what a run releases, run
# against stand-ins for gh and dotnet, then the blog post writer (release_post.test.cs) on made-up pull requests.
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

# --- milestone.yml's "Check the milestone" -------------------------------------------------------------------------

# It reads the pull request's milestone and title from gh, as they are when it runs; the stand-in runs the step's own
# --jq filter over a pull request with PR_MILESTONE (none when empty) and PR_TITLE, or fails with GH_FAILS.
milestone="$source_dir/.github/workflows/milestone.yml"
step_script "$milestone" "Check the milestone" >"$work/milestone.sh"
mkdir -p "$work/milestone-bin"
cat >"$work/milestone-bin/gh" <<'SH'
#!/usr/bin/env bash
[[ -z "${GH_FAILS:-}" ]] || exit 1
[[ "$1 $2 $3" == "api repos/o/r/pulls/7 --jq" ]] || exit 1
jq -n -r --arg milestone "$PR_MILESTONE" --arg title "$PR_TITLE" \
	'{milestone: (if $milestone == "" then null else {title: $milestone} end), title: $title}' | jq -r "$4"
SH
chmod +x "$work/milestone-bin/gh"
# Milestone, title, author type, head branch, head repository and any further NAME=value for the run.
milestone_check() {
	env -i PATH="$work/milestone-bin:$PATH" PR_MILESTONE="$1" PR_TITLE="$2" AUTHOR_TYPE="$3" HEAD_REF="$4" \
		HEAD_REPO="$5" REPOSITORY=o/r PR_NUMBER=7 "${@:6}" bash -e "$work/milestone.sh" >/dev/null 2>&1 &&
		echo pass || echo fail
}
equals "a pull request with no milestone fails" fail "$(milestone_check "" "feat: A" User feat/1-a o/r)"
equals "one with a milestone passes" pass "$(milestone_check "v1" "feat: A" User feat/1-a o/r)"
equals "a bot's passes" pass "$(milestone_check "" "Bump x" Bot dependabot/x o/r)"
equals "a [skip-release] one passes" pass "$(milestone_check "" "docs: B [skip-release]" User docs/b o/r)"
equals "a reapply from the repository passes" pass \
	"$(milestone_check "" "chore: Reapply" User chore/9-reapply-workshop o/r)"
equals "a reapply branch from a fork fails" fail \
	"$(milestone_check "" "chore: Reapply" User chore/9-reapply-workshop fork/r)"
equals "another chore branch fails" fail "$(milestone_check "" "chore: C" User chore/9-tidy o/r)"
equals "a pull request gh can't read fails" fail "$(milestone_check "v1" "feat: A" User feat/1-a o/r GH_FAILS=1)"
equals "a title on more than one line still reads as one" pass \
	"$(milestone_check "" $'docs: B\n[skip-release]' User docs/b o/r)"

# What starts it and what may cancel it, read from the workflows: setting, clearing or retitling reruns it, no
# concurrency group cancels a run, since a cancelled one would stand as the check, and CI no longer reruns for it.
python3 - "$milestone" "$source_dir/.github/workflows/ci.yml" "$source_dir/templates/.github/workflows/ci.yml" \
	>"$work/milestone.txt" <<'PY'
import sys, yaml
milestone = yaml.safe_load(open(sys.argv[1]))
print(" ".join(milestone["on"]["pull_request"]["types"]))
print("concurrency" in milestone or any("concurrency" in job for job in milestone["jobs"].values()))
print(" ".join(job["name"] for job in milestone["jobs"].values()))
step = next(s for job in milestone["jobs"].values() for s in job["steps"] if s.get("name") == "Check the milestone")
print(milestone["permissions"], step["env"].get("GH_TOKEN"))
for ci in sys.argv[2:]:
    workflow = yaml.safe_load(open(ci))
    steps = [step.get("name") for job in workflow["jobs"].values() for step in job.get("steps", [])]
    print(" ".join(workflow["on"]["pull_request"]["types"]), "Check the milestone" in steps)
PY
equals "milestone.yml reruns when a pull request's milestone, title or head changes" \
	"opened reopened synchronize edited milestoned demilestoned" "$(sed -n 1p "$work/milestone.txt")"
equals "no concurrency group cancels a milestone run" False "$(sed -n 2p "$work/milestone.txt")"
equals "milestone.yml's one job is the Milestone check" Milestone "$(sed -n 3p "$work/milestone.txt")"
# shellcheck disable=SC2016 # A GitHub expression, compared as written.
equals "milestone.yml reads the pull request with its own token" "{'pull-requests': 'read'} \${{ github.token }}" \
	"$(sed -n 4p "$work/milestone.txt")"
equals "CI runs once per push, not on a milestone, and checks none" "opened synchronize reopened False" \
	"$(sed -n 5p "$work/milestone.txt")"
equals "the templates' CI runs once per push, not on a milestone, and checks none" \
	"opened synchronize reopened False" "$(sed -n 6p "$work/milestone.txt")"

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

# Prints the step's warnings, then the Release's title, which says it still published. Its tag is v1.2.0.
create_warnings() {
	rm -f "$work/gh.log"
	env -i PATH="$work/create-bin:$PATH" GH_LOG="$work/gh.log" RUNNER_TEMP="$work" TAG=v1.2.0 PR_NUMBER=5 \
		PR_URL=https://github.com/o/r/pull/5 MERGE_SHA=abc BUMP=minor BASE_VERSION=1.1.0 QUEUE_JSON='[4,5]' \
		CADENCE=milestone MILESTONE="$1" bash -e "$work/create.sh" 2>&1 | grep '^::warning::' || true
	sed -n '/^--title$/{n;p;}' "$work/gh.log" 2>/dev/null || echo "no Release"
}

equals "a milestone named for another version warns, naming both, and still publishes" \
	"::warning::The milestone \"Release v1.3.0\" names v1.3.0, but this Release is v1.2.0.
Release v1.2.0: Release v1.3.0" "$(create_warnings "Release v1.3.0")"
equals "a milestone named for the Release's version doesn't warn" "Release v1.2.0: Release v1.2.0" \
	"$(create_warnings "Release v1.2.0")"
equals "one named for a version without its v doesn't warn when it's the same" "Release v1.2.0: Release 1.2.0" \
	"$(create_warnings "Release 1.2.0")"
equals "a milestone named for no version doesn't warn" "Release v1.2.0: First milestone" \
	"$(create_warnings "First milestone")"
equals "a milestone's title is escaped in the warning, so it can't read as a command's data" \
	"::warning::The milestone \"100%25 v1.3.0\" names v1.3.0, but this Release is v1.2.0.
Release v1.2.0: 100% v1.3.0" "$(create_warnings "100% v1.3.0")"
equals "of two milestones, only the one that disagrees warns" \
	"::warning::The milestone \"Release v1.3.0\" names v1.3.0, but this Release is v1.2.0.
Release v1.2.0: Release v1.2.0, Release v1.3.0" "$(create_warnings "Release v1.2.0, Release v1.3.0")"

# --- release.yml's "Open the next milestone" ------------------------------------------------------------------------

# After a milestone's close publishes its Release, the next patch milestone opens, named from the newest Release's tag,
# so a pull request always has one to take. The stand-in gh answers the newest Release's tag with LATEST_TAG, lists the
# milestones in MILESTONES (one title a line), and records a created milestone's title in CREATED.
release="$source_dir/.github/workflows/release.yml"
step_script "$release" "Open the next milestone" >"$work/next-milestone.sh"
mkdir -p "$work/next-bin"
cat >"$work/next-bin/gh" <<'SH'
#!/usr/bin/env bash
case "$*" in
"api repos/o/r/releases/latest --jq .tag_name") [[ -n "$LATEST_TAG" ]] || exit 1; printf '%s\n' "$LATEST_TAG" ;;
"api --paginate repos/o/r/milestones?state=all&per_page=100 --jq .[].title") printf '%s' "$MILESTONES" ;;
"api -X POST repos/o/r/milestones -f title="*) printf '%s' "${6#title=}" >"$CREATED" ;;
*) exit 1 ;;
esac
SH
chmod +x "$work/next-bin/gh"
# The newest Release's tag and the milestones' titles; prints what it created, then the run's summary.
next_milestone() {
	rm -f "$work/created" "$work/summary"
	env -i PATH="$work/next-bin:$PATH" LATEST_TAG="$1" MILESTONES="$2" CREATED="$work/created" REPOSITORY=o/r \
		GITHUB_STEP_SUMMARY="$work/summary" bash -e "$work/next-milestone.sh" >/dev/null 2>&1 || echo "exit $?"
	printf 'created [%s]\n' "$(cat "$work/created" 2>/dev/null)"
	cat "$work/summary" 2>/dev/null
}
equals "opens the next patch milestone" "created [v0.3.13]
Opened the milestone v0.3.13 for the next Release." "$(next_milestone v0.3.12 $'v0.3.11\nv0.3.12\n')"
equals "opens none when one has the name already" "created []
The milestone v0.3.13 already exists, so none was opened." "$(next_milestone v0.3.12 $'v0.3.13\n')"
equals "counts a Release-prefixed name, in any case, as the same" "created []
The milestone v0.3.13 already exists, so none was opened." "$(next_milestone v0.3.12 $'release V0.3.13\n')"
equals "rolls the patch number over" "created [v0.3.10]
Opened the milestone v0.3.10 for the next Release." "$(next_milestone v0.3.9 "")"
equals "counts a title that differs at a dot as another" "created [v0.3.13]
Opened the milestone v0.3.13 for the next Release." "$(next_milestone v0.3.12 $'v0x3x13\n')"
equals "opens none when the newest tag isn't a version" "created []
The newest Release's tag, nightly, isn't a version, so no milestone was opened." "$(next_milestone nightly "")"
equals "opens none when there's no Release to read" "created []
No Release's tag could be read, so no milestone was opened." "$(next_milestone "" "")"

# It runs only after a milestone's close released, in a job of its own whose token may write issues and nothing else.
python3 - "$release" >"$work/next-job.txt" <<'PY'
import sys, yaml
job = yaml.safe_load(open(sys.argv[1]))["jobs"]["next-milestone"]
print(job["needs"])
print(" ".join(sorted(f"{k}:{v}" for k, v in job["permissions"].items())))
print(" ".join(job["if"].split()))
PY
equals "the next milestone's job" "release
issues:write
github.ref == 'refs/heads/main' && needs.release.result == 'success' && github.event_name == 'milestone' && vars.RELEASE_CADENCE == 'milestone'" \
	"$(cat "$work/next-job.txt")"

# --- The blog post --------------------------------------------------------------------------------------------------

python3 - "$release" "$source_dir/.github/workflows/backfill-blog-posts.yml" >"$work/models.txt" <<'PY'
import sys, yaml
for workflow in sys.argv[1:]:
    print(yaml.safe_load(open(workflow))["env"]["ANTHROPIC_MODEL"])
PY
sed -n 's/^.*const string DefaultModel = "\(.*\)";$/\1/p' "$source_dir/.github/scripts/ReleasePost.cs" >>"$work/models.txt"
equals "the release post, its backfill and the default model run on claude-sonnet-5-6" \
	$'claude-sonnet-5-6\nclaude-sonnet-5-6\nclaude-sonnet-5-6' "$(cat "$work/models.txt")"

if post_output="$(cd "$source_dir/tests" && dotnet run --file release_post.test.cs 2>&1)"; then
	pass
else
	fail "release_post.test.cs:"$'\n'"$post_output"
fi

printf '%d passed, %d failed\n' "$passes" "$failures"
[[ "$failures" -eq 0 ]]
