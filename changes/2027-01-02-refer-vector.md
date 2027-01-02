---
bump: patch
type: fixed
---
`lispish check` now reports `[ ]` after `:refer` or `:rename` in `require`, which already failed when run. The message says to write parentheses, and offers a fix.
