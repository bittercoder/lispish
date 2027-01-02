---
bump: patch
type: fixed
---
`check` no longer warns "Case read as a type" about a pattern that names a whole union, such as `(Shape s)`, where `Shape?` is not in scope.
