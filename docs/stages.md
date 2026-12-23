# What each stage does

Diagrams of the stages a job goes through between intake and approval: Spec, Build and Gate, and Review. They show the
usual path and leave out rarer cases. `factory/docs/workshop.md` describes the whole pipeline, and
`.claude/skills/workshop/SKILL.md` has the exact steps.

## Spec

Spec decides what "done" means before any code is written.

```mermaid
flowchart TD
    read["Read the accepted issue<br/>and the code it touches"]
    done["Write what done means<br/>as numbered criteria"]
    test["Name a test for each one<br/>and what must break it"]
    blocked["Can't be written:<br/>stops and asks a person"]
    gaps{"Look for gaps<br/>(a different model, once)"}
    facts["Look up library facts<br/>only when the spec-writer asked"]
    build(["On to Build"])

    read --> done --> test
    test --> blocked
    test --> gaps
    gaps -- "gaps found: back up, once" --> test
    gaps -- "none, or already fixed" --> facts
    facts --> build
```

- The gap check runs once per visit to Spec. Nobody reviews the rewrite.
- Library facts go into the spec as claims, and the builder proves each one with a test before relying on it.
- Build, Review and Approve can send a job back here when the spec is missing something. The job keeps its Round.

## Build and Gate

In Build, an agent does the work. The Gate is a script that checks that work for itself before anything is pushed.

```mermaid
flowchart TD
    subgraph building["Build: an agent does the work"]
        tests["Write the tests the spec names"]
        fail["See them fail"]
        code["Write just enough code to pass"]
        mutate["Break it on purpose:<br/>the tests must catch each break"]
        checks["Run all the checks"]
        tests --> fail --> code --> mutate --> checks
    end

    subgraph gating["Gate: a script judges it"]
        latest["Bring in the latest main"]
        own["Run the checks itself"]
        rules["Check the rules:<br/>files, coverage, number of tests"]
        proof["Check the evidence:<br/>was each break caught?"]
        verdict{"Verdict"}
        latest --> own --> rules --> proof --> verdict
    end

    checks --> latest
    latest -- "conflict: keeps its Round" --> building
    verdict -- "fail: uses one Round" --> building
    verdict -- "pass: pushed, or held for a person" --> review(["On to Review"])
```

- The Gate runs every rule even after one fails, so the builder can fix everything in one Round.
- A job that changed protected files is held: nothing is pushed until a person gives the go-ahead.
- After approval, the Gate runs again before the merge, with the slow tests added.

## Review

In Review, other agents judge the finished change against the spec and the repository's rules.

```mermaid
flowchart TD
    pick["Pick the reviewers<br/>from the job and its files"]
    codeReview["Code<br/>every job"]
    security["Security<br/>sensitive or protected files"]
    ux["UX<br/>clicks through the app"]
    ui["UI<br/>looks at screenshots"]
    weigh{"Weigh every finding"}
    build(["Back to Build:<br/>the code needs fixing"])
    spec(["Back to Spec:<br/>the spec needs more"])
    person(["To a person:<br/>their call is needed"])
    approve(["On to Approve:<br/>nothing serious"])

    pick --> codeReview & security & ux & ui
    codeReview & security & ux & ui --> weigh
    weigh --> build & spec & person & approve
```

- Security joins when intake marked the job as touching security, or when protected or sign-in files changed. UX and UI
  join when intake marked it as touching the UI, or when UI files changed.
- A `critical` or `warning` finding keeps a job from going on to Approve, unless the builder disputed one: then the
  approver rules on the findings. An `advisory` one goes on to the approver.
