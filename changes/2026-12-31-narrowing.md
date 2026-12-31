---
bump: minor
type: added
---
`lispish check` and editors work out types through `let`, `if`, `cond`, `match`, `try`, `for`, `->` and calls of
functions with no `:returns`, and narrow a name after `some?`, `nil?`, `matches?`, `if-let` and `match` patterns. A
condition of a worked-out type that is never a Boolean is reported, as is a wrong call written directly in a `cond`.
Completion, `(infer ...)` and `(unknowns)` use the same worked-out types.
