# A queue keeps the type it was made with

`(stm/queue-of type)` makes a queue whose type is `(stm/Queue type)`. [ADR 0002](0002-types-are-optional-and-checked-as-the-program-runs.md)
asks that a declared type can be trusted, so the queue keeps its type as a value and `put!` checks each item against it,
before its transaction starts. `take!` does not check, as `put!` is the only way in: the items of a queue are reached
only through `lispish.stm`.

The type is invariant. A `(stm/Queue Integer)` is not a `(stm/Queue Number)`, as a number could then be put where integers
are taken out. A queue from `(stm/queue)` is a `(stm/Queue Any)`, and fits no other item type. In a call, the queue says
what the item must be, and the item does not widen it.

A queue is a value of its own and not a record, as a record cannot take a type variable and its fields can be read.

We did not give channels or agents a type of their items here.
