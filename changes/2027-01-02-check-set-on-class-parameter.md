---
bump: patch
type: fixed
---
`lispish check` and the editor now report `(set! (.Size box) "big")` when `box` is a parameter declared with a class of
the same file, and `Size` holds a number. Before, only a `def` or `let` name of that class was checked.
