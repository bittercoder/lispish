---
bump: patch
type: fixed
---
`lispish check` now reports a wrong key or value given to members such as `.ContainsKey`, `.Remove`, `.TryGetValue`
and `.GetValueOrDefault` on a typed dictionary. A wrong `.Add` or `set!` of `.Item` into a .NET dictionary now fails
with a message that says whether the key or the value is at fault. Errors now call the value type of a
`Dictionary<string,int>` `Int32`, as `check` does.
