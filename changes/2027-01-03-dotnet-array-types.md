---
bump: minor
type: changed
---
`lispish check` and your editor know what's in an array or an `IEnumerable<T>` that a .NET method returns, when the
items are strings, characters, Booleans or numbers. So `.Split` returns an `(Array String)`, and a wrong use of it is
now reported. An `expect` around such a call is no longer needed.
