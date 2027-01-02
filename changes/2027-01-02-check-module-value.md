---
bump: patch
type: fixed
---
`lispish check` now reports a value or function written with a module's name, such as `geo/origin` after `(require geo)`. It used to pass, and the program failed when it ran.
