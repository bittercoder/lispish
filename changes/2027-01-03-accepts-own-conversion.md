---
bump: patch
type: fixed
---
A parameter that takes a union now uses your `:explicit` conversion for `:accepts`, even where .NET can cast the value to another type of the union.
