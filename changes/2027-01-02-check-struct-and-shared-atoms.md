---
bump: patch
type: fixed
---
`check` reports `nil` given to a property whose type is a `:struct` record from another file. An editor checks an open
file again when a write to one of its atoms or agents is added in a file that is loaded with it.
