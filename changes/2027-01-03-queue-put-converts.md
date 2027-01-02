---
bump: patch
type: fixed
---
`stm/put!` now treats an item as a parameter of the queue's type would. A keyword put into a queue of an enum is that
enum's value when it is taken. The items of a lazy sequence put into a `(stm/Queue (Seq Integer))` are checked as they
are used.
