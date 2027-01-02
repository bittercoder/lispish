---
bump: minor
type: added
---
`(stm/queue-of String)` makes a queue that only holds strings, with the type `(stm/Queue String)`, so that strict mode
knows what `take!` returns. A queue is no longer a record: its items are reached only through `lispish.stm`, `(:items
queue)` and `(:limit queue)` no longer work, and it prints as `#<queue>`.
