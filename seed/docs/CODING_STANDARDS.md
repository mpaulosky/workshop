# Coding standards

<!-- Seeded by mpaulosky/workshop's apply.sh, and this repository's to edit. -->

The rules for code in this repository, for people. Claude Code loads each file in `.claude/rules/` when it works on
files its `paths` match, and the Workshop's builder and code reviewer work to them. `.editorconfig` wins on formatting
and naming, and `factory/checks.sh` enforces what a tool can.

| Rules | Covers |
| --- | --- |
| [`.claude/rules/testing.md`](../.claude/rules/testing.md) | Test projects, names, and what a test proves |

<!-- Add a row for each rules file: the language, the UI framework, the architecture. -->

## Where a rule goes

- A tool can check it: an analyzer, `.editorconfig` or a step in `factory/checks.sh`, not a rules file.
- It needs judgement: the rules file whose `paths` cover the files it's about, with a short example of good and bad.
- It's about this app's domain (what's out of scope, who may do what): `factory/review.md` for the agents, and
  `CLAUDE.md` for everyone.
