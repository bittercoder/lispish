---
bump: patch
type: fixed
---
`lispish check` and the editor now report a type name that does not exist in three more places: in `name<Type>`, such as
`parse<DayOfWek>`; inside a .NET generic type written in full, such as `System.Collections.Generic.List<Nope>`; and in a
record field. `(catch String e ...)` now says that `String` is not a type of exception when it runs, as `check` does.
Writing `(Type.)` to make an object now suggests `(new Type)`.
