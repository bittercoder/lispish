---
bump: minor
type: changed
---
`lispish check` and your editor now report a lazy sequence, such as the result of `map`, `filter` or `range`, given
where a `(List T)` is declared, and suggest `(Seq T)`. Errors now call it a lazy sequence rather than a List, and
`type-of` says `Seq` rather than `List` for the rest of a vector and other sequences that a `List` parameter refuses.
