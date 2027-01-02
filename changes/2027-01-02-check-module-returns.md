---
bump: patch
type: fixed
---
`lispish check` now knows what `stm/semaphore` returns, so it reports `(+ 1 (stm/semaphore 1))`.
