---
bump: patch
type: fixed
---
`lispish check` now reports `typeof`, `as` or `cast` given a record, a union with cases or a type that `deftype` makes. These are not .NET types, so running such a line always failed. It is reported in a function that nothing calls too.
