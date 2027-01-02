---
bump: patch
type: fixed
---
`lispish check` now warns of a record matched without its test, such as `Box?`, in scope. Without the test, `(Box v)` binds the whole value to `v`, not its field.
