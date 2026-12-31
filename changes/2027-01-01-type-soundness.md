---
bump: minor
type: fixed
---
A record or union case field typed as an enum now holds the enum's value, as a parameter does, so `match` takes it
however the keyword was spelled. An enum value finds the keyword key that it is written as in a map or set.
`lispish check` and the editor now report items of a vector, set or map that can never fit, including ones built by
`list`, `vector`, `set` and `hash-map` and ones whose type has to be worked out, as well as wrong values for union case
fields and `with`. A `:returns` is checked against a vector, set or map result, and in `defn-async` and generic functions.
A `defenum` value is written by `str` and `println` as `defenum` writes it, such as `:large`, not by its .NET name.
