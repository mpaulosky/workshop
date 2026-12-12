# Filing and sorting issues

Followed by `/triage` and by the Workshop when it files an issue.

## Rules

- **Protected paths** (`protectedPaths` in `factory/config.json`): a person does that work, as a manual job they
  start with `/workshop manual <n>`. Its issue is labelled `manual-run`, without `workshop`. List every file the work would change, including tests, docs and agent
  instructions; when only some are protected, file one issue per side, and each body names the other.
- **Order:** an issue is blocked when its work can't be built or checked until another open issue merges, as with the
  two sides of a split. Record it as GitHub's "blocked by" relationship: the queue reads nothing else.
- **`workshop`** leads to code being built and merged, so only a person decides to add it. It never goes on an issue
  that lists a protected file, even when a person asks: intake must reject that Job, and an issue gets only one Job,
  so the issue would have to be filed again. Say so, and offer `manual-run` (a manual job) when every file is
  protected, or a split when only some are.

## Commands

The queue can pick up a labelled issue at any time: file without labels, set blockers, then add labels.

- New issue: `gh api -X POST repos/{owner}/{repo}/issues`
- Blocked by: the call takes the blocker's `id` (`gh api repos/{owner}/{repo}/issues/<blocker> --jq .id`), which isn't
  its number: `gh api -X POST repos/{owner}/{repo}/issues/<n>/dependencies/blocked_by -F issue_id=<id>`
- Labels: `gh api -X POST repos/{owner}/{repo}/issues/<n>/labels -f 'labels[]=<name>'`, or `-X DELETE .../labels/<name>`
