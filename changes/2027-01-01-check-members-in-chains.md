---
bump: patch
type: fixed
---
`lispish check` and the editor also check the members in chains such as `name?.Trim.Length`, and no longer call an
extension method unknown when a file that loads this one imports it. Errors from a run name a type as Lispish does, such
as `String` rather than `System.String`.
