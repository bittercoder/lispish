---
bump: patch
type: fixed
---
Strict mode no longer asks for types that it can work out: the type of a flow or pipeline, the parameters of a function
given to `swap!` or `send`, and the parameters of a `fn` that you call where you write it.
