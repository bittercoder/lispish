---
bump: patch
type: fixed
---
`lispish check` now looks inside `defmethod` bodies, holds a method's typed parameters to their types, and reports a
`set!` that gives a property of a class a value of the wrong type. It also checks a function that returns a type
variable such as `A` through `cond` and `match`. The error for a `fn` that takes the wrong type no longer speaks of
items where there are none.
