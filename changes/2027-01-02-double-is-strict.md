---
bump: minor
type: changed
---
A parameter, field or result declared `Double`, `Single` or `Decimal` only ever holds a value of that type. Before, it
took an integer and left it as one, so `(/ w h)` could give a ratio. A whole number is now converted where it's passed,
stored or returned. A ratio, a `def` with a type and `set!` aren't converted, so write `(double n)` or `1.0` there.
