---
bump: minor
type: added
---
`(deftype Meters :distinct Double)` makes a type of its own: `(Meters 1.5)` makes a value, `(:value m)` reads it and
`Meters?` tests for one. It passes as no other type, when run and in `check`, and C# sees a record struct.
