---
bump: patch
type: added
---
The checker knows what a pattern binds: in `(node left v right)` of a `(Tree Int32)`, `v` is an `Int32`. It also knows
what a case of a generic union is made of, so `(some 1)` is a `(some Integer)` and `(none)` fits any `Option`.
