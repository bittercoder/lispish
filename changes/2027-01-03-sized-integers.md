---
bump: minor
type: changed
---
A `cast` or a declared type such as `Int32` now gives a sized integer. `type-of` says `Int32`, and arithmetic on two
sized integers gives a sized integer. A result that doesn't fit is an error. `(+ 200b 100b)` is an error too, as two
bytes give a byte.
