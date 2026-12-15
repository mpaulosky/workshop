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
| `.claude/skills/workshop/`, `.claude/skills/triage/`, `.claude/skills/quality-review/`, `.claude/skills/branch-review/` | The `/workshop` orchestrator, `/triage`, `/quality-review` and `/branch-review` |
| `factory/checks.sh` | The Checks, read from the repository's `.slnx` each run |
| `.github/workflows/release.yml`, `backfill-blog-posts.yml`, `codeql.yml`, `workshop-update.yml`, `.github/scripts/`, `.github/hooks/pre-push` | The CI process every repository runs the same: a Release and blog post per merge, CodeQL, a daily check that opens the reapply of a newer Workshop, and the hook that runs the Checks before a push. This repository runs them too |
| `seed/` | A repository's own parts, as a new one starts them: `config.json`, `triage.md`, `review.md`, its repository tests, a basic `CLAUDE.md`, `CONTEXT.md`, `docs/CODING_STANDARDS.md` and `.claude/rules/testing.md`, its `dependabot.yml`, and its linters' settings |
| `templates/` | Owned files this repository runs its own way, copied to the same path in a repository on every apply: the `ci.yml` every repository's Checks run, which reads what each one needs from the `ci` section of its `factory/config.json` |
| `owned.txt`, `retired.txt` | The files `apply.sh` copies over a repository's on every apply, and the single files it once owned, which it removes |
| `ADOPTING.md` | How to apply the Workshop to a repository and keep it current |
| `apply.sh`, `reapply.sh` | Apply the Workshop to a repository, or bring one up to this version |
| `tests/apply.test.sh` | Their tests, on made-up repositories |
| `tests/release.test.sh` | Tests the release cadence: `release.yml`'s and the Checks' steps on stand-ins for `gh`, and the blog post |
| `tests/target.sh` | Reapplies this clone to a real repository that applies the Workshop and builds it, with its repository tests |
| `tests/reapplied.sh` | Says whether a change touches what a reapply copies, so CI builds the targets only then |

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
- `factory/workshop.json` records the version and commit applied, and `owned.txt`'s lines, which the Gate's line rule
  leaves out. Only `apply.sh` writes it.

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
tests/release.test.sh        # the release cadence's workflow steps and blog post
```

## Changing the Workshop

The Workshop isn't applied to this repository: it has no `factory/config.json`, so `/workshop` doesn't run here. Its
safety rests on a job not changing the rules it's judged by (`gate.cs` runs the main checkout's `checks.sh`, not the
job's), and almost every change here touches the Gate, the agents or the Checks. A person makes them, on a branch:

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
4. Set the pull request's milestone, which `Checks` asks for, and merge it. The Workshop releases when a milestone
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
| [v0.2.66](https://github.com/mpaulosky/workshop/releases/tag/v0.2.66) | 2026-12-15 | feat(triage): Mark comments from people without write access in the proposal | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-15-pr-162-feat-triage-mark-comments-from-people-without-write-access-in-the-proposal.md) |
| [v0.2.65](https://github.com/mpaulosky/workshop/releases/tag/v0.2.65) | 2026-12-15 | feat(workshop): Trust issue comments only from people with write access | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-15-pr-159-feat-workshop-trust-issue-comments-only-from-people-with-write-access.md) |
| [v0.2.64](https://github.com/mpaulosky/workshop/releases/tag/v0.2.64) | 2026-12-15 | feat(workshop): Trust protected files only from an author with write access | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-15-pr-156-feat-workshop-trust-protected-files-only-from-an-author-with-write-access.md) |
| [v0.2.63](https://github.com/mpaulosky/workshop/releases/tag/v0.2.63) | 2026-12-15 | feat(workshop): Build protected changes with a person's review before the push | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-15-pr-153-feat-workshop-build-protected-changes-with-a-person-s-review-before-the-push.md) |
| [v0.2.62](https://github.com/mpaulosky/workshop/releases/tag/v0.2.62) | 2026-12-14 | fix(shoot): Answer Blazor's hot-reload settings fetch, so each shot reaches network idle | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-150-fix-shoot-answer-blazor-s-hot-reload-settings-fetch-so-each-shot-reaches-network-idle.md) |
| [v0.2.61](https://github.com/mpaulosky/workshop/releases/tag/v0.2.61) | 2026-12-14 | feat(ci): Build each target with the branch's Workshop before a Release | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-149-feat-ci-build-each-target-with-the-branch-s-workshop-before-a-release.md) |
| [v0.2.60](https://github.com/mpaulosky/workshop/releases/tag/v0.2.60) | 2026-12-14 | feat(workshop): Keep a go-ahead until the job escalates again, so a failed check doesn't need a second one | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-147-feat-workshop-keep-a-go-ahead-until-the-job-escalates-again-so-a-failed-check-doesn-t-need-a-second-one.md) |
| [v0.2.59](https://github.com/mpaulosky/workshop/releases/tag/v0.2.59) | 2026-12-14 | fix(gate): Give each target's tool manifest ReportGenerator, and name it when Gate.NoCoverage is missing it | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-145-fix-gate-give-each-target-s-tool-manifest-reportgenerator-and-name-it-when-gate-nocoverage-is-missing-it.md) |
| [v0.2.58](https://github.com/mpaulosky/workshop/releases/tag/v0.2.58) | 2026-12-14 | feat(ci): Own each repository's ci.yml from templates/, configured by factory/config.json's ci section | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-142-feat-ci-own-each-repository-s-ci-yml-from-templates-configured-by-factory-config-json-s-ci-section.md) |
| [v0.2.57](https://github.com/mpaulosky/workshop/releases/tag/v0.2.57) | 2026-12-14 | fix(ci): Count docs/README.md as a release's own file, so a release blog PR runs only the lints | [Post](https://github.com/mpaulosky/workshop/blob/main/docs/blogs/2026-12-14-pr-133-fix-ci-count-docs-readme-md-as-a-release-s-own-file-so-a-release-blog-pr-runs-only-the-lints.md) |

<!-- RELEASES_END -->
<!-- markdownlint-enable -->

[All releases →](https://github.com/mpaulosky/workshop/releases)
