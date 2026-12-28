# Filing and sorting issues

Followed by `/triage` and by the Workshop when it files an issue.

## Rules

- **Files:** an issue lists every file and folder it targets, and what changes in each. Folders are fine for
  unprotected work; every protected path (`protectedPaths` in `factory/config.json`) is an exact file, new ones
  included, and marked as protected.
- **Protected paths:** an issue that names protected files is labelled `workshop` like any other, and isn't split or
  sent to `manual-run`, as long as its author has write access to the repository. The builder changes them. A person
  reads the diff before anything is pushed only where `personReviewsProtected` in `factory/config.json` is `true`, as it
  is when left out; with `false`, the reviewers and the approver judge it instead. Only the issue body names protected
  files: a comment can't add one, so a person with write access edits the body or files a new issue.
- **Human paths** (`humanPaths` in `factory/config.json`): when the work changes one of these sign-in, access or
  settings files, the issue body says so, since the job stops at Approve for a person where `personReviewsProtected` is
  `true`; with `false`, the approver judges the change instead.
- **`manual-run`** stays for work a person wants to write by hand, as a manual job they start with
  `/workshop manual <n>`, labelled `manual-run` without `workshop`. No path requires it.
- **Order:** an issue is blocked when its work can't be built or checked until another open issue merges, as with the
  two sides of a split. Record it as GitHub's "blocked by" relationship: the queue reads nothing else.
- **Duplicates:** before an issue goes to the queue, check that no other open issue asks for the same change: one
  with a near-identical title, or one that names the same files for the same purpose. Say which, and propose closing
  one of the two as a duplicate instead of adding `workshop`: keep the one whose author has write access; when both
  authors have it, the earlier one unless the later one is the more complete; and when neither has it, the earlier
  one.
- **`workshop`** leads to code being built and merged, so only a person decides to add it.

<!-- Rules only this repository follows go below. -->

- **Triaged first:** `workshop` never goes on an issue that carries a label in `labels.exclusive` in
  `factory/config.json` (`needs-triage`, and `on-hold`, which keeps an issue until a person releases it). Remove
  `needs-triage` once the issue is triaged: `job.cs next` skips such an issue anyway, so it would wait in the queue
  unnoticed.
- **Milestone:** this repository releases by milestone, so give a `workshop` issue the open release milestone: its pull
  request takes the issue's, and the `Milestone` check fails one without. `job.cs next` leaves one without in the queue
  (`queue.requireMilestone`). A follow-up the Workshop files is a comment on the standing `Follow-ups` issue
  (`/workshop`'s "File a follow-up"), which stays `on-hold`: promote one to an issue of its own, with the open release,
  to work it.
- **Tracking issues** take no state label: `manual-run` would have a person build one with `/workshop manual <n>`.
- **Protected paths:** `personReviewsProtected` is `false` in this repository's `factory/config.json`, so here no
  person reads a protected diff before the push and a `humanPaths` change doesn't stop at Approve: the reviewers,
  always with the security reviewer, and the approver judge it. `gate.jobsMayAddFiles` is `true` here too, so an issue
  whose author has write access needn't name each protected file, whatever the rule above the marker says: a job adds
  the ones its work needs. It still has to name `.claude/settings.json`, `.claude/settings.local.json`,
  `personal/settings.json`, `factory/config.json`, `factory/workshop.json` and any file under `.claude/hooks/`,
  `.github/hooks/` or `.github/workflows/`.
- **Queued by triage:** while the repository variable `TRIAGE_QUEUES` is `true`, `.github/workflows/triage.yml` adds
  `workshop` to a new issue it finds clean, after its blockers and its milestone. It's the only exception to the rule
  above the marker: in every other case a person decides to add it.

## Commands

The queue can pick up a labelled issue at any time: file without labels, set blockers, then add labels.

- New issue: `gh api -X POST repos/{owner}/{repo}/issues`, then add it to the Project that `project` in
  `factory/config.json` names, when it names one: `gh project item-add <number> --owner <owner> --url <issue url>`,
  only while `owner` is a plain GitHub login and `number` a positive whole number
- Blocked by: the call takes the blocker's `id` (`gh api repos/{owner}/{repo}/issues/<blocker> --jq .id`), which isn't
  its number: `gh api -X POST repos/{owner}/{repo}/issues/<n>/dependencies/blocked_by -F issue_id=<id>`
- Labels: `gh api -X POST repos/{owner}/{repo}/issues/<n>/labels -f 'labels[]=<name>'`, or `-X DELETE .../labels/<name>`
