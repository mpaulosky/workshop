# Triage Labels

The skills speak in terms of five canonical triage roles. This file maps those roles to the label strings this
repository's issue tracker uses, which are the Workshop's own. Triage with `/triage`, the Workshop's skill, which
follows `factory/triage.md`.

| Label in mattpocock/skills | Label in our tracker | Meaning                                                                 |
| -------------------------- | -------------------- | ----------------------------------------------------------------------- |
| `needs-triage`             | `needs-triage`       | Maintainer needs to evaluate this issue                                 |
| `needs-info`               | `needs-info`         | Waiting on reporter for more information                                |
| `ready-for-agent`          | `workshop`           | Fully specified and names no protected path; queues it for the Workshop |
| `ready-for-human`          | `manual-run`         | A person writes it: it names a protected path, or a person chose to     |
| `wontfix`                  | `wontfix`            | Will not be actioned                                                    |

When a skill mentions a role (e.g. "apply the AFK-ready triage label"), use the corresponding label string from this
table.

Don't apply `workshop:needs-info`, `workshop:needs-human` or `workshop:in-progress`: the Workshop sets them on its Jobs.
A tracking issue, whose work is in its sub-issues, takes no state label.
