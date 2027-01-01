---
bump: patch
type: fixed
---
`lispish check` reports a member of an `:implements` or `:extends` clause that gives a value its interface or base class
does not allow, and a misspelled key where an `and` type such as `(and Map Person)` is wanted. When one map shape is
given where another is wanted, the error names the key that differs.
