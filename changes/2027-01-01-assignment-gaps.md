---
bump: minor
type: fixed
---
`set!` now holds the parameter of a method or member to its type, both in `lispish check` and when the program runs.
`check` also reports a `fn` written in place that takes the wrong type, and a function that returns a type variable such
as `A` but gives something else through a call, `if`, `do` or `let`. In strict mode it reports `set!` changing the type of
a `let` or `loop` name.
