#!/usr/bin/env bash
# Puts the person's own Claude Code controls from this checkout into ~/.claude, so every machine and every project
# reads one versioned copy:
#
#   - links ~/.claude/CLAUDE.md and ~/.claude/hooks/question-pane.sh to the files in personal/, keeping any other file
#     already there as <name>.bak-<time>;
#   - merges personal/settings.json into ~/.claude/settings.json: objects merge, lists gain the entries they lack, and
#     a value set on both sides keeps the machine's own, so this machine's paths, endpoints and grants stay as they are;
#   - registers the Workshop's plugin marketplace and installs its dotnet plugin, through the claude CLI.
#
# Run it from the main checkout, never from a worktree: the links point into the checkout, and a worktree's go when
# it's removed. Running it again changes nothing that's already in place.
#
#   personal/install.sh [--dry-run]
set -euo pipefail

dry_run=false
case "${1:-}" in
"") ;;
--dry-run) dry_run=true ;;
*)
	echo "usage: personal/install.sh [--dry-run]" >&2
	exit 2
	;;
esac

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
case "$root/" in
*/.claude/worktrees/* | */.worktrees/*)
	echo "install: $root is a worktree; run this from the main checkout, which outlives it" >&2
	exit 1
	;;
esac

claude_dir="$HOME/.claude"
stamp="$(date +%Y%m%d%H%M%S)"

say() { printf '%s\n' "$*"; }

# Links $1 to $2, keeping whatever else was at $1.
link() {
	local target="$1" source="$2"
	if [[ -L "$target" && "$(readlink "$target")" == "$source" ]]; then
		return
	fi
	say "link $target -> $source"
	$dry_run && return
	mkdir -p "$(dirname "$target")"
	if [[ -e "$target" || -L "$target" ]]; then
		mv -- "$target" "$target.bak-$stamp"
		say "  kept the old one as $target.bak-$stamp"
	fi
	ln -s -- "$source" "$target"
}

link "$claude_dir/CLAUDE.md" "$root/personal/CLAUDE.md"
link "$claude_dir/hooks/question-pane.sh" "$root/personal/hooks/question-pane.sh"

# The machine's settings with the fragment's filled in; the machine's own value wins where both set one.
settings="$claude_dir/settings.json"
fragment="$root/personal/settings.json"
if [[ -f "$settings" ]]; then
	merged="$(jq --tab -n --slurpfile mine "$settings" --slurpfile shared "$fragment" '
		def merge(a; b):
			if (a | type) == "object" and (b | type) == "object" then
				reduce (b | keys_unsorted[]) as $k (a; .[$k] = merge(a[$k]; b[$k]))
			elif (a | type) == "array" and (b | type) == "array" then a + (b - a)
			elif a == null then b
			else a end;
		merge($mine[0]; $shared[0])')"
	if ! jq -e -n --argjson a "$merged" --slurpfile b "$settings" '$a == $b[0]' >/dev/null; then
		say "merge $fragment into $settings"
		if ! $dry_run; then
			cp -p -- "$settings" "$settings.bak-$stamp"
			say "  kept the old one as $settings.bak-$stamp"
			printf '%s\n' "$merged" >"$settings.tmp-$stamp"
			mv -- "$settings.tmp-$stamp" "$settings"
		fi
	fi
else
	say "merge $fragment into $settings (new)"
	if ! $dry_run; then
		mkdir -p "$claude_dir"
		(umask 077 && jq --tab . "$fragment" >"$settings")
	fi
fi

# The dotnet plugin, from the Workshop's marketplace on GitHub, so every machine installs the same released copy.
if ! command -v claude >/dev/null; then
	say "no claude CLI on PATH: run 'claude plugin marketplace add mpaulosky/workshop' and" \
		"'claude plugin install dotnet@workshop' once it is"
	exit 0
fi
if ! grep -qw workshop <<<"$(claude plugin marketplace list 2>/dev/null)"; then
	say "add marketplace mpaulosky/workshop"
	$dry_run || claude plugin marketplace add mpaulosky/workshop
fi
if ! grep -q dotnet@workshop <<<"$(claude plugin list 2>/dev/null)"; then
	say "install dotnet@workshop"
	$dry_run || claude plugin install dotnet@workshop
fi
