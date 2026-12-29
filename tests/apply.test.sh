#!/usr/bin/env bash
# Tests apply.sh, reapply.sh and the solution-driven parts of checks.sh against made-up repositories.
#
#   tests/apply.test.sh          the fast cases: what's copied, seeded, derived from the .slnx, and refused
#   tests/apply.test.sh --full   also applies to a buildable repository and runs its checks.sh (minutes)
set -euo pipefail

# Every case runs as on CI: no machine's own git config, and one identity for every commit the cases make.
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@example.com GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@example.com
# The doctor builds and runs the engine, so only the case for it, in --full, lets it run.
export WORKSHOP_NO_DOCTOR=1

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
full=false
[[ "${1:-}" == "--full" ]] && full=true

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
passes=0

# Names the part that starts, so the log of a run stopped inside one says which.
part() { printf '== %s\n' "$1"; }
pass() { passes=$((passes + 1)); }
fail() {
	failures=$((failures + 1))
	printf 'FAIL: %s\n' "$*" >&2
}
check() {
	local name="$1"
	shift
	if "$@"; then pass; else fail "$name"; fi
}
equals() {
	local name="$1" expected="$2" actual="$3"
	if [[ "$expected" == "$actual" ]]; then pass; else fail "$name: expected [$expected], got [$actual]"; fi
}
contains() {
	local name="$1" needle="$2" haystack="$3"
	if [[ "$haystack" == *"$needle"* ]]; then pass; else fail "$name: [$needle] not in output:"$'\n'"$haystack"; fi
}

# A project file with the packages $2 names. They're made up, so each is left out of the restore (Condition="false"),
# which then needs no package source, while checks.sh still reads its name to pick the tier. A third argument marks it
# a test project as a test package's props would once restored: "test" sets IsTestProject (Microsoft.NET.Test.Sdk),
# "mtp" IsTestingPlatformApplication (xunit.v3 on Microsoft.Testing.Platform).
project() {
	local path="$1" packages="${2:-}" ref="" test=""
	mkdir -p "$(dirname "$path")"
	for package in $packages; do
		ref+="<PackageReference Include=\"$package\" Version=\"1.0.0\" Condition=\"false\" />"
	done
	case "${3:-}" in
	test) test="<IsTestProject>true</IsTestProject>" ;;
	mtp) test="<IsTestingPlatformApplication>true</IsTestingPlatformApplication>" ;;
	esac
	printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework>%s</PropertyGroup><ItemGroup>%s</ItemGroup></Project>\n' \
		"$test" "$ref" >"$path"
}

# A repository like the ones the Workshop serves: an app, unit tests, slow tests and test data, on a feature branch.
fixture() {
	local dir="$work/$1"
	mkdir -p "$dir"
	(
		cd "$dir"
		git init -q -b main
		project src/App/App.csproj
		project src/Domain/Domain.csproj
		project testutils/App.TestData/App.TestData.csproj
		project tests/App.Tests.Unit/App.Tests.Unit.csproj "" test
		project tests/App.UnitTests/App.UnitTests.csproj "" mtp
		project tests/App.Tests.Helpers/App.Tests.Helpers.csproj
		project tests/App.Tests.Integration/App.Tests.Integration.csproj "Testcontainers.MongoDb" test
		project tests/AppHost.Tests/AppHost.Tests.csproj "Aspire.Hosting.Testing" test
		project tests/App.Tests.E2E/App.Tests.E2E.csproj "Microsoft.Playwright" test
		project tests/App.Tests.Browser/App.Tests.Browser.csproj "Microsoft.Playwright Testcontainers.MongoDb" test
		# No package source: the restore needs none, and nothing in it may ask nuget.org.
		printf '<configuration><packageSources><clear /></packageSources></configuration>\n' >NuGet.config
		cat >Demo.slnx <<-'EOF'
			<Solution>
			  <Folder Name="/src/">
			    <Project Path="src/App/App.csproj" />
			    <Project Path="src/Domain/Domain.csproj" />
			  </Folder>
			  <Folder Name="/tests/">
			    <Project Path="testutils/App.TestData/App.TestData.csproj" />
			    <Project Path="tests/App.Tests.Unit/App.Tests.Unit.csproj" />
			    <Project Path="tests/App.UnitTests/App.UnitTests.csproj" />
			    <Project Path="tests/App.Tests.Helpers/App.Tests.Helpers.csproj" />
			    <Project Path="tests/App.Tests.Integration/App.Tests.Integration.csproj" />
			    <Project Path="tests/AppHost.Tests/AppHost.Tests.csproj" />
			    <Project Path="tests/App.Tests.E2E/App.Tests.E2E.csproj" />
			    <Project Path="tests/App.Tests.Browser/App.Tests.Browser.csproj" />
			  </Folder>
			</Solution>
		EOF
		printf 'root = true\n' >.editorconfig
		printf '# Demo\n\nThe demo app'"'"'s own words.\n' >CONTEXT.md
		printf 'bin/\nobj/\n' >.gitignore
		git add -A
		git commit -q -m init
		git switch -q -c feature/1-workshop
	)
	printf '%s' "$dir"
}

apply() { "$source_dir/apply.sh" "$@" 2>&1; }

# A fake gh first on the PATH, so no case reaches GitHub. It logs each call; `label list` prints the names in
# $work/gh-labels, one per line, and `auth status` fails when $work/gh-signed-out exists.
mkdir -p "$work/fake-bin"
cat >"$work/fake-bin/gh" <<FAKE
#!/usr/bin/env bash
printf '%s\n' "\$*" >>"$work/gh.log"
case "\$1 \$2" in
"auth status") [[ ! -e "$work/gh-signed-out" ]] ;;
"label list") cat "$work/gh-labels" 2>/dev/null ;;
"label create") exit 0 ;;
*) exit 1 ;;
esac
FAKE
chmod +x "$work/fake-bin/gh"
export PATH="$work/fake-bin:$PATH"

# Runs a command that must fail, and checks its output names why.
refused() {
	local name="$1" needle="$2" out
	shift 2
	if out="$("$@" 2>&1)"; then
		fail "$name: it ran"
	else
		contains "$name" "$needle" "$out"
	fi
}

# --- Refusals -------------------------------------------------------------------------------------------------------
part "Refusals"

target="$(fixture refusals)"
git -C "$target" switch -q main
refused "refuses main" "on main" apply "$target"
git -C "$target" switch -q feature/1-workshop
touch "$target/stray.txt"
refused "refuses a dirty tree" "uncommitted" apply "$target"
rm "$target/stray.txt"
cp "$target/Demo.slnx" "$target/Other.slnx"
git -C "$target" add Other.slnx && git -C "$target" commit -q -m other
refused "refuses two solutions" "--solution" apply "$target"
git -C "$target" rm -q Demo.slnx Other.slnx && git -C "$target" commit -q -m none
refused "refuses no solution" "no .slnx" apply "$target"
refused "reapply refuses an unapplied repository" "apply.sh" "$source_dir/reapply.sh" "$target"

# --- Dry run --------------------------------------------------------------------------------------------------------
part "Dry run"

target="$(fixture dry)"
out="$(apply --dry-run "$target")"
contains "dry run names the solution" "Demo.slnx" "$out"
contains "dry run shows the code folders" '"src/"' "$out"
contains "dry run shows the test folders" '"tests/","testutils/"' "$out"
equals "dry run changes nothing" "" "$(git -C "$target" status --porcelain)"

# --- Apply ----------------------------------------------------------------------------------------------------------
part "Apply"

target="$(fixture applied)"
out="$(apply "$target")"
config="$target/factory/config.json"
equals "code folders come from the solution" '["src/"]' "$(jq -c '.gate.codeFolders' "$config")"
equals "test folders come from the solution" '["tests/","testutils/"]' "$(jq -c '.gate.testFolders' "$config")"
equals "a person fills humanPaths" '[]' "$(jq -c '.humanPaths' "$config")"
equals "the queue skips manual-run issues" '["manual-run"]' "$(jq -c '.labels.exclusive' "$config")"
seeded_names_review="$(jq 'has("personReviewsProtected")' "$config")"
contains "the solution is protected" '"Demo.slnx"' "$(jq -c '.protectedPaths' "$config")"
# Read each pattern whole: an unquoted $(jq ...) would expand it here, in whatever folder the test runs from.
while IFS= read -r pattern; do
	check "protected path $pattern matches a file" bash -c "cd '$target' && shopt -s globstar nullglob dotglob && f=($pattern) && ((\${#f[@]} > 0))"
done < <(jq -r '.protectedPaths[] | select(startswith("**/") | not)' "$config")
equals "workshop.json records the commit" "$(git -C "$source_dir" rev-parse HEAD)" "$(jq -r '.commit' "$target/factory/workshop.json")"
check "workshop.json records a version" test -n "$(jq -r '.version // empty' "$target/factory/workshop.json")"
owned_list="$({
	grep -v '^\s*\(#\|$\)' "$source_dir/owned.txt"
	git -C "$source_dir" ls-files templates | sed 's#^templates/##'
} | jq -R . | jq -sc .)"
equals "workshop.json records owned.txt's list and the templates" "$owned_list" "$(jq -c '.owned' "$target/factory/workshop.json")"
for owned in factory/bin/job.cs factory/src/Workshop/Workshop.csproj factory/checks.sh factory/.editorconfig \
	.claude/agents/workshop-builder.md .claude/skills/workshop/SKILL.md \
	factory/tests/Workshop.Tests.Repository/Agents/AgentFilesTests.cs \
	factory/tests/Workshop.Tests.Repository/Hooks/PrePushTests.cs; do
	check "copies $owned" cmp -s "$source_dir/$owned" "$target/$owned"
done
# The CI process: the parts every repository runs the same, owned; dependabot.yml, seeded below. ci.yml comes from
# templates/, since this repository's own CI is different.
check "copies ci.yml from templates/" cmp -s "$source_dir/templates/.github/workflows/ci.yml" "$target/.github/workflows/ci.yml"
for owned in .github/workflows/release.yml .github/workflows/backfill-blog-posts.yml .github/workflows/codeql.yml \
	.github/workflows/milestone.yml .github/workflows/update-branches.yml .github/workflows/workshop-update.yml \
	.github/scripts/workshop_update.sh .github/scripts/release_post.cs .github/scripts/ReleasePost.cs \
	.github/scripts/Directory.Packages.props .github/hooks/pre-push factory/release-docs-only.sh factory/install-chromium.sh factory/labels.tsv \
	factory/prices.json factory/bin/doctor.cs; do
	check "copies $owned" cmp -s "$source_dir/$owned" "$target/$owned"
done
# GitHub blocks pull_request_target in public repositories by default, so a Release starts on the push a merge makes.
release_triggers="$(awk '/^"on":/ { on = 1; next } on && /^[^ #]/ { exit } on && /^  [a-z_]+:/ { sub(/:.*/, ""); sub(/^ +/, ""); printf "%s ", $0 }' \
	"$target/.github/workflows/release.yml")"
equals "release.yml starts on a push, a milestone or by hand" "push milestone workflow_dispatch " "$release_triggers"
contains "release.yml starts on a push to main" "branches: [main]" "$(grep -A1 '^  push:$' "$target/.github/workflows/release.yml")"
contains "release.yml starts on a milestone's close" "types: [closed]" "$(grep -A1 '^  milestone:$' "$target/.github/workflows/release.yml")"
# The cadence is the RELEASE_CADENCE variable: a push releases unless it's milestone, a milestone's close only when it is.
contains "release.yml skips a push with the milestone cadence" \
	"(github.event_name == 'push' && vars.RELEASE_CADENCE != 'milestone')" "$(cat "$target/.github/workflows/release.yml")"
contains "release.yml releases on a milestone's close with the milestone cadence" \
	"(github.event_name == 'milestone' && vars.RELEASE_CADENCE == 'milestone')" "$(cat "$target/.github/workflows/release.yml")"
contains "Milestone asks for a milestone with the milestone cadence" "vars.RELEASE_CADENCE == 'milestone'" \
	"$(cat "$target/.github/workflows/milestone.yml")"
contains "release.yml releases only when a PR owed a release is in a closed milestone" "if .milestone.state == \"closed\" then" \
	"$(cat "$target/.github/workflows/release.yml")"
contains "Milestone exempts a reapply only from the repository's own branch" "\"\$HEAD_REPO\" == \"\$REPOSITORY\"" \
	"$(cat "$target/.github/workflows/milestone.yml")"
contains "Milestone reruns when a milestone is set" "milestoned, demilestoned" "$(cat "$target/.github/workflows/milestone.yml")"
contains "CI doesn't rerun when a milestone is set" "types: [opened, synchronize, reopened]" \
	"$(cat "$target/.github/workflows/ci.yml")"
update_triggers="$(awk '/^"on":/ { on = 1; next } on && /^[^ #]/ { exit } on && /^  [a-z_]+:/ { sub(/:.*/, ""); sub(/^ +/, ""); printf "%s ", $0 }' \
	"$target/.github/workflows/workshop-update.yml" 2>/dev/null || true)"
equals "workshop-update.yml starts on a schedule or by hand" "schedule workflow_dispatch " "$update_triggers"
check "workshop-update.yml is there" test -f "$target/.github/workflows/workshop-update.yml"
check "the update script can run" test -x "$target/.github/scripts/workshop_update.sh"
check "the pre-push hook can run" test -x "$target/.github/hooks/pre-push"
for seeded in .github/dependabot.yml .markdownlint-cli2.jsonc .yamllint.yml \
	package.json pnpm-workspace.yaml pnpm-lock.yaml; do
	check "seeds $seeded" cmp -s "$source_dir/seed/$seeded" "$target/$seeded"
done
# The Gate's coverage rule needs ReportGenerator, which checks.sh runs from the tool manifest.
equals "gives a repository with no tool manifest one with ReportGenerator" "reportgenerator" \
	"$(jq -r '.tools["dotnet-reportgenerator-globaltool"].commands[0]' "$target/.config/dotnet-tools.json" 2>/dev/null)"
for seeded in factory/triage.md factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj \
	factory/tests/Workshop.Tests.Repository/Config/RepositoryConfigTests.cs; do
	check "seeds $seeded" test -f "$target/$seeded"
done
check "seeds factory/review.md" test -f "$target/factory/review.md"
# A repository's rules start from the seeded CLAUDE.md, CONTEXT.md and docs/CODING_STANDARDS.md, which it then
# fleshes out; one it already has stays its own.
for seeded in CLAUDE.md docs/CODING_STANDARDS.md .claude/rules/testing.md; do
	check "seeds $seeded" cmp -s "$source_dir/seed/$seeded" "$target/$seeded"
done
contains "keeps the repository's own CONTEXT.md" "The demo app's own words." "$(cat "$target/CONTEXT.md")"
# The owned agents and skills serve every repository, so what's specific to one app lives in its factory/review.md.
names_no_app() { ! grep -nE 'Auth0|Management API|Admin policy|blazor\.md|Katherine|Margaret|Users and Roles' "$1"; }
for owned in "$target"/.claude/agents/workshop-*.md "$target"/.claude/skills/*/SKILL.md; do
	check "${owned#"$target"/} names no app's specifics" names_no_app "$owned"
done
check "leaves out the engine's build output" test ! -e "$target/factory/src/Workshop/obj"
# The plugins and the person's own controls install into ~/.claude, never into a repository the Workshop is applied to.
for personal in plugins personal .claude-plugin; do
	check "copies nothing from $personal/" test ! -e "$target/$personal"
done
listed="$(dotnet sln "$target/Demo.slnx" list | tail -n +3)"
for added in factory/src/Workshop/Workshop.csproj factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj \
	factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj; do
	contains "adds $added to the solution" "$added" "$listed"
done
contains "keeps the solution's own projects" "src/App/App.csproj" "$listed"
for line in /factory/jobs/ '!/factory/bin/' /.worktrees/; do
	check ".gitignore gets $line" grep -qxF -- "$line" "$target/.gitignore"
done
contains "says what's left for a person" "humanPaths" "$out"
contains "says to run the doctor" "factory/bin/doctor.cs" "$out"

# checks.sh reads the solution: a test project is one whose IsTestProject is true, whatever its name; one that starts
# the AppHost or drives a browser is slow, and Docker or Chromium is named where a project needs it.
plan="$(cd "$target" && factory/checks.sh --list 2>/dev/null)"
contains "a unit test project is fast" "fast	-	tests/App.Tests.Unit/App.Tests.Unit.csproj" "$plan"
contains "a test project not named .Tests is planned" "fast	-	tests/App.UnitTests/App.UnitTests.csproj" "$plan"
check "a project named .Tests that isn't a test project isn't planned" \
	bash -c "grep -q App.UnitTests <<<'$plan' && ! grep -q App.Tests.Helpers <<<'$plan'"
contains "Testcontainers needs Docker" "fast	docker	tests/App.Tests.Integration/App.Tests.Integration.csproj" "$plan"
contains "an AppHost test is slow" "slow	docker	tests/AppHost.Tests/AppHost.Tests.csproj" "$plan"
contains "a browser test is slow and needs Chromium" "slow	chromium	tests/App.Tests.E2E/App.Tests.E2E.csproj" "$plan"
contains "a browser test with a container needs both" "slow	chromium,docker	tests/App.Tests.Browser/App.Tests.Browser.csproj" "$plan"
contains "the engine's tests run" "fast	-	factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj" "$plan"
contains "test data isn't run" "solution	Demo.slnx" "$plan"
check "test data isn't a test project" bash -c "! grep -q TestData <<<'$plan'"

# --- Apply again: owned files come back, seeds stay the repository's own, retired files go ------------------------
part "Apply again: owned files come back, seeds stay the repository's own, retired files go"

git -C "$target" add -A && git -C "$target" commit -q -m apply
jq '.concurrency = 1' "$config" >"$work/c.json" && mv "$work/c.json" "$config"
printf 'ours\n' >>"$target/factory/triage.md"
printf 'changed\n' >>"$target/factory/checks.sh"
printf 'old\n' >"$target/factory/src/Workshop/Retired.cs"
printf 'old\n' >"$target/factory/ADOPTING.md"
mkdir -p "$target/.claude/agents"
printf 'old\n' >"$target/.claude/agents/workshop-job.md"
git -C "$target" add -A && git -C "$target" commit -q -m local
"$source_dir/reapply.sh" "$target" >/dev/null 2>&1 || fail "reapply runs"
equals "keeps the repository's config" "1" "$(jq '.concurrency' "$config")"
check "keeps the repository's triage rules" grep -qx ours "$target/factory/triage.md"
check "restores an owned file" cmp -s "$source_dir/factory/checks.sh" "$target/factory/checks.sh"
check "removes a file the Workshop no longer has" test ! -e "$target/factory/src/Workshop/Retired.cs"
check "removes a file retired.txt names" test ! -e "$target/factory/ADOPTING.md"
check "removes the retired workshop-job agent" test ! -e "$target/.claude/agents/workshop-job.md"
# shellcheck disable=SC2016 # the inner shell expands $1
check "ships no workshop-job agent" bash -c '[[ ! -e "$1/.claude/agents/workshop-job.md" ]] &&
	! grep -qxF .claude/agents/workshop-job.md "$1/owned.txt"' _ "$source_dir"
equals "adds each project to the solution once" "1" \
	"$(grep -c 'factory/src/Workshop/Workshop.csproj' "$target/Demo.slnx")"

# A reapply is worked outside the manual track, and /workshop retro leaves one out by its branch name: the docs that
# name the branch and the skill that matches it must agree.
for doc in ADOPTING.md factory/docs/workshop.md; do
	contains "$doc names the reapply branch the retro matches" "chore/<issue>-reapply-workshop" "$(cat "$source_dir/$doc")"
	contains "$doc says the update workflow opens the reapply" "workshop-update.yml" "$(cat "$source_dir/$doc")"
done
contains "the retro matches the reapply branch" "chore/<n>-reapply-workshop" "$(cat "$source_dir/.claude/skills/workshop/SKILL.md")"

# A template the repository was given before is the Workshop's: a reapply puts it back, whatever the ci section.
printf '# ours\n' >>"$target/.github/workflows/ci.yml"
git -C "$target" add -A && git -C "$target" commit -q -m "ci: ours"
"$source_dir/reapply.sh" "$target" >/dev/null 2>&1 || fail "reapply runs over a changed template"
check "restores a template it gave before" cmp -s "$source_dir/templates/.github/workflows/ci.yml" "$target/.github/workflows/ci.yml"

# --- Prices: the Workshop's file reaches a repository that has its own config, which stays as it was -----------------
part "Prices: the Workshop's file reaches a repository that has its own config, which stays as it was"

target="$(fixture own-prices)"
config="$target/factory/config.json"
mkdir -p "$target/factory"
older_prices='{"claude-opus-5-5": [{"input": 40, "output": 200, "cacheWrite5m": 50, "cacheWrite1h": 80, "cacheRead": 2}]}'
jq --tab --argjson prices "$older_prices" '.prices = $prices' "$source_dir/seed/factory/config.json" >"$config"
cp "$config" "$work/config-before"
git -C "$target" add -A && git -C "$target" commit -q -m "own config"
apply "$target" >/dev/null || fail "applies over a config with an older prices section"
check "brings the Workshop's prices to a repository with its own config" \
	cmp -s "$source_dir/factory/prices.json" "$target/factory/prices.json"
check "leaves a config with an older prices section as it was: the apply" cmp -s "$work/config-before" "$config"
jq -n --tab --argjson prices "$older_prices" '{prices: $prices}' >"$target/factory/prices.json"
git -C "$target" add -A && git -C "$target" commit -q -m "older prices"
"$source_dir/reapply.sh" "$target" >/dev/null 2>&1 || fail "reapplies over an older copy of the prices"
check "a reapply replaces an older copy of the prices" \
	cmp -s "$source_dir/factory/prices.json" "$target/factory/prices.json"
check "leaves a config with an older prices section as it was: the reapply" cmp -s "$work/config-before" "$config"

# --- The tool manifest: ReportGenerator added where it's missing, the repository's other tools kept ----------------
part "The tool manifest: ReportGenerator added where it's missing, the repository's other tools kept"

target="$(fixture own-tools)"
printf '{\n  "version": 1,\n  "isRoot": true,\n  "tools": {\n    "csharpier": { "version": "1.0.0", "commands": [ "csharpier" ] }\n  }\n}\n' \
	>"$target/dotnet-tools.json"
git -C "$target" add -A && git -C "$target" commit -q -m "own tools"
out="$(apply "$target" 2>&1)" || fail "applies over a tool manifest without ReportGenerator:"$'\n'"$out"
equals "adds ReportGenerator to the manifest the repository has" "reportgenerator" \
	"$(jq -r '.tools["dotnet-reportgenerator-globaltool"].commands[0]' "$target/dotnet-tools.json")"
equals "keeps the repository's own tools" "1.0.0" "$(jq -r '.tools.csharpier.version' "$target/dotnet-tools.json")"
check "writes no second manifest" test ! -e "$target/.config/dotnet-tools.json"
contains "says it added ReportGenerator" "reportgenerator" "$out"
git -C "$target" add -A && git -C "$target" commit -q -m "applied"
before="$(cat "$target/dotnet-tools.json")"
apply "$target" >/dev/null 2>&1 || fail "applies again"
equals "leaves a manifest that has ReportGenerator alone" "$before" "$(cat "$target/dotnet-tools.json")"

target="$(fixture split-tools)"
mkdir -p "$target/.config"
printf '{ "version": 1, "isRoot": true, "tools": {} }\n' >"$target/dotnet-tools.json"
printf '{ "version": 1, "isRoot": true, "tools": { "dotnet-reportgenerator-globaltool": { "version": "5.6.3", "commands": [ "reportgenerator" ] } } }\n' \
	>"$target/.config/dotnet-tools.json"
git -C "$target" add -A && git -C "$target" commit -q -m "split tools"
before="$(cat "$target/dotnet-tools.json")"
apply "$target" >/dev/null 2>&1 || fail "applies over two manifests"
equals "adds no second ReportGenerator when the other manifest has it" "$before" "$(cat "$target/dotnet-tools.json")"

# --- Templates: a repository's own copy is replaced only once its needs are in the config --------------------------
part "Templates: a repository's own copy is replaced only once its needs are in the config"

target="$(fixture own-ci)"
mkdir -p "$target/.github/workflows"
printf 'name: CI\njobs:\n  checks:\n    name: Checks\n    steps:\n      - run: ours.sh\n' >"$target/.github/workflows/ci.yml"
git -C "$target" add -A && git -C "$target" commit -q -m "own ci"
refused "refuses to replace a repository's own ci.yml" "ci section" apply "$target"
refused "lists how its ci.yml differs" "ours.sh" apply "$target"
refused "a dry run refuses it too" "ci section" apply --dry-run "$target"
equals "a refused apply changes nothing" "" "$(git -C "$target" status --porcelain)"
mkdir -p "$target/factory"
jq '. + {ci: {}}' "$source_dir/seed/factory/config.json" >"$target/factory/config.json"
git -C "$target" add -A && git -C "$target" commit -q -m "ci section"
out="$(apply "$target" 2>&1)" || fail "applies once the config has a ci section:"$'\n'"$out"
check "replaces it once the config has a ci section" cmp -s "$source_dir/templates/.github/workflows/ci.yml" "$target/.github/workflows/ci.yml"
contains "lists what it replaced, so a step the ci section misses isn't lost unseen" "ours.sh" "$out"

target="$(fixture same-ci)"
mkdir -p "$target/.github/workflows"
cp "$source_dir/templates/.github/workflows/ci.yml" "$target/.github/workflows/ci.yml"
git -C "$target" add -A && git -C "$target" commit -q -m "the template's ci"
out="$(apply "$target")" || fail "applies over a ci.yml that is the template's:"$'\n'"$out"

# The template's CI steps: the config is read, then the setup and the timed-out pull run, all before the checks.
template_ci="$source_dir/templates/.github/workflows/ci.yml"
step_line() { grep -n -- "- name: $1\$" "$template_ci" | cut -d: -f1; }
read_config="$(step_line "Read the CI config")" setup_step="$(step_line "Set up for this repository")"
pull_step="$(step_line "Pull images")" run_checks="$(step_line "Run checks")"
check "ci.yml reads the config, sets up and pulls, in that order, before Run checks" \
	test -n "$read_config" -a -n "$setup_step" -a -n "$pull_step" -a -n "$run_checks" \
	-a "${read_config:-0}" -lt "${setup_step:-0}" -a "${setup_step:-0}" -lt "${pull_step:-0}" -a "${pull_step:-0}" -lt "${run_checks:-0}"
pull_block="$(sed -n "${pull_step:-1},${run_checks:-1}p" "$template_ci")"
contains "the pull step has its own timeout, from the config" "timeout-minutes: \${{ fromJSON(steps.ci.outputs.pull_timeout" "$pull_block"
contains "the pull step pulls the config's images" "steps.ci.outputs.images" "$pull_block"
contains "the setup step runs only with setup commands" "steps.ci.outputs.setup == 'true'" \
	"$(sed -n "${setup_step:-1},${pull_step:-1}p" "$template_ci")"

# --- --version: that tag's apply.sh, from a worktree removed afterwards; the clone's checkout never moves -----------
part "--version: that tag's apply.sh, from a worktree removed afterwards; the clone's checkout never moves"

# A clone of this repository whose HEAD is tagged, holding this apply.sh as an uncommitted change: the tag's own
# apply.sh is what applies.
pinned_source="$work/pinned-source"
git clone -q "$source_dir" "$pinned_source"
# A clone copies this checkout's tags, and --version fetches them again from origin: on a Release commit, git describe
# would name that Release, not the test's tag. So the clone keeps no tags and no origin.
git -C "$pinned_source" tag -l | xargs -r git -C "$pinned_source" tag -d >/dev/null
git -C "$pinned_source" remote remove origin
git -C "$pinned_source" tag v9.9.9
cp "$source_dir/apply.sh" "$pinned_source/apply.sh"
pinned_head="$(git -C "$pinned_source" rev-parse HEAD)"
target="$(fixture pinned)"
out="$("$pinned_source/apply.sh" --version v9.9.9 "$target" 2>&1)" || fail "--version applies:"$'\n'"$out"
equals "--version records the tag" "v9.9.9" "$(jq -r '.version' "$target/factory/workshop.json" 2>/dev/null)"
equals "--version leaves the clone's checkout where it was" "$pinned_head" "$(git -C "$pinned_source" rev-parse HEAD)"
equals "--version removes its worktree" "1" "$(git -C "$pinned_source" worktree list | wc -l)"
refused "--version refuses an unknown tag" "no tag v0.0.404" "$pinned_source/apply.sh" --version v0.0.404 "$target"
refused "--version needs a tag" "--version needs" "$pinned_source/apply.sh" "$target" --version

# --- Workshop update: a repository behind the latest Release opens its own issue and reapply pull request ----------
part "Workshop update: a repository behind the latest Release opens its own issue and reapply pull request"

# The Workshop at a Release: a clone of this checkout's commit, tagged, which the script clones in place of GitHub's.
git clone -q "$source_dir" "$work/upstream"
git -C "$work/upstream" tag -l | xargs -r git -C "$work/upstream" tag -d >/dev/null
git -C "$work/upstream" tag v9.9.9
export WORKSHOP_URL="$work/upstream"

# A fake gh for the update, first on the PATH for its runs only. It logs each call; release view prints $work/upd-tag
# as its tagName (and fails when $work/upd-release-fails exists), pr list prints $work/upd-prs' JSON, issue list
# $work/upd-issues' JSON (and $work/upd-tracking's for --label manual-run),
# issue create prints issue 41's URL, issue view prints the labels the issue keeps (none when $work/upd-label-dropped
# exists, as GitHub drops a label a token can't set without a word), and pr create copies its --body-file to
# $work/upd-body. With --repo, issue view <n> prints the Workshop's issue $work/upd-upstream-<n>, and pr view <n> its
# pull request $work/upd-upstream-pr-<n>, failing when there's no such file. A call with --jq runs, and is logged, without it, and its JSON goes through jq as gh's would.
mkdir -p "$work/update-bin"
cat >"$work/update-bin/gh" <<FAKE
#!/usr/bin/env bash
for ((i = 1; i < \$#; i++)); do
	if [[ "\${!i}" == --jq ]]; then
		j=\$((i + 1))
		filter="\${!j}"
		set -- "\${@:1:i-1}" "\${@:i+2}"
		"\$0" "\$@" | jq -r "\$filter"
		exit "\${PIPESTATUS[0]}"
	fi
done
printf '%s\n' "\$*" >>"$work/update-gh.log"
case "\$1 \$2" in
"release view")
	[[ ! -e "$work/upd-release-fails" ]] || { echo "release not found" >&2; exit 1; }
	printf '{"tagName": "%s"}\n' "\$(cat "$work/upd-tag")" ;;
"pr list") cat "$work/upd-prs" 2>/dev/null || echo '[]' ;;
"issue list")
	if [[ " \$* " == *" --label manual-run "* ]]; then cat "$work/upd-tracking" 2>/dev/null || echo '[]'
	else cat "$work/upd-issues" 2>/dev/null || echo '[]'; fi ;;
"issue create") echo https://github.com/o/r/issues/41 ;;
"issue view")
	if [[ " \$* " == *" --repo "* ]]; then cat "$work/upd-upstream-\$3" 2>/dev/null || { echo "no issue \$3" >&2; exit 1; }
	elif [[ -e "$work/upd-label-dropped" ]]; then echo '{"labels": []}'; else echo '{"labels": [{"name": "manual-run"}]}'; fi ;;
"pr view") cat "$work/upd-upstream-pr-\$3" 2>/dev/null || { echo "no pull request \$3" >&2; exit 1; } ;;
"pr create")
	while (("\$#")); do
		[[ "\$1" == --body-file ]] && cp "\$2" "$work/upd-body"
		shift
	done ;;
"auth status") exit 1 ;;
esac
exit 0
FAKE
chmod +x "$work/update-bin/gh"
equals "the update's fake gh filters its JSON through --jq" "manual-run" \
	"$(PATH="$work/update-bin:$PATH" gh issue view 1 --json labels --jq '.labels[].name')"
update() { (cd "$1" && PATH="$work/update-bin:$PATH" "$source_dir/.github/scripts/workshop_update.sh") 2>&1; }
update_log() { cat "$work/update-gh.log" 2>/dev/null || true; }

# A repository the Workshop was applied to at v0.0.1, on main, with an origin to push to.
target="$(fixture update)"
apply "$target" >/dev/null
git -C "$target" add -A && git -C "$target" commit -q -m apply
git -C "$target" branch -q -f main HEAD && git -C "$target" switch -q main
jq --tab '.version = "v0.0.1"' "$target/factory/workshop.json" >"$work/w.json" && mv "$work/w.json" "$target/factory/workshop.json"
git -C "$target" commit -q -am old
git init -q --bare "$work/origin.git"
git -C "$target" remote add origin "$work/origin.git"
git -C "$target" push -q origin main
update_base="$(git -C "$target" rev-parse HEAD)"
update_reset() {
	git -C "$target" switch -q main
	git -C "$target" reset -q --hard "$update_base"
	git -C "$target" clean -fdq
	git -C "$target" for-each-ref --format='%(refname:short)' refs/heads/chore | xargs -r git -C "$target" branch -q -D
	rm -f "$work"/upd-* "$work/update-gh.log"
	echo v9.9.9 >"$work/upd-tag"
}
on_origin() { git -C "$work/origin.git" rev-parse -q --verify "$1" >/dev/null; }

plain="$work/plain" && git init -q "$plain"
update_reset
out="$(update "$plain")" || fail "update without workshop.json fails: $out"
contains "update stops without workshop.json" "no factory/workshop.json" "$out"
equals "update without workshop.json opens no issue" "" "$(update_log | grep '^issue create' || true)"

update_reset
echo v0.0.1 >"$work/upd-tag"
contains "update stops when current" "on v0.0.1, the latest Release" "$(update "$target")"

update_reset
printf '[{"number": 3, "headRefName": "feature/3-other"}, {"number": 12, "headRefName": "chore/12-reapply-workshop"}]\n' \
	>"$work/upd-prs"
contains "update stops on an open reapply PR" "#12 is an open reapply pull request" "$(update "$target")"
equals "update with an open reapply PR opens no issue" "" "$(update_log | grep '^issue create' || true)"

update_reset
touch "$work/upd-release-fails"
refused "update fails when the release can't be read" "release" update "$target"

update_reset
out="$(update "$target")" || fail "update opens the reapply: it failed:"$'\n'"$out"
log="$(update_log)"
contains "update opens the issue" "issue create --title Reapply the Workshop v9.9.9 --body" "$log"
contains "update labels the issue" "issue edit 41 --add-label manual-run" "$log"
check "update pushes the reapply branch" on_origin refs/heads/chore/41-reapply-workshop
equals "update's branch is on the new version" "v9.9.9" \
	"$(git -C "$work/origin.git" show chore/41-reapply-workshop:factory/workshop.json | jq -r '.version')"
equals "update commits the reapply" "chore(workshop): Reapply the Workshop v9.9.9" \
	"$(git -C "$work/origin.git" log -1 --format=%s chore/41-reapply-workshop)"
contains "update opens the pull request" \
	"pr create --base main --head chore/41-reapply-workshop --title chore(workshop): Reapply the Workshop v9.9.9" "$log"
body="$(cat "$work/upd-body" 2>/dev/null || true)"
contains "update's pull request closes the issue" "Closes #41." "$body"
contains "update's pull request names both versions" "from v0.0.1 to v9.9.9" "$body"
contains "update arms auto-merge" "pr merge chore/41-reapply-workshop --auto --squash" "$log"
contains "update's pull request says it merges itself" "merges itself once Checks pass" "$body"
contains "update looks only for open manual-run issues" "issue list --state open --label manual-run" "$log"
equals "update with no tracking issue closes only its own" "1" "$(grep -c '^Closes #' <<<"$body")"

# A manual-run issue that tracks the Workshop's issues is closed by the reapply that delivers every one of them: each
# closed as completed by a pull request merged at or before the tag. The Workshop's issues: 50 and 55 fixed at the
# tag, 51 open, 52 not planned, 53 closed with no pull request, 54 fixed by one merged after it, 56 by one GitHub
# says is merged but that isn't on the Workshop's main.
update_reset
upstream="$(jq -r '.source' "$target/factory/workshop.json")"
after_tag="$(git -C "$work/upstream" commit-tree -p 'v9.9.9^{commit}' -m after 'v9.9.9^{tree}')"
git -C "$work/upstream" update-ref refs/heads/after "$after_tag"
# The tagged commit is the only one a shallow checkout (CI's) is sure to have: it stands for every merge the tag has.
at_tag="$(git -C "$work/upstream" rev-parse 'v9.9.9^{commit}')"
upstream_issue() { # <n> <state> <reason> [pull request...]
	local n="$1" state="$2" reason="$3" prs="[]"
	shift 3
	(($#)) && prs="$(printf '%s\n' "$@" | jq -s --arg up "$upstream" \
		'map({number: ., repository: {name: ($up | split("/")[1]), owner: {login: ($up | split("/")[0])}}})')"
	jq -n --arg state "$state" --arg reason "$reason" --argjson prs "$prs" \
		'{state: $state, stateReason: $reason, closedByPullRequestsReferences: $prs}' >"$work/upd-upstream-$n"
}
upstream_pr() { # <n> <state> <merge commit>
	jq -n --arg state "$2" --arg oid "$3" '{state: $state, mergeCommit: (if $oid == "" then null else {oid: $oid} end)}' \
		>"$work/upd-upstream-pr-$1"
}
upstream_issue 50 CLOSED COMPLETED 60
upstream_pr 60 MERGED "$at_tag"
upstream_issue 55 CLOSED COMPLETED 65 66
upstream_pr 65 CLOSED ""
upstream_pr 66 MERGED "$at_tag"
upstream_issue 51 OPEN ""
upstream_issue 52 CLOSED NOT_PLANNED 62
upstream_pr 62 MERGED "$at_tag"
upstream_issue 53 CLOSED COMPLETED
upstream_issue 54 CLOSED COMPLETED 64
upstream_pr 64 MERGED "$after_tag"
upstream_issue 56 CLOSED COMPLETED 67
upstream_pr 67 MERGED 0123456789012345678901234567890123456789
tracking() { # <n> <labels, comma-separated> <body>
	jq -n --argjson n "$1" --arg labels "$2" --arg body "$3" \
		'{number: $n, body: $body, labels: ($labels | split(",") | map(select(. != "") | {name: .}))}'
}
{
	tracking 424 manual-run "Once $upstream#50 is released, reapply at that version."
	tracking 425 bug,manual-run "Tracks ${upstream^^}#50 and $upstream#55."
	tracking 426 manual-run "Tracks $upstream#50 and $upstream#51."
	tracking 427 manual-run "Tracks $upstream#52."
	tracking 428 manual-run "Tracks $upstream#53."
	tracking 429 manual-run "Tracks $upstream#54."
	tracking 430 manual-run "Tracks $upstream#56."
	tracking 431 manual-run "Tracks $upstream#57, which the Workshop doesn't have."
	tracking 432 bug "Tracks $upstream#50, with no manual-run label."
	tracking 433 manual-run "Tracks #50 here, and other/$upstream#50 and x$upstream#50 elsewhere."
	tracking 434 manual-run ""
	tracking 41 manual-run "The Workshop's Release v9.9.9 is out."
} | jq -s . >"$work/upd-tracking"
out="$(update "$target")" || fail "update closes the tracking issues: it failed:"$'\n'"$out"
body="$(cat "$work/upd-body" 2>/dev/null || true)"
contains "update closes a tracking issue the tag delivers" "Closes #424, which tracked $upstream#50." "$body"
contains "update closes a tracking issue whose every upstream issue the tag delivers" \
	"Closes #425, which tracked $upstream#50 and $upstream#55." "$body"
equals "update closes only the delivered tracking issues" "Closes #41.,Closes #424,Closes #425" \
	"$(grep -o '^- Closes #[0-9]*\|^Closes #[0-9]*\.' <<<"$body" | sed 's/^- //' | paste -sd,)"
for n in 426 427 428 429 430 431 432 433 434; do
	equals "update leaves #$n open" "" "$(grep "#$n\b" <<<"$body" || true)"
done
# Issues that can't be read cost the reapply nothing: it closes only its own issue.
update_reset
echo 'not json' >"$work/upd-tracking"
out="$(update "$target")" || fail "update survives unreadable tracking issues: it failed:"$'\n'"$out"
contains "update warns when it can't read the tracking issues" "::warning::couldn't read" "$out"
equals "update with unreadable tracking issues closes only its own" "1" \
	"$(grep -c 'Closes #' "$work/upd-body" 2>/dev/null || echo 0)"
update_reset
git -C "$work/upstream" update-ref -d refs/heads/after
unset upstream

# A branch left on the origin by an earlier run (its pull request failed, or was closed) is the bot's: it's replaced.
update_reset
git -C "$target" switch -q -c leftover
git -C "$target" commit -q --allow-empty -m leftover
git -C "$target" push -q -f origin leftover:chore/41-reapply-workshop
git -C "$target" switch -q main && git -C "$target" branch -q -D leftover
update "$target" >/dev/null || fail "update replaces a leftover branch: it failed"
equals "update replaces a leftover branch" "chore(workshop): Reapply the Workshop v9.9.9" \
	"$(git -C "$work/origin.git" log -1 --format=%s chore/41-reapply-workshop)"

# A closed issue for the tag means a person declined that Release: no new issue or pull request until the next one.
update_reset
printf '[{"number": 5, "title": "Reapply the Workshop v9.9.9", "state": "CLOSED"}]\n' >"$work/upd-issues"
contains "update stops on a declined Release" "#5 was closed" "$(update "$target")"
equals "update opens nothing for a declined Release" "" "$(update_log | grep -E '^(issue|pr) create' || true)"

update_reset
git -C "$work/origin.git" branch -q -D chore/41-reapply-workshop 2>/dev/null || true
printf '[{"number": 4, "title": "Reapply the Workshop v9.9.8", "state": "OPEN"}, {"number": 7, "title": "Reapply the Workshop v9.9.9", "state": "OPEN"}]\n' >"$work/upd-issues"
update "$target" >/dev/null || fail "update reuses an open issue: it failed"
equals "update reuses an open issue" "" "$(update_log | grep '^issue create' || true)"
check "update names the branch for the reused issue" on_origin refs/heads/chore/7-reapply-workshop
contains "update labels the reused issue" "issue edit 7 --add-label manual-run" "$(update_log)"

# GitHub drops a label the token may not set, and says nothing: the label is read back, and a run without it fails.
update_reset
touch "$work/upd-label-dropped"
refused "update fails when the label doesn't stick" "manual-run" update "$target"
equals "update opens no pull request without the label" "" "$(update_log | grep '^pr create' || true)"

# The workflow runs the repository's own copy of the script, which reapply.sh replaces while bash is still reading it:
# a Release that changes the script must not leave the run reading the old file's offsets in the new one.
update_reset
git -C "$work/upstream" switch -q -c longer v9.9.9
{
	head -n 1 "$work/upstream/.github/scripts/workshop_update.sh"
	for i in $(seq 1 60); do echo "# A line this Release adds, $i, so every offset in the script moves."; done
	tail -n +2 "$work/upstream/.github/scripts/workshop_update.sh"
} >"$work/longer.sh"
cp "$work/longer.sh" "$work/upstream/.github/scripts/workshop_update.sh"
git -C "$work/upstream" commit -q -am longer ||
	fail "update survives reapply.sh replacing it: the upstream's commit failed"
git -C "$work/upstream" tag v9.9.10
echo v9.9.10 >"$work/upd-tag"
out="$(cd "$target" && PATH="$work/update-bin:$PATH" .github/scripts/workshop_update.sh 2>&1)" ||
	fail "update survives reapply.sh replacing it: it failed:"$'\n'"$out"
contains "update survives reapply.sh replacing it" \
	"pr create --base main --head chore/41-reapply-workshop --title chore(workshop): Reapply the Workshop v9.9.10" "$(update_log)"

update_reset
touch "$target/stray.txt"
refused "update fails when reapply.sh refuses" "uncommitted" update "$target"
equals "update opens no pull request when reapply.sh refuses" "" "$(update_log | grep '^pr create' || true)"

update_reset
WORKSHOP_URL="$work/no-such-workshop" refused "update says why the clone failed" "no-such-workshop" update "$target"
update_reset
unset WORKSHOP_URL

# --- Reapply: an open reapply pull request in the target stops a second one -----------------------------------------
part "Reapply: an open reapply pull request in the target stops a second one"

# Two sessions reapplying one repository at once open two pull requests that change the same files. The update's fake
# gh answers pr list from $work/upd-prs; the first fake gh fails it, as a gh that can't reach GitHub does.
target="$(fixture reapplied)"
apply "$target" >/dev/null
git -C "$target" add -A && git -C "$target" commit -q -m apply
printf 'changed\n' >>"$target/factory/checks.sh"
git -C "$target" commit -q -am local
reapply() { (PATH="$work/update-bin:$PATH" "$source_dir/reapply.sh" "$@") 2>&1; }
rm -f "$work"/upd-*
printf '[{"number": 3, "headRefName": "feature/3-other"}, {"number": 12, "headRefName": "chore/12-reapply-workshop"}]\n' \
	>"$work/upd-prs"
refused "reapply refuses while a reapply PR is open" "#12 (chore/12-reapply-workshop)" reapply "$target"
check "a refused reapply changes no file" grep -qx changed "$target/factory/checks.sh"
equals "a refused reapply leaves the tree clean" "" "$(git -C "$target" status --porcelain)"
out="$(reapply --force "$target")" || fail "reapply --force runs:"$'\n'"$out"
check "reapply --force replaces the files anyway" cmp -s "$source_dir/factory/checks.sh" "$target/factory/checks.sh"
git -C "$target" checkout -q -- . && git -C "$target" clean -fdq
printf '[{"number": 3, "headRefName": "feature/3-other"}]\n' >"$work/upd-prs"
out="$(reapply "$target")" || fail "reapply with no reapply PR open runs:"$'\n'"$out"
check "reapply with no reapply PR open replaces the files" cmp -s "$source_dir/factory/checks.sh" "$target/factory/checks.sh"
git -C "$target" checkout -q -- . && git -C "$target" clean -fdq
out="$("$source_dir/reapply.sh" "$target" 2>&1)" || fail "reapply runs when gh can't reach GitHub:"$'\n'"$out"
contains "reapply says when it couldn't check for an open reapply PR" "couldn't check" "$out"
check "reapply carries on when it couldn't check" cmp -s "$source_dir/factory/checks.sh" "$target/factory/checks.sh"
rm -f "$work"/upd-*

# --- Labels: the missing ones are created on the origin's repository, the rest left as they are --------------------
part "Labels: the missing ones are created on the origin's repository, the rest left as they are"

target="$(fixture labelled)"
git -C "$target" remote add origin https://github.com/acme/Demo.git
printf 'workshop\nnuget\n' >"$work/gh-labels"
: >"$work/gh.log"
out="$(apply --dry-run "$target")"
contains "dry run names a missing label" "manual-run" "$out"
equals "dry run creates no label" "" "$(grep '^label create' "$work/gh.log" || true)"
out="$(apply "$target")"
log="$(cat "$work/gh.log")"
contains "lists the origin's labels" "label list --repo acme/Demo" "$log"
contains "creates a missing Workshop label" "label create workshop:in-progress --repo acme/Demo --color 1d76db" "$log"
contains "creates a missing Dependabot label" "label create dependencies --repo acme/Demo" "$log"
contains "creates the semver labels" "label create semver:minor --repo acme/Demo" "$log"
equals "leaves an existing label alone" "" "$(grep -E '^label create (workshop|nuget) ' "$work/gh.log" || true)"
equals "creates each missing label once" "12" "$(grep -c '^label create' "$work/gh.log")"
equals "writes the origin's repository into the config" "acme/Demo" "$(jq -r '.repository' "$target/factory/config.json")"
contains "reports what it created" "Created 12 labels" "$out"
# A second apply, as an update does, replaces the list whole: no entry the last one recorded is kept.
jq --tab '.owned = ["stale/"]' "$target/factory/workshop.json" >"$work/stamp" && mv "$work/stamp" "$target/factory/workshop.json"
git -C "$target" add -A && git -C "$target" commit -q -m applied
apply "$target" >/dev/null
equals "a second apply records only owned.txt's list" "$owned_list" "$(jq -c '.owned' "$target/factory/workshop.json")"

target="$(fixture renamed)"
git -C "$target" remote add origin git@github.com:acme/Renamed.git
: >"$work/gh-labels"
mkdir -p "$target/factory"
printf '{"labels": {"queue": "build-me", "inProgress": "building", "needsInfo": "asked", "needsHuman": "stuck"}}\n' >"$target/factory/config.json"
git -C "$target" add -A && git -C "$target" commit -q -m config
: >"$work/gh.log"
apply "$target" >/dev/null
log="$(cat "$work/gh.log")"
contains "follows a renamed queue label" "label create build-me --repo acme/Renamed" "$log"
contains "follows a renamed needs-human label" "label create stuck --repo acme/Renamed" "$log"
equals "doesn't create the default name of a renamed label" "" "$(grep -E '^label create workshop(:|\s)' "$work/gh.log" || true)"
equals "adds the repository to a config that has none" "acme/Renamed" "$(jq -r '.repository' "$target/factory/config.json")"
# Whether a person reviews protected changes is each repository's own decision, so an apply never writes it: neither
# into the config it seeds nor into one it rewrites.
equals "an apply adds no personReviewsProtected to a new or existing config" "false false" \
	"$seeded_names_review $(jq 'has("personReviewsProtected")' "$target/factory/config.json")"
jq --tab '.repository = "acme/Kept"' "$target/factory/config.json" >"$work/config" && mv "$work/config" "$target/factory/config.json"
git -C "$target" add -A && git -C "$target" commit -q -m kept
out="$(unset WORKSHOP_TRUSTED_REPOSITORIES && apply "$target")" || fail "applies with WORKSHOP_TRUSTED_REPOSITORIES unset:"$'\n'"$out"
contains "says to trust the repository it names, with the variable unset" "Add acme/Kept to WORKSHOP_TRUSTED_REPOSITORIES" "$out"
equals "reads an unset WORKSHOP_TRUSTED_REPOSITORIES as empty" "" "$(grep 'unbound variable' <<<"$out" || true)"
out="$(WORKSHOP_TRUSTED_REPOSITORIES='' apply "$target")"
equals "keeps the repository a config names" "acme/Kept" "$(jq -r '.repository' "$target/factory/config.json")"
contains "says to trust the repository it names" "Add acme/Kept to WORKSHOP_TRUSTED_REPOSITORIES" "$out"
out="$(WORKSHOP_TRUSTED_REPOSITORIES="acme/Other, ACME/kept" apply "$target")"
equals "says nothing of a repository that's trusted" "" "$(grep WORKSHOP_TRUSTED_REPOSITORIES <<<"$out" || true)"
out="$(WORKSHOP_TRUSTED_REPOSITORIES="acme/Kept2 acme/Ke" apply "$target")"
contains "matches a trusted repository's whole name" "Add acme/Kept to WORKSHOP_TRUSTED_REPOSITORIES" "$out"

target="$(fixture signed-out)"
git -C "$target" remote add origin https://github.com/acme/Out.git
touch "$work/gh-signed-out"
: >"$work/gh.log"
out="$(apply "$target")" || fail "a signed-out gh doesn't fail apply"
rm "$work/gh-signed-out"
equals "signed out: creates nothing" "" "$(grep '^label create' "$work/gh.log" || true)"
contains "signed out: leaves the labels for a person" "gh label create workshop --repo acme/Out" "$out"

target="$(fixture no-origin)"
: >"$work/gh.log"
out="$(apply "$target")"
equals "no GitHub origin: calls no gh" "" "$(cat "$work/gh.log")"
contains "no GitHub origin: leaves the labels for a person" "gh label create manual-run" "$out"
equals "no GitHub origin: names no repository" "" "$(jq -r '.repository // empty' "$target/factory/config.json")"
contains "no GitHub origin: says to set the repository" "Set repository in factory/config.json" "$out"

# --- release-docs-only.sh: a release blog pull request runs only the lints --------------------------------------------
part "release-docs-only.sh: a release blog pull request runs only the lints"

docs_only() { printf '%s\n' "$@" | bash "$source_dir/factory/release-docs-only.sh" && echo 0 || echo $?; }

# The files a Release writes: the Releases table in both READMEs, the blog's index and one post, and the Pages site.
equals "docs only: a release's files" "0" \
	"$(docs_only README.md docs/README.md docs/blogs/README.md docs/blogs/2026-12-14-pr-1-fix.md docs/index.html)"
equals "docs only: a code file too" "1" "$(docs_only README.md docs/README.md src/App/App.cs)"
equals "docs only: another docs file" "1" "$(docs_only docs/CODING_STANDARDS.md)"
equals "docs only: a file in a folder under the blog" "1" "$(docs_only docs/blogs/img/a.png)"
equals "docs only: no files" "1" "$(docs_only)"

# --- install-chromium.sh: Playwright's own driver installs Chromium, with no PowerShell ------------------------------
part "install-chromium.sh: Playwright's own driver installs Chromium, with no PowerShell"

# A browser test project's build output as Playwright for .NET lays it out: the CLI, and a Node binary per OS and
# architecture. Each fake node logs its folder and its arguments, so a case can see which one ran and how.
fake_driver() {
	local folder="$1" platform
	shift
	mkdir -p "$folder/bin/Release/net11.0/.playwright/package"
	: >"$folder/bin/Release/net11.0/.playwright/package/cli.js"
	for platform in "$@"; do
		mkdir -p "$folder/bin/Release/net11.0/.playwright/node/$platform"
		printf '#!/usr/bin/env bash\nprintf "%%s %%s\\n" %s "$*" >>"%s/node.log"\n' "$platform" "$folder" \
			>"$folder/bin/Release/net11.0/.playwright/node/$platform/node"
		chmod +x "$folder/bin/Release/net11.0/.playwright/node/$platform/node"
	done
}
install_chromium() { bash "$source_dir/factory/install-chromium.sh" "$@" 2>&1 && echo "exit 0" || echo "exit $?"; }
case "$(uname -s)" in Linux) here_os=linux ;; Darwin) here_os=darwin ;; *) here_os=other ;; esac
case "$(uname -m)" in x86_64 | amd64) here_arch=x64 ;; aarch64 | arm64) here_arch=arm64 ;; *) here_arch=other ;; esac
here="$here_os-$here_arch"
other="$here_os-$([[ "$here_arch" == x64 ]] && echo arm64 || echo x64)"
cli="$work/pw-both/bin/Release/net11.0/.playwright/package/cli.js"

fake_driver "$work/pw-both" "$here" "$other"
out="$(install_chromium "$work/pw-both")"
equals "install-chromium: succeeds" "exit 0" "$(tail -n 1 <<<"$out")"
equals "install-chromium: runs this machine's node with the CLI, once" "$here $cli install chromium" \
	"$(cat "$work/pw-both/node.log")"

fake_driver "$work/pw-other" "$other"
out="$(install_chromium "$work/pw-other")"
equals "install-chromium: no node for this machine fails" "exit 1" "$(tail -n 1 <<<"$out")"
contains "install-chromium: names the node it looked for" \
	"$work/pw-other/bin/Release/net11.0/.playwright/node/$here/node" "$out"
check "install-chromium: runs no other machine's node" test ! -e "$work/pw-other/node.log"

mkdir -p "$work/pw-none/bin/Release/net11.0"
out="$(install_chromium "$work/pw-none")"
equals "install-chromium: no driver fails" "exit 1" "$(tail -n 1 <<<"$out")"
contains "install-chromium: names where it looked" "$work/pw-none/bin/Release" "$out"

out="$(install_chromium)"
equals "install-chromium: no folder is a usage error" "exit 2" "$(tail -n 1 <<<"$out")"

check "checks.sh installs Chromium with install-chromium.sh" grep -q 'factory/install-chromium.sh' \
	"$source_dir/factory/checks.sh"
check "checks.sh needs no PowerShell" bash -c "! grep -qE '\\bpwsh\\b|playwright\\.ps1' '$source_dir/factory/checks.sh'"

# --- checks.sh reruns a failed test once ---------------------------------------------------------------------------
part "checks.sh reruns a failed test once"

# A fake dotnet for these runs only: the solution lists one test project, or two while $work/two-projects exists,
# which MSBuild says is a test project (or can't read, while $work/msbuild-fails exists), and the steps before the
# tests pass. A test run writes a TRX report in which one test of three failed, a theory's two cases, and exits 2, or
# one that passed while $work/tests-pass exists; it writes a coverage file and a file of its own too. A rerun (one
# with --filter-method) logs its arguments, writes a report and exits with $work/rerun-code. ReportGenerator logs its
# arguments to $work/tool.log and writes its three files, one made of the coverage files it was given. `run` is the
# real dotnet, which runs the summary, with the person's own HOME, where its caches are, and a full path as its
# TMPDIR. Each writes by name in the folder it's given, as a program that follows a link does. Before a program
# writes, it runs $work/at-<restore, build, test, rerun, tool or summary> when that's there, and after it wrote, it
# leaves $work/waiting and waits when $work/wait names it. A test run, a rerun, ReportGenerator and the summary each
# note in $work/folders the run's folder they were told to write in, its mode and their TMPDIR, and a first test run
# notes in $work/held what the temporary and the cache folder hold. A first test run also runs $work/leave, when it's
# there, with its results folder. Once the summary is written, $work/at-summarized runs when it's there.
mkdir -p "$work/dotnet-bin" "$work/reports" "$work/home"
# Every run of checks.sh in this part gets a HOME of the test's own, so none touches the person's cache folder.
export PERSON_HOME="${HOME:-}" HOME="$work/home"
cat >"$work/reports/failed.trx" <<'TRX'
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
<Results>
<UnitTestResult testId="1" testName="Fx.Tests.Outer.Passes" outcome="Passed" />
<UnitTestResult testId="2" testName="Fx.Tests.Outer+Inner.Flaky(n: 1)" outcome="Failed" />
<UnitTestResult testId="3" testName="Fx.Tests.Outer+Inner.Flaky(n: 2)" outcome="Failed" />
</Results>
<TestDefinitions>
<UnitTest id="1"><TestMethod className="Fx.Tests.Outer" name="Passes" /></UnitTest>
<UnitTest id="2"><TestMethod className="Fx.Tests.Outer+Inner" name="Flaky" /></UnitTest>
<UnitTest id="3"><TestMethod className="Fx.Tests.Outer+Inner" name="Flaky" /></UnitTest>
</TestDefinitions>
</TestRun>
TRX
cat >"$work/reports/passed.trx" <<'TRX'
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
<Results>
<UnitTestResult testId="1" testName="Fx.Tests.Outer.Passes" outcome="Passed" />
</Results>
<TestDefinitions>
<UnitTest id="1"><TestMethod className="Fx.Tests.Outer" name="Passes" /></UnitTest>
</TestDefinitions>
</TestRun>
TRX
sed 's/Outer.Passes/Outer.Rerun/' "$work/reports/passed.trx" >"$work/reports/rerun.trx"
cat >"$work/dotnet-bin/dotnet" <<'FAKE'
#!/usr/bin/env bash
# What a caller exported for bash reaches this one too.
set +efu +o pipefail
unset GLOBIGNORE
at() { [[ ! -x "$FAKE_WORK/at-$1" ]] || "$FAKE_WORK/at-$1"; }
note_folder() {
	local folder="$2"
	while [[ "$folder" == */* && "${folder##*/}" != workshop-run.* ]]; do folder="${folder%/*}"; done
	printf '%s\t%s\t%s\t%s\n' "$1" "$(readlink -f "$folder")" "$(stat -c %a "$folder")" "$TMPDIR" >>"$FAKE_WORK/folders"
}
wait_at() {
	[[ -e "$FAKE_WORK/wait" && "$(cat "$FAKE_WORK/wait")" == "$1" ]] || return 0
	touch "$FAKE_WORK/waiting"
	exec sleep 60
}
case "$1" in
run)
	if [[ "$*" == *summary.cs* && "$*" != *--failed* ]]; then
		note_folder summary "${!#}"
		at summary
	fi
	# A copy of checks.sh alone has no summary.cs beside it, so it gets the Workshop's.
	args=()
	for arg in "$@"; do args+=("${arg/#"$FAKE_WORK/limited/"/"$FAKE_SOURCE/"}"); done
	export HOME="$PERSON_HOME" TMPDIR="$FAKE_WORK"
	[[ "$*" == *summary.cs* && "$*" != *--failed* && -x "$FAKE_WORK/at-summarized" ]] || exec "$REAL_DOTNET" "${args[@]}"
	"$REAL_DOTNET" "${args[@]}" || exit
	at summarized
	;;
restore) at restore ;;
build)
	printf '%s\n' "$*" >>"$FAKE_WORK/build.log"
	at build
	wait_at build
	;;
sln)
	printf 'Project(s)\n----------\ntests/Fx.Tests/Fx.Tests.csproj\n'
	[[ ! -e "$FAKE_WORK/two-projects" ]] || echo tests/Gx.Tests/Gx.Tests.csproj
	;;
msbuild)
	[[ -e "$FAKE_WORK/msbuild-fails" ]] && { echo "error MSB4025: The project file could not be loaded."; exit 1; }
	echo '{"Properties":{"IsTestProject":"","IsTestingPlatformApplication":"true"}}'
	;;
tool)
	printf '%s\n' "$*" >>"$FAKE_WORK/tool.log"
	at tool
	for arg in "$@"; do
		case "$arg" in
		-reports:*) reports="${arg#-reports:}" ;;
		-targetdir:*) target="${arg#-targetdir:}" ;;
		esac
	done
	[[ -n "${target:-}" ]] || exit 0
	note_folder tool "$target"
	mkdir -p "$target"
	{ echo merged && cat "${reports%/*}"/*.cobertura.xml; } >"$target/Cobertura.xml"
	wait_at tool
	echo "fake text summary" >"$target/Summary.txt"
	echo "fake Markdown summary" >"$target/SummaryGithub.md"
	;;
test)
	results="" trx="" coverage="" rerun=false
	at_event=test
	[[ "$*" == *--filter-method* ]] && at_event=rerun
	while (($# > 0)); do
		case "$1" in
		--results-directory) results="$2" ;;
		--report-xunit-trx-filename) trx="$2" ;;
		--coverage-output) coverage="$2" ;;
		--filter-method)
			printf '%s\n' "$*" >>"$FAKE_WORK/rerun.log"
			rerun=true
			break
			;;
		esac
		shift
	done
	note_folder "$at_event" "$results"
	if [[ "$at_event" == test ]]; then
		for folder in "$FAKE_WORK/row-tmp" "$FAKE_WORK/row-home/.cache"; do
			for held in "$folder"/*; do [[ ! -e "$held" ]] || readlink -f "$held"; done
		done >"$FAKE_WORK/held"
	fi
	at "$at_event"
	mkdir -p "$results"
	if [[ "$rerun" == true ]]; then
		echo "the rerun's output"
		cat "$FAKE_WORK/reports/rerun.trx" >"$results/$trx"
		wait_at rerun
		exit "$(cat "$FAKE_WORK/rerun-code")"
	fi
	name="${trx%.trx}" outcome=failed left=shot.txt
	[[ ! -e "$FAKE_WORK/tests-pass" ]] || outcome=passed
	[[ "$name" == Fx.Tests ]] || left=log.txt
	cat "$FAKE_WORK/reports/$outcome.trx" >"$results/$trx"
	[[ ! -e "$FAKE_WORK/wait-early" ]] || wait_at test
	mkdir -p "$results/attachments"
	echo "left by $name" >"$results/attachments/$left"
	[[ ! -x "$FAKE_WORK/leave" ]] || "$FAKE_WORK/leave" "$results"
	wait_at test
	echo "coverage of $name" >"$results/$coverage"
	[[ "$outcome" == failed ]] || exit 0
	printf '  total: 3\n  failed: 2\n'
	exit 2
	;;
esac
exit 0
FAKE
chmod +x "$work/dotnet-bin/dotnet"
REAL_DOTNET="$(command -v dotnet)"
export REAL_DOTNET FAKE_WORK="$work" FAKE_SOURCE="$source_dir"

rerun_dir="$work/rerun"
mkdir -p "$rerun_dir/tests/Fx.Tests"
(
	cd "$rerun_dir"
	git init -q -b main
	project tests/Fx.Tests/Fx.Tests.csproj "" mtp
	printf '<Solution />\n' >Fx.slnx
	mkdir -p .config
	printf '{ "version": 1, "isRoot": true, "tools": { "dotnet-reportgenerator-globaltool": { "version": "5.6.3", "commands": [ "reportgenerator" ] } } }\n' \
		>.config/dotnet-tools.json
	git add -A && git commit -q -m init
)
run_checks() { (PATH="$work/dotnet-bin:$PATH" "$source_dir/factory/checks.sh" --in "$rerun_dir") 2>&1; }

echo 0 >"$work/rerun-code"
: >"$work/rerun.log"
out="$(run_checks)" || fail "a test that passes when rerun doesn't fail the checks:"$'\n'"${out: -3000}"
equals "reruns only the failed test's method, once" \
	"--filter-method Fx.Tests.Outer+Inner.Flaky" \
	"$(grep -o -- '--filter-method [^ ]*' "$work/rerun.log" | tr '\n' ' ' | sed 's/ $//')"
equals "reruns without coverage" "" "$(grep -- --coverage "$work/rerun.log" || true)"
equals "lists the flaky test in flaky.tsv" "Fx.Tests"$'\t'"Fx.Tests.Outer+Inner.Flaky" \
	"$(cat "$rerun_dir/TestResults/flaky.tsv")"
contains "names the flaky test in its output" "Flaky: they passed when rerun" "$out"
equals "prints the first run's test count only" "1" "$(grep -c '^ *total:' <<<"$out")"
contains "records the test step as flaky" $'flaky\t' "$(grep 'dotnet test Fx.Tests' "$rerun_dir/TestResults/steps.tsv")"
contains "names the flaky test in the summary" "### Flaky tests" "$(cat "$rerun_dir/TestResults/summary.md")"

echo 2 >"$work/rerun-code"
: >"$work/rerun.log"
code=0
out="$(run_checks)" || code=$?
equals "a test that fails again fails the checks with the test run's code" "2" "$code"
contains "says the failed tests failed again" "Fx.Tests's failed tests failed again" "$out"
check "lists no flaky test when it fails again" test ! -e "$rerun_dir/TestResults/flaky.tsv"

touch "$work/tests-pass"
: >"$work/rerun.log"
: >"$work/tool.log"
out="$(run_checks)" || fail "passing tests pass the checks:"$'\n'"${out: -3000}"
equals "reruns nothing when the tests pass" "" "$(cat "$work/rerun.log")"
# The filter is fixed, never built from project names, which a job could name to hide its own code from the Gate.
contains "leaves test assemblies and the AppHost out of the merged coverage by a fixed filter" \
	"-assemblyfilters:-*.Tests*;-AppHost " "$(cat "$work/tool.log") "

# A project MSBuild can't read fails the checks, naming it, instead of being left out of the tests.
touch "$work/msbuild-fails"
code=0
out="$(run_checks)" || code=$?
check "a project MSBuild can't read fails the checks" test "$code" -ne 0
contains "names the project MSBuild can't read" "MSBuild couldn't say whether tests/Fx.Tests/Fx.Tests.csproj is" "$out"
rm "$work/msbuild-fails" "$work/tests-pass"

# What a run writes in TestResults/, when a link is planted there, when the folder isn't the run's own any more, and when
# nothing is planted. Outside the tree, a folder holds a file at each name a run writes, dated long ago.
own="$rerun_dir/TestResults"
outside="$work/outside-results"
moved="$work/moved-results"
row_tmp="$work/row-tmp"
row_home="$work/row-home"
# A path relative to the folder a run is started from leads elsewhere than one relative to the tree.
started_from="$work/started/from"
result_names=(steps.tsv .timed-out flaky.tsv summary.md Fx.Tests.trx Fx.Tests.cobertura.xml rerun/Fx.Tests.log
	rerun/Fx.Tests.trx coverage/Cobertura.xml coverage/Summary.txt coverage/SummaryGithub.md attachments/shot.txt
	checks-passed checks-ignored checks-files)
mkdir -p "$work/limited/factory" "$rerun_dir/tests/Gx.Tests" "$started_from"
cp "$source_dir/factory/checks.sh" "$work/limited/factory/checks.sh"
echo '{ "checks": { "slowTestTimeoutSeconds": 2 } }' >"$work/limited/factory/config.json"
printf '#!/bin/sh\nexit 0\n' >"$work/dotnet-bin/docker"
# Right after the run makes TestResults/, swaps it once when $work/at-start is there, and notes that it did. Right after
# the first folder is made in TestResults/, the same goes for that folder and $work/at-made. Right after the folder that
# $work/below names is made below a new-* folder there (that folder itself when it's empty), runs $work/at-below with
# the folder's path, once, and notes that path in $work/planted-in.
cat >"$work/dotnet-bin/mkdir" <<FAKE
#!/bin/sh
"$(command -v mkdir)" "\$@" || exit
for made; do :; done
case "\$made" in *TestResults)
	if [ -x "$work/at-start" ]; then
		rm "$work/at-start" && mv "$own" "$moved" && ln -s "$outside" "$own" && touch "$work/swapped"
	fi
	;;
esac
if [ -x "$work/at-made" ] && [ "\$(readlink -f "\$(dirname "\$made")")" = "$(readlink -f "$rerun_dir")/TestResults" ]; then
	rm "$work/at-made" && mv "\$made" "$moved" && ln -s "$outside" "\$made" && touch "$work/swapped"
fi
[ -x "$work/at-below" ] || exit 0
full="\$(readlink -f "\$made")"
case "\$full" in "$(readlink -f "$rerun_dir")/TestResults/new-"*)
	below="\${full#"$(readlink -f "$rerun_dir")/TestResults/new-"}"
	case "\$below" in */*) below="\${below#*/}" ;; *) below="" ;; esac
	if [ "\$below" = "\$(cat "$work/below")" ]; then
		"$(command -v mv)" "$work/at-below" "$work/below-now" && "$work/below-now" "\$full" &&
			printf '%s\n' "\$full" >"$work/planted-in"
	fi
	;;
esac
FAKE
# Right after the run cleared TestResults/, runs $work/at-cleared, once, and notes that it did.
cat >"$work/dotnet-bin/find" <<FAKE
#!/bin/sh
"$(command -v find)" "\$@"
code=\$?
if [ -x "$work/at-cleared" ] && [ "\$(pwd -P)" = "$(readlink -f "$rerun_dir")/TestResults" ]; then
	"$(command -v mv)" "$work/at-cleared" "$work/cleared-now" && "$work/cleared-now" && touch "$work/swapped"
fi
exit "\$code"
FAKE
# Once the list of a pass's files goes to its new file in TestResults/, runs $work/at-listed with the suffix that file
# shares with the pass's other two records, once, before that list is written, and notes that it did. Any other sort is
# the real one.
cat >"$work/dotnet-bin/sort" <<FAKE
#!/usr/bin/env bash
[[ -x "$work/at-listed" && "\$*" == *"-k 3"* ]] || exec "$(command -v sort)" "\$@"
"$(command -v mv)" "$work/at-listed" "$work/listed-now"
"$(command -v sort)" "\$@" >"$work/sorted" || exit
for ((tries = 0; tries < 100; tries++)); do
	list="\$(echo "$own/checks-files."*)"
	if [[ -e "\$list" ]]; then
		"$work/listed-now" "\${list##*/checks-files.}" && printf '%s\n' "\${list##*/checks-files.}" >"$work/planted-in"
		break
	fi
	sleep 0.1
done
cat "$work/sorted"
FAKE
# Right before a file named as $work/open says is opened to be read, runs $work/at-open, once, and notes that it did.
# dd and mkfifo are held to what the uutils ones take and say, which Ubuntu has: no argument that isn't UTF-8, and no
# name in dd's error.
only_utf8='printf "%s\n" "$@" | iconv -f UTF-8 -t UTF-8 >/dev/null 2>&1 ||
	{ echo "error: invalid UTF-8 was detected in one or more arguments" >&2 && exit 1; }'
cat >"$work/dotnet-bin/dd" <<FAKE
#!/bin/sh
$only_utf8
for arg; do
	case "\$arg" in if=*) read="\${arg##*/}" ;; esac
done
if [ -x "$work/at-open" ] && [ "\$read" = "\$(cat "$work/open")" ]; then
	"$(command -v mv)" "$work/at-open" "$work/open-now" && "$work/open-now" && touch "$work/swapped"
fi
"$(command -v dd)" "\$@" 2>/dev/null || { echo "dd: it failed" >&2 && exit 1; }
FAKE
# What makes a named pipe under any name, which Ubuntu's mkfifo doesn't.
printf '#!/usr/bin/env python3\nimport os, sys\nfor name in sys.argv[1:]: os.mkfifo(name)\n' >"$work/any-pipe"
chmod +x "$work/any-pipe"
cat >"$work/dotnet-bin/mkfifo" <<FAKE
#!/bin/sh
$only_utf8
exec "$(command -v mkfifo)" "\$@"
FAKE
# The same for a file that tar reads, which its last argument names.
cat >"$work/dotnet-bin/tar" <<FAKE
#!/bin/sh
for read; do :; done
if [ -x "$work/at-open" ] && [ "\${read##*/}" = "\$(cat "$work/open")" ]; then
	"$(command -v mv)" "$work/at-open" "$work/open-now" && "$work/open-now" && touch "$work/swapped"
fi
exec "$(command -v tar)" "\$@"
FAKE
# Right before the first of these that runs from inside TestResults/ does its work, runs $work/at-inside, once.
for tool in rm mv; do
	cat >"$work/dotnet-bin/$tool" <<FAKE
#!/bin/sh
if [ -x "$work/at-inside" ] && [ "\$(pwd -P)" = "$(readlink -f "$rerun_dir")/TestResults" ]; then
	"$(command -v mv)" "$work/at-inside" "$work/inside-now" && "$work/inside-now" && touch "$work/swapped"
fi
exec "$(command -v "$tool")" "\$@"
FAKE
done
# What can happen while a run goes on: each is a script a row puts at an event.
cat >"$work/plant-links" <<FAKE
#!/usr/bin/env bash
mkdir -p "$own/rerun" "$own/coverage" "$own/attachments"
for name in ${result_names[*]}; do ln -sfn "$outside/\$name" "$own/\$name"; done
FAKE
cat >"$work/plant-folders" <<FAKE
#!/usr/bin/env bash
for name in rerun coverage attachments; do rm -rf "$own/\$name" && ln -s "$outside/\$name" "$own/\$name"; done
FAKE
printf '#!/bin/sh\nln -s "%s/attachments" "%s/attachments"\n' "$outside" "$own" >"$work/plant-attachments"
printf '#!/bin/sh\nmv "%s" "%s" && ln -s "%s" "%s"\n' "$own" "$moved" "$outside" "$own" >"$work/swap"
printf '#!/bin/sh\nmv "%s" "%s" && cp -a "%s" "%s"\n' "$own" "$moved" "$outside" "$own" >"$work/replace"
printf '#!/bin/sh\nrm -rf "%s"\n' "$own" >"$work/remove"
cat >"$work/make-attachments" <<FAKE
#!/bin/sh
mkdir "$own/attachments"
for name in shot.txt stray.txt; do echo "another text" >"$own/attachments/\$name"; done
FAKE
printf '#!/bin/sh\nmv "%s/attachments" "%s" && ln -s "%s/attachments" "%s/attachments"\n' "$own" "$moved" "$outside" "$own" \
	>"$work/swap-attachments"
# The folder the run made to copy its results into is the one there that has none of the results' names.
cat >"$work/swap-new" <<FAKE
#!/bin/sh
new="\$(find "$own" -mindepth 1 -maxdepth 1 -type d ! -name rerun ! -name coverage ! -name attachments)"
mv "\$new" "$moved" && ln -s "$outside" "\$new"
FAKE
# What arms a swap: the fakes above act only from then on.
for event in inside made below open; do
	printf '#!/bin/sh\ncp "%s" "%s"\n' "$work/to-arm" "$work/at-$event" >"$work/arm-$event"
done
chmod +x "$work/dotnet-bin/"* "$work/"{plant-links,plant-folders,plant-attachments,swap,replace,remove,make-attachments} \
	"$work/"{swap-attachments,swap-new,arm-inside,arm-made,arm-below,arm-open}

# happens ACTION EVENT...: what the row has happen as each of the events starts.
happens() {
	local action="$1" event
	shift
	for event in "$@"; do cp "$work/$action" "$work/at-$event"; done
}
new_row() {
	local name
	rm -rf "$own" "$moved" "$outside" "$row_tmp" "$row_home" "$work/"{at-*,{inside,below,cleared,listed,open}-now,to-arm,swapped} \
		"$work/"{below,open,swapped-in,first,planted-in,leave,left,odd,sorted} "$work/"{wait,wait-early,waiting,tests-pass,two-projects,folders,held,build.log,seen}
	mkdir -p "$outside/rerun" "$outside/coverage" "$outside/attachments" "$row_tmp" "$row_home"
	for name in "${result_names[@]}" victim; do echo "kept: $name" >"$outside/$name"; done
	find "$outside" -exec touch -d @1000000000 {} +
	untouched="$(folder_state "$outside")"
	project "$rerun_dir/tests/Fx.Tests/Fx.Tests.csproj" "" mtp
	project "$rerun_dir/tests/Gx.Tests/Gx.Tests.csproj" "" mtp
	echo 0 >"$work/rerun-code"
	# A run that fails before its tests notes nothing, which the row's checks then say.
	: >"$work/folders" && : >"$work/held"
	runs="$source_dir"
	row_env=(HOME="$row_home")
	row_args=(--merge)
}
# The one test project is in the slow tier, and its run hangs past the limit of 2 seconds.
slow_and_hangs() {
	project "$rerun_dir/tests/Fx.Tests/Fx.Tests.csproj" Aspire.Hosting.Testing mtp
	echo test >"$work/wait"
	runs="$work/limited"
}
# Each entry's name, kind, time, size and text.
folder_state() { (cd "$1" && find . -printf '%P %y %T@ %s\n' && grep -r '' .) | LC_ALL=C sort; }
# Runs the checks for a row, leaving its exit code in code, and what it printed in out and errors. A caller's CDPATH
# changes nothing.
row_checks() {
	code=0
	(
		cd "$started_from"
		CDPATH="$outside" TMPDIR="$row_tmp" PATH="$work/dotnet-bin:$PATH" timeout 120 env "${row_env[@]}" \
			"$runs/factory/checks.sh" "${row_args[@]}" --in "$rerun_dir"
	) >"$work/row.out" 2>"$work/row.err" || code=$?
	out="$(cat "$work/row.out")" errors="$(cat "$work/row.err")"
}
# The same, with TERM, or the signal given, to the run's whole process group once the program that $work/wait names has
# written its files.
interrupted_checks() {
	local signal="${1:-TERM}" pid tries
	code=0
	TMPDIR="$row_tmp" HOME="$row_home" PATH="$work/dotnet-bin:$PATH" setsid "$runs/factory/checks.sh" --merge --in "$rerun_dir" \
		>"$work/row.out" 2>"$work/row.err" &
	pid=$!
	for ((tries = 0; tries < 600; tries++)); do
		[[ ! -e "$work/waiting" ]] || break
		sleep 0.1
	done
	check "$name (the run reaches its wait)" test -e "$work/waiting"
	kill -s "$signal" -- "-$pid" 2>/dev/null || true
	wait "$pid" 2>/dev/null || code=$?
	out="$(cat "$work/row.out")" errors="$(cat "$work/row.err")"
}
# A file in TestResults/ that is a plain one, with its text.
own_text() { if [[ -f "$own/$1" && ! -L "$own/$1" ]]; then cat "$own/$1"; else echo "no plain file"; fi; }
# Each step's outcome and name, one a line, from the tests on.
own_steps() { own_text steps.tsv | awk -F'\t' '/dotnet test|Coverage|The checks after|no plain file/ { print $1 " " $3 }'; }
not_zero() { check "$name (the exit code isn't 0)" test "$code" -ne 0; }

for row in "links planted during the build" "links planted as each program starts" "links to folders" \
	"a link where another file's folder goes" "links planted before a step that fails" "links planted before an interrupt" \
	"links planted before a slow run's time limit" "a folder swapped for a link as the results are moved" \
	"the new folder swapped for a link as the results are moved" "the new folder swapped for a link as it's made"; do
	name="writes through no link planted in TestResults/: $row"
	new_row
	happens plant-links build
	case "$row" in
	*"each program starts") happens plant-links build "test" rerun tool summary ;;
	*"to folders") happens plant-folders build "test" rerun tool ;;
	*"file's folder goes") happens plant-attachments build ;;
	*"step that fails") echo 2 >"$work/rerun-code" ;;
	*interrupt) echo test >"$work/wait" ;;
	*limit) slow_and_hangs ;;
	"a folder swapped"*) happens make-attachments build && happens arm-inside tool && cp "$work/swap-attachments" "$work/to-arm" ;;
	"the new folder"*moved) rm "$work/at-build" && happens arm-inside tool && cp "$work/swap-new" "$work/to-arm" ;;
	"the new folder"*made) rm "$work/at-build" && happens arm-made tool && cp "$work/swap-new" "$work/to-arm" ;;
	esac
	if [[ "$row" == *interrupt ]]; then interrupted_checks; else row_checks; fi
	equals "$name" "$untouched" "$(folder_state "$outside")"
	case "$row" in
	*swapped*)
		check "$name (it was swapped)" test -e "$work/swapped"
		if [[ "$row" == *made ]]; then
			not_zero
			check "$name (no record of a pass)" test ! -e "$own/checks-passed"
		elif ((code == 0)); then
			check "$name (attachments/ is a real folder)" test ! -L "$own/attachments"
			equals "$name (attachments/shot.txt)" "left by Fx.Tests" "$(own_text attachments/shot.txt)"
		fi
		;;
	*"step that fails")
		equals "$name (the exit code)" 2 "$code"
		equals "$name (steps.tsv)" $'failed dotnet test Fx.Tests\nnotrun The checks after dotnet test Fx.Tests' "$(own_steps)"
		contains "$name (summary.md)" "dotnet test Fx.Tests" "$(own_text summary.md)"
		;;
	*interrupt) not_zero ;;
	*limit)
		not_zero
		contains "$name (says so)" "checks.sh: Fx.Tests timed out after 2 seconds" "$errors"
		;;
	*)
		equals "$name (the exit code)" 0 "$code"
		contains "$name (steps.tsv)" "flaky dotnet test Fx.Tests" "$(own_steps)"
		equals "$name (flaky.tsv)" "Fx.Tests"$'\t'"Fx.Tests.Outer+Inner.Flaky" "$(own_text flaky.tsv)"
		contains "$name (summary.md)" "### Flaky tests" "$(own_text summary.md)"
		equals "$name (Fx.Tests.trx)" "$(cat "$work/reports/failed.trx")" "$(own_text Fx.Tests.trx)"
		equals "$name (Fx.Tests.cobertura.xml)" "coverage of Fx.Tests" "$(own_text Fx.Tests.cobertura.xml)"
		equals "$name (rerun/Fx.Tests.log)" "the rerun's output" "$(own_text rerun/Fx.Tests.log)"
		equals "$name (rerun/Fx.Tests.trx)" "$(cat "$work/reports/rerun.trx")" "$(own_text rerun/Fx.Tests.trx)"
		equals "$name (coverage/Cobertura.xml)" $'merged\ncoverage of Fx.Tests' "$(own_text coverage/Cobertura.xml)"
		equals "$name (coverage/Summary.txt)" "fake text summary" "$(own_text coverage/Summary.txt)"
		equals "$name (coverage/SummaryGithub.md)" "fake Markdown summary" "$(own_text coverage/SummaryGithub.md)"
		equals "$name (attachments/shot.txt)" "left by Fx.Tests" "$(own_text attachments/shot.txt)"
		check "$name (attachments/ is a real folder)" test ! -L "$own/attachments"
		# The plant at the summary's start replaces the files of the pass, which is recorded by then.
		[[ "$row" != *"each program starts" ]] || continue
		equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
		check "$name (checks-ignored is a plain file)" test -f "$own/checks-ignored" -a ! -L "$own/checks-ignored"
		contains "$name (checks-files)" " Fx.slnx " "$(own_text checks-files | tr '\0' ' ')"
		;;
	esac
done

for row in "swapped as the run starts" "during the build" "during the test run" "during the merged report" \
	"during a rerun that fails" "before an interrupt" "before a slow run's time limit" \
	"during the summary of a run that passed" "another real folder during the build" "gone during the build" \
	"a link there before the run"; do
	name="leaves alone a TestResults/ that isn't the run's own: $row"
	new_row
	touch "$work/tests-pass"
	expected="not 0"
	left_alone="$outside"
	case "$row" in
	swapped*) happens swap start ;;
	"during the build") happens swap build ;;
	*"test run") happens swap "test" ;;
	*"merged report") happens swap tool ;;
	*"rerun that fails")
		rm "$work/tests-pass"
		happens swap rerun
		echo 2 >"$work/rerun-code"
		expected=2
		;;
	*interrupt) happens swap "test" && echo test >"$work/wait" ;;
	*limit) happens swap "test" && slow_and_hangs ;;
	*summary*)
		# With a report there that isn't one, the summary would fail before it writes.
		find "$outside" -name '*.trx' -delete
		untouched="$(folder_state "$outside")"
		happens swap summary
		expected=0
		;;
	another*) happens replace build && left_alone="$own" ;;
	gone*) happens remove build ;;
	*"before the run") ln -s "$outside" "$own" && expected=0 ;;
	esac
	if [[ "$row" == *interrupt ]]; then interrupted_checks; else row_checks; fi
	equals "$name" "$untouched" "$(folder_state "$left_alone")"
	if [[ "$expected" == "not 0" ]]; then not_zero; else equals "$name (the exit code)" "$expected" "$code"; fi
	if [[ "$row" == *"before the run" ]]; then
		equals "$name (a folder of its own)" "directory" "$(stat -c %F "$own")"
		contains "$name (summary.md)" "dotnet test Fx.Tests" "$(own_text summary.md)"
		continue
	fi
	contains "$name (says why)" "TestResults isn't the folder this run made" "$errors"
	equals "$name (no Summary: line)" "" "$(grep '^Summary:' <<<"$out$errors" || true)"
	case "$row" in
	swapped*) check "$name (it was swapped)" test -e "$work/swapped" ;;
	gone*) check "$name (still none)" test ! -e "$own" -a ! -L "$own" ;;
	esac
done

rerun_files=(Fx.Tests.trx Fx.Tests.cobertura.xml attachments/shot.txt rerun/Fx.Tests.log rerun/Fx.Tests.trx)
merged_files=(coverage/Cobertura.xml coverage/Summary.txt coverage/SummaryGithub.md)
# What a run with a flaky test leaves, which is what a row expects until it says otherwise.
expect_flaky() {
	files=("${rerun_files[@]}" "${merged_files[@]}" flaky.tsv)
	steps=$'flaky dotnet test Fx.Tests\npassed Coverage (merged)'
	trx=failed.trx merged=$'merged\ncoverage of Fx.Tests' expected=0
}
# Each folder that these files need, one a line.
folders_of() {
	local file
	for file in "$@"; do
		while [[ "$file" == */* ]]; do
			file="${file%/*}"
			printf '%s\n' "$file"
		done
	done | LC_ALL=C sort -u
}
# The files a row expects, and no others, each with its text, and the folders they need, and no others.
results_kept() {
	local file text there=("${files[@]}")
	if [[ "$expected" == "not 0" ]]; then not_zero; else equals "$name (the exit code)" "$expected" "$code"; fi
	# After a pass, the three files for the Stop hook are there too, and nothing else.
	[[ "$expected" != 0 ]] || there+=(checks-passed checks-ignored checks-files)
	equals "$name" "$(printf '%s f\n' .started steps.tsv summary.md "${there[@]}" | LC_ALL=C sort)" \
		"$(cd "$own" && find . -mindepth 1 ! -type d -printf '%P %y\n' | LC_ALL=C sort)"
	equals "$name (the folders)" "$(folders_of "${there[@]}")" \
		"$(cd "$own" && find . -mindepth 1 -type d -printf '%P\n' | LC_ALL=C sort)"
	equals "$name (steps.tsv)" "$steps" "$(own_steps)"
	for file in "${files[@]}"; do
		case "$file" in
		rerun/*.trx) text="$(cat "$work/reports/rerun.trx")" ;;
		rerun/*.log) text="the rerun's output" ;;
		*.trx) text="$(cat "$work/reports/$trx")" ;;
		Fx.Tests.cobertura.xml) text="coverage of Fx.Tests" ;;
		Gx.Tests.cobertura.xml) text="coverage of Gx.Tests" ;;
		attachments/shot.txt) text="left by Fx.Tests" ;;
		attachments/log.txt) text="left by Gx.Tests" ;;
		coverage/Cobertura.xml) text="$merged" ;;
		coverage/Summary.txt) text="fake text summary" ;;
		coverage/SummaryGithub.md) text="fake Markdown summary" ;;
		*) continue ;;
		esac
		equals "$name ($file)" "$text" "$(own_text "$file")"
	done
	nothing_left
}
nothing_left() {
	equals "$name (nothing left in the temporary folder or the cache folder)" "" \
		"$(find "$row_tmp" "$row_home" -name 'workshop-run.*')"
}
for row in "a flaky test" "a folder of the same name already there" "a test that fails again" \
	"two test projects that leave a folder of the same name" "an interrupted test run" "an interrupted rerun" \
	"an interrupted merged report" "a timed-out slow run"; do
	name="keeps the run's results in TestResults/: $row"
	new_row
	expect_flaky
	test_failed=$'failed dotnet test Fx.Tests\nnotrun The checks after dotnet test Fx.Tests'
	case "$row" in
	*flaky*) ;;
	*"already there") happens make-attachments build ;;
	*again) files=("${rerun_files[@]}") steps="$test_failed" expected=2 && echo 2 >"$work/rerun-code" ;;
	two*)
		touch "$work/tests-pass" "$work/two-projects"
		files=({Fx,Gx}.Tests.{trx,cobertura.xml} attachments/{shot,log}.txt "${merged_files[@]}")
		steps=$'passed dotnet test Fx.Tests\npassed dotnet test Gx.Tests\npassed Coverage (merged)'
		trx=passed.trx merged=$'merged\ncoverage of Fx.Tests\ncoverage of Gx.Tests'
		;;
	*"test run")
		files=(Fx.Tests.trx) steps="$test_failed" expected="not 0"
		echo test >"$work/wait" && touch "$work/wait-early"
		;;
	*rerun) files=("${rerun_files[@]}") steps="$test_failed" expected="not 0" && echo rerun >"$work/wait" ;;
	*"merged report")
		touch "$work/tests-pass" && echo tool >"$work/wait"
		files=(Fx.Tests.trx Fx.Tests.cobertura.xml attachments/shot.txt coverage/Cobertura.xml)
		steps=$'passed dotnet test Fx.Tests\nfailed Coverage (merged)\nnotrun The checks after Coverage (merged)'
		trx=passed.trx expected="not 0"
		;;
	*slow*) files=(Fx.Tests.trx attachments/shot.txt) steps="$test_failed" expected="not 0" && slow_and_hangs ;;
	esac
	if [[ "$row" == *interrupted* ]]; then interrupted_checks; else row_checks; fi
	results_kept
done

# What stands at a name the run is about to make in TestResults/, planted there right before. Each row starts with an
# empty folder and a named pipe outside too. The test holds the pipe open both ways, so a write into it would succeed.
new_planted_row() {
	new_row
	touch "$work/tests-pass"
	mkdir "$outside/empty" && mkfifo "$outside/pipe"
	exec {pipe_fd}<>"$outside/pipe"
	find "$outside" -exec touch -d @1000000000 {} +
	untouched="$(folder_state "$outside")"
}
# plants COMMAND [EVENT...]: what runs, with the folder just made as $1, as the event starts. The text of the command is
# a shell script's, so its paths are quoted there.
plants() {
	printf '#!/bin/sh\nset -e\n%s\n' "$1" >"$work/to-arm"
	chmod +x "$work/to-arm"
	shift
	(($# == 0)) || happens to-arm "$@"
}
# The command that makes what a row plants, KIND, at the path NAME.
kind_at() {
	case "$1" in
	*"link to a plain file"*) echo "ln -s '$outside/victim' \"$2\"" ;;
	*"link to a name that isn't there") echo "ln -s '$outside/missing' \"$2\"" ;;
	*"link to a named pipe") echo "ln -s '$outside/pipe' \"$2\"" ;;
	*"link to /dev/null") echo "ln -s /dev/null \"$2\"" ;;
	*"link to a folder"*) echo "ln -s '$outside/empty' \"$2\"" ;;
	"a plain file") echo "echo planted >\"$2\" && touch -d @1000000000 \"$2\"" ;;
	esac
}
# What a row planted, as it stands now: its kind, where it leads, its size, its time (a plain file's only, since a link's
# is the time it was made) and its text (a plain file's only, so no pipe is waited on).
planted_state() {
	find "$1" -maxdepth 0 \( -type f -printf '%y %s %T@ ' -o -printf '%y %l' \) 2>/dev/null || echo "gone"
	[[ ! -f "$1" || -L "$1" ]] || cat "$1"
}
# What planted_state says of a kind that nothing touched.
planted_as() {
	case "$1" in
	*"link to a plain file"*) echo "l $outside/victim" ;;
	*"link to a name that isn't there") echo "l $outside/missing" ;;
	*"link to a named pipe") echo "l $outside/pipe" ;;
	*"link to /dev/null") echo "l /dev/null" ;;
	*"link to a folder"*) echo "l $outside/empty" ;;
	"a plain file") echo "f 8 1000000000.0000000000 planted" ;;
	esac
}
# Nothing outside changed, and no byte arrived in the pipe.
nothing_outside() {
	local bytes
	equals "$name" "$untouched" "$(folder_state "$outside")"
	bytes="$({ dd if="$outside/pipe" iflag=nonblock bs=64k count=1 status=none 2>/dev/null || true; } | wc -c)"
	equals "$name (no byte in the pipe)" 0 "$((bytes))"
	exec {pipe_fd}>&-
}
# The run failed by itself, and recorded no pass.
stopped() {
	nothing_outside
	not_zero
	check "$name (it isn't stopped by the time limit)" test "$code" -ne 124
	check "$name (no record of a pass)" test ! -e "$own/checks-passed" -a ! -L "$own/checks-passed"
}
# Where the row's plant went, so a row whose plant never ran fails.
planted_in() { cat "$work/planted-in" 2>/dev/null || echo "$work/planted nowhere"; }

for row in "a link to a plain file" "a link to a name that isn't there" "a link to a named pipe" "a link to /dev/null" \
	"a plain file" "a link to a plain file, as the run exits"; do
	name="opens nothing planted in the new folder: $row"
	new_planted_row
	: >"$work/below"
	plants "$(kind_at "$row" "\$1/steps.tsv")"
	if [[ "$row" == *exits ]]; then happens arm-below summary; else happens to-arm below; fi
	row_checks
	equals "$name (what was planted stays as it was)" "$(planted_as "$row")" "$(planted_state "$(planted_in)/steps.tsv")"
	check "$name (steps.tsv in TestResults/ is a plain file)" test -f "$own/steps.tsv" -a ! -L "$own/steps.tsv"
	check "$name (steps.tsv isn't what was planted)" test "$(own_text steps.tsv)" != planted
	contains "$name (names it)" "steps.tsv" "$errors"
	if [[ "$row" == *exits ]]; then
		nothing_outside
		equals "$name (the exit code)" 0 "$code"
		equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
		contains "$name (warns)" "couldn't bring the results into" "$errors"
		equals "$name (no Summary: line)" "" "$(grep '^Summary:' <<<"$out$errors" || true)"
	else
		stopped
	fi
done

for row in "a link to a folder at coverage" "a real folder at coverage" "a link to a plain file at coverage/Summary.txt" \
	"coverage swapped for a link" "a folder two levels down swapped for a link"; do
	name="enters no folder in the new one that this run didn't make: $row"
	new_planted_row
	swap="mv \"\$1\" '$moved' && ln -s '$outside/empty' \"\$1\""
	# shellcheck disable=SC2016 # the scripts' own $1
	case "$row" in
	"a link to a folder"*) below="" && plants "$(kind_at "$row" '$1/coverage')" below ;;
	*real*) below="" && plants 'mkdir "$1/coverage"' below ;;
	*Summary.txt) below=coverage && plants "$(kind_at "$row" '$1/Summary.txt')" below ;;
	coverage*) below=coverage && plants "$swap" below ;;
	*"two levels down"*)
		below=attachments/deep && plants "$swap" below
		printf '#!/bin/sh\nmkdir "$1/attachments/deep" && echo deep >"$1/attachments/deep/file"\n' >"$work/leave"
		chmod +x "$work/leave"
		;;
	esac
	echo "$below" >"$work/below"
	row_checks
	check "$name (it was planted)" test -e "$work/planted-in"
	stopped
done

for row in "a link to a plain file" "a link to a name that isn't there" "a link to a named pipe" "a link to /dev/null" \
	"a plain file"; do
	name="opens nothing planted where the run's start goes: $row"
	new_planted_row
	plants "$(kind_at "$row" "$own/.started")" cleared
	row_checks
	check "$name (it was planted)" test -e "$work/swapped"
	equals "$name (what was planted stays as it was)" "$(planted_as "$row")" "$(planted_state "$own/.started")"
	contains "$name (names it)" ".started" "$errors"
	stopped
done

# leaves COMMAND: what a first test run leaves besides its own files, with its results folder as $1.
leaves() {
	printf '#!/bin/sh\nset -e\n%s\n' "$1" >"$work/leave"
	chmod +x "$work/leave"
}
# shellcheck disable=SC2016 # the script's own $1
one_of_each='ln -s some/target "$1/left-link" && mkfifo "$1/left-pipe" && : >"$1/left-empty"'
# Two names that aren't UTF-8, which not every program takes.
odd_file=$'odd-\xff.txt' odd_pipe=$'odd-pipe-\xff'

for row in "a link to a folder where a link goes" "a link to a folder where a named pipe goes" \
	"a link to a plain file where an empty file goes" "a link to a plain file where a file with an odd name goes" \
	"a link to a plain file where a named pipe with an odd name goes"; do
	name="makes no link, pipe or empty file at a name planted in the new folder: $row"
	new_planted_row
	leaves "$one_of_each"
	case "$row" in
	*"a file with an odd name goes") taken="$odd_file" && leaves "echo text >\"\$1/$taken\"" ;;
	*"pipe with an odd name goes") taken="$odd_pipe" && leaves "'$work/any-pipe' \"\$1/$taken\"" ;;
	*"a link goes") taken=left-link ;;
	*"pipe goes") taken=left-pipe ;;
	*) taken=left-empty ;;
	esac
	: >"$work/below"
	plants "$(kind_at "$row" "\$1/$taken")" below
	row_checks
	equals "$name (what was planted stays as it was)" "$(planted_as "$row")" "$(planted_state "$(planted_in)/$taken")"
	contains "$name (names it)" "$taken" "$errors"
	stopped
done

# The copy made as the run exits, after the pass was recorded: each row's plant fails before one is.
for row in "a link to a folder at coverage" "a link to a plain file at coverage/Summary.txt" \
	"a link to a folder where a link goes" "a link to a folder where a named pipe goes"; do
	name="ends the copy made as the run exits at a planted name: $row"
	new_planted_row
	leaves "$one_of_each"
	below=""
	case "$row" in
	*Summary.txt) below=coverage taken=Summary.txt ;;
	*coverage) taken=coverage ;;
	*"a link goes") taken=left-link ;;
	*) taken=left-pipe ;;
	esac
	echo "$below" >"$work/below"
	plants "[ -f '$own/checks-passed' ] && $(kind_at "$row" "\$1/$taken")"
	happens arm-below summary
	row_checks
	equals "$name (what was planted stays as it was)" "$(planted_as "$row")" "$(planted_state "$(planted_in)/$taken")"
	nothing_outside
	equals "$name (the exit code)" 0 "$code"
	equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
	contains "$name (names it)" "/$taken" "$errors"
	contains "$name (warns)" "couldn't bring the results into" "$errors"
	equals "$name (no Summary: line)" "" "$(grep '^Summary:' <<<"$out$errors" || true)"
	check "$name (coverage is a real folder)" test -d "$own/coverage" -a ! -L "$own/coverage"
	equals "$name (coverage/Summary.txt)" "fake text summary" "$(own_text coverage/Summary.txt)"
	equals "$name (the link)" "l some/target" "$(planted_state "$own/left-link")"
	check "$name (the named pipe)" test -p "$own/left-pipe" -a ! -L "$own/left-pipe"
done

for row in "one at the top that can't be listed" "one in attachments that can't be searched"; do
	name="ends the copy at a folder its user can't read: $row"
	# Root may read any folder.
	((EUID != 0)) || continue
	new_planted_row
	case "$row" in
	*top*) locked=locked mode=300 ;;
	*) locked=attachments/locked mode=600 ;;
	esac
	leaves "mkdir \"\$1/$locked\" && echo text >\"\$1/$locked/file\" && chmod $mode \"\$1/$locked\" && touch '$work/left'"
	row_checks
	# The run can't remove its own folder with that one in it, so its mode comes back wherever it stands.
	find "$row_home" "$own" -type d -name locked -prune -exec chmod 700 {} +
	check "$name (it was left)" test -e "$work/left"
	contains "$name (names it)" "/results/$locked can't be read" "$errors"
	stopped
done

for row in "a socket" "a character device"; do
	name="leaves a socket or a device out of the results: $row"
	new_row
	touch "$work/tests-pass"
	# shellcheck disable=SC2016 # the scripts' own $1
	case "$row" in
	*socket)
		odd=attachments/a-socket
		# A socket's path is short, so it's bound at a name in the folder itself.
		leaves 'cd "$1/attachments" && python3 -c '"'"'import socket; socket.socket(socket.AF_UNIX).bind("a-socket")'"'"
		echo "[ -S \"\$1/$odd\" ] && echo after >\"\$1/attachments/b-file\" && touch '$work/left'" >>"$work/leave"
		;;
	*)
		odd=a-device
		# Only root makes one, and not in every container.
		mknod "$work/probe" c 1 3 2>/dev/null || continue
		rm "$work/probe"
		leaves "mknod \"\$1/$odd\" c 1 3 && echo after >\"\$1/b-file\" && touch '$work/left'"
		;;
	esac
	row_checks
	check "$name (it was left)" test -e "$work/left"
	equals "$name (the exit code)" 0 "$code"
	equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
	equals "$name (warns, naming it)" 2 "$(grep -c "/results/$odd .*it's left out" <<<"$errors" || true)"
	contains "$name (the Summary: line)" $'\n'"Summary: " "$out"
	equals "$name (nothing at its name)" gone "$(planted_state "$own/$odd")"
	equals "$name (what comes after it)" after "$(own_text "$(dirname "$odd")/b-file")"
done

for record in checks-ignored checks-passed; do
	for row in "a link to a named pipe" "a link to /dev/null" "a link to a plain file"; do
		name="opens nothing planted where a pass's records go: $row at $record"
		new_planted_row
		plants "$(kind_at "$row" "$own/$record.\$1")" listed
		row_checks
		planted="$record.$(planted_in)"
		equals "$name (what was planted stays as it was)" "$(planted_as "$row")" "$(planted_state "$own/$planted")"
		contains "$name (names it)" "$planted" "$errors"
		stopped
		for file in checks-ignored checks-files; do
			check "$name (nothing at $file)" test ! -e "$own/$file" -a ! -L "$own/$file"
		done
	done
done

# The build writes 3,000 ignored files, each with a path of 100 characters, so each list takes several reads of a pipe.
name="writes a pass's long records whole"
new_row
touch "$work/tests-pass"
excludes="$rerun_dir/.git/info/exclude"
mkdir -p "$(dirname "$excludes")" && touch "$excludes" && cp "$excludes" "$work/excludes"
echo /many/ >>"$excludes"
printf 'many/%095d\n' {1..3000} >"$work/many"
cat >"$work/to-arm" <<FAKE
#!/usr/bin/env bash
mkdir "$rerun_dir/many"
while IFS= read -r path; do echo x >"$rerun_dir/\$path"; done <"$work/many"
FAKE
chmod +x "$work/to-arm" && happens to-arm build
row_checks
equals "$name (the exit code)" 0 "$code"
for record in checks-ignored checks-files; do
	check "$name ($record is long)" test "$(stat -c %s "$own/$record")" -gt 262144
	equals "$name ($record ends in a NUL)" 00 "$(tail -c 1 "$own/$record" | od -An -tx1 | tr -d ' ')"
	# An entry of checks-files has a time and a size before its path.
	check "$name ($record)" cmp "$work/many" <(tr '\0' '\n' <"$own/$record" | sed -E 's/^[0-9.]+ [0-9]+ //' |
		grep '^many/.' | LC_ALL=C sort)
done
rm -rf "$rerun_dir/many"
cp "$work/excludes" "$excludes"

# The two short runs, where the order of the copy and the record shows only when the copy fails.
for row in "--docs" "no .slnx"; do
	name="brings the results over before it records a pass: $row"
	new_planted_row
	happens swap-new made
	if [[ "$row" == --docs ]]; then row_args=(--docs); else mv "$rerun_dir/Fx.slnx" "$work/Fx.slnx"; fi
	row_checks
	[[ "$row" == --docs ]] || mv "$work/Fx.slnx" "$rerun_dir/Fx.slnx"
	check "$name (it was swapped)" test -e "$work/swapped"
	stopped
done

# Whatever a test run can leave, in the results folder itself and in a folder there.
cat >"$work/leave-all" <<'FAKE'
#!/usr/bin/env bash
set -e
mkdir -p "$1/in here"
for into in "$1" "$1/in here"; do
	cd "$into"
	: >empty.txt
	mkdir -p "empty folder" one/two
	echo two >one/two/down.txt
	printf 'a\0b\0\0c' >nul.bin
	seq 1 1000000 | head -c 5242887 >large.txt
	for odd in .hidden -n " spaced" $'line\nbreak' $'not-utf8-\xff' $'back\\tslash-\xff'; do
		echo "text of $odd" >"./$odd.txt"
	done
	for odd in .folder -p " folder" $'folder\nbreak' $'folder ends\n' $'folder-\xff'; do
		mkdir "./$odd" && echo "text in $odd" >"./$odd/file"
	done
	ln -s one to-folder
	ln -s $'no/such place\n' to-nowhere
	ln -s $'no/such-\xff' $'to-\xff'
	"${0%/*}/any-pipe" pipe $'pipe-\xff' $'pipe\\tslash-\xff'
done
FAKE
chmod +x "$work/leave-all"
# Each entry a test run left, with its kind, where it leads and its checksum, and not the ones every run writes.
left_state() {
	local others=(-path ./.started -o -path './checks-*' -o -path './Fx.Tests.*' -o -path ./steps.tsv
		-o -path ./summary.md -o -path ./attachments -o -path ./coverage)
	(
		cd "$1"
		find . -mindepth 1 \( "${others[@]}" \) -prune -o -printf '%P %y %l\0'
		find . -mindepth 1 \( "${others[@]}" \) -prune -o -type f -exec sha256sum -z -- {} +
	) | LC_ALL=C sort -z | tr '\0\n' '\n\001'
}
for row in "the caller's environment as it is" "BASHOPTS=failglob in the caller's environment" \
	"TAR_OPTIONS in the caller's environment"; do
	name="brings over whatever a test run leaves: $row"
	new_row
	touch "$work/tests-pass"
	cp "$work/leave-all" "$work/leave"
	mkdir "$work/odd" && "$work/leave" "$work/odd"
	if [[ "$row" == BASHOPTS* ]]; then
		row_env+=(BASHOPTS=failglob)
		# The script's other patterns each need a match, or failglob ends the run before the copy.
		mkdir -p "$rerun_dir/factory/bin" && echo "return;" >"$rerun_dir/factory/bin/matched.cs"
	fi
	# Either tar of a pair that takes this leaves out all it's given.
	[[ "$row" != TAR_OPTIONS* ]] || row_env+=(TAR_OPTIONS='--exclude=*')
	# A copy that opens the pipe would wait again as the run exits, which only KILL ends.
	row_env+=(timeout -k 10 90)
	row_checks
	equals "$name (the exit code)" 0 "$code"
	equals "$name (it was left)" 5242887 "$(stat -c %s "$work/odd/in here/large.txt")"
	equals "$name" "$(left_state "$work/odd")" "$(left_state "$own")"
	check "$name (the large file)" cmp "$work/odd/large.txt" "$own/large.txt"
	nothing_left
	[[ "$row" != BASHOPTS* ]] || rm -r "$rerun_dir/factory"
done

# A name that would be a path once its escapes are read: \057 is a slash, so it would lead through the link that the
# folder beside it holds. It starts with a dot, so it's copied before that folder.
escaped=$'.\\057z-\xff\\057to-outside\\057victim'
for row in "a file" "a named pipe"; do
	name="reads nothing through a link that an escape in a name leads to: $row"
	new_row
	touch "$work/tests-pass"
	leaves "mkdir \"\$1/"$'z-\xff'"\" && ln -s '$outside' \"\$1/"$'z-\xff'"/to-outside\""
	case "$row" in
	*file) echo "echo 'text of its own' >\"\$1/\"'$escaped'" >>"$work/leave" ;;
	*) echo "'$work/any-pipe' \"\$1/\"'$escaped'" >>"$work/leave" ;;
	esac
	row_checks
	equals "$name (no text from outside)" "" "$(find "$own" -type f -exec grep -l 'kept: ' {} +)"
	equals "$name (nothing outside changed)" "$untouched" "$(folder_state "$outside")"
	equals "$name (the exit code)" 0 "$code"
	equals "$name (the link)" "l $outside" "$(planted_state "$own/"$'z-\xff/to-outside')"
	case "$row" in
	*file) equals "$name (its own text)" "text of its own" "$(own_text "$escaped")" ;;
	*) check "$name (the named pipe)" test -p "$own/$escaped" -a ! -L "$own/$escaped" ;;
	esac
	nothing_left
done

# The run's own results, swapped while the copy reads them. Without a cache folder they're in the row's temporary folder,
# which a job can write.
new_swapped_row() {
	local file
	new_planted_row
	# A copy that waits on a pipe would wait again as the run exits, which only KILL ends.
	row_env=(HOME= timeout -k 10 60)
	mkdir "$outside/attachments/d-folder" "$outside/attachments/deep" "$outside/run"
	ln -s outside/target "$outside/attachments/c-link"
	for file in swapped.txt attachments/{a-file,swapped.txt,d-folder/file,deep/file}; do
		echo "kept: $file" >"$outside/$file"
	done
	cp -a "$outside" "$work/copy-of-outside" && mv "$work/copy-of-outside" "$outside/run/results"
	find "$outside" -exec touch -h -d @1000000000 {} +
	untouched="$(folder_state "$outside")"
}
# The command that moves what the run keeps at NAME in its own folder aside and then makes something at that path, which
# MAKE does with it as $at, and notes the path that NAMED has there.
swaps() {
	local name="$1" make="$2" named="${3:-$1}"
	cat <<SWAP
for own_folder in '$row_tmp'/workshop-run.*; do [ ! -d "\$own_folder/results" ] || break; done
at="\$own_folder$name"
mv "\$at" '$row_tmp/aside'
$make
printf '%s\n' "\$own_folder$named" >'$work/swapped-in'
SWAP
}
# The swap happened in the row's temporary folder, nothing outside was read or changed, and the run names what it was.
swap_checks() {
	swapped_in="$(cat "$work/swapped-in" 2>/dev/null || echo "swapped nowhere")"
	check "$name (it was swapped in the run's own folder)" test "${swapped_in#"$row_tmp/workshop-run."}" != "$swapped_in"
	equals "$name (no text from outside)" "" "$(find "$own" -type f -exec grep -l 'kept: ' {} +)"
	equals "$name (no link's target from outside)" "" "$(find "$own" -type l -lname outside/target)"
	check "$name (nothing waits)" test "$code" -ne 124 -a "$code" -ne 137
}
# The copy made as the run exits failed, after a pass that stands.
exit_copy_failed() {
	nothing_outside
	equals "$name (the exit code)" 0 "$code"
	equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
	contains "$name (warns)" "couldn't bring the results into" "$errors"
	equals "$name (no Summary: line)" "" "$(grep '^Summary:' <<<"$out$errors" || true)"
}
if_passed="[ -f '$own/checks-passed' ]"

for row in "a file at the top for a link" "a file in attachments for a link" "a file at the top for a pipe no one writes to" \
	"a file at the top for a pipe held open both ways" "a file at the top for a link, as the run exits" \
	"a file at the top for a pipe no one writes to, as the run exits" "a file with an odd name for a link" \
	"a file with an odd name for a pipe no one writes to"; do
	name="reads nothing through a result file swapped after it was looked at: $row"
	new_swapped_row
	file=swapped.txt
	[[ "$row" != *"in attachments"* ]] || file=attachments/swapped.txt
	[[ "$row" != *"odd name"* ]] || file="$odd_file"
	leaves "echo 'text of its own' >\"\$1/$file\""
	echo "${file##*/}" >"$work/open"
	# shellcheck disable=SC2016 # the script's own $at
	case "$row" in
	*link*) make="ln -s '$outside/victim' \"\$at\"" ;;
	*"no one writes to"*) make="'$work/any-pipe' \"\$at\"" ;;
	*) make="ln '$outside/pipe' \"\$at\"" ;;
	esac
	swap="$(swaps "/results/$file" "$make")"
	if [[ "$row" == *exits ]]; then
		plants "$if_passed"$'\n'"$swap"
		happens arm-open summary
	else
		plants "$swap" open
	fi
	row_checks
	swap_checks
	check "$name (it was swapped as it was opened)" test -e "$work/swapped"
	contains "$name (names it)" "/${file##*/}" "$errors"
	if [[ "$row" == *exits ]]; then
		exit_copy_failed
		equals "$name (what was brought over before)" "text of its own" "$(own_text "$file")"
	else
		stopped
	fi
done

for row in "a folder before it's read" "a folder two levels down before it's read" \
	"the results folder as the last copy starts" "a folder that was entered" "the results folder before the last copy" \
	"the run's own folder before the last copy" "a folder before it's read, as the run exits"; do
	name="reads nothing through a results folder swapped for a link: $row"
	new_swapped_row
	# shellcheck disable=SC2016 # the script's own $1
	leaves 'cd "$1/attachments" && mkdir deep d-folder && echo "deep text" >deep/file && echo "text in it" >d-folder/file'
	echo "echo 'first text' >a-file && ln -s some/target c-link" >>"$work/leave"
	below=attachments
	swap="$(swaps /results/attachments "ln -s '$outside/attachments' \"\$at\"")"
	whole="$(swaps /results "ln -s '$outside' \"\$at\"")"
	case "$row" in
	"a folder before it's read") plants "$swap" below ;;
	*"two levels down"*)
		below=attachments/deep
		plants "$(swaps /results/attachments/deep "ln -s '$outside/attachments/deep' \"\$at\"")" below
		;;
	*"last copy starts") below="" && plants "$if_passed"$'\n'"$whole" && happens arm-below summary ;;
	*entered)
		echo a-file >"$work/open"
		plants "$swap" open
		cat >"$work/at-summary" <<PUT_BACK
#!/bin/sh
cp -a '$own/attachments' '$work/first'
at="\$(cat '$work/swapped-in')"
rm "\$at" && mv '$row_tmp/aside' "\$at"
PUT_BACK
		chmod +x "$work/at-summary"
		;;
	"the results folder before"*) plants "$if_passed"$'\n'"$whole" summarized ;;
	"the run's own"*)
		plants "$if_passed"$'\n'"$(swaps "" "ln -s '$outside/run' \"\$at\"" /results)" summarized
		;;
	*exits) plants "$if_passed"$'\n'"$swap" && happens arm-below summary ;;
	esac
	echo "$below" >"$work/below"
	row_checks
	swap_checks
	case "$row" in
	*entered)
		nothing_outside
		check "$name (it was swapped as its first file was opened)" test -e "$work/swapped"
		equals "$name (the exit code)" 0 "$code"
		equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
		equals "$name (what the first copy brought over)" \
			$'a-file:first text\nd-folder/file:text in it\ndeep/file:deep text\nshot.txt:left by Fx.Tests' \
			"$(cd "$work/first" && grep -r '' . | sed 's|^\./||' | LC_ALL=C sort)"
		equals "$name (the link the first copy brought over)" "l some/target" "$(planted_state "$work/first/c-link")"
		continue
		;;
	*exits | *"last copy"*)
		exit_copy_failed
		equals "$name (attachments/shot.txt)" "left by Fx.Tests" "$(own_text attachments/shot.txt)"
		;;
	*) stopped ;;
	esac
	contains "$name (names it)" "$swapped_in" "$errors"
done

for row in "a TMPDIR that is a link to a folder" "a relative TMPDIR"; do
	name="brings the results over from a temporary folder: $row"
	new_row
	touch "$work/tests-pass"
	# shellcheck disable=SC2016 # the script's own $1
	leaves 'mkdir "$1/attachments/deep" && echo "deep text" >"$1/attachments/deep/file"'
	# shellcheck disable=SC2016 # the script's own $1
	echo 'echo "only read" >"$1/read-only.txt" && chmod 444 "$1/read-only.txt"' >>"$work/leave"
	case "$row" in
	*link*) ln -s "$row_tmp" "$row_home/tmp" && row_env=(HOME= TMPDIR="$row_home/tmp") ;;
	*) row_env=(HOME= TMPDIR=../row-tmp) ;;
	esac
	row_checks
	noted="$(cut -f2 "$work/folders" | sort -u)"
	equals "$name (its results are kept there)" "$(readlink -f "$row_tmp")" "${noted%/workshop-run.*}"
	equals "$name (the exit code)" 0 "$code"
	equals "$name (checks-passed)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
	contains "$name (the Summary: line)" $'\n'"Summary: " "$out"
	equals "$name (a file two folders down)" "deep text" "$(own_text attachments/deep/file)"
	equals "$name (a file its user may only read)" "only read" "$(own_text read-only.txt)"
	nothing_left
done

# Where a run writes its results until it brings them over. Each run has a flaky test, so all four programs write.
cache_target="$work/cache-target"
for row in "the person's cache folder" "a cache folder that isn't there yet" "a cache folder that is a link to a folder" \
	"no HOME" "an empty HOME" "a relative HOME" "a file where the cache folder goes" "a cache folder no one may write"; do
	name="keeps its results where sandboxed commands can't write until they're done: $row"
	new_row
	rm -rf "$cache_target" && mkdir "$cache_target"
	results_in="$row_home/.cache" fallback=false
	case "$row" in
	"the person's"*) mkdir "$row_home/.cache" && row_env+=(XDG_CACHE_HOME="$cache_target") ;;
	*link*) ln -s "$cache_target" "$row_home/.cache" ;;
	"no HOME") row_env=(-u HOME) fallback=true ;;
	"an empty HOME") row_env=(HOME=) fallback=true ;;
	"a relative HOME") row_env=(HOME=home-here) fallback=true ;;
	"a file"*) echo "keep me" >"$row_home/.cache" && fallback=true ;;
	*"may write")
		# Root may write any folder.
		((EUID != 0)) || continue
		mkdir -m 500 "$row_home/.cache" && fallback=true
		;;
	esac
	[[ "$fallback" == false ]] || results_in="$row_tmp"
	row_checks
	equals "$name (the exit code)" 0 "$code"
	equals "$name (the programs that noted their folder)" "test rerun tool summary " "$(cut -f1 "$work/folders" | tr '\n' ' ')"
	noted="$(cut -f2 "$work/folders" | sort -u)"
	equals "$name" "$(readlink -f "$results_in")" "${noted%/workshop-run.*}"
	equals "$name (one folder that only its user can open)" 700 "$(cut -f2,3 "$work/folders" | sort -u | cut -f2)"
	test_tmp="$(awk -F'\t' '/^(test|rerun)/ { print $4 }' "$work/folders" | sort -u)"
	equals "$name (the test runs' TMPDIR)" "$row_tmp" "${test_tmp%/workshop-run.*}"
	check "$name (a folder apart from the test runs')" test "$noted" != "$test_tmp"
	equals "$name (what the two folders hold as the tests start)" "$(printf '%s\n' "$noted" "$test_tmp" | sort)" \
		"$(sort "$work/held")"
	[[ "$fallback" == false ]] ||
		equals "$name (says nothing about it)" "" "$(grep -E 'warning|\.cache' <<<"$out$errors" || true)"
	nothing_left
	case "$row" in
	"the person's"*) equals "$name (nothing in XDG_CACHE_HOME)" "" "$(ls -A "$cache_target")" ;;
	*relative*)
		equals "$name (nothing made for it)" "" \
			"$(find "$rerun_dir" "$started_from" "(" -name .cache -o -name home-here ")")"
		;;
	"a file"*) equals "$name (the file keeps its text)" "keep me" "$(cat "$row_home/.cache")" ;;
	*"may write") chmod 700 "$row_home/.cache" ;;
	esac
done

# A run clears the cache folder of what killed runs left there.
long_ago() { touch -h -d "125 minutes ago" "$@"; }
old_leftover() { mkdir -p "$1" && echo old >"$1/file" && long_ago "$1"; }
cache_state() {
	(cd "$row_home/.cache" && find . -mindepth 1 -printf '%P %y %l\n' && grep -r '' .) | LC_ALL=C sort
}
warnings() { grep -c 'warning' <<<"$out$errors" || true; }
for row in "a killed run's folder" "under --docs" "through a cache folder that is a link" "what isn't one" \
	"one that can't be removed" "a cache folder no one may write" "--list"; do
	name="clears old leftovers from the cache folder: $row"
	new_row
	touch "$work/tests-pass"
	cache="$row_home/.cache" old="$row_home/.cache/workshop-run.old" kept=""
	[[ "$row" == *link ]] || mkdir "$cache"
	case "$row" in
	"a killed"*)
		echo build >"$work/wait"
		interrupted_checks KILL
		equals "$name (the killed run leaves one)" 1 "$(find "$cache" -mindepth 1 -name 'workshop-run.*' -type d | wc -l)"
		old="$(find "$cache" -mindepth 1 -name 'workshop-run.*')"
		[[ -z "$old" ]] || long_ago "$old"
		rm "$work/wait" "$work/waiting"
		printf '#!/bin/sh\nif [ -e "%s" ]; then echo there; else echo gone; fi >"%s"\n' "$old" "$work/seen" >"$work/at-restore"
		chmod +x "$work/at-restore"
		;;
	*--docs) row_args=(--docs) && old_leftover "$old" ;;
	*link)
		rm -rf "$cache_target" && mkdir "$cache_target" && ln -s "$cache_target" "$cache"
		old_leftover "$old"
		;;
	what*)
		mkdir "$cache/other" "$cache_target.folder" && echo "keep me" >"$cache_target.folder/victim"
		for folder in workshop-runs.x my-workshop-run.x workshop-tests-0123456789abcdef0123456789abcdef other/workshop-run.x; do
			old_leftover "$cache/$folder"
		done
		old_leftover "$cache/workshop-run.young" && touch -d "115 minutes ago" "$cache/workshop-run.young"
		echo old | tee "$cache/workshop-run.file" >"$cache/CodeCoverage.x"
		ln -s "$cache_target.folder" "$cache/workshop-run.link"
		long_ago "$cache/workshop-run.file" "$cache/CodeCoverage.x" "$cache/workshop-run.link" "$cache/other"
		kept="$(cache_state)"
		old_leftover "$old"
		;;
	*removed)
		((EUID != 0)) || continue
		mkdir -p "$old/locked" && echo old >"$old/locked/file" && chmod 500 "$old/locked" && long_ago "$old"
		;;
	*"may write")
		((EUID != 0)) || continue
		old_leftover "$old" && kept="$(cache_state)" && chmod 500 "$cache"
		;;
	--list) row_args=(--list) && old_leftover "$old" && kept="$(cache_state)" ;;
	esac
	row_checks
	equals "$name (the exit code)" 0 "$code"
	case "$row" in
	*removed)
		equals "$name" 1 "$(grep -c 'checks.sh: warning:' <<<"$errors" || true)"
		chmod 700 "$old/locked"
		continue
		;;
	*"may write")
		chmod 700 "$cache"
		equals "$name" "$kept" "$(cache_state)"
		;;
	--list) equals "$name" "$kept" "$(cache_state)" ;;
	*) check "$name" test ! -e "$old" ;;
	esac
	equals "$name (no warning)" 0 "$(warnings)"
	case "$row" in
	"a killed"*) equals "$name (before the first step)" gone "$(cat "$work/seen")" ;;
	*link) check "$name (the link stays)" test -L "$cache" ;;
	what*)
		equals "$name (the rest stays)" "$kept" "$(cache_state)"
		equals "$name (what a link leads to stays)" "keep me" "$(cat "$cache_target.folder/victim")"
		;;
	esac
done

# What the caller's environment holds. SHELLOPTS and GLOBIGNORE reach every bash the run starts. bash applies a
# GLOBIGNORE only once it's assigned, so an exported one takes effect through a caller's BASH_ENV.
# shellcheck disable=SC2016 # the file's own text
echo 'GLOBIGNORE="$GLOBIGNORE"' >"$work/take-globignore"
for row in "a relative TMPDIR and no cache folder" "a relative TMPDIR" "noglob" "GLOBIGNORE"; do
	name="passes whatever the caller's environment holds: $row"
	new_row
	expect_flaky
	case "$row" in
	*"no cache folder") row_env=(-u HOME TMPDIR=../row-tmp) ;;
	*TMPDIR) row_env+=(TMPDIR=../row-tmp) ;;
	noglob) row_env+=(SHELLOPTS=noglob) ;;
	GLOBIGNORE) row_env+=(GLOBIGNORE='*' BASH_ENV="$work/take-globignore") ;;
	esac
	row_checks
	results_kept
	equals "$name (records a pass)" "full $(git -C "$rerun_dir" rev-parse HEAD)" "$(own_text checks-passed)"
	equals "$name (the solution's name)" "build Fx.slnx" "$(cut -d' ' -f1,2 "$work/build.log")"
done
new_row
export HOME="$PERSON_HOME"

# --- tests/reapplied.sh: what makes CI build the targets --------------------------------------------------------------
part "tests/reapplied.sh: what makes CI build the targets"

reapplied() { printf '%s\n' "$@" | "$source_dir/tests/reapplied.sh" >/dev/null && echo yes || echo no; }
equals "an engine file is reapplied" yes "$(reapplied docs/README.md factory/src/Workshop/Jobs/Job.cs)"
equals "an owned file is reapplied" yes "$(reapplied factory/checks.sh)"
equals "the Workshop's settings, whose hooks a reapply merges, are reapplied" yes "$(reapplied .claude/settings.json)"
equals "a file moved out of an owned folder is reapplied" yes "$(reapplied docs/Job.cs factory/src/Workshop/Job.cs)"
equals "a template is reapplied" yes "$(reapplied templates/.github/workflows/ci.yml)"
equals "owned.txt is reapplied" yes "$(reapplied owned.txt)"
equals "the check's own script is" yes "$(reapplied tests/target.sh)"
equals "docs alone aren't reapplied" no "$(reapplied README.md docs/README.md docs/blogs/2026-12-14-post.md)"
equals "a file that only starts like an owned one isn't" no "$(reapplied factory/checks.sh.bak factory/srcs/x.cs)"
equals "no change isn't reapplied" no "$(reapplied)"

# --- tests/target.sh: a target the reapply refuses -----------------------------------------------------------------
part "tests/target.sh: a target the reapply refuses"

target="$(fixture target-refused)"
out="$(apply "$target")" || fail "applies to the target fixture:"$'\n'"$out"
git -C "$target" add -A && git -C "$target" commit -q -m workshop
git -C "$target" rm -q Demo.slnx && git -C "$target" commit -q -m "no solution"
git -C "$target" remote add origin https://github.com/acme/Demo.git
: >"$work/gh.log"
if out="$(GITHUB_ACTIONS=true "$source_dir/tests/target.sh" acme/Demo "$target" 2>&1)"; then
	fail "target.sh fails on a target the reapply refuses"
else
	contains "target.sh names the target and the step" "acme/Demo failed at reapply" "$out"
	contains "target.sh annotates the failure" "::error title=acme/Demo (reapply)::acme/Demo failed at reapply" "$out"
	contains "target.sh repeats apply.sh's refusal" "  apply.sh: " "$out"
	contains "target.sh annotates apply.sh's refusal" "::error title=acme/Demo (reapply)::apply.sh: " "$out"
fi
equals "target.sh removes the clone's origin" "" "$(git -C "$target" remote)"

# --- tests/target.sh: what it leaves behind ----------------------------------------------------------------------------
part "tests/target.sh: what it leaves behind"

# The clone comes from a local copy of the fixture, through git's insteadOf, so the run needs no network.
git clone -q --bare "$target" "$work/remotes/acme/Demo.git"
offline=(env GIT_CONFIG_COUNT=1 "GIT_CONFIG_KEY_0=url.file://$work/remotes/.insteadOf"
	"GIT_CONFIG_VALUE_0=https://github.com/")
mkdir "$work/target-tmp"
if out="$(TMPDIR="$work/target-tmp" "${offline[@]}" "$source_dir/tests/target.sh" acme/Demo 2>&1)"; then
	fail "target.sh fails on the cloned target the reapply refuses"
else
	contains "target.sh clones the target itself" "acme/Demo failed at reapply" "$out"
fi
equals "target.sh removes the folder and the log it made, on a failure" "" "$(ls -A "$work/target-tmp")"
if out="$(TMPDIR="$work/target-tmp" "${offline[@]}" "$source_dir/tests/target.sh" acme/Missing 2>&1)"; then
	fail "target.sh fails when the clone does"
else
	contains "target.sh names the clone step" "acme/Missing failed at clone" "$out"
fi
equals "target.sh removes what it made when the clone fails" "" "$(ls -A "$work/target-tmp")"
given="$work/target-given"
git clone -q "$work/remotes/acme/Demo.git" "$given"
TMPDIR="$work/target-tmp" "$source_dir/tests/target.sh" acme/Demo "$given" >/dev/null 2>&1 &&
	fail "target.sh fails on a given clone the reapply refuses"
equals "target.sh leaves a folder it was given" yes "$([[ -d "$given/.git" ]] && echo yes || echo no)"
equals "target.sh removes its log when it was given the folder" "" "$(ls -A "$work/target-tmp")"

# A passing run: the target as it was before its solution went, with dotnet and pnpm stubbed to pass.
git init -q --bare -b main "$work/remotes/acme/Passing.git"
git -C "$target" push -q "$work/remotes/acme/Passing.git" "HEAD~1:refs/heads/main"
mkdir -p "$work/target-bin"
printf '#!/usr/bin/env bash\nexit 0\n' >"$work/target-bin/dotnet"
cp "$work/target-bin/dotnet" "$work/target-bin/pnpm"
chmod +x "$work/target-bin/dotnet" "$work/target-bin/pnpm"
out="$(TMPDIR="$work/target-tmp" PATH="$work/target-bin:$PATH" "${offline[@]}" \
	"$source_dir/tests/target.sh" acme/Passing 2>&1)" || fail "target.sh passes on a target that builds:"$'\n'"$out"
equals "target.sh removes the folder and the log it made, on a pass" "" "$(ls -A "$work/target-tmp")"
out="$(cd "$work" && TMPDIR=target-tmp PATH="$work/target-bin:$PATH" "${offline[@]}" \
	"$source_dir/tests/target.sh" acme/Passing 2>&1)" || fail "target.sh passes with a relative TMPDIR:"$'\n'"$out"
equals "target.sh removes what it made under a relative TMPDIR" "" "$(ls -A "$work/target-tmp")"
equals "target.sh calls no gh on the target's repository" "" "$(cat "$work/gh.log")"
refused "target.sh refuses a repository that isn't owner/repo" "usage:" \
	"$source_dir/tests/target.sh" "acme/Demo; rm -rf ~"

# --- The main-checkout hook: a command that would change a main checkout is refused, a worktree's is not ------------
part "The main-checkout hook: a command that would change a main checkout is refused, a worktree's is not"

hook="$source_dir/.claude/hooks/main-checkout.py"
# The hook's exit code for a Bash command run from a folder: 2 refuses it, 0 lets it run.
hook_code() {
	local code=0
	jq -n --arg command "$1" --arg cwd "$2" '{tool_name: "Bash", tool_input: {command: $command}, cwd: $cwd}' |
		python3 -I "$hook" >/dev/null 2>&1 || code=$?
	printf '%s' "$code"
}
main_checkout="$work/hook-main"
git init -q -b main "$main_checkout"
git -C "$main_checkout" commit -q --allow-empty -m init
git -C "$main_checkout" worktree add -q "$work/hook-worktree" -b feature/1-hook
linked="$work/hook-worktree"
for command in "git pull" "git pull --ff-only" "git commit -m x" "git checkout -b x" "git checkout HEAD -- a.txt" \
	"git switch x" "git merge x" "git reset --hard origin/main" "git rebase origin/main" "git stash" \
	"git cherry-pick abc" "git -c core.pager=cat commit -m x" "WORKSHOP_PULL=1 git commit -m x" \
	"git status && git pull" "bash -c 'git pull'"; do
	equals "refuses '$command' in a main checkout" 2 "$(hook_code "$command" "$main_checkout")"
done
for command in "git status" "git log --oneline -3" "git fetch origin main" "git diff origin/main" \
	"git worktree add ../x -b y origin/main" "git merge-base HEAD origin/main" "git stash list" \
	"WORKSHOP_PULL=1 git pull --ff-only" "echo 'git pull'" $'cat <<\'EOF\'\ngit commit -m x\nEOF'; do
	equals "lets '$command' run in a main checkout" 0 "$(hook_code "$command" "$main_checkout")"
done
for command in "git pull" "git commit -m x" "git -C . merge --no-edit origin/main"; do
	equals "lets '$command' run in a worktree" 0 "$(hook_code "$command" "$linked")"
done
# The shapes a session writes around a git command: comments, substitutions, keywords, wrappers and here-strings.
# shellcheck disable=SC2016 # the commands as a session writes them
for command in $'# update main\ngit pull' $'git status # note\ngit pull' 'x=$(date); git pull' \
	'if true; then git pull; fi' 'for r in a; do git pull; done' 'if git pull; then echo ok; fi' \
	'timeout 60 git pull' 'timeout -s KILL 60 git pull' '{ git pull; }' $'read x <<<main\ngit pull' \
	"bash -lc 'git pull'" 'eval git pull' 'echo "a # b"; git pull' 'echo a#b; git pull' \
	$'git commit -m "one\ntwo"' "(cd '$linked' && git commit -m x); git pull"; do
	equals "refuses '$command' in a main checkout" 2 "$(hook_code "$command" "$main_checkout")"
done
# Prefixes, pushd, a folder the command sets itself, substitutions in quotes and ANSI-C strings.
# shellcheck disable=SC2016 # the commands as a session writes them
for command in 'env GIT_PAGER=cat git pull' 'sudo git pull' 'command git pull' 'nohup git pull' \
	'echo x | xargs git pull' "pushd '$main_checkout' && git pull" "R='$main_checkout'; git -C \"\$R\" pull" \
	"for d in /tmp '$main_checkout'; do git -C \"\$d\" pull; done" 'out="$(git pull 2>&1)"; echo "$out"' \
	'echo `git pull`' $'git pull; echo $\'don\\\'t\'' 'git stash show -p; git stash'; do
	equals "refuses '$command' in a main checkout" 2 "$(hook_code "$command" "$main_checkout")"
done
equals "lets stash show run in a main checkout" 0 "$(hook_code 'git stash show -p' "$main_checkout")"
equals "lets a folder the command sets to a worktree run" 0 \
	"$(hook_code "R='$linked'; git -C \"\$R\" commit -m x" "$main_checkout")"
equals "lets an ANSI-C string run beside a read" 0 "$(hook_code $'echo $\'don\\\'t\'; git status' "$main_checkout")"
# shellcheck disable=SC2016 # the hook expands ~ as the shell would
equals "refuses cd ~ when ~ is a main checkout" 2 "$(HOME="$main_checkout" hook_code 'cd ~ && git pull' "$linked")"
equals "lets a subshell's cd to a worktree run" 0 "$(hook_code "(cd '$linked' && git commit -m x)" "$main_checkout")"
equals "lets a multi-line message commit in a worktree" 0 "$(hook_code $'git commit -m "one\ntwo"' "$linked")"
# shellcheck disable=SC2016 # the hook expands the variables, as the shell would
{
	equals "refuses -C to a main checkout held in a variable" 2 \
		"$(HOOK_MAIN="$main_checkout" hook_code 'git -C "$HOOK_MAIN" pull' "$linked")"
	equals "refuses cd to a main checkout held in a variable" 2 \
		"$(HOOK_MAIN="$main_checkout" hook_code 'cd "$HOOK_MAIN" && git pull' "$linked")"
	equals "lets cd to a worktree held in a variable run" 0 \
		"$(HOOK_WORKTREE="$linked" hook_code 'cd "$HOOK_WORKTREE" && git commit -m x' "$main_checkout")"
}
equals "refuses -C to a main checkout from a worktree" 2 "$(hook_code "git -C '$main_checkout' commit -m x" "$linked")"
equals "refuses cd to a main checkout from a worktree" 2 "$(hook_code "cd '$main_checkout' && git pull" "$linked")"
equals "lets -C to a worktree run from a main checkout" 0 \
	"$(hook_code "git -C '$linked' merge --no-edit origin/main" "$main_checkout")"
equals "lets a command run outside a repository" 0 "$(hook_code "git commit -m x" "$work")"
equals "lets a tool other than Bash run" 0 "$(jq -n --arg cwd "$main_checkout" '{tool_name: "Read", tool_input: {}, cwd: $cwd}' |
	python3 -I "$hook" >/dev/null 2>&1 && echo 0 || echo $?)"
said="$(jq -n --arg cwd "$main_checkout" '{tool_name: "Bash", tool_input: {command: "git pull"}, cwd: $cwd}' |
	python3 -I "$hook" 2>&1 >/dev/null || true)"
contains "says to work in a worktree" "git worktree add <dir> -b <branch> origin/main" "$said"
# /workshop's own pulls into its main checkout carry the prefix, so the hook lets them run.
equals "/workshop's every pull carries WORKSHOP_PULL=1" "" \
	"$(grep -n 'git pull' "$source_dir/.claude/skills/workshop/SKILL.md" | grep -v 'WORKSHOP_PULL=1 git pull' || true)"
# --- The team-message hook: SendMessage reaches only a team's members, so no session continues an agent ---------
part "The team-message hook: SendMessage reaches only a team's members, so no session continues an agent"
equals "the Workshop's settings no longer deny SendMessage" 0 \
	"$(jq '[.permissions.deny[] | select(. == "SendMessage")] | length' "$source_dir/.claude/settings.json")"
team_hook="$source_dir/.claude/hooks/team-message.py"
# shellcheck disable=SC2016 # the command as the settings hold it
equals "the Workshop's settings run the team-message hook before SendMessage, refusing when it can't run" \
	'python3 -I "$CLAUDE_PROJECT_DIR/.claude/hooks/team-message.py" || exit 2' \
	"$(jq -r '.hooks.PreToolUse[] | select(.matcher == "SendMessage") | .hooks[].command' "$source_dir/.claude/settings.json")"
equals "a reapply copies the team-message hook" yes \
	"$(grep -qx '.claude/hooks/team-message.py' "$source_dir/owned.txt" && echo yes || echo no)"
# The hook looks for the leads' records in the home folder, so this part has one of its own, until its end.
team_person_home="${HOME-}"
export HOME="$work/team-home"
team_records="$HOME/.cache/workshop-team-leads/$(basename "$(cd "$source_dir" && pwd -P)")"
mkdir -p "$team_records"
# Loads the hook as it is, as a module, and runs it on a fake process tree: the tree's root and the process the walk
# starts at are set there, since the hook takes them from nothing a caller could set.
team_harness='
import importlib.util
import sys

sys.dont_write_bytecode = True  # loading the hook leaves no cached bytecode beside it
spec = importlib.util.spec_from_file_location("team_message", sys.argv[1])
hook = importlib.util.module_from_spec(spec)
spec.loader.exec_module(hook)
if not isinstance(getattr(hook, "ROOT", None), str) or not isinstance(getattr(hook, "START", None), int):
    sys.exit("the hook has no ROOT and START to set")
hook.ROOT, hook.START = sys.argv[2], int(sys.argv[3])
sys.exit(hook.main())
'
# The hook's exit code for an event read on stdin: 2 refuses it, 0 lets it through. A second argument is a fake
# process tree to run it on, starting at process 300, the hook's shell; without one it reads the machine's own.
team_event_code() {
	local code=0
	if [[ -n "${2:-}" ]]; then
		printf '%s' "$1" | python3 -I -c "$team_harness" "$team_hook" "$2" 300 >/dev/null 2>&1 || code=$?
	else
		printf '%s' "$1" | python3 -I "$team_hook" >/dev/null 2>&1 || code=$?
	fi
	printf '%s' "$code"
}
# A SendMessage to a recipient, from a caller whose input names no agent, or the agent a second argument names.
team_event() {
	jq -nc --arg to "$1" --arg agent "${2:-}" '{tool_name: "SendMessage",
		tool_input: {to: $to, summary: "s", message: "m"}} + (if $agent == "" then {} else {agent_type: $agent} end)'
}
# The exit code for that SendMessage, on the fake process tree a third argument names.
team_code() { team_event_code "$(team_event "$1" "${2:-}")" "${3:-}"; }
# One process of a fake tree, laid out as /proc has it: the tree, the process, its parent, then its arguments. Its start
# time is its process id with two noughts after it, and the tree gets the machine's boot id.
team_boot_id=3f2b8c1e-9d47-4a60-b5e2-7c1d0f9a8b36
team_process() {
	local dir="$1/$2"
	mkdir -p "$dir"
	printf 'Name:\tx\nUmask:\t0022\nState:\tS (sleeping)\nTgid:\t%s\nPid:\t%s\nPPid:\t%s\nTracerPid:\t0\n' "$2" "$2" "$3" \
		>"$dir/status"
	printf '%s (x) S %s %s %s 0 -1 4194304 389 635 0 0 11 12 13 14 20 0 1 0 %s00 9302016 1197\n' "$2" "$3" "$2" "$2" "$2" \
		>"$dir/stat"
	shift 3
	printf '%s\0' "$@" >"$dir/cmdline"
	mkdir -p "${dir%/*}/sys/kernel/random"
	printf '%s\n' "$team_boot_id" >"${dir%/*}/sys/kernel/random/boot_id"
}
# A fake tree: init (1), the launching process (200) with the parent and arguments given, and the hook's shell (300)
# between it and the hook. Prints the tree's folder.
team_tree() {
	local tree="$work/team-proc/$1" parent="$2"
	shift 2
	team_process "$tree" 1 0 /sbin/init
	team_process "$tree" 200 "$parent" "$@"
	# shellcheck disable=SC2016 # the command as the settings hold it
	team_process "$tree" 300 200 /bin/sh -c 'python3 -I "$CLAUDE_PROJECT_DIR/.claude/hooks/team-message.py" || exit 2'
	printf '%s' "$tree"
}
# A teammate's command line, with the flags seen on one in its pane (Claude Code 2.1.355) and the agent type the team
# runs now, and the same binary as a lead runs it.
team_binary=/home/u/.local/share/claude/versions/2.1.355
team_live=("$team_binary" --agent-id job-5@session-a --agent-name job-5 --team-name session-a --agent-color yellow
	--parent-session-id edbc780a-fc96-47c5-835a-a1fcd3b4087d --agent-type workshop-builder)
# The record of the launching process (200) every fake tree has, as a lead's --record writes it.
team_record_lead() { printf '200 20000 %s\n' "$team_boot_id" >"$team_records/200"; }
team_record_lead
lead_tree="$(team_tree lead 1 claude)"
for to in job-1 job-42 job-1234 team-lead; do
	equals "lets the lead's SendMessage reach $to" 0 "$(team_code "$to" "" "$lead_tree")"
done
# A teammate in its own pane, whose input names no agent: its Claude process's flags refuse it, even with a record of
# that process, and one whose flags have other names is refused for having no record.
pane_refused() {
	local row="$1"
	shift
	equals "refuses a pane teammate's SendMessage to another job: $row" 2 \
		"$(team_code job-6 "" "$(team_tree "refused-${row//[^a-z0-9]/-}" 1 "$@")")"
}
pane_refused "the live command line" "${team_live[@]}"
pane_refused "only --agent-name" claude --agent-name job-5
pane_refused "only --parent-session-id" claude --parent-session-id edbc780a
pane_refused "--agent-name=job-5 as one argument" claude --agent-name=job-5
pane_refused "--parent-session-id=edbc780a as one argument" claude --parent-session-id=edbc780a
pane_refused "--agent-name after an argument that isn't UTF-8" claude $'\xff\xfe\xc3' --agent-name job-5
pane_refused "node with --agent-name" node --agent-name job-5
rm "$team_records/200"
pane_refused "renamed flags and no record" claude --member-name job-5 --lead-session-id edbc780a
team_record_lead
# A program whose name only starts with claude isn't Claude: the walk goes on past it to the teammate's Claude.
wrapper_tree="$(team_tree refused-wrapper 100 claude-wrapper)"
team_process "$wrapper_tree" 100 1 "${team_live[@]}"
equals "refuses a pane teammate's SendMessage to another job: a claude-wrapper between the hook and its Claude" 2 \
	"$(team_code job-6 "" "$wrapper_tree")"
equals "lets a pane teammate's SendMessage reach the lead" 0 \
	"$(team_code team-lead "" "$(team_tree live-to-lead 1 "${team_live[@]}")")"
# The nearest Claude process decides, by its record and its whole arguments: a teammate's Claude above a recorded lead's
# doesn't count.
lead_let() {
	local row="$1" tree="$2"
	equals "lets a lead's SendMessage reach a job: $row" 0 "$(team_code job-6 "" "$tree")"
}
under_teammate() {
	local tree
	tree="$(team_tree "$@")"
	team_process "$tree" 100 1 "${team_live[@]}"
	printf '%s' "$tree"
}
lead_let "a plain claude under a teammate's Claude" "$(under_teammate lead-under 100 claude)"
lead_let "a versioned binary with no flags under a teammate's Claude" "$(under_teammate lead-versioned 100 "$team_binary")"
lead_let "the flags inside one longer argument" \
	"$(team_tree lead-text 1 claude "explain --agent-name and --parent-session-id")"
lead_let "--agent-names" "$(team_tree lead-names 1 claude --agent-names x)"
lead_let "claude run by its full path under a teammate's Claude" \
	"$(under_teammate lead-path 100 /home/u/.local/bin/claude)"
# The walk stops at the nearest Claude: its parent, process 100, has no entry, and is never read.
lead_let "nothing readable above its Claude" "$(team_tree lead-unread-above 100 claude)"
# Only the program itself, by its whole name or path, is Claude: the walk goes on past any other process to the
# teammate's Claude, though its name ends in claude, a folder above it is named claude, or claude is what it runs.
walked_past() {
	local row="$1" tree="$2"
	equals "refuses a pane teammate's SendMessage to another job: $row between the hook and its Claude" 2 \
		"$(team_code job-6 "" "$tree")"
}
walked_past "a not-claude" "$(under_teammate refused-not-claude 100 /usr/local/bin/not-claude)"
walked_past "a node under a claude folder" "$(under_teammate refused-claude-folder 100 /opt/claude/bin/node)"
walked_past "timeout running claude" "$(under_teammate refused-timeout 100 timeout 5 claude)"
# The exit code for a SendMessage to a recipient on a fake tree, from an input that names no agent, run under a time
# limit, which answers 124 for a walk that never ends.
team_limited_code() {
	local code=0
	team_event "$1" | timeout 20 python3 -I -c "$team_harness" "$team_hook" "$2" 300 >/dev/null 2>&1 || code=$?
	printf '%s' "$code"
}
# Where the walk can't tell whose Claude launched the hook, a message to a job is refused: a pane teammate whose input
# names no agent would otherwise pass for the lead. Each row's tree is kept for the rows below, on the refusal's
# reason and on a message to the lead.
undecided_rows=()
undecided_trees=()
unread() {
	local row="$1" tree="$2"
	undecided_rows+=("$row")
	undecided_trees+=("$tree")
	equals "refuses a message to a job when it can't identify the sender: $row" 2 "$(team_limited_code job-6 "$tree")"
}
unread "the tree's root doesn't exist" "$work/team-proc/none"
unread_tree="$(team_tree unread-start 1 "${team_live[@]}")"
rm -r "${unread_tree:?}/300"
unread "the starting process has no entry" "$unread_tree"
unread_tree="$(team_tree unread-cmdline 1 "${team_live[@]}")"
rm "$unread_tree/300/cmdline"
unread "the nearest process's command line is missing" "$unread_tree"
unread_tree="$(team_tree unread-directory 1 "${team_live[@]}")"
rm "$unread_tree/300/cmdline"
mkdir "$unread_tree/300/cmdline"
unread "the nearest process's command line is a directory" "$unread_tree"
unread_tree="$(team_tree unread-empty 1 "${team_live[@]}")"
: >"$unread_tree/300/cmdline"
unread "the nearest process's command line is empty" "$unread_tree"
unread_tree="$(team_tree unread-parent 1 "${team_live[@]}")"
rm "$unread_tree/300/status"
unread "the nearest process's parent is missing" "$unread_tree"
unread_tree="$(team_tree unread-ppid 1 "${team_live[@]}")"
printf 'Name:\tsh\nState:\tS (sleeping)\nPid:\t300\n' >"$unread_tree/300/status"
unread "the nearest process's status names no parent" "$unread_tree"
unread "the top of the tree has no Claude process and no flag" "$(team_tree unread-top 1 /usr/bin/tmux new-session)"
# Parents that lead back to the hook's shell: the walk ends at the first process it has already read, where a walk
# that never ends would answer the time limit's 124.
unread "the parents form a cycle" "$(team_tree unread-cycle 300 /usr/bin/tmux new-session)"
# A failure further up counts as one at the start does: the hook's shell reads well, and its parent has no entry.
unread_tree="$(team_tree unread-above 1 "${team_live[@]}")"
rm -r "${unread_tree:?}/200"
unread "the starting process reads well and the next one up has no entry" "$unread_tree"
# What a refusal says of its sender on stderr, for an event on a fake tree: "unidentified" for a walk that couldn't
# tell, "unrecorded" for a Claude no record names, "teammate" for a Claude the walk recognised by its flags, "named" for
# an agent the input names, "unjudged" for the general reason of a hook that failed, then "refused" for the words every
# refusal ends with.
team_reason() {
	local said out=""
	said="$(printf '%s' "$1" | timeout 20 python3 -I -c "$team_harness" "$team_hook" "$2" 300 2>&1 >/dev/null || true)"
	if [[ "$said" == *"the sender couldn't be identified"* ]]; then out+="unidentified "; fi
	if [[ "$said" == *"the sender isn't a recorded lead"* ]]; then out+="unrecorded "; fi
	if [[ "$said" == *"from a teammate"* ]]; then out+="teammate "; fi
	if [[ "$said" == *'from "'* ]]; then out+="named "; fi
	if [[ "$said" == *"couldn't judge the call"* ]]; then out+="unjudged "; fi
	if [[ "$said" == *"start a fresh agent"* ]]; then out+="refused "; fi
	printf '%s' "$out"
}
for index in "${!undecided_rows[@]}"; do
	equals "says the sender couldn't be identified only when the walk is undecided: ${undecided_rows[index]}" \
		"unidentified refused " "$(team_reason "$(team_event job-6)" "${undecided_trees[index]}")"
done
rm "$team_records/200"
equals "says the sender couldn't be identified only when the walk is undecided: a plain claude with no record" \
	"unrecorded refused " "$(team_reason "$(team_event job-6)" "$lead_tree")"
team_record_lead
live_tree="$(team_tree live-reason 1 "${team_live[@]}")"
equals "says the sender couldn't be identified only when the walk is undecided: a teammate the walk recognised" \
	"teammate refused " "$(team_reason "$(team_event job-6)" "$live_tree")"
equals "says the sender couldn't be identified only when the walk is undecided: an agent_type the input names, no tree" \
	"named refused " "$(team_reason "$(team_event job-6 workshop-builder)" "$work/team-proc/none")"
equals "says the sender couldn't be identified only when the walk is undecided: an agent_id the input names, no tree" \
	"named refused " \
	"$(team_reason '{"tool_name": "SendMessage", "tool_input": {"to": "job-6"}, "agent_id": "a1b2"}' "$work/team-proc/none")"
# The recipient decides first: a message to the lead never asks the walk.
equals "lets a message reach the lead whatever the walk says: the lead's tree" 0 \
	"$(team_limited_code team-lead "$lead_tree")"
equals "lets a message reach the lead whatever the walk says: a teammate's tree" 0 \
	"$(team_limited_code team-lead "$live_tree")"
for index in "${!undecided_rows[@]}"; do
	equals "lets a message reach the lead whatever the walk says: ${undecided_rows[index]}" 0 \
		"$(team_limited_code team-lead "${undecided_trees[index]}")"
done
# The input's own agent decides first, whatever the process tree says.
for tree in "$lead_tree" "$work/team-proc/none"; do
	row="a plain lead's tree"
	[[ "$tree" == "$lead_tree" ]] || row="no tree"
	equals "refuses an agent its input names, whatever its process: agent_type, $row" 2 \
		"$(team_code job-6 workshop-builder "$tree")"
	equals "refuses an agent its input names, whatever its process: agent_id, $row" 2 \
		"$(team_event_code '{"tool_name": "SendMessage", "tool_input": {"to": "job-6"}, "agent_id": "a1b2"}' "$tree")"
done
# As the settings run it, the hook reads the machine's own processes: a stand-in named claude, a link to the shell,
# starts the hook as its child and stays its parent, since a shell that ended on the hook would become it.
if [[ -r /proc/self/cmdline ]]; then
	mkdir -p "$work/team-bin"
	ln -s "$(command -v bash)" "$work/team-bin/claude"
	# The first argument is what the hook itself is run with, which the stand-in reads from its environment, so it is
	# in no command line but the hook's own; the rest are the stand-in's arguments. It records itself first, as a lead
	# does, unless team_record is "no".
	team_real_code() {
		local code=0 hook_arguments="$1"
		shift
		# shellcheck disable=SC2016 # the stand-in's own script
		team_event job-6 | TEAM_HOOK_ARGUMENTS="$hook_arguments" TEAM_RECORD="${team_record:-yes}" \
			PATH="$work/team-bin:$PATH" claude -c \
			'if [[ "$TEAM_RECORD" == yes ]]; then python3 -I "$1" --record </dev/null >/dev/null 2>&1; fi
			python3 -I "$1" $TEAM_HOOK_ARGUMENTS >/dev/null 2>&1; code=$?; exit "$code"' claude "$team_hook" "$@" ||
			code=$?
		printf '%s' "$code"
	}
	equals "reads the real process tree when run as a script: teammate" 2 "$(team_real_code "" --agent-name job-5)"
	equals "reads the real process tree when run as a script: lead" 0 "$(team_real_code "")"
	equals "reads the real process tree when run as a script: a claude that didn't record itself" 2 \
		"$(team_record=no team_real_code "")"
	equals "reads the real process tree when run as a script: lead, the hook itself given --agent-name" 0 \
		"$(team_real_code "--agent-name job-5")"
	team_record_lead # recording removed it, since the machine has no such process
else
	echo "SKIP: reads the real process tree when run as a script: this machine has no /proc/self/cmdline"
fi
equals "takes its process tree from nothing a caller sets" 0 "$(grep -cE 'environ|getenv' "$team_hook" || true)"
# What a text says of the pane teammate: "gap" while it, or the whole text a second argument gives, still can't tell
# one from the lead, then each thing it names.
team_says() {
	local text whole out="" word
	text="$(tr -s '[:space:]' ' ' <<<"$1")"
	whole="$(tr -s '[:space:]' ' ' <<<"${2:-$1}")"
	if [[ "$whole" == *"looks like the lead"* ]]; then out+="gap "; fi
	for word in --agent-name --parent-session-id /proc; do
		if [[ "$text" == *"$word"* ]]; then out+="$word "; fi
	done
	printf '%s' "$out"
}
equals ".claude/hooks/team-message.py says how a pane teammate is recognised" "--agent-name --parent-session-id /proc " \
	"$(team_says "$(python3 -I -c 'import ast, sys; print(ast.get_docstring(ast.parse(open(sys.argv[1]).read())))' "$team_hook")")"
equals "factory/docs/workshop.md says how a pane teammate is recognised" "--agent-name --parent-session-id /proc " \
	"$(team_says "$(awk -v RS= '/^A session starts agents and never messages them afterwards/' "$source_dir/factory/docs/workshop.md")" \
		"$(<"$source_dir/factory/docs/workshop.md")")"
# What a text says of a sender the walk can't identify: each phrase it must hold, in brackets, then each it may no
# longer hold, marked old. The text is read with its whitespace joined, so a phrase may run over a line's end.
team_unidentified() {
	local text out="" phrase
	text="$(tr -s '[:space:]' ' ' <<<"$1")"
	for phrase in "the sender couldn't be identified" "team mode doesn't work on a machine without \`/proc\`" \
		"undocumented"; do
		if [[ "$text" == *"$phrase"* ]]; then out+="[$phrase]"; fi
	done
	for phrase in "can still reach another job's teammate" "Two things are left of the gap" \
		"brings the gap back"; do
		if [[ "$text" == *"$phrase"* ]]; then out+="[old: $phrase]"; fi
	done
	printf '%s' "$out"
}
team_unidentified_said="[the sender couldn't be identified][team mode doesn't work on a machine without \`/proc\`]"
team_unidentified_said+="[undocumented]"
equals ".claude/hooks/team-message.py says an unidentified sender is refused" "$team_unidentified_said" \
	"$(team_unidentified "$(python3 -I -c 'import ast, sys; print(ast.get_docstring(ast.parse(open(sys.argv[1]).read())))' "$team_hook")")"
equals "factory/docs/workshop.md says an unidentified sender is refused" "$team_unidentified_said" \
	"$(team_unidentified "$(awk -v RS= '/^A session starts agents and never messages them afterwards/' "$source_dir/factory/docs/workshop.md")")"
for to in a9640e36147c42b24 workshop-reviewer-code "#42 builder" job- job-0 job-x job-42x " job-42" JOB-42 lead \
	team-lead2 "*" ""; do
	equals "refuses SendMessage to '$to'" 2 "$(team_code "$to")"
	equals "refuses SendMessage to '$to' from the lead's Claude" 2 "$(team_code "$to" "" "$lead_tree")"
done
equals "lets a teammate's SendMessage reach the lead" 0 "$(team_code team-lead workshop-builder)"
equals "refuses a teammate's SendMessage to another job" 2 "$(team_code job-6 workshop-builder)"
equals "refuses a SendMessage to a job from an agent named by id" 2 \
	"$(team_event_code '{"tool_name": "SendMessage", "tool_input": {"to": "job-6"}, "agent_id": "a1b2"}')"
equals "refuses SendMessage with no recipient" 2 "$(team_event_code '{"tool_name": "SendMessage", "tool_input": {}}')"
equals "refuses SendMessage with a recipient that isn't text" 2 \
	"$(team_event_code '{"tool_name": "SendMessage", "tool_input": {"to": ["job-1"]}}')"
equals "refuses input it can't read" 2 "$(team_event_code 'not json')"
equals "refuses input nested too deep to read" 2 "$(team_event_code "$(printf '%.0s[' {1..100000})")"
equals "lets a tool other than SendMessage run" 0 "$(team_event_code '{"tool_name": "Read", "tool_input": {}}')"
said="$(jq -n '{tool_name: "SendMessage", tool_input: {to: "a9640e36147c42b24"}}' | python3 -I "$team_hook" 2>&1 >/dev/null ||
	true)"
contains "says to start a fresh agent" "start a fresh agent" "$said"
export HOME="$team_person_home"
has_rule() { jq -e --arg list "$1" --arg rule "$2" '.permissions[$list] | index($rule)' "$source_dir/.claude/settings.json" >/dev/null; }
for rule in 'Read(**/.env)' 'Read(**/.env.*)' 'Bash(git * --hard*)' 'Bash(git checkout -- *)' 'Bash(git restore *)' \
	'Bash(git checkout * -- *)' 'Bash(git clean*)' 'Bash(git stash drop*)' 'Bash(git -C * clean*)' \
	'Bash(git -C * restore *)'; do
	check "the Workshop's settings deny $rule" has_rule deny "$rule"
done
for rule in 'Bash(gh pr merge*--admin*)' 'Bash(gh api *rulesets*)' 'Edit(**/.claude/hooks/**)' \
	'Edit(**/factory/checks.sh)'; do
	check "the Workshop's settings ask before $rule" has_rule ask "$rule"
done
equals "the Workshop's settings leave arming auto-merge alone" 0 \
	"$(jq '[.permissions.deny[], .permissions.ask[] | select(contains("gh pr merge") and (contains("--admin") | not))] | length' \
		"$source_dir/.claude/settings.json")"
# shellcheck disable=SC2016 # the command as the settings hold it
equals "the Workshop's settings run the hook before Bash" 'python3 -I "$CLAUDE_PROJECT_DIR/.claude/hooks/main-checkout.py"' \
	"$(jq -r '.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks[].command | select(contains("main-checkout"))' \
		"$source_dir/.claude/settings.json")"

# A target's settings keep what they have, and gain the Workshop's hook once, however often it's applied.
target="$(fixture settings)"
mkdir -p "$target/.claude"
jq -n '{permissions: {deny: ["Read(//**/.env)"], ask: ["Bash(own *)"]},
	hooks: {PreToolUse: [{matcher: "Edit", hooks: [{type: "command", command: "./own.sh"}]}]}}' >"$target/.claude/settings.json"
git -C "$target" add -A && git -C "$target" commit -q -m "own settings"
apply "$target" >/dev/null || fail "applies over the repository's own settings"
settings="$target/.claude/settings.json"
equals "keeps the repository's own deny rules" "Read(//**/.env)" "$(jq -r '.permissions.deny[0]' "$settings")"
equals "leaves SendMessage undenied after an apply" 0 \
	"$(jq '[.permissions.deny[] | select(. == "SendMessage")] | length' "$settings")"
equals "wires the team-message hook after an apply" 1 \
	"$(jq '[.hooks.PreToolUse[] | select(.hooks[].command | contains(".claude/hooks/team-message.py"))] | length' "$settings")"
equals "keeps the repository's own hooks" "./own.sh" \
	"$(jq -r '.hooks.PreToolUse[] | select(.matcher == "Edit") | .hooks[].command' "$settings")"
check "copies the hook" test -f "$target/.claude/hooks/main-checkout.py"
git -C "$target" add -A && git -C "$target" commit -q -m applied
apply "$target" >/dev/null || fail "applies again over the merged settings"
equals "adds each deny rule once however often it's applied" 0 "$(jq '.permissions.deny | length - (unique | length)' "$settings")"
equals "keeps the repository's own deny rule first" "Read(//**/.env)" "$(jq -r '.permissions.deny[0]' "$settings")"
equals "keeps the repository's own ask rule first" "Bash(own *)" "$(jq -r '.permissions.ask[0]' "$settings")"
equals "adds the Workshop's sandbox write denials once" '["./.claude/hooks"]' "$(jq -c '.sandbox.filesystem.denyWrite' "$settings")"
equals "adds the Workshop's ask rules once however often it's applied" 0 "$(jq '.permissions.ask | length - (unique | length)' "$settings")"
equals "gains every ask rule the Workshop has" 0 \
	"$(jq -n --slurpfile mine "$settings" --slurpfile shared "$source_dir/.claude/settings.json" \
		'($shared[0].permissions.ask - $mine[0].permissions.ask) | length')"
equals "wires the Workshop's hook once" 1 \
	"$(jq '[.hooks.PreToolUse[] | select(.hooks[].command | contains(".claude/hooks/main-checkout.py"))] | length' "$settings")"
equals "changes nothing on a second apply" "" "$(git -C "$target" status --porcelain)"
# A repository's own hook in the same entry as the Workshop's stays.
jq '(.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks) += [{type: "command", command: "./own-bash.sh"}]' \
	"$settings" >"$settings.new" && mv "$settings.new" "$settings"
git -C "$target" add -A && git -C "$target" commit -q -m "own bash hook"
apply "$target" >/dev/null || fail "applies over an entry the repository shares"
equals "keeps the repository's own hook in the Workshop's entry" "./own-bash.sh" \
	"$(jq -r '.hooks.PreToolUse[].hooks[].command | select(. == "./own-bash.sh")' "$settings")"
git -C "$target" add -A && git -C "$target" commit -q -m "applied again"
# An older wiring of the Workshop's hook is replaced, not kept beside the new one.
jq '.hooks.PreToolUse += [{matcher: "Bash", hooks: [{type: "command", command: "python3 .claude/hooks/main-checkout.py"}]}]' \
	"$settings" >"$settings.new" && mv "$settings.new" "$settings"
git -C "$target" add -A && git -C "$target" commit -q -m "old wiring"
apply "$target" >/dev/null || fail "applies over an older wiring"
equals "replaces an older wiring of the Workshop's hook" 1 \
	"$(jq '[.hooks.PreToolUse[] | select(.hooks[].command | contains(".claude/hooks/main-checkout.py"))] | length' "$settings")"
# A deny rule the Workshop retired goes from a target that has it; the target's own rules stay.
jq '.permissions.deny += ["SendMessage", "Bash(own-deny *)"]' "$settings" >"$settings.new" && mv "$settings.new" "$settings"
git -C "$target" add -A && git -C "$target" commit -q -m "retired deny rule"
apply "$target" >/dev/null || fail "applies over a retired deny rule"
equals "removes the retired SendMessage deny rule" 0 \
	"$(jq '[.permissions.deny[] | select(. == "SendMessage")] | length' "$settings")"
equals "keeps the repository's own deny rules beside a retired one" "Read(//**/.env) Bash(own-deny *)" \
	"$(jq -r '[.permissions.deny[] | select(. == "Read(//**/.env)" or . == "Bash(own-deny *)")] | join(" ")' "$settings")"
git -C "$target" add -A && git -C "$target" commit -q -m "applied over retired"
target="$(fixture no-settings)"
apply "$target" >/dev/null || fail "applies to a repository without settings"
equals "gives a repository without settings the Workshop's" "$(jq -S . "$source_dir/.claude/settings.json")" \
	"$(jq -S . "$target/.claude/settings.json")"
target="$(fixture empty-settings)"
mkdir -p "$target/.claude" && : >"$target/.claude/settings.json"
git -C "$target" add -A && git -C "$target" commit -q -m "empty settings"
apply "$target" >/dev/null || fail "applies to a repository with an empty settings file"
equals "gives an empty settings file the Workshop's" "$(jq -S . "$source_dir/.claude/settings.json")" \
	"$(jq -S . "$target/.claude/settings.json")"
target="$(fixture linked-settings)"
mkdir -p "$target/.claude" && ln -s /dev/null "$target/.claude/settings.json"
equals "refuses a settings file that isn't a file, such as a sandbox's link to /dev/null" 1 \
	"$(apply "$target" >/dev/null 2>&1 && echo 0 || echo 1)"
equals "leaves the link alone" /dev/null "$(readlink "$target/.claude/settings.json")"
target="$(fixture odd-deny)"
mkdir -p "$target/.claude" && echo '{"permissions": {"deny": "Read(.env)"}}' >"$target/.claude/settings.json"
git -C "$target" add -A && git -C "$target" commit -q -m "odd deny"
equals "refuses settings whose deny rules aren't a list" 1 "$(apply "$target" >/dev/null 2>&1 && echo 0 || echo 1)"
echo '{"permissions": {"ask": "Bash(own *)"}}' >"$target/.claude/settings.json"
git -C "$target" add -A && git -C "$target" commit -q -m "odd ask"
equals "refuses settings whose ask rules aren't a list" 1 "$(apply "$target" >/dev/null 2>&1 && echo 0 || echo 1)"
equals "leaves no merge file behind" "" "$(find "$target/.claude" -name 'settings.json.*')"
target="$(fixture planted-link)"
mkdir -p "$target/.claude" && echo '{}' >"$target/.claude/settings.json" && echo outside >"$work/outside"
ln -s "$work/outside" "$target/.claude/settings.json.new"
git -C "$target" add -A && git -C "$target" commit -q -m "planted link"
apply "$target" >/dev/null 2>&1 || true
equals "never writes through a link planted beside the settings" outside "$(cat "$work/outside")"

# --- The temporary-space hook: a warning when the temporary folder is nearly full, never a block or a deletion ------
part "The temporary-space hook: a warning when the temporary folder is nearly full, never a block or a deletion"
space_hook="$source_dir/.claude/hooks/temp-space.py"
space_tmp="$work/space-tmp"
mkdir -p "$space_tmp/big-clone" "$space_tmp/small"
head -c 300000 /dev/zero >"$space_tmp/big-clone/blob" && head -c 1000 /dev/zero >"$space_tmp/small/blob"
space_hook_run() { # free bytes, event
	jq -n --arg event "$2" '{hook_event_name: $event, tool_name: "Bash", tool_input: {command: "echo ok"}}' |
		TMPDIR="$space_tmp" WORKSHOP_TEMP_FREE_BYTES="$1" python3 -I "$space_hook"
	printf ' exit=%s' "$?"
}
low="$(space_hook_run 1000000000 PreToolUse)"
contains "lets the call run when space is low" " exit=0" "$low"
equals "warns the person when space is low" true "$(jq '.systemMessage | test("nearly full")' <<<"${low% exit=*}")"
contains "names the largest folder" "big-clone" "$low"
contains "names the folder that's low" "$space_tmp is nearly full" "$low"
contains "checks /tmp too" "/tmp is nearly full" "$low"
equals "only warns, with no decision in its answer" '["systemMessage"]' "$(jq -c keys <<<"${low% exit=*}")"
equals "lists the largest folder first" yes \
	"$([[ "${low%%small*}" == *big-clone* ]] && echo yes || echo no)"
odd="$space_tmp/"$'\e[31mred\a\nfake line'"$(printf 'x%.0s' {1..200})"
mkdir -p "$odd" && head -c 200000 /dev/zero >"$odd/blob"
odd_warning="$(space_hook_run 1000000000 PreToolUse)"
equals "writes no control characters from a file name" 0 "$(jq -r .systemMessage <<<"${odd_warning% exit=*}" |
	LC_ALL=C tr -d '\n' | LC_ALL=C tr -cd '\000-\037\177' | wc -c | tr -d ' ')"
equals "cuts a long file name short" 0 "$(jq -r .systemMessage <<<"${odd_warning% exit=*}" | grep -c 'x\{150\}')"
rm -rf "$odd"
equals "deletes nothing" 300000 "$(wc -c <"$space_tmp/big-clone/blob" | tr -d ' ')"
contains "warns at session start too" "nearly full" "$(space_hook_run 1000000000 SessionStart)"
equals "says nothing at 2 GB free" " exit=0" "$(space_hook_run 2147483648 PreToolUse)"
contains "warns a byte under 2 GB free" "nearly full" "$(space_hook_run 2147483647 PreToolUse)"
truncate -s 5G "$space_tmp/sparse"
sparse_warning="$(space_hook_run 1 PreToolUse)"
contains "sizes a sparse file by what it takes on disk" "big-clone" \
	"$(jq -r .systemMessage <<<"${sparse_warning% exit=*}" | sed -n 2p)"
rm -f "$space_tmp/sparse"
# shellcheck disable=SC2016 # the command as the settings hold it
space_command='python3 -I "$CLAUDE_PROJECT_DIR/.claude/hooks/temp-space.py"'
equals "the Workshop's settings check the space before Bash" "$space_command" \
	"$(jq -r '.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks[].command | select(contains("temp-space"))' \
		"$source_dir/.claude/settings.json")"
equals "the Workshop's settings check the space at session start" "$space_command" \
	"$(jq -r '.hooks.SessionStart[].hooks[].command | select(contains("temp-space"))' "$source_dir/.claude/settings.json")"
equals "a reapply copies the hook" yes "$(grep -qx '.claude/hooks/temp-space.py' "$source_dir/owned.txt" && echo yes || echo no)"

# --- The Stop hook sends Claude back to run the checks ----------------------------------------------------------
part "The Stop hook sends Claude back to run the checks"

stop_hook="$source_dir/.claude/hooks/on-stop.py"
stop_work="$work/stop"
project="$stop_work/project"
tree="$stop_work/tree"
mkdir -p "$stop_work/home" && mkdir -m 700 "$stop_work/state"
# Every run of checks.sh in this part gets a HOME of the test's own, so none touches the person's cache folder.
persons_home="${HOME:-}"
export HOME="$stop_work/home"
git init -q -b main "$project"
mkdir -p "$project/factory" "$project/sub/deep" "$project/docs" "$project/skills"
# The project's checks note that they ran: the hook must never run them, since it runs outside the sandbox.
printf '#!/usr/bin/env bash\ntouch "%s/checks-ran"\n' "$stop_work" >"$project/factory/checks.sh"
echo "int lib;" >"$project/lib.cs" && echo "int x;" >"$project/sub/deep/x.cs"
echo "# Read me" >"$project/README.md" && echo "# Guide" >"$project/docs/guide.md"
echo "# A skill" >"$project/skills/notes.md"
git -C "$project" add -A
git -C "$project" -c user.name=t -c user.email=t@example.com commit -q -m first
git -C "$project" worktree add -q -b feature "$tree"
# Runs the hook for an event in a session, from a folder (the worktree unless given).
hook_event() {
	local out code=0
	out="$(jq -n --arg cwd "${3:-$tree}" --arg session "$2" --arg event "$1" \
		'{hook_event_name: $event, cwd: $cwd, session_id: $session}' |
		CLAUDE_PROJECT_DIR="$project" WORKSHOP_STOP_STATE="$stop_work/state" timeout 20 python3 -I "$stop_hook" 2>&1)" ||
		code=$?
	printf '%s exit=%s' "$out" "$code"
}
start() { hook_event SessionStart "$1" >/dev/null && sleep 0.03; }
stop_run() { hook_event Stop "$@"; }
edit() { sleep 0.03 && mkdir -p "$(dirname "$tree/$1")" && echo "${2:-changed}" >>"$tree/$1"; }
# Each hook call runs under a time limit, so one that hangs fails its check (exit=124) instead of the suite.
# A pass the checks would record, a moment after the worktree's last change.
record() { sleep 0.03 && mkdir -p "$tree/TestResults" && echo "$1" >"$tree/TestResults/checks-passed"; }
# The files a pass would list, written by hand: every file there, each with its own modification time and size, and the
# ones named, which are gone, with a made-up time and size.
files_listed() {
	{
		(cd "$tree" && find . -type d '(' -name TestResults -o -name obj -o -name bin -o -name node_modules ')' -prune \
			-o '(' -type f -o -type l ')' -printf '%T@ %s %P\0')
		(($# == 0)) || printf '1000000000.000000000 7 %s\0' "$@"
	} >"$tree/TestResults/checks-files"
}
start a
equals "lets Claude stop when the session changed nothing" " exit=0" "$(stop_run a)"
edit lib.cs
sent="$(stop_run a)"
contains "sends Claude back when the checks haven't passed since a change" "exit=2" "$sent"
contains "tells it to run this project's checks on the worktree" "$project/factory/checks.sh --in $tree\`" "$sent"
contains "counts the time" "(1 of 3)" "$sent"
record full
equals "lets Claude stop once the checks passed after the change" " exit=0" "$(stop_run a)"
edit lib.cs
contains "sees an edit after the pass" "exit=2" "$(stop_run a)"
start b
edit "new folder/a b.cs"
record full
edit "new folder/a b.cs" more
contains "sees an edit in place to a new file in a name with spaces" "exit=2" "$(stop_run b)"
start c
record full
files_listed
sleep 0.03 && rm -r "$tree/sub/deep"
contains "sees a deleted folder" "exit=2" "$(stop_run c)"
command rm "$tree/TestResults/checks-files"
began="$(date +%s.%N)"
edit lib.cs
record full
touch -d "@$began" "$tree/TestResults/checks-passed"
contains "won't take a pass from a run that began before the last change" "exit=2" "$(stop_run c2)"
start c3
record full
mkdir -p "$tree/sub/obj" "$tree/sub/bin" "$tree/sub/TestResults" "$tree/node_modules/x"
echo built >"$tree/sub/obj/project.assets.json" && echo built >"$tree/sub/bin/app.dll"
echo results >"$tree/sub/TestResults/run.trx" && echo pkg >"$tree/node_modules/x/index.js"
equals "doesn't count build output, packages or test results as a change" " exit=0" "$(stop_run c3)"
# A passing run lists the git-ignored files it wrote, such as a build's generated CSS, NUL-separated; the hook leaves
# them out while they're as the run left them.
listed() { sleep 0.03 && printf '%s\0' "$@" >"$tree/TestResults/checks-ignored"; }
mkdir -p "$tree/wwwroot/css"
start m
record full
edit wwwroot/css/app.css generated
contains "counts a git-ignored file the run wrote but didn't list (the control)" "exit=2" "$(stop_run m)"
listed wwwroot/css/app.css
equals "leaves out a git-ignored file the passing run listed, and its folder" " exit=0" "$(stop_run m)"
edit wwwroot/css/app.css again
contains "sees a listed file changed after the run listed it" "exit=2" "$(stop_run m)"
listed wwwroot/css/app.css
command rm "$tree/TestResults/checks-ignored" && ln -s "$stop_work/forged-list" "$tree/TestResults/checks-ignored"
printf 'wwwroot/css/app.css\0' >"$stop_work/forged-list"
contains "takes no list that isn't a plain file" "exit=2" "$(stop_run m)"
command rm "$tree/TestResults/checks-ignored"
start m2
record full
sleep 0.03 && mkdir "$tree/wwwroot/cache"
equals "doesn't count a new empty folder, listed or not" " exit=0" "$(stop_run m2)"
listed wwwroot/css/app.css wwwroot/cache/
equals "leaves out a git-ignored folder the passing run listed, and its parent" " exit=0" "$(stop_run m2)"
listed wwwroot/css/app.css
edit wwwroot/css/site.css
contains "sees a file beside a listed one that isn't on the list" "exit=2" "$(stop_run m)"
command rm -r "$tree/wwwroot"
# A build step that creates and removes an entry during the run leaves its folder newer than the pass with nothing in
# it to explain that. A folder's time is no change, whether or not the run listed what it wrote.
mkdir -p "$tree/web" && echo "int w;" >"$tree/web/w.cs" && echo "int k;" >"$tree/web/kept.cs"
start n
command rm -f "$tree/TestResults/checks-ignored"
record full
sleep 0.03 && echo tmp >"$tree/web/.tmp-build" && command rm "$tree/web/.tmp-build"
equals "doesn't count a folder changed during the run when there's no list to mark its end" " exit=0" "$(stop_run n)"
listed
equals "leaves out a folder the passing run created and removed a file in" " exit=0" "$(stop_run n)"
start n1
record full
sleep 0.03 && echo "int n;" >"$tree/web/new.cs"
listed
contains "still sees a file made during the run and kept, in that folder" "exit=2" "$(stop_run n1)"
command rm "$tree/web/new.cs"
start n
record full
listed
files_listed
sleep 0.03 && command rm "$tree/web/w.cs"
contains "sees a file deleted after the pass" "exit=2" "$(stop_run n)"
start n2
sleep 0.03 && command rm "$tree/web/kept.cs"
record docs
listed
# What a documents' pass writes: the code file an earlier pass listed stays on the list.
files_listed web/kept.cs
contains "won't let a documents' pass excuse a code file deleted before the run" "exit=2" "$(stop_run n2)"
command rm -r "$tree/web" "$tree/TestResults"
start d
rm -rf "$tree/TestResults" && mkdir "$tree/TestResults"
edit lib.cs
printf 'full\n' >"$stop_work/forged"
# A record from the future would cover the edit, if the hook followed the link to it.
touch -d "@$(($(date +%s) + 3600))" "$stop_work/forged"
ln -s "$stop_work/forged" "$tree/TestResults/checks-passed"
contains "takes no record that isn't a plain file" "exit=2" "$(stop_run d)"
rm -rf "$tree/TestResults" && mkdir "$tree/TestResults" && mkfifo "$tree/TestResults/checks-passed"
contains "isn't held up by a pipe where the record goes" "exit=2" "$(stop_run d)"
rm -rf "$tree/TestResults"
start e
edit docs/guide.md
docs_sent="$(stop_run e)"
contains "asks only for the documents' checks when the session changed only documents" "--docs\`" "$docs_sent"
record docs
equals "takes a pass of the documents for a change of only documents" " exit=0" "$(stop_run e)"
equals "takes it in a session it never saw start when nothing changed since" " exit=0" "$(stop_run e-unseen)"
start f
edit lib.cs
record docs
code_sent="$(stop_run f)"
contains "won't take a pass of the documents for a code change" "exit=2" "$code_sent"
equals "and asks for every check" 0 "$(grep -c -- '--docs' <<<"$code_sent" || true)"
record full
edit README.md
contains "asks only for the documents' checks for a document edited after a full pass" "--docs\`" "$(stop_run f)"
rm -rf "$tree/TestResults"
start g
edit skills/notes.md
skills_sent="$(stop_run g)"
contains "counts Markdown outside docs/ and the root as code" "exit=2" "$skills_sent"
equals "and asks for every check for it" 0 "$(grep -c -- '--docs' <<<"$skills_sent" || true)"
start h
edit lib.cs
stop_run h >/dev/null && stop_run h >/dev/null && stop_run h >/dev/null
contains "gives up after sending Claude back 3 times" "sent back 3 times" "$(stop_run h)"
contains "and lets Claude stop" "exit=0" "$(stop_run h)"
edit lib.cs
equals "lets Claude stop in a session it never saw start, with no record" " exit=0" "$(stop_run never-started)"
start i
edit lib.cs
equals "lets Claude stop in a session without an id" " exit=0" "$(stop_run "")"
echo "int main;" >>"$project/lib.cs"
equals "leaves the main checkout to the sessions working there" " exit=0" "$(stop_run i "$project")"
other="$stop_work/other"
git init -q -b main "$other" && echo x >"$other/x.cs"
equals "lets Claude stop in a repository other than the project's" " exit=0" "$(stop_run i "$other")"
# A folder a sandboxed command made, with a .git file naming the project's repository, isn't one of its worktrees.
common="$(git -C "$project" rev-parse --path-format=absolute --git-common-dir)"
fake="$project/sub/fake" && mkdir -p "$fake" "$stop_work/fakegit" && echo "int f;" >"$fake/f.cs"
echo "gitdir: $stop_work/fakegit" >"$fake/.git" && echo "$common" >"$stop_work/fakegit/commondir"
echo "$fake/.git" >"$stop_work/fakegit/gitdir"
equals "takes no made-up git folder for a worktree" " exit=0" "$(stop_run i "$fake")"
cp "$tree/.git" "$fake/.git"
equals "takes no .git file that borrows another worktree's" " exit=0" "$(stop_run i "$fake")"
ticked="$stop_work/tick\`x"
git -C "$project" worktree add -q -b ticked "$ticked"
start i2
sleep 0.03 && echo "int t;" >>"$ticked/lib.cs"
equals "leaves alone a worktree whose path holds a backtick" " exit=0" "$(stop_run i2 "$ticked")"
equals "lets Claude stop where the project has no checks" " exit=0" \
	"$(jq -n --arg cwd "$tree" '{hook_event_name: "Stop", cwd: $cwd, session_id: "i"}' |
		CLAUDE_PROJECT_DIR="$stop_work/none" WORKSHOP_STOP_STATE="$stop_work/state" python3 -I "$stop_hook" 2>&1 &&
		echo -n " exit=0")"
contains "sends Claude back from a folder inside the worktree (the control)" "exit=2" "$(stop_run i "$tree/sub")"
chmod 777 "$stop_work/state"
equals "never sends Claude back without a folder only the person can open" " exit=0" "$(stop_run i)"
chmod 700 "$stop_work/state"
# The state folder's files are written by replacing them, so a link planted at a session's name writes nothing through,
# and a pipe planted there holds nothing up.
echo "keep me" >"$stop_work/victim" && ln "$stop_work/victim" "$stop_work/state/k.json"
start k
equals "writes nothing through a link in the state folder" "keep me" "$(cat "$stop_work/victim")"
mkfifo "$stop_work/state/l.json"
equals "isn't held up by a pipe in the state folder" " exit=0" "$(hook_event SessionStart l)"
# A repository's config can make git run a command (a filter, fsmonitor, a promisor remote's fetch), so the hook runs
# no git: a git that notes its own run comes first on the PATH.
mkdir -p "$stop_work/fakebin"
printf '#!/bin/sh\ntouch "%s/git-ran"\nexit 1\n' "$stop_work" >"$stop_work/fakebin/git" && chmod +x "$stop_work/fakebin/git"
start j
edit lib.cs
contains "judges the worktree without git" "exit=2" "$(PATH="$stop_work/fakebin:$PATH" stop_run j)"
check "never runs git" test ! -e "$stop_work/git-ran"
check "never runs the project's checks" test ! -e "$stop_work/checks-ran"
# The record comes from checks.sh itself: a passing run writes it, timed at its start; a failing one leaves none.
recorded="$stop_work/recorded"
git init -q -b main "$recorded" && echo "# Notes" >"$recorded/README.md"
printf 'gen/\n*.css\n' >"$recorded/.gitignore"
git -C "$recorded" add -A && git -C "$recorded" -c user.name=t -c user.email=t@example.com commit -q -m first
# Files dated after the run's start stand in for what a build writes during it.
mkdir -p "$recorded/gen" "$recorded/web" "$recorded/bin"
for file in gen/out.js web/app.css web/old.css web/new.txt bin/app.css; do echo x >"$recorded/$file"; done
for file in gen gen/out.js web/app.css web/new.txt bin/app.css; do touch -d "@$(($(date +%s) + 3600))" "$recorded/$file"; done
touch -d "@1000000000" "$recorded/web/old.css"
"$source_dir/factory/checks.sh" --docs --in "$recorded" >"$stop_work/checks.log" 2>&1 || fail "the documents' checks pass"
equals "a passing run records its kind and commit" "docs $(git -C "$recorded" rev-parse HEAD)" \
	"$(cat "$recorded/TestResults/checks-passed" 2>/dev/null)"
equals "and lists the git-ignored files and folders (ending in /) written during it, outside the ones the hook skips" \
	"gen/ gen/out.js web/app.css" "$(tr '\0' ' ' <"$recorded/TestResults/checks-ignored" 2>/dev/null | sed 's/ $//')"
command rm -r "$recorded/gen" "$recorded/web" "$recorded/bin"
equals "timed at the run's start" "$(stat -c %Y.%y "$recorded/TestResults/.started" 2>/dev/null)" \
	"$(stat -c %Y.%y "$recorded/TestResults/checks-passed" 2>/dev/null)"
# shellcheck disable=SC2016 # the bad script's own text, which shellcheck must flag
printf 'x=1\necho $x\n' >"$recorded/bad.sh" && git -C "$recorded" add bad.sh
"$source_dir/factory/checks.sh" --docs --in "$recorded" >"$stop_work/checks.log" 2>&1 && fail "a bad script fails the checks"
check "a failing run leaves no record" test ! -e "$recorded/TestResults/checks-passed"
# The rows below run this repository's own checks.sh on a worktree of the project with no .slnx, and then the hook. The
# tools its steps start are fakes, so a run is quick and CHECKS_STEP makes its one lint fail, or wait until it's killed.
judged="$stop_work/judged"
passed_list="$judged/TestResults/checks-files"
odd=$'sub/an odd\nname\xff.cs'
mkdir -p "$stop_work/tools"
printf '#!/bin/sh\nexit 0\n' | tee "$stop_work/tools/dotnet" >"$stop_work/tools/shfmt"
cat >"$stop_work/tools/shellcheck" <<FAKE
#!/bin/sh
case "\${CHECKS_STEP:-}" in
fail) exit 1 ;;
wait) touch "$stop_work/waiting" && exec sleep 60 ;;
link) ln -sfn "$stop_work/outside-folder" "$judged/TestResults/checks-files" ;;
links)
	for name in .checks-files checks-files checks-ignored checks-passed; do
		ln -sfn "$stop_work/linked/\$name" "$judged/TestResults/\$name"
	done
	;;
folders)
	for name in checks-files checks-ignored checks-passed; do
		rm -f "$judged/TestResults/\$name" && mkdir -p "$judged/TestResults/\$name/inside"
	done
	;;
css) echo "a {}" >"$judged/made.css" ;;
coverage) ln -s deep "$judged/sub/coverage" && touch -h -d "1 hour" "$judged/sub/coverage" ;;
swap) mv "$judged/TestResults" "$stop_work/swapped-out" && ln -s "$stop_work/linked" "$judged/TestResults" ;;
esac
FAKE
# With CHECKS_SWAP set, TestResults/ becomes a link right after the run made it.
cat >"$stop_work/tools/mkdir" <<FAKE
#!/bin/sh
"$(command -v mkdir)" "\$@" || exit
if [ -n "\${CHECKS_SWAP:-}" ]; then
	mv "$judged/TestResults" "$stop_work/swapped-out" && ln -s "$stop_work/linked" "$judged/TestResults"
fi
FAKE
chmod +x "$stop_work/tools/"*
checks_on_judged() {
	PATH="$stop_work/tools:$PATH" timeout 60 "$source_dir/factory/checks.sh" --in "$judged" "$@" \
		>"$stop_work/checks.log" 2>&1
}
passes_on_judged() { checks_on_judged "$@" || fail "the checks pass on the judged worktree: $(tail -5 "$stop_work/checks.log")"; }
stop_judged() { stop_run "$1" "$judged"; }
placeholder() { : >"$1" && chmod 444 "$1"; }
# Dates everything in the worktree long before any run, links and folders included.
date_back() { find "$judged" -exec touch -h -d @1000000000 {} +; }
# Moves a file made outside the worktree over one in it, with the text and the modification time given.
overwrite() {
	printf '%s\n' "$2" >"$stop_work/outside" && touch -d "$3" "$stop_work/outside" && mv -f "$stop_work/outside" "$judged/$1"
}
# The same for a link, with the target given.
overwrite_link() {
	ln -s "$2" "$stop_work/outside" && touch -h -d "$3" "$stop_work/outside" && mv -fT "$stop_work/outside" "$judged/$1"
}
# Puts the worktree back as one of the copies has it. A copy keeps each modification time, and only that.
put_back() { rm -rf "$judged" && cp -a "$stop_work/$1" "$judged"; }
# A list's paths in a fixed order, one a line, each odd byte escaped, so a line break in a name can't pass for two names.
readable() { LC_ALL=C sort -z | while IFS= read -r -d '' path; do printf '%q\n' "$path"; done; }
paths() { printf '%s\0' "$@" | readable; }
# A list's whole entries in the same way. The digits of a time past the ninth have to be 0 and are left out, so an entry
# of another form shows as it is.
entries() { LC_ALL=C sed -zE 's/^([0-9]+\.[0-9]{9})0* /\1 /' | readable; }
passed_entries() { [[ ! -f "$passed_list" ]] || entries <"$passed_list"; }
passed_paths() { [[ ! -f "$passed_list" ]] || LC_ALL=C sed -zE 's/^[^ ]* [^ ]* //' "$passed_list" | readable; }

git -C "$project" worktree add -q -b judged "$judged"
git -C "$judged" rm -q factory/checks.sh
mkdir -p "$judged/.claude" "$judged/docs/deep" "$judged/mydocs" "$judged/sub/deep"
for file in lib.cs bin lint.sh sub/a sub/ab sub/kept.cs sub/deep/x.cs "$odd" .claude/settings.json .claude/x.md \
	docs/guide.md docs/deep/a.md docs/data.json mydocs/a.md skills/notes.md README.md sub/precise.cs; do
	echo "some text" >"$judged/$file"
done
ln -s lib.cs "$judged/link-to-file" && ln -s sub "$judged/link-to-folder" && ln -s nowhere "$judged/link-to-nothing"
# Placeholders that are there during every run.
placeholder "$judged/.profile" && placeholder "$judged/.claude/loop.md" && ln -s /dev/null "$judged/.claude/routines"
date_back
touch -d @1000000000.123456789 "$judged/sub/precise.cs" && touch -h -d @1000000001 "$judged/link-to-file"
cp -a "$judged" "$stop_work/before-pass"
rows=0
# Each row is a session of its own, so no row meets the limit on how often Claude is sent back. It starts from a new copy
# of the worktree, whose files are older than the session and the pass, change times too. A file a pass wrongly left off
# its list still counts as new, so it can't go unseen.
begin_session() {
	rows=$((rows + 1))
	put_back before-pass
	sleep 0.03
	start "row-$rows"
}
begin_row() {
	begin_session
	passes_on_judged
}
ask() { answer="$(stop_judged "row-$rows")"; }
sub_link() { ln -s "$2" "$judged/$1" && touch -h -d @1000000000 "$judged/$1"; }

# What else the worktree holds before the pass, and what a step makes during it, by the row's name.
before_1970=("1938-04-24 22:13:20" "1969-12-31 23:59:58.5" "1969-12-31 23:59:59.5" "1969-12-31 23:59:58.123456789"
	"1970-01-01 00:00:00")
before_pass() {
	local at
	during=""
	case "$1" in
	"a link to a folder named coverage, made during the run") during=coverage ;;
	"files dated before 1970 left alone")
		for at in "${!before_1970[@]}"; do
			echo "int old;" >"$judged/sub/old-$at.cs" && touch -d "${before_1970[at]} UTC" "$judged/sub/old-$at.cs"
		done
		;;
	"a deleted file dated before 1970") echo x >"$judged/sub/dated.cs" && touch -d "${before_1970[1]} UTC" "$judged/sub/dated.cs" ;;
	"a file dated before 1970")
		echo "some text" >"$judged/sub/dated.cs" && touch -d "${before_1970[3]} UTC" "$judged/sub/dated.cs"
		;;
	*"git-ignored file the run wrote")
		echo made.css >"$judged/.gitignore" && touch -d @1000000000 "$judged/.gitignore"
		during=css
		;;
	"a folder moved in with a file made before the run")
		rm -rf "$stop_work/early" && mkdir "$stop_work/early" && echo "int early;" >"$stop_work/early/early.cs"
		sleep 0.03
		;;
	"a link named bin"*) sub_link sub/bin deep ;;
	"a link named node_modules"*) mkdir "$judged/sub/peer" && sub_link sub/node_modules deep ;;
	"a link at .claude/worktrees"*) sub_link .claude/worktrees ../sub ;;
	esac
}
listed_as_a_file() { contains "$name (on the list of files)" $'\n'"$1"$'\n' $'\n'"$(passed_paths)"$'\n'; }
listed_as_ignored() {
	equals "$name (on the list of git-ignored files)" "$1" "$(tr '\0' '\n' <"$judged/TestResults/checks-ignored")"
}

# What happens in the worktree after the pass, by the row's name.
after_pass() {
	local cc="$judged/.claude/.cc-writes" outside="$stop_work/outside"
	rm -rf "$outside"
	case "$1" in
	"a placeholder left at the root") placeholder "$judged/.mcp.json" ;;
	"a placeholder left in .claude/") placeholder "$judged/.claude/launch.json" ;;
	"a link to /dev/null left in .claude/") ln -s /dev/null "$judged/.claude/launch.json" ;;
	"placeholders made and removed")
		for file in .mcp.json .claude/launch.json sub/.mcp.json; do
			placeholder "$judged/$file" && rm -f "$judged/$file"
		done
		;;
	".claude/.cc-writes/ made") mkdir -m 700 "$cc" ;;
	".claude/.cc-writes/ made and removed") mkdir -m 700 "$cc" && rmdir "$cc" ;;
	"a file made and removed in .claude/.cc-writes/") mkdir -m 700 "$cc" && echo x >"$cc/x" && rm "$cc/x" ;;
	".claude/ later than .claude/.cc-writes/")
		mkdir -m 700 "$cc" && touch -d "@$(($(stat -c %Y "$cc") + 1))" "$judged/.claude"
		;;
	"a placeholder there during the run and gone after it") rm -f "$judged/.profile" "$judged/.claude/loop.md" "$judged/.claude/routines" ;;
	"a listed file's mode changed and changed back") chmod 600 "$judged/lib.cs" && chmod 644 "$judged/lib.cs" ;;
	"a link to a folder named coverage, made during the run") listed_as_a_file sub/coverage ;;
	"files dated before 1970 left alone") listed_as_a_file sub/old-0.cs ;;
	"nothing at all") ;;

	"a file edited in sub/") echo more >>"$judged/sub/kept.cs" ;;
	"a file edited in .claude/") echo more >>"$judged/.claude/settings.json" ;;
	"a new file in sub/") echo new >"$judged/sub/new.cs" ;;
	"a new file in .claude/") echo new >"$judged/.claude/new.md" ;;
	"a new file in .claude/.cc-writes/") mkdir -m 700 "$cc" && echo new >"$cc/new" ;;
	"a file moved in with an old time")
		echo old >"$outside" && touch -d @1000000000 "$outside" && mv "$outside" "$judged/sub/moved.cs"
		;;
	"a folder moved in with a file made before the run")
		mv "$stop_work/early" "$judged/sub/early"
		check "$name (neither of its times shows the move)" test "$judged/TestResults/checks-passed" -nt "$judged/sub/early/early.cs"
		check "$name (the change time)" test \
			"$(find "$judged/sub/early/early.cs" -printf %C@)" \< "$(find "$judged/TestResults/checks-passed" -printf %T@)"
		;;
	"a new link to a folder") ln -s sub "$judged/new-link" ;;
	"a file deleted from the root") rm "$judged/lib.cs" ;;
	"a file deleted from sub/") rm "$judged/sub/kept.cs" ;;
	"a file deleted from .claude/") rm "$judged/.claude/settings.json" ;;
	"a file deleted from .claude/, then .claude/.cc-writes/ made") rm "$judged/.claude/settings.json" && mkdir -m 700 "$cc" ;;
	"a deleted folder") rm -r "$judged/sub/deep" ;;
	"a deleted file named bin") rm "$judged/bin" ;;
	"a deleted file whose name starts another's") rm "$judged/sub/a" ;;
	"a deleted file whose name isn't UTF-8") rm "$judged/$odd" ;;
	"a deleted file dated before 1970") rm "$judged/sub/dated.cs" ;;
	"a deleted git-ignored file the run wrote")
		listed_as_a_file made.css
		listed_as_ignored made.css
		rm "$judged/made.css"
		;;
	"a deleted link to a folder") rm "$judged/link-to-folder" ;;
	"a file renamed in sub/") mv "$judged/sub/kept.cs" "$judged/sub/renamed.cs" ;;
	"a file renamed in .claude/") mv "$judged/.claude/settings.json" "$judged/.claude/renamed.json" ;;
	"a file renamed to another letter case") mv "$judged/lib.cs" "$judged/Lib.cs" ;;
	"a file replaced by a folder of its name") rm "$judged/lib.cs" && mkdir "$judged/lib.cs" ;;
	"a folder replaced by a file of its name") rm -r "$judged/sub/deep" && echo text >"$judged/sub/deep" ;;
	"a folder replaced by a placeholder of its name") rm -r "$judged/sub/deep" && placeholder "$judged/sub/deep" ;;

	"a new empty file its owner may write") : >"$judged/empty" && chmod 644 "$judged/empty" ;;
	"a new empty file only its group may write") : >"$judged/empty" && chmod 460 "$judged/empty" ;;
	"a new empty file only others may write") : >"$judged/empty" && chmod 446 "$judged/empty" ;;
	"a new read-only file that isn't empty") echo text >"$judged/text" && chmod 444 "$judged/text" ;;
	"a new link to another file") ln -s lib.cs "$judged/new-link" ;;
	"a placeholder in place of a listed file")
		rm "$judged/lib.cs" && placeholder "$judged/lib.cs" && touch -d @1000000000 "$judged/lib.cs"
		;;
	"a link to /dev/null in place of a listed file")
		rm "$judged/lib.cs" && ln -s /dev/null "$judged/lib.cs" && touch -h -d @1000000000 "$judged/lib.cs"
		;;

	"an older file of the same size") overwrite sub/kept.cs "same size" @900000000 ;;
	"a file of the same time and another size") overwrite sub/kept.cs "another size" @1000000000 ;;
	"a file dated between the listed time and the run") overwrite sub/kept.cs "same size" @1100000000 ;;
	"a file of the same size whose time differs only after the dot")
		overwrite sub/precise.cs "same size" @1000000000.123456788
		;;
	"a file in .claude/") overwrite .claude/settings.json "same size" @900000000 ;;
	"a file whose name isn't UTF-8") overwrite "$odd" "same size" @900000000 ;;
	"a link pointed elsewhere")
		overwrite_link link-to-file sub/kept.cs @1000000001
		;;
	"a file dated before 1970") overwrite sub/dated.cs "same size" "1969-12-31 23:59:58.123456788 UTC" ;;
	"a link named bin, pointed at a folder with a longer name") overwrite_link sub/bin ../mydocs @1000000000 ;;
	"a link named node_modules, pointed at a folder with a name as long")
		overwrite_link sub/node_modules peer @900000000
		;;
	"a link at .claude/worktrees, pointed at another folder") overwrite_link .claude/worktrees ../mydocs @1000000000 ;;
	"a document") overwrite docs/guide.md "same size" @900000000 ;;
	*) fail "no such row: $1" ;;
	esac
}
ask_after_pass() {
	begin_session
	before_pass "$1"
	CHECKS_STEP="$during" passes_on_judged
	after_pass "$1"
	ask
}
for row in "a placeholder left at the root" "a placeholder left in .claude/" "a link to /dev/null left in .claude/" \
	"placeholders made and removed" ".claude/.cc-writes/ made" ".claude/.cc-writes/ made and removed" \
	"a file made and removed in .claude/.cc-writes/" ".claude/ later than .claude/.cc-writes/" \
	"a placeholder there during the run and gone after it" "a listed file's mode changed and changed back" \
	"a link to a folder named coverage, made during the run" "files dated before 1970 left alone" "nothing at all"; do
	name="lets Claude stop after a pass followed only by: $row"
	ask_after_pass "$row"
	equals "$name" " exit=0" "$answer"
done
for row in "a file edited in sub/" "a file edited in .claude/" "a new file in sub/" "a new file in .claude/" \
	"a new file in .claude/.cc-writes/" "a file moved in with an old time" \
	"a folder moved in with a file made before the run" "a new link to a folder" \
	"a file deleted from the root" "a file deleted from sub/" "a file deleted from .claude/" \
	"a file deleted from .claude/, then .claude/.cc-writes/ made" "a deleted folder" "a deleted file named bin" \
	"a deleted file whose name starts another's" "a deleted file whose name isn't UTF-8" "a deleted file dated before 1970" \
	"a deleted git-ignored file the run wrote" "a deleted link to a folder" \
	"a file renamed in sub/" "a file renamed in .claude/" "a file renamed to another letter case" \
	"a file replaced by a folder of its name" "a folder replaced by a file of its name" \
	"a folder replaced by a placeholder of its name"; do
	name="sends Claude back after a pass followed by: $row"
	ask_after_pass "$row"
	contains "$name" "exit=2" "$answer"
done
for row in "a new empty file its owner may write" "a new empty file only its group may write" \
	"a new empty file only others may write" "a new read-only file that isn't empty" "a new link to another file" \
	"a placeholder in place of a listed file" "a link to /dev/null in place of a listed file"; do
	ask_after_pass "$row"
	contains "takes for no placeholder: $row" "exit=2" "$answer"
done

# What a passing run lists: every kind of file, and a file in a folder of each name the hook skips.
put_back before-pass
rm -rf "${judged:?}/"{lib.cs,bin,lint.sh,README.md,sub,docs,mydocs,skills,factory,.claude,link-to-file,link-to-folder,link-to-nothing}
mkdir -p "$judged/sub/jobs" "$judged/sub/empty-folder" "$judged/.claude"
printf 'ignored.css\n' >"$judged/.gitignore"
echo text | tee "$judged/tracked.cs" "$judged/untracked.cs" "$judged/ignored.css" "$judged/bin" "$judged/$odd" \
	>"$judged/sub/jobs/kept.cs"
git -C "$judged" add tracked.cs .gitignore
for mode in 644 460 446; do : >"$judged/empty-$mode" && chmod "$mode" "$judged/empty-$mode"; done
ln -s tracked.cs "$judged/link-to-file" && ln -s sub "$judged/link-to-folder"
placeholder "$judged/.claude/launch.json" && ln -s /dev/null "$judged/.claude/workflows" && mkfifo "$judged/pipe"
for folder in obj sub/bin sub/node_modules sub/TestResults sub/.git .worktrees .vs .idea .pnpm-store __pycache__ coverage \
	.claude/worktrees factory/jobs; do
	mkdir -p "$judged/$folder" && echo text >"$judged/$folder/inside.txt"
done
echo "a longer text" >"$judged/untracked.cs"
date_back
touch -d @1000000000.123456789 "$judged/tracked.cs"
touch -h -d @1000000001 "$judged/link-to-file" && touch -h -d @1000000002 "$judged/link-to-folder"
rm -rf "$stop_work/every-kind" && cp -a "$judged" "$stop_work/every-kind"
# The size of the worktree's own .git depends on where the tests run.
git_entry="1000000000.000000000 $(stat -c %s "$judged/.git") .git"
every_kind="$(paths "$git_entry" "1000000000.000000000 12 .gitignore" "1000000000.123456789 5 tracked.cs" \
	"1000000000.000000000 14 untracked.cs" "1000000000.000000000 5 ignored.css" "1000000000.000000000 0 empty-644" \
	"1000000000.000000000 0 empty-460" "1000000000.000000000 0 empty-446" "1000000000.000000000 5 $odd" \
	"1000000000.000000000 5 bin" "1000000001.000000000 10 link-to-file" "1000000002.000000000 3 link-to-folder" \
	"1000000000.000000000 5 sub/jobs/kept.cs")"
for row in "a full pass" "a documents' pass" "a pass with a folder no one may read"; do
	name="a passing run lists the worktree's files: $row"
	put_back every-kind
	case "$row" in
	"a full pass") passes_on_judged ;;
	"a documents' pass") passes_on_judged --docs ;;
	*)
		# Root reads any folder.
		((EUID != 0)) || continue
		mkdir "$judged/locked" && echo text >"$judged/locked/inside.txt" && chmod 000 "$judged/locked"
		code=0
		checks_on_judged || code=$?
		chmod 755 "$judged/locked"
		equals "$name (the checks' exit code)" 0 "$code"
		;;
	esac
	equals "$name" "$every_kind" "$(passed_entries)"
done

# What the list holds after the runs that follow a full pass. Each row starts from a full pass in a session the hook saw
# start.
keeps() { printf "keeps what the last pass listed: %s" "$row"; }
sent_for_every_check() {
	ask
	contains "$(keeps)" "exit=2" "$answer"
	equals "$(keeps) (asks for every check)" 0 "$(grep -c -- '--docs' <<<"$answer" || true)"
}
for deleted in lib.cs skills/notes.md .claude/x.md mydocs/a.md docs/data.json; do
	row="$deleted deleted, then a documents' pass"
	[[ "$deleted" != lib.cs ]] || row="a code file deleted, then a documents' pass"
	begin_row
	rm "$judged/$deleted"
	passes_on_judged --docs
	sent_for_every_check
done
row="a code file with an odd name deleted, then a documents' pass"
begin_row
rm "$judged/$odd"
passes_on_judged --docs
sent_for_every_check
# A caller's shell options don't change which names are documents, as the hook reads them.
row="a file ending in .MD deleted, then a documents' pass, with nocasematch from the caller"
begin_session
echo "int big;" >"$judged/BIG.MD"
passes_on_judged
rm "$judged/BIG.MD"
PATH="$stop_work/tools:$PATH" env BASHOPTS=nocasematch "$source_dir/factory/checks.sh" --docs --in "$judged" \
	>"$stop_work/checks.log" 2>&1 || fail "$(keeps) (the run passes)"
sent_for_every_check
row="a code file deleted, then two documents' passes"
begin_row
rm "$judged/lib.cs"
for file in new.cs docs/new.md; do echo "new text" >"$judged/$file" && touch -d @1100000000 "$judged/$file"; done
passes_on_judged --docs
passes_on_judged --docs
sent_for_every_check
judged_files=(.git README.md bin lint.sh sub/a sub/ab sub/kept.cs sub/deep/x.cs "$odd" .claude/settings.json
	.claude/x.md docs/guide.md docs/deep/a.md docs/data.json mydocs/a.md skills/notes.md sub/precise.cs link-to-file
	link-to-folder link-to-nothing)
all_judged=(lib.cs "${judged_files[@]}")
judged_entries=("1000000000.000000000 $(stat -c %s "$judged/.git") .git" "1000000000.123456789 10 sub/precise.cs"
"1000000001.000000000 6 link-to-file" "1000000000.000000000 3 link-to-folder"
"1000000000.000000000 7 link-to-nothing" "1100000000.000000000 9 new.cs" "1100000000.000000000 9 docs/new.md")
for file in lib.cs README.md bin lint.sh sub/a sub/ab sub/kept.cs sub/deep/x.cs "$odd" .claude/settings.json .claude/x.md \
	docs/guide.md docs/deep/a.md docs/data.json mydocs/a.md skills/notes.md; do
	judged_entries+=("1000000000.000000000 10 $file")
done
equals "$(keeps) (the whole list)" "$(paths "${judged_entries[@]}")" "$(passed_entries)"
row="a code file deleted, then a failing run"
begin_row
cp "$passed_list" "$stop_work/last-list" || fail "$(keeps) (the full pass writes a list)"
rm "$judged/lib.cs"
CHECKS_STEP=fail checks_on_judged && fail "$(keeps) (the run fails)"
sent_for_every_check
check "$(keeps) (no record)" test ! -e "$judged/TestResults/checks-passed"
check "$(keeps) (the list as it was)" cmp -s "$stop_work/last-list" "$passed_list"
row="a code file deleted, then a run killed during a step"
begin_row
cp "$passed_list" "$stop_work/last-list" || fail "$(keeps) (the full pass writes a list)"
rm "$judged/lib.cs"
# In a group of its own, all of which gets KILL, so no trap of the script runs and its own folder stays behind.
mkdir "$stop_work/killed-tmp"
CHECKS_STEP=wait TMPDIR="$stop_work/killed-tmp" PATH="$stop_work/tools:$PATH" setsid "$source_dir/factory/checks.sh" --in "$judged" \
	>"$stop_work/checks.log" 2>&1 &
killed=$!
for ((tries = 0; tries < 300; tries++)); do
	[[ ! -e "$stop_work/waiting" ]] || break
	sleep 0.1
done
check "$(keeps) (the run reaches its step)" test -e "$stop_work/waiting"
kill -KILL -- "-$killed"
wait "$killed" 2>/dev/null || true
sent_for_every_check
check "$(keeps) (no record)" test ! -e "$judged/TestResults/checks-passed"
check "$(keeps) (the list as it was)" cmp -s "$stop_work/last-list" "$passed_list"
contains "$(keeps) (the list names the file)" $'\nlib.cs\n' "$(passed_paths)"
row="a code file deleted, a failing documents' run, then a passing one"
begin_row
rm "$judged/lib.cs"
CHECKS_STEP=fail checks_on_judged --docs && fail "$(keeps) (the run fails)"
passes_on_judged --docs
sent_for_every_check
row="a code file deleted, a documents' pass, then a full pass"
begin_row
rm "$judged/lib.cs"
passes_on_judged --docs
passes_on_judged
ask
equals "$(keeps)" " exit=0" "$answer"
row="a document deleted"
begin_row
rm "$judged/docs/guide.md"
ask
contains "$(keeps)" "exit=2" "$answer"
contains "$(keeps) (asks for the documents' checks)" "--docs\`" "$answer"
row="a document deleted, then a documents' pass"
begin_row
rm "$judged/docs/guide.md" "$judged/docs/deep/a.md" "$judged/README.md"
passes_on_judged --docs
ask
equals "$(keeps)" " exit=0" "$answer"
row="a link where the list goes, then a documents' pass"
begin_row
printf '1000000000.000000000 10 gone.cs\0' >"$stop_work/outside-list" && cp "$stop_work/outside-list" "$stop_work/outside-copy"
rm -f "$passed_list" && ln -s "$stop_work/outside-list" "$passed_list"
passes_on_judged --docs
ask
equals "$(keeps)" " exit=0" "$answer"
check "$(keeps) (writes nothing through the link)" cmp -s "$stop_work/outside-copy" "$stop_work/outside-list"
equals "$(keeps) (writes a plain file)" "regular file" "$(stat -c %F "$passed_list" 2>&1)"
equals "$(keeps) (lists only the files there)" "$(paths "${all_judged[@]}")" "$(passed_paths)"
row="a pipe where the list goes, then a documents' pass"
begin_row
rm -f "$passed_list" && mkfifo "$passed_list"
code=0
checks_on_judged --docs || code=$?
equals "$(keeps)" 0 "$code"

# A link made during the run, to a folder: the new list replaces it, and nothing goes into the folder.
row="a link to a folder made where the list goes, during the run"
begin_row
mkdir -p "$stop_work/outside-folder"
CHECKS_STEP="link" passes_on_judged --docs
equals "$(keeps) (nothing goes through it)" "" "$(ls -A "$stop_work/outside-folder")"
equals "$(keeps) (a plain file)" "regular file" "$(stat -c %F "$passed_list" 2>&1)"
# Links made during the run, to files: each is replaced, and none is read or written through. The fixed name
# .checks-files is one a script could keep its new list under.
row="links to files made where the run writes, during the run"
begin_row
linked_results() {
	rm -rf "$stop_work/linked" "$stop_work/swapped-out" && mkdir "$stop_work/linked"
	for name in .checks-files checks-files checks-ignored checks-passed victim; do
		printf '1000000000.000000000 10 gone.cs\0' >"$stop_work/linked/$name"
	done
	find "$stop_work/linked" -exec touch -d @1000000000 {} +
}
plain_file() { [[ -f "$1" && ! -L "$1" ]]; }
# Each file there, with its time, its size and its text.
linked_there() { (cd "$stop_work/linked" && find . -type f -printf '%P %T@ %s ' -exec sh -c 'tr "\0" "\n" <"$1"' - {} \; | sort); }
linked_results
before="$(linked_there)"
CHECKS_STEP="links" passes_on_judged --docs
equals "$(keeps) (the linked files are untouched)" "$before" "$(linked_there)"
for name in checks-files checks-ignored checks-passed; do
	check "$(keeps) ($name is a plain file)" plain_file "$judged/TestResults/$name"
done
equals "$(keeps) (lists only the files there)" "$(paths "${all_judged[@]}")" "$(passed_paths)"
row="folders made where the run writes, during the run"
begin_row
CHECKS_STEP="folders" passes_on_judged
for name in checks-files checks-ignored checks-passed; do
	check "$(keeps) ($name is a plain file)" plain_file "$judged/TestResults/$name"
done
equals "$(keeps) (lists the files there)" "$(paths "${all_judged[@]}")" "$(passed_paths)"
# A link put in TestResults/'s place while the run goes on: the run stops, and what the link leads to keeps its files.
row="a link put in TestResults/'s place as the run starts"
begin_row
linked_results
before="$(linked_there)"
CHECKS_SWAP=yes checks_on_judged --docs && fail "$(keeps) (the run fails)"
equals "$(keeps) (the linked folder is untouched)" "$before" "$(linked_there)"
contains "$(keeps) (says why)" "TestResults isn't the folder this run made" "$(cat "$stop_work/checks.log")"
row="a link put in TestResults/'s place during the run"
begin_row
linked_results
before="$(linked_there)"
CHECKS_STEP="swap" checks_on_judged --docs && fail "$(keeps) (the run fails)"
equals "$(keeps) (the linked folder's files are untouched)" "$before" "$(linked_there)"
# TestResults/ itself may be a link: it goes, and what it leads to stays as it was.
row="a link where TestResults/ goes"
begin_row
rm -rf "$stop_work/outside-results" && mkdir "$stop_work/outside-results"
echo "keep me" >"$stop_work/outside-results/victim"
rm -rf "$judged/TestResults" && ln -s "$stop_work/outside-results" "$judged/TestResults"
passes_on_judged --docs
equals "$(keeps) (the linked folder is untouched)" "victim: keep me" \
	"$(cd "$stop_work/outside-results" && grep -r . . | sed 's|^\./||; s|:|: |')"
equals "$(keeps) (a folder of its own)" "directory" "$(stat -c %F "$judged/TestResults")"

# With no usable list, files are judged by their times alone.
for source in "no pass in the session" "a full record with no list" "a list that is a link" "a list that is a named pipe"; do
	for change in edited new renamed "moved in" deleted placeholder; do
		begin_session
		if [[ "$source" != "no pass in the session" ]]; then
			passes_on_judged
			mv "$passed_list" "$stop_work/real-list" || fail "the pass writes a list"
		fi
		# The link leads to the list the pass wrote, which names the deleted file: a hook that follows it sends Claude back.
		case "$source" in
		*link) ln -s "$stop_work/real-list" "$passed_list" ;;
		*pipe) mkfifo "$passed_list" ;;
		esac
		expected=2
		case "$change" in
		edited) after_pass "a file edited in sub/" ;;
		new) after_pass "a new file in sub/" ;;
		renamed) after_pass "a file renamed in sub/" ;;
		"moved in") after_pass "a file moved in with an old time" ;;
		deleted) after_pass "a file deleted from sub/" && expected=0 ;;
		placeholder) after_pass "a placeholder left at the root" && expected=0 ;;
		esac
		ask
		name="with no usable list, judges files by their times: $source, $change"
		if ((expected == 0)); then
			equals "$name" " exit=0" "$answer"
		else
			contains "$name" "exit=2" "$answer"
		fi
	done
done

# Each list's size limit. The padding is NULs, which name nothing.
for row in "checks-files at 16,777,216 bytes" "checks-files at 16,777,217 bytes" \
	"checks-files at 16,777,217 bytes, with an edit" "checks-ignored at 1,048,576 bytes" \
	"checks-ignored at 1,048,577 bytes"; do
	begin_row
	size="${row#* at }" && size="${size%% bytes*}" && size="${size//,/}"
	if [[ "$row" == checks-files* ]]; then
		truncate -s "$size" "$passed_list"
		if [[ "$row" == *edit ]]; then after_pass "a file edited in sub/"; else after_pass "a file deleted from sub/"; fi
	else
		# A git-ignored file the run wrote: later than its start and earlier than the list.
		echo css >"$judged/made.css" && touch -d "5 seconds ago" "$judged/made.css"
		touch -d "10 seconds ago" "$judged/TestResults/checks-passed"
		# find writes the entry, as in checks.sh: stat rounds the nanoseconds of %.9Y where it's the uutils one.
		find "$judged/made.css" -printf '%T@ %s made.css\0' >>"$passed_list"
		printf 'made.css\0' >"$judged/TestResults/checks-ignored"
		truncate -s "$size" "$judged/TestResults/checks-ignored"
	fi
	ask
	case "$row" in
	"checks-files at 16,777,217 bytes" | "checks-ignored at 1,048,576 bytes")
		equals "keeps each list's size limit: $row" " exit=0" "$answer"
		;;
	*) contains "keeps each list's size limit: $row" "exit=2" "$answer" ;;
	esac
done

# A listed file with another file moved over it that has an old modification time.
overwritten() { printf "judges a listed file that was overwritten: %s" "$row"; }
no_docs() { equals "$(overwritten) (asks for every check)" 0 "$(grep -c -- '--docs' <<<"$answer" || true)"; }
for row in "an older file of the same size" "a file of the same time and another size" \
	"a file dated between the listed time and the run" "a file of the same size whose time differs only after the dot" \
	"a file dated before 1970" "a file in .claude/" "a file whose name isn't UTF-8" "a link pointed elsewhere" \
	"a link named bin, pointed at a folder with a longer name" \
	"a link named node_modules, pointed at a folder with a name as long" \
	"a link at .claude/worktrees, pointed at another folder"; do
	name="$(overwritten)"
	ask_after_pass "$row"
	contains "$(overwritten)" "exit=2" "$answer"
done
row="a git-ignored file the run wrote"
name="$(overwritten)"
begin_session
before_pass "$row"
CHECKS_STEP="$during" passes_on_judged
listed_as_a_file made.css
listed_as_ignored made.css
ask
equals "$(overwritten) (as the run left it)" " exit=0" "$answer"
overwrite made.css "b {}" @900000000
ask
contains "$(overwritten)" "exit=2" "$answer"
for row in "a code file, then a documents' pass" "a code file, then two documents' passes"; do
	begin_row
	after_pass "an older file of the same size"
	passes_on_judged --docs
	[[ "$row" != *two* ]] || passes_on_judged --docs
	ask
	contains "$(overwritten)" "exit=2" "$answer"
	no_docs
done
row="a document"
ask_after_pass "$row"
contains "$(overwritten)" "exit=2" "$answer"
contains "$(overwritten) (asks for the documents' checks)" "--docs\`" "$answer"
row="a document, then a documents' pass"
begin_row
after_pass "a document"
passes_on_judged --docs
ask
equals "$(overwritten)" " exit=0" "$answer"
row="a code file, then a full pass"
begin_row
after_pass "an older file of the same size"
passes_on_judged
ask
equals "$(overwritten)" " exit=0" "$answer"
row="an entry that isn't well formed"
begin_row
digits="$(printf '9%.0s' {1..5000})"
printf '%s\0' gone.cs "x 5 gone.cs" "1000000000.000000000 x gone.cs" "1000000000.000000000 5" \
	"$digits.000000000 5 gone.cs" "-$digits.000000000 5 gone.cs" "1000000000.000000000 $digits gone.cs" >>"$passed_list"
ask
equals "$(overwritten)" " exit=0" "$answer"
# The other entries still count beside it.
rm "$judged/lib.cs"
ask
contains "$(overwritten) (the rest of the list counts)" "exit=2" "$answer"

# A TestResults/ that isn't a real folder. The linked one holds what a pass wrote, with a record that would cover the
# change if the hook read it.
for row in "the record behind a link" "the list of files behind a link" "the git-ignored files behind a link" \
	"a named pipe"; do
	name="reads nothing through a TestResults/ that isn't a folder: $row"
	begin_row
	results_there="$stop_work/results-there"
	rm -rf "$results_there" && mv "$judged/TestResults" "$results_there"
	touch -d "@$(($(date +%s) + 3600))" "$results_there/checks-passed"
	if [[ "$row" == *pipe ]]; then mkfifo "$judged/TestResults"; else ln -s "$results_there" "$judged/TestResults"; fi
	case "$row" in
	*files\ behind*)
		if [[ "$row" == *ignored* ]]; then
			echo new >"$judged/made.css"
			printf 'made.css\0' >"$results_there/checks-ignored"
			touch -d "@$(($(date +%s) + 3600))" "$results_there/checks-ignored"
		else
			after_pass "a file deleted from sub/"
		fi
		;;
	*) after_pass "a file edited in sub/" ;;
	esac
	ask
	if [[ "$row" == "the list of files"* ]]; then
		equals "$name" " exit=0" "$answer"
	else
		contains "$name" "exit=2" "$answer"
	fi
done

rm -f "$stop_work/git-ran" "$stop_work/checks-ran"
name="runs no program to judge a listed file that's gone"
begin_row
after_pass "a file deleted from sub/"
PATH="$stop_work/fakebin:$PATH" ask
contains "$name" "exit=2" "$answer"
check "$name (git)" test ! -e "$stop_work/git-ran"
check "$name (the project's checks)" test ! -e "$stop_work/checks-ran"

how_judged="The Stop hook judges a change by files, never by a folder's time. A file changed when it was modified after\
 the passing run's start, when the list that run wrote, TestResults/checks-files, names it and it's gone or its\
 modification time or size isn't the one listed, or when the list doesn't name it and it was made, moved or renamed\
 after that start. With no pass, the session's start takes the run's place. A sandbox's placeholder, which is an empty\
 file no one may write or a link to /dev/null, is never on the list and is no change. With no list, one over 16 MiB or\
 one that isn't a plain file in a real TestResults/ folder, a deleted file isn't seen; the pre-push hook and CI still\
 run the checks."
changed_nothing="A session that changed nothing isn't sent back only while the last pass's list, if there is one, still\
 matches the files: a run that fails removes the record and keeps that list."
results_folder="The run's own results folder is made in the person's cache folder, where sandboxed commands can't write,\
 and in the temporary folder only when that can't be written."
unlisted_judged="With a list, a file it doesn't name is new whatever its times, which shows a file in a folder that was\
 moved in whole. With no list, a file made before that start in a folder moved in after it isn't seen either."
follows_paragraph() { [[ "$text" == *"$how_judged"*"$unlisted_judged"* ]]; }
lacks() { [[ "$text" != *"$1"* ]]; }
# A file's text without backticks and a comment's leading #, and with every line break and run of spaces as one space.
evened() { tr -d '`' | sed 's/^[[:space:]]*#*//' | tr -s '[:space:]' ' '; }
for file in .claude/hooks/on-stop.py factory/checks.sh factory/docs/workshop.md factory/CLAUDE.md; do
	text="$(evened <"$source_dir/$file")"
	check "$file says how a file the list doesn't name is judged" follows_paragraph
	name="$file says what the last widening changed"
	case "$file" in
	*on-stop.py | *workshop.md)
		check "$name" grep -qF -- "$changed_nothing" <<<"$text"
		check "$name (and no longer the old sentence)" lacks "so a session that changed nothing isn't sent back"
		;;
	*)
		check "$name" grep -qF -- "$results_folder" <<<"$text"
		check "$name (and no longer the old sentence)" lacks "a second workshop-run.<random> in the temporary folder"
		;;
	esac
	name="$file says how the Stop hook judges a change"
	check "$name" grep -qF -- "$how_judged" <<<"$text"
	check "$name (and no longer by folders)" \
		test 0 = "$(grep -cF 'a folder stands in for what was removed from it' <<<"$text" || true)"
done
name="factory/CLAUDE.md says which records the Gate leaves out"
text="$(evened <"$source_dir/factory/CLAUDE.md")"
check "$name" grep -qF -- "its TestResults replace the worktree's, copied but for checks-passed, checks-ignored and\
 checks-files, with the coverage report's file names changed to the worktree's" <<<"$text"
check "$name (and no longer the old sentence)" lacks "copied but for checks-passed and checks-ignored"
name="factory/CLAUDE.md says how the Gate brings the results over"
check "$name" grep -qF -- "The report's names are changed before the copy starts. The copy goes into a new folder in the\
 person's cache folder, where sandboxed commands can't write, under a name no one can guess (workshop-results-<id>). Each\
 folder of it is checked not to be a link and each file is made only where nothing stands at its name. The finished\
 folder is then moved into place as TestResults in one step, so nothing is made in or beside the worktree before that and\
 nothing planted there is opened or entered. When that folder can't be made, or the copy or the move fails, as a move\
 between two file systems does, the copy is removed and the fresh run can't stand in." <<<"$text"
check "$name (and no longer beside the worktree)" lacks "is made beside the worktree, in .worktrees/"
name="factory/checks.sh no longer says noclobber follows no link"
text="$(evened <"$source_dir/factory/checks.sh")"
check "$name" lacks "With noclobber the shell makes the file itself or fails, so it follows no link."
# The comment right above write_new: every line since the last one that is no comment.
text="$(awk '/^write_new\(\)/ { print above; exit } /^#/ { above = above $0 "\n"; next } { above = "" }' \
	"$source_dir/factory/checks.sh" | evened)"
contains "$name (and says how a record is made)" "made only where nothing stands at its name" "$text"
copied_how="Each folder of that copy, a nested one too, is checked once it's entered, and each file in it, and .started,\
 is made only where nothing stands at its name, so nothing planted there is opened or written through."
for file in factory/checks.sh factory/CLAUDE.md; do
	# Of a script, only its header: the comments above its first command.
	text="$(sed '/^set /q' "$source_dir/$file" | evened)"
	check "$file says how the results are copied" grep -qF -- "$copied_how" <<<"$text"
done
export HOME="$persons_home"
rm -rf "$stop_work"
# shellcheck disable=SC2016 # the command as the settings hold it
stop_command='python3 -I "$CLAUDE_PROJECT_DIR/.claude/hooks/on-stop.py"'
equals "the Workshop's settings run the hook when Claude stops" "$stop_command" \
	"$(jq -r '.hooks.Stop[].hooks[].command' "$source_dir/.claude/settings.json")"
equals "and when a session starts, to note its start" "$stop_command" \
	"$(jq -r '.hooks.SessionStart[].hooks[].command | select(contains("on-stop"))' "$source_dir/.claude/settings.json")"
equals "the Workshop's settings keep sandboxed commands from writing the hooks" '["./.claude/hooks"]' \
	"$(jq -c '.sandbox.filesystem.denyWrite' "$source_dir/.claude/settings.json")"
equals "a reapply copies the hook and the verify skill" 2 \
	"$(grep -cxE '\.claude/hooks/on-stop\.py|\.claude/skills/verify/' "$source_dir/owned.txt")"

# --- Launch profiles: every factory/bin script runs without one --------------------------------------------------
part "Launch profiles: every factory/bin script runs without one"

# Every run of a factory/bin script, written anywhere the Workshop ships or an agent reads, passes --no-launch-profile
# (tests/launch_profile_runs.pl says what counts as one). Blog posts record what was true, and this file holds the runs
# the check must find.
launch_profile_runs() {
	git -C "$1" ls-files -z -- . ':!docs/blogs' ':!tests/apply.test.sh' |
		(cd "$1" && xargs -0 perl "$source_dir/tests/launch_profile_runs.pl")
}
# Held in a variable first, so set -e stops the suite when the scan itself fails.
source_runs="$(launch_profile_runs "$source_dir")"
equals "runs every factory/bin script with --no-launch-profile" "" "$source_runs"
profiles="$(mktemp -d)"
git -C "$profiles" init -q
# shellcheck disable=SC2016 # the file's text, written as it is
printf 'Run `dotnet run factory/bin/shoot.cs -- 1`, or\n`dotnet run --no-build\n  factory/bin/job.cs`.\n' >"$profiles/a.md"
# shellcheck disable=SC2016 # the file's text, written as it is
printf 'dotnet run --no-launch-profile factory/bin/gate.cs\n"$(dotnet run "$summary_app")"\n' >"$profiles/b.sh"
printf 'dotnet run -c Release factory/bin/job.cs\ndotnet factory/bin/gate.cs\ndotnet run -c Release --no-launch-profile factory/bin/route.cs\n' \
	>"$profiles/c.sh"
printf '// The router: dotnet run\n// factory/bin/route.cs -- <issue>.\n' >"$profiles/d.cs"
# shellcheck disable=SC2016 # the file's text, written as it is
printf 'dotnet run \\\n\tfactory/bin/clean.cs\nout="$(dotnet run "${summary_app}")"\n' >"$profiles/e.sh"
# shellcheck disable=SC2016 # the file's text, written as it is
printf '%s\n' 'dotnet run -c Release "$summary_app"' 'dotnet run -c "$config" factory/bin/job.cs' \
	'dotnet run --no-launch-profile-arguments factory/bin/job.cs' \
	'dotnet run -c Release -f net11.0 -r linux-x64 -v q --no-build factory/bin/job.cs' \
	'dotnet run --no-build --file .github/scripts/x.cs -- --regenerate "$REGENERATE"' >"$profiles/f.sh"
printf '// The job: dotnet\n// run factory/bin/job.cs -- list.\n' >"$profiles/g.cs"
printf '# Run: dotnet run\n# factory/bin/job.cs -- list\n' >"$profiles/h.sh"
printf '/**\n * dotnet run\n * factory/bin/route.cs -- <issue>\n */\n' >"$profiles/i.cs"
# shellcheck disable=SC2016 # the file's text, written as it is
printf '%s\n' '**`dotnet run factory/bin/job.cs`**' 'Each: `dotnet run factory/bin/$name.cs`.' >"$profiles/j.md"
mkdir -p "$profiles/docs/blogs" && printf 'dotnet run factory/bin/job.cs\n' >"$profiles/docs/blogs/old.md"
git -C "$profiles" add -A
# shellcheck disable=SC2016 # the runs as the check prints them
expected_runs="$(printf '%s\n' \
	'a.md: dotnet run factory/bin/shoot.cs' \
	'a.md: dotnet run --no-build factory/bin/job.cs' \
	'b.sh: dotnet run $summary_app' \
	'c.sh: dotnet run -c Release factory/bin/job.cs' \
	'c.sh: dotnet factory/bin/gate.cs' \
	'd.cs: dotnet run // factory/bin/route.cs' \
	'e.sh: dotnet run \ factory/bin/clean.cs' \
	'e.sh: dotnet run ${summary_app}' \
	'f.sh: dotnet run -c Release $summary_app' \
	'f.sh: dotnet run -c $config factory/bin/job.cs' \
	'f.sh: dotnet run --no-launch-profile-arguments factory/bin/job.cs' \
	'f.sh: dotnet run -c Release -f net11.0 -r linux-x64 -v q --no-build factory/bin/job.cs' \
	'g.cs: dotnet // run factory/bin/job.cs' \
	'h.sh: dotnet run # factory/bin/job.cs' \
	'i.cs: dotnet run * factory/bin/route.cs' \
	'j.md: dotnet run factory/bin/job.cs' \
	'j.md: dotnet run factory/bin/$name.cs')"
profile_runs="$(launch_profile_runs "$profiles")"
equals "finds a factory/bin run without the flag: wrapped, after an option's value, in a variable, or as dotnet <file>" \
	"$expected_runs" "$profile_runs"
rm -rf "$profiles"

# --- Full: a buildable repository passes its own checks.sh --------------------------------------------------------

if [[ "$full" == true ]]; then
	part "Full: a buildable repository passes its own checks.sh"
	dir="$work/full"
	mkdir -p "$dir/src/App"
	(
		cd "$dir"
		git init -q -b main
		cp "$source_dir/global.json" "$source_dir/NuGet.config" .
		project src/App/App.csproj
		# A real xUnit v3 project not named .Tests: its package's props make it a test project, so checks.sh runs it.
		mkdir -p tests/App.UnitTests
		printf '%s\n' '<Project Sdk="Microsoft.NET.Sdk">' \
			'  <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>' \
			'  <ItemGroup>' \
			'    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />' \
			'    <PackageReference Include="Microsoft.Testing.Extensions.CodeCoverage" Version="18.12.0" />' \
			'  </ItemGroup>' \
			'</Project>' >tests/App.UnitTests/App.UnitTests.csproj
		printf '%s\n' 'namespace App.UnitTests;' '' 'public sealed class SumTests' '{' \
			$'\t[Xunit.Fact]' $'\tpublic void Sum_TwoAndTwo_IsFour() => Xunit.Assert.Equal(4, 2 + 2);' '}' \
			>tests/App.UnitTests/SumTests.cs
		dotnet new sln -n Full --format slnx >/dev/null
		dotnet sln Full.slnx add src/App/App.csproj tests/App.UnitTests/App.UnitTests.csproj >/dev/null
		printf 'root = true\n\n[*.cs]\nindent_style = tab\n' >.editorconfig
		printf 'bin/\nobj/\nTestResults/\n' >.gitignore
		git add -A && git commit -q -m init && git switch -q -c feature/1-workshop
	)
	# The doctor runs at the end, and --setup-github makes what it can: here, with no GitHub origin, the clone's hook.
	# CI is off for it, since on CI the doctor skips the clone's hook and baseline.
	out="$(WORKSHOP_NO_DOCTOR='' CI=false apply --setup-github "$dir")" || fail "applies to the buildable repository:"$'\n'"$out"
	contains "the doctor reports on the target" "The Workshop's doctor, in $dir:" "$out"
	contains "the doctor finds no test baseline yet" "MISSING  test baseline" "$out"
	contains "the doctor finds the seeds unfilled" "still as seeded: CLAUDE.md, CONTEXT.md, docs/CODING_STANDARDS.md, .claude/rules/testing.md, factory/review.md" "$out"
	contains "the doctor skips GitHub without a GitHub origin" "the origin isn't a GitHub repository" "$out"
	equals "--setup-github sets the clone's hook" ".github/hooks" "$(git -C "$dir" config --get core.hooksPath)"
	if out="$(cd "$dir" && factory/checks.sh 2>&1)"; then pass; else fail "checks.sh passes after apply:"$'\n'"${out: -3000}"; fi
	contains "checks.sh runs a test project not named .Tests" "dotnet test App.UnitTests" \
		"$(cut -f3 "$dir/TestResults/steps.tsv" 2>/dev/null)"

	# tests/target.sh on a target whose repository tests use a member the engine doesn't have, as #130's rename did.
	clone="$work/full-target"
	git -C "$dir" add -A && git -C "$dir" commit -q -m workshop
	git clone -q "$dir" "$clone"
	mkdir -p "$clone/factory/tests/Workshop.Tests.Repository/Config"
	printf 'namespace Workshop.Tests.Repository.Config;\n\npublic static class Renamed\n{\n\tpublic static object Old(Workshop.Config.PreviewSettings preview) => preview.NoSuchMember;\n}\n' \
		>"$clone/factory/tests/Workshop.Tests.Repository/Config/Renamed.cs"
	git -C "$clone" add -A && git -C "$clone" commit -q -m "uses a member the engine renamed"
	if out="$(GITHUB_ACTIONS=true "$source_dir/tests/target.sh" acme/Full "$clone" 2>&1)"; then
		fail "target.sh fails on a target that uses a renamed member"
	else
		contains "target.sh fails at the build" "acme/Full failed at build" "$out"
		contains "target.sh names the file and the error" \
			"::error title=acme/Full (build)::factory/tests/Workshop.Tests.Repository/Config/Renamed.cs(5," "$out"
		contains "target.sh names the missing member" "NoSuchMember" "$out"
	fi

	# cost.cs in a repository whose config still has the prices from before factory/prices.json, with one run to price.
	mkdir -p "$work/costs/factory"
	costs="$(cd "$work/costs" && pwd -P)"
	cp "$source_dir/global.json" "$costs/global.json"
	one_price() {
		printf '{"prices": {"claude-opus-5-5": [{"input": %s, "output": 20, "cacheWrite5m": 5, "cacheWrite1h": 8, "cacheRead": 0.2}]}}\n' "$1"
	}
	one_price 40 >"$costs/factory/config.json"
	one_price 4 >"$costs/factory/prices.json"
	runs="$work/cost-claude/projects/${costs//[^A-Za-z0-9]/-}/session-1/subagents"
	mkdir -p "$runs"
	printf '{"agentType": "workshop-builder", "description": "#42 builder round 1"}\n' >"$runs/agent-a1.meta.json"
	printf '{"type": "assistant", "message": {"id": "m", "model": "claude-opus-5-5", "usage": {"input_tokens": 1000000, "output_tokens": 0}}}\n' \
		>"$runs/agent-a1.jsonl"
	# Its output and errors go to $work/cost-out and $work/cost-err, and its exit code is printed.
	cost_run() {
		(cd "$costs" && CLAUDE_CONFIG_DIR="$work/cost-claude" \
			dotnet run --no-launch-profile "$source_dir/factory/bin/cost.cs" -- 42) >"$work/cost-out" 2>"$work/cost-err" &&
			echo 0 || echo $?
	}
	code="$(cost_run)"
	# shellcheck disable=SC2016 # a price, not a parameter
	equals "cost.cs prices from factory/prices.json, not an older config section" \
		'0 TOTAL 42 $4.0000 (1 agent runs)' "$code $(grep '^TOTAL' "$work/cost-out" || cat "$work/cost-err")"
	rm "$costs/factory/prices.json"
	code="$(cost_run)"
	if [[ "$code" != 0 ]] &&
		grep -qxF "Config.Missing: There's no Workshop price list at $costs/factory/prices.json." "$work/cost-err" &&
		! grep -q '^TOTAL' "$work/cost-out"; then
		pass
	else
		fail "cost.cs refuses a missing factory/prices.json instead of an older config section: exit $code:"$'\n'"$(cat "$work/cost-out" "$work/cost-err")"
	fi
fi

printf '%d passed, %d failed\n' "$passes" "$failures"
((failures == 0))
