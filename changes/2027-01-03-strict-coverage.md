---
bump: patch
type: changed
---
Strict mode now asks `match` and `case` to cover every value of a type that it knows. `(match n 1 "one")` with an `Integer` is reported, and so is the same `case` with no default. It also warns of a clause that no value of the type fits, such as `(Integer i)` where a `String` is matched.
