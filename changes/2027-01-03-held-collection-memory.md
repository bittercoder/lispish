---
bump: patch
type: fixed
---
Memory no longer grows when a function made inside another is passed the same collection at each call, where the parameter's type says something of a function.
