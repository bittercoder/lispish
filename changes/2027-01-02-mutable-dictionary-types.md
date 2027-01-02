---
bump: patch
type: added
---
`(MutableDictionary K V)` declares the types of a dictionary's keys and values. `check` reports a `put!` of the wrong
type, and knows what `get` returns. The types written in `mutable-dict` are checked the same way, and may now be written
as Lispish's, such
as `String` or `Integer`.
