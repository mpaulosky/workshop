# Adopting the Workshop

How to put the Workshop in a repository, and keep it current. `apply.sh` copies the engine, agents and skills, seeds
what each repository makes its own, adds ReportGenerator to its tool manifest (`dotnet-tools.json` or
`.config/dotnet-tools.json`, created when it has none) for the Gate's coverage rule, and with `--setup-github` makes the
GitHub settings it needs. The doctor (`factory/bin/doctor.cs`) then lists what's still missing. This guide covers the
rest, which only a person can do, and says why each piece is there.

It fits a .NET repository with one `.slnx` naming its projects and tests on Microsoft.Testing.Platform. The scripts are
C# file-based apps, so they need the .NET SDK whatever else the repository builds.

## 1. What you need

- Claude Code, `git`, `jq`, `python3`, the .NET SDK the target's `global.json` names, and `gh` signed in with write
  access to the target.
- Admin access to the target on GitHub, for its labels, merge settings, ruleset and CodeQL setting.
- No build file above the target's checkout that you don't mean every job to read. The gate refuses a job over a
  `nuget.config`, `Directory.Build.props`, `global.json` or similar there; to keep one, such as a `nuget.config` beside
  all your checkouts, set `WORKSHOP_TRUSTED_BUILD_FILES` to its full path (several are separated as in `PATH`).
- `WORKSHOP_TRUSTED_REPOSITORIES` in your shell's profile, listing the target's GitHub owner/name with any other
  repository you run the Workshop in, separated by spaces, such as `export WORKSHOP_TRUSTED_REPOSITORIES="you/App
  you/Other"`. In a repository it doesn't list, the gate refuses every job, `job.cs` refuses every call to GitHub
  (its commands that make none, such as `stop` and `list`, still work) and `clean.cs` keeps every branch and
  worktree; `doctor.cs` says so.
- A clone of this repository at v0.2.25 or later, the first Release that knows `--version`:
  `gh repo clone mpaulosky/workshop ~/github/workshop`, or `git -C ~/github/workshop pull` in an older one. `--version`
  (below) then runs any later tag from it without moving its checkout.

## 2. Apply it

Put the target on a new branch with a clean tree, and name the Release you want with `--version`. It runs that tag's
`apply.sh` from a temporary worktree of your clone, so the clone's own checkout never moves, even when another session
is working in it:

```bash
tag=$(gh release view --repo mpaulosky/workshop --json tagName -q .tagName)   # the latest Release
git -C ~/github/MyRepo switch -c chore/<issue>-apply-workshop
~/github/workshop/apply.sh --version "$tag" --dry-run ~/github/MyRepo       # what it would do
~/github/workshop/apply.sh --version "$tag" --setup-github ~/github/MyRepo  # do it
```

Without `--version` it applies the clone as it's checked out. A tag before v0.2.25 has no doctor and doesn't know
`--setup-github`: apply such a tag without it, and make step 4's settings by hand.

It reads the target's `.slnx` (name one with `--solution` when there are several) for the Gate's code and test
folders, copies the files `owned.txt` lists, writes each `seed/` file the target doesn't have, adds the Workshop's
projects to the solution and its lines to `.gitignore`, and records the version, the commit and `owned.txt`'s lines in
`factory/workshop.json`. The line-width rule leaves those files out, so the Workshop's own long lines never fail the
target's Checks. It creates each label the Workshop uses (`factory/labels.tsv`) that the target's GitHub repository
doesn't have yet, and changes none that it has. It ends by listing what's left, which is the rest of this guide, and
with the doctor's first report.

### The doctor

`factory/bin/doctor.cs` checks what the Workshop needs beyond its files, one line each: the config, its `repository`
naming the GitHub repository `origin` does, and `humanPaths`, a job named `Checks`, the lock file, the seeds still
holding their `<!-- Seeded by` comment, the clone's pre-push hook and test baseline, and on GitHub the labels, squash
merging and auto-merge, `main`'s rules, CodeQL's default setup and the secrets (`RELEASE_PR_PAT`, and `TEST_ENV` when
the `ci` section's `testEnv` is `true`, or with no `ci` section when a workflow uses it). Each is `ok`, `MISSING` with
what to do, `UNKNOWN` when the token may not read it, or `skipped`. Run it in the target as often as you like; it exits
1 while anything is missing:

```bash
dotnet run --no-launch-profile factory/bin/doctor.cs            # report
dotnet run --no-launch-profile factory/bin/doctor.cs -- --fix   # also make what it can
```

`--fix` (and `apply.sh --setup-github`, which runs it) only adds, with one exception below: it creates the missing
labels, turns squash merging and auto-merge on, adds a ruleset named `Workshop` on the default branch (pull requests
only, squash merges, a linear history, `Checks` and `Milestone` required on an up-to-date branch), turns CodeQL's
default setup off, and sets `core.hooksPath` when the clone has none. The one thing it changes is a config whose
`repository` names another repository than `origin`, such as the Template an app was made from: it writes `origin`'s
owner/name there. It never changes a ruleset or hook path that's there, so a ruleset from before the `Milestone` check
(`milestone.yml`) needs `Milestone` added to its required checks by hand, which the doctor says. It adds no rule
requiring `Checks` or `Milestone` until a job has that name, and never touches a secret: set those yourself, or with
`/add-secrets` where you have that command, which also creates the `release` and `ci` environments. The GitHub settings
need a repository admin's `gh` sign-in.

## 3. Make the seeds the repository's own

Each seeded file starts basic, with comments saying what goes there. Fill them in on the same branch, and remove each
one's `<!-- Seeded by` comment when it's done: until then the doctor lists it as still as seeded.

| File | What to fill in |
| --- | --- |
| `factory/config.json` | `humanPaths`: the security-critical files, whose change escalates a job to a person. Start small. `protectedPaths`: anything else only a person changes. `uiPaths`: the components, layouts and styles a person sees, whose change adds the UX and UI reviewers whatever intake said. `labels.exclusive`: labels that keep an issue out of the queue, such as another tool's. `dashboard.port`: a port no other repository's board uses. `ci`: what CI needs beyond the Workshop's `ci.yml` (below). `browser`: below. |
| `factory/review.md` | What the agents check in this app: requests that are out of scope, its security rules, its preview host, its styling rules. |
| `factory/triage.md` | How `/triage` and `/workshop` file issues here: title, labels, blockers. |
| `CLAUDE.md`, `CONTEXT.md` | What the app is, its commands and gotchas, and its domain words. Keep the seeded Workshop sections. |
| `docs/CODING_STANDARDS.md`, `.claude/rules/` | The coding rules, one file per subject, each with the `paths` it applies to. The agents read `.claude/rules/testing.md`. |
| `factory/tests/Workshop.Tests.Repository/` | Tests of this repository's own config, agents and hooks. Add one for each rule a test can hold. |
| `.github/dependabot.yml` | Each package ecosystem and folder Dependabot watches. |
| `package.json`, `pnpm-workspace.yaml`, `.markdownlint-cli2.jsonc`, `.yamllint.yml` | The linters `checks.sh` runs, and their rules. Add `html-validate` to lint HTML. Run `pnpm install` after a change. |

A repository whose rules already live elsewhere (`AGENTS.md`, `.github/instructions/`) points at them from `CLAUDE.md`
and `docs/CODING_STANDARDS.md` rather than copying them.

### The browser reviews

The UI and UX reviewers run a preview host: the app with made-up users and data, signing in whoever asks, on loopback
only. With one, set `browser.preview` (`project`, `pagesFolder`, `featuresFolder`, `alertRoutes`) and
`browser.palettes`. A page in `alertRoutes` also needs `alerts`: for `changeFailed`, `reloadFailed` or both, the name of
the button whose click the preview's made-up data makes fail, as a regular expression (`^Cancel order 1042$`, say). A
state only a click opens, such as a menu, goes in `openStates`: one entry per state, with its `route`, a `state` name
for the shot's file (`mobile-menu`), the `control` that opens it as a regular expression (`^Menu$`) and the `width` it
shows at (390 for a phone's menu, 1280 for a desktop one). The control, matched by its accessible name, is a button with
`aria-expanded` or a `<details>`'s `<summary>`: `shoot.cs` clicks it until it says it's open, and fails on one that
never says.
Without a preview host, leave `browser.preview` out: `shoot.cs` prints `NONE` and `/workshop` skips the UX reviewer. Say
in `factory/review.md` that the app has no `ui` Surface, so intake never flags it and the code reviewer reads every page
change instead.

## 4. Set up GitHub

`apply.sh --setup-github` (or `dotnet run --no-launch-profile factory/bin/doctor.cs -- --fix` in the target) makes the
first five below and only adds, but for correcting a `repository` in `factory/config.json` that doesn't name `origin`'s;
what it can't make, the doctor lists with what to do. Why each is there:

1. **Labels**: the four in `factory/config.json`'s `labels`, which `job.cs` adds and removes, `manual-run`,
   `semver:minor`, `semver:major`, `docs-only`, and the ones the seeded `dependabot.yml` puts on its pull requests
   (`factory/labels.tsv`). `apply.sh` creates the missing ones even without `--setup-github`; without a GitHub `origin`,
   or with `gh` signed out, it lists the `gh label create` commands instead. After renaming one of `labels`, run the
   doctor with `--fix` to create the new name.
2. **A ruleset on `main`**: pull requests only, squash merges, a linear history, and `Checks` and `Milestone` required
   on an up-to-date branch. `job.cs merge` waits for every check on the head, but only the ruleset stops a person's
   push. `--fix` adds one named `Workshop` when `main` lacks those rules. It never changes a ruleset that's there, so
   when the doctor says `main`'s rules fall short and the repository has its own, or a `Workshop` ruleset from before
   the `Milestone` check, change that one by hand.
3. **Squash merging and auto-merge**: `job.cs merge` squash-merges, and the reapply pull requests (below) merge
   themselves.
4. **The pre-push hook**: `core.hooksPath` set to `.github/hooks` in each clone, so a push runs `factory/checks.sh`.
   `gate.cs` skips it, having just run the same checks. It also refuses the push when the checks changed the
   repository itself (its config, or the branch checked out), and lists what changed. `--fix` sets it only where it's unset.
5. **CodeQL**: `codeql.yml` scans C# and the workflows, so CodeQL's default setup must be off, or GitHub refuses its
   uploads.

What only a person does:

1. **Secrets**: the `release` environment's `RELEASE_PR_PAT`, a fine-grained token for this repository with read and
   write access to contents, issues, pull requests and workflows, and `ANTHROPIC_API_KEY` if you want each release
   post's AI summary; the `ci` environment's `TEST_ENV` when the tests need settings (with `"testEnv": true` in the `ci`
   section, and branch rules on `ci` allowing only `main` and `refs/pull/*/merge`, which GitHub doesn't add when it
   creates the environment on the first run). Set them by hand, or with `/add-secrets` where you have that command,
   which also creates the environments. Without `RELEASE_PR_PAT` the blog pull request is opened with `GITHUB_TOKEN`,
   which starts no CI, so it never merges. The same PAT lets `update-branches.yml` bring each pull request with
   auto-merge armed up to date when `main` moves, and `workshop-update.yml` opens each reapply of a newer Workshop with
   it. A token without issues can still open the reapply's issue but not label it, so the workflow's run fails at its
   label step and names the missing access.

   In the Workshop's own repository, which alone has `triage.yml` for now, `ANTHROPIC_API_KEY` in the `triage`
   environment lets the workflow comment a triage proposal on each new issue. It's an environment of its own, apart
   from `release`'s, so the job that runs Claude on an issue's text reads no other secret. Restrict it to `main`: an
   issue's run is on the default branch. Without it, `triage.yml` skips triage and passes.
2. **The first Release**: each merge to `main` runs `release.yml` on its push, which tags the next `vX.Y.Z`, publishes
   a Release and opens a blog pull request (`docs/blogs/`) that merges itself. It releases every merged pull request
   owed one since the newest Release, so until there is one, a merge releases nothing. Start the first by hand, naming
   the merged pull request it releases; the merges after it are released on their own:

   ```bash
   gh workflow run release.yml --ref main -f pr_number=<n>
   ```

   A `README.md` with `<!-- RELEASES_START -->` and `<!-- RELEASES_END -->` gets a table of the Releases; label a pull
   request `semver:minor` or `semver:major` to bump more than the patch number.
3. **The cadence**, when a Release per merge is too often: set the repository variable `RELEASE_CADENCE` to
   `milestone` (`gh variable set RELEASE_CADENCE --body milestone`). Then a merge releases nothing, and closing a
   milestone publishes one Release of every pull request merged since the newest Release, its bump the largest
   `semver:*` label among them, with one blog post that lists them and gathers their Merge Danger under "Before you
   reapply". Closing a milestone releases only when one of them is in a closed milestone, so one for later work
   releases nothing, and the Release names any it ships from an open milestone or none. The `Milestone` check
   (`milestone.yml`) fails on a person's pull request without a milestone. A hotfix goes out at once with the run by
   hand above, as one Release of everything merged so far. Delete the variable to release on each merge again.

## 5. Check it, then merge it

1. `factory/checks.sh` and `factory/checks.sh --merge` pass. The first run writes `Workshop.Tests.Repository`'s
   `packages.lock.json`: commit it.
2. The doctor finds nothing missing but the test baseline, which comes after the merge:
   `dotnet run --no-launch-profile factory/bin/doctor.cs` in the target.
3. Commit, push and open the pull request. Merge it by hand: every file in it is protected.
4. Once the merge is fetched, `dotnet run --no-launch-profile factory/bin/gate.cs -- --baseline` counts
   `origin/main`'s tests and records a count above zero. Zero means `checks.sh` found no test projects in the
   solution. The doctor then finds nothing missing.
5. `dotnet run --no-launch-profile factory/bin/job.cs -- list` and `job.cs -- queue` run without a refusal.
6. File a small, low-risk issue (a test-fix or a refactor), `/triage <issue>` it, add `workshop`, then `/workshop run`.
   Watch it to Merged before queueing anything larger, and run `/workshop retro` after a few jobs.

## Work only a person may do

An issue that changes protected paths is labelled `workshop` like any other when its author has write access to the
repository and its body names each protected file exactly. The builder changes them, the Gate holds the push, and a
person reviews the diff and gives the go-ahead before anything reaches GitHub (`factory/docs/workshop.md`, "Protected
paths").

Work a person wants to write by hand is labelled `manual-run` and kept out of the queue, but it doesn't leave the
Workshop: a person works it with `/workshop manual <n>`, which runs Intake and Spec, parks the job at Build in its own
worktree, and after `/workshop manual <n> ready` runs the Manual Gate, the reviewers and the approver, and escalates it
for the person's go-ahead. `factory/docs/workshop.md` ("The manual track") has the details.

The seeded `factory/config.json` lists `manual-run` in `labels.exclusive`, so `/workshop run` skips such an issue even
when it also carries `workshop`. A repository applied before that keeps its own `config.json`: add it there by hand.
A repository whose Releases go by milestone (`RELEASE_CADENCE` is `milestone`) also sets `"queue": { "requireMilestone":
true }`, so `/workshop run` starts no job for an issue without a milestone, whose pull request would fail the
`Milestone` check. A repository that tracks its issues on a GitHub Project names it in `"project": { "owner":
"<login>", "number": <n> }`: `/triage` adds each issue it applies an outcome to, and the Workshop each issue it files,
which needs `gh`'s `project` scope (`gh auth refresh -s project`). That scope lets the login, which every agent
session shares, change every Project the account can reach, not only this one. `/workshop retro` lists the
`manual-run` issues closed without a job, other than reapplies (below), so work done around the manual track shows.

## Keeping it current

The owned files are the same bytes in every repository: change them in this repository, release, then reapply.
Add the repository to the `target` matrix in this repository's `.github/workflows/ci.yml`, so a Workshop change
that would break its build or its repository tests fails the Workshop's `Targets` check before it's released. It
has to be public: the check clones it with no credentials.

`workshop-update.yml` does the reapply's legwork. Daily, and when started by hand, it compares `factory/workshop.json`
with the Workshop's latest Release. When the repository is behind and no reapply pull request is open, it opens the
issue `Reapply the Workshop <tag>` (labelled `manual-run`), runs `reapply.sh` from that tag on
`chore/<issue>-reapply-workshop`, and opens its pull request, which closes the issue and carries what `reapply.sh`
printed, the doctor's report included (on CI it skips the clone's hook and baseline, and lists what the PAT can't read
as `UNKNOWN`). It also closes each open `manual-run` issue that tracks the Workshop's issues, naming them as
`mpaulosky/workshop#<n>` in its body, once that tag delivers every one: each closed as completed by a pull request
merged at or before the tag. An issue naming one that's still open, closed as not planned, closed with no merged pull
request or fixed later stays open for a person. It arms auto-merge, so the pull request merges itself once Checks
pass. To decline a Release, close its pull request and its issue: nothing more is opened until the next one. The
repository needs "Allow auto-merge" on, and a
ruleset on `main` that requires `Checks`, or the pull request merges before its checks run. It needs `RELEASE_PR_PAT`
("Set up GitHub", "Secrets"); without it the run fails and says so. A repository applied before the workflow existed
gets it at its next reapply, made by hand as below; give its `RELEASE_PR_PAT` read and write access to issues first.
Without it the workflow's first run fails: it can't open the issue, or GitHub drops the `manual-run` label without a
word, which the run catches by reading the label back. The workflow runs the repository's own copy of
`.github/scripts/workshop_update.sh`, so a Release that changes the script or the workflow reaches the repository only
through the reapply that installs it: that run still uses the old copy. When the old copy fails before its reapply, a
fix needs one more reapply by hand.

To reapply by hand, as the workflow does, from a Workshop clone at v0.2.25 or later (it knows `--version`):

```bash
git -C ~/github/MyRepo switch -c chore/<issue>-reapply-workshop
~/github/workshop/reapply.sh --version v<new> ~/github/MyRepo
```

`reapply.sh` refuses a repository the Workshop was never applied to, and one with an open reapply pull request (a
branch `chore/<issue>-reapply-workshop`), before changing any file: it names that pull request, so merge or close it
first, or pass `--force` to replace a stale one on purpose. When `gh` is missing or can't reach GitHub, it says it
couldn't check and carries on. It overwrites the owned files and removes the ones the Workshop no longer has
(`retired.txt` names single files it once owned), seeds only files the repository is missing, leaves its own files
alone, and ends with the doctor's report. Review the diff, push it (the pre-push hook runs `checks.sh`), and open its
pull request with auto-merge armed, as the workflow does.

A reapply is worked outside the manual track, not with `/workshop manual`, even when an issue labelled `manual-run`
tracks it: it replaces the engine that would check it (`factory/docs/workshop.md`, "The manual track"). Keep the branch
name `chore/<issue>-reapply-workshop` and close the issue from its pull request (`Closes #<issue>`): that's how
`/workshop retro` tells a reapply from work done around the manual track.
Since it leaves the repository's own files alone, a new term in the seeded `CONTEXT.md` (such as **Manual Gate**) or a
new rule in the seeded `factory/triage.md` reaches an existing repository only when you copy it in.

An edit made by hand to an owned file is lost at the next reapply. When a repository needs something different, make
it a setting in `factory/config.json` or a seeded file, here.
