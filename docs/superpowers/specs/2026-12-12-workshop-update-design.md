# Keep repositories on the latest Workshop: design

## Why

A repository picks up a new Workshop version only when a person remembers to check out the tag and run `reapply.sh`
on it. Articles is on v0.2.1 while the latest Release is v0.2.14. The goal is that every repository using the Workshop
is offered each new Release without anyone remembering, while a person still reviews and merges every change to the
engine.

## Goals, non-goals, anti-goals

- Goal: soon after a Release, each repository using the Workshop has an issue and a reapply pull request for it.
- Goal: the pull request is the same change a person makes by hand (`ADOPTING.md`, "Keeping it current"): branch
  `chore/<issue>-reapply-workshop`, `Closes #<issue>`, the diff `reapply.sh` makes.
- Non-goal: merging it. A reapply replaces the Gate that would judge it, so a person reviews and merges it, as the
  docs say today. Auto-merge isn't armed.
- Non-goal: a list of the repositories that use the Workshop, or a token with access to all of them.
- Anti-goal: a pile of duplicate issues or pull requests, one per day or per Release, when one is already open.

## Approaches

- **Each repository checks for itself (picked).** An owned workflow runs on a schedule, compares the repository's
  `factory/workshop.json` with the Workshop's latest Release, and opens the reapply when it's behind. No list of
  repositories and no cross-repository token; a repository is covered once it has the workflow. Costs: a delay of up
  to a day, and each repository needs one last reapply by hand to get the workflow.
- **The Workshop's Release pushes to each repository.** `release.yml` loops over a list of repositories and opens the
  reapply in each. Immediate, but needs that list kept current and a token that can write to every repository.
- **Auto-merge the reapply.** Rejected: a new Gate would land with no person looking at it.

## The design

A new owned workflow, `.github/workflows/workshop-update.yml`, listed in `owned.txt`, so `apply.sh` copies it into
every repository and a reapply keeps it current.

- **When:** daily on a schedule, and by hand (`workflow_dispatch`).
- **Which version:** the repository's `factory/workshop.json` names the Workshop's repository (`source`) and the
  version applied. The workflow asks GitHub for `source`'s latest Release. If there's no `workshop.json` (as in the
  Workshop's own repository) or the version is current, it stops with a notice.
- **No duplicates:** if an open pull request's branch matches `chore/*-reapply-workshop`, it stops with a notice that
  names it. It reuses an open issue titled `Reapply the Workshop <tag>` rather than opening another.
- **The change:** it opens the issue `Reapply the Workshop <tag>` labelled `manual-run`. It checks out `source` at the
  tag, with tags fetched so `workshop.json` records the version. It creates `chore/<issue>-reapply-workshop` from
  `main` and runs `reapply.sh` on the repository. It commits everything `reapply.sh` changed and pushes.
- **The pull request:** titled `chore(workshop): Reapply the Workshop <tag>`, with `Closes #<issue>`, the version it
  moves from and to, and what `reapply.sh` printed for a person to do. Auto-merge isn't armed.
- **Token:** `RELEASE_PR_PAT`, which each repository already has, for the issue, the push and the pull request, so the
  pull request starts CI. Without it, the workflow fails with a message that says so.
- **Tools:** `reapply.sh` needs `dotnet`, `jq` and `python3`; the workflow sets up .NET from the repository's
  `global.json`.

## Docs

`ADOPTING.md` ("Keeping it current") and the README say the workflow opens the reapply and a person reviews and
merges it, and that `reapply.sh` by hand still works. `ADOPTING.md` lists the `RELEASE_PR_PAT` permissions the workflow
needs (contents, issues, pull requests and workflows: write, since a reapply changes workflow files).

## Left to the builder

- The schedule's time, and how the workflow's logic splits between YAML and a script in `.github/scripts/`.
- How `tests/apply.test.sh` covers it: at least that `apply.sh` copies the workflow and that it passes the repository's
  workflow lints.
- Rolling it out: once released, Articles and Auth0-Management each need one reapply by hand to get it.
