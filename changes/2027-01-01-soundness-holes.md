---
bump: minor
type: fixed
---
`set!` now holds a new value to the type declared for a `def` or a function parameter, both in `lispish check` and when the program runs.
`check` also reports a function given where its `fn` type calls it with another number of arguments, a function that
returns a type variable such as `A` but ends in something else, and a record given for one of the same name from
another module.
