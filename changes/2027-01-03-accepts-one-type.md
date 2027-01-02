---
bump: patch
type: fixed
---
`:accepts (Vector Integer)` is now read as the one type it is, and `:rejects (Vector Integer)` is an error. Both were read as the two types `Vector` and `Integer`, so `:rejects` refused every `Integer`.
