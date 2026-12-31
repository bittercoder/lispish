---
bump: patch
type: fixed
---
Editors now show what a protocol's function is when you hover a use of it, and its parameters as you call it. A method
written in `definterface` has parameter help, even when it shares its name with a built-in such as `go`, and so do the
members of `:implements` clauses in records and unions, of generic interfaces and of interfaces the editor can't read.
