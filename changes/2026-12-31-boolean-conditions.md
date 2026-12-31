---
bump: minor
type: changed
---
A condition has to be `true` or `false`: `if`, `when`, `unless`, `cond`, `while`, `not`, `and`, `or`, `:when` and
`:while` in `for`, and predicates such as the one `filter` calls. `nil` and other values are an error, when the code runs
and, where the type is known, before it. Ask whether there is a value with `some?`, and take the first value that is not
`nil` with `??`. `and` and `or` give a Boolean. In `cond`, `:else` is the only keyword that stands for a test. `if-let`
and `when-let` skip only `nil`, so `false` is bound. Binding the result of `println` with `def` or `let` is reported.
