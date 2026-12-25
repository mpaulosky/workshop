# CLAUDE.md

<!-- Seeded by mpaulosky/workshop's apply.sh, and this repository's to edit: replace each comment with what holds
     here. -->

<!-- One paragraph: what this repository is, who uses the app and what it does. -->

@CONTEXT.md

## Standards

Coding rules live in `.claude/rules/` and load when you work on matching files. `docs/CODING_STANDARDS.md` indexes them
for people. `.editorconfig` wins on formatting and naming.

<!-- Rules every change must keep that no file in .claude/rules/ covers: security boundaries, outside services and what
     they may change, where credentials come from. -->

## Commands

```bash
/workshop run                                           # in Claude Code: work the queue of issues labelled workshop
/workshop retro                                         # in Claude Code: count how the jobs went, suggest changes
/triage <issue>                                         # in Claude Code: propose splits, labels and blockers
factory/checks.sh                                       # every lint, build and fast test; what "ready to push" means
factory/checks.sh --merge                               # adds the slow tier
dotnet run --no-launch-profile factory/bin/job.cs -- list  # the Workshop's jobs
dotnet run --no-launch-profile factory/bin/dashboard.cs -- --serve --open  # the board of jobs, in the browser
```

<!-- This repository's own commands: run the app, one test project, lint a file. -->

## Gotchas

<!-- What trips up a change here: setup a test needs, a tool that must be on PATH, a file that's generated. -->

## The Workshop

`factory/` holds the Workshop, applied from `mpaulosky/workshop` (`factory/workshop.json` names the version), and
`factory/CLAUDE.md` describes each script. Change its engine, agents, skills and `checks.sh` there and run its
`reapply.sh` here, never by hand here: the next apply overwrites them. This repository's own parts are this file,
`CONTEXT.md`, `docs/CODING_STANDARDS.md`, `.claude/rules/`, `factory/config.json`, `factory/triage.md`,
`factory/review.md` (what the agents check in this app) and `factory/tests/Workshop.Tests.Repository/Config/`.

## Git workflow

- Every change starts from an issue. Branches are `feature/{issue}-{slug}` or `fix/{issue}-{slug}`.
- A Workshop job changes a protected path (`protectedPaths` in `factory/config.json`) only when an author with write
  access names the file in the issue body. A person reads the diff before anything is pushed only where
  `personReviewsProtected` in `factory/config.json` is `true`, as it is when left out; with `false`, the reviewers and
  the approver judge it instead (`factory/triage.md`). A reapply of the Workshop is worked outside the pipeline
  (`factory/docs/workshop.md`).
- Pull requests target `main` and include tests for what they change.
- Commit subjects are `<type>(<scope>): <Summary>`, for example `feat(orders): Add Order search`.
