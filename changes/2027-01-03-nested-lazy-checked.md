---
bump: minor
type: changed
---
A lazy sequence inside a collection is now checked as you use it, where its items are containers or functions, as in
`(Vector (LazySeq (Atom Integer)))`. A refused call of a function with a function type no longer leaves an atom typed.
