---
bump: patch
type: fixed
---
`lispish check` and your editor report a function that takes the wrong number of arguments for the call it's passed to,
such as `(map add [1 2])` where `add` takes two.
