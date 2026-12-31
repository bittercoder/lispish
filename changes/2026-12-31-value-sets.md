---
bump: minor
type: added
---
A parameter can list the values it takes, as in `(theme :type (one-of :light :dark))`, and `defenum` names such a set as
a .NET enum. A wrong value fails with the choices listed and the nearest one suggested. An enum's values are written as
keywords, including a set of them for a `[Flags]` enum, and print that way, where a .NET enum printed as
`#<System.DayOfWeek>` before. `values-of` lists them. The options of the built-in libraries declare their values.
