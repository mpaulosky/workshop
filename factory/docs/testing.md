# Testing

The edge cases to cover and the kinds of test, the same in every repository the Workshop serves. A repository's own
`.claude/rules/testing.md` keeps its conventions, and wins on which test project and which tools to use.

## Edge cases

Go through these for each rule, and cover the ones that apply. The list adds no behavior.

- an empty, missing or whitespace value
- the exact limit, and one past it
- none, one and several, and the same one twice
- input that is malformed or of the wrong kind
- a call that fails or times out
- work that is cancelled
- two things at once, or the same thing done twice
- someone who isn't allowed

## Kinds of test

The lowest kind that runs the rule's real path is the right one.

- `unit`: logic, rules, validation and parsing
- `component`: what a page component shows, and how it reacts
- `integration`: a database, a file, a process or a web call, run for real
- `browser`: a key flow that needs the whole app, used sparingly
