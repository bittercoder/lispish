---
bump: patch
type: fixed
---
Strict mode no longer asks for types that it can work out: the names that a type pattern such as `(String s)` binds, a
parameter of an `extend` method whose protocol declares its type, and what `types` and `explain` return. `match` also
accepts that `(app f name)` covers every case.
