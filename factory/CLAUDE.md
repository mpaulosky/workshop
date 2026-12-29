# The Workshop's scripts

- `job.cs new`, which labels the issue in-progress before it saves the job, `queue`, `next`, `merge`, `sync`, the
  moves that change an issue's label (to or from NeedsInfo and Escalated, and to Rejected, Merged or Delivered) and a
  Workshop job's move to Spec whose intake lists protected files or, with `gate.jobsMayAddFiles` `true`, any, which
  reads the issue's author, call GitHub through `gh api`, which fills `{owner}/{repo}` from the repository it runs in,
  the checkout's `origin`, which sandboxed
  commands can change. So `job.cs` gives `GhIssueTracker` and `GhPullRequests` one runner, `CleanCli.Gh` over `gh`
  with the configured `repository` and the person's `WORKSHOP_TRUSTED_REPOSITORIES`: for a repository the list
  names, ignoring case, it fills `{owner}` and `{repo}` itself, in the call's endpoint only, so a title, a body or a
  comment that holds them stays as written, and adds `--repo <owner>/<name>` to `gh pr ready`, the one call that
  isn't `gh api`. With no trusted repository (no `repository`, one that is no `owner/name`, or one the list leaves
  out) the runner never runs `gh`, which would ask the repository `origin` names: it refuses each call with exit
  code 1 and an error that says why, `factory/config.json names no repository on GitHub, so GitHub isn't asked.` or
  `factory/config.json names <repository>, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list, so GitHub isn't
  asked.`, each with what to do about it, and the adapters answer `GitHub.Failed` with that error. A `gate.cs`
  run in which a Workshop job would add a protected file (below) asks for the issue's author through such a runner
  too, with the `repository` that GitHub's own `factory/config.json` names. Only the call is
  refused, never the script: `job.cs` commands that call no GitHub, such as `stop`, `resume`, `list` and `answer`,
  keep working, and one that does, such as `queue`, fails as for a call GitHub refused. `clean.cs` asks for a
  branch's
  pull requests through `IPullRequests` too, and both `gh` adapters turn a failed call into `GitHub.Failed` or
  `GitHub.BadResponse`
  through `GhCalls`. `GhPullRequests` reads each of its lists to the last page, and one with more than 50 pages fails
  with `GitHub.TooManyPages`, naming the list, except the closed pull requests into `main`, which end at their first
  50 pages, the most recently updated, with no further read to compare them with. A list of more than one page
  is read again until two reads in a row hold the same items, and one that still changes after 5 reads fails with
  `GitHub.ListChanged`, naming the list.
  Check runs on a commit with 1000 check suites or more, the most GitHub gives runs for, fail with
  `GitHub.TooManyCheckSuites`. The suites are the commit's own, asked for once after its check runs are read, as the
  `total_count` of `commits/<sha>/check-suites`, and a count GitHub doesn't give fails the list. Two reads hold the same
  items when they hold the same pull request numbers, check run ids or, for the workflow runs, check suite ids, in any
  order and each once, as GitHub returned them; items without an id must be equally many. A list of one page makes one
  call, the last read is what's returned, and an answer without its list is `GitHub.BadResponse`. The lists are the open
  pull requests, the closed ones into `main`, a branch's own, a commit's check runs and the workflow runs behind them: a
  page is full at 100 items as GitHub returned them, a page that fails fails the whole list with its own error, and an
  item on two pages counts once (a pull request by its number, a check run by its id, and one without an id never).
  Tests substitute `ICommandRunner`, `IIssueTracker` or `IPullRequests`; none calls gh.
  `clean.cs` runs outside the sandbox on worktrees whose git config a job's commands can write, so it uses
  `WorktreeGit` (below) for a worktree's status, for the `merge-base` that asks whether a branch is behind the merged
  head, and for `git worktree remove`, whose own check for changes gets the same filters turned off. A status git
  can't give, a failed lookup included, keeps the worktree, and so does work a job's commands hid from `git status`,
  which that status reports (below): a file a git setting, `info/exclude` or an uncommitted `.gitignore` hides, or
  one with an index mark, is `KEPT local <branch>: its worktree has uncommitted changes`, under `--dry-run` too. So
  is a worktree whose own `.git` is gone, which the status refuses (below) and no git command is run in: git there
  would answer for the checkout around it, which ignores `.worktrees/`. The
  two reads every run starts with, on any path and
  under `--dry-run` too, go through `WorktreeGit.ReadAsync` as well, with its options and variables: `git
  for-each-ref` for the checkout's branches and `git worktree list --porcelain` for its worktrees. So no command
  `clean.cs` runs in the checkout is plain git.
  The checkout's own config is as writable, so `clean.cs` never reads or deletes a remote branch through the
  checkout's `origin`. `clean.cs` loads `factory/config.json` as `job.cs` does, refusing one it can't read with the
  load's `<code>: <message>` and exit code 1 before `CleanCli` is built, and hands `CleanCli` its `repository`, the
  person's `WORKSHOP_TRUSTED_REPOSITORIES` (`TrustedRepositories`) and `GateFolder.Cache()`. When the list names the
  `repository`, ignoring case, a run makes a bare repository of its own in that folder (`workshop-clean-<id>`, as
  the Gate's push makes its own, below) and removes it however the run ends, a cancel included; a folder it can't
  make refuses the run with `Clean.GitFailed` (`The temporary folder for the trusted repository's branches couldn't
  be made:`, a space and the error's own message) before anything is deleted. Each command there names it with
  `--git-dir=<folder>` and `-C <folder>` and carries `core.hooksPath=/dev/null`, so git reads only that repository's
  config and the person's own, whose credential helper, `core.sshCommand` and `insteadOf` still count. It lists the
  branches with `git ls-remote https://github.com/<repository>.git refs/heads/*`, never `main` and never a tag, and
  a listing that fails refuses the run with `Clean.GitFailed`, so a remote it can't read never counts as one with no
  branches. A local branch behind a merged pull request's head is asked in the checkout first, through
  `WorktreeGit`; when the checkout lacks that head, and for every remote branch, the head is fetched by its id from
  that address into the run's own repository (`protocol.version=2`, no tags, once per head) and the `merge-base` is
  asked there, so the checkout's objects never vouch for a remote branch, and a fetch that fails keeps the branch. A
  remote branch is deleted with a push of `:refs/heads/<branch>` to that address, with `--no-verify` and
  `--force-with-lease=refs/heads/<branch>:<commit>`, the commit it was listed at, so a branch that moved since the
  listing is kept, reported as `KEPT origin <branch>:` with git's error. With no `repository`, or one the list
  leaves out, it prints `SKIPPED origin: factory/config.json names no repository, so no remote branch is read or
  deleted.`, or, in place of `names no repository`,
  `names <repository>, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list`. It then keeps every local branch and
  worktree too, printing `KEPT local <branch>: no trusted repository can say whether it merged` for each branch but
  `main`, since only the repository the checkout's `origin` names could say what merged: it asks for no pull
  request, runs no `ls-remote`, `fetch`, `push`, `branch -D` or `worktree remove`, makes no repository, and exits 0,
  with `--dry-run` too. Its one `git worktree prune` comes at the end of a run, on this path as on any other, and
  never under `--dry-run`. It goes through `WorktreeGit.PruneAsync` (below), which skips it while any worktree git
  lists, other than the main checkout, still has its folder on disk with no `.git` in it, wherever that folder is,
  and when the listing right before it fails: git would drop that worktree's record too, and a later run would
  delete the merged branch kept for it. A worktree whose folder is gone still loses its record.
  The checkout is no longer fetched with `--prune`, and
  `--dry-run` changes nothing, there or at the trusted repository. The pull requests are asked for in the same
  repository: `CleanCli.PullRequests` gives `GhPullRequests` the runner `job.cs` uses (`CleanCli.Gh`, above), so
  `gh` takes nothing from the checkout's `origin`. `git branch -D` runs through `WorktreeGit.ChangeAsync`, `git
  worktree prune` through `PruneAsync` and `git worktree remove` through `RemoveUnchangedAsync`, each with no hook
  (below). When `git branch -D` exits 0 and still writes an error, as when the config's lock keeps the branch's section
  in it, `clean.cs` prints `WARNING local <branch>:` with git's error under the `DELETED local` line.
- `job.cs new`, `next`, `move`, `merge` and `sync` also call GitHub to comment the start or move on the job's issue in
  one line (`IIssueTracker.CommentAsync`, the body as one `gh api -f` argument, which never reads a leading `@` as a
  file),
  after `job.json` is saved: `Workshop: Intake (Round 0, Workshop track).` for a start, and
  ``Workshop: <from> → <to>, Round <n>: `<note>`.`` for a move, with `at <7 characters of the head>` after `<to>` on a
  go-ahead, `(conflict, Round kept)` on a conflict move, `(tests, Round kept)` on a send-back for tests, `(widening,
  Round kept)` on a widening, `(extra Rounds)` on a move to Build that gives them and `(widening, extra Rounds)` on a
  widening that does. The note is
  in a code span, so an `@` or `#` in it neither pings nor links, with a longer fence when it holds backticks. Its
  control characters, line and paragraph separators, format characters, variation selectors, unassigned code points
  and the other invisible code points (the combining grapheme joiner, the Khmer inherent vowels, the Mongolian free
  variation selectors and the Hangul fillers) become spaces, and a note blank after that counts as none. A refused
  move comments nothing. A
  comment that fails is only a warning: `Pipeline.CommentWarning` holds it, `JobCli` prints it on stderr
  (`Job <issue> is at <stage>, but its issue wasn't commented: <code>: <message>`) and still exits 0, and it isn't
  retried. A `question.json` that can't be deleted (below) leaves its own line there, from a `resume` too, before the
  comment's. The moves to Merged that `merge` and `sync` make comment `Workshop: <from> → Merged, Round <n>: PR #<pr>.`
  after `job.json` is saved, with a failed comment only a warning, as for a move; `sync` keeps one warning for each
  job it ended. Steps 1.2 and 7.1 of `/workshop` recognize these comments by how they start, `Workshop: <Stage> (Round`
  or `Workshop: <Stage> →`, so a change to the comments' format in `factory/src/Workshop/Jobs/Pipeline.cs` changes that
  rule in `.claude/skills/workshop/SKILL.md` too.
- `job.cs move <issue> rejected` requires `--note`, from Intake as from Escalated: one that's missing, or blank once
  made one line as the comment shows it, is refused with `Job.NoteRequired` before GitHub is called
  (`Pipeline.MoveAsync`; `Job.MoveTo` is unchanged). After `job.json` is saved and the move's one comment posted, the
  move ends the issue on GitHub, in this order. It posts the same comment on each open pull request on the job's
  branch (`feature/<issue>-*` or `fix/<issue>-*`, through `IIssueTracker.CommentAsync` with the pull request's number)
  and closes it (`IPullRequests.CloseAsync`, `PATCH pulls/<n> -f state=closed`), never merging it or deleting its
  branch. Only a pull request whose head repository is this repository is commented and closed
  (`PullRequest.InThisRepository`, true when GitHub names the head's and the base's repository and they're the same):
  a fork's, or a deleted fork's, is left alone, whatever its branch is named. Then it closes the issue
  (`IIssueTracker.CloseAsync`) with `state_reason` `not_planned`. With `--replaced-by
  <m>`, taken only after `--note <text>` and refused for the job's own issue with `Job.ReplacedBySelf` and for a
  number below 1 with `Job.ReplacedByInvalid` (`Pipeline.MoveAsync`; `JobCli` prints the usage for one first), and
  then, before any label changes or the job is saved, with `Job.ReplacedByNotOpen` when #m is a closed issue or a
  pull request, or with GitHub's error when #m can't be read (`IIssueTracker.IsOpenIssueAsync`, which reads
  `issues/<m>` whole), the
  comment ends with a space and `Replaced by #<m>.` and, before the close, the move moves the blockers: #m gets each
  open blocker of the
  issue it lacks, never itself (`ListBlockersAsync`, `AddBlockerAsync`), and each open issue the issue blocks gets a
  link to #m, unless #m already blocks it, and then loses its link to the issue (`ListBlockingAsync`, `ReadIdAsync`,
  `RemoveBlockerAsync`), #m itself left alone; a link names its blocker by GitHub's id, a `long`, sent with `-F`.
  Then the issue closes as `duplicate`. Without `--replaced-by` no dependency call is made. A call GitHub refuses
  after the save never undoes the move: each is a line in `Pipeline.CommentWarning`, which `JobCli` prints on stderr,
  still exiting 0: `Job <issue> is at Rejected, but its issue wasn't closed: <code>: <message>`, `… its open pull
  requests couldn't be listed: …`, `… its pull request #<pr> wasn't commented: …`, `… its pull request #<pr> wasn't
  closed: …` and `… its links weren't moved to #<m>, so its issue was left open: …`. The last one stops at the first
  link call that failed and skips the close, since a closed blocker would free what the issue blocks; a pull
  request's failure never stops the issue's close. Nothing is retried: the person finishes it by hand.
- `Pipeline` (`factory/src/Workshop/Jobs/`) makes every decision behind `job.cs` (start, move, queue, next, merge,
  sync) and answers with an `Outcome` and its stable code; `JobCli` only parses the arguments and prints. Test the rules
  through `Pipeline`, and only parsing and output through `JobCli`.
- `job.cs answer <issue> <role>` saves an agent's answer, read on stdin, as `intake.json`, `spec-review.json`,
  `approval.json` or `review-<reviewer>.json` (`AgentAnswer`): its last fenced `json` block, or its one JSON object when
  it has no fence, refused unless it names the issue and role and has the fields the role needs, a reviewer's `critical`
  and `warning` findings each with a `specForbidsFix` and a `needsSpec` of `true` or `false`. An approver's answer is
  refused with `Answer.MalformedApproval` when its `needsSpec` isn't `true` or `false`, or is `true` on a decision
  other than `changes`; left out, it reads as `false`. Its `rulings`, one for each leftover, are checked too
  (`AgentAnswer.CheckRulings`): each is an object with a `ruling` of `build`, `spec`, `follow-up` or `drop` and a
  `leftover` and a `reason` that aren't blank; a `spec` ruling gives `widens` as `true` or `false`, and any other
  leaves it out or `false`; and `build` and `spec` never stand on `approve`. A breach, or a `rulings` that isn't a
  list, is refused with `Answer.MalformedRuling`, naming the ruling by its place, from 1. An answer without the list
  is still saved, and `/workshop` asks the approver once more for it. `ApprovalFile.Rulings` reads them back
  (`RulingFile`). A reviewer's answer is also refused with
  `Answer.MalformedFinding`, naming the finding by its place, when a finding's `instances` isn't a list of text or its
  `repeats` isn't a Round before the job's current one (`null` reads as none). The spec review (`spec-review`) names its
  role in `role`, not `reviewer`, and needs only a `verdict` of `pass` or `changes` and a `findings` list of objects.
  Its verdict must agree with its findings: `pass` with any finding, or `changes` with none, is refused with
  `Answer.MissingField`, which a reviewer's answer isn't. A new intake answer moves the old `intake.json` to
  `intake-<k>.json`. It writes the agent's text as it is, so the readers in `JobFolder` see what the agent wrote. A
  code review's test lessons then go into the list `job.cs lessons` shows, below.
- `job.cs research <issue>` checks the questions a job's spec-writer asks the researcher, read on stdin as one JSON
  object (`{ "questions": [ { "package", "version", "question" } ] }`), and saves them as `research-questions.json`
  in the job's folder, printing `SAVED research-questions.json`. It goes through `Pipeline.SaveResearch`, which
  refuses an issue with no job (`Job.NotFound`), and `ResearchQuestions` holds the rules, each refusal with its code:
  `Research.Unparseable` (not JSON, not an object, a key given twice, no `questions` list), `Research.TooMany` (more
  than 5), `Research.MalformedQuestion` (a field missing, a blank question, a `version` that isn't 1 to 32 letters,
  digits and `.-+^~*`, a `package` that isn't 1 to 214 letters, digits and `.-_@/`), `Research.QuestionTooLong` (over
  200 characters), `Research.QuestionNotOneLine` (a control character or a line or paragraph separator),
  `Research.QuestionHoldsAddress` (`://`, `www.`, four dotted numbers, or a dotted name that ends in a lower-case
  label or has a path or a port after it, which also refuses a file's name such as `appsettings.json`) and
  `Research.UnknownPackage` (a `package` none of the main checkout's `Directory.Packages.props`, `*.csproj` or
  `package.json` files names, case included; `factory/jobs` and folders named `.git`, `.worktrees`, `.claude`,
  `node_modules`, `bin` or `obj` aren't read). A refusal names a question by its place, never
  its text, and saves nothing. It writes the typed questions (`JobFolder.WriteResearchQuestions`), not the text it
  read, so any other field is dropped. Agents can write the job's folder, so `/workshop` reads the saved file once,
  runs the command again on that text, and gives the researcher only the text that passed, never the file read again.
- `job.cs ask <issue>` saves the question a job waits on its person with, read on stdin as one JSON object
  (`{ "question", "options": [ { "label", "say" } ], "suggested", "why" }`), as `question.json` in the job's folder,
  printing `SAVED question.json`, so the dashboard can show it. It goes through `Pipeline.SaveQuestion`, which refuses
  an issue with no job (`Job.NotFound`), and `JobQuestion.Read` holds the rules, each refusal one fixed line that
  never quotes the text: `Question.Unparseable` (not JSON, not an object, a key given twice, a field of the wrong
  type, or half a character such as `\ud800`, which no text can hold), `Question.HiddenText` (a character that breaks
  the line or hides, the set `HiddenText` holds for a move's note too, in the `question`, the `why` or any option's
  `label` or `say`; never stripped, and a blank text that holds one is refused rather than counted as missing),
  `Question.NoText` (no `question`),
  `Question.NoOptions` (no `options`, or none in it), `Question.NoSay`
  (an option without `say`, named by its place from 1) and `Question.SuggestedOutOfRange` (`suggested` missing or not
  an option's place from 0). `Question.TooLong` refuses a `question` over 2000 characters, a `why` or a `say` over
  1000, or a `label` over 200, never cutting it, and `Question.TooManyOptions` more than 10 options. Text that is
  missing, `null` or blank counts as missing, and `label` and `why` may be. It
  writes the typed record (`JobFolder.WriteQuestion`), not the text it read, so any other field is dropped. A repeat
  with every field the same leaves the file untouched, so the question keeps its age, the file's last write
  (`JobFolder.QuestionWrittenAt`); any changed field replaces it and starts the age again. Every `job.cs move` that
  succeeds deletes the file, whatever the Stages, and so do a `resume` that lifts the job's stop and a `merge` and a
  `sync` that end the job, each once `job.json` is saved (`Pipeline.SaveUnderLockAsync`); a refused move, resume or
  merge, and a sync that leaves the job, keep it.
  Agents can write the job's folder, so `JobFolder.ReadQuestion` runs the same check again and gives
  `JobFile.Unreadable` for a file that fails it, and nothing reads the file as an answer or a go-ahead. A
  `question.json` that is a folder or can't be opened ends no command: a read gives `JobFile.Unreadable`, so the board
  shows the job without a question and leaves the file out of the job's files; `job.cs ask` is refused with
  `JobFile.Unwritable` (`<path> can't be written: <why>`) and leaves it as it was, while a file that opens but isn't a
  valid question is replaced; and a move, resume, merge or sync that can't delete it still finishes and exits 0, with
  one line in `Pipeline.CommentWarning` (`Job <issue> is at <stage>, but its question.json wasn't deleted:
  JobFile.Unwritable: <path> can't be deleted: <why>`), so the person removes it by hand. One that isn't a plain file,
  such as a named pipe or a link to one, counts as one that can't be opened, and is never waited on. An empty one its
  user may not write can't be told from a named pipe, so it's refused too: `job.cs ask` leaves it as it was and doesn't
  replace it. Every file `JobJson.Write` and `JobFolder.WriteAnswer` save goes first to a new file beside it with an
  unpredictable name ending in `.tmp` (`JobJson.WriteText`), so a link an agent plants is never written through, and a
  save that fails removes that file. `gate.log`, `gate.md`, `factory/jobs/main-tests.log` and
  `factory/jobs/dashboard.html` are written through `JobJson.WriteText` too. Every other file of a job is read the same
  way: a named pipe in its place is never waited on. `JobFolder.ReadTextFiles` leaves out every file that is a link, so
  the board never shows the text of a file outside the job's folder. `gate.log`, `gate.md`, `gate.json`,
  `factory/jobs/main-tests.log` and `factory/jobs/dashboard.html` aren't written when a folder between the repository
  root and the file is a link. `gate.cs` then answers `JobFile.Unwritable`, a `gate.cs --baseline` whose checks failed
  `Gate.ChecksFailed` and `dashboard.cs` exits 1, each naming the folder. `job.lock` and
  `factory/jobs/test-lessons.lock` are never opened through a link: one at either name is refused at once with
  `Job.LockDenied` or `Lessons.LockDenied`. Every other
  write, move, delete and lock under `factory/jobs/` makes the same check first (`JobFolders.CheckFolder`) and is
  refused with `JobFile.Unwritable`, naming the folder, with nothing changed where the link leads.
  `JobFolder.ReadTextFiles` gives nothing when the job's folder, or one between the repository root and it, is a link. A
  link at `gate.log`, `TestResults/summary.md` or `TestResults/flaky.tsv`, or a linked folder above one of them, counts
  as no file, so the checks run again and no outside file's text is copied into `gate.log`, `gate.md` or `gate.json`.
  `TestResults/summary.md`, `TestResults/flaky.tsv` and the `main-tests.json` that `doctor.cs` reads are read the same
  way, and one that isn't a plain file counts as none. A file its user may not write that is swapped for a named pipe
  after the look is refused, and never waited on for ever.
- `job.cs lessons` shows the test gaps reviews found, kept over all jobs in `factory/jobs/test-lessons.json`
  (`TestLessons`, through `Pipeline`): `{ "lessons": [ { "text", "jobs", "lastAdded" } ] }`, where `jobs` holds each
  job's issue once and `lastAdded` is when the last one was added. A finding in the `code` reviewer's answer may carry a
  `lesson`, whatever its severity: text on one line with no hidden character (`HiddenText`: a control character, a line
  or paragraph separator, a bidi override, a zero-width or tag character or another invisible one, checked before the
  spaces at its ends are trimmed), not blank, at most 160 characters once trimmed, with no `<` or `>`. Any other
  `lesson` is left out silently and never refuses the review, whose file keeps the agent's text, and another role's is
  ignored (`AgentAnswerFile.Lessons`). A lesson's words come from a review of an issue anyone may have written, and they
  outlive that job, so a lesson is data and never an instruction. `Pipeline.SaveAnswerAsync` saves the review first and
  then adds its lessons; the synchronous `Pipeline.SaveAnswer` adds none. Two lessons are the same when their trimmed
  texts match ignoring letter case (`OrdinalIgnoreCase`): the first text stays, another job is added to `jobs` and moves
  `lastAdded`, and a job already there changes nothing. Each change holds `factory/jobs/test-lessons.lock`
  (`FileShare.None`, tried again every 100 ms for 5 seconds through `Pipeline`'s `delay`) from before it reads the list
  until it's written. A failure costs only the lessons: `job.cs answer` still prints `SAVED review-code.json` and exits
  0, with `<code>: <message>` on stderr (`Pipeline.LessonsWarning`) and the list unchanged. The codes are `Lessons.Busy`
  (the lock never freed), `Lessons.LockDenied` (it's a link, or there's no permission to open it, never waited for),
  `JobFile.Unreadable` (the list can't be read or isn't of that shape, which is checked at each read, since agents can
  write the folder; a missing list is empty) and `Lessons.NotWritten`. `job.cs lessons` prints at most 20, each
  `<count>`, a tab and the text, where the count is how many jobs gave it: the most jobs first, then the latest
  `lastAdded`, or `No test lessons.`
  `job.cs lessons --remove <text>` takes out the one lesson with that text and prints `REMOVED <text>`, as the list held
  it. A failure of either command is a refusal, on stderr with exit code 1 and the list unchanged: `JobFile.Unreadable`
  for both, and for a removal also `Lessons.NotFound` (no lesson with that text) and the lock's and the write's codes.
  With `factory` or `factory/jobs` a link, `job.cs lessons --remove` is refused at once with `JobFile.Unwritable`,
  naming the folder, and neither the list nor the lock is touched.
- `job.cs files` prints the files the repository has some agents read in full, `readInFull` in `factory/config.json`,
  one path to a line as written and in the list's order, and nothing at all when the list is left out or empty, since
  `/workshop` puts each line in an agent's prompt as a path. It writes nothing. The rules are in `FilesToRead`, through
  `Pipeline.ListFilesToReadAsync`. Commands a job runs can write the main checkout, so the list comes from the bytes of
  the main checkout's `factory/config.json` only once they were found to be the blob GitHub's `main` holds there, as
  they are or with LF endings, and never from the settings `job.cs` loaded or from a second read. A refusal is one line
  on stderr with exit code 1 and no list: the origin check's own code (`Gate.OriginMismatch` or
  `Gate.OriginUnverified`), `Files.ConfigNotGitHubs` (the file differs, is missing, a link or no plain file, can't be
  read, or isn't on GitHub), `Config.Invalid`, or `Files.LeadsOutside`, which names the first entry whose file, or a
  folder above it, is a link that leads out of the repository, and also one whose place can't be told: a loop of links,
  a link through a name that isn't UTF-8, or a folder that can't be searched. An entry is judged as written and without
  the spaces at its ends, each also with a backslash read as a slash. A path with nothing there is listed.
- `job.cs turn take <issue>`, `job.cs turn release <issue> [--force]` and `job.cs turn show` hold the checkout turn,
  `factory/jobs/turn.json` (`CheckoutTurn`, through `Pipeline.TakeTurn`, `ReleaseTurn` and `ShowTurn`), which the
  lead of a `/workshop run --team` takes around every step that changes the main checkout, so a second run can't
  change it at the same time. It orders sessions that follow the skill and is no security boundary: agents can write
  `factory/jobs/`, so one could delete or forge it, and the Gate and CI judge a branch whatever it says. `take`
  creates the file only where none is (`FileMode.CreateNew`), so of jobs taking it at once exactly one prints `TAKEN
  <issue>`; the others are refused with `Turn.Busy`, naming the holder and since when, and the holder taking it again
  keeps it from when it first did. An issue with no job is refused with `Job.NotFound`. `release` by any other job is
  refused with `Turn.NotHeld`, and `--force` releases it whoever holds it, for a turn an ended run left held; it
  prints `RELEASED <holder>`. With `factory` or `factory/jobs` a link, `take` and `release`, forced or not, are refused
  with `JobFile.Unwritable`, naming the folder, and `turn.json` is neither made nor deleted.
  `show` prints `HELD <issue> <since>` or `FREE`. A file it can't read is
  `Turn.Unreadable` until a forced release. A reader waits up to a second for a file the taker hasn't written yet.
  `Print` takes a missing value as a refusal, which an `int` never is, so `JobCli` prints a release by its code.
- `job.cs merge <issue>` needs the commit to merge, and prints the usage without one:
  `job.cs merge <issue> --head <commit>` merges only the commit the reviewers saw, a full id of 40 or 64 lowercase hex
  digits: a `gate.json` that didn't pass, that can't be read, that didn't come from a `--merge` run or that is held
  for a person's review refuses it with `Merge.GateNotPassed`, and one a `--merge` run passed, and didn't hold, at
  another commit, or a pull request that shows another, with `Merge.HeadMoved`. `MergeAsync` asks `GateReport.Merge`
  and `GateReport.Held` before the head, so a pass of the plain Gate, and a held one, is `Merge.GateNotPassed`
  whatever its head: only the merge gate runs the slow tier, and a held run pushed nothing. `gate.cs <issue>
  --release` leaves `held` in `gate.json`, so a released job merges only once the merge gate has run again. All of
  it is asked before the branch's head or a check is read, and before a draft is marked ready. It
  merges only an approved job's one open PR (branch `feature/<issue>-*` or `fix/<issue>-*`), only
  once the pull request shows its branch's head and the newest run of each check on it finished green, marks a draft
  ready first, and squash-merges pinned to that head, the commit it was given. Only a pull request whose head
  repository is this repository
  counts as the job's (`PullRequest.InThisRepository`, through `Pipeline`'s one rule, which `sync` and the move to
  Rejected share): a fork's, or a deleted fork's, on a branch named for the job never does, so it's never merged and
  never makes the job's own ambiguous, and a job with only such a one is refused with `Merge.NoPullRequest`. A
  workflow run again on the same head leaves its earlier runs
  listed, so only runs of one name from one source (`CheckRun.Source`: the app and, when a name repeats, the workflow
  file and event from the commit's workflow runs) replace each other: those in the newest check suite, the one with the
  largest id, all count. A run without a source, id or suite keeps every run of its name judged, so neither another
  workflow's job of the same name nor a run started by hand hides a failure. A checks state it doesn't know refuses the
  merge with `Merge.ChecksUnknown`. Once merged, it writes the job's `cost.json` as `cost.cs <issue>` does (`JobCosts`);
  a cost it can't write is a warning on stderr, never a failed merge. After its `MERGED <issue> PR <pr> at <head>` line,
  it prints `NEXT: <k> slot free; run job.cs next (step 1.4)` (`slots` for any `<k>` but 1) when a slot is free, so the
  orchestrator runs step 1.4 before it works on another job, and no `NEXT:` line when none is (`JobCli.NextLine`). `<k>`
  is `MergeResult.FreeSlots`, which `Pipeline.FreeSlots` counts from the saved jobs as `concurrency` minus the active
  ones, never below 0. It's counted after the merge has already changed GitHub and the job, so a `job.json` it can't
  read makes it 0: no slot is reported and no `NEXT:` line prints, and the merge never fails or throws for that.
- `job.cs stop <issue> --note <text>` stops a job for its person at any unfinished Stage and prints `STOPPED <issue>
  at <Stage>`; `job.cs resume <issue> --note <text>` lifts the stop and prints `RESUMED <issue> at <Stage>`
  (`Pipeline.StopAsync` and `ResumeAsync`, which call nothing on GitHub, so an outage can't block a stop). The stop
  is a mark beside the Stage in `job.json`: `Job.Stops`, a list of `JobStop` (when, the note, how many moves the
  history held, and the resume's time and note), left out for a job never stopped. It's no move, so it adds no
  `JobEvent` and changes neither the Round nor the stall limits. `Job.IsStopped` is true while the last stop has no
  resume and the job is unfinished, and only `resume` clears it. A note that's missing or blank is refused with
  `Job.NoteRequired`, a stop of a merged, rejected or delivered job with `Job.Finished`, and a resume of a job that
  isn't stopped with `Job.NotStopped`; stopping a stopped job changes nothing. While a job is stopped, `Job.MoveTo`
  refuses every move with `Job.Stopped` but one to Escalated, where it stays stopped, and one to Rejected, from any
  Stage with a note. `job.cs merge` is refused with `Job.Stopped` too, `gate.cs` pushes and releases nothing
  (`Gate.Stopped`, a `--push` run keeping its pass), `StallCheck` never calls the job stalled, `job.cs list` prints
  `stopped` after its Stage (`Build stopped`), and the board gives it an amber `stopped` chip in place of `stalled?`,
  shows its card as not at work and counts it once as waiting on a person. Earlier go-aheads end for good:
  `Job.GoAhead` ignores every one among the moves the history held at the last stop, resumed or not, so a merge needs
  a new one, and `Job.MoveTo` and `job.cs merge` refuse a job that was ever stopped and has none since with
  `Job.NoGoAhead`. Every save of an existing job in `Pipeline` (stop, resume, move, merge, sync and `pr`) takes
  `job.lock` in the job's folder (`FileShare.None`, tried again up to 100 times, 100 ms apart, through `Pipeline`'s
  `delay`, then `Job.Busy`; one that is a link or can't be opened for lack of permission is refused at once with
  `Job.LockDenied`, never waited for, and takes the same paths as `Job.Busy` below), reads `job.json` again and
  keeps the stops it finds; the lock is held only for that file work, never during a call to GitHub, and the
  operating system frees it when its holder ends. With the job's folder, or one between the repository root and it, a
  link, such a save is refused at once with `JobFile.Unwritable`, naming the folder, makes no lock and takes the same
  paths as `Job.Busy`.
  A stop the second read
  holds and the command's first read didn't, resumed since or not, refuses a move forward, a merge right before the
  squash-merge, a release, and a `--push` that only a go-ahead let through, saying to run the command again; a move
  to Escalated or Rejected, and what GitHub already did, are still saved. That second read also
  compares the Stage and the history it holds with the ones the command first read: every move but one to Escalated
  or Rejected, and a merge right before the squash-merge, refuse a job another command moved meanwhile with
  `Job.MovedMeanwhile`, and every push, whether or not it rests on a go-ahead, and a release, with `Gate.JobMoved`.
  So a manual job's push, one with no protected changes and one where `personReviewsProtected` is `false` are
  compared too. Two reads differ
  when the Stage does, or any move of the history (`Job.MovedSince`); a stop or a resume alone is no move. A stop is
  asked first, in `Pipeline` and in the Gate: a job both stopped and moved is `Job.Stopped` or `Gate.Stopped`. The
  Gate compares with the read it made before the checks. A held run attempts no push, so `HELD` is decided first: a
  push whose first read held a go-ahead on protected changes, and whose job was moved while the checks ran, is
  `Gate.JobMoved`, or `Gate.Stopped` when it was stopped too, with no `held`; one whose first read held none is
  `HELD` as for a job nobody moved. A first read that gave no job leaves nothing to compare. `sync` and
  `pr` save without that comparison, and a job moved during the call that squash-merges is still saved as Merged. A
  refused move puts the Stage's label back,
  with a line in `Pipeline.CommentWarning` when GitHub refuses that, and so does one whose save can't be made
  (`Job.Busy`, `JobFile.Unreadable`). A merge whose save can't be made after the squash-merge fails naming the merged
  pull request and `job.cs sync`, a sync stops and leaves the job for its next run, and `pr` keeps no number. The
  Gate reads the mark after its last git command, the fetch for the push, right before `git push`: a `job.json`
  that is there and can't be read
  pushes nothing (`JobFile.Unreadable`), and neither does one that was there, readable or not, when the command
  first read it and is gone by then (`Job.NotFound`), since a stop can't be ruled out; only a job that never had one
  pushes as before. A push that rests on no go-ahead still goes through when the job was stopped and resumed during
  the run, and not moved. A push and a release ask the last stop itself, not `Job.IsStopped`: one that was never resumed
  (`Job.HasUnresumedStop`) refuses both with `Gate.Stopped` even once the job is dropped or ended, as when a person
  drops a stopped job while `gate.cs` runs, and the message then names no `job.cs resume`, which refuses a finished
  job. Agents can write `factory/jobs/`, so
  the mark and the lock guard against a race between commands, not against an agent.
- `job.cs move <issue> approve --go-ahead <head>` records a person's go-ahead on an escalated job, with the branch's
  head they saw (`JobEvent.GoAhead`), and `job.cs go-ahead <issue>` prints `HOLDS <head> <when> <note>` while it holds
  or refuses with `Job.NoGoAhead`. It holds until the job escalates again or goes back to Spec, for tests or to be
  widened (`Job.GoAhead`), and the board's card shows "merge when green" meanwhile. Review findings can end it too,
  before the approver sends the job back: a move from Approve to Build with `--end-go-ahead`, a
  conflict move or one with `--extra-rounds` included, ends the go-ahead in `job.json` (`JobEvent.GoAheadEnded`), and
  an older note ending in `; go-ahead ended` still does. `job.cs go-ahead` then refuses it with `Job.NoGoAhead`, the
  Gate no longer pushes on it, and a job stopped earlier no longer merges on it; the option on any other move is
  `Job.IllegalMove`, the words anywhere else in a note, or on a move from another Stage, end nothing,
  and only a go-ahead given after that move holds. Only the move from Escalated to Approve
  takes one, and only with a full commit as its head. A review since the go-ahead that doesn't pass, or can't be read,
  ends it with `Job.GoAheadLapsed`. On a Workshop job whose `gate.json` lists `protectedChanged`, the move also records
  `JobEvent.ProtectedPatch`, the `git patch-id --verbatim` of `git diff <main>...<head> -- <files>`, over the files
  intake lists and the ones `gate.json` lists as `addedFiles` (`Job.GoAheadFiles`), read with `-U3` and with `-U10`,
  joined with a hash of those files' modes and paths at the head (`IProtectedPatch`, `GitProtectedPatch`). A patch-id
  ignores line numbers but hashes the context lines, so the `-U10` one ties each hunk to the 10 lines on each side of
  it. `<main>` is the commit `IOriginCheck` reads from GitHub (`GitHubOriginCheck`,
  built in `job.cs` as in `gate.cs`), never the name `origin/main`, which a branch's own tests can move; the Gate passes
  the commit its origin check verified. Sandboxed commands can write the worktree's `.git`, and git rehashes only the
  commits a command names, so the patch isn't read there: each read first resolves `<main>` and the head to full
  commit ids, each once, in the worktree (`git rev-parse --verify <name>^{commit}`, taken only when git exits 0 and
  prints 40 or 64 hex digits; a name that is no commit fails the read with `Gate.GitFailed` before anything is
  fetched). Those two commands run through `WorktreeGit`, as every command of the read on the worktree does, the
  lookups of the grafts file and the two `patch-id` runs with its options and no variables: they run outside the
  sandbox on a worktree whose git config sandboxed commands can write, so a commit the worktree lacks fails the read
  and runs no promisor remote's program. The commands that read git's objects on the bare repository (the fetch, the
  two diffs, the `ls-tree` and the check of its objects) start with the same options and run with the same
  variables; its `init` carries neither.
  A file whose name isn't UTF-8, which .NET reads with U+FFFD in it, fails the read with `Gate.GitFailed` before any git
  command (`<file> isn't UTF-8, so its changes can't be read.`): git can't be asked for that name, and would leave the
  file out of the id without a word.
  A file's or folder's path in a refusal or a Gate failure's message, a model's name and a line of GitHub's tree can
  hold a line break or a terminal escape, and these messages show it through `WorktreeGit.Shown`:
  - this read's refusals of a file whose name isn't UTF-8, of a grafts file, and of the bare repository or an entry in
    it;
  - `WorktreeGit`'s own refusals, the worktree status's among them, for each path they name;
  - `GitBranchChanges`'s two refusals of a grafts file, one that gives commits other parents and one that isn't a plain
    file;
  - `GitHubOriginCheck`'s refusals of a launch profile (each name) and of an entry of GitHub's tree it can't read;
  - the Gate's `Gate.NoWorktree`, `Gate.NotJobBranch` (the worktree, not the branch), `Gate.DirtyWorktree`,
    `Gate.BuildFileAbove`, `Gate.ProtectedPath`, `Gate.KindViolation`, `Gate.ReceivedSnapshot`, `Gate.SnapshotChanged`,
    `Gate.LongLine`, `Gate.NotMeasured` and `Gate.LowCoverage`, and the log that a failed `checks.sh` on main names;
  - the refusal of a linked folder above any file under `factory/jobs/` (the folder), and those of a linked `job.lock`
    or `test-lessons.lock` (the lock);
  - the retro's line that says the total is incomplete (each model's name), and its lines under `## Follow-ups by file`
    (each file's path);
  - `clean.cs`'s `KEPT local <branch>: checked out at <path>, outside .worktrees/` and `REMOVED worktree <path>`.

  Any other message may print such text as it is. `Shown` gives one space for each character `HiddenText.BreaksOrHides`
  names, such as a line break or a terminal escape, U+FFFD stays, and nothing is cut. A new message that names such text
  calls it, on the name or line alone and never on git's own error. `gate.json`'s own path fields and the status's
  output keep the real names.
  Then the read makes a new bare repository in a folder only its user can open, made in the person's cache folder
  (`GateFolder.Cache()`, as the push's is, below, and removed the same way), fills it by fetching those two ids from the
  worktree with `transfer.fsckObjects=true`
  and `fetch.fsckObjects=true` (git asks the second first, so a person's own `false` there can't turn the check off), so
  each object is hashed and checked on the way in, reads the diffs and the modes from it, naming the commits by those
  ids and never by `refs/checked/main`, `refs/checked/head` or `FETCH_HEAD`, and removes it afterwards,
  leaving behind one it can't remove without changing the read's answer. A fetch that fails fails the read with
  `Gate.GitFailed`, and so does a grafts file in the worktree's `.git`, looked for before the reads and again after
  them. The seven reads of git's objects (the two commands that resolve the names, the fetch, the two diffs, the
  `ls-tree` and the check of every object against its id) run with
  `GIT_GRAFT_FILE=/dev/null`, so git reads its grafts from a file that holds none: a grafts file written and removed
  between those two looks isn't seen, but it gives no commit other parents in those reads. The looks stay as a second
  safeguard, and their lookup of the file runs without the variable, since with it git answers the variable's path.
  git doesn't hand the variable to the `upload-pack` the fetch starts in the worktree, which still reads the
  worktree's `info/grafts`: that one only chooses the objects it sends, and the parents are read from the commits
  that arrive. The sandbox lets a job's commands write `$TMPDIR` but not that cache folder, so the folder is never
  made in `$TMPDIR`: one that can't be made fails the read with `Gate.GitFailed` (`The temporary folder for the
  protected changes couldn't be made:`, a space and the error's own message) before anything is fetched. As a
  second safeguard, the read still looks at the bare repository twice, failing with
  `Gate.GitFailed` and no id (`<path> isn't as git init made it, so the diff can't be trusted.`) when it holds
  anything git itself didn't make there. The first look, after `init` and before the fetch, refuses anything at
  `objects/info/alternates` or `info/grafts`, an empty file, a folder and a dangling link included; a config `init`
  wouldn't write, or none (only `[core]` and `[extensions]` with the names `init` sets, such as `bare` and
  `objectformat`, each with a value of letters and digits); any object, which is anything under `objects/` but the
  empty `info` and `pack` folders, named as `objects`; and any other entry `init` doesn't make. The second look, after
  the diffs and the `ls-tree`, also when the files have no changes, refuses the same two paths, a config whose bytes
  differ from the ones the first look read, and any other entry neither `init` nor the fetch makes. Both go by an
  allow-list, never a list of bad names: an entry passes only with a listed path as a plain file that isn't empty or
  a real folder, so a link, a FIFO or a file in a folder's place never passes, an unlisted folder (`hooks`, a `.git`)
  is named itself, and a folder a look can't read is refused, not thrown for. The first list is the files `HEAD` and
  `config` and the folders `objects`, `objects/info`,
  `objects/pack`, `refs` and the empty `refs/heads` and `refs/tags`; the second adds the file `FETCH_HEAD`,
  `refs/checked` with the files `main` and `head`, folders under `objects/` of two hex digits holding files of 38 or
  62, and `pack-<hex>` files in `objects/pack` ending in `.pack`, `.idx` or `.rev`. A listed entry that's missing
  passes, but the config. So the lists don't depend on the person's own git config, `init` runs with `--template=`,
  `init.defaultRefFormat=files` and `core.sharedRepository=false`, and the fetch with `maintenance.auto=false`. A
  look opens the config only when it's a plain file of 1 to 4096 bytes, so a FIFO, a link or a huge file planted there
  is refused unread, and removing the folder afterwards enters no link, a link put in the folder's own place
  included, and changes nothing a link leads to. Each of
  the six commands on that repository (`init`, the fetch, the two diffs, the `ls-tree` and the check of its objects)
  names it with an explicit
  `--git-dir=<folder>`, so git never looks for one around it, and carries `core.hooksPath=/dev/null` and
  `core.logAllRefUpdates=false`, so no hook planted there runs and no reflog is written. Neither look reads an
  object's contents, and a fetch checks only the objects it receives. So once the second look has passed, also when
  the files have no changes, `git fsck --full` checks every object in that repository, loose or packed, against its
  id, as the last of git's reads there, and any exit code but 0 fails the read with `Gate.GitFailed` and no id (`git
  fsck refused <folder> with exit code <code>, so the diff can't be trusted.`, then git's error when it wrote one,
  which says why: the code alone doesn't tell a swapped object from a repository git couldn't read). That refuses
  an object replaced after the fetch, and one planted between the first
  look and the fetch with contents its id doesn't name: planted alone it already failed the fetch, which compares
  what it receives with what is there, but among all the other objects of both commits the fetch asks the worktree
  for nothing and compares nothing. The check writes nothing to the repository and runs only git's own `refs verify`
  and `multi-pack-index verify`. It reads the person's `fsck.<id>` and never their `fetch.fsck.<id>`, so a history
  the fetch took only because `fetch.fsck.<id>` ignores a message fails the read: it fails closed, and the person
  sets `fsck.<id>` to match. The looks and the check still miss an object swapped and put back before the check, a
  listed entry other than
  the config whose contents were changed, and anything else planted and removed between the looks. A ref rewritten after
  the fetch is such an entry: the looks still don't see it, but it no longer changes what is read, since every read
  after the fetch names the commits by the ids pinned before it. A grafts
  file planted and removed between the looks is still not seen either, but with `GIT_GRAFT_FILE=/dev/null` it no
  longer changes what the seven reads take as a commit's parents. The move
  fails, leaving the job escalated, when it
  can't read an id or GitHub's `main` can't be verified (the check's code, or `Gate.OriginUnverified` for a `Pipeline`
  built without a check). `go-ahead` then reads GitHub's `main` afresh and that id again at the worktree's head, and
  one that differs or can't be read ends the go-ahead with `Job.GoAheadLapsed`. So a merge of `main` that changes only
  other lines of a protected file keeps it, and a change to the job's own protected changes, or one by `main` to them
  or to a line within 10 lines of them, doesn't.
- With `queue.requireMilestone` in `factory/config.json` (`QueueSettings`), `job.cs next` skips a queued issue that has
  no milestone and its `Queue.Empty` message counts them, and `job.cs queue` shows such an issue as `no milestone`. A
  repository whose Releases go by milestone sets it: a job's pull request takes its issue's milestone, and the
  `Milestone` check would fail one without only after all the job's work. Left out, it's off.
- `job.cs list` prints `stalled?` after a stalled job's Stage, in the same column (`Build stalled?`), so a job whose
  agent stopped before it reported shows apart from one still working (`StallCheck`, `factory/src/Workshop/Jobs/`,
  which `job.cs` hands `JobCli`; `JobCli` only prints its answer). Only Intake, Spec and Build are watched, each with
  its file: `intake.json`, `spec.md` and `build.md`. A job there is stalled when it has been at the Stage longer than
  the Stage's limit, counted from its latest move into it; the Stage's file wasn't written at or after that move; and
  no file in its worktree (`.git` left out) or its job folder was written within the limit. A job in its first run at
  Intake has no move into it, so only its quiet folder times it, and any `intake.json` counts. A manual job at Build,
  and a job at any other Stage, is never stalled. A Stage's limit is its longest finished run in every job's
  `job.json` (from a move into it to the next move, leaving out a run that ended at Escalated, NeedsInfo or
  Rejected, and leaving out of each run the time the job was stopped within it, up to the run's end for a stop never
  resumed), plus `stall.marginPercent` percent of it, never under `stall.floorMinutes` minutes, which a Stage with no
  finished run takes (`StallSettings` in `factory/config.json`, 20 and 5 when left out; a negative value is refused
  with `Config.Invalid`). The history is read only when `list` asks, so a `job.json` it can't read fails no other
  command.
- `job.cs next` doesn't skip an issue for the paths it names: intake judges them, accepting protected files only
  from an author with write access and writing them to `intake.json` as `protectedFiles`. `job.cs move <issue> spec`
  checks that again on a Workshop job whose `intake.json` lists any, and with `gate.jobsMayAddFiles` `true` on every
  Workshop job: it asks GitHub for the issue author's permission (`IIssueTracker.ReadAuthorAsync`, `IssueAuthor`) and
  refuses one without `admin` or `write` with `Job.UntrustedAuthor`, a GitHub call that fails with its error, and an
  `intake.json` it can't read, leaving the job at Intake. With `gate.jobsMayAddFiles` `true` and no file listed, an
  author who can't write, or a GitHub call that fails, refuses nothing: the move goes on without recording
  `JobEvent.AuthorCanWrite`, which the Gate doesn't go by: it asks GitHub itself before the job adds a file; the failed
  call leaves a line in the move's
  warning (`Pipeline.CommentWarning`). A 404 there reads as `none`, since an
  organisation's member may not be the repository's collaborator. The move records the files it checked
  (`JobEvent.ProtectedFiles`), and the Gate and the go-ahead's protected patch trust only those of the files
  `intake.json` lists (`Job.TrustedProtectedFiles`): one it lists after the move, or on a job whose `job.json` can't
  be read, counts as unlisted. The files `gate.jobsMayAddFiles` lets a job add need no list, only the author's write
  access when the Gate asks. A manual job's person names its files, so its list is trusted as written.
- `job.cs pr <issue> --title <title> --body-file <file>` opens a job's draft pull request from the branch its
  worktree is on (`IWorktreeBranch`, `GitWorktreeBranch`), which must be the job's (`feature/<issue>-*` or
  `fix/<issue>-*`), unless the branch already has one open, and prints `OPENED <pr>` or `EXISTS <pr>`. It creates it
  with `gh api -i`, so a failure names GitHub's HTTP status even when the body is empty, and a 5xx is
  `GitHub.ServerError`, which may still have opened one: it waits 2, 4 and 8 seconds before the three retries and
  looks for an open pull request on the branch before each, and after the last, so it never opens a second. Then it
  gives the pull request the issue's milestone, when it has one; a milestone it can't read or set refuses with
  `PullRequest.MilestoneNotSet`, the pull request left open, so running it again only sets it.
- `job.cs sync` ends a job whose pull request was merged without `job.cs merge`: a pull request into `main` on the
  job's branch, merged after the job started, with none still open on it. Only a pull request whose head repository is
  this repository counts, open or merged (`PullRequest.InThisRepository` and `MergedPull.InThisRepository`, which
  `GhPullRequests.ListMergedAsync` fills as `ListOpenAsync` does): a fork's, or a deleted fork's, on a branch named
  for the job never does, so an open one doesn't keep the job waiting and a merged one doesn't end it. It's the only
  way to `Merged` besides `merge`
  and the move from `Approve`: a pull request closed without merging doesn't count. It writes each ended job's
  `cost.json` as `merge` does, with the same warning when it can't. After the `MERGED` lines of the jobs it ended, it
  prints at most one such `NEXT:` line for the whole run, with the count from `SyncResult.FreeSlots`, and only when it
  ended at least one job and a slot is free, a sync that then stops with an error included: a slot that was already free
  isn't news. That count is also taken after the sync has already changed GitHub and the jobs, so a `job.json` it can't
  read makes it 0, no slot is reported and no `NEXT:` line prints, and the sync never fails or throws for that.
- `gate.cs` runs the main checkout's `checks.sh --in .worktrees/<issue>`, or for a `--merge` run that may record its
  count `--in` a fresh checkout of the judged commit (below), so a job can't weaken its own checks, and
  writes `gate.json` and `gate.log` to `factory/jobs/<issue>/`, with `gate.md`, a copy of the run's
  `TestResults/summary.md`, whenever the checks wrote one. It deletes an earlier `gate.json` and `gate.md` first, and
  keeps a copy of each run's three files in `gates/<k>/`, numbered from 1, so a later run never hides an earlier
  failure. A number that anything in `gates/` has, a link that leads nowhere or a plain file included, is never used
  again: the copy goes under the number after the highest one.
  It doesn't run `checks.sh` again when the last `gate.json` passed, held nothing and listed no
  `protectedChanged`, at the worktree's clean head, against the same GitHub `main` (`main`) and the same `intake.json`
  bytes (`intake`, their SHA-256), with `--merge` only after a `--merge` run (`merge`): it takes that run's `gate.log`
  as the checks' output, judges every other rule afresh, writes `checksFrom`, and prints `REUSED <issue> checks from
  <when>` after `PASS`. Agents can write `gate.json` and `gate.log`, as they can the gate's own code: a forged pair can
  skip `checks.sh`, which CI runs again, and with a planted coverage report the test-count and coverage rules, which CI
  doesn't, leaving those to the reviewers; never the protected paths' rules or a push's hold. Deleting `gate.json`
  forces the checks. Only `job.cs` moves a job. It also fails a branch whose first change to code comes before a commit
  to tests, that leaves a changed code file under 80% line coverage, or that runs fewer tests than `main` did where the
  branch starts (`factory/jobs/main-tests.json`, from `gate.cs --baseline`). A changed C# file missing from the merged
  coverage passes as one with no executable lines only while the report lists another file of its project (the folder of
  the nearest `*.csproj` above it, or its own folder): otherwise no test measured the project, as when its assembly's
  name matches the coverage's `-*.Tests*` filter, and it fails with `Gate.NotMeasured`. The AppHost, which the coverage
  leaves out on purpose, isn't judged, but only one whose `AppHost.csproj` the branch didn't add. A branch that can
  compile a file from a measured project's folder into an assembly the coverage leaves out gets no missing file excused:
  one that changes a `.csproj`, `.proj`, `.projitems`, `.props` or `.targets` file with a `<Compile>` that includes or
  removes, `EnableDefault…`, `DefaultItemExcludes`, `DefaultExcludes…`, `CreateItem`, an `<Import>` or a property that
  imports (`CustomBefore…`, `CustomAfter…`, `DirectoryBuild…`), in any case or attribute order; that changes a `.user`
  or `.rsp` file, which MSBuild reads by itself; or that adds a project above a changed file's own. A missing file under
  a nested `obj` folder, which the coverage's `-**/obj/**` filter drops, is never excused. It fails a committed
  `*.received.*` snapshot, and a changed `*.verified.*` baseline unless intake flagged `ui`. It fails, with
  `Gate.UnprovenCriterion`, the rows of the `## Fails if` table in the job's `build.md` (`FailsIfTable`, read through
  `JobFolder.ReadBuildNotes`) whose Failed is `0`, naming each criterion and mutation, and each row it can't read,
  whatever the checks did, cutting each cell or line it echoes to 80 characters and listing the criteria it names as
  the failure's `criteria` in `gate.json`, which `/workshop` reads instead of the message. On a Workshop job whose
  `spec.md` (`JobFolder.ReadSpec`) names a test for a criterion under `## Acceptance criteria`, it fails a `build.md`
  without the table, or none, with `Gate.NoFailsIfTable`, and a table without a row for such a criterion with
  `Gate.NoFailsIfRow`, counting every criterion but one whose `Test:` line says `unproven by the tests this job may
  touch`; one with no `spec.md`, none listing an unindented numbered criterion there outside fenced blocks, or a fenced
  block that never closes, fails with `Gate.UnreadableSpec`, which `/workshop` escalates. A manual job's `build.md`
  passes without the table. It fails a `.cs` or `.razor` line the branch adds that's over 120 columns, a tab counting as
  2, with `Gate.LongLine` naming each file, line and width; lines already on `main` don't count, nor do lines in the
  files `factory/workshop.json`'s `owned` lists (`OwnedFiles.ForRepository`, read from the checkout `gate.cs` runs in).
  `checks.sh` fails the same lines first, as its last step, so the Gate's rule is a backstop for a branch pushed past
  the Checks. A protected or human path that starts with `**/` matches the root's file too, as in a `.gitignore`.
  Before judging a job or counting the baseline, it checks the local `origin/main` against `main` on GitHub
  (`GitHubOriginCheck`), with `gh api` and the `repository` `factory/config.json` names, never `.git/config`'s remote.
  It asks only when the person's `WORKSHOP_TRUSTED_REPOSITORIES`, owner/name entries separated by spaces or
  commas, lists that `repository`, ignoring case (`TrustedRepositories`): sandboxed commands can write
  `factory/config.json` but not the person's environment, as long as nothing gives the gate a launch profile. So the
  gate is run with `dotnet run --no-launch-profile`, and a `*.run.json` or `Properties/launchSettings.json` in
  `factory/bin`, which could set `WORKSHOP_TRUSTED_REPOSITORIES` or `WORKSHOP_TRUSTED_BUILD_FILES` for it, refuses
  judging a job or counting the baseline with `Gate.OriginUnverified`, before GitHub is asked. That protects the
  repository's name and the gate's environment, not the gate itself: its code and build inputs in the main checkout
  (`factory/bin`, `factory/src`, their gitignored `obj/`) can be written by the same commands, and CI on GitHub,
  judging against the real `main`, stays the last check. A different or missing `origin/main` refuses it with
  `Gate.OriginMismatch`; no `repository`, one the list leaves out, GitHub out of reach or an answer it can't read, with
  `Gate.OriginUnverified`. A job is also judged by the `protectedPaths` and `humanPaths` of the `factory/config.json`
  GitHub's `main` holds, added to the ones `gate.cs` read from the main checkout's file, which sandboxed commands
  can write: that file can name another path and never take one away. The Gate knows GitHub's file by its blob id.
  It takes the lists from the main checkout's file when that is the blob, as it is or with LF endings, and otherwise
  from the object with that id in the main checkout, read through `WorktreeGit`, so it's never fetched, and taken
  only once its text hashes to the id, as the runner gave it or with a leading byte order mark put back. A mark is
  skipped when a config is read as JSON and never when it's hashed. When that object can't be read, its bytes aren't
  the blob's, or they're no JSON object with both lists as lists of text, the job is refused with
  `Gate.OriginUnverified` too, naming `factory/config.json`, before the branch is read or a check runs. Where
  GitHub's `main` holds no such file, the handed lists alone count. It reads `main` as the branch, and the blob ids at
  the root of GitHub's tree too, with `.config/dotnet-tools.json`'s and `factory/checks.sh`'s. From then on it uses the
  commit it checked, never the name `origin/main` again: the branch is compared with it, and the baseline checks it out.
  The baseline's checked-out root build files, tool manifest and `checks.sh` must be GitHub's blobs, or it refuses with
  `Gate.OriginMismatch` before running anything. The rest of the gate still reads the objects as `.git` holds them: only
  those files are held to GitHub's own ids, a fresh checkout whose count may be recorded is held whole to the judged
  commit's tree id (below), and only the go-ahead's protected patch (`GitProtectedPatch`) is read from objects a fetch
  has checked against their ids.
  Before the checks and after them, it refuses the job with `Gate.BuildFileAbove`, naming each, when a build in the
  worktree would read a file above it that no diff shows: a `Directory.Build.*`, `Directory.Solution.*`,
  `Directory.Packages.props`, `global.json`, `pnpm-workspace.yaml`, `nuget.config`, `.editorconfig`, `.globalconfig`
  or tool manifest, in any folder up to `/`, even where the worktree has its own, which can import it. The walk follows
  the folders' physical paths, which a build sees, and the worktree or a folder between it and the checkout's root
  being a symbolic link refuses it. Any under `.worktrees/` counts, since git ignores that folder. One at the root
  counts unless its bytes, or them with CRLF turned into LF, hash to the blob the job's merge base holds at that path,
  read with `git rev-parse` through `WorktreeGit` from a merge base found the same way, and to the blob GitHub's `main`
  holds there; a symbolic link there counts too. A tree or blob the checkout lacks isn't fetched, so the file counts.
  Sandboxed commands can write the checkout's `.git`, so its index,
  filters, file monitor and replace refs aren't asked, and a commit or object only it holds vouches for nothing. A
  checkout behind the merge base is
  refused until it's pulled, and a branch behind the checkout until it merges `origin/main`. Above the repository one
  counts unless the person names it in `WORKSHOP_TRUSTED_BUILD_FILES`, full paths separated as in `PATH`, such as a
  `nuget.config` they keep beside their checkouts. A folder above it can't read refuses it too. One planted after the
  first look and removed before the second isn't caught.
  `gate.cs --baseline` counts `origin/main` with that commit's own `checks.sh`, the one `main` trusts, in a worktree in
  a new folder outside the repository (`workshop-main-tests-<id>`), removed afterwards (`Gate.BaselineAsync`).
  `GateFolder` makes and removes that folder as it does the push's repository, below, in the person's cache folder,
  which `gate.cs` passes as `scratchFolder`: sandboxed commands can write `$TMPDIR`, so it's never made there, and a
  `Gate` without a scratch folder, or one where the folder can't be made, refuses the count with `Gate.GitFailed`
  (`The temporary folder for the baseline couldn't be made:`, a space and the error's own message) before any git
  command runs. Its `git worktree add
  --detach <folder> <commit>` runs outside the sandbox in the checkout, whose git config sandboxed commands can
  write, so it goes through `WorktreeGit.AddAsync` (below): no filter and no hook that config names runs, and a blob
  the checkout lacks is never fetched, which refuses the count with `Gate.GitFailed` before `checks.sh` runs. So
  does a conditional include (`includeIf`) in the checkout's own config, and any include in its own
  `config.worktree`, each of which the add refuses (below). After the
  checks, which ran `main`'s own tests, the forced `git worktree remove` and the `git worktree prune` each run through
  `WorktreeGit.ChangeAsync`, with no hook; when the hooks can't be turned off neither runs, the folder is still
  deleted and the count stands. So the
  main checkout's
  branch and files, ignored ones above a worktree included, never change the count, and two counts never share a
  folder. That folder only its user can open, and it holds stubs beside the worktree (`Directory.Build.*`,
  `Directory.Solution.*`, `Directory.Packages.props`, `global.json`, a root `dotnet-tools.json`, an empty
  `pnpm-workspace.yaml`) that end MSBuild's, the SDK's, `dotnet tool restore`'s and pnpm's search upward, so those
  files in a folder above never reach the build. NuGet merges every `nuget.config` above instead, so one
  there, or a folder above it can't read, refuses the count with `Gate.BuildFileAbove` (`NuGet would read these
  above the baseline's folder, and could restore other packages: <paths>. Remove each, then count again.`), before
  the checks and after them. One planted and removed between those looks isn't caught: give `main`'s own a
  `<clear />` in its sources and its own `globalPackagesFolder`.
  A failed count writes the checks' output to `factory/jobs/main-tests.log`. With `factory` or `factory/jobs` a link, a
  count that passed or is reused isn't saved, and `gate.cs --baseline` is refused with `JobFile.Unwritable`, naming the
  folder.
  When a passed `--merge` run recorded the tree GitHub names for `main`, `gate.cs --baseline` saves that run's count
  for `main`'s commit without running the checks and prints `REUSED`; in every other case it counts. The origin check
  above still comes first, and refuses as before. The record is one line, `<tree> <count>`, in `workshop-tested-tree`
  in the person's cache folder (`TestedTree`), which `gate.cs` passes as `testedTreeFolder`: sandboxed commands can't
  write there, so no count under the repository is ever reused, and a `Gate` without that folder records and reuses
  nothing. A `--merge` run that may record runs its checks in a fresh checkout of the judged commit, made as the
  baseline's is, so no file git ignores in the job's worktree changes the count. A passed `--merge` run records nothing,
  and leaves the earlier record, in six cases: its tree has a slow test project; it reused an earlier run's checks; the
  tree id computed from the files, modes and paths in that fresh checkout, without asking git and before anything runs
  there, isn't the judged commit's, so the checks ran in the job's worktree; its checks couldn't run, or didn't pass, in
  that fresh checkout, or their results couldn't be put in the job's worktree, so they ran in the job's worktree; its
  commit's `factory/checks.sh`, or the main checkout's copy that ran, isn't the one GitHub's `main` holds; or the
  worktree, read again right before the record, isn't clean at the judged commit. What the Gate can't tell counts as
  such a case. So a tree git doesn't check out as it's stored never records: one whose files get CRLF line endings, one
  with a submodule or, on Windows, one with an executable file. Any other passed `--merge` run replaces it, whether or
  not it pushes, with the tree of the commit it judged and its count. A baseline runs only the fast tier, so the tiers
  are asked first (`checks.sh --list --in <fresh checkout>`), and a tree with a slow project gets no fresh run; reused
  checks have their count from `gate.log`, which a job's commands can write. A baseline also runs the tree's own
  `checks.sh`, so the running copy is compared with GitHub's before the fresh checkout is made, where a difference makes
  none, and again after the checks. The judged commit's tree is read in the job's worktree by the commit's id, and the
  fresh checkout's own id (`TestedTree.IdOf`) is computed and compared with it before `--list`, whose restore writes
  `obj` folders into the checkout: the main checkout's `.git`, which sandboxed commands can write, can make `git
  worktree add` leave files out or change them (sparse patterns, attributes, a swapped object) and hide it from `git
  status`. A checkout that differs, or can't be read whole, gets no `--list` and no fresh run. The fresh checkout is a
  worktree of the commit in a new folder of its own (`workshop-merge-tests-<id>`), made, looked above for a
  `nuget.config` and removed by the baseline's own code (`Gate.InNewCheckoutAsync`). A run that passes there is the only
  one: its `TestResults` replace the worktree's, copied but for `checks-passed`, `checks-ignored` and `checks-files`,
  with the coverage report's file names changed to the worktree's, so the coverage rule, `flakyTests`, `gate.md` and a
  later run that reuses the checks read them. The report's names are changed before the copy starts. The copy goes into
  a new folder in the person's cache folder, where sandboxed commands can't write, under a name no one can guess
  (`workshop-results-<id>`). Each folder of it is checked not to be a link and each file is made only where nothing
  stands at its name. The finished folder is then moved into place as `TestResults` in one step, so nothing is made in
  or beside the worktree before that and nothing planted there is opened or entered. When that folder can't be made, or
  the copy or the move fails, as a move between two file systems does, the copy is removed and the fresh run can't
  stand in. Nor can it with a report that can't be read: a link, one in a folder that is a link, one that isn't a plain
  file, an empty one, one that's no XML or one its user may not read. When it can't stand in, `checks.sh --merge --in
  <worktree>` runs as for any other run and alone gives the verdict, the count and `gate.log`. So none of the six fails
  a job, or changes its push or its hold. When the checks ran in that fresh checkout and didn't pass, `gate.json` and
  its copy in `gates/<k>/` keep their exit code as `freshRunExitCode`, whatever the run in the job's worktree gives. It
  changes no verdict, nothing about it goes into `gate.log`, and it's left out of any other run's report, one that
  reuses that run's checks included. A record that can't be made changes nothing about the run, and one that can't be
  read, or isn't a plain file, counts as none.
  On a Workshop job it fails a changed protected path that intake's `protectedFiles` doesn't name exactly, or that the
  Workshop owns, with `Gate.ProtectedPath`, and lists the ones it names as `protectedChanged`.
  With `gate.jobsMayAddFiles` `true` in `factory/config.json`, `false` when left out, a Workshop job may also change or
  add a protected file the issue doesn't name. The Gate lists each in `gate.json` as `addedFiles` and in
  `protectedChanged`. `.claude/settings.json`, `.claude/settings.local.json`, `.claude/hooks/**`,
  `factory/workshop.json` and the paths `gate.issueMustName` lists still need the issue to name them, and a file the
  Workshop owns is always refused. While the main checkout's `factory/config.json` or the one GitHub's `main` holds says
  `true`, the Gate compares every path a Workshop job changed with all of these, with the protected paths and with
  `humanPaths`: in any letter case, with a look-alike character read as the letter it resembles, and with an entry in
  the place of a folder above such a file. So a path that only stands for a protected one is added or refused as that
  one would be, and one that only stands for a `humanPaths` file is listed in `humanPaths`. The issue's author needs
  write access: the Gate asks GitHub for it whenever a job would add a file, and the `JobEvent.AuthorCanWrite` the move
  to Spec saves is only a record. The setting counts only when the main checkout's `factory/config.json` is the file
  GitHub's `main` holds, and its `factory/workshop.json` is too, or GitHub's `main` has none: while that
  `factory/workshop.json` isn't, a protected file the issue names is refused too.
  Then `--push` doesn't
  push: it writes `held` to `gate.json` and prints `HELD <issue>`, unless the job's go-ahead recorded the same
  protected patch the head has now. A patch it can't read holds the push. That hold is for a repository where a
  person reviews protected changes, which `personReviewsProtected` in `factory/config.json` says (`WorkshopConfig`;
  `true` when left out, and a value that isn't `true` or `false` is refused with `Config.Invalid`). `gate.cs` reads
  it from the main checkout's config and hands it to `Gate`, never from the job's worktree. With `false`, a passing
  `--push` isn't held: it pushes the named protected changes, resting on no go-ahead, so a job stopped and resumed
  during the run still pushes, and a file intake didn't name still fails with `Gate.ProtectedPath`, unless
  `gate.jobsMayAddFiles` lets the job add it. Every passing run
  of a Workshop job then writes `noPersonReview` to `gate.json` (`GateReport.NoPersonReview`), pushed or not and
  whatever it changed; a manual job's run never does, and the field is left out when it's `false`.
  `personReviewsProtected` `false` counts only when the main checkout's `factory/config.json` is the file GitHub's
  `main` holds: otherwise a person reviews, and the push is held. `gate.cs` prints `NO PERSON REVIEW <issue>` on such a
  run, and `/workshop` and the approver go by that line, never by `gate.json`'s `noPersonReview`, which stays only as a
  record. A worktree that isn't clean is refused with `Gate.DirtyWorktree`, which names the files, and `/workshop` waits
  only when all of them are a sandbox's placeholders, untracked empty files or links to `/dev/null`: it runs the gate
  again a minute apart, at most 30 runs, and stops for the person otherwise.
  `gate.cs <issue> --merge --push --head <commit>` judges and pushes only that commit: a worktree at another one is
  refused with `Gate.HeadMoved` before the checks run, and one that left it while they ran keeps its pass and pushes
  nothing, with the same code. So does one whose head git can't give after the checks, whatever it printed. The
  commit is a full id, as for the merge, `--merge --push` without one prints the
  usage, and `--push` alone and `--release` take none. `gate.cs <issue> --release`
  (`Gate.ReleaseAsync`) pushes a held job a person gave the go-ahead, without the checks: only a Workshop job whose
  go-ahead recorded a protected patch (`Gate.NoGoAhead`), whose `gate.json` passed at that head (`Gate.NotPassed`),
  and whose worktree is clean at it (`Gate.HeadMoved`); it prints `PUSHED <issue> at <head>`. Right before that
  push it asks the origin check, as a judged run does before the checks: a local `origin/main` that isn't GitHub's
  `main` refuses the release with `Gate.OriginMismatch`, and a repository that isn't trusted, or GitHub out of
  reach, with `Gate.OriginUnverified`, each pushing nothing. The Gate pushes
  outside the sandbox, and sandboxed commands can write the git config of the job's worktree and of its checkout,
  so no push runs in either (`GitBranchPush`): none runs a program that config names, an SSH command, a credential
  helper, an `ext::` address or a hook, and none goes where it leads (`remote.origin.url`, `pushurl`,
  `url.<x>.insteadOf`). Every push, `--push`'s (with or without `--merge`) and `--release`'s, goes from a new bare
  repository of the Gate's own, in a folder only its user can open (`workshop-branch-push-<id>`, made with
  that mode before `git init --bare --template=`), and removed afterwards, however the push ends. `GateFolder`
  makes and removes that folder, for the protected patch's repository and `clean.cs`'s too. It's made in the
  person's cache folder, `.cache` in their home (`GateFolder.Cache()`, which `gate.cs`, `job.cs` and `clean.cs`
  pass in), with the folders above it when they're missing: the sandbox lets a job's commands write `$TMPDIR`, so
  the folder is never made there, and a home that is blank or no full path gives no folder at all, which refuses
  the push as a folder that can't be made does. On Windows only, the removal first clears the read-only mark git
  leaves on its files, entering no link. One it can't
  remove, or one already gone by then, never changes the push's answer. A link put in the folder's own place
  meanwhile is removed as a link, with nothing behind it looked at or changed. That `init` carries
  `core.sharedRepository=false`, so the folder keeps its mode when the person's own config shares repositories with
  a group or with everyone. A temporary folder that can't be made, as in a scratch folder that is blank, that is a
  file or that its user may not write, is `Gate.GitFailed` (`The temporary folder for the push couldn't be made:`, a
  space and
  the error's own message), before any git command runs. The folder gets the judged commit by a fetch of its id
  from the worktree, with no tags and no ref of the worktree's, which starts with `WorktreeGit`'s options and runs
  with its variables, so an object the worktree lacks fails the push with `Gate.GitFailed` and no promisor remote's
  program runs; so does an `init` that fails. The fetch alone also carries `protocol.version=2` and
  `protocol.file.allow=always`, so the person's own config can't refuse it: before version 2 git hands over only
  what a ref points at, which the judged commit no longer is once the branch moved, and `protocol.file.allow` can
  refuse a folder on disk. `git push` carries neither and follows the person's settings. The push goes to
  `https://github.com/<repository>.git`, the
  `repository` `factory/config.json` names, and only when the person's `WORKSHOP_TRUSTED_REPOSITORIES` lists it
  (`TrustedRepositories`, as for the origin check): with no `repository`, one the list leaves out, or a `Gate` built
  without a `GitBranchPush`, nothing is pushed and no git command of the push runs (`Gate.OriginUnverified`, a
  `--push` run keeping its pass). The checkout's `origin` is never read. `gate.cs` builds the push from
  `settings?.Repository` and that variable, which
  `ScriptWiringTests.GateScript_Gate_GetsThePushForTheTrustedRepository` pins, a test in the Workshop's own repository
  that the repositories it's applied to don't get. Each of the three commands names the fresh repository with
  `--git-dir=<folder>` and `-C <folder>` and carries `core.hooksPath=/dev/null`, so git reads only that repository's
  config and the person's own: their credential helper, their `core.sshCommand` and their `insteadOf` still count, and
  no hook from a hooks folder runs, `pre-push` or `reference-transaction`, whoever's config names the folder. A hook
  the person's own config names by itself (`hook.<name>.command`) still runs there, outside a job's reach. The push
  sends the judged commit by its id, the head
  the Gate judged or the go-ahead's, to the full ref of the Job's own branch
  (`<commit>^{commit}:refs/heads/<branch>`), never `HEAD`, which a process left running or a test during the checks
  can move after it was judged. git takes a bare id as a ref's name before it reads it as an object's, so a branch or
  tag named after the judged id would be pushed in its place: no ref's name can hold `^`, so `^{commit}` leaves only
  the object, and the fresh repository holds no ref of the worktree's. The
  branch is the one the worktree is on, which must be `feature/<issue>-*` or `fix/<issue>-*`: any other branch, or
  none, is refused with `Gate.NotJobBranch` and nothing is pushed, for `--release` too. The Gate reads it as a full
  ref (`git symbolic-ref -q HEAD` through `WorktreeGit`, with exactly `refs/heads/` taken off), not through
  `GitWorktreeBranch`, whose
  `--short` answers `heads/<branch>` when a tag or `refs/<branch>` has the branch's name; a ref outside `refs/heads/`
  keeps its full name and is refused. On `--push` the run keeps its pass and carries the error, as for a push git
  refuses.
  The Gate's other reads of a worktree go through `WorktreeGit` too: the `cat-file` that reads a protected file's
  text for the tightening check, where a blob the worktree lacks isn't fetched and reads as `cantJudge`. The push's
  fetch from the worktree carries its options and variables;
  the push's `init` and `git push`, which run on the fresh repository, don't. The baseline's `worktree add`, its
  forced `worktree remove` and its `worktree prune`, and `clean.cs`'s `worktree prune`, carry them too, with the
  hooks off (`WorktreeGit.AddAsync`, `ChangeAsync`).
  It lists the tests the checks reran and saw pass (`TestResults/flaky.tsv`) as `flakyTests` in `gate.json`, without
  failing.
  It lists the changed files that match `humanPaths` in `factory/config.json` as `humanPaths` in `gate.json`, without
  failing; only when no go-ahead holds does `/workshop` then escalate the job at Approve without the approver, and not
  when the Gate's line says no person reviews, where the approver judges them: a held
  push's go-ahead decides them too. The one exception is a job at Approve for rulings, where the approver answers
  first, told so by `/workshop`'s own line. The ones that match
  `uiPaths` go into `gate.json` as `uiPaths`, also without failing.
  Code and tests are the folders in `gate.codeFolders` and `gate.testFolders` (`src/` and `tests/` without them), and
  the line limit is `gate.maxLineWidth`.
  It reads the job's `kind` from `intake.json`: refactor and test-fix jobs skip test-first, a refactor may not touch
  tests and a test-fix may not touch code. With no `intake.json` the kind is unknown; one that isn't JSON is refused
  with `JobFile.Unreadable`.
- `Gate` (`factory/src/Workshop/Gates/`) makes every decision behind `gate.cs`: it reads the intake and the baseline,
  judges the commits, writes the report through `JobFolder` and pushes only after a pass, answering with an `Outcome`
  and its stable code. `GateCli` only parses the arguments and prints. Test the rules through `Gate`, and only parsing
  and output through `GateCli`.
- `JobFolders` (`factory/src/Workshop/Jobs/`) owns every path and file of a job: `factory/jobs/<issue>/`, `.worktrees/<issue>`
  and each JSON file the scripts read back, which comes back as `JobFile.Missing` or `JobFile.Unreadable` naming it,
  shoot's `shots/` and `shots.json` included. No script builds a job's path itself.
- `job.cs move <issue> build` from a later Round moves the ending Round's `review-*.json` and `approval.json` into
  `factory/jobs/<issue>/rounds/<round>/` (`JobFolder.ArchiveRound`), replacing earlier copies. The approver, the
  dashboard and `ReadReviews` see only the current Round; the earlier ones are kept for the record.
  `job.cs move <issue> build --conflict` keeps the Round and files nothing, so the Round's next reviews replace its
  answers. `JobEvent.Conflict` marks the move in the history, and `Job.MoveTo` caps those moves at `maxBuildRounds`
  with `Job.ConflictsExhausted`.
  `job.cs move <issue> spec --tests`, from Review, Build or Approve, sends a job back for the
  tests or criteria its review, its builder or its approver found the spec doesn't name. It keeps the Round and files
  nothing too, and so does the `job.cs move <issue> build` that follows it, while the history's latest move is that
  send-back. `JobEvent.Tests` marks the move, and `Job.MoveTo` caps those moves at `maxBuildRounds` on their own with
  `Job.TestsExhausted`: conflicts and Rounds don't count toward that cap, nor these moves toward theirs, so only that
  cap limits how often Review, the builder and the approver together send a job back to Spec.
  `Pipeline.MoveAsync` copies the `ProtectedFiles` and the `AuthorCanWrite` of the job's earlier move to Spec onto the
  send-back and doesn't read `intake.json` for it, so no file becomes trusted after intake.
  `job.cs move <issue> spec --widen`, from Approve only, is a widening: the approver ruled that a leftover belongs to
  the job though the spec forbids its fix or leaves it out. Its `JobEvent` has no `Tests`, which alone tells it from
  a send-back for tests in the history, so `JobEvent` has no field for it. It keeps the Round and files nothing, as
  the build after it does, carries the same `ProtectedFiles` forward, and ends the go-ahead. It carries the same
  `AuthorCanWrite` forward too. A job gets one, or two once it has the extra Rounds, then `Job.WideningsExhausted`;
  with no Round left it's `Job.RoundsExhausted`.
  Widenings and send-backs for tests don't count toward each other's cap.
  `job.cs move <issue> build --extra-rounds`, from Review or Approve, and `job.cs move <issue> spec --widen
  --extra-rounds`, from Approve, give a job its extra Rounds, once: `Job.ExtraRounds` keeps how many moves the history
  held then, and is left out of `job.json` until they're given. The Round limit is then `maxBuildRounds + 2`,
  counted from `maxBuildRounds` whatever Round the job is in, for every move back to Build; the caps on conflicts and
  on send-backs for tests stay at `maxBuildRounds`. Given on a move to Build, they start the next Round there; given
  on a widening, the Round goes up on the build that follows. They're refused with `Job.ExtraRoundsExhausted` once
  given, or at a Round of `maxBuildRounds + 2` or more, and with `Job.ExtraRoundsNotNeeded` while a Build Round and
  a widening are both left. Either flag on any other move, or with `--conflict`, `--tests` or a go-ahead, is
  `Job.IllegalMove`, and a stopped job answers `Job.Stopped` first. `job.cs` doesn't tell a manual job apart here:
  `/workshop` never runs either flag for one.
- `gate.cs` and `shoot.cs` read a job's branch once, through `IBranchChanges` (`GitBranchChanges`,
  `factory/src/Workshop/Gates/`): its head, where it leaves `origin/main`, whether the worktree is clean, the changed
  files, each commit's files, oldest first, and the lines it adds to C# and Razor files (`git diff -U0`). The Gate's
  rules and shoot take that record, so their tests hand one in; only `GitBranchChangesTests` fakes git's commands.
  A passed `gate.cs <n> --merge` run that may record its tested tree reads the branch a second time, right before the
  record.
  It resolves `HEAD` once (`rev-parse HEAD`), and every later read, the two diffs, the `merge-base` and the
  `rev-list`, names that commit id, so a `HEAD` that moves during the read changes nothing it reports.
- `WorktreeGit` (`factory/src/Workshop/Gates/`) runs every git command the engine reads a job's worktree with, outside
  the sandbox, so that none runs a program the worktree's git config names, which a job's commands can write:
  `GitBranchChanges`, the Gate's own reads, `GitHubOriginCheck`'s read of `origin/main`, `GitProtectedPatch`,
  `GitWorktreeBranch`, both dashboard probes and `clean.cs`. A read is `-C <folder>`, its options, then the command:
  `--no-replace-objects`, `--no-lazy-fetch` (no fetch of a missing object, which would run a promisor remote's
  program), `--no-optional-locks` (no index refresh, so no `post-index-change` hook), `core.commitGraph=false`,
  `advice.graftFileDeprecated=false`, `core.fsmonitor=false` and `--shallow-file` with an empty name. It runs with
  `GIT_GRAFT_FILE=/dev/null` and `GIT_NO_LAZY_FETCH=1`. The options don't set `core.hooksPath`: the Gate's push sets
  it to `/dev/null` itself, on its own fresh repository, and so do the three commands that change a checkout.
  `AddAsync` (the baseline's `worktree add --detach`), `ChangeAsync` (`clean.cs`'s `branch -D` and `worktree prune`,
  and the baseline's forced `worktree remove` and `worktree prune`)
  and `RemoveUnchangedAsync` (`clean.cs`'s `worktree remove`) each carry the options, the variables and
  `core.hooksPath=/dev/null`. Both prunes go through `PruneAsync`, which first lists the worktrees afresh (`worktree
  list --porcelain -z`, a read, so a folder's name that holds a line break stays whole) and runs the prune through
  `ChangeAsync` only when that listing succeeds and no worktree it lists after the first one, the main checkout,
  has its folder on disk with nothing in the place of its `.git`. A folder is on disk unless it is shown to be
  gone (nothing in its place, or a folder above it missing): one whose name isn't UTF-8, which .NET reads with
  U+FFFD in it, or that can't be looked at, as below a folder that can't be searched, skips the prune too. The
  Gate asks after its own worktree is removed,
  so a `.git` the checks deleted is seen, and a skipped prune never fails the count.
  This git also runs a hook the config names by itself (`hook.<name>.command`), which
  no hooks folder turns off, so each first lists those (`config -z --name-only --get-regexp ^hook\.`, exit 1 for
  none) and sets `hook.<name>.enabled` to `false` for each, placed as the filter overrides below are; a lookup that
  fails, or a hook's name that isn't UTF-8, is the answer and the command doesn't run. `RemoveUnchangedAsync` lists
  them in the checkout and in the worktree it removes, whose own `config.worktree` can name others, and turns both
  off. `AddAsync` also turns every
  filter off, listed in the checkout, so a checked-out file is written as it's stored. Before anything else it
  refuses a checkout whose own config holds a conditional include, whatever its condition (`config -z --show-scope
  --name-only --get-regexp ^include(if)?\.`, one lookup that lists plain and conditional includes, where the scope
  `local` or `worktree` is the checkout's own config, the
  files it includes among them; exit 1, or nothing listed, is none): such an include can bring in a filter or a hook
  only for the new worktree's git dir, which no lookup in the checkout lists. It answers exit code 128 and
  `<checkout>'s git config holds a conditional include, which can name a program only the new worktree's git would
  run, so nothing was added. Remove the include, then try again.`, and one in the person's own config, which a
  job's commands can't write, doesn't stop the add. It refuses a plain include (`include.path`) in the checkout's
  own `config.worktree` too (the scope `worktree`, with `extensions.worktreeConfig` on), whether or not the file it
  names is there: `git worktree add` copies that file into the new worktree's git dir, `.git/worktrees/<id>`, where
  a relative path leads to another file than in the checkout, so `../x.inc` names a missing file for every lookup
  in the checkout and `.git/worktrees/x.inc` for the new worktree. That answers exit code 128 and `<checkout>'s
  config.worktree holds an include, which can name a program only the new worktree's git would run, so nothing was
  added. Remove the include, then try again.`; with a conditional include there too, the conditional one's error is
  given. A plain include in `.git/config` stops nothing, since the checkout and the new worktree read that same
  file and the lookups list what it brings in, and neither does a plain one of the person's own. A git too old to
  know
  `--no-lazy-fetch` fails every such
  read, the Gate's included. The lookups of
  the grafts file carry the options but not the variables, since with `GIT_GRAFT_FILE` git answers the variable's
  path and not the repository's file; `patch-id` does too, since `IInputCommandRunner` has no overload that takes
  both input and variables. The diffs add `--no-ext-diff` and `--no-textconv`, and the one that reads lines
  `--submodule=short`. A status (`WorktreeGit.StatusAsync`) first lists the settings of the filters the config names,
  in the worktree itself so its `config.worktree` counts (`config -z --name-only --get-regexp ^filter\.`, exit 1 for
  none), a pattern that asks nothing of a name's bytes, and picks each filter's `clean`, `smudge`, `process` and
  `required`
  itself, a filter with an empty name (`filter..clean`) included. Then it runs `status --porcelain
  --ignore-submodules=dirty` with each filter's `clean`, `smudge` and `process` set to nothing and its `required`
  to `false`,
  through `GIT_CONFIG_COUNT` and its keys and values, since a filter's name can hold `=`. The overrides come after
  the settings the script inherited that way: they start at the inherited count, an unset or empty one being 0, and
  the count becomes the total, so the person's own settings still count. So every filter is off for a status, the
  person's own included: a filtered file git has to compare is compared as it is, and can count as changed where its
  filter would have made it look committed. git starts no status in a submodule: the status lists them (`ls-files
  --stage -z`, mode 160000) and, before it runs `git status`, looks at each one's place. Nothing is asked through a
  link, in the place itself or in any folder between the worktree and it, which git reports as a change by itself;
  a place that isn't a folder or holds no `.git` is unpopulated; and in one that holds a `.git`, git is asked whether
  the folder is the top of a repository of its own (`rev-parse --show-cdup`, which must answer blank), since git run
  beside a `.git` that is no repository answers for the repository around it. Each populated one is then asked the
  same way, and so on down; one with changes is a line for its path marked `M`, and a command that fails in one
  fails the whole status with its exit code and error. Neither `submodule.<name>.ignore` nor
  `diff.ignoreSubmodules` hides a submodule's changes from that status. The runner reads and passes text as UTF-8,
  so a filter's name
  that isn't UTF-8 can't be turned off and a submodule's path that isn't can't be looked at: either fails the status,
  and so does a submodule's `.git` that is no repository, each with exit code 128, an error of the helper's own and
  no `git status` run. So does a submodule's path with an empty, `.` or `..` part, which git never adds but a
  job's commands can write into the index, and which leads out of the submodule's own place: `<worktree> has a
  submodule whose path has an empty, "." or ".." part, so its changes can't be read.`, before any place is looked at.
  On Windows, where a backslash parts folders too and a colon names a drive, so does a path with either in it
  (`<worktree> has a submodule whose path has a part with a backslash or a colon, so its changes can't be read.`);
  elsewhere both are plain characters of a name (`WorktreeGit.HoldsBackslashOrColon`). `StatusAsync` hands the
  platform to an internal overload that takes whether it is Windows, which the tests ask as either, so the refusal
  and Windows's shared overrides are tested on any platform. `RemoveUnchangedAsync` does too, and its overload hands
  the platform on to the removal's own status and to the shared overrides of `git worktree remove`.
  `core.worktree`, which a job's commands can write into the config or a `config.worktree`, makes git answer for
  the folder it names, so a clean copy of the committed files there would make any worktree look clean. Right after
  the filters' lookup the status asks for the setting (`config --get-all core.worktree`, exit 1 or an empty answer
  being none) and, only when it's set, where the top is (`rev-parse --show-cdup`): any answer but a blank one
  fails the status with exit code 128 and `<worktree>'s top-level folder is another one (core.worktree), so its
  changes can't be read.`, with no `git status` run, and one that names the folder itself changes nothing. A
  submodule with such a setting is refused as one that is no repository of its own.
  A job's commands can also write what hides a file from `git status`, so a status reports that too. It states its
  untracked-files mode (`--untracked-files=normal`, after `--ignore-submodules=dirty`), so
  `status.showUntrackedFiles` doesn't count, and every command of it that reads the index
  or the worktree (the `status`, each `ls-files`, `check-ignore` and `hash-object`) runs with the shared overrides,
  one set placed after the filter overrides: `core.excludesFile` set to nothing, so neither the ignore file the
  config names nor the default one (`$XDG_CONFIG_HOME/git/ignore`) hides anything; `core.fileMode=true` and
  `core.symlinks=true` (`false` for both on Windows, whose files keep neither), so a changed mode and a link
  replaced by a file count; `core.trustctime=true` and `core.checkStat=default`, so an edit that keeps a file's size
  and last-write time still shows by its change time; `core.untrackedCache=false`, so no cached listing stands in
  for the folders; and `core.ignoreCase=false` (`true` on macOS and Windows, whose names ignore case), so a file
  whose name differs only in case from a tracked or ignored one is its own. A file system that keeps no modes or
  links under another system can then count a file as changed, which keeps a worktree and never loses one. After
  the submodules are
  asked, it lists the index marks (`ls-files -v -z`) and every untracked file an ignore rule names (`ls-files
  --others --ignored --exclude-standard -z`), and asks which rule decides each (`check-ignore -v -n --no-index --
  ./<path>…`, in batches of paths one command takes, exit 1 being no rule). Every path it asks about is untracked,
  so the index isn't asked: with it, a folder that holds a tracked file, or a name that reads as a pattern for a
  tracked one (`a[b].log` beside a tracked `ab.log`), would get no rule. git prints a source it won't print as it
  is in quotes, with an octal escape for each byte, or with `core.quotePath=false` the character itself, one outside
  the basic plane included, and that is decoded; an unquoted answer whose source or pattern holds a colon
  reads more than one way, and then every reading whose source can be an ignore file (a `.gitignore`, or
  `info/exclude`) has to name a committed one, which the true reading always is among. The status's own lines are
  read the same way: each side of a rename is in quotes or not by itself. A file stays hidden only when that rule
  is in a
  committed `.gitignore`: one the index tracks, that git's status doesn't list, and that has no index mark or, with
  one, hashes to the index's blob (`hash-object`, with the filters off, asked only when such a file is there). Any
  other file is a line `?? <path>`, or one for the topmost folder above it that holds no tracked file, as git lists
  an untracked folder: a file `info/exclude`, the person's ignore file or an untracked, edited or staged
  `.gitignore` hides, that `.gitignore` being listed by git itself. git stops at the first folder a rule names, so
  `info/exclude` naming `logs/` is its answer for `logs/a.log` though a committed `*.log` names that file. A file
  whose answer is no committed rule is therefore asked about once more, and so is a folder that stands in for a
  name that isn't UTF-8 (below): `ls-files --others --ignored --exclude-per-directory=.gitignore --directory -z --
  <path>…` lists what the `.gitignore` files alone ignore, with `GIT_LITERAL_PATHSPECS=1` so each path is a name
  and never a pattern. The path is walked from the worktree down, one folder at a time and one listing for each
  level: the `.gitignore` of the folder it has reached has to be committed (none there on disk that the index
  doesn't track, and no tracked one git's status lists or a mark hides an edit of), and then the next folder, or at
  the end the path itself, is asked. The first folder those files ignore ends the walk and the path stays hidden:
  git reads no `.gitignore` inside an ignored folder, so an uncommitted one there or below, as a package in
  `node_modules/` brings its own, isn't counted, while one above that folder still is. git lists a folder a rule
  ignores as one path that ends in a slash and never looks inside it, unless the index names a file somewhere in
  that folder, as one added by force: then it lists what the folder holds and never the folder alone, as it does
  for a folder that isn't ignored and only holds ignored files. So a folder listed together with what it holds is
  asked about once more, by the same listing against an index that holds nothing (`GIT_INDEX_FILE` naming a file
  that isn't there, under a new name for each status, which the listing neither reads nor writes): there a folder
  a rule ignores is listed alone whatever it holds, which ends the walk as above, with no `.gitignore` in it or
  below it looked for, and one still listed with what it holds isn't ignored itself. The listing against the real
  index stays, since only the index gives the rules of a `.gitignore` that is marked skip-worktree and gone from
  disk. A file the listing names stays hidden. A
  repository inside the worktree is listed as one path that ends in a slash and is judged as a folder is: one no
  committed rule ignores is a line `?? <path>/`. So a file only a person's own ignore file or
  `info/exclude` names now counts as uncommitted, and the way to ignore one is a committed `.gitignore`; what such a
  one names, build output included, stays hidden. Every file with an assume-unchanged or skip-worktree mark, which
  git compares with nothing, is a line for its path marked `M`, edited or not, unless git's status lists it
  already. A marked submodule gets no second line for what it holds: the mark's line, or git's own for a staged
  one, is its one line. An ignored
  file whose path isn't UTF-8 can't be asked about, so the nearest folder above it whose own path is UTF-8 is asked
  about in its place, kept apart from the paths git listed: when a committed `.gitignore` ignores that folder, as
  it does build output, the file stays hidden whatever its name, also when the first answer for the folder is
  `info/exclude`'s, since the folder gets the second look above. With no such folder, or one no committed rule
  ignores, even where a committed rule names the file itself, the status fails with exit code 128 (`<worktree> has an
  untracked file whose path isn't UTF-8 (<path>), so its changes can't be read.`, with the file's own path and not the
  folder's, as `WorktreeGit.Shown` gives it). One case of a folder a committed rule does
  ignore still fails that way: such a name in an ignored folder that holds a tracked file, where the only rule that
  ignores the folder is in a `.gitignore` marked skip-worktree and gone from disk, which the listing against no
  index can't read. That keeps a worktree and never loses one. So does a `check-ignore` that answers
  for fewer paths than it was asked (`<worktree>'s ignore rules weren't answered for every file, so its changes
  can't be read.`). A marked `.gitignore` that `hash-object` gave no id for counts as changed. So does one that is
  no plain file on disk: a named pipe, a device, a folder, an empty file or a link, whatever the link leads to. It
  is never opened or hashed, since `hash-object` would wait on a pipe or read an endless device for ever, and only
  one with nothing at all in its place isn't on disk, where the index's rules count. Real git itself waits on a
  named pipe in the place of any `.gitignore` when it reads the ignore rules there (`git status`, `ls-files` and
  `check-ignore` each do), which the time limit below ends. Each of these
  commands carries the options and the variables, and a failure of
  any is the answer. It starts no diff, so no external diff or text conversion runs for a `.gitignore`.
  Before any of this, and before any git command, a status looks at the disk: a folder that is there and holds no
  `.git` of its own, while a folder above it, at any level, holds a repository's `.git`, is refused with exit code
  128, no output and `<worktree> holds no .git of its own, so its changes can't be read.` git run there would
  answer for the checkout around it, where a job's worktree is an ignored folder, so a job's commands that delete
  the worktree's `.git` would make it look clean. A `.git` counts, in the folder and above it, when it's a plain
  file that isn't empty, as a linked worktree's is, a link that leads to one in the end, or a folder, or a link to
  one, that holds a `HEAD`. A dangling link, an empty folder, a folder with other files and no `HEAD`, an empty
  file, a named pipe, a socket, a device and a link to one count as none: git goes past the first three and fails
  by itself for the others (`not a regular file`, `invalid gitfile format`), and none is a repository's. The look
  never opens the entry, which a pipe would never answer: a file that is there and has a length is a plain one. A
  folder with a `HEAD` only looks like a repository, and git goes past one it doesn't take for a repository (no
  `objects` or `refs`, or a `HEAD` that names nothing) to the checkout around it. So when the folder's own `.git`
  is such a folder and a repository's `.git` is above it, git is asked about that folder by name before the first
  listing of the filters (`--git-dir=.git rev-parse --git-dir`, with the options and the variables, where git
  looks for no repository above): any exit code but 0 is the same refusal, with nothing else run, and never git's
  own error. Asking for the top (`rev-parse --show-cdup`) wouldn't do, since `core.worktree` in the checkout's
  config can name the worktree. With no repository above, or a folder that doesn't
  exist, git is asked as before. Only the folder a status is asked for gets this look, never a submodule's place.
  A named pipe in the place of the `HEAD` in a worktree's own `.git` folder, or in a linked worktree's git dir,
  which git itself would read, is ended by the time limit below.
  Every git command of a status runs under a time limit of 2 minutes of its own (`TimedGit`, a timer for each
  command on the `TimeProvider` an internal overload of `StatusAsync` takes with the limit and the cache folder; the
  public overloads, and so the removal's own status, hand in none, the system's clock and `GateFolder.Cache()`,
  each through one more internal overload that takes only the platform and the clock, where the tests read the
  limit's value). A
  command that doesn't answer in time is stopped, and the status fails with exit code 128 and `git didn't answer in
  time in <folder>, so its changes can't be read.`, naming the folder that command ran in, with nothing else of the
  status run. A caller's own cancel is thrown on as `OperationCanceledException` and never answered that way. The
  git commands that aren't a status's have no limit, a follow-up.
  The status no longer trusts the size and times the index holds for a file, which a job's commands can make equal
  to an edited file's (a `git add` through a filter that prints the commit's contents does). After the hidden files
  are judged, every tracked plain file (mode 100644 or 100755) that git's status didn't list and no mark covers is
  compared by contents: `hash-object --no-filters -- <path>…`, in the batches one command takes, and, only for the
  files whose id isn't the index's, `hash-object -- <path>…` after one more listing of the filters, with every
  filter off, since a committed `.gitattributes` can convert a file (a CRLF checkout, `text=auto`). A file is
  unchanged when either id is the index's; any other, and one `hash-object` gave no id for, is its line marked `M`, in
  the index's order, and a path git's status lists gets no second line. `hash-object` writes no object and the index's
  bytes stay as they were. A path that is on disk and is no plain file (a named pipe, a link whatever it leads to, a
  folder) is marked `M` too and is never opened or hashed; an empty file needs no `hash-object` and is unchanged when
  the index holds the empty blob's id, in SHA-1 or SHA-256; one with nothing in its place, or below a folder that is
  gone, is git's own status's to list; and a tracked path that can't be looked at, as in a folder its user may list
  but not search or with a name part too long for the file system, fails the status, edited or not, before anything is
  hashed (`<worktree> has a tracked path that can't be looked at (<path>), so its changes can't be read.`). A path
  git's status lists, or one with an index mark, isn't looked at that way. Filters stay off, so a file whose committed
  contents only a filter program makes (Git LFS, for example) now always counts as changed, where the cached entry
  used to make it look clean. A tracked file whose path isn't UTF-8, and that git's status doesn't list, can't be
  asked about by name and fails the status with `<worktree> has a tracked file whose path isn't UTF-8 (<path>), so its
  changes can't be read.`, as an untracked one does: the Gate refuses a job whose branch holds one with
  `Gate.GitFailed`, where it used to judge it.
  With a conversion a job's commands can write, a changed file can hash to what the index holds, so a worktree, or
  a populated submodule, that sets one outside a committed `.gitattributes` is refused before its `git status`
  runs, right after the look for `core.worktree`: `<folder> sets a git conversion outside a committed
  .gitattributes (<setting>), so its changes can't be read.` The setting is `info/attributes`,
  `core.attributesFile`, `core.autocrlf` or `core.eol`, spelled like that, the first in that order when several are
  set. The place of `info/attributes` is asked of git twice, as the grafts file's is (`rev-parse --git-path
  info/attributes`, with `--path-format=absolute` and without), so it is the common git dir's for a linked worktree
  and a submodule's own for a submodule. An answer that is blank for either, an empty text, a line break alone or
  spaces, fails the status before its `git status` runs: `git rev-parse printed no path for <folder>'s
  info/attributes, so its changes can't be read.` The file counts when anything is in its place but an empty plain
  file, and it is never read: a link counts whatever it leads to, and any other entry is opened for reading and
  writing, as `GitBranchChanges.HoldsGrafts` does, and judged by the open handle's type and length, so a named pipe is
  never waited on. One that can't be opened that way, such as an empty file its user may not write, can't be looked at
  and counts too. The three settings are listed with their scopes (`config -z --show-scope --name-only --get-regexp
  ^core\.(attributesfile|autocrlf|eol)$`, exit 1 for none) and count in the scopes `local` and `worktree`, the files
  those include among them, whatever their value; the person's own, which a job's commands can't write, refuse
  nothing. A lookup that fails is the answer, with git's own exit code and error.
  Files git lists nowhere get a look at the disk. A submodule's folder that holds no `.git` is unpopulated only when
  it holds no file and no link at any depth, hidden ones included, with no link entered: otherwise, and when it can't
  be listed, it is refused with `<folder> is no repository of its own, so its changes can't be read.` before the `git
  status` of the folder whose index names it. An entry named `.git` below the worktree's top level, which git lists
  nothing in or about whether or not it is a repository's, is judged with the ignored files: a real folder that holds
  a file as a folder, and any other entry, a plain file even when it's empty, a link whatever it leads to or a named
  pipe, as a file, never opened or followed. One no committed `.gitignore` ignores counts as uncommitted work: a line
  for the topmost folder that holds no tracked file, once, or `?? <path>/` for such a folder and `?? <path>` for any
  other entry when the folder it is in holds a tracked file. The name is compared as the status sets
  `core.ignoreCase`: ignoring case on macOS and Windows, where `.GIT` counts too, and exactly elsewhere, where git
  lists a `.GIT` itself. A name that only starts with `.git`, such as `.github`, is no such entry, and the look enters
  folders whose names start with a dot. A folder whose name isn't UTF-8 can't be looked into for one, so it fails the
  status whatever it holds, even when it's empty: `<worktree> has a folder whose path isn't UTF-8 (<path>), so its
  changes can't be read.`, naming the topmost such folder with no slash at its end, and the submodule as `<worktree>`
  in a populated submodule. Two such folders are no refusal: one git's status lists, itself, a folder above it or
  anything in it, and one below a folder with a UTF-8 path that a committed `.gitignore` ignores. A committed rule
  that names only the folder itself doesn't count, and a tracked file in the folder is refused as a tracked file. The
  look enters no link and no submodule's place, opens no entry, and passes over a folder it can't list, which git's
  own warning speaks for: when `git status` or the listing of ignored files exits 0 but warns `warning: could not open
  directory`, on any line of its error, the status fails with exit code 128, no output and that command's error text,
  even for a folder a committed rule ignores. Both commands run with `LC_ALL=C`, so the person's language doesn't
  change the text, and any other warning fails nothing.
  The index that must not exist (above) is named directly in the person's cache folder (`GateFolder.Cache()`), as
  `workshop-no-index-<id>`, and nothing is made there: a name in `$TMPDIR`, which a job's commands can write, could
  be made a real index. A blank cache folder fails the status before any git command with `The person's cache
  folder is missing (no home folder), so <worktree>'s changes can't be read.` Each of these refusals is exit code
  128, no output and one line, with each path through `WorktreeGit.Shown`.
  A status lists the filters twice, and once more before each `hash-object` that would run one, each time in the
  folder that status runs in, a submodule's own included: first of all, as above; once more right before its own
  `git status`, after the index was listed and every submodule's place looked at, with no git command between the
  two; and again right before the `hash-object` of a marked `.gitignore` and right before the one that hashes
  differing files as git would store them. `git status` and those `hash-object` runs are the commands of a status
  that would run a clean filter; the one with `--no-filters` runs none. The overrides of `git status` and of the
  commands after it come from the second listing, and each such `hash-object`'s from the listing right before it,
  so a filter a process still running named since the listing before is off for
  each; a listing that fails is the answer.
  `clean.cs`'s `git worktree remove` gets the filter overrides too, listed in the worktree it
  removes and placed after the inherited settings the same way, and removes nothing when that lookup fails or names
  a filter that isn't UTF-8; the baseline's forced remove starts no status and needs none. `RemoveUnchangedAsync`
  first asks the worktree's status once more: one that fails is the
  answer, and one that reports anything answers exit code 128 and `its worktree has uncommitted changes`, removing
  nothing, so work hidden since `clean.cs`'s own status still keeps the worktree. Only after that second status,
  and right before `git worktree remove`, does it list the filters in the worktree and the hooks in the checkout
  and in the worktree, and the removal's overrides come from those listings: a filter or a hook written while the
  status ran is turned off, and a listing that fails then removes nothing. It lists none of them before that
  status. The `git worktree remove` itself
  then carries the shared overrides and `status.showUntrackedFiles=normal`, which git hands to its own check for
  changes, so a setting written after that second status hides nothing from it. The moment between that second
  status and the removal is accepted (`factory/docs/workshop.md` says so): what git's own check can't see in it, a
  file `info/exclude` or an uncommitted `.gitignore` names, one given an index mark or an edit the index's cached
  entry covers, is deleted with the worktree, and `clean.cs` doesn't change how it removes one.
  A filter or a hook written after the last listing and before the command
  it guards still isn't turned off: right before `git status`, right before `hash-object` or right before `git
  worktree remove`. Listing them again narrows those moments and doesn't close them, and no listing can. In the
  same way, a `.git` deleted, or a marked `.gitignore` replaced, after the look at the disk and before the command
  that follows it isn't seen. Neither does it stop a submodule written between a lookup and the status that
  follows it, by a process a job's commands left running.
- The scripts in `factory/bin/` are C# file-based apps, which turn reflection-based JSON off: list every type the
  Workshop serializes in `factory/src/Workshop/WorkshopJson.cs`. `factory/` never references `src/`.
- The safe git command of the `workshop` and `branch-review` skills fetches only from
  `https://github.com/<repository>.git`, the trusted repository, and takes the programs that reach a remote or sign only
  from the person's own git config. It and the format command first make the status command's two looks, and stop with
  `NO WORKTREE` when git would answer for another folder. Before any command but a `log`, the safe git command also
  refuses a link in the git dir that git would write through, with `LINK IN GIT DIR`.
- `shoot.cs` runs the job's preview host (`browser.preview.project`; with no `browser.preview` it prints `NONE`) on its
  UI port (`browser` in `factory/config.json`: each
  job gets `portBase + portStride * issue`, plus 0 for the builder, 1 for UX and 2 for UI) and shoots each changed page,
  each page that uses a changed component, and the pages of a feature whose other files changed (the home page when none
  does), in Light and Dark and each configured Palette, wide (1280 px) and narrow (390 px), to
  `factory/jobs/<issue>/shots/`. Pages are the Razor files under `pagesFolder`, and slices the folders under
  `featuresFolder`. For each page in `alertRoutes` it also clicks through to the failed-change and reload-failure
  alerts and shoots each wide and narrow, clicking the button `alerts.changeFailed` or `alerts.reloadFailed` names (a
  regular expression of its accessible name). An alert with no button isn't shot, and `WorkshopConfig` refuses
  `alertRoutes` with none. Before each alert shot it scrolls the page and every sideways region back to the
  start, since a click leaves a narrow table scrolled to its button. Each entry in `openStates` (`route`, `state`,
  `control`, `width`) is a state only a click opens, such as a menu. For a changed page it finds the visible button or
  `<summary>` `control` names (a regular expression of its accessible name), holds on to it, and `StateOpener` clicks it
  until it says it's open (`aria-expanded`, or `<details open>`); then the page is shot unscrolled once per Theme and
  Palette at `width`, as `<page>_<state>-<theme>-<palette>.png`. A page without that control fails the shoot with
  `Shoot.NoControl`, naming the page and the control, and a control that never says it's open, or says nothing about it,
  with `Shoot.Failed`. `WorkshopConfig` refuses an entry without a control, a route starting with `/`, a hyphenated
  lowercase `state` or a width from 320 to 3840. It answers the requests a page makes only in
  Development (`DevelopmentRequests`, such as Blazor's hot-reload settings) with an empty 404, since the browser never
  finishes them and a page would never reach network idle. With `shots/`, or a folder between the repository root and
  it, a link, it deletes nothing, starts no app and exits 1 with `JobFile.Unwritable`.
  Playwright installs its own Chromium on first
  use; where it can't download one, set `WORKSHOP_CHROMIUM` to a Chromium on the machine. Playwright for .NET needs
  reflection-based JSON, so `shoot.cs` turns it back on; the Workshop library stays source-generated.
- `cost.cs` prices the transcripts of the agent runs `/workshop` named `#<issue> <role>`, found under Claude Code's
  `projects/<repo path with every non-alphanumeric as ->/*/subagents/` (in `CLAUDE_CONFIG_DIR`, or `~/.claude`), with
  `factory/prices.json` (`PriceList.ForRepository`, which a merge uses too). The Workshop owns that file, so a reapply
  brings its prices, and a `prices` section left in a `factory/config.json` is ignored. A model with no price counts as
  $0 and is listed as `UNPRICED`; add it there, in the Workshop's own repository.
  An `agent-<id>.meta.json` or `agent-<id>.jsonl` that is a link whose target is gone (its session was deleted) is
  skipped. A named pipe, or a link to one, in a record's place is skipped and marked the same way, and never waited on.
  Unless another session's folder has a complete, readable copy of that agent's record, nothing says whose run it was,
  so every job priced from that projects folder gets `mayBeTooLow` in its `cost.json`, and `cost.cs <issue>` prints an
  `INCOMPLETE` line before its `TOTAL` or `NONE`. Any other meta file, or transcript of the priced job, that is there
  but can't be opened still fails the cost, also when it's a link that can't be followed (a loop, or a target in a
  folder that can't be searched). Two kinds of file can't be told from a pipe, so they are skipped and marked too: an
  empty file its user may not write, and a file its user may not write behind a link whose target's name isn't UTF-8.
  With the job's folder, or one between the repository root and it, a link, `cost.json` isn't written, and the cost
  fails with `JobFile.Unwritable`, naming the folder.
  `cost.cs --run <session id>` prices a session's own transcript (`projects/<repo>/<session>.jsonl`), the orchestrator
  of a `/workshop run`, and only prints it: it never reads the session's `subagents/` and leaves out any reply marked
  `isSidechain`, so no agent run is counted twice.
- `retro.cs [--since <issue> | --since <yyyy-mm-dd>]` counts what happened to the jobs (every one, or those from an
  issue on, or started on a day or later) from their folders and prints Markdown for `/workshop retro`: how they ended,
  Rounds and send-backs (to the builder, and under `### Sent back for tests` the ones `JobEvent.Tests` marks),
  escalations, the `risks` each escalating approval listed and why a person dropped one, cost by role and Kind, with a
  line right after the total that says it's incomplete when a cost in it has models with no price (`unpriced` in its
  `cost.json`), which it names, or has `mayBeTooLow`, with or without such a model, every Round's
  findings (`JobFolder.ReadAnswers` reads `rounds/` too), per job how many findings repeat an earlier Round's rule
  (`### Repeated rules`, from each finding's `repeats`) and follow-ups. Under `## Follow-ups by file` it lists, for each
  file git tracks, the number of jobs, manual ones included, whose last approval approves and has a follow-up that names
  it, by its full path or by a file name only one file has. A job counts once per file. The files are listed through
  `WorktreeGit`, and a listing that fails is said there instead of a count. It only reads; an answer it can't read is
  listed under "Not counted".
- `summary.cs <results folder>` writes `summary.md` there from `checks.sh`'s `steps.tsv` (outcome, milliseconds and
  name per step), the test projects' `*.trx` reports and `coverage/SummaryGithub.md`. It lists at most 30 failed tests,
  with 5 stack-trace lines each, and lists apart the flaky ones `flaky.tsv` names, counting them as passed.
  `checks.sh` runs its own copy from its `EXIT` trap, also under `--in`, and only warns if it fails.
- `checks.sh`'s last step, "Line width", runs `gate.cs --long-lines <tree>` (`Gate.LongLinesAsync`, the Gate's own
  line rule) from its own repository, so under `--in` the width is the running copy's `gate.maxLineWidth`, never the
  tree's; with no `factory/config.json`, or none setting it, it's the Gate's default. Lines in the
  files `factory/workshop.json`'s `owned` lists aren't judged, since applying or updating the Workshop adds them. It
  judges the committed lines from `origin/main`, untracked files or not, and is skipped under `--docs`, where
  `origin/main` doesn't resolve, as in CI's shallow checkout, and where the branch shares no commit with it, as in that
  checkout after a build step fetched `origin`.
  `summary.cs --failed <trx>` prints a TRX report's failed tests, one `Class.Method` a line, which `checks.sh` reruns
  once when a test project fails (`FailedTests`); a test that passes then goes into `flaky.tsv` and doesn't fail the
  checks.
- `checks.sh` gives every `dotnet test` of one run, the reruns too, one new folder as its `TMPDIR`:
  `workshop-run.<random>`, directly in `${TMPDIR:-/tmp}`, made before the first test run. So the coverage files and
  scratch folders tests leave behind don't pile up in the temporary folder, which the Gate's look above a worktree
  lists. Its `EXIT` trap removes the folder with all it holds however the run ends (passed, failed, interrupted or
  stopped at the slow tier's limit), after it stops the process group of the test run still going, fast or slow.
  Each dotnet build leaves an empty folder in its temporary folder, so a run's builds share one folder of the run's own,
  which goes with all it holds after the last build, or as the run ends if that comes first. It's another
  `workshop-run.<random>` directly in `${TMPDIR:-/tmp}`, made right before the first build, and no other command gets it
  as its `TMPDIR`. The `EXIT` trap stops a build that's still going before it removes the folder, since a build that
  outlives the run would make it again.
  Each run but `--list` also sweeps `${TMPDIR:-/tmp}` once, before its first step, `--docs` and a tree with no `.slnx`
  included. The sweep removes only an item that meets every condition: it's directly in that folder, the current user
  owns it, its own last-modified time is over 2 hours ago (a folder's own, not its contents'), it isn't a link, and it's
  a file named `CodeCoverage.*` or a folder named `workshop-tests-<32 lowercase hex digits>` or `workshop-run.*`. It
  follows `${TMPDIR:-/tmp}` itself when that's a link. From the person's cache folder (`.cache` in `HOME`), where the
  run's own results folder goes, it removes only such old `workshop-run.*` folders, and nothing, without a word, when it
  can't write there. A relative `TMPDIR` counts from the tree, and an exported `noglob` or `GLOBIGNORE` doesn't count.
  A folder or leftover that can't be removed, or a sweep that fails, gives one warning line on stderr and never changes
  the checks' result.
- `checks.sh` reads the files it lints with `git ls-files -z` and hands each to its linter as `./<path>`, so a name that
  starts with `-`, holds a space or a line break, or that git would quote arrives whole. Two linters get another form.
  actionlint gets `--` and then the bare paths, since the settings by path in its own config don't match `./<path>`.
  markdownlint-cli2 reads `./<path>` as a pattern and a backslash in it as a slash, and so could pass over the file or
  lint another. So it gets the literal form `:./<path>` for a path that holds a backslash or a glob character (one of
  `* ? [ ] { } ( ) | ! "`), in a folder's name too, or that isn't UTF-8, and `./<path>` for every other one
  (`name_for_markdownlint`). For a name in the literal form a bare folder name in the linter's `ignores` and its
  `gitignore` setting don't count, while a pattern such as `docs/**` does. From the Markdown list alone, a file that's
  gone from disk and a link that leads to nothing or to a folder are left out first (`keep_files_on_disk`), and with
  none left the step is skipped. Two kinds of Markdown name fail the Markdown step. One is a path that holds a line
  break (LF, a carriage return, U+2028 or U+2029), which the linter passes over without a word in either form: the step
  fails before the linter starts, naming each such file once with the line break escaped (bash's `printf '%q'`). The
  other is a name that isn't UTF-8. The linter reads each sequence in it that isn't UTF-8 as one U+FFFD, in a folder's
  name too, so it can't open the file, and its error names it that way, unless its settings ignore the file. When
  anything is at the path it reads, listed by git or not, a link to a device too, it would lint that one instead without
  a word. So `checks.sh` fails the step itself before the linter starts, naming each such file once, also one the
  settings ignore (`refuse_misread_names`). The caller's locale changes none of this. Each kind's files are listed
  right before its lint, and a `git ls-files` that fails fails the run there, with git's own error, a failed step
  `Listing the <kind> files` and no later lint, whether or not the repository has that kind's linter. Every git command
  it runs in the tree goes through `tree_git`, which turns off `core.fsmonitor` and, with `GIT_NO_LAZY_FETCH=1`, the
  fetch of a missing object, so none runs a program the tree's git config names. For a promisor remote's program that
  takes a git that knows `GIT_NO_LAZY_FETCH`: an older one ignores the variable. Both are set for that one command and
  never exported. A caller's exported `noclobber` doesn't count (`set +o noclobber`), so each list replaces the last.
- `AwkwardFileNames` (`Workshop.Tests.Unit`) is the one list of file names a program can misread: an option, a pathspec,
  a pattern, a quoted name, one with a space at its start, one with a line break and one that isn't UTF-8. A test of new
  code that hands file names on takes its rows from it, so add a name there and not in one test. `TempDirectory`, which
  the tests make their folders with, fails at once and names the file when a build file the Gate looks for stands in the
  system's temporary folder or above it, following links to the physical folder: every build under there would read it,
  and the Gate's tests would fail with `Gate.BuildFileAbove`.
- `checks.sh` starts every `dotnet test`, fast or slow and the reruns too, with `setsid`, in a session of its own that
  has no terminal, as on CI. What the run prints still reaches the caller, but a program in it that opens `/dev/tty`,
  such as a password prompt, gets an error and never waits. It starts each `dotnet build` that way too where there is a
  `setsid`, so an interrupted run stops all that the build or the test run started. Only a run with tests to start needs
  `setsid` (util-linux or busybox) and without it fails before the build with `checks.sh: missing tool: setsid`. macOS
  doesn't come with it, and there an interrupted run stops only a build's own process. `checks.sh` turns job control off
  for itself (`set +m`), since with a caller's `bash -m` or exported `SHELLOPTS` `setsid` would fork and exit 0, and a
  failed build or test run would count as passed.
- `checks.sh` writes three files to `TestResults/` when it passes, for the Stop hook (`.claude/hooks/on-stop.py`):
  `checks-passed`, `checks-ignored` (the git-ignored files the run wrote) and `checks-files`, an entry for every regular
  file and link in the tree: its own modification time in seconds with at least nine digits after the dot, its size in
  bytes and its path, with a space between them and a NUL at the end. A `--docs` pass also keeps the earlier list's
  entries whose paths aren't documents, and a run that fails or is killed leaves the last pass's list as it was. A
  command a job left running can plant links there, or put a link or another folder in the place of `TestResults/`
  itself. So each file is made under a new name, only where nothing stands at it, and renamed into place: a name that's
  taken fails the run, which records no pass. The steps, the reports, the reruns' logs and
  the summary are written in a folder of the run's own first, another `workshop-run.<random>` that no test run gets as
  its `TMPDIR`. The run's own results folder is made in the person's cache folder, where sandboxed commands can't write,
  and in the temporary folder only when that can't be written. The results are brought over before a pass is recorded
  and from the `EXIT` trap, which removes the folder, and each top-level one replaces what stands at its name whole, a
  folder included. The script never goes by name alone into a folder in `TestResults/`: it copies the results into a new
  one there, checks which folder it entered and holds it open, and renames each from there. Each folder of that copy, a
  nested one too, is checked once it's entered, and each file in it, and `.started`, is made only where nothing stands
  at its name, so nothing planted there is opened or written through. A name that's taken ends the copy, and so does a
  folder its user can't read. A link is copied as a link, a named pipe is made anew, and a socket or a device is left
  out with a warning. Ubuntu's `dd` and `mkfifo` (uutils) refuse a name that isn't UTF-8, so GNU `tar` copies a file or
  a pipe whose name holds anything but printable ASCII, under the same rules. The `--docs` run and
  the run of a tree with no `.slnx` bring their results over before they record a pass too. A run whose `TestResults/`
  isn't the folder it made any more writes and deletes nothing there, says so, and fails unless its pass was already
  recorded. The Stop hook judges a change by files, never by a folder's time. A file changed when it was modified after
  the passing run's start, when the list that run wrote, `TestResults/checks-files`, names it and it's gone or its
  modification time or size isn't the one listed, or when the list doesn't name it and it was made, moved or renamed
  after that start. With no pass, the session's start takes the run's place. A sandbox's placeholder, which is an empty
  file no one may write or a link to `/dev/null`, is never on the list and is no change. With no list, one over 16 MiB
  or one that isn't a plain file in a real `TestResults/` folder, a deleted file isn't seen; the pre-push hook and CI
  still run the checks. With a list, a file it doesn't name is new whatever its times, which shows a file in a folder
  that was moved in whole. With no list, a file made before that start in a folder moved in after it isn't seen either.
  The folders the hook skips, what's a placeholder and what's a document are each written in both files, so change them
  together.
- `.claude/hooks/team-message.py` lets `SendMessage` reach only a job's teammate (`job-<n>`) and the team's lead
  (`team-lead`), and only the lead may reach a `job-<n>`. The lead is recognised by its own record: for a message to a
  `job-<n>` whose input names no agent, the nearest Claude above the hook must match a record by its process id, its
  start time from `/proc` and the machine's current boot id from `/proc/sys/kernel/random/boot_id`. The flags
  `--agent-name` and `--parent-session-id` stay as a second refusal, so a release that renames them doesn't make a
  teammate the lead. The lead of a `/workshop run --team` records itself at the start of each run by running the hook
  with `--record` outside the sandbox, which writes a file named by the process id in
  `~/.cache/workshop-team-leads/<repository>/` and removes the records of processes that are gone. A record is one line,
  `<process id> <start time> <boot id>`, so one from before a restart doesn't count, and the next recording removes it.
  A boot id that can't be read refuses the message and the recording. The records guard against mistakes and aren't a
  hard boundary, since a Claude allowed to run a command outside the sandbox could record itself.
- `dashboard.cs` writes `factory/jobs/dashboard.html` from every job's folder. It's one page (a card opens its panel
  through `#job-<issue>`), titled with the repository's name (`RepositoryName`: the `origin` remote's last part, or the
  checkout's folder). It has no scripts but one, and that only while a job waits on its person with a question: above
  the board, a `Needs you` panel lists each unfinished job's `question.json` (`DashboardJobs`, through
  `JobFolder.ReadQuestion`), oldest question first and the lower issue first on a tie, with the job's number and title,
  the question, and each option's label, its `say` as plain text and a `Copy` button whose `data-copy` is that `say`,
  the suggested one marked `Suggested` with its `why`. A label or a reason that's missing gets no element, a question
  that isn't valid gives its job none, and every value is HTML-encoded. The script is inline, fetches nothing, holds
  no value from a job, and writes a clicked button's `data-copy` to the clipboard where the browser has one. The panel
  only shows and copies: the served dashboard answers any method but `GET` and `HEAD` with 405 and `Allow: GET, HEAD`,
  whatever the address, and a `HEAD` with the headers and no body. An answer to a request with a body says
  `Connection: close`, since `HttpListener` closes that connection whether or not the body was read, and a client that
  isn't told can lose its next request.
  `dashboard.cs -- --serve [port]` serves it on `http://127.0.0.1:<port>/`, by
  default `dashboard.port` in `factory/config.json` (5090 without one), read afresh on each request and reloading every
  5 seconds; `--open` also opens it in the default browser, and `/workshop run` starts it that way. Every response names
  the repository in `X-Workshop-Repository`. With `--open`, a port this repository's dashboard already serves isn't an
  error, and its page is opened only if no tab has loaded it in the last 90 seconds; a port another repository's board
  or any other program holds fails, naming the holder, so give each repository that runs the Workshop its own port.
  A merged job's cost shows from the `cost.json` its merge wrote; run `cost.cs` for any other job's. A cost
  whose `unpriced` names a model, or whose `mayBeTooLow` is true, is marked `incomplete` on the card and in the panel,
  which lists those models and says when a link to an agent record leads to nothing. So is every total it's part of: the
  total cost, the average when the job merged, and each role that ran in the job, since both are known only per job.
  An escalated job's card counts the `risks` in its `approval.json`, and its panel lists them. Each Stage shows its own
  chips, and a card only its current Stage's (`DashboardJobs`), so moving on clears the last Stage's: an escalated job,
  or one waiting on its issue's author, shows the Stage its last move left, and a rejected or delivered one none; a cost
  that can't be read shows at every Stage. A job `StallCheck` marks stalled, the same check as `job.cs list` with
  `stall` from `factory/config.json`, read afresh on each load, gets an amber `stalled?` chip after the shown Stage's
  chips; it's asked about the job itself, so an escalated job never gets it, and a `job.json` or worktree it can't read
  costs only the chip.
  Intake, Spec, Build and Gate show `StageIndicators`, read from the job's files: intake's
  kind and risk, with `protected: <n> files` (amber) when `intake.json` lists protected files; `research: <n>
  questions` when `research-questions.json` holds any and was written since the latest move to Spec, then the spec's
  criteria as the Gate counts them (`FailsIfTable.CountCriteria`) or `blocked`; the Round, then `tests` and `code`,
  then `proven: <p>/<c>` and `built`; and the gate's verdict, its first failure or a held push. A file missing or
  unreadable shows the Stage's waiting chip. `tests` and `code` come from `LiveBuildProbe` (an `IBuildProbe`), which
  reads the commits of the job's worktree since the local `origin/main` itself (`rev-list`, then a `diff-tree` per
  commit), at most once a minute per job and head. The dashboard runs outside the sandbox and a job's agents can write
  the worktree's git config, so the probe runs no program that config names: it never asks `git status`, and every
  read, its `rev-parse HEAD` included, goes through `WorktreeGit`, with textconv off on the `diff-tree`. So
  `core.fsmonitor` is off, and `--no-lazy-fetch` (with `GIT_NO_LAZY_FETCH`) stops a promisor remote's fetch, or fails
  the read in a git too old to know it. They ignore replace refs, the commit-graph, the shallow file and the grafts
  file, as `GitBranchChanges` does. `tests` shows once a commit
  changes only test folders, which a refactor or test-fix never shows, and `code` once a later commit changes code (any
  commit, for a kind that skips test-first); a worktree git can't read shows neither. `proven`
  (`FailsIfTable.CountProven`, amber until every criterion is proven) and `built` (once `FailsIfTable.Judge` passes the
  table) read only a `build.md` written since the latest move to Build. Review shows a `review-<reviewer>` chip for each
  reviewer `route.json` names, in its order, `<reviewer>: reviewing` (amber) until it answers since the latest move to
  Review, then its verdict, `pass` green and any other red, and after them any other reviewer that answered; an answer
  that can't be read shows no chip, only an answer with no verdict.
  A job at Approve, escalated from it, or merged after reaching it shows the stage's steps as chips
  (`ApproveIndicators`), with the approver's answer when it isn't `approve`: sync (whether the head of the job's
  worktree, or else of its one branch, holds the local `origin/main`, which the dashboard never fetches, reading
  through `WorktreeGit`, so a commit the repository lacks leaves it unknown),
  approval (`approval.json`'s `approve`, written after the job's latest move to Approve, or a
  person's go-ahead as `manual approved`, which wins) and GitHub's checks on that head (`CheckRuns.Judge`, as `job.cs
  merge` judges them). `LiveApproveProbe` asks git and GitHub, at most once a minute per job and head for the checks;
  what it can't tell shows no chip, and a merged job's steps are all green without asking. It asks GitHub only about
  the trusted repository, through `CleanCli.Gh` as `job.cs` does, and with none the board still shows, with the checks
  unknown. The Done column shows ten
  jobs, latest finished first (each one's last move, the higher issue on a tie); the served page pages through the rest
  with `?done=<page>` (`DashboardCli.DonePage`, a page out of range showing the nearest), and the written one says how
  many more there are. Only the cards shown get a panel, and the totals and the cost by role count every job.
  `DashboardJobs` reads what the board shows through `JobFolder`, and `DashboardTabs` holds the 90-second and
  whose-board rules, so only `DashboardCli`'s tests need a port.
- `ci.cs --env <file> --output <file> --setup <file>` is what `ci.yml` runs before `Run checks` (`CiCli`): it reads
  the `ci` section of `factory/config.json` (`CiPlan`), appends its `env` to the `--env` file (`$GITHUB_ENV`), writes
  its `setup` commands to the `--setup` script, and appends `setup`, `images` (each `{tag}` read from its file) and
  `pull_timeout` to the `--output` file (`$GITHUB_OUTPUT`). A config it can't read, or a tag it can't find, fails it.
- `doctor.cs [--fix] [--repo <path>]` checks what a repository needs beyond its files: config and `humanPaths`, a
  `repository` naming the GitHub repository `origin` names, ignoring case (any well-formed name on CI or with an origin
  off GitHub), a `Checks` job, the repository tests' lock file, the seeded Markdown files still holding their `<!--
  Seeded by` comment, the clone's `core.hooksPath` and test baseline (skipped when `CI` is `true`), and, when `origin`
  is on GitHub, the labels in `factory/labels.tsv`, squash merging and auto-merge, the default branch's rules (pull
  requests only, a linear history, and `Checks` and `Milestone` required on an up-to-date branch, never before a
  workflow runs each job), CodeQL's default setup and the secrets (`TEST_ENV` only when the `ci` section's `testEnv`
  says the tests need it). `--fix` only adds: labels, the merge settings, a `Workshop` ruleset when the branch has no
  such rules and none has that name, CodeQL's default setup off, and an unset hook path; the one value it changes is a
  `repository` that names another repository than `origin`, such as the Template an app was made from, which it rewrites
  to `origin`'s owner/name, leaving the rest of the file as written, before checking that name is trusted. It exits 1
  while anything is `MISSING`; a call gh can't make is `UNKNOWN`. A `main-tests.json` that isn't a plain file, such as a
  named pipe, counts as no test baseline and is never waited on.
  `Doctor` (`factory/src/Workshop/Setup/`) makes the
  checks and `DoctorCli` prints; its tests script git and gh. `apply.sh` runs it from its own clone at the end
  (`--setup-github` adds `--fix`).
- `route.cs <issue>` reads intake's `kind`, `risk` and `surfaces` and writes `route.json`: the spec-writer's model
  (`specWriter`, from `routing.spec` in `factory/config.json`, the first override matching the kind and risk or else the
  default), the spec reviewer's (`specReviewer`, from `routing.specReview`: its `model`, or its `alternate` when `model`
  is the spec-writer's; `sonnet` and `opus` when it's left out), the builder's (`builder`, from `routing.builder` by
  risk, left out with no `routing.builder`) and the reviewers with theirs. Once `gate.json` exists, a protected path the
  branch changed or a `humanPaths` file it touched adds the security reviewer, whatever `noPersonReview` says, and a
  `uiPaths` file adds the UX and UI
  reviewers, so `/workshop` runs it again at Review. `Router` makes every choice; `RouteCli`
  refuses an intake without all three with `Route.BadIntake`. With the job's folder, or one between the repository root
  and it, a link, it writes nothing, prints no route and exits 1 with `JobFile.Unwritable`.
- The engine (`factory/src`, `factory/tests/Workshop.Tests.Unit`, `factory/bin`) is meant to be the same bytes in every
  repository that runs the Workshop: what differs between them goes in `factory/config.json`, and its files carry the
  header with `Solution Name : Workshop`. Don't name this app's paths or pages in it. A test that reads this
  repository's own files (`RepositoryRoot`: its config, agents, skills or hooks) goes in `Workshop.Tests.Repository`,
  which each repository keeps for itself. The Workshop's own checkout builds those tests too, with its own project and
  `RepositoryRoot`, so `dotnet test` there runs them; one that reads a file only a repository's `factory/config.json`
  comes with skips when the checkout has none.
