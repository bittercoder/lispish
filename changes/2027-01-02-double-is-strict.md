---
bump: minor
type: changed
---
`Double`, `Single` and `Decimal` accept only a value of that type. Before, a parameter declared `Double` took an integer
and left it as one, so `(/ w h)` could give a ratio. Write `1.0` or `1M`, or convert with `(double n)` or `(decimal n)`.
Record fields no longer convert an integer either. Calls to .NET methods still do. `check` and the error offer the fix.
