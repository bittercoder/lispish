---
bump: patch
type: changed
---
`lispish check` now reads the function type of a name that you call. In `(g 1)`, where `g` is declared
`(fn [Integer] Integer)`, the result is an `Integer`, so strict mode no longer asks about it. A call with the wrong number
of arguments, or with an argument that can't fit, is now reported.
