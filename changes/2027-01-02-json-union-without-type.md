---
bump: patch
type: fixed
---
Reading a union from JSON that does not start with `"$type"` now gives an error that says to put `"$type"` first.
