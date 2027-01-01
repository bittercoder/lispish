---
bump: patch
type: fixed
---
`lispish check` and the editor now report a `defunion` that running would refuse, such as one with a badly written
case or with `(Expr T)` for its name. They also report more mistakes in `defunion-types`, `defprotocol`,
`defexception` and the `(:meta ...)` of a record. A `defunion` case that is not a list, such as `5`, now says that a
case is written `(case field...)`.
