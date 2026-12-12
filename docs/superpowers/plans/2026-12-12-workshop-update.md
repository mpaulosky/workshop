# Workshop Update Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each repository that uses the Workshop opens its own issue and reapply pull request for a new Workshop
Release, for a person to review and merge.

**Architecture:** A shell script, `.github/scripts/workshop_update.sh`, holds the logic. It's run from the repository's
root, with `gh` on the PATH, and `tests/apply.test.sh` tests it against a fake `gh`, a local tagged clone of the
Workshop and a bare origin. A scheduled owned workflow, `.github/workflows/workshop-update.yml`, checks out `main` with
`RELEASE_PR_PAT` and runs the script. Both are owned files, so `apply.sh` copies them into every repository.

**Tech Stack:** bash, git, gh, jq, GitHub Actions; the existing `tests/apply.test.sh` harness.

**Spec:** `docs/superpowers/specs/2026-12-12-workshop-update-design.md`

## Global Constraints

- Owned files name no repository. The Workshop's repository is read from `factory/workshop.json`'s `source`.
- Issue title: `Reapply the Workshop <tag>`, label `manual-run`.
- Branch: `chore/<issue>-reapply-workshop`. PR title: `chore(workshop): Reapply the Workshop <tag>`. PR body has
  `Closes #<issue>`.
- Auto-merge is never armed: the script never calls `gh pr merge`.
- Token: `RELEASE_PR_PAT` from the `release` environment. Without it, the workflow fails with an `::error::` saying so.
- Actions are pinned by SHA, as in `.github/workflows/ci.yml`: checkout
  `3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1`, setup-dotnet `0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0`.
- Commit subjects are `<type>(<scope>): <Summary>`. Shell scripts pass `shellcheck` and `shfmt -d` (tabs).

## Review Focus

- **A reapply that fails partway** (for example, `reapply.sh` refuses): the script exits nonzero before it pushes or
  opens a PR, and the run fails, so a person sees it. The issue it opened stays and is reused on the next run. Task 1
  tests this.
- **The issue exists but the PR doesn't** (an earlier run failed after the issue): the next run reuses the issue's
  number in the branch, not a new issue. Task 1 tests this.
- **A reapply PR is already open for an older tag:** the run stops and names it. The person merges or closes it first.
  Task 1 tests this.
- **The Workshop's own repository** has no `factory/workshop.json`: the run ends with a notice and changes nothing.
  Task 1 tests this.
- **`gh release view` fails** (the source has no Release, or gh isn't signed in): the run fails with gh's message
  rather than treating the repository as current. Task 1 tests this.

---

### Task 1: The update script

**Files:**

- Create: `.github/scripts/workshop_update.sh` (executable)
- Test: `tests/apply.test.sh` (a new section, `# --- Workshop update ---`, before the Labels section)

**Interfaces:**

- Produces: `.github/scripts/workshop_update.sh`, run with no arguments from the repository's root, on the commit the
  reapply branches from. Env: `GH_TOKEN` and `GH_REPO`, read by gh. `WORKSHOP_URL` is optional and defaults to
  `https://github.com/<source>.git`: the tests point it at a local clone. Exit 0 when it opened a PR or had nothing to
  do; nonzero on any failure. Each stop prints one `::notice::` line.
- The gh calls it makes, which the fake matches on `$1 $2`:
  - `gh release view --repo <source> --json tagName --jq .tagName` prints the tag.
  - `gh pr list --state open --json number,headRefName --jq <filter>` prints the number of each open PR whose head
    matches `^chore/[0-9]+-reapply-workshop$`.
  - `gh issue list --state open --search '"Reapply the Workshop <tag>" in:title' --json number,title --jq <filter>`
    prints the number of the issue whose title is exactly that.
  - `gh issue create --title <title> --label manual-run --body <text>` prints the issue's URL. The number is the URL's
    last segment.
  - `gh pr create --base main --head <branch> --title <title> --body-file <file>`

Behaviour, in order:

1. Without `factory/workshop.json`: notice `no factory/workshop.json, so the Workshop isn't applied here`, exit 0.
2. Read `source` and `version`. Get the tag. If it's the same as `version`: notice `on <tag>, the latest Release`,
   exit 0.
3. If any reapply PR is open: notice `#<n> is an open reapply pull request: merge or close it first`, exit 0.
4. Reuse an open issue, or create one with the body
   `The Workshop's Release <tag> is out; this repository is on <version>. The pull request that closes this reapplies it.`
5. Clone `WORKSHOP_URL` with `--branch <tag>` into a `mktemp -d`. `git switch -c chore/<n>-reapply-workshop`, then run
   `<clone>/reapply.sh "$PWD"` and capture its output. Under `set -euo pipefail`, a failure stops the script here.
6. `git add -A`, commit `chore(workshop): Reapply the Workshop <tag>`, `git push -u origin <branch>`.
7. `gh pr create`. The body file has `Closes #<n>.`, the line `Reapplies the Workshop from <version> to <tag>.`, a note
   that a person reviews and merges it (it replaces the Gate), and the captured `reapply.sh` output in a fenced block.

- [ ] **Step 1: Write the failing tests**

In the new section, set up the fixtures:

- A Workshop clone: `git clone -q "$source_dir" "$work/upstream"`, tagged `v9.9.9`. Export
  `WORKSHOP_URL="$work/upstream"`.
- A fixture target with a bare origin (`git init -q --bare "$work/origin.git"`). Apply the Workshop, commit, and point
  `main` at the result (`git branch -f main HEAD && git switch -q main`). Set `workshop.json`'s `version` to `v0.0.1`
  and commit it.
- An update fake `gh` in `$work/update-bin`, put first on the PATH only for these runs. It logs `$*` to
  `$work/update-gh.log` and answers by `$1 $2`:
  - `release view` cats `$work/upd-tag`, and fails when `$work/upd-release-fails` exists.
  - `pr list` cats `$work/upd-prs`.
  - `issue list` cats `$work/upd-issues`.
  - `issue create` prints `https://github.com/o/r/issues/41`.
  - `pr create` copies its `--body-file` to `$work/upd-body`.
  - `auth status` exits 1. Anything else exits 0.
- A helper `update() { (cd "$1" && "$2/.github/scripts/workshop_update.sh") 2>&1; }`. It runs the source's copy of the
  script, with `$2` as `$source_dir`.

Cases. Reset the target to its `main` and clear the log and the `upd-*` files between cases.

- `update stops without workshop.json`: a plain `git init` directory. Output contains
  `no factory/workshop.json`, and the log has no `issue create`.
- `update stops when current`: the tag is `v0.0.1`. Output contains `on v0.0.1, the latest Release`.
- `update stops on an open reapply PR`: the tag is `v9.9.9`, `upd-prs` is `12`. Output contains `#12 is an open reapply
  pull request`, and the log has no `issue create`.
- `update fails when the release can't be read`: `upd-release-fails` exists. The script exits nonzero (use `refused`
  with needle `release`).
- `update opens the reapply`: the tag is `v9.9.9`, and the PR and issue lists are empty.
  - The log contains `issue create --title Reapply the Workshop v9.9.9 --label manual-run`.
  - The origin has `refs/heads/chore/41-reapply-workshop`.
  - That branch's `factory/workshop.json` has version `v9.9.9`, and its last commit's subject is
    `chore(workshop): Reapply the Workshop v9.9.9`.
  - The log contains `pr create --base main --head chore/41-reapply-workshop --title chore(workshop): Reapply the
    Workshop v9.9.9`.
  - `upd-body` contains `Closes #41.` and `from v0.0.1 to v9.9.9`.
  - The log has no `pr merge`.
- `update reuses an open issue`: `upd-issues` is `7`. The log has no `issue create`, and the origin has
  `refs/heads/chore/7-reapply-workshop`.
- `update fails when reapply.sh refuses`: make the target dirty with an untracked file. The script exits nonzero, and
  the log has no `pr create`.

- [ ] **Step 2: Run the tests and see them fail**

Run: `tests/apply.test.sh`
Expected: `FAIL: update ...` lines (the script doesn't exist), and the other cases pass.

- [ ] **Step 3: Implement `.github/scripts/workshop_update.sh`**

Follow the behaviour above. Use `set -euo pipefail` and a header comment in the style of `reapply.sh`. Read
`workshop.json` with `jq -r`, and `chmod +x` the file.

- [ ] **Step 4: Run the tests and the lints**

Run: `tests/apply.test.sh && shellcheck .github/scripts/workshop_update.sh tests/apply.test.sh && shfmt -d
.github/scripts/workshop_update.sh tests/apply.test.sh`
Expected: no `FAIL` lines, and no lint output.

- [ ] **Step 5: Commit**

```bash
git add .github/scripts/workshop_update.sh tests/apply.test.sh
git commit -m "feat(update): Open a reapply pull request when the Workshop has a newer Release"
```

### Task 2: The workflow, owned by every repository

**Files:**

- Create: `.github/workflows/workshop-update.yml`
- Modify: `owned.txt` (add the workflow after `update-branches.yml`)
- Test: `tests/apply.test.sh` (the owned CI files loop at about line 164, and a trigger check after release.yml's)

**Interfaces:**

- Consumes: `.github/scripts/workshop_update.sh` from Task 1.

The workflow:

- `name: Workshop Update`. A header comment says why it exists, that a person merges the PR, and that it needs
  `RELEASE_PR_PAT`.
- `"on"`: `schedule` with cron `17 6 * * *`, and `workflow_dispatch`.
- `permissions: {}`. `concurrency`: group `workshop-update`, `cancel-in-progress: false`.
- One job, `update`, on `ubuntu-latest`, with `environment: release` and `permissions: contents: read`. Steps:
  1. Fail with `::error::RELEASE_PR_PAT is not set ...` when `secrets.RELEASE_PR_PAT` is empty (the `HAS_PAT` env
     pattern from `update-branches.yml`).
  2. Check out `main` with `token: ${{ secrets.RELEASE_PR_PAT }}`, with a `# zizmor: ignore[artipacked]` comment
     saying the script pushes with it.
  3. Set up .NET with `global-json-file: global.json`.
  4. Set the git identity to `github-actions[bot]`, as `release.yml` does. Run `.github/scripts/workshop_update.sh` with
     `GH_TOKEN: ${{ secrets.RELEASE_PR_PAT }}` and `GH_REPO: ${{ github.repository }}`.

- [ ] **Step 1: Write the failing tests**

Add `.github/workflows/workshop-update.yml` and `.github/scripts/workshop_update.sh` to the owned CI loop
(`copies ...`). Add these checks, using the awk trigger reader that the release.yml check uses:

- `equals "workshop-update.yml starts on a schedule or by hand" "schedule workflow_dispatch " ...`
- `check "workshop-update.yml never arms auto-merge" ! grep -qE 'pr merge|--auto' "$target/.github/workflows/workshop-update.yml"`

- [ ] **Step 2: Run the tests and see them fail**

Run: `tests/apply.test.sh`
Expected: `FAIL: copies .github/workflows/workshop-update.yml` and the trigger check fail.

- [ ] **Step 3: Write the workflow and add it to `owned.txt`**

- [ ] **Step 4: Run the tests and the workflow lints**

Run: `tests/apply.test.sh && actionlint .github/workflows/workshop-update.yml && zizmor
.github/workflows/workshop-update.yml && yamllint -c seed/.yamllint.yml --strict .github/workflows/workshop-update.yml`
Expected: no `FAIL` lines, and the lints are clean.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/workshop-update.yml owned.txt tests/apply.test.sh
git commit -m "feat(update): Run the Workshop update daily in every repository"
```

### Task 3: The docs

**Files:**

- Modify: `ADOPTING.md` ("Keeping it current", and the `RELEASE_PR_PAT` setup step)
- Modify: `README.md` (the "What's here" CI row, and step 5 of "Changing the Workshop")
- Modify: `factory/docs/workshop.md` (the reapply paragraph in "The manual track")
- Test: `tests/apply.test.sh`

- [ ] **Step 1: Write the failing test**

In the reapply docs loop, add `contains "$doc says the update workflow opens the reapply" "workshop-update.yml"` for
`ADOPTING.md` and `factory/docs/workshop.md`.

- [ ] **Step 2: Run the tests and see them fail**

Run: `tests/apply.test.sh`
Expected: two `FAIL: ... says the update workflow opens the reapply` lines.

- [ ] **Step 3: Write the docs**

- `ADOPTING.md` "Keeping it current": `workshop-update.yml` runs daily, and on a newer Release opens the issue and the
  `chore/<issue>-reapply-workshop` PR. A person reviews and merges it, and auto-merge is never armed. The by-hand
  commands still work and stay documented. A repository applied before this version gets the workflow at its next
  reapply by hand.
- The `RELEASE_PR_PAT` step: the workflow needs issues, contents and pull requests: write.
- `README.md`: add the workflow to the CI row. Step 5 says the workflow opens each repository's reapply.
- `factory/docs/workshop.md`: one sentence saying `workshop-update.yml` opens the reapply for a person to merge.

- [ ] **Step 4: Run every check**

Run: `tests/apply.test.sh && markdownlint-cli2 ADOPTING.md README.md factory/docs/workshop.md docs/superpowers/**/*.md
&& dotnet build Workshop.slnx && dotnet format Workshop.slnx --verify-no-changes`
Expected: no `FAIL` lines and no lint errors, and the build succeeds.

- [ ] **Step 5: Commit**

```bash
git add ADOPTING.md README.md factory/docs/workshop.md tests/apply.test.sh
git commit -m "docs(update): Say the Workshop update opens each reapply"
```
