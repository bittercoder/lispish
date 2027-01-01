---
bump: minor
type: fixed
---
A parameter, field or collection typed `Decimal` now refuses a character, as `Int32` and `Double` do. It used to take
one and leave it a character.
