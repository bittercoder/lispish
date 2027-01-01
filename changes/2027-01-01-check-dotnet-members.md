---
bump: patch
type: added
---
`lispish check` and the editor now report a .NET member that a value doesn't have, such as `(.ToUper name)` on a
`String`, and a call of one with a number of arguments that it doesn't take. They also know what a member returns.
