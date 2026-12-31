---
bump: minor
type: added
---
The functions of the core library have types. `doc` shows them, completion and signature help can use them, and
`check` and the editor say when a literal or a declared value does not fit one, as in `(take "two" items)`.
`reflect` shows where a .NET member may give or take `nil`, such as `(or System.String nil)`, and marks `params` and
optional parameters. `Chan` and `Agent` can be written as types.
