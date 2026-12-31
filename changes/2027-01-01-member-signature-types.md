---
bump: minor
type: changed
---
The `LispishType` attribute on the parameters and return value of a C# method or constructor is now checked. A call that
passes or returns something else fails, and `check` and editors report what they can tell before the program runs.
