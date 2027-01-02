---
bump: patch
type: fixed
---
Check and the editor now learn from a `:when` guard in `match` and `receive`, as they do from the test of an `if`.
After `x :when (string? x)`, `x` is a `String` in the result of that clause, so strict mode no longer reports it as
unknown, and reports it where another type is needed.
