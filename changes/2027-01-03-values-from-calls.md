---
bump: patch
type: fixed
---
`lispish check` now knows the type of a value from another file that is made by a constructor, a record, or a function
with `:returns`. A wrong use of it is reported.
