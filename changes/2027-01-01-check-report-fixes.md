---
bump: patch
type: fixed
---
`check` reports a wrong use of `*args*` or of a built-in function as a value. A type that cannot be read is reported
once, without a second "unknown" report, and `set?` and `vector?` narrow an unknown value.
