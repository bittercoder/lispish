---
bump: patch
type: added
---
Completion in editors, the Playground and the REPL now goes by types. It offers the members of a value after `(.`, its
keys after `(:`, the cases or values it can have in `match`, `case` and `=`, and names that fit the parameter you are
writing. Where a type is written, your own types, `String`, `Integer` and `Boolean` come first, and C# spellings such
as `int` are no longer offered.
