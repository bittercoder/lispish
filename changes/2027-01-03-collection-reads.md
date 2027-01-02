---
bump: patch
type: fixed
---
`count` no longer copies a vector, list, map or set. `nth` and `get` no longer copy a vector, so a loop over its indexes
takes time in proportion to its length. `(.Count ...)` on these collections, `last` on a vector, and `first` and
`empty?` on a map or set no longer copy either.
