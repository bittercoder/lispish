---
bump: patch
type: fixed
---
The editor and `check` now use the types of the modules that ship with Lispish, such as `lispish.frames`. Hover,
completion and signature help show what `f/column` takes and gives, and `(f/column 5 :a)` is reported before it runs.
