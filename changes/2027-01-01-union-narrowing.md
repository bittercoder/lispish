---
bump: patch
type: added
---
The checker knows more after a test, in both branches: after `(if (ok? r) ...)` the other branch knows `r` is an `err`.
Strict mode reports a key, such as `(:v r)`, that only some cases of a union have.
