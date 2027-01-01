---
bump: patch
type: fixed
---
`lispish check` and the editor now report a dictionary of one shape passed as a `(Map Keyword V)`, or the reverse,
where a value's items can never fit, such as a `(List String)` where `(List Integer)` is wanted.
