---
bump: patch
type: fixed
---
`lispish check` no longer says that `long` is not defined in `(mutable-dict (long SB))`, where `SB` is a name that the file imports or defines as a type.
