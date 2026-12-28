# Workshop process review

2026-12-27. Improvements are grouped by the step where each change goes. "Issue" is where it's filed; a dash means it's
only recorded here, to work from as we go.

Parts: [improvements by step](#improvements-by-step), [evidence](#evidence),
[tracking](#ongoing-track-the-workshops-work) and the [Fable/Opus replay trial](#replay-trial-fable-and-opus-builders).

## Improvements by step

Within a step, the most useful comes first. The order is a judgement, not a measurement.

### 1. Intake and triage

| Change | Why | Issue |
| --- | --- | --- |
| Settle a needed protected file before the build | A criterion left unproven for lack of a file surfaces only at review (#551). Also touches Spec | #573 (this repository) |

### 2. Spec

| Change | Why | Issue |
| --- | --- | --- |
| For each rule, name every other command, caller and file it applies to, and say why any is left out. The spec reviewer checks the list against the code | Missed places (#507, #510, #514, #528, #549) | - |
| For each name, value or file the change reads, say which apply: missing, blank, unreadable, link, pipe, non-UTF-8 name | Missed odd cases (#436, #449, #454, #455, #551) | - |

### 3. Build, and what the builder is handed

| Change | Why | Issue |
| --- | --- | --- |
| Before writing code, check that every criterion can be built and which tests will fail; report all problems at once | Specs that couldn't be built as written (#415, #466, #491, #550, #551) | - |
| Show the builder what changed in the spec, keeping each earlier spec | It isn't told today, and the old spec is overwritten | #609 |
| On a send-back, write the builder's full blocked case for the spec-writer | It gets one line today | #610 |
| Hand the builder findings, `mustFix` and feedback word for word, in one file | Findings are sometimes paraphrased | #611 |

### 4. Gate

| Change | Why | Issue |
| --- | --- | --- |
| Save a screenshot failure's message to a file | It reaches the builder only through the prompt | - |

### 5. Review

| Change | Why | Issue |
| --- | --- | --- |
| File findings per visit instead of deleting them when a job goes back to the spec | The only copy left is in a prompt | - (#611 keeps the findings in `handback.md`, not the files) |

### 6. Approve

No change identified. The whole `mustFix` list already reaches the builder, and #611 keeps it in a file.

### 7. Pull request and merge

| Change | Why | Issue |
| --- | --- | --- |
| Save failed pull request check logs to the job folder | Only check names are returned | - |
| Record a merge conflict's files and incoming commits, with any open findings | The merge is aborted and they're lost | - |

### Across all steps

| Change | Why | Issue |
| --- | --- | --- |
| Track quality, speed and cost by stage and model ([below](#ongoing-track-the-workshops-work)) | Nothing breaks results down by model or stage today | #615 (telemetry only) |
| Choose models from like-for-like results ([trial](#replay-trial-fable-and-opus-builders)) | Routing by risk never gives two models the same kind of job | - |

**Order:** #611 comes after #609, which changes the same step. #598 splits `factory/CLAUDE.md`, so it waits on #609
and #611. #609, #610 and #611 are queued in v0.3.15.

## Evidence

### What a send-back hands over

From a read-only audit of the skill, the agents and a sample of past jobs. Not checked: whether builders really had to
rediscover things.

| Path back | Today |
| --- | --- |
| Checks or tests failed, to the builder | Solid: the builder reads `gate.json`, `gate.md` and `gate.log` |
| Approver's changes, to the builder | Good: the whole `mustFix` list is sent |
| Review findings, to the builder | Required, but the orchestrator words them, sometimes as a paraphrase |
| Send-back to the spec, then to the builder | Weakest: the builder isn't told what changed in the spec |
| Person's feedback, merge conflict, failed PR checks | Left to the orchestrator; conflicting files and CI logs aren't saved |

### Returns to the spec

From every `job.json` so far: 59 returns to Spec, in 32 of 134 jobs. 13 came from Review, 24 from Build and 22 from
Approve. The reasons are a reading of each move's note, not exact counts.

| Why it went back | Examples (job) |
| --- | --- |
| A failure or odd-input case was missing | 436, 449, 454, 455, 472, 477, 551 |
| The same rule also applied somewhere the spec didn't name | 507, 510, 514, 528, 549 |
| The spec couldn't be built as written, or broke an existing test it didn't list | 415, 466, 491, 550, 551 |
| A stated rule had no test | 409, 445, 507, 539 |
| The person changed the job | 504, 542 |

The spec-writer and spec reviewer already get the test lessons and `factory/docs/testing.md`, so more of the same list
is unlikely to be enough.

## Ongoing: track the Workshop's work

A standing process that finds where the Workshop loses quality or time, and changes models or steps to fix it.

**What to track**, per job and per stage, with the model that ran it:

- Quality: critical and warning findings, repeated rules, checks failed on the first try, send-backs, escalations,
  follow-ups, and bugs reported against merged jobs.
- Speed: time in each stage, Rounds, and time spent waiting on a person, kept apart from time working.
- Cost: per role and model, beside the two above so a saving never hides a loss.
- On each return to the spec: the step it came from, the reason (from the table above), how many cases it added, and
  whether the spec reviewer could have seen it.

**Where it comes from:** `retro.cs` already counts endings, Rounds, send-backs, escalations, findings and cost by role;
`job.json` has each move's time, and `route.json` the models of the spec-writer,
spec reviewer, builder and reviewers, but not of intake, the approver or the researcher. Missing: a breakdown by model,
time per stage, and
a link from a later bug to the job that caused it. Those would be Workshop issues.

**How it runs:**

1. After each release (or every 20 finished jobs), run the report and compare it with the last one.
2. Pick at most two areas to improve, one for quality and one for speed, and say what number should move.
3. Change one thing for them: a model, a prompt, a check or a step. A person approves it, as an issue.
4. Read the same number at the next report. Keep the change if it moved, undo it if not.

**Keeping model changes valid:**

- Routing by risk alone never gives two models the same kind of job. Send a small, random share of jobs to the other
  model, or replay past ones as below, and compare like with like.
- Change one role's model at a time, and record the model version and Claude Code version with each result.
- Grade blind, and treat one job, or one reviewer's grade, as a hint rather than a result.

## Replay trial: Fable and Opus builders

**Status:** Done. Nine of the ten pairs were built, checked and graded. #303 dropped out: its build stopped before
writing anything, since it needed GitHub, which a replay can't reach. The triage screen of Stage 1 was skipped, and no
job was swapped out. The person decided to route high-risk builders to Opus.

### Question

On high-risk jobs, is an Opus builder's first attempt as good as a Fable builder's?

### Design

Compare **first attempts only**. Fable's already exist: the commit each job's first gate judged
(`factory/jobs/<n>/gates/1/gate.json`, `head`). Only Opus has to build. Both start from the same spec and the same
base: the merge base of that `head` and the gate's `main`.

53 merged Fable jobs still had the spec, the first gate record and both commits in this clone. The draw was made from
51 of them: #287 and #431 were left off its list, for no recorded reason.

### Jobs

Ten, drawn at random (seed 2026) from three groups by how many rounds Fable took, so the set isn't only the jobs
Fable struggled with.

| Fable rounds | Drawn from | Jobs |
| --- | --- | --- |
| 1 | 17 | #315, #370, #377, #454 |
| 2 | 14 | #303, #325, #466 |
| 3 or more | 20 | #491, #516, #540 |

No Fable builder transcript or cost record was found for #454, #466, #491, #516 or #540, so those compare quality only.

### Stage 1: triage

Triage comes first, using the repository's triage skill. You start it (`/triage <the ten issue numbers>`), since the
skill can't be started by Claude.

- Its job here is to screen the draw: is each issue still a clear, single piece of work that's fair to rebuild?
- Take its proposal only. These issues are closed, so approve no label, comment or other change on GitHub.
- Replace an issue it would split, question or close with another draw from the same rounds group, before that job is
  built. Never drop one after seeing a build's result.

### Stage 2: replay

1. **Pin the commits.** Give each job's base and Fable `head` a local ref under `refs/replay/<n>/`, so git can't
   prune them.
2. **Isolate each job.** Make a bare repository holding only the base commit's history, as its `main`, and clone it
   outside `~/github`. The merged answer is then not in the clone, and the builder's own `git fetch origin main` gets
   the base. Copy in `spec.md` and `intake.json`.
3. **Build.** Run `workshop-builder` once, round 1, on Opus, from that clone. Tell it not to read other checkouts or
   GitHub, and check its transcript afterwards. Discard a run that did.
4. **Check both.** Run `factory/checks.sh` on the Fable and Opus commits, on the same day and machine.
5. **Grade both blind.** One reviewer reads each pair side by side without knowing which model wrote which. (#370 used
   separate code and security reviewers, whose grades differed on the same two points.)
6. **Tally.** One row per job and model.

### Measures

In order of weight:

1. Critical and warning review findings.
2. Acceptance criteria in the spec with no implementation or no test.
3. Whether the checks pass first time.
4. Builder cost, from the token counts.

### Decision rule, set before running

Move `routing.builder.high` to `opus` (by issue) only if, across the ten pairs, Opus has no more critical findings,
no more unmet criteria, at most one more failed check, at most 20% more warnings, and costs less. Otherwise keep
Fable. Cost can only be compared on the five pairs that have a Fable builder cost.

### Cost

Estimate made before #370: the recorded first-round Fable builds in this draw cost $1.45 to $5.11. At half the input,
output and cache-write price (cache reads cost the same), ten Opus builds might come to $10 to $30 if they use similar
tokens, plus the grading.

### Limits

- Ten pairs can show a large difference, not a small one.
- A first attempt says nothing about how quickly a model fixes its own findings.
- Fable ran with the test lessons of its day, which the job folder doesn't keep. Unless they can be recovered from the
  transcripts, Opus runs without them.
- Claude Code and the model versions may have changed since the original builds.
- Reviewers can differ between runs. Running each review twice would show how much.

### Results: #370 (2026-12-27)

| | Fable | Opus |
| --- | --- | --- |
| Critical findings | 0 | 0 |
| Security review | 1 warning | 1 advisory |
| Code review | 1 advisory | none |
| Unmet or untested criteria | not yet checked | not yet checked |
| `checks.sh` and `apply.test.sh` (472) | pass | pass |
| Build time | about 15 min | about 9 min |
| Builder cost | $1.45 | $0.94 (about $0.72 with 5-minute cache writes) |

Both builds share the same two points (step 6 doesn't wait for an answer; `ADOPTING.md` lacks `needs-triage`), so the
grade differences are reviewer variation.

### Results: the nine pairs

| Over nine job pairs | Fable | Opus |
| --- | --- | --- |
| Critical findings | 14 | 12 |
| Warnings | 13 | 12 |
| Advisories | 17 | 13 |
| `factory/checks.sh` first time | all pass | all pass |
| Builder cost (the four pairs with a Fable cost) | $8.32 | $4.72 |

Limits: each diff was graded once, Opus did worse on #315 and #516, #303 dropped out, the triage screen and the test
lessons were skipped, and unmet acceptance criteria weren't counted apart. So the decision rule above was not fully
checked.

### Decision: Opus for high-risk builders

The person chose to make the change anyway: `routing.builder.high` is `opus` in `factory/config.json` and
`seed/factory/config.json` (#619). The repositories the Workshop is applied to keep their own `factory/config.json`,
so they don't change with this.

## References

- [Claude Managed Agents quickstart](https://platform.claude.com/docs/en/managed-agents/quickstart) (beta): agents whose
  loop
  and tool sandbox Anthropic hosts. Saved 2026-12-27 for this review; assessed below.

### Managed Agents: does it suit any step? (assessed 2026-12-27, from the docs, nothing run)

**Recommendation: don't move any step to it now.**

What it offers: Anthropic runs the agent loop. Tools run in Anthropic's sandbox, or on your own host through a worker
([self-hosted sandboxes](https://platform.claude.com/docs/en/managed-agents/self-hosted-sandboxes)).

Against it:

- The Workshop runs on Claude Code: its agents, skills, hooks and permission rules. A Managed Agent is a model, system
  prompt, tools, MCP servers and skills, so the hooks and permission rules would need rebuilding (my inference).
- Replays run there would measure a different harness, so model results wouldn't carry over to the Workshop.
- It needs a Claude Console account and bills tokens at API rates, plus $0.08 per running session-hour
  ([pricing](https://platform.claude.com/docs/en/about-claude/pricing#claude-managed-agents-pricing)). The runtime fee
  is small (about $0.02 for a 15-minute build); the tokens are the cost.
- Beta, and session transcripts are kept until deleted.

Look again if jobs need to run while your computer is off, or on a schedule with nobody at a session. Then try one
read-only step first (triage), with a spending limit agreed beforehand.

### Claude Code telemetry: measuring each step (docs and a trial, 2026-12-27)

**Recommendation: keep it, with a collector on this machine only (#615).**
[Monitoring usage](https://code.claude.com/docs/en/monitoring-usage) (OpenTelemetry).

- Turn on with `CLAUDE_CODE_ENABLE_TELEMETRY=1` and the `OTEL_*` exporter variables. A repository's settings can't turn
  it on: it goes in the shell or `~/.claude/settings.json` (so through `personal/`).
- Gives cost, tokens and model per request, and each subagent's type, model and run time
  (`claude_code.subagent_completed`). Tracing (beta) adds nested timing per request and tool call.
- The Workshop's agent names show as `custom` unless `OTEL_LOG_TOOL_DETAILS=1`, which also records Bash commands and
  tool input. Cost metrics may show `custom` regardless (from a summary of the page, unconfirmed).
- The docs don't say the job number (the agent's `#<issue> <role>` description) is recorded, and resource attributes
  are set per process, not per subagent (inference). Join on `agent_id` to the transcripts instead (untested).

Trial: run one job with it on, then check that each step's time, cost and model can be read by job and role, and that
the totals match `cost.cs`. Keep it only if it shows something the job's files and transcripts don't.

**Trial result (#315 rebuilt as a subagent, Claude Code 2.1.358, receiver on this machine): it works.**

- Builder: `claude-opus-5-6`, 377 s, $0.72, named `workshop-builder`. The parent session (Sonnet): $0.15. Together they
  equal Claude Code's own total of $0.86. Not compared with `cost.cs`.
- Commands took about 297 s of the builder's 377 s and model requests 109 s (they overlap). The slowest command was the
  full checks run, 84 s. Job files don't show this.
- Job and role: the event's `agent_id` matches the transcript's `meta.json`, whose description is `#315 builder round
  1`.
  A `workshop.job` resource attribute also arrived, but a run that covers several jobs can't use it.
- With `OTEL_LOG_TOOL_DETAILS=1` it records full commands and subagent prompts, so keep the collector local.
- Chosen (2026-12-27): one folder per job, on this machine, outside the repository, e.g.
  `~/workshop-telemetry/<repository>/<job>/`. One receiver sees every job, so it (or a later step) files each record by
  `agent_id`; the lead session's own records belong to no one job and go in a run folder. Not built yet: #615.
