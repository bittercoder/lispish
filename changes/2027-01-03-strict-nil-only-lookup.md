---
bump: minor
type: changed
---
Strict mode now reports a value from `first`, `second`, `last`, `nth` or `get` that the code can take only when it is `nil`, such as `(count (first xs))` where `xs` is a `(List Integer)`.
