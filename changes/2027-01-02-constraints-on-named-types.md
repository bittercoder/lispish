---
bump: patch
type: fixed
---
Completion after a `deftype` name with a bound or `where` now offers only the constraints that the type takes. In the
REPL, a constraint declared `:on` a `deftype` name follows a new definition of that name.
