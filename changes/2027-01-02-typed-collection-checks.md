---
bump: patch
type: fixed
---
`lispish check` now reports a wrong key or value given to `.Item`, `.Add`, `.TryAdd` or `set!` on a typed dictionary,
and a `get` on a list or a .NET `List` or `HashSet`. A wrong `put!` into a .NET dictionary now says whether the key or
the value is at fault. A function given to a member of `(new List<string>)`, where `List` is a generic type that you
imported, is now checked too.
