---
bump: patch
type: fixed
---
`rest`, `nth`, `map` and `filter` on a map or set no longer copy the whole of it first, and each item is taken from it
only when it is read. `(.Any ...)` and `(.LongCount ...)` on a vector, list, map or set no longer copy it either.
