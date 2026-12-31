---
bump: minor
type: added
---
A frame type can say its columns, as in `(Frame {:fruit String :units Int64})` or `(Frame Sale)`, and `expect` and typed
parameters check them. The editor and `lispish check` work out the columns that each frame verb returns, complete them
and report a column that isn't there. `LazyFrame` is now written `Plan`.
