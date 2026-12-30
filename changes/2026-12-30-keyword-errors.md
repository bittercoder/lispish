---
bump: patch
type: fixed
---
A `&key` keyword with no value is reported at that keyword, and `check-arg` on a `&key` parameter points at the value
that was given for it.
