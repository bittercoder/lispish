---
bump: patch
type: changed
---
Strict mode follows tests of a key, such as `(some? (:name p))`, and knows what an earlier `when` or `unless` that throws
has ruled out. It now reports the `nil` of a missing `Optional` key, and of a key read from what `first` or `get`
returned. A `nil` that a lookup gave is still reported as a lookup's after `if`, `cond` or `??`. Your editor offers to
widen a declared type that doesn't take what you give it.
