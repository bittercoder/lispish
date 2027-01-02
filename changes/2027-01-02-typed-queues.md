---
bump: minor
type: added
---
`(stm/queue-of String)` makes a queue that only holds strings, with the type `(stm/Queue String)`, so that strict mode
knows what `take!` returns. The items of a queue are now reached only through `lispish.stm`, and `(:items queue)` no
longer works.
