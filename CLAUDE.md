# CLAUDE.md

This repository is the Workshop, a software factory other repositories apply (`README.md`). `factory/CLAUDE.md` has
the notes on each script, and `factory/docs/workshop.md` the design.

- The engine (`factory/src`, `factory/bin`, `factory/tests/Workshop.Tests.Unit`) is the same bytes in every repository
  it's applied to, so nothing in it may name one repository. What differs goes into `factory/config.json`.
- So are the agents and skills, and every file `owned.txt` lists: what one app needs its agents to check goes into its
  `factory/review.md` (`seed/` has the empty one), and `tests/apply.test.sh` fails on an app's names in them.
- `seed/` holds a repository's own starting files, written only where it has none: its `CLAUDE.md`, `CONTEXT.md`,
  `docs/CODING_STANDARDS.md` and `.claude/rules/testing.md` start basic, with comments saying what each repository
  fills in.
- `apply.sh` reads a target only from its `.slnx` and its files: never hard-code a repository's paths or projects.
- `factory/checks.sh` runs the build, the format check, the engine and repository tests and the line width. The
  pre-push hook runs it, and the Stop hook sends you back to run it when a worktree changed since it last passed. It
  leaves out `tests/apply.test.sh`, so run that before a push, plus `tests/release.test.sh` when the release workflows
  or scripts change and `tests/personal.test.sh` when `personal/` changes. CI runs `apply.test.sh --full`.
- `plugins/` (published through `.claude-plugin/marketplace.json`) and `personal/` go into `~/.claude`, never into a
  repository the Workshop is applied to, so neither is in `owned.txt`. Change the person's controls there, not in
  `~/.claude`. A machine gets the plugin only at the release `personal/settings.json` pins
  (`extraKnownMarketplaces.workshop.source.ref`): once a release carries a plugin change, bump the pin in a pull
  request of its own, and the person runs `personal/install.sh` after reading it.
- The repo uses pnpm for Node tooling; npm is refused.
- `.claude/settings.json` denies reading `.env` files with the Read tool and the git commands that lose uncommitted work
  (`--hard`, `clean`, `restore`, `stash drop`, `checkout --`): undo with an edit, and unstage with `git reset --
  <path>`. Its ask rules, on the hooks, settings, workflows and `checks.sh`, cover the edit tools only, so a shell
  command can still change those files, except the project root's `.claude/hooks`, which the sandbox may not write
  (`sandbox.filesystem.denyWrite`): change a hook in a worktree. The rules match a command's text or a tool's path, so
  they guard against a slip, not an attacker; keep secrets out of the tree.
- Commit subjects are `<type>(<scope>): <Summary>`.
- Open every pull request here with auto-merge armed (`gh pr merge <n> --auto --squash`) and a milestone, which
  `Milestone` asks for: the `main` ruleset merges it once `Checks`, `Milestone` and `Targets` pass on an up-to-date
  branch, and the milestone's close publishes its Release (`RELEASE_CADENCE` is `milestone` here). `Targets`
  reapplies the branch to each repository in `ci.yml`'s `target` matrix and builds it, when the change touches what a
  reapply copies. Review the branch before the push.
- Don't arm auto-merge on a pull request that changes what runs outside the sandbox or decides what passes:
  `.claude/`, `.github/`, `factory/`, `personal/`, `plugins/`, `seed/`, `templates/`, `tests/`, `apply.sh`,
  `owned.txt`, `CLAUDE.md`, the `.slnx`, `global.json`, `NuGet.config`, `package.json`, `pnpm-lock.yaml`,
  `.editorconfig`, the linters' settings, or a `Directory.*.props` or `.targets`. No review gates the `main` ruleset,
  so leave it for the person to read and merge, and say so. When a later commit brings such a change to a pull request
  that's already armed, disarm it first (`gh pr merge <n> --disable-auto`).
- That review includes the Workshop's own reviewers, so a branch isn't judged only by the session that wrote it: follow
  `.claude/skills/branch-review/SKILL.md` yourself, starting its reviewers as it says, though its frontmatter leaves
  the skill to a person. Fix or answer each finding before the push.
- Triage an issue when it's created with `/triage`, by `factory/triage.md`: one triage label
  (`docs/agents/triage-labels.md`), `workshop` when it says what to change and how to tell it's done, whether or not
  it names a protected path (the Gate then holds the push for a person), `manual-run` only when a person chooses to
  write it by hand, and `needs-triage` otherwise.
- When working "the next open issue" by hand, take only one labelled `manual-run`, and skip one labelled `on-hold` or in
  the `Later` milestone: a person schedules those. `/workshop run` takes the ones labelled `workshop`. Take open `bug`
  issues first, oldest first, then the rest, oldest first.
- When work on an issue starts, assign it to the user (`gh issue edit <n> --add-assignee @me`) so it shows as in work.

## Agent skills

### Issue tracker

Issues are tracked in GitHub Issues on `mpaulosky/workshop`, through the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

The five triage roles map onto the Workshop's labels, as in the repositories it serves: `ready-for-agent` is `workshop`
and `ready-for-human` is `manual-run`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repository root. See `docs/agents/domain.md`.
