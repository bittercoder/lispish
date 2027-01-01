---
bump: patch
type: fixed
---
`check` now reports a method in an `:implements` or `:extends` clause that takes a number of parameters that no inherited
method takes. It also gives a parameter written without a type the type that the interface gives it. Its message for a
wrong value given to a .NET property with `set!` says `Integer`, as the running program does, rather than `System.Int32`.
