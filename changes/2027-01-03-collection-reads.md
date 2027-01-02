---
bump: patch
type: fixed
---
`count`, `nth` and `get` no longer copy a vector, list, map or set, so a loop over indexes takes time in proportion to
its length. `(.Count ...)` on these, `last` on a vector, and `first` and `empty?` on a map or set no longer copy either.
