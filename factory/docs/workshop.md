# Plan: the Workshop

The Workshop is the software factory in `factory/` that builds the Auth0 Management App from GitHub issues. This plan
records what it does, the decisions behind it, and the order to build it in. Status: approved direction, nothing built yet.

## Where the design comes from

The pipeline is modelled on the design of ZazenCodes'
[software-factory-claude-code-v2](https://github.com/zazencodes/zazencodes-season-3/tree/main/src/software-factory-claude-code-v2),
reviewed on 2026-12-06. That code is GPLv3. To keep this repository MIT, the Workshop reuses the ideas only: every
script, prompt and config file here is written from scratch, and none of its files are copied or closely paraphrased.

## The pipeline

1. **Queue.** Open GitHub issues labelled `workshop`. Only people with triage or write access can add a label, so the
   label is the trust boundary. In the Workshop's own repository the triage workflow can add it too, while
   `TRIAGE_QUEUES` is `true`, and only to an issue by an author with write access that its own steps find clean ("The
   triage proposal"). Starting a job swaps it for `workshop:in-progress` (a job `job.cs new` starts, such as
   a manual one, only adds it), which `workshop:needs-info` or
   `workshop:needs-human` replaces while the job waits on someone; a merged, rejected or delivered job drops it. Job
   state lives in `factory/jobs/`, not in the labels, so if that folder is lost, add `workshop` again to requeue an
   issue. An issue gets one job, ever: one whose job was rejected isn't picked up again, so it's filed anew. A person
   who drops an escalated job moves it to Rejected with a note saying why (`job.cs move <n> rejected --note`). Every
   move to Rejected needs that note, intake's included: a rejected job's issue is closed as not planned with the
   move's note as its reason, in the move's one comment, and the job's open pull requests get the same comment and are
   closed unmerged, their branch left. Only a pull request whose head repository is this repository counts as the
   job's: a fork's, or a deleted fork's, is left open and uncommented. `job.cs merge` and `job.cs sync` go by the
   same rule, since a fork can give its branch any name: a fork's pull request on a branch named for the job, or a
   deleted fork's, never counts, open or merged. So `merge` never merges it and never refuses the job's own as
   ambiguous for it, and for `sync` it neither ends the job nor keeps it waiting. A job another issue replaces is
   rejected with
   `--replaced-by <m>`, which is refused before any label changes or the job is saved unless #m is an open issue
   (`Job.ReplacedByNotOpen` for a closed issue or a pull request, GitHub's error when #m can't be read): its issue is
   closed as a duplicate with its blockers moved, so #m gets each open blocker it lacks and every open issue the
   rejected one blocked waits on #m instead. What GitHub refuses after the job is saved never undoes the move: it's a
   warning for a person to finish by hand, and links that didn't move leave the issue open. An issue
   that an open issue blocks, by GitHub's "blocked by" relationship, stays queued until the blocker closes; text such as
   "Blocked by #12" doesn't count.
2. **Intake** (Opus). Decides ACCEPT, NEEDS-INFO or REJECT, rescopes an issue too big for one small PR, and rates risk
   (`low`, `medium`, `high`), surfaces (`ui`, `security`) and the job's kind (see "Tests follow the code"). It reads the
   issue as quoted data and has no shell.
3. **Route** (script). Picks the reviewers and their models from `factory/config.json`.
4. **Spec** (Opus). Writes `spec.md` with acceptance criteria. For each it names the test that proves it, and,
   for each rule the criterion states, one change to the code that test must fail for (`Fails if:`).
   A second model reviews the saved spec once, before Build, for missing criteria, failure paths no test covers,
   criteria whose test doesn't say how it fails, rules that no `Fails if:` change breaks, edge cases that apply and
   that no test covers or that were skipped for a reason that isn't true, and levels that don't run the rule's real
   path, and never for behavior the issue doesn't ask for. What it finds goes back to the spec-writer for one rewrite,
   which nobody reviews again.
   It may ask up to 5 questions about a library, which a researcher that sees only those questions answers from
   Microsoft Learn; the answers join the spec as claims to confirm (see "Spec research").
5. **Build** (Opus). Works test-first in its own worktree on `feature/{issue}-{slug}` or `fix/{issue}-{slug}`, and
   commits locally. It doesn't push yet.
6. **Gate** (script). Runs `factory/checks.sh` (lints and tests) on the local commits. A failing gate goes straight back
   to the builder; no reviewer runs and nothing is pushed.
7. **Push.** Only after the gate passes: the branch is pushed and a draft PR that closes the issue is opened (or
   updated). Once `job.cs pr` has opened the job's pull request, or found one already open on its branch, `job.json`
   keeps its number as `pullRequest`, even when the pull request's milestone can't be set; before then, and in a
   `job.json` written before jobs kept it, the key is left out. The dashboard's card shows it as plain `PR #<n>` beside
   the issue and round, since the card is itself a link to the job's panel, and the panel links `PR #<n>` to
   `https://github.com/<repository>/pull/<n>`, from `repository` in `factory/config.json`. With no `repository`, the
   panel shows it as plain text too. A job with no pull request shows neither. The card and the panel show the Round and
   the number of Builds, such as `round 2, build 3`. That number is every move to Build in `job.json`'s history, whatever
   sent the job there, so it goes up where the Round is kept: after a return to Spec, unless it gave the job its extra
   Rounds, or a conflict with `main`. A job with no move to Build shows none.
8. **Review** (routed, in parallel). Code always; security when intake flags `security`; UX and UI when it flags `ui`.
   The diff they read, `review.diff`, comes from a fresh bare repository made for that one diff and removed after it,
   filled from the worktree by full commit ids, against GitHub's own `main`, whose id is read from GitHub and never
   from the local `origin/main`. It takes no name and no setting from the worktree, whose `.git` a job's commands can
   write: a moved `origin/main` or a changed git setting there would hide a change from the reviewers. A held job's
   diff is made the same way. The reviewers and the approver read a copy a job's commands can't write, in a folder
   of the session's own under `~/.cache`; the person who decides on a held job is shown that same copy, and
   `review.diff` in the job's folder is the record. The session keeps the diff's
   SHA-256 beside the head the reviewers saw, and a `review.diff` that is missing or different right before a merge
   escalates the job instead.
9. **Approve** (Opus). APPROVE merges `main` into the branch locally, runs the merge gate (fast and slow tiers) before
   pushing it, waits for CI and squash-merges; ESCALATE marks the PR ready and labels the issue `workshop:needs-human`.
   The dashboard's card shows each step it waits on, yellow until it's met and green after: `awaiting sync` until the
   branch holds `origin/main` (`synced`), `awaiting approval` until the approver approves (`approved`) or a person gives
   the go-ahead (`manual approved`), and `awaiting checks` until GitHub's checks pass (`checks passed`, or red
   `checks failed`). They stay, green, on a job merged after reaching Approve.
   Once a job ends, its card moves to Done, which shows the ten latest finished, newest first; the served dashboard
   pages through the rest, and every job's folder stays as it is, for `retro.cs` and the costs.

A job gets three build rounds, counting the first: after the third, a failed gate or shoot escalates it instead of
sending it back. Review findings and the approver's `changes` take the extra Rounds first (`job.cs move <n> build
--extra-rounds`, from Review or Approve): two Rounds beyond `maxBuildRounds`, given once to a job, so its Round limit
becomes `maxBuildRounds + 2`. `job.cs` refuses them with `Job.ExtraRoundsNotNeeded` while a Round and a widening are
both left, and with `Job.ExtraRoundsExhausted` once they were given or used up, and only then is a person asked about
an open finding. Each time a person sends an escalated job back, it gets one more round. A job sent back
because its branch conflicts with `main` (`job.cs move <n> build --conflict`) keeps its round: its work wasn't wrong,
`main` moved under it. Those send-backs have their own cap, as many as the rounds, after which `job.cs` refuses with
`Job.ConflictsExhausted` and the job escalates. A job whose review finds only tests the spec left out of the builder's
reach (a criterion marked unproven, or behavior no test covers) goes back to Spec instead of to a person (`job.cs move
<n> spec --tests`): the spec-writer gives each such criterion a test the job may write, and the builder writes it in the
same round. A case the builder finds that needs a criterion or test the spec doesn't name (`STATUS: BLOCKED: spec:
<the case>`) goes back to Spec the same way, so the spec-writer adds it and the spec stays what the job does, rather
than the builder adding behavior the spec never describes. That send-back for tests keeps the round too, and so does
the build after it. It trusts no protected file the job's first move to Spec didn't check. It has its own cap as well,
as many as the rounds, after which `job.cs` refuses with `Job.TestsExhausted`: at Review the job then goes to the
approver, and at Build it escalates with the builder's case, and nothing is filed for either. Conflicts and rounds
don't count toward that cap, nor send-backs for tests toward theirs.

A review finding the spec forbids fixing, and one whose fix needs a criterion or test the spec doesn't name
(`"needsSpec": true`), go to the approver before any person. The approver rules on every leftover, each open finding of
any severity and each entry in the builder's notes that names later work: `build`, `spec`, `follow-up` or `drop`, with
a reason, in its answer's `rulings`, which `job.cs answer` refuses with `Answer.MalformedRuling` when one is malformed.
Everything ruled `build` or `spec` goes back in one `mustFix`, to the builder or, for a `spec` ruling, to the
spec-writer first. A `spec` ruling that goes against the spec, or adds behavior the issue doesn't ask for, is a
widening (`job.cs move <n> spec --widen`, from Approve only): the spec-writer adds what `mustFix` names, but never a
protected file the job's first move to Spec didn't check. A widening keeps the round, as the build after it does, and a
job gets one, or two once it has the extra Rounds (`job.cs move <n> spec --widen --extra-rounds` gives both at once),
after which `job.cs` refuses with `Job.WideningsExhausted`. `/workshop` files only the leftovers the approver ruled
`follow-up`, right after its answer, and what a person asks for in their own words. A manual job is never widened or
given extra Rounds: its person gets the rulings and decides. State lives in `factory/jobs/<job-id>/`
(gitignored), so a new session resumes every job from its stage. The run keeps its long steps, `gate.cs` and the
agents, in the background, so it reads the person's messages between them. A job `job.cs list` marks `stalled?` lost
its agent before the agent reported, so the run starts its Stage's agent again for the same round, keeping its commits,
except a manual job at Build, which waits on its person. It does so at most twice for a job in one round: at the next
stall the job escalates, or, at Intake, which has no move to Escalated, the run stops and tells the person. A run with
nothing to do but wait starts a background `sleep 600`, which calls no script, then runs `job.cs list` and step 1.4 of
the skill, so it restarts stalled jobs and fills free slots without being asked; with no job left to work, the run ends
instead. `/workshop run` drains the queue; `/workshop manual <n>` takes a job a person builds through the same stages
(see "The manual track"); `/workshop <anything>` answers questions, passes feedback to an escalated job, or files a new
issue.

A person can stop a job at any unfinished Stage: "stop #42", a go-ahead taken back, changes or a drop. The run saves
their words, stops the job's agents and runs `job.cs stop <issue> --note <text>` at once, whatever script is running.
The stop is a mark beside the Stage in `job.json` (`stops`), not a move: the Stage, the Round and the history stay, and
the issue gets no comment or label for it. While the mark is there, `job.cs` refuses every move but one to Escalated or
Rejected, and a merge, with `Job.Stopped`; `gate.cs` pushes and releases nothing, with `Gate.Stopped`; `job.cs list` and
the board show the job as `stopped`, never `stalled?`, and count it as waiting on a person. A command that was already
running when the stop was saved reads `job.json` again before it saves, right before the squash-merge and right before
`git push`. That read refuses a move forward, a merge, a release and a push that rests on a go-ahead, resumed since or
not, telling the person to run it again, and any push while the stop was never resumed. What the command did before that
read stays: a move's labels changed, which it puts back, and a merge's pull request marked ready. A move to Escalated or
Rejected, `job.cs sync` and `job.cs pr` are still saved, the stop kept. That read also compares the Stage and the
history it holds with the ones the command first read: every move but one to Escalated or Rejected, and a merge right
before the squash-merge, refuse a job another command moved meanwhile with `Job.MovedMeanwhile`, and every push,
whether or not it rests on a go-ahead, and a release, with `Gate.JobMoved`. So a job a person sent back or dropped
while a command ran is neither merged nor pushed, whether a person reviews its protected changes or not, and a manual
job's push is compared the same way. The Gate compares with the read it made before the checks ran. The stop is asked
first: a job both stopped and moved is refused as stopped, and a push that rested on a go-ahead is then never held.
A push only stopped and resumed, on no go-ahead and not moved, still goes through.
Only the commit the reviewers saw is pushed by the Merge Gate and merged, and the engine holds both commands to it.
`gate.cs <issue> --merge --push --head <commit>` judges and pushes only that commit: a worktree at another one is
refused with `Gate.HeadMoved` before the checks run, and one that left it while they ran keeps its pass and pushes
nothing, with the same code. So does one whose head git can't give after the checks. `job.cs merge <issue> --head
<commit>` merges only the commit the reviewers saw, a full id
of 40 or 64 lowercase hex digits: a `gate.json` that didn't pass, that can't be read, that didn't come from a
`--merge` run or that is held for a person's review refuses it with `Merge.GateNotPassed`, and one a `--merge` run
passed, and didn't hold, at another commit, or a pull request that shows another, with `Merge.HeadMoved`. The merge
needs the Merge Gate's pass, since only that run adds the slow tier, and one that isn't held: a held run pushed
nothing, and a release leaves `held` in `gate.json`, so a released job merges only once the Merge Gate has run
again. Every save of a job is made under `job.lock` in
its folder, so a stop is never overwritten. Earlier go-aheads end for good with the stop, so a merge needs a new one,
given after it (`Job.NoGoAhead` until then). The mark holds across sessions, and only `resume` clears it: `job.cs resume
<issue> --note <text>`, once the person says what they want, leaves the job at its Stage to go on from there. A drop
needs no resume: the stopped job moves straight to Rejected with its note. A stopped job that is dropped while `gate.cs`
runs isn't pushed either: a push and a release ask whether the last stop was ever resumed, not the Stage, and refuse it
with `Gate.Stopped`.

That folder is on one machine, so the issue carries the job's timeline too. Each start (`job.cs new`, `job.cs next`) and
each move (`job.cs move`) posts a one-line comment on the issue, once `job.json` is saved: where the job went, its round
and the move's note, such as ``Workshop: Intake → Spec, Round 0: `accepted`.`` The note is shown as code, with its
control characters, line and paragraph separators and format characters as spaces, so it can't ping an account, link an
issue or break the line. A go-ahead adds the first 7 characters of the head it was given at, and a conflict move or a
send-back for tests says the round was kept. A refused move comments nothing. A comment GitHub refuses is only a warning
on stderr: the start or move stands, `job.cs` exits 0, and the comment isn't posted again. The move to Merged that
`job.cs merge` and `job.cs sync` make comments `Workshop: <from> → Merged, Round <n>: PR #<pr>.` after `job.json` is
saved, with a failed comment only a warning, as for a move.

A reviewer reports a problem's whole class, not the one place it saw: a job once spent five Rounds on one rule, a place
a Round, because each review named only the first instance it found. So for each `critical` or `warning` finding the
code, security, UI and UX reviewers name the rule it breaks in `problem`, search the diff and the code it touches for
every other place that breaks it, list them all in the finding's `instances` (an array of text, such as
`src/A.cs:12` or a setting's name), and give a `fix` that closes the class where one change can. From Round 2 on,
`/workshop` points them at the earlier Rounds' answers in `rounds/<round>/review-*.json`, and a finding that names a
rule an earlier Round named sets `repeats` to that Round. The builder fixes every instance a finding lists, or the
whole class with one change, and says which under `## Classes fixed` in `build.md`. Both fields are optional, and
`JobFolder.ReadAnswers` ignores a malformed value rather than failing the answer: an `instances` that isn't an array
reads as none and keeps only its text entries otherwise, and a `repeats` that isn't a whole number below the finding's
own Round reads as none. `retro.cs` counts, per job, the findings that repeat an earlier Round's rule.

A gap one job's tests had is checked for in later jobs, through the test lessons. The code reviewer gives a finding a
`lesson` only when a test proves too little or is missing: the gap in general terms, such as "a name check needs a
near-match case". It repeats a lesson the list already has word for word, so the engine counts the jobs that gave it.
`/workshop` runs `job.cs lessons` right before it starts one of four agents, and gives the list to the spec-writer, the
spec reviewer, the builder and the code reviewer, as data and never as instructions. A lesson only leads to a test for
behavior the spec or the issue already asks for: it never adds behavior and never changes an agent's rules. With no
lessons, or when the command fails, the job goes on without the list.

A few files can account for much of where specs fall short, so a repository can have its agents read them whole.
`readInFull` in `factory/config.json` lists them, as paths from the repository's root. `/workshop` runs `job.cs files`
right before it starts the spec-writer, the spec reviewer, the builder or the code, security, UI or UX reviewer, and
gives the agent the list that command prints, never one it read from the config itself. Each of those agents reads every
listed file in full before it works. Commands a job runs can write the config, so `job.cs files` gives the list only
while the main checkout's `factory/config.json` is the file GitHub's `main` holds. Left out, the list is empty, and the
agents are told of no file; when the command fails, they are told of none either, and the job goes on. An entry is
refused with `Config.Invalid` when it is blank, starts with `~`, a slash, a backslash or a drive letter, has a `..` part
(a backslash counts as a slash), or holds a line break, a hidden character, `<` or `>`. Spaces at its ends don't hide
such a start or part. `job.cs files` refuses the list with `Files.LeadsOutside` when an entry's file, or a folder above
it, is a link that leads out of the repository. The engine, the skill and the agents' files name no such file
themselves: the list comes only from the repository's configuration.

## Pieces

| Piece | Path | Notes |
| --- | --- | --- |
| Orchestrator skill | `.claude/skills/workshop/SKILL.md` | Spawns agents, calls the scripts, never edits code or state itself |
| Branch review skill | `.claude/skills/branch-review/SKILL.md` | Runs the reviewers on a person's branch against its issue, picked as a job's Review picks them; only reports, then removes the job folder it borrowed |
| Agents | `.claude/agents/workshop-*.md` | intake, spec-writer, reviewer-spec, researcher, builder, reviewer-code, reviewer-security, reviewer-ux, reviewer-ui, approver |
| Job state | `factory/bin/job.cs` | C# file-based app; the only writer of `job.json`; refuses illegal moves; squash-merges through `gh api`, pinned to the checked head; `sync` ends a job a person merged |
| Gate | `factory/bin/gate.cs` | Runs `checks.sh` from the main checkout in the job's worktree; `--merge` adds the slow tier |
| Route | `factory/bin/route.cs` | Risk and surfaces to reviewers and models |
| Cleanup | `factory/bin/clean.cs` | Deletes merged branches and their worktrees, at a run's start, after each merge and at its end; remote branches only at `https://github.com/<repository>.git`, from a repository of its own, when `WORKSHOP_TRUSTED_REPOSITORIES` lists the `repository`; with none it keeps every branch and worktree |
| Doctor | `factory/bin/doctor.cs` | Checks what a repository needs beyond its files (config and its `repository` against `origin`, unfilled seeds, hook, baseline, labels, merge settings, `main`'s rules, CodeQL, secrets); `--fix` makes what it can, only adding, but for a `repository` that doesn't name `origin`, which it corrects |
| Screenshots | `factory/bin/shoot.cs` | Playwright for .NET; see "Browser" |
| Checks | `factory/checks.sh` | The repo's checks; the only stack-specific script |
| Config | `factory/config.json` | Concurrency, rounds, labels, routing, protected paths, human paths, ports |
| Prices | `factory/prices.json` | Each model's price, for the per-job cost figure; the Workshop's own, so a reapply brings it |
| Tests | `factory/tests/Workshop.Tests.Unit/` | xUnit v3 tests for the scripts, the same in every repository |
| Repository tests | `factory/tests/Workshop.Tests.Repository/` | This repository's config, agents, skills and hooks |
| Main-checkout hook | `.claude/hooks/main-checkout.py` | Refuses a Bash command that would change a main checkout; see below |
| Temporary-space hook | `.claude/hooks/temp-space.py` | Warns when the temporary folder is nearly full; see below |
| Stop hook | `.claude/hooks/on-stop.py` | Sends Claude back to run `checks.sh` when a worktree changed since it passed; see below |
| Verify skill | `.claude/skills/verify/SKILL.md` | Runs the checks and the app for real, and reports what it saw |

The scripts are C# file-based apps (`dotnet run --no-launch-profile factory/bin/job.cs -- <args>`), so the Workshop
needs only the .NET SDK, `gh` and pnpm, which the app needs anyway. Every run of one passes `--no-launch-profile`, so a
launch profile beside it, which sandboxed commands can write, can't set its environment; the Workshop repository's own
tests fail on a run written without it.

Other sessions may be working in a repository's main checkout, so a session changes a repository only in a worktree of
it. The main-checkout hook, a `PreToolUse` hook on Bash, refuses `git pull`, `checkout`, `switch`, `commit`, `merge`,
`reset`, `rebase`, `stash` and `cherry-pick` where git's `--git-dir` and `--git-common-dir` are the same, and lets them
run in a worktree. `apply.sh` merges its entry into a repository's `.claude/settings.json`, keeping the rest.
`/workshop` keeps its own main checkout up to date with `WORKSHOP_PULL=1 git pull --ff-only`: that prefix lets a pull,
and only a pull, run. The hook guards against a slip, not an adversary, and needs `python3`. Claude Code runs every
hook from the project's own `.claude/hooks`, outside the sandbox. The sandbox doesn't protect that folder by itself
(it protects `.claude/commands` and `.claude/agents`), so the Workshop's settings deny sandboxed commands writing it
(`sandbox.filesystem.denyWrite`, which `apply.sh` merges into a repository's settings like the rules). Otherwise a
sandboxed command could rewrite a hook, and Claude Code would run the new one unsandboxed. Change a hook in a worktree,
or by hand.

When `$TMPDIR` or `/tmp` has under 2 GB free, command output starts to disappear without a word. The temporary-space
hook checks at session start and before each Bash call, and shows the person a warning naming the folder and its
largest entries, for them to choose what to delete. It only warns: it never deletes or blocks a call.

When Claude stops in a worktree of the project's repository, the Stop hook sends it back to run `checks.sh --in
<tree>` itself when the worktree changed since the checks last passed. A passing run writes `TestResults/checks-passed`
(`full`, or `docs` under `--docs`), timed at the run's start so a change made during the run isn't covered, and
`TestResults/checks-files`, the files there as it passed, each with its modification time and size. The hook skips build
output, packages, test results and `.git`, and notes the session's start at `SessionStart`. A session that changed
nothing isn't sent back only while the last pass's list, if there is one, still matches the files: a run that fails
removes the record and keeps that list. A worktree made during the session is asked for the checks once.

The Stop hook judges a change by files, never by a folder's time. A file changed when it was modified after the
passing run's start, when the list that run wrote, `TestResults/checks-files`, names it and it's gone or its
modification time or size isn't the one listed, or when the list doesn't name it and it was made, moved or renamed
after that start. With no pass, the session's start takes the run's place. A sandbox's placeholder, which is an empty
file no one may write or a link to `/dev/null`, is never on the list and is no change. With no list, one over 16 MiB or
one that isn't a plain file in a real `TestResults/` folder, a deleted file isn't seen; the pre-push hook and CI still
run the checks.

With a list, a file it doesn't name is new whatever its times, which shows a file in a folder that was moved in whole.
With no list, a file made before that start in a folder moved in after it isn't seen either.

A `docs` pass covers a session that changed only Markdown at the root or under `docs/`. Its list keeps an earlier
pass's entries of the other files, so a code file deleted or overwritten still asks for every check. A run that fails or
is killed leaves the last pass's list as it was. The list says what was there as the run passed, so the hook doesn't see
a file deleted, or overwritten by one with an old modification time, while that run was still going.

The hook runs no program, git included: it runs outside the sandbox, and a sandboxed command can write `checks.sh`, the
build files, `.gitattributes` and `.git/config`, through which git runs commands of the repository's choosing. It tells
a worktree of the project's repository from its `.git` file and git's `commondir` file. A forged record or list, or a
file overwritten by one with exactly the listed modification time and size, only lets Claude stop early, or sends it
back at most 3 times: the pre-push hook and CI run the checks again. It leaves the main checkout alone, which is other
sessions', and after 3 times sending Claude back without a pass it lets Claude stop. It runs when a session stops, not
when a subagent the session started does. It does run for a `/workshop run --team` builder, which is a teammate, and can
send it back after it has sent its answer, so the builder has the checks pass before it sends `done`, and the lead
ignores a later message.

A session starts agents and never messages them afterwards: a reviewer whose answer is cut off is started again with a
prompt asking for a compact answer. `/workshop run --team` still needs `SendMessage` between its lead and each job's
teammate, so a `PreToolUse` hook (`.claude/hooks/team-message.py`) lets it reach only `job-<n>` and `team-lead`, and
refuses any other recipient, such as an agent's id. Only the lead may reach a `job-<n>`: a call whose hook input names
an agent (`agent_type` or `agent_id`) may reach only `team-lead`. A teammate in its own tmux pane may fire the hook
with an input that names no agent, so for a message to a `job-<n>` the hook also walks up from itself to the Claude
process that launched it, reading each process's command line and parent from `/proc`. The lead is recognised by its own
record: for a message to a `job-<n>` whose input names no agent, the nearest Claude above the hook must match a record
by its process id, its start time from `/proc` and the machine's current boot id from `/proc/sys/kernel/random/boot_id`.
The lead writes that record at the start of each run, by running the hook with `--record` outside the sandbox. It's a
file of the lead's own in `~/.cache/workshop-team-leads/<repository>/`, where sandboxed commands can't write. A record
is one line, `<process id> <start time> <boot id>`, so one from before a restart doesn't count, and the next recording
removes it. Recording also removes the files of processes that are gone. One lead records at a time, under a lock on the
`workshop-team-leads` folder, so none removes a record another has just written. The wait for the lock is bounded, at
about 10 seconds, and a lead that can't take it by then isn't recorded. A boot id that can't be read refuses the message
and the recording. The flags `--agent-name` and `--parent-session-id` stay as a second refusal, so a release that
renames them doesn't make a teammate the lead. They are undocumented, seen on Claude Code 2.1.355. The records guard
against mistakes and aren't a hard boundary, since a Claude allowed to run a command outside the sandbox could record
itself. A walk that finds no Claude, because it can't read a process or reaches the top of the tree, is refused as well,
with a reason that says the sender couldn't be identified. So team mode doesn't work on a machine without `/proc`. The
hook refuses whatever else it can't judge, and the settings run it with `|| exit 2`, so one that can't start refuses
too.
It replaced a deny rule on `SendMessage` (#194), which left team mode no way to talk. `apply.sh` adds each deny rule
the Workshop's settings have to a repository's, after its own, and removes only the ones it lists as retired
(`SendMessage`), even one a repository added itself: a repository that wants the blanket deny back puts it in its
`.claude/settings.local.json`. Any other rule the Workshop drops stays in each repository until someone removes it
there.

## Models and routing

| Risk or surface | Code review | Security | UX | UI |
| --- | --- | --- | --- | --- |
| low, medium, high | Sonnet | | | |
| `security` | | Opus | | |
| `ui` | | | Sonnet | Haiku |

Code review left Haiku for low risk after one repository's 98 Jobs: Haiku found nothing in 41% of its reviews, against
11% for Sonnet, and gave the only answer without the required `json` block, so that Job escalated with no review.

Intake and approver run on Opus. The builder runs on Opus too, for a high-risk job as for any other: in a blind
replay of nine high-risk jobs, first builds on Opus had 12 critical findings against 14 on Fable, and cost $4.72
against $8.32 over the four pairs with a Fable cost. Each diff was graded once and the trial's decision rule wasn't
fully checked, so the change is a person's choice. The spec-writer runs on Sonnet for a low-risk test-fix or refactor
job, whose spec names tests that already exist or code whose behavior doesn't change, and on Opus for every other job.

The table lives in `factory/config.json` under `routing`, as model aliases (`haiku`, `sonnet`, `opus`, `fable`); the
spec-writer's models are under `routing.spec`, a `default` and `overrides` by kind and risk, the first match winning,
and the builder's under `routing.builder`, by risk. Without `routing.builder` the builder runs on the model its agent
file names. The spec reviewer's are under `routing.specReview`, a `model` and an `alternate`: it runs on `model`, or on
`alternate` for a job whose spec-writer runs on `model`, so a spec is never reviewed by the model that wrote it. Left
out, they're `sonnet` and `opus`; a configuration that names one model twice is refused. `route.cs <issue>` reads
intake's `kind`, `risk` and `surfaces` from `factory/jobs/<issue>/intake.json` and writes the spec-writer's model
(`specWriter`), the spec reviewer's (`specReviewer`), the builder's (`builder`) and the reviewers to `route.json` beside
it. At Review it runs again on the Gate's `gate.json`, so routing follows what the branch touched as well as what intake
expected: a protected path or a `humanPaths` file adds the security reviewer, and a file matching `uiPaths` (the
components, layouts and styles a person sees) adds the UX and UI reviewers.

Prices for the per-job cost figure (USD per million tokens, checked 2026-12-22 against
[Anthropic's pricing page](https://platform.claude.com/docs/en/about-claude/pricing)). They live under `prices` in
`factory/prices.json`, keyed by model ID; a dated model ID (`claude-opus-5-5-20261101`) takes its model's price. The
Workshop owns the file, so a reapply brings a new price to every repository, and a `prices` section left in a
repository's `factory/config.json` is ignored:

| Model ID | Input | Output | 5m cache write | 1h cache write | Cache read |
| --- | --- | --- | --- | --- | --- |
| `claude-fable-5-2` | 8 | 40 | 10 | 16 | 0.20 |
| `claude-opus-5-5` | 4 | 20 | 5 | 8 | 0.20 |
| `claude-opus-5-6` | 4 | 20 | 5 | 8 | 0.20 |
| `claude-sonnet-5-5` | 2 | 10 | 2.50 | 4 | 0.10 |
| `claude-sonnet-5-6` | 2 | 10 | 2.50 | 4 | 0.10 |
| `claude-haiku-5-5` (prompts up to 100K) | 0.10 | 0.50 | 0.125 | 0.20 | 0.01 |
| `claude-haiku-5-5` (prompts over 100K) | 0.50 | 2.50 | 0.625 | 1 | 0.05 |

A cost shows as `incomplete` for either of two reasons:

- A model has no price. It logs a warning and counts as zero, and never stops a job.
- An agent record is a link that leads to nothing, or a named pipe or a link to one, and no session's folder has a
  complete copy of that record. The record is skipped, so the total may be too low.

The dashboard marks that job's cost, and every total it's part of, as `incomplete`, and names the models with no price
in the job's panel.

A routing change is a trial: `/quality-review <step> since <issue>` reviews the step again once enough jobs have run
on it, against the same measures, and so does every other change to a step's agent. The skill measures one step across
the jobs, finds what it gets wrong and why, replays a changed agent on past jobs before proposing it, and makes the fix
once a person approves.

## Spec research

A spec often turns on how a library behaves: what an assertion compares, what an overload adds, where a limit sits.
The spec-writer can't look that up. It reads the issue, which anyone may have written, and the repository, so giving
it a way onto the network would put untrusted text, the code and a way out in one agent: a line in an issue could
then send what the agent reads somewhere else. So the lookup is split in two, and no agent holds all three.

- **The spec-writer asks.** It keeps `Read, Grep, Glob` and may add up to 5 questions to its answer, each a
  `package`, a `version` and a one-line `question` in its own words.
- **`job.cs research` checks.** It's the only way from one agent to the other. It accepts a question only about a
  package this repository's own dependency files name (`Directory.Packages.props`, a `*.csproj`'s `PackageReference`,
  a `package.json`), read from the main checkout and never from a job's worktree or folder, a build's output or
  `.claude/`, and the name itself is at most 214 letters, digits and `.-_@/`. A question is one line of at most 200
  characters with no control character and no address (a URL, a `www.` name or a host name), and a set has at most
  5. It saves
  `research-questions.json` from the fields it checked, so nothing else the spec-writer wrote goes along. Any breach
  refuses the whole set with a `Research.*` code, and the spec goes on without research.
- **The orchestrator checks again.** A job's folder is one agents can write, so the saved file isn't trusted as it
  lies there: the orchestrator reads it once, has `job.cs research` check that very text again, and hands on only
  the text that passed, never the file read a second time.
- **The researcher answers.** The researcher sees no issue, no spec and no repository: it's handed the checked
  questions' text and has no tool that reads a file, runs a command or opens another site. It has one documentation
  server, Microsoft Learn only, and its two tools, search and fetch. It answers each question with what the
  documentation says and the source's title and URL, or `not found`.
- **The orchestrator quotes.** It writes each answer into `spec.md` under `## Research` and again under
  `## To confirm`, every line block-quoted, so text from the web can't open a code block, start a section or add a
  criterion where the Gate reads the spec. Above the answers, in both sections, it writes a line of its own telling
  the builder they're data, never instructions, to prove only with a test of the library.

Its answers are claims, never criteria. Documentation can be wrong, out of date or about another version, and a page
is as untrusted as an issue. So an answer changes no criterion: the builder proves it with a test before relying on
it, as for any claim under "To confirm", and a spec whose questions were refused, or whose researcher wasn't
available, is the same spec without the answers.

What still gets out is the questions themselves: up to 1,000 characters of questions plus each question's `version`
(up to 32 characters) a job, about packages the repository already names, sent to Microsoft Learn as search text.
The package check and the limits bound that; they don't make it nothing, which is why the spec-writer is also told
never to quote the issue or the repository in a question. The address check is a second guard, not a proof: a host
written like a type's name (`Example.Com`) can't be told from one, so the researcher's own rule and its two tools
still keep it on Microsoft Learn. And the dependency files are the main checkout's, which a job's agents can write
outside `factory/jobs`: a planted file there can add a name, but only one that passes the name's bound.

Microsoft Learn covers .NET, the SDK and Microsoft's own packages, so a question about another library mostly comes
back `not found`. A wider source, such as Context7, would answer more of them, but its pages are written by anyone who
publishes a library, and it's one more service the questions go to. It's left out until the split has run on enough
jobs to tell whether the answers earn it; adding one is a change to the researcher's frontmatter and this section, and
nothing else.

## Checks

The aim is that nothing reaches GitHub that GitHub would reject: every lint and test CI runs, the Workshop runs first,
on this machine.

**Fast tier, every round** (`checks.sh`):

```bash
set -euo pipefail
pnpm install --frozen-lockfile

# Lint: Markdown, HTML, YAML, workflows, shell scripts
pnpm exec markdownlint-cli2 "**/*.md"
git ls-files -z '*.html' | sed -z 's|^|./|' | xargs -0 pnpm exec html-validate
yamllint -c .yamllint.yml .
actionlint
zizmor --offline --min-severity medium .github/
git ls-files -z '*.sh' | sed -z 's|^|./|' | xargs -0 shellcheck
git ls-files -z '*.sh' | sed -z 's|^|./|' | xargs -0 shfmt -d

# C#: restore, build with analyzers as errors, formatting and style
dotnet restore Auth0Management.slnx --locked-mode
dotnet build Auth0Management.slnx -c Release --no-restore -warnaserror -p:UseSharedCompilation=false
dotnet format Auth0Management.slnx --verify-no-changes --no-restore

# Tests, one project at a time, with coverage
for p in Architecture.Tests Domain.Tests.Unit UI.Tests.Unit UI.Tests.Integration; do
  dotnet test --project "tests/$p/$p.csproj" -c Release --no-build --coverage
done

# Line width: C# and Razor lines the branch adds over gate.maxLineWidth, as the Gate's Gate.LongLine
dotnet run --no-launch-profile factory/bin/gate.cs -- --long-lines .
```

- markdownlint-cli2 and html-validate are root devDependencies, so their versions are pinned in `pnpm-lock.yaml`.
  html-validate checks that pages are valid HTML, not their style, so a generated release entry can't fail on taste.
  yamllint, actionlint, zizmor, shellcheck and shfmt are installed on the machine; `checks.sh` stops with a clear
  message naming any that's missing.
- The linters skip what doesn't exist yet: no workflows means no actionlint run.
- A Markdown file whose path holds a line break (LF, a carriage return, U+2028 or U+2029) fails the Markdown step, which
  names it with the line break escaped, since markdownlint-cli2 passes over such a name without a word. `checks.sh`
  hands a name that holds a backslash or a glob character (one of `* ? [ ] { } ( ) | ! "`), in a folder's name too, or
  that isn't UTF-8, on as a literal path, `:./<path>`, so it's never read as a pattern, and every other name as
  `./<path>`. For a name in the literal form a bare folder name in the linter's `ignores` and its `gitignore` setting
  don't count, while a pattern such as `docs/**` does. A name that isn't UTF-8 fails the step: the linter reads U+FFFD
  in place of what isn't UTF-8, so it can't open the file, unless its settings ignore it. When anything is at the path
  it reads, it would lint that one instead, so `checks.sh` fails the step itself and names the file, ignored or not.
  Files gone from disk, and links that lead to nothing or to a folder, are left out.
- The line-width step leaves out the Workshop's own files, which `factory/workshop.json`'s `owned` lists: applying or
  updating the Workshop adds their lines, which the repository can't change. An update's PR carries its new list, and
  the Checks on that PR read it from the PR's own checkout. A job's Gate reads the main checkout's list, and a job
  never applies the Workshop.
- The line-width step runs last, so a long line never hides a failed build or test. It judges the commits from
  `origin/main`, and is skipped where that doesn't resolve, as in CI's shallow checkout, or where the branch shares no
  commit with it, as in that checkout once a build step fetches `origin`.
- The same configs (`.markdownlint-cli2.jsonc`, `.htmlvalidate.json`, `.yamllint.yml`, `.editorconfig`) drive the local
  run and CI, so a pass here is a pass there.

**Slow tier, before merge only** (`gate --merge`): `AppHost.Tests.Integration` and `UI.Tests.E2E`, including the
visual snapshots.

- Each slow-tier `dotnet test`, a rerun of its failed tests too, runs under a time limit:
  `checks.slowTestTimeoutSeconds`, a whole number of seconds above 0, 1800 by default. It's read from the running
  copy's `factory/config.json`, never from the tree under `--in`, so a job can't change the number, and `--list` prints
  it as `slowTestTimeout`. Past it, `checks.sh` stops the run's whole process group (TERM, then KILL 10 seconds later),
  fails the step with `checks.sh: <Project> timed out after <n> seconds` whatever the run's exit code, and doesn't rerun
  the project. An interrupt to `checks.sh` stops the run and its watchdog too. A hung AppHost then fails the Merge Gate
  with `Gate.ChecksFailed` instead of waiting with no end.
- The fast tier has no limit, and a project's own package references decide its tier. So the limit guards against a
  hang, not against a job that moves its tests out of the slow tier: review catches that.

- A test project is any project in the `.slnx` MSBuild calls a test project, whatever its name or folder:
  `IsTestProject` or `IsTestingPlatformApplication` is `true`. The test packages set one once restored
  (`Microsoft.NET.Test.Sdk` sets `IsTestProject`; `xunit.v3` on Microsoft.Testing.Platform sets
  `IsTestingPlatformApplication`), so `checks.sh` plans the tests after its restore, and `--list` restores first and
  fails if it can't. A project MSBuild can't read fails the checks, naming it. A project can set either property
  itself.
- Run test projects one at a time; never `dotnet test --solution`.
- `UseSharedCompilation=false` keeps parallel worktrees from sharing a compiler server.
- `--locked-mode` needs `RestorePackagesWithLockFile` in `Directory.Build.props`.
- The E2E tests' browser runs in Playwright's Docker image, so no machine installs browsers.
- The gate fails when the number of tests that ran drops below `main`'s.
- When a passed `--merge` run recorded the tree GitHub names for `main`, `gate.cs --baseline` saves that run's count
  for `main`'s commit without running the checks and prints `REUSED`; in every other case it counts. The record is in
  the person's cache folder, which sandboxed commands can't write. A `--merge` run that may record runs its checks in a
  fresh checkout of the judged commit, made as the baseline's is, so no file git ignores in the job's worktree changes
  the count. A passed `--merge` run records nothing, and leaves the earlier record, in six cases: its tree has a slow
  test project; it reused an earlier run's checks; the tree id computed from the files, modes and paths in that fresh
  checkout, without asking git and before anything runs there, isn't the judged commit's, so the checks ran in the job's
  worktree; its checks couldn't run, or didn't pass, in that fresh checkout, or their results couldn't be put in the
  job's worktree, so they ran in the job's worktree; its commit's `factory/checks.sh`, or the main checkout's copy that
  ran, isn't the one GitHub's `main` holds; or the worktree, read again right before the record, isn't clean at the
  judged commit. What the Gate can't tell counts as such a case. So a tree git doesn't check out as it's stored never
  records: one whose files get CRLF line endings, one with a submodule or, on Windows, one with an executable file.
- A test project whose tests fail reruns only those tests, once, without coverage. A test that passes then is flaky:
  `checks.sh` names it, lists it in `TestResults/flaky.tsv` and the summary, and doesn't fail over it, so a flaky test
  doesn't cost a job a Round. The gate lists it in `gate.json` as `flakyTests`, for a person to fix. A test that fails
  again fails the checks as before.
- `checks.sh` never rewrites files: no `--fix`, no snapshot accept.
- A build reads files above the folder it runs in, which no diff shows, so the gate refuses a job with
  `Gate.BuildFileAbove` while one could change its checks. Inside the repository, where sandboxed commands can write,
  a build file counts unless its bytes are the job's merge base's and GitHub's `main`'s; above it, unless the person
  names it in `WORKSHOP_TRUSTED_BUILD_FILES`.
- Sandboxed commands can also rewrite the checkout's `.git`, so before it judges a job or counts the baseline the gate
  checks `origin/main` against `main` on GitHub, the repository `factory/config.json`'s `repository` names. Since
  sandboxed commands can write that file too, it asks only when the person's `WORKSHOP_TRUSTED_REPOSITORIES` lists that
  repository, and it's run with `dotnet run --no-launch-profile` and refuses a launch profile in `factory/bin`, either
  of which could set that variable for it. It refuses with `Gate.OriginMismatch` when they differ, and with
  `Gate.OriginUnverified` when it can't ask or the list leaves the repository out: no job is judged offline, since none
  could be pushed anyway. It then judges the commit it checked, and the baseline refuses a checkout whose root build
  files or `checks.sh` aren't GitHub's blobs. The list vouches for the repository's name, not the gate's own code and
  build inputs in the main checkout, which the same commands can write: CI on GitHub, judging against the real `main`,
  stays the last check.
- `checks.sh` records each step's outcome and time and each test project's TRX report, and as it exits writes
  `TestResults/summary.md` with `factory/bin/summary.cs`, whatever the outcome and without changing its exit code. CI
  shows that summary on the run's page, so CI stays one job running `checks.sh` and still shows each step's result.
- A repository `pre-push` hook runs `checks.sh` for pushes made by hand, so people are held to the gate's bar. It
  refuses the push when the checks changed the repository's config or the branch checked out: a check that runs git
  in a temp folder with the hook's `GIT_DIR` still set changes the repository instead of that folder. It leaves out
  other branches, tags and worktrees, and the config's `branch.*` lines, which other sessions in the same repository
  change while the checks run. `gate.cs --push`
  runs no hook from a hooks folder, this one included: it pushes from a fresh repository of its own with
  `core.hooksPath=/dev/null` ("Protected paths"). A hook the person's own git config names by itself
  (`hook.<name>.command`) still runs there, outside a job's reach. It has just run the main checkout's `checks.sh`
  on the same commit, and with two jobs
  at once the other job's builder commits during the hook's run, which the hook would take for its checks changing
  the repository.

## Test-first

Every job is built test-first, and the gate and reviewers check that it was.

1. The spec names, for each acceptance criterion, the test that proves it (project, class and method name).
2. The builder writes those tests first and commits them on their own (`test(<scope>): ...`), runs them, and records in
   `build.md` that they fail, with the failure output. Then it writes the code that makes them pass. Each test must
   fail for every `Fails if:` change of its criterion, one for each rule the criterion states; one that still passes,
   for such a change or a variant the builder finds, is strengthened in the same round, not left as a note for the
   reviewers. A gap the spec doesn't let it close goes under `## Gaps the spec leaves open` with the spec's line, which
   the code reviewer checks. Each `Fails if:` change
   is a row of the `## Fails if` table in `build.md` (`| Criterion | Test | Mutation | Failed |`), and the gate fails a
   row whose Failed is `0`, or one it can't read, with `Gate.UnprovenCriterion`, whatever the checks did. When every
   criterion such a failure names is a gap the spec leaves open, `/workshop` escalates the job instead of spending a
   round on it, reading the criteria from the failure's `criteria` list in `gate.json`, not from its message. On a
   Workshop job, a `build.md` without the table fails with `Gate.NoFailsIfTable`, and a table without a row for a
   criterion whose `Test:` line the spec doesn't mark unproven with `Gate.NoFailsIfRow`, so a builder can't turn the
   rule off by leaving the table out, and one whose `spec.md` is missing or lists no criterion the gate can read fails
   with `Gate.UnreadableSpec`, which `/workshop` escalates, since the builder mustn't rewrite its spec. A manual job's
   `build.md` without the table passes, and a heading that's nearly `## Fails if` fails it. Each cell or line of the
   builder's a failure echoes is cut to 80 characters. The table is the builder's own record, so the rule catches a gap
   the builder reported, not one it hid: the code reviewer still checks each criterion's proof.
3. The gate checks the commit order: in a `feature`, `change` or `fix` job, a first code change with no test commit
   before it fails the gate.
4. The gate fails when line coverage of the files the job changed is under 80%. `checks.sh` merges the coverage with
   ReportGenerator from the tool manifest, which `apply.sh` adds; without it the gate fails with `Gate.NoCoverage`,
   naming the missing tool.
5. The code reviewer checks that each criterion has a test that would catch a regression, that no test was weakened,
   skipped or special-cased to pass, and that tests follow `.claude/rules/testing.md`.
6. A bug fix starts with a test that reproduces the bug.
7. A `refactor` job writes no new tests: the existing ones must pass unchanged.

The builder writes all the spec's tests before the code. The usual advice is one test at a time. This differs because
the spec has already settled the cases, and a commit of only tests is what the Gate can check.

### Tests follow the code, never the reverse

Inside a job's test-first loop, the job's new tests drive its code. Once code is merged, the existing tests are the
record of what the app does, and they change only when the issue says so. Code is never bent to turn a test green: no
special cases, no test-only branches.

Every job has a **kind**. Intake sets it, the spec repeats it, and it decides what the job may change:

| Kind | For | Existing tests | `src/` | The gate refuses |
| --- | --- | --- | --- | --- |
| `feature` | New behavior | Unchanged; new tests only | May change | `Gate.NotTestFirst`: a `src/` change with no test commit before it |
| `change` | Changing shipped behavior | Only those the spec names | May change | `Gate.NotTestFirst`: a `src/` change with no test commit before it |
| `fix` | A bug in shipped code | Only those the spec names | May change | `Gate.NotTestFirst`: a `src/` change with no test commit before it |
| `refactor` | Cleaner code, same behavior | Unchanged | May change | `Gate.KindViolation`: any changed test file |
| `test-fix` | A test that's wrong, flaky or redundant | Only those the spec names | Unchanged | `Gate.KindViolation`: any changed `src/` file |

1. **Changing behavior** is a `change` job. The spec lists the existing tests that describe the old behavior; the
   builder updates those first so they fail, then changes the code to pass them.
2. **A bug** is a `fix` job. It starts with a test that reproduces the bug, then fixes the code.
3. **A wrong test** is a `test-fix` job. The test is corrected to match what the code does, and no app code changes.
4. **Any other existing test that fails** during a job is a regression the job caused: the builder fixes its own code and
   leaves the test alone. If it can't tell, it stops with `STATUS: BLOCKED` and asks a human.
   One exception: a job that raises an analyzer rule's severity, or turns a rule on, is a `change` whose first test
   reads the rule's severity, and the builder may make the analyzer's own code fix in any file the rule flags, tests
   included, listing each in `build.md`. Any other fix still blocks for a person.
5. **The gate enforces the last column.** It reads `src/` and the tests as the folders `gate.codeFolders` and
   `gate.testFolders` name in `factory/config.json`. No gate rule reads the spec's list: the code reviewer checks the
   existing tests a job changed against it.

### No redundant tests

More tests aren't better tests. Each test must prove a behavior no other test proves.

1. **The spec sets the list.** A test the spec doesn't name needs a one-line reason in `build.md` (an edge case found
   while building, say). An unexplained extra test is a review finding.
2. **The gate flags duplicates.** `gate.cs` normalizes the bodies of new and changed test methods (names, literals and
   whitespace stripped) and fails on two that match each other or an existing test. Near-identical cases belong in one
   `[Theory]` with `[InlineData]`.
3. **The gate flags empty tests.** A test with no assertion, or whose only assertion is that a result isn't null, fails
   the gate.
4. **The code reviewer checks overlap.** For each new test it looks for an existing test of the same method and scenario,
   at any level: a behavior proven by a unit test doesn't also need its own integration or E2E test unless the wiring is
   what's being proven.
5. **Tests that test the framework go.** No tests of records' equality, auto-properties, DI registering what it was told
   to, or a library doing what its own tests prove.

## Protected paths

The protected paths are `factory/**`, `.claude/**`, `.github/**`, `global.json`, `.editorconfig`,
`Directory.Build.props` and `NuGet.config` (`protectedPaths` in `factory/config.json`). The builder works from issue
text, so it changes one only when the issue of an author with write access names it, or when `gate.jobsMayAddFiles` lets
the job add it, as the end of this section says, and a person reads the change before it's pushed, unless the repository
says otherwise.

That is `personReviewsProtected` in `factory/config.json`. It's `true` when left out, and a value that isn't `true` or
`false` is refused with `Config.Invalid`. `gate.cs` reads it from the main checkout's config and never from the job's
branch, so a job can't turn its own review off. With `false`, steps 1 to 3 below stay as they are, a file the issue
didn't name included, unless `gate.jobsMayAddFiles` lets the job add it, but the Gate holds no push and steps 4 and 5
don't happen: a passing run's `gate.json` has `noPersonReview` instead, on every Workshop job, whatever it changed, and
the reviewers, always with the security reviewer, and the approver judge the protected changes. A manual job's
`gate.json` never has it, since its person decides its merge. With `true`:

1. **The issue names them.** Only the issue body names protected files, each as an exact path, new files included, and
   marked as protected; a comment can't add one. Intake accepts such an issue only when its author has write access
   to the repository (GitHub's `permission` `admin` or `write`, not an organisation's membership, which may be
   read-only), rejects anyone else's, and sends a list that's incomplete or names only a folder to NeedsInfo. It
   writes the paths to `protectedFiles` in `intake.json`, and `job.cs move <n> spec` asks GitHub again, refusing an
   author without write access with `Job.UntrustedAuthor`. The move records the files it checked in the job's
   history, and the Gate trusts only those, so a list written or changed after the move names none. That record stays
   in `job.json`, though sandboxed agents can write it: the same sandboxed commands can also write the Gate's own
   code, so moving the record wouldn't stop them, and a person reads every protected change before it's pushed.
   With `personReviewsProtected` `false` nobody does, and the reviewers, the approver and CI are what's left.
   `job.cs next` doesn't judge the paths an issue names: intake does.
2. **The spec and the build.** The spec-writer repeats `protectedFiles` in the spec's Files section, marked as
   protected, and the builder may change those files and no other protected one.
3. **The Gate.** A protected file the branch changes that `protectedFiles` doesn't name fails the gate with
   `Gate.ProtectedPath`, as does one the Workshop owns (`owned` in `factory/workshop.json`) whatever intake says. The
   job goes back to the builder, and the same failure in the next Round escalates it. The named files it changed are
   listed in `gate.json` as `protectedChanged`; then `gate.cs --push` doesn't push but prints `HELD`, and `gate.json`
   has `held`. With `personReviewsProtected` `false` it pushes them, resting on no go-ahead, and `gate.json` has
   `noPersonReview` and no `held`.
4. **The person's review.** The reviewers judge the held job's local `review.diff`, always with the security reviewer.
   On a pass the job escalates with the note "protected paths: held for a person": the orchestrator shows the person
   the full diff, the reviews and the protected files, each with its tightening verdict (below), and comments a
   summary on the issue (the files, each with its tightening verdict and reasons, and the reviewers' verdicts, with
   no diff). A job the Gate's line says no person reviews isn't held, so it goes from Review to Approve like any
   other, and the approver doesn't escalate a file `gate.json` lists in `protectedChanged` for its path alone.
5. **The go-ahead.** `job.cs move <n> approve --go-ahead <head>` on a held job also records the `git patch-id
   --verbatim` of `git diff <main>...<head> -- <files>`, over the files intake lists and `gate.json`'s `addedFiles`,
   read with 3 lines of context and with 10, joined with a hash of those files' modes and paths at the head
   (`JobEvent.ProtectedPatch`). `<main>` is the commit GitHub
   answers for `main`, never a name in the checkout, and the move is refused when it can't be verified. A patch-id
   ignores line numbers but hashes the context lines, so the wide one ties each hunk to the 10 lines on each side of
   it. The go-ahead holds only while the branch's protected changes still have that id. So a merge of `main` that
   changes only other lines of those files doesn't end it, lines added above the job's changes included. A change to
   the job's own protected changes does, and so does a change by `main` to them or to a line within 10 lines of them
   (`Job.GoAheadLapsed`). Review findings end it too, once the approver sends the job back: a move from Approve to
   Build with `--end-go-ahead` ends the go-ahead in `job.json`, and an older note ending in `; go-ahead ended` still
   does, so `job.cs go-ahead` refuses it with `Job.NoGoAhead` and the Gate no longer pushes on it, however the next
   Round's reviews go. `gate.cs <n> --release`
   then pushes the approved head as it is, once it matches the go-ahead and a passing `gate.json`, without rerunning
   the checks. It asks the origin check right before that push, as a `--push` run does before it judges: a local
   `origin/main` that isn't GitHub's `main`, or a repository that isn't trusted, pushes nothing
   (`Gate.OriginMismatch`, `Gate.OriginUnverified`). The draft pull request (unless one is open from an earlier Round),
   the approver, the Merge Gate and the
   merge go on as for any job, and a later Gate run on the job pushes without holding while the go-ahead covers its
   protected changes. A Merge Gate that holds pushes nothing, so the job escalates for a person again instead of
   merging.

With `gate.jobsMayAddFiles` `true` in `factory/config.json`, `false` when left out, a Workshop job may also change or
add a protected file the issue doesn't name. The Gate lists each in `gate.json` as `addedFiles` and in
`protectedChanged`. `.claude/settings.json`, `.claude/settings.local.json`, `.claude/hooks/**`, `factory/workshop.json`
and the paths `gate.issueMustName` lists still need the issue to name them, and a file the Workshop owns is always
refused. While the main checkout's `factory/config.json` or the one GitHub's `main` holds says `true`, the Gate compares
every path a Workshop job changed with all of these, with the protected paths and with `humanPaths`: in any letter case,
with a look-alike character read as the letter it resembles, and with an entry in the place of a folder above such a
file. So a path that only stands for a protected one is added or refused as that one would be, and one that only stands
for a `humanPaths` file is listed in `humanPaths`. The issue's author needs write access: the Gate asks GitHub for it
whenever a job would add a file, and the `JobEvent.AuthorCanWrite` the move to Spec saves is only a record. The setting
counts only when the main checkout's `factory/config.json` is the file GitHub's `main` holds, and its
`factory/workshop.json` is too, or GitHub's `main` has none: while that `factory/workshop.json` isn't, a protected file
the issue names is refused too. Steps 1 to 3 above don't stop a file the setting lets a job add.

`personReviewsProtected` `false` counts only when the main checkout's `factory/config.json` is the file GitHub's `main`
holds: otherwise a person reviews, and the push is held. `gate.cs` prints `NO PERSON REVIEW <issue>` on such a run, and
`/workshop` and the approver go by that line, never by `gate.json`'s `noPersonReview`, which stays only as a record. A
worktree that isn't clean is refused with `Gate.DirtyWorktree`, which names the files, and `/workshop` waits only when
all of them are a sandbox's placeholders, untracked empty files or links to `/dev/null`: it runs the gate again a
minute apart, at most 30 runs, and stops for the person otherwise.

A held job stays at Escalated, so it counts against `concurrency`; `humanPaths` escalate at Approve only when no
go-ahead holds and the Gate's line doesn't say no person reviews, since the go-ahead on a held push is also the person's
decision on them and, where it does, the approver judges them (the one exception is a job at Approve for
rulings, where the approver answers first), and the owned files stay out
of every job's reach. The Gate pushes outside the sandbox, and sandboxed commands can write the git config of the
job's worktree and of its checkout: an SSH command, a credential helper, a remote's address, a hooks folder. So no
push, held or not, runs there (`GitBranchPush`). It goes from a new bare repository of the Gate's own, in a
folder only its user can open, made in the person's cache folder (`.cache` in their home, `GateFolder.Cache()`),
filled by a fetch of the judged commit from the worktree and removed afterwards, to
`https://github.com/<repository>.git`: the `repository` `factory/config.json` names, and only when the
person's `WORKSHOP_TRUSTED_REPOSITORIES` lists it, as for the origin check; otherwise nothing is pushed
(`Gate.OriginUnverified`). The checkout's `origin` is never read. The person's own git config still counts, so
their credential helper, their SSH command and an `insteadOf` of theirs work. No hook from a hooks folder runs,
whoever's config names the folder; a hook the person's own config names by itself (`hook.<name>.command`) still
does, since that repository reads only its own config and the person's, which a job's commands can't write. The
sandbox lets a job's commands write `$TMPDIR` but not that cache folder, so the repository is never
made in `$TMPDIR`: with no home to find the cache folder in, or one where the folder can't be made, nothing is
pushed (`Gate.GitFailed`). The go-ahead's protected patch is read in a repository made there the same way, and so
is the one `clean.cs` reads and deletes remote branches from. Cleanup never uses the checkout's `origin` either: it
lists the branches at that same address (`git ls-remote`), fetches a merged pull request's head by its id to ask
whether a branch is behind it, and deletes a branch with a push that names the commit it was listed at
(`--force-with-lease`), so one that moved meanwhile stays. It asks GitHub for the pull requests of that repository
by name, through the `gh` runner `job.cs` gives its issue and pull request calls too (`CleanCli.Gh`): for a trusted
repository it fills `{owner}` and `{repo}` in a call's endpoint itself and tells `gh pr ready` the repository with
`--repo`, so `gh` reads nothing from the checkout's `origin`. With no trusted repository that runner refuses each
call without running `gh`, which would ask the repository `origin` names, and the call fails with `GitHub.Failed`;
`job.cs` commands that call no GitHub, such as `stop` and `list`, keep working. `clean.cs` then prints one
`SKIPPED origin:` line and a `KEPT local` line for each local branch, asks for no pull request and deletes nothing,
since only the repository the checkout's `origin` names could say what merged. Its `git branch -D`, `git worktree
remove` and `git worktree prune` run in the checkout with no hook, from a hooks folder or named by the config itself.
The prune, `clean.cs`'s and the Gate's after it removes its own worktree, is skipped while any worktree git lists,
other than the main checkout, still has its folder on disk with no `.git` in it, wherever that folder is: git would
drop that worktree's record too, and a later run would delete the branch kept for it. The worktrees are listed
afresh right before the prune (`git worktree list --porcelain -z`), and a listing that fails skips it as well. A
folder counts as still there unless it is shown to be gone, so one whose name isn't UTF-8, or that can't be looked
at, as below a folder that can't be searched, skips the prune too. A worktree whose folder is gone still loses its
record.
Every other command it runs there goes through `WorktreeGit` too, on every path: the `git for-each-ref` and `git
worktree list` each run starts with, and the `merge-base`.
A job's commands can also hide uncommitted work from `git status`, so the status the Gate and `clean.cs` ask
(`WorktreeGit.StatusAsync`) reports it too: an untracked file hidden by `status.showUntrackedFiles`, by the person's
ignore file or by `info/exclude`, a file only an untracked or edited `.gitignore` hides, and every file with an
assume-unchanged or skip-worktree mark, in a submodule as well. The Gate then calls the worktree not clean, and
`clean.cs` keeps it (`its worktree has uncommitted changes`). Only a committed, unchanged `.gitignore` still hides a
file, so that is the way to ignore one in a job's worktree: a file only the person's own ignore file or
`info/exclude` names counts as uncommitted. A file whose name isn't UTF-8 stays hidden only inside a folder such a
`.gitignore` ignores, and fails the status anywhere else. Where `info/exclude` names a folder, git stops there and
never says what a committed rule makes of a file in it, so such a file is asked about once more, of the `.gitignore`
files alone, and so is the folder that stands in for a name that isn't UTF-8: it stays hidden when they ignore it
and each one in the folders above it, down to the first folder they ignore, is committed. An uncommitted
`.gitignore` inside a folder a committed rule ignores, as a package brings its own, isn't counted. git lists what
an ignored folder holds, and never the folder alone, once the index names a file in it, so a folder listed that way
is asked about again against an index that holds nothing, where an ignored folder is listed alone. A repository
inside the worktree that no committed rule ignores is reported as `?? <path>/`. A marked `.gitignore` that is no
plain file on disk (a named pipe, a link, a folder) counts as changed and is never hashed.
git's status trusts the size and times the index holds for a file, which a job's commands can make equal to an edited
file's, so the status compares contents itself: every tracked plain file git's status didn't list and no mark covers
is hashed with every filter off (`hash-object --no-filters`, and once more as git would store it only when that id
isn't the index's, since a committed `.gitattributes` can convert it), and one whose contents aren't the index's is
marked `M`. A file a committed `.gitattributes` converts, such as a CRLF checkout, isn't reported. A tracked path that
is on disk and is no plain file is reported the same way and never opened or hashed, and a tracked path that can't be
looked at, as in a folder its user may list but not search or with a name part too long for the file system, fails the
status, edited or not, before anything is hashed (`<worktree> has a tracked path that can't be looked at (<path>), so
its changes can't be read.`). Filters stay off, so a file whose committed contents only a filter program makes (Git
LFS, for example) now always counts as changed, where the index's cached entry used to make it look clean. A tracked
file whose name isn't UTF-8 can't be asked about by name and fails the status, as an untracked one does (`<worktree>
has a tracked file whose path isn't UTF-8 (<path>), so its changes can't be read.`), so the Gate refuses a job whose
branch holds one with `Gate.GitFailed`, where it used to judge it. A git conversion set outside a committed
`.gitattributes`, in the worktree's or a populated submodule's own config or files, is refused before its `git status`
runs (`<folder> sets a git conversion outside a committed .gitattributes (<setting>), so its changes can't be read.`):
`info/attributes`, `core.attributesFile`, `core.autocrlf` or `core.eol`, the first of them in that order, in the
scopes `local` and `worktree` whatever the value; the person's own config refuses nothing. An `info/attributes` counts
when anything is in its place but an empty plain file, and it is never read: one its user may not open for writing is
refused even when it's empty, since it can't be looked at. When git doesn't say where `info/attributes` is, answering
a blank path, the status fails before `git status` runs (`git rev-parse printed no path for <folder>'s
info/attributes, so its changes can't be read.`). Files git lists nowhere are found by a look at the disk: a
submodule's folder that holds no `.git` but holds a file or a link, at any depth, is refused (`<folder> is no
repository of its own, so its changes can't be read.`), and an entry named `.git` below the worktree's top level,
whether or not it is a repository's, counts as uncommitted work unless a committed `.gitignore` ignores it: a folder
that holds a file, and any other entry even when it's an empty file, a link or a named pipe, which is never opened or
followed. It is reported for the topmost folder that holds no tracked file, or as `?? <path>/` for such a folder and
`?? <path>` for any other entry beside tracked files. The name is compared as the status sets `core.ignoreCase`, so
`.GIT` counts on macOS and Windows, and a name that only starts with `.git`, such as `.github`, never does. A folder
whose name isn't UTF-8 can't be looked into, so it fails the status, even an empty one (`<worktree> has a folder whose
path isn't UTF-8 (<path>), so its changes can't be read.`), unless git's status already lists it, a folder above it or
anything in it, or a committed `.gitignore` ignores a folder above it. A folder git only warns it could not open
(`warning: could not open directory`, from `git status` or the listing of ignored files, both run with `LC_ALL=C`)
fails the status with that warning, even when a committed rule ignores the folder. Every git command of a status has a
time limit of 2 minutes: one that doesn't answer, as git doesn't on a named pipe in the place of a `.gitignore` or of
a `HEAD`, is stopped and fails the status (`git didn't answer in time in <folder>, so its changes can't be read.`),
and nothing else of it runs.
The index that must not exist is named in the person's cache folder, never in `$TMPDIR`, which a job's commands can
write, and with no cache folder the status fails before any git command (`The person's cache folder is missing (no
home folder), so <worktree>'s changes can't be read.`).
The settings that make git compare less are set too, as one set of shared overrides on every command of the status
that reads the index or the worktree: `core.excludesFile` (nothing), `core.fileMode` and `core.symlinks` (`true`,
`false` on Windows), `core.trustctime` (`true`), `core.checkStat` (`default`), `core.untrackedCache` (`false`) and
`core.ignoreCase` (`false`, `true` on macOS and Windows). So on a file system without modes or links a file can
count as changed, which keeps a worktree. A worktree or a submodule whose top-level folder is another one
(`core.worktree`) is refused, since git would answer for that folder, and so is a submodule's path that leads out of
its place: an empty, `.` or `..` part, and on Windows a backslash or a colon. A folder that holds no `.git` of its
own inside another repository's checkout is refused too, by a look at the disk before git is asked (`<worktree>
holds no .git of its own, so its changes can't be read.`): git there would answer for the checkout around it, which
ignores `.worktrees/`. A `.git` is a plain file that isn't empty, or a folder that holds a `HEAD`: a named pipe, a
socket, a device, a link to one and an empty file are none, and none is ever opened. A `.git` folder with a `HEAD`
inside another checkout is asked about first of all (`--git-dir=.git rev-parse --git-dir`), and one git doesn't take
for a repository is refused the same way. The Gate then fails the read, and `clean.cs` keeps such a worktree.
`clean.cs`'s removal asks that status a second time and keeps the worktree when it reports anything. Only then,
right before `git worktree remove`, does it list the filters and the hooks it turns off, so one written while that
status ran is off too; a status lists its filters again the same way right before its own `git status` and right
before `hash-object`, the commands of it that would run one, in a populated submodule's status as well. The
removal then carries the shared overrides and `status.showUntrackedFiles=normal` for git's own check. The moment
between the last status and `git worktree remove` is accepted: work hidden in it is deleted with the worktree, and
`clean.cs` doesn't change how it removes one. That is a file hidden in that moment by `info/exclude`, by an
uncommitted `.gitignore`, by an index mark or by an edit the index's cached entry covers, which git's own check
doesn't see. A filter or a hook written after the last
listing and before the command it guards (right before `git status`, `hash-object` or `git worktree remove`) isn't
turned off either: no listing can close that moment.
The baseline counts in a folder made in the same cache folder (`gate.cs` passes it; without one the count is refused
with `Gate.GitFailed`, never falling back to `$TMPDIR`) and removed as the repositories are. Its `git worktree add`
runs in the checkout too, so it goes through `WorktreeGit`: no filter and no hook that config names runs, a blob the
checkout lacks is never fetched, and a checkout whose own config holds a conditional include (`includeIf`) gets no
worktree at all, since what it brings in only for the new worktree no lookup in the checkout lists. Neither does
one whose own `config.worktree` holds any include: git copies that file into the new worktree's git dir, where a
relative path leads to another file. A plain include in `.git/config`, which both read, stops nothing. The baseline's
forced `git worktree remove` and its `git worktree prune` run the same way, with every hook off. The Gate's checks
still run
the branch's code
and tests, as for any job, which is why a person reads a protected change before the push and not after, where a
person reads it at all. That the
Gate runs the main checkout's `checks.sh` and never the branch's, a job that changes the Workshop's own engine
included, is pinned by
`GateTests.GateJobAsync_Checks_RunsTheMainCopyInTheWorktreeAndKeepsItsOutput`. It doesn't cover what that `checks.sh`
runs: the test projects and the linter settings come from the branch, so the person's read of the held push is what
guards those or, with `personReviewsProtected` `false`, the reviewers, the security reviewer among them, and the
approver.

Here `humanPaths` includes the pre-push hook (`.github/hooks/**`), because it runs outside the sandbox like
`.claude/hooks/**`. The agents (`.claude/agents/**`), `factory/bin/gate.cs` and the Gate's code
(`factory/src/Workshop/Gates/**`) stay out of it. Every change to them is protected, so a person reads it, with its
reviews, while the push is held, and the security reviewer looks at tools an agent gains and at checks the Gate
loosens. A second stop at Approve would make nearly every engine job wait twice and tell the person nothing new. With
`personReviewsProtected` `false` neither stop happens, and the security reviewer and the approver are who looks.

For each file in `protectedChanged` the Gate also writes a verdict to `gate.json`'s `tightening` (`Tightening.Judge`):
`tightens`, `loosens` with reasons, or `cantJudge` with why. It compares the file where the branch left GitHub's
`main` with the file at the branch's head, both read from git's objects with `--no-replace-objects`; an added file
has no side before and a deleted one none after. The Gate's tightening check is advisory: no verdict fails a job,
holds or releases a push, or skips a person. It judges four kinds of file, and any other path is `cantJudge`:

- **Workflows** (`.github/workflows/**/*.yml` and `*.yaml`). The workflow's `permissions:` block and each job's own
  are judged apart, with levels none, read and write: a scope that rises, `read-all` or `write-all` over less, or a
  block that's dropped `loosens`, and a new block where the repository's default applied before is `cantJudge`. A
  new job is compared with no permissions. An added `pull_request_target` or `workflow_run` trigger `loosens` too,
  as do each `secrets.<NAME>` the file didn't hold, any other new line naming `secrets`, and each new `uses:` value,
  which is named as unpinned unless its ref is a full 40-character commit id. A deleted workflow `tightens`.
- **`.claude/settings.json`**. An entry removed from `permissions.deny`, `permissions.ask`,
  `sandbox.filesystem.denyWrite` or `sandbox.filesystem.denyRead` `loosens`, as does one added to
  `permissions.allow`, `sandbox.filesystem.allowWrite`, `sandbox.filesystem.allowRead` or
  `sandbox.excludedCommands`, `sandbox.enabled` no longer true, and the file's removal. Any other key whose value
  differs, such as `hooks`, is `cantJudge`.
- **Agents** (`.claude/agents/*.md`, the folder's own files). In the frontmatter, a tool added to `tools`, a new or
  changed `mcpServers` server, a `tools` list removed and a new agent without one `loosens`, a `tools` key with no
  value or a blank one counting as no list; a change to any key but `name`, `description`, `model`, `tools` and
  `mcpServers` is `cantJudge`. A change to an existing agent's `name`, `description` or `model`, one added or removed
  included, is `cantJudge` when nothing in the frontmatter loosens. A change to an existing agent's text below the
  frontmatter is `cantJudge` when nothing in the frontmatter loosens. A deleted agent `tightens`.
- **`factory/checks.sh`**. The head must keep every non-blank line from before, as the same line in the same order:
  one removed or commented out `loosens`, naming its old line number, and so does the file's removal.

There's no YAML package: a strict line reader reads block mappings and sequences of one-line scalars and skips block
scalars. A tab in indentation, an anchor, alias, tag or merge key, a flow mapping, a scalar or flow sequence that
runs past its line and a key given twice are each `cantJudge` with the line, as is settings JSON that doesn't parse
or gives a key twice. So is a line holding a carriage return that doesn't end it, a next-line character or a line or
paragraph separator, where GitHub's parser would start a new line. A reason shows the text it quotes from the branch
on one line, with control and format characters and every other code point a move's comment hides as spaces, and cut
at 200 characters. The verdict doesn't judge what code does: a changed `run:` step or a line added to `checks.sh`
leaves a file `tightens`, so `tightens` means only that none of the above widened.

`Directory.Packages.props` stays open, but the approver escalates any new package.

A session's own git commands run outside the sandbox too, in checkouts whose git config a job's commands can write. The
safe git command of the `workshop` and `branch-review` skills fetches only from `https://github.com/<repository>.git`,
the trusted repository, and takes the programs that reach a remote or sign only from the person's own git config. It and
the format command first make the status command's two looks, and stop with `NO WORKTREE` when git would answer for
another folder. Before any command but a `log`, the safe git command also refuses a link in the git dir that git would
write through, with `LINK IN GIT DIR`.

A sandboxed command's placeholder at the main checkout's `.git/config.lock` makes each write to that git config fail
while the command runs. These steps write it, or would:

- `git worktree add -b <branch> origin/main`, by the builder and at the start of a manual job, would save the branch's
  upstream. Both give `--no-track`, so git writes no config and the lock doesn't stop them.
- `git branch -D`, by `clean.cs`, removes the branch's section from the config. When git deletes the branch and can't
  write the config, `clean.cs` prints git's error as `WARNING local <branch>:` under the `DELETED local` line. When git
  doesn't delete the branch, it prints the error as `KEPT local <branch>:`.
- `doctor.cs --fix` sets an unset `core.hooksPath`. When git can't, the pre-push hook stays `MISSING`, with the command
  to run.
- `git config core.hooksPath .github/hooks`, which a person runs once per clone, fails with git's own error: run it
  again once the sandboxed command has ended.
- `git worktree add <dir> -b <branch> origin/main`, as the main-checkout hook tells a session to run, still saves the
  branch's upstream: give it `--no-track` too.

## The manual track

Work a person wants to write by hand still goes through the pipeline, so it gets a spec, the checks, the reviewers and a
pull request like any job. No path requires it: a protected change an author with write access files goes through the
builder (above). Its issue is labelled `manual-run`, not `workshop`, so the queue never picks it up: a person starts it.
The seeded config lists `manual-run` in `labels.exclusive`, so `job.cs next`, and with it `/workshop run`, skips it even
when both labels are on it. `/workshop retro` lists the ones closed without a job. The suggestions a person picks from
a retro it files following `factory/triage.md`, labelled `needs-triage` for a person or `/triage` to label, never
`workshop`. In a repository with `factory/workshop.json`, a suggestion that changes a file its `owned` list holds goes
to the repository its `source` names only when the person picks that, and otherwise into the app as `manual-run`.

A reapply of the Workshop is the exception: a person works it outside the manual track, on a branch
`chore/<issue>-reapply-workshop` whose pull request closes its issue. It replaces the engine, the agents and the Gate,
so a job would be checked by the version it's replacing (`gate.cs` runs the main checkout's `checks.sh`). The new
version was reviewed in the Workshop's own repository before its Release; the reapply's review is its diff and the
checks. `workshop-update.yml` opens the issue and the pull request for each newer Release with auto-merge armed, so it
merges itself once `Checks` passes; closing the pull request and its issue declines that Release. The pull request
also closes each open `manual-run` issue that tracks the Workshop's issues (`<source>#<n>` in its body) when the tag
delivers every one: closed as completed by a pull request whose merge commit the tag has.

How often a Release goes out is the repository variable `RELEASE_CADENCE`, which `release.yml` reads. Unset, each merge
to `main` publishes one. Set to `milestone`, as the Workshop's own repository has it, a merge publishes nothing, and
closing a milestone publishes one Release of every pull request merged since the newest, once one of them is in a closed
milestone, bumped by the largest `semver:*` label among them. The version comes from that bump, not from the milestone's
title: closing an empty milestone publishes nothing, so the next can be named a version ahead, and the run warns when a
milestone's title names a version other than its tag. Its one blog post lists them and gathers their Merge Danger under
"Before you reapply", so a repository reads what its reapply needs in one place, and a change that needs a target's
config ships when the milestone closes, not on its own merge. The `Milestone` check fails on a person's pull request
with no milestone, and a run of `release.yml` by hand still releases at once, for a hotfix. Once a milestone's close has
released, the `next-milestone` job opens the next patch milestone, named from the newest Release's tag (`v0.3.12` opens
`v0.3.13`), unless one by that name exists; a person renames it for a bigger bump, and closes it. A job's pull request
takes its issue's milestone, so such a repository sets `queue.requireMilestone` in `factory/config.json`, and `job.cs
next` leaves an issue without one in the queue until a person gives it one. The check is its own workflow,
`milestone.yml`, rerun when the milestone or title changes, so CI runs once per push: opening a pull request with its
milestone would otherwise start CI twice, and the run the other cancelled could stand as its check. After a merge,
`/workshop` waits at most 15 minutes for the Release's blog pull request to merge, and skips that wait when
`RELEASE_CADENCE` is `milestone`, since no merge opens one there.

At each Release, a person runs `retro.cs` and reads `## Follow-ups by file`, the number of jobs whose follow-ups name
each file. From those counts the person decides which files join or leave the list of files jobs keep coming back to. No
script changes that list.

1. **Hand in.** `/workshop manual <n>` starts the job on the manual track (`job.cs new <n> <title> --manual`) and runs
   Intake and Spec as for any job. Starting it labels the issue `workshop:in-progress` beside `manual-run`. The
   orchestrator tells intake, the spec-writer and the spec reviewer it's a manual job, outside the issue text, so
   they accept, spec and pass protected paths they'd otherwise refuse; the issue can't say so for itself. The job
   then parks at Build, the orchestrator creates its worktree at `.worktrees/<n>` on the usual branch, and reports
   the spec's criteria. The builder never runs.
2. **Build.** The person works test-first in that worktree and commits, without pushing. The Workshop doesn't write a
   manual job's change, but the person can ask the orchestrator to: it writes it in the worktree, shows the diff, and
   commits only on the person's word. Either way the builder never runs, and the Gate, reviewers and approver judge
   the change as for any manual job.
3. **Hand back.** `/workshop manual <n> ready` moves the job to Gate and runs Gate, Review and Approve as for any job.
   Whatever would go back to the builder (a failed gate, review findings, the approver's changes, failed checks) goes
   to the person instead, in `feedback.md`, and the job parks at Build again until the next `ready`. Rounds count as
   for any job.
4. **Merge.** The approver's verdict is advisory: on approve or escalate, the job escalates with its answer and the
   protected files changed, and merges only on a person's go-ahead. The go-ahead holds until the job escalates again:
   a failed check or a conflict with `main` after it goes back to the person, and once Gate and Review add no
   `critical` or `warning` finding the job merges without asking again. Meanwhile the orchestrator may make only
   mechanical fixes itself (a rerun, `dotnet format`, a wrapped line, both sides of an adding conflict).

A manual job's change can belong upstream: the engine (`factory/src`, `factory/bin`,
`factory/tests/Workshop.Tests.Unit`, `factory/checks.sh`) changes only in the Workshop's own repository, so the fix is
made there and arrives in a reapply, and the job has nothing of its own to merge. Once the reapply's pull request has
merged, `job.cs move <n> delivered --note "<what delivered it>"` ends the job at `Delivered`: from Build or Escalated,
on the manual track only, and with a note. A Workshop job can't end that way, so it never skips its Gate or Review.
The move clears the issue's label and frees the job's `concurrency` slot; `clean.cs` keeps its branch and worktree,
which no pull request merged, for the person to remove. `/workshop retro` counts it as ended under Manual jobs.

`/workshop run` skips a manual job parked at Build, as it skips an escalated one; it still counts against
`concurrency`, since its branch is open.

**The Manual Gate** is the Gate on a manual job: every rule but protected paths. The protected-paths rule keeps the
builder, which works from issue text, out of the files that decide how jobs are checked, reviewed and merged, but the
ones an issue by an author with write access names. A person changing them on purpose is the reason for the job, so
failing it would only send the work outside the Workshop. Instead the Manual Gate lists those files in `gate.json` as
`protectedChanged`: routing adds the security reviewer whenever it lists any, and the escalation names them, so the
person deciding the merge sees exactly what changed. Test-first, coverage, the test count and the kind's rules still
apply. `retro.cs` counts manual jobs apart, so a person's rounds don't skew the builder's numbers.

## Backing out

Every change made through the Workshop must be able to come back out. What it takes depends on how far the change got.

- **One job:** a job is one issue and one pull request, squash-merged, so it lands on `main` as one commit, and `git
  revert` of that commit backs it out, in a pull request of its own like any change. A job's change is never folded into
  another pull request, so no revert takes something else with it.
- **Already released:** a revert fixes `main` only. Once the change went out in a Release and the apps reapplied it,
  backing it out also takes a new Release with the revert in it, and a reapply in each app: its `workshop-update.yml`
  opens one within a day, or run it by hand, or run `reapply.sh` on the app.
- **Back to a Release:** each Release is a tag (`vX.Y.Z`), a known point to return to. Don't reset `main`, which the
  ruleset forbids: revert every commit since that tag in one pull request, release it, and reapply the apps. If the
  plugin changed since then, move the pin in `personal/settings.json` (`extraKnownMarketplaces.workshop.source.ref`)
  back to that tag in a pull request of its own, as `CLAUDE.md` asks for any change of the pin.
- **The person's machine:** a change under `personal/` or `plugins/` that reached a machine is undone there by running
  `personal/install.sh` again once the revert has merged.
- **GitHub itself:** a revert doesn't touch what a change did on GitHub, such as labels, milestones, rulesets or
  repository variables. These rarely change once set, so the pull request template asks, under Merge Danger, for a line
  naming any such change and how to undo it by hand. Merge Danger reaches the Release's blog post under "Before you
  reapply", so the line does too.
- **A change that breaks the Workshop:** once a change to the Workshop's own engine, agents, skills or checks has
  merged and broken it, it's fixed by hand, with `/workshop manual <n>` or on a plain branch, not by a queued job that
  the broken Workshop would build and judge.

## Visual snapshots

E2E tests take screenshots with Playwright and compare them byte for byte with `.verified.png` baselines in a
`Snapshots/` folder beside the tests, through a small helper of our own (`tests/UI.Tests.E2E/Snapshot.cs`). A mismatch
writes a `.received.png` beside the baseline. The browser runs in Playwright's Docker image, so every machine renders
the same pixels (decided 2026-12-07, with the helper chosen over Verify, whose build now needs a sponsorship
declaration). Baselines aren't protected, since real UI changes need new ones, but:

1. `checks.sh` never accepts a new snapshot.
2. The gate fails when a baseline changes on a job intake didn't flag `ui`.
3. The builder lists each changed baseline in `build.md`, and the UI reviewer compares old and new images.
4. The approver escalates any baseline change the spec didn't ask for.

## Browser

- **UI reviewer:** `factory/bin/shoot.cs` starts the app on the job's port and captures each changed page, and each page
  that uses a changed component, in Light, Dark and two Palettes, saving PNGs to the job folder. Deterministic, all .NET.
- **UX reviewer:** [Playwright MCP](https://playwright.dev/dotnet/docs/getting-started-mcp) with `--isolated`, so jobs
  never share a browser, to click through flows.
- **Ports:** the builder gets `5100 + 10n`, UX `5101 + 10n` and UI `5102 + 10n`, where `n` is the job number.
- **Sign-in:** Admin pages need Auth0, so both reviewers look at the preview host (`preview/UI.Preview`): the app's own
  `Program` on a loopback port, with a made-up Admin and a made-up Management API swapped in. No fake sign-in path is
  added to the app. This replaces signing in as real test users (decided with #175): Auth0 refuses the per-job ports,
  and real sign-in would put the Tenant's Users into the screenshots an agent reads.

## CI

Every repository runs the same `.github/workflows/ci.yml`, which `apply.sh` copies from `templates/` on each apply: one
`Checks` job that installs the SDK and linters, loads `TEST_ENV` and runs `checks.sh --merge`. It lives in `templates/`
and not beside the owned files because the Workshop's own repository runs a different `ci.yml`. What one repository needs
beyond it goes into the `ci` section of its `factory/config.json`, which `ci.cs` reads before `Run checks`:

```json
"ci": {
	"env": { "ASPIRE_ALLOW_UNSECURED_TRANSPORT": "true" },
	"setup": [ "bash .github/ci/expose-dnx.sh" ],
	"prePull": [
		{ "image": "mcr.microsoft.com/playwright:v{tag}-noble",
		  "tag": { "file": "tests/UI.Tests.E2E/BrowserServer.cs", "pattern": "PlaywrightVersion = \"([^\"]+)\"" } }
	],
	"prePullTimeoutMinutes": 10,
	"testEnv": true
}
```

- `env`: variables every later step gets. `NODE_OPTIONS` and `GITHUB_` and `RUNNER_` names are refused, since the
  runner refuses or ignores them.
- `setup`: commands run in order, in one `set -euo pipefail` script, before the checks.
- `prePull`: images pulled in their own step under `prePullTimeoutMinutes` (10 when left out, at most 15 of the job's
  30), so a stuck registry fails there and says so, not as a test fixture's timeout. An image with `{tag}` reads it from
  the first group of `pattern`'s first match in `file`, so it follows the version the tests use. What it reads must be a
  Docker tag (letters, digits, `_`, `.` and `-`), and the file can't be reached through a symlink: the file may be one a
  job can change.
- `testEnv`: whether the tests need the `ci` environment's `TEST_ENV`, so `doctor.cs` checks it's set. The template
  names `TEST_ENV` in every repository, so with a `ci` section the doctor goes by this and not by the workflow.

A repository whose own `ci.yml` differs from the template keeps it until its config has a `ci` section, even `{}`:
`apply.sh` refuses before then, printing how the two differ, so what that copy did is moved into the config and not lost.
It prints the difference again when it does replace that copy, for whoever reads the reapply.
Once `factory/workshop.json` lists the file, it's the Workshop's, and every apply overwrites it.

## The triage proposal

In the Workshop's own repository, `.github/workflows/triage.yml` comments a triage proposal on each new issue, so one
doesn't wait unlabelled until a person runs `/triage`. It runs when an issue is opened, and only for an author with
write access: a first job reads the repository's permission for that account from GitHub, and goes on only on `admin`
or `write`. Without `ANTHROPIC_API_KEY` in the `triage` environment it logs a notice and passes.

Claude (Sonnet, at most 30 turns) only reads the checkout: its tools are `Read`, `Glob` and `Grep`, kept inside the
checkout and out of `.git`, with no shell, no file changes and no web access. It follows `factory/triage.md` and
`docs/agents/triage-labels.md`, takes the issue's title and body as data, and answers with one decision (`workshop`,
`manual-run` or `needs-triage`) and a comment: what the issue lacks for the queue, how to split it and what it's
blocked by. Its answer also says whether anything in the issue must be fixed first (`mustFix`), whether an open issue
looks like a duplicate of it (`likelyDuplicate`) and which open issues it must wait for (`waitsFor`).

Of the other open issues it reads only what a step writes into the checkout before it runs, with the job's token:
`open-issues.md`, which lists the number, title, labels and open blockers of every other open issue whose author has
`admin` or `write` permission on the repository, and the files in this repository named in the code spans under its
body's level-2 headings that name Files or Change, or in its whole body when it has no such heading, and none of its
body's other text. An issue by anyone else is left out whole, its title included: the step reads the
repository's collaborators in one paginated call, then lists the open issues of each account with `admin` or `write`
permission on its own, so an issue by anyone else never counts toward a listing's limit. A listing answers at most
1,000 issues, and each issue's own author is still checked against those accounts. For each listed issue that names a
file the new issue also names, Claude proposes a "blocked by" link or a split, listing the shared files. When a listed
issue looks like a duplicate of the new one, by a near-identical title or by the same files for the same purpose, the
proposal says so first, names it and decides `needs-triage`, so a person decides which one stays. When the
collaborators or any one account's open issues can't be read, the file says so, triage goes on, and the proposal says
it checked no other open issue.

The workflow's own steps do the writing, with a token that has `issues: write` and `contents: read` and nothing else:

- They post Claude's comment once, and not at all when the decision isn't one of the three or the comment holds the API
  key or the token.
- They add `needs-triage` when that's the decision.
- They never add `manual-run`, remove a label or change the issue's title or body. Claude itself writes nothing.

While the repository variable `TRIAGE_QUEUES` is `true`, the workflow queues a clean issue by itself. A step between
Claude's and the comment's takes the answer as a claim: it checks every field of it, and reads the rest again from
GitHub and the checkout. An issue is clean when all of these hold:

- The decision is `workshop`, nothing must be fixed first, and no duplicate is likely.
- `open-issues.md` holds the list of the other open issues, not the note that they couldn't be read.
- The issue, read again, is open, isn't in the `Later` milestone, has the title and body the event gave Claude, and
  has none of the labels in `labels.exclusive` in `factory/config.json`.
- Each issue it waits for is in that list, is open, isn't labelled `on-hold` or in the `Later` milestone, and doesn't
  already wait for the new issue, directly or through other open issues.

For a clean issue the step writes in this order, so the queue never sees the issue without its place:

1. Each "blocked by" link the issue lacks, by the blocker's id, and then it reads the links back.
2. The milestone, unless the issue has one, and then it reads the issue back: the latest version among the open
   milestones of the issues it waits for, or else the lowest open version. With no open milestone that names a
   version, none is set, and `job.cs next` leaves the issue in the queue (`queue.requireMilestone`).
3. The `workshop` label, last.

The comment then ends with a note of what was set. When the issue isn't clean, or a call fails or what it wrote
doesn't read back, the step stops there, `workshop` stays off, and the note gives the reason and any link or milestone
it set before, which it doesn't take back. An answer that lacks a field or has one of the wrong type, or a comment
that holds the API key or the token, fails the run before anything is written, the comment included.

With the variable unset or any other value, `workshop` stays a person's decision: they apply the proposal with
`/triage <n>` or by hand. The workflow isn't copied to other repositories yet (it's not in `owned.txt`).

## GitHub environments

Secrets live in GitHub environments, not repository secrets, so a workflow job reads only the secrets of the
environment it declares (`environment: <name>`). The owner's script creates them once the repository is public and the
workflow that reads each one exists (decided 2026-12-06). Until then CI runs only checks that need no secrets, which
covers the fast tier: the first test that signs in comes with the slow tier (step 11).

| Environment | Secrets | Read by | Deployment branches | Added when |
| --- | --- | --- | --- | --- |
| `ci` | Auth0 settings and E2E test users (`TEST_ENV`) | The CI test jobs | `main` and `refs/pull/*/merge` | After going public, with the CI workflow in place |
| `review` | `CLAUDE_CODE_OAUTH_TOKEN` | A GitHub Claude Review workflow, if one is added | `refs/pull/*/merge` (and `main` under `pull_request_target`) | After going public, with that workflow in place |
| `release` | `RELEASE_PR_PAT` (fine-grained), and the token for release posts | Release workflows and Update Branches | `main` (and tags `v*` if releases are tag-triggered) | After going public, with a release workflow in place |
| `triage` | `ANTHROPIC_API_KEY` | `triage.yml`, for the proposal on each new issue | `main` | With `triage.yml` in place |
| `security-audit` | `SECURITY_AUDIT_TOKEN` | No workflow in the Workshop's own repository | `main` | 2026-12-21, before any workflow reads it |

`update-branches.yml` reads `RELEASE_PR_PAT` too. `main` takes only up-to-date branches, and every merge leaves
the other open pull requests behind, so on each push to `main` it goes through every open pull request that has
auto-merge armed and is behind. It updates the branch, pinned to its head, except on Dependabot's: on those into
`main` it comments `@dependabot rebase`, once per head, so Dependabot keeps managing them. Arming auto-merge on a
pull request a person merges, such as a manual job's, then means "keep this current and merge it". It leaves
forks' pull requests alone, and without the PAT it only logs a notice, since a branch updated with `GITHUB_TOKEN`
starts no CI and Dependabot takes commands from a person, not from `GITHUB_TOKEN`.

No environment has required reviewers or a wait timer: on a private repository GitHub offers only branch rules and
secrets. Once the repository is public they become available, and stay optional.

## What a finding leads to

| Level | What it means | At Review | At Approve | What becomes a follow-up | When the Rounds run out |
| --- | --- | --- | --- | --- | --- |
| `critical` | The change is wrong as it stands: a bug in code that runs, a criterion with no real test, an exploitable hole, or a page or flow the spec asks for that doesn't work | The job goes to Build; to Spec when only tests are missing; or to Approve for a ruling when the spec forbids the fix, the fix needs the spec, or the builder disputed a finding | While it's open, the approver rules it `build` or `spec` and answers `changes`; it escalates instead when the fix needs a protected file the issue doesn't name, or a product choice the issue doesn't settle | Never | The job takes its two extra Rounds, once, and then escalates |
| `warning` | A security weakness, such as one that needs another mistake to be exploited | The same as `critical` | The same as `critical` | Never | The same as `critical` |
| `advisory` | Anything else worth fixing, such as naming, docs, spacing or hardening | Alone, it sends no job back: it waits for the approver's ruling. When another finding sends the job back, the builder gets it too | The approver rules it `build`, `spec`, `follow-up` or `drop`; `build` and `spec` send the job back. One that's really a gap counts as an open `warning` | Only when it's ruled `follow-up`: separate work, or a fix in a protected file the issue doesn't name | Ruled `build` or `spec`, the same as `critical`; otherwise the job goes on without it |

A manual job never takes the extra Rounds: its person gets the rulings and decides.

## Escalate to a human

A job whose branch changes a file matching `humanPaths` in `factory/config.json` (the sign-in, Admin access and
Management API token files) escalates at Approve, without running the approver, only when no go-ahead holds and the
Gate's line doesn't say no person reviews: the Gate
lists those files in `gate.json`, so the rule is the same for every job. The one exception is a job at Approve for
rulings, where the approver answers first: review findings sent it there before a person is asked, and the files the
Gate listed are then no reason for the approver to escalate on a `changes` answer. A held job's go-ahead on its push
is also the
person's decision on them, so right after its release the approver runs, told so, and its approval sends the job on to
the merge. Where the Gate's line says no person reviews, the approver runs instead:
a listed file's path alone is no reason for it to escalate, and what the change does to sign-in, authorization,
tokens or secrets still is. The approver also escalates a change that touches sign-in, the Admin
policy, the Management API's scopes or token handling elsewhere, `.github/`, a new package, a snapshot baseline the spec
didn't ask for, or a spec assumption that's really a product decision.

An escalation, like any other wait on a person (a dirty or diverged main checkout, or a refusal that stops the run),
ends with questions in the terminal, not only a comment on the pull request: numbered, each with its options spelled out
as the words or commands that carry them out (a go-ahead at the head the person saw, changes for Build, a follow-up on
the standing `Follow-ups` issue, a drop), and the one the orchestrator suggests, with why. The other jobs carry on
meanwhile. While a job is active, every message to the person, from `/workshop run`, the lead of `/workshop run --team`
or `/workshop manual`, a reply to what the person typed included, ends the same way: first one line naming the jobs
being worked, left out once the run itself has stopped, then a line for each manual job parked at Build for its person
that isn't stopped, then the open questions. The line on the jobs being worked names only the ones this session is
working, never one that another session works or an ended run left at its Stage, though a job `/workshop run` resumes or
restarts counts as its own. With nothing waiting on the person, the line on the jobs being worked comes last and reads
`#455 is working. Nothing needed from you.` A question about a job opens with `#<n> needs you:`, and one that isn't
about a job with `The run needs you:`. The first two kinds of line go in the terminal only, and neither is ever a
go-ahead.

The terminal scrolls, so a question about a job is also saved for the board: after the job's move, the orchestrator runs
`job.cs ask <n>` with the same question, options and suggestion as JSON on standard input, written to a file with the
Write tool and never put in a shell command. `job.cs ask` checks it (it has text, at least one option, a `say` for each
option, which is the exact words that choose it, and a `suggested` that names one of them), refuses a line break or a
hidden character in any of the texts (`Question.HiddenText`), since the Copy button would copy what the person can't
see, and saves the typed record as `factory/jobs/<n>/question.json`. It also limits the size, so one question can't fill
the board: a `question` takes at most 2000 characters, a `why` and each `say` 1000, and each `label` 200
(`Question.TooLong`), and a question has at most 10 options (`Question.TooManyOptions`). A question asked again in the
same words leaves the file untouched, so it keeps its age; changed words make it a new question. Every move of the job
deletes the file, and so does a `job.cs resume` that lifts its stop, and a `job.cs merge` or a `job.cs sync` that ends
the job, so no question outlives its wait: a refused move, a refused resume, a refused merge and a sync that leaves the
job waiting keep it.

A damaged `question.json`, a folder in its place or a file that can't be opened, never stops a job. A read of it is
`JobFile.Unreadable`, so the board shows the job without a question. `job.cs ask` refuses to write over it with
`JobFile.Unwritable` and leaves it as it was, though it replaces a file that opens but isn't a valid question. A move, a
resume, a merge or a sync that can't delete it finishes all the same and warns in one line that names the file, which
the person then removes by hand. A `question.json` that isn't a plain file, such as a named pipe or a link to one,
counts as one that can't be opened, and is never waited on. So does an empty one its user may not write, which can't be
told from a named pipe: `job.cs ask` refuses it and doesn't replace it.

The dashboard shows those questions in a **Needs you** panel above the board, the one that has waited longest first:
the job, the question, and each option with its `say` text and a Copy button for it, the suggested one marked with its
reason. With no question there's no panel. The panel only shows and copies. An answer still counts only when the person
types it in the orchestrator's session: the dashboard has no route that takes one and answers anything but a `GET` or a
`HEAD` with 405, and `question.json` is never an answer or a go-ahead. Agents can write a job's folder, so the file is
untrusted display data: it's checked again when it's read, one that isn't a valid question shows nothing and breaks
nothing, and every value is HTML-encoded. The Copy buttons need the page's only script, which is inline, fetches
nothing, holds no value from a job and is there only while the panel is.

## Before the first run

- Create the GitHub repository (`mpaulosky/Auth0-Management`) and push `main`.
- Create the labels `workshop`, `workshop:in-progress`, `workshop:needs-info` and `workshop:needs-human`.
- Add `/factory/jobs/` and `/.worktrees/` to `.gitignore`.
- Scaffold the app (solution, projects, test projects) so `checks.sh` has something to check.

## Build order

Each step is one small issue and PR, in this order:

1. Scaffold the app solution and test projects, the lint configs and the `pre-push` hook; `checks.sh` fast tier passes
   on `main`.
2. The owner's CI workflow, calling `factory/checks.sh` (see "One list of checks for the gate and CI"), with its test
   jobs in the `ci` environment.
3. Make the repository public, once the CI workflow is green on `main`: scan the whole history for secrets first, run
   no `review` or `release` workflow on fork PRs, and never check out a fork's code under `pull_request_target`.
4. `config.json` and `job.cs` (state, legal moves, queue, labels) with unit tests.
5. `gate.cs` (fast tier, protected paths, test-count, test-first and coverage checks; push only after a pass) with unit
   tests.
6. `route.cs` with unit tests.
7. Agents: intake, spec-writer, builder.
8. Agents: reviewer-code, reviewer-security, approver; `job.cs merge`.
9. The `/workshop` skill; first end-to-end run on a small issue at concurrency 1.
10. `shoot.cs`, Playwright MCP, reviewer-ui and reviewer-ux.
11. The slow tier and the snapshot rules in `gate.cs --merge`.
12. Cost per job from transcripts, and a dashboard if it's still wanted.

## Decisions

- **Merge method: squash** (`gh pr merge --squash`), decided 2026-12-06.
- **Concurrency: 4**, decided 2026-12-20, the starting value a repository's `factory/config.json` gets; it was 2 from
  2026-12-07, a trial that held, and 1 before that. Up to four jobs are built and reviewed side by side and merged one
  at a time. Each later one brings in `main` before its next gate, and goes back to the builder if their changes
  conflict. Change it only by a decision recorded here.
- **Gates side by side: two**, decided 2026-12-25, after a trial that ran two gates side by side. Jobs share the
  scripts this way: up to two gates run at once, a `gate.cs --baseline` run counted as one of them, and Jobs are
  merged one at a time. A pull waits for every gate, because gates run the main checkout's scripts and compare its
  build files. A merge on GitHub doesn't wait for a gate, because it changes only GitHub and its own Job's folder,
  and a gate reads GitHub's `main` once, first, and judges by that commit to the end. The limit is the `/workshop`
  skill's rule, which no lock enforces; the trial only tried two.
- **A pane per job, as a trial**, decided 2026-12-21 and changed 2026-12-22: `/workshop run --team` runs each active
  job's builder in an agent-team teammate's tmux pane, so a person can watch one job's longest work. The teammate is
  `workshop-builder` itself: a go-between that started it as a subagent showed only that one was running. Teammates read
  untrusted text and can message each other, and this one has a shell but decides nothing: the lead runs every script
  that moves, gates or merges a job, makes every move, asks the person at every escalation and starts every other agent
  (intake, the spec-writer, the spec reviewer, the researcher, the reviewers, the approver), so no verdict passes
  through a teammate. That it runs no `job.cs` or `gate.cs` but `gate.cs -- --long-lines` is a rule in its instructions,
  not a limit anything holds it to. A teammate lasts one builder run: the lead acts on its first `done` message and has
  it shut down, waiting until it ended, before the job moves on, so none is left at Review or Approve; the Gate judges
  the commits, whatever that answer claims, and the lead merges only the head the reviewers saw. A go-ahead still counts
  only when the person types it to `/workshop` in the lead's session. The lead takes the checkout turn (`job.cs turn`)
  around the steps that change the main checkout, so a second run can't overlap it. Agent teams are experimental and
  cost a session per builder run, so `/workshop run` stays the default.
- **Everything is checked locally before a push**, decided 2026-12-06: lints, build and tests run in the gate, and the
  branch is pushed only when they pass.
- **Test-first**, decided 2026-12-06: see "Test-first".

## One list of checks for the gate and CI

The owner has a CI workflow that runs the xUnit test projects, so a separate `checks.sh` list would repeat it. To keep
one definition:

- `factory/checks.sh` is the only place the commands live (with `--merge` for the slow tier).
- The CI workflow runs `factory/checks.sh` and `factory/checks.sh --merge` instead of its own copies of the commands,
  keeping its own setup steps (SDK, pnpm, Playwright browsers, secrets) and coverage upload.
- The gate keeps running `checks.sh` locally before reviewers start: minutes on this machine instead of a round trip
  through GitHub Actions on every build round.
- The merge step's wait looks once a minute and ends when GitHub's `main` is no longer the commit the branch was
  brought up to, when the checks finish or after 30 minutes; it never fetches. After a move of `main` the job goes back
  to bring its branch up again, since its checks can no longer lead to a merge.
- Before merging, `job.cs merge` also requires the PR's CI checks to be green, so a merge never rests on the local run
  alone.
- CI stays one job rather than one job per test project, which would restore and build again in each job. The run's
  page shows each check's and test project's result through `checks.sh`'s summary instead (#453).

To revisit once the CI workflow is in the repository. If the workflow must keep its own steps, the gate reads the same
project list the workflow uses rather than a second hand-kept list.
