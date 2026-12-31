---
bump: patch
type: fixed
---
A type's bound that can't be applied, such as `(Integer :max limit)`, is now reported where it is written. A typed `def`
is no longer taken for a function by the editor, `&key (mode :type "description")` is again a default of `:type` with its
description, and a variadic function with types keeps its hash after `recur`.
