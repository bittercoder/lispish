---
bump: minor
type: changed
---
A function passed where a type such as `(fn [Integer] Integer)` is declared is now checked against it on each call: the
number of arguments, each argument and the result. Before, any function ran. A function whose result is not used should
be declared with `Any` as its result. A keyword, map, set or vector passed as such a type
becomes a function.
