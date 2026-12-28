#!/usr/bin/env bash
# The repository's checks: everything CI would reject, run locally first.
#
#   factory/checks.sh          fast tier: lint, restore, build, format, fast test projects
#   factory/checks.sh --merge  adds the slow tier: the test projects that start the AppHost or drive a browser, each
#                              run stopped after checks.slowTestTimeoutSeconds (1800 by default)
#   factory/checks.sh --docs   the lints only, for a pull request that changes only release documents
#   factory/checks.sh --in DIR checks the tree at DIR (a job's worktree) with this copy of the checks
#   factory/checks.sh --list   restores, then prints the solution, the slow tier's time limit and each test
#                              project's tier and needs, and runs nothing else; a failed restore or a project MSBuild
#                              can't read fails it
#
# Nothing here names the repository's projects: they come from its one .slnx at the root, each time it runs, so a
# project added to the solution is checked without editing this file. A test project is one MSBuild calls one,
# whatever its name or folder: IsTestProject or IsTestingPlatformApplication is true. The test packages set one once
# restored (Microsoft.NET.Test.Sdk sets IsTestProject; xunit.v3 on Microsoft.Testing.Platform sets
# IsTestingPlatformApplication), and a project can set either itself. Its package references decide the rest:
#
#   Aspire.Hosting.Testing         slow tier, needs Docker (it starts the AppHost)
#   Microsoft.Playwright           slow tier; needs Docker when its code names Playwright's image
#                                  (mcr.microsoft.com/playwright), and Playwright's Chromium otherwise
#   Testcontainers.*               needs Docker, in whichever tier it is, besides what the others need
#
# The lints run where the repository has them: Markdown and HTML when package.json lists markdownlint-cli2 and
# html-validate, YAML when there's a .yamllint.yml, workflows when .github/workflows/ has any, and shell scripts when
# git tracks any. Each file goes to its linter as ./<path>, whatever its name holds, but to two of them. actionlint's
# settings by path don't match that form, so it gets -- and then the bare paths. markdownlint-cli2 reads ./<path> as a
# pattern, and a backslash in it as a slash, so it could pass over the file or lint another. So a Markdown path that
# holds a backslash or one of * ? [ ] { } ( ) | ! ", in a folder's name too, or that isn't UTF-8, goes to it as
# :./<path>, its form for a literal path, and every other one as ./<path>. For a name in the literal form a bare folder
# name in the linter's ignores and its gitignore setting don't count, while a pattern such as docs/** does. In either
# form the linter passes over a path that holds a line break without a word, so the Markdown step fails on one, naming
# it: LF, a carriage return, U+2028 and U+2029 count as a line break. It reads each sequence in a path that isn't UTF-8
# as U+FFFD, so the step fails, naming the file, on one that has anything at the path read that way: the linter would
# lint that one instead. A listed Markdown file that's gone from disk, and a link that leads to nothing or to a folder,
# is left out before that. When git can't list one kind's files, the run fails there, naming the kind, whether or not
# the repository has its linter.
#
# The tree's git config can name programs, and any command run there can write it. So each git command here turns the
# file monitor and the fetch of missing objects off, and none runs a program that config names. For a promisor remote's
# program that takes a git that knows GIT_NO_LAZY_FETCH: an older one ignores it, and can still run that program.
#
# The last step fails a C# or Razor line the branch adds (origin/main...HEAD) over gate.maxLineWidth, outside the files
# factory/workshop.json's owned lists, as the Gate's Gate.LongLine does, through this copy's factory/bin/gate.cs run
# from this copy's repository: under --in DIR the width and the owned list are this copy's, never DIR's. It's skipped
# where origin/main doesn't resolve, as in CI's shallow checkout, where the branch shares no commit with it, as in that
# checkout after a build fetched origin, and under --docs.
#
# Each `dotnet build` and each `dotnet test`, a rerun of failed tests too, runs in its own session, and so in its own
# process group, which is stopped whole when the checks are interrupted. That session has no terminal, as on CI: what
# the run prints still reaches the caller's, but a program in it that opens /dev/tty, such as a password prompt, gets an
# error and never waits. That takes setsid, from util-linux or busybox, which macOS doesn't come with. Without it the
# checks stop before the build, naming it, when they have tests to start. With none to start they go on, and an
# interrupted run then stops only a build's own process, not what that started. Only a slow-tier run has a time limit:
# checks.slowTestTimeoutSeconds in this copy's factory/config.json, never DIR's, so a job can't change the number, and
# 1800 seconds without one. Past it the whole group is stopped, KILL following TERM, and the step fails naming the
# project, without a rerun, whatever the run's exit code. The fast tier has no limit, and a project's own references
# decide its tier, so the limit guards against a hang, not against a job that moves its tests out of the slow tier.
#
# Every `dotnet test` of one run, a rerun too, gets the same new folder as its TMPDIR: workshop-run.<random>, directly
# in ${TMPDIR:-/tmp}, which goes with all it holds however the run ends, after a test run that's still going is stopped.
# A relative TMPDIR counts from the tree. Each run but --list also starts by sweeping old test leftovers out of
# ${TMPDIR:-/tmp}: the coverage files (CodeCoverage.*) and folders (workshop-tests-<32 hex digits>, workshop-run.*)
# directly in it that are the current user's and haven't changed for 2 hours, and no link. From the person's cache
# folder it sweeps only such workshop-run.* folders, and nothing when it can't write there. Trouble with removing either
# is a warning and never changes the checks' result.
#
# Each dotnet build leaves an empty folder in its temporary folder, so a run's builds share one folder of the run's own,
# which goes with all it holds after the last build, or as the run ends if that comes first. It's another new
# workshop-run.<random> directly in ${TMPDIR:-/tmp}, made right before the first build, and no other command gets it as
# its TMPDIR. A run that ends during a build stops the build's group first, since what goes on would make the folder
# again.
#
# It never rewrites files: no --fix and no snapshot accept. Steps for things the repository doesn't have yet are
# skipped and say so.
#
# A run that passes writes TestResults/checks-passed: "full" or "docs", and the commit it started on, timed at the
# run's start, TestResults/checks-ignored, the git-ignored files the run wrote, and TestResults/checks-files, the files
# there as it passed, each with its modification time and size. The Stop hook (.claude/hooks/on-stop.py) reads them to
# let Claude stop. A new run removes the first two at its start and keeps the last pass's checks-files until it passes
# itself, so a run that fails or is killed never hides a deleted file.
#
# The Stop hook judges a change by files, never by a folder's time. A file changed when it was modified after the
# passing run's start, when the list that run wrote, TestResults/checks-files, names it and it's gone or its
# modification time or size isn't the one listed, or when the list doesn't name it and it was made, moved or renamed
# after that start. With no pass, the session's start takes the run's place. A sandbox's placeholder, which is an empty
# file no one may write or a link to /dev/null, is never on the list and is no change. With no list, one over 16 MiB or
# one that isn't a plain file in a real TestResults/ folder, a deleted file isn't seen; the pre-push hook and CI still
# run the checks. With a list, a file it doesn't name is new whatever its times, which shows a file in a folder that was
# moved in whole. With no list, a file made before that start in a folder moved in after it isn't seen either.
#
# Each step's outcome and time go to steps.tsv, and each test project writes a TRX report. As it exits, it runs
# factory/bin/summary.cs, which turns them into summary.md; CI shows that on the run's page. A command a job left
# running can plant links in TestResults/, so the run and its programs write these in a new folder of the run's own. The
# run's own results folder is made in the person's cache folder, where sandboxed commands can't write, and in the
# temporary folder only when that can't be written. The person's cache folder is .cache in HOME. The script brings the
# results into TestResults/ before a pass is recorded and as it exits, under --docs and with no .slnx too: it copies
# them into a new folder there, and each one then replaces what stands at its name whole. Each folder of that copy, a
# nested one too, is checked once it's entered, and each file in it, and .started, is made only where nothing stands at
# its name, so nothing planted there is opened or written through. See factory/docs/workshop.md, "Checks".
set -euo pipefail
# A caller can hand its job control on (bash -m, or an exported SHELLOPTS). With it, every background job leads a group
# of its own, setsid then forks and exits 0 at once, and a failed build or test run would count as passed.
set +m
# A caller's exported BASHOPTS can turn this on, and then a pattern such as *.md would take BIG.MD too.
shopt -u nocasematch
# Nor does a caller's noglob or GLOBIGNORE keep the script's own patterns from matching files.
set +f
unset GLOBIGNORE
# Nor does a caller's noclobber keep a ">" here from replacing a file an earlier step wrote.
set +o noclobber

tree="$(dirname "${BASH_SOURCE[0]}")/.."
# This copy's summary.cs, like this copy's checks: --in DIR doesn't run DIR's own.
summary_app="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/bin/summary.cs"
# This copy's repository, whose gate.cs and factory/config.json judge the line width.
copy_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

merge=false
docs=false
list=false
while (($# > 0)); do
	case "$1" in
	--merge) merge=true ;;
	--docs) docs=true ;;
	--list) list=true ;;
	--in)
		if (($# < 2)); then
			echo "checks.sh: --in needs a directory" >&2
			exit 2
		fi
		tree="$2"
		shift
		;;
	*)
		echo "checks.sh: unknown argument '$1' (only --merge, --docs, --list and --in DIR)" >&2
		exit 2
		;;
	esac
	shift
done

# The slow tier's time limit, from this copy's config: a whole number of seconds above 0, since 0 can read as no limit.
slow_limit=1800
copy_config="$copy_root/factory/config.json"
if [[ -f "$copy_config" ]]; then
	if ! command -v jq >/dev/null 2>&1; then
		echo "checks.sh: missing tool: jq, which reads factory/config.json" >&2
		exit 1
	fi
	# A missing or null key takes the default; any other value, false and "" too, must pass the check. The = keeps ""
	# apart from a missing key.
	configured="$(jq -r '.checks.slowTestTimeoutSeconds | if . == null then empty else "=" + tostring end' "$copy_config")"
	if [[ -n "$configured" ]]; then
		configured="${configured#=}"
		if [[ ! "$configured" =~ ^[1-9][0-9]*$ ]]; then
			echo "checks.sh: checks.slowTestTimeoutSeconds in factory/config.json must be a whole number of seconds" \
				"above 0, not '$configured'" >&2
			exit 1
		fi
		slow_limit="$configured"
	fi
fi

cd "$tree"

# git in the tree, which runs no program the tree's git config names: neither core.fsmonitor's nor a promisor remote's,
# which would fetch an object the repository lacks. Both are set for the one command, so the build and the tests keep
# the caller's environment. The fetch goes off by a variable, since a git too old to know it only ignores it: every
# listing still works there, but a promisor remote's program can run, so that part needs a git that knows
# GIT_NO_LAZY_FETCH.
tree_git() { GIT_NO_LAZY_FETCH=1 git -c core.fsmonitor=false "$@"; }

# Under a git hook, git sets GIT_DIR (and GIT_INDEX_FILE in a linked worktree). A test that runs git in a temp folder
# would inherit them and change this repository instead. From the tree, git finds the repository without them.
# shellcheck disable=SC2046 # one variable name per word, on purpose
unset $(tree_git rev-parse --local-env-vars)

# The solution: the one .slnx at the tree's root. None means there's no .NET code yet; several is a mistake.
shopt -s nullglob
solutions=(*.slnx)
shopt -u nullglob
if ((${#solutions[@]} > 1)); then
	echo "checks.sh: more than one .slnx at the root (${solutions[*]}); keep one" >&2
	exit 1
fi
solution="${solutions[0]:-}"

# Whether a project's file references a package whose name starts with $2.
references() { grep -q "Include=\"$2" "$1"; }

# Whether MSBuild says a project is a test project: 0 when it is, 1 when it isn't, 2 when MSBuild can't read it. A test
# package's props set the properties only after a restore.
is_test_project() {
	local answer
	# Only stdout is the JSON: MSBuild's warnings and errors go to the terminal as they are.
	answer="$(dotnet msbuild "$1" -getProperty:IsTestProject -getProperty:IsTestingPlatformApplication)" || return 2
	jq -e '.Properties | [.IsTestProject, .IsTestingPlatformApplication] | map(ascii_downcase) | index("true")' \
		<<<"$answer" >/dev/null 2>&1 && return 0
	jq -e '.Properties' <<<"$answer" >/dev/null 2>&1 && return 1
	printf "MSBuild's answer for %s isn't JSON: %s\n" "$1" "$answer" >&2
	return 2
}

# One line per test project in the solution: tier, needs (chromium, docker, both as chromium,docker, or -) and path,
# tab-separated.
# A project MSBuild can't read fails the plan, naming it, so no test project is dropped without a word.
plan_tests() {
	local project tier needs folder status projects
	if ! command -v jq >/dev/null 2>&1; then
		echo "checks.sh: missing tool: jq, which reads MSBuild's answer about each project" >&2
		return 1
	fi
	# Read first, so a listing that fails fails the plan instead of leaving it empty.
	projects="$(dotnet sln "$solution" list)" || {
		echo "checks.sh: dotnet sln couldn't list $solution's projects" >&2
		return 1
	}
	while IFS= read -r project; do
		project="${project//\\//}"
		[[ -f "$project" ]] || continue
		status=0
		is_test_project "$project" || status=$?
		if ((status == 2)); then
			echo "checks.sh: MSBuild couldn't say whether $project is a test project" >&2
			return 1
		fi
		((status == 0)) || continue
		folder="$(dirname "$project")"
		tier=fast
		needs=-
		if references "$project" Aspire.Hosting.Testing; then
			tier=slow
			needs=docker
		elif references "$project" Microsoft.Playwright; then
			tier=slow
			if grep -rqs --include='*.cs' 'mcr.microsoft.com/playwright' "$folder"; then
				needs=docker
			else
				needs=chromium
			fi
		fi
		if references "$project" Testcontainers && [[ "$needs" != docker ]]; then
			needs="${needs/#-/}"
			needs="${needs:+$needs,}docker"
		fi
		printf '%s\t%s\t%s\n' "$tier" "$needs" "$project"
	done < <(tail -n +3 <<<"$projects")
}

# Locked restore needs every project's packages.lock.json; a repository that doesn't keep them restores as it is.
restore() {
	if [[ "$(restore_mode)" == locked ]]; then
		dotnet restore "$solution" --locked-mode
	else
		dotnet restore "$solution"
	fi
}

restore_mode() {
	local project
	while IFS= read -r project; do
		project="${project//\\//}"
		[[ -f "$(dirname "$project")/packages.lock.json" ]] || {
			echo plain
			return
		}
	done < <(dotnet sln "$solution" list | tail -n +3)
	echo locked
}

if [[ "$list" == true ]]; then
	if [[ -z "$solution" ]]; then
		echo "solution	-"
		exit 0
	fi
	printf 'solution\t%s\n' "$solution"
	printf 'restore\t%s\n' "$(restore_mode)"
	printf 'slowTestTimeout\t%s\n' "$slow_limit"
	# The test packages' props come with the restore, so the list is the one a run plans after its own, and a list
	# without them would leave their projects out: a failed restore fails it.
	if ! restore >&2; then
		echo "checks.sh: the restore failed, so the test projects can't be listed" >&2
		exit 1
	fi
	plan_tests
	exit 0
fi

# A tool is needed only by a step that runs.
need() {
	local tool
	for tool in "$@"; do
		if ! command -v "$tool" >/dev/null 2>&1; then
			echo "checks.sh: missing tool: $tool" >&2
			exit 1
		fi
	done
}
need git

# TestResults/ is gitignored and holds only this run's output, and the last pass's list of files until this run passes.
results="$PWD/TestResults"
passed_files="$results/checks-files"
# Goes into TestResults/, and stops its caller unless it's then in the folder this run made. A process an earlier step
# left running can put a link in the folder's place at any moment, and what follows deletes and writes there by name.
# exec runs the pwd program, which asks the system where it is: bash's own resolves the path again, which may lead
# elsewhere by then.
tree_path="$(exec pwd -P)"
enter_results() {
	{
		cd "$results" 2>/dev/null &&
			[[ "$(exec pwd -P)" == "$tree_path/TestResults" && . -ef "/dev/fd/$results_fd" ]]
	} || {
		echo "checks.sh: $results isn't the folder this run made, so nothing is written there" >&2
		exit 1
	}
}
# Copies the file $1 to a new file named $2 in the folder the caller stands in. dd makes it with one call that fails
# when anything stands at that name, a link to a pipe or a device too, where noclobber would open what that leads to.
# Any other argument goes to dd as it is. Not every dd names the file in its error, so this does.
new_file() {
	dd if="$1" of="./$2" bs=1M conv=excl status=none "${@:3}" || {
		echo "checks.sh: couldn't write $2 as a new file" >&2
		return 1
	}
}
# A link in the folder's place goes by itself, with nothing behind it touched.
[[ -d "$results" && ! -L "$results" ]] || rm -rf "$results"
mkdir -p "$results"
# Held open for the whole run, so another folder at the same path is told apart, whatever number it gets.
exec {results_fd}<"$results/."
(
	enter_results
	find . -mindepth 1 -maxdepth 1 ! -name checks-files -exec rm -rf -- {} +
	# The run's start, which a pass records as its time: a change made while the checks ran isn't covered by them.
	new_file /dev/null .started
)
started_commit="$(tree_git rev-parse -q --verify 'HEAD^{commit}' 2>/dev/null || true)"

# The names of the folders the Stop hook skips (SKIPPED and SKIPPED_PATHS in .claude/hooks/on-stop.py), as find's tests.
hook_skips=(\( -name .git -o -name bin -o -name obj -o -name node_modules -o -name TestResults
	-o -name .worktrees -o -name .vs -o -name .idea -o -name .pnpm-store -o -name __pycache__ -o -name coverage
	-o -path ./.claude/worktrees -o -path ./factory/jobs \))

# The git-ignored files and folders the run wrote, such as a build's generated CSS, NUL-separated and relative to the
# tree, a folder ending in /. The Stop hook leaves the files out of what changed after the pass; it judges no folder, so
# a folder's entry has no effect. It prunes what the hook skips anyway, so build output doesn't swell the list. Git
# judges what's ignored here, since the hook runs no programs. An incomplete list only means the hook asks for the checks
# again.
list_ignored() {
	find . -mindepth 1 "${hook_skips[@]}" -prune -o -newer "$results/.started" \
		\( -type d -printf '%P/\0' -o -printf '%P\0' \) |
		tree_git check-ignore -z --stdin | sort -z || true
}

# Every regular file and link in the tree, git-ignored ones too: its own modification time, its size and its path
# relative to the tree, with a space between them and a NUL at the end. It leaves out the folders the hook skips, and a
# sandbox's placeholders, as is_placeholder in the hook tells them. A folder no one may read is left out with a word from
# find, and fails nothing.
list_files_there() {
	find . -mindepth 1 -type d "${hook_skips[@]}" -prune -o \( -type f -empty ! -perm /222 \) -o \
		\( -type l -lname /dev/null \) -o \( -type f -o -type l \) -printf '%T@ %s %P\0' || true
}

# The last pass's entries, as they are, whose paths aren't documents, as is_doc in the hook tells them. Only a plain
# file is read, so nothing is read through a link and nothing waits on a pipe.
list_earlier_code() {
	local entry path LC_ALL=C
	[[ -f "$passed_files" && ! -L "$passed_files" ]] || return 0
	while IFS= read -r -d '' entry; do
		[[ "$entry" == *" "*" "?* ]] || continue
		path="${entry#* }"
		path="${path#* }"
		[[ "$path" == *.md && ("$path" != */* || "$path" == docs/*) ]] || printf '%s\0' "$entry"
	done <"$passed_files"
}

# Writes all it reads to a new file of the given name in TestResults/, made only where nothing stands at its name. A
# pass's three records share a suffix, which the first of them shows, so a name planted at another ends the run.
write_new() (
	enter_results
	new_file /dev/stdin "$1"
)

# A pass: the record the Stop hook reads, with the commit and the time the run started on, the list of the git-ignored
# files the run wrote, and the list of the files there. Each is written under a new name and then renamed into its
# place, which replaces a link there instead of following it. The list of the files there goes last, in one step, so a
# run killed here leaves the last pass's. The documents' checks judged no code, so their list keeps an earlier pass's
# entries of the code files: one that's gone or was overwritten still asks for every check. They come first, since sort
# keeps the first of the entries with one path.
record_pass() {
	local name new="new-$BASHPID-$RANDOM$RANDOM$RANDOM"
	{
		[[ "$1" != docs ]] || list_earlier_code
		list_files_there
	} | LC_ALL=C sort -zsu -t ' ' -k 3 | write_new "checks-files.$new"
	list_ignored | write_new "checks-ignored.$new"
	printf '%s %s\n' "$1" "$started_commit" | write_new "checks-passed.$new"
	(
		enter_results
		touch -h -r .started "checks-passed.$new"
		for name in checks-ignored checks-passed checks-files; do
			# A rename replaces anything but a folder.
			[[ ! -d "$name" || -L "$name" ]] || rm -rf "$name"
			mv -fT "$name.$new" "$name"
		done
	)
	passed=true
}

# Makes the folder $1 where the caller stands, which fails when anything has that name, goes into it, and stops its
# caller unless it's then in that folder: $2 is its physical path. The mark after the path keeps a line break at its
# end, which $(...) would drop.
enter_new_folder() {
	mkdir -- "./$1" && cd "./$1" || exit
	if [[ "$( (exec pwd -P) && printf .)" != "$2"$'\n.' ]]; then
		echo "checks.sh: $2 isn't the folder this run made, so nothing is written there" >&2
		exit 1
	fi
}

# What a folder is, whatever its name leads to later: its kind, its device and its inode number, read in one call. For a
# link they're its own, not those of what it leads to.
folder_id() { LC_ALL=C stat -c '%F %d %i' -- "$1"; }

# Copies the file or named pipe $2 in the folder $1 to the folder the caller stands in, for a name that dd and mkfifo may
# not take: uutils' ones, which Ubuntu has, take only UTF-8. tar opens a file without following a link or waiting on a
# pipe, and makes each entry only where nothing stands at its name. A link swapped in arrives as one, so the caller has
# to look at what was made. --no-unquote keeps tar from reading an escape in the name, such as \057, a slash, and so from
# looking up another path. A caller's TAR_OPTIONS never counts.
copy_odd_name() (
	unset TAR_OPTIONS
	tar -C "$1" -cf - --no-unquote --no-recursion -- "./$2" |
		tar -xmf - --keep-old-files --no-same-owner --no-same-permissions
)

# Copies what the folder $1 holds into the folder the caller stands in, and stops the caller at the first entry it can't
# copy. $2 is the folder's path as a message names it, $3 its folder_id from when the run made it or the copy looked at
# it, and $4 the physical path of the folder the caller stands in.
#
# Without the person's cache folder the results are in the temporary folder, where a job's process can swap one at any
# moment. So the folder is held open and has to be the one $3 says, and everything in it is reached through that, never
# by its path again. A file is opened in a way that refuses a link and doesn't wait on a named pipe. One that no one
# writes to then reads as an empty file, so the file is looked at once more after it.
#
# Each entry is made only where nothing stands at its name, so nothing planted there is opened, entered or replaced. A
# link is copied as a link, and a named pipe is made anew and never opened. A socket or a device, which leads nowhere
# once its test ended, is left out with a warning.
copy_entries() {
	local entry name odd target id source_fd
	if ! exec {source_fd}<"$1/." || [[ "$3" != "directory "* || "$(folder_id "/dev/fd/$source_fd/.")" != "$3" ]]; then
		echo "checks.sh: $2 isn't the folder this run wrote its results in, so nothing is read there" >&2
		exit 1
	fi
	for entry in "/dev/fd/$source_fd"/*; do
		name="${entry##*/}"
		odd=false
		[[ "$name" != *[!\ -~]* ]] || odd=true
		if [[ -L "$entry" ]]; then
			target="$(readlink -n -- "$entry" && printf .)" || exit
			ln -sT -- "${target%.}" "./$name" || {
				echo "checks.sh: $2/$name couldn't be copied" >&2
				exit 1
			}
		elif [[ -d "$entry" ]]; then
			if [[ ! -r "$entry" || ! -x "$entry" ]]; then
				echo "checks.sh: $2/$name can't be read, so it can't be copied" >&2
				exit 1
			fi
			id="$(folder_id "$entry")" || exit
			(enter_new_folder "$name" "$4/$name" && copy_entries "$entry" "$2/$name" "$id" "$4/$name") || exit
		elif [[ -f "$entry" ]]; then
			if [[ "$odd" == true ]]; then
				copy_odd_name "/dev/fd/$source_fd/." "$name"
			else
				new_file "$entry" "$name" iflag=nofollow,nonblock
			fi || {
				echo "checks.sh: $2/$name couldn't be copied" >&2
				exit 1
			}
			if [[ -L "$entry" || ! -f "$entry" || -L "./$name" || ! -f "./$name" ]]; then
				echo "checks.sh: $2/$name isn't a plain file any more, so it can't be copied" >&2
				exit 1
			fi
		elif [[ -p "$entry" ]]; then
			if [[ "$odd" == true ]]; then
				copy_odd_name "/dev/fd/$source_fd/." "$name"
			else
				mkfifo -- "./$name"
			fi || {
				echo "checks.sh: $2/$name couldn't be copied" >&2
				exit 1
			}
		else
			echo "checks.sh: warning: $2/$name is no file, folder, link or named pipe, so it's left out" >&2
		fi
	done
}

# Brings the run's own results into TestResults/. The two can be on different file systems, so they're copied into a new
# folder there under a name no one can guess, and each top-level entry is renamed into place from it, replacing what
# stands at its name whole: a link goes by itself, with nothing behind it touched. No folder in TestResults/ is gone
# into by its name alone, since a link can take its place at any moment: the new one, and each folder below it, is
# checked once it's entered. The new one is held open, and its entries are reached through that. finish calls this where
# set -e is off, so each step that can fail ends it by itself. A new folder left by a failure here goes as the next run
# starts.
bring_results() (
	new="new-$BASHPID-$RANDOM$RANDOM$RANDOM"
	# In the C locale a name that isn't valid text is only its bytes.
	LC_ALL=C
	shopt -s dotglob nullglob
	shopt -u failglob
	enter_results
	enter_new_folder "$new" "$tree_path/TestResults/$new"
	exec {new_fd}<. || exit
	copy_entries "$own_results" "$own_results" "$own_results_id" "$tree_path/TestResults/$new"
	enter_results
	for entry in "/dev/fd/$new_fd"/*; do
		name="${entry##*/}"
		# A rename replaces a file or a link with a file, and nothing with a folder.
		if [[ -d "$entry" || -d "$name" ]]; then
			rm -rf -- "./$name" || exit
		fi
		mv -fT -- "$entry" "./$name" || exit
	done
	rm -rf -- "$new"
)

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
	printf '%s\t%s\t%s\n' "$1" "$((($(now_us) - started) / 1000))" "$current" >>"$own_results/steps.tsv"
	current=""
	if [[ "$in_group" == true ]]; then
		echo "::endgroup::"
		in_group=false
	fi
}

# Under GitHub Actions each step is a group, so the run's log folds into one line per step.
step() {
	end_step passed
	# Another run's sweep takes a folder that hasn't changed for hours for a leftover.
	touch "$own_folder"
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
	printf 'skipped\t\t%s\n' "$*" >>"$own_results/steps.tsv"
	printf '\n--> skipped: %s\n' "$*"
}

# Where the builds' and the test runs' own temporary folders go and old leftovers are swept from.
temporary="${TMPDIR:-/tmp}"
# finish removes the three folders and stops the two processes these name, asks whether the run passed and compares the
# results folder with own_results_id, so they're set here, before it can run: a caller's variables of the same names
# never count. test_group is the process ID of the build or the test run that's going, which names its group too.
own_folder=""
own_results_id=""
passed=false
run_folder=""
build_folder=""
test_group=""
limited_watchdog=""

# The person's cache folder, as GateFolder.Cache() has it: none without a HOME that is a full path.
cache=""
[[ "${HOME:-}" != /* ]] || cache="$HOME/.cache"

# Makes a new folder in the temporary folder and prints its full path, so it's found from inside another folder too: a
# relative TMPDIR counts from the tree.
make_folder() {
	local folder
	folder="$(mktemp -d "$temporary/workshop-run.XXXXXX")" || return
	[[ "$folder" == /* ]] || folder="$tree_path/$folder"
	printf '%s\n' "$folder"
}

# The same in the person's cache folder, which sandboxed commands can't write, or in the temporary folder when none can
# be made there. mkdir fails on a name that's taken, by a link too.
make_own_folder() {
	local folder="$cache/workshop-run.$BASHPID$RANDOM$RANDOM$RANDOM"
	if [[ -n "$cache" ]] && mkdir -p "$cache" 2>/dev/null && mkdir -m 700 "$folder" 2>/dev/null; then
		printf '%s\n' "$folder"
	else
		make_folder
	fi
}

# Stops the process group of a build or a test run: TERM, then KILL once 10 seconds pass with any of it left. One that
# has only just started may not have its group yet, and a build started without setsid never has one, so then its one
# process gets the signal.
stop_group() {
	local tries
	signal_group TERM "$1" || return 0
	for ((tries = 0; tries < 100; tries++)); do
		signal_group 0 "$1" || return 0
		sleep 0.1
	done
	signal_group KILL "$1" || true
}

signal_group() { kill -s "$1" -- "-$2" 2>/dev/null || kill -s "$1" -- "$2" 2>/dev/null; }

# Removes the builds' temporary folder, when there is one. Its name is cleared only after that, so finish
# still removes it when the run is interrupted here, and one that can't be removed gets no second warning.
remove_build_folder() {
	[[ -n "$build_folder" ]] || return 0
	rm -rf -- "$build_folder" 2>/dev/null ||
		echo "checks.sh: warning: couldn't remove $build_folder, the builds' temporary folder; the checks'" \
			"result stands" >&2
	build_folder=""
}

# Writes the summary, brings the results into TestResults/ and removes the temporary folders whatever happened, and never
# changes the checks' exit code.
finish() {
	local code=$? output summarized=true
	set +e
	# A build and a test run, fast or slow, are each in a process group of their own, which an interrupt to the checks
	# doesn't reach, and a slow run's watchdog would otherwise outlive the checks. So would a build without a group when
	# only the checks get the signal.
	if [[ -n "$limited_watchdog" ]]; then
		kill -TERM "$limited_watchdog" 2>/dev/null
	fi
	if [[ -n "$test_group" ]]; then
		stop_group "$test_group"
	fi
	# After the group, or a build without one, is stopped, so nothing in it makes its folder again.
	remove_build_folder
	if [[ -n "$run_folder" ]] && ! rm -rf -- "$run_folder" 2>/dev/null; then
		echo "checks.sh: warning: couldn't remove $run_folder, the test runs' temporary folder; the checks' result" \
			"stands" >&2
	fi
	[[ -n "$own_folder" ]] || exit "$code"
	# The code can be 0 on an interrupt, so it doesn't say by itself that the run passed.
	if ((code == 0)) && [[ "$passed" == true ]]; then
		end_step passed
	elif [[ -n "$current" ]]; then
		local failed="$current"
		end_step failed
		printf 'notrun\t\tThe checks after %s\n' "$failed" >>"$own_results/steps.tsv"
	fi
	if ! output="$(dotnet run --no-launch-profile "$summary_app" -- "$own_results" 2>&1)"; then
		summarized=false
		printf '%s\n' "$output" >&2
		echo "checks.sh: warning: couldn't write the summary; the checks' result stands" >&2
	fi
	if ! bring_results; then
		echo "checks.sh: warning: couldn't bring the results into $results; the checks' result stands" >&2
	elif [[ "$summarized" == true ]]; then
		printf '\nSummary: %s\n' "$results/summary.md"
	fi
	rm -rf -- "$own_folder" 2>/dev/null ||
		echo "checks.sh: warning: couldn't remove $own_folder, the run's own folder; the checks' result stands" >&2
	exit "$code"
}
trap finish EXIT

# Removes what earlier test runs left behind. -H follows the temporary folder itself when it's a link, and no link in
# it. In the C locale [0-9a-f] is only those characters. Leftovers can number hundreds of thousands, so find hands them
# to rm in batches, and it fails when one rm does. Another run may sweep at the same time: what it removed first is no
# failure.
sweep_leftovers() {
	local digits
	digits="$(printf '[0-9a-f]%.0s' {1..32})"
	LC_ALL=C find -H "$temporary" -ignore_readdir_race -mindepth 1 -maxdepth 1 -user "$EUID" -mmin +120 \
		\( -type f -name 'CodeCoverage.*' -o -type d \( -name "workshop-tests-$digits" -o -name 'workshop-run.*' \) \) \
		-exec rm -rf -- {} + 2>/dev/null ||
		echo "checks.sh: warning: couldn't remove every old test leftover in $temporary; the checks' result stands" >&2
}
sweep_leftovers

# Removes from the person's cache folder what killed runs left there: their own folders, and nothing else. A cache
# folder that is a link is entered, and no link in it is. A run that can't write there leaves it alone.
sweep_cache() (
	[[ -n "$cache" ]] && cd "$cache" 2>/dev/null && [[ -w . ]] || exit 0
	LC_ALL=C \
		find . -ignore_readdir_race -mindepth 1 -maxdepth 1 -type d -name 'workshop-run.*' -user "$EUID" -mmin +120 \
		-exec rm -rf -- {} + 2>/dev/null ||
		echo "checks.sh: warning: couldn't remove every old run's folder in $cache; the checks' result stands" >&2
)
sweep_cache

# What goes to TestResults/ is written in here first, and beside it what the script notes for itself.
own_folder="$(make_own_folder)"
own_results="$own_folder/results"
mkdir "$own_results"
# Taken here, not when the copy starts, so a folder or a link put in its place by then is told apart.
own_results_id="$(folder_id "$own_results")"

# Reads the files of one kind, $1, that the patterns after it match into the array files: tracked and new (not ignored)
# ones, so a check run before a commit sees new files too. NUL-separated, since git quotes an odd name otherwise and a
# name can hold a line break. The names go through a file, so git's exit code is seen: a listing that fails, even one cut
# off halfway, ends the run as a failed step of its own.
list_files() {
	local kind="$1" listed="$own_folder/listed"
	shift
	if ! tree_git ls-files -z --cached --others --exclude-standard -- "$@" >"$listed"; then
		step "Listing the $kind files"
		echo "checks.sh: git ls-files failed, so the $kind files can't be checked" >&2
		exit 1
	fi
	mapfile -d '' files <"$listed"
}

# Added C# and Razor lines over the width fail, as the Gate's Gate.LongLine does. It runs last, so a long line never
# hides a build or test failure.
line_width() {
	if ! tree_git rev-parse -q --verify 'origin/main^{commit}' >/dev/null; then
		skip "Line width (no origin/main to compare the branch with)"
		return 0
	fi
	# A shallow checkout can fetch origin/main later, as a build that runs git fetch does, and still share no commit with
	# it, so there's nothing to diff from.
	if ! tree_git merge-base origin/main HEAD >/dev/null 2>&1; then
		skip "Line width (the branch shares no history with origin/main, as in a shallow checkout)"
		return 0
	fi
	need dotnet
	step "Line width"
	local judged="$PWD"
	(cd "$copy_root" && dotnet run --no-launch-profile factory/bin/gate.cs -- --long-lines "$judged")
}

# The repository's Node tools, when it has any.
dev_dependency() { [[ -f package.json ]] && jq -e --arg name "$1" '.devDependencies[$name] // .dependencies[$name]' package.json >/dev/null; }

if [[ -f package.json ]]; then
	need pnpm jq
	step "pnpm install"
	pnpm install --frozen-lockfile
fi

# Leaves the paths with no file on disk out of files: git lists a deleted one until that is staged, and a link whatever
# it leads to.
keep_files_on_disk() {
	local file kept=()
	for file in "${files[@]}"; do
		[[ ! -f "./$file" ]] || kept+=("$file")
	done
	files=("${kept[@]}")
}

# markdownlint-cli2 passes over a path that holds a line break without a word, so a listed one fails the step, each
# named once: git lists an unmerged file once for each of its stages, one after the other. U+2028 and U+2029 are looked
# for by their bytes, which no other character's hold, so the caller's locale doesn't count. %q writes such a name as
# $'...', and in a UTF-8 locale it keeps the letters as they are.
refuse_line_breaks() {
	local file last="" found=false LC_ALL=C passed_over
	passed_over="checks.sh: markdownlint-cli2 passes over a file name with a line break, so rename this Markdown file"
	for file in "${files[@]}"; do
		case "$file" in
		*[$'\n\r']* | *$'\342\200\250'* | *$'\342\200\251'*) ;;
		*) continue ;;
		esac
		[[ "$file" != "$last" ]] || continue
		last="$file"
		found=true
		LC_ALL=C.UTF-8 printf '%s: %q\n' "$passed_over" "$file" >&2
	done
	[[ "$found" == false ]] || exit 1
}

# One UTF-8 character in bytes, so a pattern with it is right only in the C locale.
utf8_character=$'[^\x80-\xff]|[\xc2-\xdf][\x80-\xbf]|\xe0[\xa0-\xbf][\x80-\xbf]|[\xe1-\xec\xee\xef][\x80-\xbf]{2}|'
utf8_character+=$'\xed[\x80-\x9f][\x80-\xbf]|\xf0[\x90-\xbf][\x80-\xbf]{2}|[\xf1-\xf3][\x80-\xbf]{3}|'
utf8_character+=$'\xf4[\x80-\x8f][\x80-\xbf]{2}'

# Puts the path the linter reads for $1 into read_as: Node reads each sequence that isn't UTF-8 as one U+FFFD, and the
# start of a character that was cut off is one such sequence. The caller sets the C locale.
read_as_node_does() {
	local rest="$1" cut_off
	cut_off=$'^(\xe0[\xa0-\xbf]|[\xe1-\xec\xee\xef][\x80-\xbf]|\xed[\x80-\x9f]|\xf0[\x90-\xbf][\x80-\xbf]?'
	cut_off+=$'|[\xf1-\xf3][\x80-\xbf]{1,2}|\xf4[\x80-\x8f][\x80-\xbf]?)'
	read_as=""
	while [[ -n "$rest" ]]; do
		if [[ "$rest" =~ ^($utf8_character)+ ]]; then
			read_as+="${BASH_REMATCH[0]}"
			rest="${rest:${#BASH_REMATCH[0]}}"
			continue
		fi
		read_as+=$'\xef\xbf\xbd'
		if [[ "$rest" =~ $cut_off ]]; then
			rest="${rest:${#BASH_REMATCH[0]}}"
		else
			rest="${rest:1}"
		fi
	done
}

# markdownlint-cli2 can't open a path that isn't UTF-8, and says so, unless anything is at the path it reads in its
# place, a link to a device too: it lints that one instead without a word. So such a path fails the step, each named
# once, whether git lists the other one or not, and also one the linter's settings ignore. Any other path that isn't
# UTF-8 is left to the linter, whose settings can ignore it.
refuse_misread_names() {
	local file last="" found=false LC_ALL=C instead read_as
	instead="checks.sh: markdownlint-cli2 would lint another file in place of one whose name isn't UTF-8, "
	instead+="so rename this Markdown file"
	for file in "${files[@]}"; do
		[[ "$file" != "$last" ]] || continue
		last="$file"
		read_as_node_does "$file"
		[[ "$read_as" != "$file" && -e "./$read_as" ]] || continue
		found=true
		LC_ALL=C.UTF-8 printf '%s: %q\n' "$instead" "$file" >&2
	done
	[[ "$found" == false ]] || exit 1
}

# Puts what markdownlint-cli2 is handed for each of files into the array handed: :./<path>, its literal form, for a path
# it could read as a pattern or as another path, and for one that isn't UTF-8, and ./<path> for any other. In the C
# locale the pattern asks about bytes, so the caller's locale doesn't count.
name_for_markdownlint() {
	local file LC_ALL=C misread='*[]\\*?[{}()|!"]*'
	handed=()
	for file in "${files[@]}"; do
		# shellcheck disable=SC2053 # a pattern, on purpose
		if [[ "$file" == $misread || ! "$file" =~ ^($utf8_character)*$ ]]; then
			handed+=(":./$file")
		else
			handed+=("./$file")
		fi
	done
}

# Lint the repository's own files only: a glob would also reach gitignored output, such as the
# coverage report's Markdown in TestResults/.
list_files Markdown '*.md'
keep_files_on_disk
if dev_dependency markdownlint-cli2 && ((${#files[@]} > 0)); then
	step "Markdown"
	refuse_line_breaks
	refuse_misread_names
	name_for_markdownlint
	pnpm exec markdownlint-cli2 "${handed[@]}"
else
	skip "Markdown (no markdownlint-cli2 in package.json, or no Markdown)"
fi

list_files HTML '*.html'
if dev_dependency html-validate && ((${#files[@]} > 0)); then
	step "HTML"
	pnpm exec html-validate "${files[@]/#/./}"
else
	skip "HTML (no html-validate in package.json, or no HTML)"
fi

list_files YAML '*.yml' '*.yaml'
if [[ -f .yamllint.yml ]] && ((${#files[@]} > 0)); then
	need yamllint
	step "YAML"
	yamllint -c .yamllint.yml --strict "${files[@]/#/./}"
else
	skip "YAML (no .yamllint.yml, or no YAML)"
fi

list_files workflow '.github/workflows/*.yml' '.github/workflows/*.yaml'
if ((${#files[@]} > 0)); then
	need actionlint zizmor
	step "Workflows"
	# The bare paths, since the settings by path in actionlint's own config don't match ./<path>.
	actionlint -- "${files[@]}"
	zizmor --offline --min-severity medium .github/
else
	skip "workflows (none in .github/workflows/)"
fi

# Shell scripts: *.sh files and the git hooks, which have no extension.
list_files shell '*.sh' '.github/hooks/*'
if ((${#files[@]} > 0)); then
	need shellcheck shfmt
	step "Shell"
	shellcheck "${files[@]/#/./}"
	shfmt -d "${files[@]/#/./}"
else
	skip "shell scripts (none)"
fi

if [[ "$docs" == true ]]; then
	skip ".NET restore, build, format and tests (--docs)"
	skip "Line width (--docs)"
	bring_results
	record_pass docs
	printf '\nAll checks passed.\n'
	exit 0
fi

if [[ -z "$solution" ]]; then
	skip ".NET restore, build, format and tests (no .slnx at the root yet)"
	line_width
	bring_results
	record_pass full
	printf '\nAll checks passed.\n'
	exit 0
fi
need dotnet

# Building the AppHost needs the Aspire CLI: `aspire` on PATH, or `dnx` (in the .NET SDK's folder) so the build can
# run `dnx aspire.cli`. Without either it fails with ASPIRE009, so put the SDK's folder on PATH when dnx isn't there.
if ! command -v aspire >/dev/null 2>&1 && ! command -v dnx >/dev/null 2>&1; then
	PATH="$PATH:$(dirname "$(readlink -f "$(command -v dotnet)")")"
	export PATH
fi

step "dotnet restore"
restore
if [[ -f dotnet-tools.json || -f .config/dotnet-tools.json ]]; then
	dotnet tool restore
fi

# The test projects this run takes, read after the restore that brings their packages' properties: the fast tier
# always, the slow tier with --merge. Read into a variable, so a plan that fails stops the run.
planned="$(plan_tests)"
plan=()
[[ -z "$planned" ]] || mapfile -t plan <<<"$planned"
runs=()
for line in "${plan[@]}"; do
	IFS=$'\t' read -r tier needs project <<<"$line"
	if [[ "$tier" == slow && "$merge" != true ]]; then
		skip "$(basename "$project" .csproj) (slow tier, runs with --merge)"
		continue
	fi
	runs+=("$line")
done

((${#runs[@]} == 0)) || need setsid

if printf '%s\n' "${runs[@]}" | awk -F'\t' '$2 ~ /(^|,)docker$/ { found = 1 } END { exit !found }'; then
	step "Docker"
	if ! docker info >/dev/null 2>&1; then
		echo "checks.sh: these tests need a running Docker:" >&2
		printf '%s\n' "${runs[@]}" | awk -F'\t' '$2 ~ /(^|,)docker$/ { print "  " $3 }' >&2
		exit 1
	fi
fi

# Runs dotnet build with the arguments given and build_folder as its TMPDIR, in its own session and process group where
# there's a setsid, as run_tests does. It runs in the background so finish can stop it, and the trap line undoes bash's
# ignoring of INT and QUIT there. Once it ended its number can be another process's, so finish may not signal it then.
build() {
	local code=0 session=(setsid)
	command -v setsid >/dev/null 2>&1 || session=()
	(
		trap - INT QUIT
		TMPDIR="$build_folder" exec "${session[@]}" dotnet build "$@"
	) &
	test_group=$!
	wait "$test_group" || code=$?
	test_group=""
	return "$code"
}

step "dotnet build"
build_folder="$(make_folder)"
build "$solution" -c Release --no-restore -warnaserror -p:UseSharedCompilation=false

# The Workshop's scripts are file-based apps outside the solution, so they're built on their own.
for script in factory/bin/*.cs; do
	[[ -f "$script" ]] || continue
	step "dotnet build $script"
	# Directory.Build.props already treats warnings as errors; file-based builds refuse -warnaserror.
	build "$script" -c Release
done
remove_build_folder

step "dotnet format"
dotnet format "$solution" --verify-no-changes --no-restore

# A browser test without Playwright's Docker image needs Playwright's Chromium, which this copy's install-chromium.sh
# installs with the driver the built project carries.
for line in "${runs[@]}"; do
	IFS=$'\t' read -r tier needs project <<<"$line"
	[[ "$needs" == chromium* ]] || continue
	name="$(basename "$project" .csproj)"
	step "Playwright Chromium for $name"
	"$copy_root/factory/install-chromium.sh" "$(dirname "$project")"
done

# Runs a test project's `dotnet test` (the arguments after the tier and the log) with run_folder as its TMPDIR, in its
# own session and process group, which finish stops whole when the checks are interrupted. With a log, the run's output
# goes there: never redirect run_tests itself, since what finish prints on an interrupt would go to the log too. Only a
# slow-tier run has a time limit: a watchdog stops its group once slow_limit seconds pass, TERM first and KILL 10
# seconds later, so nothing it started keeps running or holds the output open. It sets timed_out when the watchdog
# stopped the run, whatever the run's exit code.
timed_out=false
run_tests() {
	local tier="$1" log="$2" code=0 flag="$own_folder/timed-out"
	shift 2
	timed_out=false
	rm -f "$flag"
	# setsid gives the run its own session and process group, both named by its pid. A group of its own in this session
	# (set -m) isn't enough: the terminal stops such a group when it reads from it, changes its settings or, after `stty
	# tostop`, writes to it, and a prompt that handles those signals, as readpassphrase does, asks again for ever when
	# they're ignored. A session without a terminal has none of that. Without set -m, setsid runs in place of the subshell,
	# so its pid is the run's, and bash would have the run ignore INT and QUIT, which the trap undoes.
	(
		trap - INT QUIT
		[[ -z "$log" ]] || exec >"$log" 2>&1
		TMPDIR="$run_folder" exec setsid "$@"
	) </dev/null &
	test_group=$!
	if [[ "$tier" == slow ]]; then
		# Stopped early, it stops each sleep it started, the one it may have just started too.
		(
			trap 'kill $(jobs -p) 2>/dev/null; exit 0' TERM
			sleep "$slow_limit" &
			wait $!
			: >"$flag"
			kill -TERM -- "-$test_group" 2>/dev/null || true
			sleep 10 &
			wait $!
			kill -KILL -- "-$test_group" 2>/dev/null || true
		) >/dev/null 2>&1 &
		limited_watchdog=$!
	fi
	wait "$test_group" || code=$?
	# The run's first process can end on TERM while a child that ignores it holds on: stop what's left of the group
	# before the watchdog, which would KILL it.
	if [[ -f "$flag" ]]; then
		timed_out=true
		stop_group "$test_group"
	fi
	if [[ -n "$limited_watchdog" ]]; then
		kill -TERM "$limited_watchdog" 2>/dev/null || true
		wait "$limited_watchdog" 2>/dev/null || true
		limited_watchdog=""
	fi
	test_group=""
	rm -f "$flag"
	if [[ "$timed_out" == true ]]; then
		return 1
	fi
	return "$code"
}

# A slow-tier run the limit stopped fails its step, without a rerun.
fail_timed_out() {
	echo "checks.sh: $1 timed out after $slow_limit seconds" >&2
	exit 1
}

# A project whose tests failed reruns only its failed tests, once, without coverage. A test that passes then is
# flaky: it's listed in flaky.tsv and the summary, and doesn't fail the checks. The rerun writes to its own folder and
# its output to a log, printed only when a test fails again, so the summary and the gate's test count stay the first
# run's. Either way a failure exits with the test run's own code.
rerun_failed() {
	local project="$1" name="$2" code="$3" tier="$4" rerun="$own_results/rerun" methods method
	if ! methods="$(dotnet run --no-launch-profile "$summary_app" -- --failed "$own_results/$name.trx")" || [[ -z "$methods" ]]; then
		echo "checks.sh: $name failed, and its TRX report names no failed test to rerun" >&2
		exit "$code"
	fi
	local filters=()
	while IFS= read -r method; do
		filters+=(--filter-method "$method")
	done <<<"$methods"
	mkdir -p "$rerun"
	printf '\n%s failed; rerunning its failed tests once:\n%s\n' "$name" "$methods"
	code=0
	run_tests "$tier" "$rerun/$name.log" dotnet test --project "$project" -c Release --no-build \
		--results-directory "$rerun" --report-xunit-trx --report-xunit-trx-filename "$name.trx" "${filters[@]}" || code=$?
	if [[ "$timed_out" == true ]]; then
		cat "$rerun/$name.log"
		fail_timed_out "$name"
	fi
	if ((code != 0)); then
		cat "$rerun/$name.log"
		echo "checks.sh: $name's failed tests failed again" >&2
		exit "$code"
	fi
	while IFS= read -r method; do
		printf '%s\t%s\n' "$name" "$method" >>"$own_results/flaky.tsv"
	done <<<"$methods"
	printf 'Flaky: they passed when rerun. Fix them:\n%s\n' "$methods"
	end_step flaky
}

# One project at a time: `dotnet test --solution` can report zero tests while the project runs pass.
# Each project writes its own Cobertura file, named after it, so no run overwrites another's; the
# merged report below reads them all. Each also writes a TRX report, <Project>.trx, for the summary.
for line in "${runs[@]}"; do
	IFS=$'\t' read -r tier needs project <<<"$line"
	name="$(basename "$project" .csproj)"
	step "dotnet test $name"
	[[ -n "$run_folder" ]] || run_folder="$(make_folder)"
	code=0
	run_tests "$tier" "" dotnet test --project "$project" -c Release --no-build --results-directory "$own_results" \
		--coverage --coverage-output-format cobertura --coverage-output "$name.cobertura.xml" \
		--report-xunit-trx --report-xunit-trx-filename "$name.trx" || code=$?
	if [[ "$timed_out" == true ]]; then
		fail_timed_out "$name"
	fi
	if ((code != 0)); then
		rerun_failed "$project" "$name" "$code" "$tier"
	fi
done

if ((${#runs[@]} == 0)); then
	skip "tests (no test projects in $solution)"
elif grep -qs reportgenerator dotnet-tools.json .config/dotnet-tools.json; then
	step "Coverage (merged)"
	# Only hand-written code counts: test assemblies, the AppHost (orchestration, no logic) and generated code under
	# obj/ (such as the JSON source generator's) are left out. The filter is fixed, never built from the projects'
	# names: a test project named like a code project, or with a filter's * or ; in its name, would hide that code
	# from the Gate's coverage rule. A test project not named .Tests only adds its own lines to the summary, since
	# the Gate judges each changed file under the code folders.
	dotnet tool run reportgenerator -- \
		"-reports:$own_results/*.cobertura.xml" \
		"-targetdir:$own_results/coverage" \
		"-reporttypes:Cobertura;TextSummary;MarkdownSummaryGithub" \
		"-assemblyfilters:-*.Tests*;-AppHost" \
		"-filefilters:-**/obj/**" \
		-verbosity:Warning
	sed -n '1,/^$/p' "$own_results/coverage/Summary.txt"
else
	skip "merged coverage (no reportgenerator in the tool manifest)"
fi

line_width

bring_results
record_pass full
printf '\nAll checks passed.\n'
