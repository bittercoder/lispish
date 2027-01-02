---
bump: minor
type: changed
---
A function inside a collection is now checked against its function type. With `(Vector (fn [Integer] Integer))`, each call
of an item checks its arguments and result. This also covers lists, maps, tuples, records and atoms.
