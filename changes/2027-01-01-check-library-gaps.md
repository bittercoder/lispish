---
bump: patch
type: changed
---
`check` works out more types, so strict mode asks for fewer `expect`s and finds more mistakes: what a function of the
built-in library declares it returns where it declares no parameter types, a value that `hash-map?` has found to be a map,
what `swap!` gives, what `assoc` gives of a map or a vector, and what `reduce` has so far when given a start.
