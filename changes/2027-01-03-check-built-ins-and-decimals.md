---
bump: patch
type: fixed
---
`lispish check` now reports more code that fails when the program runs.

- A built-in function given to `map`, `filter`, `reduce`, `some` or the like with items that it doesn't take, such as
  `(reduce + 0 ["a"])`.
- A `Decimal` compared with a `Double` or a `Single`, such as `(< 1.5M 2.0)`.
- A property of a new .NET object used as the wrong type. An example is `.Keys` of a dictionary where a `String` is
  wanted.

It also knows what `first` gives in a loop that walks a list with `(recur (rest left) ...)`.
