---
bump: patch
type: fixed
---
A `match` pattern can name any type, such as `(Integer n)`, `(Keyword k)` or a name from `deftype`, so the clauses that
`lispish check` offers to add now run. `check` and the editor report a type that no value can be, such as
`(and String Integer)`, as an error.
