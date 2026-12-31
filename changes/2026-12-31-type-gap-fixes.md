---
bump: minor
type: changed
---
Importing two different types by one name is an error. A value after `:when` in a `declare` rule that the parameter
cannot have is refused, `check` no longer says that a rule's word is not defined, and renaming a parameter renames it
inside `declare`.
