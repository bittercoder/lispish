---
bump: patch
type: fixed
---
`lispish check` and the editor now report a `catch` pattern that can never work, such as a type that isn't an exception
or a property that the type doesn't have. `new` takes `String`, `Boolean` and the other names that `cast` takes. In the
Playground, hovering a name after an unfinished definition describes it.
