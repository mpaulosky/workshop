# Glossary

The Workshop's own terms: what each word means here, and the words to avoid for it. A repository the Workshop is applied
to starts with the terms from Workshop to Manual Gate, which `seed/CONTEXT.md` gives it.

**Workshop**:
The software factory in `factory/` that builds the app: how work moves from an issue to a merged change, and the
checks and agents that do it. A change to how work is done goes into the Workshop, not into the app. This repository
is the Workshop's own, so here the app a Job changes is the Workshop itself.
_Avoid_: Factory, pipeline (the Pipeline is what a Job moves through)

**Job**:
The Workshop's work on one issue, from Intake until it's Merged or Rejected. An issue gets one Job, ever.
_Avoid_: Task, ticket, run

**Kind**:
What a Job sets out to do, which decides what it may change: a feature (new behavior), a change (to shipped
behavior), a fix (a bug in shipped code), a refactor (same behavior, cleaner code) or a test-fix (a wrong test, with no
app change).
_Avoid_: Type, category

**Risk**:
How much a Job could break if it's wrong: low for a contained change with no security or data impact, medium for one
with some reach, high for one that could break much or expose data.
_Avoid_: Severity, impact

**Surface**:
A part of the app a Job touches that needs its own review: ui (pages and components a person sees) or security
(sign-in, authorization, tokens and secrets). A Job may touch neither, one or both.
_Avoid_: Area, component

**Pipeline**:
The Stages a Job moves through in order: Intake, Spec, Build, Gate, Review, Approve and Merged. A Job leaves it to wait
in NeedsInfo or Escalated, or to end in Rejected.
_Avoid_: Workflow, process

**Stage**:
Where a Job is: one step of the Pipeline, or NeedsInfo, Rejected or Escalated.
_Avoid_: Status, state, phase

**Round**:
One attempt at a Job, by the builder or, on the manual track, by a person. Each move to Build starts the next one,
except after a conflict with `main`, a send-back for tests or a widening that gives no extra Rounds, which keep the
Round. A Job gets three Rounds, and two extra ones, once, when review findings or the approver's changes need more: five
in all. A Job on the manual track gets no extra ones. A failure with no Round left escalates the Job instead of sending
it back, and a failed Gate never takes the extra Rounds. A person who sends an escalated Job back gives it one more
Round.
_Avoid_: Iteration, retry

**Escalated**:
The Stage of a Job that waits on a person's go-ahead or feedback. It still counts against how many Jobs run at once.
_Avoid_: Needs-human, stuck, blocked

**Checks**:
The lints, build and tests every change must pass (`factory/checks.sh`), the same on this machine and in CI: a fast
tier on every push and a slow tier before a merge.
_Avoid_: Gate, CI checks

**Gate**:
The Checks plus the Workshop's own rules for a Job (protected paths, test-first, coverage, test count and its Kind), run
on the Job's commits before anything is pushed.
_Avoid_: Checks, CI

**Merge Gate**:
The Gate with the Checks' slow tier, run just before a Job merges.
_Avoid_: Final check, slow gate

**Manual track**:
How a Job a person builds goes through the Pipeline, for work a person wants to write by hand.
`/workshop manual <issue>` starts it and parks it at Build for the person, and `/workshop manual <issue> ready`
hands it back for the Gate, Review and Approve. Only a person's go-ahead merges it.
_Avoid_: Manual run (the label, `manual-run`, marks its issue), by hand

**Manual Gate**:
The Gate on a Job on the manual track: every rule but protected paths, whose changed files it lists for the person who
decides the merge instead of failing them.
_Avoid_: Relaxed gate, human gate

**Finding**:
A problem a reviewer reports on a Job's change, graded `critical`, `warning` or `advisory`.
_Avoid_: Comment, issue (the GitHub issue a Job works on)

**Follow-up**:
Work left for later: a leftover of a Job that the approver ruled `follow-up`, or what a person asked for in their own
words, kept as a comment on the standing `Follow-ups` issue.
_Avoid_: Backlog item, TODO

**Go-ahead**:
A person's word, given at one head of a Job's branch, that the escalated Job may go on to its push or its merge.
_Avoid_: Approval (what the approver answers at Approve), sign-off

**Protected path**:
A path that `protectedPaths` in `factory/config.json` matches. Where `gate.jobsMayAddFiles` there is `false` or left
out, a Job the Workshop builds changes one only when its issue names the file and the issue's author has write access.
Where it's `true`, the author still needs write access, but the issue has to name only `.claude/settings.json`,
`.claude/settings.local.json`, `factory/workshop.json`, and any path that `.claude/hooks/**` or `gate.issueMustName`
matches.
_Avoid_: Locked file, restricted path
