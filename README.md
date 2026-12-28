# Workshop

The Workshop is a software factory for a GitHub repository: it takes an issue labelled `workshop` through Intake, Spec,
Build, Gate, Review and Approve to a merged pull request, with Claude Code agents doing the work and scripts holding the
line. `factory/docs/workshop.md` describes how it works.

It came out of [mpaulosky/Auth0-Management](https://github.com/mpaulosky/Auth0-Management), whose history it carries.
Issue numbers in old commit messages point there.

## What's here

| Path | What it is |
| --- | --- |
| `factory/src/Workshop/` | The engine: jobs, the Gate, routing, costs and the dashboard |
| `factory/bin/` | The scripts each step runs (`job.cs`, `gate.cs`, `route.cs` and the rest) |
| `factory/docs/workshop.md` | How the Workshop works: its pipeline, its agents and the decisions behind them. `apply.sh` copies it over every repository's on every apply, since `owned.txt` lists `factory/docs/` |
| `factory/tests/Workshop.Tests.Unit/` | The engine's tests |
| `factory/tests/Workshop.Tests.Repository/` | The tests of the agents, skills and hooks, copied to each repository; this checkout builds them with its own project and `RepositoryRoot`, skipping those that need a repository's `factory/config.json` |
| `.claude/agents/workshop-*.md` | The agents |
| `.claude/skills/workshop/`, `.claude/skills/triage/`, `.claude/skills/quality-review/`, `.claude/skills/branch-review/`, `.claude/skills/verify/` | The `/workshop` orchestrator, `/triage`, `/quality-review`, `/branch-review` and `/verify`, which runs the checks and the app for real |
| `factory/checks.sh`, `factory/install-chromium.sh` | The Checks, read from the repository's `.slnx` each run, and the step that installs Playwright's Chromium for its browser tests |
| `.github/workflows/release.yml`, `backfill-blog-posts.yml`, `codeql.yml`, `workshop-update.yml`, `.github/scripts/`, `.github/hooks/pre-push` | The CI process every repository runs the same: a Release and blog post per merge, CodeQL, a daily check that opens the reapply of a newer Workshop, and the hook that runs the Checks before a push. This repository runs them too |
| `seed/` | A repository's own parts, as a new one starts them: `config.json`, `triage.md`, `review.md`, its repository tests, a basic `CLAUDE.md`, `CONTEXT.md`, `docs/CODING_STANDARDS.md` and `.claude/rules/testing.md`, its `dependabot.yml`, and its linters' settings |
| `factory/config.json`, `factory/triage.md`, `factory/review.md` | This repository's own Workshop settings, triage rules and review rules. `apply.sh` doesn't copy them to other repositories: they are to this repository what a repository's own files from `seed/` are to it |
| `docs/agents/` | The notes the engineering skills read here: `issue-tracker.md`, `triage-labels.md` and `domain.md` |
| `docs/blogs/` | The release blog posts, one per merge, which the release workflow writes; nobody edits them by hand |
| `templates/` | Owned files this repository runs its own way, copied to the same path in a repository on every apply: the `ci.yml` every repository's Checks run, which reads what each one needs from the `ci` section of its `factory/config.json` |
| `owned.txt`, `retired.txt` | The files `apply.sh` copies over a repository's on every apply, and the single files it once owned, which it removes |
| `ADOPTING.md` | How to apply the Workshop to a repository and keep it current |
| `apply.sh`, `reapply.sh` | Apply the Workshop to a repository, or bring one up to this version |
| `tests/apply.test.sh` | Their tests, on made-up repositories |
| `tests/release.test.sh` | Tests the release cadence: `release.yml`'s and the Checks' steps on stand-ins for `gh`, and the blog post |
| `tests/target.sh` | Reapplies this clone to a real repository that applies the Workshop and builds it, with its repository tests |
| `tests/reapplied.sh` | Says whether a change touches what a reapply copies, so CI builds the targets only then |
| `.claude-plugin/marketplace.json`, `plugins/dotnet/` | The Workshop's plugin marketplace and its `dotnet` plugin: the .NET skills every project uses, installed into `~/.claude`, never applied to a repository |
| `personal/` | The person's own Claude Code controls (the global `CLAUDE.md` and the settings every machine shares) and `install.sh`, which puts them into `~/.claude` |
| `tests/personal.test.sh` | Tests `personal/install.sh` on a made-up home folder |

## Applying it to a repository

The whole process, including what a person fills in and sets up afterwards, is in [ADOPTING.md](ADOPTING.md). In short:

From a clone of this repository, with the target on a branch and its tree clean. `--version` runs that Release from a
temporary worktree, so the clone's own checkout never moves:

```bash
tag=$(gh release view --repo mpaulosky/workshop --json tagName -q .tagName)   # the latest Release
~/github/workshop/apply.sh --version "$tag" --dry-run ~/github/MyRepo       # what it would do
~/github/workshop/apply.sh --version "$tag" --setup-github ~/github/MyRepo  # do it, then review and commit
~/github/workshop/reapply.sh --version <newer tag> ~/github/MyRepo          # later: bring it up to a newer one
```

- The files in `owned.txt` are the same bytes in every repository: `apply.sh` copies them over the target's and removes
  the ones the Workshop no longer has. Change them here, not there.
- The files in `seed/` are written only where the target has none, so the target's edits stay. `factory/review.md`
  holds what the agents check in that one app: its out-of-scope requests, security rules, preview host and styling.
- What's specific to the target comes from its one `.slnx` (name another with `--solution`): the Gate's code and test
  folders (a project whose name contains `Test` is on the test side), and the solution file, which it protects.
  `checks.sh` reads the solution's test projects each run, each one MSBuild calls a test project (`IsTestProject` or
  `IsTestingPlatformApplication` is `true`) whatever its name: one that starts the AppHost or drives a browser is in
  the slow tier, and one that uses Testcontainers or the Playwright image needs Docker.
- `factory/workshop.json` records the version and commit applied, and `owned.txt`'s lines, which the Gate's line rule
  leaves out. Only `apply.sh` writes it.

`apply.sh` ends by listing what's left for a person: commit the result, fill `humanPaths` and `factory/review.md`, run
`factory/checks.sh` once, and any labels it couldn't create. It creates the missing ones (`factory/labels.tsv`) on the
target's GitHub repository with `gh`, and never changes one that exists. Then the doctor (`factory/bin/doctor.cs`)
reports what the target still lacks, here and on GitHub; with `--setup-github` it first makes the GitHub settings it
can. Run it in the target until it finds nothing missing:
`dotnet run --no-launch-profile factory/bin/doctor.cs [-- --fix]`.

## Building and testing

```bash
dotnet build Workshop.slnx
dotnet format Workshop.slnx --verify-no-changes
dotnet test --project factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj
dotnet test --project factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj
tests/apply.test.sh          # apply.sh on made-up repositories; --full also runs their checks.sh (minutes)
tests/release.test.sh        # the release cadence's workflow steps and blog post
tests/personal.test.sh       # personal/install.sh on a made-up home folder
```

## Your own Claude Code controls

What applies to a repository lives in its `.claude/` and arrives with `apply.sh`. What applies to you in every
project lives here too, and goes into `~/.claude` instead:

```bash
personal/install.sh --dry-run   # what it would copy, merge and install
personal/install.sh             # after reading what changed under personal/
```

The install is the gate for code that runs on your machine outside the sandbox: pull requests here merge themselves
once the checks pass, so read what changed under `personal/` and the pin before you run it. Nothing GitHub enforces
stands in for that read, since every pull request here is opened under your own account.

It copies the global `CLAUDE.md` into `~/.claude`, merges `personal/settings.json` into `~/.claude/settings.json` (the
machine's own values win, so paths, endpoints and sandbox grants stay local, and the shared settings grant nothing in
the sandbox), and installs the `dotnet` plugin. It copies rather than links: a sandboxed command can write this
checkout, so a change here reaches `~/.claude` only when you run the install. Change these files here, never in
`~/.claude`.

The shared settings also tell auto mode what you trust (`autoMode`): the GitHub repositories, and opening a pull
request with auto-merge armed, each only in the Workshop and the repositories in `ci.yml`'s `target` matrix, whose
`main` ruleset gates the merge. Each list keeps `"$defaults"`, since a list without it replaces Anthropic's rules. A
merge that skips the ruleset, a change to a ruleset, copying code between repositories, and auto-merge for a pull
request that changes what runs outside the sandbox or decides what passes (the paths `personal/settings.json` lists,
which no review gates), or a push of such a change to an armed one, stay things auto mode asks about. Add a
repository to both lists when the Workshop is applied to it.

The plugin comes from this repository's marketplace at the release `personal/settings.json` pins, never from `main`,
so a merge here reaches no machine until the pin moves to a release that carries it and you run the install. To
install the plugin alone, at that release:

```text
/plugin marketplace add mpaulosky/workshop#v0.3.8
/plugin install dotnet@workshop
```

## Changing the Workshop

The Workshop works this repository's own issues too (`factory/config.json`, `factory/triage.md`, `factory/review.md`),
but isn't applied to it: there's no `factory/workshop.json`, so nothing reapplies the Workshop onto itself. Its safety
rests on a job not changing the rules it's judged by (`gate.cs` runs the main checkout's `checks.sh`, not the job's),
and almost every change here touches the Gate, the agents or the Checks, which `protectedPaths` covers. So:

- An issue is labelled `workshop` with the open release milestone whether or not it names a protected path, and
  `/workshop run` here carries it to a merged pull request like any app's.
- A person adds the label, with one exception: while the repository variable `TRIAGE_QUEUES` is `true`,
  `.github/workflows/triage.yml` adds `workshop` by itself to a new issue whose author has write access and that it
  finds clean, after its blockers and its milestone (`factory/docs/workshop.md`, "The triage proposal"). With the
  variable unset or any other value, only a person adds it.
- When the job changes a protected path, the Workshop builds it and, once the Gate passes, pushes it: this
  repository's `factory/config.json` sets `personReviewsProtected` to `false`, so no person reads the change before
  the push. The reviewers, always with the security reviewer, and the approver judge it, and CI and the `main` ruleset
  gate the merge. A change to the hooks, the settings, the workflows, `personal/` or `factory/checks.sh`
  (`humanPaths`) doesn't stop at Approve for a person either. An issue whose author has write access needn't name each
  protected file, since `gate.jobsMayAddFiles` is `true` here: a job adds the ones its work needs. It still has to name
  `.claude/settings.json`, `.claude/settings.local.json`, `personal/settings.json`, `factory/config.json`,
  `factory/workshop.json` and any file under `.claude/hooks/`, `.github/hooks/` or `.github/workflows/`. A manual Job
  still merges only on a person's go-ahead.
- `manual-run` is for work a person chooses to write by hand, on a branch as below or with `/workshop manual <n>`.

The Gate needs `mpaulosky/workshop` in the person's `WORKSHOP_TRUSTED_REPOSITORIES`, and a baseline test count recorded
once on a clean `main` (`dotnet run --no-launch-profile factory/bin/gate.cs -- --baseline`). Without the repository
in that variable the Gate refuses every job, `job.cs` refuses every call to GitHub, though its commands that make
none, such as `stop` and `list`, still work, and `clean.cs` keeps every branch and worktree.

A person's change, on a branch:

1. Branch off `main` and make the change. Nothing in the engine, agents, skills or `owned.txt` files may name one
   repository; what one needs goes into its `factory/config.json` or `factory/review.md`.
2. Run the build, format check, engine tests, `tests/apply.test.sh` and `tests/release.test.sh` (above).
   `apply.test.sh` stands in for running the Workshop on itself: it applies it to made-up repositories.
3. Review the branch's diff, then push. With `git config core.hooksPath .github/hooks` set once per clone, the push
   runs `factory/checks.sh`. CI runs the build, format check, engine tests, lints, `tests/apply.test.sh --full` and `tests/release.test.sh`.
   When the branch changes what a reapply copies (the engine, an owned file, `owned.txt`, the templates or the
   scripts), CI's `Targets` check also runs `tests/target.sh` on each repository in `ci.yml`'s `target` matrix, so a
   rename one of them uses fails here, naming the repository and the file, and not in its reapply. Fix the target
   first, or keep the old name. Add a repository to that matrix when it applies the Workshop.
4. Set the pull request's milestone, which the `Milestone` check asks for, and merge it. The Workshop releases when a milestone
   closes (the `RELEASE_CADENCE` variable, `ADOPTING.md`): `release.yml` then publishes one Release of every pull
   request merged since the last, unless its title carries `[skip-release]`, and a blog pull request follows that
   merges itself. A hotfix goes out at once with `gh workflow run release.yml --ref main -f pr_number=<n>`.
5. When the change released a new tag, each repository's `workshop-update.yml` opens its reapply within a day, which
   merges itself once its checks pass. To do it sooner, start that workflow by hand, or check out the tag here and run
   `reapply.sh` on the repository (`ADOPTING.md`).

To try a change end to end before it's released, check out its branch here and `apply.sh` it to a throwaway
repository, or to a branch of a real one that you won't merge, and run a `/workshop` job there. `apply.sh` records
that checkout's `git describe` (such as `v0.2.4-3-gabc1234`) as the version, not a Release, so reapply a real tag
before merging anything built on it.

## Releases

Each milestone's close publishes a Release, tagged `vX.Y.Z`, through the same `release.yml` the Workshop gives every
repository, where a repository without `RELEASE_CADENCE` set releases on each merge. A repository records the one it
has applied.

<!-- The release workflow writes this table from PR titles, which Markdown lint can reject. -->
<!-- markdownlint-disable -->
<!-- RELEASES_START -->

| Version | Date | Title | Blog post |
| ------- | ---- | ----- | --------- |
| [v0.3.13](https://github.com/mpaulosky/workshop/releases/tag/v0.3.13) | 2026-12-21 | Release v0.3.13: v0.3.13 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-21-pr-293-release-v0-3-13-v0-3-13.md) |
| [v0.3.12](https://github.com/mpaulosky/workshop/releases/tag/v0.3.12) | 2026-12-20 | Release v0.3.12: V0.3.11 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-20-pr-289-release-v0-3-12-v0-3-11.md) |
| [v0.3.11](https://github.com/mpaulosky/workshop/releases/tag/v0.3.11) | 2026-12-20 | Release v0.3.11: Release v0.3.11 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-20-pr-281-release-v0-3-11-release-v0-3-11.md) |
| [v0.3.10](https://github.com/mpaulosky/workshop/releases/tag/v0.3.10) | 2026-12-20 | Release v0.3.10: Release v0.3.10 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-20-pr-278-release-v0-3-10-release-v0-3-10.md) |
| [v0.3.9](https://github.com/mpaulosky/workshop/releases/tag/v0.3.9) | 2026-12-20 | Release v0.3.9: Release v0.3.9 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-20-pr-271-release-v0-3-9-release-v0-3-9.md) |
| [v0.3.8](https://github.com/mpaulosky/workshop/releases/tag/v0.3.8) | 2026-12-20 | Release v0.3.8: Release v0.3.8 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-20-pr-268-release-v0-3-8-release-v0-3-8.md) |
| [v0.3.7](https://github.com/mpaulosky/workshop/releases/tag/v0.3.7) | 2026-12-18 | Release v0.3.7: Release v0.3.7 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-18-pr-262-release-v0-3-7-release-v0-3-7.md) |
| [v0.3.6](https://github.com/mpaulosky/workshop/releases/tag/v0.3.6) | 2026-12-18 | Release v0.3.6: Release v0.3.6 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-18-pr-255-release-v0-3-6-release-v0-3-6.md) |
| [v0.3.5](https://github.com/mpaulosky/workshop/releases/tag/v0.3.5) | 2026-12-17 | Release v0.3.5: Release v0.3.5 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-17-pr-250-release-v0-3-5-release-v0-3-5.md) |
| [v0.3.4](https://github.com/mpaulosky/workshop/releases/tag/v0.3.4) | 2026-12-17 | Release v0.3.4: Release v0.3.4 | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-17-pr-243-release-v0-3-4-release-v0-3-4.md) |

<!-- RELEASES_END -->
<!-- markdownlint-enable -->

[All releases →](https://github.com/mpaulosky/workshop/releases)
