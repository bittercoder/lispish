---
bump: patch
type: fixed
---
`lispish check` and the editor now report a `set!` that cannot work on a property of an object. This covers a class that
another file of your program defines, and a .NET object whose type is declared: a value of the wrong type, and a property
that can only be read.
