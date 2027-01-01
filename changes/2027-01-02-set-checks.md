---
bump: minor
type: fixed
---
`set!` now holds a `defmethod` parameter written as `keyword`, `symbol`, `boolean`, `ratio`, `bigint`, `list`, `vector` and
other kind names to that kind. `check` also looks inside `defserver` clauses for unknown members and wrong `set!` values,
and reports giving a property of a union type another value, or giving `nil` to a property of an enum or `:struct` record.
In strict mode, a `defserver` clause that uses a name of unknown type, such as one from its message, now needs `expect`.
