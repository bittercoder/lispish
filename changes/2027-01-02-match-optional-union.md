---
bump: patch
type: fixed
---
A `match` on union cases can now have a `nil` clause. Strict mode now reports a missing `nil` or type when the matched
value is declared as a union or another type, such as `(or Shape nil)`.
