---
bump: minor
type: changed
---
`lispish check` and the editor now report a `match` that leaves out a case of a union, at any depth, and warn about
clauses that never run. The error shows the missing patterns, such as `(add (add _ _) _)`. Strict mode also asks for
every member of a declared `(or ...)`, `Boolean`, list or .NET enum.
