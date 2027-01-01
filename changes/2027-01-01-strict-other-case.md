---
bump: minor
type: changed
---
Strict mode now reports a value of a declared `(or ...)` where only some of its members are taken, such as an
`(or String Integer)` given to a `String` parameter, under the code `other-case`.
