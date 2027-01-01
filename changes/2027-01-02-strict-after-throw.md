---
bump: patch
type: fixed
---
Strict mode also narrows after an `if` with a branch that throws, and follows `nth` with an empty list or
vector as the fallback.
