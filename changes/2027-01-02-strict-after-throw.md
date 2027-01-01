---
bump: patch
type: fixed
---
Strict mode now knows the type of a name after a `when` or `unless` that throws, as it already did after
`check-arg`. It also follows `nth` with an empty list or vector as the fallback.
