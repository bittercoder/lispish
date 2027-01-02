---
bump: minor
type: changed
---
A declared .NET type holds only a value of that type, or of one that derives from it or implements it. Before, it took
whatever .NET would convert, so a `DateTime` fitted `System.DateTimeOffset` and stayed a `DateTime`. Now only an implicit
conversion is made, and the value arrives converted. Keywords for enums,
integers in range for sized integer types, functions for delegates and collections for read-only collection interfaces
still fit. An array type such as `System.Int32[]` no longer takes a vector. A type pattern takes the values that fit its
type, so `(Int32 n)` now takes `5`, and `(System.DayOfWeek d)` takes `:monday`. `check` no longer stops on a pattern of a
delegate type.
