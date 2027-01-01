---
bump: minor
type: changed
---
Strict mode now reports a value that may be `nil` where `nil` isn't taken, such as an `(or String nil)` given to a
`String` parameter, under the code `may-be-nil`. Give a value with `??`, test with `some?` or `if-let`, or declare
`(or String nil)`. A `nil` from `first`, `nth`, `get` and the
like has its own code, `nil-lookup`.
