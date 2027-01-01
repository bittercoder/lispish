---
bump: patch
type: fixed
---
Check now knows what these do. A `when`, `unless` or `if` at the top level of a file that throws narrows the forms after
it, as it does inside a function. `get` of a shape's key can give `nil` wherever the keyword can, so strict mode reports
it. A `(deftype Name :distinct T)` type refuses `nil` where a struct does.
