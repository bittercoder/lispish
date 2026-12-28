---
bump: patch
type: added
---
Software transactional memory. `(tref value)` makes a value that `(dosync ...)` changes with `swap!` and `reset!`, so
that several values change together or not at all. Transactions are serialisable, and sends to agents and processes wait
for the commit.
