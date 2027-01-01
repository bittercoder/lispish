---
bump: patch
type: fixed
---
Strict mode now knows the type of an argument that `check-arg` or `check-on-error` has tested, of a value that `list?`
holds of, and of the arguments after `&` in a macro. The libraries that come with Lispish report fewer unknown types in
strict mode.
