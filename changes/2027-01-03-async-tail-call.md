---
bump: patch
type: fixed
---
`lispish check` and your editor report a `defn-async` that ends in a call of an async function with no `await`, when its
`:returns` isn't a task. The program failed when it ran, and `check` said nothing.
