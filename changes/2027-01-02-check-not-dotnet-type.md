---
bump: patch
type: fixed
---
`lispish check` now reports `typeof`, `as` or `cast` given a record, a union with cases or a type that `deftype` makes. These are not .NET types, so the program already failed when it ran.
