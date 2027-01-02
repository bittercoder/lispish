---
bump: patch
type: fixed
---
A call through a function type now converts arguments and results as a declared parameter or result does. For
`(g :type (fn [Double] Double))`, `(g 1)` passes `1.0`, and `check` no longer reports it. `check` now reports when `map`
and the like call such a function with the wrong number of arguments. A function held to a type keeps its checks when
.NET calls it, and a `where` test in a kept function type can read local names.
