---
bump: minor
type: changed
---
A tref keeps the type that it is first declared with, such as `(TRef Integer)`, and checks every later write, as an atom
does. Before, code that took it as a plain `TRef` could put anything in it. Such a tref can no longer be passed as a
`(TRef Number)`.
