# What the Workshop's agents check in this repository

The Workshop's agents are the same in every repository it serves. This file holds what's specific to this one: the
agents read it, and it's this repository's to edit. Keep each section to what an agent can act on, and leave a section
empty rather than guess.

This repository is the Workshop itself. Its engine, agents, skills and the files `owned.txt` lists are copied into
every repository it's applied to, so a change here reaches all of them on their next reapply.

## Out of scope

- Naming one repository the Workshop is applied to in the engine (`factory/src`, `factory/bin`,
  `factory/tests/Workshop.Tests.Unit`), the agents, the skills or any file `owned.txt` lists: what differs goes into
  that repository's `factory/config.json` or `factory/review.md`.
- Hard-coding a target's paths or projects in `apply.sh`: it reads a target only from its `.slnx` and its files.
- npm: the repository uses pnpm.
- Hand edits to `docs/blogs/` or the generated release tables, which the release workflow writes.

## Security

- The Gate's own rules: protected paths, the trusted-repository check (`WORKSHOP_TRUSTED_REPOSITORIES`), and running
  the main checkout's `checks.sh` and `gate.cs`, never the job's. A change that lets a job choose the checks it's judged
  by, loosens a protected path, or skips a rule is a `critical` finding unless the spec asked for it.
- The agents' tools in `.claude/agents/`: intake, the spec-writer, the reviewers and the approver read untrusted text,
  so none of them gets a shell or Write. Adding one is a `critical` finding.
- Claude Code's controls in `.claude/settings.json` and `personal/settings.json`: the deny and ask rules,
  `sandbox.filesystem.denyWrite` and `autoMode`. Removing a rule or widening an allow is a `critical` finding unless
  the spec asked for it.
- Hooks (`.claude/hooks/`, `.github/hooks/`) run outside the sandbox: they run no program a checkout could change, and
  read files without following links.
- Workflows (`.github/workflows/`, `templates/`): least `permissions`, secrets such as `RELEASE_PR_PAT` only in the
  `release` environment, and no untrusted text (an issue or pull request's title or body) expanded into a `run:` line.
- Escalate a change to the Gate, the checks, an agent's tools, the hooks, the settings' rules or a workflow's
  permissions only when it loosens one of them and the issue doesn't ask for that loosening, or when the approver
  can't tell whether it loosens one of them or whether the issue asks for it. Loosening means that something refused,
  checked or asked about before no longer is. A change that tightens one of them, or that leaves what it refuses,
  checks or asks about as it was, is no reason to escalate by itself. Neither is a loosening the issue asks for.

## Browser

None: this repository has no app to click through, and `uiPaths` is empty.

## Styling

None: no pages.

## Words

The Workshop's terms, as `CONTEXT.md` in the repositories it serves defines them: Job, Kind, Risk, Surface, Pipeline,
Stage, Round, Escalated, Checks, Gate, Merge Gate, Manual track and Manual Gate. _Avoid_ calling the Workshop a
"factory" or a "pipeline" (the Pipeline is what a Job moves through), a Stage a "status", or a Round a "retry".
