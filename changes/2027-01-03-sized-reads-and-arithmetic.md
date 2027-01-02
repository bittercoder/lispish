---
bump: patch
type: fixed
---
A value that `get` reads from a dictionary of sized integers, such as `(mutable-dict (String Int32))`, now has that size.
`lispish check` and your editor now say that arithmetic on sized integers gives an `Integer`, not a `Number`.
