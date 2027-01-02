---
bump: minor
type: fixed
---
Strict mode now knows the type of a value that `def` gives a name in another file, where it is written out or declared with `:type`. It also gives a type to a name that is defined twice in the same way. Wrong uses of these names are now reported.
