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
| `factory/tests/Workshop.Tests.Unit/` | The engine's tests |
| `.claude/agents/workshop-*.md` | The agents |
| `.claude/skills/workshop/`, `.claude/skills/triage/`, `.claude/skills/quality-review/` | The `/workshop` orchestrator, `/triage` and `/quality-review` |
| `factory/checks.sh` | The Checks, read from the repository's `.slnx` each run |
| `.github/workflows/release.yml`, `backfill-blog-posts.yml`, `codeql.yml`, `workshop-update.yml`, `.github/scripts/`, `.github/hooks/pre-push` | The CI process every repository runs the same: a Release and blog post per merge, CodeQL, a daily check that opens the reapply of a newer Workshop, and the hook that runs the Checks before a push. This repository runs them too |
| `seed/` | A repository's own parts, as a new one starts them: `config.json`, `triage.md`, `review.md`, its repository tests, a basic `CLAUDE.md`, `CONTEXT.md`, `docs/CODING_STANDARDS.md` and `.claude/rules/testing.md`, its `ci.yml` and `dependabot.yml`, and its linters' settings |
| `owned.txt`, `retired.txt` | The files `apply.sh` copies over a repository's on every apply, and the single files it once owned, which it removes |
| `ADOPTING.md` | How to apply the Workshop to a repository and keep it current |
| `apply.sh`, `reapply.sh` | Apply the Workshop to a repository, or bring one up to this version |
| `tests/apply.test.sh` | Their tests, on made-up repositories |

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
  `checks.sh` reads the solution's test projects each run: one that starts the AppHost or drives a browser is in the
  slow tier, and one that uses Testcontainers or the Playwright image needs Docker.
- `factory/workshop.json` records the version and commit applied. Only `apply.sh` writes it.

`apply.sh` ends by listing what's left for a person: commit the result, fill `humanPaths` and `factory/review.md`, run
`factory/checks.sh` once, and any labels it couldn't create. It creates the missing ones (`factory/labels.tsv`) on the
target's GitHub repository with `gh`, and never changes one that exists. Then the doctor (`factory/bin/doctor.cs`)
reports what the target still lacks, here and on GitHub; with `--setup-github` it first makes the GitHub settings it
can. Run it in the target until it finds nothing missing: `dotnet run factory/bin/doctor.cs [-- --fix]`.

## Building and testing

```bash
dotnet build Workshop.slnx
dotnet format Workshop.slnx --verify-no-changes
dotnet test --project factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj
tests/apply.test.sh          # apply.sh on made-up repositories; --full also runs their checks.sh (minutes)
```

## Changing the Workshop

The Workshop isn't applied to this repository: it has no `factory/config.json`, so `/workshop` doesn't run here. Its
safety rests on a job not changing the rules it's judged by (`gate.cs` runs the main checkout's `checks.sh`, not the
job's), and almost every change here touches the Gate, the agents or the Checks. A person makes them, on a branch:

1. Branch off `main` and make the change. Nothing in the engine, agents, skills or `owned.txt` files may name one
   repository; what one needs goes into its `factory/config.json` or `factory/review.md`.
2. Run the build, format check, engine tests and `tests/apply.test.sh` (above). `apply.test.sh` stands in for running
   the Workshop on itself: it applies it to made-up repositories.
3. Review the branch's diff, then push. With `git config core.hooksPath .github/hooks` set once per clone, the push
   runs `factory/checks.sh`. CI runs the build, format check, engine tests, lints and `tests/apply.test.sh --full`.
4. Merge the pull request. Unless its title carries `[skip-release]`, `release.yml` publishes a Release, and a blog
   pull request follows that merges itself.
5. When the change released a new tag, each repository's `workshop-update.yml` opens its reapply within a day, which
   merges itself once its checks pass. To do it sooner, start that workflow by hand, or check out the tag here and run
   `reapply.sh` on the repository (`ADOPTING.md`).

To try a change end to end before it's released, check out its branch here and `apply.sh` it to a throwaway
repository, or to a branch of a real one that you won't merge, and run a `/workshop` job there. `apply.sh` records
that checkout's `git describe` (such as `v0.2.4-3-gabc1234`) as the version, not a Release, so reapply a real tag
before merging anything built on it.

## Releases

Each merge to `main` publishes a Release, tagged `vX.Y.Z`, through the same `release.yml` the Workshop gives every
repository. A repository records the one it has applied.

<!-- The release workflow writes this table from PR titles, which Markdown lint can reject. -->
<!-- markdownlint-disable -->
<!-- RELEASES_START -->

| Version | Date | Title | Blog post |
| ------- | ---- | ----- | --------- |
| [v0.2.45](https://github.com/mpaulosky/workshop/releases/tag/v0.2.45) | 2026-12-14 | feat(gate): Keep every gate run's report and name its failures in the history | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-102-feat-gate-keep-every-gate-run-s-report-and-name-its-failures-in-the-history.md) |
| [v0.2.44](https://github.com/mpaulosky/workshop/releases/tag/v0.2.44) | 2026-12-13 | feat(routing): Add the UX and UI reviewers when a branch touches a uiPaths file | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-100-feat-routing-add-the-ux-and-ui-reviewers-when-a-branch-touches-a-uipaths-file.md) |
| [v0.2.43](https://github.com/mpaulosky/workshop/releases/tag/v0.2.43) | 2026-12-13 | feat(approve): List an escalation's open risks apart from its follow-ups | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-98-feat-approve-list-an-escalation-s-open-risks-apart-from-its-follow-ups.md) |
| [v0.2.42](https://github.com/mpaulosky/workshop/releases/tag/v0.2.42) | 2026-12-13 | feat(review): Check each fake's ignored inputs and each guarded call's caller in the code review | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-96-feat-review-check-each-fake-s-ignored-inputs-and-each-guarded-call-s-caller-in-the-code-review.md) |
| [v0.2.41](https://github.com/mpaulosky/workshop/releases/tag/v0.2.41) | 2026-12-13 | fix(tests): Keep a Release tag on HEAD from failing apply.test.sh's version tests | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-94-fix-tests-keep-a-release-tag-on-head-from-failing-apply-test-sh-s-version-tests.md) |
| [v0.2.40](https://github.com/mpaulosky/workshop/releases/tag/v0.2.40) | 2026-12-13 | feat(route): Add the security reviewer when a branch touches a person-only file, and keep each intake answer | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-90-feat-route-add-the-security-reviewer-when-a-branch-touches-a-person-only-file-and-keep-each-intake-answer.md) |
| [v0.2.39](https://github.com/mpaulosky/workshop/releases/tag/v0.2.39) | 2026-12-13 | feat(intake): Check that the scope meets the issue's own reason, and rate access code high whatever its kind | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-92-feat-intake-check-that-the-scope-meets-the-issue-s-own-reason-and-rate-access-code-high-whatever-its-kind.md) |
| [v0.2.38](https://github.com/mpaulosky/workshop/releases/tag/v0.2.38) | 2026-12-13 | feat(approve): Judge a spec-cited dispute on the finding, and block on an advisory that is really a gap | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-89-feat-approve-judge-a-spec-cited-dispute-on-the-finding-and-block-on-an-advisory-that-is-really-a-gap.md) |
| [v0.2.37](https://github.com/mpaulosky/workshop/releases/tag/v0.2.37) | 2026-12-13 | feat(review): Grade a security weakness by what it allows, and check that access fails closed | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-87-feat-review-grade-a-security-weakness-by-what-it-allows-and-check-that-access-fails-closed.md) |
| [v0.2.36](https://github.com/mpaulosky/workshop/releases/tag/v0.2.36) | 2026-12-13 | feat(skills): Add /quality-review to review one pipeline step at a time | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-13-pr-85-feat-skills-add-quality-review-to-review-one-pipeline-step-at-a-time.md) |

<!-- RELEASES_END -->
<!-- markdownlint-enable -->

[All releases →](https://github.com/mpaulosky/workshop/releases)
