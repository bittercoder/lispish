---
bump: minor
type: added
---
`doc` describes records, enums, unions, `deftype` names, metadata keys and .NET methods, with types, effect and where
they are defined, and `signature` takes a .NET method. `types` takes `:implementing` and `:with`, `names` takes
`:accepting` and `:returning`, `defrecord` takes a doc string, and editors complete the names these forms are given.
The kind of a `deftype` name in `types` is now `:alias`.
