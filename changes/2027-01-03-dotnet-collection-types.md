---
bump: patch
type: fixed
---
`lispish check` now knows what's in a `List<T>`, `HashSet<T>` or other generic .NET collection of strings or numbers
that a method returns. A mistake with one of the items is reported.
