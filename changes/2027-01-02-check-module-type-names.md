---
bump: patch
type: fixed
---
`lispish check` and the editor now report a type from a module when its `require` neither refers to the name nor
qualifies it with an alias. Such a program already failed when it ran.
