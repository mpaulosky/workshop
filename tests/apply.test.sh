#!/usr/bin/env bash
# Tests apply.sh, reapply.sh and the solution-driven parts of checks.sh against made-up repositories.
#
#   tests/apply.test.sh          the fast cases: what's copied, seeded, derived from the .slnx, and refused
#   tests/apply.test.sh --full   also applies to a buildable repository and runs its checks.sh (minutes)
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
full=false
[[ "${1:-}" == "--full" ]] && full=true

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
passes=0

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

project() {
	local path="$1" packages="${2:-}" ref=""
	mkdir -p "$(dirname "$path")"
	for package in $packages; do
		ref+="<PackageReference Include=\"$package\" Version=\"1.0.0\" />"
	done
	printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup>%s</ItemGroup></Project>\n' "$ref" >"$path"
}

# A repository like the ones the Workshop serves: an app, unit tests, slow tests and test data, on a feature branch.
fixture() {
	local dir="$work/$1"
	mkdir -p "$dir"
	(
		cd "$dir"
		git init -q -b main
		git config user.email test@example.com
		git config user.name Test
		project src/App/App.csproj
		project src/Domain/Domain.csproj
		project testutils/App.TestData/App.TestData.csproj
		project tests/App.Tests.Unit/App.Tests.Unit.csproj
		project tests/App.Tests.Integration/App.Tests.Integration.csproj "Testcontainers.MongoDb"
		project tests/AppHost.Tests/AppHost.Tests.csproj "Aspire.Hosting.Testing"
		project tests/App.Tests.E2E/App.Tests.E2E.csproj "Microsoft.Playwright"
		project tests/App.Tests.Browser/App.Tests.Browser.csproj "Microsoft.Playwright Testcontainers.MongoDb"
		cat >Demo.slnx <<-'EOF'
			<Solution>
			  <Folder Name="/src/">
			    <Project Path="src/App/App.csproj" />
			    <Project Path="src/Domain/Domain.csproj" />
			  </Folder>
			  <Folder Name="/tests/">
			    <Project Path="testutils/App.TestData/App.TestData.csproj" />
			    <Project Path="tests/App.Tests.Unit/App.Tests.Unit.csproj" />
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

target="$(fixture dry)"
out="$(apply --dry-run "$target")"
contains "dry run names the solution" "Demo.slnx" "$out"
contains "dry run shows the code folders" '"src/"' "$out"
contains "dry run shows the test folders" '"tests/","testutils/"' "$out"
equals "dry run changes nothing" "" "$(git -C "$target" status --porcelain)"

# --- Apply ----------------------------------------------------------------------------------------------------------

target="$(fixture applied)"
out="$(apply "$target")"
config="$target/factory/config.json"
equals "code folders come from the solution" '["src/"]' "$(jq -c '.gate.codeFolders' "$config")"
equals "test folders come from the solution" '["tests/","testutils/"]' "$(jq -c '.gate.testFolders' "$config")"
equals "a person fills humanPaths" '[]' "$(jq -c '.humanPaths' "$config")"
contains "the solution is protected" '"Demo.slnx"' "$(jq -c '.protectedPaths' "$config")"
# Read each pattern whole: an unquoted $(jq ...) would expand it here, in whatever folder the test runs from.
while IFS= read -r pattern; do
	check "protected path $pattern matches a file" bash -c "cd '$target' && shopt -s globstar nullglob dotglob && f=($pattern) && ((\${#f[@]} > 0))"
done < <(jq -r '.protectedPaths[] | select(startswith("**/") | not)' "$config")
equals "workshop.json records the commit" "$(git -C "$source_dir" rev-parse HEAD)" "$(jq -r '.commit' "$target/factory/workshop.json")"
check "workshop.json records a version" test -n "$(jq -r '.version // empty' "$target/factory/workshop.json")"
for owned in factory/bin/job.cs factory/src/Workshop/Workshop.csproj factory/checks.sh factory/.editorconfig \
	.claude/agents/workshop-builder.md .claude/skills/workshop/SKILL.md \
	factory/tests/Workshop.Tests.Repository/Agents/AgentFilesTests.cs; do
	check "copies $owned" cmp -s "$source_dir/$owned" "$target/$owned"
done
# The CI process: the parts every repository runs the same, owned; ci.yml and dependabot.yml, seeded below.
for owned in .github/workflows/release.yml .github/workflows/backfill-blog-posts.yml .github/workflows/codeql.yml \
	.github/scripts/release_post.cs .github/scripts/ReleasePost.cs .github/scripts/Directory.Packages.props \
	.github/hooks/pre-push factory/release-docs-only.sh; do
	check "copies $owned" cmp -s "$source_dir/$owned" "$target/$owned"
done
check "the pre-push hook can run" test -x "$target/.github/hooks/pre-push"
for seeded in .github/workflows/ci.yml .github/dependabot.yml .markdownlint-cli2.jsonc .yamllint.yml \
	package.json pnpm-workspace.yaml pnpm-lock.yaml; do
	check "seeds $seeded" cmp -s "$source_dir/seed/$seeded" "$target/$seeded"
done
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

# checks.sh reads the solution: a project that starts the AppHost or drives a browser is slow, and Docker or
# Chromium is named where a project needs it.
plan="$(cd "$target" && factory/checks.sh --list)"
contains "a unit test project is fast" "fast	-	tests/App.Tests.Unit/App.Tests.Unit.csproj" "$plan"
contains "Testcontainers needs Docker" "fast	docker	tests/App.Tests.Integration/App.Tests.Integration.csproj" "$plan"
contains "an AppHost test is slow" "slow	docker	tests/AppHost.Tests/AppHost.Tests.csproj" "$plan"
contains "a browser test is slow and needs Chromium" "slow	chromium	tests/App.Tests.E2E/App.Tests.E2E.csproj" "$plan"
contains "a browser test with a container needs both" "slow	chromium,docker	tests/App.Tests.Browser/App.Tests.Browser.csproj" "$plan"
contains "the engine's tests run" "fast	-	factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj" "$plan"
contains "test data isn't run" "solution	Demo.slnx" "$plan"
check "test data isn't a test project" bash -c "! grep -q TestData <<<'$plan'"

# --- Apply again: owned files come back, seeds stay the repository's own, retired files go ------------------------

git -C "$target" add -A && git -C "$target" commit -q -m apply
jq '.concurrency = 1' "$config" >"$work/c.json" && mv "$work/c.json" "$config"
printf 'ours\n' >>"$target/factory/triage.md"
printf 'changed\n' >>"$target/factory/checks.sh"
printf 'old\n' >"$target/factory/src/Workshop/Retired.cs"
printf 'old\n' >"$target/factory/ADOPTING.md"
git -C "$target" add -A && git -C "$target" commit -q -m local
"$source_dir/reapply.sh" "$target" >/dev/null 2>&1 || fail "reapply runs"
equals "keeps the repository's config" "1" "$(jq '.concurrency' "$config")"
check "keeps the repository's triage rules" grep -qx ours "$target/factory/triage.md"
check "restores an owned file" cmp -s "$source_dir/factory/checks.sh" "$target/factory/checks.sh"
check "removes a file the Workshop no longer has" test ! -e "$target/factory/src/Workshop/Retired.cs"
check "removes a file retired.txt names" test ! -e "$target/factory/ADOPTING.md"
equals "adds each project to the solution once" "1" \
	"$(grep -c 'factory/src/Workshop/Workshop.csproj' "$target/Demo.slnx")"

# --- Full: a buildable repository passes its own checks.sh --------------------------------------------------------

if [[ "$full" == true ]]; then
	dir="$work/full"
	mkdir -p "$dir/src/App"
	(
		cd "$dir"
		git init -q -b main
		git config user.email test@example.com
		git config user.name Test
		cp "$source_dir/global.json" "$source_dir/NuGet.config" .
		project src/App/App.csproj
		dotnet new sln -n Full --format slnx >/dev/null
		dotnet sln Full.slnx add src/App/App.csproj >/dev/null
		printf 'root = true\n' >.editorconfig
		printf 'bin/\nobj/\nTestResults/\n' >.gitignore
		git add -A && git commit -q -m init && git switch -q -c feature/1-workshop
	)
	apply "$dir" >/dev/null || fail "applies to the buildable repository"
	if out="$(cd "$dir" && factory/checks.sh 2>&1)"; then pass; else fail "checks.sh passes after apply:"$'\n'"${out: -3000}"; fi
fi

printf '%d passed, %d failed\n' "$passes" "$failures"
((failures == 0))
