---
bump: minor
type: fixed
---
`lispish check` and editors now judge a call that is written directly in `try`, `catch` or `doto`, or that gives `->`
or `->>` its first value. Before, a wrong argument in `(try (greet 1) (catch ...))` was reported only when it ran. If a program
makes a wrong call there on purpose, write the argument as `(expect Any value)`.
