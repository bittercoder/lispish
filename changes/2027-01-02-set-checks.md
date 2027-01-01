---
bump: minor
type: fixed
---
`set!` now holds a `defmethod` parameter written as `keyword`, `symbol`, `boolean`, `ratio`, `bigint`, `list` and
other kind names to that kind. `vector` and `lazy-seq` parameters are not held. `check` also looks inside `defserver` clauses for unknown members and wrong `set!` values,
and reports giving a property of a union type another value, or giving `nil` to a property of an enum or `:struct` record.
