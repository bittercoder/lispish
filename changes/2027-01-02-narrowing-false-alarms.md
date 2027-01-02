---
bump: patch
type: fixed
---
`lispish check` no longer reports some code that runs. A test such as `list?` keeps a type that may pass it. `(= x 1.0)` keeps a `one-of` that holds `1`. Your own `Order?` isn't taken for the record's. Queues of different items are typed as an `(or ...)`. A top-level name that you define again loses what a guard said of it.
