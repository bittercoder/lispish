---
bump: patch
type: fixed
---
`check` reports a method that is written to return a value type, such as `int` or `bool`, and gives `nil`, which fails
when run. A value refused by a shape inside `and` now says which key differs.
