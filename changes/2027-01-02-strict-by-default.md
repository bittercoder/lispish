---
bump: minor
type: changed
---
Strict mode is now the default: `lispish check` and editors also report what they can't tell, such as a value of
unknown type. Programs run the same. `lispish upgrade` adds `(:language :types :loose)` to a project from before, so
that it is checked as it was. In a script or a library, write `(language :types :loose)` at the top of a file.
