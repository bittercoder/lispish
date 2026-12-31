---
bump: patch
type: fixed
---
`check` and the editor no longer call `one-of` or `suggest` undefined in the type given to `matches?`, `explain`,
`fits?` or `values-of`, or `object` in `cast`.
Nor do they count a `(:meta ...)` on a macro call as an argument too many.
