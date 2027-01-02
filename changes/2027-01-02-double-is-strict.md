---
bump: minor
type: changed
---
`Double` and `Single` accept only a value of that type. Before, a parameter declared `Double` took an integer and left it
as one, so `(/ w h)` could give a ratio. Write `1.0`, or convert with `(double n)`. Record fields no longer convert an
integer either. Calls to .NET methods still do. `check` and the error offer the fix.
