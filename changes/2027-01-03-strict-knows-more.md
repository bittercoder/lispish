---
bump: minor
type: changed
---
Strict mode now knows the type of more values. These are a static .NET method that returns nothing, which gives `nil`,
a call to a protocol function with `:returns`, `dosync-async`, `reify`, and a variable of `let` that `set!` changes.
Lispish can now report a wrong value in these places. It also reports a number that may be `nil` where an `Integer` is
wanted.
