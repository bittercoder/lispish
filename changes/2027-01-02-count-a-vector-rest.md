---
bump: patch
type: fixed
---
`count` works on what `rest` gives of a vector, as in `(count (rest [1 2]))`, which threw an error.
