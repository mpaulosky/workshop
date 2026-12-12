#!/usr/bin/env bash
# The repository's checks: everything CI would reject, run locally first.
#
#   factory/checks.sh          fast tier: lint, restore, build, format, fast test projects
#   factory/checks.sh --merge  adds the slow tier: the test projects that start the AppHost
#   factory/checks.sh --docs   the lints only, for a pull request that changes only release documents
#   factory/checks.sh --in DIR checks the tree at DIR (a job's worktree) with this copy of the checks
#
# It never rewrites files: no --fix and no snapshot accept. Steps for things the repository
# doesn't have yet (workflows, the solution, a test project) are skipped and say so.
#
# Each step's outcome and time go to TestResults/steps.tsv, and each test project writes a TRX report there. As it
# exits, it runs factory/bin/summary.cs, which turns them into TestResults/summary.md; CI shows that on the run's page.
# See factory/docs/workshop.md, "Checks".
set -euo pipefail

tree="$(dirname "${BASH_SOURCE[0]}")/.."
# This copy's summary.cs, like this copy's checks: --in DIR doesn't run DIR's own.
summary_app="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/bin/summary.cs"

SOLUTION="Auth0Management.slnx"
SLOW_TESTS=("AppHost.Tests.Integration" "UI.Tests.E2E")

merge=false
docs=false
while (($# > 0)); do
	case "$1" in
	--merge) merge=true ;;
	--docs) docs=true ;;
	--in)
		if (($# < 2)); then
			echo "checks.sh: --in needs a directory" >&2
			exit 2
		fi
		tree="$2"
		shift
		;;
	*)
		echo "checks.sh: unknown argument '$1' (only --merge, --docs and --in DIR)" >&2
		exit 2
		;;
	esac
	shift
done
cd "$tree"
# Under a git hook, git sets GIT_DIR (and GIT_INDEX_FILE in a linked worktree). A test that runs git in a temp folder
# would inherit them and change this repository instead. From the tree, git finds the repository without them.
# shellcheck disable=SC2046 # one variable name per word, on purpose
unset $(git rev-parse --local-env-vars)

missing=()
for tool in git pnpm dotnet yamllint actionlint zizmor shellcheck shfmt; do
	command -v "$tool" >/dev/null 2>&1 || missing+=("$tool")
done
if ((${#missing[@]} > 0)); then
	echo "checks.sh: missing tools: ${missing[*]}" >&2
	exit 1
fi

# TestResults/ is gitignored and holds only this run's output.
results="$PWD/TestResults"
steps_file="$results/steps.tsv"
rm -rf "$results"
mkdir -p "$results"

# Microseconds since the epoch, from bash's own clock; EPOCHREALTIME's separator follows the locale.
now_us() {
	local now="${EPOCHREALTIME/[.,]/}"
	printf '%s' "$((10#$now))"
}

# The step running now. A step passes when the next one starts or the script exits 0, and fails when the script exits
# with an error while it runs (set -e).
current=""
started=0
in_group=false

end_step() {
	[[ -n "$current" ]] || return 0
	printf '%s\t%s\t%s\n' "$1" "$((($(now_us) - started) / 1000))" "$current" >>"$steps_file"
	current=""
	if [[ "$in_group" == true ]]; then
		echo "::endgroup::"
		in_group=false
	fi
}

# Under GitHub Actions each step is a group, so the run's log folds into one line per step.
step() {
	end_step passed
	current="$*"
	started="$(now_us)"
	if [[ -n "${GITHUB_ACTIONS:-}" ]]; then
		echo "::group::$*"
		in_group=true
	else
		printf '\n==> %s\n' "$*"
	fi
}

skip() {
	end_step passed
	printf 'skipped\t\t%s\n' "$*" >>"$steps_file"
	printf '\n--> skipped: %s\n' "$*"
}

# Writes the summary whatever happened, and never changes the checks' exit code.
finish() {
	local code=$?
	set +e
	if ((code == 0)); then
		end_step passed
	elif [[ -n "$current" ]]; then
		local failed="$current"
		end_step failed
		printf 'notrun\t\tThe checks after %s\n' "$failed" >>"$steps_file"
	fi
	local output
	if output="$(dotnet run "$summary_app" -- "$results" 2>&1)"; then
		printf '\nSummary: %s\n' "$results/summary.md"
	else
		printf '%s\n' "$output" >&2
		echo "checks.sh: warning: couldn't write the summary; the checks' result stands" >&2
	fi
	exit "$code"
}
trap finish EXIT

# Tracked and new (not ignored) files, so a check run before a commit sees new files too.
list_files() { git ls-files --cached --others --exclude-standard -- "$@" 2>/dev/null; }

step "pnpm install"
pnpm install --frozen-lockfile

# Lint the repository's own files only: a glob would also reach gitignored output, such as the
# coverage report's Markdown in TestResults/.
mapfile -t markdown_files < <(list_files '*.md')
step "Markdown"
pnpm exec markdownlint-cli2 "${markdown_files[@]}"

mapfile -t html_files < <(list_files '*.html')
if ((${#html_files[@]} > 0)); then
	step "HTML"
	pnpm exec html-validate "${html_files[@]}"
else
	skip "HTML (none)"
fi

mapfile -t yaml_files < <(list_files '*.yml' '*.yaml')
step "YAML"
yamllint -c .yamllint.yml --strict "${yaml_files[@]}"

mapfile -t workflows < <(list_files '.github/workflows/*.yml' '.github/workflows/*.yaml')
if ((${#workflows[@]} > 0)); then
	step "Workflows"
	actionlint "${workflows[@]}"
	zizmor --offline --min-severity medium .github/
else
	skip "workflows (none in .github/workflows/)"
fi

# Shell scripts: *.sh files and the git hooks, which have no extension.
mapfile -t shell_files < <(list_files '*.sh' '.github/hooks/*')
if ((${#shell_files[@]} > 0)); then
	step "Shell"
	shellcheck "${shell_files[@]}"
	shfmt -d "${shell_files[@]}"
else
	skip "shell scripts (none)"
fi

if [[ "$docs" == true ]]; then
	skip ".NET restore, build, format and tests (--docs)"
	printf '\nAll checks passed.\n'
	exit 0
fi

if [[ ! -f "$SOLUTION" ]]; then
	skip ".NET restore, build, format and tests ($SOLUTION doesn't exist yet)"
	printf '\nAll checks passed.\n'
	exit 0
fi

# Building the AppHost needs the Aspire CLI: `aspire` on PATH, or `dnx` (in the .NET SDK's folder) so the build can
# run `dnx aspire.cli`. Without either it fails with ASPIRE009, so put the SDK's folder on PATH when dnx isn't there.
if ! command -v aspire >/dev/null 2>&1 && ! command -v dnx >/dev/null 2>&1; then
	PATH="$PATH:$(dirname "$(readlink -f "$(command -v dotnet)")")"
	export PATH
fi

# The E2E tests drive a browser in Playwright's Docker image, so every machine renders the same pixels.
if [[ "$merge" == true ]]; then
	step "Docker"
	if ! docker info >/dev/null 2>&1; then
		echo "checks.sh: --merge needs a running Docker for the E2E tests' browser" >&2
		exit 1
	fi
fi

step "dotnet restore"
dotnet restore "$SOLUTION" --locked-mode
dotnet tool restore

step "dotnet build"
dotnet build "$SOLUTION" -c Release --no-restore -warnaserror -p:UseSharedCompilation=false

# The Workshop's scripts are file-based apps outside the solution, so they're built on their own.
for script in factory/bin/*.cs; do
	[[ -f "$script" ]] || continue
	step "dotnet build $script"
	# Directory.Build.props already treats warnings as errors; file-based builds refuse -warnaserror.
	dotnet build "$script" -c Release
done

step "dotnet format"
dotnet format "$SOLUTION" --verify-no-changes --no-restore

is_slow() {
	local name="$1" slow
	for slow in "${SLOW_TESTS[@]}"; do
		[[ "$name" == "$slow" ]] && return 0
	done
	return 1
}

# One project at a time: `dotnet test --solution` can report zero tests while the project runs pass.
# Each project writes its own Cobertura file, named after it, so no run overwrites another's; the
# merged report below reads them all. Each also writes a TRX report, <Project>.trx, for the summary.
ran=0
for project in tests/*/*.csproj factory/tests/*/*.csproj; do
	[[ -f "$project" ]] || continue
	name="$(basename "$project" .csproj)"
	if is_slow "$name" && [[ "$merge" != true ]]; then
		skip "$name (slow tier, runs with --merge)"
		continue
	fi
	step "dotnet test $name"
	dotnet test --project "$project" -c Release --no-build --results-directory "$results" \
		--coverage --coverage-output-format cobertura --coverage-output "$name.cobertura.xml" \
		--report-xunit-trx --report-xunit-trx-filename "$name.trx"
	ran=$((ran + 1))
done
if ((ran == 0)); then
	skip "tests (no test projects under tests/ or factory/tests/)"
else
	step "Coverage (merged)"
	# Only hand-written code counts: test assemblies, the AppHost (orchestration, no logic) and generated code under
	# obj/ (such as the JSON source generator's) are left out.
	dotnet tool run reportgenerator -- \
		"-reports:$results/*.cobertura.xml" \
		"-targetdir:$results/coverage" \
		"-reporttypes:Cobertura;TextSummary;MarkdownSummaryGithub" \
		"-assemblyfilters:-*.Tests*;-AppHost" \
		"-filefilters:-**/obj/**" \
		-verbosity:Warning
	sed -n '1,/^$/p' "$results/coverage/Summary.txt"
fi

printf '\nAll checks passed.\n'
