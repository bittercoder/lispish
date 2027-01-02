---
bump: patch
type: fixed
---
`check` now reports more wrong items and keys:

- an item or an index given to a typed .NET `List`
- a member call inside `->` or `->>`
- the key of a `get` on a typed dictionary
- the key of `.TryRemove` on a `ConcurrentDictionary`

When it runs, a wrong key given to `get` or `has?` now fails with a message that names that function, not `.ContainsKey`.
