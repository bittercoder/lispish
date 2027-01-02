---
bump: minor
type: changed
---
Strict mode now reports a value of unknown type that is returned where `:returns` declares a type, as it does for an
argument. Check the value with `expect`, or declare the type of what it comes from.
