# My Claude Code instructions

## How I like to be asked

Whenever you need a decision from me, including go-ahead and merge questions and any menu a skill prescribes, use the
grilling format (the `mattpocock-skills:grilling` skill): number each question, give the options, and say which one you
suggest and why. Then wait for my answer.

## Pull requests

When writing a pull request body, use the `mattpocock-skills:pr` skill.

## Checkouts

Other sessions may be working in any repository's main checkout. Never switch its branch, commit there or check out a
tag in a checkout you didn't create in this session. To change a repository, other than the one you started in when
you're its only session, work in a new worktree of it (`git worktree add .claude/worktrees/<branch> -b <branch>
origin/main`), and remove the worktree when you're done. Run `git worktree`, `git push` and `gh` each as a command of
its own, with no `cd`, pipe or redirection, so the sandbox's `excludedCommands` take it outside the sandbox. A skill's
step that writes `gh` into a pipe, loop or chain (a background wait for checks, say) runs as the skill writes it.

## Tooling

In Node projects, use `pnpm` and not `npm` for Node tooling, unless the project says otherwise.
