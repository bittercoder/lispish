---
bump: minor
type: changed
---
A value of a .NET enum is now printed, listed and completed as .NET names it, such as `:Monday` or `:ReadWrite`, not
`:monday` or `:read-write`. Enum values are accepted in any case, with or without hyphens, including those of a
`defenum`, where `:dark-red` now names `:DarkRed`. A `defenum` can no longer have two values that differ only by case
or hyphens.
