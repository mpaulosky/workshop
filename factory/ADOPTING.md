# Adopting the Workshop in another repository

The Workshop was built for the Auth0 Management App, so it isn't a drop-in. Its pipeline, scripts and most agents carry
over unchanged; about a fifth of it assumes this app and has to be rewritten for the new one. This guide says which is
which, and works through a first port to [`mpaulosky/Articles`](https://github.com/mpaulosky/Articles) as the example.

It fits best in a .NET repository with source in `src/`, tests in `tests/` on Microsoft.Testing.Platform, and the
CI Baseline (`repo-ci-baseline`). Other repositories can use it too, at the cost of more of the changes in step 3.

Each repository gets its own copy, and copies drift apart. When you improve the Workshop in one, port the change to the
others by hand.

## 1. What you need

- Claude Code, the .NET SDK the target's `global.json` names (the scripts are C# file-based apps, whatever the target's
  language), `git`, and `gh` signed in with write access to the target.
- Admin access to the target on GitHub, for labels and branch protection.

## 2. Copy the files

From this repository's root, into a clean branch of the target (`feature/<issue>-adopt-workshop`):

| Copy | What it is |
| --- | --- |
| `factory/bin/`, `factory/src/`, `factory/tests/Workshop.Tests.Unit/` | The engine: the scripts, the `Workshop` library and its tests, the same bytes in every repository |
| `factory/tests/Workshop.Tests.Repository/` | Only as a starting point: tests of this repository's own config, agents, skills and hooks, which the target rewrites for its own |
| `factory/config.json`, `factory/triage.md`, `factory/CLAUDE.md`, `factory/ADOPTING.md` | Settings, triage rules, notes |
| `factory/checks.sh` | Only as a starting point: step 3 rewrites it |
| `.claude/agents/workshop-*.md` | The eight agents |
| `.claude/skills/workshop/`, `.claude/skills/triage/` | `/workshop` and `/triage` |
| `.github/hooks/pre-push` | Only if the target has no hook of its own |

Don't copy `factory/jobs/` (every job's state, ignored by git) or `factory/TestResults/`. Add both to the target's
`.gitignore`, with `.worktrees/`.

The Workshop's projects build under the target's root `Directory.Build.props`, `Directory.Packages.props` and
`.editorconfig`. Build them once before anything else:

```bash
dotnet test --project factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj
dotnet test --project factory/tests/Workshop.Tests.Repository/Workshop.Tests.Repository.csproj
```

Fix what that turns up in the target, not in the Workshop's code:

- **Package versions.** With Central Package Management, add `FluentAssertions`,
  `Microsoft.Testing.Extensions.CodeCoverage`, `NSubstitute`, `xunit.v3.mtp-v2` and `Microsoft.Playwright` (for
  `shoot.cs`) to `Directory.Packages.props`.
- **File headers.** The engine's files carry one header in every repository, with `Solution Name : Workshop`. If the
  target's `.editorconfig` sets a `file_header_template`, copy this repository's three `factory/**` sections into it as
  they are, so the files stay the same bytes.
- **The solution.** Add the three projects under a `/factory/` folder, so the IDE and `dotnet build` see them.
- **The repository's tests.** `Workshop.Tests.Repository` checks this repository's files: its human paths, its agents'
  wording, its secret-listing hook. Change or delete each test that doesn't hold for the target, and add the target's
  own. Never change `Workshop.Tests.Unit` to make it pass: a failure there is a difference that belongs in config.

The engine's unit tests never call git, GitHub or the target's code, so they pass before anything else is set up.

## 3. Change what assumes this app

| Part | What it assumes | What to do |
| --- | --- | --- |
| `factory/checks.sh` | This solution, pnpm, Aspire, Docker E2E tests, and its two slow test projects | Rewrite it. See the contract below. |
| `factory/config.json` `gate` | Code in `src/`, tests in `tests/`, lines of 120 columns | Set `codeFolders`, `testFolders` (each ending in `/`) and `maxLineWidth` when the target differs; leave `gate` out otherwise. |
| `factory/config.json` `labels.exclusive` | None | List labels that keep an issue out of the queue even with `workshop` on it, such as another tool's. |
| `factory/config.json` `protectedPaths` | This repository's build and CI files | List the target's: `factory/**`, `.claude/**`, `.github/**`, `global.json`, `.editorconfig`, `Directory.*.props` and anything else only a person changes. |
| `factory/config.json` `humanPaths` | This app's sign-in and Admin code | List the target's security-critical files. Start small: every match escalates its job. |
| `factory/config.json` `browser.palettes` | This app's Palettes | At least one name: the target's Palettes, or a single one if it has none. |
| `factory/config.json` `browser.preview` | A preview host at `preview/UI.Preview`, pages under `src/UI/`, feature slices under `src/UI/Components/Features/`, alerts on `/admin/users` | Set the target's `project`, `pagesFolder`, `featuresFolder` and `alertRoutes`, or leave `preview` out: `shoot.cs` then prints `NONE`, and `/workshop` skips the UX reviewer. |
| `factory/config.json` `dashboard.port` | 5090 | A port no other repository's board uses, so both boards can run at once. |
| `workshop-reviewer-security.md` | Auth0, the Admin policy, the Management API token | Rewrite its checklist for the target's sign-in, authorization and secrets. |
| `workshop-reviewer-ui.md`, `workshop-reviewer-ux.md` | Theme, Palette, the Users and Roles pages | Rewrite them for the target's UI, or turn them off (below). |
| `.claude/skills/workshop/SKILL.md` step 7.4.4 | The CI Baseline's Release workflow, which opens a release blog pull request after each merge | Keep it with the CI Baseline; otherwise delete the wait. |

### What `checks.sh` must do

The Gate runs the **main checkout's** `factory/checks.sh`, never the job's, so a job can't weaken its own checks. It
reads four things from it:

1. `factory/checks.sh --in <dir>` checks the tree at `<dir>`; `--merge` adds the slow tier. Exit non-zero on any
   failure.
2. Its output holds each test project's `total: <n>` line, as Microsoft.Testing.Platform prints it. The Gate adds
   them up and fails a job that runs fewer tests than `main` did.
3. It writes the merged line coverage to `<dir>/TestResults/coverage/Cobertura.xml` (ReportGenerator's `Cobertura`
   report type). The Gate fails a changed file in `gate.codeFolders` under 80% and a run that writes no report. These
   two `TestResults/` paths are fixed: they're `checks.sh`'s contract with the Gate, not settings.
4. Optionally, `<dir>/TestResults/summary.md`, which the Gate copies to `gate.md`. `summary.cs` writes one from
   `steps.tsv` and the `.trx` reports; see how this repository's `checks.sh` calls it from its `EXIT` trap.

A target with a gate script of its own can keep it: make `checks.sh` set up `--in` and coverage, then call it.

### Turning the browser reviews off

Without a preview host (the app with made-up users and data, signing in whoever asks, on loopback only), `shoot.cs` and
the UX reviewer have nothing to run. Until the target has one, leave `browser.preview` out and keep them out of the
pipeline:

- In `workshop-intake.md`, say the target has no `ui` Surface, so intake never flags it. `route.cs` then never names the
  UI or UX reviewer, and the code reviewer still reads every change to a page.
- Leave `routing.ui` and `routing.ux` in `factory/config.json`: `WorkshopConfig` requires them.

## 4. Set up GitHub

1. **Labels**, which `job.cs` adds and removes:

   ```bash
   for label in workshop workshop:in-progress workshop:needs-info workshop:needs-human manual-run; do
     gh label create "$label" --force
   done
   ```

   Their names are `labels` in `factory/config.json`; change both together.
2. **Branch protection on `main`**: pull requests only, with CI's checks required. `job.cs merge` merges only once every
   check on the pull request's head has passed, but without protection nothing stops a person's push.
3. **Squash merging** allowed, since `job.cs merge` squash-merges.
4. **The pre-push hook**: `git config core.hooksPath .github/hooks`. `gate.cs` pushes through it, so the hook must
   pass a branch the Gate has just passed.

## 5. Check the port

1. `factory/checks.sh` and `factory/checks.sh --merge` pass on `main`.
2. `dotnet run factory/bin/gate.cs -- --baseline` on a clean `main` records a test count above zero. Zero means the
   `total:` lines are missing from `checks.sh`'s output.
3. `dotnet run factory/bin/job.cs -- list` and `job.cs -- queue` run without a refusal.
4. Merge the port by hand, as a person's change: every file in it is protected.
5. File a small, low-risk issue (a test-fix or a refactor), run `/triage <issue>` to label it, then `/workshop run`.
   Watch it all the way to Merged before queueing anything larger, then run `/workshop retro` after a few jobs.

## The Articles port

What Articles has in place of each part, as found on 2026-12-11:

| Part | Articles | What the port needs |
| --- | --- | --- |
| Layout | `src/`, `tests/`, Microsoft.Testing.Platform, .NET 11 SDK | Nothing: the Gate's folders and test count fit. |
| Checks | `scripts/gate.sh`: lints, the local-review check, build, and each test project `discover_tests.py` finds | A `factory/checks.sh` that takes `--in` and `--merge`, calls `gate.sh`, and writes `TestResults/coverage/Cobertura.xml`, which `gate.sh` doesn't. |
| The pre-push hook | Runs `gate.sh`, which refuses a push whose diff has no passing `/pre-push-review` record | `gate.cs`'s push goes through it, and no such record exists for a job. Sandcastle's sandboxes set `GATE_SKIP_REVIEW=1` because their reviewer stands in; the Workshop's reviewers do the same, so start `/workshop run` from a shell with `GATE_SKIP_REVIEW=1` set. |
| Other agents | Sandcastle (`.sandcastle/`) builds the issues labelled `Sandcastle` (or `Sandcastle:local`) on its own | Give an issue to one of them, never both: never label an issue both `workshop` and `Sandcastle`. |
| Labels | Its own triage labels (`needs-triage`, `ready-for-agent`, ...), none of the Workshop's | Create the five in step 4. |
| Branch protection | None on `main` | Turn it on (step 4). |
| Releases | The CI Baseline's Release workflow, whose blog pull request is titled `docs: Add release blog for PR #<n> [skip-release]` | Keep step 7.4.4. When one run releases several pull requests, the title reads `blogs for PR #a, #b` and step 7.4.4's search misses it; check the release workflow's run by hand when its wait times out. |
| Security | Auth0 sign-in, an Admin who may Archive any Article, Authors who manage their own | Rewrite the security reviewer's checklist around Authors and Admins, and set `humanPaths` to `src/Web/Security/**` and `src/Web/Auth0StartupExtensions.cs`. |
| UI | Blazor pages in `src/Web/Components/`, no preview host | Turn the browser reviews off (step 3). |
| Glossary and rules | `CONTEXT.md` and `AGENTS.md`; coding rules under `.github/instructions/` | The agents read `CLAUDE.md`, `CONTEXT.md` and `.claude/rules/`. Add a `CLAUDE.md` that points at `AGENTS.md` and the instructions. |
