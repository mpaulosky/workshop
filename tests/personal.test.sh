#!/usr/bin/env bash
# Tests personal/install.sh against a made-up home folder and a stand-in for the claude CLI, so it never touches the
# person's own ~/.claude.
#
#   tests/personal.test.sh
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
check() {
	local name="$1"
	shift
	if "$@"; then pass; else fail "$name"; fi
}

# A checkout of the Workshop holding only what the installer reads.
repo="$work/workshop"
mkdir -p "$repo"
cp -R "$source_dir/personal" "$repo/personal"

# The claude CLI's stand-in logs each call and lists what's installed from its own state files.
bin="$work/bin"
mkdir -p "$bin"
cat >"$bin/claude" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >>"$STUB_LOG"
case "$*" in
"plugin marketplace list"*) cat "$STUB_STATE/marketplaces" 2>/dev/null ;;
"plugin list"*) cat "$STUB_STATE/plugins" 2>/dev/null ;;
"plugin marketplace add mpaulosky/workshop#"*) echo workshop >>"$STUB_STATE/marketplaces" ;;
"plugin marketplace remove workshop"*) : >"$STUB_STATE/marketplaces" && : >"$STUB_STATE/plugins" ;;
"plugin install dotnet@workshop"*) echo dotnet@workshop >>"$STUB_STATE/plugins" ;;
esac
exit 0
STUB
chmod +x "$bin/claude"

# A home whose ~/.claude already has a CLAUDE.md of its own, a hook of its own and settings of its own.
home="$work/home"
mkdir -p "$home/.claude/hooks" "$work/state"
echo "old instructions" >"$home/.claude/CLAUDE.md"
cat >"$home/.claude/settings.json" <<'JSON'
{
	"theme": "dark",
	"env": { "LOCAL_ONLY": "1", "DOTNET_NOLOGO": "0" },
	"hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "local-stop.sh" } ] } ] },
	"sandbox": { "excludedCommands": [ "docker *" ] },
	"autoMode": { "allow": [ "Local only: deploying to staging is fine" ] }
}
JSON
chmod 600 "$home/.claude/settings.json"

install() {
	HOME="$home" PATH="$bin:$PATH" STUB_LOG="$work/calls" STUB_STATE="$work/state" "$@"
}
snapshot() { (cd "$home" && find . -exec ls -ld --time-style=+ {} + | sort && cat .claude/settings.json); }

# --- A dry run changes nothing ------------------------------------------------------------------------------------

before="$(snapshot)"
dry="$(install "$repo/personal/install.sh" --dry-run)"
equals "a dry run leaves ~/.claude as it was" "$before" "$(snapshot)"
check "a dry run names the CLAUDE.md copy" grep -q 'copy .*\.claude/CLAUDE.md' <<<"$dry"
check "a dry run names the settings merge" grep -q 'merge .*\.claude/settings.json' <<<"$dry"
check "a dry run names the plugin install" grep -q 'install dotnet@workshop' <<<"$dry"
changed_nothing() { ! grep -qE 'add|install' "$work/calls" 2>/dev/null; }
check "a dry run calls no claude command that changes anything" changed_nothing

# --- A run copies, merges and installs -----------------------------------------------------------------------------

# Copies, never links: a sandboxed command can write the checkout, so a change there reaches ~/.claude only when the
# person runs the install.
install "$repo/personal/install.sh" >/dev/null
check "copies CLAUDE.md, not a link" test ! -L "$home/.claude/CLAUDE.md"
check "copies CLAUDE.md as it is" cmp -s "$repo/personal/CLAUDE.md" "$home/.claude/CLAUDE.md"
# The section's last paragraph on one line, so the check holds however the file wraps it.
checkouts_ends_with() {
	local ending="$1" text
	text="$(awk '
		/^## / { inside = ($0 == "## Checkouts"); next }
		!inside { next }
		NF == 0 { ended = 1; next }
		ended { text = ""; ended = 0 }
		{ $1 = $1; text = text (text == "" ? "" : " ") $0 }
		END { print text }' "$home/.claude/CLAUDE.md")" || return 1
	[[ "$text" == *"$ending" ]]
}
skill_step="A skill's step that writes \`gh\` into a pipe, loop or chain (a background wait for checks, say) runs as the"
skill_step+=" skill writes it."
check "the installed CLAUDE.md lets a skill's step run gh as the skill writes it" \
	checkouts_ends_with "take it outside the sandbox. $skill_step"
no_line_over_120() {
	local LC_ALL=C.UTF-8 line
	while IFS= read -r line || [[ -n "$line" ]]; do
		if ((${#line} > 120)); then return 1; fi
	done <"$home/.claude/CLAUDE.md"
}
check "the installed CLAUDE.md has no line over 120 columns" no_line_over_120
check "adds no question-pane hook" test ! -e "$home/.claude/hooks/question-pane.sh"
check "keeps the old CLAUDE.md as a backup" grep -qx 'old instructions' "$home"/.claude/CLAUDE.md.bak-*
settings="$home/.claude/settings.json"
equals "keeps a local setting" dark "$(jq -r .theme "$settings")"
equals "keeps a local env var" 1 "$(jq -r .env.LOCAL_ONLY "$settings")"
equals "adds a shared env var the machine lacks" 1 "$(jq -r .env.DOTNET_CLI_TELEMETRY_OPTOUT "$settings")"
equals "keeps the machine's own value where both set one" 0 "$(jq -r .env.DOTNET_NOLOGO "$settings")"
equals "turns off MSBuild worker reuse on a machine that doesn't set it" '"1"' \
	"$(jq -c .env.MSBUILDDISABLENODEREUSE "$settings")"
equals "turns off the MSBuild server on a machine that doesn't set it" '"0"' \
	"$(jq -c .env.DOTNET_CLI_USE_MSBUILD_SERVER "$settings")"
equals "turns off the SDK's background check of itself on a machine that doesn't set it" '"true"' \
	"$(jq -c .env.DOTNET_SDK_VULNERABILITY_CHECK_DISABLE "$settings")"
equals "turns off the unused skills and keeps repo-ci-baseline typeable" \
	'["off","off","off","off","off","user-invocable-only"]' \
	"$(jq -c '.skillOverrides as $s | [("android-widget-builder", "iphone-widget-builder", "computer-use",
		"chrome-browser", "deep-research" | $s["anthropic-skills:" + .]), $s["repo-ci-baseline"]]' "$settings")"
equals "turns off the unused frontend-design plugin" false \
	"$(jq -c '.enabledPlugins["frontend-design@synced"]' "$settings")"
equals "keeps a local Stop hook and adds no other hook" \
	'{"Stop":[{"hooks":[{"type":"command","command":"local-stop.sh"}]}]}' "$(jq -c .hooks "$settings")"
equals "keeps the machine's own sandbox grants as they are" '["docker *"]' \
	"$(jq -c '.sandbox.excludedCommands' "$settings")"
equals "keeps the machine's own auto mode rule first" "Local only: deploying to staging is fine" \
	"$(jq -r '.autoMode.allow[0]' "$settings")"
equals "adds the shared auto mode rules after it" 0 \
	"$(jq -n --slurpfile mine "$settings" --slurpfile shared "$repo/personal/settings.json" \
		'($shared[0].autoMode.allow - $mine[0].autoMode.allow) | length')"
equals "keeps the default auto mode rules in every merged list" 3 \
	"$(jq '[.autoMode.environment, .autoMode.allow, .autoMode.soft_deny | select(index("$defaults"))] | length' "$settings")"
equals "trusts auto-merge only in the repositories it names" 0 \
	"$(jq '[.autoMode.allow[] | select(contains("auto-merge") and (contains("mpaulosky/workshop") | not))] | length' \
		"$repo/personal/settings.json")"
equals "the shared settings grant nothing in the sandbox" null "$(jq '.sandbox' "$repo/personal/settings.json")"
equals "the shared settings hold no hooks" false "$(jq 'has("hooks")' "$repo/personal/settings.json")"
equals "keeps the settings readable only by their owner" 600 "$(stat -c %a "$settings")"
pin="$(jq -r .extraKnownMarketplaces.workshop.source.ref "$repo/personal/settings.json")"
check "the shared settings pin the Workshop marketplace to a release tag" \
	grep -qE '^v[0-9]+\.[0-9]+\.[0-9]+$' <<<"$pin"
check "registers the Workshop marketplace at the pinned release" \
	grep -qx "plugin marketplace add mpaulosky/workshop#$pin" "$work/calls"
check "installs the dotnet plugin" grep -qx 'plugin install dotnet@workshop' "$work/calls"

# --- A second run changes nothing ----------------------------------------------------------------------------------

after_first="$(snapshot)"
calls_before="$(grep -cE 'add|install' "$work/calls")"
install "$repo/personal/install.sh" >/dev/null
equals "a second run changes nothing" "$after_first" "$(snapshot)"
equals "a second run adds and installs nothing" "$calls_before" "$(grep -cE 'add|install' "$work/calls")"

# --- A new pin moves the marketplace and the plugin to it ---------------------------------------------------------

jq --tab '.extraKnownMarketplaces.workshop.source.ref = "v9.9.9"' "$repo/personal/settings.json" >"$work/bumped"
cp "$work/bumped" "$repo/personal/settings.json"
install "$repo/personal/install.sh" >/dev/null
equals "a new pin replaces the machine's pin" v9.9.9 \
	"$(jq -r .extraKnownMarketplaces.workshop.source.ref "$settings")"
check "re-adds the marketplace at the new pin" grep -qx 'plugin marketplace add mpaulosky/workshop#v9.9.9' "$work/calls"
equals "reinstalls the plugin the move uninstalled" 2 "$(grep -cx 'plugin install dotnet@workshop' "$work/calls")"
cp "$source_dir/personal/settings.json" "$repo/personal/settings.json"
install "$repo/personal/install.sh" >/dev/null

# --- A change in the checkout reaches ~/.claude only when the person runs the install -----------------------------

cp "$home/.claude/CLAUDE.md" "$work/installed-before"
echo "planted" >>"$repo/personal/CLAUDE.md"
check "a change in the checkout leaves the installed CLAUDE.md alone" \
	cmp -s "$work/installed-before" "$home/.claude/CLAUDE.md"
install "$repo/personal/install.sh" >/dev/null
copied_and_kept() {
	local backup
	cmp -s "$repo/personal/CLAUDE.md" "$home/.claude/CLAUDE.md" || return 1
	for backup in "$home"/.claude/CLAUDE.md.bak-*; do
		if cmp -s "$work/installed-before" "$backup"; then return 0; fi
	done
	return 1
}
check "the next install copies the change and keeps the file it replaced" copied_and_kept
cp "$source_dir/personal/CLAUDE.md" "$repo/personal/CLAUDE.md"

# --- With no settings yet, the fragment is the settings ------------------------------------------------------------

command rm -f "$settings"
install "$repo/personal/install.sh" >/dev/null
equals "writes the fragment when there are no settings" \
	"$(jq -S . "$repo/personal/settings.json")" "$(jq -S . "$settings")"

# --- Nothing names the removed hook --------------------------------------------------------------------------------

check "personal/ holds no hooks" test ! -e "$source_dir/personal/hooks"
# git grep exits 1 when it finds nothing; a higher code means it couldn't search, which proves nothing.
search=0
named="$(git -C "$source_dir" grep -l question-pane -- ':(exclude)docs/blogs' ':(exclude)tests/personal.test.sh')" ||
	search=$?
if ((search > 1)); then named="git grep failed with exit code $search"; fi
equals "no file but the release posts and this test names question-pane" "" "$named"

printf '%d passed, %d failed\n' "$passes" "$failures"
[[ $failures -eq 0 ]]
