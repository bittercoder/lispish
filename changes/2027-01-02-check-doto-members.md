---
bump: patch
type: fixed
---
`lispish check` now judges a .NET member call written as a step of `doto`, such as `(doto builder (.Apend "x"))`.
