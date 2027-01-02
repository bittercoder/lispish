---
bump: patch
type: fixed
---
`lispish check` now reports `=`, `/=`, `!=` and `not=` between values of different kinds, such as a string and a
number, or a .NET `List<T>` and a vector. These fail when the program runs. It also knows the item type of a .NET
collection from outside `System.Collections.Generic`.
