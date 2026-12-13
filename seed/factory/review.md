# What the Workshop's agents check in this repository

<!-- Seeded by mpaulosky/workshop's apply.sh, and this repository's to edit: fill in each section, and remove this
     comment once done. -->

The Workshop's agents are the same in every repository it serves. This file holds what's specific to this one: the
agents read it, and it's this repository's to edit. Keep each section to what an agent can act on, and leave a section
empty rather than guess.

## Out of scope

What this repository never does, so intake rejects an issue that asks for it. For example: "never deletes a customer's
records".

## Security

What the security reviewer checks beyond its own list (authorization, secrets, input, errors and dependencies), and what
the approver always escalates. Name the policy every protected page or endpoint needs, the outside services the app
calls and what they may change, and where credentials come from.

## Browser

What the UX reviewer should know about the app it clicks through: how it signs in, and any made-up data that shows a
state worth seeing, such as a record whose change always fails.

## Styling

What the UI reviewer checks in its screenshots: the repository's styling rules file, how a page must read in each
Theme and Palette, and the classes a focusable element needs.

## Words

The domain terms the UI must use, from `CONTEXT.md`, and their _Avoid_ words.
