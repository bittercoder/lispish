---
bump: minor
type: changed
---
Strict mode reports a value that may be another type after your own branches give different types, as in
`(if ready 1 "a")`. It also checks what `apply` gives a function, and reports items of unknown type that `apply`,
`map`, `mapcat`, `filter` or `remove` give a typed function.
