---
bump: minor
type: added
---
Parameters and `def` can declare a type, as in `(name :type String)`. A wrong value fails as the function is called, with
the argument underlined. `defmethod` and `defclass` accept the same type names, and `type-of` and `(types)` list and
name types.
