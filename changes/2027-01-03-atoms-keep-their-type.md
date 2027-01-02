---
bump: minor
type: changed
---
An atom keeps the type that it is first declared with, such as `(Atom Integer)`, and checks every later `reset!`, `swap!`
and `compare-and-set!`. Before, code that took it as a plain `Atom` could put anything in it. The type has to match
exactly, so such an atom can no longer be passed as an `(Atom Number)`.
