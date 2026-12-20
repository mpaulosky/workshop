#!/usr/bin/env bash
# Puts the person's own Claude Code controls from this checkout into ~/.claude, so every machine and every project
# reads one versioned copy:
#
#   - copies personal/CLAUDE.md and personal/hooks/question-pane.sh into ~/.claude, keeping a different file already
#     there as <name>.bak-<time>. Copies, never links: a sandboxed command can write this checkout, and the hook runs
#     outside the sandbox, so a change here reaches ~/.claude only when the person runs this again;
#   - merges personal/settings.json into ~/.claude/settings.json: objects merge, lists gain the entries they lack, and
#     a value set on both sides keeps the machine's own, so this machine's paths, endpoints and grants stay as they are.
#     The shared settings grant nothing in the sandbox: each machine's grants are its person's own call;
#   - registers the Workshop's plugin marketplace at the release personal/settings.json pins, and installs its dotnet
#     plugin, through the claude CLI. The pin is this checkout's to set, so it replaces the machine's; a new pin moves
#     the marketplace and the plugin to it, and nothing else does: a merge to main reaches no machine until a person
#     bumps the pin and runs this.
#
# Pull, read what changed under personal/, then run it. Running it again changes nothing that's already in place.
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
claude_dir="$HOME/.claude"
stamp="$(date +%Y%m%d%H%M%S)"

say() { printf '%s\n' "$*"; }

# Copies $2 to $1 with mode $3, keeping a different file that was at $1.
put() {
	local target="$1" source="$2" mode="$3"
	if [[ -f "$target" && ! -L "$target" ]] && cmp -s "$source" "$target" &&
		[[ "$(stat -c %a "$target")" == "$mode" ]]; then
		return
	fi
	say "copy $source -> $target"
	$dry_run && return
	mkdir -p "$(dirname "$target")"
	if [[ -e "$target" || -L "$target" ]]; then
		mv -- "$target" "$target.bak-$stamp"
		say "  kept the old one as $target.bak-$stamp"
	fi
	install -m "$mode" -- "$source" "$target"
}

put "$claude_dir/CLAUDE.md" "$root/personal/CLAUDE.md" 644
put "$claude_dir/hooks/question-pane.sh" "$root/personal/hooks/question-pane.sh" 755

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
		merge($mine[0]; $shared[0])
		| .extraKnownMarketplaces.workshop = $shared[0].extraKnownMarketplaces.workshop')"
	if ! jq -e -n --argjson a "$merged" --slurpfile b "$settings" '$a == $b[0]' >/dev/null; then
		say "merge $fragment into $settings"
		if ! $dry_run; then
			cp -p -- "$settings" "$settings.bak-$stamp"
			say "  kept the old one as $settings.bak-$stamp"
			# Written where only the owner can read it, then given the old file's mode, which may hold secrets in env.
			(umask 077 && printf '%s\n' "$merged" >"$settings.tmp-$stamp")
			chmod --reference="$settings" -- "$settings.tmp-$stamp"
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

# The dotnet plugin, from the Workshop's marketplace on GitHub at the pinned release, so every machine runs the same
# reviewed copy. The ref last installed is kept beside the settings, so only a new pin re-adds and updates.
pin="$(jq -r '.extraKnownMarketplaces.workshop.source.ref' "$fragment")"
pinned="$claude_dir/workshop-marketplace-ref"
if ! command -v claude >/dev/null; then
	say "no claude CLI on PATH: run 'claude plugin marketplace add mpaulosky/workshop#$pin' and" \
		"'claude plugin install dotnet@workshop' once it is"
	exit 0
fi
moved=false
if ! grep -qw workshop <<<"$(claude plugin marketplace list 2>/dev/null)"; then
	say "add marketplace mpaulosky/workshop#$pin"
	$dry_run || claude plugin marketplace add "mpaulosky/workshop#$pin"
	moved=true
elif [[ "$(cat "$pinned" 2>/dev/null)" != "$pin" ]]; then
	# Removing the marketplace uninstalls its plugins, so the install below brings the plugin back at the new pin.
	say "move marketplace workshop to $pin, reinstalling its plugins"
	if ! $dry_run; then
		claude plugin marketplace remove workshop
		claude plugin marketplace add "mpaulosky/workshop#$pin"
	fi
	moved=true
fi
if ! grep -q dotnet@workshop <<<"$(claude plugin list 2>/dev/null)"; then
	say "install dotnet@workshop"
	$dry_run || claude plugin install dotnet@workshop
fi
if $moved && ! $dry_run; then
	printf '%s\n' "$pin" >"$pinned"
fi
