---
name: verify
description: Run this repository's checks and its app for real, from a fresh clone and without a screen, and report what you saw. Use it before you say a change works, and when a spec or issue asks you to confirm behaviour, not only to pass tests.
---

# Verify

A passing test says the code agrees with the test. This says the change works: the checks pass, and the app does what
the change claims when it runs. Report what you ran and what came out, never "should work".

## 1. Set up from nothing

Work from the repository root of the tree you changed, a fresh clone or worktree.

1. `dotnet restore` the one `.slnx` at the root, and `pnpm install` when `package.json` has dependencies.
2. `factory/checks.sh --list` prints the solution, each test project's tier and what it needs (Docker, a browser).
   Read it before you run anything, so you know what this machine can't do.

## 2. Run the checks

`factory/checks.sh --in <tree>` runs the fast tier. Add `--merge` for the slow tier, which needs Docker. Say which
tier you ran, and which projects it skipped and why. A check you couldn't run is a gap to report, never a pass.

## 3. Run the app

Skip this when the change touches no running behaviour (documents, scripts the checks already run).

1. Find the host: `browser.preview.project` in `factory/config.json`, or with none the app's own host project, the
   one that references `Aspire.Hosting.AppHost` or builds a web app.
2. Start it on a free loopback port, outside the other sessions' ports:
   `ASPNETCORE_URLS=http://127.0.0.1:<port> ASPNETCORE_ENVIRONMENT=Development dotnet run --no-launch-profile
   --project <project>`. Pages that need a sign-in go through the preview host's made-up Admin: `factory/review.md`'s
   Browser section says how, and no sign-in path is ever added to the app for this. Development loads the person's
   user-secrets, so run the preview host, whose sign-in is made up, whenever there is one, and the app's own only when
   there isn't.
3. Exercise the change as a user would, with `curl` for a page or an endpoint, or the Playwright MCP tools for a
   flow, and compare what you get with what the issue or spec says. Save a screenshot for anything visual.
4. Stop the host you started, by its process id, and nothing else.

## 4. Report

One short block: the commands you ran, what each printed that matters (a test count, a status code, the text on the
page), what you could not run, and anything that looked wrong even if nothing failed. When something fails, say so
first. Never copy headers, cookies, tokens or connection strings into it.
