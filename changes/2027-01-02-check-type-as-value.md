---
bump: patch
type: fixed
---
`lispish check` now warns of a type used as a value, such as `(println geo/Point)` or `(println Shape)` for a union. Each of these failed when it ran.
