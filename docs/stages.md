# What each stage does

Diagrams of the stages a job goes through between intake and approval: Spec, Build and Gate, and Review. They show the
usual path and leave out rarer cases. `factory/docs/workshop.md` describes the whole pipeline, and
`.claude/skills/workshop/SKILL.md` has the exact steps.

A dashed orange border marks what isn't in the Workshop yet: a new step, or one that a planned change alters. The notes
under each diagram say which.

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
        tests["Write the tests<br/>the spec names, plus any gaps found"]
        fail["See them fail"]
        code["Write just enough code to pass"]
        mutate["Break it on purpose:<br/>the tests must catch each break"]
        checks["Run all the checks"]
        gapReviewer["Gap reviewer (planned)<br/>a different model"]
        tests --> fail --> code --> mutate --> checks
        mutate -- "not caught: stronger test" --> tests
        checks --> gapReviewer
        gapReviewer -- "gaps found" --> tests
    end

    subgraph gating["Gate: a script judges it"]
        latest["Bring in the latest main"]
        own["Run the checks itself"]
        rules["Check the rules:<br/>files, coverage, number of tests"]
        proof["Check the evidence:<br/>was each break caught?"]
        verdict{"Verdict"}
        latest --> own --> rules --> proof --> verdict
    end

    gapReviewer -- "no gaps" --> latest
    latest -- "conflict: keeps its Round" --> building
    verdict -- "fail: uses one Round" --> building
    verdict -- "pass: pushed, or held for a person" --> review(["On to Review"])

    classDef planned stroke:#d9622b,stroke-width:2px,stroke-dasharray:5 4
    class gapReviewer planned
```

- Planned: the gap reviewer reads the spec, the change and the tests, and lists what no test covers. Today a job goes
  from the checks straight to the Gate.
- The Gate runs every rule even after one fails, so the builder can fix everything in one Round.
- A job that changed protected files is held: nothing is pushed until a person gives the go-ahead. #479 ends that hold in
  the Workshop's own repository.
- After approval, the Gate runs again before the merge, with the slow tests added.

## Review

In Review, other agents judge the finished change against the spec and the repository's rules. The drawing goes on to the
approver's ruling, and shows the flow once #479 and #491 are built.

```mermaid
flowchart TD
    pick["Pick the reviewers<br/>after the Gate passes"]
    codeReview["Code reviewer<br/>every job"]
    security["Security reviewer<br/>sensitive or protected files"]
    ux["UX reviewer<br/>screens changed"]
    ui["UI reviewer<br/>screens changed"]
    weigh["Weigh all the findings<br/>once every reviewer has answered"]
    build["Back to Build<br/>small findings too"]
    approver["Approver<br/>rules on the rest"]
    spec["Back to Spec<br/>small findings too"]
    again["Back again<br/>to Build or Spec"]
    followUp["Follow-up<br/>separate work only"]
    person["Stops for a person<br/>a last resort"]
    merge(["Merge<br/>nothing left to fix"])

    pick --> codeReview & security & ux & ui
    codeReview & security & ux & ui --> weigh
    weigh --> build & approver & spec
    approver --> again & followUp & person & merge

    classDef planned stroke:#d9622b,stroke-width:2px,stroke-dasharray:5 4
    class build,approver,spec,again,followUp,person planned
```

- Security joins when intake marked the job as touching security, or when protected or sign-in files changed. UX and UI
  join when intake marked it as touching the UI, or when UI files changed.
- The dashed boxes exist today, and what they do changes:
  - Findings: today only a `critical` or `warning` one sends a job back from Review. #491 sends `advisory` ones back with
    them, in one list.
  - The approver: #491 has it rule on what the spec forbids fixing, and on every follow-up, before a person is asked.
  - A person: today a job also stops for one when it changed protected files, which #479 ends in the Workshop's own
    repository.
  - Rounds: today a job gets three. #491 adds two more before it stops for a person.
