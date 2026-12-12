# Workshop

The Workshop is a software factory for a GitHub repository: it takes an issue labelled `workshop` through Intake, Spec,
Build, Gate, Review and Approve to a merged pull request, with Claude Code agents doing the work and scripts holding the
line. `factory/docs/workshop.md` describes how it works.

It came out of [mpaulosky/Auth0-Management](https://github.com/mpaulosky/Auth0-Management), whose history it carries.
Issue numbers in old commit messages point there.

## What's here

| Path | What it is |
| --- | --- |
| `factory/src/Workshop/` | The engine: jobs, the Gate, routing, costs and the dashboard |
| `factory/bin/` | The scripts each step runs (`job.cs`, `gate.cs`, `route.cs` and the rest) |
| `factory/tests/Workshop.Tests.Unit/` | The engine's tests |
| `.claude/agents/workshop-*.md` | The agents |
| `.claude/skills/workshop/`, `.claude/skills/triage/` | The `/workshop` orchestrator and `/triage` |
| `factory/config.json`, `factory/checks.sh`, `factory/triage.md`, `factory/tests/Workshop.Tests.Repository/` | A repository's own parts, as Auth0-Management has them |

A repository gets the Workshop by having it applied: the engine, the orchestrator and the shared agents are the same
bytes everywhere, and each repository keeps its own settings, checks and reviewer checklists. Until `apply.sh` lands
(mpaulosky/Auth0-Management#588), `factory/ADOPTING.md` describes the port by hand.

## Building and testing

```bash
dotnet build Workshop.slnx
dotnet test --project factory/tests/Workshop.Tests.Unit/Workshop.Tests.Unit.csproj
```

## Releases

Each Release is a tag, `vX.Y.Z`. A repository records the one it has applied.
