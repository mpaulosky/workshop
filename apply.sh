#!/usr/bin/env bash
# Applies the Workshop to a repository:
#   apply.sh [--dry-run] [--solution <name>.slnx] [--version <tag>] [--setup-github] <target>
#
# Run it from a clone of mpaulosky/workshop: checked out at a Release tag, or anywhere with --version, which runs that
# tag's apply.sh from a temporary worktree of the clone and leaves the clone's checkout alone. It:
#
#   - copies the owned files (owned.txt) over the target's, and removes the ones the Workshop no longer has (retired.txt);
#   - copies each template (templates/) over the target's file at the same path under the target's root: the owned files
#     this repository runs differently, such as .github/workflows/ci.yml. It refuses, listing how they differ, to
#     replace a target's own copy it never wrote until the target's factory/config.json has the ci section;
#   - writes each seed file (seed/) only where the target has none, so the target's own edits stay;
#   - merges the Workshop's hooks, deny and ask rules and sandbox write denials (.claude/settings.json) into the
#     target's .claude/settings.json, keeping the rest;
#   - reads the target's one .slnx for what's specific to it: the Gate's code and test folders (a project whose name
#     contains Test is on the test side) and the solution itself, which it protects; checks.sh reads the solution's
#     test projects each time it runs, so nothing here needs updating when a project is added;
#   - adds the Workshop's projects to the solution, the Workshop's lines to .gitignore, and records the version,
#     commit and owned.txt's lines, with the templates' paths, in factory/workshop.json, which only this script writes;
#   - creates each label in factory/labels.tsv that the origin's GitHub repository lacks, with gh, and changes none it
#     has;
#   - ends with the doctor (factory/bin/doctor.cs), which lists what the target still lacks: its config, the clone's
#     hook, and on GitHub its labels, merge settings, main's rules, CodeQL and secrets. With --setup-github it also
#     makes the GitHub settings it can, and only adds (doctor --fix), but for a repository in factory/config.json
#     that doesn't name the origin's, which it corrects. WORKSHOP_NO_DOCTOR=1 skips it, for the tests.
#
# It changes files and commits nothing: review the result with git status and commit it. A real run needs a clean
# tree on a branch other than main; --dry-run only says what it would do.
set -euo pipefail

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
dry_run=false
setup_github=false
solution=""
target=""
pinned_version=""
forward=()
usage="usage: apply.sh [--dry-run] [--solution <name>.slnx] [--version <tag>] [--setup-github] <target>"
while (($# > 0)); do
	case "$1" in
	--dry-run) dry_run=true ;;
	--setup-github) setup_github=true ;;
	--solution)
		solution="${2:?apply.sh: --solution needs a file name}"
		forward+=("$1")
		shift
		;;
	--version)
		pinned_version="${2:?apply.sh: --version needs a Release tag}"
		shift 2
		continue
		;;
	-*)
		echo "apply.sh: unknown option '$1' ($usage)" >&2
		exit 2
		;;
	*) target="$1" ;;
	esac
	forward+=("$1")
	shift
done
if [[ -z "$target" ]]; then
	echo "$usage" >&2
	exit 2
fi
refuse() {
	echo "apply.sh: $*" >&2
	exit 1
}

# --version: that tag's apply.sh, from a worktree of this clone that's removed afterwards, so the clone's own checkout
# never moves (another session may be working in it).
if [[ -n "$pinned_version" ]]; then
	git -C "$source_dir" fetch -q --tags origin 2>/dev/null ||
		echo "apply.sh: couldn't fetch the tags, so it uses the ones this clone has" >&2
	git -C "$source_dir" rev-parse -q --verify "refs/tags/$pinned_version" >/dev/null ||
		refuse "there's no tag $pinned_version in $source_dir"
	pinned="$(mktemp -d)"
	trap 'git -C "$source_dir" worktree remove --force "$pinned/workshop" 2>/dev/null; rm -rf "$pinned"' EXIT
	git -C "$source_dir" worktree add -q --detach "$pinned/workshop" "refs/tags/$pinned_version"
	"$pinned/workshop/apply.sh" "${forward[@]}"
	exit
fi
target="$(cd "$target" && pwd)"

git -C "$target" rev-parse --is-inside-work-tree >/dev/null 2>&1 || refuse "$target isn't a git repository"
[[ "$(git -C "$target" rev-parse --show-toplevel)" == "$target" ]] || refuse "$target isn't the repository's root"
for tool in dotnet jq python3; do
	command -v "$tool" >/dev/null 2>&1 || refuse "missing tool: $tool"
done
if [[ "$dry_run" != true ]]; then
	branch="$(git -C "$target" branch --show-current)"
	[[ "$branch" != main && "$branch" != master ]] || refuse "$target is on $branch: apply on a branch, then open a pull request"
	[[ -z "$(git -C "$target" status --porcelain)" ]] || refuse "$target has uncommitted changes: commit or stash them first"
fi

# The solution.
if [[ -z "$solution" ]]; then
	mapfile -t found < <(cd "$target" && find . -maxdepth 1 -name '*.slnx' -printf '%f\n' | sort)
	case "${#found[@]}" in
	0) refuse "$target has no .slnx at its root: the Workshop reads the repository's projects from it" ;;
	1) solution="${found[0]}" ;;
	*) refuse "$target has several .slnx files (${found[*]}): name one with --solution" ;;
	esac
fi
[[ -f "$target/$solution" ]] || refuse "$target/$solution doesn't exist"

# What the solution says: each project's top folder, on the test side when its name contains Test.
mapfile -t projects < <(dotnet sln "$target/$solution" list | tail -n +3 | sed 's#\\#/#g' | grep -v '^factory/' || true)
code=()
tests=()
for project in "${projects[@]}"; do
	[[ "$project" == */* ]] || continue
	folder="${project%%/*}/"
	if [[ "$(basename "$project" .csproj)" == *Test* ]]; then tests+=("$folder"); else code+=("$folder"); fi
done
json_set() {
	if (($# == 0)); then
		echo null
	else
		printf '%s\n' "$@" | sort -u | jq -Rnc '[inputs]'
	fi
}
test_folders="$(json_set "${tests[@]}")"
code_folders="$(json_set "${code[@]}")"
# A folder holding both sides counts as tests, so the Gate never takes test data for code.
if [[ "$code_folders" != null && "$test_folders" != null ]]; then
	code_folders="$(jq -c --argjson tests "$test_folders" '. - $tests | if length == 0 then null else . end' <<<"$code_folders")"
fi

# The owned files, and the target's files under the owned folders that the Workshop no longer has.
mapfile -t manifest < <(grep -v '^\s*\(#\|$\)' "$source_dir/owned.txt")
mapfile -t owned < <(git -C "$source_dir" ls-files --cached --others --exclude-standard -- "${manifest[@]}" | sort -u)
mapfile -t retired < <(
	for entry in "${manifest[@]}"; do
		[[ "$entry" == */ ]] && git -C "$target" ls-files -- "$entry"
	done | sort -u | comm -23 - <(printf '%s\n' "${owned[@]}")
	# The single files it once owned, wherever the target still has them.
	grep -v '^\s*\(#\|$\)' "$source_dir/retired.txt" | while read -r file; do
		[[ -e "$target/$file" ]] && printf '%s\n' "$file"
	done
)
# The templates: owned files kept apart because this repository's own copy at that path differs, such as its CI.
mapfile -t templates < <(git -C "$source_dir" ls-files --cached --others --exclude-standard -- templates | sed 's#^templates/##' | sort)
# A template replaces a repository's own copy only once what that copy did is in its config: one it wrote before is
# its, and one that's already the template's changes nothing.
previously_owned="$(jq -r '.owned[]?' "$target/factory/workshop.json" 2>/dev/null || true)"
has_ci="$(jq -r 'has("ci")' "$target/factory/config.json" 2>/dev/null || echo false)"
for template in "${templates[@]}"; do
	[[ -e "$target/$template" ]] || continue
	cmp -s "$source_dir/templates/$template" "$target/$template" && continue
	grep -qxF -- "$template" <<<"$previously_owned" && continue
	# Listed even when the config lets it go ahead, so a step the ci section misses isn't lost unseen.
	diff -u --label "$template (this repository's)" --label "$template (the Workshop's)" \
		"$target/$template" "$source_dir/templates/$template" >&2 || true
	[[ "$has_ci" == true ]] && continue
	refuse "$template is this repository's own, and the Workshop's replaces it: put what it does beyond the Workshop's \
into the ci section of factory/config.json (env, setup, prePull; factory/docs/workshop.md, \"CI\"), then apply again"
done
mapfile -t seeds < <(cd "$source_dir/seed" && git -C "$source_dir" ls-files --cached --others --exclude-standard -- seed | sed 's#^seed/##' | sort)
missing_seeds=()
for seed in "${seeds[@]}"; do
	[[ -e "$target/$seed" ]] || missing_seeds+=("$seed")
done

version="$(git -C "$source_dir" describe --tags --always --dirty)"
commit="$(git -C "$source_dir" rev-parse HEAD)"

printf 'Workshop %s (%s) -> %s\n' "$version" "${commit:0:9}" "$target"
printf 'solution      %s\n' "$solution"
printf 'code folders  %s\n' "$code_folders"
printf 'test folders  %s\n' "$test_folders"
printf 'owned files   %d\n' "${#owned[@]}"
printf 'templates     %s\n' "${templates[*]:-none}"
printf 'retired       %s\n' "${retired[*]:-none}"
printf 'seeded        %s\n' "${missing_seeds[*]:-none (the target has each one)}"
# The labels the Workshop uses (factory/labels.tsv), as name, color and description, tab-separated. labels.<key> is
# that key of the config's labels: the target's config when it has one, else the seed's.
workshop_labels() {
	local config="$target/factory/config.json" name color description
	[[ -f "$config" ]] || config="$source_dir/seed/factory/config.json"
	while IFS=$'\t' read -r name color description; do
		[[ -z "$name" || "$name" == '#'* ]] && continue
		if [[ "$name" == labels.* ]]; then
			name="$(jq -r --arg key "${name#labels.}" '.labels[$key] // empty' "$config")"
			[[ -n "$name" ]] || continue
		fi
		printf '%s\t%s\t%s\n' "$name" "$color" "$description"
	done <"$source_dir/factory/labels.tsv"
}
printf 'labels        %s\n' "$(workshop_labels | cut -f1 | paste -sd' ')"
if [[ "$dry_run" == true ]]; then
	echo "Dry run: nothing changed."
	exit 0
fi

# Owned files: copied over, with their modes, and the retired ones removed.
(cd "$source_dir" && printf '%s\0' "${owned[@]}" | xargs -0 cp --parents -p -t "$target")
if ((${#templates[@]} > 0)); then
	(cd "$source_dir/templates" && printf '%s\0' "${templates[@]}" | xargs -0 cp --parents -p -t "$target")
fi
for file in "${retired[@]}"; do
	command rm -f -- "$target/$file"
done

# Settings: the Workshop's hooks, deny rules and ask rules merged into the target's .claude/settings.json, which keeps
# everything else it has. A hook naming one of the Workshop's .claude/hooks scripts is the Workshop's, so it's
# replaced, never doubled; an entry left with no hooks goes. A deny or ask rule, or a path the sandbox may not write
# (sandbox.filesystem.denyWrite, which keeps sandboxed commands off the hooks), the target lacks is added after its own.
# A deny rule the Workshop retired goes, so a reapply can lift it: SendMessage, which the team-message hook now limits
# to a team's members.
retired_deny='["SendMessage"]'
settings="$target/.claude/settings.json"
mkdir -p "$(dirname "$settings")"
if [[ -L "$settings" || (-e "$settings" && ! -f "$settings") ]]; then
	echo "apply: $settings isn't a file, so the Workshop's settings can't be merged into it" >&2
	exit 1
fi
[[ -s "$settings" ]] || printf '{}\n' >"$settings"
merged="$(mktemp "$target/.claude/settings.json.XXXXXX")"
hook_scripts="$(printf '%s\n' "${owned[@]}" | { grep '^\.claude/hooks/' || true; } | jq -Rnc '[inputs]')"
if ! jq --indent 2 --slurpfile workshop "$source_dir/.claude/settings.json" --argjson scripts "$hook_scripts" \
	--argjson retired "$retired_deny" '
	def workshops: (.command // "") as $command | $scripts | any(. as $s | $command | contains($s));
	reduce ($workshop[0].hooks // {} | to_entries[]) as $event (.;
		.hooks[$event.key] = ([(.hooks[$event.key] // [])[] | .hooks |= map(select(workshops | not))
			| select(.hooks | length > 0)] + $event.value))
	| if (.permissions.deny | type) == "array" then .permissions.deny -= ($retired - ($workshop[0].permissions.deny // []))
		else . end
	| reduce ("deny", "ask") as $list (.;
		(($workshop[0].permissions[$list] // []) - (.permissions[$list] // [])) as $missing
		| if ($missing | length) > 0 then .permissions[$list] = ((.permissions[$list] // []) + $missing) else . end)
	| (($workshop[0].sandbox.filesystem.denyWrite // []) - (.sandbox.filesystem.denyWrite // [])) as $missing
	| if ($missing | length) > 0 then .sandbox.filesystem.denyWrite = ((.sandbox.filesystem.denyWrite // []) + $missing)
		else . end' \
	"$settings" >"$merged" || ! jq -e 'type == "object"' "$merged" >/dev/null; then
	rm -f "$merged"
	echo "apply: merging the Workshop's settings into $settings didn't give a JSON object" >&2
	exit 1
fi
mv "$merged" "$settings"

# Seeds: each only where the target has none. The config gets what the solution says.
for seed in "${missing_seeds[@]}"; do
	mkdir -p "$(dirname "$target/$seed")"
	if [[ "$seed" == factory/config.json ]]; then
		jq --tab --argjson code "$code_folders" --argjson tests "$test_folders" --arg solution "$solution" '
			.gate = ({} | if $code then .codeFolders = $code else . end | if $tests then .testFolders = $tests else . end)
			| if .gate == {} then del(.gate) else . end
			| .protectedPaths += [$solution]' "$source_dir/seed/$seed" >"$target/$seed"
	else
		cp -p "$source_dir/seed/$seed" "$target/$seed"
	fi
done

# The Gate's coverage rule needs ReportGenerator, which checks.sh runs from the tool manifest: added to the manifest the
# repository has (dotnet-tools.json or .config/dotnet-tools.json), or to a new .config/dotnet-tools.json, keeping its
# other tools.
tool_manifest="$target/.config/dotnet-tools.json"
[[ -f "$target/dotnet-tools.json" ]] && tool_manifest="$target/dotnet-tools.json"
if ! grep -qs reportgenerator "$target/dotnet-tools.json" "$target/.config/dotnet-tools.json"; then
	mkdir -p "$(dirname "$tool_manifest")"
	[[ -f "$tool_manifest" ]] || printf '{ "version": 1, "isRoot": true, "tools": {} }\n' >"$tool_manifest"
	jq --indent 2 '.tools["dotnet-reportgenerator-globaltool"] =
		{ version: "5.6.3", commands: [ "reportgenerator" ], rollForward: false }' "$tool_manifest" >"$tool_manifest.new"
	mv "$tool_manifest.new" "$tool_manifest"
	printf 'tools         added reportgenerator to %s\n' "${tool_manifest#"$target/"}"
fi

# A protected path that matches no file protects nothing (RepositoryConfigTests checks it), so the seed's list keeps
# only what this repository has. A **/ pattern guards files a job might add, so it stays.
if [[ " ${missing_seeds[*]} " == *" factory/config.json "* ]]; then
	mapfile -t kept < <(
		cd "$target"
		shopt -s globstar nullglob dotglob
		jq -r '.protectedPaths[]' factory/config.json | while IFS= read -r pattern; do
			if [[ "$pattern" == '**/'* ]]; then
				echo "$pattern"
			elif [[ "$pattern" == *[*?[]* ]]; then
				# shellcheck disable=SC2206 # the pattern is a glob on purpose
				matches=($pattern)
				if ((${#matches[@]} > 0)); then echo "$pattern"; fi
			elif [[ -e "$pattern" ]]; then
				echo "$pattern"
			fi
		done
	)
	jq --tab --argjson kept "$(printf '%s\n' "${kept[@]}" | jq -Rnc '[inputs]')" '.protectedPaths = $kept' \
		"$target/factory/config.json" >"$target/factory/config.json.new"
	mv "$target/factory/config.json.new" "$target/factory/config.json"
fi

# The Workshop's projects in the solution, under a factory folder, each once.
python3 -I - "$target/$solution" \
	factory/src/Workshop/Workshop.csproj \
	factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj \
	factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj <<'PY'
import re, sys

path, wanted = sys.argv[1], sys.argv[2:]
text = open(path, encoding="utf-8").read()
missing = [p for p in wanted if f'Path="{p}"' not in text]
if missing:
    indent = (re.search(r"^([ \t]+)<(?:Folder|Project)\b", text, re.M) or [None, "  "])[1]
    projects = "".join(f'{indent * 2}<Project Path="{p}" />\n' for p in missing)
    empty = re.search(r'<Folder Name="/factory/"\s*/>', text)
    opened = re.search(r'<Folder Name="/factory/">\r?\n', text)
    if empty:
        text = text[: empty.start()] + f'<Folder Name="/factory/">\n{projects}{indent}</Folder>' + text[empty.end():]
    elif opened:
        text = text[: opened.end()] + projects + text[opened.end():]
    else:
        end = text.rindex("</Solution>")
        text = text[:end] + f'{indent}<Folder Name="/factory/">\n{projects}{indent}</Folder>\n' + text[end:]
    open(path, "w", encoding="utf-8").write(text)
PY

# .gitignore: job state and worktrees stay out of git, and factory/bin/ stays in despite the usual [Bb]in/ rule.
gitignore="$target/.gitignore"
touch "$gitignore"
added=false
for line in /factory/jobs/ '!/factory/bin/' /.worktrees/; do
	if ! grep -qxF -- "$line" "$gitignore"; then
		if [[ "$added" == false ]]; then
			[[ -s "$gitignore" && "$(tail -c1 "$gitignore")" != "" ]] && echo >>"$gitignore"
			printf '%s\n' "# The Workshop: job state, per-job worktrees, and its scripts in factory/bin/" >>"$gitignore"
			added=true
		fi
		printf '%s\n' "$line" >>"$gitignore"
	fi
done

# owned lists owned.txt's lines, so the Gate's line rule leaves the Workshop's own files to the Workshop.
jq -n --tab --arg version "$version" --arg commit "$commit" \
	'{source: "mpaulosky/workshop", version: $version, commit: $commit, owned: $ARGS.positional}' \
	--args "${manifest[@]}" "${templates[@]}" >"$target/factory/workshop.json"

# Labels: each missing one is created on the origin's GitHub repository, and an existing one is never changed. Without
# a GitHub origin, gh or a sign-in, they're left for a person.
repo=""
origin="$(git -C "$target" remote get-url origin 2>/dev/null || true)"
if [[ "$origin" =~ github\.com[:/]([^/]+/[^/]+)$ ]]; then
	repo="${BASH_REMATCH[1]%.git}"
fi
# The Gate checks origin/main against this repository's main on GitHub, which it names (factory/docs/workshop.md, "Gate").
# It's written once, from the origin as it is now; a name the config already has is kept.
if [[ -n "$repo" && -z "$(jq -r '.repository // empty' "$target/factory/config.json")" ]]; then
	jq --tab --arg repo "$repo" '.repository = $repo' "$target/factory/config.json" >"$target/factory/config.json.new"
	mv "$target/factory/config.json.new" "$target/factory/config.json"
fi

pending=()
if [[ -z "$repo" ]]; then
	echo "labels: the origin isn't a GitHub repository, so none were created"
	mapfile -t pending < <(workshop_labels)
elif ! command -v gh >/dev/null 2>&1 || ! gh auth status >/dev/null 2>&1; then
	echo "labels: gh isn't installed or signed in, so none were created on $repo"
	mapfile -t pending < <(workshop_labels)
elif ! existing="$(gh label list --repo "$repo" --limit 500 --json name --jq '.[].name' 2>/dev/null)"; then
	echo "labels: couldn't list $repo's labels, so none were created"
	mapfile -t pending < <(workshop_labels)
else
	created=()
	while IFS=$'\t' read -r name color description; do
		grep -qxF -- "$name" <<<"$existing" && continue
		if gh label create "$name" --repo "$repo" --color "$color" --description "$description" >/dev/null 2>&1; then
			created+=("$name")
		else
			pending+=("$name"$'\t'"$color"$'\t'"$description")
		fi
	done < <(workshop_labels)
	echo "Created ${#created[@]} labels on $repo${created[*]:+: ${created[*]}}"
fi

human_paths="$(jq -r '.humanPaths | length' "$target/factory/config.json")"
cat <<DONE

Applied. Left for a person:
  - Review the change (git -C $target status) and commit it on this branch.
DONE
named="$(jq -r '.repository // empty' "$target/factory/config.json")"
trusted="${WORKSHOP_TRUSTED_REPOSITORIES:-}"
if [[ -z "$named" ]]; then
	echo "  - Set repository in factory/config.json to the GitHub owner/name: the Gate refuses every job without it."
elif ! grep -qixF -- "$named" <<<"${trusted//[,[:space:]]/$'\n'}"; then
	echo "  - Add $named to WORKSHOP_TRUSTED_REPOSITORIES in your shell's profile: the Gate refuses every job until it's there."
fi
if ((human_paths == 0)); then
	echo "  - Fill humanPaths in factory/config.json: the files whose change a person decides on (sign-in, access, secrets)."
fi
cat <<'DONE'
  - Fill factory/review.md: what the agents check in this app (out of scope, security, preview host, styling).
  - Flesh out the seeded CLAUDE.md, CONTEXT.md, docs/CODING_STANDARDS.md and .claude/rules/testing.md.
  - Run factory/checks.sh: its first restore writes Workshop.Tests.Repository's packages.lock.json.
  - When another repository's board already uses port 5090, set dashboard.port in factory/config.json.
  - Set RELEASE_PR_PAT in the release environment, and TEST_ENV in ci when CI uses it (/add-secrets does both, where
    that command is set up).
  - Run the doctor until it finds nothing missing: dotnet run --no-launch-profile factory/bin/doctor.cs in the target
    (--fix makes the GitHub settings it can). Its first report is below.
DONE
if ((${#pending[@]} > 0)); then
	echo "  - Create the labels the Workshop uses:"
	for label in "${pending[@]}"; do
		IFS=$'\t' read -r name color description <<<"$label"
		printf '      gh label create %q%s --color %s --description %q\n' "$name" "${repo:+ --repo $repo}" "$color" "$description"
	done
fi

# The doctor: what the target still lacks, and with --setup-github the GitHub settings it can make. It runs this clone's
# copy, the same bytes as the target's, so its build output stays here. It never fails the apply.
if [[ "${WORKSHOP_NO_DOCTOR:-}" != 1 ]]; then
	doctor=(--repo "$target")
	[[ "$setup_github" == true ]] && doctor+=(--fix)
	echo
	# It exits 1 while anything is missing, which is expected straight after an apply.
	(cd "$source_dir" && dotnet run --no-launch-profile factory/bin/doctor.cs -- "${doctor[@]}") || true
fi
