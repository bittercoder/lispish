---
bump: minor
type: changed
---
What a declared type holds gets its size too: `[1 2]` passed as a `(Vector Int32)` arrives as a copy with `Int32` items,
and arithmetic on them that doesn't fit is an error. `:rejects Int16` and `:filter :exact` on a sized type now tell
sizes apart.
