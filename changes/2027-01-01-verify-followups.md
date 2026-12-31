---
bump: patch
type: fixed
---
`lispish check` and the editor report a misspelled clause of `defunion`, such as `(:memebrs ...)`, and say which was
meant. Editors now help with the members written in `(:members ...)`, and the Playground no
longer ends the title of a doc card at a name such as `name?`.
