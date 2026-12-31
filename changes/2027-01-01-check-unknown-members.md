---
bump: patch
type: fixed
---
`lispish check` and the editor now report a member that `defclass`, `definterface`, `reify`, `defrecord`, `defunion`,
`defserver` or `defendpoints` does not have, such as a misspelled clause, instead of leaving it for the run to find.
The old `(:attributes ...)` is an error that says to write `(:meta ...)`, with a fix, including where it used to be
silently ignored before a method's body.
