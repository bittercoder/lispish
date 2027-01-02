---
bump: patch
type: changed
---
Lispish now works out what a `case` gives. Strict mode no longer asks for `:returns` on a function that ends in a
`case`, and it reports a `case` that gives the wrong type.
