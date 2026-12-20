#!/usr/bin/env bash
# Shows Claude Code's latest question in a tmux pane beside the session.
#
# Stop: when the last message holds a question (a line with the grilling format's "❓"), open it in a pane.
# UserPromptSubmit: close that pane, since the person has sent a message.
#
# Does nothing outside tmux, and never blocks Claude Code: every path exits 0 without output.

[ -n "${TMUX:-}" ] && [ -n "${TMUX_PANE:-}" ] || exit 0

input=$(cat)
event=$(jq -r '.hook_event_name // empty' <<<"$input")
# XDG_RUNTIME_DIR is the person's own. Without it, a folder only they can open, never a guessable name in a shared /tmp.
if [ -n "${XDG_RUNTIME_DIR:-}" ]; then
	file="$XDG_RUNTIME_DIR/claude-question-${UID}-${TMUX_PANE#%}.md"
else
	dir="$HOME/.cache/claude-question"
	{ mkdir -p "$dir" && chmod 700 "$dir"; } 2>/dev/null || exit 0
	file="$dir/question-${TMUX_PANE#%}.md"
fi

# The question panes opened for this Claude Code pane, marked with a pane option.
close_pane() {
	tmux list-panes -a -F '#{pane_id} #{@claude_question_for}' 2>/dev/null |
		while read -r pane owner; do
			[ "$owner" = "$TMUX_PANE" ] && tmux kill-pane -t "$pane" 2>/dev/null
		done
	rm -f -- "$file"
}

case "$event" in
Stop)
	message=$(jq -r '.last_assistant_message // empty' <<<"$input")
	grep -q '❓' <<<"$message" || exit 0

	close_pane
	(
		umask 077
		printf 'Asked at %s. Answer in the Claude Code pane.\n\n%s\n' "$(date '+%H:%M')" "$message" >"$file"
	)

	# -d keeps the keyboard in Claude Code's pane. The file's path is passed as an argument, never as shell text.
	# shellcheck disable=SC2016 # $1 and $(tput cols) expand in the new pane's shell, not here.
	pane=$(tmux split-window -d -h -l 40% -t "$TMUX_PANE" -P -F '#{pane_id}' \
		bash -c 'fold -s -w "$(tput cols)" "$1" | less' question "$file" 2>/dev/null) || exit 0
	tmux set-option -p -t "$pane" @claude_question_for "$TMUX_PANE" 2>/dev/null
	;;
UserPromptSubmit)
	# Background-task and agent messages aren't the person, so they leave the question up.
	prompt=$(jq -r '.prompt // empty' <<<"$input")
	case "$prompt" in
	'<task-notification>'* | '<agent-message'* | '[SYSTEM NOTIFICATION'* | 'Another Claude session sent a message'*) exit 0 ;;
	esac
	close_pane
	;;
esac

exit 0
