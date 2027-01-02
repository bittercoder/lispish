---
bump: patch
type: fixed
---
`lispish check` knows the type of a name that `match` binds with a type name from `deftype`, or inside an `or` or `and`
pattern. After `(match v (or (Integer n) (Double n)) ...)`, strict mode no longer says that nothing is known of `n`, and
it reports `n` where a `String` is needed.
