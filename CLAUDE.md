# CLAUDE.md

This repository is the Workshop, a software factory other repositories apply (`README.md`). `factory/CLAUDE.md` has
the notes on each script, and `factory/docs/workshop.md` the design.

- The engine (`factory/src`, `factory/bin`, `factory/tests/Workshop.Tests.Unit`) is the same bytes in every repository
  it's applied to, so nothing in it may name one repository. What differs goes into `factory/config.json`.
- Run `dotnet build Workshop.slnx`, `dotnet format Workshop.slnx --verify-no-changes` and the engine's tests before a
  push; CI runs the same.
- The repo uses pnpm for Node tooling; npm is refused.
- Commit subjects are `<type>(<scope>): <Summary>`.
