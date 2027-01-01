---
bump: patch
type: fixed
---
`lispish check` and the editor now report a type that does not exist where a macro writes it or a `match` pattern names it, and a pattern that `match` has no such shape of, such as `(:type T)`.
`cast` and `as` now take Lispish's names for .NET types, such as `String` and `Boolean`, and an unknown generic type such as `List<int>` says which namespace to write.
