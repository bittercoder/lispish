---
bump: patch
type: fixed
---
Types are compared by what they are made of and where they are declared, not by how they are written. A record named
alike in two modules is two types, a name that `deftype` gives equals what it names, a union known only by its name takes
its own cases, and the order of the types in `(and ...)` no longer decides whether a mismatch is reported.
