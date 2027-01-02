---
bump: patch
type: fixed
---
A `match` on another module's union case now says when the case's test, such as `sq?`, isn't in scope. `lispish check` warns of it too. Without the test, `(sq s)` binds the whole value to `s`, not its field.
