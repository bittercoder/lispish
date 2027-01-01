---
bump: patch
type: fixed
---
`lispish check` and the editor now report a member that doesn't exist in a chain such as `System.DateTime.Now.Nope`,
and no longer call a chain that does exist an unknown type. They also report an unknown type or a wrong number of type
arguments in angle brackets, and a required file that doesn't parse. `List<Integer>` and `List<String>` now work as .NET
types, where `Integer` is `long`. A generic union can name itself as `List<Tree<A>>` in its own fields.
