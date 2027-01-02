---
bump: minor
type: changed
---
A .NET method is given a sized integer as the .NET type of its size, so an `Int32` picks the `int` overload without a
`cast`, and a generic method infers `int`.
