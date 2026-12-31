---
bump: patch
type: fixed
---
Signature help now shows the fields of a union's cases, such as `(results/Ok (value :type T))`, and of a record or case
from another file. `check` no longer reports a module's generic type, such as `(results/Result Integer)`, as a bad type.
